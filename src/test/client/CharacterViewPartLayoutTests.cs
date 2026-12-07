using System.Runtime.InteropServices;

using SourceSharp.Abi;
using Xunit;

namespace SourceSharp.Tests;

/// <summary>
/// CharacterViewPart is laid out as SourceSharpCharacterViewPart: shell_view_targets.cpp's
/// COMPILE_TIME_ASSERTs hold the same numbers from the native side.
/// </summary>
public class CharacterViewPartLayoutTests
{
    [Fact]
    public void The_part_is_laid_out_as_the_native_struct()
    {
        Assert.Equal(20, Marshal.SizeOf<CharacterViewPart>());
        Assert.Equal(0, (int)Marshal.OffsetOf<CharacterViewPart>(nameof(CharacterViewPart.NameOffset)));
        Assert.Equal(12, (int)Marshal.OffsetOf<CharacterViewPart>(nameof(CharacterViewPart.FirstBone)));
        Assert.Equal(16, (int)Marshal.OffsetOf<CharacterViewPart>(nameof(CharacterViewPart.BoneCount)));
    }
}
