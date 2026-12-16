using System.Globalization;
using System.Text;

namespace MyMdb.Core.Parsing;

public static class EmdbWatchedPatcher
{
    private const char RecordSeparator = '\u001e';
    private const int FlagsPartIndex = 9;
    private const int IdPartIndex = 14;
    private const int DateLastWatchedPartIndex = 8;

    public static byte[] PatchWatchedStatus(
        byte[] originalBytes,
        int entryId,
        bool watched,
        DateOnly watchedDate)
    {
        ArgumentNullException.ThrowIfNull(originalBytes);

        var hasBom = originalBytes.Length >= 2 && originalBytes[0] == 0xFF && originalBytes[1] == 0xFE;
        var text = hasBom
            ? Encoding.Unicode.GetString(originalBytes, 2, originalBytes.Length - 2)
            : Encoding.Unicode.GetString(originalBytes);

        var (yearSpan, genresSpan) = FindMovieFieldSpans(text, entryId);

        var rawYear = text.Substring(yearSpan.Start, yearSpan.Length);
        var rawGenres = text.Substring(genresSpan.Start, genresSpan.Length);

        var patchedYear = PatchYearFlags(rawYear, watched);
        var patchedGenres = PatchGenresLastWatched(rawGenres, watched, watchedDate);

        // Apply replacements from right to left so earlier offsets remain valid.
        var patchedText = yearSpan.Start > genresSpan.Start
            ? ReplaceSlice(ReplaceSlice(text, yearSpan, patchedYear), genresSpan, patchedGenres)
            : ReplaceSlice(ReplaceSlice(text, genresSpan, patchedGenres), yearSpan, patchedYear);

        var bodyBytes = Encoding.Unicode.GetBytes(patchedText);
        var resultBytes = new byte[2 + bodyBytes.Length];
        resultBytes[0] = 0xFF;
        resultBytes[1] = 0xFE;
        Buffer.BlockCopy(bodyBytes, 0, resultBytes, 2, bodyBytes.Length);

        // Self-verify round-trip integrity before returning bytes to any caller or upload pipeline.
        var verifiedCatalog = new EmdbParser().Parse(new MemoryStream(resultBytes, writable: false));
        var verifiedEntry = verifiedCatalog.Entries.FirstOrDefault(e => e.Id == entryId)
            ?? throw new InvalidDataException($"Post-patch verification failed: entry id {entryId} missing.");

        var isWatchedAfter = verifiedEntry.SeenCount > 0;
        if (isWatchedAfter != watched)
        {
            throw new InvalidDataException(
                $"Post-patch verification failed: expected watched={watched} for entry {entryId}, got SeenCount={verifiedEntry.SeenCount}.");
        }

        if (watched && verifiedEntry.DateLastWatched != watchedDate)
        {
            throw new InvalidDataException(
                $"Post-patch verification failed: expected DateLastWatched={watchedDate} for entry {entryId}, got {verifiedEntry.DateLastWatched}.");
        }

        if (!watched && verifiedEntry.DateLastWatched is not null)
        {
            throw new InvalidDataException(
                $"Post-patch verification failed: expected DateLastWatched=null for entry {entryId}, got {verifiedEntry.DateLastWatched}.");
        }

        return resultBytes;
    }

    private static string PatchYearFlags(string rawYear, bool watched)
    {
        var parts = rawYear.Split(RecordSeparator);
        if (parts.Length <= IdPartIndex)
        {
            throw new InvalidDataException($"Unexpected EMDB 'year' field format (only {parts.Length} parts).");
        }

        var existingFlags = int.TryParse(parts[FlagsPartIndex], NumberStyles.Integer, CultureInfo.InvariantCulture, out var f)
            ? f
            : 0;
        var lowBits = existingFlags & 0xFF;
        var newSeenCount = watched ? Math.Max(1, existingFlags >> 8) : 0;
        var newFlags = (newSeenCount << 8) | lowBits;

        parts[FlagsPartIndex] = newFlags.ToString(CultureInfo.InvariantCulture);
        return string.Join(RecordSeparator, parts);
    }

    private static string PatchGenresLastWatched(string rawGenres, bool watched, DateOnly watchedDate)
    {
        var parts = rawGenres.Split(RecordSeparator);
        if (parts.Length <= DateLastWatchedPartIndex)
        {
            throw new InvalidDataException($"Unexpected EMDB 'genres' field format (only {parts.Length} parts).");
        }

        parts[DateLastWatchedPartIndex] = watched
            ? watchedDate.ToString("yyyyMMdd", CultureInfo.InvariantCulture)
            : string.Empty;
        return string.Join(RecordSeparator, parts);
    }

    private static string ReplaceSlice(string source, TextSpan span, string replacement) =>
        string.Concat(source.AsSpan(0, span.Start), replacement, source.AsSpan(span.Start + span.Length));

