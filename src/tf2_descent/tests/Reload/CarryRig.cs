using SourceSharp.Abi;
using SourceSharp.Tests;

namespace TF2.Descent.Tests.Reload;

/// <summary>
/// A hot reload's carry as the server's LifecycleDriver runs it (plan_descent_logic L35): the
/// build that goes writes each participant's record (<see cref="ISaveCustom.OnSave"/>), and the
/// build that comes reads it back (<see cref="ISaveCustom.OnRestore"/>, its handles re-checked
/// against the engine) into a participant it made afresh.
/// </summary>
internal static class CarryRig
{
    /// <summary>What <paramref name="from"/> writes.</summary>
    public static ReloadRecord Save(ISaveCustom from)
    {
        var record = new ReloadRecord(from.GetType().FullName ?? "carried");
        from.OnSave(new SaveRecordAccess(record, record.Owner, new RecordingLog()));
        return record;
    }

    /// <summary><paramref name="record"/> into <paramref name="to"/>, as the reloaded build reads it.</summary>
    public static void Restore(ISaveCustom to, ReloadRecord record, RecordingEngine? engine = null)
    {
        engine ??= RecordingEngine.Default();
        to.OnRestore(new SaveRecordAccess(record, record.Owner, new RecordingLog(), new SavedHandles(engine, engine)));
    }

    /// <summary><paramref name="from"/>'s record into <paramref name="to"/>: the whole carry.</summary>
    public static ReloadRecord Carry(ISaveCustom from, ISaveCustom to, RecordingEngine? engine = null)
    {
        var record = Save(from);
        Restore(to, record, engine);
        return record;
    }
}
