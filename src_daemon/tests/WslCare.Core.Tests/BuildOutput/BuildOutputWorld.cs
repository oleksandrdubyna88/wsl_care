using System.Diagnostics;

using WslCare.Core.BuildOutput;
using WslCare.Core.Config;
using WslCare.Core.Processes;
using WslCare.Core.Processes.Policy;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.BuildOutput;

/// <summary>A sandbox home with a real git repository and one built project, seen 40 days after its build (a file's creation time cannot be set).</summary>
internal sealed class BuildOutputWorld : IDisposable
{
    public const string Project = "/home/me/git/repo/App";
    public const string Bin = Project + "/bin/Debug/net10.0/";
    public const string Obj = Project + "/obj/Debug/net10.0/";

    private readonly LinuxSandbox _sandbox = new("build-output");

    public Core.Files.PhysicalFileSystem Files => _sandbox.Files;

    public Core.Hosting.LinuxHostPaths Paths => _sandbox.Paths;

    public BuildOutputWorld()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() && File.Exists("/usr/bin/git"), "the cleanup works inside Linux, with the system's git");
        Write("/home/me/git/repo/.gitignore", "bin/\nobj/\n");
        Write(Project + "/App.csproj", "<Project />");
        Write(Project + "/appsettings.json", "{ \"a\": 1 }");
        Directory.CreateDirectory(OnDisk("/home/me/git/repo/.git"));
        Git("init", "-q");
        Git("add", ".");
        foreach (var built in new[] { "App.dll", "App.pdb", "App.deps.json", "App.runtimeconfig.json", "Lib.dll", "appsettings.json", "App" })
        {
            Write(Bin + built, built switch { "appsettings.json" => "{ \"a\": 1 }", "App" => "\u007fELF", _ => built });
        }

        Write(Bin + "Lib.deps.json", "the SDK copies it without a line in its record");
        Write(Bin + "Package.dll", "package");
        Write("/home/me/.nuget/packages/package/1.0.0/lib/Package.dll", "package");
        Write(Obj + "App.AssemblyInfo.cs", "// generated");
        Write(Obj + "apphost", "\u007fELF");
        Write(Obj + "App.csproj.FileListAbsolute.txt", string.Join('\n', new[] { "App.dll", "App.pdb", "App.deps.json", "App.runtimeconfig.json", "Lib.dll", "appsettings.json", "App" }.Select(f => Bin + f)) + "\n");
        Link("/proc/self/cwd", "/");
    }

    public DateTimeOffset Now { get; } = DateTimeOffset.UtcNow.AddDays(40);

    public string OnDisk(string path) => _sandbox.Paths.DistroPath(path);

    public void Write(string path, string text) => _sandbox.Write(path, text);

    public void Link(string path, string target)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(OnDisk(path))!);
        File.CreateSymbolicLink(OnDisk(path), target);
    }

    /// <summary>One more line in the SDK's record.</summary>
    public void Record(string path) => File.AppendAllText(OnDisk(Obj + "App.csproj.FileListAbsolute.txt"), path + "\n");

    /// <summary>Nothing in a locked folder can be removed.</summary>
    public void Lock(string folder, bool locked)
    {
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(OnDisk(folder), UnixFileMode.UserRead | UnixFileMode.UserExecute | (locked ? UnixFileMode.None : UnixFileMode.UserWrite));
        }
    }

    public void WrittenLater(string path, TimeSpan later) => File.SetLastWriteTimeUtc(OnDisk(path), DateTime.UtcNow + later);

    public void Git(params string[] arguments)
    {
        using var git = Process.Start(new ProcessStartInfo("/usr/bin/git", arguments) { WorkingDirectory = OnDisk("/home/me/git/repo"), RedirectStandardError = true })!;
        git.WaitForExit(30_000);
        if (git.ExitCode != 0)
        {
            throw new InvalidOperationException(git.StandardError.ReadToEnd());
        }
    }

    /// <summary>The same repository, as old and as built, in another folder.</summary>
    public void CopyRepositoryTo(string folder)
    {
        const string repository = "/home/me/git/repo";
        foreach (var inner in Directory.EnumerateDirectories(OnDisk(repository), "*", SearchOption.AllDirectories))
        {
            Directory.CreateDirectory(OnDisk(folder) + inner[OnDisk(repository).Length..]);
        }

        foreach (var file in Directory.EnumerateFiles(OnDisk(repository), "*", SearchOption.AllDirectories))
        {
            var copy = OnDisk(folder) + file[OnDisk(repository).Length..];
            File.Copy(file, copy);
            if (file.EndsWith("FileListAbsolute.txt", StringComparison.Ordinal))
            {
                File.WriteAllText(copy, File.ReadAllText(file).Replace(repository, folder, StringComparison.Ordinal));
            }
        }
    }

    public BuildOutputScan Scan(Func<BuildOutputSettings, BuildOutputSettings>? change = null, Core.Files.IBuildFolderFiles? folders = null, Core.Hosting.LinuxHostPaths? paths = null)
    {
        var settings = BuildOutputSettings.From(ConfigLoader.Load(_sandbox.Paths, _sandbox.Files).Config);
        return new BuildOutputScan(paths ?? _sandbox.Paths, _sandbox.Files, folders ?? _sandbox.Files, new ProcessCommandRunner(CommandPolicy.Product), change?.Invoke(settings) ?? settings, Now);
    }

    /// <summary>Every file below the home but git's own, as the distribution spells it.</summary>
    public IReadOnlyList<string> Everything() =>
        [.. Directory.EnumerateFiles(OnDisk("/home/me"), "*", SearchOption.AllDirectories).Select(_sandbox.Paths.ToDistro).Where(f => !f.Contains("/.git/", StringComparison.Ordinal)).Order(StringComparer.Ordinal)];

    public void Dispose() => _sandbox.Dispose();
}
