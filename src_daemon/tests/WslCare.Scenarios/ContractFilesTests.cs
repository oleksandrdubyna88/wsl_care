using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

using FluentAssertions;

using WslCare.Cli;
using WslCare.Core.Actions;
using WslCare.Core.Agents;
using WslCare.Core.Config;
using WslCare.Core.Files;

namespace WslCare.Scenarios;

/// <summary>
/// <c>contracts/actions.json</c>, <c>contracts/exit-codes.json</c> and (plan §15o) <c>contracts/history-reasons.json</c> (plan §15f #10, §15j m3): the action ids (incl.
/// <c>A5Testcontainers</c> / <c>A6Unused</c>) with the execution order, and every exit code — the lists the extension reads
/// in E6.S2 instead of keeping its own. The emitting side ENUMERATES its types (<see cref="ActionId.All"/>,
/// <see cref="ActionId.ExecutionOrder"/>, every value of <see cref="ExitCode"/>), never a hand-typed list, so a code or an id
/// added without the contract fails here, where it is added (family testing rule: enumerate, never retype). Regenerate with
/// <c>WSL_CARE_WRITE_GOLDENS=1</c> and review the diff as a contract change.
/// </summary>
public sealed class ContractFilesTests
{
    private static string ContractsDirectory => Path.Combine(ReleaseFiles.Root, "contracts");

    /// <summary>The text <c>contracts/actions.json</c> must hold, from the types.</summary>
    internal static string ActionsText() => Indented(new JsonObject
    {
        ["schemaVersion"] = 1,
        ["description"] = "Every action id the daemon knows (its auto.* switch names; A5Testcontainers and A6Unused are ids; A18 and A20 are buttons only, with no auto switch) and the order a run takes them in. Generated from ActionId.All / ActionId.ExecutionOrder by ContractFilesTests.",
        ["ids"] = new JsonArray([.. ActionId.All.Select(id => (JsonNode)id.Text)]),
        ["executionOrder"] = new JsonArray([.. ActionId.ExecutionOrder.Select(id => (JsonNode)id.Text)]),
    });

    /// <summary>The text <c>contracts/exit-codes.json</c> must hold, from the enum — every value, in numeric order.</summary>
    internal static string ExitCodesText() => Indented(new JsonObject
    {
        ["schemaVersion"] = 1,
        ["description"] = "Every exit code wsl-care returns. Generated from the ExitCode enum by ContractFilesTests.",
        ["codes"] = new JsonArray([.. Enum.GetValues<ExitCode>().OrderBy(c => (int)c).Select(c => (JsonNode)new JsonObject { ["name"] = Camel(c.ToString()), ["code"] = (int)c })]),
    });

    /// <summary>The text <c>contracts/history-reasons.json</c> must hold (plan §15o, coai plan round #1): the reason prefixes of the
    /// history lines a reader must not take for a full check when they carry no <c>kind</c> — from the daemon's own constants
    /// (<see cref="Core.Records.HistoryReasons"/>), so the extension's follower reads ONE list instead of keeping a copy.</summary>
    internal static string HistoryReasonsText() => Indented(new JsonObject
    {
        ["schemaVersion"] = 1,
        ["description"] = "Reason prefixes of history lines that are NOT a full check, for a line that carries no kind (written by a daemon older than kind, or one whose kind cannot be known). A line WITH kind is told by kind alone: kind == \"collect\" is a full check. Generated from the daemon's constants (HistoryReasons) by ContractFilesTests.",
        ["notAFullCheckWithoutKind"] = new JsonArray([.. Core.Records.HistoryReasons.NotAFullCheckWithoutKind.Select(p => (JsonNode)new JsonObject { ["writer"] = p.Writer, ["prefix"] = p.Prefix })]),
    });

    /// <summary>The text <c>contracts/gpu-problem-codes.json</c> must hold: the one table of a display adapter's problem codes, which the
    /// extension's own table is tested against.</summary>
    internal static string GpuProblemCodesText() => Indented(new JsonObject
    {
        ["schemaVersion"] = 1,
        ["description"] = "What the problem codes of Windows' Device Manager mean for a display adapter. Generated from DeviceProblems by ContractFilesTests.",
        ["codes"] = new JsonArray([.. Core.Health.DeviceProblems.Meanings.Select(m => (JsonNode)new JsonObject { ["code"] = m.Key, ["meaning"] = m.Value })]),
    });

