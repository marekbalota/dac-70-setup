using DAC70Setup.Core.Models.Definitions;
using DAC70Setup.Core.Models.Protocol;

namespace DAC70Setup.Core.Models.Values;

public abstract class Dac70SettingValue : NotifyPropertyChangedBase
{
    protected Dac70SettingValue(Dac70SettingDefinition definition)
    {
        Definition = definition;
    }

    public virtual Dac70SettingDefinition Definition { get; }

    public abstract string DisplayValueText { get; }

    public byte[] GetPayload()
    {
        var payload = new byte[Dac70UsbIdentity.ReportLength];
        payload[0] = 0x13;
        payload[1] = 0x3E;
        payload[2] = (byte)Definition.Key.Type;
        payload[3] = Definition.Key.Id;
        Span<byte> valueBytes = payload.AsSpan(4, Definition.Template.Length);
        Definition.Template.CopyTo(valueBytes);
        WriteValueBytes(valueBytes);

        return payload;
    }

    public byte[] GetValueBytes()
    {
        byte[] valueBytes = Definition.Template.ToArray();
        WriteValueBytes(valueBytes);

        return valueBytes;
    }

    /// <exception cref="ArgumentException">The bytes have the wrong length or hold a value the setting does not allow.</exception>
    public void SetValueBytes(ReadOnlySpan<byte> valueBytes)
    {
        if (valueBytes.Length != Definition.Template.Length)
        {
            throw new ArgumentException(
                $"Setting '{Definition.Name}' expects {Definition.Template.Length} value byte(s), got {valueBytes.Length}.",
                nameof(valueBytes));
        }

        SetValueBytesInt(valueBytes);
    }

    protected abstract void SetValueBytesInt(ReadOnlySpan<byte> valueBytes);

    protected abstract void WriteValueBytes(Span<byte> destination);
}
