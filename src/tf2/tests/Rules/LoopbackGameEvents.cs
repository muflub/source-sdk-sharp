using System.Globalization;

using SourceSharp.Abi;
using SourceSharp.Shared;

namespace TF2.Tests.Rules;

/// <summary>
/// The engine's event bus in miniature for the teamplay events' facts (lane r5evt): created events hold their fields, a
/// fire hands the event to <see cref="Registry"/> by name, as the engine's listener dispatch does, and the reads answer what
/// was set, a float set as text read back by parsing it, as the engine's KeyValues does. Subscribe a class with
/// <see cref="Hear{TEvent, TArgs}"/>.
/// </summary>
/// <summary>Created events hold their fields; a fire dispatches through the registry and frees the event.</summary>
internal sealed class LoopbackEvents : IEngineGameEvents
{
    public LoopbackEvents() => Registry = new GameEventRegistry(this, new RecordingLog());

    /// <summary>Subscribes <paramref name="evt"/> to its own event name, and answers what it raises.</summary>
    public List<TArgs> Hear<TEvent, TArgs>(TEvent evt) where TEvent : IGameEvent<TArgs>
    {
        string name = typeof(TEvent).GetCustomAttributes(typeof(GameEventAttribute), false).Cast<GameEventAttribute>().Single().Name;
        Registry!.Subscribe(name, (GameEventDispatch)Delegate.CreateDelegate(typeof(GameEventDispatch), evt, GameEventRegistry.DispatchMethodName));
        var heard = new List<TArgs>();
        evt.Fired += heard.Add;
        return heard;
    }

    private readonly Dictionary<IntPtr, (string Name, Dictionary<string, object> Fields)> _live = new();
    private int _next = 1;
    public GameEventRegistry? Registry;

    public IntPtr EventCreate(string name)
    {
        var h = new IntPtr(_next++);
        _live[h] = (name, new Dictionary<string, object>(StringComparer.Ordinal));
        return h;
    }

    public void EventSetInt(IntPtr h, string key, int value) => _live[h].Fields[key] = value;
    public void EventSetBool(IntPtr h, string key, bool value) => _live[h].Fields[key] = value ? 1 : 0;
    public void EventSetString(IntPtr h, string key, string value) => _live[h].Fields[key] = value;

    public bool EventFire(IntPtr h, bool dontBroadcast = false)
    {
        Registry?.Dispatch(_live[h].Name, h);
        _live.Remove(h);
        return true;
    }

    public int EventGetInt(IntPtr h, string key) => _live[h].Fields.TryGetValue(key, out var v) ? v switch
    {
        int i => i,
        string s => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int p) ? p : 0,
        _ => 0,
    } : 0;

    public float EventGetFloat(IntPtr h, string key) => _live[h].Fields.TryGetValue(key, out var v) ? v switch
    {
        int i => i,
        string s => float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float p) ? p : 0f,
        _ => 0f,
    } : 0f;

    public bool EventGetBool(IntPtr h, string key) => EventGetInt(h, key) != 0;

    public string EventGetString(IntPtr h, string key)
        => _live[h].Fields.TryGetValue(key, out var v) ? v is string s ? s : Convert.ToString(v, CultureInfo.InvariantCulture) ?? "" : "";

    public void ListenForGameEvent(string name) { }
}
