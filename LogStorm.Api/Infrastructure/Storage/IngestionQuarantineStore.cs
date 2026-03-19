using Microsoft.EntityFrameworkCore;

namespace LogStorm.Api.Infrastructure.Storage;

public sealed class IngestionQuarantineStore
{
    private readonly AppDbContext _dbContext;

    public IngestionQuarantineStore(AppDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task AddAsync(
        string source,
        string payload,
        string error,
        CancellationToken cancellationToken = default)
    {
        var entity = new IngestionQuarantineEntity
        {
            Id = Guid.NewGuid(),
            Source = source,
            Payload = payload,
            Error = error,
            Status = IngestionQuarantineStatus.Pending,
            Attempts = 0,
            CreatedAt = DateTimeOffset.UtcNow
        };

        _dbContext.IngestionQuarantine.Add(entity);
        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<IngestionQuarantineEntity>> GetPendingAsync(
        int limit,
        CancellationToken cancellationToken = default)
    {
        return await GetByStatusAsync(IngestionQuarantineStatus.Pending, limit, cancellationToken);
    }

    public async Task<IReadOnlyList<IngestionQuarantineEntity>> GetByStatusAsync(
        IngestionQuarantineStatus status,
        int limit,
        CancellationToken cancellationToken = default)
    {
        var cappedLimit = limit <= 0 ? 100 : limit;

        return await _dbContext.IngestionQuarantine
            .AsNoTracking()
            .Where(entry => entry.Status == status)
            .OrderBy(entry => entry.CreatedAt)
            .Take(cappedLimit)
            .ToListAsync(cancellationToken);
    }

    public async Task MarkSucceededAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var entity = await _dbContext.IngestionQuarantine
            .SingleOrDefaultAsync(entry => entry.Id == id, cancellationToken);

        if (entity is null)
        {
            return;
        }

        entity.Status = IngestionQuarantineStatus.Retried;
        entity.LastAttemptAt = DateTimeOffset.UtcNow;

        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task MarkFailedAsync(
        Guid id,
        string error,
        CancellationToken cancellationToken = default)
    {
        var entity = await _dbContext.IngestionQuarantine
            .SingleOrDefaultAsync(entry => entry.Id == id, cancellationToken);

        if (entity is null)
        {
            return;
        }

        entity.Status = IngestionQuarantineStatus.Failed;
        entity.Error = error;
        entity.LastAttemptAt = DateTimeOffset.UtcNow;

        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task IncrementAttemptsAsync(
        Guid id,
        DateTimeOffset timestamp,
        CancellationToken cancellationToken = default)
    {
        var entity = await _dbContext.IngestionQuarantine
            .SingleOrDefaultAsync(entry => entry.Id == id, cancellationToken);

        if (entity is null)
        {
            return;
        }

        entity.Attempts += 1;
        entity.LastAttemptAt = timestamp;
        entity.Status = IngestionQuarantineStatus.Pending;

        await _dbContext.SaveChangesAsync(cancellationToken);
    }
}
