// The world around an entity: what is there, what it sounds like, and what it
// looks like.

namespace SourceSharp.Abi;

/// <summary>
/// Asking the world what is there: traces, volumes and areas.
///
/// <para>
/// The only area with no SUBJECT. Everything else in the entity API is about a
/// particular entity; these ask about a place, and the answer is whatever happens
/// to be in it.
/// </para>
///
/// </summary>
public interface IEngineWorldQuery
{
    /// <inheritdoc cref="EngineSide.EntitiesInSphere"/>
    int EntitiesInSphere(Vector center, float radius, Span<EntityHandle> into);

    /// <summary>
    /// Which visleaf area a point is in.
    ///
    /// <para>
    /// 255 is the engine's own "nowhere", and it is passed straight through
    /// rather than softened: further down the pipe that exact number is what
    /// says a player has no 3D skybox at all.
    /// </para>
    /// </summary>
    int GetArea(Vector origin);

    /// <inheritdoc cref="EngineSide.TraceHull"/>
    HullResult TraceHull(Vector start, Vector end, Vector mins, Vector maxs, TraceMask mask, EntityHandle ignore = default);

    /// <summary>
    /// The same box swept from <paramref name="start"/> to <paramref name="end"/>,
    /// with the whole answer a surface line trace gives -- where it stopped,
    /// the face, what owns it and its surface: stock's UTIL_TraceEntity, which
    /// moves a flying entity as its box, not as a point, and whose trace is the
    /// touch trace a projectile's touch reads.
    /// </summary>
    SurfaceTraceResult TraceBox(Vector start, Vector end, Vector mins, Vector maxs, TraceMask mask, EntityHandle ignore = default);

    /// <summary>
    /// <see cref="TraceBox"/> with the engine's own contents mask and a collision group: stock's
    /// <c>UTIL_TraceHull( start, end, mins, maxs, mask, ignore, collisionGroup )</c>, whose
    /// <c>CTraceFilterSimple</c> passes what the group does not collide with (a player's
    /// movement, <c>COLLISION_GROUP_PLAYER_MOVEMENT</c>, passes debris: dropped ammo packs and
    /// weapons). <see cref="TraceBox"/> is this in <c>COLLISION_GROUP_NONE</c>.
    /// </summary>
    SurfaceTraceResult TraceBoxInGroup(Vector start, Vector end, Vector mins, Vector maxs, uint contentsMask, EntityHandle ignore, int collisionGroup);

    /// <summary>
    /// A flying entity's sweep in its own collision group: stock's <c>UTIL_TraceEntity</c>, whose
    /// <c>CTraceFilterEntity</c> takes the entity's <c>GetCollisionGroup()</c> (a TF rocket's flight passes
    /// grenades). A <paramref name="hull"/> of zero is a line, as <see cref="TraceLine"/> is (its hitboxes);
    /// any other the box <see cref="TraceBox"/> sweeps (±<paramref name="hull"/>). Group
    /// <c>COLLISION_GROUP_NONE</c> answers what those two do.
    /// </summary>
    TraceResult TraceEntityInGroup(Vector start, Vector end, Vector hull, TraceMask mask, EntityHandle ignore, int collisionGroup);

    /// <inheritdoc cref="EngineSide.EntityTraceHull"/>
    EntityHullTrace EntityTraceHull(EntityHandle entity, Vector start, Vector end, Vector mins, Vector maxs,
                                    uint mask, int collisionGroup);

    /// <inheritdoc cref="EngineSide.TraceLine"/>
    TraceResult TraceLine(Vector start, Vector end, TraceMask mask, EntityHandle ignore = default);

    /// <inheritdoc cref="EngineSide.TraceLineSurface"/>
    SurfaceTraceResult TraceLineSurface(Vector start, Vector end, TraceMask mask,
                                        EntityHandle ignore = default);

    /// <inheritdoc cref="EngineSide.ClientTraceLine"/>
    ClientTraceResult ClientTraceLine(Vector start, Vector end, TraceMask mask);

    /// <summary>
    /// The same trace, choosing which entities it may hit — and, for
    /// <see cref="TraceFilter.Simple"/>, one to pass through.
    ///
    /// <para>
    /// <paramref name="passEntityIndex"/> is an INDEX and never a handle, for
    /// the reason behaviour-ledger row C8 gives: a client handle read back
    /// through <c>CBaseHandle::Get()</c> is an unfiltered reinterpret of a
    /// handle table that holds managed entities. -1 passes nothing through,
    /// which is NOT the same as <see cref="TraceFilter.HitAll"/> — a simple
    /// filter with no pass entity still applies the collision group and the
    /// game rules.
    /// </para>
    /// </summary>
    ClientTraceResult ClientTraceLine(Vector start, Vector end, TraceMask mask,
                                      TraceFilter filter, int passEntityIndex = -1);

