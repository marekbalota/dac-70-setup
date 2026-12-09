using System.Diagnostics;
using DAC70Setup.Core.Interfaces;
using DAC70Setup.Core.Models.Definitions;
using DAC70Setup.Core.Models.Protocol;
using DAC70Setup.Core.Models.Values;
using DAC70Setup.Core.Protocol;

namespace DAC70Setup.HardwareTests;

/// <summary>
/// Every test puts back what it changed, also when it fails.
/// </summary>
public class SettingTests
{
    // Well under the read session's 3 s reply timeout, which every read would wait out if its acknowledgement shortcut broke
    private static readonly TimeSpan MaximumReadTime = TimeSpan.FromSeconds(1);

    public static IEnumerable<TheoryDataRow<string>> SettingNames =>
        Dac70SettingCatalog.All.Select(definition => new TheoryDataRow<string>(definition.Name));

    public static IEnumerable<TheoryDataRow<string>> DependentSettingNames =>
        Dac70SettingCatalog.All
            .Where(definition => definition.Dependency != null)
            .Select(definition => new TheoryDataRow<string>(definition.Name));

    // Position and Size only apply while their dependency holds its required option (DAC-70 manual, p. 13),
    // so that option is set first. They also need an input signal, and are skipped without one.
    [Theory]
    [MemberData(nameof(SettingNames))]
    public async Task WriteAndReadBack_ReadsTheWrittenValue(string name)
    {
        var definition = GetDefinition(name);
        await using var connection = await TestDevice.ConnectAsync(TestContext.Current.CancellationToken);
        var session = await Dac70ReadSession.CreateAsync(connection, TestContext.Current.CancellationToken);

        Dac70SettingValue? originalDependency = null;

        if (definition.Dependency is { } dependency)
        {
            originalDependency = await SelectOptionAsync(connection, session, dependency.RequiredSetting, dependency.RequiredOption);
        }

        try
        {
            if (definition.Dependency != null)
            {
                await SkipWithoutSignalAsync(session, definition);
            }

            var original = await ReadAsync(session, definition);

            try
            {
                var changed = CreateOtherValue(original);
                await connection.WriteReportAsync(changed.GetPayload(), TestContext.Current.CancellationToken);

                var readBack = await ReadAsync(session, definition);

                Assert.Equal(changed.DisplayValueText, readBack.DisplayValueText);
            }
            finally
            {
                await RestoreAsync(connection, original);
            }
        }
        finally
        {
            if (originalDependency != null)
            {
                await RestoreAsync(connection, originalDependency);
            }
        }
    }

    // Measured on firmware 0.1.4.0: Position and Size read the last value applied while their dependency was met.
    // The raw bytes are compared, as the factory Position 0, 0 is below the catalog's minimum.
    [Theory]
    [MemberData(nameof(DependentSettingNames))]
    public async Task Read_DependencyNotMet_ReadsTheLastAppliedValue(string name)
    {
        var definition = GetDefinition(name);
        var dependency = definition.Dependency;
        Assert.NotNull(dependency);
        var otherOption = dependency.RequiredSetting.Options.First(option => option != dependency.RequiredOption);

        await using var connection = await TestDevice.ConnectAsync(TestContext.Current.CancellationToken);
        var session = await Dac70ReadSession.CreateAsync(connection, TestContext.Current.CancellationToken);
        var originalDependency = await SelectOptionAsync(connection, session, dependency.RequiredSetting, dependency.RequiredOption);

        try
        {
            string applied = await ReadValueHexAsync(session, definition);
            await SelectOptionAsync(connection, session, dependency.RequiredSetting, otherOption);

            string readWithoutDependency = await ReadValueHexAsync(session, definition);

            Assert.Equal(applied, readWithoutDependency);
        }
        finally
        {
            await RestoreAsync(connection, originalDependency);
        }
    }

    // Reads what the app's download reads, in the same order
    [Fact]
    public async Task Download_EveryRead_IsAnsweredWellWithinTheReplyTimeout()
    {
        List<(string Name, byte[] Payload)> reads =
        [
            (Dac70InputSignal.Name, Dac70InputSignal.GetReadPayload()),
            (Dac70FirmwareVersion.Name, Dac70FirmwareVersion.GetReadPayload()),
            .. Dac70SettingCatalog.All
                .GroupBy(definition => (definition.Key.Type, definition.ReadRequestId))
                .Select(request => (request.First().Name, request.First().GetReadPayload()))
        ];

        await using var connection = await TestDevice.ConnectAsync(TestContext.Current.CancellationToken);
        var session = await Dac70ReadSession.CreateAsync(connection, TestContext.Current.CancellationToken);
        var problems = new List<string>();

        foreach (var (name, payload) in reads)
        {
            var stopwatch = Stopwatch.StartNew();
            byte[]? reply = await session.ReadAsync(payload, TestContext.Current.CancellationToken);
            stopwatch.Stop();

            TestContext.Current.TestOutputHelper?.WriteLine($"{name}: {stopwatch.ElapsedMilliseconds} ms");

            if (reply == null)
            {
                problems.Add($"{name}: no reply");
            }
            else if (stopwatch.Elapsed > MaximumReadTime)
            {
                problems.Add($"{name}: {stopwatch.ElapsedMilliseconds} ms");
            }
        }

        Assert.Empty(problems);
    }