    /// <summary>The text <c>contracts/config-keys.json</c> must hold (plan §15q D5, R1): every configuration key with its shape,
    /// range or allowed values, its default from the embedded <c>default.json</c>, and what it means to a root run — the safe
    /// direction the loader applies and the extension's loosening modal keys on — from <see cref="ConfigKeys.All"/>.</summary>
    internal static string ConfigKeysText()
    {
        var defaults = ConfigLoader.Load([(ConfigLoader.DefaultsFile, new FileReadResult.Content(ConfigLoader.EmbeddedDefaults()))]).Config;
        return Indented(new JsonObject
        {
            ["schemaVersion"] = 1,
            ["description"] = "Every configuration key the daemon knows: its shape, its bounds or allowed values, its default, and what it means to a root run (safeDirection: the direction of change a root run trusts from another account's layer; rootEffective; tightenOnlyForRoot; machineOnly; daemonUnused; zeroIsUnbounded). Generated from ConfigKeys and the embedded default.json by ContractFilesTests.",
            ["keys"] = new JsonArray([.. ConfigKeys.All.Select(k => KeyNode(k, defaults.Entry(k).Value))]),
        });
    }

    /// <summary>The text <c>contracts/status-limits.json</c> must hold (E7.S2c): the fields of <c>status --json</c>'s <c>limits</c>
    /// object — the daemon values the extension mirrors instead of copying — from <see cref="Core.Status.StatusLimits.Fields"/>,
    /// each with the key it publishes, its unit, its range and its default. The extension's reader is tested against this file.</summary>
    internal static string StatusLimitsText()
    {
        var defaults = ConfigLoader.Load([(ConfigLoader.DefaultsFile, new FileReadResult.Content(ConfigLoader.EmbeddedDefaults()))]).Config;
        return Indented(new JsonObject
        {
            ["schemaVersion"] = 1,
            ["description"] = "The fields of status --json's limits object (additive, E7.S2c): daemon values the extension MIRRORS instead of copying, each the value in force, a whole number. An absent limits object or field means a daemon older than E7.S2c: the reader takes its fallback (the default here). Generated from StatusLimits.Fields and the embedded default.json by ContractFilesTests.",
            ["object"] = "limits",
            ["fields"] = new JsonArray([.. Core.Status.StatusLimits.Fields.Select(f => (JsonNode)new JsonObject
            {
                ["name"] = f.Name,
                ["key"] = f.Key.Name,
                ["unit"] = f.Unit,
                ["min"] = f.Key.Min,
                ["max"] = f.Key.Max,
                ["default"] = defaults.Int(f.Key),
            })]),
        });
    }

    private static JsonNode KeyNode(ConfigKey key, ConfigValue fallback)
    {
        var node = new JsonObject { ["name"] = key.Name };
        foreach (var (name, value) in Shape(key))
        {
            node[name] = value;
        }

        node["default"] = JsonNode.Parse(fallback.ToJsonElement().GetRawText());
        node["safeDirection"] = Camel(key.Trust.Safe.ToString());
        node["rootEffective"] = key.Trust.RootEffective;
        node["tightenOnlyForRoot"] = key.Trust.TightenOnlyForRoot;
        node["machineOnly"] = key.Trust.MachineOnly;
        node["daemonUnused"] = key.Trust.DaemonUnused;
        node["zeroIsUnbounded"] = key.Trust.ZeroIsUnbounded;
        return node;
    }

    private static IReadOnlyList<(string Name, JsonNode? Value)> Shape(ConfigKey key) => key switch
    {
        ConfigKey.BoolKey => [("shape", "bool")],
        ConfigKey.IntKey number => [("shape", "int"), ("min", number.Min), ("max", number.Max)],
        ConfigKey.TextKey { Rule: TextRule.OneOf one } => [("shape", "text"), ("oneOf", new JsonArray([.. one.Values.Select(v => (JsonNode)v)]))],
        ConfigKey.TextKey { Rule: TextRule.Matching matching } => [("shape", "text"), ("pattern", matching.Expression)],
        ConfigKey.TextKey { Rule: TextRule.AbsolutePathOrEmpty } => [("shape", "path"), ("maxLength", TextRule.AbsolutePathOrEmpty.MaxLength)],
        ConfigKey.TextKey { Rule: TextRule.HttpsUrlOrEmpty } => [("shape", "httpsUrl"), ("pattern", WslCare.Core.Processes.Policy.HttpsUrls.KeyPattern)],
        ConfigKey.TextListKey { Allowed.Count: 0, Member: TextRule.McpProgramName } open =>
            [("shape", "textList"), ("memberPattern", Core.Mcp.McpUserPrograms.Pattern), ("maxMembers", open.MaxMembers), ("refused", new JsonArray([.. Core.Mcp.McpUserPrograms.Refused.Select(v => (JsonNode)v)])),
                ("launchers", new JsonArray([.. Core.Mcp.McpUserPrograms.Launchers.Select(v => (JsonNode)v)])), ("launcherVersionSuffix", Core.Mcp.McpUserPrograms.LauncherVersionSuffix)],
        ConfigKey.TextListKey { Allowed.Count: 0, Member: TextRule.TempGlobName } glob =>
            [("shape", "textList"), ("memberPattern", WslCare.Core.Actions.WindowsTemp.TempGlob.Pattern), ("maxMembers", glob.MaxMembers), ("neverMatches", new JsonArray(WslCare.Core.Actions.WindowsTemp.TempGlob.ClaudeName, WslCare.Core.Actions.WindowsTemp.TempGlob.TestLeftoverPrefix + "*"))],
        ConfigKey.TextListKey { Allowed.Count: 0, Member: TextRule.WindowsLocalPath } open =>
            [("shape", "textList"), ("memberShape", "windowsLocalPath"), ("memberMaxLength", TextRule.AbsolutePathOrEmpty.MaxLength), ("maxMembers", open.MaxMembers)],
        ConfigKey.TextListKey { Allowed.Count: 0, Member: TextRule.LinuxFolder } open =>
            [("shape", "textList"), ("memberShape", "linuxFolder"), ("memberMaxLength", TextRule.AbsolutePathOrEmpty.MaxLength), ("maxMembers", open.MaxMembers)],
        ConfigKey.TextListKey { Allowed.Count: 0, Member: TextRule.Matching matching } open when open.Name.StartsWith("worktrees.", StringComparison.Ordinal) =>
            [("shape", "textList"), ("memberPattern", matching.Expression), ("maxMembers", open.MaxMembers)],
        ConfigKey.TextListKey list => [("shape", "textList"), ("allowed", new JsonArray([.. list.Allowed.Select(v => (JsonNode)v)]))],
        ConfigKey.AgentListKey => [("shape", "agentList"), ("maxEntries", ExtraAgentShape.MaxEntries), ("maxFolders", ExtraAgentShape.MaxFolders), ("maxPathLength", ExtraAgentShape.MaxPathLength), ("maxGlobLength", ExtraAgentShape.MaxGlobLength), ("maxNameLength", ExtraAgentShape.MaxNameLength), ("sides", new JsonArray(ExtraAgentShape.Wsl, ExtraAgentShape.Windows))],
        _ => throw new InvalidOperationException($"{key.Name}: a key shape the contract does not describe"),
    };

