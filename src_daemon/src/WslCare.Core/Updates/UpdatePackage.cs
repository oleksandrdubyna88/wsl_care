using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using WslCare.Core.Files;

using static WslCare.Core.Updates.UpdateContext;

namespace WslCare.Core.Updates;

/// <summary>
/// Downloads a release and proves it (#257), in the order <c>install.sh</c> uses: the digest beside the archive (it arrived whole), then the
/// attestation (this repository's release workflow built it). Nothing of it is started before both passed.
/// </summary>
public sealed class UpdatePackage(UpdateContext context)
{
    private const int MaxBundles = 10;
    private const int MaxBundleBytes = 1024 * 1024;
    private const int MaxBundleTextBytes = 4 * 1024 * 1024;
    private const int MaxTextBytes = 8 * 1024 * 1024;

    private readonly UpdateLayout _layout = context.Layout;

    public async Task<ReleaseFiles> FetchAsync(string version, CancellationToken cancellationToken)
    {
        await DownloadAsync(UpdateCommands.ArchiveFile, UpdateSource.ArchiveUrl(version), cancellationToken).ConfigureAwait(false);
        await DownloadAsync(UpdateCommands.DigestFile, UpdateSource.DigestUrl(version), cancellationToken).ConfigureAwait(false);
        var digest = Digest(Downloaded(UpdateCommands.ArchiveFile, UpdateCommands.MaxDownloadBytes));
        var expected = Encoding.UTF8.GetString(Downloaded(UpdateCommands.DigestFile, MaxTextBytes)).Split(' ', '\n')[0].Trim().ToLowerInvariant();
        Check(digest == expected, "the archive does not match its .sha256");

        await BringGhAsync(cancellationToken).ConfigureAwait(false);
        await AttestAsync(version, digest, cancellationToken).ConfigureAwait(false);
        // Read again after the check, and compared again: this is what gets installed.
        var archive = Downloaded(UpdateCommands.ArchiveFile, UpdateCommands.MaxDownloadBytes);
        Check(Digest(archive) == digest, "the archive changed while it was checked");
        return Must(ReleaseFiles.Read(archive, UpdateSource.Folder(version)));
    }

    private async Task BringGhAsync(CancellationToken cancellationToken)
    {
        await DownloadAsync(UpdateCommands.GhArchiveFile, UpdateSource.GhUrl, cancellationToken).ConfigureAwait(false);
        var archive = Downloaded(UpdateCommands.GhArchiveFile, UpdateCommands.MaxDownloadBytes);
        Check(Digest(archive) == context.GhSha256, "the downloaded GitHub CLI is not the file this program knows");
        var gh = ReleaseFiles.Member(archive, UpdateSource.GhMember);
        Check(gh is not null, "the archive of the GitHub CLI does not hold it");
        Must(context.Files.WriteProgramAtomically(_layout.Gh, gh, _layout.ProductScope));
        context.Files.CreateDirectory(_layout.GhHome);
    }

    /// <summary>Several attestations may stand for one archive; one that passes is enough.</summary>
    private async Task AttestAsync(string version, string digest, CancellationToken cancellationToken)
    {
        await DownloadAsync(UpdateCommands.AttestationsFile, UpdateSource.AttestationsUrl(digest), cancellationToken).ConfigureAwait(false);
        var reason = "GitHub has no attestation for the archive";
        foreach (var url in Bundles(Downloaded(UpdateCommands.AttestationsFile, MaxTextBytes)).Take(MaxBundles))
        {
            try
            {
                await VerifyAsync(url, version, cancellationToken).ConfigureAwait(false);
                return;
            }
            catch (UpdateStoppedException e)
            {
                reason = $"no attestation of the archive passed the check: {e.Message}";
            }
        }

        throw new UpdateStoppedException(reason);
    }

    private async Task VerifyAsync(string url, string version, CancellationToken cancellationToken)
    {
        await DownloadAsync(UpdateCommands.CompressedBundleFile, url, cancellationToken).ConfigureAwait(false);
        var bundle = Snappy.Decode(Downloaded(UpdateCommands.CompressedBundleFile, MaxBundleBytes), MaxBundleTextBytes);
        Check(bundle is not null, "an attestation could not be unpacked");
        Must(context.Files.WriteFileAtomically(InWork(UpdateCommands.BundleFile), bundle, _layout.ProductScope));
        await context.MustAsync(UpdateCommands.Verify(version, _layout), cancellationToken).ConfigureAwait(false);
    }

    private static List<string> Bundles(byte[] answer)
    {
        try
        {
            using var document = JsonDocument.Parse(answer);
            return [.. document.RootElement.GetProperty("attestations").EnumerateArray()
                .Select(a => a.TryGetProperty("bundle_url", out var url) ? url.GetString() ?? string.Empty : string.Empty).Where(UpdateSource.IsBundle)];
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException)
        {
            throw new UpdateStoppedException($"GitHub's list of attestations could not be read: {e.Message}");
        }
    }

    private Task<string> DownloadAsync(string file, string url, CancellationToken cancellationToken) =>
        context.MustAsync(UpdateCommands.Download(file, url, _layout), cancellationToken);

    private byte[] Downloaded(string file, int maxBytes) => context.Files.ReadRegularFile(InWork(file), maxBytes) switch
    {
        FileReadResult.Content content => content.Bytes,
        FileReadResult.Unreadable unreadable => throw new UpdateStoppedException($"{file} could not be read: {unreadable.Reason}"),
        _ => throw new UpdateStoppedException($"{file} was not downloaded"),
    };

    private string InWork(string file) => context.Paths.Rules.Join(_layout.Work, file);

    private static string Digest(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private static void Check([System.Diagnostics.CodeAnalysis.DoesNotReturnIf(false)] bool holds, string otherwise)
    {
        if (!holds)
        {
            throw new UpdateStoppedException(otherwise);
        }
    }
}
