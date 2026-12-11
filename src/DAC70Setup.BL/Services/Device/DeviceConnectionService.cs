using System.Collections.ObjectModel;
using DAC70Setup.BL.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using DAC70Setup.Core.Exceptions;
using DAC70Setup.Core.Interfaces;
using DAC70Setup.Core.Models;
using DAC70Setup.Core.Models.Definitions;
using DAC70Setup.Core.Models.Protocol;
using DAC70Setup.Core.Models.Values;
using DAC70Setup.Core.Protocol;

namespace DAC70Setup.BL.Services.Device;

/// <summary>
/// Runs one device operation at a time. Failures are reported through <see cref="State"/>,
/// and sending, downloading and a factory reset do nothing unless <see cref="CanSend"/> is true.
/// </summary>
public partial class DeviceConnectionService : ObservableObject
{
    private const string SelectedTransportIdKey = "SelectedTransportId";

    private const int DeviceInfoReadCount = 2;

    private readonly SemaphoreSlim _semaphore = new(1, 1);
    private readonly IPreferences _preferences;
    private readonly IDispatcher _dispatcher;

    private CancellationTokenSource? _transferCancellation;

    // How long a download or a send waits for each reply of the device.
    public TimeSpan ReplyTimeout { get; init; } = Dac70Session.DefaultReplyTimeout;

    public DeviceConnectionService(IEnumerable<IDac70Transport> transports, IPreferences preferences, IDispatcher dispatcher)
    {
        _preferences = preferences;
        _dispatcher = dispatcher;

        Transports = transports.Where(transport => transport.IsSupported).ToList();
        Devices = new ReadOnlyObservableCollection<AttachedDevice>(_devices);

        string savedId = _preferences.Get(SelectedTransportIdKey, string.Empty);
        SelectedTransport = Transports.FirstOrDefault(transport => transport.Id == savedId)
            ?? Transports.FirstOrDefault();

        if (SelectedTransport != null)
        {
            SelectedTransport.DevicesChanged += OnDevicesChanged;
        }

        State = SelectedTransport == null ? DeviceState.NoTransport : DeviceState.Disconnected;
    }

    public IReadOnlyList<IDac70Transport> Transports { get; }

    [ObservableProperty]
    public partial IDac70Transport? SelectedTransport { get; private set; }

    private readonly ObservableCollection<AttachedDevice> _devices = [];
    public ReadOnlyObservableCollection<AttachedDevice> Devices { get; }

    [ObservableProperty]
    public partial AttachedDevice? SelectedDevice { get; private set; }

