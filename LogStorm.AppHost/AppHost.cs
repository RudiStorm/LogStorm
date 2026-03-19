using Aspire.Hosting;

var builder = DistributedApplication.CreateBuilder(args);

var timescaledb = builder
    .AddContainer("timescaledb", "timescale/timescaledb", "latest-pg17")
    .WithEnvironment("POSTGRES_DB", "telemetry")
    .WithEnvironment("POSTGRES_USER", "postgres")
    .WithEnvironment("POSTGRES_PASSWORD", "Y7#pQ2!mV9@tL4$zK8^nR3&xF6*eH1")
    .WithEnvironment("PGDATA", "/var/lib/postgresql/data/pgdata")
    .WithBindMount("./.data/timescaledb", "/var/lib/postgresql/data")
    .WithEndpoint(port: 5432, targetPort: 5432, name: "postgres", isExternal: true);

var telemetryConnection = builder.AddConnectionString(
    "telemetrydb",
    "Host=localhost;Port=5432;Database=telemetry;Username=postgres;Password=Y7#pQ2!mV9@tL4$zK8^nR3&xF6*eH1"
);

var api = builder.AddProject<Projects.LogStorm_Api>("api")
    .WithReference(telemetryConnection)
    .WaitFor(timescaledb);

builder.AddProject<Projects.LogStorm_Ui>("logstorm-ui").WaitFor(api);

builder.Build().Run();