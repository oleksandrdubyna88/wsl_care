namespace WslCare.Core.Processes.Policy;

/// <summary>One command that is never run, by anything — automatic or a button (plan §5 <i>Never</i>, §15c #3).</summary>
/// <param name="Id">A stable short name (the refusal, the tests).</param>
/// <param name="Description">The rule as a person reads it.</param>
/// <param name="Matches">Whether an argv (the executable first) is this command.</param>
public sealed record NeverRule(string Id, string Description, Func<IReadOnlyList<string>, bool> Matches);

/// <summary>
/// The never-list as CODE: every rule is asked of every argv before any template is (deny wins), of the argv as given
/// and — for the two wrappers the product uses, <c>runuser</c> and a command inside a session of WSL containers
/// (<see cref="WslContainers.WslcArgv"/>) — of the command it wraps. No template, catalogue or caller can switch a rule off.
/// </summary>
/// <remarks>
/// <para>Deliberately BROADER than the plan's list where breadth costs nothing: no action deletes a file by a command
/// (deletion goes through <c>IFileSystem</c> and its <c>DeletionPolicy</c>), so <c>rm</c> is never run at all rather than
/// "never under <c>~/git</c>"; no action needs <c>docker system prune</c> in any form or <c>docker volume prune</c> in any
/// form; a command that runs another command (<c>sudo</c>, <c>env</c>, <c>xargs</c>, <c>nohup</c>, …) would hide its
/// payload from these rules, so it is never run either, except <c>runuser</c> in its one fixed shape, whose payload is
/// judged here too.</para>
/// <para>One deletion by a command passes: <see cref="WslContainers.VolumeFileRemoval"/>, token by token, and only inside such a session.
/// <c>IFileSystem</c> cannot reach the files there.</para>
/// <para>PowerShell is the one interpreter the product starts, and only as a CLOSED set
/// (<see cref="Health.HealthCommands.FixedScripts"/>): the Windows clock probe (E2.S3) and the Windows disk script (E15.S1,
/// PLAN_disk_health.md §3.1) and the look at the caller of WSL containers, each a fixed script with no slot — and since E15.S1b the same disk script under the bare
/// <c>pwsh.exe</c> (the MSI PowerShell 7), never the clock probe under it. An argv naming PowerShell (<c>powershell</c> or <c>pwsh</c>,
/// any path or extension) is refused unless it is EXACTLY one of them — the program as the product spells it AND every
/// argument, under the configuration in force — so a third script, a variant of one of them, <c>-File</c>,
/// <c>-EncodedCommand</c>, a trailing argument, or the right arguments under another PowerShell program never run.</para>
/// </remarks>
public static class NeverList
{
    private static readonly string[] PosixShells = ["sh", "bash", "rbash", "dash", "zsh", "ksh", "mksh", "pdksh", "ash", "csh", "tcsh", "fish", "busybox", "yash", "elvish", "nu"];
    private static readonly string[] Deleters = ["rm", "rmdir", "unlink", "shred", "srm", "wipe", "del", "erase", "rd", "trash", "trash-put", "gio", "truncate", "mv", "remove-item"];
    private static readonly string[] Wrappers = ["sudo", "su", "doas", "pkexec", "env", "nohup", "setsid", "xargs", "chroot", "nsenter", "unshare", "timeout", "nice", "ionice", "stdbuf", "script", "flock", "watch", "chrt", "taskset", "systemd-run", "start-process", "runas", "wsl"];
    private static readonly string[] NameKillers = ["pkill", "killall", "taskkill", "skill", "pgrep"];
    /// <summary>The folder names that mark an AI agent's folder in an argument — DERIVED from the agent catalogue (E7.S1), so an
    /// agent added there is protected here too; Claude's roaming <c>Claude</c> folder is the adjacency rule below.</summary>
    private static readonly IReadOnlyList<string> AgentFolders = Agents.AgentCatalogue.NeverListNames;

    private const string DeleteByCommand = "delete-by-command";

