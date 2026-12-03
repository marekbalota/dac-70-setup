using System.Diagnostics;
using DAC70Setup.Core.Models.Protocol;
using DAC70Setup.Core.Models.Values;

namespace DAC70Setup.Core.Models.Definitions;

public abstract class Dac70SettingDefinition
{
    protected Dac70SettingDefinition(SettingKey key, PanelType panel, string name, byte[] template)
    {
        Key = key;
        Panel = panel;
        Name = name;
        Template = template;
    }

    public SettingKey Key { get; }

    public PanelType Panel { get; }

    public string PanelName => Panel switch
    {
        PanelType.Video => "Video",
        PanelType.ImageAdjust => "Image Adjust",
        PanelType.Audio => "Audio",
        PanelType.ProcAmp => "Proc Amp",
        PanelType.Setting => "Setting",
        _ => throw new UnreachableException()
    };

    public string Name { get; }

    public virtual SettingDependency? Dependency => null;

    /// <summary>
    /// Settings of the same type with the same read request id are read back with one request, like the Proc Amp settings.
    /// </summary>
    public virtual byte ReadRequestId => Key.Id;

    internal byte[] Template { get; }

    public abstract Dac70SettingValue CreateValue();

    /// <exception cref="ArgumentException">The bytes have the wrong length or hold a value the setting does not allow.</exception>
    public Dac70SettingValue CreateValue(ReadOnlySpan<byte> valueBytes)
    {
        Dac70SettingValue value = CreateValue();
        value.SetValueBytes(valueBytes);

        return value;
    }

    public byte[] GetReadPayload()
    {
        var payload = new byte[Dac70UsbIdentity.ReportLength];
        payload[0] = 0x13;
        payload[1] = 0x3E;

        if (Key.Type == MessageType.S61)
        {
            payload[2] = 0x62;
            payload[3] = ReadRequestId;
            payload[5] = Template[1];
        }
        else
        {
            payload[2] = (byte)((byte)Key.Type | 0x20);
            payload[4] = ReadRequestId;
        }

        return payload;
    }

    /// <returns>
    /// Null when the setting cannot be read back, the response is not a DAC-70 reply
    /// or it holds a value the setting does not allow.
    /// </returns>
    public Dac70SettingValue? CreateValueFromReadResponse(ReadOnlySpan<byte> response)
    {
        if (response.Length < Dac70UsbIdentity.ReportLength || response[0] != 0x13 || response[1] != 0x3E)
        {
            return null;
        }

        try
        {
            return CreateValue(GetValueBytesFromReadResponse(response));
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    protected abstract ReadOnlySpan<byte> GetValueBytesFromReadResponse(ReadOnlySpan<byte> response);

    protected ReadOnlySpan<byte> GetS61ValueBytesFromReadResponse(ReadOnlySpan<byte> response)
    {
        byte[] valueBytes = Template.ToArray();
        response.Slice(2, Template[1]).CopyTo(valueBytes.AsSpan(2));

        return valueBytes;
    }
}
