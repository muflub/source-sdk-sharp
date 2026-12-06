#!/usr/bin/env python3
"""Heals a build that failed on precompiled headers older than the system headers they were built over.

    tools/build/pch_heal.py --log FILE --tree DIR [--config debug|release]   exit 0: healed, retry the build once
                                                                             exit 1: not this failure, nothing touched
    tools/build/pch_heal.py --self-test

An apt upgrade that rewrites a system header (linux-libc-dev, libc6-dev) makes every older PCH fatal: clang refuses
it with "fatal error: file '/usr/include/stdio.h' has been modified since the precompiled header '...pch' was built"
and ninja never rebuilds it, because it does not track system headers. The daily gate stopped at its build step for
two weeks of nightly runs on exactly this (2026-11-22 to 2026-12-05). When FILE (the failed build's output) carries
that message, this deletes the *.pch files under DIR/farm/<config>/build* (every config with --config absent, and only
those trees), says how many, and exits 0; ninja then rebuilds each missing PCH. Anything else is a real failure: exit 1
and nothing deleted. Callers: tools/build/buildsourcesharp (every tree's `make debug` / `make release`) and
tools/daily-gate's build step, each retrying once.
"""

import glob
import os
import sys

MESSAGE = "has been modified since the precompiled header"


def stale_pch(text):
    """Whether a build's output failed on a PCH older than a header it was built over."""
    return MESSAGE in text


def pch_files(tree, config=None):
    """The *.pch files under TREE/farm/<config>/build* (every config when None): the only files heal removes. The
    tree is escaped for glob (a worktree path may hold [, * or ?), and a build directory is walked only when it is a
    real directory whose resolved path lies inside the tree's: a linked build, farm or farm/<config> is never walked
    at its target. os.walk follows no directory link, and a *.pch that is a link is removed as the link."""
    found = []
    inside = os.path.realpath(tree) + os.sep
    for build in sorted(glob.glob(os.path.join(glob.escape(tree), "farm", glob.escape(config) if config else "*", "build*"))):
        if os.path.isdir(build) and not os.path.islink(build) and os.path.realpath(build).startswith(inside):
            for root, _dirs, files in os.walk(build):
                found += [os.path.join(root, f) for f in files if f.endswith(".pch")]
    return found


def heal(log_text, tree, config=None, say=print):
    """Deletes TREE's build PCHs when LOG_TEXT shows the stale-PCH failure; True when it did (retry once)."""
    if not stale_pch(log_text):
        return False
    files = pch_files(tree, config)
    for path in files:
        os.remove(path)
    where = os.path.join(tree, "farm", config or "*", "build*")
    if not files:
        say("pch-heal: the build failed on a stale precompiled header, but there is nothing to remove under %s; no retry"
            % where)
        return False
    say("pch-heal: the build failed on a precompiled header older than a system header; removed %d .pch file(s) under %s"
        % (len(files), where))
    return True