    public static IReadOnlyList<NeverRule> Rules { get; } =
    [
        new("control-characters", "an argument holding a control character (a newline, a NUL, an escape)", argv => argv.Any(a => a.Any(char.IsControl))),
        new("shell", "a shell in any form - sh -c, bash -c, bash -ic, cmd /c, or a script (plan §15c #3: no shell anywhere)", IsShellCommandString),
        new("powershell", "PowerShell with anything but an exact member of its closed set of fixed scripts - the Windows clock probe, the look at the caller of WSL containers, and the Windows disk script under powershell.exe or the bare pwsh.exe (the MSI PowerShell 7) - never the clock probe under pwsh.exe (no -File, no other script, no variant)", IsForeignPowerShell),
        new("inline-code", "an interpreter given inline code: python -c, perl -e, node -e, ruby -e, php -r, awk", IsInlineCode),
        new("git-worktree-prune", "git worktree prune - it unregisters every worktree created from Windows (plan §3, §5)", IsGitWorktreePrune),
        new("docker-system-prune", "docker system prune, in any form (plan §5: never -a; no action needs any form)", argv => IsDocker(argv, "system", "prune")),
        new("docker-volume-prune", "docker volume prune, in any form (plan §5; A4 removes a re-checked list by name)", argv => IsDocker(argv, "volume", "prune")),
        new("drop-caches-not-1", "vm.drop_caches with any value but 1, or any write to /proc/sys/vm/drop_caches (plan §5 A1)", IsDropCachesNotOne),
        new("sysctl-from-file", "sysctl loading settings from a file (-p, --load, --system): its values are not in the argv", IsSysctlFromFile),
        new("wsl-shutdown", "wsl --shutdown (or --terminate, --unregister) from inside the VM (plan §5)", IsWslShutdown),
        new(DeleteByCommand, "a command that deletes or moves files (rm, rmdir, unlink, shred, mv, find -delete, rsync --delete): files go only through IFileSystem and its DeletionPolicy", IsDeleteByCommand),
        new("protected-path", "a path under ~/git, an AI agent's folder or Claude's temp folder as an argument, to any command (plan §5)", argv => argv.Skip(1).Any(IsProtectedPath)),
        new("sparse-vhd", "enabling sparseVhd (--set-sparse, sparseVhd=) - it corrupted disks and blocks compaction (plan §3 0.1)", argv => argv.Any(a => Has(a, "sparsevhd") || Has(a, "--set-sparse"))),
        new("auto-memory-reclaim-gradual", "autoMemoryReclaim=gradual - it hangs with systemd + Docker Desktop (plan §3 0.1)", argv => argv.Any(a => Has(a, "automemoryreclaim")) && argv.Any(a => Has(a, "gradual"))),
        new("command-wrapper", "a command that runs another command (sudo, su, env, xargs, nohup, timeout, ...); runuser only in its one fixed shape", IsWrapper),
        new("wslc-removal", "wslc with a prune, a forced removal, the removal of a volume, or the end of a session: only one container or image by its id, unforced", IsWslcRemoval),
        new("wslc-session", "a command inside a session of WSL containers in any but its one fixed shape, with a time limit inside", IsForeignWslcSession),
        new("kill-by-name", "killing processes by name (pkill, killall, taskkill /IM): only a pid the product identified", argv => NameKillers.Contains(Exe(argv))),
    ];

    /// <summary>The first rule <paramref name="argv"/> breaks, or <c>null</c> when it breaks none.</summary>
    public static NeverRule? FirstBroken(IReadOnlyList<string> argv) => argv.Count == 0 ? null : Rules.FirstOrDefault(r => r.Matches(argv)) ?? FirstBrokenInside(argv);

    /// <summary>The first rule broken by the command that <paramref name="argv"/> runs inside a session of WSL containers.</summary>
    private static NeverRule? FirstBrokenInside(IReadOnlyList<string> argv) =>
        WslContainers.WslcArgv.Payload(argv) is not { } payload ? null
        : WslContainers.VolumeFileRemoval.HasTheOneShape(payload) ? Rules.FirstOrDefault(r => r.Id != DeleteByCommand && r.Matches(payload))
        : Rules.FirstOrDefault(r => r.Matches(payload));

    /// <summary>The executable's bare name, lowercased, without a directory or a Windows program extension.</summary>
    public static string Exe(IReadOnlyList<string> argv)
    {
        var name = argv[0].Replace('\\', '/');
        name = name[(name.LastIndexOf('/') + 1)..].ToLowerInvariant();
        foreach (var extension in new[] { ".exe", ".com", ".bat", ".cmd", ".ps1" })
        {
            if (name.EndsWith(extension, StringComparison.Ordinal) && name.Length > extension.Length)
            {
                return name[..^extension.Length];
            }
        }

        return name;
    }

    /// <summary>A shell in ANY form — a command string (<c>-c</c>, <c>-ic</c>, <c>/c</c>) or a script file alike: the
    /// product never needs one (plan §15c #3: no shell anywhere).</summary>
    private static bool IsShellCommandString(IReadOnlyList<string> argv) => Exe(argv) is "cmd" || PosixShells.Contains(Exe(argv));

