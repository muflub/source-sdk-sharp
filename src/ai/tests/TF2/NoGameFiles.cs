using SourceSharp.Abi;

namespace SourceSharp.Ai.Tests.TF2;

/// <summary>An engine with no game files: every read answers nothing (a TFBotGame built in a fact reads no map).</summary>
internal sealed class NoGameFiles : IEngineFiles
{
    public int GameFileSize(string path) => -1;

    public string? ReadGameFile(string path) => null;

    public byte[]? ReadGameFileBytes(string path) => null;

    public byte[]? ReadFileOnPath(string path, string pathId) => null;
}
