using SourceSharp.Client.Ui;
using SourceSharp.Client.Ui.Toolkit;

namespace TF2.Descent.Client.Ui.Parts;

/// <summary>
/// The skill tooltip (the user's ask of 2026-12-06: "this should say what the skill does or how
/// it improves the char"), one compact panel as the item tooltip is: the name and its rank, the
/// kind small, what it does in words, its own numbers at this rank and the next (mana, cooldown,
/// damage, the stats it grants: "Weapon damage %  +5 → +10"), the hero's sheet now and with
/// the next rank (green better, red worse), and why the next rank cannot be bought, small.
/// Every number is the host's view-model's (<see cref="IDescentSkillHover"/>); the parent places
/// it in an overlay at the pointer.
/// </summary>
public sealed class SkillTooltip(IDescentSkillHover hover) : UiPanel
{
    public override void Describe(ref UiFrame ui)
    {
        if (!hover.Active)
            return;
        using (ui.Box().Fill(Tone.Window).Border(Tone.Accent, 1).Round(Radius.M)
                 .Pad(Space.S, Space.M).Size(Size.Du(300), Size.Auto).Clip())
        using (ui.Column(Space.XS, Align.Start).Width(Size.Fill))
        {
            using (ui.Row(Space.S, Align.Centre).Width(Size.Fill))
            {
                ui.Text(hover.NameToken, Text.Heading).Elide().Width(Size.Fill);
                ui.Data(hover.RankData, Text.Caption, Tone.TextMuted);
            }
            ui.Text(hover.KindToken, Text.Caption, Tone.TextMuted).Elide();
            ui.Text(hover.DescriptionToken, Text.Body).Wrap(ItemModelViewport.InnerDu).Elide().Width(Size.Fill);

            // Its own numbers: this rank, and the next.
            if (hover.EffectCount > 0)
            {
                ui.Divider();
                ui.Text(hover.AtMaxRank ? "#Descent_SkillTip_AtMax" : "#Descent_SkillTip_Rank", Text.Caption, Tone.TextMuted).Elide();
                for (int i = 0; i < hover.EffectCount; i++)
                    Line(ref ui, i, hover.Effect(i), !hover.AtMaxRank);
            }

            // The hero with the next rank.
            if (!hover.AtMaxRank)
            {
                if (hover.Waiting)
                    ui.Text("#Descent_Tip_Preview_Waiting", Text.Caption, Tone.TextMuted).Elide();
                else if (hover.DeltaCount > 0)
                {
                    ui.Divider();
                    ui.Text("#Descent_SkillTip_If_Learned", Text.Caption, Tone.TextMuted).Elide();
                    for (int i = 0; i < hover.DeltaCount; i++)
                        Line(ref ui, 100 + i, hover.Delta(i), true);
                }
            }

            if (hover.WhyToken.Length > 0)
            {
                using (ui.Row(Space.XS, Align.Centre))
                {
                    ui.Text(hover.WhyToken, Text.Caption, Tone.TextMuted).Elide();
                    if (hover.WhyData.Length > 0)
                        ui.Data(hover.WhyData, Text.Caption, Tone.TextMuted);
                }
            }
        }
    }

    /// <summary>One line: its name at the left, the value now and (with <paramref name="next"/>) → the next, the next green when better, red when worse.</summary>
    private static void Line(ref UiFrame ui, int key, DescentStatDelta d, bool next)
    {
        using (ui.Row(Space.XS, Align.Centre).Width(Size.Fill).Key(key))
        {
            ui.Text(d.NameToken, Text.Body).Elide().Width(Size.Fill);
            bool moves = next && d.Before != d.After;
            ui.Data(d.Before, Text.Body, moves ? Tone.TextMuted : Tone.Text);
            if (moves)
            {
                ui.Text("#Descent_Tip_Arrow", Text.Body, Tone.TextMuted);
                ui.Data(d.After, Text.Body).Color(d.Better ? (UiPaint)Tone.Positive : DescentPaints.Lowered);
            }
        }
    }
}
