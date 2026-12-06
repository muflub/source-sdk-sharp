using SourceSharp.Abi;
using SourceSharp.Host.Sdk;

namespace TF2.Descent.Server;

/// <summary>
/// What a join came to, for the game thread: names and bytes, never a lease.
/// <paramref name="SteamId"/> is the player as the HOST knows them (SDK 2.6.0,
/// PlayerJoin.SteamId): the gateway validated it with Steam, while the engine,
/// hosted with sv_lan 1 and no Steam, reports a LAN or invalid id. Everything
/// about the player is keyed on it. <paramref name="ClientAddr"/> is the
/// player's real address; the engine sees a per-player loopback one.
/// <paramref name="Sheet"/> is the leased character's sheet as the host
/// holds it (opaque to the host; the rules' <c>SheetCodec</c> reads it).
/// </summary>
public sealed record JoinOutcome(
    bool Joined,
    string? Refusal = null,
    string? CharacterId = null,
    string? ClassName = null,
    string? Name = null,
    int ReachedDepth = 0,
    string? SteamId = null,
    string? ClientAddr = null,
    SourceSharp.Host.Contracts.CharacterSheet? Sheet = null,
    bool Travelled = false);

public sealed partial class HostLink
{
    /// <summary>A player's lease and kill-drop reserve, held on the SDK thread only.</summary>
    private sealed record Held(ICharacterLease Lease, IReserve? Reserve, string Peer);

    // SDK thread only: written and read inside OnSdkThread / Send bodies.
    private readonly Dictionary<string, Held> _held = new(StringComparer.Ordinal);

    /// <summary>The hook told when a player's lease is lost; set by the constructor.</summary>
    private IHooks<ILeaseHook>? _leaseHooks;

    /// <summary>
    /// Spec §5, the join: PlayerJoined, the character (created on the hub only),
    /// its lease, and on a level the reserve and the depth reached. All on the
    /// SDK thread, in order; the game gets the outcome.
    /// <paramref name="engineSteamId"/> is what the engine reports, used only
    /// when the host knows nothing of <paramref name="peer"/> (local mode).
    /// </summary>
    public Task<JoinOutcome> Join(string peer, string engineSteamId, BootInfo boot, string className, string playerName)
    {
        bool hub = string.Equals(boot.InstanceKind, "hub", StringComparison.Ordinal);

        return Call(async sdk =>
        {
            var joined = await sdk.Session.PlayerJoined(peer, engineSteamId);
            if (!joined.Ok)
                return new JoinOutcome(false, $"{joined.Refusal!.Error}: {joined.Refusal.Reason}");
            if (!joined.Value.Allowed)
                return new JoinOutcome(false, joined.Value.Reason);

            // From here on the player is who the host says, never who the engine says.
            if (HostSteamId(joined.Value) is not { } steamId)
            {
                await sdk.Session.PlayerLeft(joined.Value.SteamId, peer);
                return new JoinOutcome(false, NoSteamId);
            }

            string? clientAddr = joined.Value.ClientAddr;
            if (string.IsNullOrEmpty(clientAddr))
            {
                var known = await sdk.Peers.Resolve(peer);
                clientAddr = known.Ok ? known.Value.ClientAddr : null;
            }

            var list = await sdk.Characters.List(steamId);
            if (!list.Ok)
                return new JoinOutcome(false, $"{list.Refusal!.Error}: {list.Refusal.Reason}");

            var character = list.Value.FirstOrDefault();
            if (character is null)
            {
                if (!hub)
                    return new JoinOutcome(false, "no character: create one in town first");

                var created = await sdk.Characters.Create(steamId, className, CharacterName(playerName, steamId));
                if (!created.Ok)
                    return new JoinOutcome(false, $"{created.Refusal!.Error}: {created.Refusal.Reason}");
                character = created.Value;
            }

            var leased = await sdk.Characters.Lease(character.Id);
            if (!leased.Ok)
                return new JoinOutcome(false, $"{leased.Refusal!.Error}: {leased.Refusal.Reason}");

            var lease = leased.Value;
            lease.LeaseLost += (_, why, detail) =>
                _game.Post(() => _leaseHooks?.Each(nameof(ILeaseHook.OnLeaseLost), h => h.OnLeaseLost(steamId, why, detail)));

            IReserve? reserve = null;
            int reached = character.ReachedDepth;
            if (!hub)
            {
                reserve = sdk.Items.OpenReserve(lease);
                if (boot.Depth > reached)
                {
                    var deeper = await lease.SetReachedDepth(boot.Depth);
                    if (deeper.Ok)
                        reached = deeper.Value.ReachedDepth;
                }
            }

            bool travelled = await HopArrival(sdk, lease);
            _held[steamId] = new Held(lease, reserve, peer);
            return new JoinOutcome(true, null, character.Id, character.ClassName, character.Name, reached, steamId, clientAddr,
                                   SheetOf(lease.Character.Sheet), travelled);
        });
    }

