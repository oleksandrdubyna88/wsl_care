using static WslCare.Cli.CommandLine;

namespace WslCare.Cli;

/// <summary>The arguments of the <c>store</c> verbs (#285). Each answers JSON only: a program calls them, not a person.</summary>
internal static class StoreArguments
{
    private const string SourceFlag = "--source";
    private const string NameFlag = "--name";
    private const string ToFlag = "--to";
    private const string FromFlag = "--from";
    private const string OffFlag = "--off";
    private const string SharedFlag = "--shared";

    /// <summary>The longest name of a machine that the database takes.</summary>
    private const int MaxName = 200;

    internal static Request Ask(IReadOnlyList<string> rest) =>
        ReadOptions("store request", rest, [SourceFlag], []) switch
        {
            (_, { } failure) => failure,
            var (options, _) when !Guid.TryParseExact(options.Values.GetValueOrDefault(SourceFlag), "D", out _) =>
                new Request.Failed($"\"{BinaryName} store request\" needs {SourceFlag} <id>, the id in the source block of that machine's status --json."),
            var (options, _) => new Request.StoreRequest(options.Values[SourceFlag]),
        };

    internal static Request Add(IReadOnlyList<string> rest) =>
        rest.Count == 0 || rest[0] != "-"
            ? new Request.Failed($"\"{BinaryName} store add\" takes - first: the page comes on stdin.")
            : ReadOptions("store add", [.. rest.Skip(1)], [NameFlag], []) switch
            {
                (_, { } failure) => failure,
                var (options, _) when options.Values.GetValueOrDefault(NameFlag) is not { Length: > 0 and <= MaxName } =>
                    new Request.Failed($"\"{BinaryName} store add\" needs {NameFlag} <name>, the machine's name in at most {MaxName} characters."),
                var (options, _) => new Request.StoreAdd(options.Values[NameFlag]),
            };

    internal static Request Status(IReadOnlyList<string> rest) => Alone("store status", rest, new Request.StoreStatus());

    internal static Request Discard(IReadOnlyList<string> rest) => Alone("store discard", rest, new Request.StoreDiscard());

    internal static Request Move(IReadOnlyList<string> rest) => WithPath("store move", rest, ToFlag, "the folder", path => new Request.StoreMove(path));

    internal static Request Merge(IReadOnlyList<string> rest) => WithPath("store merge", rest, FromFlag, "the backup's file", path => new Request.StoreMerge(path));

    internal static Request Copy(IReadOnlyList<string> rest) => Alone("store copy", rest, new Request.StoreCopy());

    internal static Request Share(IReadOnlyList<string> rest) =>
        ReadOptions("store share", rest, [ToFlag], [OffFlag]) switch
        {
            (_, { } failure) => failure,
            var (options, _) when options.Values.GetValueOrDefault(ToFlag) is { Length: > 0 } folder && !options.Flags.Contains(OffFlag) => new Request.StoreShareWith(folder),
            var (options, _) when options.Values.Count == 0 && options.Flags.Contains(OffFlag) => new Request.StoreShareWith(null),
            _ => new Request.Failed($"\"{BinaryName} store share\" needs {ToFlag} <folder> or {OffFlag}."),
        };

    internal static Request Read(IReadOnlyList<string> rest) => rest.ToArray() switch
    {
        [SourceFlag, var id, SharedFlag, .. var inner] when Guid.TryParseExact(id, "D", out var source) => Read(source.ToString("D"), shared: true, inner),
        [SourceFlag, var id, .. var inner] when Guid.TryParseExact(id, "D", out var source) => Read(source.ToString("D"), shared: false, inner),
        _ => new Request.Failed($"\"{BinaryName} store read\" needs {SourceFlag} <id> first, the id of the machine in store status."),
    };

    private static Request Read(string source, bool shared, string[] command) =>
        Inner(command) is var inner && inner is Request.Failed ? inner : new Request.StoreRead(source, shared, inner);

    private static Request Inner(string[] command) => command switch
    {
        ["logs", .. var options] => ParseLogs(options),
        ["runs", "show", .. var options] => ParseRunsShow(options),
        ["runs", .. var options] => ParseRuns(options),
        _ => new Request.Failed($"\"{BinaryName} store read\" answers logs, runs or runs show."),
    };

    private static Request Alone(string verb, IReadOnlyList<string> rest, Request request) => ReadOptions(verb, rest, [], []).Failure ?? request;

    private static Request WithPath(string verb, IReadOnlyList<string> rest, string flag, string what, Func<string, Request> request) =>
        ReadOptions(verb, rest, [flag], []) switch
        {
            (_, { } failure) => failure,
            var (options, _) when options.Values.GetValueOrDefault(flag) is { Length: > 0 } path => request(path),
            _ => new Request.Failed($"\"{BinaryName} {verb}\" needs {flag} <path>, {what}."),
        };
}
