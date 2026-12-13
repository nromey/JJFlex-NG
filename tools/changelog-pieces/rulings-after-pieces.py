"""List every changelog piece whose task was ruled on after the piece was last written (#1383).

A changelog piece (docs/changelog.d/*.md) names its tasks in its front matter. This
reads each named task's entry in the task register and lists every piece whose task
has a dated RULED line later than the piece's own date, so the piece can be read
against the ruling before any tester list or release is drafted from it.

The piece's date is when the last commit that changed the piece's TEXT (the lines below
the front matter) was made. A commit that changed only the front matter does not count,
so the commit that first gave every piece its front matter (2026-12-12) moves no date.
Text changed in the working tree and not yet committed counts as now. The piece's
confirmed: date is NOT used: it records only when the recorded setting defaults were last
checked, and a piece can be checked against its defaults and still be wrong about a
ruling. A listed piece leaves the list when its text is rewritten.

A ruling's date is the first date within a few words after the word RULED on its line
("RULED, Noel 2026-12-11 14:55", "RULED BY NOEL 2026-08-26"), else the nearest date
before RULED on the same line ("**2026-12-12 22:06, RULED by Noel"). Where the ruling
gives a time and the piece's commit has one, both are compared; a ruling dated the same
day as the piece with no time is listed separately. "NOT RULED" and "HAS NOT RULED" are
skipped.

It also prints every RULED line it could not date (the register writes rulings in many
shapes, and some carry only a time), and every task it could not find. Those need a
person's eye; nothing here decides them.

Usage, from anywhere:
  python -I tools/changelog-pieces/rulings-after-pieces.py
  python -I tools/changelog-pieces/rulings-after-pieces.py --register <tasks.md> [--register <tasks-archive.md>]

By default it reads tasks.md and tasks-archive.md from C:/dev/jjf-private/planning/active/.
Exit code 0 always when it ran (a list is a list, not a failure); 2 when a register file
is missing.
"""
import argparse
import datetime
import os
import re
import subprocess
import sys

REPO = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..'))
PIECES = 'docs/changelog.d'
DEFAULT_REGISTER = ['C:/dev/jjf-private/planning/active/tasks.md',
                    'C:/dev/jjf-private/planning/active/tasks-archive.md']
# A date inside a file name (for-claude/2026-11-26-night-questions.md) is not a ruling's date.
DATE = re.compile(r'(?<![/\w-])(20\d\d-\d\d-\d\d)(?![\w-])(?:[ T,]+(\d\d:\d\d))?')
RULED = re.compile(r'\bRULED\b')
# How far after the word RULED a date may sit and still be read as the ruling's date:
# "RULED, Noel 2026-12-11 14:55:" and "RULED BY NOEL 2026-08-26" both fit.
DATE_WINDOW = 40


def git(*args, check=True):
    r = subprocess.run(['git', '-C', REPO] + list(args), capture_output=True,
                       text=True, encoding='utf-8', errors='replace')
    if check and r.returncode != 0:
        return None
    return r.stdout


def split_front_matter(text):
    """(front matter lines, body) or (None, text) when the piece has none."""
    text = text.lstrip('\ufeff').replace('\r\n', '\n')
    lines = text.split('\n')
    if not lines or lines[0] != '---':
        return None, text
    for i in range(1, len(lines)):
        if lines[i] == '---':
            return lines[1:i], '\n'.join(lines[i + 1:])
    return None, text


def tasks_of(front):
    for line in front or []:
        m = re.match(r'^tasks: \[(.*)\]$', line)
        if m:
            return [int(x.strip().strip('"')) for x in m.group(1).split(',') if x.strip().strip('"').isdigit()]
    return []


def confirmed_of(front):
    for line in front or []:
        m = re.match(r'^confirmed: (20\d\d-\d\d-\d\d)$', line)
        if m:
            return m.group(1)
    return None


def body_date(rel):
    """When the last commit that changed the piece's text below its front matter was made,
    as 'YYYY-MM-DD HH:MM' in this machine's local time (the register's times are local)."""
    today = datetime.datetime.now().strftime('%Y-%m-%d %H:%M')
    with open(os.path.join(REPO, rel), encoding='utf-8') as f:
        working = split_front_matter(f.read())[1]
    log = git('log', '--date=format-local:%Y-%m-%d %H:%M', '--format=%H%x09%cd', '--', rel) or ''
    commits = [l.split('\t') for l in log.splitlines() if '\t' in l]
    if not commits:
        return today, 'not yet committed'
    bodies = []
    for sha, _ in commits:
        shown = git('show', sha + ':' + rel, check=False)
        bodies.append(split_front_matter(shown)[1] if shown is not None else None)
    if bodies[0] is not None and bodies[0] != working:
        return today, 'text changed in the working tree'
    for i, (sha, day) in enumerate(commits):
        older = bodies[i + 1] if i + 1 < len(bodies) else None
        if bodies[i] is not None and bodies[i] != older:
            return day, sha[:8]
    return commits[-1][1], commits[-1][0][:8]


