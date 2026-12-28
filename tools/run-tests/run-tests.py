"""Run the test suites side by side, one process a group, one total at the end.

    python tools/run-tests/run-tests.py                  every group
    python tools/run-tests/run-tests.py fix-tool smartlink      only those groups
    python tools/run-tests/run-tests.py --list           name the groups and stop

README.md beside this file has the rest. Returns 0 only when every test that
should have run did run, once, and passed.
"""
import argparse
import collections
import ctypes
import os
import re
import shutil
import subprocess
import sys
import tempfile
import threading
import time
import traceback
import xml.etree.ElementTree as ET
from xml.sax.saxutils import escape

sys.dont_write_bytecode = True  # no cache folder in the source tree
from test_times import seconds  # noqa: E402

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
PROJECTS = ("Radios.Tests", "JJFlexWpf.Tests")
LIST_NAME = "test-groups.txt"
SLOW_LIST = os.path.join(os.path.dirname(os.path.abspath(__file__)), "slow-tests.txt")
SLOW = 5  # seconds
KINDS = ("beside", "alone", "never")
DEFAULT_AT_ONCE = 12

NO_WINDOW = 0x08000000

# A person's word, never a script's: these are taken out of what the tests see.
STRIPPED = ("JJFLEX_TIER1_DESK_FREE", "JJFLEX_RADIO_IN_THE_LOOP")

_say_lock = threading.Lock()


def say(text=""):
    with _say_lock:
        print(text, flush=True)


def plural(n, word):
    return "%d %s%s" % (n, word, "" if n == 1 else "s")


class Refused(Exception):
    """The run cannot start, or cannot be trusted. The message says why."""


# ---------------------------------------------------------------- the process

def tie_children_to_this_process():
    """Every process started from here on dies with this one, however it ends.

    This process joins a Windows job that is closed, and so emptied, when this
    process ends. Only this process and what it starts are ever in the job.
    """
    k = ctypes.WinDLL("kernel32", use_last_error=True)
    vp, u32, i64, size = ctypes.c_void_p, ctypes.c_uint32, ctypes.c_int64, ctypes.c_size_t

    class Basic(ctypes.Structure):
        _fields_ = [("a", i64), ("b", i64), ("LimitFlags", u32), ("c", size), ("d", size),
                    ("e", u32), ("f", size), ("g", u32), ("h", u32)]

    class Extended(ctypes.Structure):
        _fields_ = [("Basic", Basic), ("io", ctypes.c_uint64 * 6), ("m", size * 4)]

    k.CreateJobObjectW.restype = vp
    k.CreateJobObjectW.argtypes = [vp, ctypes.c_wchar_p]
    k.SetInformationJobObject.argtypes = [vp, ctypes.c_int, vp, u32]
    k.AssignProcessToJobObject.argtypes = [vp, vp]
    k.GetCurrentProcess.restype = vp
    k.SetErrorMode.argtypes = [u32]

    job = k.CreateJobObjectW(None, None)
    info = Extended()
    info.Basic.LimitFlags = 0x2000  # kill what is in the job when it closes
    if (not job
            or not k.SetInformationJobObject(job, 9, ctypes.byref(info), ctypes.sizeof(info))
            or not k.AssignProcessToJobObject(job, k.GetCurrentProcess())):
        raise Refused("Windows would not tie the test processes to this one (error %d), so they "
                      "could be left running. Nothing was started." % ctypes.get_last_error())
    # No crash boxes, inherited by the children. The priority is left as it is: what
    # keeps the computer usable is how many run at once (--at-once).
    k.SetErrorMode(0x0001 | 0x0002)
    return job  # never closed here: the end of this process closes it


