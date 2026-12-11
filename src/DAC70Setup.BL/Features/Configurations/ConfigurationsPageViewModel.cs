using CommunityToolkit.Maui;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DAC70Setup.BL.Controls.Confirmation;
using DAC70Setup.BL.Controls.DeviceStatus;
using DAC70Setup.BL.Features.Configurations.Popups.CreateConfiguration;
using DAC70Setup.BL.Features.Configurations.Popups.RenameConfiguration;
using DAC70Setup.BL.Features.Configurations.Resources;
using DAC70Setup.BL.Models;
using DAC70Setup.BL.Services;
using DAC70Setup.BL.Services.Device;
using DAC70Setup.BL.Services.Navigation;
using LocalizationResourceManager.Maui;

namespace DAC70Setup.BL.Features.Configurations;

public partial class ConfigurationsPageViewModel : ObservableObject
{
    private readonly INavigationService _navigationService;
    private readonly DeviceConnectionService _deviceConnectionService;
    private readonly IPopupService _popupService;

    public ConfigurationsPageViewModel(ConfigurationsService configurationsService,
        INavigationService navigationService,
        DeviceConnectionService deviceConnectionService,
        IPopupService popupService,
        ILocalizationResourceManager localizationResourceManager)
    {
        ConfigurationsService = configurationsService;
        _navigationService = navigationService;
        _deviceConnectionService = deviceConnectionService;
        _popupService = popupService;

        DeviceStatus = new DeviceStatusBarViewModel(deviceConnectionService, localizationResourceManager, popupService);
    }

    public ConfigurationsService ConfigurationsService { get; }

    public DeviceStatusBarViewModel DeviceStatus { get; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RenameConfigurationCommand), nameof(DeleteConfigurationCommand))]
    public partial Configuration? SelectedConfiguration { get; set; }

    partial void OnSelectedConfigurationChanged(Configuration? oldValue, Configuration? newValue)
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

    [RelayCommand]
    private async Task OpenConfigurationAsync(Configuration configuration)
    {
        ConfigurationsService.SelectConfiguration(configuration);

        await _navigationService.NavigateToAsync(Routes.SelectedConfiguration);
    }

    [RelayCommand]
    private void ToggleSelection(Configuration configuration)
    {
        SelectedConfiguration = SelectedConfiguration == configuration ? null : configuration;
    }

    [RelayCommand]
    private async Task CreateConfigurationAsync()
    {
        var shellParameters = new Dictionary<string, object>();

        if (SelectedConfiguration is { } selected)
        {
            shellParameters[CreateConfigurationPopupViewModel.CopiedConfigurationParameter] = selected;
        }

        var popupResult = await _popupService
            .ShowPopupAsync<CreateConfigurationPopupViewModel, CreateConfigurationResult>(Shell.Current, shellParameters: shellParameters);

        if (popupResult.WasDismissedByTappingOutsideOfPopup || popupResult.Result is not { } result)
        {
            return;
        }

        if (result.Source == ConfigurationSource.Empty)
        {
            await ConfigurationsService.CreateNewConfigurationAsync(result.Name);

            return;
        }

        if (result.Source == ConfigurationSource.Copy)
        {
            if (result.CopiedConfiguration is { } copiedConfiguration)
            {
                await ConfigurationsService.CreateCopyAsync(result.Name, copiedConfiguration);
            }

            return;
        }

        if (result.Source == ConfigurationSource.File)
        {
            if (result.ImportedValues is { } importedValues)
            {
                await ConfigurationsService.CreateFromFileAsync(result.Name, importedValues);
            }

            return;
        }

        if (_deviceConnectionService.SelectedDevice?.Snapshot.LastDownload == null
            && !await _deviceConnectionService.DownloadAsync())
        {
            return;
        }

        if (_deviceConnectionService.SelectedDevice?.Snapshot is { } snapshot)
        {
            await ConfigurationsService.CreateFromDeviceAsync(result.Name, snapshot);
        }
    }

    [RelayCommand(CanExecute = nameof(IsConfigurationSelected))]
    private async Task RenameConfigurationAsync()
    {
        if (SelectedConfiguration is not { } configuration)
        {
            return;
        }

        var popupResult = await _popupService.ShowPopupAsync<RenameConfigurationPopupViewModel, string>(
            Shell.Current,
            shellParameters: new Dictionary<string, object>
            {
                [RenameConfigurationPopupViewModel.ConfigurationNameParameter] = configuration.Name
            });

        if (popupResult.WasDismissedByTappingOutsideOfPopup || popupResult.Result is not { } name)
        {
            return;
        }

        await ConfigurationsService.RenameConfigurationAsync(configuration, name);
    }

    [RelayCommand(CanExecute = nameof(IsConfigurationSelected))]
    private async Task DeleteConfigurationAsync()
    {
        if (SelectedConfiguration is not { } configuration)
        {
            return;
        }

        string configurationName = configuration.Name;

        var popupResult = await _popupService.ShowPopupAsync<ConfirmationPopupViewModel, bool>(
            Shell.Current,
            shellParameters: new Dictionary<string, object>
            {
                [ConfirmationPopupViewModel.TitleKeyParameter] = nameof(ConfigurationsPageSR.DeleteConfigurationTitle),
                [ConfirmationPopupViewModel.MessageKeyParameter] = nameof(ConfigurationsPageSR.DeleteConfigurationMessage),
                [ConfirmationPopupViewModel.MessageArgumentsParameter] = new object[] { configurationName },
                [ConfirmationPopupViewModel.ConfirmTextKeyParameter] = nameof(ConfigurationsPageSR.ConfigurationsDelete)
            });

        if (popupResult.WasDismissedByTappingOutsideOfPopup || popupResult.Result != true)
        {
            return;
        }

        await ConfigurationsService.DeleteConfigurationAsync(configuration);

        SelectedConfiguration = null;
    }

    private bool IsConfigurationSelected()
    {
        return SelectedConfiguration != null;
    }
}
