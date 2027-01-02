namespace WslCare.Core.Processes.Policy;

/// <summary>
/// Every argv template the product declares — the allowlist the <see cref="CommandPolicy"/> matches against. The
/// product's catalogue is the read commands of the collectors (<see cref="ReadCommandTemplates"/>), the detached-run unit commands (<see cref="Systemd.UnitCommands"/>, E6.S1) and the templates
/// every registered action declares (<see cref="Actions.ActionRegistry"/>); nothing else.
/// </summary>
public sealed class CommandCatalogue
{
    public CommandCatalogue(IReadOnlyList<CommandTemplate> templates)
    {
        if (templates.FirstOrDefault(t => t.Parts.SkipLast(1).Any(p => p is ArgPart.Repeat)) is { } misplaced)
        {
            throw new ArgumentException($"template {misplaced.Name}: a repeated slot may only be the last part", nameof(templates));
        }

        if (templates.FirstOrDefault(t => !HasWellFormedGroup(t)) is { } grouped)
        {
            throw new ArgumentException($"template {grouped.Name}: at most one repeated group, of words and at least one slot, and no repeated slot beside it", nameof(templates));
        }

        if (templates.FirstOrDefault(t => t.Executable.Length == 0 || t.Executable.IndexOfAny(['/', '\\']) >= 0) is { } pathed)
        {
            throw new ArgumentException($"template {pathed.Name}: the executable must be a bare name, never a path", nameof(templates));
        }

        Templates = templates;
    }

    private static bool HasWellFormedGroup(CommandTemplate template)
    {
        var groups = template.Parts.OfType<ArgPart.Group>().ToList();
        return groups.Count == 0
            || (groups.Count == 1 && groups[0] is { Min: >= 1, Slots: >= 1 } group && group.Parts.All(p => p is ArgPart.Literal or ArgPart.Slot) && !template.Parts.Any(p => p is ArgPart.Repeat));
    }

    /// <summary>No template at all: a policy over it refuses everything (deny by default).</summary>
    public static CommandCatalogue Empty { get; } = new([]);

    /// <summary>What the product may run.</summary>
    public static CommandCatalogue Product => ProductCatalogue.Value;

    public IReadOnlyList<CommandTemplate> Templates { get; }

    /// <summary>The machine-scoped template <paramref name="argv"/> (executable first) is an instance of; <c>null</c> for none.</summary>
    public CommandTemplate? MatchMachine(IReadOnlyList<string> argv) =>
        Templates.FirstOrDefault(t => t.Scope == CommandScope.Machine && string.Equals(t.Executable, argv[0], StringComparison.Ordinal) && t.Matches([.. argv.Skip(1)]));

    /// <summary>The user-scoped template <paramref name="wrapped"/> is an instance of; <c>null</c> for none.</summary>
    public CommandTemplate? MatchUser(WrappedCommand wrapped) =>
        Templates.FirstOrDefault(t => t.Scope == CommandScope.User && string.Equals(t.Executable, wrapped.ExecutableName, StringComparison.Ordinal) && t.Matches(wrapped.Arguments));

    private static readonly Lazy<CommandCatalogue> ProductCatalogue = new(() =>
        new CommandCatalogue([.. ReadCommandTemplates.All, .. Actions.ActionRegistry.Product.Actions.SelectMany(a => a.Commands), .. Systemd.UnitCommands.All, .. Updates.UpdateCommands.All]));
}
