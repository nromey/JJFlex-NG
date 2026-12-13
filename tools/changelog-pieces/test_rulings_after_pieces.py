"""Self-test for rulings-after-pieces.py (#1383). Builds a throwaway git repository with
pieces committed on chosen dates and a throwaway register, runs the survey, and checks
what it lists. Radios.Tests/ChangelogSealScriptTests runs it.

  python -I tools/changelog-pieces/test_rulings_after_pieces.py

Prints one line per check and "OK <n> checks" at the end; exit code 1 on any failure.
"""
import importlib.util
import os
import shutil
import stat
import subprocess
import sys
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
CACHE = os.path.join(HERE, '__pycache__')


def cache_state():
    """Every file in the seal script's __pycache__ with its modification time."""
    if not os.path.isdir(CACHE):
        return {}
    return {n: os.path.getmtime(os.path.join(CACHE, n)) for n in os.listdir(CACHE)}


# The import must not write a compiled copy beside the seal script.
CACHE_BEFORE = cache_state()
sys.dont_write_bytecode = True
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


def fixture_env(root, date=None):
    """The environment for a fixture's git, which reads no configuration but its own.

    Every GIT_ variable inherited from whoever started this test is removed (a hook or
    launcher can export GIT_DIR, GIT_WORK_TREE or GIT_INDEX_FILE, and git -C does not
    override them, so a fixture commit could land in the real repository). Then the
    user's and the system's configuration are shut out: GIT_CONFIG_GLOBAL names an empty
    file inside the fixture, which git reads INSTEAD of ~/.gitconfig and the XDG file,
    and GIT_CONFIG_NOSYSTEM drops the system file. A global setting that runs a program
    (core.fsmonitor, a credential helper, a hooks path) therefore cannot reach the
    fixture. What the commits need is passed on the command line in run()."""
    env = {k: v for k, v in os.environ.items() if not k.upper().startswith('GIT_')}
    empty = os.path.join(root, 'fixture-gitconfig')
    if not os.path.exists(empty):
        open(empty, 'w').close()
    env['GIT_CONFIG_GLOBAL'] = empty
    env['GIT_CONFIG_NOSYSTEM'] = '1'
    if date:
        env['GIT_COMMITTER_DATE'] = date
        env['GIT_AUTHOR_DATE'] = date
    return env


def run(repo, *args, date=None):
    # Hooks are switched off: core.hooksPath points at an empty folder inside the fixture,
    # so neither a global hooks path nor the fixture's own .git/hooks runs.
    root = os.path.dirname(repo)
    no_hooks = os.path.join(root, 'no-hooks')
    os.makedirs(no_hooks, exist_ok=True)
    subprocess.run(['git', '-C', repo, '-c', 'user.name=fixture', '-c', 'user.email=fixture@example.invalid',
                    '-c', 'commit.gpgsign=false', '-c', 'core.autocrlf=false',
                    '-c', 'core.hooksPath=' + no_hooks.replace('\\', '/')] + list(args),
                   check=True, capture_output=True, env=fixture_env(root, date))


def remove_tree(root):
    """Removes the fixture, clearing the read-only bit git puts on its object files
    (on Windows a read-only file cannot be deleted). Returns the error, or None."""
    def clear_and_retry(func, path, *_):
        os.chmod(path, stat.S_IWRITE)
        func(path)
    try:
        if sys.version_info >= (3, 12):
            shutil.rmtree(root, onexc=clear_and_retry)
        else:
            shutil.rmtree(root, onerror=clear_and_retry)
    except OSError as e:
        return e
    return None


def write(repo, name, text):
    path = os.path.join(repo, 'docs', 'changelog.d', name)
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, 'w', encoding='utf-8', newline='') as f:
        f.write(text)


def later_names(r):
    return sorted(set(item[0] for item in r['later']))