    /// <summary>
    /// The character store's key a hop writes before it releases a hero (<see cref="MarkHop"/>): the time and the hop's
    /// target instance, so the server he arrives on knows he came by travel, not by a first join
    /// (<see cref="JoinOutcome.Travelled"/>).
    /// </summary>
    public const string HopArrivalKey = "hop_arrival";

    /// <summary>How long (ms) a hop's mark stands for an arrival: a hop never reached (the player left) is no travel a day later.</summary>
    public const long HopArrivalWindowMs = 10 * 60 * 1000;

    /// <summary>Whether a hop's mark made at <paramref name="mark"/> (Unix ms, or null for none) makes a join at <paramref name="nowMs"/> a travel arrival.</summary>
    public static bool IsHopArrival(long? mark, long nowMs) =>
        mark is { } at && nowMs >= at && nowMs - at <= HopArrivalWindowMs;

    /// <summary>A hop's mark: the time it was made (Unix ms, 8 bytes little-endian) and the target instance's id (UTF-8).</summary>
    public static byte[] EncodeHopMark(long atMs, string target)
    {
        var value = new byte[8 + System.Text.Encoding.UTF8.GetByteCount(target)];
        System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(value, atMs);
        System.Text.Encoding.UTF8.GetBytes(target, value.AsSpan(8));
        return value;
    }

    /// <summary>The time and target of a hop's mark; null for bytes no mark makes.</summary>
    public static (long At, string Target)? DecodeHopMark(byte[] value) =>
        value is { Length: >= 8 }
            ? (System.Buffers.Binary.BinaryPrimitives.ReadInt64LittleEndian(value), System.Text.Encoding.UTF8.GetString(value, 8, value.Length - 8))
            : null;

    /// <summary>
    /// Whether a join on <paramref name="instance"/> uses the mark up: only on the hop's target. A join elsewhere (local
    /// mode's Retry, which reconnects the player to the server he left, before he reaches the target) is a travel too,
    /// and leaves the mark for the arrival.
    /// </summary>
    public static bool UsesHopMark(string target, string instance) =>
        target.Length == 0 || string.Equals(target, instance, StringComparison.Ordinal);

