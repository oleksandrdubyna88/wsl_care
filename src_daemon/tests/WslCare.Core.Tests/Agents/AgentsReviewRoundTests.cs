using FluentAssertions;

using WslCare.Core.Agents;
using WslCare.Core.Config;
using WslCare.Core.Files;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Agents;

/// <summary>
/// The E7.S1/S2 review round (plan §15q *E7.S1/S2 review round*): two own reviews (correctness; safety/security), every finding
/// accepted. Each fact here was seen red for its real symptom before the fix.
/// </summary>
public sealed class AgentsReviewRoundTests : IDisposable
{
    /// <summary>The PATH a process started by <c>wsl.exe --exec</c> gets (measured 2026-10-05, anonymised): system folders, WSL's
    /// library folder, then Windows folders on drvfs — and NO <c>~/.local/bin</c>, NO nvm bin.</summary>
    private const string MeasuredPathShape = "/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin:/usr/games:/usr/local/games:/usr/lib/wsl/lib:/mnt/c/Program Files/Git/cmd:/mnt/c/Users/me/AppData/Roaming/npm:/mnt/c/WINDOWS/system32";

    private readonly LinuxSandbox _sandbox = new("agents-review");

    public void Dispose() => _sandbox.Dispose();

    /// <summary>The measured shape with EVERY entry inside the sandbox — this machine's own /usr/bin is never searched by a test.</summary>
    private string PathShape() => string.Join(':', MeasuredPathShape.Split(':').Select(_sandbox.Paths.DistroPath));

    // ---------- E7.S2b/S2c review round, A-L3: ONE ceiling over the whole lookup ----------

    /// <summary>A file system whose device question hangs: a PATH entry on a 9p share the host stopped serving.</summary>
    private sealed class SlowDevices(IFileSystem inner, TimeSpan delay) : DelegatingFileSystem(inner)
    {
        public override (uint Major, uint Minor)? DeviceOf(string path)
        {
            Thread.Sleep(delay);
            return base.DeviceOf(path);
        }
    }

    [Fact]
    [Additional]
    public void A_hanging_device_question_while_choosing_the_folders_is_inside_the_lookup_s_one_ceiling()
    {
        var machine = ConfigLoader.Load(
        [
            (ConfigLoader.DefaultsFile, new FileReadResult.Content(ConfigLoader.EmbeddedDefaults())),
            (new ConfigLayerFile(ConfigLayer.Machine, "/etc/wsl-care/config.json"), new FileReadResult.Content("""{ "agents": { "lookupCeilingSeconds": 1 } }"""u8.ToArray())),
        ]).Config;
        var started = System.Diagnostics.Stopwatch.StartNew();

        using (Tuning.Use(machine))
        {
            AgentDiscovery.Discover(_sandbox.Paths, new SlowDevices(_sandbox.Files, TimeSpan.FromSeconds(4)), PathShape(), asRoot: false).Should().NotBeEmpty();
        }

        started.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(3), "review A-L3: the folder choice (a device stat per PATH entry) runs under the same 1 s ceiling as the lookups");
    }
}