def main():
    root = tempfile.mkdtemp(prefix='jjf-1383-seal-')
    decoy = os.path.join(root, 'decoy')
    sentinel = os.path.join(root, 'hook-ran')
    monitor_ran = os.path.join(root, 'fsmonitor-ran')
    saved = {k: os.environ.get(k) for k in ('GIT_DIR', 'GIT_WORK_TREE', 'GIT_INDEX_FILE',
                                            'XDG_CONFIG_HOME', 'GIT_CONFIG_GLOBAL', 'GIT_CONFIG_NOSYSTEM')}
    # A launcher that exported these must not steer either the fixture's git or the seal's.
    os.environ['GIT_DIR'] = os.path.join(decoy, '.git')
    os.environ['GIT_WORK_TREE'] = decoy
    os.environ['GIT_INDEX_FILE'] = os.path.join(decoy, 'index')
    # A user configuration that runs a program inside every repository: a core.fsmonitor
    # hook, planted in a decoy XDG folder (git reads $XDG_CONFIG_HOME/git/config as global
    # configuration). Never the real one. The fixture's git must not read it.
    xdg = os.path.join(root, 'xdg')
    os.makedirs(os.path.join(xdg, 'git'))
    monitor = os.path.join(xdg, 'fsmonitor-hook')
    with open(monitor, 'w', encoding='utf-8', newline='\n') as f:
        f.write('#!/bin/sh\necho ran > "%s"\nexit 1\n' % monitor_ran.replace('\\', '/'))
    os.chmod(monitor, 0o755)
    with open(os.path.join(xdg, 'git', 'config'), 'w', encoding='utf-8', newline='\n') as f:
        f.write('[core]\n\tfsmonitor = %s\n' % monitor.replace('\\', '/'))
    os.environ['XDG_CONFIG_HOME'] = xdg
    # The seal's own git calls in the fixture are kept off the decoy by this process's
    # environment (the seal strips repository overrides, not configuration, because on
    # the real repository the operator's configuration is the right one to read).
    seal_config = os.path.join(root, 'seal-gitconfig')
    open(seal_config, 'w').close()
    os.environ['GIT_CONFIG_GLOBAL'] = seal_config
    os.environ['GIT_CONFIG_NOSYSTEM'] = '1'
    try:
        reg_path = os.path.join(root, 'tasks.md')
        with open(reg_path, 'w', encoding='utf-8') as f:
            f.write(REGISTER)
        register = seal.load_register([reg_path])
        repo = os.path.join(root, 'repo')
        os.makedirs(repo)

        # An absent folder (a fold consumed every piece) is an empty survey, not a crash.
        run(repo, 'init', '-q')
        # A hook that would leave a mark if fixture commits ran hooks.
        hook = os.path.join(repo, '.git', 'hooks', 'post-commit')
        with open(hook, 'w', encoding='utf-8', newline='\n') as f:
            f.write('#!/bin/sh\necho ran > "%s"\n' % sentinel.replace('\\', '/'))
        os.chmod(hook, 0o755)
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
        # Optional metadata the C# parser refuses: the seal must refuse it too.
        write(repo, 'emptykeys.md', '---\ntasks: [100]\nkeys: []\n---\n- Old sentence.\n')
        write(repo, 'noconfirmed.md', '---\ntasks: [100]\nsettings: [PttConfig.TimeoutSeconds = 180]\n---\n- Old sentence.\n')
        write(repo, 'baddate.md', '---\ntasks: [100]\nsettings: [PttConfig.TimeoutSeconds = 180]\nconfirmed: 2026-13-45\n---\n- Old sentence.\n')
        write(repo, 'badsetting.md', '---\ntasks: [100]\nsettings: [TimeoutSeconds is 180]\nconfirmed: 2026-01-15\n---\n- Old sentence.\n')
        write(repo, 'nobody.md', '---\ntasks: [100]\n---\n\n')
        # Every optional field, well formed: read and listed like any other piece.
        write(repo, 'full.md', '---\ntasks: [100]\nsettings: [PttConfig.TimeoutSeconds = 180]\n'
              'keys: [ATUTune, "JJ key, Alt+O"]\nspoken: [audio.ptt.hold_limit_soon]\n'
              'menus: ["Radio, Operators"]\nconfirmed: 2026-01-15\n---\n- Old sentence.\n')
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
        check('an empty keys list is reported, as the C# check refuses it', 'emptykeys.md' in unreadable)
        check('a setting with no confirmed: date is reported', 'noconfirmed.md' in unreadable)
        check('an impossible confirmed: date is reported', 'baddate.md' in unreadable)
        check('a setting not written Type.Property = default is reported', 'badsetting.md' in unreadable)
        check('front matter with no text below it is reported', 'nobody.md' in unreadable)
        check('a piece using every field well is read and listed', 'full.md' in listed and 'full.md' not in unreadable)
        check('every piece is accounted for', r['pieces'] == 16)
        check('the fixture commits ran no hook', not os.path.exists(sentinel))
        check('the fixture\'s git read no user configuration (a planted core.fsmonitor hook did not run)',
              not os.path.exists(monitor_ran))
        check('an inherited GIT_DIR steered no git into another repository', not os.path.exists(decoy))
    finally:
        for k, v in saved.items():
            if v is None:
                os.environ.pop(k, None)
            else:
                os.environ[k] = v
        error = remove_tree(root)

    check('the fixture folder is gone afterwards%s' % ('' if error is None else ' (%s)' % error),
          not os.path.exists(root))
    after = cache_state()
    check('the import wrote nothing into the seal script\'s __pycache__',
          all(n in CACHE_BEFORE and CACHE_BEFORE[n] == t for n, t in after.items()))

    if FAILURES:
        print('FAILED %d of %d checks' % (len(FAILURES), CHECKS[0]))
        return 1
    print('OK %d checks' % CHECKS[0])
    return 0


if __name__ == '__main__':
    sys.exit(main())
