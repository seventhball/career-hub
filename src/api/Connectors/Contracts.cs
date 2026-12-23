namespace JobPilot.Api.Connectors;

public record BoardRef(string BoardId, string CompanyName);

public record NormalizedJob(
    string Source, string SourceId, string Company, string Title, string Location,
    string DescriptionRaw, DateTimeOffset PostedAt, string Url, bool IsDirectAts, string? PosterName = null);

public record JobFailure(string Source, string? SourceId, string Reason);

public record FetchResult(IReadOnlyList<NormalizedJob> Jobs, IReadOnlyList<JobFailure> Failures);

public interface IJobConnector
{
    string Source { get; }
    bool IsDirectAts { get; }
    Task<FetchResult> FetchAsync(BoardRef board, CancellationToken ct = default);
}

public class ConnectorException : Exception
{
    public int? StatusCode { get; }
    public ConnectorException(string message, int? status = null, Exception? inner = null) : base(message, inner) => StatusCode = status;
}
