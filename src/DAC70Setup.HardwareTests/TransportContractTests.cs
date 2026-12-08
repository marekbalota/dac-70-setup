using DAC70Setup.Core.Interfaces;
using DAC70Setup.Core.Models;
using DAC70Setup.Core.Models.Protocol;
using DAC70Setup.Tests;

namespace DAC70Setup.HardwareTests;

public class TransportContractTests
{
    private static readonly TimeSpan ReplyTimeout = TimeSpan.FromSeconds(3);

    // One read of each wrapper kind: the e0 firmware read and the 62 input signal read
    public static TheoryDataRow<byte[], byte[], byte[]>[] WrappedReads =>
    [
        new(Report.Create(0x13, 0x3E, 0xC0, 0xFF, 0xFE), Dac70FirmwareVersion.GetReadPayload(),
            Report.Create(0x13, 0x3E, 0xC0, 0xFF, 0xFF)),
        new(Report.Create(0x13, 0x3E, 0x61, 0xFF, 0x00, 0x01, 0xFE), Dac70InputSignal.GetReadPayload(),
            Report.Create(0x13, 0x3E, 0x61, 0xFF, 0x00, 0x01, 0xFF))
    ];

    [Fact]
    public async Task ConnectAsync_UnknownDevice_ThrowsIOException()
    {
        await TestDevice.FindAsync(TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<IOException>(
            () => TestDevice.Transport.ConnectAsync(new Dac70Device("unknown"), TestContext.Current.CancellationToken));
    }

    // The reply from IDac70Connection should be 64 bytes long and start with the 13 3E header.
    [Fact]
    public async Task ReadReportAsync_AfterReadRequest_ReturnsWellFormedReport()
    {
        await using var connection = await TestDevice.ConnectAsync(TestContext.Current.CancellationToken);
        await connection.WriteReportAsync(Dac70FirmwareVersion.GetReadPayload(), TestContext.Current.CancellationToken);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(ReplyTimeout);
        byte[] reply = await connection.ReadReportAsync(timeout.Token);

        Assert.Equal(Dac70UsbIdentity.ReportLength, reply.Length);
        Assert.Equal("133E", Convert.ToHexString(reply, 0, 2));
    }

    // Connection does not ignore the cancellation from the passed in token.
    [Fact]
    public async Task ReadReportAsync_Cancelled_ThrowsOperationCanceledException()
    {
        await using var connection = await TestDevice.ConnectAsync(TestContext.Current.CancellationToken);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cancellation.CancelAfter(TimeSpan.FromMilliseconds(200));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            while (true)
            {
                await connection.ReadReportAsync(cancellation.Token);
            }
        });
    }

    // The device acknowledges opening and closing wrappers.
    [Theory]
    [MemberData(nameof(WrappedReads))]
    public async Task ReadWrapper_OpenAndClose_AreAcknowledged(byte[] open, byte[] request, byte[] close)
    {
        await using var connection = await TestDevice.ConnectAsync(TestContext.Current.CancellationToken);

        Assert.True(await RequestAsync(connection, Dac70FirmwareVersion.GetReadPayload(), isAcknowledgement: false),
            "The device did not answer the unwrapped firmware read.");
        Assert.True(await RequestAsync(connection, open, isAcknowledgement: true),
            "The device did not acknowledge the opening wrapper.");
        Assert.True(await RequestAsync(connection, request, isAcknowledgement: false),
            "The device did not answer the read request.");
        Assert.True(await RequestAsync(connection, close, isAcknowledgement: true),
            "The device did not acknowledge the closing wrapper.");
    }

    /// <returns>False when no reply of the expected kind arrived within the reply timeout.</returns>
    private static async Task<bool> RequestAsync(IDac70Connection connection, byte[] payload, bool isAcknowledgement)
    {
        await connection.WriteReportAsync(payload, TestContext.Current.CancellationToken);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(ReplyTimeout);

        try
        {
            while (true)
            {
                byte[] reply = await connection.ReadReportAsync(timeout.Token);

                if ((reply[2] == 0xAA && reply[3] == 0xC0) == isAcknowledgement)
                {
                    return true;
                }
            }
        }
        catch (OperationCanceledException) when (!TestContext.Current.CancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }
}