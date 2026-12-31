using System.Runtime.InteropServices;

using FluentAssertions;

using WslCare.Core.Processes;

using static WslCare.Core.Tests.Processes.Redaction.RedactionCases;

namespace WslCare.Core.Tests.Processes.Redaction;

/// <summary>E15.S7 §2 (the Windows entry point): the Windows binary reads a command line as ONE string; <see cref="WindowsCommandLine.Split"/>
/// gives it back as arguments exactly as <c>CommandLineToArgvW</c> does, then the SAME rule judges them — so both binaries hold one
/// rule. A program that parses its raw line differently can carry a value the split does not isolate: the raw-line backstop
/// redacts the whole shown line then.</summary>
public sealed partial class WindowsRedactionTests
{
    /// <summary>Line → the arguments <c>CommandLineToArgvW</c> answers, measured on Windows 11 (2026-10-15) with the P/Invoke below.</summary>
    public static TheoryData<string, string[]> EdgeVectors => new()
    {
        { "p a\\\\\"b c\"", ["p", "a\\b c"] },
        { "p \"a\\\\\"", ["p", "a\\"] },
        { "p \"a\"\"b\"", ["p", "a\"b"] },
        { "p \"a b\"c d", ["p", "a bc", "d"] },
        { "p x \"\"", ["p", "x", ""] },
        { "p \"C:\\dir with space\\\" z", ["p", "C:\\dir with space\" z"] },
        { "p a\\\\\\\"b", ["p", "a\\\"b"] },
        { "p   lead  x\ty", ["p", "lead", "x", "y"] },
        { "p \"p q\" \"x\"\"y\"", ["p", "p q", "x\"y"] },
        { "p C:\\a\\\\b\" c d\"", ["p", "C:\\a\\\\b c d"] },
        { "\"C:\\my dir\\x.exe\" --a \\\"k\\\"", ["C:\\my dir\\x.exe", "--a", "\"k\""] },
        { "\"a\\\\\" z", ["a\\\\", "z"] },
        { "\"C:\\dir with space\\\" z", ["C:\\dir with space\\", "z"] },
        { "prog --auth:'my secret value'", ["prog", "--auth:'my", "secret", "value'"] },
    };

    [Theory]
    [Critical]
    [MemberData(nameof(EdgeVectors))]
    public void Split_reads_the_edge_cases_of_the_command_line_parser_as_Windows_does(string line, string[] expected)
    {
        WindowsCommandLine.Split(line).Should().Equal(expected, $"the line {line}");
    }

    [Fact]
    [Critical]
    public void A_windows_line_with_a_secret_the_split_cannot_isolate_is_redacted_whole_by_the_raw_line_backstop()
    {
        const string line = "prog.exe --auth:'my secret value'";

        WindowsCommandLine.Shown(line, Limits).Should().Be("<redacted>", "a program that parses its raw line differently keeps its secret outside any one argument");
    }

    private static string[] ArgvOf(string line)
    {
        var pointer = CommandLineToArgvW(line, out var count);
        try
        {
            return [.. Enumerable.Range(0, count).Select(i => Marshal.PtrToStringUni(Marshal.ReadIntPtr(pointer, i * IntPtr.Size))!)];
        }
        finally
        {
            LocalFree(pointer);
        }
    }

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CommandLineToArgvW(string commandLine, out int count);

    [LibraryImport("kernel32.dll")]
    private static partial nint LocalFree(nint memory);
}
