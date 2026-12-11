using System.Diagnostics;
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
    // Well under the session's 20 s reply timeout, which every read would wait out if its acknowledgement shortcut broke
    private static readonly TimeSpan MaximumReadTime = TimeSpan.FromSeconds(1);

    // Position and Size are left out: the DAC-70 applies them only with an input signal on the right Input Source.
    public static IEnumerable<TheoryDataRow<string>> SettingNames =>
        Dac70SettingCatalog.All
            .Where(definition => definition.Dependency == null)
            .Select(definition => new TheoryDataRow<string>(definition.Name));

    [Theory]
    [MemberData(nameof(SettingNames))]
    public async Task WriteAndReadBack_ReadsTheWrittenValue(string name)
    {
        var definition = Dac70SettingCatalog.All.Single(definition => definition.Name == name);
        await using var connection = await TestDevice.ConnectAsync(TestContext.Current.CancellationToken);
        var session = await Dac70Session.CreateAsync(connection, TestContext.Current.CancellationToken);

        var original = await ReadAsync(session, definition);

        try
        {
            var changed = CreateOtherValue(original);
            Assert.True(await session.WriteAsync(changed.GetPayload(), TestContext.Current.CancellationToken));

            var readBack = await ReadAsync(session, definition);

            Assert.Equal(changed.DisplayValueText, readBack.DisplayValueText);
        }
        finally
        {
            await session.WriteAsync(original.GetPayload(), CancellationToken.None);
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
        var session = await Dac70Session.CreateAsync(connection, TestContext.Current.CancellationToken);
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

    private static async Task<Dac70SettingValue> ReadAsync(Dac70Session session, Dac70SettingDefinition definition)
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
                var range = rangeValue.Definition;
                rangeValue.Value = (byte)(rangeValue.Value >= range.Maximum ? range.Minimum : rangeValue.Value + 1);
                break;
            default:
                throw new UnreachableException($"No test value for {value.GetType().Name}.");
        }

        return value;
    }
}