def self_test():
    import tempfile
    fails = []

    def check(ok, what):
        print("%s %s" % ("ok  " if ok else "FAIL", what))
        if not ok:
            fails.append(what)

    line = ("fatal error: file '/usr/include/stdio.h' has been modified since the precompiled header "
            "'/t/farm/debug/build/src/test/native/CMakeFiles/x.dir/cmake_pch.hxx.pch' was built: mtime changed")
    with tempfile.TemporaryDirectory() as tree:
        keep = []
        for rel in ("farm/debug/build/a/cmake_pch.hxx.pch", "farm/debug/build-oracle/b/cmake_pch.hxx.pch",
                    "farm/release/build/c/cmake_pch.hxx.pch"):
            os.makedirs(os.path.dirname(os.path.join(tree, rel)), exist_ok=True)
            open(os.path.join(tree, rel), "w").close()
        for rel in ("farm/debug/build/a/x.o", "farm/debug/src/y.pch", "bin/debug/z.pch"):
            os.makedirs(os.path.dirname(os.path.join(tree, rel)), exist_ok=True)
            open(os.path.join(tree, rel), "w").close()
            keep.append(os.path.join(tree, rel))
        said = []
        check(not heal("error: use of undeclared identifier 'x'\n", tree, "debug", said.append) and len(pch_files(tree)) == 3 and not said,
              "another failure deletes nothing and asks for no retry")
        check(heal("[8/33] Building\n" + line + "\n", tree, "debug", said.append), "the stale-PCH failure asks for a retry")
        left = sorted(os.path.relpath(p, tree) for p in pch_files(tree))
        check(left == ["farm/release/build/c/cmake_pch.hxx.pch"], "only the config's build trees lose their PCHs: %r" % left)
        check(all(os.path.exists(p) for p in keep), "nothing but a build tree's .pch is removed (objects, sources, bin/ kept)")
        check(len(said) == 1 and "removed 2 .pch file(s)" in said[0], "it says what it removed: %r" % said)
        check(heal(line, tree, None, said.append) and pch_files(tree) == [], "with no config every farm's build trees heal")
        check(not heal(line, tree, None, said.append) and "nothing to remove" in said[-1],
              "a stale-PCH log with no PCH left on disk asks for no retry")
    with tempfile.TemporaryDirectory() as box:
        tree, outside = os.path.join(box, "wt [1]"), os.path.join(box, "elsewhere")
        os.makedirs(os.path.join(tree, "farm", "debug", "build"))
        os.makedirs(outside)
        for name in ("out.pch", "target.pch"):
            open(os.path.join(outside, name), "w").close()
        os.symlink(outside, os.path.join(tree, "farm", "debug", "build-x"))
        os.symlink(os.path.join(outside, "target.pch"), os.path.join(tree, "farm", "debug", "build", "link.pch"))
        open(os.path.join(tree, "farm", "debug", "build", "own.pch"), "w").close()
        check(heal(line, tree, "debug", lambda _t: None), "a tree whose path holds glob characters is healed")
        check(sorted(os.listdir(outside)) == ["out.pch", "target.pch"],
              "a symlinked build directory is not walked: the .pch at its target outside the tree is kept")
        check(sorted(os.listdir(os.path.join(tree, "farm", "debug", "build"))) == [],
              "a *.pch link inside a build tree is removed as the link, and its target is kept")
        # Each guard alone: a build link whose target is inside the tree (only islink stops it), and a real build
        # directory under a linked farm/<config> (only the resolved-path check stops it).
        os.makedirs(os.path.join(tree, "keep", "b"))
        open(os.path.join(tree, "keep", "b", "in.pch"), "w").close()
        os.symlink(os.path.join(tree, "keep", "b"), os.path.join(tree, "farm", "debug", "build-y"))
        os.makedirs(os.path.join(outside, "rel", "build"))
        open(os.path.join(outside, "rel", "build", "far.pch"), "w").close()
        os.symlink(os.path.join(outside, "rel"), os.path.join(tree, "farm", "release"))
        heal(line, tree, None, lambda _t: None)
        check(os.path.exists(os.path.join(tree, "keep", "b", "in.pch")),
              "a build directory that is a link is not walked even when its target lies inside the tree")
        check(os.path.exists(os.path.join(outside, "rel", "build", "far.pch")),
              "a real build directory under a linked farm/<config> resolves outside the tree and is not walked")
    print("pch_heal self-test: %d checks failed" % len(fails))
    return 1 if fails else 0


def main(argv):
    if argv == ["--self-test"]:
        return self_test()
    args = dict(zip(argv[::2], argv[1::2]))
    if len(argv) % 2 or "--log" not in args or "--tree" not in args or set(args) - {"--log", "--tree", "--config"}:
        sys.stderr.write(__doc__)
        return 2
    try:
        text = open(args["--log"], errors="replace").read()
    except OSError:
        return 1
    return 0 if heal(text, args["--tree"], args.get("--config")) else 1


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