def load_register(paths):
    """Task number -> list of (line text) for its whole entry."""
    entries = {}
    for path in paths:
        if not os.path.exists(path):
            print('Register file not found: ' + path, file=sys.stderr)
            sys.exit(2)
        with open(path, encoding='utf-8', errors='replace') as f:
            lines = f.read().split('\n')
        heads = [i for i, l in enumerate(lines) if l.startswith('### ')]
        for n, start in enumerate(heads):
            end = heads[n + 1] if n + 1 < len(heads) else len(lines)
            block = lines[start:end]
            status = next((l for l in block if re.match(r'^> #\d+ \u00b7', l)), None)
            if status:
                num = int(re.match(r'^> #(\d+) ', status).group(1))
                entries.setdefault(num, []).extend(block)
    return entries


def rulings(block):
    """(date or None, time or None, the line, trimmed) for every RULED in a task's entry."""
    out = []
    for line in block:
        for m in RULED.finditer(line):
            if re.search(r'\bNOT\s+$', line[:m.start()], re.I):
                continue   # "NOT RULED", "HAS NOT RULED IT"
            after = line[m.end():m.end() + DATE_WINDOW]
            d = DATE.search(after)
            if d is None:
                before = list(DATE.finditer(line[:m.start()]))
                d = before[-1] if before else None
            item = (d.group(1) if d else None, d.group(2) if d else None, line.strip()[:200])
            if item not in out:
                out.append(item)
    return out


def main():
    if hasattr(sys.stdout, 'reconfigure'):
        sys.stdout.reconfigure(encoding='utf-8', errors='replace')
    ap = argparse.ArgumentParser(description=__doc__.split('\n')[0])
    ap.add_argument('--register', action='append', help='a task register file (repeat for each)')
    args = ap.parse_args()
    register = load_register(args.register or DEFAULT_REGISTER)

    rels = sorted(PIECES + '/' + n for n in os.listdir(os.path.join(REPO, PIECES)) if n.endswith('.md'))
    later, same_day, undated, missing, no_front = [], [], [], [], []
    seen_undated = set()
    for rel in rels:
        with open(os.path.join(REPO, rel), encoding='utf-8') as f:
            front, _ = split_front_matter(f.read())
        if front is None:
            no_front.append(rel)
            continue
        written, how = body_date(rel)
        confirmed = confirmed_of(front)
        piece_stamp = written
        piece_day = piece_stamp[:10]
        for task in tasks_of(front):
            if task not in register:
                missing.append((rel, task))
                continue
            for day, time, line in rulings(register[task]):
                if day is None:
                    if (rel, task, line) not in seen_undated:
                        seen_undated.add((rel, task, line))
                        undated.append((rel, task, line))
                elif time is not None and day + ' ' + time > piece_stamp:
                    later.append((rel, task, day + ' ' + time, piece_stamp, how, confirmed, line))
                elif time is None and day > piece_day:
                    later.append((rel, task, day, piece_stamp, how, confirmed, line))
                elif time is None and day == piece_day:
                    same_day.append((rel, task, day, piece_stamp, line))

    print('Pieces whose task was ruled on after the piece was last written: %d' % len(later))
    for rel, task, day, piece_date, how, confirmed, line in later:
        print('')
        print('%s, task %d: ruled %s; the piece is dated %s (text last changed in %s%s).'
              % (os.path.basename(rel), task, day, piece_date, how,
                 ', confirmed ' + confirmed if confirmed else ''))
        print('  ' + line)
    print('')
    print('Rulings dated the same day as the piece, with no time to order them, to check by eye: %d' % len(same_day))
    for rel, task, day, piece_stamp, line in same_day:
        print('  %s, task %d: ruled %s, piece %s: %s' % (os.path.basename(rel), task, day, piece_stamp, line))
    print('')
    print('RULED lines with no date this could read, to check by eye: %d' % len(undated))
    for rel, task, line in undated:
        print('  %s, task %d: %s' % (os.path.basename(rel), task, line))
    if missing:
        print('')
        print('Tasks named by a piece and found in no register file: %d' % len(missing))
        for rel, task in missing:
            print('  %s names task %d' % (os.path.basename(rel), task))
    if no_front:
        print('')
        print('Pieces with no front matter, so no task to check: %d' % len(no_front))
        for rel in no_front:
            print('  ' + os.path.basename(rel))
    return 0


if __name__ == '__main__':
    sys.exit(main())
