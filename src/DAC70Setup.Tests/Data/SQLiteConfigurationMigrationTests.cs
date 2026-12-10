using DAC70Setup.Core.Models;
using DAC70Setup.Core.Models.Values;
using DAC70Setup.Data;
using DAC70Setup.Tests.Core.Serialization;
using SQLite;

namespace DAC70Setup.Tests.Data;

public class SQLiteConfigurationMigrationTests : IDisposable
{
    private readonly string _folderPath = Path.Combine(Path.GetTempPath(), $"dac70setup-tests-{Guid.NewGuid()}");
    private readonly string _databasePath;

    public SQLiteConfigurationMigrationTests()
    {
        Directory.CreateDirectory(_folderPath);
        _databasePath = Path.Combine(_folderPath, "dac70setup.db3");
    }

    [Fact]
    public async Task MigrateAsync_MovesEveryConfiguration()
    {
        var studio = new ConfigurationDto(Guid.NewGuid(), "Studio", new DateTime(2026, 1, 5, 9, 30, 0),
            ConfigurationFile.CreateEverySetting().Select(ToDto).ToList());
        var live = new ConfigurationDto(Guid.NewGuid(), "Live", new DateTime(2026, 2, 7, 18, 0, 0), []);
        await StoreInDatabaseAsync(studio, live);
        var repository = CreateRepository();

        await new SQLiteConfigurationMigration(_databasePath, repository).MigrateAsync();

        var migrated = await CreateRepository().GetAllAsync();
        Assert.Equal([Describe(studio), Describe(live)], migrated.Select(Describe));
    }

    // The database stays as a backup, and with its new name it is not migrated again
    [Fact]
    public async Task MigrateAsync_RenamesTheDatabase()
    {
        await StoreInDatabaseAsync(new ConfigurationDto(Guid.NewGuid(), "Studio", DateTime.Now, []));

        await new SQLiteConfigurationMigration(_databasePath, CreateRepository()).MigrateAsync();

        Assert.False(File.Exists(_databasePath));
        Assert.True(File.Exists(_databasePath + SQLiteConfigurationMigration.MigratedExtension));
    }

    [Fact]
    public async Task MigrateAsync_NoDatabase_ChangesNothing()
    {
        var repository = CreateRepository();
        await repository.AddConfigurationAsync(new ConfigurationDto(Guid.NewGuid(), "Studio", DateTime.Now, []));

        await new SQLiteConfigurationMigration(_databasePath, repository).MigrateAsync();

        Assert.Equal("Studio", Assert.Single(await CreateRepository().GetAllAsync()).Name);
        Assert.False(File.Exists(_databasePath + SQLiteConfigurationMigration.MigratedExtension));
    }

    private async Task StoreInDatabaseAsync(params ConfigurationDto[] configurations)
    {
        var database = new SQLiteConfigurationRepository(_databasePath);

        foreach (var configuration in configurations)
        {
            await database.AddConfigurationAsync(configuration);
        }

        await database.CloseAsync();
    }

    private YamlConfigurationRepository CreateRepository()
    {
        return new YamlConfigurationRepository(Path.Combine(_folderPath, "Configurations"));
    }

    private static SettingDto ToDto(Dac70SettingValue value)
    {
        return new SettingDto(value.Definition.Key, value.GetValueBytes());
    }

    private static string Describe(ConfigurationDto configuration)
    {
        IEnumerable<string> settings = configuration.Settings
            .OrderBy(setting => setting.Key.Type)
            .ThenBy(setting => setting.Key.Id)
            .Select(setting => $"{setting.Key}={Convert.ToHexString(setting.ValueBytes)}");

        return $"{configuration.Id} {configuration.Name} {configuration.Created:o} {string.Join(", ", settings)}";
    }

    public void Dispose()
    {
        SQLiteAsyncConnection.ResetPool();
        Directory.Delete(_folderPath, recursive: true);
    }
}
