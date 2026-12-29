"""Self-test of what run-tests.py holds a group's results to: which tests ran, by name.

    python tools/run-tests/test_names.py

Runs no tests: the results file each case gets is written here. Radios.Tests runs it.
"""
import collections
import importlib.util
import os
import sys
import tempfile
import types
from xml.sax.saxutils import quoteattr

sys.dont_write_bytecode = True
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
spec = importlib.util.spec_from_file_location("run_tests", os.path.join(HERE, "run-tests.py"))
run_tests = importlib.util.module_from_spec(spec)
spec.loader.exec_module(run_tests)

A, B, C = ('Some.Rows.Test(row: "%s")' % x for x in "abc")
PLAIN, CUT = "Some.Rows.Fact", 'Some.Rows.Test(row: "a long value"...)'


def results(names, same_id=False):
    rows = "".join('<UnitTestResult testId="%s" executionId="e%d" testName=%s outcome="Passed" duration="00:00:00.1"/>' % (
        "t" if same_id else "t%d" % i, i, quoteattr(n)) for i, n in enumerate(names))
    tests = "".join('<UnitTest id="%s"><TestMethod className="Some.Rows" name=%s/></UnitTest>' % (
        "t" if same_id else "t%d" % i, quoteattr(n.partition("Some.Rows.")[2])) for i, n in enumerate(names))
    return ('<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010"><Results>%s</Results>'
            '<TestDefinitions>%s</TestDefinitions><ResultSummary outcome="Completed"><Counters total="%d"/></ResultSummary>'
            '</TestRun>' % (rows, tests, len(names)))


def problems(listed, ran, same_id=False):
    """What run_group says of a group with these listed tests and these results."""
    with tempfile.TemporaryDirectory() as folder:
        def popen(args, **_):
            where = next(a for a in args if a.startswith("--ResultsDirectory:")).partition(":")[2]
            with open(os.path.join(where, "results.trx"), "w", encoding="utf-8") as f:
                f.write(results(ran, same_id))
            return types.SimpleNamespace(returncode=0)
        run_tests.subprocess = types.SimpleNamespace(Popen=popen, DEVNULL=None, STDOUT=None)
        run_tests.wait_or_stop = lambda p, limit: None
        group = types.SimpleNamespace(project="Radios.Tests", name="g", classes=["Some.Rows"])
        return run_tests.run_group(group, "x.dll", collections.Counter(listed), folder, 1, {}).problems


failed = 0


def check(what, said, *expected):
    global failed
    if len(said) != len(expected) or any(e not in s for e, s in zip(expected, said)):
        failed += 1
        print("FAILED: %s: it said %s" % (what, said or "nothing"))


check("every row ran", problems([PLAIN, A, B], [B, PLAIN, A]))
check("a row did not run", problems([A, B], [A]), B + " was listed and has no result")
check("another row ran in its place", problems([A, B], [A, C]),
      B + " was listed and has no result", C + " has a result and was not listed")
check("a test of another class is not asked for", problems([A, "Some.Other.Test"], [A]))
check("two rows that look alike, both ran", problems([CUT, CUT], [CUT, CUT]))
check("two rows that look alike, one ran", problems([CUT, CUT], [CUT]), CUT + " was listed and has no result")
check("rows found only while the test runs", problems(["Some.Rows.Test"], [A, B], same_id=True),
      "Some.Rows.Test: 1 test listed, and 2 results. Its rows are found only while it runs")
print("%d failed" % failed if failed else "all passed")
sys.exit(1 if failed else 0)
