using DAC70Setup.Core.Models.Values;

namespace DAC70Setup.BL.Services.Device;

/// <param name="DeviceValue">Null when the device's reply held no usable value.</param>
public record NotAppliedSetting(Dac70SettingValue SentValue, Dac70SettingValue? DeviceValue);