    partial void OnSelectedDeviceChanged(AttachedDevice? oldValue, AttachedDevice? newValue)
    {
        if (oldValue != null)
        {
            oldValue.IsSelected = false;
        }

        if (newValue != null)
        {
            newValue.IsSelected = true;
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSend))]
    public partial DeviceState State { get; private set; }

    public bool CanSend => State is DeviceState.Ready or DeviceState.SendCancelled or DeviceState.SendNotApplied;

    partial void OnStateChanged(DeviceState value)
    {
        if (value != DeviceState.SendNotApplied)
        {
            NotAppliedSettings = [];
        }
    }

    [ObservableProperty]
    public partial TransferProgress? Progress { get; private set; }

    /// <summary>
    /// The settings of the last send that the device did not keep. Empty unless <see cref="State"/> is <see cref="DeviceState.SendNotApplied"/>.
    /// </summary>
    [ObservableProperty]
    public partial IReadOnlyList<NotAppliedSetting> NotAppliedSettings { get; private set; } = [];

    /// <summary>
    /// Selects the device on its own when it is the only one attached. After the selected device was unplugged,
    /// it waits until a device is plugged in.
    /// </summary>
    public async Task RefreshDevicesAsync()
    {
        await _semaphore.WaitAsync();
        try
        {
            if (SelectedTransport is { } transport)
            {
                await RefreshDevicesAsyncInt(transport);
            }
        }
        finally
        {
            _semaphore.Release();
        }
    }

    public async Task SelectTransportAsync(IDac70Transport transport)
    {
        await _semaphore.WaitAsync();
        try
        {
            if (transport == SelectedTransport)
            {
                return;
            }

            if (SelectedTransport != null)
            {
                SelectedTransport.DevicesChanged -= OnDevicesChanged;
            }

            SelectedTransport = transport;
            transport.DevicesChanged += OnDevicesChanged;
            _preferences.Set(SelectedTransportIdKey, transport.Id);

            SelectedDevice = null;
            _devices.Clear();
            Progress = null;
            State = DeviceState.Disconnected;

            await RefreshDevicesAsyncInt(transport);
        }
        finally
        {
            _semaphore.Release();
        }
    }

    /// <summary>
    /// Selects the device even when it cannot be opened, and <see cref="State"/> then says why.
    /// Selecting the selected device again tries to open it again, as after the user allowed access.
    /// </summary>
    public async Task SelectDeviceAsync(AttachedDevice device)
    {
        await _semaphore.WaitAsync();
        try
        {
            if (SelectedTransport is { } transport)
            {
                await SelectDeviceAsyncInt(transport, device);
            }
        }
        finally
        {
            _semaphore.Release();
        }
    }

    public Task SendConfigurationAsync(Configuration configuration)
    {
        return SendValuesAsync(configuration.Settings.ToList());
    }

    public async Task SendValuesAsync(IReadOnlyList<Dac70SettingValue> values)
    {
        await _semaphore.WaitAsync();
        try
        {
            if (SelectedTransport is { } transport && SelectedDevice is { } device
                && CanSend && values.Count > 0)
            {
                await SendValuesAsyncInt(transport, device, values);
            }
        }
        finally
        {
            _semaphore.Release();
        }
    }

    /// <returns>True when every setting was read, false when the download did not run, stopped early or a setting got no reply.</returns>
    public async Task<bool> DownloadAsync()
    {
        await _semaphore.WaitAsync();
        try
        {
            if (SelectedTransport is { } transport && SelectedDevice is { } device && CanSend)
            {
                return await DownloadAsyncInt(transport, device);
            }

            return false;
        }
        finally
        {
            _semaphore.Release();
        }
    }

    public async Task FactoryResetAsync()
    {
        await _semaphore.WaitAsync();
        try
        {
            if (SelectedTransport is { } transport && SelectedDevice is { } device && CanSend)
            {
                await FactoryResetAsyncInt(transport, device);
            }
        }
        finally
        {
            _semaphore.Release();
        }
    }

    private async Task RefreshDevicesAsyncInt(IDac70Transport transport)
    {
        bool isDeviceAdded = UpdateDevices(await transport.DiscoverAsync(CancellationToken.None).ToListAsync());

        if (SelectedDevice != null)
        {
            if (_devices.Contains(SelectedDevice))
            {
                return;
            }

            SelectedDevice = null;

            // An interrupted send stays shown with its progress, so the user still sees how far it got
            if (State != DeviceState.SendInterrupted)
            {
                Progress = null;
                State = DeviceState.SelectionLost;
            }

            return;
        }

        if (State is DeviceState.SelectionLost or DeviceState.SendInterrupted && !isDeviceAdded)
        {
            return;
        }

        if (Devices.Count == 1)
        {
            await SelectDeviceAsyncInt(transport, Devices[0]);
        }
        else if (Devices.Count > 1)
        {
            State = DeviceState.ChoiceRequired;
        }
        else
        {
            State = DeviceState.Disconnected;
        }
    }

    private async Task SendValuesAsyncInt(IDac70Transport transport, AttachedDevice device, IReadOnlyList<Dac70SettingValue> unorderedValues)
    {
        // A setting can depend on another one (Position needs Input Source VGA) and the catalog lists the dependency first
        var values = Dac70SettingCatalog.All
            .SelectMany(definition => unorderedValues.Where(value => value.Definition.Key == definition.Key))
            .ToList();

        // Values that share a read request, like the Proc Amp values, are read back once after all of them are written
        var groups = values
            .GroupBy(value => (value.Definition.Key.Type, value.Definition.ReadRequestId))
            .Select(group => group.ToList())
            .ToList();

        using var transferCancellation = new CancellationTokenSource();
        _transferCancellation = transferCancellation;

        var snapshot = device.Snapshot;
        IDac70Connection? connection = null;

        try
        {
            Progress = new TransferProgress(0, values.Count, values[0].Definition.Name);
            State = DeviceState.Sending;

            try
            {
                connection = await transport.ConnectAsync(device.Device, transferCancellation.Token);
            }
            catch (Dac70PermissionDeniedException)
            {
                State = DeviceState.PermissionRequired;
                return;
            }
            catch (IOException)
            {
                State = DeviceState.ConnectionFailed;
                return;
            }

            var session = await Dac70Session.CreateAsync(connection, ReplyTimeout, transferCancellation.Token);
            var notApplied = new List<NotAppliedSetting>();
            int completed = 0;

            // The device acknowledges a value it then drops, so every value is read back
            foreach (var group in groups)
            {
                foreach (var value in group)
                {
                    Progress = new TransferProgress(completed, values.Count, value.Definition.Name);

                    if (!await session.WriteAsync(value.GetPayload(), transferCancellation.Token))
                    {
                        State = DeviceState.SendInterrupted;
                        return;
                    }
                }

                var reply = await session.ReadAsync(group[0].Definition.GetReadPayload(), transferCancellation.Token);

                if (reply == null)
                {
                    State = DeviceState.SendInterrupted;
                    return;
                }

                foreach (var value in group)
                {
                    var deviceValue = value.Definition.CreateValueFromReadResponse(reply);

                    if (deviceValue != null)
                    {
                        snapshot.SetValue(deviceValue);
                    }
                    else
                    {
                        snapshot.RemoveValue(value.Definition.Key);
                    }

                    if (deviceValue == null || !deviceValue.GetValueBytes().SequenceEqual(value.GetValueBytes()))
                    {
                        notApplied.Add(new NotAppliedSetting(value.Definition.CreateValue(value.GetValueBytes()), deviceValue));
                    }
                }

                completed += group.Count;
                Progress = new TransferProgress(completed, values.Count, group[^1].Definition.Name);
            }

            if (notApplied.Count > 0)
            {
                NotAppliedSettings = notApplied;
                State = DeviceState.SendNotApplied;
            }
        }
        catch (OperationCanceledException)
        {
            if (Progress?.Completed > 0)
            {
                State = DeviceState.SendCancelled;
            }
        }
        catch (IOException)
        {
            State = DeviceState.SendInterrupted;
        }
        finally
        {
            if (connection != null)
            {
                await connection.DisposeAsync();
            }

            _transferCancellation = null;

            if (State == DeviceState.Sending)
            {
                State = DeviceState.Ready;
            }

            if (State is not (DeviceState.SendInterrupted or DeviceState.SendCancelled or DeviceState.SendNotApplied))
            {
                Progress = null;
            }
        }
    }

    private async Task<bool> DownloadAsyncInt(IDac70Transport transport, AttachedDevice device)
    {
        var requests = Dac70SettingCatalog.All
            .GroupBy(definition => (definition.Key.Type, definition.ReadRequestId))
            .Select(group => group.ToList())
            .ToList();
        int total = DeviceInfoReadCount + requests.Sum(request => request.Count);
        var snapshot = device.Snapshot;

        using var transferCancellation = new CancellationTokenSource();
        _transferCancellation = transferCancellation;

        IDac70Connection? connection = null;
        bool isComplete = false;

        try
        {
            Progress = new TransferProgress(0, total, Dac70InputSignal.Name);
            State = DeviceState.Downloading;

            try
            {
                connection = await transport.ConnectAsync(device.Device, transferCancellation.Token);
            }
            catch (Dac70PermissionDeniedException)
            {
                State = DeviceState.PermissionRequired;
                return false;
            }
            catch (IOException)
            {
                State = DeviceState.ConnectionFailed;
                return false;
            }

            var session = await Dac70Session.CreateAsync(connection, ReplyTimeout, transferCancellation.Token);
            int completed = 0;

            var signalReply = await session.ReadAsync(Dac70InputSignal.GetReadPayload(), transferCancellation.Token);
            completed++;

            if (signalReply != null && Dac70InputSignal.FromReadResponse(signalReply) is { } inputSignal)
            {
                snapshot.InputSignal = inputSignal;
            }

            Progress = new TransferProgress(completed, total, Dac70FirmwareVersion.Name);
            var firmwareReply = await session.ReadAsync(Dac70FirmwareVersion.GetReadPayload(), transferCancellation.Token);
            completed++;

            if (firmwareReply != null && Dac70FirmwareVersion.FromReadResponse(firmwareReply) is { } firmwareVersion)
            {
                snapshot.FirmwareVersion = firmwareVersion;
            }

            bool isEverySettingRead = true;

            foreach (var request in requests)
            {
                Progress = new TransferProgress(completed, total, request[0].Name);
                var reply = await session.ReadAsync(request[0].GetReadPayload(), transferCancellation.Token);
                completed += request.Count;

                if (reply == null)
                {
                    // The other settings are still read and kept, but the download does not count as complete
                    isEverySettingRead = false;
                    continue;
                }

                foreach (var definition in request)
                {
                    if (definition.CreateValueFromReadResponse(reply) is { } value)
                    {
                        snapshot.SetValue(value);
                    }
                    else
                    {
                        // The device answered with a value that can't be used, such as an option the
                        // app does not know.
                        snapshot.RemoveValue(definition.Key);
                    }
                }
            }

            if (isEverySettingRead)
            {
                snapshot.CompleteDownload(DateTime.Now);
                isComplete = true;
            }
        }
        catch (OperationCanceledException)
        {
            // Values read so far stay in the snapshot
        }
        catch (IOException)
        {
            State = DeviceState.ConnectionFailed;
        }
        finally
        {
            if (connection != null)
            {
                await connection.DisposeAsync();
            }

            _transferCancellation = null;

            if (State == DeviceState.Downloading)
            {
                State = DeviceState.Ready;
            }

            Progress = null;
        }

        return isComplete;
    }

    private async Task FactoryResetAsyncInt(IDac70Transport transport, AttachedDevice device)
    {
        IDac70Connection? connection = null;

        try
        {
            try
            {
                connection = await transport.ConnectAsync(device.Device, CancellationToken.None);
            }
            catch (Dac70PermissionDeniedException)
            {
                State = DeviceState.PermissionRequired;
                return;
            }
            catch (IOException)
            {
                State = DeviceState.ConnectionFailed;
                return;
            }

            await connection.WriteReportAsync(Dac70FactoryReset.GetPayload(), CancellationToken.None);

            device.Snapshot.ClearValues();

            // The reset replaces the values the device did not apply, so their list is out of date
            if (State == DeviceState.SendNotApplied)
            {
                Progress = null;
                State = DeviceState.Ready;
            }
        }
        catch (IOException)
        {
            State = DeviceState.ConnectionFailed;
        }
        finally
        {
            if (connection != null)
            {
                await connection.DisposeAsync();
            }
        }
    }

    private async Task SelectDeviceAsyncInt(IDac70Transport transport, AttachedDevice device)
    {
        // A selection queued behind a transport switch or devices refresh can carry a row that is gone.
        if (!_devices.Contains(device))
        {
            return;
        }

        DeviceState state;

        try
        {
            var connection = await transport.ConnectAsync(device.Device, CancellationToken.None);
            await connection.DisposeAsync();

            state = DeviceState.Ready;
        }
        catch (Dac70PermissionDeniedException)
        {
            state = DeviceState.PermissionRequired;
        }
        catch (IOException)
        {
            state = DeviceState.ConnectionFailed;
        }

        SelectedDevice = device;
        Progress = null;
        State = state;
    }

    /// <summary>
    /// The values read back or downloaded so far stay. A send cancelled after at least one value was read back keeps its
    /// <see cref="Progress"/> in <see cref="DeviceState.SendCancelled"/>; otherwise the state goes back to <see cref="DeviceState.Ready"/>.
    /// </summary>
    public void CancelTransfer()
    {
        _transferCancellation?.Cancel();
    }

    private bool UpdateDevices(IReadOnlyList<Dac70Device> discovered)
    {
        bool isDeviceAdded = false;

        for (int i = _devices.Count - 1; i >= 0; i--)
        {
            if (!discovered.Any(device => device.Id == _devices[i].Device.Id))
            {
                _devices.RemoveAt(i);
            }
        }

        foreach (var device in discovered)
        {
            if (_devices.Any(row => row.Device.Id == device.Id))
            {
                continue;
            }

            int number = GetFreeNumber();
            int index = _devices.TakeWhile(row => row.Number < number).Count();
            _devices.Insert(index, new AttachedDevice(device, number));
            isDeviceAdded = true;
        }

        OnPropertyChanged(nameof(Devices));

        return isDeviceAdded;
    }

    private int GetFreeNumber()
    {
        int number = 1;

        while (_devices.Any(row => row.Number == number))
        {
            number++;
        }

        return number;
    }

    private void OnDevicesChanged(object? sender, EventArgs e)
    {
        _dispatcher.Dispatch(() => _ = RefreshDevicesAsync());
    }
}
