#!/usr/bin/env python3
"""Keeps the displays awake while a windowed (listen) game runs.

    tools/displays.py wrap -- CMD...   run CMD with the displays awake, then put them back; exits with CMD's status
    tools/displays.py status           "displays awake" or "displays asleep (DPMS off): <outputs>"; exit 1 when asleep
    tools/displays.py --self-test

WHY. KWin 6.6.7 (commit 578d3ba5, x11window.cpp updateVisibility) hides every X11 window while the displays are
DPMS-off: a window first shown then is never mapped, and SDL2 waits for the map with no timeout
(X11_ShowWindow, X11_SetWindowBordered), so a listen game opens no dev-API socket until someone wakes the screens.
The nightly gate (04:17) runs exactly when they sleep. So every windowed launch path wakes them (user ruling
2026-12-05).

SHARED BY EVERY RUN ON THE BOX. A run is a holder: it takes a lease in $XDG_RUNTIME_DIR/sourcesharp-displays (never
TMPDIR, which every launch sets for itself), named <pid>.<start time>.<n>, under an flock on the directory's `lock`.
The first holder (no live lease) records the outputs it found asleep (`asleep`) and turns them on; later holders find
them on and record nothing. Each holder keeps an idle inhibit (kde-inhibit --screenSaver) so the screens do not sleep
under it; the inhibit's process is `tail --pid=<holder>`, so it ends with the holder however the holder dies. The
LAST live holder out puts back what the first found: all asleep -> `--dpms off`; a mix is left on and said so
(kscreen-doctor's --dpms-excluded did not exclude by connector name when tried, 2026-12-06). A lease whose process is
gone is dropped, so a holder killed with SIGKILL is put back by the last live one. Stated limit: if the LAST holder
is killed with SIGKILL, the displays stay on (PowerDevil then sleeps them on its own timeout).

No kscreen-doctor (a box with no KDE session, CI): nothing to do, and the command runs as it is. A helper that hangs,
fails to start, or answers nothing usable is said once, never guessed: the command still runs.
"""

import contextlib
import fcntl
import json
import os
import re
import shutil
import signal
import subprocess
import sys
import time

DPMS_LINE = re.compile(r"dpms mode for screen (\S+):\s*(on|off|standby|suspend)\b", re.I)


def dpms_states(text):
    """{output: "on"|"off"|...} from `kscreen-doctor --dpms show`'s lines. PURE."""
    return {m.group(1): m.group(2).lower() for m in DPMS_LINE.finditer(text or "")}


def asleep(states):
    """The outputs not on (off, standby, suspend), sorted. PURE."""
    return sorted(o for o, s in states.items() if s != "on")


def describe(states):
    """The one-line state a tool prints: awake, asleep with the outputs named, or unknown. PURE."""
    if not states:
        return "displays unknown (kscreen-doctor named no output)"
    off = asleep(states)
    return "displays asleep (DPMS off): %s" % ", ".join(off) if off else "displays awake"


def helper_env():
    """The environment helpers run in: the caller's without LD_PRELOAD, which a launch may set for its game (loadprof's
    ssprobe.so truncates its output from any process it loads into)."""
    return {k: v for k, v in os.environ.items() if k != "LD_PRELOAD"}


