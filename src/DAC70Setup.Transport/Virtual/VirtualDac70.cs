using DAC70Setup.Core.Models.Protocol;

namespace DAC70Setup.Transport.Virtual;

/// <summary>
/// Emulated DAC-70. Like the real device it keeps its settings between connections,
/// answers read requests, and repeats its last reply until it sends the next one.
/// </summary>
internal class VirtualDac70
{
    private readonly SemaphoreSlim _semaphore = new(1, 1);

    private const byte WriteC0 = 0xC0;
    private const byte WriteC1 = 0xC1;
    private const byte Write61 = 0x61;
    private const byte ReadC0 = 0xE0;
    private const byte ReadC1 = 0xE1;
    private const byte Read61 = 0x62;

    private const byte FactoryResetId = 0x03;
    private const byte FirmwareRequestId = 0x05;
    private const byte ProcAmpRequestId = 0x00;
    private const byte ReadWrapperId = 0xFF;
    private const byte InputSignalRequestId = 0x01;
    private const byte InputSourceId = 0x04;
    private const byte InputSourceVga = 0x02;
    private const byte PositionId = 0x11;

    // Placeholders until the factory values are recorded from a real device
    private static readonly Dictionary<byte, byte> FactoryC0Values = new()
    {
        [0x02] = 0x0F, // Output Format: 1920x1080 60.00p
        [0x04] = 0x01, // Input Source: HDMI
        [0x06] = 0x01, // Audio Source: Internal
        [0x07] = 0x00, // Aspect Ratio: Keep Aspect Ratio
        [0x0A] = 0x01, // HDMI Output Color: YUV 444
        [0x0B] = 0x00, // Audio Mute: OFF
        [0x0C] = 0x00, // HDMI Input EQ: MIDDLE
        [0x0F] = 0x00, // Video Output Range: Limit Range
        [0x10] = 0x00, // Audio Level: SMTPE(USA)
        [0x13] = 0x00, // Edge Enhance: Disable
        [0x15] = 0x00  // OSD Hide Mode: Disable
    };

    private static readonly Dictionary<byte, byte> FactoryC1Values = new()
    {
        [0x02] = 0x80, // Brightness
        [0x03] = 0x80, // Contrast
        [0x04] = 0x80, // Hue
        [0x05] = 0x80  // Saturation
    };

    private static readonly Dictionary<byte, byte[]> FactoryS61Values = new()
    {
        [0x11] = [0x00, 0xC0, 0x00, 0x29], // Position: 192, 41
        [0x12] = [0x5F, 0x5F],             // Size: 95, 95
        [0x16] = [0x00],                   // No Signal Mode: Black Screen
        [0x17] = [0x00, 0x01],             // DipSwitch 8(1) Mode: Keep Aspect Ratio
        [0x19] = [0x00]                    // Enable 3G Level-B: Disable
    };

    // Firmware 1.0.0.0
    private static readonly byte[] FirmwareReply = [0x00, 0x10];

    private readonly byte[] _inputSignalReply;

    private Dictionary<byte, byte> _c0Values = new(FactoryC0Values);
    private Dictionary<byte, byte> _c1Values = new(FactoryC1Values);
    private Dictionary<byte, byte[]> _s61Values = new(FactoryS61Values);
    private byte[] _lastReply = new byte[Dac70UsbIdentity.ReportLength];

    public VirtualDac70(byte[] inputSignalReply)
    {
        _inputSignalReply = inputSignalReply;
    }

    public async Task<byte[]> GetLastReplyAsync(CancellationToken cancellationToken)
    {
        await _semaphore.WaitAsync(cancellationToken);
        try
        {
            return _lastReply.ToArray();
        }
        finally
        {
            _semaphore.Release();
        }
    }

    public async Task ReceiveAsync(ReadOnlyMemory<byte> report, CancellationToken cancellationToken)
    {
        byte[] bytes = report.ToArray();

        if (bytes.Length != Dac70UsbIdentity.ReportLength || bytes[0] != 0x13 || bytes[1] != 0x3E)
        {
            return;
        }

        byte type = bytes[2];
        byte id = bytes[3];

        await _semaphore.WaitAsync(cancellationToken);
        try
        {
            switch (type)
            {
                case WriteC0 when id == ReadWrapperId:
                case Write61 when id == ReadWrapperId:
                    Acknowledge(WriteC0);
                    break;
                case WriteC0 when id == FactoryResetId && bytes[4] == 0x01:
                    ResetToFactoryValues();
                    Acknowledge(WriteC0);
                    break;
                case WriteC0 when FactoryC0Values.ContainsKey(id):
                    _c0Values[id] = bytes[4];
                    Acknowledge(WriteC0);
                    break;
                case WriteC1 when FactoryC1Values.ContainsKey(id):
                    _c1Values[id] = bytes[4];
                    Acknowledge(WriteC1);
                    break;
                case Write61 when _s61Values.TryGetValue(id, out byte[]? s61Value) && bytes[5] == s61Value.Length:
                    _s61Values[id] = bytes[6..(6 + s61Value.Length)];
                    Acknowledge(WriteC0);
                    break;
                case ReadC0:
                    ReplyToC0Read(bytes[4]);
                    break;
                case ReadC1 when bytes[4] == ProcAmpRequestId:
                    ReplyToProcAmpRead();
                    break;
                case Read61 when id == InputSignalRequestId && bytes[5] == 0x14:
                    Reply(_inputSignalReply);
                    break;
                case Read61 when _s61Values.ContainsKey(id):
                    ReplyToS61Read(id);
                    break;
            }
        }
        finally
        {
            _semaphore.Release();
        }
    }

    private void ReplyToC0Read(byte requestId)
    {
        if (requestId == FirmwareRequestId)
        {
            Reply(FirmwareReply);
        }
        else if (_c0Values.TryGetValue(requestId, out byte value))
        {
            Reply([value]);
        }
    }

    // One reply carries every Proc Amp value, each at the byte matching its setting id
    private void ReplyToProcAmpRead()
    {
        var reply = new byte[Dac70UsbIdentity.ReportLength - 2];

        foreach (var (id, value) in _c1Values)
        {
            reply[id - 2] = value;
        }

        Reply(reply);
    }

    // The real device reports position 0, 0 unless the input source is VGA
    private void ReplyToS61Read(byte id)
    {
        if (id == PositionId && _c0Values[InputSourceId] != InputSourceVga)
        {
            Reply(new byte[_s61Values[id].Length]);
            return;
        }

        Reply(_s61Values[id]);
    }

    // The acknowledgement overwrites only bytes 2 and 3, the rest stays from the previous reply.
    // C1 writes are acknowledged with AA C1, all others with AA C0.
    private void Acknowledge(byte acknowledgedType)
    {
        _lastReply[0] = 0x13;
        _lastReply[1] = 0x3E;
        _lastReply[2] = 0xAA;
        _lastReply[3] = acknowledgedType;
    }

    private void Reply(ReadOnlySpan<byte> afterHeader)
    {
        var reply = new byte[Dac70UsbIdentity.ReportLength];
        reply[0] = 0x13;
        reply[1] = 0x3E;
        afterHeader.CopyTo(reply.AsSpan(2));

        _lastReply = reply;
    }

    private void ResetToFactoryValues()
    {
        _c0Values = new Dictionary<byte, byte>(FactoryC0Values);
        _c1Values = new Dictionary<byte, byte>(FactoryC1Values);
        _s61Values = new Dictionary<byte, byte[]>(FactoryS61Values);
    }
}