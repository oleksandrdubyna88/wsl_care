using System.Text;

namespace WslCare.Core.Processes.Redaction;

/// <summary>
/// The one rule of <see cref="ArgumentJudge"/> for a text that is no command line: the error output of a program, a line of the kernel
/// log (#228). First the values that a secret name announces go, then each word that is left is judged by itself.
/// </summary>
/// <remarks>A value reaches to its closing quote, and to the end of the line when the quote is not closed; without a quote it is one word.
/// The value of an <c>Authorization</c> header has no known shape, so the rest of its line goes, wherever the header stands. Callers redact first and cut after it.</remarks>
public static class FreeText
{
    private const string Redacted = CommandLineRedaction.Redacted;

    private const string Header = "authorization";
    private const string Separators = ":=> ";

    private static readonly char[] Before = ['\'', '"', '`', '(', '[', '<', '{'];
    private static readonly char[] After = ['\'', '"', '`', ')', ']', '>', '}', ',', ';', '.', ':', '='];

    /// <summary>The text with every secret-looking word replaced, made printable and put on one line.</summary>
    public static string Shown(string text) => Shown(text, RedactionLimits.Current);

    public static string Shown(string text, RedactionLimits limits) =>
        ShownText.Printable(string.Join(' ', text.Split(['\r', '\n']).Select(line => Line(line.Replace('\t', ' '), limits))));

    private static string Line(string line, RedactionLimits limits)
    {
        var header = HeaderValue(line);
        var before = line[..header];
        var shown = new StringBuilder();
        var from = 0;
        foreach (var (start, end) in Values(before))
        {
            shown.Append(Words(before[from..start], limits)).Append(Redacted);
            from = end;
        }

        return shown.Append(Words(before[from..], limits)).Append(header < line.Length ? Redacted : string.Empty).ToString();
    }

    /// <summary>Where the value of the first <c>Authorization</c> header starts, or the end of the line. Looked for before all other
    /// values, so that no other value can hide the header's name.</summary>
    private static int HeaderValue(string line)
    {
        for (var at = line.IndexOf(Header, StringComparison.OrdinalIgnoreCase); at >= 0; at = line.IndexOf(Header, at + Header.Length, StringComparison.OrdinalIgnoreCase))
        {
            var separator = Skip(line, at + Header.Length, "\"'`\\ ");
            var start = Skip(line, separator, Separators);
            if (separator < line.Length && line[separator] is ':' or '=' && start < line.Length)
            {
                return start;
            }
        }

        return line.Length;
    }

    /// <summary>The first place from <paramref name="at"/> that holds none of <paramref name="characters"/>.</summary>
    private static int Skip(string line, int at, string characters)
    {
        while (at < line.Length && characters.Contains(line[at], StringComparison.Ordinal))
        {
            at++;
        }

        return at;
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

            var start = Skip(line, i, Separators);
            if (start == line.Length)
            {
                yield break;
            }

            var end = EndOf(line, start, announced);
            yield return (start, end);
            i = end - 1;
        }
    }

    /// <summary>A quote, and how many backslashes stand before it: a quote inside an escaped text is <c>\"</c>.</summary>
    private readonly record struct Quote(char Mark, int Escapes)
    {
        public static readonly Quote None = new('\0', 0);
    }

    /// <summary>Whether what stands before the separator at <paramref name="at"/> announces a secret: a secret name before <c>:</c> or
    /// <c>=</c>, also in quotes or with spaces between; before a space only a flag (<c>--password x</c>) and the scheme <c>Bearer</c>. The answer is the quote before the
    /// name when it encloses the value too, as in <c>"token: blue fox"</c>.</summary>
    private static Quote? Announced(string line, int at)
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

        return !Announces(line[start..end], line[at]) ? null : quoted == end ? QuoteBefore(line, start) : Quote.None;
    }

    private static bool Announces(string name, char separator) =>
        separator == ' ' ? string.Equals(name, "Bearer", StringComparison.OrdinalIgnoreCase) || (name.StartsWith('-') && SecretShapes.NamesASecret(name))
        : name.Length > 0 && SecretShapes.NamesASecret(name);

    private static Quote QuoteBefore(string line, int at)
    {
        if (at == 0 || line[at - 1] is not ('"' or '\'' or '`'))
        {
            return Quote.None;
        }

        var first = at - 1;
        while (first > 0 && line[first - 1] == '\\')
        {
            first--;
        }

        return new Quote(line[at - 1], at - 1 - first);
    }

    private static int EndOf(string line, int start, Quote around)
    {
        var opening = Skip(line, start, "\\");
        if (opening < line.Length && line[opening] is '"' or '\'' or '`')
        {
            var quote = new Quote(line[opening], opening - start);
            return Math.Min(Closing(line, opening + 1, quote) + quote.Escapes + 1, line.Length);
        }

        return around != Quote.None ? Closing(line, start, around)
            : line.IndexOf(' ', start) is var space && space >= 0 ? space : line.Length;
    }

    /// <summary>Where the closing quote and its backslashes start: the next quote of the same depth, or the end of the line. Text that is
    /// escaped once more doubles each backslash and adds one, so at a depth of n backslashes a quote with 2n+1 is still inside.</summary>
    private static int Closing(string line, int from, Quote quote)
    {
        var escapes = 0;
        for (var i = from; i < line.Length; i++)
        {
            if (line[i] == quote.Mark && escapes % (2 * (quote.Escapes + 1)) == quote.Escapes)
            {
                return i - quote.Escapes;
            }

            escapes = line[i] == '\\' ? escapes + 1 : 0;
        }

        return line.Length;
    }
}