    /// <summary>PowerShell with anything but one of the closed set's argv, program and arguments alike.</summary>
    private static bool IsForeignPowerShell(IReadOnlyList<string> argv) =>
        Exe(argv) is "powershell" or "pwsh"
        && !Health.HealthCommands.FixedScripts.Any(script => argv.SequenceEqual(script.Argv, StringComparer.Ordinal));

    private static bool IsInlineCode(IReadOnlyList<string> argv)
    {
        var exe = Exe(argv);
        var flags = InlineCodeFlags(exe);
        return exe is "awk" or "gawk" or "mawk" or "nawk" or "osascript" || argv.Skip(1).Any(a => flags.Any(f => a.StartsWith(f, StringComparison.Ordinal)));
    }

    /// <summary>The flags with which <paramref name="exe"/> takes inline code; none for any other executable.</summary>
    private static string[] InlineCodeFlags(string exe) => exe switch
    {
        _ when exe.StartsWith("python", StringComparison.Ordinal) || exe is "py" or "pypy" or "pypy3" => ["-c"],
        _ when exe.StartsWith("perl", StringComparison.Ordinal) => ["-e", "-E"],
        "node" or "nodejs" or "deno" or "bun" => ["-e", "--eval", "-p", "--print", "eval"],
        "ruby" => ["-e"],
        "php" => ["-r"],
        "lua" or "luajit" => ["-e"],
        _ => [],
    };

    private static bool IsGitWorktreePrune(IReadOnlyList<string> argv)
    {
        var lower = argv.Skip(1).Select(a => a.ToLowerInvariant()).ToList();
        var worktree = lower.IndexOf("worktree");
        return Exe(argv) == "git" && worktree >= 0 && lower.Skip(worktree + 1).Contains("prune");
    }

    /// <summary>Docker with <paramref name="noun"/> then <paramref name="verb"/> among its words, in that order.</summary>
    private static bool IsDocker(IReadOnlyList<string> argv, string noun, string verb)
    {
        var lower = argv.Skip(1).Select(a => a.ToLowerInvariant()).ToList();
        var at = lower.IndexOf(noun);
        return Exe(argv) is "docker" or "com.docker.cli" or "podman" && at >= 0 && lower.Skip(at + 1).Contains(verb);
    }

    private static bool IsDropCachesNotOne(IReadOnlyList<string> argv) =>
        argv.Any(a => Has(a, "/proc/sys/vm/drop_caches") || DropCachesValue(a) is { } value && value != "1");

    /// <summary>The value after <c>vm.drop_caches=</c> (or <c>vm/drop_caches=</c>) in an argument; <c>null</c> when it names none.</summary>
    private static string? DropCachesValue(string argument)
    {
        var lower = argument.ToLowerInvariant().Replace('/', '.');
        var at = lower.IndexOf("drop_caches", StringComparison.Ordinal);
        return at < 0 ? null : lower[(at + "drop_caches".Length)..].TrimStart().TrimStart('=').Trim();
    }

    private static bool IsSysctlFromFile(IReadOnlyList<string> argv) => Exe(argv) == "sysctl" && argv.Skip(1).Any(IsSysctlLoadFlag);

    /// <summary>A sysctl flag that loads settings from a file: <c>-p</c>, <c>-f</c>, <c>--load[=…]</c>, <c>--system</c>, or a
    /// bundle of short flags holding <c>p</c>.</summary>
    private static bool IsSysctlLoadFlag(string flag) =>
        flag is "-p" or "-f" or "--load" or "--system" || flag.StartsWith("--load=", StringComparison.Ordinal) || IsShortFlagBundleWith(flag, 'p');

    private static bool IsShortFlagBundleWith(string flag, char letter) =>
        flag.StartsWith('-') && !flag.StartsWith("--", StringComparison.Ordinal) && flag.Contains(letter);

    private static bool IsWslShutdown(IReadOnlyList<string> argv) =>
        Exe(argv) == "wsl" && argv.Skip(1).Any(a => a.ToLowerInvariant() is "--shutdown" or "--terminate" or "-t" or "--unregister");

    /// <summary>The tools that delete files only in some of their forms, each with the test of its arguments (lowercased).</summary>
    private static readonly (string Exe, Func<IReadOnlyList<string>, bool> Deletes)[] DeletingForms =
    [
        ("find", rest => rest.Any(a => a is "-delete" or "-exec" or "-execdir" or "-ok" or "-okdir")),
        ("rsync", rest => rest.Any(IsRsyncDelete)),
        ("git", rest => rest.Contains("clean")),
    ];

