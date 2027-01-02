using WslCare.Core.Config;

namespace WslCare.Core.Processes.Policy;

/// <summary>Who a command runs as: the daemon itself (root under the timer), or the target user through <c>runuser</c>
/// (plan §15c #2).</summary>
public enum CommandScope
{
    Machine,
    User,
}

/// <summary>One element of a template's argument list — a closed set.</summary>
public abstract record ArgPart
{
    private ArgPart()
    {
    }

    /// <summary>Exactly this text.</summary>
    public sealed record Literal(string Text) : ArgPart;

    /// <summary>One value of <paramref name="Kind"/>.</summary>
    public sealed record Slot(string Name, SlotKind Kind) : ArgPart;

    /// <summary>Between <paramref name="Min"/> and <paramref name="Max"/> values of <paramref name="Kind"/> — only ever the
    /// LAST part (a batch of container ids, a list of volume names).</summary>
    public sealed record Repeat(string Name, SlotKind Kind, int Min, int Max) : ArgPart;

    /// <summary>Between <paramref name="Min"/> and <paramref name="Max"/> times <paramref name="Parts"/> (words and slots), with
    /// <paramref name="Separator"/> between two of them — the files of one <c>find</c>:
    /// <c>-inum 1 -path a -o -inum 2 -path b</c>. Fixed parts may follow it; a template has at most one.</summary>
    public sealed record Group(string Name, IReadOnlyList<ArgPart> Parts, string Separator, int Min, int Max) : ArgPart
    {
        /// <summary>The arguments of <paramref name="times"/> repetitions, the separators included.</summary>
        public int Length(int times) => (times * (Parts.Count + 1)) - 1;

        /// <summary>The values one repetition takes.</summary>
        public int Slots => Parts.Count(p => p is Slot);
    }
}

/// <summary>What binding a template's slots produced: the arguments, or why not — a value, never an exception.</summary>
public abstract record TemplateBinding
{
    private TemplateBinding()
    {
    }

    public sealed record Bound(IReadOnlyList<string> Arguments) : TemplateBinding;

    public sealed record Refused(string Reason) : TemplateBinding;
}

/// <summary>
/// One argv a component may run, DECLARED in code: the executable (a bare name, resolved on <c>PATH</c> — or, for a
/// user-scoped one, in the target user's bin folders), fixed words and typed slots (plan §15 #1, E3.S1). The
/// <see cref="CommandPolicy"/> allows an argv only when a declared template matches it; an action may only BIND the
/// templates it declares (<c>ActionCommands</c>), so neither a collector nor an action can run an argv nobody declared.
/// </summary>
/// <param name="Name">A stable short name (the log, the run detail).</param>
/// <param name="Scope">Run as the daemon, or as the target user.</param>
/// <param name="Executable">A bare name; never a path, never a shell.</param>
/// <param name="Parts">The arguments after the executable.</param>
/// <param name="Limits">How long it may run before its tree is killed, and how much of each stream is kept — read from the
/// configuration at the moment a request is built (E7.S2c), never frozen when the template is declared.</param>
public sealed record CommandTemplate(string Name, CommandScope Scope, string Executable, IReadOnlyList<ArgPart> Parts, CommandLimits Limits)
{
    /// <summary>A template whose limits are fixed values — a read template made from a <see cref="ToolCommand"/> (whose own values
    /// are read when it is built), or a test's own.</summary>
    public CommandTemplate(string name, CommandScope scope, string executable, IReadOnlyList<ArgPart> parts, TimeSpan ceiling, int outputCapChars)
        : this(name, scope, executable, parts, new CommandLimits.Fixed(ceiling, outputCapChars))
    {
    }

    /// <summary>A template whose limits are configuration keys: a timeout in seconds and an output cap in bytes.</summary>
    public CommandTemplate(string name, CommandScope scope, string executable, IReadOnlyList<ArgPart> parts, ConfigKey.IntKey timeoutSeconds, ConfigKey.IntKey outputCapBytes)
        : this(name, scope, executable, parts, new CommandLimits.Keyed(timeoutSeconds, outputCapBytes))
    {
    }

    /// <summary>Its executable is the product's OWN installed binary (plan §15r D1, E9.S4): started by the path
    /// <see cref="SelfBinary"/> checked, never a name looked up in the target user's bin folders; the policy allows such a
    /// template ONLY with that path, and that path ONLY for such a template. User-scoped, named <see cref="SelfBinary.Name"/>.</summary>
    public bool SelfInvocation { get; init; }

