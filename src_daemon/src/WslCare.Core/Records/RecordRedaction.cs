using System.Text.Json;
using System.Text.Json.Nodes;

using WslCare.Core.Processes.Redaction;

namespace WslCare.Core.Records;

/// <summary>
/// Which rule took the secrets out of a run's texts (#285). A new detail is written after the rule and carries <see cref="Version"/>. A
/// detail without the number is older than the rule (#228), so its free texts are judged when it leaves this machine.
/// </summary>
public static class RecordRedaction
{
    /// <summary>The rule's number. It goes up when the rule changes, so that a reader of exported runs can ask for them again.</summary>
    public const int Version = 1;

    private const string Member = "redaction";

    /// <summary>The members that hold text of other programs: a command line, its error output, a reason, a kernel line. Names, paths and
    /// ids of removed objects are not among them: the record must still say WHAT was removed.</summary>
    private static readonly HashSet<string> FreeTexts = new(["display", "detail", "reason", "failure", "notes", "lines"], StringComparer.Ordinal);

    /// <summary>The detail as it may leave this machine: as it is when the rule was already applied, else with its free texts judged.
    /// A detail that is no JSON object throws <see cref="JsonException"/>.</summary>
    public static byte[] Exported(byte[] detail)
    {
        if (VersionOf(detail) >= Version)
        {
            return detail;
        }

        var root = JsonNode.Parse(detail, documentOptions: new JsonDocumentOptions { AllowDuplicateProperties = false })!.AsObject();
        Judge(root);
        return System.Text.Encoding.UTF8.GetBytes(root.ToJsonString());
    }

    /// <summary>The history line with its free texts judged. A line carries no number, and the rule changes nothing in a text that it judged before.</summary>
    public static RunRecord Exported(RunRecord line) => line with
    {
        Reason = Shown(line.Reason),
        Actions = [.. line.Actions.Select(a => a with { Failure = Shown(a.Failure) })],
        Warnings = line.Warnings is { } warnings ? [.. warnings.Select(w => w with { Reason = FreeText.Shown(w.Reason) })] : null,
    };

    private static string? Shown(string? text) => text is null ? null : FreeText.Shown(text);

    /// <summary>The number in the detail, 0 without one. It reads to the end, so a broken detail throws here, and builds no tree: most
    /// details carry the number.</summary>
    private static int VersionOf(byte[] detail)
    {
        var reader = new Utf8JsonReader(detail);
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
        {
            throw new JsonException("the detail is not a JSON object");
        }

        var version = 0;
        while (reader.Read())
        {
            if (reader.CurrentDepth == 1 && reader.TokenType == JsonTokenType.PropertyName && reader.ValueTextEquals(Member) && reader.Read()
                && reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var number))
            {
                version = number;
            }
        }

        return version;
    }

    private static void Judge(JsonObject node)
    {
        foreach (var (name, value) in node.ToList())
        {
            if (FreeTexts.Contains(name) && Text(value) is { } text)
            {
                node[name] = JsonValue.Create(FreeText.Shown(text));
            }
            else
            {
                Judge(value, FreeTexts.Contains(name));
            }
        }
    }

    private static void Judge(JsonNode? value, bool free)
    {
        if (value is JsonObject inner)
        {
            Judge(inner);
        }
        else if (value is JsonArray items)
        {
            for (var i = 0; i < items.Count; i++)
            {
                Judge(items, i, free);
            }
        }
    }

    private static void Judge(JsonArray items, int at, bool free)
    {
        if (free && Text(items[at]) is { } text)
        {
            items[at] = JsonValue.Create(FreeText.Shown(text));
        }
        else
        {
            Judge(items[at], free);
        }
    }

    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
}
