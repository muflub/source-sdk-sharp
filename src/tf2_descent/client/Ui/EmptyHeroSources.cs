using SourceSharp.Abi;
using SourceSharp.Client.Vgui;
using TF2.Descent.Client.Items;
using TF2.Descent.Shared;

namespace TF2.Descent.Client.Ui;

//=============================================================================
// What of the hero's own windows is still empty (plan_descent_logic UI3 made
// the sheet, the inventory and the skill tree live: HeroSources.cs): the
// spellbook (its scrolls and tomes are the belt package's), answering
// "nothing to show"; and the item inspect modal, live over the engine's item
// view (ItemModelView.cs). Never sample data.
//=============================================================================

/// <summary>A hover popup with nothing under the pointer: the shape the screens' hover sources share until UI3.</summary>
public abstract class InactiveHint : IDescentHintTip
{
    public bool Active => false;

    public string TitleToken => "";

    public string TitleData => "";

    public string SubtitleData => "";

    public int LineCount => 0;

    public string LineToken(int i) => "";

    public string LineData(int i) => "";

    public string LineGood(int i) => "";

    public bool LineGoodNegative(int i) => false;

    public string ValueToken(int i) => "";

    public string ValueData(int i) => "";

    public bool ValueGood(int i) => false;
}

/// <summary>The item the inspect modal shows, by the owner screen's key (<see cref="StashKeys.ItemAt"/>), and which view; -1: closed.</summary>
[HotReload(HotReload.Transient, "the screen's own state, built again from the caches as it draws; a reload closes nothing the core's windows keep")]
[SideService(Side.Client)]
public sealed class InspectSubject
{
    public int Key { get; set; } = int.MinValue;

    public bool Mounted { get; set; }
}

/// <summary>
/// The inspect modal (<see cref="IDescentInspect"/>): the item a slot's inspect button opened,
/// while it is still where it was; the weapon view is the engine's turning view of its model
/// (<see cref="IItemModelView"/>, Has false until a frame of it is drawn, and for an item with
/// no model). The mounted view is the hero with the item in his hand, or on him in its slot
/// (<see cref="IMountedViews"/>).
/// </summary>
[SideService(Side.Client, As = [typeof(IDescentInspect)])]
public sealed class InspectSource(InspectSubject subject, IItemViews items, ItemViewNames names, IItemModelView views,
                                  IHeroStates heroes, IPlayerNames players, IMountedViews mounted) : IDescentInspect
{
    private OwnerItemView? Subject => subject.Key == int.MinValue ? null : StashKeys.ItemAt(items, subject.Key);

    public bool Showing => Subject is not null;

    public DescentItemView? Item => Subject is { } s ? names.View(s) : null;

    public bool ShowsMounted => subject.Mounted;

    public bool HasWeaponSurface => WeaponTexture != 0;

    public int WeaponTexture => Subject is { } s ? views.Show(s.Base) : 0;

    public bool HasMountedSurface => MountedTexture != 0;

    /// <summary>The hero holding the item (a weapon in his hand, a worn item on him in its slot), square as the modal's plate is.</summary>
    public int MountedTexture => Subject is { } s ? mounted.Show(s.Base) : 0;

    public string CharacterName => heroes.Local() is { } h && players.TryGet(h.PlayerIndex, out var info) ? info.Name : "";
}

/// <summary>The inspect modal's buttons (<see cref="IDescentInspectActions"/>): a slot's button opens it on that item, the close and Esc close it, the tabs pick the view.</summary>
[SideService(Side.Client, As = [typeof(IDescentInspectActions)])]
public sealed class InspectActions(InspectSubject subject) : IDescentInspectActions
{
    public void OpenInspect(int slotOrCell)
    {
        subject.Key = slotOrCell;
        subject.Mounted = false;
    }

    public void Close() => subject.Key = int.MinValue;

    public void ShowMounted(bool mounted) => subject.Mounted = mounted;
}

/// <summary>The spellbook (<see cref="IDescentSpells"/>), empty. Live with the hero's spell ranks and scrolls (UI3 over HE8, RU6).</summary>
[SideService(Side.Client, As = [typeof(IDescentSpells)])]
public sealed class SpellsSource : IDescentSpells
{
    public int SpellCount => 0;

    public DescentSpell Spell(int i) => default;
}

/// <summary>The spellbook's pointer report (<see cref="IDescentSpellActions"/>): nothing follows it.</summary>
[SideService(Side.Client, As = [typeof(IDescentSpellActions)])]
public sealed class SpellActions : IDescentSpellActions
{
    public void Hover(int index) { }
}

/// <summary>The spellbook's hover hint (<see cref="IDescentSpellHover"/>): nothing hovered.</summary>
[SideService(Side.Client, As = [typeof(IDescentSpellHover)])]
public sealed class SpellHoverSource : InactiveHint, IDescentSpellHover
{
    public int HoveredSpell => -1;
}
