#!/usr/bin/env python3
"""Keeps the displays awake while a windowed (listen) game runs.

    tools/displays.py wrap -- CMD...   run CMD with the displays awake, then put them back; exits with CMD's status
    tools/displays.py status           "displays awake" or "displays asleep (DPMS off): <outputs>"; exit 1 when asleep
    tools/displays.py wake             turn any sleeping output on (no inhibit, nothing restored)
    tools/displays.py --self-test

WHY. KWin 6.6.7 (commit 578d3ba5, x11window.cpp updateVisibility) hides every X11 window while the displays are
DPMS-off: a window first shown then is never mapped, and SDL2 waits for the map with no timeout
(X11_ShowWindow, X11_SetWindowBordered), so a listen game opens no dev-API socket until someone wakes the screens.
The nightly gate (04:17) runs exactly when they sleep. So every listen launch path wakes them (user ruling
2026-12-05): before the game, `kscreen-doctor --dpms show`; any output off -> `kscreen-doctor --dpms on`; an idle
inhibit (`kde-inhibit --screenSaver`) held for the whole run so the screens do not sleep under it; afterwards the
inhibit is released and outputs found off are turned off again (all of them, as found: kscreen-doctor's --dpms takes
no output, so a mix of on and off is left on and said so).

No kscreen-doctor (a box with no KDE session, CI): nothing to do, and the command runs as it is. A kscreen-doctor that
answers nothing usable is said, never guessed: the command still runs.
"""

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


class Runner:
    """kscreen-doctor and kde-inhibit, behind a seam the self-test replaces."""

    def available(self):
        return shutil.which("kscreen-doctor") is not None

    def show(self):
        p = subprocess.run(["kscreen-doctor", "--dpms", "show"], capture_output=True, text=True, timeout=20)
        return p.stdout + p.stderr

    def set(self, state, settle=6.0):
        """--dpms STATE, then waits (up to `settle` s) until every output reads it: the change lands a moment later,
        and a caller that looks at once would see the old state."""
        subprocess.run(["kscreen-doctor", "--dpms", state], capture_output=True, text=True, timeout=20)
        deadline = time.time() + settle
        while time.time() < deadline:
            states = dpms_states(self.show())
            if states and all(v == state for v in states.values()):
                return True
            time.sleep(0.25)
        return False

    def inhibit(self):
        """A held idle inhibit: an object with stop(), or None when it cannot be taken."""
        if shutil.which("kde-inhibit") is None:
            return None
        p = subprocess.Popen(["kde-inhibit", "--screenSaver", "sleep", "86400"], stdout=subprocess.DEVNULL,
                             stderr=subprocess.DEVNULL, start_new_session=True)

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


class Awake:
    """`with Awake(say=print):` the displays are on and kept on for the block; put back as found afterwards."""

    def __init__(self, runner=None, say=None):
        self.runner = runner or Runner()
        self.say = say or (lambda text: print("displays: " + text, file=sys.stderr, flush=True))
        self.found, self.held, self.woke = {}, None, False

    def __enter__(self):
        if not self.runner.available():
            return self
        self.found = dpms_states(self.runner.show())
        if not self.found:
            self.say("kscreen-doctor named no output; nothing woken")
            return self
        off = asleep(self.found)
        if off:
            self.runner.set("on")
            self.woke = True
            self.say("%s; turned them on for this run" % describe(self.found))
        self.held = self.runner.inhibit()
        if self.held is None:
            self.say("no idle inhibit could be taken (kde-inhibit missing): the screens may sleep during the run")
        return self

    def __exit__(self, *exc):
        if self.held is not None:
            self.held.stop()
        if self.woke:
            off = asleep(self.found)
            if len(off) == len(self.found):
                self.runner.set("off")
                self.say("put the displays back to sleep (DPMS off), as found")
            else:
                self.say("left %s on: kscreen-doctor's --dpms names no output, and %s were on"
                         % (", ".join(off), ", ".join(sorted(set(self.found) - set(off)))))
        return False


def wake(runner=None, say=print):
    """Turns sleeping outputs on, holding nothing and restoring nothing (tools/box-ready gate, which does not own the
    run). Returns what was found."""
    runner = runner or Runner()
    if not runner.available():
        return {}
    found = dpms_states(runner.show())
    if asleep(found):
        runner.set("on")
        say("%s; turned them on" % describe(found))
    return found


