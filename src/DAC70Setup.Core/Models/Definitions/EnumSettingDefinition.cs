using DAC70Setup.Core.Models.Protocol;
using DAC70Setup.Core.Models.Values;

namespace DAC70Setup.Core.Models.Definitions;

public sealed class EnumSettingDefinition : Dac70SettingDefinition
{
    public EnumSettingDefinition(SettingKey key, PanelType panel, string name, IReadOnlyList<EnumOption> options)
        : this(key, panel, name, options, template: new byte[1])
    {
    }

    public EnumSettingDefinition(SettingKey key, PanelType panel, string name, IReadOnlyList<EnumOption> options,
        byte[] template)
        : base(key, panel, name, template)
    {
        Options = options;
    }

    public IReadOnlyList<EnumOption> Options { get; }

    internal int ValueOffset => Key.Type == MessageType.S61 ? 2 : 0;

    public override Dac70SettingValue CreateValue()
    {
        return new EnumSettingValue(this);
    }

    protected override ReadOnlySpan<byte> GetValueBytesFromReadResponse(ReadOnlySpan<byte> response)
    {
        if (Key.Type == MessageType.S61)
        {
            return GetS61ValueBytesFromReadResponse(response);
        }

        return response.Slice(2, 1);
    }
}
