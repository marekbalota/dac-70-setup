using System.Text;
using DAC70Setup.Core.Models.Definitions;
using DAC70Setup.Core.Models.Values;
using DAC70Setup.Core.Serialization;

namespace DAC70Setup.Tests.Core.Serialization;

public class YamlConfigurationSerializerTests
{
    private readonly YamlConfigurationSerializer _serializer = new();

    // Exported files are kept and shared, so any change to how they look has to be deliberate
    [Fact]
    public void Write_EverySetting_WritesExpectedFile()
    {
        const string expected = """
            Video:
              Input Source: SDI
              Aspect Ratio: Pan Scan 16:9
              HDMI Input EQ: HIGH
              Output Format: 720x576 50.00i
              HDMI Output Color: RGB 444
              Video Output Range: Full Range
              Edge Enhance: Max
              Enable 3G Level-B: Enable
            Image Adjust:
              Horizontal Position: 300
              Vertical Position: 50
              Horizontal Size: 90
              Vertical Size: 85
            Audio:
              Audio Mute: ON
              Audio Source: L/R Audio
              Audio Level: EBU(Europe)
            Proc Amp:
              Brightness: 202
              Contrast: 203
              Hue: 204
              Saturation: 205
            Setting:
              OSD Hide Mode: Enable
              DipSwitch 8(1) Mode: Pan Scan 16:9
              No Signal Mode: Disable Output

            """;

        string written = ConfigurationFile.Write(_serializer, ConfigurationFile.CreateEverySetting());

        Assert.Equal(expected.ReplaceLineEndings("\n"), written);
    }

    [Fact]
    public void Read_WrittenFile_ReturnsWrittenValues()
    {
        List<Dac70SettingValue> values = ConfigurationFile.CreateEverySetting();

        ConfigurationImport import = ConfigurationFile.Read(_serializer, ConfigurationFile.Write(_serializer, values));

        Assert.Empty(import.Issues);
        Assert.Equal(ConfigurationFile.Describe(values), ConfigurationFile.Describe(import.Values));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Video:\n  Input Source:\n")]
    [InlineData("Video:\n  Input Source: ~\n")]
    public void Read_NothingToImport_ReturnsNoValuesAndNoIssues(string yaml)
    {
        ConfigurationImport import = ConfigurationFile.Read(_serializer, yaml);

        Assert.Empty(import.Values);
        Assert.Empty(import.Issues);
    }

    [Theory]
    [InlineData("Video: [SDI")]
    [InlineData("- Video\n")]
    public void Read_InvalidFile_ThrowsInvalidDataException(string yaml)
    {
        Assert.Throws<InvalidDataException>(() => ConfigurationFile.Read(_serializer, yaml));
    }

    [Fact]
    public void Write_HeaderComments_WritesThemAboveThePanels()
    {
        const string expected = """
            # Name: Studio
            # Created: 2026-12-10T14:03:22.0000000+01:00
            Proc Amp:
              Brightness: 144

            """;
        var brightness = new RangeSettingValue(Catalog.Get<RangeSettingDefinition>("Brightness")) { Value = 0x90 };

        using var stream = new MemoryStream();
        _serializer.Write(stream, [brightness], ["Name: Studio", "Created: 2026-12-10T14:03:22.0000000+01:00"]);

        Assert.Equal(expected.ReplaceLineEndings("\n"), Encoding.UTF8.GetString(stream.ToArray()));
    }

    // A comment further down belongs to a panel, not to the file
    [Fact]
    public void ReadHeaderComments_ReturnsOnlyTheCommentsAboveThePanels()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(
            "# Name: Studio\n# Created: 2026-12-10T14:03:22.0000000+01:00\nVideo:\n  # Input\n  Input Source: SDI\n"));

        Assert.Equal(["Name: Studio", "Created: 2026-12-10T14:03:22.0000000+01:00"], _serializer.ReadHeaderComments(stream));
    }

    // Some editors save a byte order mark, which YamlDotNet would read as the start of a key
    [Fact]
    public void ReadHeaderComments_FileStartsWithByteOrderMark_ReturnsTheComments()
    {
        using var stream = new MemoryStream([.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes("# Name: Studio\nVideo:\n  Input Source: SDI\n")]);

        Assert.Equal(["Name: Studio"], _serializer.ReadHeaderComments(stream));
    }
}