    /// <summary>
    /// The CLIENT's ray clipped against the entities named, by INDEX: the
    /// nearest solid one it hits, in <see cref="ClientTraceLine(Vector, Vector, TraceMask)"/>'s
    /// shape, or a miss, at any <see cref="TraceMask"/> the line takes.
    ///
    /// <para>
    /// The other half of a client trace that has to stop on entities: the
    /// standalone shells are in no spatial partition, so
    /// <see cref="ClientTraceLine(Vector, Vector, TraceMask)"/> sees the world
    /// and nothing else. Which entities may stop the ray is the caller's
    /// decision, from the directory; a non-solid one never does. The server
    /// answers a miss.
    /// </para>
    /// </summary>
    ClientTraceResult ClientClipRayToEntities(Vector start, Vector end, TraceMask mask,
                                              ReadOnlySpan<int> entityIndices);

    /// <summary>
    /// The CLIENT's box, <paramref name="mins"/> to <paramref name="maxs"/>,
    /// swept through the world (a simple filter passing
    /// <paramref name="passEntityIndex"/>) and clipped against the entities
    /// named, by INDEX, as <see cref="ClientClipRayToEntities"/> clips a ray:
    /// the nearest stop of them all. The server answers a miss.
    /// </summary>
    ClientBoxTrace ClientTraceHullEntities(Vector start, Vector end, Vector mins, Vector maxs,
                                            TraceMask mask, int passEntityIndex,
                                            ReadOnlySpan<int> entityIndices);

    /// <summary>
    /// The CLIENT's solid partition: every solid, non-dormant entity, written
    /// into <paramref name="into"/> as far as it holds. Answers how many there
    /// are, which may be more than it wrote. The shells are in no spatial
    /// partition, so this is the list a client trace that must stop on
    /// entities chooses from. The server answers none.
    /// </summary>
    int ClientSolidEntities(Span<ClientSolidEntity> into);

    /// <summary>
    /// A CLIENT movement hull, <paramref name="mins"/> to <paramref name="maxs"/>
    /// under the engine mask <paramref name="mask"/>, clipped against the
    /// entities named by INDEX and nothing else (no world): the nearest stop
    /// as a movement trace, merged as the engine merges entity clips. Answers
    /// the index stopped on, or -1 with a clear trace. The server answers -1.
    /// </summary>
    int ClientClipHullToEntities(Vector start, Vector end, Vector mins, Vector maxs, uint mask,
                                 ReadOnlySpan<int> entityIndices, out MoveTrace trace);

    /// <inheritdoc cref="EngineSide.ClientEntityModelType"/>
    ModelType? ClientEntityModelType(int entIndex);
    /// <summary>
    /// A CLIENT entity's MODEL bounds and its angles, BY INDEX. False when the
    /// index names no entity, or names one that has no model.
    ///
    /// <para>
    /// <b>THE MODEL'S BOUNDS, NOT THE COLLISION BOX</b> —
    /// <see cref="IEngineEntities.GetBounds"/> is the collideable's rectangle
    /// and a different one. See <see cref="EngineSide.ClientEntityModelBounds"/>;
    /// behaviour ledger row C6 is what the distinction cost.
    /// </para>
    ///
    /// <para>
    /// Here rather than on <c>IEngineEffects</c> beside
    /// <c>ClientEntityOrigin</c>, which is its nearest neighbour on the ABI: it
    /// ASKS rather than draws, and it asks about this side's copy of the world,
    /// which is what this area is. <see cref="ClientTraceLine"/> is here for
    /// the same reason.
    /// </para>
    /// </summary>
    bool ClientEntityModelBounds(int entityIndex, out Vector mins, out Vector maxs,
                                 out Vector angles);

    /// <summary>
    /// The CONTENTS_* mask at a point. See <see cref="Contents"/>.
    /// </summary>
    Contents PointContents(Vector origin);

    /// <inheritdoc cref="EngineSide.TracePlayerAim"/>
    EntityHandle TracePlayerAim(EntityHandle player, float range, out Vector hitPoint);

    /// <inheritdoc cref="EngineSide.WaterSurfaceBelow"/>
    WaterBelow WaterSurfaceBelow(Vector start);

    /// <inheritdoc cref="EngineSide.EntityModelSurfaceProp"/>
    int EntityModelSurfaceProp(EntityHandle entity);

    /// <summary>
    /// A surfaceprop by name — "glass", "tile", "metal" — or -1. What a map
    /// key that names a KIND of surface rather than a material resolves
    /// through.
    /// </summary>
    int SurfacePropIndex(string name);

    /// <summary>
    /// What a surfaceprop is made of, as a game material.
    ///
    /// <see cref="SurfaceMaterial.Unknown"/> for an index that names no
    /// surface, which is what a negative index and an empty surfaceprops table
    /// both give.
    /// </summary>
    SurfaceMaterial SurfacePropGameMaterial(int surfaceProp);
}