    /// <summary>An action may STREAM it (<c>ActionCommands.StreamAsync</c>): each line is a step of the run, and the longest step
    /// a run may take counts <c>archive.progressSilenceSeconds</c> for it rather than its ceiling (plan §15r D8). Every other
    /// template runs to its end and is read whole.</summary>
    public bool Streamed { get; init; }

    /// <summary>How long it may run before its tree is killed.</summary>
    public TimeSpan Ceiling => Limits.Ceiling;

    /// <summary>How much of each stream is kept.</summary>
    public int OutputCapChars => Limits.OutputCapChars;

    /// <summary>A template of exactly <paramref name="command"/>'s argv — every argument a literal — with its limits fixed.</summary>
    public static CommandTemplate Fixed(ToolCommand command) =>
        new(command.Name, CommandScope.Machine, command.Executable, [.. command.Arguments.Select(a => new ArgPart.Literal(a))], command.Ceiling, command.OutputCapChars);

    /// <summary>A template of exactly the command's argv, whose limits are read again from the command each time (E7.S2c).</summary>
    public static CommandTemplate Fixed(Func<ToolCommand> command)
    {
        var now = command();
        return new(now.Name, CommandScope.Machine, now.Executable, [.. now.Arguments.Select(a => new ArgPart.Literal(a))], new CommandLimits.Of(command));
    }

    /// <summary>The shape as a person reads it: <c>journalctl --vacuum-time=&lt;1..3650&gt;d</c>.</summary>
    public string Shape => string.Join(' ', [Executable, .. Parts.Select(Describe)]);

    /// <summary>Whether <paramref name="arguments"/> (the argv WITHOUT the executable) is an instance of this template.</summary>
    public bool Matches(IReadOnlyList<string> arguments) =>
        GroupAt is { } at ? GroupMatches(at, arguments) : WithoutGroupMatches(arguments);

    private bool WithoutGroupMatches(IReadOnlyList<string> arguments)
    {
        var fixedParts = FixedPartCount;
        return arguments.Count >= fixedParts && FixedPartsAccept(arguments, fixedParts) && TailAccepts(arguments, fixedParts);
    }

    /// <summary>Where the template's <see cref="ArgPart.Group"/> is; <c>null</c> when it has none.</summary>
    private int? GroupAt => Enumerable.Range(0, Parts.Count).Where(i => Parts[i] is ArgPart.Group).Select(i => (int?)i).FirstOrDefault();

    /// <summary>The fixed parts before the group, whole repetitions of it, the fixed parts after it — and nothing else.</summary>
    private bool GroupMatches(int at, IReadOnlyList<string> arguments)
    {
        var (group, after) = ((ArgPart.Group)Parts[at], Parts.Count - at - 1);
        var inside = arguments.Count - at - after;
        var times = (inside + 1) / (group.Parts.Count + 1);
        return times >= group.Min && times <= group.Max && inside == group.Length(times)
            && Enumerable.Range(0, at).All(i => Accepts(Parts[i], arguments[i]))
            && Enumerable.Range(0, inside).All(i => GroupAccepts(group, i, arguments[at + i]))
            && Enumerable.Range(0, after).All(i => Accepts(Parts[at + 1 + i], arguments[at + inside + i]));
    }

    private static bool GroupAccepts(ArgPart.Group group, int place, string value)
    {
        var part = place % (group.Parts.Count + 1);
        return part == group.Parts.Count ? string.Equals(value, group.Separator, StringComparison.Ordinal) : Accepts(group.Parts[part], value);
    }

    /// <summary>What the argument at <paramref name="place"/> (counted without the executable) may be; <c>null</c> for a fixed word, and for
    /// every place from a <see cref="ArgPart.Group"/> on.</summary>
    public SlotKind? KindAt(int place) => GroupAt is { } at && place >= at ? null : Parts[Math.Min(place, Parts.Count - 1)] switch
    {
        ArgPart.Slot slot => slot.Kind,
        ArgPart.Repeat repeat => repeat.Kind,
        _ => null,
    };

    /// <summary>The parts before a trailing <see cref="ArgPart.Repeat"/> (all of them when there is none).</summary>
    private int FixedPartCount => Parts.Count - (EndsWithRepeat ? 1 : 0);

    private bool EndsWithRepeat => Parts.Count > 0 && Parts[^1] is ArgPart.Repeat;

    private bool FixedPartsAccept(IReadOnlyList<string> arguments, int fixedParts) =>
        Parts.Take(fixedParts).Select((part, i) => Accepts(part, arguments[i])).All(ok => ok);

