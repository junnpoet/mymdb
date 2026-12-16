using System.Diagnostics.CodeAnalysis;

namespace MyMdb.Core.Parsing;

public static class ExternalUri
{
    public static bool TryParseHttp(string? raw, [NotNullWhen(true)] out Uri? uri)
    {
        uri = null;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var trimmed = raw.Trim();
        if (trimmed.Any(char.IsWhiteSpace) || trimmed.Contains('\\'))
        {
            return false;
        }

        string candidate;
        if (trimmed.Contains("://", StringComparison.Ordinal))
        {
            candidate = trimmed;
        }
        else if (trimmed.StartsWith("//", StringComparison.Ordinal))
        {
            candidate = $"https:{trimmed}";
        }
        else
        {
            if (trimmed.StartsWith('/'))
            {
                return false;
            }

            var slashIndex = trimmed.IndexOf('/');
            var colonIndex = trimmed.IndexOf(':');
            if (colonIndex >= 0 && (slashIndex < 0 || colonIndex < slashIndex))
            {
                return false;
            }

            candidate = $"https://{trimmed}";
        }

        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var parsed))
        {
            return false;
        }

        if (parsed.Scheme is not ("http" or "https"))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(parsed.Host) || !parsed.Host.Contains('.'))
        {
            return false;
        }

        uri = parsed;
        return true;
    }
}
