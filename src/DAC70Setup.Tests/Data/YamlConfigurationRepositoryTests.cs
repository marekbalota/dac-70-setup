using System.Globalization;
using System.Text;
using DAC70Setup.Core.Models;
using DAC70Setup.Core.Models.Definitions;
using DAC70Setup.Core.Models.Protocol;
using DAC70Setup.Core.Models.Values;
using DAC70Setup.Core.Serialization;
using DAC70Setup.Data;
using DAC70Setup.Tests.Core.Serialization;

namespace DAC70Setup.Tests.Data;

public class YamlConfigurationRepositoryTests : IDisposable
{
    private readonly string _folderPath = Path.Combine(Path.GetTempPath(), $"dac70setup-tests-{Guid.NewGuid()}");
    private readonly RangeSettingDefinition _brightness = Catalog.Get<RangeSettingDefinition>("Brightness");
    private readonly RangeSettingDefinition _contrast = Catalog.Get<RangeSettingDefinition>("Contrast");
    private readonly DateTime _created = new DateTime(2026, 12, 10, 14, 3, 22, DateTimeKind.Local).AddTicks(1234567);

    [Fact]
    public async Task AddConfigurationAsync_EverySetting_IsReadBack()
    {
        var configuration = new ConfigurationDto(Guid.NewGuid(), "Studio", _created,
            ConfigurationFile.CreateEverySetting().Select(ToDto).ToList());

        await CreateRepository().AddConfigurationAsync(configuration);

        var stored = Assert.Single(await CreateRepository().GetAllAsync());
        Assert.Equal(configuration.Id, stored.Id);
        Assert.Equal("Studio", stored.Name);
        Assert.Equal(_created, stored.Created);
        Assert.Equal(Describe(configuration), Describe(stored));
    }

    // The stored file is an export file, so it can be imported or given to the setup utility as it is
    [Fact]
    public async Task AddConfigurationAsync_StoredFile_ImportsWithoutIssues()
    {
        var configuration = new ConfigurationDto(Guid.NewGuid(), "Studio", _created,
            ConfigurationFile.CreateEverySetting().Select(ToDto).ToList());

        await CreateRepository().AddConfigurationAsync(configuration);

        string text = await File.ReadAllTextAsync(Path.Combine(_folderPath, $"{configuration.Id}.yaml"),
            TestContext.Current.CancellationToken);
        var import = ConfigurationFile.Read(new YamlConfigurationSerializer(), text);
        Assert.Empty(import.Issues);
        Assert.Equal(configuration.Settings.Count, import.Values.Count);
    }

    [Fact]
    public async Task RenameConfigurationAsync_KeepsTheSettings()
    {
        var repository = CreateRepository();
        var configuration = await AddAsync(repository, "Studio", _created, CreateBrightness(0x90));

        await repository.RenameConfigurationAsync(configuration.Id, "Live");

        var stored = Assert.Single(await CreateRepository().GetAllAsync());
        Assert.Equal("Live", stored.Name);
        Assert.Equal(_created, stored.Created);
        Assert.Equal(Describe(configuration), Describe(stored));
    }

    [Fact]
    public async Task DeleteConfigurationAsync_RemovesOnlyThatConfiguration()
    {
        var repository = CreateRepository();
        var studio = await AddAsync(repository, "Studio", _created);
        await AddAsync(repository, "Live", _created.AddMinutes(1));

        await repository.DeleteConfigurationAsync(studio.Id);

        Assert.Equal("Live", Assert.Single(await CreateRepository().GetAllAsync()).Name);
    }

    [Fact]
    public async Task UpsertSettingsAsync_ReplacesStoredAndAddsNewSettings()
    {
        var repository = CreateRepository();
        var configuration = await AddAsync(repository, "Studio", _created, CreateBrightness(0x90));

        await repository.UpsertSettingsAsync(configuration.Id, [CreateBrightness(0x10), CreateContrast(0x20)]);

        var stored = Assert.Single(await CreateRepository().GetAllAsync());
        Dictionary<SettingKey, string> expected = new() { [_brightness.Key] = "10", [_contrast.Key] = "20" };
        Assert.Equal(expected, Describe(stored));
    }

    [Fact]
    public async Task DeleteSettingAsync_RemovesOnlyThatSetting()
    {
        var repository = CreateRepository();
        var configuration = await AddAsync(repository, "Studio", _created, CreateBrightness(0x90), CreateContrast(0x20));

        await repository.DeleteSettingAsync(configuration.Id, _brightness.Key);

        var stored = Assert.Single(await CreateRepository().GetAllAsync());
        Assert.Equal(_contrast.Key, Assert.Single(stored.Settings).Key);
    }

    [Fact]
    public async Task GetAllAsync_OrdersByCreationDate()
    {
        var repository = CreateRepository();
        await AddAsync(repository, "Newest", _created.AddDays(2));
        await AddAsync(repository, "Oldest", _created);
        await AddAsync(repository, "Middle", _created.AddDays(1));

        var stored = await CreateRepository().GetAllAsync();

        Assert.Equal(["Oldest", "Middle", "Newest"], stored.Select(configuration => configuration.Name));
    }

