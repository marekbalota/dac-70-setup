using System.Globalization;
using DAC70Setup.Core.Interfaces;
using DAC70Setup.Core.Models;
using DAC70Setup.Core.Models.Definitions;
using DAC70Setup.Core.Models.Protocol;
using DAC70Setup.Core.Models.Values;
using DAC70Setup.Core.Serialization;

namespace DAC70Setup.Data;

/// <summary>
/// Stores each configuration in its own file named by its Id. The file is an export file with the name and the
/// creation date in leading comments, so it can be imported or given to the setup utility as it is.
/// </summary>
public class YamlConfigurationRepository : IConfigurationRepository
{
    private const string NamePrefix = "Name: ";
    private const string CreatedPrefix = "Created: ";
    private const string CreatedFormat = "o";

    private readonly string _folderPath;
    private readonly YamlConfigurationSerializer _serializer = new();
    private readonly SemaphoreSlim _lock = new(1, 1);

    public YamlConfigurationRepository(string folderPath)
    {
        _folderPath = folderPath;
    }

    /// <summary>
    /// Skips files that are not valid YAML, so one broken file does not hide the other configurations.
    /// </summary>
    public async Task<IReadOnlyList<ConfigurationDto>> GetAllAsync()
    {
        await _lock.WaitAsync();
        try
        {
            if (!Directory.Exists(_folderPath))
            {
                return [];
            }

            var configurations = new List<ConfigurationDto>();

            foreach (string path in Directory.EnumerateFiles(_folderPath, "*" + _serializer.FileExtension))
            {
                if (!Guid.TryParse(Path.GetFileNameWithoutExtension(path), out Guid id))
                {
                    continue;
                }

                try
                {
                    configurations.Add(await ReadAsync(id));
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
                {
                }
            }

            return configurations.OrderBy(configuration => configuration.Created)
                .ThenBy(configuration => configuration.Id)
                .ToList();
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task AddConfigurationAsync(ConfigurationDto configuration)
    {
        await _lock.WaitAsync();
        try
        {
            await WriteAsync(configuration);
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task DeleteConfigurationAsync(Guid id)
    {
        await _lock.WaitAsync();
        try
        {
            File.Delete(GetPath(id));
        }
        finally
        {
            _lock.Release();
        }
    }

    public Task RenameConfigurationAsync(Guid id, string name)
    {
        return UpdateAsync(id, configuration => configuration with { Name = name });
    }

    public Task UpsertSettingsAsync(Guid configId, IReadOnlyList<SettingDto> settings)
    {
        return UpdateAsync(configId, configuration =>
        {
            var keys = settings.Select(setting => setting.Key).ToHashSet();

            var merged = configuration.Settings
                .Where(setting => !keys.Contains(setting.Key))
                .Concat(settings)
                .ToList();

            return configuration with { Settings = merged };
        });
    }

    public Task DeleteSettingAsync(Guid configId, SettingKey key)
    {
        return UpdateAsync(configId, configuration => configuration with
        {
            Settings = configuration.Settings.Where(setting => setting.Key != key).ToList()
        });
    }

    private async Task UpdateAsync(Guid id, Func<ConfigurationDto, ConfigurationDto> update)
    {
        await _lock.WaitAsync();
        try
        {
            ConfigurationDto configuration = await ReadAsync(id);

            await WriteAsync(update(configuration));
        }
        finally
        {
            _lock.Release();
        }
    }

    // A file changed by hand can lose its header. Its settings are still shown, under the Id, which is also the file name.
    private async Task<ConfigurationDto> ReadAsync(Guid id)
    {
        string path = GetPath(id);
        using var stream = new MemoryStream(await File.ReadAllBytesAsync(path));

        string? name = null;
        DateTime? created = null;

        foreach (string comment in _serializer.ReadHeaderComments(stream))
        {
            if (comment.StartsWith(NamePrefix, StringComparison.Ordinal))
            {
                name = comment[NamePrefix.Length..];
            }
            else if (comment.StartsWith(CreatedPrefix, StringComparison.Ordinal)
                && DateTime.TryParseExact(comment[CreatedPrefix.Length..], CreatedFormat, CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind, out DateTime date))
            {
                created = date;
            }
        }

        stream.Position = 0;
        ConfigurationImport import = _serializer.Read(stream);

        var settings = import.Values
            .Select(value => new SettingDto(value.Definition.Key, value.GetValueBytes()))
            .ToList();

        return new ConfigurationDto(id,
            string.IsNullOrWhiteSpace(name) ? id.ToString() : name,
            created ?? File.GetLastWriteTime(path),
            settings);
    }

    // Writes a temporary file first, so a crash while writing does not leave a half-written configuration
    private async Task WriteAsync(ConfigurationDto configuration)
    {
        Directory.CreateDirectory(_folderPath);

        // A line break would split the name into two comments, and only the first is read back
        string[] headerComments =
        [
            NamePrefix + configuration.Name.ReplaceLineEndings(" "),
            CreatedPrefix + configuration.Created.ToString(CreatedFormat, CultureInfo.InvariantCulture)
        ];

        using var stream = new MemoryStream();
        _serializer.Write(stream, configuration.Settings.Select(CreateValue).OfType<Dac70SettingValue>().ToList(), headerComments);

        string path = GetPath(configuration.Id);
        string temporaryPath = path + ".tmp";

        await File.WriteAllBytesAsync(temporaryPath, stream.ToArray());
        File.Move(temporaryPath, path, overwrite: true);
    }

    // Settings this version does not know, or bytes it cannot read, cannot be written to the file
    private static Dac70SettingValue? CreateValue(SettingDto setting)
    {
        if (!Dac70SettingCatalog.TryGet(setting.Key, out Dac70SettingDefinition? definition))
        {
            return null;
        }

        try
        {
            return definition!.CreateValue(setting.ValueBytes);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private string GetPath(Guid id)
    {
        return Path.Combine(_folderPath, id + _serializer.FileExtension);
    }
}