/// <summary>
/// Making sounds, and the two systems that decide what is heard: soundscapes, and
/// the sounds an AI can hear.
///
/// <para>
/// Which soundscape reaches a player is a decision and is managed —
/// <c>ISoundscapes</c> owns it. What is here is the engine's half: telling a
/// player what they are now hearing.
/// </para>
/// </summary>
public interface IEngineSound
{
    /// <inheritdoc cref="EngineSide.EmitAmbientSound"/>
    void EmitAmbientSound(int entIndex, Vector origin, string soundName, float volume, int soundLevel, int flags, int pitch);

    /// <inheritdoc cref="EngineSide.EmitWorldSoundScript"/>
    bool EmitWorldSoundScript(string soundName, Vector origin, int channel, float volume);

    /// <inheritdoc cref="EngineSide.EmitSoundAtPosition"/>
    void EmitSoundAtPosition(string soundName, Vector origin);

    /// <inheritdoc cref="EngineSide.EntityEmitSound"/>
    void EntityEmitSound(EntityHandle entity, string soundName);

    /// <summary>A script sound from an entity at a volume and pitch of the caller's. See IServerSoundRoute.EntityEmitSoundAs.</summary>
    void EntityEmitSoundAs(EntityHandle entity, string soundName, float volume, int pitch);

    /// <summary>
    /// A sound from an entity heard reliably by a whole team wherever its
    /// players stand — stock's <c>CTeamRecipientFilter( team, true )</c> arms
    /// around <c>CCaptureFlag::PlaySound</c> (entity_capture_flag.cpp), the
    /// flag's per-team announcer. Nothing when the team fields no connected
    /// player. Server side only.
    /// </summary>
    void EmitSoundToTeam(int team, EntityHandle entity, string soundName);

    /// <summary>
    /// A sound from an entity heard by one player alone wherever they stand —
    /// stock's <c>CSingleUserRecipientFilter</c> arms around
    /// <c>EmitSound( user, entindex(), pszSound )</c> (entity_healthkit.cpp:140-141,
    /// tf_player_shared.cpp:9078-9079): the kit's touch and the charge's on and
    /// off sounds play for that player alone. Reliable unless the caller's stock
    /// arm is the unreliable one. Nothing when the player's slot holds no player.
    /// Server side only.
    /// </summary>
    void EmitSoundToPlayer(EntityHandle player, EntityHandle entity, string soundName, bool reliable = true);

    /// <inheritdoc cref="EngineSide.EntityStopSound"/>
    void EntityStopSound(EntityHandle entity, string soundName);

    // plan_gamedll_after.md Phase A3, second pair -- the four things only the
    // shim can do to a sound patch. THESE belong on this area where the two
    // below did not: a recipient filter, an entity's network index and an
    // EmitSound_t are things only the engine can answer.

    /// <inheritdoc cref="EngineSide.SoundPatchEmit"/>
    void SoundPatchEmit(int patch, float volume01, float pitch, int flags, float startTime, bool emitCaption);

    /// <inheritdoc cref="EngineSide.SoundPatchStop"/>
    void SoundPatchStop(int patch);

    /// <inheritdoc cref="EngineSide.SoundPatchState"/>
    void SoundPatchState(int patch, out int entIndex, out bool filterActive);

    /// <inheritdoc cref="EngineSide.SoundPatchFree"/>
    void SoundPatchFree(int patch);

    // Physics stock parity D2: what a managed looping sound needs that only the
    // engine can answer.

    /// <summary>
    /// A sound script's parameters (GetParametersForSound): volume, pitch,
    /// pitch range and soundlevel. Null when the script has no such entry.
    /// </summary>
    SoundScriptParams? SoundScriptParameters(string soundName);

    /// <inheritdoc cref="EngineSide.SoundPatchCreate"/>
    int SoundPatchCreate(EntityHandle entity, int channel, string soundName, int soundLevel);

    /// <summary>
    /// The surface's scrape sound, rough or smooth (surfacedata_t::sounds),
    /// or null when it has none.
    /// </summary>
    string? SurfaceScrapeSound(int surfaceProps, bool smooth);

    // SoundEntInsert AND SoundEntQuery WERE HERE, and this area's own test is
    // why they are not: "native is what the ENGINE owns -- an interface it
    // exposes, or a callback it calls into". CSoundEnt was a fixed array of 128
    // records in a game-DLL file, swept by a game-DLL think. It is
    // IServerSoundEnt in SourceSharp.Server now (plan_gamedll_after.md Phase A3,
    // second pair) and its two callers resolve that instead.
}

