using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace WslCare.Core.Updates;

/// <summary>Where a release and the tool that checks its origin come from, and which addresses an update may read.</summary>
public static partial class UpdateSource
{
    public const string Repository = "oleksandrdubyna88/wsl_care";

    /// <summary>The GitHub CLI that checks the attestation, as <c>install.sh</c> pins it (a test holds the two equal).</summary>
    public const string GhVersion = "2.103.2";
    public const string GhSha256X64 = "62ccf747115ddc61237efffdde66a3c8f70ba249433dc64f70801089b59c59c8";
    public const string GhSha256Arm64 = "4c3e99a50bd8b181a3fe9d69b25dd978bac768148d88f01507c6b4d1ef61a443";

    private const string Releases = $"https://github.com/{Repository}/releases/download/";
    private const string Attestations = $"https://api.github.com/repos/{Repository}/attestations/sha256:";

    private static bool Arm => RuntimeInformation.ProcessArchitecture == Architecture.Arm64;

    public static string GhSha256 => Arm ? GhSha256Arm64 : GhSha256X64;

    private static string GhFolder => $"gh_{GhVersion}_linux_{(Arm ? "arm64" : "amd64")}";

    public static string GhUrl => $"https://github.com/cli/cli/releases/download/v{GhVersion}/{GhFolder}.tar.gz";

    public static string GhMember => $"{GhFolder}/bin/gh";

    /// <summary>The one folder of a release archive.</summary>
    public static string Folder(string version) => $"wsl-care-{version}-linux-{(Arm ? "arm64" : "x64")}";

    public static string ArchiveUrl(string version) => $"{Releases}daemon-v{version}/{Folder(version)}.tar.gz";

    public static string DigestUrl(string version) => ArchiveUrl(version) + ".sha256";

    public static string AttestationsUrl(string sha256) => Attestations + sha256;

    /// <summary>Who must have built the archive: the release workflow of this repository, started by the version's own tag.</summary>
    public static string Identity(string version) => $"https://github.com/{Repository}/.github/workflows/release.yml@refs/tags/daemon-v{version}";

    [GeneratedRegex(@"^https://github\.com/oleksandrdubyna88/wsl_care/\.github/workflows/release\.yml@refs/tags/daemon-v\d{1,6}\.\d{1,6}\.\d{1,6}\z", RegexOptions.CultureInvariant)]
    private static partial Regex IdentityShape();

    [GeneratedRegex(@"^https://github\.com/oleksandrdubyna88/wsl_care/releases/download/daemon-v(\d{1,6}\.\d{1,6}\.\d{1,6})/wsl-care-\1-linux-(x64|arm64)\.tar\.gz(\.sha256)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex ReleaseShape();

    [GeneratedRegex(@"^https://api\.github\.com/repos/oleksandrdubyna88/wsl_care/attestations/sha256:[0-9a-f]{64}\z", RegexOptions.CultureInvariant)]
    private static partial Regex AttestationsShape();

    /// <summary>GitHub hands out signed addresses in its store; what comes from there is only data for the check.</summary>
    [GeneratedRegex(@"^https://[a-z0-9]{1,63}\.blob\.core\.windows\.net/[A-Za-z0-9._~/%?&=:+-]{1,2000}\z", RegexOptions.CultureInvariant)]
    private static partial Regex BundleShape();

    public static bool IsIdentity(string text) => IdentityShape().IsMatch(text);

    public static bool IsBundle(string text) => BundleShape().IsMatch(text);

    public static bool IsAddress(string text) => text == GhUrl || ReleaseShape().IsMatch(text) || AttestationsShape().IsMatch(text) || IsBundle(text);
}
