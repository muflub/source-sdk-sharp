using SourceSharp.Client.Ui;
using SourceSharp.Client.Ui.Toolkit;

namespace TF2.Descent.Client.Ui.Parts;

/// <summary>The character view's plate size, du: the doll's choice per arrangement.</summary>
public readonly record struct CharacterViewportProps(float WidthDu, float HeightDu);

/// <summary>
/// The hero as he looks, in the engine's view (<see cref="IDescentCharacterView"/>): a plate in the
/// doll's cell language (the raised surface, the line, the medium corner), the engine's surface
/// filling it at the plate's own aspect, so the turning hero is never squashed. The plate is the
/// waiting state: with no surface drawn yet, and with no hero, it stays empty.
/// </summary>
public sealed class CharacterViewport(IDescentCharacterView view) : UiPanel<CharacterViewportProps>
{
    public override void Describe(ref UiFrame ui, in CharacterViewportProps p)
    {
        using (ui.Box().Size(Size.Du(p.WidthDu), Size.Du(p.HeightDu)).Round(Radius.M)
                   .Fill(Tone.SurfaceRaised).Border(Tone.Line, 1).Clip())
        {
            int texture = view.ViewTexture(p.WidthDu / p.HeightDu, out float u, out float v);
            if (texture != 0)
                ui.Texture(texture, Size.Du(p.WidthDu), Size.Du(p.HeightDu), new UiRect(0, 0, u, v))
                  .At(UiAnchor.Centre).Name("character view");
        }
    }
}
