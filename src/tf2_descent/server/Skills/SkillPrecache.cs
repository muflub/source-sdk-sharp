using SourceSharp.Abi;
using SourceSharp.Server;

using TF2.Descent.Rules;
using TF2.Descent.Rules.Skills;

namespace TF2.Descent.Server.Skills;

/// <summary>
/// The particles and sounds skills.json and spells.json name on their effects, precached as
/// each level loads (BossPrecache's reason: a data file names them, so no attribute can, and a
/// sound the engine was never told of plays as "not precached"). A particle's <c>{team}</c> is
/// precached as both teams' names.
/// </summary>
[SideService(Side.Server)]
public sealed class SkillPrecache(TF2DescentRules rules, IEnginePrecache precache) : IGameLifecycle
{
    /// <summary>In the skills band, before the entities spawn.</summary>
    public int LifecycleOrder => ModStages.First + 640;

    public void OnLevelInitPreEntity(string mapName)
    {
        var (sounds, particles) = Assets(rules);
        foreach (string s in sounds)
            precache.PrecacheScriptSound(s);
        foreach (string p in particles)
            precache.PrecacheParticleSystem(p);
    }

    /// <summary>The script sounds and particle systems the skills' and spells' effects name, each once, a <c>{team}</c> as both teams'.</summary>
    public static (IReadOnlyList<string> Sounds, IReadOnlyList<string> Particles) Assets(TF2DescentRules rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        var sounds = new SortedSet<string>(StringComparer.Ordinal);
        var particles = new SortedSet<string>(StringComparer.Ordinal);
        IEnumerable<EffectDef> effects = rules.Content.Skills.Rows.SelectMany(s => s.Effect)
            .Concat(rules.Content.Spells.Rows.SelectMany(s => s.Effect));
        foreach (var e in effects)
        {
            if (e.Sound is { Length: > 0 } sound)
                sounds.Add(sound);
            if (e.Particle is { Length: > 0 } particle)
                foreach (string team in new[] { "red", "blue" })
                    particles.Add(particle.Replace("{team}", team, StringComparison.Ordinal));
        }

        return ([.. sounds], [.. particles]);
    }
}
