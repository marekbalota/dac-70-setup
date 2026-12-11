using CommunityToolkit.Maui;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DAC70Setup.BL.Controls.DeviceStatus.Resources;
using DAC70Setup.BL.Services.Device;
using LocalizationResourceManager.Maui;

namespace DAC70Setup.BL.Controls.DeviceStatus;

public partial class NotAppliedPopupViewModel : ObservableObject
{
    private readonly IPopupService _popupService;
    private readonly ILocalizationResourceManager _localizationResourceManager;

    public NotAppliedPopupViewModel(DeviceConnectionService deviceConnectionService, IPopupService popupService,
        ILocalizationResourceManager localizationResourceManager)
    {
        _popupService = popupService;
        _localizationResourceManager = localizationResourceManager;

        Rows = deviceConnectionService.NotAppliedSettings.Select(CreateRow).ToList();
    }

    public IReadOnlyList<NotAppliedRowItem> Rows { get; }

    [RelayCommand]
    private Task OkAsync()
    {
        return _popupService.ClosePopupAsync(Shell.Current);
    }

    private NotAppliedRowItem CreateRow(NotAppliedSetting setting)
    {
        var definition = setting.SentValue.Definition;
        string sentText = setting.SentValue.DisplayValueText;
        string? deviceText = setting.DeviceValue?.DisplayValueText;

        LocalizedString? hint = null;
        if (definition.Dependency is { } dependency)
        {
            hint = new LocalizedString(() => _localizationResourceManager[nameof(DeviceStatusBarSR.NotAppliedHint),
                dependency.RequiredSetting.Name, dependency.RequiredOption.Name]);
        }

        return new NotAppliedRowItem(definition.Name,
            new LocalizedString(() => _localizationResourceManager[nameof(DeviceStatusBarSR.NotAppliedSent), sentText]),
            new LocalizedString(() => _localizationResourceManager[nameof(DeviceStatusBarSR.NotAppliedDevice),
                deviceText ?? _localizationResourceManager[nameof(DeviceStatusBarSR.NotAppliedDeviceUnknown)]]),
            hint);
    }
}
