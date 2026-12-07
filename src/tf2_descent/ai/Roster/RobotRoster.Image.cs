using System.Collections.Immutable;
using SourceSharp.Ai;
using TF2.Descent.Ai.Level;
using TF2.Descent.Rules.Robots;

namespace TF2.Descent.Ai.Roster;

public sealed partial class RobotRoster
{
    //-------------------------------------------------------------------------
    // The image a hot reload carries (plan_descent_logic L35)
    //-------------------------------------------------------------------------

    /// <summary>The image's format: <see cref="LoadImage"/> refuses any other.</summary>
    public const int ImageVersion = 1;

    /// <summary>
    /// Every row, pack and room of the roster, exactly, for a hot reload: what
    /// <see cref="LoadImage"/> reads back into a roster made by <see cref="Create"/> over the
    /// same rules, so the robots go on from where they stood (their states, lives, statuses
    /// with their slots' stamps, clips, bodies and carried memory). Unlike
    /// <see cref="WriteState"/> (the determinism facts' bytes) it holds every row's serial up
    /// to the capacity, whole stats and temperaments, and the raw status slots.
    /// </summary>
    public void SaveImage(BinaryWriter w)
    {
        w.Write(ImageVersion);
        w.Write(Capacity);
        w.Write(_slotsPerRow);
        w.Write(Count);
        w.Write(PackCount);
        w.Write(_statusStamp);
        for (int i = 0; i < Capacity; i++)
            w.Write(_serial[i]);
        for (int i = 0; i < Count; i++)
        {
            w.Write(_template[i] ?? "");
            w.Write(_seed[i]);
            w.Write(_pack[i]);
            w.Write(_level[i]);
            w.Write(_scale[i]);
            ImageStats(w, _stats[i]);
            ImageTemperament(w, _temperament[i]);
            w.Write(_affixes[i].IsDefault ? 0 : _affixes[i].Length);
            if (!_affixes[i].IsDefault)
                foreach (string a in _affixes[i]) w.Write(a);
            w.Write(_boss[i]);
            w.Write(_homeRoom[i]);
            w.Write(_homeMarker[i]);
            Write(w, _post[i]);
            w.Write(_postYaw[i]);
            w.Write((byte)_side[i]);
            w.Write(_summoner[i]);
            w.Write(_expires[i]);
            w.Write((byte)_state[i]);
            w.Write(_room[i]);
            Write(w, _position[i]);
            w.Write(_yaw[i]);
            w.Write(_life[i]);
            var slots = SlotsOf(i);
            for (int s = 0; s < slots.Length; s++)
            {
                w.Write(slots[s].Stacks);
                w.Write(slots[s].EndTick);
                w.Write(slots[s].NextDamageTick);
                w.Write(slots[s].Applier);
                w.Write(slots[s].Applied);
            }
            w.Write(_statusDue[i]);
            w.Write(_speedFactor[i]);
            w.Write(_damageTaken[i]);
            w.Write(_stunned[i]);
            w.Write(_tauntSeat[i]);
            w.Write(_tauntUntil[i]);
            w.Write(_weakenPct[i]);
            w.Write(_weakenUntil[i]);
            w.Write(_clip[i]);
            w.Write(_body[i]);
            w.Write(_bodySerial[i]);
            w.Write(_targetSeat[i]);
            Write(w, _lastKnown[i]);
            w.Write(_lastKnownTick[i]);
            w.Write((byte)_alert[i]);
            w.Write(_threatSeat[i]);
            w.Write(_threat[i]);
            w.Write(_patrolMarker[i]);
            w.Write(_dwellUntil[i]);
            w.Write((byte)_activity[i]);
            w.Write(_lastNear[i]);
        }
        for (int p = 0; p < PackCount; p++)
        {
            w.Write(_packRoom[p]);
            w.Write(_packFirst[p]);
            w.Write(_packSize[p]);
            w.Write(_packSeed[p]);
            w.Write((byte)_packAlert[p]);
            w.Write(_contactRoom[p]);
            Write(w, _contact[p]);
            w.Write(_contactTick[p]);
            w.Write(_contactSeat[p]);
        }
        w.Write(_roomAwake.Length);
        for (int r = 0; r < _roomAwake.Length; r++)
        {
            w.Write(_roomAwake[r]);
            w.Write(_roomLastNear[r]);
        }
    }

