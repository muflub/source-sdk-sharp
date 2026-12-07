namespace SourceSharp.Abi;

/// <summary>The connected clients, and what the server can do to one.</summary>
public interface IConnectedClients : IClientInfo
{
    /// <summary>The engine's userid for the client, or -1 for an empty slot.</summary>
    int UserId(int entIndex);

    /// <summary>Disconnects the client, showing <paramref name="reason"/>.</summary>
    void Kick(int entIndex, string reason);

    /// <summary>Runs <paramref name="command"/> on the client's console, as the engine's ClientCommand does.</summary>
    void ClientCommand(int entIndex, string command);

    /// <summary>
    /// Tells the client to reconnect (the core's SsReconnect message): its route
    /// now points at another server, and reconnecting lands it there.
    /// </summary>
    void Reconnect(int entIndex);
}

/// <summary>
/// A client's life on this server, as a hook: implement it on a registered
/// service and <c>ClientLifecycleDriver</c> calls it (plan_host_sdk §2.11).
/// </summary>
public interface IClientLifecycle
{
    /// <summary>Unique among implementations; <see cref="ModStages.First"/> + n for a mod.</summary>
    int ClientLifecycleOrder => 0;

    /// <summary>A client asks to connect. Return a reason to refuse it, or null to admit it.</summary>
    string? OnClientConnecting(string name, string address) => null;

    /// <summary>The client is fully in the game: the engine's "client active".</summary>
    void OnClientActive(int entIndex) { }

    /// <summary>
    /// A hot reload put this composition under a client already in the game:
    /// called once for each occupied slot, after every participant's
    /// <c>OnLevelCarried</c>. No <see cref="OnClientActive"/> comes for a
    /// carried client (the engine saw no join), so per-client state built
    /// there is built here from what the reload carried.
    /// </summary>
    void OnClientCarried(int entIndex) { }

    /// <summary>
    /// The client left, by any route the engine reports (its
    /// <c>player_disconnect</c>: a quit, a kick, a time-out, a leave while the
    /// next level loads), while its player still stands when it has one; the
    /// engine's same-address reconnect sends no event, and the client before is
    /// reported as the new connection is put in its slot. Not
    /// called for a level change, which keeps the client connected: the engine
    /// takes it out of the game and puts it back, and
    /// <see cref="OnClientActive"/> comes again on the new level. Not called for
    /// a bot the engine drops with the level either.
    /// </summary>
    void OnClientDisconnected(int entIndex) { }

    /// <summary>
    /// The client sent a SourceSharp net message under <paramref name="key"/>
    /// (its side's <c>IEngineNetworking.SendServerMessage</c>). Return true to
    /// claim it; the first participant to claim it wins. The bytes are the
    /// client's: parse them as untrusted input, and copy what outlives the call.
    /// </summary>
    bool OnClientMessage(int entIndex, string key, ReadOnlySpan<byte> payload) => false;

    /// <summary>
    /// The client's userinfo changed
    /// (<c>CTeamplayRules::ClientSettingsChanged</c>): read the convars whose
    /// values the game caches per player. The name is the core's
    /// <c>PlayerNames</c> half and is not a participant's to take.
    /// </summary>
    void OnClientSettingsChanged(int entIndex) { }
}

/// <summary>The UDP port the server's socket actually bound, read from the kernel.</summary>
public interface IBoundPort
{
    /// <summary>
    /// The port, or null when it cannot be told (no socket yet, or more than
    /// one candidate). Never the requested <c>-port</c>, which the engine walks
    /// past silently when it is taken.
    /// </summary>
    int? Read();
}

/// <summary>The server console, as a hosting service drives it.</summary>
public interface IServerConsole
{
    /// <summary>
    /// Runs <paramref name="command"/> now and returns the managed console
    /// output it produced. Native output is not captured (decision 6.2).
    /// </summary>
    string Execute(string command);

    /// <summary>Asks the engine to shut down cleanly and the process to exit with <paramref name="exitCode"/>.</summary>
    void Quit(int exitCode);
}

/// <summary>Text to players' chat.</summary>
public interface IChat
{
    void PrintAll(string text);

    void Print(int entIndex, string text);
}
