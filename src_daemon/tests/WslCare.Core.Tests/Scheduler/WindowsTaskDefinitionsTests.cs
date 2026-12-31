using System.Text;
using System.Xml.Linq;

using FluentAssertions;

using WslCare.Core.Config;
using WslCare.Core.Files;
using WslCare.Core.Scheduler;

namespace WslCare.Core.Tests.Scheduler;

/// <summary>
/// WR-D1 (PLAN_windows_runner.md §3.4, §6): the two task XMLs are a pure function of the configuration, the user's SID and the
/// staged exe's path — the principal is the user (InteractiveToken, LeastPrivilege), the action is the ABSOLUTE staged path with
/// <c>tasks run &lt;name&gt; --json</c>, the cadence and the deadline come from their keys, and the summary lines are the shape the
/// extension's <c>SUMMARY_FUNCTION</c> prints over Task Scheduler's read-back.
/// </summary>
public sealed class WindowsTaskDefinitionsTests
{
    private const string Sid = "S-1-5-21-1000000000-2000000000-3000000000-1001";

    private const string Digest = "a14ad2eb0c6f1d9e8b7a6c5d4e3f2a1b0c9d8e7f6a5b4c3d2e1f0a9b8c7d6e5f";

    private static readonly string Staged = $"C:\\Users\\user\\AppData\\Local\\wsl-care\\bin\\{Digest}\\wsl-care.exe";

    private static readonly ConfigLayerFile Machine = new(ConfigLayer.Machine, "C:\\ProgramData\\wsl-care\\config.json");

    private static readonly ConfigLayerFile User = new(ConfigLayer.User, "C:\\Users\\user\\AppData\\Roaming\\wsl-care\\config.json");

    private static EffectiveConfig Config(string machine = "{}", string user = "{}")
    {
        var loaded = ConfigLoader.Load(
        [
            (ConfigLoader.DefaultsFile, new FileReadResult.Content(ConfigLoader.EmbeddedDefaults())),
            (Machine, new FileReadResult.Content(Encoding.UTF8.GetBytes(machine))),
            (User, new FileReadResult.Content(Encoding.UTF8.GetBytes(user))),
        ]);
        loaded.IsObserveOnly.Should().BeFalse("the fixture configuration must be one the loader takes: {0}", string.Join("; ", loaded.Errors.Select(e => e.Display)));
        loaded.Notices.Should().BeEmpty("every fixture value must be taken, or the test asserts the default instead");
        return loaded.Config;
    }

    [Fact]
    [Critical]
    public void The_render_names_the_user_sid_and_the_staged_path()
    {
        var definition = WindowsTaskDefinitions.Render(WindowsTask.Watch, Config(), new TaskIdentity(Sid, Staged));

        definition.Xml.Should().Contain($"<Principal id=\"Author\"><UserId>{Sid}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>LeastPrivilege</RunLevel></Principal>")
            .And.Contain($"<Exec><Command>{Staged}</Command><Arguments>tasks run watch --json</Arguments></Exec>")
            .And.Contain("<Actions Context=\"Author\">");
        var trigger = Element(definition.Xml, "LogonTrigger");
        trigger.Element(Ns + "UserId")!.Value.Should().Be(Sid, "an unelevated user may register a logon trigger for their OWN account only");
        definition.Summary.Should().Equal(
            $"principal={Sid} logon=3 level=0",
            "trigger=logon enabled=True delay=PT60S interval=PT5M",
            "settings limit=PT20M instances=2 whenAvailable=True battery=False enabled=True",
            $"action type=0 path={Staged} args=tasks run watch --json");
    }

    /// <summary>A path or a SID is element TEXT: escaped in the XML, said as it is in the summary.</summary>
    [Fact]
    [Additional]
    public void A_path_with_xml_characters_is_escaped_in_the_xml_and_plain_in_the_summary()
    {
        const string odd = "C:\\Users\\user\\R&D <lab>\\AppData\\Local\\wsl-care\\bin\\x\\wsl-care.exe";

        var definition = WindowsTaskDefinitions.Render(WindowsTask.Watch, Config(), new TaskIdentity(Sid, odd));

        definition.Xml.Should().Contain("<Command>C:\\Users\\user\\R&amp;D &lt;lab&gt;\\AppData");
        Element(definition.Xml, "Command").Value.Should().Be(odd);
        definition.Summary[^1].Should().Be($"action type=0 path={odd} args=tasks run watch --json");
    }

    /// <summary>WR-T2 (coai plan round 4663beda, finding 0): every task runs as the reader, interactively, least privilege — and the
    /// renderer has no input for anything else.</summary>
    [Fact]
    [Critical]
    public void Every_task_runs_as_the_reader_interactive_token_least_privilege_and_never_as_system()
    {
        foreach (var task in WindowsTask.All)
        {
            var xml = WindowsTaskDefinitions.Render(task, Config(), new TaskIdentity(Sid, Staged)).Xml;

            var principals = Doc(xml).Descendants(Ns + "Principal").ToList();
            principals.Should().ContainSingle($"{task} carries exactly one principal");
            principals[0].Elements().Select(e => e.Name.LocalName).Should().Equal("UserId", "LogonType", "RunLevel");
            Value(principals[0], "UserId").Should().Be(Sid);
            Value(principals[0], "LogonType").Should().Be("InteractiveToken");
            Value(principals[0], "RunLevel").Should().Be("LeastPrivilege");
            Element(xml, "LogonTrigger").Element(Ns + "UserId")!.Value.Should().Be(Sid);
            xml.Should().NotContain("HighestAvailable").And.NotContain("S4U").And.NotContain("Password").And.NotContain("S-1-5-18").And.NotContain("ServiceAccount");
        }
    }

    private static readonly XNamespace Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";

    private static XDocument Doc(string xml) => XDocument.Parse(xml);

    private static XElement Element(string xml, string name) => Doc(xml).Descendants(Ns + name).Single();

    private static string Value(XElement parent, string name) => parent.Element(Ns + name)!.Value;
}
