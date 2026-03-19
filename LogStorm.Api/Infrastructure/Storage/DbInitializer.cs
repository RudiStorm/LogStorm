using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace LogStorm.Api.Infrastructure.Storage;

public sealed class DbInitializer
{
    private readonly AppDbContext _dbContext;
    private readonly ILogger<DbInitializer> _logger;

    public DbInitializer(AppDbContext dbContext, ILogger<DbInitializer> logger)
    {
        _dbContext = dbContext;
        _logger = logger;
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var created = await _dbContext.Database.EnsureCreatedAsync(cancellationToken);

            if (created)
            {
                _logger.LogInformation("Postgres database created.");
            }
            else
            {
                _logger.LogInformation("Postgres database already exists.");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to initialize Postgres database.");
            throw;
        }
    }
}