def status(runner=None):
    """describe() of the displays now, or None without kscreen-doctor."""
    runner = runner or Runner()
    if not runner.available():
        return None
    return describe(dpms_states(runner.show()))


def wrap(argv, runner=None):
    """Runs argv under Awake; its exit status (a signal's as 128+N)."""
    with Awake(runner):
        p = subprocess.Popen(argv)
        try:
            rc = p.wait()
        except KeyboardInterrupt:
            p.send_signal(signal.SIGINT)
            rc = p.wait()
    return rc if rc >= 0 else 128 - rc


def self_test():
    fails = []

    def check(ok, what):
        print("%s %s" % ("ok  " if ok else "FAIL", what))
        if not ok:
            fails.append(what)

    class Fake(Runner):
        def __init__(self, text, present=True, inhibit=True):
            self.text, self.present, self.can_inhibit, self.calls = text, present, inhibit, []

        def available(self):
            return self.present

        def show(self):
            self.calls.append("show")
            return self.text

        def set(self, state):
            self.calls.append(state)
            self.text = re.sub(r":\s*\w+", ": " + state, self.text)

        def inhibit(self):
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
    said = []
    f = Fake(both_off)
    inside = []
    with Awake(f, said.append):
        inside.append(list(f.calls))
    check(inside[0] == ["show", "on", "inhibit"] and f.calls == ["show", "on", "inhibit", "release", "off"],
          "asleep: woken and inhibited for the run, then released and put back to sleep: %r" % f.calls)
    f = Fake(both_on)
    with Awake(f, said.append):
        pass
    check(f.calls == ["show", "inhibit", "release"], "awake: only inhibited, nothing turned on or off: %r" % f.calls)
    f = Fake(mixed)
    said.clear()
    with Awake(f, said.append):
        pass
    check(f.calls == ["show", "on", "inhibit", "release"] and any("left DP-1 on" in s for s in said),
          "a mix is woken and left on, said so (--dpms names no output): %r %r" % (f.calls, said))
    f = Fake(both_off, present=False)
    with Awake(f, said.append):
        pass
    check(f.calls == [], "no kscreen-doctor: nothing is asked or changed")
    f = Fake("kscreen-doctor: no outputs\n")
    said.clear()
    with Awake(f, said.append):
        pass
    check(f.calls == ["show"] and any("named no output" in s for s in said), "an answer naming no output changes nothing and says so")
    f = Fake(both_off)
    try:
        with Awake(f, said.append):
            raise RuntimeError("the game failed")
    except RuntimeError:
        pass
    check(f.calls[-2:] == ["release", "off"], "a run that raises still releases the inhibit and restores the state")
    f = Fake(both_off)
    check(wrap([sys.executable, "-c", "import sys; sys.exit(3)"], f) == 3 and f.calls[-2:] == ["release", "off"],
          "wrap runs the command awake and passes its exit status on")
    f = Fake(both_off)
    found = wake(f, said.append)
    check(f.calls == ["show", "on"] and asleep(found) == ["DP-1", "DP-3"], "wake turns sleeping outputs on and holds nothing")
    check(status(Fake(both_off)) == "displays asleep (DPMS off): DP-1, DP-3" and status(Fake(both_on, present=False)) is None,
          "status names sleeping outputs, and None without kscreen-doctor")
    # Every windowed launch the Makefile makes runs under wrap; the dedicated server, which has no window, does not.
    here = os.path.dirname(os.path.abspath(__file__))
    sys.path.insert(0, here)
    import local_launch
    with open(os.path.join(os.path.dirname(here), "Makefile")) as fh:
        makefile = fh.read()
    for target in ("headless", "run", "run-debug", "run-release", "join"):
        lines = local_launch.recipe_launches(makefile, target)
        check(len(lines) == 1 and "$(AWAKE) $(LAUNCH)" in lines[0], "make %s launches with the displays awake: %r" % (target, lines))
    check(re.search(r"^AWAKE\s*=\s*python3 \$\(CURDIR\)/tools/displays\.py wrap --$", makefile, re.M) is not None,
          "the Makefile's AWAKE is this tool's wrap")
    ded = local_launch.recipe_launches(makefile, "dedicated")
    check(len(ded) == 1 and "$(AWAKE)" not in ded[0], "the dedicated server (no window) is not wrapped")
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
    if argv == ["wake"]:
        wake()
        return 0
    sys.stderr.write(__doc__)
    return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
