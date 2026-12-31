using System.Text;

using FluentAssertions;

using WslCare.Core.Config;
using WslCare.Core.Files;
using WslCare.Core.Systemd;

namespace WslCare.Core.Tests.Config;

/// <summary>
/// Retro review of PR #8, O1 (2026-10-06): every <c>timer.periodHours</c> the configuration ACCEPTS renders a timer drop-in whose
/// calendar systemd accepts and that fires every that many hours. <c>periodHours = 24</c> passed validation (range 1..24, "divides
/// 24") and rendered <c>OnCalendar=*-*-* 00/24:00:00</c>, which systemd 255 refuses ("Invalid argument"; <c>verify</c>: "Timer unit
/// lacks value setting. Refusing") — so after <c>install.sh</c> wrote that drop-in the timer never fired.
/// </summary>
public sealed partial class TimerCalendarTests
{
    private static readonly ConfigLayerFile Machine = new(ConfigLayer.Machine, "/etc/wsl-care/config.json");

    private const int HoursPerDay = 24;

    /// <summary>Every period the configuration accepts — derived from the key's range and the loader's own rules, never retyped.</summary>
    public static TheoryData<int> AcceptedPeriods() =>
        [.. Enumerable.Range(ConfigKeys.Timer.PeriodHours.Min, ConfigKeys.Timer.PeriodHours.Max - ConfigKeys.Timer.PeriodHours.Min + 1).Where(h => !Load(h).IsObserveOnly)];

    [Theory]
    [Critical]
    [MemberData(nameof(AcceptedPeriods))]
    public void Every_accepted_period_renders_a_calendar_that_restarts_at_midnight_in_the_form_systemd_accepts(int hours)
    {
        Calendar(hours).Should().Be(hours == HoursPerDay ? "*-*-* 00:00:00" : $"*-*-* 00/{hours}:00:00",
            "a repetition of 24 hours is not a repetition systemd accepts: once a day is midnight itself");
        Render(hours).Should().Contain("OnCalendar=\nOnCalendar=", "the empty assignment still clears the unit's own calendar first");
    }

    private static ConfigLoadResult Load(int hours) =>
        ConfigLoader.Load(
        [
            (ConfigLoader.DefaultsFile, new FileReadResult.Content(ConfigLoader.EmbeddedDefaults())),
            (Machine, new FileReadResult.Content(Encoding.UTF8.GetBytes($$"""{ "timer": { "periodHours": {{hours}} } }"""))),
        ]);

    private static string Render(int hours)
    {
        using (Tuning.Use(Load(hours).Config))
        {
            return UnitDropIns.Render(UnitDropIns.Timer);
        }
    }

    /// <summary>The calendar the timer's drop-in sets: its one non-empty <c>OnCalendar=</c>.</summary>
    private static string Calendar(int hours) =>
        Render(hours).Split('\n').Single(l => l.StartsWith("OnCalendar=", StringComparison.Ordinal) && l.Length > "OnCalendar=".Length)["OnCalendar=".Length..];
}
