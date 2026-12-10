using DAC70Setup.Core.Interfaces;

namespace DAC70Setup.Data;

/// <summary>
/// Moves the configurations that v1.0.0 stored in SQLite to the repository on the first start after the update.
/// </summary>
public class SQLiteConfigurationMigration
{
    public const string MigratedExtension = ".migrated";

    private readonly string _databasePath;
    private readonly IConfigurationRepository _repository;

    public SQLiteConfigurationMigration(string databasePath, IConfigurationRepository repository)
    {
        _databasePath = databasePath;
        _repository = repository;
    }

    /// <summary>
    /// Renames the database afterwards, so it stays as a backup and is not migrated again. When the migration
    /// fails, the database keeps its name and the next start tries again.
    /// </summary>
    public async Task MigrateAsync()
    {
        if (!File.Exists(_databasePath))
        {
            return;
        }

        var configurations = await new SQLiteConfigurationRepository(_databasePath).GetAllAsync();

        foreach (var configuration in configurations)
        {
            await _repository.AddConfigurationAsync(configuration);
        }

        File.Move(_databasePath, _databasePath + MigratedExtension, overwrite: true);
    }
}
