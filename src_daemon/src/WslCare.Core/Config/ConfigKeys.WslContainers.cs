namespace WslCare.Core.Config;

/// <summary>The <c>wslContainers.*</c> keys: WSL containers (<c>wslc</c>, containers without Docker).</summary>
public static partial class ConfigKeys
{
    public static class WslContainers
    {
        /// <summary>The fewest and the most days that an age of these keys may have; not configurable: the never-list holds a removal to them.</summary>
        public const int FewestDays = 7;

        public const int MostDays = 3650;

        /// <summary>The most volumes that a list names.</summary>
        public const int MaxVolumes = 32;

        /// <summary>The smallest file that a removal may name; not configurable.</summary>
        public const long SmallestFileBytes = 10_000_000;

        /// <summary>A volume's name as Docker allows it — never one of 64 hex digits, which is a volume nobody named, and not the word
        /// <c>prune</c>, which no command line may hold.</summary>
        public const string VolumePattern = "^(?![0-9a-f]{64}$)(?!prune$)[A-Za-z0-9][A-Za-z0-9_.-]{1,127}$";

        /// <summary>The most patterns that <see cref="KeepFiles"/> holds.</summary>
        public const int MaxKeepPatterns = 64;

        /// <summary>A keep pattern: no character that separates the members of a list, and something beside wildcards and slashes.</summary>
        public const string KeepPattern = "^(?=.*[A-Za-z0-9])[A-Za-z0-9 ._/*?-]{1,200}$";

        private static readonly TextRule VolumeName = new TextRule.Matching(VolumePattern, "the name of a volume of WSL containers (2 to 128 letters, digits and . _ -, not one that Docker made up)");

        /// <summary>A25 and A26: a container or an image that was not used for this many days. Default 30.</summary>
        public static readonly ConfigKey.IntKey UnusedDays = new("wslContainers.unusedDays", FewestDays, MostDays) { Trust = KeyTrust.Higher };

        /// <summary>A27: a file that was not read and not changed for this many days. Default 30.</summary>
        public static readonly ConfigKey.IntKey UnreadDays = new("wslContainers.unreadDays", FewestDays, MostDays) { Trust = KeyTrust.Higher };

        /// <summary>A27 cleans these volumes and no other. Default none: a volume may be the only copy of what it holds.</summary>
        public static readonly ConfigKey.TextListKey Volumes = new("wslContainers.volumes", [], VolumeName, MaxVolumes) { Trust = new(SafeDirection.Subset) };

        /// <summary>The volumes among <see cref="Volumes"/> of which the person says that no container mounts them read-only: a read through a
        /// read-only mount leaves no date, and any new container can have one. So on a PC where new containers are made the timer cleans only
        /// these volumes; the others are for the person. Default none.</summary>
        public static readonly ConfigKey.TextListKey WritableVolumes = new("wslContainers.writableVolumes", [], VolumeName, MaxVolumes) { Trust = new(SafeDirection.Subset) };

        /// <summary>A27 never removes a file that one of these patterns matches, by its name, by a folder above it, by its path, or by a link
        /// in the volume that leads to it. A store that names its models only inside a list file is not covered. Default none.</summary>
        public static readonly ConfigKey.TextListKey KeepFiles = new(
            "wslContainers.keepFiles",
            [],
            new TextRule.Matching(KeepPattern, "a pattern for a file, a folder or a path in a volume (letters, digits, space and . _ - /, with the wildcards * and ?, at most 200 characters)"),
            MaxKeepPatterns)
        { Trust = new(SafeDirection.Superset) };

        /// <summary>A27 leaves smaller files. Default 100: in the volumes that hold models, files of 100 MB or more hold over 99 % of the bytes
        /// (measured 2027-01-02).</summary>
        public static readonly ConfigKey.IntKey MinFileMb = new("wslContainers.minFileMb", 10, GbCeiling) { Trust = KeyTrust.Higher };

        /// <summary>A26 also removes named images that were built here, which may exist nowhere else. Default off.</summary>
        public static readonly ConfigKey.BoolKey RemoveLocalImages = new("wslContainers.removeLocalImages") { Trust = KeyTrust.Off };

        /// <summary>How often the timer may start the virtual machine of WSL containers for a look. Default 7.</summary>
        public static readonly ConfigKey.IntKey EveryDays = new("wslContainers.everyDays", 1, 90) { Trust = KeyTrust.Higher };

        /// <summary>Whether the timer may start that machine at all. Off: it acts only when the machine runs already. Default on.</summary>
        public static readonly ConfigKey.BoolKey StartMachine = new("wslContainers.startMachine") { Trust = KeyTrust.Off };

        /// <summary>A27 removes at most this many files in one run, the largest first. Default 1000.</summary>
        public static readonly ConfigKey.IntKey MaxFiles = new("wslContainers.maxFiles", 1, 100_000) { Trust = KeyTrust.Lower };

        /// <summary>One question inside the session. Default 60: a question that starts the machine took 3.8 s, the slowest other one 3.3 s
        /// (measured 2027-01-02).</summary>
        public static readonly ConfigKey.IntKey QuestionTimeoutSeconds = new("wslContainers.questionTimeoutSeconds", 10, 600) { Trust = new(SafeDirection.Lower, MachineOnly: true) };

        /// <summary>The listing of one volume's files. Default 300: 262 000 files took 13 s (measured 2027-01-02).</summary>
        public static readonly ConfigKey.IntKey ListTimeoutSeconds = new("wslContainers.listTimeoutSeconds", 30, 1200) { Trust = new(SafeDirection.Lower, MachineOnly: true) };

        /// <summary>One removal: a container, an image, or one batch of files. Default 300.</summary>
        public static readonly ConfigKey.IntKey RemoveTimeoutSeconds = new("wslContainers.removeTimeoutSeconds", 30, 1200) { Trust = new(SafeDirection.Lower, MachineOnly: true) };

        /// <summary>No removal starts when less time than one may take is left of this long. Default 1200.</summary>
        public static readonly ConfigKey.IntKey MaxSeconds = new("wslContainers.maxSeconds", 60, 7200) { Trust = new(SafeDirection.Lower, MachineOnly: true) };

        /// <summary>The most one answer of the session may hold; a longer one is not read, and then nothing is removed. Default 32 MiB.</summary>
        public static readonly ConfigKey.IntKey OutputCapBytes = new("wslContainers.outputCapBytes", 1_048_576, 134_217_728) { Trust = new(SafeDirection.Lower, MachineOnly: true) };
    }
}
