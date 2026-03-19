namespace LogStorm.Api.Models;

public sealed record ExplorerFilter(string Field, string Value, bool IsQuoted, string Source);