def child_environment():
    env = dict(os.environ)
    for name in STRIPPED:
        env.pop(name, None)
    env["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1"
    env["DOTNET_NOLOGO"] = "1"
    return env


def output_of(args):
    p = subprocess.run(args, cwd=ROOT, env=child_environment(), stdin=subprocess.DEVNULL,
                       stdout=subprocess.PIPE, stderr=subprocess.STDOUT, creationflags=NO_WINDOW)
    return p.returncode, p.stdout.decode("utf-8", "replace")


# ------------------------------------------------------------------- the lists

class Group:
    def __init__(self, project, name, kind, seconds, about):
        self.project, self.name, self.kind = project, name, kind
        self.seconds, self.about, self.classes = seconds, about, []
        self.expected = 0

    @property
    def title(self):
        return "%s in %s" % (self.name, self.project)


def read_list(project, text=None):
    """The groups of one project. TestGroupListTests holds the file to the assembly."""
    path = os.path.join(ROOT, project, LIST_NAME)
    if text is None:
        with open(path, encoding="utf-8") as f:
            text = f.read()
    groups, seen, problems = collections.OrderedDict(), {}, []
    for number, raw in enumerate(text.splitlines(), 1):
        line = raw.strip()
        if not line or line.startswith("#"):
            continue
        where = "%s/%s line %d" % (project, LIST_NAME, number)
        if line.startswith("group "):
            parts = [p.strip() for p in line[6:].split("|")]
            if len(parts) != 4 or parts[1] not in KINDS or not parts[2].isdigit():
                problems.append(where + ": a group line is 'group name | beside, alone or never | seconds | about'.")
            elif parts[0] in groups:
                problems.append("%s: the group %s is there twice." % (where, parts[0]))
            else:
                groups[parts[0]] = Group(project, parts[0], parts[1], int(parts[2]), parts[3])
            continue
        name, colon, group = (p.strip() for p in line.partition(":"))
        if not colon or group not in groups:
            problems.append("%s: %s names no group this file has." % (where, name))
        elif name in seen:
            problems.append("%s: %s is listed twice, in %s and in %s." % (where, name, seen[name], group))
        else:
            seen[name] = group
            groups[group].classes.append(name)
    problems += ["%s/%s: the group %s has no classes." % (project, LIST_NAME, g.name)
                 for g in groups.values() if not g.classes]
    if problems:
        raise Refused("\n".join(problems))
    return list(groups.values())


def class_of(test):
    return re.split(r"[(<]", test, maxsplit=1)[0].rpartition(".")[0]


def find_tests(project, configuration):
    """The built test assembly, and how many tests it holds in each class."""
    code, out = output_of(["dotnet", "msbuild", "%s/%s.csproj" % (project, project),
                           "-getProperty:TargetPath", "-p:Configuration=" + configuration, "-p:Platform=x64",
                           "-nodeReuse:false"])
    dll = out.strip().splitlines()[-1].strip() if out.strip() else ""
    if code != 0 or not dll.lower().endswith(".dll"):
        raise Refused("MSBuild did not say where %s is built:\n%s" % (project, out.strip()))
    if not os.path.exists(dll):
        raise Refused("%s is not built (%s is missing). Build it first, or add --build." % (project, dll))
    code, out = output_of(["dotnet", "vstest", dll, "--ListTests"])
    rows = [line[4:] for line in out.splitlines() if line.startswith("    ")]
    if code != 0 or not rows:
        raise Refused("The tests in %s could not be listed:\n%s" % (project, out.strip()[-2000:]))
    return dll, collections.Counter(class_of(r) for r in rows)


def hold_list_to_assembly(project, groups, counts):
    listed = {c: g for g in groups for c in g.classes}
    problems = ["%s is in no group. Give it a line in %s/%s." % (c, project, LIST_NAME)
                for c in sorted(set(counts) - set(listed))]
    problems += ["%s is listed in %s/%s, but the built tests have no such class." % (c, project, LIST_NAME)
                 for c in sorted(set(listed) - set(counts))]
    for c, g in listed.items():
        g.expected += counts.get(c, 0)
    return problems


def newer_source(project, dll):
    """One source file changed since this project's folder was last built into, or None."""
    folder = os.path.dirname(dll)
    built = max(os.path.getmtime(os.path.join(folder, f)) for f in os.listdir(folder) if f.lower().endswith(".dll"))
    elsewhere = tuple(p + "/" for p in PROJECTS if p != project) + ("tools/",)
    code, out = output_of(["git", "ls-files", "-z", "-co", "--exclude-standard", "--", "*.cs", "*.xaml", "*.csproj"])
    for name in out.split("\0") if code == 0 else ():
        try:
            if name and not name.startswith(elsewhere) and os.path.getmtime(os.path.join(ROOT, name)) > built:
                return name
        except OSError:
            pass
    return None


# --------------------------------------------------------------------- a group

class Outcome:
    def __init__(self, group):
        self.group, self.problems, self.failures = group, [], []
        self.passed = self.skipped = self.ran = 0  # ran: listed tests that ran, a repeat not counted
        self.seconds = 0.0
        self.times = collections.Counter()  # seconds in each test


def read_results(path, outcome):
    ns = "{http://microsoft.com/schemas/VisualStudio/TeamTest/2010}"
    root = ET.parse(path).getroot()
    classes = {}
    for unit in root.iter(ns + "UnitTest"):
        method = unit.find(ns + "TestMethod")
        if method is not None:
            classes[unit.get("id")] = method.get("className")
    ran = set()
    for r in root.iter(ns + "UnitTestResult"):
        ran.add(r.get("testId"))
        outcome.times[r.get("testName")] += seconds(r.get("duration"))
        verdict = r.get("outcome")
        if verdict == "Passed":
            outcome.passed += 1
        elif verdict == "NotExecuted":
            outcome.skipped += 1
        else:
            message = r.find("%sOutput/%sErrorInfo/%sMessage" % (ns, ns, ns))
            stack = r.find("%sOutput/%sErrorInfo/%sStackTrace" % (ns, ns, ns))
            outcome.failures.append((r.get("testName"), (message.text or "") if message is not None else verdict,
                                     (stack.text or "") if stack is not None else ""))
    # A theory whose rows cannot be listed is one listed test with several
    # results under one id, so ids are what the listing can be held to.
    outcome.ran = len(ran)
    return collections.Counter(classes.get(i) for i in ran)


def run_group(group, dll, counts, results, minutes):
    outcome = Outcome(group)
    folder = os.path.join(results, "%s-%s" % (group.project, group.name))
    os.makedirs(folder)
    settings = os.path.join(folder, "group.runsettings")
    test_filter = "|".join("FullyQualifiedName~%s." % c for c in group.classes)
    with open(settings, "w", encoding="utf-8") as f:
        f.write("<RunSettings><RunConfiguration><TargetPlatform>x64</TargetPlatform><TreatNoTestsAsError>true</TreatNoTestsAsError>"
                "<TestCaseFilter>%s</TestCaseFilter></RunConfiguration></RunSettings>" % escape(test_filter))
    started = time.monotonic()
    with open(os.path.join(folder, "output.txt"), "wb") as log:
        p = subprocess.Popen(["dotnet", "vstest", dll, "--Settings:" + settings,
                              "--logger:trx;LogFileName=results.trx", "--ResultsDirectory:" + folder],
                             cwd=ROOT, env=child_environment(), stdin=subprocess.DEVNULL, stdout=log,
                             stderr=subprocess.STDOUT, creationflags=NO_WINDOW)
        try:
            code = p.wait(timeout=minutes * 60)
        except subprocess.TimeoutExpired:
            subprocess.run(["taskkill", "/T", "/F", "/PID", str(p.pid)], creationflags=NO_WINDOW,
                           stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
            code = p.wait()
            outcome.problems.append("it was still running after %d minutes and was stopped" % minutes)
    outcome.seconds = time.monotonic() - started

    with open(os.path.join(folder, "output.txt"), encoding="utf-8", errors="replace") as f:
        if "run was aborted" in f.read():
            outcome.problems.append("its test process died before the end")
    path = os.path.join(folder, "results.trx")
    if not os.path.exists(path):
        outcome.problems.append("its process ended with code %d and left no results" % code)
        return outcome
    try:
        ran = read_results(path, outcome)
    except ET.ParseError as e:
        outcome.problems.append("its results could not be read (%s)" % e)
        return outcome
    if outcome.ran == 0:
        outcome.problems.append("it started no tests")
    for c in sorted(set(group.classes) | set(ran), key=str):
        should = counts.get(c, 0) if c in group.classes else 0
        if ran[c] != should:
            outcome.problems.append("%s has %d listed tests and %d ran" % (c, should, ran[c]))
    if code != 0 and not outcome.failures and not outcome.problems:
        outcome.problems.append("every test in it passed but its process ended with code %d" % code)
    return outcome


def tell(outcome):
    g = outcome.group
    text = "%s: %d passed" % (g.title, outcome.passed)
    if outcome.failures:
        text += ", %d FAILED" % len(outcome.failures)
    if outcome.skipped:
        text += ", %d skipped" % outcome.skipped
    say("%s, %s." % (text, plural(round(outcome.seconds), "second")))
    for name, message, stack in outcome.failures:
        say("FAILED: %s\n%s" % (name, message.strip()))
        at = [line.strip() for line in stack.splitlines() if " in " in line]
        if at:
            say(at[0])
    for problem in outcome.problems:
        say("PROBLEM in %s: %s." % (g.title, problem))


# ------------------------------------------------------------------- the whole

def build(configuration):
    for project in ("JJFlexRadio.vbproj",) + tuple("%s/%s.csproj" % (p, p) for p in PROJECTS):
        say("Building %s." % project)
        code, out = output_of(["dotnet", "build", project, "-c", configuration, "-p:Platform=x64",
                               "--disable-build-servers", "-nodeReuse:false", "--verbosity", "quiet"])
        if code != 0:
            errors = sorted({line.strip() for line in out.splitlines() if ": error " in line})
            raise Refused("%s did not build.\n%s" % (project, "\n".join(errors[:20]) or out[-2000:]))


def run(args):
    started = time.monotonic()
    groups = [g for p in PROJECTS for g in read_list(p)]
    if args.list:
        for g in groups:
            say("%s, %s, %d test class%s: %s" % (g.title, {"beside": "runs beside the others", "alone": "runs alone at the end",
                                                    "never": "never run by this command"}[g.kind], len(g.classes),
                                                       "" if len(g.classes) == 1 else "es", g.about))
        return 0
    unknown = sorted(set(args.groups) - {g.name for g in groups})
    if unknown:
        raise Refused("There is no group called %s. The groups are: %s." % (
            ", ".join(unknown), ", ".join(dict.fromkeys(g.name for g in groups))))
    never = [g for g in groups if g.kind == "never"]
    asked_never = [g.name for g in never if g.name in args.groups]
    if asked_never:
        raise Refused("This command never runs %s." % ", ".join(asked_never))

    keep = tie_children_to_this_process()
    if args.build:
        build(args.configuration)

    from concurrent.futures import FIRST_COMPLETED, ThreadPoolExecutor, wait
    with ThreadPoolExecutor(len(PROJECTS)) as pool:
        found = dict(zip(PROJECTS, pool.map(lambda p: find_tests(p, args.configuration), PROJECTS)))
    problems = []
    for p in PROJECTS:
        problems += hold_list_to_assembly(p, [g for g in groups if g.project == p], found[p][1])
    if problems:
        raise Refused("\n".join(problems))
    for p in PROJECTS:
        newer = newer_source(p, found[p][0])
        if newer:
            say("Warning: %s changed after %s was built, so this run may be of older code." % (newer, p))

    chosen = [g for g in groups if g.kind != "never" and (not args.groups or g.name in args.groups)]
    beside = sorted((g for g in chosen if g.kind == "beside"), key=lambda g: -g.seconds)
    alone = [g for g in chosen if g.kind == "alone"]
    results = args.results or tempfile.mkdtemp(prefix="jjflex-run-tests-")
    if args.results:
        if os.path.exists(results) and os.listdir(results):
            raise Refused("The results folder %s is not empty." % results)
        os.makedirs(results, exist_ok=True)
    expected = sum(g.expected for g in chosen)
    say("Running %s side by side, up to %d at once, then %s alone at the end." % (
        plural(len(beside), "group"), args.at_once, len(alone) or "none"))

    outcomes = []

    def one(g):
        dll, counts = found[g.project]
        return run_group(g, dll, counts, results, args.minutes)

    def side_by_side(these, at_once):
        pool = ThreadPoolExecutor(at_once)
        waiting = {pool.submit(one, g) for g in these}
        while waiting:  # in short waits, so that Ctrl+C is answered at once
            finished, waiting = wait(waiting, timeout=0.5, return_when=FIRST_COMPLETED)
            for f in finished:
                outcomes.append(f.result())
                tell(outcomes[-1])

    side_by_side(beside, args.at_once)
    side_by_side(alone, 1)

    ran = sum(o.ran for o in outcomes)
    passed = sum(o.passed for o in outcomes)
    failed = sum(len(o.failures) for o in outcomes)
    skipped = sum(o.skipped for o in outcomes)
    broken = sum(len(o.problems) for o in outcomes)
    say()
    for g in () if args.groups else never:
        say("Not run, %s (%s), %d tests: %s." % (g.title, g.about, g.expected,
                                               ", ".join(c.rpartition(".")[2] for c in g.classes)))
    times = sum((o.times for o in outcomes), collections.Counter())
    slowest = times.most_common(args.slowest)
    if slowest:
        say("The %s:" % (plural(len(slowest), "slowest test") if len(slowest) > 1 else "slowest test"))
        for name, took in slowest:
            say("%.1f seconds: %s" % (took, name))
        say()
    warn_of_slow_tests(times, everything=not args.groups)
    if ran != expected:
        broken += 1
        say("PROBLEM: %d listed tests ran and %d should have." % (ran, expected))
    minutes, rest = divmod(round(time.monotonic() - started), 60)
    took = "%s %s" % (plural(minutes, "minute"), plural(rest, "second"))
    tail = ", %d skipped" % skipped if skipped else ""
    if failed or broken:
        for o in outcomes:
            for name, _, _ in o.failures:
                say("Failed: %s" % name)
            for problem in o.problems:
                say("Problem: %s, %s." % (o.group.title, problem))
        say("NOT PASSED: %d passed, %d failed%s, %s, in %s. %d of the %d listed tests ran. Results: %s" % (
            passed, failed, tail, plural(broken, "problem"), took, ran, expected, results))
        return 1
    if not args.results:
        shutil.rmtree(results, ignore_errors=True)
    say("PASSED: %d passed, none failed%s, in %s. All %d listed tests ran." % (passed, tail, took, expected))
    del keep
    return 0


def warn_of_slow_tests(times, everything):
    """Name each slow test that slow-tests.txt gives no reason for. Never a failure."""
    reasons = {}
    with open(SLOW_LIST, encoding="utf-8-sig") as f:
        for line in f:
            if line.strip() and not line.startswith("#"):
                name, _, reason = line.partition(" : ")
                reasons[name.strip()] = reason.strip()
    longest = {}
    for name, took in times.items():  # a theory's rows share one line in the list
        name = name.split("(")[0]
        longest[name] = max(took, longest.get(name, 0))
    said = ["%s took %.1f seconds and has no reason in slow-tests.txt." % (name, took)
            for name, took in sorted(longest.items(), key=lambda t: -t[1])
            if took > SLOW and not reasons.get(name)]
    if everything:
        said += ["slow-tests.txt names %s, which no longer runs." % name for name in reasons if name not in longest]
    for line in said:
        say("Warning: " + line)
    if said:
        say()


def main():
    a = argparse.ArgumentParser(description="Run the test suites side by side. No group names means every group.")
    a.add_argument("groups", nargs="*", help="the groups to run, by name")
    a.add_argument("--at-once", type=int, default=DEFAULT_AT_ONCE, help="how many processes at once (default %(default)s)")
    a.add_argument("--build", action="store_true", help="build the app and both test projects first")
    a.add_argument("--list", action="store_true", help="name the groups and stop")
    a.add_argument("--configuration", default="Debug")
    a.add_argument("--minutes", type=int, default=30, help="stop a group still running after this long (default %(default)s)")
    a.add_argument("--slowest", type=int, default=10, help="how many of the slowest tests to name at the end (default %(default)s)")
    a.add_argument("--results", help="an empty folder to keep every results file in")
    args = a.parse_args()
    if args.at_once < 1:
        a.error("--at-once must be 1 or more")
    try:
        sys.stdout.reconfigure(encoding="utf-8", errors="replace")
        return run(args)
    except Refused as e:
        say(str(e))
        say("NOT PASSED: the run was refused.")
        return 2


if __name__ == "__main__":
    code = 1
    try:
        code = main()
    except SystemExit as e:  # argparse: --help, or arguments it refused
        code = e.code if isinstance(e.code, int) else 1
    except KeyboardInterrupt:
        say("NOT PASSED: stopped.")
    except BaseException:
        traceback.print_exc()
        say("NOT PASSED: this command itself failed.")
    sys.stdout.flush()
    sys.stderr.flush()
    os._exit(code)  # and the job closes: nothing this started outlives it
