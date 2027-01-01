using static WslCare.Cli.CommandLine;

namespace WslCare.Cli;

/// <summary>The arguments of the <c>store</c> verbs (#285). Each answers JSON only: a program calls them, not a person.</summary>
internal static class StoreArguments
{
    private const string SourceFlag = "--source";
    private const string NameFlag = "--name";
    private const string FolderFlag = "--folder";

    /// <summary>The longest name of a machine that the database takes.</summary>
    private const int MaxName = 200;

    internal static Request Ask(IReadOnlyList<string> rest) =>
        ReadOptions("store request", rest, [SourceFlag, FolderFlag], []) switch
        {
            (_, { } failure) => failure,
            var (options, _) when !Guid.TryParseExact(options.Values.GetValueOrDefault(SourceFlag), "D", out _) =>
                new Request.Failed($"\"{BinaryName} store request\" needs {SourceFlag} <id>, the id in the source block of that machine's status --json."),
            var (options, _) => new Request.StoreRequest(options.Values[SourceFlag], Folder(options)),
        };

    internal static Request Add(IReadOnlyList<string> rest) =>
        rest.Count == 0 || rest[0] != "-"
            ? new Request.Failed($"\"{BinaryName} store add\" takes - first: the page comes on stdin.")
            : ReadOptions("store add", [.. rest.Skip(1)], [NameFlag, FolderFlag], []) switch
            {
                (_, { } failure) => failure,
                var (options, _) when options.Values.GetValueOrDefault(NameFlag) is not { Length: > 0 and <= MaxName } =>
                    new Request.Failed($"\"{BinaryName} store add\" needs {NameFlag} <name>, the machine's name in at most {MaxName} characters."),
                var (options, _) => new Request.StoreAdd(options.Values[NameFlag], Folder(options)),
            };

    internal static Request Status(IReadOnlyList<string> rest) =>
        ReadOptions("store status", rest, [FolderFlag], []) switch
        {
            (_, { } failure) => failure,
            var (options, _) => new Request.StoreStatus(Folder(options)),
        };

    private static string Folder(Options options) => options.Values.GetValueOrDefault(FolderFlag, string.Empty);
}
