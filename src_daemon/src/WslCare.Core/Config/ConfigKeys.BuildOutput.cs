namespace WslCare.Core.Config;

/// <summary>The <c>buildOutput.*</c> keys (A24, #241): when the <c>bin</c> and <c>obj</c> folders of a .NET project are old, and the limits of looking for them.</summary>
public static partial class ConfigKeys
{
    public static class BuildOutput
    {
        /// <summary>The newest file of a project's <c>bin</c> and <c>obj</c> must be at least this old. Default 30.</summary>
        public static readonly ConfigKey.IntKey OlderThanDays = new("buildOutput.olderThanDays", 7, 365) { Trust = KeyTrust.Higher };

        /// <summary>The timer runs A24 when at least this much is selected. Default 10.</summary>
        public static readonly ConfigKey.IntKey MinGb = new("buildOutput.minGb", 0, GbCeiling) { Trust = KeyTrust.Higher };

        /// <summary>One cleaning run stops after this long and says what is left. Default 900.</summary>
        public static readonly ConfigKey.IntKey MaxSeconds = new("buildOutput.maxSeconds", 60, 3600) { Trust = KeyTrust.Lower };

        /// <summary>Looking for projects stops at half of this, judging them at the whole; what was not reached is not touched. Default 300.</summary>
        public static readonly ConfigKey.IntKey ScanMaxSeconds = new("buildOutput.scanMaxSeconds", 30, 1800) { Trust = KeyTrust.Lower };

        /// <summary>Looking for projects, and then judging them, each stop after the folder that takes them over this many files and folders. Default 2,000,000.</summary>
        public static readonly ConfigKey.IntKey ScanMaxEntries = new("buildOutput.scanMaxEntries", 10_000, 50_000_000) { Trust = KeyTrust.Lower };

        /// <summary>A start-up file longer than this is not searched, and then nothing is removed. Default 16 MiB.</summary>
        public static readonly ConfigKey.IntKey ReferenceFileMaxBytes = new("buildOutput.referenceFileMaxBytes", 65_536, 268_435_456) { Trust = KeyTrust.Lower };
    }
}
