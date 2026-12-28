#!/usr/bin/env python3
"""The slowest tests, and how the time spreads, from the .trx results of a run.

    python tools/run-tests/test_times.py FOLDER_OR_TRX [...]
        [--top 50] [--raw FILE.csv]

Give it a folder that run-tests.py --results wrote, or any .trx files. Several
runs may be given, each as one argument: every figure is then the middle one of
the runs (the median), so one slow moment does not decide it. A test with
several results in one run, as a theory with rows, counts once for each row's
name. --raw writes one line for each test: seconds, group, project, class, name.
"""
import argparse
import collections
import csv
import glob
import os
import statistics
import sys
import xml.etree.ElementTree as ET

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
NS = "{http://microsoft.com/schemas/VisualStudio/TeamTest/2010}"


def seconds(text):
    h, m, s = (text or "0:0:0").split(":")
    return int(h) * 3600 + int(m) * 60 + float(s)


def groups_of_classes():
    groups = {}
    for path in glob.glob(os.path.join(ROOT, "*", "test-groups.txt")):
        project = os.path.basename(os.path.dirname(path))
        with open(path, encoding="utf-8-sig") as f:
            for line in f:
                name, colon, group = line.partition(" : ")
                if colon and not line.startswith(("#", "group ")):
                    groups[project, name.strip()] = "%s in %s" % (group.strip(), project)
    return groups


def one_run(path):
    files = [path] if os.path.isfile(path) else glob.glob(os.path.join(path, "**", "*.trx"), recursive=True)
    if not files:
        sys.exit("There are no .trx files in %s." % path)
    times = collections.Counter()
    for f in files:
        root = ET.parse(f).getroot()
        classes = {}  # test id: project and class
        for u in root.iter(NS + "UnitTest"):
            method = u.find(NS + "TestMethod")
            project = os.path.splitext(os.path.basename(method.get("codeBase").replace("\\", "/")))[0]
            classes[u.get("id")] = project, method.get("className")
        for r in root.iter(NS + "UnitTestResult"):
            times[classes[r.get("testId")] + (r.get("testName"),)] += seconds(r.get("duration"))
    return times


def main():
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("runs", nargs="+")
    parser.add_argument("--top", type=int, default=50)
    parser.add_argument("--raw")
    args = parser.parse_args()

    runs = [one_run(p) for p in args.runs]
    names = set().union(*runs)
    partial = sum(1 for n in names if any(n not in r for r in runs))
    times = {n: statistics.median([r[n] for r in runs if n in r]) for n in names}
    where = groups_of_classes()
    order = sorted(times, key=lambda n: (-times[n], n))
    total = sum(times.values())

    print("%d tests, %.0f seconds of test time added together, from %d run%s." % (
        len(times), total, len(runs), "" if len(runs) == 1 else "s"))
    if partial:
        print("%d tests are not in every run." % partial)
    for share in (0.5, 0.8, 0.9):
        so_far = count = 0
        for n in order:
            if so_far >= share * total:
                break
            so_far += times[n]
            count += 1
        print("%d tests make up %d percent of it." % (count, share * 100))
    for limit in (5, 1, 0.1):
        slow = [t for t in times.values() if t >= limit]
        print("%d tests take %g seconds or more, %.0f seconds together." % (len(slow), limit, sum(slow)))

    print("\nThe %d slowest tests." % min(args.top, len(order)))
    for n in order[:args.top]:
        print("%.1f seconds: %s in %s" % (times[n], n[2], n[0]))

    for title, key in (("group", lambda c: where.get(c, "in no list")), ("class", lambda c: "%s in %s" % (c[1], c[0]))):
        sums, counts = collections.Counter(), collections.Counter()
        for n, t in times.items():
            sums[key(n[:2])] += t
            counts[key(n[:2])] += 1
        shown = sums.most_common(None if title == "group" else args.top)
        print("\nSeconds in each %s%s." % (title, "" if title == "group" else ", the %d slowest" % len(shown)))
        for k, t in shown:
            print("%.1f seconds in %d tests: %s" % (t, counts[k], k))

    if args.raw:
        with open(args.raw, "w", encoding="utf-8", newline="") as f:
            out = csv.writer(f)
            out.writerow(["seconds", "group", "project", "class", "test"])
            for n in order:
                out.writerow(["%.4f" % times[n], where.get(n[:2], ""), n[0], n[1], n[2]])
        print("\nEvery test is in %s." % args.raw)


if __name__ == "__main__":
    main()
