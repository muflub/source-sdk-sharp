using System.Security.Cryptography;

using SourceSharp.Abi;
using SourceSharp.Client;
using SourceSharp.Client.Interop;
using TF2.Descent.Shared;

namespace TF2.Descent.Client.Portal;

/// <summary>
/// The town portals' views on this client (the death plan's M5): each exit pad's cubemap of the
/// teleporter's place, as a <c>WindowImposter</c> material the pad draws its portal face with.
/// <list type="bullet">
/// <item><b>The files</b>: a view is written as a cube VTF (and the HDR one, <c>.hdr.vtf</c>)
/// and its VMT under the mod's
/// <c>download/materials/</c> (<see cref="Folder"/>), on the GAME path the town's download path
/// mounts, and found by name as any material. The name carries the faces' hash, so a new view of
/// the same portal is a new material: the material system keeps a texture it loaded under its
/// name, and would show the old one.</item>
/// <item><b>Its life</b>: a view belongs to this map's pad numbers (the server's record number,
/// <see cref="Shared.PortalNetState.Portal"/>), so the map's end forgets them and releases the
/// materials; the next map's start deletes the files the last one left.</item>
/// </list>
/// </summary>
public interface IPortalViews
{
    /// <summary>The material portal <paramref name="portal"/>'s pad draws its face with; 0 while it has no view.</summary>
    int MaterialOf(int portal);

    /// <summary>
    /// Shows <paramref name="faces"/> (six RGB888 faces of <see cref="PortalViewCubemap.Side"/>,
    /// in <see cref="PortalViewCubemap.FaceAngles"/> order) on portal <paramref name="portal"/>'s
    /// pad, in place of any view it had. False when the files cannot be written or the material
    /// is not found.
    /// </summary>
    bool Show(int portal, ReadOnlySpan<byte> faces);

    /// <summary>The portals with a view, and each one's material name.</summary>
    IReadOnlyDictionary<int, string> Names { get; }
}

[HotReload(HotReload.Transient, "a portal's picture is captured again when next asked")]
[SideService(Side.Client, As = [typeof(IPortalViews)])]
public sealed class PortalViews(IModInfo mod, IFxRender fx, ILog log) : IPortalViews, IClientLevelHook, IOrderedHook
{
    /// <summary>The views' folder under <c>materials/</c>, and the material names' prefix.</summary>
    public const string Folder = "descent/portalview";

    /// <summary>After the level downloads (10), past the core's level hooks.</summary>
    public int HookOrder => 20;

    private readonly Dictionary<int, (string Name, int Material)> _views = [];
    private readonly Dictionary<int, string> _names = [];

    public IReadOnlyDictionary<int, string> Names => _names;

    /// <summary>Where the views' files are written.</summary>
    public string Directory => Path.Combine(mod.GameDir, "download", "materials", Folder);

    public int MaterialOf(int portal) => _views.TryGetValue(portal, out var v) ? v.Material : 0;

    public bool Show(int portal, ReadOnlySpan<byte> faces)
    {
        if (faces.Length != PortalViewCubemap.Faces * PortalViewCubemap.FaceBytes)
            return false;

        string name = NameOf(portal, faces);
        if (_views.TryGetValue(portal, out var held) && held.Name == name)
            return true;

        try
        {
            System.IO.Directory.CreateDirectory(Directory);
            string stem = Path.Combine(Directory, Path.GetFileName(name));
            File.WriteAllBytes(stem + ".vtf", PortalViewCubemap.Encode(faces));
            File.WriteAllBytes(stem + ".hdr.vtf", PortalViewCubemap.Encode(faces, hdr: true));
            File.WriteAllText(stem + ".vmt", Vmt(name));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.Warning($"[TF2Descent/PortalView] portal {portal}: could not write its view: {e.Message}\n");
            return false;
        }

        int material = fx.MaterialFind(name);
        if (material == 0)
        {
            log.Warning($"[TF2Descent/PortalView] portal {portal}: no material {name}\n");
            return false;
        }

        Forget(portal);
        _views[portal] = (name, material);
        _names[portal] = name;
        log.Msg($"[TF2Descent/PortalView] portal {portal} shows {name}\n");
        return true;
    }

    /// <summary>The material name of a view: the folder, the portal and the faces' hash.</summary>
    public static string NameOf(int portal, ReadOnlySpan<byte> faces)
    {
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(faces, hash);
        return $"{Folder}/p{portal}_{Convert.ToHexStringLower(hash[..6])}";
    }

    /// <summary>The material: stock's WindowImposter over the cube.</summary>
    public static string Vmt(string name) => $"\"WindowImposter\"\n{{\n\t\"$envmap\" \"{name}\"\n}}\n";

    public void OnLevelInit(string mapName)
    {
        try
        {
            if (!System.IO.Directory.Exists(Directory))
                return;
            foreach (string file in System.IO.Directory.EnumerateFiles(Directory))
            {
                string ext = Path.GetExtension(file);
                if (ext is ".vtf" or ".vmt")
                    File.Delete(file);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.Warning($"[TF2Descent/PortalView] could not clear {Directory}: {e.Message}\n");
        }
    }

    public void OnLevelShutdown()
    {
        foreach (int portal in _views.Keys.ToList())
            Forget(portal);
    }

    private void Forget(int portal)
    {
        if (!_views.Remove(portal, out var v))
            return;
        _names.Remove(portal);
        if (v.Material != 0)
            fx.MaterialRelease(v.Material);
    }
}
