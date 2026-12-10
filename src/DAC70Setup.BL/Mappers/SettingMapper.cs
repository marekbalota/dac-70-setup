using DAC70Setup.Core.Models;
using DAC70Setup.Core.Models.Definitions;
using DAC70Setup.Core.Models.Values;

namespace DAC70Setup.BL.Mappers;

public class SettingMapper
{
    public Dac70SettingValue Map(SettingDto dto)
    {
        return Dac70SettingCatalog.Get(dto.Key).CreateValue(dto.ValueBytes);
    }

    public SettingDto Map(Dac70SettingValue value)
    {
        return new SettingDto(value.Definition.Key, value.GetValueBytes());
    }
}
