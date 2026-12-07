using System.Globalization;
using System.Text.Json;

using SourceSharp.Abi;
using SourceSharp.Client;
using SourceSharp.Client.Standalone;

using TF2.Client.Player;
using TF2.Descent.Client.Content;
using TF2.Descent.Shared;
using TF2.Shared.Econ;

namespace TF2.Descent.Client.Items;

/// <summary>The particle system each Unusual effect shows (unusual_effects.json's <c>particle</c>), by the effect's index, read once from the embedded table.</summary>
[HotReload(HotReload.Transient, "a constant table or a cache filled again on first ask")]
[SideService(Side.Client)]
public sealed class UnusualParticleNames(DescentCatalog catalog)
{
    /// <summary>The table's name: the rules' unusual_effects.json.</summary>
    public const string Table = "unusual_effects";

    private IReadOnlyList<string>? _names;

    /// <summary>The particle system of each effect, in the table's order.</summary>
    public IReadOnlyList<string> Names => _names ??= Parse(
        catalog.Bytes(Table) ?? throw new InvalidOperationException("the client embeds no unusual_effects.json"));

    /// <summary>The particle system of the effect at <paramref name="index"/>; null for none.</summary>
    public string? Of(int index) => index >= 0 && index < Names.Count ? Names[index] : null;

    /// <summary>Each row's <c>particle</c>, in order.</summary>
    public static IReadOnlyList<string> Parse(byte[] json)
    {
        using var doc = JsonDocument.Parse(json);
        return [.. doc.RootElement.EnumerateArray().Select(row => row.GetProperty("particle").GetString() ?? "")];
    }
}

/// <summary>
/// THE UNUSUAL EFFECTS ON A HERO (plan_descent_logic §8.5; coordinator ruling 2026-12-05: an
/// equipped item with an Unusual effect shows stock's particle for that effect on the wearer, as
/// stock does). Each frame, for every hero this client holds, each effect on his networked state
/// (<see cref="HeroNetState.Unusuals"/>) runs its stock system on his player while he shows
/// (<see cref="TFWearerSight"/>: alive, not dormant, not seen from inside his eyes), and stops
/// when he dies, goes dormant, the camera enters his eyes, or the item comes off. A Descent item
/// has no wearable of its own, so the system is placed as stock places it on an Unusual hat
/// (<see cref="TFAttachedParticles"/>, the schema's entry for the system): a hat's root bone
/// merges onto the wearer's head, so the head bone stands for the root. The four places use the
/// player's Unusual particle slots, <see cref="FirstSlot"/> on. The engine stops every system at
/// a level's end, so the level shutdown forgets what ran.
/// </summary>
[HotReload(HotReload.Transient, "re-read from the entities and the caches every frame")]
[SideService(Side.Client)]
public sealed class HeroUnusualEffects(IClientStandalones standalones, IEngineEntities entities, ItemSchema schema,
                                       TFAttachedParticles particles, TFWearerSight sight, UnusualParticleNames names,
                                       ILog log)
    : IClientFrameThink, IClientLevelHook, IOrderedHook
{
    /// <summary>The player's first Unusual particle slot (the native table's 7 to 10).</summary>
    public const int FirstSlot = 7;

    /// <summary>The bone a hat's root merges onto: the stock cosmetic systems are made around it.</summary>
    public const string HeadBone = "bip_head";

    /// <summary>After the lamps (1300), beside the mod's other frame members.</summary>
    public int HookOrder => 1301;

    /// <summary>What runs on one hero: his player, and the wire's effect at each place (0 for none).</summary>
    private sealed class Worn(EntityHandle player)
    {
        public readonly EntityHandle Player = player;
        public readonly byte[] Running = new byte[HeroNetState.UnusualSlots];
    }

    private readonly Dictionary<int, Worn> _worn = [];
    private readonly HashSet<int> _seen = [];
    private readonly List<int> _gone = [];
    private readonly List<ClientStandaloneEntity> _live = [];

    /// <summary>How many systems run on the hero in <paramref name="playerIndex"/>.</summary>
    public int RunningOn(int playerIndex) =>
        _worn.TryGetValue(playerIndex, out var worn) ? worn.Running.Count(b => b != 0) : 0;

    public void ClientThink(float frameTime)
    {
        _seen.Clear();
        standalones.CopyLive(_live);
        foreach (var entity in _live)
        {
            if (entity is not ClientHeroEntity { State.IsLive: true } hero || hero.State.OwnerIndex == 0)
                continue;
            _seen.Add(hero.State.OwnerIndex);
            Update(hero.State);
        }

        _gone.Clear();
        foreach (var (index, worn) in _worn)
        {
            if (_seen.Contains(index))
                continue;
            StopAll(worn);
            _gone.Add(index);
        }

        foreach (int index in _gone)
            _worn.Remove(index);
    }

    public void OnLevelShutdown() => _worn.Clear();

    /// <summary>The hero's effects as his state and his sight decide them this frame.</summary>
    private void Update(HeroNetState state)
    {
        int index = state.OwnerIndex;
        var view = sight.Of(index, out var player);

        if (_worn.TryGetValue(index, out var worn) && worn.Player != player)
        {
            StopAll(worn);
            _worn.Remove(index);
            worn = null;
        }

        for (int place = 0; place < HeroNetState.UnusualSlots; place++)
        {
            byte want = state.Unusuals[place];
            var system = want == 0 ? null : SystemOf(want - 1);
            if (system is not null && !TFWearerSight.Shows(view, system))
                system = null;
            byte wanted = system is null ? (byte)0 : want;

            byte running = worn?.Running[place] ?? 0;
            if (wanted == running)
                continue;

            if (running != 0)
            {
                particles.Stop(worn!.Player, FirstSlot + place);
                worn.Running[place] = 0;
            }

            if (system is null)
                continue;
            // Kept as decided even when the start found no system: a .pcf without it is not
            // asked again every frame.
            worn ??= _worn[index] = new Worn(player);
            int root = entities.LookupBone(player, HeadBone);
            bool started = particles.Start(player, FirstSlot + place, system, root);
            worn.Running[place] = wanted;
            log.Msg(string.Create(CultureInfo.InvariantCulture,
                $"[TF2Descent/Unusual] player {index}: {system.SystemName} in slot {FirstSlot + place}, root bone {root}{(started ? "" : ", no such system")}\n"));
        }
    }

    /// <summary>The schema's entry for the effect's system: its placement; null when the schema has none.</summary>
    private AttachedParticleSystem? SystemOf(int effect) =>
        names.Of(effect) is { Length: > 0 } name ? schema.FindAttachedParticle(name) : null;

    private void StopAll(Worn worn)
    {
        for (int place = 0; place < worn.Running.Length; place++)
        {
            if (worn.Running[place] == 0)
                continue;
            particles.Stop(worn.Player, FirstSlot + place);
            worn.Running[place] = 0;
        }
    }
}
