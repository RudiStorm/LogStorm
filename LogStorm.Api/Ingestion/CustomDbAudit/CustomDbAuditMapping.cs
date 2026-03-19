namespace LogAuditExplorer.App.Ingestion.CustomDbAudit;

public sealed class CustomDbAuditMapping
{
    public const string DefaultTimestampField = "timestamp";
    public const string DefaultDatabaseField = "database";
    public const string DefaultUserField = "user";
    public const string DefaultActionField = "action";
    public const string DefaultTableField = "table";
    public const string DefaultRowIdField = "row_id";
    public const string DefaultMessageField = "message";
    public const string DefaultTraceIdField = "trace_id";
    public const string DefaultSpanIdField = "span_id";

    /// <summary>
    /// Top-level JSON field for the event timestamp.
    /// </summary>
    public string TimestampField { get; set; } = DefaultTimestampField;

    /// <summary>
    /// Top-level JSON field for the database name.
    /// </summary>
    public string DatabaseField { get; set; } = DefaultDatabaseField;

    /// <summary>
    /// Top-level JSON field for the acting user or principal.
    /// </summary>
    public string UserField { get; set; } = DefaultUserField;

    /// <summary>
    /// Top-level JSON field for the action identifier.
    /// </summary>
    public string ActionField { get; set; } = DefaultActionField;

    /// <summary>
    /// Top-level JSON field for the table/object name.
    /// </summary>
    public string TableField { get; set; } = DefaultTableField;

    /// <summary>
    /// Top-level JSON field for the row identifier.
    /// </summary>
    public string RowIdField { get; set; } = DefaultRowIdField;

    /// <summary>
    /// Top-level JSON field for the message content.
    /// </summary>
    public string MessageField { get; set; } = DefaultMessageField;

    /// <summary>
    /// Top-level JSON field for the trace identifier.
    /// </summary>
    public string TraceIdField { get; set; } = DefaultTraceIdField;

    /// <summary>
    /// Top-level JSON field for the span identifier.
    /// </summary>
    public string SpanIdField { get; set; } = DefaultSpanIdField;

    public string ResolveTimestampField() => ResolveOrDefault(TimestampField, DefaultTimestampField);
    public string ResolveDatabaseField() => ResolveOrDefault(DatabaseField, DefaultDatabaseField);
    public string ResolveUserField() => ResolveOrDefault(UserField, DefaultUserField);
    public string ResolveActionField() => ResolveOrDefault(ActionField, DefaultActionField);
    public string ResolveTableField() => ResolveOrDefault(TableField, DefaultTableField);
    public string ResolveRowIdField() => ResolveOrDefault(RowIdField, DefaultRowIdField);
    public string ResolveMessageField() => ResolveOrDefault(MessageField, DefaultMessageField);
    public string ResolveTraceIdField() => ResolveOrDefault(TraceIdField, DefaultTraceIdField);
    public string ResolveSpanIdField() => ResolveOrDefault(SpanIdField, DefaultSpanIdField);

    private static string ResolveOrDefault(string? value, string fallback)
    {
        return string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
    }
}