/// <summary>
/// The small effects: sparks, splashes, blood, beams, smoke and the rest.
///
/// <para>
/// Every one is a temp entity written straight to the wire with no server-side
/// entity behind it. That is what makes them one area despite looking like a list
/// of unrelated things — they share a lifetime, which is none.
/// </para>
/// </summary>
public interface IEngineEffects
{

    /// <inheritdoc cref="EngineSide.BloodEffect"/>
    void BloodEffect(Vector origin, Vector direction, BloodColor color, float amount, bool stream = false, BloodSpray sprayFlags = BloodSpray.None);

    /// <summary>
    /// Bubbles rising out of an entity's volume. Takes the entity rather than a
    /// pair of corners, because the volume is the brush the mapper drew and its
    /// world-space bounds are the engine block's (the server's answer is
    /// SourceSharp.Server's EffectsOverTempEnts since plan_server_native_v2 T4f).
    /// </summary>
    void BubbleEffect(EntityHandle entity, int count, float speed);

    /// <summary>
    /// UTIL_BubbleTrail: <paramref name="count"/> bubbles along the line from
    /// <paramref name="from"/> to <paramref name="to"/>, the part of it that is
    /// under water, rising to the surface (the server's answer is
    /// SourceSharp.Server's EffectsOverTempEnts).
    /// </summary>
    void BubbleTrailEffect(Vector from, Vector to, int count);

    /// <inheritdoc cref="EngineSide.TempEntRegister"/>
    int TempEntRegister(TeClass description);

    /// <inheritdoc cref="EngineSide.TempEntPlayback"/>
    void TempEntPlayback(int handle, ReadOnlySpan<byte> blob, TeFilter filter, float delay);

    /// <inheritdoc cref="EngineSide.EffectDispatchIndex"/>
    int EffectDispatchIndex(string name);

    /// <inheritdoc cref="EngineSide.ClientEnergySplash"/>
    void ClientEnergySplash(Vector position, Vector direction, bool explosive);

    // C-Phase 2's fifteen backends (plan_tmp.md Part 4). Client-only, like
    // ClientEnergySplash above and for the same reason: they are DRAWING.

    /// <inheritdoc cref="EngineSide.ClientSparks"/>
    void ClientSparks(Vector position, int magnitude, int trailLength, Vector? direction = null);

    /// <inheritdoc cref="EngineSide.ClientRicochet"/>
    void ClientRicochet(Vector position, Vector direction);

    /// <inheritdoc cref="EngineSide.ClientMetalSparks"/>
    void ClientMetalSparks(Vector position, Vector direction);

    /// <inheritdoc cref="EngineSide.ClientSmoke"/>
    void ClientSmoke(Vector origin, int modelIndex, float scale, float frameRate);

    /// <inheritdoc cref="EngineSide.ClientMuzzleFlash"/>
    void ClientMuzzleFlash(Vector origin, Vector angles, float scale, int type);

    /// <inheritdoc cref="EngineSide.ClientDecalShoot"/>
    void ClientDecalShoot(int decalIndex, int entIndex, Vector position, Vector? sAxis = null, int flags = 0);

    /// <inheritdoc cref="EngineSide.ClientPlayerDecalShoot"/>
    void ClientPlayerDecalShoot(Vector position, int player, int entIndex);

    /// <inheritdoc cref="EngineSide.ClientDecalIndexFromName"/>
    int ClientDecalIndexFromName(string name);

    // C-Phase 3 lane CX's three effect-side capabilities, for the last three
    // client decal halves. The fourth, ClientTraceLine, is on
    // IEngineWorldQuery: a trace is a question about the world, not an effect.

    /// <inheritdoc cref="EngineSide.ClientDecalStaticProp"/>
    void ClientDecalStaticProp(Vector start, Vector end, int staticPropIndex, int decalIndex);

    /// <inheritdoc cref="EngineSide.ClientDecalNameFromIndex"/>
    string ClientDecalNameFromIndex(int decalIndex);

    // C-Phase 3 lane DECALS's two drawing arms, closing behaviour ledger rows
    // C2 and C3. The third slot of that lane, ClientEntityModelType, is on
    // IEngineWorldQuery: what an entity's model IS is a question, and the
    // switch it feeds is C#'s.

    /// <summary>
    /// A decal on a studio model, along the ray from <paramref name="rayStart"/>
    /// by <paramref name="rayDelta"/>: the RAY as stock aims it (its delta
    /// already lengthened, <c>ray.m_Delta *= 1.1f</c>), so that the engine is
    /// handed the delta itself and not <c>( start + delta ) - start</c>.
    /// </summary>
    void ClientDecalStudioModel(int entIndex, Vector rayStart, Vector rayDelta, int decalIndex);

    /// <inheritdoc cref="EngineSide.ClientDecalBrushModel"/>
    void ClientDecalBrushModel(int entIndex, Vector decalCenter, int decalIndex);


