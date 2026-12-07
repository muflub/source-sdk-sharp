using SourceSharp.Client.Ui;
using SourceSharp.Client.Ui.Toolkit;

namespace TF2.Descent.Client.Ui.Screens;

// The samples' item pictures (plan_descent_logic L31): each sample item names
// the TF2 backpack material the client would resolve for it, and a run with no
// game files (the goldens, a plain `make ui-preview`) draws the picture's place
// through SampleItemArt; `make ui-preview MOD=tf2_descent` decodes the real art.

/// <summary>The backpack materials the samples' items draw (the client's <c>ItemIcons</c> answers, <c>_large</c> included).</summary>
public static class SampleArt
{
    public const string RocketLauncher = "backpack/weapons/w_models/w_rocketlauncher_large";
    public const string DirectHit = "backpack/weapons/c_models/c_directhit/c_directhit_large";
    public const string Shotgun = "backpack/weapons/w_models/w_shotgun_large";
    public const string Scattergun = "backpack/weapons/c_models/c_scattergun_large";
    public const string Minigun = "backpack/weapons/w_models/w_minigun_large";
    public const string Medigun = "backpack/weapons/c_models/c_medigun/c_medigun_large";
    public const string SniperRifle = "backpack/weapons/w_models/w_sniperrifle_large";
    public const string Flamethrower = "backpack/weapons/c_models/c_flamethrower/c_flamethrower_large";
    public const string FireAxe = "backpack/weapons/c_models/c_fireaxe_pyro/c_fireaxe_pyro_large";
    public const string Bat = "backpack/weapons/c_models/c_bat_large";
    public const string Bottle = "backpack/weapons/w_models/w_bottle_large";
    public const string Fists = "backpack/weapons/v_models/v_fist_heavy_large";
    public const string Wrench = "backpack/weapons/w_models/w_wrench_large";
    public const string Kukri = "backpack/weapons/w_models/w_machete_large";
    public const string Knife = "backpack/weapons/w_models/w_knife_large";
    public const string Revolver = "backpack/weapons/w_models/w_revolver_large";
    public const string Pistol = "backpack/weapons/c_models/c_pistol_large";
    public const string Smg = "backpack/weapons/w_models/w_smg_large";
    public const string Shovel = "backpack/weapons/w_models/w_shovel_large";
    public const string Sandvich = "backpack/weapons/c_models/c_sandwich/c_sandwich_large";
    public const string Bonk = "backpack/weapons/c_models/c_energy_drink/c_energy_drink_large";
    public const string Cap = "backpack/player/items/soldier/grenadier_softcap_large";
    public const string WarHelm = "backpack/player/items/soldier/soldier_viking_large";
    public const string Vest = "backpack/workshop/player/items/scout/jul13_scout_vestjacket/jul13_scout_vestjacket_large";
    public const string FlakJacket = "backpack/workshop/player/items/scout/cc_summer2015_flak_jack/cc_summer2015_flak_jack_large";
    public const string PlateCarrier = "backpack/workshop/player/items/medic/dec15_bunnyhoppers_ballistics_vest/dec15_bunnyhoppers_ballistics_vest_large";
    public const string Boots = "backpack/workshop/player/items/demo/demo_booties/demo_booties_large";
    public const string CombatBoots = "backpack/workshop/player/items/soldier/mantreads/mantreads_large";
    public const string Gunboats = "backpack/weapons/c_models/c_rocketboots_soldier_large";
    public const string DogTags = "backpack/crafting/tag_large";
    public const string LuckyCoin = "backpack/player/items/soldier/luckyshot_large";
    public const string Medal = "backpack/player/items/soldier/medal_large";
    public const string Tome = "backpack/player/items/all_class/hwn_spellbook_complete_large";
    public const string Dossier = "backpack/crafting/quest_folder_red_large";
    public const string Crate = "backpack/player/items/crafting/crate_large";

