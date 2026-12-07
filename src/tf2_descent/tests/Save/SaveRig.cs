using SourceSharp.Abi;
using SourceSharp.Server;
using SourceSharp.Shared;

using TF2.Descent.Server.Hero;
using TF2.Descent.Server.Items;
using TF2.Descent.Server.Save;
using TF2.Descent.Tests.Hero;

namespace TF2.Descent.Tests.Save;

/// <summary>
/// A checkout's game dir in a temp directory (<c>&lt;root&gt;/bin/debug/mods/tf2_descent</c>, with a
/// gameinfo.txt), and sessions over it: each one the services a server process builds afresh
/// (the save files, the sheets, the in-memory ledger, the saving), over one <see cref="HeroRig"/>
/// whose player is in <see cref="HeroRig.Index"/>.
/// </summary>
internal sealed class SaveRig : IDisposable
{
    public readonly HeroRig Hero = new();
    public readonly string Root = Directory.CreateTempSubdirectory("tf2_descent-save-").FullName;

    /// <summary>
    /// A checkout as <c>make setup</c> lays it out: <c>bin/debug</c> with its mods.yaml, and the
    /// mod's gameinfo.txt a link into the checkout's source, <c>game/mod_tf2_descent</c>.
    /// </summary>
    public SaveRig()
    {
        Directory.CreateDirectory(GameDir);
        Directory.CreateDirectory(SourceDir);
        File.WriteAllText(Path.Combine(Root, "bin", "debug", "mods.yaml"), "mods: {}\n");
        File.WriteAllText(Path.Combine(SourceDir, "gameinfo.txt"), "\"GameInfo\" {}");
        File.CreateSymbolicLink(Path.Combine(GameDir, "gameinfo.txt"), Path.Combine(SourceDir, "gameinfo.txt"));
    }

    public string GameDir => Path.Combine(Root, "bin", "debug", "mods", "tf2_descent");

    /// <summary>The checkout's source of the mod's files (tracked): never written.</summary>
    public string SourceDir => Path.Combine(Root, "game", "mod_tf2_descent");

    public string SaveDir => Path.Combine(GameDir, HeroSaveFiles.DirectoryName);

    public void Dispose() => Directory.Delete(Root, recursive: true);

    public Session Start(params string[] args) => new(this, GameDir, args);

    /// <summary>The files of the save dir, by name.</summary>
    public string[] SaveFiles() =>
        Directory.Exists(SaveDir) ? [.. Directory.GetFiles(SaveDir).Select(Path.GetFileName).Order(StringComparer.Ordinal)!] : [];

    internal sealed class Mod(string gameDir) : IModInfo
    {
        public string Id => "tf2_descent";
        public string GameDir => gameDir;
        public string ManagedDir => gameDir;
        public IReadOnlyList<string> AssembliesFor(Side side) => [];
    }

    internal sealed class CommandLine(params string[] args) : ILocalCommandLine
    {
        public IReadOnlyList<string> Args { get; } = args;
    }

    private sealed class NoBots : IBotPlayers
    {
        public EntityHandle Add(string name, IReadOnlyList<KeyValuePair<string, string>> userInfo, out string refusal, int team = 0)
        {
            refusal = "no bots";
            return EntityHandle.None;
        }
        public bool IsBot(EntityHandle player) => false;
        public bool Kick(EntityHandle bot, string reason) => false;
        public IReadOnlyList<BotPlayer> Bots => [];
    }

    /// <summary>
    /// The rig's clients, until <see cref="Gone"/>: then no user id and no SteamID, as the engine
    /// answers for a client it has let go (at a level's end and at the shutdown).
    /// </summary>
    internal sealed class LeavingClients(IConnectedClients inner) : IConnectedClients
    {
        public bool Gone { get; set; }
        public float? AvgLatency(int entIndex) => inner.AvgLatency(entIndex);
        public string? ClientConVar(int entIndex, string name) => inner.ClientConVar(entIndex, name);
        public ulong SteamId64(int entIndex) => Gone ? 0 : inner.SteamId64(entIndex);
        public string? Address(int entIndex) => inner.Address(entIndex);
        public int UserId(int entIndex) => Gone ? -1 : inner.UserId(entIndex);
        public void Kick(int entIndex, string reason) => inner.Kick(entIndex, reason);
        public void ClientCommand(int entIndex, string command) => inner.ClientCommand(entIndex, command);
        public void Reconnect(int entIndex) => inner.Reconnect(entIndex);
    }

    /// <summary>One server process's services over the rig's game dir.</summary>
    internal sealed class Session
    {
        private readonly List<IItemLedgerHook> _hooks = [];

        public Session(SaveRig rig, string gameDir, string[] args)
        {
            Clients = new LeavingClients(rig.Hero.Players);
            var h = rig.Hero;
            Files = new HeroSaveFiles(new Mod(gameDir), new CommandLine(args), new HeroSaveCodec(h.Rules), h.Log);
            Sheets = new TF2.Descent.Server.Hero.HeroSheets(h.Rules, h.Host, Clients, h.Log, Files);
            Ledger = new InMemoryItemLedger(h.Rules, new HeroRig.ListHooks<IItemLedgerHook>(_hooks), new StartingKit(h.Rules), Files);
            Saving = new UnhostedSaving(h.Host, Files, Sheets, Ledger, Clients, h.Engine, new NoBots(), new TF2.Descent.Server.ClientMessages(h.Engine), h.Log);
            _hooks.Add(Saving);
            Key = HeroKeys.Unhosted(Clients, HeroRig.Index)!;
        }

        /// <summary>The engine's clients for this process: <see cref="LeavingClients.Gone"/> lets them go, as a level's end and the shutdown do.</summary>
        public LeavingClients Clients { get; }

        public HeroSaveFiles Files { get; }
        public TF2.Descent.Server.Hero.HeroSheets Sheets { get; }
        public InMemoryItemLedger Ledger { get; }
        public UnhostedSaving Saving { get; }
        public string Key { get; }

        /// <summary>The player's client becomes active, as the game orders it: the saving notes him, the ledger loads him, his sheet is read.</summary>
        public async Task<LedgerHero> Join()
        {
            Saving.OnClientActive(HeroRig.Index);
            var load = await Ledger.Load(Key);
            _ = Sheets.Of(HeroRig.Index);
            return load.Hero!;
        }

        public LedgerHero Hero => Ledger.Find(Key)!;
    }
}
