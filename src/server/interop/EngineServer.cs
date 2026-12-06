namespace SourceSharp.Abi;

//=============================================================================
// IVEngineServer's wrapper, the server's alone (plan_engine_forwarders.md, one
// library per side, ruled 2026-10-18). It holds the forwarder tables of
// IVEngineServer and of the INetChannelInfo objects GetPlayerNetInfo answers,
// which libss_fwd_server serves and the client's library does not, so it lives
// in Server.Interop beside them. The interface it implements, and what to
// know before adding a method to it, are Shared.Interop's
// (IFwdEngineServer.cs): the shared bindings ask the interface, through the
// side's bound slot, which EngineServerBinding fills on the server.
//=============================================================================

/// <summary>
/// <see cref="IFwdEngineServer"/> over the engine's own object, called
/// through its vtable.
/// </summary>
public sealed unsafe class EngineServer : IFwdEngineServer, ISaveMemory, SourceSharp.Server.Interop.IAreaPortalEngine,
                                          SourceSharp.Server.Interop.IEdictSlots, SourceSharp.Server.Interop.IFakeClients,
                                          SourceSharp.Server.Interop.IDedicatedBenchmark, SourceSharp.Server.Interop.IWallClock
{
    /// <summary><see cref="IFwdEngineServer.InterfaceVersion"/>.</summary>
    public const string InterfaceVersion = IFwdEngineServer.InterfaceVersion;

    private readonly void* _self;
    private readonly EngineServerFwd* _fwd;

    // The forwarders of the INetChannelInfo objects GetPlayerNetInfo answers.
    private readonly NetChannelInfoFwd* _netInfo;

    private EngineServer(void* self, EngineServerFwd* table, NetChannelInfoFwd* netInfo)
    {
        _self = self;
        _fwd = table;
        _netInfo = netInfo;
    }

    /// <summary>
    /// The engine server, or null with the reason. Null on the client, which is
    /// not an error: this interface exists only on the server.
    ///
    /// <para>
    /// Through the side's own interface factory
    /// (plan_abi_hotreload D8), never the process-wide one that followed the
    /// thread's active side.
    /// </para>
    /// </summary>
    internal static IFwdEngineServer? Acquire(NativeInterfaceFactory factory, out string why)
        => Forwarders.TryAcquire<EngineServerFwd>(
               factory, SourceSharpFactoryType.AppSystem,
               InterfaceVersion, out void* self, out EngineServerFwd* table, out why)
           && Forwarders.TryAcquire(factory, out NetChannelInfoFwd* netInfo, out why)
            ? new EngineServer(self, table, netInfo)
            : null;

    /// <inheritdoc/>
    public string? GameDir() => Fill(_fwd->GetGameDir, _self, Vtable.MaxPath);

    /// <inheritdoc/>
    public bool IsModelPrecached(string path) => Ask(_fwd->IsModelPrecached, _self, path);

    /// <inheritdoc/>
    public bool IsDedicatedServer() => _fwd->IsDedicatedServer(_self) != 0;

    /// <summary>IVEngineServer::SaveAllocMemory, for the managed SaveGameSession (T4c).</summary>
    void* ISaveMemory.SaveAlloc(nuint count, nuint size) => _fwd->SaveAllocMemory(_self, count, size);

    /// <summary>IVEngineServer::SaveFreeMemory.</summary>
    void ISaveMemory.SaveFree(void* block) => _fwd->SaveFreeMemory(_self, block);

    /// <inheritdoc/>
    public int EntityCount() => _fwd->GetEntityCount(_self);

    public float Time() => _fwd->Time(_self);

    /// <summary>IVEngineServer::PEntityOfEntIndex, as a yes or no (the round cleanup's slot check).</summary>
    bool SourceSharp.Server.Interop.IEdictSlots.InUse(int index)
        => index >= 0 && _fwd->PEntityOfEntIndex(_self, index) != null;

    /// <summary>IVEngineServer::AllowImmediateEdictReuse.</summary>
    void SourceSharp.Server.Interop.IEdictSlots.AllowImmediateReuse() => _fwd->AllowImmediateEdictReuse(_self);

    /// <summary>IVEngineServer::CreateFakeClientEx, then IndexOfEdict (plan_hl2mp_ai §3.1).</summary>
    int SourceSharp.Server.Interop.IFakeClients.CreateFakeClient(string name)
    {
        void* edict;
        fixed (byte* p = Vtable.Utf8(name))
            edict = _fwd->CreateFakeClientEx(_self, p, 1);
        return edict == null ? 0 : _fwd->IndexOfEdict(_self, edict);
    }

    /// <summary>IVEngineServer::SetFakeClientConVarValue on the client at an index.</summary>
    bool SourceSharp.Server.Interop.IFakeClients.SetFakeClientConVar(int entIndex, string name, string value)
    {
        void* edict = entIndex > 0 ? _fwd->PEntityOfEntIndex(_self, entIndex) : null;
        if (edict == null)
            return false;

        fixed (byte* n = Vtable.Utf8(name))
        fixed (byte* v = Vtable.Utf8(value))
            _fwd->SetFakeClientConVarValue(_self, edict, n, v);
        return true;
    }

    /// <summary>IVEngineServer::SetDedicatedServerBenchmarkMode (lane r5fast).</summary>
    void SourceSharp.Server.Interop.IDedicatedBenchmark.SetBenchmarkMode(bool on)
        => _fwd->SetDedicatedServerBenchmarkMode(_self, on ? (byte)1 : (byte)0);

    /// <summary>IVEngineServer::IsDedicatedServer, for the benchmark mode's refusal.</summary>
    bool SourceSharp.Server.Interop.IDedicatedBenchmark.IsDedicatedServer() => IsDedicatedServer();

    /// <summary>IVEngineServer::Time, the movement clock's wall half.</summary>
    float SourceSharp.Server.Interop.IWallClock.Time() => Time();

    /// <inheritdoc/>
    public int PlayerUserId(int entIndex)
    {
        void* edict = _fwd->PEntityOfEntIndex(_self, entIndex);
        if (edict == null)
            return 0;

        int userId = _fwd->GetPlayerUserId(_self, edict);
        return userId < 0 ? 0 : userId;
    }

    /// <inheritdoc/>
    public void ServerCommandNow(string command)
    {
        fixed (byte* p = Vtable.Utf8(command + "\n"))
            _fwd->ServerCommand(_self, p);
        _fwd->ServerExecute(_self);
    }

    /// <inheritdoc/>
    public void SetView(int playerIndex, int viewIndex)
    {
        void* player = _fwd->PEntityOfEntIndex(_self, playerIndex);
        if (player == null)
            return;

        void* view = viewIndex >= 0 ? _fwd->PEntityOfEntIndex(_self, viewIndex) : null;
        _fwd->SetView(_self, player, view != null ? view : player);
    }

    /// <inheritdoc/>
    public void LightStyle(int style, string pattern)
    {
        fixed (byte* p = Vtable.Utf8(pattern))
            _fwd->LightStyle(_self, style, p);
    }

    /// <inheritdoc/>
    public void EmitAmbientSound(int entIndex, Vector origin, string sample, float volume, int soundLevel,
                                 int flags, int pitch, float soundTime)
    {
        fixed (byte* p = Vtable.Utf8(sample))
            _fwd->EmitAmbientSound(_self, entIndex, &origin, p, volume, soundLevel, flags, pitch, soundTime);
    }

    /// <inheritdoc/>
    public int SentenceIndexFromName(string name)
    {
        fixed (byte* p = Vtable.Utf8(name))
            return _fwd->SentenceIndexFromName(_self, p);
    }

    /// <inheritdoc/>
    public int PrecacheDecal(string name, bool preload)
    {
        fixed (byte* p = Vtable.Utf8(name))
            return _fwd->PrecacheDecal(_self, p, preload ? (byte)1 : (byte)0);
    }

    /// <inheritdoc/>
    public bool IsDecalPrecached(string name) => Ask(_fwd->IsDecalPrecached, _self, name);

    /// <inheritdoc/>
    public void StaticDecal(Vector originInEntitySpace, int decalIndex, int entityIndex, int modelIndex, bool lowPriority)
        => _fwd->StaticDecal(_self, &originInEntitySpace, decalIndex, entityIndex, modelIndex, lowPriority ? (byte)1 : (byte)0);

    // IAreaPortalEngine, EXPLICITLY: the area portal records' three calls
    // (plan_server_native_v2 T4d) are offered to what holds that interface and
    // to nothing that holds IFwdEngineServer (VtableBindingTests).

    /// <inheritdoc/>
    void SourceSharp.Server.Interop.IAreaPortalEngine.SetAreaPortalState(int portalNumber, bool open)
        => _fwd->SetAreaPortalState(_self, portalNumber, open ? 1 : 0);

    /// <inheritdoc/>
    void SourceSharp.Server.Interop.IAreaPortalEngine.SetAreaPortalStates(ReadOnlySpan<int> portalNumbers, ReadOnlySpan<int> isOpen)
    {
        int count = Math.Min(portalNumbers.Length, isOpen.Length);

        fixed (int* numbers = portalNumbers)
        fixed (int* open = isOpen)
            _fwd->SetAreaPortalStates(_self, numbers, open, count);
    }

    /// <inheritdoc/>
    bool SourceSharp.Server.Interop.IAreaPortalEngine.GetAreaPortalPlane(Vector viewOrigin, int portalKey, out Vector normal, out float distance)
    {
        // A VPlane: m_Normal, then m_Dist.
        float* plane = stackalloc float[4];
        bool found = _fwd->GetAreaPortalPlane(_self, &viewOrigin, portalKey, plane) != 0;
        normal = new Vector(plane[0], plane[1], plane[2]);
        distance = plane[3];
        return found;
    }

    /// <inheritdoc/>
    public void MulticastRecipients(bool usePas, Vector origin, Span<uint> playerBits)
    {
        if (playerBits.Length < IFwdEngineServer.PlayerBitWords)
            throw new ArgumentException(
                $"the PAS is {IFwdEngineServer.PlayerBitWords} words (CBitVec<ABSOLUTE_PLAYER_LIMIT>); {playerBits.Length} were given",
                nameof(playerBits));

        playerBits[..IFwdEngineServer.PlayerBitWords].Clear();

        fixed (uint* bits = playerBits)
            _fwd->Message_DetermineMulticastRecipients(_self, usePas ? (byte)1 : (byte)0, &origin, bits);
    }

    /// <inheritdoc/>
    public void PlaybackTempEntity(nint filter, float delay, ReadOnlySpan<byte> sender, nint sendTable, int classId)
    {
        if (filter == 0 || sendTable == 0 || sender.IsEmpty)
            return;

        fixed (byte* p = sender)
            _fwd->PlaybackTempEntity(_self, (void*)filter, delay, p, (void*)sendTable, classId);
    }

    /// <summary>MAX_MAP_LEAFS / 8 (bspfile.h): the PVS buffer stock hands the engine.</summary>
    private const int PvsBytes = 65536 / 8;

    /// <inheritdoc/>
    public bool BoxInPvs(Vector eye, Vector mins, Vector maxs)
    {
        int cluster = _fwd->GetClusterForOrigin(_self, &eye);

        byte* pvs = stackalloc byte[PvsBytes];
        int bytes = _fwd->GetPVSForCluster(_self, cluster, PvsBytes, pvs);
        if (bytes <= 0)
            return false;

        return _fwd->CheckBoxInPVS(_self, &mins, &maxs, pvs, bytes) != 0;
    }

    /// <inheritdoc/>
    public ulong ClientSteamId(int entIndex)
    {
        // A CSteamID is one 64-bit word (its bitfields are a union with
        // m_unAll64Bits), so the pointer reads as the SteamID64 itself.
        void* steamId = _fwd->GetClientSteamIDByPlayerIndex(_self, entIndex);
        return steamId is null ? 0 : *(ulong*)steamId;
    }

    public string? ClientAddress(int entIndex)
    {
        void* channel = _fwd->GetPlayerNetInfo(_self, entIndex);
        if (channel is null)
            return null;

        return Vtable.TextOf(_netInfo->GetAddress(channel), MaxAddress);
    }

    public float? ClientAvgLatency(int entIndex)
    {
        void* channel = _fwd->GetPlayerNetInfo(_self, entIndex);
        if (channel is null)
            return null;

        return _netInfo->GetAvgLatency(channel, 0);   // FLOW_OUTGOING
    }

    public float? ClientLatency(int entIndex)
    {
        void* channel = _fwd->GetPlayerNetInfo(_self, entIndex);
        if (channel is null)
            return null;

        return _netInfo->GetLatency(channel, 0);   // FLOW_OUTGOING
    }

    public string? ClientConVarValue(int entIndex, string name)
    {
        ReadOnlySpan<byte> bytes = Vtable.Utf8(name, stackalloc byte[MaxConVarName]);
        fixed (byte* p = bytes)
            return Vtable.TextOf(_fwd->GetClientConVarValue(_self, entIndex, p), MaxConVarValue);
    }

    private const int MaxConVarValue = 256;
    private const int MaxConVarName = 256;

    // "[ipv6]:port" is 47 bytes; the engine's own netadr text is shorter.
    private const int MaxAddress = 64;

    public int GetArea(Vector origin)
    {
        // `const Vector &` IS A POINTER, which is the whole of what the ABI
        // says about a reference -- the generated field spells it void* for
        // that reason. Three floats on the stack, and the engine reads them
        // during the call and does not keep them.
        Vector local = origin;

        return _fwd->GetArea(_self, &local);
    }

    //-------------------------------------------------------------------------
    // TWO SHAPES THAT ARE NOT ONE-LINERS AND SO ARE HELPERS, not members with a
    // body. `GetGameDir` writes into a caller's buffer and `IsModelPrecached`
    // takes a string, and neither is expressible as a single expression -- so
    // the shape lives here once and the member above stays a delegation.
    //-------------------------------------------------------------------------

    /// <summary>
    /// A <c>void ( char *, int )</c> slot that fills a caller's buffer.
    ///
    /// <para>
    /// THE BUFFER IS ZEROED BY THE RUNTIME AND THAT IS LOAD-BEARING: a callee
    /// that writes nothing leaves an empty string rather than whatever was
    /// there. And it is scanned rather than read with
    /// <see cref="Vtable.TextOf"/>, which would answer null for a full buffer
    /// with no terminator where this answers its contents.
    /// </para>
    /// </summary>
    private static string Fill(
        delegate* unmanaged<void*, byte*, int, void> slot, void* self, int size)
    {
        var buffer = new byte[size];

        fixed (byte* p = buffer)
        {
            slot(self, p, size);

            int length = 0;

            while (length < size && p[length] != 0)
                length++;

            return System.Text.Encoding.UTF8.GetString(p, length);
        }
    }

    /// <summary>A <c>bool ( const char * )</c> slot.</summary>
    private static bool Ask(
        delegate* unmanaged<void*, byte*, byte> slot, void* self, string text)
    {
        byte[] bytes = Vtable.Utf8(text);

        fixed (byte* p = bytes)
            return slot(self, p) != 0;
    }
}
