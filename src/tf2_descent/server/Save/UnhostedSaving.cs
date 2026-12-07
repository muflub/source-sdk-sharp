using System.Globalization;

using SourceSharp.Abi;
using SourceSharp.Server;

using TF2.Descent.Rules.Hero;
using TF2.Descent.Server.Hero;
using TF2.Descent.Server.Items;
using TF2.Descent.Shared;

namespace TF2.Descent.Server.Save;

/// <summary>
/// When the unhosted save is written (the user's ruling, 2026-12-06): a change to a hero's items
/// (<see cref="IItemLedgerHook"/>) or to any sheet (<see cref="HeroSheets.Revision"/>) marks the
/// save due, and it is written once the change is <see cref="Debounce"/> seconds old; a
/// disconnect writes the leaver's, a level's end and the shutdown everyone's. Each player in the
/// game is written (bots are no heroes), by his unhosted key, once the ledger has loaded him.
/// A player whose save could not be read is told so <see cref="NoticeDelay"/> seconds after his
/// client becomes active, once his HUD is up. Hosted it does nothing: the host is the record.
/// </summary>
[HotReload(HotReload.Rebuilt, "a carried player is held for the save again (OnClientCarried)")]
[SideService(Side.Server)]
public sealed class UnhostedSaving(HostService host, HeroSaveFiles files, HeroSheets sheets, InMemoryItemLedger ledger,
                                   IConnectedClients clients, IEnginePlayers players, IBotPlayers bots, ClientMessages messages, ILog log)
    : IGameLifecycle, IFrameLifecycle, IClientLifecycle, IItemLedgerHook, IOrderedHook
{
    /// <summary>How old a change is before it is written: a burst of changes is one write.</summary>
    public const float Debounce = 1f;

    /// <summary>How long after his client is active a player is told his save could not be read.</summary>
    public const float NoticeDelay = 5f;

    /// <summary>The end of TF2 Descent's stages: after the wear is written at a level's end (First + 811).</summary>
    public const int Order = ModStages.First + 1700;

    public int HookOrder => Order;

    public int LifecycleOrder => Order;

    public int FrameOrder => Order;

    /// <summary>After the wear is written at a disconnect (First + 5), before the ledger (First + 7) and the players (First + 10) forget him.</summary>
    public int ClientLifecycleOrder => ModStages.First + 6;

    // Each player in the game: his key and his sheet as last seen. A level's end and the shutdown
    // come after the engine has let the clients go (no user id, no SteamID: the first live run
    // saved nothing at either), so the save names him as he was named while here.
    private readonly Dictionary<int, (string Key, HeroSheet? Sheet)> _held = [];
    private readonly Dictionary<int, float> _noticeIn = [];
    private bool _due;
    private float _dueFor;
    private long _sheetRevision;

    /// <summary>Saves written (a write whose content had not changed is not one).</summary>
    public int Writes { get; private set; }

    /// <summary>Whether a change waits to be written.</summary>
    public bool Due => _due;

    private bool On => host.Mode == HostingMode.Unhosted && files.Enabled;

    public void OnPostInit()
    {
        if (host.Mode != HostingMode.Unhosted)
            return;
        log.Msg(files.Off is { } off
            ? $"[TF2Descent/Save] unhosted save: off ({off})\n"
            : $"[TF2Descent/Save] unhosted save: {files.Directory} (each hero by his key: slot1 is a listen server's own player)\n");
    }

    public void OnClientActive(int entIndex)
    {
        if (!On || bots.IsBot(players.GetHandle(entIndex)) || HeroKeys.Unhosted(clients, entIndex) is not { } key)
            return;
        // His sheet now (unhosted, the save's or a new one): what a level's end saves if it is the last seen.
        _held[entIndex] = (key, sheets.Of(entIndex));
        _noticeIn[entIndex] = NoticeDelay;
    }

    /// <summary>
    /// A hot reload carried the player (plan_descent_logic L35): he is held for the save as he was
    /// when his client became active, so a change after the reload is saved, and so is his
    /// disconnect, the level's end and the shutdown. Nothing is told him again.
    /// </summary>
    public void OnClientCarried(int entIndex)
    {
        if (!On || bots.IsBot(players.GetHandle(entIndex)) || HeroKeys.Unhosted(clients, entIndex) is not { } key)
            return;
        _held[entIndex] = (key, sheets.Of(entIndex));
        _sheetRevision = sheets.Revision;
    }

    public void OnItemsChanged(ItemsChanged change)
    {
        if (On)
            MarkDue();
    }

    private void MarkDue()
    {
        if (_due)
            return;
        _due = true;
        _dueFor = 0;
    }

    public void OnThink(float frameTime)
    {
        if (!On)
            return;

        if (sheets.Revision != _sheetRevision)
        {
            _sheetRevision = sheets.Revision;
            foreach (int slot in _held.Keys.ToList())
                SheetOf(slot);
            MarkDue();
        }
        if (_due && (_dueFor += frameTime) >= Debounce)
            SaveAll(null);

        if (_noticeIn.Count == 0)
            return;
        foreach (int slot in _noticeIn.Keys.ToList())
        {
            float left = _noticeIn[slot] -= frameTime;
            if (left > 0)
                continue;
            _noticeIn.Remove(slot);
            if (_held.TryGetValue(slot, out var held) && files.TakeNotice(held.Key) is { } notice)
                messages.Notice(slot, notice.Token, notice.Arg);
        }
    }

    public void OnClientDisconnected(int entIndex)
    {
        if (!On || !_held.ContainsKey(entIndex))
            return;
        _noticeIn.Remove(entIndex);
        Save(entIndex, "disconnect");
        _held.Remove(entIndex);
    }

    public void OnLevelShutdown()
    {
        if (On)
            SaveAll("level end");
    }

    public void OnShutdown()
    {
        if (On)
            SaveAll("shutdown");
    }

    /// <summary>Writes every player's save now; <paramref name="why"/> is logged (null: a change, not logged each time).</summary>
    public void SaveAll(string? why)
    {
        _due = false;
        _dueFor = 0;
        foreach (int slot in _held.Keys.Order().ToList())
            Save(slot, why);
    }

    /// <summary>The slot's sheet: the live one while his client is here (kept as the last seen), else the last seen.</summary>
    private HeroSheet? SheetOf(int slot)
    {
        var (key, last) = _held[slot];
        if (clients.UserId(slot) < 0 || sheets.Of(slot) is not { } live)
            return last;
        _held[slot] = (key, live);
        return live;
    }

    private void Save(int slot, string? why)
    {
        string key = _held[slot].Key;
        if (files.Retired(key) || SheetOf(slot) is not { } sheet || ledger.SaveOf(key, sheet) is not { } hero)
            return;
        var written = files.Write(hero);
        if (written == SaveWrite.Written)
            Writes++;
        if (why is not null || (written == SaveWrite.Written && Writes == 1))
            log.Msg(string.Create(CultureInfo.InvariantCulture,
                $"[TF2Descent/Save] {key} ({why ?? "a change"}): {(written == SaveWrite.Written ? "saved" : written == SaveWrite.Unchanged ? "unchanged" : "not saved")}, level {sheet.Level}, {hero.Australium} Australium\n"));
    }
}
