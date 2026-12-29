"""Run the test suites side by side, one process a group, one total at the end.

    python tools/run-tests/run-tests.py                  build, then every group
    python tools/run-tests/run-tests.py fix-tool smartlink      only those groups
    python tools/run-tests/run-tests.py --list           name the groups and stop

README.md beside this file has the rest. Returns 0 only when every test in the
groups it ran did run and passed.
"""
import argparse
import collections
import ctypes
import json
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
PROJECT_FILES = ("JJFlexRadio.vbproj",) + tuple("%s/%s.csproj" % (p, p) for p in PROJECTS)
TOGETHER = "tools/run-tests/build-together.proj"  # builds PROJECT_FILES as one build
LIST_NAME = "test-groups.txt"
SLOW_LIST = "slow-tests.txt"
SKIP_LIST = "skipped-tests.txt"
SLOW = 5  # seconds
KINDS = ("beside", "alone", "never")
NEVER_RUN = ("JJFlexWpf.Tests", "needs-a-window")  # the one group of the kind never
DEFAULT_AT_ONCE = 12

BUILD_LIMIT = 30 * 60  # seconds
ASK_LIMIT = 5 * 60  # for a question to MSBuild, vstest or git
STOP_LIMIT = 15  # for each way of stopping a process

NO_WINDOW = 0x08000000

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
    """No JJFLEX_ setting reaches a build or a test from here. Some are a person's
    word (the desk is free, a radio is on), and some name one file for every process."""
    env = {name: value for name, value in os.environ.items() if not name.upper().startswith("JJFLEX_")}
    env["JJFLEX_SKIP_POSTBUILD_INSTALLER"] = "1"  # a Release build would make an installer
    env["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1"
    env["DOTNET_NOLOGO"] = "1"
    return env


def ended(process, limit):
    end = time.monotonic() + limit
    while process.poll() is None and time.monotonic() < end:
        try:
            process.wait(timeout=0.5)  # in short waits, so that Ctrl+C is answered at once
        except subprocess.TimeoutExpired:
            pass
    return process.poll() is not None


def wait_or_stop(process, limit):
    """None if it ended in time, else what happened. Never waits without an end."""
    if ended(process, limit):
        return None
    late = "still running after %s" % (plural(limit // 60, "minute") if limit >= 60 else plural(limit, "second"))
    try:
        with_children = subprocess.run(["taskkill", "/T", "/F", "/PID", str(process.pid)], creationflags=NO_WINDOW,
                                       stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL,
                                       stderr=subprocess.DEVNULL, timeout=STOP_LIMIT).returncode == 0
    except (OSError, subprocess.TimeoutExpired):
        with_children = False
    if not ended(process, STOP_LIMIT if with_children else 0):
        with_children = False
        try:
            process.kill()
        except OSError:
            pass
    if not ended(process, STOP_LIMIT):
        return late + ", and it could not be stopped. It may run on until this command ends"
    if not with_children:
        return late + ", and was stopped, but something it started may run on until this command ends"
    return late + ", and was stopped"


def output_of(args, limit=ASK_LIMIT):
    """Its exit code, and its two outputs apart: a warning is not part of an answer."""
    with tempfile.TemporaryFile() as out, tempfile.TemporaryFile() as err:  # not pipes: a child left over can hold a pipe open
        p = subprocess.Popen(args, cwd=ROOT, env=child_environment(), stdin=subprocess.DEVNULL,
                             stdout=out, stderr=err, creationflags=NO_WINDOW)
        late = wait_or_stop(p, limit)
        if late:
            raise Refused("%s was %s." % (" ".join(args[:3]), late))
        texts = []
        for f in (out, err):
            f.seek(0)
            texts.append(f.read().decode("utf-8", "replace"))
        return p.returncode, texts[0], texts[1]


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
                named = parts[0] == NEVER_RUN[1]
                if (parts[1] == "never") != named or named and project != NEVER_RUN[0]:
                    problems.append("%s: only %s has a group %s, and only that group is of the kind never." % ((where,) + NEVER_RUN))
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


def method_of(test):
    """Class and method of a listed test, without a theory's values."""
    return re.split(r"[(<]", test, maxsplit=1)[0]


def class_of(test):
    return method_of(test).rpartition(".")[0]


def read_reasons(file):
    """A list of tests with a written reason each: {(project, test): reason}."""
    reasons, project = {}, None
    with open(os.path.join(os.path.dirname(os.path.abspath(__file__)), file), encoding="utf-8-sig") as f:
        for number, raw in enumerate(f, 1):
            line = raw.strip()
            if not line or line.startswith("#"):
                continue
            if line.startswith("project ") and line[8:] in PROJECTS:
                project = line[8:]
                continue
            name, _, reason = (part.strip() for part in line.partition(" : "))
            if project is None or not name or not reason or (project, name) in reasons:
                raise Refused("%s line %d: under a line 'project name', each test is there once, as 'test : reason'." % (file, number))
            reasons[project, name] = reason
    return reasons


def without_values(test):
    """A theory's rows share one line in those lists."""
    return test.split("(")[0]


def titled(project, test):
    return test if test.startswith(project + ".") else "%s in %s" % (test, project)


def built_file(project_file, configuration):
    code, out, err = output_of(["dotnet", "msbuild", project_file, "-getProperty:TargetPath",
                                "-p:Configuration=" + configuration, "-p:Platform=x64", "-nodeReuse:false"])
    path = out.strip().splitlines()[-1].strip() if out.strip() else ""
    if code != 0 or not path.lower().endswith((".dll", ".exe")):
        raise Refused("MSBuild did not say where %s is built:\n%s" % (project_file, (out + err).strip()))
    return path


def find_tests(dll):
    """The tests the built assembly lists, by name, and how many have that name: a
    long value is shown cut short, so two rows of one theory can look alike."""
    code, out, err = output_of(["dotnet", "vstest", dll, "--ListTests"])
    rows = [line[4:] for line in out.splitlines() if line.startswith("    ")]
    if code != 0 or not rows:
        raise Refused("The tests in %s could not be listed:\n%s" % (dll, (out + err).strip()[-2000:]))
    return collections.Counter(rows)


def hold_list_to_assembly(project, groups, tests):
    listed = {c: g for g in groups for c in g.classes}
    in_class = collections.Counter()
    for test, n in tests.items():
        in_class[class_of(test)] += n
    problems = ["%s is in no group. Give it a line in %s/%s." % (c, project, LIST_NAME)
                for c in sorted(set(in_class) - set(listed))]
    problems += ["%s is listed in %s/%s, but the built tests have no such class." % (c, project, LIST_NAME)
                 for c in sorted(set(listed) - set(in_class))]
    for c, g in listed.items():
        g.expected += in_class[c]
    return problems


# ------------------------------------------------------------------- the build

def look_at(paths, folder):
    """Size and time of each file, or None for one that is gone."""
    seen = {}
    for path in paths:
        try:
            info = os.stat(os.path.join(folder, path))
            seen[path] = [info.st_size, info.st_mtime_ns]
        except FileNotFoundError:
            seen[path] = None
        except OSError as e:
            raise Refused("%s could not be looked at (%s), so nobody can say what the tests are built from." % (path, e))
    return seen


def sources():
    """Every file of the checkout that git does not ignore. All kinds: code, project
    and props files, but also wording, pages and libraries end up in what is built."""
    code, out, err = output_of(["git", "ls-files", "-z", "-co", "--exclude-standard"])
    names = [n for n in out.split("\0") if n]
    if code != 0 or not names:
        raise Refused("git could not name the source files, so nobody can say what the tests are built from:\n" + err.strip())
    return look_at(sorted(set(names)), ROOT)


def outputs(built):
    return look_at(sorted(os.path.join(folder, f) for path in built for folder, _, files in os.walk(os.path.dirname(path))
                          for f in files if f.lower().endswith((".dll", ".exe"))), ROOT)


def first_difference(before, now):
    return next((name for name in sorted(set(before) | set(now)) if before.get(name) != now.get(name)), None)


def note_beside(built):
    return os.path.join(os.path.dirname(built[-1]), "run-tests-built-from.json")


def build(configuration, built):
    """An ordinary build of the app and both test projects, and a note of what it was
    built from, for a later --no-build."""
    note = note_beside(built)
    if os.path.exists(note):
        os.remove(note)
    before = sources()
    say("Building %s." % ", ".join(PROJECT_FILES))
    code, out, err = output_of(["dotnet", "build", TOGETHER, "-m", "-c", configuration, "-p:Platform=x64",
                                "--disable-build-servers", "-nodeReuse:false", "--verbosity", "quiet"], BUILD_LIMIT)
    if code != 0:
        errors = sorted({line.strip() for line in out.splitlines() if ": error " in line})
        raise Refused("The build failed.\n%s" % ("\n".join(errors[:20]) or (out + err)[-2000:]))
    changed = first_difference(before, sources())
    if changed:
        raise Refused("%s changed while the tests were being built. Run it again." % changed)
    with open(note, "w", encoding="utf-8") as f:
        json.dump({"sources": before, "outputs": outputs(built)}, f)


def hold_to_last_build(built):
    """--no-build: only what this command built, from the files as they are now."""
    again = " Run it without --no-build."
    try:
        with open(note_beside(built), encoding="utf-8") as f:
            note = json.load(f)
    except (OSError, ValueError):
        raise Refused("Nothing here says what the built tests were built from." + again)
    changed = first_difference(note["sources"], sources())
    if changed:
        raise Refused("%s is not as it was when the tests were built." % changed + again)
    changed = first_difference(note["outputs"], outputs(built))
    if changed:
        raise Refused("%s is not as this command built it." % changed + again)


# --------------------------------------------------------------------- a group

class Outcome:
    def __init__(self, group):
        self.group, self.problems, self.failures = group, [], []
        self.passed = self.ran = self.answered = 0  # listed tests that ran; that ran or were skipped
        self.skipped = []  # names
        self.executions = []  # (execution id, name) of each result
        self.seconds = 0.0
        self.times = {}  # seconds in each test


def read_results(path, outcome):
    ns = "{http://microsoft.com/schemas/VisualStudio/TeamTest/2010}"
    root = ET.parse(path).getroot()
    ran, answered = set(), set()
    for r in root.iter(ns + "UnitTestResult"):
        name, verdict = r.get("testName"), r.get("outcome")
        answered.add(r.get("testId"))
        outcome.executions.append((r.get("executionId"), name))
        if verdict != "NotExecuted":
            ran.add(r.get("testId"))
            outcome.times[name] = max(outcome.times.get(name, 0), seconds(r.get("duration")))
        if verdict == "Passed":
            outcome.passed += 1
        elif verdict == "NotExecuted":
            outcome.skipped.append(name)
        else:
            message = r.find("%sOutput/%sErrorInfo/%sMessage" % (ns, ns, ns))
            stack = r.find("%sOutput/%sErrorInfo/%sStackTrace" % (ns, ns, ns))
            outcome.failures.append((name, (message.text or "") if message is not None else verdict,
                                     (stack.text or "") if stack is not None else ""))
    # A theory whose rows cannot be listed is one listed test with several results
    # under one id, so this counts ids; the names are held to the listing as well.
    outcome.ran, outcome.answered = len(ran), len(answered)
    summary = root.find(ns + "ResultSummary")
    counters = summary.find(ns + "Counters") if summary is not None else None
    said = summary.get("outcome") if summary is not None else "nothing"
    total = counters.get("total") if counters is not None else "nothing"
    if said not in ("Completed", "Failed"):
        outcome.problems.append("its results file says of the whole run: %s" % said)
    if total != str(len(outcome.executions)):
        outcome.problems.append("its results file gives %s as the total and holds %s" % (
            total, plural(len(outcome.executions), "result")))


def not_as_listed(listed, results):
    """Each test that was listed and has no result, or has a result and was not listed,
    row by row and by name: one row must not stand in for another. Said once a method."""
    differing = {}
    for sort, names in enumerate((listed - results, results - listed)):
        for name in names.elements():
            differing.setdefault(method_of(name), ([], []))[sort].append(name)
    problems = []
    for method, (missing, unlisted) in sorted(differing.items()):
        if missing == [method] and unlisted:
            problems.append("%s: 1 test listed, and %s. Its rows are found only while it runs, so nobody would notice a "
                            "missing one. Let each row be a plain value, such as a name the test looks its data up by"
                            % (method, plural(len(unlisted), "result")))
            continue
        for names, what in (missing, "was listed and has no result"), (unlisted, "has a result and was not listed"):
            if names:
                more = len(names) - 1
                problems.append("%s %s%s" % (sorted(names)[0], what, ", and %d more of %s" % (more, method) if more else ""))
    return problems


def run_group(group, dll, tests, results, minutes, may_skip):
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
        late = wait_or_stop(p, minutes * 60)
        if late:
            outcome.problems.append("it was " + late)
    code = p.returncode
    outcome.seconds = time.monotonic() - started

    with open(os.path.join(folder, "output.txt"), encoding="utf-8", errors="replace") as f:
        if re.search("run (was )?aborted", f.read(), re.IGNORECASE):
            outcome.problems.append("its test process died before the end")
    path = os.path.join(folder, "results.trx")
    if not os.path.exists(path):
        outcome.problems.append("it left no results" if late else "its process ended with code %d and left no results" % code)
        return outcome
    try:
        read_results(path, outcome)
    except ET.ParseError as e:
        outcome.problems.append("its results could not be read (%s)" % e)
        return outcome
    if outcome.ran == 0:
        outcome.problems.append("it started no tests")
    for name in outcome.skipped:
        if (group.project, without_values(name)) not in may_skip:
            outcome.problems.append("%s was skipped, and %s gives no reason for it" % (name, SKIP_LIST))
    outcome.problems += not_as_listed(
        collections.Counter({t: n for t, n in tests.items() if class_of(t) in group.classes}),
        collections.Counter(name for _, name in outcome.executions))
    if code != 0 and not outcome.failures and not outcome.problems:
        outcome.problems.append("every test in it passed but its process ended with code %d" % code)
    return outcome


def tell(outcome):
    g = outcome.group
    text = "%s: %d passed" % (g.title, outcome.passed)
    if outcome.failures:
        text += ", %d FAILED" % len(outcome.failures)
    if outcome.skipped:
        text += ", %d skipped" % len(outcome.skipped)
    say("%s, %s." % (text, plural(round(outcome.seconds), "second")))
    for name, message, stack in outcome.failures:
        say("FAILED: %s\n%s" % (name, message.strip()))
        at = [line.strip() for line in stack.splitlines() if " in " in line]
        if at:
            say(at[0])
    for problem in outcome.problems:
        say("PROBLEM in %s: %s." % (g.title, problem))


# ------------------------------------------------------------------- the whole

def run(args):
    started = time.monotonic()
    groups = [g for p in PROJECTS for g in read_list(p)]
    slow_reasons, may_skip = read_reasons(SLOW_LIST), read_reasons(SKIP_LIST)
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
    from concurrent.futures import FIRST_COMPLETED, ThreadPoolExecutor, wait
    with ThreadPoolExecutor(len(PROJECT_FILES)) as pool:
        built = list(pool.map(lambda p: built_file(p, args.configuration), PROJECT_FILES))
        if args.no_build:
            hold_to_last_build(built)
        else:
            build(args.configuration, built)
        dlls = dict(zip(PROJECTS, built[1:]))
        found = dict(zip(PROJECTS, pool.map(lambda p: (dlls[p], find_tests(dlls[p])), PROJECTS)))
    problems = []
    for p in PROJECTS:
        problems += hold_list_to_assembly(p, [g for g in groups if g.project == p], found[p][1])
    if problems:
        raise Refused("\n".join(problems))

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
        dll, tests = found[g.project]
        return run_group(g, dll, tests, results, args.minutes, may_skip)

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
    skipped = sum(len(o.skipped) for o in outcomes)
    broken = sum(len(o.problems) for o in outcomes)
    say()
    for g in () if args.groups else never:
        say("Not run, %s (%s), %d tests: %s." % (g.title, g.about, g.expected,
                                               ", ".join(c.rpartition(".")[2] for c in g.classes)))
    times = {}
    for o in outcomes:
        times.update({(o.group.project, name): took for name, took in o.times.items()})
    slowest = sorted(times.items(), key=lambda t: -t[1])[:args.slowest]
    if slowest:
        say("The %s:" % (plural(len(slowest), "slowest test") if len(slowest) > 1 else "slowest test"))
        for (project, name), took in slowest:
            say("%.1f seconds: %s" % (took, titled(project, name)))
        say()
    skips = {(o.group.project, without_values(name)) for o in outcomes for name in o.skipped}
    warn(times, slow_reasons, [] if args.groups else sorted(set(may_skip) - skips), everything=not args.groups)
    more = []
    executions = collections.Counter()
    for o in outcomes:
        for execution, name in o.executions:
            executions[execution] += 1
            if not execution or executions[execution] == 2:
                more.append("a result of %s %s" % (titled(o.group.project, name), "is there twice" if execution else "has no id of its own"))
    answered = sum(o.answered for o in outcomes)
    if answered != expected:
        more.append("%d listed tests have a result and %d should have" % (answered, expected))
    for problem in more:
        say("PROBLEM: %s." % problem)
    broken += len(more)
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
    say("PASSED: %d passed, none failed%s, in %s. %s." % (
        passed, tail, took, "All %d listed tests ran" % expected if ran == expected
        else "%d of the %d listed tests ran, and %s says why the others did not" % (ran, expected, SKIP_LIST)))
    del keep
    return 0


def warn(times, reasons, not_skipped, everything):
    """Name each slow test that slow-tests.txt gives no reason for, and each line of
    the two lists that no longer fits. Never a failure."""
    longest = {}
    for (project, name), took in times.items():
        key = project, without_values(name)
        longest[key] = max(took, longest.get(key, 0))
    said = ["%s took %.1f seconds and has no reason in %s." % (titled(*key), took, SLOW_LIST)
            for key, took in sorted(longest.items(), key=lambda t: -t[1]) if took > SLOW and key not in reasons]
    if everything:
        said += ["%s names %s, which no longer runs." % (SLOW_LIST, titled(*key)) for key in reasons if key not in longest]
    said += ["%s names %s, which was not skipped." % (SKIP_LIST, titled(*key)) for key in not_skipped]
    for line in said:
        say("Warning: " + line)
    if said:
        say()


def main():
    a = argparse.ArgumentParser(description="Run the test suites side by side. No group names means every group.")
    a.add_argument("groups", nargs="*", help="the groups to run, by name")
    a.add_argument("--at-once", type=int, default=DEFAULT_AT_ONCE, help="how many processes at once (default %(default)s)")
    a.add_argument("--no-build", action="store_true", help="use what this command built last; refused when a file has changed since")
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