    private static (TextSpan YearSpan, TextSpan GenresSpan) FindMovieFieldSpans(string text, int entryId)
    {
        var targetId = entryId.ToString(CultureInfo.InvariantCulture);
        var i = 0;

        SkipWhitespace(text, ref i);
        ExpectChar(text, ref i, '{');

        // Scan top-level object properties to locate "movies": [ ... ]
        while (i < text.Length)
        {
            SkipWhitespace(text, ref i);
            if (i < text.Length && text[i] == '}')
            {
                break;
            }

            var propNameSpan = ReadStringContentSpan(text, ref i);
            var propName = text.Substring(propNameSpan.Start, propNameSpan.Length);
            SkipWhitespace(text, ref i);
            ExpectChar(text, ref i, ':');
            SkipWhitespace(text, ref i);

            if (string.Equals(propName, "movies", StringComparison.Ordinal))
            {
                ExpectChar(text, ref i, '[');
                while (i < text.Length)
                {
                    SkipWhitespace(text, ref i);
                    if (i < text.Length && text[i] == ']')
                    {
                        break;
                    }

                    if (TryScanMovieObject(text, ref i, targetId, out var yearSpan, out var genresSpan))
                    {
                        return (yearSpan, genresSpan);
                    }

                    SkipWhitespace(text, ref i);
                    if (i < text.Length && text[i] == ',')
                    {
                        i++;
                    }
                }

                break;
            }

            SkipJsonValue(text, ref i);
            SkipWhitespace(text, ref i);
            if (i < text.Length && text[i] == ',')
            {
                i++;
            }
        }

        throw new KeyNotFoundException($"Movie entry with id {entryId} was not found in emdb.dat.");
    }

    private static bool TryScanMovieObject(
        string text,
        ref int i,
        string targetId,
        out TextSpan yearSpan,
        out TextSpan genresSpan)
    {
        yearSpan = default;
        genresSpan = default;
        var hasYear = false;
        var hasGenres = false;

        ExpectChar(text, ref i, '{');

        while (i < text.Length)
        {
            SkipWhitespace(text, ref i);
            if (i < text.Length && text[i] == '}')
            {
                i++;
                break;
            }

            var propNameSpan = ReadStringContentSpan(text, ref i);
            var propName = text.Substring(propNameSpan.Start, propNameSpan.Length);
            SkipWhitespace(text, ref i);
            ExpectChar(text, ref i, ':');
            SkipWhitespace(text, ref i);

            if (string.Equals(propName, "year", StringComparison.Ordinal) && i < text.Length && text[i] == '"')
            {
                yearSpan = ReadStringContentSpan(text, ref i);
                hasYear = true;
            }
            else if (string.Equals(propName, "genres", StringComparison.Ordinal) && i < text.Length && text[i] == '"')
            {
                genresSpan = ReadStringContentSpan(text, ref i);
                hasGenres = true;
            }
            else
            {
                SkipJsonValue(text, ref i);
            }

            SkipWhitespace(text, ref i);
            if (i < text.Length && text[i] == ',')
            {
                i++;
            }
        }

        if (!hasYear || !hasGenres)
        {
            return false;
        }

        var yearParts = text.Substring(yearSpan.Start, yearSpan.Length).Split(RecordSeparator);
        return yearParts.Length > IdPartIndex
            && string.Equals(yearParts[IdPartIndex].Trim(), targetId, StringComparison.Ordinal);
    }

    private static TextSpan ReadStringContentSpan(string text, ref int i)
    {
        ExpectChar(text, ref i, '"');
        var start = i;
        while (i < text.Length)
        {
            var c = text[i++];
            if (c == '\\')
            {
                if (i < text.Length)
                {
                    i++;
                }

                continue;
            }

            if (c == '"')
            {
                return new TextSpan(start, i - 1 - start);
            }
        }

        throw new InvalidDataException("Unterminated JSON string in emdb.dat.");
    }

    private static void SkipJsonValue(string text, ref int i)
    {
        SkipWhitespace(text, ref i);
        if (i >= text.Length)
        {
            return;
        }

        switch (text[i])
        {
            case '"':
                ReadStringContentSpan(text, ref i);
                break;
            case '{':
                SkipBalanced(text, ref i, '{', '}');
                break;
            case '[':
                SkipBalanced(text, ref i, '[', ']');
                break;
            default:
                while (i < text.Length && text[i] is not (',' or '}' or ']' or ' ' or '\t' or '\r' or '\n'))
                {
                    i++;
                }

                break;
        }
    }

    private static void SkipBalanced(string text, ref int i, char open, char close)
    {
        ExpectChar(text, ref i, open);
        var depth = 1;
        while (i < text.Length && depth > 0)
        {
            var c = text[i];
            if (c == '"')
            {
                ReadStringContentSpan(text, ref i);
                continue;
            }

            if (c == open)
            {
                depth++;
            }
            else if (c == close)
            {
                depth--;
            }

            i++;
        }
    }

    private static void SkipWhitespace(string text, ref int i)
    {
        while (i < text.Length && char.IsWhiteSpace(text[i]))
        {
            i++;
        }
    }

    private static void ExpectChar(string text, ref int i, char expected)
    {
        if (i >= text.Length || text[i] != expected)
        {
            throw new InvalidDataException($"Expected '{expected}' at position {i} in emdb.dat.");
        }

        i++;
    }

    private readonly record struct TextSpan(int Start, int Length);
}
