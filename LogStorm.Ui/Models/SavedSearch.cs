namespace LogAuditExplorer.App.UI.Models;

public sealed class SavedSearch
{
    public string Name { get; set; } = string.Empty;
    public Dictionary<string, string?> Query { get; set; } = new();
    public DateTimeOffset SavedAt { get; set; } = DateTimeOffset.UtcNow;
}
