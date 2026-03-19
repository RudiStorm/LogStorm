using System.Text;
using LogAuditExplorer.App.UI.Models;

namespace LogAuditExplorer.App.UI.Services;

public sealed class QueryParser
{
    private static readonly HashSet<string> AllowedFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "env",
        "service",
        "kind",
        "action",
        "principal",
        "object",
        "traceId",
        "text"
    };

    public ParsedQuery Parse(string? query)
    {
        var filters = new List<ExplorerFilter>();
        var freeText = new List<string>();
        var errors = new List<string>();
        var tokens = new List<QueryToken>();

        if (string.IsNullOrWhiteSpace(query))
        {
            return new ParsedQuery(filters, freeText, errors, tokens);
        }

        var rawTokens = Tokenize(query, errors);
        foreach (var rawToken in rawTokens)
        {
            if (TryParseFilter(rawToken, out var filter, out var freeToken, out var error))
            {
                if (filter is not null)
                {
                    filters.Add(filter);
                    tokens.Add(new FilterToken(filter));
                }
                else if (!string.IsNullOrWhiteSpace(freeToken))
                {
                    freeText.Add(freeToken);
                    tokens.Add(new FreeTextToken(freeToken));
                }
            }

            if (!string.IsNullOrWhiteSpace(error))
            {
                errors.Add(error);
            }
        }

        return new ParsedQuery(filters, freeText, errors, tokens);
    }

    public string BuildQueryText(ParsedQuery parsed)
    {
        var parts = new List<string>();

        if (parsed.Tokens.Count > 0)
        {
            foreach (var token in parsed.Tokens)
            {
                parts.Add(token switch
                {
                    FilterToken filterToken => BuildFilterToken(filterToken.Filter),
                    FreeTextToken freeTextToken => QuoteIfNeeded(freeTextToken.Text),
                    _ => string.Empty
                });
            }
        }
        else
        {
            parts.AddRange(parsed.Filters.Select(BuildFilterToken));
            parts.AddRange(parsed.FreeText.Select(QuoteIfNeeded));
        }

        return string.Join(' ', parts.Where(part => !string.IsNullOrWhiteSpace(part)));
    }

    private static List<string> Tokenize(string query, List<string> errors)
    {
        var tokens = new List<string>();
        var builder = new StringBuilder();
        var inQuotes = false;
        var escapeNext = false;

        foreach (var character in query)
        {
            if (escapeNext)
            {
                builder.Append(character);
                escapeNext = false;
                continue;
            }

            if (character == '\\')
            {
                escapeNext = true;
                builder.Append(character);
                continue;
            }

            if (character == '"')
            {
                inQuotes = !inQuotes;
                builder.Append(character);
                continue;
            }

            if (char.IsWhiteSpace(character) && !inQuotes)
            {
                CommitToken(tokens, builder);
                continue;
            }

            builder.Append(character);
        }

        if (inQuotes)
        {
            errors.Add("Unmatched quote in query string.");
        }

        CommitToken(tokens, builder);
        return tokens;
    }

    private static void CommitToken(ICollection<string> tokens, StringBuilder builder)
    {
        if (builder.Length == 0)
        {
            return;
        }

        var token = builder.ToString();
        builder.Clear();
        if (!string.IsNullOrWhiteSpace(token))
        {
            tokens.Add(token);
        }
    }

    private static bool TryParseFilter(
        string rawToken,
        out ExplorerFilter? filter,
        out string? freeToken,
        out string? error)
    {
        filter = null;
        freeToken = null;
        error = null;

        if (string.IsNullOrWhiteSpace(rawToken))
        {
            return false;
        }

        var separatorIndex = rawToken.IndexOf(':');
        if (separatorIndex <= 0 || separatorIndex == rawToken.Length - 1)
        {
            freeToken = UnquoteIfNeeded(rawToken, out error);
            return true;
        }

        var field = rawToken[..separatorIndex];
        var valueToken = rawToken[(separatorIndex + 1)..];
        if (!AllowedFields.Contains(field))
        {
            freeToken = UnquoteIfNeeded(rawToken, out error);
            return true;
        }

        var value = UnquoteIfNeeded(valueToken, out var valueError, out var wasQuoted);
        if (string.IsNullOrWhiteSpace(value))
        {
            error = valueError ?? $"Empty value for field '{field}'.";
            freeToken = UnquoteIfNeeded(rawToken, out _);
            return true;
        }

        if (!string.IsNullOrWhiteSpace(valueError))
        {
            error = valueError;
        }

        filter = new ExplorerFilter(field, value, wasQuoted, "query");
        return true;
    }

    private static string BuildFilterToken(ExplorerFilter filter)
    {
        var value = filter.IsQuoted ? Quote(filter.Value) : QuoteIfNeeded(filter.Value);
        return $"{filter.Field}:{value}";
    }

    private static string QuoteIfNeeded(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        return value.Any(char.IsWhiteSpace) || value.Contains('"', StringComparison.Ordinal)
            ? Quote(value)
            : value;
    }

    private static string Quote(string value)
    {
        var escaped = value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal);
        return $"\"{escaped}\"";
    }

    private static string UnquoteIfNeeded(string value, out string? error)
        => UnquoteIfNeeded(value, out error, out _);

    private static string UnquoteIfNeeded(string value, out string? error, out bool wasQuoted)
    {
        error = null;
        wasQuoted = false;

        var trimmed = value.Trim();
        if (trimmed.Length >= 2 && trimmed.StartsWith('"') && trimmed.EndsWith('"'))
        {
            wasQuoted = true;
            var inner = trimmed[1..^1];
            return inner.Replace("\\\"", "\"", StringComparison.Ordinal)
                .Replace("\\\\", "\\", StringComparison.Ordinal);
        }

        if (trimmed.StartsWith('"') || trimmed.EndsWith('"'))
        {
            error = "Unmatched quote in token.";
        }

        return trimmed;
    }

    public sealed record ParsedQuery(
        List<ExplorerFilter> Filters,
        List<string> FreeText,
        List<string> Errors,
        List<QueryToken> Tokens);

    public abstract record QueryToken;

    public sealed record FilterToken(ExplorerFilter Filter) : QueryToken;

    public sealed record FreeTextToken(string Text) : QueryToken;
}
