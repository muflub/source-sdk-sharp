extern alias client;

using SourceSharp.Abi;

using Xunit;

using BoneRay = client::SourceSharp.Shared.Bones.BoneRay;
using BoneTrace = client::SourceSharp.Shared.Bones.BoneTrace;
using BreakableDrawing = client::TF2.Descent.Client.Furniture.BreakableDrawing;
using BreakableGeometry = client::TF2.Descent.Shared.BreakableGeometry;
using ClientBreakablesEntity = client::TF2.Descent.Client.Furniture.ClientBreakablesEntity;
using ClientEngine = client::SourceSharp.Abi.RecordingEngine;
using ClientStandaloneEntity = client::SourceSharp.Client.Standalone.ClientStandaloneEntity;
using FurnitureCatalog = client::TF2.Descent.Shared.FurnitureCatalog;
using FurnitureKindId = client::TF2.Descent.Shared.FurnitureKindId;
using IBreakableSlots = client::TF2.Descent.Client.Furniture.IBreakableSlots;
using IGameClock = client::SourceSharp.Abi.IGameClock;
using IInterpolationAmount = client::SourceSharp.Client.IInterpolationAmount;
using PoolBreakableSlots = client::TF2.Descent.Client.Furniture.PoolBreakableSlots;
using NVector = System.Numerics.Vector3;

namespace TF2.Descent.Tests.Furniture;

/// <summary>
/// The client's breakables entity (the user, 2026-11-15): each live prop drawn as a client-only model,
/// erased when its broken bit arrives, and prediction's traces answered by the same test as the server's.
/// </summary>
public sealed class BreakablesClientTests
{
    private sealed class Clock : IGameClock
    {
        public float Now { get; set; } = 40f;
    }

    /// <summary>The default cl_interp's amount.</summary>
    private sealed class Interp : IInterpolationAmount
    {
        public float Amount { get; set; } = 0.1f;
    }

    private sealed class Slots : IBreakableSlots
    {
        private int _next = 10;
        public Dictionary<int, (string Model, Vector At, float Yaw)> Drawn { get; } = [];
        public List<int> Erased { get; } = [];
        public List<(int Slot, float Yaw, float At)> Expired { get; } = [];

        public int Draw(string model, Vector origin, float yaw)
        {
            int slot = _next++;
            Drawn[slot] = (model, origin, yaw);
            return slot;
        }

        public void Erase(int slot)
        {
            Erased.Add(slot);
            Drawn.Remove(slot);
        }

        public void Expire(int slot, float yaw, float at)
        {
            Expired.Add((slot, yaw, at));
            Drawn.Remove(slot);
        }
    }

    private static readonly byte Crate = FurnitureCatalog.Number(FurnitureKindId.Breakable, "crate");
    private static readonly byte Barrel = FurnitureCatalog.Number(FurnitureKindId.Breakable, "barrel");

    /// <summary>A client breakables entity holding a crate at (100 0 0) and a barrel at (300 0 0), as the registry would make it.</summary>
    private static (ClientBreakablesEntity Entity, Slots Slots, BreakableDrawing Drawing) Entity(Clock? clock = null, Interp? interp = null)
    {
        var engine = new ClientEngine();
        var slots = new Slots();
        var drawing = new BreakableDrawing(slots, clock ?? new Clock(), interp ?? new Interp());
        var e = new ClientBreakablesEntity(engine, drawing);
        typeof(ClientStandaloneEntity).GetProperty("Index")!.SetValue(e, 40);
        typeof(ClientStandaloneEntity).GetProperty("Handle")!.SetValue(e, new EntityHandle((uint)((3 << 16) | 40)));
        e.State.BindLocal();
        e.State.Count = 2;
        (e.State.X[0], e.State.Y[0], e.State.Z[0], e.State.Entry[0], e.State.Yaw[0]) = ((short)100, (short)0, (short)0, Crate, (byte)64);
        (e.State.X[1], e.State.Y[1], e.State.Z[1], e.State.Entry[1], e.State.Yaw[1]) = ((short)300, (short)0, (short)0, Barrel, (byte)0);
        e.OnSpawn();
        return (e, slots, drawing);
    }

    [Fact]
    public void Each_live_prop_is_drawn_once_with_its_model_place_and_facing()
    {
        var (e, slots, _) = Entity();

        e.OnDataChanged([], default);

        Assert.Equal(2, slots.Drawn.Count);
        Assert.Contains(slots.Drawn.Values, d => d.Model == FurnitureCatalog.CrateModel && (d.At.X, d.At.Y, d.At.Z) == (100f, 0f, 0f) && d.Yaw == 90f);
        Assert.Contains(slots.Drawn.Values, d => d.Model == FurnitureCatalog.WoodenBarrelModel && (d.At.X, d.At.Y, d.At.Z) == (300f, 0f, BreakableGeometry.Lift(Barrel)));
    }

