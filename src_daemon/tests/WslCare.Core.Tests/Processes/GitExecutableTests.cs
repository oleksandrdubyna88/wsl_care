using FluentAssertions;

using WslCare.Core.Processes;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Processes;

/// <summary>
/// E19.S4, decision 9: <c>git.exe</c> is started only when no non-administrator can replace it or plant a file beside it, and never because
/// it is on <c>PATH</c>. The rule (<see cref="AdminOnlyJudge"/>) is pure over security-descriptor facts, so every clause is a case here; the
/// two Windows legs run against REAL access-control lists (the supported Program Files install, and a user-writable folder).
/// </summary>
public sealed class GitExecutableTests
{
    private const string Administrators = "S-1-5-32-544";
    private const string System = "S-1-5-18";
    private const string Users = "S-1-5-32-545";
    private const string AuthenticatedUsers = "S-1-5-11";

    private static AclFacts Owned(string owner, params AclEntry[] entries) => new(owner, entries);

    private static AclEntry Allow(string sid, AclRight rights, bool inheritOnly = false) => new(sid, Allow: true, rights, inheritOnly);

    private static readonly AclRight Everything = AclRight.WriteData | AclRight.AppendData | AclRight.DeleteSubdirectoriesAndFiles | AclRight.Delete | AclRight.ChangePermissions | AclRight.TakeOwnership;

    [Theory]
    [Critical]
    [InlineData(AclRight.WriteData)]
    [InlineData(AclRight.AppendData)]
    [InlineData(AclRight.Delete)]
    [InlineData(AclRight.ChangePermissions)]
    [InlineData(AclRight.TakeOwnership)]
    public void A_program_file_a_user_could_write_append_delete_or_re_permission_is_refused(AclRight right)
    {
        var facts = Owned(Administrators, Allow(Administrators, Everything), Allow(Users, right));

        AdminOnlyJudge.Problem(facts, AdminOnlyRole.ProgramFile).Should().Contain(Users).And.Contain(right.ToString());
    }

    [Fact]
    [Critical]
    public void A_folder_a_user_could_create_a_file_in_is_refused_but_creating_a_subfolder_is_not_a_plant_beside_the_program()
    {
        AdminOnlyJudge.Problem(Owned(Administrators, Allow(Users, AclRight.WriteData)), AdminOnlyRole.ProgramFolder).Should().Contain(Users);
        AdminOnlyJudge.Problem(Owned(Administrators, Allow(Users, AclRight.AppendData)), AdminOnlyRole.ProgramFolder).Should().BeEmpty();
    }

    [Theory]
    [Critical]
    [InlineData(AclRight.Delete)]
    [InlineData(AclRight.DeleteSubdirectoriesAndFiles)]
    [InlineData(AclRight.ChangePermissions)]
    [InlineData(AclRight.TakeOwnership)]
    public void An_ancestor_a_user_could_delete_a_child_of_or_re_permission_is_refused(AclRight right)
    {
        AdminOnlyJudge.Problem(Owned(System, Allow(AuthenticatedUsers, right)), AdminOnlyRole.Ancestor).Should().Contain(AuthenticatedUsers);
        AdminOnlyJudge.Problem(Owned(System, Allow(AuthenticatedUsers, right)), AdminOnlyRole.ProgramFolder).Should().Contain(AuthenticatedUsers, "the program's own folder is held to the ancestor rule too");
    }

    [Fact]
    [Critical]
    public void An_owner_who_is_no_administrator_can_re_permission_the_object_and_is_refused_even_with_no_entry_for_it()
    {
        var facts = Owned("S-1-5-21-1-2-3-1001", Allow(Administrators, Everything));

        AdminOnlyJudge.Problem(facts, AdminOnlyRole.Ancestor).Should().Contain("S-1-5-21-1-2-3-1001").And.Contain("owned");
    }

