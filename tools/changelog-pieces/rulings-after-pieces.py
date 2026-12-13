"""List every changelog piece whose task was ruled on after the piece was last written (#1383).

A changelog piece (docs/changelog.d/*.md) names its tasks in its front matter. This
reads each named task's entry in the task register and lists every piece whose task
has a dated RULED line later than the piece's own date, so the piece can be read
against the ruling before any tester list or release is drafted from it.

The front matter is read with the same FORMAT rules as Radios.Tests/ChangelogPieces.cs
(a port of its Parse): a first line of three dashes, a closing line of three dashes, one
"name: value" per line with the value trimmed, known fields once each, lists in flow style
and never empty, each item's shape, a valid confirmed: date wherever settings are recorded,
some text below the header and no task number in it. Whether a named setting, key or
spoken line exists in the code is the tests' job, not this script's. A piece with any
format problem is REPORTED with the problems, never skipped: its rulings were not checked.

The piece's date is when the last COMMITTED change to the piece's TEXT (the lines below
the front matter) was made. A commit that changed only the front matter does not count,
so the commit that first gave every piece its front matter (2026-12-12) moves no date.
Uncommitted edits to the text do not move it either (a blank line added to a draft must
not hide a ruling); pieces with uncommitted text changes, and new pieces not yet
committed, are listed in their own section. The piece's confirmed: date is NOT used: it
records only when the recorded setting defaults were last checked, and a piece can be
checked against its defaults and still be wrong about a ruling. A listed piece leaves
the list when its rewritten text is committed.

A ruling's date is the first date within a few words after the word RULED on its line
("RULED, Noel 2026-12-11 14:55", "RULED BY NOEL 2026-08-26"), else the nearest date
before RULED on the same line ("**2026-12-12 22:06, RULED by Noel"); a date inside a
file name does not count. Where the ruling gives a time, it is compared with the
commit's time; a ruling dated the same day as the piece with no time is listed
separately. "NOT RULED" and "HAS NOT RULED" are skipped.

It also prints every RULED line it could not date (the register writes rulings in many
shapes, and some carry only a time), and every task it could not find. Those need a
person's eye; nothing here decides them.

Usage, from anywhere:
  python -I tools/changelog-pieces/rulings-after-pieces.py
  python -I tools/changelog-pieces/rulings-after-pieces.py --register <tasks.md> [--register <tasks-archive.md>]

By default it reads tasks.md and tasks-archive.md from C:/dev/jjf-private/planning/active/.
--repo points it at another checkout (its self-test uses that). Exit code 0 when it ran
(a list is a list, not a failure); 2 when a register file is missing.
Its self-test: python -I tools/changelog-pieces/test_rulings_after_pieces.py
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
FIELDS = ('tasks', 'settings', 'keys', 'spoken', 'menus', 'confirmed')
# A date inside a file name (for-claude/2026-11-26-night-questions.md) is not a ruling's date.
DATE = re.compile(r'(?<![/\w-])(20\d\d-\d\d-\d\d)(?![\w-])(?:[ T,]+(\d\d:\d\d))?')
RULED = re.compile(r'\bRULED\b')
# How far after the word RULED a date may sit and still be read as the ruling's date:
# "RULED, Noel 2026-12-11 14:55:" and "RULED BY NOEL 2026-08-26" both fit.
DATE_WINDOW = 40


def clean_git_env():
    """This process's environment without the GIT_ variables that point git at another
    repository, index or object store. A hook or launcher can export GIT_DIR and
    GIT_WORK_TREE, and git -C does not override them, so a survey run from one would
    read the wrong repository."""
    env = dict(os.environ)
    for name in ('GIT_DIR', 'GIT_WORK_TREE', 'GIT_INDEX_FILE', 'GIT_OBJECT_DIRECTORY',
                 'GIT_ALTERNATE_OBJECT_DIRECTORIES', 'GIT_COMMON_DIR', 'GIT_NAMESPACE',
                 'GIT_CEILING_DIRECTORIES', 'GIT_DISCOVERY_ACROSS_FILESYSTEM', 'GIT_PREFIX'):
        env.pop(name, None)
    return env


def git(repo, *args):
    r = subprocess.run(['git', '-C', repo] + list(args), capture_output=True,
                       text=True, encoding='utf-8', errors='replace', env=clean_git_env())
    return r.stdout if r.returncode == 0 else None


def normalise(text):
    if text.startswith('\ufeff'):
        text = text[1:]
    return text.replace('\r\n', '\n')


def split_front_matter(text):
    """(header lines, body), or (None, text) when there is no complete header.
    The same rule as ChangelogPieces.Parse: the first line is exactly three dashes and
    the header closes at the next line that is exactly three dashes."""
    lines = normalise(text).split('\n')
    if not lines or lines[0] != '---':
        return None, normalise(text)
    for i in range(1, len(lines)):
        if lines[i] == '---':
            return lines[1:i], '\n'.join(lines[i + 1:])
    return None, normalise(text)


def flow_list(value):
    """The items of a flow-style list, or None when the value is not one. The same
    algorithm as ChangelogPieces.FlowList."""
    if not (value.startswith('[') and value.endswith(']')):
        return None
    inner = value[1:-1]
    items = []
    if inner.strip() == '':
        return items
    i = 0
    while i <= len(inner):
        while i < len(inner) and inner[i] == ' ':
            i += 1
        if i < len(inner) and inner[i] == '"':
            end = inner.find('"', i + 1)
            if end < 0:
                return None
            item = inner[i + 1:end]
            i = end + 1
            while i < len(inner) and inner[i] == ' ':
                i += 1
            if i < len(inner) and inner[i] != ',':
                return None
        else:
            end = inner.find(',', i)
            if end < 0:
                end = len(inner)
            item = inner[i:end].strip()
            if '"' in item:
                return None
            i = end
        if item == '':
            return None
        items.append(item)
        if i >= len(inner):
            break
        i += 1
        if i >= len(inner):
            return None
    return items


def header_problems(text):
    """(tasks, confirmed, problems): every problem ChangelogPieces.Parse would report
    about the header's FORMAT and the text below it (the shape of each item, empty lists,
    a setting without confirmed:, an impossible date, an empty text, a task number in
    the text). Whether a named setting, key or spoken line EXISTS is the tests' job; this
    reads no code. A piece with any problem is reported and its rulings are not checked."""
    header, body = split_front_matter(text)
    if header is None:
        lines = normalise(text).split('\n')
        if lines and lines[0] == '---':
            return [], None, ['its front matter has no closing line of three dashes']
        return [], None, ['it has no front matter: the first line must be three dashes']
    problems, tasks, confirmed, seen, settings = [], [], None, set(), 0
    for n, line in enumerate(header, 1):
        m = re.match(r'^([a-z]+): (.+)$', line)
        if not m:
            problems.append('front matter line %d is not "name: value": "%s"' % (n, line))
            continue
        field, value = m.group(1), m.group(2).strip()
        if field not in FIELDS:
            problems.append("unknown field '%s'" % field)
            continue
        if field in seen:
            problems.append("field '%s' appears twice" % field)
            continue
        seen.add(field)
        if field == 'confirmed':
            try:
                if not re.match(r'^\d{4}-\d{2}-\d{2}$', value):
                    raise ValueError(value)
                datetime.datetime.strptime(value, '%Y-%m-%d')
                confirmed = value
            except ValueError:
                problems.append('confirmed: must be a date written yyyy-MM-dd, not "%s"' % value)
            continue
        items = flow_list(value)
        if items is None:
            problems.append('%s: is not a flow-style list in square brackets' % field)
            continue
        if not items:
            problems.append('%s: is an empty list; leave the field out instead' % field)
            continue
        for item in items:
            if field == 'tasks':
                if re.match(r'^[1-9][0-9]*$', item):
                    tasks.append(int(item))
                else:
                    problems.append('tasks: "%s" is not a register number' % item)
            elif field == 'settings':
                if re.match(r'^[A-Za-z_][A-Za-z0-9_]*\.[A-Za-z_][A-Za-z0-9_]* = .+$', item):
                    settings += 1
                else:
                    problems.append('settings: "%s" is not "Type.Property = default"' % item)
            elif field == 'keys':
                if not (re.match(r'^[A-Za-z_][A-Za-z0-9_]*$', item) or
                        (item.startswith('JJ key, ') and len(item) > len('JJ key, '))):
                    problems.append('keys: "%s" is neither a CommandValues name nor "JJ key, <letters>"' % item)
            elif field == 'spoken':
                if not re.match(r'^[A-Za-z0-9_]+(\.[A-Za-z0-9_]+)+$', item):
                    problems.append('spoken: "%s" is not a Lexicon key' % item)
    if 'tasks' not in seen:
        problems.append('it names no task')
    if settings and confirmed is None and not any(p.startswith('confirmed:') for p in problems):
        problems.append('it records settings but has no confirmed: date')
    if body.strip() == '':
        problems.append('it has front matter but no text below it')
    number = re.search(r'(?<![\w&])#[0-9]+', body)
    if number:
        problems.append('its text names a task number (%s)' % number.group(0))
    return tasks, confirmed, problems


def committed_body_date(repo, rel):
    """(when, sha, pending): when the last COMMITTED change to the piece's text below
    its front matter was made, as 'YYYY-MM-DD HH:MM' local time, with its short sha;
    and a sentence when the working tree's text differs from the last commit's (or the
    piece is not committed at all), else None. when is None for a piece never committed."""
    with open(os.path.join(repo, rel), encoding='utf-8', newline='') as f:
        working = split_front_matter(f.read())[1]
    log = git(repo, 'log', '--date=format-local:%Y-%m-%d %H:%M', '--format=%H%x09%cd', '--', rel) or ''
    commits = [l.split('\t') for l in log.splitlines() if '\t' in l]
    if not commits:
        return None, None, 'not yet committed'
    bodies = []
    for sha, _ in commits:
        shown = git(repo, 'show', sha + ':' + rel)
        bodies.append(split_front_matter(shown)[1] if shown is not None else None)
    pending = None
    if bodies[0] is not None and bodies[0] != working:
        pending = 'its text has uncommitted changes'
    for i, (sha, day) in enumerate(commits):
        older = bodies[i + 1] if i + 1 < len(bodies) else None
        if bodies[i] is not None and bodies[i] != older:
            return day, sha[:8], pending
    return commits[-1][1], commits[-1][0][:8], pending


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


def survey(repo, register):
    """Everything the report prints, as lists, so the self-test can read it."""
    folder = os.path.join(repo, PIECES)
    names = sorted(n for n in os.listdir(folder) if n.endswith('.md')) if os.path.isdir(folder) else []
    r = {'later': [], 'same_day': [], 'undated': [], 'missing': [], 'unreadable': [], 'pending': [], 'pieces': len(names)}
    seen_undated = set()
    for name in names:
        rel = PIECES + '/' + name
        with open(os.path.join(repo, rel), encoding='utf-8', newline='') as f:
            tasks, confirmed, problems = header_problems(f.read())
        if problems:
            r['unreadable'].append((name, '; '.join(problems)))
            continue
        written, sha, pending = committed_body_date(repo, rel)
        if pending:
            r['pending'].append((name, pending))
        if written is None:
            continue
        written_day = written[:10]
        for task in tasks:
            if task not in register:
                r['missing'].append((name, task))
                continue
            for day, time, line in rulings(register[task]):
                if day is None:
                    if (name, task, line) not in seen_undated:
                        seen_undated.add((name, task, line))
                        r['undated'].append((name, task, line))
                elif time is not None and day + ' ' + time > written:
                    r['later'].append((name, task, day + ' ' + time, written, sha, confirmed, line))
                elif time is None and day > written_day:
                    r['later'].append((name, task, day, written, sha, confirmed, line))
                elif time is None and day == written_day:
                    r['same_day'].append((name, task, day, written, line))
    return r


def main(argv=None):
    if hasattr(sys.stdout, 'reconfigure'):
        sys.stdout.reconfigure(encoding='utf-8', errors='replace')
    ap = argparse.ArgumentParser(description=__doc__.split('\n')[0])
    ap.add_argument('--register', action='append', help='a task register file (repeat for each)')
    ap.add_argument('--repo', default=REPO, help='the checkout to read (default: this one)')
    args = ap.parse_args(argv)
    r = survey(args.repo, load_register(args.register or DEFAULT_REGISTER))

    print('Pieces read: %d' % r['pieces'])
    print('')
    print('Pieces whose header could not be read, so their rulings were NOT checked: %d' % len(r['unreadable']))
    for name, problem in r['unreadable']:
        print('  %s: %s' % (name, problem))
    print('')
    print('Pieces whose task was ruled on after the piece\'s committed text: %d' % len(r['later']))
    for name, task, day, written, sha, confirmed, line in r['later']:
        print('')
        print('%s, task %d: ruled %s; the piece\'s text was last committed %s (%s%s).'
              % (name, task, day, written, sha, ', confirmed ' + confirmed if confirmed else ''))
        print('  ' + line)
    print('')
    print('Pieces with uncommitted text, dated by their last commit above (a new piece is checked once committed): %d' % len(r['pending']))
    for name, why in r['pending']:
        print('  %s: %s' % (name, why))
    print('')
    print('Rulings dated the same day as the piece, with no time to order them, to check by eye: %d' % len(r['same_day']))
    for name, task, day, written, line in r['same_day']:
        print('  %s, task %d: ruled %s, piece %s: %s' % (name, task, day, written, line))
    print('')
    print('RULED lines with no date this could read, to check by eye: %d' % len(r['undated']))
    for name, task, line in r['undated']:
        print('  %s, task %d: %s' % (name, task, line))
    if r['missing']:
        print('')
        print('Tasks named by a piece and found in no register file: %d' % len(r['missing']))
        for name, task in r['missing']:
            print('  %s names task %d' % (name, task))
    return 0


if __name__ == '__main__':
    sys.exit(main())