    /// <summary>
    /// Reads an image <see cref="SaveImage"/> wrote into this roster, over
    /// <paramref name="level"/> (the level it was loaded for, rebuilt by the reloaded build).
    /// Throws <see cref="InvalidDataException"/> for an image of another format, capacity,
    /// status book or level, before anything is written.
    /// </summary>
    public void LoadImage(BinaryReader r, HordeLevel level)
    {
        ArgumentNullException.ThrowIfNull(level);
        int version = r.ReadInt32();
        if (version != ImageVersion)
            throw new InvalidDataException($"a roster image of version {version}; this build reads {ImageVersion}");
        int capacity = r.ReadInt32(), slotsPerRow = r.ReadInt32();
        if (capacity != Capacity || slotsPerRow != _slotsPerRow)
            throw new InvalidDataException($"a roster image of capacity {capacity} with {slotsPerRow} status slots a row; this roster has {Capacity} and {_slotsPerRow}");
        int count = r.ReadInt32(), packs = r.ReadInt32();
        if ((uint)count > (uint)Capacity || (uint)packs > (uint)Capacity)
            throw new InvalidDataException($"a roster image of {count} rows in {packs} packs; the capacity is {Capacity}");

        Level = level;
        Array.Fill(_state, RobotState.Empty);
        Count = count;
        PackCount = packs;
        _statusStamp = r.ReadInt64();
        for (int i = 0; i < Capacity; i++)
            _serial[i] = r.ReadInt32();
        for (int i = 0; i < count; i++)
        {
            _template[i] = r.ReadString();
            _seed[i] = r.ReadUInt64();
            _pack[i] = r.ReadInt32();
            _level[i] = r.ReadInt32();
            _scale[i] = r.ReadDouble();
            _stats[i] = ReadImageStats(r);
            _temperament[i] = ReadImageTemperament(r);
            int affixes = r.ReadInt32();
            var a = ImmutableArray.CreateBuilder<string>(affixes);
            for (int k = 0; k < affixes; k++)
                a.Add(r.ReadString());
            _affixes[i] = a.MoveToImmutable();
            _boss[i] = r.ReadBoolean();
            _homeRoom[i] = r.ReadInt32();
            _homeMarker[i] = r.ReadInt32();
            _post[i] = ReadVector(r);
            _postYaw[i] = r.ReadSingle();
            _side[i] = (RobotSide)r.ReadByte();
            _summoner[i] = r.ReadInt32();
            _expires[i] = r.ReadInt64();
            _state[i] = (RobotState)r.ReadByte();
            _room[i] = r.ReadInt32();
            _position[i] = ReadVector(r);
            _yaw[i] = r.ReadSingle();
            _life[i] = r.ReadDouble();
            var slots = SlotsOf(i);
            for (int s = 0; s < slots.Length; s++)
            {
                slots[s].Stacks = r.ReadInt32();
                slots[s].EndTick = r.ReadInt64();
                slots[s].NextDamageTick = r.ReadInt64();
                slots[s].Applier = r.ReadInt32();
                slots[s].Applied = r.ReadInt64();
            }
            _statusDue[i] = r.ReadInt64();
            _speedFactor[i] = r.ReadSingle();
            _damageTaken[i] = r.ReadSingle();
            _stunned[i] = r.ReadBoolean();
            _tauntSeat[i] = r.ReadInt32();
            _tauntUntil[i] = r.ReadInt64();
            _weakenPct[i] = r.ReadDouble();
            _weakenUntil[i] = r.ReadInt64();
            _clip[i] = r.ReadInt32();
            _body[i] = r.ReadInt32();
            _bodySerial[i] = r.ReadInt32();
            _targetSeat[i] = r.ReadInt32();
            _lastKnown[i] = ReadVector(r);
            _lastKnownTick[i] = r.ReadInt64();
            _alert[i] = (AlertLevel)r.ReadByte();
            _threatSeat[i] = r.ReadInt32();
            _threat[i] = r.ReadSingle();
            _patrolMarker[i] = r.ReadInt32();
            _dwellUntil[i] = r.ReadInt64();
            _activity[i] = (FarActivity)r.ReadByte();
            _lastNear[i] = r.ReadInt64();
        }
        for (int p = 0; p < packs; p++)
        {
            _packRoom[p] = r.ReadInt32();
            _packFirst[p] = r.ReadInt32();
            _packSize[p] = r.ReadInt32();
            _packSeed[p] = r.ReadUInt64();
            _packAlert[p] = (AlertLevel)r.ReadByte();
            _contactRoom[p] = r.ReadInt32();
            _contact[p] = ReadVector(r);
            _contactTick[p] = r.ReadInt64();
            _contactSeat[p] = r.ReadInt32();
        }
        int rooms = r.ReadInt32();
        if (rooms != level.RoomCount)
            throw new InvalidDataException($"a roster image of {rooms} rooms over a level of {level.RoomCount}");
        _roomAwake = new bool[rooms];
        _roomLastNear = new long[rooms];
        for (int k = 0; k < rooms; k++)
        {
            _roomAwake[k] = r.ReadBoolean();
            _roomLastNear[k] = r.ReadInt64();
        }
    }

