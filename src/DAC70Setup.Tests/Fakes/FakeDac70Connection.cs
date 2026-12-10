using DAC70Setup.Core.Interfaces;
using DAC70Setup.Core.Models.Protocol;

namespace DAC70Setup.Tests.Fakes;

/// <summary>
/// Behaves like the DAC-70: it repeats its last report, answers only the requests a test gave it replies for,
/// and acknowledges writes by writing <c>AA C0</c> or <c>AA C1</c> to bytes 2 and 3 of its latest report.
/// Pending reports come out in the order of their requests.
/// </summary>
public class FakeDac70Connection : IDac70Connection
{
    private readonly List<(byte[] Request, byte[] Reply)> _answers = [];
    private readonly Queue<byte[]> _pendingReports = [];

    private byte[] _lastReport;
    private int _staleReadsLeft;

    public FakeDac70Connection(byte[]? initialReport = null)
    {
        _lastReport = initialReport ?? Report.Create();
    }

    /// <summary>
    /// How many reads still return the previous report before each pending one comes out, like a device that is slow to answer.
    /// </summary>
    public int StaleReadsAfterRequest { get; set; }

    /// <summary>
    /// When false, only the wrappers are acknowledged, like a device whose acknowledgement does not come.
    /// </summary>
    public bool AcknowledgesWrites { get; set; } = true;

    public List<byte[]> WrittenReports { get; } = [];

    /// <summary>
    /// Runs before each write with the number of reports written so far,
    /// so a test can make that write fail or cancel the transfer.
    /// </summary>
    public Action<int>? BeforeWrite { get; set; }

    public void Answer(byte[] request, byte[] reply)
    {
        _answers.Add((request, reply));
    }

    public Task WriteReportAsync(ReadOnlyMemory<byte> report, CancellationToken cancellationToken)
    {
        BeforeWrite?.Invoke(WrittenReports.Count);
        cancellationToken.ThrowIfCancellationRequested();
        WrittenReports.Add(report.ToArray());

        var (_, reply) = _answers.FirstOrDefault(candidate => report.Span.SequenceEqual(candidate.Request));
        reply ??= GetAcknowledgement(report.Span);

        if (reply != null)
        {
            if (_pendingReports.Count == 0)
            {
                _staleReadsLeft = StaleReadsAfterRequest;
            }

            _pendingReports.Enqueue(reply);
        }

        return Task.CompletedTask;
    }

    public async Task<byte[]> ReadReportAsync(CancellationToken cancellationToken)
    {
        // Waits like a real read for the next report and throws when cancelled;
        // without it the session's read loop would spin and never notice its timeout
        await Task.Delay(1, cancellationToken);

        if (_pendingReports.Count > 0)
        {
            if (_staleReadsLeft > 0)
            {
                _staleReadsLeft--;
            }
            else
            {
                _lastReport = _pendingReports.Dequeue();
                _staleReadsLeft = StaleReadsAfterRequest;
            }
        }

        return _lastReport.ToArray();
    }

    public ValueTask DisposeAsync()
    {
        return ValueTask.CompletedTask;
    }

    // The acknowledgement overwrites only bytes 2 and 3 of the latest report
    private byte[]? GetAcknowledgement(ReadOnlySpan<byte> write)
    {
        byte type = write[2];
        bool isWrapper = type is (byte)MessageType.C0 or (byte)MessageType.S61 && write[3] == 0xFF;

        if (!isWrapper && !AcknowledgesWrites)
        {
            return null;
        }

        byte[] acknowledgement = (_pendingReports.Count > 0 ? _pendingReports.Last() : _lastReport).ToArray();
        acknowledgement[2] = 0xAA;
        acknowledgement[3] = type == (byte)MessageType.C1 ? (byte)MessageType.C1 : (byte)MessageType.C0;

        return acknowledgement;
    }
}