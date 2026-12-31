using FluentAssertions;

using WslCare.Core.Files;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Files;

/// <summary>
/// <see cref="RegularFiles"/> (independent review of E3, item 5): a file a caller named is read only when it is a REGULAR
/// file and only up to the cap of bytes actually read — a directory, a FIFO or a device is refused at once, a larger file
/// is refused whatever its length claims.
/// </summary>
public sealed class RegularFilesTests : IDisposable
{
    private readonly TempRoot _root = new("regular-files");

    public void Dispose() => _root.Dispose();

    /// <summary>E6.S0 review S1: a state file another process trusts is the owner's alone — another uid, or a group / other
    /// write bit, is a refusal naming which.</summary>
    [Theory]
    [Critical]
    [InlineData(0u, 0x81A4, 0u, "")]
    [InlineData(1000u, 0x81A4, 0u, "owned by uid 1000, not uid 0")]
    [InlineData(0u, 0x81B4, 0u, "writable by group or others (mode 664)")]
    [InlineData(0u, 0x81A6, 0u, "writable by group or others (mode 646)")]
    public void A_state_file_is_trusted_only_when_its_owner_alone_may_write_it(uint fileOwner, int mode, uint owner, string problem) =>
        RegularFiles.OwnershipProblem(fileOwner, mode, owner).Should().Be(problem);

    [Fact]
    [Critical]
    public async Task A_fifo_and_a_character_device_are_refused_at_once_never_waited_on_nor_streamed()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "FIFOs and /dev/zero are Linux files: run in WSL or on the Linux legs");
        var fifo = Path.Combine(_root.Path, "shown.fifo");
        (await ChildProcess.RunAsync("mkfifo", [fifo], new Dictionary<string, string?>())).Exit.Should().Be(0);

        var read = Task.Run(() => (RegularFiles.Read(fifo, 64), RegularFiles.Read("/dev/zero", 64)), TestContext.Current.CancellationToken);
        var finished = await Task.WhenAny(read, Task.Delay(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken)) == read;
        if (!finished)
        {
            await using var writer = new FileStream(fifo, FileMode.Open, FileAccess.Write); // releases the blocked reader
        }

        finished.Should().BeTrue("an open that could block is never made");
        var (fromFifo, fromDevice) = await read;
        fromFifo.Should().BeOfType<FileReadResult.Unreadable>().Which.Reason.Should().Contain("a FIFO");
        fromDevice.Should().BeOfType<FileReadResult.Unreadable>().Which.Reason.Should().Contain("a device");
    }
}
