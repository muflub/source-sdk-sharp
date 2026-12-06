using TF2.Descent.Rules;
using TF2.Descent.Rules.Items;

using Xunit;

using static TF2.Descent.Tests.Skills.SkillContent;

namespace TF2.Descent.Tests;

/// <summary>
/// The spells' copy (plan_descent_logic §8.6, 2026-12-05): every spells.json row loads clean,
/// is read from a tome, and has its name and description in the language file as
/// tools/descent-content-tokens writes them (<c>#Descent_SpellName_&lt;id&gt;</c>,
/// <c>#Descent_SpellDesc_&lt;id&gt;</c>), so a spell added or renamed without its copy fails.
/// </summary>
public sealed partial class LanguageTokensTests
{
    [Fact]
    public void Every_spell_name_and_description_is_in_the_language_file_as_the_content_spells_it()
    {
        var tokens = Tokens();
        var spells = new TF2DescentRules().Content.Spells.Rows;

        Assert.True(spells.Count >= 10, $"only {spells.Count} spells");
        Assert.All(spells, s =>
        {
            Assert.Equal(s.Name, tokens.GetValueOrDefault($"#Descent_SpellName_{s.Id}"));
            Assert.Equal(s.Description, tokens.GetValueOrDefault($"#Descent_SpellDesc_{s.Id}"));
        });
    }

    [Fact]
    public void Every_spell_loads_clean_and_is_read_from_a_tome()
    {
        var rules = new TF2DescentRules();
        var tomes = rules.Content.Get<ConsumableSettings>(ConsumableTable.TableName).Tomes;

        Assert.Empty(Errors(ShippedCopy()));
        Assert.All(rules.Content.Spells.Rows, s => Assert.Contains(tomes, t => t.Spell == s.Id));
    }
}
