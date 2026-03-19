using Microsoft.EntityFrameworkCore;

namespace LogStorm.Api.Infrastructure.Storage;

public sealed class IngestionHealthStore
{
    private readonly AppDbContext _dbContext;

    public IngestionHealthStore(AppDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task RecordSuccess(
        string source,
        long count,
        DateTimeOffset timestamp,
        CancellationToken cancellationToken = default)
    {
        var entity = await GetOrCreateAsync(source, cancellationToken);
        entity.LastSuccessAt = timestamp;
        entity.SuccessCount += count;

        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task RecordError(
        string source,
        DateTimeOffset timestamp,
        CancellationToken cancellationToken = default)
    {
        var entity = await GetOrCreateAsync(source, cancellationToken);
        entity.LastErrorAt = timestamp;
        entity.ErrorCount += 1;

        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<IngestionHealthStatus>> GetAllAsync(
        CancellationToken cancellationToken = default)
    {
        return await _dbContext.IngestionHealth
            .AsNoTracking()
            .OrderBy(entry => entry.Source)
            .Select(entry => new IngestionHealthStatus(
                entry.Source,
                entry.LastSuccessAt,
                entry.LastErrorAt,
                entry.SuccessCount,
                entry.ErrorCount))
            .ToListAsync(cancellationToken);
    }

    private async Task<IngestionHealthEntity> GetOrCreateAsync(string source, CancellationToken cancellationToken)
    {
        var entity = await _dbContext.IngestionHealth
            .SingleOrDefaultAsync(entry => entry.Source == source, cancellationToken);

        if (entity is null)
        {
            entity = new IngestionHealthEntity
            {
                Id = Guid.NewGuid(),
                Source = source
            };

            _dbContext.IngestionHealth.Add(entity);
        }

        return entity;
    }

    public sealed record IngestionHealthStatus(
        string Source,
        DateTimeOffset? LastSuccessAt,
        DateTimeOffset? LastErrorAt,
        long SuccessCount,
        long ErrorCount);
}
