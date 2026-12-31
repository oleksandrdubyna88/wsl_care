using System.Globalization;

namespace WslCare.Core.Thresholds;

/// <summary>The words several verdicts share.</summary>
internal static class VerdictText
{
    /// <summary>The first <paramref name="most"/> of <paramref name="items"/> as <paramref name="text"/> says them, and how many more there are.</summary>
    internal static string Shown<T>(IReadOnlyList<T> items, int most, Func<T, string> text) =>
        string.Join(", ", items.Take(most).Select(text)) + (items.Count > most ? $" and {Number(items.Count - most)} more" : string.Empty);

    internal static Verdict Unknown(string id, string limit, string reason) => new(id, Level.Unknown, string.Empty, limit, reason);

    internal static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
}