    /// <summary>A program file with only a header; one named <c>.../cmd/git.exe</c> comes with the DLL folder git for Windows always has beside it,
    /// <c>mingw64\bin</c> holding a <c>git.exe</c> of its own (the one <c>cmd\git.exe</c> starts), unless <paramref name="withDllFolder"/> is false.</summary>
    private static string DummyProgram(ThrowAwayFolder folder, string relative, string header = "MZ", bool withDllFolder = true)
    {
        var exe = folder.Write(relative, header + "\0\0 this is not a program, only its header");
        if (withDllFolder && relative.EndsWith("/cmd/git.exe", StringComparison.Ordinal))
        {
            folder.Write(relative[..^"/cmd/git.exe".Length] + "/mingw64/bin/git.exe", header + "\0\0 the program cmd\\git.exe starts");
        }

        return exe;
    }

    private sealed class ScriptedAcl(Func<string, AdminOnlyRole, string> answer) : IAdminOnlyPath
    {
        public List<(string Path, AdminOnlyRole Role)> Asked { get; } = [];

        public string Problem(string path, AdminOnlyRole role)
        {
            Asked.Add((path, role));
            return answer(path, role);
        }
    }

    [Theory]
    [Critical]
    [InlineData(AclRight.GenericAll)]
    [InlineData(AclRight.GenericWrite)]
    [InlineData(AclRight.MaximumAllowed)]
    public void A_generic_right_that_includes_write_is_refused_in_every_role(AclRight generic)
    {
        // An entry may carry GENERIC_ALL / GENERIC_WRITE / MAXIMUM_ALLOWED unmapped; dropping those bits read such an entry as "no rights".
        foreach (var role in new[] { AdminOnlyRole.ProgramFile, AdminOnlyRole.ProgramFolder, AdminOnlyRole.Ancestor })
        {
            AdminOnlyJudge.Problem(Owned(Administrators, Allow(Users, generic)), role).Should().Contain(Users, role.ToString());
        }
    }