    // THE PARTICLE-SYSTEM TEMP ENTITIES (C-Phase 3, lane CP). Eight named
    // primitives, not one kind+params slot; Sparks reuses ClientSparks above.
    // (ClientExplosionFireball, the last of them, left with the glow overlays'
    // port, C7: the flash is the managed GlowOverlaySystem's.)




    // THE LEGACY TEMP ENTITY POOL (plan_tmp.md Part 5, C-Phase 4). Six slots,
    // client-only for the reason the twenty-four above them are: they reach
    // c_te_legacytempents.cpp's pool of C_LocalTempEntity, which is a CLIENT
    // pool of drawables. The server has no such thing -- it sends a table and
    // stops.

    /// <inheritdoc cref="EngineSide.TempEntPoolCapacity"/>
    int TempEntPoolCapacity();

    /// <inheritdoc cref="EngineSide.TempEntPoolDestroy"/>
    void TempEntPoolDestroy(int slot);

    /// <inheritdoc cref="EngineSide.TempEntPoolReadLife"/>
    bool TempEntPoolReadLife(int slot, out TempEntLife life);

    /// <inheritdoc cref="EngineSide.TempEntPoolWriteLife"/>

    /// <summary>
    /// The transform C# OWNS while it simulates this tempent — read once on
    /// takeover. See <see cref="TempEntTransform"/> for why the whole thing
    /// crosses as one struct rather than as per-field accessors.
    /// </summary>
    bool TempEntPoolReadTransform(int slot, out TempEntTransform transform);

    /// <summary>Written back once per tempent per frame, which is how it is drawn.</summary>
    bool TempEntPoolWriteTransform(int slot, in TempEntTransform transform);

    /// <inheritdoc cref="EngineSide.TempEntPoolReadStatics"/>
    bool TempEntPoolReadStatics(int slot, out TempEntStatics statics);

    /// <inheritdoc cref="EngineSide.ClientWindSpeed"/>
    Vector ClientWindSpeed(float time);

    /// <summary>
    /// A CLIENT entity's origin by INDEX, which is what
    /// <c>FTENT_PLYRATTACHMENT</c> stores. False when the index names no
    /// entity.
    /// </summary>
    bool ClientEntityOrigin(int entityIndex, out Vector origin);
    bool TempEntPoolWriteLife(int slot, in TempEntLife life);

    /// <inheritdoc cref="EngineSide.TempEntPoolAddVisible"/>
    bool TempEntPoolAddVisible(int slot);


    // C-PHASE 5. Four more of the same pool, and the other direction of it: the
    // six above are the managed pool's hands on a tempent NATIVE made, and
    // these are what a MANAGED spawn helper needs. Client-only for the same
    // reason -- a pool of drawables exists on one side.

    /// <inheritdoc cref="EngineSide.TempEntPoolCreate"/>
    bool TempEntPoolCreate(int slot, Vector origin, int modelIndex, int priority);

    /// <inheritdoc cref="EngineSide.TempEntPoolWriteSpawn"/>
    bool TempEntPoolWriteSpawn(int slot, in TempEntSpawn spawn);

    // C-PHASE 3, LANE CE. One string-table read (its drawing primitive, the
    // shattered pane, is C# since lane c5-particles: ShardEffects); Smoke,
    // MuzzleFlash and EffectDispatch reuse the three slots above.

    /// <inheritdoc cref="EngineSide.EffectDispatchName"/>
    string EffectDispatchName(int index);

    /// <inheritdoc cref="EngineSide.DrawSprite"/>
    int DrawSprite(EntityHandle owner, int modelIndex, float frame, int renderMode, int renderFx, int r, int g, int b, int a, float scale, bool worldSpaceScale, float hdrColorScale, float glowProxySize);

    /// <inheritdoc cref="EngineSide.DrawSpriteOffset"/>
    int DrawSpriteOffset(EntityHandle owner, Vector offset, int modelIndex, float frame, int renderMode, int renderFx, int r, int g, int b, int a, float scale, bool worldSpaceScale, float hdrColorScale, float glowProxySize);

    /// <inheritdoc cref="EngineSide.ParticleSystemStart"/>
    bool ParticleSystemStart(EntityHandle owner, string name);

    /// <inheritdoc cref="EngineSide.ParticleSystemStop"/>
    void ParticleSystemStop(EntityHandle owner);

    /// <summary>A second system beside the owner's first: stock's crit glow runs there.</summary>
    bool ParticleSystemStartExtra(EntityHandle owner, string name);

    /// <inheritdoc cref="ParticleSystemStartExtra"/>
    void ParticleSystemStopExtra(EntityHandle owner);

    /// <inheritdoc cref="EngineSide.ParticleSystemFollowPoints"/>
    bool ParticleSystemFollowPoints(EntityHandle owner, int pointMask);