    private static AiVector ReadVector(BinaryReader r)
    {
        float x = r.ReadSingle(), y = r.ReadSingle(), z = r.ReadSingle();
        return new AiVector(x, y, z);
    }

    private static void ImageStats(BinaryWriter w, RobotStats s)
    {
        w.Write(s.Scale);
        w.Write(s.Level);
        w.Write(s.Budget);
        w.Write(s.Life);
        w.Write(s.Damage);
        w.Write(s.Speed);
        w.Write(s.Reach);
        w.Write(s.KnockbackResistPct);
        w.Write(s.Xp);
        w.Write(s.LootQuality);
        w.Write(s.Resist.Count);
        foreach (var (type, value) in s.Resist)
        {
            w.Write(type);
            w.Write(value);
        }
        w.Write(s.Immunity is not null);
        w.Write(s.Immunity ?? "");
    }

    private static RobotStats ReadImageStats(BinaryReader r)
    {
        double scale = r.ReadDouble();
        int level = r.ReadInt32(), budget = r.ReadInt32();
        double life = r.ReadDouble(), damage = r.ReadDouble(), speed = r.ReadDouble(), reach = r.ReadDouble(),
               knockback = r.ReadDouble(), xp = r.ReadDouble(), loot = r.ReadDouble();
        int resists = r.ReadInt32();
        var resist = ImmutableSortedDictionary.CreateBuilder<string, double>(StringComparer.Ordinal);
        for (int k = 0; k < resists; k++)
        {
            string type = r.ReadString();
            resist[type] = r.ReadDouble();
        }
        bool immune = r.ReadBoolean();
        string immunity = r.ReadString();
        return new RobotStats(scale, level, budget, life, damage, speed, reach, knockback, xp, loot, resist.ToImmutable(),
                              immune ? immunity : null);
    }

    private static void ImageTemperament(BinaryWriter w, Temperament t)
    {
        w.Write(t.Levels.Length);
        foreach (int l in t.Levels) w.Write(l);
        w.Write(t.Budget);
        w.Write(t.Signatures.Length);
        foreach (string s in t.Signatures) w.Write(s);
        w.Write(t.Style);
    }

    private static Temperament ReadImageTemperament(BinaryReader r)
    {
        int levels = r.ReadInt32();
        var l = ImmutableArray.CreateBuilder<int>(levels);
        for (int k = 0; k < levels; k++)
            l.Add(r.ReadInt32());
        int budget = r.ReadInt32();
        int signatures = r.ReadInt32();
        var s = ImmutableArray.CreateBuilder<string>(signatures);
        for (int k = 0; k < signatures; k++)
            s.Add(r.ReadString());
        return new Temperament(l.MoveToImmutable(), budget, s.MoveToImmutable(), r.ReadString());
    }
}
