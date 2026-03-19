namespace LogStorm.Api.Infrastructure.Storage;

public sealed class StorageOptions
{
    public string Host { get; set; } = "localhost";
    public int Port { get; set; } = 5432;
    public string Database { get; set; } = "logaudit";
    public string User { get; set; } = "postgres";
    public string Password { get; set; } = "postgres";

    public string ToConnectionString()
        => $"Host={Host};Port={Port};Database={Database};Username={User};Password={Password};";
}