    [Fact]
    public void A_prop_whose_bit_arrives_is_let_go_and_the_other_stays()
    {
        var (e, slots, drawing) = Entity();
        int drawn = drawing.Drawn;

        e.State.Broken[0] = 1u;
        e.OnDataChanged([], default);

        Assert.Equal(2, drawn);
        Assert.Single(slots.Expired);
        Assert.Equal(FurnitureCatalog.WoodenBarrelModel, Assert.Single(slots.Drawn.Values).Model);
        Assert.Equal(1, drawing.Drawn);
    }

    [Fact]
    public void A_broken_prop_is_drawn_until_its_gibs_fire_the_arrival_plus_the_interpolation_amount()
    {
        // The engine fires the break's temp entity (its gibs) at the arrival's client time plus the
        // interpolation amount (CClientState::ProcessTempEntities); erased on arrival, the crate
        // left a hole that long before its gibs appeared (0.1 s, measured live at 80 ms).
        var clock = new Clock { Now = 72.25f };
        var interp = new Interp { Amount = 0.1f };
        var (e, slots, _) = Entity(clock, interp);
        int crate = slots.Drawn.Single(d => d.Value.Model == FurnitureCatalog.CrateModel).Key;

        e.State.Broken[0] = 1u;
        e.OnDataChanged([], default);

        Assert.Empty(slots.Erased);
        var (slot, yaw, at) = Assert.Single(slots.Expired);
        Assert.Equal(crate, slot);
        Assert.Equal(90f, yaw);
        Assert.Equal(72.25f + 0.1f, at);
    }

    [Fact]
    public void A_broken_props_slot_follows_the_clients_interpolation_amount()
    {
        var (e, slots, _) = Entity(new Clock { Now = 10f }, new Interp { Amount = 0.0303f });

        e.State.Broken[0] = 1u << 1;
        e.OnDataChanged([], default);

        Assert.Equal(10f + 0.0303f, Assert.Single(slots.Expired).At);
    }

    [Fact]
    public void An_expiring_slot_dies_on_the_first_frame_at_or_past_its_time_and_still_draws_till_then()
    {
        // The pool's IsActive ends a slot without FTENT_NEVERDIE once its die time is behind the
        // clock (die - now < 0); the engine fires a temp entity once its time is not ahead of it.
        // A die time one float below the gibs' time ends the slot on the frame they fire.
        var spawn = PoolBreakableSlots.Expiring(90f, 72.35f);

        Assert.Equal(0, spawn.Flags & (int)TempEntFlags.NeverDie);
        Assert.True(spawn.Die - 72.35f < 0f, "dead on the frame the gibs fire");
        Assert.False(spawn.Die - MathF.BitDecrement(72.35f) < 0f, "alive on any frame before");
        Assert.Equal(255, spawn.RenderAmt);
        Assert.Equal(90f, spawn.Angles.Y);
    }

    [Fact]
    public void A_removed_entity_erases_what_it_drew()
    {
        var (e, slots, drawing) = Entity();

        e.OnRemoved();

        Assert.Equal(2, slots.Erased.Count);
        Assert.Empty(slots.Drawn);
        Assert.Equal(0, drawing.Drawn);
    }

    [Fact]
    public void Predictions_clip_stops_the_hull_at_the_live_crates_face_as_the_server_does()
    {
        var (e, _, drawing) = Entity();
        var clip = new client::TF2.Descent.Client.Furniture.BreakablesPredictionClip(drawing);
        var start = new Vector(0, 0, 1);
        var end = new Vector(200, 0, 1);
        var mins = new Vector(-24, -24, 0);
        var maxs = new Vector(24, 24, 82);

        bool stopped = clip.Clip(start, end, mins, maxs, BreakableGeometry.ContentsSolid, out var hit);
        e.State.Broken[0] = 1u;
        bool afterBreak = clip.Clip(start, end, mins, maxs, BreakableGeometry.ContentsSolid, out _);

        // The crate faces 90 degrees: its box is 43 deep along x about (100 0), so its near face is x 78.5.
        Assert.True(stopped);
        Assert.Equal(e.Handle.Value, hit.HitEntity.Value);
        Assert.Equal(BreakableGeometry.WorldBox(e.Props[0]).Mins.X - 24f, hit.EndPos.X, 3);
        Assert.False(afterBreak);
    }

    [Fact]
    public void Prediction_stops_a_step_at_a_live_crate_and_not_at_a_broken_one()
    {
        var (e, _, _) = Entity();
        var step = BoneRay.FromBox(new NVector(0, 0, 1), new NVector(200, 0, 1), new NVector(-24, -24, 0), new NVector(24, 24, 82));
        var live = new BoneTrace();
        var broken = new BoneTrace();

        e.TestTrace(step, BreakableGeometry.ContentsSolid, live);
        e.State.Broken[0] = 1u;
        e.TestTrace(step, BreakableGeometry.ContentsSolid, broken);

        Assert.Equal(0, live.HitBox);
        Assert.True(live.Fraction < 1f);
        Assert.Equal(1f, broken.Fraction);
    }
}
