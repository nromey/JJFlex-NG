"""Self-test for rulings-after-pieces.py (#1383). Builds a throwaway git repository with
pieces committed on chosen dates and a throwaway register, runs the survey, and checks
what it lists. Radios.Tests/ChangelogSealScriptTests runs it.

  python -I tools/changelog-pieces/test_rulings_after_pieces.py

Prints one line per check and "OK <n> checks" at the end; exit code 1 on any failure.
"""
import importlib.util
import os
import shutil
import subprocess
import sys
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
spec = importlib.util.spec_from_file_location('seal', os.path.join(HERE, 'rulings-after-pieces.py'))
seal = importlib.util.module_from_spec(spec)
spec.loader.exec_module(seal)

REGISTER = """# Register

### #100 - a task ruled on after its piece

> #100 · OPEN · opened 2026-01-01

**RULED, Noel 2026-02-01 (J1):** the piece's sentence is now wrong.

### #200 - a task with no ruling

> #200 · OPEN · opened 2026-01-01

Nothing ruled here.
"""

FAILURES = []
CHECKS = [0]


def check(what, ok):
    CHECKS[0] += 1
    print(('ok    ' if ok else 'FAIL  ') + what)
    if not ok:
        FAILURES.append(what)


def run(repo, *args, date=None):
    env = dict(os.environ)
    if date:
        env['GIT_COMMITTER_DATE'] = date
        env['GIT_AUTHOR_DATE'] = date
    subprocess.run(['git', '-C', repo, '-c', 'user.name=test', '-c', 'user.email=test@example.invalid',
                    '-c', 'commit.gpgsign=false', '-c', 'core.autocrlf=false'] + list(args),
                   check=True, capture_output=True, env=env)


def write(repo, name, text):
    path = os.path.join(repo, 'docs', 'changelog.d', name)
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, 'w', encoding='utf-8', newline='') as f:
        f.write(text)


def later_names(r):
    return sorted(set(item[0] for item in r['later']))


def main():
    root = tempfile.mkdtemp(prefix='jjf-1383-seal-')
    try:
        reg_path = os.path.join(root, 'tasks.md')
        with open(reg_path, 'w', encoding='utf-8') as f:
            f.write(REGISTER)
        register = seal.load_register([reg_path])
        repo = os.path.join(root, 'repo')
        os.makedirs(repo)

        # An absent folder (a fold consumed every piece) is an empty survey, not a crash.
        run(repo, 'init', '-q')
        r = seal.survey(repo, register)
        check('an absent folder reads as no pieces', r['pieces'] == 0 and not r['unreadable'])

        good = '---\ntasks: [100]\n---\n- Old sentence.\n'
        write(repo, 'plain.md', good)
        write(repo, 'trailing.md', '---\ntasks: [100] \n---\n- Old sentence.\n')
        write(repo, 'draft.md', good)
        write(repo, 'rewritten.md', good)
        write(repo, 'quiet.md', '---\ntasks: [200]\n---\n- A sentence.\n')
        write(repo, 'noheader.md', '- No header at all.\n')
        write(repo, 'notask.md', '---\nmenus: ["Radio, Operators"]\n---\n- Text.\n')
        write(repo, 'blocklist.md', '---\ntasks:\n  - 100\n---\n- Text.\n')
        write(repo, 'bom.md', '﻿---\ntasks: [100]\n---\n- Old sentence.\n')
        run(repo, 'add', '-A')
        run(repo, 'commit', '-q', '-m', 'pieces', date='2026-01-15T10:00:00')

        # A commit after the ruling that changes only the front matter moves no date.
        write(repo, 'plain.md', '---\ntasks: [100]\nmenus: ["Radio, Operators"]\n---\n- Old sentence.\n')
        # A commit after the ruling that rewrites the text clears the alert.
        write(repo, 'rewritten.md', '---\ntasks: [100]\n---\n- New sentence.\n')
        run(repo, 'add', '-A')
        run(repo, 'commit', '-q', '-m', 'later', date='2026-03-01T10:00:00')

        # Uncommitted: a blank line added to a draft's text, and a brand-new piece.
        write(repo, 'draft.md', good + '\n')
        write(repo, 'new.md', good)

        r = seal.survey(repo, register)
        listed = later_names(r)
        unreadable = dict(r['unreadable'])
        pending = dict(r['pending'])

        check('a piece committed before the ruling is listed', 'plain.md' in listed)
        check('a trailing space after the task list does not hide the piece', 'trailing.md' in listed)
        check('a byte order mark is accepted and the piece listed', 'bom.md' in listed)
        check('a front-matter-only commit after the ruling does not hide the piece', 'plain.md' in listed)
        check('an uncommitted blank line does not hide the ruling', 'draft.md' in listed)
        check('an uncommitted text change is reported as pending', 'draft.md' in pending)
        check('a new uncommitted piece is reported as pending', 'new.md' in pending)
        check('a piece whose text was rewritten after the ruling is not listed', 'rewritten.md' not in listed)
        check('a piece whose task has no ruling is not listed', 'quiet.md' not in listed)
        check('a piece with no header is reported, not skipped', 'noheader.md' in unreadable)
        check('a piece whose header names no task is reported, not skipped', 'notask.md' in unreadable)
        check('a block-style list is reported, not skipped', 'blocklist.md' in unreadable)
        check('every piece is accounted for', r['pieces'] == 10)
    finally:
        shutil.rmtree(root, ignore_errors=True)

    if FAILURES:
        print('FAILED %d of %d checks' % (len(FAILURES), CHECKS[0]))
        return 1
    print('OK %d checks' % CHECKS[0])
    return 0


if __name__ == '__main__':
    sys.exit(main())