    [Fact]
    public async Task GetAllAsync_NoFolder_ReturnsNothing()
    {
        Assert.Empty(await CreateRepository().GetAllAsync());
    }

    [Fact]
    public async Task GetAllAsync_InvalidYaml_IsSkipped()
    {
        var repository = CreateRepository();
        await AddAsync(repository, "Studio", _created);
        await File.WriteAllTextAsync(Path.Combine(_folderPath, $"{Guid.NewGuid()}.yaml"),
            "# Name: Broken\n# Created: 2026-12-10T14:03:22.0000000+01:00\nVideo: [\n", TestContext.Current.CancellationToken);

        Assert.Equal("Studio", Assert.Single(await CreateRepository().GetAllAsync()).Name);
    }

    // A missing name falls back to the Id and a missing creation date to the time the file was last written
    [Theory]
    [InlineData("", null, null)]
    [InlineData("# Name: Studio\n", "Studio", null)]
    [InlineData("# Name: Studio\n# Created: yesterday\n", "Studio", null)]
    [InlineData("# Created: 2026-12-10T14:03:22.0000000+01:00\n", null, "2026-12-10T14:03:22.0000000+01:00")]
    public async Task GetAllAsync_MissingHeaderValue_IsFilledIn(string header, string? expectedName, string? expectedCreated)
    {
        var id = Guid.NewGuid();
        string path = Path.Combine(_folderPath, $"{id}.yaml");
        var lastWriteTime = new DateTime(2025, 3, 4, 5, 6, 7, DateTimeKind.Local);
        Directory.CreateDirectory(_folderPath);
        await File.WriteAllTextAsync(path, header + "Video:\n  Input Source: SDI\n", TestContext.Current.CancellationToken);
        File.SetLastWriteTime(path, lastWriteTime);

        var stored = Assert.Single(await CreateRepository().GetAllAsync());

        Assert.Equal(expectedName ?? id.ToString(), stored.Name);
        Assert.Equal(expectedCreated == null
            ? lastWriteTime
            : DateTime.Parse(expectedCreated, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind), stored.Created);
        Assert.Single(stored.Settings);
    }

    [Fact]
    public async Task RenameConfigurationAsync_FileWithoutHeader_StoresTheHeader()
    {
        var id = Guid.NewGuid();
        string path = Path.Combine(_folderPath, $"{id}.yaml");
        var lastWriteTime = new DateTime(2025, 3, 4, 5, 6, 7, DateTimeKind.Local);
        Directory.CreateDirectory(_folderPath);
        await File.WriteAllTextAsync(path, "Video:\n  Input Source: SDI\n", TestContext.Current.CancellationToken);
        File.SetLastWriteTime(path, lastWriteTime);

        await CreateRepository().RenameConfigurationAsync(id, "Studio");

        var stored = Assert.Single(await CreateRepository().GetAllAsync());
        Assert.Equal("Studio", stored.Name);
        Assert.Equal(lastWriteTime, stored.Created);
        Assert.Single(stored.Settings);
    }

    // Some editors save a byte order mark when the file is changed by hand
    [Fact]
    public async Task GetAllAsync_FileStartsWithByteOrderMark_IsRead()
    {
        var configuration = await AddAsync(CreateRepository(), "Studio", _created, CreateBrightness(0x90));
        string path = Path.Combine(_folderPath, $"{configuration.Id}.yaml");
        byte[] content = await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken);
        await File.WriteAllBytesAsync(path, [.. Encoding.UTF8.Preamble, .. content], TestContext.Current.CancellationToken);

        var stored = Assert.Single(await CreateRepository().GetAllAsync());
        Assert.Equal("Studio", stored.Name);
        Assert.Equal(Describe(configuration), Describe(stored));
    }

    private YamlConfigurationRepository CreateRepository()
    {
        return new YamlConfigurationRepository(_folderPath);
    }

    private static async Task<ConfigurationDto> AddAsync(YamlConfigurationRepository repository, string name, DateTime created,
        params SettingDto[] settings)
    {
        var configuration = new ConfigurationDto(Guid.NewGuid(), name, created, settings);
        await repository.AddConfigurationAsync(configuration);

        return configuration;
    }

    private SettingDto CreateBrightness(byte value)
    {
        return ToDto(new RangeSettingValue(_brightness) { Value = value });
    }

    private SettingDto CreateContrast(byte value)
    {
        return ToDto(new RangeSettingValue(_contrast) { Value = value });
    }

    private static SettingDto ToDto(Dac70SettingValue value)
    {
        return new SettingDto(value.Definition.Key, value.GetValueBytes());
    }

    private static Dictionary<SettingKey, string> Describe(ConfigurationDto configuration)
    {
        return configuration.Settings.ToDictionary(setting => setting.Key, setting => Convert.ToHexString(setting.ValueBytes));
    }

    public void Dispose()
    {
        if (Directory.Exists(_folderPath))
        {
            Directory.Delete(_folderPath, recursive: true);
        }
    }
}
