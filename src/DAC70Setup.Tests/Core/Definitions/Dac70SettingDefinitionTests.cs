using DAC70Setup.Core.Models.Definitions;
using DAC70Setup.Core.Models.Values;

namespace DAC70Setup.Tests.Core.Definitions;

public class Dac70SettingDefinitionTests
{
    // The read request sets bit 0x20 in the type and moves the setting id to byte 4
    [Theory]
    [InlineData("Input Source", 0xE0, 0x04)]
    [InlineData("Output Format", 0xE0, 0x02)]
    [InlineData("OSD Hide Mode", 0xE0, 0x15)]
    public void GetReadPayload_C0Setting_RequestsItsOwnId(string settingName, int readType, int requestId)
    {
        byte[] payload = Catalog.Get<Dac70SettingDefinition>(settingName).GetReadPayload();

        Assert.Equal(Report.Create(0x13, 0x3E, (byte)readType, 0x00, (byte)requestId), payload);
    }

    // One c1 reply carries all four Proc Amp values, so they share the request e1 00 00 that DAC-70 Center sends
    [Theory]
    [InlineData("Brightness")]
    [InlineData("Contrast")]
    [InlineData("Hue")]
    [InlineData("Saturation")]
    public void GetReadPayload_RangeSetting_SharesRequestId(string settingName)
    {
        byte[] payload = Catalog.Get<Dac70SettingDefinition>(settingName).GetReadPayload();

        Assert.Equal(Report.Create(0x13, 0x3E, 0xE1, 0x00, 0x00), payload);
    }

    [Fact]
    public void CreateValueFromReadResponse_C0Setting_ReadsOptionFromByte2()
    {
        var definition = Catalog.Get<EnumSettingDefinition>("Input Source");

        var value = definition.CreateValueFromReadResponse(Report.Create(0x13, 0x3E, 0x04));

        Assert.Equal("SDI", Assert.IsType<EnumSettingValue>(value).SelectedOption.Name);
    }

    [Theory]
    [InlineData("Brightness", 0x11)]
    [InlineData("Contrast", 0x22)]
    [InlineData("Hue", 0x33)]
    [InlineData("Saturation", 0x44)]
    public void CreateValueFromReadResponse_RangeSetting_ReadsByteAtItsId(string settingName, int expected)
    {
        var definition = Catalog.Get<RangeSettingDefinition>(settingName);
        byte[] response = Report.Create(0x13, 0x3E, 0x11, 0x22, 0x33, 0x44);

        var value = definition.CreateValueFromReadResponse(response);

        Assert.Equal(expected, Assert.IsType<RangeSettingValue>(value).Value);
    }

    // A 61 read request is 62 <id> 00 <data length>
    [Theory]
    [InlineData("DipSwitch 8(1) Mode", 0x17, 2)]
    [InlineData("Position", 0x11, 4)]
    [InlineData("Size", 0x12, 2)]
    public void GetReadPayload_S61Setting_RequestsItsIdAndDataLength(string settingName, int id, int dataLength)
    {
        byte[] payload = Catalog.Get<Dac70SettingDefinition>(settingName).GetReadPayload();

        Assert.Equal(Report.Create(0x13, 0x3E, 0x62, (byte)id, 0x00, (byte)dataLength), payload);
    }

    // The data starts at byte 2 and the bytes after it are not part of the setting
    [Theory]
    [InlineData("No Signal Mode", new byte[] { 0x01, 0x00, 0x01, 0x00, 0x10, 0x14, 0x00, 0x20 }, "Blue Screen")]
    [InlineData("Position", new byte[] { 0x00, 0xC0, 0x00, 0x29, 0x10, 0x14, 0x00, 0x20 }, "192, 41")]
    [InlineData("Size", new byte[] { 0x5F, 0x5F, 0x01, 0x00, 0x10, 0x14, 0x00, 0x20 }, "95, 95")]
    public void CreateValueFromReadResponse_S61Setting_ReadsDataFromResponse(string settingName, byte[] afterHeader, string expected)
    {
        var definition = Catalog.Get<Dac70SettingDefinition>(settingName);

        var value = definition.CreateValueFromReadResponse(Report.Create([0x13, 0x3E, .. afterHeader]));

        Assert.Equal(expected, value?.DisplayValueText);
    }

    [Fact]
    public void CreateValueFromReadResponse_S61Setting_GivesTheValueBytesFromTheReadResponse()
    {
        var definition = Catalog.Get<EnumSettingDefinition>("DipSwitch 8(1) Mode");

        var value = definition.CreateValueFromReadResponse(Report.Create(0x13, 0x3E, 0x06, 0x01));

        Assert.Equal(new byte[] { 0x00, 0x02, 0x06, 0x01, 0x00, 0x00 }, value?.GetValueBytes());
    }

    // The DAC-70 reports position 0, 0 unless the input source is VGA
    [Fact]
    public void CreateValueFromReadResponse_PositionOutOfRange_ReturnsNull()
    {
        var definition = Catalog.Get<PositionSettingDefinition>("Position");

        Assert.Null(definition.CreateValueFromReadResponse(Report.Create(0x13, 0x3E, 0x00, 0x00, 0x00, 0x00)));
    }

    [Fact]
    public void CreateValueFromReadResponse_WrongHeader_ReturnsNull()
    {
        var definition = Catalog.Get<EnumSettingDefinition>("Input Source");

        Assert.Null(definition.CreateValueFromReadResponse(Report.Create(0x13, 0x3F, 0x04)));
    }

    [Fact]
    public void CreateValueFromReadResponse_ShortReport_ReturnsNull()
    {
        var definition = Catalog.Get<EnumSettingDefinition>("Input Source");

        Assert.Null(definition.CreateValueFromReadResponse([0x13, 0x3E, 0x04]));
    }

    [Fact]
    public void CreateValueFromReadResponse_UnknownOption_ReturnsNull()
    {
        var definition = Catalog.Get<EnumSettingDefinition>("Input Source");

        Assert.Null(definition.CreateValueFromReadResponse(Report.Create(0x13, 0x3E, 0x03)));
    }
}