using System.Runtime.InteropServices;

using SourceSharp.Abi;
using Xunit;

namespace SourceSharp.Tests;

/// <summary>
/// ItemViewSetup is laid out as SourceSharpItemViewSetup: shell_view_targets.cpp's
/// COMPILE_TIME_ASSERTs hold the same numbers from the native side.
/// </summary>
public class ItemViewSetupLayoutTests
{
    [Fact]
    public void The_setup_is_laid_out_as_the_native_struct()
    {
        Assert.Equal(216, Marshal.SizeOf<ItemViewSetup>());
        Assert.Equal(48, (int)Marshal.OffsetOf<ItemViewSetup>(nameof(ItemViewSetup.Fov)));
        Assert.Equal(60, (int)Marshal.OffsetOf<ItemViewSetup>(nameof(ItemViewSetup.Ambient)));
        Assert.Equal(132, (int)Marshal.OffsetOf<ItemViewSetup>(nameof(ItemViewSetup.LightDirection0)));
        Assert.Equal(156, (int)Marshal.OffsetOf<ItemViewSetup>(nameof(ItemViewSetup.LightColor0)));
        Assert.Equal(180, (int)Marshal.OffsetOf<ItemViewSetup>(nameof(ItemViewSetup.ClearR)));
        Assert.Equal(196, (int)Marshal.OffsetOf<ItemViewSetup>(nameof(ItemViewSetup.Width)));
        Assert.Equal(212, (int)Marshal.OffsetOf<ItemViewSetup>(nameof(ItemViewSetup.LightCount)));
    }
}
