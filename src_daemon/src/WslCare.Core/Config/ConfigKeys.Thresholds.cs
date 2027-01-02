namespace WslCare.Core.Config;

/// <summary>The <c>thresholds.*</c> keys, in their own file: one file per key group, never one group in two files (the doctrine caps
/// a file at 800 lines). The older keys come first; the E7.S2c number keys after them join <c>NumberKeys()</c> like every
/// other number key.</summary>
public static partial class ConfigKeys
{
    public static class Thresholds
    {
        public static readonly ConfigKey.IntKey MemAvailableWarnPercent = new("thresholds.memAvailableWarnPercent", 0, 100);
        public static readonly ConfigKey.IntKey MemAvailableActPercent = new("thresholds.memAvailableActPercent", 0, 100) { Trust = KeyTrust.Lower };
        public static readonly ConfigKey.IntKey SwapWarnGb = new("thresholds.swapWarnGb", 0, GbCeiling);

        /// <summary>The page cache warns above this. Default 15.</summary>
        public static readonly ConfigKey.IntKey PageCacheWarnGib = new("thresholds.pageCacheWarnGib", 0, 100000) { Trust = KeyTrust.Display };

        /// <summary>A1 acts when the page cache is above this and available memory below the next key. Default 12.</summary>
        public static readonly ConfigKey.IntKey PageCacheActGib = new("thresholds.pageCacheActGib", 0, 100000) { Trust = KeyTrust.Higher };

        /// <summary>A1 acts when available memory is below this and the page cache above the last key. Default 30.</summary>
        public static readonly ConfigKey.IntKey PageCacheActAvailablePercent = new("thresholds.pageCacheActAvailablePercent", 0, 100) { Trust = KeyTrust.Lower };

        /// <summary>Inactive anonymous memory warns above this. Default 15.</summary>
        public static readonly ConfigKey.IntKey InactiveAnonWarnGib = new("thresholds.inactiveAnonWarnGib", 0, 100000) { Trust = KeyTrust.Display };

        /// <summary>Order-7 free blocks warn below this. Default 32.</summary>
        public static readonly ConfigKey.IntKey Order7WarnBlocks = new("thresholds.order7WarnBlocks", 0, 10000) { Trust = KeyTrust.Display };

        /// <summary>Order-7 free blocks are critical below this, and A2 compacts at once (#250). Default 4: 15 measured failures had 0 to 2.</summary>
        public static readonly ConfigKey.IntKey Order7ActBlocks = new("thresholds.order7ActBlocks", 1, 10000) { Trust = KeyTrust.Lower };

        /// <summary>Memory pressure (PSI some avg10) warns above this. Default 10.</summary>
        public static readonly ConfigKey.IntKey MemoryPressureWarn = new("thresholds.memoryPressureWarn", 0, 100) { Trust = KeyTrust.Display };

        /// <summary>E14 S6: cpu pressure (PSI some avg60, %) above this makes the machine BUSY — the <c>pressure.cpu</c> verdict
        /// and <c>wsl-care busy</c>. Default 20 (the 2026-10-07 evening read 31 % avg10; a calm machine reads about 4).</summary>
        public static readonly ConfigKey.IntKey CpuPressureWarnPercent = new("thresholds.cpuPressureWarnPercent", 0, 100) { Trust = KeyTrust.Display };

        /// <summary>E14 S6: io pressure (PSI some avg60, %) above this makes the machine BUSY — <c>pressure.io</c> and
        /// <c>wsl-care busy</c>. Default 10.</summary>
        public static readonly ConfigKey.IntKey IoPressureWarnPercent = new("thresholds.ioPressureWarnPercent", 0, 100) { Trust = KeyTrust.Display };

        /// <summary>E14 S5: swap LEFT (<c>SwapFree</c>, GB) under this warns — <c>memory.swapFree</c>; a swap no larger than the key is
        /// judged by <c>memory.swap</c> only. Default 4 (the 2026-10-07 evening had 2.4 GB of 12 left).</summary>
        public static readonly ConfigKey.IntKey SwapFreeWarnGb = new("thresholds.swapFreeWarnGb", 0, GbCeiling) { Trust = KeyTrust.Display };

        /// <summary>E14 S5: what the kernel PROMISED (<c>Committed_AS</c>) above this share of <c>MemTotal</c> (%) warns —
        /// <c>memory.committed</c>. Default 80 (the evening read 104 %, the calm 2026-10-02 tree 46 %).</summary>
        public static readonly ConfigKey.IntKey CommittedWarnPercent = new("thresholds.committedWarnPercent", 1, 1000) { Trust = KeyTrust.Display };

        /// <summary>The <c>bin</c> and <c>obj</c> folders under <c>~/git</c> warn above this (<c>disk.buildOutput</c>, #256). Default 100 — a
        /// STARTING VALUE: one machine grew from 3 to 270 GB unnoticed.</summary>
        public static readonly ConfigKey.IntKey BuildOutputWarnGb = new("thresholds.buildOutputWarnGb", 1, 100000) { Trust = KeyTrust.Display };

        /// <summary>More than this many entries directly in <c>/tmp</c> warn (<c>tmp.entries</c>, #256); the listing holds one name more
        /// than this at most, so the maximum bounds its memory. Default 10000 — a STARTING VALUE: a working machine
        /// had 1300, an overflowing one tens of thousands.</summary>
        public static readonly ConfigKey.IntKey TmpEntriesWarn = new("thresholds.tmpEntriesWarn", 100, 100000) { Trust = KeyTrust.Display };

