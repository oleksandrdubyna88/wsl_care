using System.Text;
using System.Text.RegularExpressions;

using FluentAssertions;

using WslCare.Cli;
using WslCare.Core.Config;
using WslCare.Core.Files;

namespace WslCare.Scenarios;

/// <summary>
/// What a release ships besides the binary (plan §15e #1, E4.S1): the systemd units of <c>src_daemon/systemd</c> (and the
/// drop-ins <c>wsl-care units dropin</c> renders for them) and the machine configuration layer, read where they live in this
/// repository and judged by the PRODUCT's own parser and loader — a unit that names a verb the CLI does not take, or a
/// machine layer the loader refuses, fails here on every OS.
/// </summary>
public sealed partial class ShippedFilesTests
{
    private const string InstallPath = "/opt/wsl-care/bin/wsl-care";

    /// <summary>The directives of one unit file: section → key → values (a key may repeat).</summary>
    private static Dictionary<string, Dictionary<string, List<string>>> Unit(string name) =>
        Sections(name, File.ReadAllLines(Path.Combine(ShippedFiles.SystemdDirectory, name)));

    /// <summary>Unit-file lines as section → key → values; blanks and comments skipped.</summary>
    private static Dictionary<string, Dictionary<string, List<string>>> Sections(string name, IEnumerable<string> lines)
    {
        var sections = new Dictionary<string, Dictionary<string, List<string>>>(StringComparer.Ordinal);
        var outside = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var current = outside;
        foreach (var line in lines.Select(raw => raw.Trim()).Where(IsDirective))
        {
            current = IsSectionHeader(line) ? Section(sections, line[1..^1]) : Add(current, name, line);
        }

        outside.Should().BeEmpty($"{name}: every directive sits in a [section]");
        return sections;
    }

    private static bool IsDirective(string line) => line.Length > 0 && !line.StartsWith('#') && !line.StartsWith(';');

    private static bool IsSectionHeader(string line) => line.StartsWith('[') && line.EndsWith(']');

    private static Dictionary<string, List<string>> Section(Dictionary<string, Dictionary<string, List<string>>> sections, string section)
    {
        sections.TryAdd(section, new(StringComparer.Ordinal));
        return sections[section];
    }

    private static Dictionary<string, List<string>> Add(Dictionary<string, List<string>> section, string name, string line)
    {
        var equals = line.IndexOf('=');
        equals.Should().BePositive($"{name}: every directive is key=value, got \"{line}\"");
        section.TryAdd(line[..equals], []);
        section[line[..equals]].Add(line[(equals + 1)..]);
        return section;
    }

    private static string Single(Dictionary<string, Dictionary<string, List<string>>> unit, string section, string key) =>
        unit[section][key].Should().ContainSingle($"[{section}] {key} is set once").Subject;

    /// <summary>The argv an <c>ExecStart</c> starts the binary with, the absolute path checked first.</summary>
    private static IReadOnlyList<string> ExecArgs(string name)
    {
        var words = Single(Unit(name), "Service", "ExecStart").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        words[0].Should().Be(InstallPath, $"{name} starts the binary by the absolute path install.sh installs it to (plan §15e #3)");
        return words[1..];
    }

    [Fact]
    [Critical]
    public void The_timers_service_runs_collect_with_the_timer_flag_as_the_cli_parses_it()
    {
        var request = CommandLine.Parse(ExecArgs("wsl-care.service"));

        request.Should().BeOfType<Request.Collect>()
            .Which.Timer.Should().BeTrue("the timer says so with --timer; INVOCATION_ID is never read (plan §15d CI row)");
        ((Request.Collect)request).Json.Should().BeFalse("the journal gets the text report");
        Single(Unit("wsl-care.service"), "Service", "Type").Should().Be("oneshot");
        Unit("wsl-care.service").Should().NotContainKey("Install", "started by its timer only, never enabled on its own");
    }

    /// <summary>The cgroup ceiling covers every child of the run (npm, dotnet, pip, the docker CLIs, the folder walk):
    /// plan §8's 256M would OOM-kill a child mid-cleanup (E4 review, 2026-10-03).</summary>
    /// <summary>Plan E14 S2b: the watch unit starts <c>watch --timer</c> — the only watch that may let A19 act — as the CLI parses it.</summary>
    [Fact]
    [Critical]
    public void The_watch_service_runs_watch_with_the_timer_flag_as_the_cli_parses_it()
    {
        var request = CommandLine.Parse(ExecArgs("wsl-care-watch.service"));

        request.Should().BeOfType<Request.Watch>().Which.Timer.Should().BeTrue("the watch timer says so with --timer, never the environment");
        ((Request.Watch)request).Json.Should().BeFalse("the journal gets the text line");
        Single(Unit("wsl-care-watch.service"), "Service", "Type").Should().Be("oneshot");
        Unit("wsl-care-watch.service").Should().NotContainKey("Install", "started by its timer only, never enabled on its own");
    }

