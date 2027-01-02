namespace WslCare.Core.Config;

/// <summary>The <c>walk.*</c> keys (E7.S2c), in their own file: one file per key group, split from
/// <c>ConfigKeys.Numbers.cs</c> (the doctrine caps a file at 800 lines). The numbers join <c>NumberKeys()</c> like
/// every other number key.</summary>
public static partial class ConfigKeys
{
    public static class Walk
    {
        /// <summary>At most this many members of <see cref="RepositoryFolders"/> — a schema limit, part of the contract.</summary>
        public const int MaxRepositoryFolders = 16;

        /// <summary>More folders with repositories, beside <c>~/git</c>, whose build output the daily walk measures (#256): the REPORT only.
        /// The collecting run is its one reader (a test holds that), so no cleanup, protected root or archive rule can see it. Root walks
        /// these folders, so a user layer that root does not trust can name none that the machine layer does not.</summary>
        public static readonly ConfigKey.TextListKey RepositoryFolders = new("walk.repositoryFolders", [], new TextRule.LinuxFolder(), MaxRepositoryFolders) { Trust = new(SafeDirection.Subset) };

        /// <summary>The folders are walked again when the newest walk is older than this. Default 20.</summary>
        public static readonly ConfigKey.IntKey IntervalHours = new("walk.intervalHours", 4, 168) { Trust = KeyTrust.Higher };

        /// <summary>How many folders a walk left out are named; past it the answer says how many more. Default 20.</summary>
        public static readonly ConfigKey.IntKey MaxExclusionsNamed = new("walk.maxExclusionsNamed", 0, 100) { Trust = KeyTrust.Display };

        /// <summary>Entries one folder walk may see. Default 2000000.</summary>
        public static readonly ConfigKey.IntKey MaxEntries = new("walk.maxEntries", 1000, 2000000) { Trust = new(SafeDirection.Lower, MachineOnly: true) };

        /// <summary>Time one folder walk may take. Default 120.</summary>
        public static readonly ConfigKey.IntKey MaxSeconds = new("walk.maxSeconds", 5, 120) { Trust = new(SafeDirection.Lower, MachineOnly: true) };
    }
}
