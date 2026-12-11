using DAC70Setup.Core.Interfaces;
using DAC70Setup.Core.Models.Protocol;

namespace DAC70Setup.Core.Protocol;

/// <summary>
/// Communicates with the DAC-70 over single connection and keeps track of its last reply,
/// so that each request gets its own reply.
/// The device repeats its last reply and a reply does not name its request,
/// so every read is wrapped the way DAC-70 Center does it: <c>c0 ff fe</c> and <c>c0 ff ff</c>
/// around the <c>e0</c> reads, <c>61 ff 00 01 fe</c> and <c>61 ff 00 01 ff</c> around the others.
/// 61 writes get the same 61 wrappers; C0 and C1 writes are sent bare.
/// The device acknowledges every write, wrappers included, by overwriting bytes 2 and 3 of its reply:
/// with <c>AA C1</c> for a C1 write and with <c>AA C0</c> for any other.
/// The session waits for that acknowledgement before it sends the next report.
/// </summary>
public class Dac70Session
{
    // After an Aspect Ratio change the device acknowledges and answers only after 7.6 s
    public static readonly TimeSpan DefaultReplyTimeout = TimeSpan.FromSeconds(20);

    private const int ComparedReplyBytes = 8;

    private const byte C0ReadRequestType = 0xE0;
    private const byte WrapperOpen = 0xFE;
    private const byte WrapperClose = 0xFF;

    private readonly IDac70Connection _connection;
    private readonly TimeSpan _replyTimeout;

    private byte[]? _currentReply;

    private Dac70Session(IDac70Connection connection, TimeSpan replyTimeout)
    {
        _connection = connection;
        _replyTimeout = replyTimeout;
    }

    /// <summary>
    /// Creates a session that waits <see cref="DefaultReplyTimeout"/> for each reply.
    /// </summary>
    /// <exception cref="OperationCanceledException">The caller cancelled.</exception>
    /// <exception cref="IOException">Reading from the device failed.</exception>
    public static Task<Dac70Session> CreateAsync(IDac70Connection connection, CancellationToken cancellationToken)
    {
        return CreateAsync(connection, DefaultReplyTimeout, cancellationToken);
    }

    /// <param name="replyTimeout">How long to wait for each reply.</param>
    /// <exception cref="OperationCanceledException">The caller cancelled.</exception>
    /// <exception cref="IOException">Reading from the device failed.</exception>
    public static async Task<Dac70Session> CreateAsync(IDac70Connection connection, TimeSpan replyTimeout, CancellationToken cancellationToken)
    {
        var session = new Dac70Session(connection, replyTimeout);
        session._currentReply = await session.WaitForNewReplyAsync(cancellationToken);

        return session;
    }

    /// <summary>
    /// Sends the read request between the opening and the closing wrappers and returns its reply.
    /// </summary>
    /// <returns>The reply, or null when none arrived within the reply timeout.</returns>
    /// <exception cref="OperationCanceledException">The caller cancelled.</exception>
    /// <exception cref="IOException">Writing to or reading from the device failed.</exception>
    public async Task<byte[]?> ReadAsync(byte[] payload, CancellationToken cancellationToken)
    {
        byte[] closePayload = GetWrapperPayload(payload, WrapperClose);
        byte[]? reply;

        try
        {
            await SendAndWaitForAcknowledgementAsync(GetWrapperPayload(payload, WrapperOpen), cancellationToken);
            reply = await SendAndWaitForReplyAsync(payload, cancellationToken);
        }
        catch
        {
            await SendCloseAfterFailureAsync(closePayload);
            throw;
        }

        await SendAndWaitForAcknowledgementAsync(closePayload, cancellationToken);

        return reply;
    }

