using SourceSharp.Abi;

namespace SourceSharp.Client.Interop;

/// <summary>The real targets, over the slots.</summary>
internal sealed unsafe class ClientViewTargets(IViewClientArea viewClient) : IViewTargets
{
    public bool Render(int target, in ViewTargetSetup setup)
    {
        var copy = setup;
        return viewClient.RenderViewToTarget(target, &copy) != 0;
    }

    public bool Info(int target, out ViewTargetInfo info)
    {
        int* out4 = stackalloc int[4];
        if (viewClient.ViewTargetInfo(target, out4) == 0)
        {
            info = default;
            return false;
        }
        info = new ViewTargetInfo(out4[0], out4[1], out4[2], out4[3]);
        return true;
    }

    public bool Read(int target, int width, int height, Span<byte> rgb)
    {
        fixed (byte* p = rgb)
            return viewClient.ReadViewTarget(target, width, height, p, rgb.Length) != 0;
    }
}

/// <summary>The real item views, over the slots.</summary>
internal sealed unsafe class ClientItemViewTargets(IViewClientArea viewClient) : IItemViewTargets
{
    public bool Draw(int target, string model, in ItemViewSetup setup)
    {
        var copy = setup;
        ReadOnlySpan<byte> name = Vtable.Utf8(model, stackalloc byte[260]);
        fixed (byte* p = name)
            return viewClient.ItemViewQueue(target, p, &copy) != 0;
    }

    public bool Bounds(string model, out Float3 mins, out Float3 maxs)
    {
        mins = maxs = default;
        ReadOnlySpan<byte> name = Vtable.Utf8(model, stackalloc byte[260]);
        float* out6 = stackalloc float[6];
        fixed (byte* p = name)
        {
            if (viewClient.ItemViewBounds(p, out6) == 0)
                return false;
        }
        mins = new Float3(out6[0], out6[1], out6[2]);
        maxs = new Float3(out6[3], out6[4], out6[5]);
        return true;
    }

    public ItemViewStats Stats()
    {
        int* out4 = stackalloc int[4];
        return viewClient.ItemViewStats(out4) == 0 ? default : new ItemViewStats(out4[0], out4[1], out4[2], out4[3]);
    }
}

/// <summary>The real character views, over the slots.</summary>
internal sealed unsafe class ClientCharacterViewTargets(IViewClientArea viewClient) : ICharacterViewTargets
{
    public bool Draw(int target, in ItemViewSetup setup, ReadOnlySpan<CharacterViewPart> parts, ReadOnlySpan<byte> names,
                     ReadOnlySpan<float> bones)
    {
        var copy = setup;
        fixed (CharacterViewPart* p = parts)
        fixed (byte* n = names)
        fixed (float* b = bones)
            return viewClient.CharacterViewQueue(target, &copy, p, parts.Length, n, names.Length, b, bones.Length) != 0;
    }

    public ItemViewStats Stats()
    {
        int* out4 = stackalloc int[4];
        return viewClient.CharacterViewStats(out4) == 0 ? default : new ItemViewStats(out4[0], out4[1], out4[2], out4[3]);
    }
}
