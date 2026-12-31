using System.Text.Json;
using System.Text.RegularExpressions;

namespace WslCare.Scenarios;

/// <summary>
/// Where the release pipeline lives in this repository (E4.S2) and the small readings its tests share: the workflows,
/// the release scripts, the asset contract they source, the release-please files and the owner-applied rulesets — read
/// where they are, from the repository root the build stamped, never copied.
/// </summary>
internal static partial class ReleaseFiles
{
    public static string Root => ShippedFiles.RepositoryRoot;

    public static string WorkflowDirectory => Path.Combine(Root, ".github", "workflows");

    public static string Workflow(string name) => Path.Combine(WorkflowDirectory, name);

    public static string Script(string name) => Path.Combine(Root, ".github", "scripts", name);

    public static string AssetContract => Script(Path.Combine("lib", "daemon-assets.sh"));

    public static string VersionFile => Path.Combine(Root, "src_daemon", "version.txt");

    public static string ExtensionManifest => Path.Combine(Root, "src_vs_code", "package.json");

    /// <summary>The extension's id as its manifest says (<c>name</c>) — what <c>vsce package</c> names the .vsix after,
    /// read where it is so the release files are held to the manifest rather than to a second spelling of it.</summary>
    public static string ExtensionName
    {
        get
        {
            using var manifest = JsonDocument.Parse(File.ReadAllText(ExtensionManifest));
            return manifest.RootElement.GetProperty("name").GetString() ?? string.Empty;
        }
    }

    /// <summary>The one platform the package targets (E7.S5a, research/PLAN_bundle_windows_binary.md §3.3) — lib/extension-package.sh's
    /// <c>EXTENSION_TARGET</c>.</summary>
    public const string ExtensionTarget = "win32-x64";

    /// <summary>The file <c>vsce package --target win32-x64</c> writes for <paramref name="version"/>:
    /// <c>&lt;name&gt;-&lt;target&gt;-&lt;version&gt;.vsix</c> — the C# twin of lib/extension-package.sh's <c>vsix_name</c> and of
    /// check-vsix.mjs's default name, held equal to both by <c>ExtensionPackageNameTests</c>.</summary>
    public static string ExtensionVsix(string version) => $"{ExtensionName}-{ExtensionTarget}-{version}.vsix";

    public static IReadOnlyList<string> AllWorkflows => [.. Directory.EnumerateFiles(WorkflowDirectory, "*.yml").Order(StringComparer.Ordinal)];

    /// <summary>The RIDs a daemon release ships, as the asset contract spells them (<c>DAEMON_RIDS</c>).</summary>
    public static IReadOnlyList<string> DaemonRids =>
        Single(DaemonRidsLine(), File.ReadAllText(AssetContract), "DAEMON_RIDS").Split(' ', StringSplitOptions.RemoveEmptyEntries);

    private static string Single(Regex pattern, string text, string what)
    {
        var matches = pattern.Matches(text);
        return matches.Count == 1 ? matches[0].Groups[1].Value : throw new InvalidOperationException($"expected exactly one {what}, found {matches.Count}");
    }

    [GeneratedRegex("""^readonly DAEMON_RIDS="([^"]+)"$""", RegexOptions.Multiline)]
    private static partial Regex DaemonRidsLine();
}

/// <summary>Readings of one parsed workflow file.</summary>
internal static class WorkflowShape
{
    public static YamlMap Jobs(YamlMap workflow) => workflow["jobs"].Map;

    public static IReadOnlyList<YamlMap> Steps(YamlMap job) => [.. job["steps"].Items.Select(i => i.Map)];

    public static string Run(YamlMap step) => step.Find("run")?.Text ?? string.Empty;

    /// <summary>A permissions block as scope → access; a scalar (<c>write-all</c>) becomes <c>* → value</c>; none is empty.</summary>
    public static IReadOnlyDictionary<string, string> Permissions(YamlMap owner) => owner.Find("permissions") switch
    {
        null => new Dictionary<string, string>(),
        YamlScalar s => new Dictionary<string, string> { ["*"] = s.Value },
        YamlMap m => m.Scalars(),
        _ => throw new InvalidOperationException("permissions is neither a map nor a scalar"),
    };
}
