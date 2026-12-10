using AsyncAwaitBestPractices;
using DAC70Setup.BL;
using DAC70Setup.BL.Features.Settings;
using DAC70Setup.BL.Services;
using DAC70Setup.BL.Services.Device;
using DAC70Setup.Data;

namespace DAC70Setup;

public partial class App : Application
{
    private readonly IServiceProvider _serviceProvider;

    private bool _servicesStarted;

    public App(IServiceProvider serviceProvider)
    {
        InitializeComponent();

        _serviceProvider = serviceProvider;

        UserAppTheme = AppThemePreference.Current;
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        var window = new MainWindow(_serviceProvider.GetRequiredService<AppShell>());

        // Android calls CreateWindow again when it recreates the activity, but the singleton services start once
        if (!_servicesStarted)
        {
            _servicesStarted = true;
            StartServices();
        }

        return window;
    }

    private void StartServices()
    {
        var deviceConnectionService = _serviceProvider.GetRequiredService<DeviceConnectionService>();

        InitializeConfigurationsAsync().SafeFireAndForget();
        deviceConnectionService.RefreshDevicesAsync().SafeFireAndForget();
    }

    // The configurations load even when the migration fails, it is tried again on the next start
    private async Task InitializeConfigurationsAsync()
    {
        try
        {
            await _serviceProvider.GetRequiredService<SQLiteConfigurationMigration>().MigrateAsync();
        }
        finally
        {
            await _serviceProvider.GetRequiredService<ConfigurationsService>().InitializeAsync();
        }
    }
}
