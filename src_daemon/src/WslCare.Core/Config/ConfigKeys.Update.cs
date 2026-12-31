namespace WslCare.Core.Config;

/// <summary>The <c>update.*</c> keys (#257), in their own file: one file per key group. Machine layer only: root makes the request.</summary>
public static partial class ConfigKeys
{
    public static class Update
    {
        /// <summary>Whether a full run asks GitHub for the newest daemon release. Default true. Nothing is installed by it.</summary>
        public static readonly ConfigKey.BoolKey Check = new("update.check") { Trust = new(SafeDirection.None, MachineOnly: true) };

        /// <summary>The request's time limit. Default 10.</summary>
        public static readonly ConfigKey.IntKey TimeoutSeconds = new("update.timeoutSeconds", 1, 30) { Trust = new(SafeDirection.Lower, MachineOnly: true) };

        /// <summary>Output kept of the answer: 100 releases of about 13 KB each, three times over. Default 4194304.</summary>
        public static readonly ConfigKey.IntKey OutputCapBytes = new("update.outputCapBytes", 262144, 4194304) { Trust = new(SafeDirection.Lower, MachineOnly: true) };
    }
}
