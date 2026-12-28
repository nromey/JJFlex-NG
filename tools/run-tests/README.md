# run-tests: every test, side by side, one total

`run-tests.py` runs `Radios.Tests` and `JJFlexWpf.Tests` in groups. Each group
is its own process, several run at the same time, and one total comes at the
end. Task #1561.

```
python tools/run-tests/run-tests.py                     every group
python tools/run-tests/run-tests.py speech-and-sounds transmit-safety   only those groups, in both projects
python tools/run-tests/run-tests.py --build             build the app and both test projects first
python tools/run-tests/run-tests.py --list              name the groups and stop
python tools/run-tests/run-tests.py --at-once 4         fewer processes at once (12 unless you say)
python tools/run-tests/run-tests.py --results FOLDER    keep every results file in an empty folder
```

It builds nothing unless you add `--build`. It says so when a source file is
newer than the built tests.

Exit codes: 0 every test that should have run did run and passed; 1 something
failed, or did not run; 2 the run was refused before it started (the reason is
printed), or its arguments were wrong.

## Why processes and not threads

Both projects turn xUnit's own parallel running off, and that stays. The tests
of one process share the program's one speech, settings and sound state. Two
processes do not share those.

## The lists

`Radios.Tests/test-groups.txt` and `JJFlexWpf.Tests/test-groups.txt` name every
test class and its group. **When you add a test class, add its line**, in
alphabetical place: `Radios.Tests.MyNewTests : speech-and-sounds`. When you delete or
rename one, change its line. `TestGroupListTests` in each project fails, naming
the class, when a class is in no group, in two, or listed but gone, and the
command refuses to run for the same reasons.

A group is one of three kinds:

- **beside**: runs at the same time as the others.
- **alone**: runs at the end, one process at a time, with nothing else of this
  command running. `alone-shared` holds tests that write something the tests in
  other processes read. `alone-busy` holds tests known to fail when the
  computer is busy.
- **never**: this command does not run it, and names it in its output. In
  `JJFlexWpf.Tests` that is every class not known to need no window. Those run
  through `tools/deskrun`. A new class goes there unless it is known that it
  builds no window.

The number in a group's line is how many seconds it took when it was measured.
It only decides which groups start first, so it does not have to be exact. When
one group takes much longer than the rest, split it in two.

## What it holds a run to

- Every class ran exactly as many tests as the assembly holds for it.
- No group ran nothing, and no process ended without its results.
- A failed test is a failure. Nothing is retried.

## What it does to the computer

Everything runs at the priority you started it at. What limits it is how many
groups run at once: `--at-once`. The test processes are tied to the
command, so they end when it ends, however it ends. It never touches a process
it did not start. `JJFLEX_TIER1_DESK_FREE` and `JJFLEX_RADIO_IN_THE_LOOP` are
taken out of what the tests see: those are a person's to declare, for one run
of their own.

The results files go to a temporary folder. It is deleted after a run that
passed and kept, and named, after one that did not.

## Which tests are slow

Every run names its 10 slowest tests at the end (`--slowest 25` for more). It
also warns of each test that took more than 5 seconds and has no reason in
`slow-tests.txt`, beside this file. The warning never fails a run. The better
answer to one is a quicker test: wait for the signal that something is done, or
step the clock. When the time really is what the test needs, add its line with
the reason. On a busy computer a test can pass 5 seconds by chance.

For the whole picture, keep the results of one or more runs and ask:

```
python tools/run-tests/test_times.py FOLDER [FOLDER ...] --top 50 --raw every-test.csv
```

It says how the time spreads, the slowest tests, and the seconds in each group
and class. Given several runs, it takes the middle figure of them for each test.
Times taken while other programs keep the computer busy are not worth keeping.
