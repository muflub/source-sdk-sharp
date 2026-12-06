"""A dedicated game's two installs, named to source# so it never asks the Steam client for them.

    python3 tools/steam_installs.py --shell --mod <id>   export lines for `make dedicated` (eval'd before the launch)
    python3 tools/steam_installs.py --self-test

source# finds the engine directory (-engine / SOURCESHARP_ENGINE_DIR) and, for a role whose executable comes from
another app, that app's install (-exedir / SOURCESHARP_EXE_DIR) through SteamAPI_Init unless they are named. A
dedicated role's are app `appid`'s and app `exe_appid`'s (game/mods.yaml's engine.dedicated: 244310's install is the
engine directory, srcds_linux64 comes from 243750's). This reads both from the Steam libraries on disk
(libraryfolders.vdf, then each library's appmanifest_<app>.acf installdir), never from the Steam client, so a dedicated
game started with Steam stopped or unreachable boots (srcds then runs with its game server off). A variable the caller
already set is kept; one that cannot be found is left out, and source# asks Steam as before. A listen game is never
given them: its hl2_linux64 calls SteamAPI_Init itself.

Used by tools/ai-scenario's dedicated games (and through it tools/ai-tf-class) and by `make dedicated` (which
tools/local-hosted starts). tools/live-gate and tools/tf2-gate start listen games only.
"""

import os
import re
import shlex
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
MODS_YAML = os.path.join(ROOT, "game", "mods.yaml")
STEAM_LIBRARY_LISTS = (".steam/steam/steamapps/libraryfolders.vdf", ".local/share/Steam/steamapps/libraryfolders.vdf")
VARIABLES = ("SOURCESHARP_ENGINE_DIR", "SOURCESHARP_EXE_DIR")


def steam_app_dir(home, app):
    """App APP's install directory, read from the Steam libraries' files on disk (libraryfolders.vdf, then the library's
    appmanifest_APP.acf installdir), never from the Steam client; None if no library has it installed."""
    for vdf in STEAM_LIBRARY_LISTS:
        try:
            lines = open(os.path.join(home, vdf), errors="replace").read().splitlines()
        except OSError:
            continue
        for line in lines:
            bits = line.strip().split('"')
            if len(bits) < 4 or bits[1] != "path":
                continue
            apps = os.path.join(bits[3], "steamapps")
            try:
                manifest = open(os.path.join(apps, "appmanifest_%d.acf" % app), errors="replace").read()
            except OSError:
                continue
            found = re.search(r'^\s*"installdir"\s+"([^"]+)"', manifest, re.M)
            if found and os.path.isdir(os.path.join(apps, "common", found.group(1))):
                return os.path.join(apps, "common", found.group(1))
    return None


def dedicated_role_apps(mods_yaml=MODS_YAML, mod=None):
    """(appid, exe_appid) of a mod's engine.dedicated, its keys over the defaults' key by key as mods.yaml merges them
    (exe_appid defaults to appid); None when the file, the mod or the role's appid is missing."""
    import yaml
    try:
        with open(mods_yaml) as f:
            config = yaml.safe_load(f) or {}
    except OSError:
        return None
    role = dict(((config.get("defaults") or {}).get("engine") or {}).get("dedicated") or {})
    if mod is not None:
        mods = config.get("mods") or {}
        if mod not in mods:
            return None
        role.update(((mods[mod] or {}).get("engine") or {}).get("dedicated") or {})
    if "appid" not in role:
        return None
    return (int(role["appid"]), int(role.get("exe_appid", role["appid"])))


def dedicated_installs(environ, home, apps):
    """The variables that name a dedicated game's two installs (apps: dedicated_role_apps) to source#: those already
    set are kept, the rest are read from the Steam libraries on disk, and one that cannot be found is left out."""
    found = {}
    if apps is None:
        return {var: environ[var] for var in VARIABLES if environ.get(var)}
    for var, app in zip(VARIABLES, apps):
        d = environ.get(var) or steam_app_dir(home, app)
        if d:
            found[var] = d
    return found


def shell_exports(installs):
    """`export VAR=value` lines for a shell to eval, each value quoted."""
    return "".join("export %s=%s\n" % (var, shlex.quote(installs[var])) for var in VARIABLES if var in installs)