    private bool TailAccepts(IReadOnlyList<string> arguments, int fixedParts) =>
        Parts.Count > fixedParts ? RepeatAccepts((ArgPart.Repeat)Parts[^1], [.. arguments.Skip(fixedParts)]) : arguments.Count == fixedParts;

    /// <summary>The arguments with <paramref name="values"/> in the slots, in order (the last ones fill a <see cref="ArgPart.Repeat"/>);
    /// refused, naming the slot, when a value is not its shape or the count is wrong.</summary>
    public TemplateBinding Bind(IReadOnlyList<string> values)
    {
        var arguments = new List<string>();
        var next = 0;
        for (var at = 0; at < Parts.Count; at++)
        {
            var refused = Parts[at] is ArgPart.Group group
                ? TakeGroup(group, values, Parts.Skip(at + 1).Count(p => p is ArgPart.Slot), ref next, arguments)
                : Take(Parts[at], values, ref next, arguments);
            if (refused is { } refusal)
            {
                return new TemplateBinding.Refused($"{Name}: {refusal}");
            }
        }

        return next == values.Count
            ? new TemplateBinding.Bound(arguments)
            : new TemplateBinding.Refused($"{Name}: {values.Count - next} value(s) more than the template has slots for");
    }

    private static string? Take(ArgPart part, IReadOnlyList<string> values, ref int next, List<string> arguments)
    {
        switch (part)
        {
            case ArgPart.Literal literal:
                arguments.Add(literal.Text);
                return null;
            case ArgPart.Slot slot:
                return TakeOne(slot, values, ref next, arguments);
            case ArgPart.Repeat repeat:
                return TakeRest(repeat, values, ref next, arguments);
            default:
                throw new System.Diagnostics.UnreachableException("ArgPart is a closed set");
        }
    }

    /// <summary>As many repetitions as the values allow that the slots after the group do not need.</summary>
    private static string? TakeGroup(ArgPart.Group group, IReadOnlyList<string> values, int slotsAfter, ref int next, List<string> arguments)
    {
        var (times, rest) = Math.DivRem(values.Count - next - slotsAfter, group.Slots);
        if (rest != 0 || times < group.Min || times > group.Max)
        {
            return $"{group.Name} takes {group.Min} to {group.Max} times {group.Slots} value(s); got {values.Count - next - slotsAfter} value(s)";
        }

        for (var time = 0; time < times; time++)
        {
            if (time > 0)
            {
                arguments.Add(group.Separator);
            }

            foreach (var part in group.Parts)
            {
                if (Take(part, values, ref next, arguments) is { } refusal)
                {
                    return refusal;
                }
            }
        }

        return null;
    }

    private static string? TakeOne(ArgPart.Slot slot, IReadOnlyList<string> values, ref int next, List<string> arguments)
    {
        if (next >= values.Count || !slot.Kind.Accepts(values[next]))
        {
            return next >= values.Count ? $"no value for {slot.Name}" : $"{slot.Name} must be {slot.Kind.Describe}";
        }

        arguments.Add(values[next++]);
        return null;
    }

    private static string? TakeRest(ArgPart.Repeat repeat, IReadOnlyList<string> values, ref int next, List<string> arguments)
    {
        var rest = values.Skip(next).ToList();
        if (!RepeatAccepts(repeat, rest))
        {
            return $"{repeat.Name} takes {repeat.Min} to {repeat.Max} values of {repeat.Kind.Describe}; got {rest.Count}";
        }

        arguments.AddRange(rest);
        next = values.Count;
        return null;
    }

    private static bool RepeatAccepts(ArgPart.Repeat repeat, IReadOnlyList<string> values) =>
        values.Count >= repeat.Min && values.Count <= repeat.Max && values.All(repeat.Kind.Accepts);

    private static bool Accepts(ArgPart part, string value) => part switch
    {
        ArgPart.Literal literal => string.Equals(literal.Text, value, StringComparison.Ordinal),
        ArgPart.Slot slot => slot.Kind.Accepts(value),
        _ => false,
    };

    private static string Describe(ArgPart part) => part switch
    {
        ArgPart.Literal literal => literal.Text.Length > 40 ? $"<literal of {literal.Text.Length} chars>" : literal.Text,
        ArgPart.Slot slot => slot.Kind.Describe,
        ArgPart.Repeat repeat => $"{repeat.Kind.Describe}{{{repeat.Min}..{repeat.Max}}}",
        ArgPart.Group group => $"[{string.Join(' ', group.Parts.Select(Describe))} {group.Separator} ...]{{{group.Min}..{group.Max}}}",
        _ => throw new System.Diagnostics.UnreachableException("ArgPart is a closed set"),
    };
}