    /// <summary>Writes the hop's mark into the leaving hero's character store; a refusal is logged and the hop goes on. SDK thread.</summary>
    private async Task MarkHop(ICharacterLease lease, string target)
    {
        if (_sdk is not { } sdk)
            return;
        var set = await sdk.Store.Character(lease).Set(HopArrivalKey, EncodeHopMark(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), target));
        if (!set.Ok)
            _log.Warning($"[TF2Descent] the hop's arrival mark of {lease.CharacterId} was refused: {set.Refusal!.Error} ({set.Refusal.Reason})\n");
    }

    /// <summary>Reads the joining hero's hop mark, clearing it on the hop's target: whether he arrived by travel. SDK thread.</summary>
    private async Task<bool> HopArrival(HostSdk sdk, ICharacterLease lease)
    {
        var store = sdk.Store.Character(lease);
        var got = await store.Get(HopArrivalKey);
        if (!got.Ok || got.Value is not { } entry || DecodeHopMark(entry.Value) is not { } mark)
            return false;
        if (UsesHopMark(mark.Target, sdk.Endpoint.InstanceId))
            await store.Delete(HopArrivalKey);
        return IsHopArrival(mark.At, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    }

    /// <summary>The most characters a new character's name keeps of the player's name.</summary>
    public const int CharacterNameLength = 32;

    /// <summary>
    /// A new character's name: the player's name as his client gives it (its <c>name</c>), trimmed, its control
    /// characters dropped, at most <see cref="CharacterNameLength"/> long, so a party member on another server, named
    /// by the host's card, reads as the player does here; <c>hero-&lt;SteamID&gt;</c> when he gives none.
    /// </summary>
    public static string CharacterName(string? playerName, string steamId)
    {
        string name = new string([.. (playerName ?? "").Where(c => !char.IsControl(c))]).Trim();
        if (name.Length > CharacterNameLength)
            name = name[..CharacterNameLength].TrimEnd();
        return name.Length > 0 ? name : $"hero-{steamId}";
    }

    /// <summary>The refusal for a player nobody can name: no host identity and no engine one.</summary>
    public const string NoSteamId = "Steam authentication is required on this server.";

    /// <summary>
    /// The SteamID a join answered (SDK 2.6.0): the host's when it knows the
    /// peer, else the engine's that was passed in. Null when that is no
    /// SteamID at all: empty, not a number, or 0 (an engine without Steam,
    /// and no gateway that knows the player).
    /// </summary>
    internal static string? HostSteamId(PlayerJoin joined) =>
        ulong.TryParse(joined.SteamId, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out ulong id) && id != 0
            ? joined.SteamId
            : null;

    /// <summary>The host's opaque sheet as the rules' contract names it.</summary>
    internal static SourceSharp.Host.Contracts.CharacterSheet SheetOf(OpaquePayload sheet) => new(sheet.Data, (int)sheet.SchemaVersion);

    /// <summary>The sheet to send, and its evidence: the game's when it gave one, else the lease's own sheet and none.</summary>
    internal static (OpaquePayload Sheet, OpaquePayload? Evidence) Payloads(SheetCheckpoint? sheet, OpaquePayload leased) =>
        sheet is null
            ? (leased, null)
            : (new OpaquePayload(sheet.Sheet.Data, (uint)sheet.Sheet.SchemaVersion),
               new OpaquePayload(sheet.Evidence.Data, (uint)sheet.Evidence.SchemaVersion));

    /// <summary>
    /// Spec §5: checkpoints the player's sheet: the game's current one with
    /// its evidence (HeroSheets), or, given none, the one the lease holds,
    /// sent back unchanged.
    /// </summary>
    public Task<bool> Checkpoint(string steamId, SheetCheckpoint? sheet) => Call(async _ =>
    {
        if (!_held.TryGetValue(steamId, out var held) || !held.Lease.IsHeld)
            return false;

        var (data, evidence) = Payloads(sheet, held.Lease.Character.Sheet);
        var result = await held.Lease.Checkpoint(data, evidence);
        if (!result.Ok)
            _log.Warning($"[TF2Descent] checkpoint for {steamId} refused: {result.Refusal!.Error} ({result.Refusal.Reason})\n");
        return result.Ok;
    });

    /// <summary>
    /// Spec §5, the leave: checkpoint (the game's last sheet, or the lease's
    /// own given none), release (the last call), PlayerLeft. A lease already
    /// released (a hop) or lost is not checkpointed again.
    /// </summary>
    public Task<bool> Leave(string steamId, string peer, SheetCheckpoint? sheet) => Call(async sdk =>
    {
        _reauths.Forget(steamId);

        if (_held.Remove(steamId, out var held) && held.Lease.IsHeld)
        {
            var (data, evidence) = Payloads(sheet, held.Lease.Character.Sheet);
            var saved = await held.Lease.Checkpoint(data, evidence);
            if (!saved.Ok)
                _log.Warning($"[TF2Descent] the leave's checkpoint for {steamId} was refused: {saved.Refusal!.Error} ({saved.Refusal.Reason})\n");
            await held.Lease.Release();
        }

        var left = await sdk.Session.PlayerLeft(steamId, peer);
        return left.Ok;
    });

    /// <summary>The players whose lease is held: what the checkpoint timer walks.</summary>
    public Task<IReadOnlyList<string>> HeldPlayers() =>
        Call(_ => Task.FromResult<IReadOnlyList<string>>(_held.Where(p => p.Value.Lease.IsHeld).Select(p => p.Key).ToArray()));

    /// <summary>
    /// Spec §6, a hop: checkpoint, release, then Ready, in that order, each
    /// awaited, all here on the SDK thread so nothing can put Ready first.
    /// </summary>
    /// <summary>Whose characters a hop releases: everyone held for a same-process hop, else the one player.</summary>
    internal static IReadOnlyList<string> Leaving(bool sameProcess, string steamId, IEnumerable<string> held)
        => sameProcess ? held.ToList() : [steamId];

    private async Task<bool> Hop(HopRequest hop)
    {
        // SAME PROCESS: the whole process becomes the target, so EVERY held
        // player is released first (docs/sdk-integration.md §6) -- a second
        // player's lease would otherwise still sit on the instance the process
        // is leaving. A later player's PrepareHop finds nothing left to release
        // and only says Ready for its own hop.
        foreach (var steamId in Leaving(hop.IsSameProcess, hop.SteamId, _held.Keys))
        {
            if (_held.Remove(steamId, out var held) && held.Lease.IsHeld)
            {
                await MarkHop(held.Lease, hop.TargetInstance);
                await held.Lease.Checkpoint(held.Lease.Character.Sheet);
                await held.Lease.Release();
            }
        }

        // The screen before the word: every hold is awaited before Ready, so
        // the game keeps the instance down while a dead player's death screen
        // shows (plan_descent_death §4 M2.3). A hold that throws is logged
        // and the hop goes on — Ready is never lost to a broken hold.
        var ready = await ReadyAfterHold(_readyHolds?.All, hop.SteamId, hop.Ready, _log);
        if (!ready.Ok)
            _log.Warning($"[TF2Descent] hop of {hop.SteamId} not acknowledged: {ready.Refusal!.Error} ({ready.Refusal.Reason})\n");
        return ready.Ok;
    }

    /// <summary>
    /// The holds, in order, then the answer of <paramref name="ready"/>: what
    /// the game waits on before a hop may be acknowledged
    /// (plan_descent_death §4 M2.3). A hold that throws is logged, never
    /// fatal — a service left waiting for nothing is worse than a screen cut
    /// short.
    /// </summary>
    internal static async Task<HostResult> ReadyAfterHold(IReadOnlyList<IHopReadyHold>? holds, string steamId,
                                                          Func<Task<HostResult>> ready, ILog log)
    {
        if (holds is not null)
        {
            foreach (var hold in holds)
            {
                try
                {
                    await hold.BeforeReady(steamId);
                }
                catch (Exception e)
                {
                    log.Warning($"[TF2Descent] hop of {steamId} held before Ready failed: {e.Message}\n");
                }
            }
        }
        return await ready();
    }
}
