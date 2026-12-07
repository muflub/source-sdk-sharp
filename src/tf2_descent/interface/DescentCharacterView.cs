namespace TF2.Descent.Client.Ui;

/// <summary>
/// The hero as he looks, in the engine's view (the inventory's character view, the user's ask of
/// 2026-12-06): his class's model in his team's skin, his weapon in hand and his cosmetics on,
/// running and firing as he turns. Asking draws: a frame that asks queues one view of it at the
/// width over height the panel asks for, and a frame nobody asks draws nothing. The answer is the
/// backend's texture id (0 until a frame of it has been drawn, and while there is no hero) and how
/// much of that texture the view fills (<paramref name="u"/>, <paramref name="v"/>: 0..1 of its
/// width and height, from its top left).
/// </summary>
public interface IDescentCharacterView
{
    int ViewTexture(float aspect, out float u, out float v);
}
