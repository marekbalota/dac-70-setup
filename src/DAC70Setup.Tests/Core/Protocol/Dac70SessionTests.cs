using System.Diagnostics;
using DAC70Setup.Core.Models.Protocol;
using DAC70Setup.Core.Protocol;
using DAC70Setup.Tests.Fakes;

namespace DAC70Setup.Tests.Core.Protocol;

public class Dac70SessionTests
{
    private static readonly byte[] InputSourceRequest = Report.Create(0x13, 0x3E, 0xE0, 0x00, 0x04);
    private static readonly byte[] AudioSourceRequest = Report.Create(0x13, 0x3E, 0xE0, 0x00, 0x06);

    // For the tests that wait out the reply timeout
    private static readonly TimeSpan ShortReplyTimeout = TimeSpan.FromMilliseconds(200);

    private readonly FakeDac70Connection _connection = new();

    [Fact]
    public async Task ReadAsync_DeviceStillRepeatsPreviousReply_WaitsForTheAnswer()
    {
        byte[] answer = Report.Create(0x13, 0x3E, 0x01);
        _connection.Answer(InputSourceRequest, answer);
        _connection.StaleReadsAfterRequest = 3;
        var session = await Dac70Session.CreateAsync(_connection, TestContext.Current.CancellationToken);

        byte[]? reply = await session.ReadAsync(InputSourceRequest, TestContext.Current.CancellationToken);

        Assert.Equal(answer, reply);
    }

    // Both settings answer 01, so the second reply looks like the first unless the wrapper acknowledgement separates them
    [Fact]
    public async Task ReadAsync_AnswerEqualToPreviousReply_IsStillRecognised()
    {
        byte[] answer = Report.Create(0x13, 0x3E, 0x01);
        _connection.Answer(InputSourceRequest, answer);
        _connection.Answer(AudioSourceRequest, answer);
        var session = await Dac70Session.CreateAsync(_connection, TestContext.Current.CancellationToken);
        await session.ReadAsync(InputSourceRequest, TestContext.Current.CancellationToken);

        byte[]? reply = await session.ReadAsync(AudioSourceRequest, TestContext.Current.CancellationToken);

        Assert.Equal(answer, reply);
    }

    // As DAC-70 Center does it: e0 reads between c0 ff fe and c0 ff ff, the others between 61 ff 00 01 fe and 61 ff 00 01 ff
    [Theory]
    [InlineData(new byte[] { 0xE0, 0x00, 0x04 }, new byte[] { 0xC0, 0xFF, 0xFE }, new byte[] { 0xC0, 0xFF, 0xFF })]
    [InlineData(new byte[] { 0x62, 0x16, 0x00, 0x01 }, new byte[] { 0x61, 0xFF, 0x00, 0x01, 0xFE }, new byte[] { 0x61, 0xFF, 0x00, 0x01, 0xFF })]
    public async Task ReadAsync_AnyRequest_WritesOpenRequestClose(byte[] request, byte[] open, byte[] close)
    {
        byte[] requestReport = Report.Create([0x13, 0x3E, .. request]);
        _connection.Answer(requestReport, Report.Create(0x13, 0x3E, 0x01));
        var session = await Dac70Session.CreateAsync(_connection, TestContext.Current.CancellationToken);

        await session.ReadAsync(requestReport, TestContext.Current.CancellationToken);

        byte[][] expected = [Report.Create([0x13, 0x3E, .. open]), requestReport, Report.Create([0x13, 0x3E, .. close])];
        Assert.Equal(expected.Select(Convert.ToHexString), _connection.WrittenReports.Select(Convert.ToHexString));
    }

    // The fake never answers, so the read waits out the session's reply timeout
    [Fact]
    public async Task ReadAsync_NoAnswer_ReturnsNull()
    {
        var session = await Dac70Session.CreateAsync(_connection, ShortReplyTimeout, TestContext.Current.CancellationToken);

        byte[]? reply = await session.ReadAsync(InputSourceRequest, TestContext.Current.CancellationToken);

        Assert.Null(reply);
    }

