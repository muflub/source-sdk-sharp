//========= Copyright Valve Corporation, All rights reserved. ============//
//
// Inspired by and based on the Half-Life 2 Source SDK 2013 by Valve:
// https://github.com/ValveSoftware/source-sdk-2013
//
//=============================================================================//

using System.Buffers.Binary;

using SourceSharp.Abi;

namespace TF2.Descent.Client.Portal;

/// <summary>
/// A town portal's view as a cubemap (the death plan's M5): six square faces rendered at the
/// teleporter, written as the cube VTF stock's <c>WindowImposter</c> shader samples along the
/// view direction. Pure functions of the pixels.
/// <list type="bullet">
/// <item><b>The faces</b> are stock's <c>buildcubemaps</c> views (the engine's
/// <c>TakeCubemapSnapshot</c>): face i is the scene at pitch <c>angle0[i]</c> and yaw
/// <c>angle1[i]</c>, roll 0, a 90 degree square view, its pixels read top row first and stored
/// as read, in <c>CubeMapFaceIndex_t</c> order (right, left, back, front, up, down: +x, -x, +y,
/// -y, +z, -z). vtex then turns each face for the material system (the VTF library's
/// <c>FixCubeMapFacing</c>, from <c>CVTFTexture::PostProcess</c>), and so does
/// <see cref="Encode"/>.</item>
/// <item><b>The file</b> is what vtf.a's <c>CVTFTexture::Serialize</c> writes for an RGB888
/// cube with no mips: the 7.4 header with one resource (the image, right after the header),
/// then the seven faces of a 7.4 cube (the six and the low-end sphere map, which this leaves
/// black: no DX9 shader samples it).</item>
/// <item><b>Under HDR</b> the material system loads a cube by its name plus <c>.hdr</c>
/// (<c>CShaderSystem::LoadCubeMap</c>), so the view has an HDR file too: the same faces in
/// RGBA16161616F, as stock's HDR cubes are float (the map compile's default HDR cube): linear
/// (the faces are the screen's gamma-space colours) over <see cref="HdrEnvMapScale"/>. The
/// faces are tone-mapped already, and the town's exposure maps them again, so the scale is the
/// one that shows them as they were (measured in tf2_descent_town).</item>
/// </list>
/// </summary>
public static class PortalViewCubemap
{
    /// <summary>A face's side in pixels (the plan's 6 x 128²).</summary>
    public const int Side = 128;

    /// <summary>The faces rendered: <c>CUBEMAP_FACE_RIGHT</c> to <c>CUBEMAP_FACE_DOWN</c>.</summary>
    public const int Faces = 6;

    /// <summary>The faces a 7.4 cube file stores: the six and the sphere map (<c>CUBEMAP_FACE_COUNT</c>).</summary>
    public const int FileFaces = 7;

    /// <summary>The view each face is rendered with (90 degrees, square).</summary>
    public const float Fov = 90f;

    /// <summary>A face's RGB888 bytes.</summary>
    public const int FaceBytes = Side * Side * 3;

    private const int HeaderBytes = 80, ResourceBytes = 8;
    private const uint EnvMap = 0x4000, NoMip = 0x100, NoLod = 0x200;
    private const int ImageFormatRgb888 = 2, ImageFormatRgba16161616F = 24;
    private const uint LegacyResourceImage = 0x30;

    /// <summary>Stock's <c>angle0</c> (pitch) by face.</summary>
    private static ReadOnlySpan<float> FacePitch => [0f, 0f, 0f, 0f, -90f, 90f];

    /// <summary>Stock's <c>angle1</c> (yaw) by face.</summary>
    private static ReadOnlySpan<float> FaceYaw => [0f, 180f, 90f, 270f, 0f, 0f];

