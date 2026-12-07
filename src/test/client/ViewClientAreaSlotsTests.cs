using SourceSharp.Abi;

using Xunit;

namespace SourceSharp.Tests;

/// <summary>
/// The view forwarder table's slot count, as the bind check reads it: a library
/// serving fewer slots than the struct reads is refused, so the count is the
/// ABI's own fact. 31 since the screen-overlay pair: the condition arms set the
/// full-screen material by name and read the standing one's name back
/// (ScreenOverlaySet, ScreenOverlayGet), after the hull trace against named
/// entities. 33 since the prediction's entity clip (ClientSolidEntities,
/// ClientClipHullToEntities). 37 since the Descent item tooltip's model view
/// (ItemViewQueue, ItemViewBounds, ItemViewStats); 39 since the inventory's
/// character view (CharacterViewQueue, CharacterViewStats).
/// </summary>
public class ViewClientAreaSlotsTests
{
    [Fact]
    public void TheViewClientTableCarriesTheEntityClipSlots()
        => Assert.Equal(39, Forwarders.SlotCount<ShimViewClientFwd>());   // 33 + Descent P6's ReadViewTarget + the item view's three + the character view's two
}
