using System.Globalization;

using static WslCare.Cli.CommandLine;

namespace WslCare.Cli;

/// <summary>The arguments of <c>build-output scan</c> and <c>build-output clean</c> (A24, #241).</summary>
internal static class BuildOutputArguments
{
    private const string RunIdFlag = "--run-id";
    private const string BudgetFlag = "--budget-seconds";

    internal static Request ParseClean(IReadOnlyList<string> rest) =>
        ReadOptions("build-output clean", rest, [RunIdFlag, BudgetFlag], [JsonFlag]) switch
        {
            (_, { } failure) => failure,
            var (options, _) when !options.Values.TryGetValue(RunIdFlag, out var run) || Core.Records.RunId.TryParse(run) is null =>
                new Request.Failed($"\"{BinaryName} build-output clean\" is a part of a run and needs {RunIdFlag} <runId>. To clean, use \"{BinaryName} act A24\"."),
            var (options, _) when Budget(options.Values.GetValueOrDefault(BudgetFlag, string.Empty)) is not { } =>
                new Request.Failed($"\"{BinaryName} build-output clean {BudgetFlag}\" takes a whole number of seconds from 1 to {Core.Config.ConfigKeys.BuildOutput.MaxSeconds.Max}."),
            var (options, _) => new Request.BuildOutputClean(options.Values[RunIdFlag], Budget(options.Values[BudgetFlag])!.Value),
        };

    private static int? Budget(string text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) && seconds >= 1 && seconds <= Core.Config.ConfigKeys.BuildOutput.MaxSeconds.Max ? seconds : null;
}
