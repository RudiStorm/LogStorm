using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using LogStorm.Api.Infrastructure.Storage;

namespace LogStorm.Api.Endpoints;

public static class HealthEndpoints
{
    public static IEndpointRouteBuilder MapHealthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var response = new HealthStatus("ok");

        endpoints.MapGet("/health", () => new { status = response.Status })
            .AllowAnonymous();

        endpoints.MapGet("/api/health", () => new { status = response.Status })
            .AllowAnonymous();

        endpoints.MapGet("/api/health/ingestion",
                async (IngestionHealthStore store, CancellationToken cancellationToken) =>
                    await store.GetAllAsync(cancellationToken))
            .AllowAnonymous();

        return endpoints;
    }
}

public sealed record HealthStatus(string Status);