        /// <summary>More than this many versions of one agent CLI or editor server in one folder warn (<c>tools.oldVersions</c>, #256).
        /// Default 5 — a STARTING VALUE: a working machine
        /// had three of each tool.</summary>
        public static readonly ConfigKey.IntKey ToolVersionsWarn = new("thresholds.toolVersionsWarn", 1, 1000) { Trust = KeyTrust.Display };

        /// <summary>More CPU seconds than this in 24 h by wsl-care's own units warn (<c>selfCost.cpu</c>, #230). Default 600: two machines used
        /// about 50 and 70 s a day on 2027-01-02, and 600 s is under 1 % of one core.</summary>
        public static readonly ConfigKey.IntKey SelfCpuSecondsWarn = new("thresholds.selfCpuSecondsWarn", 1, 86400) { Trust = KeyTrust.Display };

        /// <summary>A unit of wsl-care that holds more than this share (%) of its own memory limit warns (<c>selfCost.memory</c>, #230): at the
        /// limit the kernel ends it. Default 90.</summary>
        public static readonly ConfigKey.IntKey SelfMemoryPercentWarn = new("thresholds.selfMemoryPercentWarn", 1, 100) { Trust = KeyTrust.Display };

        /// <summary>More than this of wsl-care's own records and logs (MB) warns (<c>selfCost.state</c>, #230). Default 500: a machine in use
        /// since autumn held 30 MB on 2027-01-02.</summary>
        public static readonly ConfigKey.IntKey SelfStateMbWarn = new("thresholds.selfStateMbWarn", 1, 100000) { Trust = KeyTrust.Display };

        /// <summary>More runs of the program than this in any 60 minutes, for one account, warn (<c>selfCost.calls</c>, #230). Default 120: the
        /// busiest 60 minutes of one account on 2027-01-01 had 134, 99 of them <c>status</c>.</summary>
        public static readonly ConfigKey.IntKey SelfCallsPerHourWarn = new("thresholds.selfCallsPerHourWarn", 1, 100000) { Trust = KeyTrust.Display };

        /// <summary>The root volume warns above this use. Default 80.</summary>
        public static readonly ConfigKey.IntKey RootUsedWarnPercent = new("thresholds.rootUsedWarnPercent", 0, 100) { Trust = KeyTrust.Display };

        /// <summary>The journal warns when it holds less history than this. Default 7.</summary>
        public static readonly ConfigKey.IntKey JournalHistoryWarnDays = new("thresholds.journalHistoryWarnDays", 0, 3650) { Trust = KeyTrust.Display };

        /// <summary>Clock jumps warn above this many in 4 hours. Default 100.</summary>
        public static readonly ConfigKey.IntKey ClockJumpsWarnPer4h = new("thresholds.clockJumpsWarnPer4h", 0, 1000000) { Trust = KeyTrust.Display };

        /// <summary>Clock jumps up to this many in 4 hours are the rate of a periodic stepper, not a warning by themselves, while
        /// journald counts no more backward jumps than <see cref="TimeJumpsBackWarnPer4h"/> (no journal damage): Docker Desktop's
        /// <c>/initd</c> steps the clock every 30 s, 480 per 4 h (research/2026-10-12_wsl_clock_fight.md). Default 600 (480 + 25 %).</summary>
        public static readonly ConfigKey.IntKey ClockJumpsStepperFloorPer4h = new("thresholds.clockJumpsStepperFloorPer4h", 0, 1000000) { Trust = KeyTrust.Display };

        /// <summary>journald's "Time jumped backwards" warn above this many in the last 4 hours of this boot (the clock fight,
        /// PLAN_windows_time_guard.md D4; ≈ 436 per 4 h in the incident of 2026-10-08, none on a quiet day). Default 10.</summary>
        public static readonly ConfigKey.IntKey TimeJumpsBackWarnPer4h = new("thresholds.timeJumpsBackWarnPer4h", 0, 1000000) { Trust = KeyTrust.Display };

        /// <summary>A sysstat or atop sample older than this means the collector stopped. Default 30.</summary>
        public static readonly ConfigKey.IntKey CollectorFreshMinutes = new("thresholds.collectorFreshMinutes", 1, 1440) { Trust = KeyTrust.Display };

        /// <summary>The VM using this much of its ceiling is critical. Default 90.</summary>
        public static readonly ConfigKey.IntKey WslMemoryCriticalPercent = new("thresholds.wslMemoryCriticalPercent", 0, 100) { Trust = KeyTrust.Display };

        /// <summary>E15.S5: Windows' commit charge above this share of its commit limit (%) warns — <c>host.commit</c>. Default 80, a
        /// PROVISIONAL starting value: a heavy afternoon read 68.8 % (research/2026-10-12_host_memory.md); the full runs' records
        /// calibrate it.</summary>
        public static readonly ConfigKey.IntKey HostCommitWarnPercent = new("thresholds.hostCommitWarnPercent", 50, 99) { Trust = KeyTrust.Display };

        /// <summary>E15.S5: Windows' commit charge above this share of its commit limit (%) is critical — <c>host.commit</c>; it must
        /// be above <see cref="HostCommitWarnPercent"/> (a coupled rule). Default 90, PROVISIONAL.</summary>
        public static readonly ConfigKey.IntKey HostCommitCriticalPercent = new("thresholds.hostCommitCriticalPercent", 51, 100) { Trust = KeyTrust.Display };

        /// <summary>E15.S5: the Memory Compression process's working set above this many GiB warns — <c>host.compression</c>.
        /// Default 8, PROVISIONAL: a heavy afternoon read 6.0 GiB (research/2026-10-12_host_memory.md).</summary>
        public static readonly ConfigKey.IntKey HostCompressionWarnGb = new("thresholds.hostCompressionWarnGb", 1, 256) { Trust = KeyTrust.Display };
    }
}