    /// <summary>
    /// Points one of a running system's control points at an entity's attachment
    /// instead of its owner: the medigun beam's muzzle end rides its weapon, its
    /// far end the patient. Point 0 may follow too. When the entity has no such
    /// attachment the point falls back to the entity's origin. A zero
    /// <paramref name="entity"/> hands the point back to the owner feed. A
    /// negative <paramref name="attachment"/> names a bone instead (-1 is bone
    /// 0): the point takes the bone's position and orientation, as stock's
    /// <c>PATTACH_ROOTBONE_FOLLOW</c> takes the root bone's.
    /// </summary>
    /// <param name="offset">Added to the attachment's origin.</param>
    /// <returns>true if the entity had a running system to configure.</returns>
    bool ParticleSystemFollowEntity(EntityHandle owner, int point, EntityHandle entity, int attachment, Vector? offset = null);

    /// <summary>
    /// Starts the owner's system in a numbered slot, for a caller that counts
    /// its own effects: the condition drips wear slots beside the burn's and
    /// the glow's, as stock hangs one member per effect on the player. Starting
    /// again in a slot replaces that slot's system; the other slots are
    /// untouched. An unknown slot refuses.
    /// </summary>
    /// <returns>true if a particle system by that name was found and started.</returns>
    bool ParticleSystemStartSlot(EntityHandle owner, string name, int slot);

    /// <inheritdoc cref="ParticleSystemStartSlot"/>
    void ParticleSystemStopSlot(EntityHandle owner, int slot);

    /// <summary>
    /// Which list the owner's slot system draws in: the viewmodel's translucent
    /// pass when <paramref name="viewmodel"/>, else the entity translucent one it
    /// was inserted in. Stock pins the local player's crit glow to the viewmodel
    /// pass in code, whatever the particle's definition says
    /// (<c>tf_player_shared.cpp:7587-7593</c>). Nothing happens when the slot
    /// holds no system of that owner's.
    /// </summary>
    void ParticleSystemViewModelSlot(EntityHandle owner, int slot, bool viewmodel);

    /// <inheritdoc cref="ParticleSystemFollowEntity"/>
    bool ParticleSystemFollowEntitySlot(EntityHandle owner, int point, EntityHandle entity, int attachment, int slot, Vector? offset = null);

    /// <summary>
    /// The flame's control points for one burning frame, in a single crossing:
    /// <paramref name="values"/> is records of ten floats each — the control
    /// point index, the position, the velocity, the density, the radius and the
    /// duration — and <paramref name="activeIndex"/> names the newest point's
    /// index, the point the system reads next. Stock's
    /// <c>CTFFlameManager::OnClientPointAdded</c> feeds the muzzle as point 0 and
    /// every live flame point after it on each update; a caller with one system
    /// passes this once per burning frame.
    /// </summary>
    /// <returns>true if the owner's slot held a system to feed.</returns>
    bool ParticleSystemSetPoints(EntityHandle owner, int slot, int activeIndex, ReadOnlySpan<float> values);

    /// <inheritdoc cref="EngineSide.SpriteTrailUpdate"/>
    void SpriteTrailUpdate(EntityHandle owner, int renderMode, bool visible);

    /// <inheritdoc cref="EngineSide.SpriteTrailDestroy"/>
    void SpriteTrailDestroy(EntityHandle owner);



    /// <summary>
    /// A puff of dust, thrown along a direction.
    ///
    /// <para>
    /// The direction is normalised on the far side, because the engine asserts
    /// on one that is not a unit vector — a debug build stops on it rather than
    /// drawing something odd.
    /// </para>
    /// </summary>
    void DustEffect(Vector origin, Vector direction, float size, float speed);




    /// <summary>
    /// The engine's own bullet impact at a point: the decal, the particles and
    /// the sound, all of which it picks from the surfaceprop it is handed.
    ///
    /// <para>
    /// <paramref name="surfaceProp"/> is passed in rather than traced for,
    /// which is the whole point of the call: a caller that knows what the
    /// thing it hit is really made of can say so. Negative means "whatever the
    /// struck face says", which is what every caller with nothing better to
    /// offer passes — see <see cref="EntityModelSurfaceProp"/>.
    /// </para>
    /// </summary>
    void ImpactEffect(Vector start, Vector end, int surfaceProp, DamageType damageType, EntityHandle entity);

    /// <summary>
    /// The funnel of sprites that converges on a point, or flies out of one.
    /// </summary>
    /// <param name="spriteIndex">A precached sprite, as its model index.</param>
    /// <param name="reversed">Outward rather than inward.</param>
    void FunnelEffect(Vector origin, int spriteIndex, bool reversed);