    public static IReadOnlyList<(string File, string Text)> Expected =>
        [("actions.json", ActionsText()), ("exit-codes.json", ExitCodesText()), ("history-reasons.json", HistoryReasonsText()), ("config-keys.json", ConfigKeysText()), ("status-limits.json", StatusLimitsText()), ("gpu-problem-codes.json", GpuProblemCodesText()), (WindowsTasksGolden.File, WindowsTasksGolden.Text()), (WindowsStatusGolden.File, WindowsStatusGolden.Text())];

    /// <summary>§15o review O4: the reason texts the contract hands out are ALREADY ON DISK — every history line written with them
    /// stays for 90 days — so they are frozen here as literals, never read back from the constants they guard. Changing one is
    /// a contract break (old lines keep the old words): add a contract entry for the new text, never edit these.</summary>
    [Fact]
    [Additional]
    public void The_reasons_already_on_disk_are_frozen()
    {
        const string Frozen = "these strings are on disk; a change is a contract break";

        Core.Records.HistoryReasons.UnusableRequestPrefix.Should().Be("refused: its request could not be used", Frozen);
        Core.Records.RunReconcile.InterruptedReason.Should().Be("the run wrote its detail and ended before its history line (found by the next run's reconcile)", Frozen);
        Core.Records.RunReconcile.UnreadableDetailReason.Should().Be("the run left a detail that cannot be read; its start is the second its id names", Frozen);
        Core.Records.HistoryReasons.KindNotKnownPrefix.Should().Be("its kind is not known", Frozen);
        Core.Records.HistoryReasons.NotAFullCheckWithoutKind.Select(p => p.Prefix).Should().Equal(
            ["refused: its request could not be used", "the run wrote its detail and ended before its history line (found by the next run's reconcile)", "the run left a detail that cannot be read; its start is the second its id names", "its kind is not known"],
            Frozen);
    }

    [Fact]
    [Critical]
    public async Task The_checked_in_contracts_equal_what_the_types_enumerate()
    {
        if (Environment.GetEnvironmentVariable(GoldenContracts.WriteVariable) == "1")
        {
            foreach (var (file, text) in Expected)
            {
                await File.WriteAllTextAsync(Path.Combine(ContractsDirectory, file), text, new UTF8Encoding(false), TestContext.Current.CancellationToken);
            }
        }

        foreach (var (file, text) in Expected)
        {
            var path = Path.Combine(ContractsDirectory, file);
            File.Exists(path).Should().BeTrue($"{path} is checked in (regenerate with {GoldenContracts.WriteVariable}=1)");
            var checkedIn = (await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken)).Replace("\r\n", "\n", StringComparison.Ordinal);
            (checkedIn == text).Should().BeTrue($"contracts/{file} must be what the types enumerate — {GoldenContracts.FirstDifference(checkedIn, text)}");
        }
    }

    private static string Camel(string name) => char.ToLowerInvariant(name[0]) + name[1..];

    internal static string Indented(JsonNode node) =>
        node.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }).Replace("\r\n", "\n", StringComparison.Ordinal) + "\n";
}
