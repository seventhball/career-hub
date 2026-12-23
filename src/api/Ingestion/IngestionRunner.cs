using System.Collections.Concurrent;
using JobPilot.Api.Connectors;

namespace JobPilot.Api.Ingestion;

public record DeadLetter(string Source, string? Board, string? SourceId, string Reason, DateTimeOffset At);

public interface IDeadLetterQueue { void Add(DeadLetter d); IReadOnlyList<DeadLetter> Items { get; } }

/// In-memory DLQ. TODO(devops): SQS/BullMQ DLQ.
public sealed class InMemoryDeadLetterQueue : IDeadLetterQueue
{
    readonly ConcurrentQueue<DeadLetter> _q = new();
    public void Add(DeadLetter d) => _q.Enqueue(d);
    public IReadOnlyList<DeadLetter> Items => _q.ToArray();
}

public record RunSummary(string Source, string Board, int Created, int Merged, int Unchanged, int DeadLettered);

public sealed class IngestionRunner
{
    readonly IReadOnlyDictionary<string, IJobConnector> _connectors; readonly IListingStore _store; readonly IDeadLetterQueue _dlq; readonly TimeProvider _time;
    public IngestionRunner(IEnumerable<IJobConnector> connectors, IListingStore store, IDeadLetterQueue dlq, TimeProvider time)
    { _connectors = connectors.ToDictionary(c => c.Source, StringComparer.OrdinalIgnoreCase); _store = store; _dlq = dlq; _time = time; }

    /// A failed board fetch (after the connector's retries) or an unparseable job is dead-lettered; other jobs still ingest.
    public async Task<RunSummary> RunAsync(string source, BoardRef board, CancellationToken ct = default)
    {
        var now = _time.GetUtcNow();
        if (!_connectors.TryGetValue(source, out var c)) throw new ArgumentException($"Unknown source '{source}'.");
        FetchResult res;
        try { res = await c.FetchAsync(board, ct); }
        catch (ConnectorException ex)
        {
            _dlq.Add(new(source, board.BoardId, null, ex.Message, now));
            return new(source, board.BoardId, 0, 0, 0, 1);
        }
        int created = 0, merged = 0, same = 0;
        foreach (var j in res.Jobs)
            switch (_store.Upsert(j, now).Outcome)
            { case UpsertOutcome.Created: created++; break; case UpsertOutcome.Merged: merged++; break; default: same++; break; }
        foreach (var f in res.Failures) _dlq.Add(new(source, board.BoardId, f.SourceId, f.Reason, now));
        return new(source, board.BoardId, created, merged, same, res.Failures.Count);
    }
}
