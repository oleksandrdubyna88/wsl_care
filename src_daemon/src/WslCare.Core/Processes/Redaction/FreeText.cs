using WslCare.Core.Collectors.Procfs;

namespace WslCare.Core.Processes.Redaction;

/// <summary>
/// The one rule of <see cref="ArgumentJudge"/> for a text that is no command line: the error line of a program, a line of the kernel
/// log (#228). It is judged word by word, without the quotes and the punctuation around a word, and it stays readable.
/// </summary>
/// <remarks>Two things a sentence has and an argument list has not: <c>password: x</c>, where the name ends in its separator, and a quoted
/// value of several words. Once a word with an open quote is redacted, everything up to the closing quote goes too.</remarks>
public static class FreeText
{
    private const string Redacted = CommandLineRedaction.Redacted;

    private static readonly char[] Before = ['\'', '"', '`', '(', '[', '<', '{'];
    private static readonly char[] After = ['\'', '"', '`', ')', ']', '>', '}', ',', ';', '.', ':'];
    private static readonly char[] Quotes = ['"', '\'', '`'];

    /// <summary>The words that stand between the name of a header and its secret.</summary>
    private static readonly string[] Schemes = ["Bearer", "Basic"];

    /// <summary>The text with every secret-looking word replaced, made printable; one line in, one line out.</summary>
    public static string Shown(string text) => Shown(text, CommandLineText.Limits());

    public static string Shown(string text, RedactionLimits limits)
    {
        var words = text.Replace('\t', ' ').Split(' ');
        var (previous, open) = (string.Empty, '\0');
        for (var i = 0; i < words.Length; i++)
        {
            var word = words[i];
            var shown = open == '\0' ? Judged(word, previous, limits) : Redacted;
            open = shown == word ? '\0' : StillOpen(word, open);
            // "token:   x": the spaces between are no word, and "Authorization: Bearer x": the scheme is not the secret.
            previous = word.Length == 0 || (AnnouncesASecret(previous) && IsScheme(word)) ? previous : word;
            words[i] = shown;
        }

        return ShownText.Printable(string.Join(' ', words));
    }

    private static string Judged(string word, string previous, RedactionLimits limits)
    {
        var start = word.Length - word.TrimStart(Before).Length;
        var core = word[start..].TrimEnd(After);
        return core.Length == 0 || IsScheme(core) ? word
            : AnnouncesASecret(previous) ? Redacted
            : ArgumentJudge.Judge(core, previous.Trim(Quotes), string.Empty, limits) is var judged && judged == core ? Whole(word, limits)
            : word[..start] + judged + word[(start + core.Length)..];
    }

    /// <summary>The word with its punctuation: <c>{"token":"x"}</c> loses its name when it is trimmed, so it is judged as it is too.</summary>
    private static string Whole(string word, RedactionLimits limits) =>
        word.Length <= limits.MaxJudgedArgChars && word.IndexOfAny(Quotes) >= 0 && SecretShapes.HoldsASecretBeforeASeparator(word) && !EndsAtTheName(word) ? Redacted : word;

    /// <summary><c>"token":</c> and <c>'password'</c>: a name alone, no value.</summary>
    private static bool EndsAtTheName(string word) => word.Trim([.. Before, .. After]).All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-');

    /// <summary><c>password:</c>, <c>"token":</c>, <c>token=</c>, and the scheme <c>Bearer</c>: what follows is the secret.</summary>
    private static bool AnnouncesASecret(string word) =>
        string.Equals(word, Schemes[0], StringComparison.OrdinalIgnoreCase)
        || (word.Length > 1 && word[^1] is ':' or '=' && SecretShapes.NamesASecret(word[..^1].Trim(Quotes)));

    private static bool IsScheme(string word) => Schemes.Contains(word, StringComparer.OrdinalIgnoreCase);

    /// <summary>The quote that a redacted word leaves open, or none.</summary>
    private static char StillOpen(string word, char open) =>
        open != '\0' ? (word.Contains(open) ? '\0' : open) : Quotes.FirstOrDefault(quote => word.Count(c => c == quote) % 2 == 1);
}
