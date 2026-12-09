using DAC70Setup.Core.Models.Protocol;
using DAC70Setup.Core.Protocol;

namespace DAC70Setup.HardwareTests;

/// <summary>
/// Run with --output Detailed to see what the device reported.
/// </summary>
public class DeviceInfoTests
{
    [Fact]
    public async Task FirmwareVersion_ReplyParses()
    {
        byte[] reply = await ReadAsync(Dac70FirmwareVersion.GetReadPayload());

        var version = Dac70FirmwareVersion.FromReadResponse(reply);

        Assert.NotNull(version);
        Assert.NotEqual(new Dac70FirmwareVersion(0, 0, 0, 0), version);
        TestContext.Current.TestOutputHelper?.WriteLine($"{Dac70FirmwareVersion.Name}: {version}");
    }

    // Best run with a real signal on the device's input, to compare the output with the source
    [Fact]
    public async Task InputSignal_ReplyParses()
    {
        byte[] reply = await ReadAsync(Dac70InputSignal.GetReadPayload());

        var signal = Dac70InputSignal.FromReadResponse(reply);

        Assert.NotNull(signal);
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"{Dac70InputSignal.Name}: {(signal.HasSignal ? signal.ToString() : "nothing connected")}");
    }

    private static async Task<byte[]> ReadAsync(byte[] payload)
    {
        await using var connection = await TestDevice.ConnectAsync(TestContext.Current.CancellationToken);
        var session = await Dac70ReadSession.CreateAsync(connection, TestContext.Current.CancellationToken);

        byte[]? reply = await session.ReadAsync(payload, TestContext.Current.CancellationToken);

        Assert.NotNull(reply);

        return reply;
    }
}