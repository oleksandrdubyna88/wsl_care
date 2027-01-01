using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Claims;
using System.Security.Principal;

using FluentAssertions;

using WslCare.Core.Files;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Files;

/// <summary>
/// Plan §15r <i>E9.S2a gate round</i> — what the coai code round on the seam found: a folder swapped for a link between its check
/// and the open (Windows: the open is by path), a destination folder swapped while the archive creates in it, a Windows folder
/// flush that never reached the disk, a Windows source of another account, and a folder handle only <see cref="PhysicalFileSystem"/>
/// could make. The swap rows run on both systems: Linux acts through descriptors, so the swap reaches nothing there either.
/// </summary>
public sealed partial class ArchiveFilesTests
{
    private const string MyAccount = "S-1-5-21-1000-2000-3000-1001";
    private const string OwnHome = "/home/me";
    private const string Neighbour = OwnHome + "-too/.claude";
    private const string AdministratorsGroup = "S-1-5-32-544";

    /// <summary>Finding 3: the folder holding a quarantined file is renamed away and a link to another folder put at its name AFTER
    /// the way was checked — the removal must never hash-and-remove the file the link leads to (same name, same bytes, outside the
    /// agent's folder, never judged by the policy).</summary>
    [Fact]
    [Critical]
    public void A_folder_swapped_for_a_link_after_its_check_never_removes_the_file_the_link_leads_to()
    {
        var quarantined = Write($"{Layout}/projects/p/s12.jsonl.wsl-care-q-r1", "twelve");
        var copy = Write($"{Base}/claude-code/s12.jsonl", "twelve");
        var elsewhere = Write("/srv/elsewhere/s12.jsonl.wsl-care-q-r1", "twelve");
        Assert.SkipUnless(CanLink(), "this account may not create a directory link here");
        var swapped = SwapAtTheCheck(On($"{Layout}/projects/p"), On("/srv/elsewhere"));

        var removal = Files.RemoveVerified(On(Layout), quarantined, Sha("twelve"), copy, Removal);

        swapped().Should().BeTrue("own review round M6: the swap happened between the check and the act");
        File.Exists(elsewhere).Should().BeTrue($"the file behind the link was never judged (the removal answered {removal})");
        File.ReadAllText(elsewhere).Should().Be("twelve");
        removal.Should().NotBeOfType<VerifiedRemoval.Removed>("the act follows the judged real path, and a link on it refuses (Linux: O_NOFOLLOW from the root; Windows: not in place)");
        File.Exists(On($"{Layout}/projects/p-moved/s12.jsonl.wsl-care-q-r1")).Should().BeTrue("the judged file was not removed through a refused act either");
    }

    /// <summary>Findings 3 and 4: the destination folder, held open by the archive, is swapped for a link to another folder — a create
    /// in it must never land behind the link (Windows: the held handle refuses the rename; Linux: the create goes through the descriptor).</summary>
    [Fact]
    [Critical]
    public void A_destination_folder_swapped_for_a_link_while_held_never_receives_a_file_through_the_link()
    {
        using var folder = Folder("codex", "2026", "11");
        var elsewhere = On("/srv/elsewhere-dest");
        Directory.CreateDirectory(elsewhere);
        Assert.SkipUnless(CanLink(), "this account may not create a directory link here");
        var swapped = TrySwap(folder.Path, elsewhere);
        if (OperatingSystem.IsWindows())
        {
            swapped.Should().BeFalse("the held folder handle refuses its rename, so the policy's verdict on the path stays true until the create");
        }

        if (Files.CreateExclusive(folder, "r.jsonl", BaseScope) is ExclusiveFile.Created created)
        {
            created.Stream.Dispose();
        }

        Directory.EnumerateFileSystemEntries(elsewhere).Should().BeEmpty($"nothing is created behind a link (the swap {(swapped ? "happened" : "was refused")})");
    }

    /// <summary>Finding 5: a Windows session file is copied only when THIS account owns it, as on Linux; an owner that could not be
    /// read refuses too.</summary>
    [Fact]
    [Critical]
    public void A_windows_session_file_another_account_owns_is_never_copied()
    {
        var mine = new ArchiveSourceRules.WindowsSource(true, 0x20, 1, MyAccount);
        var me = new ArchiveSourceRules.WindowsAccount(MyAccount, false);

        ArchiveSourceRules.WindowsProblem("s.jsonl", mine, me).Should().BeEmpty();
        ArchiveSourceRules.WindowsProblem("s.jsonl", mine with { Owner = AdministratorsGroup }, me).Should().Contain("not owned by this account");
        ArchiveSourceRules.WindowsProblem("s.jsonl", mine with { Owner = string.Empty }, new(string.Empty, true)).Should().Contain("not owned by this account");
        ArchiveSourceRules.WindowsProblem("s.jsonl", mine with { Links = 2 }, me).Should().Contain("2 links");
        ArchiveSourceRules.WindowsProblem("s.jsonl", mine with { Attributes = 0x400 }, me).Should().Contain("not a regular file");
        ArchiveSourceRules.WindowsProblem("s.jsonl", mine with { Ok = false }, me).Should().Contain("could not be read");
    }

