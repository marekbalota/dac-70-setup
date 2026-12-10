using DAC70Setup.Core.Models;
using DAC70Setup.Core.Models.Definitions;
using DAC70Setup.Core.Models.Protocol;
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

    // The database can hold a setting this version does not know, or bytes it cannot read
    [Theory]
    [InlineData(0x7F, new byte[] { 0x01 })]
    [InlineData(0x04, new byte[] { 0x01, 0x02 })]
    public async Task MigrateAsync_UnreadableSetting_IsLeftOut(int settingId, byte[] valueBytes)
    {
        var brightness = ToDto(new RangeSettingValue(Catalog.Get<RangeSettingDefinition>("Brightness")) { Value = 0x90 });
        var unreadable = new SettingDto(new SettingKey(MessageType.C0, (byte)settingId), valueBytes);
        var studio = new ConfigurationDto(Guid.NewGuid(), "Studio", new DateTime(2026, 1, 5, 9, 30, 0), [brightness, unreadable]);
        await StoreInDatabaseAsync(studio);

        await new SQLiteConfigurationMigration(_databasePath, CreateRepository()).MigrateAsync();

        var migrated = Assert.Single(await CreateRepository().GetAllAsync());
        Assert.Equal(Describe(studio with { Settings = [brightness] }), Describe(migrated));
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

    // The next start tries again
    [Fact]
    public async Task MigrateAsync_UnreadableDatabase_KeepsTheDatabase()
    {
        await File.WriteAllTextAsync(_databasePath, "not a database", TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<SQLiteException>(() => new SQLiteConfigurationMigration(_databasePath, CreateRepository()).MigrateAsync());

        Assert.True(File.Exists(_databasePath));
        Assert.Empty(await CreateRepository().GetAllAsync());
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

    // Writes the tables the way v1.0.0 did
    private async Task StoreInDatabaseAsync(params ConfigurationDto[] configurations)
    {
        var connection = new SQLiteAsyncConnection(_databasePath);
        await connection.CreateTableAsync<ConfigurationRow>();
        await connection.CreateTableAsync<SettingRow>();

        foreach (var configuration in configurations)
        {
            await connection.InsertAsync(new ConfigurationRow
            {
                Id = configuration.Id,
                Name = configuration.Name,
                Created = configuration.Created
            });

            foreach (var setting in configuration.Settings)
            {
                await connection.InsertAsync(new SettingRow
                {
                    ConfigId = configuration.Id,
                    MessageType = (byte)setting.Key.Type,
                    SettingId = setting.Key.Id,
                    ValueBytes = setting.ValueBytes
                });
            }
        }

        await connection.CloseAsync();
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