    /// <summary>The angles face <paramref name="face"/> (0-5) is rendered at.</summary>
    public static QAngle FaceAngles(int face)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(face);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(face, Faces);
        return new QAngle(FacePitch[face], FaceYaw[face], 0f);
    }

    /// <summary>The file's size for faces of <paramref name="side"/> pixels, LDR or HDR.</summary>
    public static int FileSize(int side = Side, bool hdr = false) => HeaderBytes + ResourceBytes + FileFaces * side * side * PixelBytes(hdr);

    /// <summary>Where face <paramref name="face"/>'s pixels start in the file.</summary>
    public static int FaceOffset(int face, int side = Side, bool hdr = false) => HeaderBytes + ResourceBytes + face * side * side * PixelBytes(hdr);

    /// <summary>
    /// What the HDR file's light is divided by. Integer HDR multiplies an env map by 16
    /// (<c>m_ToneMappingScale.z</c>) and then by the scene's exposure. Measured in
    /// tf2_descent_town (2026-12-05, mat_hdr_level 2, screenshots of a test cube against its
    /// texels): at 1 a face saturated, at 4 it showed at about 0.7 of its colour, so 2.
    /// </summary>
    public const float HdrEnvMapScale = 2f;

    /// <summary>A texel's bytes: RGB888, or RGBA16161616F under HDR.</summary>
    public static int PixelBytes(bool hdr) => hdr ? 8 : 3;

    /// <summary>The sRGB curve undone: a gamma-space byte as linear light.</summary>
    public static float Linear(byte c)
    {
        float v = c / 255f;
        return v <= 0.04045f ? v / 12.92f : MathF.Pow((v + 0.055f) / 1.055f, 2.4f);
    }

    /// <summary>
    /// The VTF of six RGB888 faces of <paramref name="side"/> pixels, face after face in
    /// <see cref="FaceAngles"/> order, each top row first: RGB888 as they are, or with
    /// <paramref name="hdr"/> the HDR file's linear RGBA16161616F (alpha 1).
    /// </summary>
    public static byte[] Encode(ReadOnlySpan<byte> faces, int side = Side, bool hdr = false)
    {
        // CVTFTexture::Init: a side of 1, 2 or a multiple of 4.
        if (side <= 0 || side > ushort.MaxValue || (side > 2 && (side & 3) != 0))
            throw new ArgumentOutOfRangeException(nameof(side), side, "a VTF side is 1, 2 or a multiple of 4");
        int faceBytes = side * side * 3;
        if (faces.Length != Faces * faceBytes)
            throw new ArgumentException($"six faces of {side}x{side} RGB888 are {Faces * faceBytes} bytes, not {faces.Length}", nameof(faces));

        var file = new byte[FileSize(side, hdr)];
        Span<byte> f = file;
        int headerSize = HeaderBytes + ResourceBytes;
        "VTF"u8.CopyTo(f);
        BinaryPrimitives.WriteInt32LittleEndian(f[4..], 7);
        BinaryPrimitives.WriteInt32LittleEndian(f[8..], 4);
        BinaryPrimitives.WriteInt32LittleEndian(f[12..], headerSize);
        BinaryPrimitives.WriteUInt16LittleEndian(f[16..], (ushort)side);
        BinaryPrimitives.WriteUInt16LittleEndian(f[18..], (ushort)side);
        BinaryPrimitives.WriteUInt32LittleEndian(f[20..], EnvMap | NoMip | NoLod);
        BinaryPrimitives.WriteUInt16LittleEndian(f[24..], 1);      // frames
        BinaryPrimitives.WriteUInt16LittleEndian(f[26..], 0);      // start frame
        BinaryPrimitives.WriteSingleLittleEndian(f[32..], 1f);     // reflectivity
        BinaryPrimitives.WriteSingleLittleEndian(f[36..], 1f);
        BinaryPrimitives.WriteSingleLittleEndian(f[40..], 1f);
        BinaryPrimitives.WriteSingleLittleEndian(f[48..], 1f);     // bump scale
        BinaryPrimitives.WriteInt32LittleEndian(f[52..], hdr ? ImageFormatRgba16161616F : ImageFormatRgb888);
        f[56] = 1;                                                 // mip levels
        BinaryPrimitives.WriteInt32LittleEndian(f[57..], -1);      // low-res format: none
        BinaryPrimitives.WriteUInt16LittleEndian(f[63..], 1);      // depth
        BinaryPrimitives.WriteUInt32LittleEndian(f[68..], 1);      // resources
        BinaryPrimitives.WriteUInt32LittleEndian(f[HeaderBytes..], LegacyResourceImage);
        BinaryPrimitives.WriteUInt32LittleEndian(f[(HeaderBytes + 4)..], (uint)headerSize);
        // The faces as the material system wants them: vtex turns each rendered face
        // (CVTFTexture::PostProcess's FixCubemapFaceOrientation) before writing the cube.
        byte[] turned = faces.ToArray();
        for (int face = 0; face < Faces; face++)
            FixFacing(turned.AsSpan(face * faceBytes, faceBytes), face, side);

        if (!hdr)
        {
            turned.CopyTo(f[headerSize..]);
            return file;
        }

        faces = turned;
        Span<byte> texels = f[headerSize..];
        ushort one = BitConverter.HalfToUInt16Bits((Half)1f);
        for (int i = 0, n = faces.Length / 3; i < n; i++)
        {
            Span<byte> t = texels.Slice(i * 8, 8);
            for (int c = 0; c < 3; c++)
                BinaryPrimitives.WriteUInt16LittleEndian(t[(c * 2)..], BitConverter.HalfToUInt16Bits((Half)(Linear(faces[i * 3 + c]) / HdrEnvMapScale)));
            BinaryPrimitives.WriteUInt16LittleEndian(t[6..], one);
        }
        return file;
    }

    /// <summary>
    /// The VTF library's <c>FixCubeMapFacing</c>: face <paramref name="face"/> turned in place as vtex turns
    /// a rendered face for the material system. Right and up: rotated left, then flipped top to
    /// bottom; left: rotated left, then flipped side to side; back: rotated half a turn, then
    /// flipped side to side; front: flipped side to side; down: flipped side to side, then rotated
    /// left.
    /// </summary>
    public static void FixFacing(Span<byte> image, int face, int side = Side)
    {
        switch (face)
        {
            case 0: // CUBEMAP_FACE_RIGHT
            case 4: // CUBEMAP_FACE_UP
                RotateLeft(image, side);
                FlipVertically(image, side);
                break;
            case 1: // CUBEMAP_FACE_LEFT
                RotateLeft(image, side);
                FlipHorizontally(image, side);
                break;
            case 2: // CUBEMAP_FACE_BACK
                RotateLeft(image, side);
                RotateLeft(image, side);
                FlipHorizontally(image, side);
                break;
            case 3: // CUBEMAP_FACE_FRONT
                FlipHorizontally(image, side);
                break;
            case 5: // CUBEMAP_FACE_DOWN
                FlipHorizontally(image, side);
                RotateLeft(image, side);
                break;
        }
    }

    /// <summary>The image library's <c>RotateImageLeft</c> on a square RGB888 image: texel (x, y) becomes texel (side-1-y, x)'s.</summary>
    public static void RotateLeft(Span<byte> image, int side)
    {
        byte[] src = image.ToArray();
        for (int y = 0; y < side; y++)
            for (int x = 0; x < side; x++)
                src.AsSpan(((side - 1 - y) + x * side) * 3, 3).CopyTo(image[((x + y * side) * 3)..]);
    }

    /// <summary><c>FlipImageVertically</c>: the rows in reverse order.</summary>
    public static void FlipVertically(Span<byte> image, int side)
    {
        int row = side * 3;
        Span<byte> tmp = stackalloc byte[row];
        for (int y = 0; y < side / 2; y++)
        {
            Span<byte> a = image.Slice(y * row, row), b = image.Slice((side - 1 - y) * row, row);
            a.CopyTo(tmp);
            b.CopyTo(a);
            tmp.CopyTo(b);
        }
    }

    /// <summary><c>FlipImageHorizontally</c>: each row's texels in reverse order.</summary>
    public static void FlipHorizontally(Span<byte> image, int side)
    {
        Span<byte> tmp = stackalloc byte[3];
        for (int y = 0; y < side; y++)
        {
            for (int x = 0; x < side / 2; x++)
            {
                Span<byte> a = image.Slice((x + y * side) * 3, 3), b = image.Slice((side - 1 - x + y * side) * 3, 3);
                a.CopyTo(tmp);
                b.CopyTo(a);
                tmp.CopyTo(b);
            }
        }
    }
}