    /// <summary>#220: an administrator's elevated agent leaves sessions that the Administrators group owns. Only that group is accepted, and every
    /// other check stays.</summary>
    [Fact]
    [Critical]
    public void The_administrators_group_may_own_a_session_in_an_administrators_own_profile_and_nothing_else_is_relaxed()
    {
        var elevated = new ArchiveSourceRules.WindowsSource(true, 0x20, 1, AdministratorsGroup) { InOwnProfile = true };
        var me = new ArchiveSourceRules.WindowsAccount(MyAccount, true);

        ArchiveSourceRules.WindowsProblem("s.jsonl", elevated, me).Should().BeEmpty();
        ArchiveSourceRules.WindowsProblem("s.jsonl", elevated with { InOwnProfile = false }, me).Should().Contain("not owned by this account");
        ArchiveSourceRules.WindowsProblem("s.jsonl", elevated, me with { IsAdministrator = false }).Should().Contain("not owned by this account");
        ArchiveSourceRules.WindowsProblem("s.jsonl", elevated with { Owner = "S-1-5-21-1000-2000-3000-1002" }, me).Should().Contain("not owned by this account");
        ArchiveSourceRules.WindowsProblem("s.jsonl", elevated with { Owner = "S-1-5-18" }, me).Should().Contain("not owned by this account");
        ArchiveSourceRules.WindowsProblem("s.jsonl", elevated with { Links = 2 }, me).Should().Contain("2 links");
        ArchiveSourceRules.WindowsProblem("s.jsonl", elevated with { Attributes = 0x400 }, me).Should().Contain("not a regular file");
    }

    /// <summary>Without elevation, UAC leaves the group in the token for denials only.</summary>
    [Theory]
    [Critical]
    [InlineData(ClaimTypes.GroupSid, AdministratorsGroup, true)]
    [InlineData(ClaimTypes.DenyOnlySid, AdministratorsGroup, true)]
    [InlineData(ClaimTypes.GroupSid, "S-1-5-32-545", false)]
    [InlineData(ClaimTypes.Name, AdministratorsGroup, false)]
    public void An_administrator_is_known_by_the_group_in_its_token_elevated_or_not(string type, string value, bool administrator) =>
        ArchiveSourceRules.IsAdministrator([new Claim(ClaimTypes.GroupSid, "S-1-1-0"), new Claim(type, value)]).Should().Be(administrator);

    [Fact]
    [Critical]
    public void On_windows_a_file_of_the_administrators_group_is_opened_in_the_own_profile_only()
    {
        var session = Write($"{Layout}/projects/p/elevated.jsonl", "mine");
        var outside = Write($"{Neighbour}/elevated.jsonl", "in the profile of a name that begins like mine");
        Assert.SkipUnless(OperatingSystem.IsWindows() && GiveToAdministrators(session) && GiveToAdministrators(outside), "only an elevated Windows process may make the Administrators group an owner");

        using (var opened = Files.OpenSource(On(Layout), session).Should().BeOfType<SourceOpen.Opened>().Subject.Stream)
        {
            opened.Length.Should().Be(4);
        }

        Files.OpenSource(On(Neighbour), outside).Should().BeOfType<SourceOpen.Refused>().Which.Why.Should().Contain("not owned by this account");
    }

    [SupportedOSPlatform("windows")]
    private static bool GiveToAdministrators(string path)
    {
        try
        {
            var file = new FileInfo(path);
            var security = file.GetAccessControl(AccessControlSections.Owner);
            security.SetOwner(new SecurityIdentifier(AdministratorsGroup));
            file.SetAccessControl(security);
            return true;
        }
        catch (Exception e) when (e is InvalidOperationException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Finding 0's extraction keeps every Linux row: regular, one link, this account's.</summary>
    [Fact]
    [Critical]
    public void A_linux_session_file_is_copied_only_when_regular_of_one_link_and_this_accounts()
    {
        var mine = BeneathWrites.LinuxStatus.None with { Known = true, Type = BeneathWrites.LinuxStatus.Regular, Links = 1, Owner = 1000 };

        ArchiveSourceRules.LinuxProblem("s.jsonl", mine, 1000).Should().BeEmpty();
        ArchiveSourceRules.LinuxProblem("s.jsonl", mine with { Owner = 0 }, 1000).Should().Contain("owned by uid 0");
        ArchiveSourceRules.LinuxProblem("s.jsonl", mine with { Links = 3 }, 1000).Should().Contain("3 links");
        ArchiveSourceRules.LinuxProblem("s.jsonl", mine with { Type = 0x1000 }, 1000).Should().Contain("not a regular file");
        ArchiveSourceRules.LinuxProblem("s.jsonl", mine with { Known = false }, 1000).Should().Contain("could not be read");
    }

    /// <summary>Whether this account may make a directory link in the sandbox (Windows: a symbolic link or a junction).</summary>
    private bool CanLink()
    {
        var target = On("/srv/link-probe-target");
        Directory.CreateDirectory(target);
        var probe = On("/srv/link-probe");
        var made = DirectoryLinks.TryCreate(probe, target);
        if (made)
        {
            Directory.Delete(probe);
        }

        return made;
    }

    /// <summary>At the seam's <see cref="ArchiveFileStep.PathChecked"/> step (once): <paramref name="folder"/> renamed away and a link
    /// to <paramref name="target"/> put at its name. The answer says whether it fired — own review round M6: a test whose premise
    /// never happened must not pass.</summary>
    private Func<bool> SwapAtTheCheck(string folder, string target)
    {
        var done = false;
        _fault = (step, _) =>
        {
            if (step == ArchiveFileStep.PathChecked && !done)
            {
                done = true;
                TrySwap(folder, target).Should().BeTrue("the swap is the test's premise");
            }
        };
        return () => done;
    }

    private static bool TrySwap(string folder, string target)
    {
        try
        {
            Directory.Move(folder, folder + "-moved");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }

        return DirectoryLinks.TryCreate(folder, target);
    }
}
