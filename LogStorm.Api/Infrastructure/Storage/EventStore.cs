using System.Text.Json;
using LogStorm.Api.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;

namespace LogStorm.Api.Infrastructure.Storage;

public sealed class EventStore : IEventStore
{
    private readonly AppDbContext _dbContext;

    public EventStore(AppDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task AddRangeAsync(IEnumerable<Event> events, CancellationToken cancellationToken)
    {
        var ingestedAt = DateTimeOffset.UtcNow;
        foreach (var @event in events)
        {
            await _dbContext.Database.ExecuteSqlInterpolatedAsync($"""
INSERT INTO events ("Id", "Timestamp", "Kind", "Env", "Service", "Message", "PropsJson", "TraceId", "SpanId", "IngestedAt", "dedupe_key")
VALUES ({@event.Id}, {@event.Timestamp}, {@event.Kind}, {@event.Env}, {@event.Service}, {@event.Message}, {@event.PropsJson}::jsonb, {@event.TraceId}, {@event.SpanId}, {ingestedAt}, {@event.DedupeKey})
ON CONFLICT ("dedupe_key") DO NOTHING;
""", cancellationToken);
        }
    }

    public async Task<PagedResult<Event>> QueryAsync(EventQuery query, CancellationToken cancellationToken)
    {
        var filtered = _dbContext.Events
            .AsNoTracking()
            .Where(@event => @event.Timestamp >= query.From && @event.Timestamp <= query.To);

        if (!string.IsNullOrWhiteSpace(query.Env))
        {
            filtered = filtered.Where(@event => @event.Env == query.Env);
        }

        if (!string.IsNullOrWhiteSpace(query.Service))
        {
            filtered = filtered.Where(@event => @event.Service == query.Service);
        }

        if (!string.IsNullOrWhiteSpace(query.Kind))
        {
            filtered = filtered.Where(@event => @event.Kind == query.Kind);
        }

        if (!string.IsNullOrWhiteSpace(query.TraceId))
        {
            filtered = filtered.Where(@event => @event.TraceId == query.TraceId);
        }

        if (!string.IsNullOrWhiteSpace(query.Principal))
        {
            var json = BuildJsonFilter("server_principal_name", query.Principal);
            filtered = filtered.Where(@event => EF.Functions.JsonContains(@event.PropsJson, json));
        }

        if (!string.IsNullOrWhiteSpace(query.Action))
        {
            var json = BuildJsonFilter("action_id", query.Action);
            filtered = filtered.Where(@event => EF.Functions.JsonContains(@event.PropsJson, json));
        }

        if (!string.IsNullOrWhiteSpace(query.Object))
        {
            var json = BuildJsonFilter("object_name", query.Object);
            filtered = filtered.Where(@event => EF.Functions.JsonContains(@event.PropsJson, json));
        }

        if (!string.IsNullOrWhiteSpace(query.Text))
        {
            var pattern = $"%{query.Text}%";
            filtered = filtered.Where(@event =>
                EF.Functions.ILike(@event.Message, pattern));
        }

        var totalCount = await filtered.CountAsync(cancellationToken);

        var items = await filtered
            .OrderByDescending(@event => @event.Timestamp)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .Select(@event => new Event
            {
                Id = @event.Id,
                Timestamp = @event.Timestamp,
                Kind = @event.Kind,
                Env = @event.Env,
                Service = @event.Service,
                Message = @event.Message,
                PropsJson = @event.PropsJson,
                TraceId = @event.TraceId,
                SpanId = @event.SpanId,
                DedupeKey = @event.DedupeKey
            })
            .ToListAsync(cancellationToken);

        return new PagedResult<Event>
        {
            Items = items,
            TotalCount = totalCount,
            Page = query.Page,
            PageSize = query.PageSize
        };
    }

    public async Task<TraceQueryResult> QueryTraceAsync(TraceQuery query, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(query.TraceId))
        {
            return new TraceQueryResult
            {
                Items = Array.Empty<Event>(),
                TotalCount = 0,
                Page = query.Page,
                PageSize = query.PageSize,
                TraceId = query.TraceId,
                From = null,
                To = null
            };
        }

        var filtered = _dbContext.Events
            .AsNoTracking()
            .Where(@event => @event.TraceId == query.TraceId);

        var from = query.From;
        var to = query.To;

        if (!from.HasValue || !to.HasValue)
        {
            var minTimestamp = await filtered
                .Select(@event => (DateTimeOffset?)@event.Timestamp)
                .MinAsync(cancellationToken);

            if (!minTimestamp.HasValue)
            {
                return new TraceQueryResult
                {
                    Items = Array.Empty<Event>(),
                    TotalCount = 0,
                    Page = query.Page,
                    PageSize = query.PageSize,
                    TraceId = query.TraceId,
                    From = null,
                    To = null
                };
            }

            var maxTimestamp = await filtered
                .Select(@event => (DateTimeOffset?)@event.Timestamp)
                .MaxAsync(cancellationToken);

            from ??= minTimestamp;
            to ??= maxTimestamp;
        }

        filtered = filtered.Where(@event => @event.Timestamp >= from.Value && @event.Timestamp <= to.Value);

        var totalCount = await filtered.CountAsync(cancellationToken);

        var items = await filtered
            .OrderBy(@event => @event.Timestamp)
            .ThenBy(@event => @event.Id)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .Select(@event => new Event
            {
                Id = @event.Id,
                Timestamp = @event.Timestamp,
                Kind = @event.Kind,
                Env = @event.Env,
                Service = @event.Service,
                Message = @event.Message,
                PropsJson = @event.PropsJson,
                TraceId = @event.TraceId,
                SpanId = @event.SpanId,
                DedupeKey = @event.DedupeKey
            })
            .ToListAsync(cancellationToken);

        return new TraceQueryResult
        {
            Items = items,
            TotalCount = totalCount,
            Page = query.Page,
            PageSize = query.PageSize,
            TraceId = query.TraceId,
            From = from,
            To = to
        };
    }

    public async Task<Event?> GetByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        var entity = await _dbContext.Events
            .AsNoTracking()
            .FirstOrDefaultAsync(@event => @event.Id == id, cancellationToken);

        return entity is null
            ? null
            : new Event
            {
                Id = entity.Id,
                Timestamp = entity.Timestamp,
                Kind = entity.Kind,
                Env = entity.Env,
                Service = entity.Service,
                Message = entity.Message,
                PropsJson = entity.PropsJson,
                TraceId = entity.TraceId,
                SpanId = entity.SpanId,
                DedupeKey = entity.DedupeKey
            };
    }

    private static string BuildJsonFilter(string property, string value)
    {
        var payload = new Dictionary<string, string>
        {
            [property] = value
        };

        return JsonSerializer.Serialize(payload);
    }
}
