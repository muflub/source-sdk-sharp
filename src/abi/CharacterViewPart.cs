using System.Runtime.InteropServices;

namespace SourceSharp.Abi;

/// <summary>
/// One model of a character view (the Descent inventory's hero, his weapon and his cosmetics),
/// posed by managed code. Mirrors <c>SourceSharpCharacterViewPart</c>; IShimViewClient's
/// <c>CharacterViewQueue</c> draws several together under one <see cref="ItemViewSetup"/>'s camera
/// and light, each with the bones the caller built.
/// </summary>
/// <remarks>
/// The name is the NUL-terminated UTF-8 at <see cref="NameOffset"/> in the call's names buffer;
/// the bones are <see cref="BoneCount"/> bone-to-world 3x4s (12 floats each, row-major) from bone
/// <see cref="FirstBone"/> of the call's bones buffer, one for every bone of the model.
/// </remarks>
[StructLayout(LayoutKind.Sequential)]
public struct CharacterViewPart
{
    public int NameOffset;
    public int Skin;
    public int Body;
    public int FirstBone;
    public int BoneCount;
}