def self_test():
    import tempfile
    fails = []

    def check(ok, what):
        print("%s %s" % ("ok  " if ok else "FAIL", what))
        if not ok:
            fails.append(what)

    with tempfile.TemporaryDirectory() as home:
        apps = (244310, 243750)
        check(dedicated_installs({}, home, apps) == {}, "with no Steam library on disk no install is named, so source# asks Steam as before")
        lib = os.path.join(home, "lib")
        os.makedirs(os.path.join(home, ".steam/steam/steamapps"))
        with open(os.path.join(home, STEAM_LIBRARY_LISTS[0]), "w") as f:
            f.write('"libraryfolders"\n{\n\t"0"\n\t{\n\t\t"path"\t\t"/nowhere"\n\t}\n\t"1"\n\t{\n\t\t"path"\t\t"%s"\n\t}\n}\n' % lib)
        for app, name in ((244310, "Ded Server"), (243750, "MP Base")):
            os.makedirs(os.path.join(lib, "steamapps", "common", name))
            with open(os.path.join(lib, "steamapps", "appmanifest_%d.acf" % app), "w") as f:
                f.write('"AppState"\n{\n\t"appid"\t\t"%d"\n\t"installdir"\t\t"%s"\n}\n' % (app, name))
        common = os.path.join(lib, "steamapps", "common")
        named = dedicated_installs({}, home, apps)
        check(named == {"SOURCESHARP_ENGINE_DIR": os.path.join(common, "Ded Server"), "SOURCESHARP_EXE_DIR": os.path.join(common, "MP Base")},
              "a dedicated game's engine and executable installs are read from the library's manifests: %r" % (named,))
        kept = dedicated_installs({"SOURCESHARP_ENGINE_DIR": "/mine"}, home, apps)
        check(kept == {"SOURCESHARP_ENGINE_DIR": "/mine", "SOURCESHARP_EXE_DIR": os.path.join(common, "MP Base")},
              "an install the caller named is kept: %r" % (kept,))
        check(dedicated_installs({"SOURCESHARP_EXE_DIR": "/x"}, home, None) == {"SOURCESHARP_EXE_DIR": "/x"},
              "with no role to read, only what the caller named is named")
        exports = shell_exports(named)
        check(exports == "export SOURCESHARP_ENGINE_DIR='%s'\nexport SOURCESHARP_EXE_DIR='%s'\n" % (
            os.path.join(common, "Ded Server"), os.path.join(common, "MP Base")),
              "the export lines quote a path with spaces: %r" % exports)
        os.rmdir(os.path.join(common, "MP Base"))
        check(dedicated_installs({}, home, apps) == {"SOURCESHARP_ENGINE_DIR": os.path.join(common, "Ded Server")},
              "a manifest whose directory is gone names nothing for that app")
        yml = os.path.join(home, "mods.yaml")
        with open(yml, "w") as f:
            f.write("defaults:\n  engine:\n    dedicated:\n      appid: 1\n      exe_appid: 2\n"
                    "mods:\n  a: {}\n  b:\n    engine:\n      dedicated:\n        appid: 3\n  c:\n    engine:\n      dedicated:\n        exe_appid: 4\n"
                    "  bare:\n")
        check([dedicated_role_apps(yml, m) for m in (None, "a", "b", "c", "bare", "nope")] == [(1, 2), (1, 2), (3, 2), (1, 4), (1, 2), None],
              "a mod's dedicated role merges over the defaults key by key, a bare `id:` mod takes the defaults; an unknown mod has none")
    check(dedicated_role_apps(MODS_YAML, "tf2") == (244310, 243750), "the tf2 mod's dedicated role in game/mods.yaml is 244310 over 243750")
    check(dedicated_role_apps(os.path.join(ROOT, "game", "no-such-mods.yaml")) is None, "a missing mods.yaml is no answer")

    # make dedicated runs its launch after this module's export lines, so a dedicated game started by hand (or by
    # tools/local-hosted) is handed the installs too.
    sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
    import local_launch
    with open(os.path.join(ROOT, "Makefile")) as f:
        makefile = f.read()
    launches = local_launch.recipe_launches(makefile, "dedicated")
    check(len(launches) == 1 and "steam_installs.py --shell --mod $(DEDICATED_MOD)" in launches[0]
          and launches[0].index("steam_installs.py") < launches[0].index("$(LAUNCH)"),
          "make dedicated evals this module's export lines for its mod before it launches: %r" % (launches,))
    print("steam_installs self-test: %d checks failed" % len(fails))
    return 1 if fails else 0


def main(argv):
    if argv == ["--self-test"]:
        return self_test()
    if len(argv) == 3 and argv[0] == "--shell" and argv[1] == "--mod":
        sys.stdout.write(shell_exports(dedicated_installs(os.environ, os.path.expanduser("~"), dedicated_role_apps(MODS_YAML, argv[2]))))
        return 0
    sys.stderr.write(__doc__)
    return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