    [Fact]
    [Critical]
    public void The_file_its_folder_mingw64_bin_and_every_ancestor_up_to_the_volume_root_are_all_asked_with_their_role()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "git.exe is a Windows program: run on the Windows legs");
        using var folder = new ThrowAwayFolder("gitexe");
        var exe = DummyProgram(folder, "Git/cmd/git.exe");
        var acl = new ScriptedAcl((_, _) => string.Empty);

        new GitExecutable(() => [exe], acl).Resolve().Should().BeOfType<ResolvedExecutable.Found>();

        var root = Path.GetPathRoot(exe)!;
        acl.Asked.Should().Contain((exe, AdminOnlyRole.ProgramFile));
        acl.Asked.Should().Contain((folder.Under("Git/mingw64/bin/git.exe"), AdminOnlyRole.ProgramFile), "the program cmd\\git.exe starts is judged as a program file too");
        acl.Asked.Should().Contain((folder.Under("Git/cmd"), AdminOnlyRole.ProgramFolder));
        acl.Asked.Should().Contain((folder.Under("Git/mingw64/bin"), AdminOnlyRole.ProgramFolder));
        acl.Asked.Should().Contain((folder.Under("Git/mingw64"), AdminOnlyRole.Ancestor));
        acl.Asked.Should().Contain((folder.Under("Git"), AdminOnlyRole.Ancestor));
        acl.Asked.Should().Contain((folder.Path, AdminOnlyRole.Ancestor));
        acl.Asked.Should().Contain((root, AdminOnlyRole.Ancestor), "the chain runs to the volume root");
        acl.Asked.Select(a => a.Path).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    [Additional]
    public void The_layout_of_a_newer_git_for_windows_with_only_ucrt64_bin_is_accepted_and_every_part_of_it_is_judged()
    {
        // Measured on the GitHub windows-latest image (2026-10-21, from a refusal's own listing): the install root holds bin, cmd, dev, etc, tmp, ucrt64, usr —
        // NO mingw64. Git for Windows moved its programs and DLLs to ucrt64\bin.
        Assert.SkipUnless(OperatingSystem.IsWindows(), "git.exe is a Windows program: run on the Windows legs");
        using var folder = new ThrowAwayFolder("gitexe");
        var exe = DummyProgram(folder, "Git/cmd/git.exe", withDllFolder: false);
        folder.Write("Git/ucrt64/bin/git.exe", "MZ\0\0");
        Directory.CreateDirectory(folder.Under("Git/bin"));
        Directory.CreateDirectory(folder.Under("Git/usr/bin"));
        var acl = new ScriptedAcl((_, _) => string.Empty);

        new GitExecutable(() => [exe], acl).Resolve().Should().Be(new ResolvedExecutable.Found(exe));

        acl.Asked.Should().Contain((folder.Under("Git/ucrt64/bin"), AdminOnlyRole.ProgramFolder));
        acl.Asked.Should().Contain((folder.Under("Git/ucrt64/bin/git.exe"), AdminOnlyRole.ProgramFile));
        acl.Asked.Should().Contain((folder.Under("Git/cmd"), AdminOnlyRole.ProgramFolder));
    }

    [Fact]
    [Critical]
    public void Git_is_never_taken_from_PATH()
    {
        using var folder = new ThrowAwayFolder("gitexe");
        var onPath = DummyProgram(folder, "bin/git.exe");
        var withoutCandidates = new GitExecutable(() => [], new ScriptedAcl((_, _) => string.Empty));

        // The control: the generic resolver WOULD have taken the program on PATH.
        ExecutableResolver.Resolve("git.exe", Path.GetDirectoryName(onPath), windows: true).Should().Be(new ResolvedExecutable.Found(onPath));
        // The product's way of resolving git.exe never asks PATH, whatever PATH holds.
        ProductExecutables.Resolve("git.exe", withoutCandidates, TestContext.Current.CancellationToken).Should().BeOfType<ResolvedExecutable.NotFound>();
    }

    [Fact]
    [Additional]
    public void The_supported_Program_Files_git_is_accepted()
    {
        Assert.SkipUnless(RealGit.Available, "this machine has no Git for Windows under Program Files");

        var resolved = GitExecutable.Product.Resolve();

        resolved.Should().Be(new ResolvedExecutable.Found(RealGit.Executable), (resolved as ResolvedExecutable.NotFound)?.Reason ?? "the supported install is admin-only by real ACLs");
    }

    [Fact]
    [Additional]
    public void A_judgement_is_reused_while_the_program_files_are_the_same_files_and_judged_afresh_when_one_is_replaced()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "git.exe is a Windows program: run on the Windows legs");
        using var folder = new ThrowAwayFolder("gitexe");
        var exe = DummyProgram(folder, "Git/cmd/git.exe");
        var refuse = false;
        var acl = new ScriptedAcl((_, _) => refuse ? "lets S-1-5-32-545 (WriteData) change it" : string.Empty);
        var git = new GitExecutable(() => [exe], acl, reuseJudgement: true);

        git.Resolve().Should().Be(new ResolvedExecutable.Found(exe));
        var asked = acl.Asked.Count;
        asked.Should().BeGreaterThan(0);
        refuse = true;
        git.Resolve().Should().Be(new ResolvedExecutable.Found(exe), "the same files: the earlier judgement stands within one process");
        acl.Asked.Count.Should().Be(asked, "no descriptor was read again");

        File.WriteAllText(folder.Under("Git/mingw64/bin/git.exe"), "MZ\0\0 a different program, replaced after the judgement");
        git.Resolve().Should().BeOfType<ResolvedExecutable.NotFound>("a replaced program is judged afresh, and the permissions now refuse it");
        acl.Asked.Count.Should().BeGreaterThan(asked);
    }

    [Fact]
    [Critical]
    public void A_git_in_a_user_writable_folder_is_refused()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "real access-control lists are Windows's");
        using var folder = new ThrowAwayFolder("gitexe");
        var exe = DummyProgram(folder, "Git/cmd/git.exe");

        var resolved = new GitExecutable(() => [exe], new WindowsAdminOnlyPath()).Resolve();

        resolved.Should().BeOfType<ResolvedExecutable.NotFound>().Which.Reason.Should().Contain("is not admin-only");
    }

    [Fact]
    [Critical]
    public void A_path_whose_permissions_cannot_be_read_is_a_problem_never_a_pass()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "real access-control lists are Windows's");

        new WindowsAdminOnlyPath().Problem(@"C:\this\folder\does\not\exist-wsl-care", AdminOnlyRole.Ancestor).Should().NotBeEmpty();
    }
}
