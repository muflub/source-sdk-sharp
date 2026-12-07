using TF2.Descent.Server.Save;

using Xunit;

namespace TF2.Descent.Tests;

public sealed partial class LanguageTokensTests
{
    /// <summary>The unhosted save's notices (a save that could not be read) are in the language file, each naming its mark.</summary>
    [Fact]
    public void Every_save_notice_token_is_in_the_language_file_with_its_mark()
    {
        var tokens = Tokens();

        foreach (string token in new[] { HeroSaveFiles.UnreadableToken, HeroSaveFiles.BackupToken })
        {
            Assert.True(tokens.TryGetValue(token, out string? text), token);
            Assert.Contains("%s1", text, StringComparison.Ordinal);
        }
    }
}
