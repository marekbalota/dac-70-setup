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
/// The device acknowledges each wrapper by writing <c>AA C0</c> to bytes 2 and 3 of its reply.
/// </summary>
public class Dac70Session
{
    private const int ReplyTimeoutMilliseconds = 3000;
    private const int ComparedReplyBytes = 8;

    private const byte C0ReadRequestType = 0xE0;
    private const byte WrapperOpen = 0xFE;
    private const byte WrapperClose = 0xFF;

    private readonly IDac70Connection _connection;

    private byte[]? _currentReply;

    private Dac70Session(IDac70Connection connection)
    {
        _connection = connection;
    }

    /// <exception cref="OperationCanceledException">The caller cancelled.</exception>
    /// <exception cref="IOException">Reading from the device failed.</exception>
    public static async Task<Dac70Session> CreateAsync(IDac70Connection connection, CancellationToken cancellationToken)
    {
        var session = new Dac70Session(connection);
        session._currentReply = await session.ReadReplyAsync(cancellationToken);

        return session;
    }

    /// <summary>
    /// Sends the read request between the opening and the closing wrappers and returns its reply.
    /// </summary>
    /// <returns>The reply, or null when none arrived within 3 seconds.</returns>
    /// <exception cref="OperationCanceledException">The caller cancelled.</exception>
    /// <exception cref="IOException">Writing to or reading from the device failed.</exception>
    public async Task<byte[]?> ReadAsync(byte[] payload, CancellationToken cancellationToken)
    {
        byte[] closePayload = GetWrapperPayload(payload, WrapperClose);
        byte[]? reply;

        try
        {
            await WriteWrapperAsync(GetWrapperPayload(payload, WrapperOpen), cancellationToken);
            reply = await RequestAsync(payload, cancellationToken);
        }
        catch
        {
            await WriteCloseAfterFailureAsync(closePayload);
            throw;
        }

        await WriteWrapperAsync(closePayload, cancellationToken);

        return reply;
    }

    /// <summary>
    /// Writes the payload. A 61 write goes between the opening and the closing wrappers;
    /// a C0 or C1 write is sent bare.
    /// </summary>
    /// <exception cref="OperationCanceledException">The caller cancelled.</exception>
    /// <exception cref="IOException">Writing to the device failed.</exception>
    public async Task WriteAsync(byte[] payload, CancellationToken cancellationToken)
    {
        if (payload[2] != (byte)MessageType.S61)
        {
            await _connection.WriteReportAsync(payload, cancellationToken);
            return;
        }

        byte[] closePayload = GetWrapperPayload(payload, WrapperClose);

        try
        {
            await WriteWrapperAsync(GetWrapperPayload(payload, WrapperOpen), cancellationToken);
            await _connection.WriteReportAsync(payload, cancellationToken);
        }
        catch
        {
            await WriteCloseAfterFailureAsync(closePayload);
            throw;
        }

        await WriteWrapperAsync(closePayload, cancellationToken);
    }

    private async Task WriteWrapperAsync(byte[] payload, CancellationToken cancellationToken)
    {
        if (_currentReply != null && IsAcknowledgement(_currentReply))
        {
            // The device is repeating an acknowledgement, a new one would look the same
            await _connection.WriteReportAsync(payload, cancellationToken);
            return;
        }

        await RequestAsync(payload, cancellationToken);
    }

    private async Task WriteCloseAfterFailureAsync(byte[] closePayload)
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

    private async Task<byte[]?> RequestAsync(byte[] payload, CancellationToken cancellationToken)
    {
        await _connection.WriteReportAsync(payload, cancellationToken);

        var reply = await ReadReplyAsync(cancellationToken);

        if (reply != null)
        {
            _currentReply = reply;
        }

        return reply;
    }

    private async Task<byte[]?> ReadReplyAsync(CancellationToken cancellationToken)
    {
        using var replyCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        replyCancellation.CancelAfter(ReplyTimeoutMilliseconds);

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

    private static bool IsAcknowledgement(ReadOnlySpan<byte> reply)
    {
        return reply.Length == Dac70UsbIdentity.ReportLength && reply[0] == 0x13 && reply[1] == 0x3E && reply[2] == 0xAA && reply[3] == 0xC0;
    }

    private static bool IsSameReply(byte[]? first, byte[]? second)
    {
        return first != null && second != null
            && first.AsSpan(0, ComparedReplyBytes).SequenceEqual(second.AsSpan(0, ComparedReplyBytes));
    }
}
