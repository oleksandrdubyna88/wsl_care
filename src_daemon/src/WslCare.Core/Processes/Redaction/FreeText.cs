using System.Text;

namespace WslCare.Core.Processes.Redaction;

/// <summary>
/// The one rule of <see cref="ArgumentJudge"/> for a text that is no command line: the error output of a program, a line of the kernel
/// log (#228). First the values that a secret name announces go, then each word that is left is judged by itself.
/// </summary>
/// <remarks>A value reaches to its closing quote, and to the end of the line when the quote is not closed; without a quote it is one word.
/// The value of an <c>Authorization</c> header has no known shape, so the rest of its line goes. Callers redact first and cut after it.</remarks>
public static class FreeText
{
    private const string Redacted = CommandLineRedaction.Redacted;

    private static readonly char[] Before = ['\'', '"', '`', '(', '[', '<', '{'];
    private static readonly char[] After = ['\'', '"', '`', ')', ']', '>', '}', ',', ';', '.', ':', '='];

    /// <summary>The text with every secret-looking word replaced, made printable and put on one line.</summary>
    public static string Shown(string text) => Shown(text, RedactionLimits.Current);

    public static string Shown(string text, RedactionLimits limits) =>
        ShownText.Printable(string.Join(' ', text.Split(['\r', '\n']).Select(line => Line(line.Replace('\t', ' '), limits))));

    private static string Line(string line, RedactionLimits limits)
    {
        var shown = new StringBuilder();
        var from = 0;
        foreach (var (start, end) in Values(line))
        {
            shown.Append(Words(line[from..start], limits)).Append(Redacted);
            from = end;
        }

        return shown.Append(Words(line[from..], limits)).ToString();
    }

    private static string Words(string part, RedactionLimits limits)
    {
        var words = part.Split(' ');
        return string.Join(' ', words.Select((word, i) => Word(word, i > 0 ? words[i - 1] : string.Empty, limits)));
    }

    /// <summary>The word, judged without the quotes and the punctuation around it.</summary>
    private static string Word(string word, string previous, RedactionLimits limits)
    {
        var start = word.Length - word.TrimStart(Before).Length;
        var core = word[start..].TrimEnd(After);
        return core.Length == 0 ? word : word[..start] + ArgumentJudge.Judge(core, previous.Trim(Before), string.Empty, limits) + word[(start + core.Length)..];
    }

    /// <summary>Where the announced values stand, in order. One pass: a walk back from a separator ends at the separator before it.</summary>
    private static IEnumerable<(int Start, int End)> Values(string line)
    {
        for (var i = 1; i < line.Length; i++)
        {
            if (line[i] is not (':' or '=' or ' ') || Announced(line, i) is not { } announced)
            {
                continue;
            }

            var start = i;
            while (start < line.Length && line[start] is ':' or '=' or '>' or ' ')
            {
                start++;
            }

            if (start == line.Length)
            {
                yield break;
            }

            var end = announced.WholeLine ? line.Length : EndOf(line, start, announced.Quote);
            yield return (start, end);
            i = end - 1;
        }
    }

    /// <summary>What a name before a separator announces.</summary>
    /// <param name="Quote">The quote before the name when it encloses the value too, as in <c>"token: blue fox"</c>; else none.</param>
    private readonly record struct Announcement(bool WholeLine, char Quote);

    /// <summary>Whether what stands before the separator at <paramref name="at"/> announces a secret: a secret name before <c>:</c> or
    /// <c>=</c>, also in quotes or with spaces between; before a space only a flag (<c>--password x</c>) and the scheme <c>Bearer</c>.</summary>
    private static Announcement? Announced(string line, int at)
    {
        var end = at;
        while (line[at] != ' ' && end > 0 && line[end - 1] == ' ')
        {
            end--;
        }

        var quoted = end;
        while (end > 0 && line[end - 1] is '"' or '\'' or '`' or '\\')
        {
            end--;
        }

        var start = end;
        while (start > 0 && (char.IsAsciiLetterOrDigit(line[start - 1]) || line[start - 1] is '_' or '-'))
        {
            start--;
        }

        return Announces(line[start..end], line[at]) ? new Announcement(IsAuthorization(line[start..end], line[at]), quoted == end ? QuoteBefore(line, start) : '\0') : null;
    }

    private static bool Announces(string name, char separator) =>
        separator == ' ' ? string.Equals(name, "Bearer", StringComparison.OrdinalIgnoreCase) || (name.StartsWith('-') && SecretShapes.NamesASecret(name))
        : name.Length > 0 && SecretShapes.NamesASecret(name);

    private static bool IsAuthorization(string name, char separator) => separator != ' ' && name.EndsWith("authorization", StringComparison.OrdinalIgnoreCase);

    private static char QuoteBefore(string line, int at) => at > 0 && line[at - 1] is '"' or '\'' or '`' ? line[at - 1] : '\0';

    private static int EndOf(string line, int start, char around)
    {
        var opening = start;
        while (opening < line.Length - 1 && line[opening] == '\\')
        {
            opening++;
        }

        return line[opening] is '"' or '\'' or '`' ? Closing(line, opening + 1, line[opening]) + 1 is var end && end < line.Length ? end : line.Length
            : around != '\0' ? Closing(line, start, around)
            : line.IndexOf(' ', start) is var space && space >= 0 ? space : line.Length;
    }

    /// <summary>Where the quote closes: the next one that no backslash escapes, or the end of the line.</summary>
    private static int Closing(string line, int from, char quote)
    {
        var escaped = false;
        for (var i = from; i < line.Length; i++)
        {
            if (line[i] == quote && !escaped)
            {
                return i;
            }

            escaped = line[i] == '\\' && !escaped;
        }

        return line.Length;
    }
}
