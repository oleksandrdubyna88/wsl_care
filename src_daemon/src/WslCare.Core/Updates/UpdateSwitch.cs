using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

using WslCare.Core.Config;
using WslCare.Core.Files;
using WslCare.Core.Files.Deletion;
using WslCare.Core.Hosting;

namespace WslCare.Core.Updates;

/// <summary>Turns automatic updates on or off in the MACHINE layer (<c>update auto on|off</c>), the only layer that root reads this key from.
/// Every other setting and the comment above the settings stay.</summary>
public static class UpdateSwitch
{
    private static readonly JsonDocumentOptions Lenient = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    /// <summary>Why nothing was written; empty when the switch is set.</summary>
    public static string Set(LinuxHostPaths paths, IFileSystem files, bool on)
    {
        var file = paths.MachineConfigFile;
        return files.ReadStateFile(file, ConfigKeys.Update.MachineFileBytes) switch
        {
            FileReadResult.Content content => Write(file, Encoding.UTF8.GetString(content.Bytes).TrimStart('\uFEFF'), files, on),
            FileReadResult.Unreadable unreadable => $"{file} could not be read: {unreadable.Reason}",
            _ => Write(file, "{}", files, on),
        };
    }

    private static string Write(string file, string text, IFileSystem files, bool on)
    {
        if (Changed(text, on) is not { } json)
        {
            return $"{file} is not a JSON object that can be changed safely; correct it by hand";
        }

        var directory = Path.GetDirectoryName(file)!;
        files.CreateDirectory(directory);
        return files.WriteFileAtomically(file, Encoding.UTF8.GetBytes(Comment(text) + json + "\n"), new DeletionScope(directory, UpdateLayout.Action)) is DeletionVerdict.Refused refused ? refused.Reason : string.Empty;
    }

    private static string? Changed(string text, bool on)
    {
        try
        {
            if (JsonNode.Parse(text, documentOptions: Lenient) is not JsonObject layer || (layer["update"] is { } group && group is not JsonObject))
            {
                return null;
            }

            var update = layer["update"] as JsonObject ?? [];
            update["auto"] = on;
            layer["update"] = update;
            using var buffer = new MemoryStream();
            using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true }))
            {
                layer.WriteTo(writer);
            }

            return Encoding.UTF8.GetString(buffer.ToArray());
        }
        catch (Exception e) when (e is JsonException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>The comment lines before the settings.</summary>
    private static string Comment(string text) =>
        string.Concat(text.Split('\n').TakeWhile(l => l.Trim().Length == 0 || l.TrimStart().StartsWith("//", StringComparison.Ordinal)).Select(l => l + "\n"));
}