    [Fact]
    public async Task ReadAsync_CancelledByCaller_ThrowsInsteadOfReturningNull()
    {
        var session = await Dac70Session.CreateAsync(_connection, TestContext.Current.CancellationToken);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cancellation.CancelAfter(TimeSpan.FromMilliseconds(100));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.ReadAsync(InputSourceRequest, cancellation.Token));
    }

    [Fact]
    public async Task ReadAsync_CancelledByCaller_StillWritesClose()
    {
        var session = await Dac70Session.CreateAsync(_connection, TestContext.Current.CancellationToken);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cancellation.CancelAfter(TimeSpan.FromMilliseconds(100));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.ReadAsync(InputSourceRequest, cancellation.Token));

        Assert.Equal(Report.Create(0x13, 0x3E, 0xC0, 0xFF, 0xFF), _connection.WrittenReports[^1]);
    }

    // As DAC-70 Center does it: every 61 write between 61 ff 00 01 fe and 61 ff 00 01 ff
    [Fact]
    public async Task WriteAsync_S61Write_IsWrappedLikeDac70Center()
    {
        byte[] write = Report.Create(0x13, 0x3E, 0x61, 0x16, 0x00, 0x01, 0x01);
        var session = await Dac70Session.CreateAsync(_connection, TestContext.Current.CancellationToken);

        await session.WriteAsync(write, TestContext.Current.CancellationToken);

        byte[][] expected = [Report.Create(0x13, 0x3E, 0x61, 0xFF, 0x00, 0x01, 0xFE), write, Report.Create(0x13, 0x3E, 0x61, 0xFF, 0x00, 0x01, 0xFF)];
        Assert.Equal(expected.Select(Convert.ToHexString), _connection.WrittenReports.Select(Convert.ToHexString));
    }

    [Theory]
    [InlineData(0xC0, 0x04, 0x02)]
    [InlineData(0xC1, 0x02, 0x7F)]
    public async Task WriteAsync_C0OrC1Write_IsSentBare(byte type, byte id, byte value)
    {
        byte[] write = Report.Create(0x13, 0x3E, type, id, value);
        var session = await Dac70Session.CreateAsync(_connection, TestContext.Current.CancellationToken);

        await session.WriteAsync(write, TestContext.Current.CancellationToken);

        Assert.Equal([Convert.ToHexString(write)], _connection.WrittenReports.Select(Convert.ToHexString));
    }

    // The device acknowledges the C1 write with AA C1 after the read request; without waiting for it the read takes it as the reply
    [Fact]
    public async Task WriteAsync_C1Write_TheNextReadGetsItsOwnReply()
    {
        byte[] procAmpRead = Report.Create(0x13, 0x3E, 0xE1, 0x00, 0x00);
        byte[] procAmpReply = Report.Create(0x13, 0x3E, 0x7F, 0x7B, 0x84, 0x8C, 0xAA, 0xE1);
        _connection.Answer(InputSourceRequest, Report.Create(0x13, 0x3E, 0x01));
        _connection.Answer(procAmpRead, procAmpReply);
        _connection.StaleReadsAfterRequest = 2;
        var session = await Dac70Session.CreateAsync(_connection, TestContext.Current.CancellationToken);
        await session.ReadAsync(InputSourceRequest, TestContext.Current.CancellationToken);

        Assert.True(await session.WriteAsync(Report.Create(0x13, 0x3E, 0xC1, 0x02, 0x7F), TestContext.Current.CancellationToken));
        byte[]? reply = await session.ReadAsync(procAmpRead, TestContext.Current.CancellationToken);

        Assert.Equal(procAmpReply, reply);
    }

    // The fake withholds the acknowledgement
    [Fact]
    public async Task WriteAsync_VisibleAcknowledgementMissing_ReturnsFalse()
    {
        _connection.AcknowledgesWrites = false;
        var session = await Dac70Session.CreateAsync(_connection, ShortReplyTimeout, TestContext.Current.CancellationToken);

        bool isAcknowledged = await session.WriteAsync(Report.Create(0x13, 0x3E, 0xC1, 0x02, 0x7F), TestContext.Current.CancellationToken);

        Assert.False(isAcknowledged);
    }

    // The device already repeats AA C0 after the read, so the acknowledgement of the C0 write would look the same
    [Fact]
    public async Task WriteAsync_C0WriteAfterRead_DoesNotWaitForTheInvisibleAcknowledgement()
    {
        _connection.AcknowledgesWrites = false;
        _connection.Answer(InputSourceRequest, Report.Create(0x13, 0x3E, 0x01));
        var session = await Dac70Session.CreateAsync(_connection, TestContext.Current.CancellationToken);
        await session.ReadAsync(InputSourceRequest, TestContext.Current.CancellationToken);

        var stopwatch = Stopwatch.StartNew();
        bool isAcknowledged = await session.WriteAsync(Report.Create(0x13, 0x3E, 0xC0, 0x04, 0x02), TestContext.Current.CancellationToken);
        stopwatch.Stop();

        Assert.True(isAcknowledged);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(1), $"The write took {stopwatch.ElapsedMilliseconds} ms.");
    }

    [Fact]
    public async Task WriteAsync_C1WriteWhileDeviceRepeatsAaC1_DoesNotWait()
    {
        var connection = new FakeDac70Connection(Report.Create(0x13, 0x3E, 0xAA, 0xC1)) { AcknowledgesWrites = false };
        var session = await Dac70Session.CreateAsync(connection, TestContext.Current.CancellationToken);

        var stopwatch = Stopwatch.StartNew();
        bool isAcknowledged = await session.WriteAsync(Report.Create(0x13, 0x3E, 0xC1, 0x02, 0x7F), TestContext.Current.CancellationToken);
        stopwatch.Stop();

        Assert.True(isAcknowledged);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(1), $"The write took {stopwatch.ElapsedMilliseconds} ms.");
    }
}