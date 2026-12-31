using FluentAssertions;

using WslCare.Core.Config;

namespace WslCare.Core.Tests.Config;

/// <summary>One validator for both roads in — a file's JSON and the command line's text.</summary>
public sealed class ConfigValidationTests
{

    [Theory]
    [Critical]
    [InlineData("-1")]
    [InlineData("100001")]
    [InlineData("2.5")]
    [InlineData("many")]
    public void An_int_outside_its_range_or_not_a_whole_number_is_refused_with_the_range(string text)
    {
        ConfigValidation.Parse(ConfigKeys.Volumes.AnonymousMaxGb, text).Should().BeOfType<ValueCheck.Invalid>()
            .Which.Message.Should().Contain("volumes.anonymousMaxGb").And.Contain("from 0 to 100000");
    }
}