class Runner:
    """kscreen-doctor and kde-inhibit, behind a seam the self-test replaces. A helper that fails is said once."""

    def __init__(self, say=None):
        self.say = say or (lambda text: print("displays: " + text, file=sys.stderr, flush=True))
        self._said = set()

    def _once(self, what, why):
        if what not in self._said:
            self._said.add(what)
            self.say("%s failed (%s); going on without it" % (what, why))

    def available(self):
        return shutil.which("kscreen-doctor") is not None

    def show(self):
        try:
            p = subprocess.run(["kscreen-doctor", "--dpms", "show"], capture_output=True, text=True, timeout=20, env=helper_env())
            return p.stdout + p.stderr
        except (OSError, subprocess.SubprocessError) as why:
            self._once("kscreen-doctor --dpms show", why)
            return ""

    def dpms(self, state):
        try:
            subprocess.run(["kscreen-doctor", "--dpms", state], capture_output=True, text=True, timeout=20, env=helper_env())
            return True
        except (OSError, subprocess.SubprocessError) as why:
            self._once("kscreen-doctor --dpms %s" % state, why)
            return False

    def set(self, state, settle=6.0):
        """--dpms STATE, then waits (up to `settle` s) until every output reads it: the change lands a moment later,
        and a caller that looks at once would see the old state. True when every output read it."""
        if not self.dpms(state):
            return False
        deadline = time.monotonic() + settle
        while True:
            states = dpms_states(self.show())
            if states and all(v == state for v in states.values()):
                return True
            if time.monotonic() >= deadline:
                return False
            time.sleep(0.1)

    def inhibit(self, holder):
        """An idle inhibit that lasts while process `holder` lives (kde-inhibit over `tail --pid`): an object with
        stop(), or None when it cannot be taken."""
        if shutil.which("kde-inhibit") is None:
            return None
        try:
            p = subprocess.Popen(["kde-inhibit", "--screenSaver", "tail", "--pid=%d" % holder, "-f", "/dev/null"],
                                 stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, start_new_session=True, env=helper_env())
        except (OSError, subprocess.SubprocessError) as why:
            self._once("kde-inhibit", why)
            return None

        class Held:
            def stop(self):
                try:
                    os.killpg(p.pid, signal.SIGTERM)
                except OSError:
                    pass
                try:
                    p.wait(timeout=10)
                except subprocess.TimeoutExpired:
                    p.kill()
        return Held()


def start_time(pid):
    """Field 22 of /proc/<pid>/stat (clock ticks since boot), which tells a reused pid from the process that had it;
    None when the process is gone."""
    try:
        with open("/proc/%d/stat" % pid) as f:
            stat = f.read()
    except OSError:
        return None
    fields = stat[stat.rfind(")") + 2:].split()
    return fields[19] if len(fields) > 19 else None


def lease_dir():
    """$XDG_RUNTIME_DIR/sourcesharp-displays, else /tmp/sourcesharp-displays-<uid>."""
    base = os.environ.get("XDG_RUNTIME_DIR")
    return os.path.join(base, "sourcesharp-displays") if base else "/tmp/sourcesharp-displays-%d" % os.getuid()


class Leases:
    """The holders' shared state: lease files <pid>.<start>.<n> and `asleep` (the states the first holder found)."""

    _counter = [0]

    def __init__(self, path=None):
        self.path = path or lease_dir()

    @contextlib.contextmanager
    def locked(self):
        os.makedirs(self.path, exist_ok=True)
        with open(os.path.join(self.path, "lock"), "a") as f:
            fcntl.flock(f, fcntl.LOCK_EX)
            try:
                yield self
            finally:
                fcntl.flock(f, fcntl.LOCK_UN)

    def names(self):
        return sorted(n for n in os.listdir(self.path) if re.fullmatch(r"\d+\.\d+\.\d+", n))

    @staticmethod
    def live(name):
        pid, start, _ = name.split(".")
        return start_time(int(pid)) == start

    def prune(self):
        for n in self.names():
            if not self.live(n):
                with contextlib.suppress(OSError):
                    os.remove(os.path.join(self.path, n))
        return self.names()

    def add(self):
        Leases._counter[0] += 1
        name = "%d.%s.%d" % (os.getpid(), start_time(os.getpid()), Leases._counter[0])
        open(os.path.join(self.path, name), "w").close()
        return name

    def remove(self, name):
        with contextlib.suppress(OSError):
            os.remove(os.path.join(self.path, name))

    def read_asleep(self):
        try:
            with open(os.path.join(self.path, "asleep")) as f:
                return json.load(f)
        except (OSError, ValueError):
            return None

    def write_asleep(self, states):
        with open(os.path.join(self.path, "asleep"), "w") as f:
            json.dump(states, f)

    def clear_asleep(self):
        with contextlib.suppress(OSError):
            os.remove(os.path.join(self.path, "asleep"))


