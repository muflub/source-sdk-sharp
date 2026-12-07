//========= Copyright Valve Corporation, All rights reserved. ============//
//
// Inspired by and based on the Half-Life 2 Source SDK 2013 by Valve:
// https://github.com/ValveSoftware/source-sdk-2013
//
//=============================================================================//

using SourceSharp.Abi;
using SourceSharp.Server;
using SourceSharp.Shared;

using TF2.Server.Player;
using TF2.Shared;

namespace TF2.Server.Entities.Items;

/// <summary><c>AmmoPackType_t</c> (<c>tf_ammo_pack.h:15-21</c>): the three looks a pack can wear.</summary>
public enum AmmoPackType
{
    Normal = 0,
    Halloween,
    Christmas,
}

/// <summary>
/// <c>tf_ammo_pack</c> — the pack a TF2 death leaves behind, stock's
/// <c>CTFAmmoPack</c> (tf_ammo_pack.cpp). A throwaway physics prop that
/// throws itself where they fell, flies for three quarters of a second,
/// then lets players walk into it: the normal pack restocks the picker's
/// primary and secondary to half their own maximum plus the dead player's
/// snapshot of metal and grenades; the lunchbox pack heals instead of
/// giving, and an empty pack empties itself for nothing.
///
/// <para>
/// This is what TF2 dying drops — where HL2MP drops the weapon itself,
/// TF2's <c>CTFPlayer::Event_Killed</c> drops this (tf_player.cpp:13103)
/// and never touches a weapon pickup; <see cref="TF2.Server.Player.TFDeathDrops"/>
/// makes one over the core's death hook and switches the core's drop off.
/// </para>
/// </summary>
[ScriptedEntity(Class, ScriptedEntityKind.Prop)]
public sealed class TFAmmoPack(ITFMapPlayers players, ITFPickupNotices notices,
                               TFWeaponRagdollVelocityMinConVar velocityMin, TFWeaponRagdollVelocityMaxConVar velocityMax,
                               TFWeaponRagdollMaxSpeedConVar ragdollMaxSpeed,
                               TFObjGibVelocityMinConVar gibVelocityMin, TFObjGibVelocityMaxConVar gibVelocityMax,
                               TFObjGibMaxSpeedConVar gibMaxSpeed,
                               IUniformRandom random,
                               ITFPlayerStats stats, ServerBodygroups bodygroups,
                               IServerSkins skins) : ScriptedEntity
{
    public const string Class = "tf_ammo_pack";

    /// <summary><c>CGameStats::Event_PlayerAmmokitPickup</c> (:434).</summary>
    private readonly ITFPlayerStats _stats = stats;

    /// <summary>
    /// The model <c>DropAmmoPack</c> names at the call (<c>CTFAmmoPack::Create</c>,
    /// tf_player.cpp:13103) — the same one every normal pack wears. It is also
    /// the fallback <see cref="OnSpawn"/> falls to when its maker named no
    /// model: the first of stock's three <c>Precache</c> looks (:79-98).
    /// </summary>
    public const string Model = "models/items/ammopack_medium.mdl";

    /// <summary>The halloween look (<c>HALLOWEEN_MODEL</c>, tf_ammo_pack.cpp:40, precached :87).</summary>
    public const string HalloweenModel = "models/props_halloween/pumpkin_loot.mdl";

    /// <summary>The christmas look (<c>CHRISTMAS_MODEL</c>, tf_ammo_pack.cpp:41, precached :93).</summary>
    public const string ChristmasModel = "models/items/tf_gift.mdl";

    /// <summary>The <c>FlyThink</c> delay (:50): the flight every pickup waits out.</summary>
    public const float FlyTime = 0.75f;

    /// <summary>The <c>DieContext</c> schedule (:71): thirty seconds is enough for anyone.</summary>
    public const float Lifetime = 30f;

    /// <summary><c>ITEM_PICKUP_BOX_BLOAT</c> (item_world.cpp): how far past its box a player takes it.</summary>
    public const float PickupBoxBloat = 24f;

    // The flag board of Spawn (:54-68): m_flCreationTime, m_flAmmoRatio, the
    // four pickup flags (m_bAllowOwnerPickup, m_bNoPickup, m_bHealthInstead,
    // m_bEmptyPack) and m_iAmmo — the last split into the four entries a pack
    // is ever asked to hold (the loop at :355-363 also walks the three
    // grenade slots no pack here fills; they are the zeros this class starts
    // with). Plus what InitAmmoPack stored for the skin and the lunchbox
    // decision, and the stock GetCreationTime/GetOwnerEntity reads.
    [SaveField] private uint _owner = EntityHandle.None.Value;
    [SaveField] private float _creationTime;
    [SaveField] private float _ammoRatio = 0.5f;
    [SaveField] private bool _allowOwnerPickup;
    [SaveField] private bool _noPickup;
    [SaveField] private bool _healthInstead;
    [SaveField] private bool _emptyPack;
    [SaveField] private int _ammoPrimary;
    [SaveField] private int _ammoSecondary;
    [SaveField] private int _ammoMetal;
    [SaveField] private int _ammoGrenades1;
    [SaveField] private int _weaponId;
    [SaveField] private int _skin;

    // m_bObjGib (tf_obj.cpp:2315): the destroyed building's pack, not a
    // death drop's. The engineer achievement's read of it (:358-361) is
    // deferred (docs/plans/tf2/deferred.tsv); the flag is kept as stock's
    // member is kept, for the achievement row to pick up.
    [SaveField] private bool _objGib;
    [SaveField] private int _body;

    // m_PackType (tf_ammo_pack.h:31): the ctor's AP_NORMAL is the field's own
    // default; the holiday draw (:123-134) that would raise it is deferred.
    [SaveField] private AmmoPackType _packType = AmmoPackType.Normal;

    // Stock's m_szModelName ride: the maker names the model at Create, before
    // DispatchSpawn (tf_ammo_pack.cpp:100-110), so it is held here already when
    // OnSpawn runs and the solver's object is built from it.
    private string? _chosenModel;

    /// <summary><c>GetOwnerEntity()</c>: whose death this pack is.</summary>
    public EntityHandle PackOwner => new(_owner);

    /// <summary><c>GetCreationTime()</c>: what <c>AmmoPackCleanUp</c> oldest-sorts on.</summary>
    public float CreationTime => _creationTime;

    /// <summary><c>m_flAmmoRatio</c>: the fraction of the PICKER's maximum the pack restocks.</summary>
    public float AmmoRatio => _ammoRatio;

    /// <summary><c>m_bAllowOwnerPickup</c>: false until <c>FlyThink</c>.</summary>
    public bool AllowOwnerPickup => _allowOwnerPickup;

    /// <summary><c>m_bNoPickup</c>.</summary>
    public bool NoPickup => _noPickup;

    /// <summary><c>m_bHealthInstead</c>: the lunchbox's heal pack (<c>SetHealthInstead</c>).</summary>
    public bool HealthInstead => _healthInstead;

    /// <summary><c>m_bEmptyPack</c> (<c>MakeEmptyPack</c>, tf_ammo_pack.h:47).</summary>
    public bool EmptyPack => _emptyPack;

    // The pack's own m_iAmmo, as its GiveAmmo member (:240-251) stores it —
    // read by the give loop and by these getters (the facts' snapshot check).
    /// <summary><c>m_iAmmo[TF_AMMO_PRIMARY]</c> — stored, then recomputed at touch.</summary>
    public int AmmoPrimary => _ammoPrimary;

    /// <summary><c>m_iAmmo[TF_AMMO_SECONDARY]</c>.</summary>
    public int AmmoSecondary => _ammoSecondary;

    /// <summary><c>m_iAmmo[TF_AMMO_METAL]</c>: the dead player's snapshot, clamped 5..100.</summary>
    public int AmmoMetal => _ammoMetal;

    /// <summary><c>m_iAmmo[TF_AMMO_GRENADES1]</c>: zero for every pack this port fills.</summary>
    public int AmmoGrenades1 => _ammoGrenades1;

    /// <summary>
    /// The weapon whose death this is (<c>InitAmmoPack</c>'s
    /// <c>pWeapon-&gt;GetWeaponID()</c>): read for the lunchbox decision, and
    /// what the skin look would dress from (:181, deferred) — kept as the
    /// stock member is kept.
    /// </summary>
    public int WeaponId => _weaponId;

    /// <summary><c>m_nSkin</c>, set from <c>InitAmmoPack</c> (:181).</summary>
    public int Skin => _skin;

    /// <summary><c>m_bObjGib</c>: a destroyed building's pack (<see cref="InitGib"/>).</summary>
    public bool ObjGib => _objGib;

    /// <summary>
    /// The model this pack wears: set it before the spawn, and
    /// <see cref="OnSpawn"/> puts it on the entity while the solver's object
    /// is still being made (stock's <c>SetModelName</c> at the <c>Create</c>
    /// call, tf_ammo_pack.cpp:105, before <c>DispatchSpawn</c> at :106). With
    /// none chosen, <see cref="OnSpawn"/> wears the pack's own type answer.
    /// </summary>
    public void ChooseModel(string model) => _chosenModel = model;

    /// <summary>
    /// The model an undressed pack wears, by its type — stock's <c>Precache</c>
    /// order (:79-98): the medium box first (:81), then the halloween (:87)
    /// and christmas (:93) looks.
    /// </summary>
    private static string ModelFor(AmmoPackType packType) => packType switch
    {
        AmmoPackType.Halloween => HalloweenModel,
        AmmoPackType.Christmas => ChristmasModel,
        _ => Model,
    };

    /// <summary>
    /// <c>CTFAmmoPack::Spawn</c> (:43-77): the model, the fly-and-die think
    /// schedule, and the creation stamp the cleanup oldest-sorts on. The
    /// model is the maker's chosen one — stock's <c>Create</c> sets the model
    /// name before <c>DispatchSpawn</c> (:100-110) and stock's Spawn wears
    /// exactly that name (:46), so the maker hands it over before the spawn
    /// (<see cref="ChooseModel"/>) and it is already on the entity when this
    /// runs; with none chosen, the pack's own type decides, in stock's
    /// <c>Precache</c> order (:79-98): medium first (:81), then the halloween
    /// (:87) and christmas (:93) looks. The model is decided HERE for the same
    /// reason the debris collision group (:184) lands HERE rather than in
    /// <see cref="Init"/>: the Prop kind hands the solver an object when the
    /// managed spawn returns (EntityPhysicsCreation's <c>Spawned</c>), and
    /// both the hull and the group have to be the ones that object is born
    /// with — the same placement <c>Grenade</c> makes for the same reason.
    /// The holiday precache (:79-98) and the X360 <c>EF_ITEM_BLINK</c> removal
    /// are not ported (docs/plans/tf2/deferred.tsv); <c>m_takedamage = DAMAGE_YES</c>
    /// (:185) is the Prop kind's own default (<see cref="ScriptedEntity.TakesDamage"/>).
    /// </summary>
    public override void OnSpawn()
    {
        // The maker's name wins when it gave one (:105); otherwise the pack's
        // own type answers, in stock's Precache order (:79-98).
        SetModel(_chosenModel is { Length: > 0 } chosen ? chosen : ModelFor(_packType));

        // CItem::Spawn (:47): a trigger nothing stands on, which the solver's
        // object is made as (CreateItemVPhysicsObject, item_world.cpp:131-137),
        // its pickup box bloated past the model (:178). The trigger is how a
        // player reaches PackTouch: the Debris group never meets one. The reach
        // after the solidity, which rewrites the flags it rides on.
        Entities.SetSolidity(Handle, SolidType.VPhysics, SolidFlags.Trigger | SolidFlags.NotStandable);
        UseTriggerBounds(true, PickupBoxBloat);

        SetNextThink(FlyTime);                 // :49-50
        SetContextThink("DieContext", Lifetime); // :71
        _creationTime = GameTime;              // :54
        _ammoRatio = 0.5f;                     // :57
        _allowOwnerPickup = false;             // :60-63
        _noPickup = false;
        _healthInstead = false;
        _emptyPack = false;
        _ammoPrimary = _ammoSecondary = _ammoMetal = _ammoGrenades1 = 0; // memset m_iAmmo, :68
        SetCollisionGroup(CollisionGroup.Debris); // :184, at spawn — see the note above
    }

    /// <summary>
    /// <c>InitAmmoPack</c> (:116-189), the state <c>DropAmmoPack</c> hands
    /// the fresh pack: what it stores as ammo, whether it heals or empties,
    /// and the throw that makes it leave the corpse — the random push along
    /// the eye up and right, scaled into the ragdoll-velocity band (the
    /// <c>tf_weapon_ragdoll_*</c> convars, :112-114), riding on the pack's own
    /// velocity (zero fresh out of <c>Create</c>) and capped at maxspeed;
    /// mass 25, a random yaw spin, health 900.
    /// </summary>
    /// <param name="owner">The dying player — the pack's owner.</param>
    /// <param name="weaponId">The dropped weapon's id, for the lunchbox arm.</param>
    /// <param name="ownerClass">The owner's class, for the lunchbox arm.</param>
    /// <param name="primary">Their primary count; the pack stores at least 5.</param>
    /// <param name="secondary">Their secondary count; the pack stores at least 5.</param>
    /// <param name="metal">Their metal; clamped 5..100.</param>
    /// <param name="skin"><c>m_nSkin</c>; the skin look (tf_player.cpp:13070-13085)
    /// is deferred, so the drop lands stock's caller default.</param>
    /// <param name="empty"><c>bEmpty</c>: an empty pack (<c>MakeEmptyPack</c>).</param>
    /// <param name="isSuicide"><c>bIsSuicide</c> — stock reads it only in the
    /// holiday arms (:123-134, deferred), so the port records the arm and carries the value.</param>
    /// <param name="ammoRatio"><c>flAmmoRatio</c>: stock's default, half.</param>
    /// <param name="packType"><c>m_PackType</c>: which holiday dressed the pack;
    /// the draw itself (<c>:123-134</c>) stays deferred, so the caller names the answer.</param>
    public void Init(EntityHandle owner, int weaponId, TFClass ownerClass,
                     int primary, int secondary, int metal,
                     int skin = 0, bool empty = false, bool isSuicide = false,
                     float ammoRatio = 0.5f, AmmoPackType packType = AmmoPackType.Normal)
    {
        _owner = owner.Value;
        _weaponId = weaponId;
        _ammoRatio = ammoRatio; // :118

        if (!empty)
        {
            // The holiday-pack draw (:123-134) is deferred with the holiday
            // calendar (docs/plans/tf2/deferred.tsv); the answer it reaches —
            // the pack's type — rides in on packType, and isSuicide is read
            // only by that draw.
            _ = isSuicide;
            _packType = packType; // m_PackType, the ctor's AP_NORMAL until dressed

            // Fill the pack with the dead player's ammo, at a stock minimum (:137-139).
            StoreAmmo(Math.Max(5, primary), TFAmmo.Primary);       // :142, "recalculated in PackTouch"
            StoreAmmo(Math.Max(5, secondary), TFAmmo.Secondary);   // :143
            StoreAmmo(Math.Clamp(metal, 5, 100), TFAmmo.Metal);    // :144
            _healthInstead = weaponId == (int)TFWeaponId.Lunchbox
                             && ownerClass == TFClass.HeavyWeapons; // :145
        }
        else
        {
            _emptyPack = true; // MakeEmptyPack (tf_ammo_pack.h:47)
        }

        // The throw (:153-179): the unit push along the eye right/up times a
        // ragdoll-band speed, riding on the pack's own velocity, capped at
        // maxspeed. Stock guards the mass and instantaneous velocity on
        // VPhysicsGetObject(); the Prop kind hands the solver an object at
        // spawn and the hook Inits after that spawn, so the guard's arm is
        // always the taken one and the port takes it directly.
        var (_, right, up) = Angles.Vectors(Entities.GetEyeAngles(Handle));
        var impulse = up * random.RandomFloat(-0.25f, 0.25f)
                    + right * random.RandomFloat(-0.25f, 0.25f);
        impulse = impulse.Normalized;
        impulse *= random.RandomFloat(velocityMin.Value, velocityMax.Value);
        impulse += Entities.GetVelocity(Handle);

        float speed = impulse.Length;
        float maxSpeed = ragdollMaxSpeed.Value;
        if (speed > maxSpeed)
            impulse *= maxSpeed / speed;

        Mass = 25f; // :174
        Entities.SetVelocity(Handle, impulse);                                                      // :176
        Entities.SetAngularVelocity(Handle, new Vector(0f, random.RandomFloat(0f, 100f), 0f));     // :175
        // SetInitialVelocity (:179) feeds the respawn system — deferred with it.

        _skin = skin; // :181, m_nSkin
        skins.SetSkin(Handle, skin);

        Health = 900; // :186, "so that trains can destroy it"

        _body = bodygroups.SetBodygroup(Handle, _body, 1, 1); // :188, the box look group at its one model
    }

    /// <summary>
    /// <c>FlyThink</c> (:265-269), scheduled once at spawn: the pack was in
    /// flight and nobody could take it — least of all the owner, who is the
    /// one person it hides from while it still belongs to the corpse. It
    /// never reschedules: this runs once, 0.75 s out, and the rest of its
    /// life is on the ground.
    /// </summary>
    public override void OnThink()
    {
        _allowOwnerPickup = true;
        _noPickup = false;
    }

    /// <summary><c>DieContext</c> (:71): <c>SUB_Remove</c>, thirty seconds out.</summary>
    public override void OnThink(string context)
    {
        if (context == "DieContext")
            Remove();
    }

    /// <summary>
    /// <c>PackTouch</c> (:271-446): who may take it, what they get, and the
    /// pack going when they do — world-push and owner first (:275-280,
    /// :302-304). The knife meter and the demoman's charge arm
    /// (:371-391 — TFPlayerShared meters this build does not port), the
    /// objgib achievement (:358-361) and the holiday arms (:399-430) are
    /// deferred (docs/plans/tf2/deferred.tsv).
    /// </summary>
    public override void OnTouch(EntityHandle toucher)
    {
        // :275-280: the worldbrush flattens only a dressed pack — the gift
        // must keep its bounce; a normal pack's push rides on untouched.
        if (toucher.EntryIndex == 0 && _packType != AmmoPackType.Normal)
        {
            var velocity = Entities.GetVelocity(Handle);
            Entities.SetVelocity(Handle, new Vector(0f, 0f, velocity.Z));
            return;
        }

        if (!Entities.IsPlayer(toucher))
            return; // :282

        if (!players.IsAlive(toucher))
            return; // :285

        if (_noPickup)
            return; // :288

        // :291-294: you may throw ammo to someone, but you may not touch your
        // own while it still flies.
        if (toucher == PackOwner && !_allowOwnerPickup)
            return;

        if (_emptyPack)
        {
            // :302-304 — stock's comment: "we never pick up our own empties
            // while stealthed", the Dead Ringer's fakeout staying put. The
            // IsStealthed triad (:8112-8116) plus the blink condition.
            if (toucher == PackOwner
                && (players.InCond(toucher, TFCond.Stealthed)
                    || players.InCond(toucher, TFCond.StealthedUserBuff)
                    || players.InCond(toucher, TFCond.StealthedUserBuffFading)
                    || players.InCond(toucher, TFCond.StealthedBlink)))
                return;

            // :299-311: the fakeout is pickable — and it is full of nothing.
            StoreAmmo(1, TFAmmo.Primary); // :308 — the member store; the picker gets no arm
            Remove();
            return;
        }

        if (_healthInstead)
        {
            // :314-345: the lunchbox hides itself from everyone until it lands.
            if (!_allowOwnerPickup)
                return; // :317

            int amount = players.ClassOf(toucher) == TFClass.Scout ? 75 : 50; // :321, the scout movie
            players.TakeHealth(toucher, amount);                              // :322
            notices.PlayerHealOnHit(toucher, amount);                         // :323-330
            notices.PlayerStealsSandvich(PackOwner, toucher);                 // :332-341
            Remove();
            return;
        }

        // :347-351: the pack's primary and secondary become the picker's OWN
        // half-maximum (the dead player's snapshot only ever rode metal and
        // the walk-out loop), through the pack's GiveAmmo member.
        StoreAmmo((int)MathF.Ceiling(players.MaxAmmo(toucher, TFAmmo.Primary) * _ammoRatio), TFAmmo.Primary);
        StoreAmmo((int)MathF.Ceiling(players.MaxAmmo(toucher, TFAmmo.Secondary) * _ammoRatio), TFAmmo.Secondary);

        int taken = 0; // :353-363
        taken += players.GiveAmmo(toucher, _ammoPrimary, TFAmmo.Primary);
        taken += players.GiveAmmo(toucher, _ammoSecondary, TFAmmo.Secondary);
        taken += players.GiveAmmo(toucher, _ammoMetal, TFAmmo.Metal);
        taken += players.GiveAmmo(toucher, _ammoGrenades1, TFAmmo.Grenades1);

        if (players.AddToSpyCloakMeter(toucher, 100f * _ammoRatio)) // :366-369 — cloak rides the pack, as the ammo does
            taken++;

        if (players.ClassOf(toucher) == TFClass.Engineer) // :393-397
            taken += players.GiveAmmo(toucher,
                (int)MathF.Ceiling(players.MaxAmmo(toucher, TFAmmo.Grenades1) * _ammoRatio), TFAmmo.Grenades1);

        if (taken > 0) // :432-445 — the quirk kept: gave nothing, keep the pack.
        {
            notices.ItemPickupEvent(toucher, Class);
            _stats.Increment(toucher, TFStat.Ammokits); // :434 — Event_PlayerAmmokitPickup
            Remove();
        }
    }

    /// <summary>The stock <c>UTIL_Remove</c>s of this file, exposed for the arms' callers.</summary>
    new public void Remove() => base.Remove();

    /// <summary>
    /// The metal a destroyed building's gibs carry, through the member store
    /// (<c>GiveAmmo</c>, tf_ammo_pack.cpp:240-251): the gibs' maker names the
    /// count before the pack is picked up.
    /// </summary>
    public void GiveMetal(int count) => StoreAmmo(count, TFAmmo.Metal);

    /// <summary>
    /// <c>CBaseObject::CreateAmmoPack</c> (tf_obj.cpp:2276-2324): the pack a
    /// destroyed building throws for one break piece. The piece's own model,
    /// the piece's share of the metal, the axis-aligned tumble (the stock
    /// impulse is drawn per axis, :2288, not along the eye like <see cref="Init"/>'s),
    /// capped at <c>tf_obj_gib_maxspeed</c> (:2292-2297), the building's team's
    /// skin (:2309), health 900 (:2314) and the objgib flag (:2315). The mini's
    /// scale and the collision group are the caller's and <see cref="OnSpawn"/>'s.
    /// </summary>
    /// <param name="pieceModel">The break piece's model, from the building's own break list.</param>
    /// <param name="metal">This pack's share of the building's metal (<c>nMetal</c>).</param>
    /// <param name="skin">The building's team's skin: red 0, blu 1 (:2309).</param>
    public void InitGib(string pieceModel, int metal, int skin)
    {
        _chosenModel ??= pieceModel; // :2278, the model named at Create — carried in by the maker's ChooseModel before the spawn
        GiveMetal(metal);            // GiveAmmo(nMetal, TF_AMMO_METAL), :2285

        // The tumble (:2288-2296): a fresh axis-aligned draw, normalised,
        // scaled into the gib band and capped at its ceiling. Stock guards
        // the instantaneous velocity on VPhysicsGetObject(); the Prop kind
        // hands the solver its object at spawn, so the port takes the arm
        // directly, as Init does for the mass.
        var impulse = new Vector(random.RandomFloat(-0.5f, 0.5f),
                                 random.RandomFloat(-0.5f, 0.5f),
                                 random.RandomFloat(0.75f, 1.25f)).Normalized;   // VectorNormalize, :2289
        impulse *= random.RandomFloat(gibVelocityMin.Value, gibVelocityMax.Value);   // :2290
        float speed = impulse.Length;                                              // :2293
        if (speed > gibMaxSpeed.Value)                                             // :2294
            impulse *= gibMaxSpeed.Value / speed;                                  // :2296

        Entities.SetVelocity(Handle, impulse);                                                                  // :2304
        Entities.SetAngularVelocity(Handle, new Vector(0f, random.RandomFloat(0f, 100f), 0f));                   // :2303
        // SetInitialVelocity (:2307) feeds the respawn system — deferred with it.

        _skin = skin; // :2309, m_nSkin: the building's team
        skins.SetSkin(Handle, skin);

        Health = 900; // :2314, "so that trains can destroy it"
        _objGib = true; // :2315, m_bObjGib
    }

    /// <summary>
    /// <c>CTFAmmoPack::GiveAmmo</c> (:240-251) — the MEMBER store: it only
    /// assigns <c>m_iAmmo[type] = count</c> (the guard there rejects indices
    /// outside the table, which the four fields cannot express). The stock
    /// comment's "recalculated in PackTouch" is why the recompute goes
    /// through here too rather than onto the picker.
    /// </summary>
    private void StoreAmmo(int count, TFAmmo type)
    {
        switch (type)
        {
            case TFAmmo.Primary: _ammoPrimary = count; break;
            case TFAmmo.Secondary: _ammoSecondary = count; break;
            case TFAmmo.Metal: _ammoMetal = count; break;
            case TFAmmo.Grenades1: _ammoGrenades1 = count; break;
        }
    }
}
