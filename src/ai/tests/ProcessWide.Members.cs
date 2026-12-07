using SourceSharp.Ai.Tests.Chat;
using SourceSharp.Ai.Tests.Inspect;

namespace SourceSharp.Tests;

/// <summary>The AI tests' members of <see cref="ProcessWide"/>.</summary>
public sealed partial class ProcessWide
{
    private static partial Dictionary<Type, string> Rows() => new()
    {
        [typeof(ChatUnloadTests)] = Unload,
        [typeof(AiJsonTests)]     = Unload,
    };
}
