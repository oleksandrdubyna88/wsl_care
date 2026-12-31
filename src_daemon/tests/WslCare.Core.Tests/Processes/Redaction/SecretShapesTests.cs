using FluentAssertions;

using WslCare.Core.Processes.Redaction;

namespace WslCare.Core.Tests.Processes.Redaction;

/// <summary>E15.S7 design §2.2–§2.4, one level below the rule: the closed lists a command line is judged by — the secret words, the creds
/// shapes, the blob test, the entropy test, the program-specific flags — each held directly, so a wrong list is named before a wrong
/// verdict is.</summary>
public sealed class SecretShapesTests
{
    [Theory]
    [Critical]
    [InlineData("--password")]
    [InlineData("GITHUB_TOKEN")]
    [InlineData("--max-thinking-tokens")]
    [InlineData("AWS_SECRET_ACCESS_KEY")]
    [InlineData("--csrf_token")]
    [InlineData("--Authorization")]
    [InlineData("db-passwd")]
    [InlineData("--client-secret")]
    [InlineData("PRIVATE_KEY")]
    [InlineData("--passphrase")]
    [InlineData("--cookie")]
    [InlineData("--creds")]
    [InlineData("--pwd")]
    [InlineData("--bearer")]
    [InlineData("--key")]
    [InlineData("API_KEY")]
    [InlineData("-key")]
    [InlineData("x.key")]
    [InlineData("--pass")]
    [InlineData("/pass")]
    [InlineData("PASS")]
    [InlineData("/pass:")]
    public void A_name_holding_a_secret_word_or_the_whole_word_key_names_a_secret(string name)
    {
        SecretShapes.NamesASecret(name).Should().BeTrue();
    }

    [Theory]
    [Additional]
    [InlineData("{\"CollectorApiKey\":\"x\"}", true)]
    [InlineData("Authorization: Basic dXNlcjpwYXNz", true)]
    [InlineData("const token='x'; run(token)", true)]
    [InlineData("Server=db;Password=x", true)]
    [InlineData("{ \"key\": \"x\" }", true)]
    [InlineData("const net = require('net'); const client = net.createConnection({ host: '127.0.0.1', port: 41304 })", false)]
    [InlineData("tokenizer", false)]
    [InlineData("cmdkey /add:srv /pass:Hunter2", true)]
    [InlineData("bypass the proxy", false)]
    [InlineData("--passthrough=1", false)]
    [InlineData("tool --password Hunter2Invented --port 5", true)]
    [InlineData("the password is in the vault", true)]
    [InlineData("a plain sentence without any of the words", false)]
    public void A_blob_is_judged_by_a_secret_word_followed_by_a_separator(string text, bool expected)
    {
        SecretShapes.HoldsASecretBeforeASeparator(text).Should().Be(expected);
    }
}
