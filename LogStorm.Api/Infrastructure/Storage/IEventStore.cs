using LogAuditExplorer.App.Domain;

namespace LogStorm.Api.Infrastructure.Storage;

public interface IEventStore
{
    Task AddRangeAsync(IEnumerable<Event> events, CancellationToken cancellationToken);
    Task<PagedResult<Event>> QueryAsync(EventQuery query, CancellationToken cancellationToken);
    Task<TraceQueryResult> QueryTraceAsync(TraceQuery query, CancellationToken cancellationToken);
    Task<Event?> GetByIdAsync(Guid id, CancellationToken cancellationToken);
}
