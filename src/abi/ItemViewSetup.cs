using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace SourceSharp.Abi;

/// <summary>
/// One model drawn alone into a view target, as managed code decides it (the Descent item
/// tooltip's turning view). Mirrors <c>SourceSharpItemViewSetup</c>; IShimViewClient's
/// <c>ItemViewQueue</c> queues one for the frame's render and the native executor draws the
/// model at rest through the studio renderer, adding nothing of its own.
/// </summary>
/// <remarks>
/// The ambient cube's faces are +x, -x, +y, -y, +z, -z, RGB each; each light shines along its
/// direction. Colours are linear, 0 to 1. Width and height are pixels of the target from its
/// top left; the executor refuses a size larger than the target.
/// </remarks>
[StructLayout(LayoutKind.Sequential)]
public struct ItemViewSetup
{
    public Float3 ModelOrigin;
    public Float3 ModelAngles;
    public Float3 CameraOrigin;
    public Float3 CameraAngles;

    /// <summary>Horizontal field of view, degrees.</summary>
    public float Fov;

    public float ZNear;
    public float ZFar;
    public AmbientCube Ambient;
    public Float3 LightDirection0;
    public Float3 LightDirection1;
    public Float3 LightColor0;
    public Float3 LightColor1;
    public float ClearR, ClearG, ClearB, ClearA;
    public int Width;
    public int Height;
    public int Skin;
    public int Body;

    /// <summary>How many of the two lights shine: 0 to 2.</summary>
    public int LightCount;
}

/// <summary>Three floats: a point, angles (pitch, yaw, roll), a direction or a colour.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct Float3(float x, float y, float z)
{
    public float X = x, Y = y, Z = z;
}

/// <summary>An ambient cube's six faces, +x -x +y -y +z -z, RGB each.</summary>
[InlineArray(6)]
public struct AmbientCube
{
    private Float3 _face;
}
