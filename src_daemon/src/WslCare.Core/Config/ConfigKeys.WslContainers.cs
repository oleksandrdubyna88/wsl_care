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
        public const long SmallestFileBytes = 10L * 1024 * 1024;

        /// <summary>A volume's name as Docker allows it — never one of 64 hex digits, which is a volume nobody named, and not the word
        /// <c>prune</c>, which no command line may hold.</summary>
        public const string VolumePattern = "^(?![0-9a-f]{64}$)(?!prune$)[A-Za-z0-9][A-Za-z0-9_.-]{1,127}$";

        /// <summary>One question inside the session. Default 60: a question that starts the machine took 3.8 s, the slowest other one 3.3 s
        /// (measured 2027-01-02).</summary>
        public static readonly ConfigKey.IntKey QuestionTimeoutSeconds = new("wslContainers.questionTimeoutSeconds", 10, 600) { Trust = new(SafeDirection.Lower, MachineOnly: true) };

        /// <summary>The most one answer of the session may hold; a longer one is not read, and then nothing is removed. Default 32 MiB.</summary>
        public static readonly ConfigKey.IntKey OutputCapBytes = new("wslContainers.outputCapBytes", 1_048_576, 134_217_728) { Trust = new(SafeDirection.Lower, MachineOnly: true) };
    }
}
