using SourceSharp.Client.Ui;
using SourceSharp.Client.Ui.Toolkit;

namespace TF2.Descent.Client.Ui.Parts;

/// <summary>
/// The hovered item's model turning in the engine's view (<see cref="IDescentItemPreview"/>):
/// a square plate at the top of a tooltip, the engine's surface filling it. The surface is
/// square (the model turns, so it is framed by its bounding sphere); with none drawn yet, or
/// for an item with no model, nothing draws and the tooltip keeps its own height.
/// </summary>
public sealed class ItemModelViewport : UiPanel
{
    /// <summary>The view's side, du.</summary>
    public const float SideDu = 128;

    /// <summary>The side on a screen shorter than <see cref="CompactBelowDu"/> (a large UI scale): the
    /// last resort that keeps the longest tooltip (about 520 du with the full view) on screen.</summary>
    public const float CompactSideDu = 64;

    /// <summary>The screen height, du, under which the view takes <see cref="CompactSideDu"/>.</summary>
    public const float CompactBelowDu = 640;

    /// <summary>The tooltip's inner width: its 300 du less the padding (the unidentified caption's wrap).</summary>
    public const float InnerDu = 268;

    private readonly IDescentItemPreview _preview;

    public ItemModelViewport(IDescentItemPreview preview) => _preview = preview;

    public override void Describe(ref UiFrame ui)
    {
        if (!_preview.Showing || !_preview.HasView)
            return;
        float side = UiScale.DesignHeight(ui.Screen) < CompactBelowDu ? CompactSideDu : SideDu;
        using (ui.Column(Space.None, Align.Centre).Width(Size.Du(InnerDu)).Fill(Tone.Surface).Round(Radius.M).Pad(Space.XS, Space.XS))
            ui.Texture(_preview.ViewTexture, Size.Du(side), Size.Du(side)).Name("item view");
    }
}

/// <summary>
/// What equipping the hovered item would do to the hero's own sheet (<see cref="IDescentItemPreview"/>):
/// under a divider and its caption, one row per number that moves, its name at the left and
/// "now → after" at the right, the after green when better and red when worse; the rules'
/// refusal instead when the item cannot be equipped; a muted line while the server works it
/// out. Nothing for an item that asks no preview (an equipped one, a potion).
/// </summary>
public sealed class StatChanges : UiPanel
{
    private readonly IDescentItemPreview _preview;

    public StatChanges(IDescentItemPreview preview) => _preview = preview;

    public override void Describe(ref UiFrame ui)
    {
        if (!_preview.Showing)
            return;
        bool refused = _preview.RefusalToken.Length > 0;
        if (!refused && !_preview.Waiting && _preview.DeltaCount == 0)
            return;
        using (ui.Column(Space.XS, Align.Stretch).Width(Size.Du(ItemModelViewport.InnerDu)))
        {
            ui.Divider();
            ui.Text(_preview.Removing ? "#Descent_Tip_If_Removed" : "#Descent_Tip_If_Equipped", Text.Caption, Tone.TextMuted).Elide();
            if (refused)
            {
                ui.Text(_preview.RefusalToken, Text.Caption, Tone.Danger).Wrap(268).Elide();
                return;
            }
            if (_preview.Waiting)
            {
                ui.Text("#Descent_Tip_Preview_Waiting", Text.Caption, Tone.TextMuted).Elide();
                return;
            }
            for (int i = 0; i < _preview.DeltaCount; i++)
            {
                var d = _preview.Delta(i);
                using (ui.Row(Space.XS, Align.Centre).Width(Size.Fill).Key(i))
                {
                    ui.Text(d.NameToken, Text.Body).Elide().Width(Size.Fill);
                    ui.Data(d.Before, Text.Body, Tone.TextMuted);
                    ui.Text("#Descent_Tip_Arrow", Text.Body, Tone.TextMuted);
                    ui.Data(d.After, Text.Body).Color(d.Better ? (UiPaint)Tone.Positive : DescentPaints.Lowered);
                }
            }
        }
    }
}
