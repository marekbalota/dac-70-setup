namespace DAC70Setup.Core.Serialization;

/// <param name="Value">
/// The value from the file, null when it is a list or mapping instead of a single value,
/// or for <see cref="ConfigurationImportIssueKind.MissingValueFilled"/> the default that was filled in.
/// </param>
public record ConfigurationImportIssue(ConfigurationImportIssueKind Kind, string Panel, string Key, string? Value);