    /// <summary>
    /// A muzzle flash at a point, pointed somewhere.
    ///
    /// <para>
    /// A temp entity carrying a position, a set of angles and a size — and no
    /// entity index. That is the whole of why this one crosses: the rest of the
    /// particle and trail family delivers its effect by being a networked entity
    /// whose stock client class runs the emitter, and a managed entity never
    /// appears on the wire as that class.
    /// </para>
    /// </summary>
    /// <param name="angles">Pitch, yaw and roll, in the order an entity's angles are already held.</param>
    /// <param name="type">Stock's MUZZLEFLASH_TYPE_DEFAULT is 1, which is the only value stock's env_muzzleflash ever passes.</param>
    void MuzzleFlashEffect(Vector origin, Vector angles, float scale, int type = 1);

    /// <summary>
    /// Paints one map decal. <paramref name="angles"/> picks the FORM: null
    /// traces a short line through <paramref name="origin"/> and stamps whatever
    /// it found (<c>infodecal</c>); a value throws the mark along that facing for
    /// <paramref name="projectDistance"/> units (<c>info_projecteddecal</c>).
    /// <paramref name="permanent"/> picks the DELIVERY: a traced permanent decal
    /// is stored against what it hit (<c>IVEngineServer::StaticDecal</c>, the
    /// signon data a late joiner reads); everything else goes to whoever is
    /// connected now. True when something was painted. The server's answer is
    /// SourceSharp.Server's EffectsOverTempEnts since plan_server_native_v2 T4f.
    /// </summary>
    bool PaintDecal(int texture, Vector origin, Vector? angles, float projectDistance, bool permanent, bool lowPriority);









    /// <summary>
    /// A shower of sparks at a point.
    /// </summary>
    /// <param name="direction">
    /// Null throws them in every direction, which is what a spark with no
    /// facing means — not a direction of zero length.
    /// </param>
    void SparkEffect(Vector origin, int magnitude, int trailLength, bool makeSound = true, Vector? direction = null);

    /// <summary>
    /// The explosion temp entity: fireball, sound, particles, dynamic lights.
    ///
    /// <para>
    /// Presentation ONLY — this hurts nobody. <see cref="ExplosionDamage"/> is
    /// the other half, and env_explosion fires both because its spawnflags can
    /// suppress either one independently.
    /// </para>
    ///
    /// <para>
    /// <paramref name="flags"/> is the TE_EXPLFLAG_* set, NOT the entity's
    /// spawnflags. The recipient set is a PVS query made native-side from the
    /// origin: an explosion written to an empty filter is silently invisible.
    /// </para>
    /// </summary>
    void ExplosionEffect(Vector origin, int modelIndex, float scale, int frameRate,
                         int flags, int radius, int magnitude);

    /// <summary>A splash of water at a point. Slime is the green one.</summary>
    void SplashEffect(Vector origin, float scale, bool inSlime = false);




    /// <summary>One bullet streak, drawn between two points.</summary>
    void TracerEffect(Vector start, Vector end);



}

/// <summary>
/// What can be seen, and how the world is lit and coloured: area portals,
/// occluders, dynamic lights, colour correction and the sky.
///
/// <para>
/// One area because they are one question asked at different scales — a portal
/// decides whether a room is drawn, a correction decides what it looks like when
/// it is.
/// </para>
/// </summary>
public interface IEngineVisibility
{
    /// <inheritdoc cref="EngineSide.ActivateOccluder"/>
    void ActivateOccluder(int occluderIndex, bool active);

    /// <inheritdoc cref="EngineSide.ClearSkyboxParams"/>
    void ClearSkyboxParams();

    /// <inheritdoc cref="EngineSide.ClientSetWorldRenderState"/>
    void ClientSetWorldRenderState(WorldRenderState which, ReadOnlySpan<float> values);

    /// <inheritdoc cref="EngineSide.ColorCorrectionAdd"/>
    int ColorCorrectionAdd(string lookupFile);

    /// <inheritdoc cref="EngineSide.ColorCorrectionRemove"/>
    void ColorCorrectionRemove(int handle);

    /// <inheritdoc cref="EngineSide.ColorCorrectionSetWeight"/>
    void ColorCorrectionSetWeight(int handle, float weight);

    /// <summary>
    /// Every lookup's weight back to zero, before the frame's corrections
    /// weigh them again (stock's <c>ResetColorCorrectionWeights</c> ahead of
    /// <c>SimulateEntities</c>). Client only; nothing on the server.
    /// </summary>
    void ColorCorrectionResetWeights();

    /// <inheritdoc cref="EngineSide.DynamicLightRelease"/>
    void DynamicLightRelease(int key);

    /// <inheritdoc cref="EngineSide.DynamicLightUpdate"/>
    void DynamicLightUpdate(in DynamicLight light);