class Awake:
    """`with Awake():` the displays are on and kept on for the block, shared with every other holder on the box; the
    last holder out puts them back as the first found them."""

    def __init__(self, runner=None, say=None, leases=None):
        self.say = say or (lambda text: print("displays: " + text, file=sys.stderr, flush=True))
        self.runner = runner or Runner(self.say)
        self.leases = leases or Leases()
        self.lease, self.held = None, None

    def __enter__(self):
        if not self.runner.available():
            return self
        with self.leases.locked():
            others = self.leases.prune()
            found = dpms_states(self.runner.show())
            if not found:
                self.say("kscreen-doctor named no output; nothing woken")
                return self
            if not others:
                if asleep(found):
                    self.leases.write_asleep(found)
                else:
                    self.leases.clear_asleep()
            if asleep(found):
                if self.runner.set("on"):
                    self.say("%s; turned them on for this run" % describe(found))
                else:
                    self.say("%s; asked them on, and they did not answer on" % describe(found))
            self.lease = self.leases.add()
        self.held = self.runner.inhibit(os.getpid())
        if self.held is None:
            self.say("no idle inhibit could be taken (kde-inhibit missing or failed): the screens may sleep during the run")
        return self

    def __exit__(self, *exc):
        if self.held is not None:
            self.held.stop()
        if self.lease is None:
            return False
        with self.leases.locked():
            self.leases.remove(self.lease)
            others = self.leases.prune()
            found = self.leases.read_asleep()
            if others:
                if found:
                    self.say("left the displays on: %d other run(s) hold them" % len(others))
            elif found:
                self.leases.clear_asleep()
                off = asleep(found)
                if len(off) == len(found):
                    if self.runner.set("off"):
                        self.say("put the displays back to sleep (DPMS off), as found")
                    else:
                        self.say("asked the displays back to sleep, and they did not answer off")
                else:
                    self.say("left %s on: they were asleep and %s on, and --dpms puts all or none to sleep"
                             % (", ".join(off), ", ".join(sorted(set(found) - set(off)))))
        return False


def status(runner=None):
    """describe() of the displays now, or None without kscreen-doctor."""
    runner = runner or Runner()
    if not runner.available():
        return None
    return describe(dpms_states(runner.show()))


def wrap(argv, runner=None, say=None, leases=None):
    """Runs argv under Awake; its exit status (a signal's as 128+N). A SIGTERM or SIGHUP to this process (a tool
    stopping its game's process group) is passed on to the command, which is waited for, so the displays are still
    put back; only a SIGKILL skips that (and then the inhibit ends with this process; see the module's limit)."""
    child = []

    def forward(signum, _frame):
        if child:
            try:
                child[0].send_signal(signum)
            except OSError:
                pass
        else:
            raise SystemExit(128 + signum)
    saved = {sig: signal.signal(sig, forward) for sig in (signal.SIGTERM, signal.SIGHUP)}
    try:
        with Awake(runner, say, leases):
            child.append(subprocess.Popen(argv))
            while True:
                try:
                    rc = child[0].wait()
                    break
                except KeyboardInterrupt:
                    child[0].send_signal(signal.SIGINT)
    finally:
        for sig, handler in saved.items():
            signal.signal(sig, handler)
    return rc if rc >= 0 else 128 - rc


