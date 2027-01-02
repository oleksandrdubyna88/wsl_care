namespace WslCare.Core.Health;

/// <summary>What the problem codes of Windows' Device Manager mean for a display adapter: Microsoft's documented codes, in plain words.
/// <c>contracts/gpu-problem-codes.json</c> is written from here, and the extension's table is tested against it.</summary>
public static class DeviceProblems
{
    public static IReadOnlyDictionary<int, string> Meanings { get; } = new SortedDictionary<int, string>
    {
        [1] = "not configured correctly",
        [3] = "its driver may be corrupted, or Windows ran low on memory",
        [10] = "it cannot start",
        [12] = "it cannot find enough free resources",
        [14] = "it cannot work until Windows is restarted",
        [18] = "its driver must be reinstalled",
        [19] = "its configuration in the registry is incomplete or damaged",
        [21] = "Windows is removing it",
        [22] = "it is disabled",
        [24] = "it is not present, not working, or has no driver installed",
        [28] = "it has no driver",
        [29] = "the firmware did not give it the resources it needs",
        [31] = "Windows cannot load its driver",
        [32] = "its driver service is disabled",
        [37] = "its driver failed to initialise",
        [38] = "a previous instance of its driver is still in memory",
        [39] = "its driver is corrupted or missing",
        [40] = "its driver's registry entry is missing or wrong",
        [41] = "its driver loaded, but Windows cannot find the hardware",
        [43] = "Windows stopped it because it reported problems",
        [44] = "an application or service shut it down",
        [45] = "it is not connected to the computer",
        [46] = "Windows is shutting down",
        [47] = "it was prepared for safe removal",
        [48] = "its driver was blocked from starting",
        [49] = "the system registry is too large",
        [52] = "Windows cannot verify its driver's digital signature",
        [54] = "it failed and is being reset",
    };

    public static string MeaningOf(int code) => Meanings.TryGetValue(code, out var meaning) ? meaning : "a code that wsl-care does not know";
}
