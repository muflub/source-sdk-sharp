extern alias client;

using System.Reflection;
using SourceSharp.Abi;
using TF2.Descent.Shared;
using Xunit;

namespace TF2.Descent.Tests.Reload;

/// <summary>
/// The hot reload census (plan_descent_logic L35): every TF2 Descent service, server and client,
/// that holds state says what a hot reload does with it (<see cref="HotReloadAttribute"/>), and
/// says it truly: a carried one carries (its own <c>ISaveCustom</c> or <c>IReloadParticipant</c>,
/// or the one it names), a rebuilt one is rebuilt (an <c>OnLevelCarried</c>, <c>OnClientCarried</c>,
/// <c>Resync</c> or <c>AttachCarried</c> of its own or of the one it names), a transient one says
/// why. Before it nothing in TF2 Descent carried anything, and a reload froze the horde and
/// emptied the belt (2026-12-06).
/// </summary>
public sealed class HotReloadCensusTests
{
    private static readonly string[] Carries = ["ISaveCustom", "IReloadParticipant"];

    private static readonly string[] Rebuilds = ["OnLevelCarried", "OnClientCarried", "Resync", "AttachCarried"];

    /// <summary>Field types that are a service's dependencies, not its state: what the container hands it.</summary>
    private static bool Dependency(FieldInfo f, ISet<Type> services) =>
        f.IsInitOnly && (f.FieldType.IsInterface || typeof(Delegate).IsAssignableFrom(f.FieldType) || services.Contains(f.FieldType)
                         || f.FieldType.Name is "TF2DescentRules" or "ServiceContainer" or "PathModuleSource");

    /// <summary>A service's own state: its instance fields less the captured constructor parameters and its dependencies.</summary>
    private static IReadOnlyList<string> StateOf(Type t, ISet<Type> services) =>
        [.. t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
             .Where(f => !(f.Name.StartsWith('<') && f.Name.EndsWith(">P", StringComparison.Ordinal)))
             .Where(f => !Dependency(f, services))
             .Select(f => f.Name)];

    private static bool IsService(Type t) => t.GetCustomAttributesData().Any(a => a.AttributeType.Name == "SideServiceAttribute");

    private static bool Implements(Type t, string[] names) => t.GetInterfaces().Any(i => names.Contains(i.Name));

    private static bool Declares(Type t, string[] names) =>
        t.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
         .Any(m => names.Any(n => m.Name == n || m.Name.EndsWith("." + n, StringComparison.Ordinal)));

    /// <summary>Every finding of the census over <paramref name="types"/>: an unmarked service with state, or a mark that is not true.</summary>
    private static List<string> Census(IEnumerable<Type> types)
    {
        var all = types.Where(t => t is { IsClass: true, IsAbstract: false }).ToList();
        var services = all.Where(IsService).ToHashSet();
        var found = new List<string>();
        foreach (var t in services.OrderBy(t => t.FullName, StringComparer.Ordinal))
        {
            var mark = t.GetCustomAttributesData().FirstOrDefault(a => a.AttributeType.Name == nameof(HotReloadAttribute));
            var state = StateOf(t, services);
            if (mark is null)
            {
                if (state.Count > 0)
                    found.Add($"{t.FullName} holds state ({string.Join(", ", state)}) and says nothing of a hot reload: mark it [HotReload]");
                continue;
            }

            var fate = (HotReload)(int)mark.ConstructorArguments[0].Value!;
            string why = (string?)mark.ConstructorArguments[1].Value ?? "";
            var by = mark.NamedArguments.FirstOrDefault(n => n.MemberName == nameof(HotReloadAttribute.By)).TypedValue.Value as Type;
            if (string.IsNullOrWhiteSpace(why))
                found.Add($"{t.FullName} is marked {fate} with no reason");
            if (fate == HotReload.Carried && !Implements(by ?? t, Carries))
                found.Add($"{t.FullName} is marked Carried, and {(by ?? t).Name} carries nothing (no ISaveCustom or IReloadParticipant)");
            if (fate == HotReload.Rebuilt && !Declares(by ?? t, Rebuilds) && !Implements(by ?? t, Carries))
                found.Add($"{t.FullName} is marked Rebuilt, and {(by ?? t).Name} rebuilds nothing (no OnLevelCarried, OnClientCarried, Resync, AttachCarried or carry)");
        }

        return found;
    }