    /// <summary>The picture a sample item of <paramref name="name"/> draws, by the words in its name; "" for a name none fits (its cell draws the name).</summary>
    public static string Of(string name) => name switch
    {
        _ when Has(name, "Direct Hit") => DirectHit,
        _ when Has(name, "Rocket") || Has(name, "Launcher") || Has(name, "Blast Cannon") || Has(name, "Iron Bomber") => RocketLauncher,
        _ when Has(name, "Shotgun") || Has(name, "Reserve") || Has(name, "Third Degree") => Shotgun,
        _ when Has(name, "Scatter") || Has(name, "Force-A") || Has(name, "Shortstop") => Scattergun,
        _ when Has(name, "Minigun") => Minigun,
        _ when Has(name, "Medigun") || Has(name, "Medical") => Medigun,
        _ when Has(name, "Sniper") => SniperRifle,
        _ when Has(name, "Flamethrower") => Flamethrower,
        _ when Has(name, "Axe") => FireAxe,
        _ when Has(name, "Sandman") || name == "Bat" => Bat,
        _ when Has(name, "Bottle") => Bottle,
        _ when Has(name, "Fists") || Has(name, "Gauntlets") => Fists,
        _ when Has(name, "Wrench") || Has(name, "Crowbar") || Has(name, "Spanner") => Wrench,
        _ when Has(name, "Kukri") || Has(name, "Uchigatana") => Kukri,
        _ when Has(name, "Knife") || Has(name, "Spyball") => Knife,
        _ when Has(name, "Revolver") || Has(name, "Repeater") => Revolver,
        _ when Has(name, "USP") || Has(name, "Winger") => Pistol,
        _ when Has(name, "SMG") => Smg,
        _ when Has(name, "Equalizer") || Has(name, "Disciplinary") || Has(name, "Frying Pan") => Shovel,
        _ when Has(name, "Ham") || Has(name, "Health") || Has(name, "Sandvich") => Sandvich,
        _ when Has(name, "Mana") || Has(name, "Tonic") || Has(name, "Vial") || Has(name, "Flask") || Has(name, "Syrup")
               || Has(name, "Canteen") || Has(name, "Bonk! Shot") => Bonk,
        _ when Has(name, "Gunboats") || Has(name, "Bootstraps") => Gunboats,
        _ when Has(name, "Combat Boots") || Has(name, "Greaves") => CombatBoots,
        _ when Has(name, "Boots") => Boots,
        _ when Has(name, "Helm") || Has(name, "Hard Hat") => WarHelm,
        _ when Has(name, "Hat") || Has(name, "Cap") || Has(name, "Mask") || Has(name, "Goggles") => Cap,
        _ when Has(name, "Plate") || Has(name, "Body") => PlateCarrier,
        _ when Has(name, "Flak") => FlakJacket,
        _ when Has(name, "Vest") || Has(name, "Rig") => Vest,
        _ when Has(name, "Dog Tags") || Has(name, "Trinket") || Has(name, "Charm") => DogTags,
        _ when Has(name, "Coin") || Has(name, "Locket") || Has(name, "Bell") => LuckyCoin,
        _ when Has(name, "Medal") || Has(name, "Amulet") => Medal,
        _ when Has(name, "Tome") || Has(name, "Codex") || Has(name, "Grimoire") || Has(name, "Scroll") || Has(name, "Bookmark") => Tome,
        _ when Has(name, "Dossier") || Has(name, "Contract") => Dossier,
        _ when Has(name, "Crate") => Crate,
        _ => "",
    };

    private static bool Has(string name, string word) => name.Contains(word, StringComparison.Ordinal);

    /// <summary>Seeds the build's art with <see cref="SampleItemArt"/> when the run has none of its own (no game files).</summary>
    public static void Seed(UiSampleServices s) => s.HudArt ??= new SampleItemArt();

    /// <summary>The build's art, <see cref="Seed"/>ed first: what a part built by hand draws its pictures through.</summary>
    public static IUiTextureLibrary Library(UiSampleServices s)
    {
        Seed(s);
        return s.Create<IUiTextureLibrary>();
    }
}

/// <summary>
/// The pictures' places in a run with no game files: every backpack material binds a handle of
/// its own (a stable hash of its name in four digits, so a golden draws the same handle each run) and the size
/// of stock's large icons, which the preview draws as its marked texture; any other name binds
/// nothing, as the seedless library answers. Holds nothing.
/// </summary>
public sealed class SampleItemArt : IUiTextureLibrary
{
    /// <summary>The side of stock's <c>_large</c> backpack icons.</summary>
    public const int Side = 512;

    public int Find(string name) => Handle(name);

    public int Material(string name) => Handle(name);

    public UiTextureInfo? About(string name) => Handle(name) is var h and > 0 ? new UiTextureInfo(h, Side, Side, "DXT5") : null;

    public UiTextureIcon? Icon(string name) => null;

    private static int Handle(string name)
    {
        if (!name.StartsWith("backpack/", StringComparison.Ordinal))
            return 0;
        uint hash = 2166136261;
        foreach (char c in name)
            hash = (hash ^ c) * 16777619;
        // Four digits: the preview stamps the handle in its marked texture's corner.
        return 1000 + (int)(hash % 9000);
    }
}
