using DAC70Setup.Core.Models;
using DAC70Setup.Core.Models.Protocol;
using SQLite;

namespace DAC70Setup.Data;

/// <summary>
/// Reads the configurations that v1.0.0 stored in SQLite, for <see cref="SQLiteConfigurationMigration"/>.
/// </summary>
public class SQLiteConfigurationRepository
{
    private readonly string _databasePath;

    public SQLiteConfigurationRepository(string databasePath)
    {
        _databasePath = databasePath;
    }

    /// <summary>
    /// Closes the database before returning, so the file can be moved.
    /// </summary>
    public async Task<IReadOnlyList<ConfigurationDto>> GetAllAsync()
    {
        var connection = new SQLiteAsyncConnection(_databasePath);

        try
        {
            await connection.CreateTableAsync<ConfigurationRow>();
            await connection.CreateTableAsync<SettingRow>();

            var configRows = new List<ConfigurationRow>();
            var settingRows = new List<SettingRow>();

            await connection.RunInTransactionAsync(transaction =>
            {
                configRows.AddRange(transaction.Table<ConfigurationRow>());
                settingRows.AddRange(transaction.Table<SettingRow>());
            });

            Dictionary<Guid, List<SettingDto>> settingsByConfig = configRows
                .ToDictionary(row => row.Id, _ => new List<SettingDto>());

            foreach (var row in settingRows)
            {
                if (settingsByConfig.TryGetValue(row.ConfigId, out List<SettingDto>? settings))
                {
                    var key = new SettingKey((MessageType)row.MessageType, row.SettingId);
                    settings.Add(new SettingDto(key, row.ValueBytes));
                }
            }

            return configRows
                .Select(row => new ConfigurationDto(row.Id, row.Name, row.Created, settingsByConfig[row.Id]))
                .ToList();
        }
        finally
        {
            await connection.CloseAsync();
        }
    }
}
