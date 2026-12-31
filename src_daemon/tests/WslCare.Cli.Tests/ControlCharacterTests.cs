using FluentAssertions;

using Serilog.Events;
using Serilog.Parsing;

using WslCare.Cli.Logging;
using WslCare.TestSupport;

namespace WslCare.Cli.Tests;

/// <summary>
/// Nothing the user typed, and nothing read from a file, reaches stderr as a raw control character:
/// a refusal stays ONE line, and no newline, carriage return or escape sequence splits or repaints it.
/// </summary>
/// <remarks>The theory cases are NAMED fixtures rather than the strings themselves, so a failing test
/// name never carries an escape that clears the terminal it is printed on.</remarks>
public sealed class ControlCharacterTests
{

    [Fact]
    [Additional]
    public void The_console_sink_never_writes_a_control_character_carried_by_a_logged_value()
    {
        // A key read from the user's file is logged on stderr; "\u001b[2J" in JSON is a real escape by then.
        var output = new StringWriter();
        var sink = new AnsiConsoleSink(output);
        var template = new MessageTemplateParser().Parse("configuration error: {ConfigError}");

        sink.Emit(new LogEvent(DateTimeOffset.UtcNow, LogEventLevel.Error, null, template, [new LogEventProperty("ConfigError", new ScalarValue("unknown key \"\u001b[2J\nforged\""))]));
        sink.Emit(new LogEvent(DateTimeOffset.UtcNow, LogEventLevel.Fatal, new InvalidOperationException("boom \u001b[2J"), new MessageTemplateParser().Parse("internal error"), []));

        var text = output.ToString();
        TerminalText.ForeignControlCharacters(text).Should().BeEmpty("only the sink's own colour escapes may reach the terminal");
        CliRun.Lines(TerminalText.WithoutColour(text)).Should().Contain(l => l.EndsWith("configuration error: unknown key \"?[2J?forged\"", StringComparison.Ordinal), "a logged value cannot split its line");
        text.Should().Contain("boom ?[2J", "the exception is still rendered, its control characters replaced");
    }
}