    [Fact]
    public void Every_server_service_with_state_says_truly_what_a_hot_reload_does_with_it()
    {
        var found = Census(typeof(TF2.Descent.Server.Horde.HordeService).Assembly.GetTypes());

        Assert.True(found.Count == 0, string.Join("\n", found));
    }

    [Fact]
    public void Every_client_service_with_state_says_truly_what_a_hot_reload_does_with_it()
    {
        var found = Census(typeof(client::TF2.Descent.Client.Reload.ResyncOnReload).Assembly.GetTypes());

        Assert.True(found.Count == 0, string.Join("\n", found));
    }

    [Fact]
    public void The_census_sees_services_in_both_assemblies()
    {
        // The stimulus reaches the subject: each side has services with state, and marks.
        foreach (var asm in new[] { typeof(TF2.Descent.Server.Horde.HordeService).Assembly, typeof(client::TF2.Descent.Client.Reload.ResyncOnReload).Assembly })
        {
            var services = asm.GetTypes().Where(IsService).ToHashSet();
            Assert.True(services.Count(t => StateOf(t, services).Count > 0) >= 20, asm.GetName().Name);
            Assert.True(services.Count(t => t.GetCustomAttributesData().Any(a => a.AttributeType.Name == nameof(HotReloadAttribute))) >= 20, asm.GetName().Name);
        }
    }

    //-------------------------------------------------------------------------
    // The census can fail: planted services
    //-------------------------------------------------------------------------

    [SideService(Side.Server)]
    private sealed class Unmarked
    {
        private int _count;
        public int Count => _count++;
    }

    [SideService(Side.Server)]
    [HotReload(HotReload.Carried, "a fact's plant")]
    private sealed class CarriesNothing
    {
        private readonly List<int> _rows = [];
        public int Rows => _rows.Count;
    }

    [SideService(Side.Server)]
    [HotReload(HotReload.Rebuilt, "a fact's plant")]
    private sealed class RebuiltByNothing
    {
        private readonly List<int> _rows = [];
        public int Rows => _rows.Count;
    }

    [SideService(Side.Server)]
    [HotReload(HotReload.Transient, "")]
    private sealed class NoReason
    {
        private int _n;
        public int N => _n++;
    }

    [SideService(Side.Server)]
    private sealed class OnlyDependencies(ILog log, Unmarked other)
    {
        public void Say() => log.Msg(other.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [SideService(Side.Server)]
    [HotReload(HotReload.Carried, "a fact's plant: carried as it should be")]
    private sealed class TrulyCarried : ISaveCustom
    {
        private int _n;
        public void OnSave(ISaveWriter writer) => writer.Write("n", _n);
        public void OnRestore(ISaveReader reader) => _n = reader.ReadInt("n");
    }

    [Fact]
    public void An_unmarked_service_with_state_and_each_untrue_mark_is_found_and_a_true_one_is_not()
    {
        var found = Census([typeof(Unmarked), typeof(CarriesNothing), typeof(RebuiltByNothing), typeof(NoReason), typeof(OnlyDependencies), typeof(TrulyCarried)]);

        Assert.Contains(found, f => f.Contains(nameof(Unmarked) + " holds state (_count)"));
        Assert.Contains(found, f => f.Contains(nameof(CarriesNothing) + " is marked Carried"));
        Assert.Contains(found, f => f.Contains(nameof(RebuiltByNothing) + " is marked Rebuilt"));
        Assert.Contains(found, f => f.Contains(nameof(NoReason) + " is marked Transient with no reason"));
        Assert.DoesNotContain(found, f => f.Contains(nameof(OnlyDependencies)));
        Assert.DoesNotContain(found, f => f.Contains(nameof(TrulyCarried)));
        Assert.Equal(4, found.Count);
    }
}
