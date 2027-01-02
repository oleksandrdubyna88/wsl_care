using System.Globalization;

using WslCare.Core.Collectors;
using WslCare.Core.Health;
using WslCare.Core.Processes;
using WslCare.Core.Processes.Policy;

namespace WslCare.Core.WslContainers;

/// <summary>
/// Questions to one session. After the first one without an answer nothing more is asked: a session that does not answer would otherwise
/// cost the whole time limit for each of a dozen questions.
/// </summary>
public sealed class WslcQuestions(ICommandRunner runner, string session)
{
    /// <summary>The exit codes of <c>timeout</c> inside the session: ended, and killed.</summary>
    private static readonly int[] TimedOutInside = [124, 137];

    private string _problem = string.Empty;

    /// <summary>The answer to <paramref name="template"/>, a command inside the session, read by <paramref name="read"/>.</summary>
    public async Task<Reading<T>> AskAsync<T>(CommandTemplate template, IReadOnlyList<string> values, Func<string, Reading<T>> read, CancellationToken cancellationToken)
    {
        if (_problem.Length > 0)
        {
            return Reading.Missing<T>(_problem);
        }

        var answer = (await AskAsync(runner, template, Values(template, session, values), cancellationToken).ConfigureAwait(false)).Bind(read);
        _problem = answer.ReasonOrEmpty;
        return answer;
    }

    /// <summary><paramref name="template"/> asked for <paramref name="ids"/>, as many in one command as it takes; nothing is asked for none.</summary>
    public async Task<Reading<IReadOnlyList<T>>> AskEachAsync<T>(CommandTemplate template, IReadOnlyList<string> ids, Func<string, Reading<IReadOnlyList<T>>> read, CancellationToken cancellationToken)
    {
        var all = new List<T>();
        foreach (var batch in ids.Chunk(WslcCommands.BatchSize))
        {
            if (await AskAsync(template, batch, read, cancellationToken).ConfigureAwait(false) is not Reading<IReadOnlyList<T>>.Available { Value: var rows })
            {
                return Reading.Missing<IReadOnlyList<T>>(_problem);
            }

            all.AddRange(rows);
        }

        return Reading.Of<IReadOnlyList<T>>(all);
    }

    /// <summary>The first two slots of a command inside a session — the session, and the time it has there — and then its own.</summary>
    public static IReadOnlyList<string> Values(CommandTemplate template, string session, IReadOnlyList<string> values) =>
        template.Limits is CommandLimits.InsideASession { TimeoutSeconds: var key }
            ? [session, Config.Tuning.Current.Int(key).ToString(CultureInfo.InvariantCulture), .. values]
            : throw new ArgumentException($"{template.Name} is no command inside a session", nameof(template));

    /// <summary>The standard output of one command, or why there is none.</summary>
    public static async Task<Reading<string>> AskAsync(ICommandRunner runner, CommandTemplate template, IReadOnlyList<string> values, CancellationToken cancellationToken)
    {
        if (template.Bind(values) is not TemplateBinding.Bound { Arguments: var arguments })
        {
            return Reading.Missing<string>($"{template.Name} does not take these values");
        }

        var command = new ToolCommand(template.Executable, template.Name, arguments, template.Ceiling, template.OutputCapChars) { Summary = $"{template.Executable} ({template.Name})" };
        var outcome = await runner.RunAsync(command.ToRequest(), cancellationToken).ConfigureAwait(false);
        return outcome is CommandOutcome.Exited { ExitCode: var code } && TimedOutInside.Contains(code)
            ? Reading.Missing<string>($"{command.Summary} did not answer in its time inside WSL containers")
            : ToolAnswers.Read(command, outcome);
    }
}