    /// <summary>
    /// Writes the payload. A 61 write goes between the opening and the closing wrappers;
    /// a C0 or C1 write is sent bare.
    /// </summary>
    /// <returns>
    /// False when an acknowledgement that would have changed the device's reply did not arrive within the reply timeout.
    /// The rest of a 61 write is then sent without waiting, so the write still ends with its closing wrapper.
    /// </returns>
    /// <exception cref="OperationCanceledException">The caller cancelled.</exception>
    /// <exception cref="IOException">Writing to or reading from the device failed.</exception>
    public async Task<bool> WriteAsync(byte[] payload, CancellationToken cancellationToken)
    {
        if (payload[2] != (byte)MessageType.S61)
        {
            return await SendAndWaitForAcknowledgementAsync(payload, cancellationToken);
        }

        byte[] closePayload = GetWrapperPayload(payload, WrapperClose);
        bool isAcknowledged;

        try
        {
            isAcknowledged = await SendAndWaitForAcknowledgementAsync(GetWrapperPayload(payload, WrapperOpen), cancellationToken);
            isAcknowledged = await ContinueWriteAsync(payload, isAcknowledged, cancellationToken);
        }
        catch
        {
            await SendCloseAfterFailureAsync(closePayload);
            throw;
        }

        return await ContinueWriteAsync(closePayload, isAcknowledged, cancellationToken);
    }

    private async Task<bool> SendAndWaitForAcknowledgementAsync(byte[] payload, CancellationToken cancellationToken)
    {
        byte acknowledgmentType = payload[2] == (byte)MessageType.C1 ? (byte)MessageType.C1 : (byte)MessageType.C0;

        if (_currentReply != null && IsAcknowledgement(_currentReply, acknowledgmentType))
        {
            // The device is repeating the same acknowledgement, a new one would look the same
            await _connection.WriteReportAsync(payload, cancellationToken);
            return true;
        }

        return await SendAndWaitForReplyAsync(payload, cancellationToken) != null;
    }

    // Sends the next report of a 61 write. Once an acknowledgement is missing the rest is sent without waiting,
    // so a device that does not answer costs one reply timeout instead of one for every report
    private async Task<bool> ContinueWriteAsync(byte[] payload, bool isAcknowledgedSoFar, CancellationToken cancellationToken)
    {
        if (isAcknowledgedSoFar)
        {
            return await SendAndWaitForAcknowledgementAsync(payload, cancellationToken);
        }

        await _connection.WriteReportAsync(payload, cancellationToken);

        return false;
    }

    private async Task SendCloseAfterFailureAsync(byte[] closePayload)
    {
        try
        {
            await _connection.WriteReportAsync(closePayload, CancellationToken.None);
        }
        catch (IOException)
        {
            // The exception is ignored as it is expected
        }
    }

    private async Task<byte[]?> SendAndWaitForReplyAsync(byte[] payload, CancellationToken cancellationToken)
    {
        await _connection.WriteReportAsync(payload, cancellationToken);

        var reply = await WaitForNewReplyAsync(cancellationToken);

        if (reply != null)
        {
            _currentReply = reply;
        }

        return reply;
    }

    private async Task<byte[]?> WaitForNewReplyAsync(CancellationToken cancellationToken)
    {
        using var replyCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        replyCancellation.CancelAfter(_replyTimeout);

        try
        {
            while (true)
            {
                var report = await _connection.ReadReportAsync(replyCancellation.Token);

                if (!IsSameReply(report, _currentReply))
                {
                    return report;
                }
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // The reply timeout exceeded
            return null;
        }
    }

    private static byte[] GetWrapperPayload(ReadOnlySpan<byte> request, byte mode)
    {
        var wrapper = new byte[Dac70UsbIdentity.ReportLength];
        wrapper[0] = 0x13;
        wrapper[1] = 0x3E;
        wrapper[3] = 0xFF;

        if (request[2] == C0ReadRequestType)
        {
            wrapper[2] = (byte)MessageType.C0;
            wrapper[4] = mode;
        }
        else
        {
            wrapper[2] = (byte)MessageType.S61;
            wrapper[5] = 0x01;
            wrapper[6] = mode;
        }

        return wrapper;
    }

    private static bool IsAcknowledgement(ReadOnlySpan<byte> reply, byte acknowledgmentType)
    {
        return reply[2] == 0xAA && reply[3] == acknowledgmentType;
    }

    private static bool IsSameReply(byte[]? first, byte[]? second)
    {
        return first != null && second != null
            && first.AsSpan(0, ComparedReplyBytes).SequenceEqual(second.AsSpan(0, ComparedReplyBytes));
    }
}