    /// <summary>
    /// Sets how a numbered lightstyle animates. The pattern is one letter per
    /// tenth of a second: 'a' is black, 'm' is normal brightness, 'z' is about
    /// double. It repeats forever.
    ///
    /// <para>
    /// A style number rather than an entity, because that is what the engine
    /// keeps — 64 slots shared by everything in the map. vbsp reserves 32..62
    /// for switchable lights and assigns one per NAMED light entity, so two
    /// lights the mapper named the same thing share a style and go out
    /// together. That is the reason this is not an entity property.
    /// </para>
    /// </summary>
    void SetLightStyle(int style, string pattern);

    /// <inheritdoc cref="EngineSide.SetSkyboxParams"/>
    void SetSkyboxParams(in SkyboxParams parameters);

    /// <inheritdoc cref="EngineSide.SetViewerFogParams"/>
    void SetViewerFogParams(in FogParams parameters);

    /// <inheritdoc cref="EngineSide.ClearViewerFogParams"/>
    void ClearViewerFogParams();

    /// <inheritdoc cref="EngineSide.SetViewerSkyboxParams"/>
    void SetViewerSkyboxParams(in SkyboxParams parameters);

    /// <inheritdoc cref="EngineSide.ClearViewerSkyboxParams"/>
    void ClearViewerSkyboxParams();

    // ---- plan_server.md Phase 8b / plan-audit C4 ---------------------------
    //
    // The 3D-skybox area of one client, asked of ONE HIERARCHY EACH. The pair
    // is here rather than on IEngineEntities because what CheckTransmit wants
    // is a VISIBILITY fact — which visleaf area this client's skybox camera
    // sits in — and the identity of the entity is only how it is looked up.
    //
    // TWO METHODS AND NOT ONE, and that is the point of C4 rather than an
    // accident of the ABI: the choice between the two hierarchies used to be an
    // `#ifdef SOURCESHARP` block inside CheckTransmit, and moving it means
    // giving C# both reads separately so the ORDER is C#'s.

    /// <summary>
    /// The 3D-skybox area of one client, read off the SDK hierarchy ONLY.
    ///
    /// <para>
    /// plan_server.md Phase 8b, plan-audit C4. Half of a pair;
    /// <see cref="EntitiesStandalonePlayerSkyboxArea"/> is the other half, and
    /// the ORDER they are asked in is <c>ServerEntities.SkyboxAreaForClient</c>'s
    /// — which is the whole content of the crossing, because that order used to
    /// be an <c>#ifdef SOURCESHARP</c> block inside
    /// <c>CServerGameEnts::CheckTransmit</c>.
    /// </para>
    ///
    /// <para>
    /// <b><c>area</c> is untouched on a miss, not zeroed.</b> Area 0 is a real
    /// visleaf area, so "the world's first area" and "no such recipient" cannot
    /// share a value — CheckTransmit returns early for one and walks every
    /// edict for the other.
    /// </para>
    /// </summary>
    bool TrySdkPlayerSkyboxArea(int edictIndex, out int area);

    /// <inheritdoc cref="EngineSide.EntitiesStandalonePlayerSkyboxArea"/>
    bool TryStandalonePlayerSkyboxArea(int edictIndex, out int area);
}

/// <summary>A sound script's CSoundParameters: volume, pitch and its range, and soundlevel.</summary>
public readonly record struct SoundScriptParams(float Volume, int Pitch, int PitchLow, int PitchHigh, int SoundLevel);

/// <summary>
/// UTIL_TraceEntity's answer: where the hull stopped, whether it started or
/// stayed in solid, what stopped it (None for nothing) and how far it got
/// (1 for the whole way).
/// </summary>
public readonly record struct EntityHullTrace(Vector EndPos, bool StartSolid, bool AllSolid,
                                              EntityHandle Entity = default, float Fraction = 0f);

/// <summary>
/// One entity of the CLIENT's solid partition, as
/// <see cref="IEngineWorldQuery.ClientSolidEntities"/> lists it: solid and not
/// dormant, which is every shell the client's engine trace would have clipped
/// had the shells been in its spatial partition. Which of them a trace may stop
/// on is the caller's decision.
/// </summary>
/// <param name="Index">The entity index.</param>
/// <param name="Handle">Its handle.</param>
/// <param name="SolidType">What its collideable answers.</param>
/// <param name="SolidFlags">The FSOLID_* bits.</param>
/// <param name="CollisionGroup">Its <c>Collision_Group_t</c>, from the wire.</param>
/// <param name="ModelType">Its model's <see cref="Abi.ModelType"/> numbering, or -1 for no model.</param>
/// <param name="Mins">Its world-space surrounding box, low corner.</param>
/// <param name="Maxs">And high corner.</param>
public readonly record struct ClientSolidEntity(
    int Index,
    EntityHandle Handle,
    SolidType SolidType,
    SolidFlags SolidFlags,
    int CollisionGroup,
    int ModelType,
    Vector Mins,
    Vector Maxs);
