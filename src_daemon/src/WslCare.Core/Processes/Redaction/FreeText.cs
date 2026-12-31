using WslCare.Core.Collectors.Procfs;

namespace WslCare.Core.Processes.Redaction;

/// <summary>
/// The one rule of <see cref="ArgumentJudge"/> for a text that is no command line: the error line of a program, a line of the kernel
/// log (#228). It is judged word by word, without the quotes and the punctuation around a word, and it stays readable.
/// </summary>
/// <remarks>Two things a sentence has and an argument list has not: <c>password: x</c>, where the name ends in its separator, and a quoted
/// value of several words. Once a word with an open quote is redacted, everything up to the closing quote goes too, and up to the end
/// of the text when the quote is not closed. A quote counts only in a redacted word, so <c>can't</c> hides nothing. The value of an
/// <c>Authorization</c> header has no known shape, so the rest of the line goes. Callers redact first and cut after it.</remarks>
public static class FreeText
{
    private const string Redacted = CommandLineRedaction.Redacted;

    private static readonly char[] Before = ['\'', '"', '`', '(', '[', '<', '{'];
    private static readonly char[] After = ['\'', '"', '`', ')', ']', '>', '}', ',', ';', '.', ':'];
    private static readonly char[] Quotes = ['"', '\'', '`'];
    private static readonly char[] Breaks = ['\t', '\r', '\n'];

    /// <summary>The text with every secret-looking word replaced, made printable and put on one line.</summary>
    public static string Shown(string text) => Shown(text, CommandLineText.Limits());

    public static string Shown(string text, RedactionLimits limits)
    {
        var words = string.Join(' ', text.Split(Breaks)).Split(' ');
        var (before, open) = (string.Empty, '\0');
        for (var i = 0; i < words.Length; i++)
        {
            var word = words[i];
            if (word.Length > 0 && IsAuthorization(before))
            {
                return ShownText.Printable(string.Join(' ', [.. words[..i], Redacted]));
            }

            words[i] = open == '\0' ? Judged(word, before, limits) : Redacted;
            open = words[i] == word ? '\0' : StillOpen(word, before, open);
            before = Next(before, word);
        }

        return ShownText.Printable(string.Join(' ', words));
    }

    /// <summary>What the next word is judged by: this word, or the one before it when this one is empty or only the separator of
    /// <c>token = x</c>.</summary>
    private static string Next(string before, string word) => word is "" or ":" or "=" ? before + word : word;

    private static string Judged(string word, string before, RedactionLimits limits)
    {
        var start = word.Length - word.TrimStart(Before).Length;
        var core = word[start..].TrimEnd(After);
        return word is "" or ":" or "=" ? word
            : AnnouncesASecret(before) || (word[0] is ':' or '=' && SecretShapes.NamesASecret(NameIn(before))) ? Redacted
            : core.Length == 0 ? word
            : ArgumentJudge.Judge(core, before.Trim(Quotes), string.Empty, limits) is var judged && judged == core ? Whole(word, limits)
            : word[..start] + judged + word[(start + core.Length)..];
    }

    /// <summary>The word with its punctuation: <c>{"token":"x"}</c> loses its name when it is trimmed, so it is judged as it is too.</summary>
    private static string Whole(string word, RedactionLimits limits) =>
        word.Length <= limits.MaxJudgedArgChars && word.IndexOfAny(Quotes) >= 0 && SecretShapes.HoldsASecretBeforeASeparator(word) && !IsAName(NameIn(word)) ? Redacted : word;

    /// <summary><c>"token":</c> and <c>'password'</c>: a name alone, no value.</summary>
    private static bool IsAName(string core) => core.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-');

    private static string NameIn(string word) => word.TrimStart(Before).TrimEnd(After);

    /// <summary><c>password:</c>, <c>{"token":</c>, <c>token=</c>, and the scheme <c>Bearer</c>: what follows is the secret.</summary>
    private static bool AnnouncesASecret(string word) =>
        string.Equals(word, "Bearer", StringComparison.OrdinalIgnoreCase) || (EndsInASeparator(word) && SecretShapes.NamesASecret(NameIn(word[..^1])));

    private static bool IsAuthorization(string word) => EndsInASeparator(word) && word.Contains("authorization", StringComparison.OrdinalIgnoreCase);

    private static bool EndsInASeparator(string word) => word.Length > 1 && word[^1] is ':' or '=';

    /// <summary>The quote that is still open after a redacted word, or none. The quote may have been opened before the name, as in
    /// <c>"token: blue fox"</c>.</summary>
    private static char StillOpen(string word, string before, char open)
    {
        var around = open != '\0' ? open : word.IndexOfAny(Quotes) == 0 || !AnnouncesASecret(before) ? '\0' : OpenIn(before);
        return around == '\0' ? OpenIn(word) : Count(word, around) > 0 ? '\0' : around;
    }

    private static char OpenIn(string word) => Quotes.FirstOrDefault(quote => Count(word, quote) % 2 == 1);

    /// <summary>How often the quote stands in the word, without the ones that a backslash escapes.</summary>
    private static int Count(string word, char quote) => word.Where((c, i) => c == quote && (i == 0 || word[i - 1] != '\\')).Count();
}
