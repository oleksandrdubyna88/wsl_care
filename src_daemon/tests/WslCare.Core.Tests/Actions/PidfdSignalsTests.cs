using System.Globalization;

using FluentAssertions;
using WslCare.Core.Hosting;
using WslCare.Core.Processes;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Actions;

/// <summary>
/// The pidfd sender's LOGIC over a fake of its native calls (<see cref="IPidfdCalls"/>) and a clock the test moves — on any
/// platform: a <c>poll</c> that fails is a failure, never an end (independent review of E3, item 6), and A11's suspects share
/// ONE grace across all of them, so three that ignore <c>SIGTERM</c> take one grace, not three (gate finding #9).
/// </summary>
public sealed class PidfdSignalsTests : IDisposable
{
    private const int SigTerm = 15;

    private readonly LinuxSandbox _sandbox = new("pidfd-logic");
    private readonly ManualTimeProvider _clock = new(FixedTimeProvider.DefaultNow);

    public void Dispose() => _sandbox.Dispose();

    /// <summary>Native calls where every process is alive and never ends; a poll "waits" by moving the clock, or fails.</summary>
    private sealed class NeverEnding(ManualTimeProvider clock) : IPidfdCalls
    {
        public int PollError { get; init; }

        public List<(int Fd, int Signal)> Sent { get; } = [];

        public List<int> Closed { get; } = [];

        public Action OnPoll { get; init; } = static () => { };

        public int Open(int pid) => pid;

        public int Signal(int fd, int signal)
        {
            Sent.Add((fd, signal));
            return 0;
        }

        public int Poll(IReadOnlyList<int> fds, bool[] ready, int milliseconds)
        {
            if (PollError != 0)
            {
                return -PollError;
            }

            OnPoll();
            clock.Advance(TimeSpan.FromMilliseconds(milliseconds));
            return 0;
        }

        public void Close(int fd) => Closed.Add(fd);
    }

    private void Stat(int pid, long cpuTicks = 100, long start = 4000)
    {
        _sandbox.Write($"/proc/{pid}/stat", string.Create(CultureInfo.InvariantCulture, $"{pid} (VBCSCompiler) S 1 {pid} {pid} 0 -1 0 0 0 0 0 {cpuTicks} 0 0 0 20 0 1 0 {start} 0 0\n"));
        _sandbox.Write($"/proc/{pid}/status", "Name:\tVBCSCompiler\nState:\tS (sleeping)\nPPid:\t1\nUid:\t1000\t1000\t1000\t1000\nRssAnon:\t1000 kB\nRssShmem:\t0 kB\n");
    }

    private PidfdProcessSignals Signals(IPidfdCalls calls) => new(_sandbox.Files, ((LinuxHostPaths)_sandbox.Paths).ProcRoot, calls, _clock);

    /// <summary>Plan E14 S7b.2: a relay gets SIGTERM ONLY — a survivor of the grace is reported still running, and no SIGKILL is
    /// ever sent through the pin.</summary>
    [Fact]
    [Critical]
    public async Task The_sigterm_only_call_sends_sigterm_once_and_reports_a_survivor_still_running_never_killed()
    {
        Stat(10);
        var calls = new NeverEnding(_clock);
        var started = _clock.GetUtcNow();

        var outcomes = await ((IProcessSignals)Signals(calls)).TerminateOnlyAsync([new ProcessIdentity(10, 4000)], TimeSpan.FromSeconds(10), CancellationToken.None);

        outcomes.Should().ContainSingle().Which.Should().BeOfType<SignalOutcome.StillRunning>()
            .Which.Reason.Should().Contain("SIGTERM").And.Contain("no SIGKILL");
        calls.Sent.Should().Equal([(10, SigTerm)], "one SIGTERM through the pin, never a SIGKILL");
        (_clock.GetUtcNow() - started).Should().BeLessThan(TimeSpan.FromSeconds(10) + PidfdProcessSignals.KillWait, "no kill wait follows the grace");
        calls.Closed.Should().Equal([10]);
    }
}