    private static Dac70SettingDefinition GetDefinition(string name)
    {
        return Dac70SettingCatalog.All.Single(definition => definition.Name == name);
    }

    private static async Task<Dac70SettingValue> ReadAsync(Dac70ReadSession session, Dac70SettingDefinition definition)
    {
        byte[]? reply = await session.ReadAsync(definition.GetReadPayload(), TestContext.Current.CancellationToken);
        if (reply == null)
        {
            Assert.Fail($"The device did not answer the {definition.Name} read.");
        }

        var value = definition.CreateValueFromReadResponse(reply);
        if (value == null)
        {
            Assert.Fail($"The {definition.Name} reply holds no valid value: {Convert.ToHexString(reply, 0, 8)}");
        }

        return value;
    }

    // Only for 61 settings: their reply holds the value after the header, as many bytes as byte 5 of the read asks for
    private static async Task<string> ReadValueHexAsync(Dac70ReadSession session, Dac70SettingDefinition definition)
    {
        byte[] payload = definition.GetReadPayload();
        byte[]? reply = await session.ReadAsync(payload, TestContext.Current.CancellationToken);

        if (reply == null)
        {
            Assert.Fail($"The device did not answer the {definition.Name} read.");
        }

        return Convert.ToHexString(reply, 2, payload[5]);
    }

    // Without an input signal the device acknowledges Position and Size writes but drops them
    private static async Task SkipWithoutSignalAsync(Dac70ReadSession session, Dac70SettingDefinition definition)
    {
        byte[]? reply = await session.ReadAsync(Dac70InputSignal.GetReadPayload(), TestContext.Current.CancellationToken);

        if (reply == null || Dac70InputSignal.FromReadResponse(reply) is not { HasSignal: true })
        {
            Assert.Skip($"The DAC-70 has no input signal, and without one it drops {definition.Name} writes.");
        }
    }

    /// <returns>The value the setting had before.</returns>
    private static async Task<Dac70SettingValue> SelectOptionAsync(IDac70Connection connection, Dac70ReadSession session,
        EnumSettingDefinition definition, EnumOption option)
    {
        var original = await ReadAsync(session, definition);

        var value = (EnumSettingValue)definition.CreateValue();
        value.SelectedOption = option;
        await connection.WriteReportAsync(value.GetPayload(), TestContext.Current.CancellationToken);

        return original;
    }

    private static Task RestoreAsync(IDac70Connection connection, Dac70SettingValue original)
    {
        return connection.WriteReportAsync(original.GetPayload(), CancellationToken.None);
    }

    /// <summary>
    /// The next option, or each number one higher, wrapping around to the lowest allowed value.
    /// </summary>
    private static Dac70SettingValue CreateOtherValue(Dac70SettingValue original)
    {
        var value = original.Definition.CreateValue(original.GetValueBytes());

        switch (value)
        {
            case EnumSettingValue enumValue:
                var options = enumValue.Definition.Options;
                int index = options.ToList().IndexOf(enumValue.SelectedOption);
                enumValue.SelectedOption = options[(index + 1) % options.Count];
                break;
            case RangeSettingValue rangeValue:
                rangeValue.Value = (byte)GetNext(rangeValue.Value, rangeValue.Definition.Minimum, rangeValue.Definition.Maximum);
                break;
            case PositionSettingValue positionValue:
                positionValue.Horizontal = GetNext(positionValue.Horizontal,
                    positionValue.Definition.HorizontalMinimum, positionValue.Definition.HorizontalMaximum);
                positionValue.Vertical = GetNext(positionValue.Vertical,
                    positionValue.Definition.VerticalMinimum, positionValue.Definition.VerticalMaximum);
                break;
            case SizeSettingValue sizeValue:
                sizeValue.Horizontal = GetNext(sizeValue.Horizontal, sizeValue.Definition.Minimum, sizeValue.Definition.Maximum);
                sizeValue.Vertical = GetNext(sizeValue.Vertical, sizeValue.Definition.Minimum, sizeValue.Definition.Maximum);
                break;
            default:
                throw new UnreachableException($"No test value for {value.GetType().Name}.");
        }

        return value;
    }

    private static int GetNext(int value, int minimum, int maximum)
    {
        return value >= maximum ? minimum : value + 1;
    }
}