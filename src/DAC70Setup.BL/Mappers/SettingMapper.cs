using DAC70Setup.Core.Models;
using DAC70Setup.Core.Models.Definitions;
using DAC70Setup.Core.Models.Values;

namespace DAC70Setup.BL.Mappers;

public class SettingMapper
{
    /// <returns>Null when the setting is not in the catalog or the stored bytes are not valid for it.</returns>
    public Dac70SettingValue? Map(SettingDto dto)
    {
        if (!Dac70SettingCatalog.TryGet(dto.Key, out Dac70SettingDefinition? definition))
        {
            return null;
        }

        try
        {
            return definition!.CreateValue(dto.ValueBytes);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    public SettingDto Map(Dac70SettingValue value)
    {
        return new SettingDto(value.Definition.Key, value.GetValueBytes());
    }
}
