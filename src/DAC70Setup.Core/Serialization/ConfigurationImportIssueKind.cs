namespace DAC70Setup.Core.Serialization;

public enum ConfigurationImportIssueKind
{
    UnknownSetting,
    InvalidValue,

    /// <summary>
    /// The file had only one half of a Position or Size, so the other half got its default.
    /// </summary>
    MissingValueFilled
}