    /// <summary>Own code review 2026-10-09: in a <c>[Timer]</c> section an EMPTY assignment of ANY time setting resets EVERY time setting
    /// before it (systemd.timer(5): "the list of timers is reset (both monotonic timers and OnCalendar= timers)"), so a drop-in that
    /// cleared its second setting after setting its first lost the first — the watch timer kept only <c>OnUnitActiveSec</c>, which
    /// never fires for a service that never ran. Every drop-in clears once, before any value.</summary>
    [Fact]
    [Critical]
    public void No_timer_drop_in_clears_a_time_setting_after_it_set_one()
    {
        foreach (var name in Core.Systemd.UnitDropIns.Units.Where(n => n.EndsWith(".timer", StringComparison.Ordinal)))
        {
            var lines = Core.Systemd.UnitDropIns.Defaults(name).Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("On", StringComparison.Ordinal)).ToList();
            var firstValue = lines.FindIndex(l => !l.EndsWith('='));
            var lastReset = lines.FindLastIndex(l => l.EndsWith('='));

            firstValue.Should().BeGreaterThanOrEqualTo(0, $"{name}'s drop-in sets a time");
            lastReset.Should().BeLessThan(firstValue, $"{name}: a reset after a value wipes that value ({string.Join(" | ", lines)})");
        }
    }

    [Fact]
    [Critical]
    public void The_detached_run_s_template_runs_its_instance_s_request_as_the_cli_parses_it()
    {
        var words = ExecArgs("wsl-care-act@.service");
        words.Should().Equal("act", "--request", "%i");
        var request = CommandLine.Parse([.. words.Select(w => w == "%i" ? "20261004T120000Z-4321" : w)]);

        request.Should().Be(new Request.ActFromRequest(Core.Records.RunId.TryParse("20261004T120000Z-4321")!), "systemd puts the instance name — the run id — where %i stands");
        var unit = Unit("wsl-care-act@.service");
        Single(unit, "Service", "Type").Should().Be("oneshot");
        Single(unit, "Service", "TimeoutStartSec").Should().Be("infinity", "a confirm is never time-killed as a whole (§15f #9, §15k #0)");
        unit["Service"].Should().NotContainKey("CollectMode", "systemd 255 ignores it there — \"Unknown key name 'CollectMode' in section 'Service', ignoring.\" (daemon 0.1.0, POST_DEPLOY item 7)");
        unit["Unit"].Should().ContainKey("CollectMode", "systemd.unit(5) reads CollectMode= in [Unit] only");
        Single(unit, "Unit", "CollectMode").Should().Be("inactive-or-failed", "a finished instance never lingers in systemctl --failed (§15k #8)");
        unit.Should().NotContainKey("Install", "started by --detach only, never enabled");
    }

    /// <summary>E7.S2c review N-4 as REVERSED by the E7.S2b/S2c review (C-H2): no unit's start limit may kill its own run before
    /// its worst case, and no run may hang forever. A <c>oneshot</c> unit's start IS the whole run: either <c>infinity</c> (the
    /// detached confirm, never time-killed as a whole — the progress watchdog ends a hang) or a limit at least the DERIVED worst
    /// case of a timer run (wsl-care.service: every command template once at its ceiling with its drains, the two walks, a
    /// margin). A <c>simple</c> unit's start ends when its process starts, a worst case of zero that systemd's default is above.
    /// The old <c>TimeoutStartSec=10min</c> was below one A7 prune (<c>docker.pruneTimeoutSeconds</c>, 15 min).</summary>
    [Fact]
    [Critical]
    public void Every_unit_s_start_limit_is_infinity_or_above_the_worst_case_of_its_run()
    {
        foreach (var name in ShippedFiles.UnitNames.Where(n => n.EndsWith(".service", StringComparison.Ordinal)))
        {
            var service = Unit(name)["Service"];
            var type = Single(Unit(name), "Service", "Type");
            if (type == "oneshot")
            {
                var limit = Single(Unit(name), "Service", "TimeoutStartSec");
                // Plan E14 S2b: each run's OWN derived worst case — the watch's is a sample and A19's signals, not a full run.
                var worst = name == "wsl-care-watch.service" ? Core.Config.RunBudget.WatchRunWorstCase(Core.Config.Tuning.Default.Config) : Core.Config.RunBudget.TimerRunWorstCase(Core.Config.Tuning.Default.Config);
                (limit == "infinity" || (limit.EndsWith("min", StringComparison.Ordinal) && TimeSpan.FromMinutes(int.Parse(limit[..^3], System.Globalization.CultureInfo.InvariantCulture)) >= worst))
                    .Should().BeTrue($"{name}: TimeoutStartSec={limit} must be infinity or at least the derived worst case {worst.TotalMinutes:0} min");
            }
            else
            {
                type.Should().Be("simple", $"{name}: the only other type shipped");
                service.Should().NotContainKey("TimeoutStartSec", $"{name}: a simple unit is started once its process is, a worst case of zero");
            }
        }

        Single(Unit("wsl-care.service"), "Service", "TimeoutStartSec").Should().NotBe("infinity", "review C-H2: the timer's run has a backstop");
        Single(Unit("wsl-care-act@.service"), "Service", "TimeoutStartSec").Should().Be("infinity", "a confirm is never time-killed as a whole (§15f #9)");
    }

    // The units' SuccessExitStatus lists are held by Cli.Tests/UnitSuccessExitTests, DERIVED from the exits every recorded ending
    // of the two runs returns (retro round over PR #11, O3) — the hand-typed comparisons that stood here were circular.

    /// <summary>One service outside the slice would be missing in <c>selfCost.cpu</c> and <c>selfCost.memory</c> without a word (#230).</summary>
    [Fact]
    [Critical]
    public void Every_service_runs_in_the_one_slice_whose_cost_is_read()
    {
        foreach (var name in ShippedFiles.UnitNames.Where(n => n.EndsWith(".service", StringComparison.Ordinal)))
        {
            Single(Unit(name), "Service", "Slice").Should().Be(Core.Systemd.SystemdCommands.OwnSlice, name);
        }
    }

    [Fact]
    [Critical]
    public void The_installer_installs_exactly_the_units_this_repository_ships()
    {
        var script = File.ReadAllText(ShippedFiles.InstallScript);
        var match = UnitsLine().Match(script);
        match.Success.Should().BeTrue("install.sh declares its units on one readonly line");
        var installed = match.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var shipped = Directory.GetFiles(ShippedFiles.SystemdDirectory).Select(Path.GetFileName).ToList();

        installed.Should().BeEquivalentTo(shipped, "a unit added to src_daemon/systemd must be installed, and the installer installs nothing it does not ship");
        installed.Should().BeEquivalentTo(ShippedFiles.UnitNames, "the harness packs the same list");
    }

    [Fact]
    [Critical]
    public void The_shipped_machine_layer_is_valid_sets_nothing_and_its_documented_example_is_valid_too()
    {
        var shipped = File.ReadAllBytes(ShippedFiles.MachineConfig);

        var loaded = Load(shipped);

        loaded.Should().BeOfType<ConfigLoadResult.Valid>("an invalid machine layer would make every run observe-only");
        loaded.Config.Entries.Should().OnlyContain(e => e.Layer == ConfigLayer.Default, "it is deliberately empty: every value stays the binary's default");

        // A file of negative assertions needs one positive: the example its own comment offers, uncommented.
        var example = Regex.Match(Encoding.UTF8.GetString(shipped), @"^//\s+(\{ ""dryRun"".*\})\s*$", RegexOptions.Multiline);
        example.Success.Should().BeTrue("machine.json documents an example line");
        var withExample = Load(Encoding.UTF8.GetBytes(example.Groups[1].Value));
        withExample.Should().BeOfType<ConfigLoadResult.Valid>("the documented example passes the real validator");
        withExample.Config.Entries.Where(e => e.Layer == ConfigLayer.Machine).Select(e => e.Key.Name)
            .Should().BeEquivalentTo(["dryRun", "volumes.anonymousMaxGb"], "the loader reads this file's shape and applies it as the machine layer");
    }

    private static ConfigLoadResult Load(byte[] machine) =>
        ConfigLoader.Load(
        [
            (ConfigLoader.DefaultsFile, new FileReadResult.Content(ConfigLoader.EmbeddedDefaults())),
            (new ConfigLayerFile(ConfigLayer.Machine, "/etc/wsl-care/config.json"), new FileReadResult.Content(machine)),
        ]);

    [GeneratedRegex("""^readonly UNITS="([^"]+)"$""", RegexOptions.Multiline)]
    private static partial Regex UnitsLine();
}