    private static bool IsDeleteByCommand(IReadOnlyList<string> argv)
    {
        var exe = Exe(argv);
        var rest = argv.Skip(1).Select(a => a.ToLowerInvariant()).ToList();
        return Deleters.Contains(exe) || DeletingForms.Any(form => form.Exe == exe && form.Deletes(rest));
    }

    private static bool IsWslc(IReadOnlyList<string> argv) => Exe(argv) == "wslc";

    private static readonly string[] WslcRemovals = ["remove", "rm", "delete"];

    /// <summary>The words of wslc itself: those of a command inside a session are asked about on their own.</summary>
    private static bool IsWslcRemoval(IReadOnlyList<string> argv)
    {
        var own = argv.Skip(1).Select(a => a.ToLowerInvariant()).TakeWhile(a => a != "run").ToList();
        return IsWslc(argv)
            && (own.Any(a => a is "prune" or "terminate") || (own.Any(WslcRemovals.Contains) && own.Any(a => a is "volume" or "--force" || IsShortFlagBundleWith(a, 'f'))));
    }

    private static bool IsForeignWslcSession(IReadOnlyList<string> argv)
    {
        var lower = argv.Skip(1).Select(a => a.ToLowerInvariant()).ToList();
        var at = lower.IndexOf("session");
        return IsWslc(argv) && at >= 0 && at + 1 < lower.Count && !lower[at + 1].Equals("list", StringComparison.Ordinal) && WslContainers.WslcArgv.Payload(argv) is null;
    }

    private static bool IsRsyncDelete(string argument) =>
        argument.StartsWith("--delete", StringComparison.Ordinal) || argument == "--remove-source-files";

    private static bool IsWrapper(IReadOnlyList<string> argv)
    {
        var exe = Exe(argv);
        return Wrappers.Contains(exe) || (exe == "runuser" && !TargetUserArgv.HasTheOneShape(argv));
    }

    /// <summary>
    /// A path — absolute, <c>~</c>-relative, or after an <c>=</c> — at or under a protected place, recognised by its
    /// SEGMENTS so it holds for any account's home: <c>&lt;home&gt;/git</c>, an AI agent's folder, Claude's temp folder.
    /// A name may hold an <c>=</c> itself (<c>/x/.claude/a=b</c>), so the argument is judged whole AND after each <c>=</c>.
    /// </summary>
    internal static bool IsProtectedPath(string argument)
    {
        var text = argument.Replace('\\', '/');
        return IsAProtectedPlace(text) || Enumerable.Range(0, text.Length).Any(i => text[i] == '=' && IsAProtectedPlace(text[(i + 1)..]));
    }

    private static bool IsAProtectedPlace(string path) =>
        IsRooted(path) && IsProtected([.. path.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(s => s.ToLowerInvariant())]);

    /// <summary>Absolute, <c>~</c>-relative, or a Windows drive path.</summary>
    private static bool IsRooted(string path) => path.StartsWith('/') || path.StartsWith('~') || IsDrivePath(path);

    private static bool IsDrivePath(string path) => path.Length >= 2 && char.IsAsciiLetter(path[0]) && path[1] == ':';

    /// <summary>The parents of Claude's temp folder (<c>/tmp/claude</c>, <c>%TEMP%\claude</c>, <c>AppData\Roaming\Claude</c>).</summary>
    private static readonly string[] ClaudeFolderParents = ["tmp", "temp", "roaming"];

    private static bool IsProtected(IReadOnlyList<string> segments) =>
        segments.Any(AgentFolders.Contains) || ClaudeFolderParents.Any(parent => Adjacent(segments, parent, "claude")) || IsHomeGit(segments);

    /// <summary><c>~/git</c>, <c>/root/git</c>, <c>/home/&lt;user&gt;/git</c>, <c>C:/Users/&lt;user&gt;/git</c>.</summary>
    private static bool IsHomeGit(IReadOnlyList<string> segments) =>
        Enumerable.Range(0, segments.Count).Any(i => segments[i] == "git" && IsHomeEnd(segments, i));

    private static bool IsHomeEnd(IReadOnlyList<string> segments, int gitAt) =>
        (gitAt >= 1 && segments[gitAt - 1] is "~" or "root")
        || (gitAt >= 2 && segments[gitAt - 2] is "home" or "users");

    private static bool Adjacent(IReadOnlyList<string> segments, string first, string second) =>
        Enumerable.Range(0, Math.Max(segments.Count - 1, 0)).Any(i => segments[i] == first && segments[i + 1] == second);

    private static bool Has(string argument, string fragment) => argument.Contains(fragment, StringComparison.OrdinalIgnoreCase);
}
