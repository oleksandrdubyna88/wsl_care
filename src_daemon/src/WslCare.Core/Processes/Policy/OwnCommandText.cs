using WslCare.Core.Docker;
using WslCare.Core.Processes.Redaction;

namespace WslCare.Core.Processes.Policy;

/// <summary>
/// A command that the product starts itself, as messages and records name it: whole, and redacted by the one rule (#228).
/// </summary>
/// <remarks>A full Docker id in a command that a Docker template of the product describes stays: the template's slot takes nothing else, the
/// product read the id from Docker, and the record of a removal must name what was removed. The same digest in any other command is judged
/// like everything else.</remarks>
public static class OwnCommandText
{
    private const string Docker = "docker";

    private static readonly Lazy<IReadOnlyList<CommandTemplate>> DockerTemplates =
        new(() => [.. CommandCatalogue.Product.Templates.Where(t => t.Scope == CommandScope.Machine && t.Executable == Docker)]);

    public static string Of(IReadOnlyList<string> argv)
    {
        var own = argv[0] == Docker && argv.Any(DockerJson.IsFullId) && DockerTemplates.Value.Any(t => t.Matches([.. argv.Skip(1)]));
        return string.Join(' ', CommandLineRedaction.Redact(argv, RedactionLimits.Current, i => own && DockerJson.IsFullId(argv[i])));
    }
}