def self_test():
    import tempfile
    fails = []

    def check(ok, what):
        print("%s %s" % ("ok  " if ok else "FAIL", what))
        if not ok:
            fails.append(what)

    class Fake(Runner):
        def __init__(self, text, present=True, inhibit=True):
            Runner.__init__(self, lambda t: None)
            self.text, self.present, self.can_inhibit, self.calls = text, present, inhibit, []

        def available(self):
            return self.present

        def show(self):
            self.calls.append("show")
            return self.text

        def set(self, state, settle=6.0):
            self.calls.append(state)
            self.text = re.sub(r":\s*\w+", ": " + state, self.text)
            return True

        def inhibit(self, holder):
            if not self.can_inhibit:
                return None
            self.calls.append("inhibit")
            calls = self.calls

            class Held:
                def stop(self):
                    calls.append("release")
            return Held()

    both_off = "dpms mode for screen DP-1: off\ndpms mode for screen DP-3: off\n"
    both_on = both_off.replace("off", "on")
    mixed = "dpms mode for screen DP-1: off\ndpms mode for screen DP-3: on\n"
    check(dpms_states(both_off) == {"DP-1": "off", "DP-3": "off"} and asleep(dpms_states(mixed)) == ["DP-1"],
          "kscreen-doctor's lines read as each output's state")
    check(describe(dpms_states(both_off)) == "displays asleep (DPMS off): DP-1, DP-3" and describe({"a": "on"}) == "displays awake"
          and describe({}).startswith("displays unknown"), "the state is named: asleep with its outputs, awake, or unknown")
    with tempfile.TemporaryDirectory() as box:
        def fresh():
            return Leases(tempfile.mkdtemp(dir=box))
        said = []
        f = Fake(both_off)
        inside = []
        with Awake(f, said.append, fresh()):
            inside.append(list(f.calls))
        check(inside[0] == ["show", "on", "inhibit"] and f.calls == ["show", "on", "inhibit", "release", "off"],
              "asleep: woken and inhibited for the run, then released and put back to sleep: %r" % f.calls)
        f = Fake(both_on)
        with Awake(f, said.append, fresh()):
            pass
        check(f.calls == ["show", "inhibit", "release"], "awake: only inhibited, nothing turned on or off: %r" % f.calls)
        f = Fake(mixed)
        said.clear()
        with Awake(f, said.append, fresh()):
            pass
        check(f.calls == ["show", "on", "inhibit", "release"] and any("left DP-1 on" in s for s in said),
              "a mix is woken and left on, said so: %r %r" % (f.calls, said))
        f = Fake(both_off, present=False)
        with Awake(f, said.append, fresh()):
            pass
        check(f.calls == [], "no kscreen-doctor: nothing is asked or changed")
        f = Fake("kscreen-doctor: no outputs\n")
        said.clear()
        with Awake(f, said.append, fresh()):
            pass
        check(f.calls == ["show"] and any("named no output" in s for s in said), "an answer naming no output changes nothing and says so")
        f = Fake(both_off)
        try:
            with Awake(f, said.append, fresh()):
                raise RuntimeError("the game failed")
        except RuntimeError:
            pass
        check(f.calls[-2:] == ["release", "off"], "a run that raises still releases the inhibit and restores the state")
        # Overlapping holders: the first to wake does not put the displays to sleep under the second; the last out does.
        shared, leases = Fake(both_off), fresh()
        a = Awake(shared, said.append, leases)
        a.__enter__()
        b = Awake(shared, said.append, leases)
        b.__enter__()
        a.__exit__(None, None, None)
        check("off" not in shared.calls, "a run that woke the displays leaves them on while another holds them: %r" % shared.calls)
        b.__exit__(None, None, None)
        check(shared.calls[-1] == "off", "the last holder out puts them back: %r" % shared.calls)
        # A waker killed with SIGKILL (its lease's process gone) is put back by the last live holder.
        shared, leases = Fake(both_off), fresh()
        a = Awake(shared, said.append, leases)
        a.__enter__()
        b = Awake(shared, said.append, leases)
        b.__enter__()
        os.rename(os.path.join(leases.path, a.lease), os.path.join(leases.path, "999999999.1.1"))
        b.__exit__(None, None, None)
        check(shared.calls[-1] == "off" and leases.names() == [],
              "a killed waker's lease is dropped and the last live holder puts the displays back: %r" % shared.calls)
        f = Fake(both_off)
        check(wrap([sys.executable, "-c", "import sys; sys.exit(3)"], f, said.append, fresh()) == 3 and f.calls[-2:] == ["release", "off"],
              "wrap runs the command awake and passes its exit status on")
        f = Fake(both_off)
        child = ("import os, signal, time; signal.signal(signal.SIGTERM, lambda *a: os._exit(7)); "
                 "os.kill(os.getppid(), signal.SIGTERM); time.sleep(10); os._exit(1)")
        rc = wrap([sys.executable, "-c", child], f, said.append, fresh())
        check(rc == 7 and f.calls[-2:] == ["release", "off"] and signal.getsignal(signal.SIGTERM) == signal.SIG_DFL,
              "a SIGTERM to the wrap reaches the command, the displays are still put back, and the handler is restored: %r %r"
              % (rc, f.calls))

    # Runner.set waits for the change to land, and gives up after `settle`.
    class Scripted(Runner):
        def __init__(self, answers):
            Runner.__init__(self, lambda t: None)
            self.answers, self.sent = list(answers), []

        def dpms(self, state):
            self.sent.append(state)
            return True

        def show(self):
            return self.answers.pop(0) if len(self.answers) > 1 else self.answers[0]
    late = Scripted([both_off, both_off, both_on])
    check(late.set("on", settle=5.0) is True and late.sent == ["on"] and late.answers == [both_on],
          "set waits for every output to read the new state (off, off, then on)")
    check(Scripted([both_off]).set("on", settle=0.3) is False, "set gives up after its settle time when the state never lands")

    said = []
    broken = Runner(said.append)
    saved_path = os.environ.get("PATH", "")
    try:
        os.environ["PATH"] = "/nonexistent"
        out = (broken.show(), broken.show(), broken.dpms("on"))
    finally:
        os.environ["PATH"] = saved_path
    check(out == ("", "", False) and len([s for s in said if "--dpms show" in s]) == 1,
          "a helper that cannot start answers nothing and is said once: %r %r" % (out, said))
    os.environ["LD_PRELOAD"] = "/x/ssprobe.so"
    try:
        check("LD_PRELOAD" not in helper_env(), "helpers run without the launch's LD_PRELOAD")
    finally:
        del os.environ["LD_PRELOAD"]

    # A holder killed with SIGKILL: its inhibit's process ends with it (tail --pid), not 24 h later.
    with tempfile.TemporaryDirectory() as box:
        bindir = os.path.join(box, "bin")
        os.makedirs(bindir)
        with open(os.path.join(bindir, "kscreen-doctor"), "w") as f:
            f.write("#!/bin/sh\necho 'dpms mode for screen DP-1: on'\n")
        with open(os.path.join(bindir, "kde-inhibit"), "w") as f:
            f.write("#!/bin/sh\necho $$ > '%s/inhibit.pid'\nshift\nexec \"$@\"\n" % box)
        for name in ("kscreen-doctor", "kde-inhibit"):
            os.chmod(os.path.join(bindir, name), 0o755)
        env = dict(os.environ, PATH=bindir + os.pathsep + os.environ.get("PATH", ""), XDG_RUNTIME_DIR=box)
        holder = subprocess.Popen([sys.executable, os.path.abspath(__file__), "wrap", "--", "sleep", "30"], env=env,
                                  stderr=subprocess.DEVNULL)
        pidfile, helper = os.path.join(box, "inhibit.pid"), None
        for _ in range(100):
            if os.path.exists(pidfile) and open(pidfile).read().strip():
                helper = int(open(pidfile).read())
                break
            time.sleep(0.05)
        sleeper = subprocess.run(["pgrep", "-P", str(holder.pid), "-x", "sleep"], capture_output=True, text=True).stdout.split()
        holder.kill()
        holder.wait()
        gone = False
        for _ in range(50):
            if helper is None or start_time(helper) is None:
                gone = True
                break
            time.sleep(0.1)
        if helper is not None and not gone:
            os.kill(helper, signal.SIGKILL)
        for pid in sleeper:
            with contextlib.suppress(OSError):
                os.kill(int(pid), signal.SIGKILL)
        check(helper is not None and gone, "a holder killed with SIGKILL takes its idle inhibit with it within 5 s (helper %r)" % helper)

    # Every windowed launch the Makefile makes runs under wrap; the dedicated server, which has no window, does not.
    here = os.path.dirname(os.path.abspath(__file__))
    sys.path.insert(0, here)
    import local_launch
    with open(os.path.join(os.path.dirname(here), "Makefile")) as fh:
        makefile = fh.read()
    launches = [l for l in makefile.splitlines() if "$(LAUNCH)" in l and not l.lstrip().startswith("#")]
    unwrapped = [l.strip()[:80] for l in launches if "$(AWAKE) $(LAUNCH)" not in l and "-dedicated" not in l]
    check(len(launches) >= 6 and not unwrapped, "every $(LAUNCH) line of the Makefile is wrapped or dedicated (%d): %r"
          % (len(launches), unwrapped))
    check(re.search(r"^AWAKE\s*=\s*python3 \$\(CURDIR\)/tools/displays\.py wrap --$", makefile, re.M) is not None,
          "the Makefile's AWAKE is this tool's wrap")
    ded = local_launch.recipe_launches(makefile, "dedicated")
    check(len(ded) == 1 and "$(AWAKE)" not in ded[0], "the dedicated server (no window) is not wrapped")
    # Every tool that starts a game -- naming the launcher, or launching through live-gate's functions -- keeps the
    # displays awake: it wraps the launch or holds Awake, or is named here with how it is covered.
    covered_elsewhere = {
        "tools/ai-scenario": "launches through make headless / make dedicated (the Makefile's AWAKE)",
        "tools/steam_installs.py": "names the launcher for make dedicated's exports, starts nothing",
    }
    launches_game = re.compile(r"launch_with_free_port\(|Game\.launch\(|launch_command\(")
    keeps = re.compile(r"displays\.py[^\n]{0,8}wrap\b|_displays\(\)\.Awake\(")
    root = os.path.dirname(here)
    tools = local_launch.tracked_tools(root)
    starters = [t for t in sorted(tools) if (local_launch.LAUNCHER_WORD.search(tools[t]) or launches_game.search(tools[t]))
                and t not in local_launch.NOT_A_GAME and not t.endswith(("local_launch.py", "displays.py"))]
    bare = [t for t in starters if t not in covered_elsewhere and not keeps.search(tools[t])]
    check(len(starters) >= 12 and not bare,
          "every tool that starts a game keeps the displays awake (%d starters)%s" % (len(starters), "" if not bare else ": NOT " + ", ".join(bare)))
    check(all(t in tools for t in covered_elsewhere), "each tool named as covered elsewhere still exists")
    print("displays self-test: %d checks failed" % len(fails))
    return 1 if fails else 0


def main(argv):
    if argv == ["--self-test"]:
        return self_test()
    if argv[:1] == ["wrap"]:
        rest = argv[1:]
        if rest[:1] == ["--"]:
            rest = rest[1:]
        if not rest:
            sys.stderr.write(__doc__)
            return 2
        return wrap(rest)
    if argv == ["status"]:
        s = status()
        print(s or "displays unknown (no kscreen-doctor)")
        return 1 if s and s.startswith("displays asleep") else 0
    sys.stderr.write(__doc__)
    return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
