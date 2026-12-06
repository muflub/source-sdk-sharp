using SourceSharp.Tests;

using TF2.Shared.Econ;

using Xunit;

namespace TF2.Tests;

/// <summary>
/// The schema's <c>attribute_controlled_attached_particles</c> table: the
/// particle system an attached-particle attribute's value names (an Unusual
/// effect index), read from the file at load, over a synthetic schema and the
/// shipped one.
/// </summary>
public sealed class AttachedParticleSchemaTests
{
    private const string Reason = "reads the shipped TF2 schema: the Steam install under bin/<config>/content, which a runner has not";

    // A minimal schema with one particles block.
    private static string With(string particles) =>
        "\"items_game\" { \"qualities\" { \"normal\" { \"value\" \"0\" } } \"items\" { } \"attributes\" { } " +
        "\"attribute_controlled_attached_particles\" { " + particles + " } }";

    private const string Burning =
        "\"cosmetic_unusual_effects\" { \"13\" { \"system\" \"superrare_burning1\" \"attach_to_rootbone\" \"1\" \"attachment\" \"muzzle\" } }";

    [Fact]
    public void An_entry_carries_its_system_rootbone_and_attachment()
    {
        var system = SchemaParser.Parse(With(Burning)).AttachedParticles[13];

        Assert.Equal("superrare_burning1", system.SystemName);
        Assert.True(system.FollowRootBone);
        Assert.Equal("muzzle", system.Attachment);
    }

    [Fact]
    public void An_entry_without_a_rootbone_word_follows_the_origin()
    {
        var system = SchemaParser.Parse(With("\"other_particles\" { \"4\" { \"system\" \"community_sparkle\" \"draw_in_viewmodel\" \"1\" } }"))
            .AttachedParticles[4];

        Assert.False(system.FollowRootBone);
        Assert.Null(system.Attachment);
        Assert.True(system.DrawInViewModel);
    }

    [Fact]
    public void The_cosmetic_block_names_its_entries_cosmetic()
    {
        Assert.Equal(AttachedParticleCategory.Cosmetic, SchemaParser.Parse(With(Burning)).AttachedParticles[13].Category);
    }

    [Fact]
    public void A_control_point_attachment_lands_at_its_index()
    {
        var system = SchemaParser.Parse(With("\"other_particles\" { \"3\" { \"system\" \"x\" \"control_point_2\" \"eyes\" } }"))
            .AttachedParticles[3];

        Assert.Equal("eyes", system.ControlPoints[2]);
    }

    [Fact]
    public void An_index_that_is_not_positive_refuses_the_schema()
    {
        Assert.Throws<ItemSchemaException>(() => SchemaParser.Parse(With("\"other_particles\" { \"0\" { \"system\" \"x\" } }")));
    }

    [Fact]
    public void The_service_finds_an_entry_by_its_system_name_in_any_case()
    {
        var schema = EconTestFiles.Schema(With(Burning));

        Assert.Equal(13, schema.FindAttachedParticle("SUPERRARE_Burning1")?.Id);
    }

    [NotOnCiFact(Reason)]
    public void The_shipped_schema_names_burning_flames_and_its_attribute()
    {
        string path = Path.Combine(ShippedContent.Dir, "scripts", "items", "items_game.txt");
        Assert.True(File.Exists(path), $"{path} is missing: the game's content dir holds the shipped schema");
        var schema = EconTestFiles.Schema(File.ReadAllText(path));

        var burning = schema.AttachedParticle(13);

        Assert.Equal("superrare_burning1", burning?.SystemName);
        Assert.Equal(AttachedParticleCategory.Cosmetic, burning!.Category);
        Assert.Equal("set_attached_particle", schema.Attribute("attach particle effect")?.AttributeClass);
    }
}
