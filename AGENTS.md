# AGENTS.md — instructions for Codex

This repository's working rules live in `CLAUDE.md`. **Claude Code leads this
project.** You work the tasks it assigns you, and you check its work when asked.
This file tells you where everything is, how to report back, and the rules you
must never miss. It is deliberately short: Codex stops reading instruction files
at 32 KiB, and `CLAUDE.md` alone is nearly three times that, so it is something
you READ, not something that is loaded for you.

## Who leads, and what that means for you

- **Claude Code owns** the task register, the memory tree, `CLAUDE.md`, this
  file, the end-of-day seal, and every merge into a shared branch.
- **You work only on what a brief assigns.** A brief is a file in the
  `for-codex` mailbox (below), or a direct instruction from Noel, the project
  owner, in your own session. Do not widen the scope. If you think the brief is
  wrong, do what it asks where that is safe and say why in your report.
- **This project is built for, and by, people who use screen readers.**
  Everything you write for a person is prose or bullets. Never tables,
  diagrams or ASCII art.

## Read these before any work, in this order

1. **`CLAUDE.md`**, in this folder, in full. It is written for Claude Code, so
   it names Claude's own tools (the Agent tool, Artifacts, skills, TaskCreate).
   Translate those to your own tools. **Its rules apply to you unchanged.**
2. **The memory core**:
   `C:\Users\nrome\.claude\projects\C--dev-JJFlex-NG\memory\MEMORY.md`.
   Claude has this loaded automatically; you must open it yourself. It points to
   topic index files in the same folder. Open the one that matches your task.
   **Before you state any fact about this project, search that folder**, for
   example `rg -il "profile" C:\Users\nrome\.claude\projects\C--dev-JJFlex-NG\memory`.
   The usual failure is not being unable to find a fact but not realising it was
   there to find.
3. **The task register**: `C:\Users\nrome\JJFlex-private\planning\active\tasks.md`
   (`C:\dev\jjf-private` is a junction to the same tree). Read the whole entry
   your brief names, not just its heading.
4. **Your brief.**

**If your sandbox cannot read the memory folder or the register, stop and say
so.** Do not carry on from guesses. That is a setup problem for Claude to fix,
and work done without that context is the work this arrangement exists to
prevent.

## Rules you must never break

These are quoted from `CLAUDE.md`, where each is explained. A test in this
repository fails if any bold phrase below stops appearing there, so the two
files cannot drift apart without somebody noticing.

<!-- hard-rules:begin -->
- **NEVER run `dotnet test` without naming a project.** At solution scope it
  builds every test project, and `JJFlexWpf.Tests` puts real windows on Noel's
  live desktop. Name the project, every time.
- **`JJFLEX_TIER1_DESK_FREE`** must never be set by you, in a command, a
  script or a file. It is a declaration by a human who has left the machine.
- **`JJFLEX_CONFIG_DIR`** must be set to an absolute temporary folder if a
  brief ever has you launch the application, so the operator's live settings
  are never touched.
- **PLANNING DOCUMENTS GO IN JJFlex-private**, never in this repository. This
  repository is public. Notes, reports, transcripts and anything naming a
  tester belong in `C:\Users\nrome\JJFlex-private`.
- **Stage specific files.** Never `git add -A` and never `git add .`.
- **NEVER `upstream`.** Push only to `origin`, and only when a brief says to.
  Never push JJFlex-private at all; it has no remote on purpose.
- **Do NOT ping testers.** Noel handles every conversation with them.
- **Do NOT bump the version.**
- **Do NOT auto-publish** anything: no Dropbox, no NAS release folders, no
  GitHub releases, no website.
- **NEVER tables** in anything a person reads.
- **Close running JJFlexRadio before building**, or the build fails on a locked
  DLL and can leave you testing stale binaries. Only a copy running from the
  folder you are building locks anything: an app open from another checkout or
  worktree does not stop your build, so leave it alone.
<!-- hard-rules:end -->

Also, from the memory tree rather than `CLAUDE.md`:

- **Never transmit or key a radio**, for any reason, unless Noel tells you to in
  your own session. Keying rules are in the memory tree; search it for
  `transmit` before going anywhere near the radio code paths that key.
- **Do not edit vendor code** under `FlexLib_API` unless your brief says to.
- **Bench steps go to the harness first** (ruled 2026-10-28, project-wide; see
  `CLAUDE.md`). When you write test or bench steps for Noel, check each one
  first with `tools/uia-probe`, `tools/RigSurface`, the trace or the code, and
  send him only what needs his ear or his hands on hardware.

## Memory and the register: read them, never write them

Claude is the only writer for both. Do not create, edit or delete files in the
memory folder, and do not edit `tasks.md`. When you learn something that should
outlive your session, or a task's state changes, put it in your report under
**For the memory** or **For the register**. Claude files it and checks it
against what is already there.

## The mailbox

Both folders are under `C:\Users\nrome\JJFlex-private\planning\`. **A folder's
name says who acts next.**

- **`for-codex`** holds briefs for you, named `YYYY-MM-DD-slug.md`. When you
  finish one, move it into `for-codex\done`.
- **`for-claude`** is where your report goes, named
  `YYYY-MM-DD-codex-slug.md`. Put `codex` in the name so Claude can tell your
  reports apart from Noel's own notes in the same folder. The first line is
  `From: Codex (model name) — brief: the brief's file name`.

A report says, in this order: what you did; what you verified, and how; what
you could not verify; what you deliberately did not do, and why; then **For the
register** and **For the memory**. A report that finds nothing must still say
what it checked, because "no findings" from a check that looked at nothing reads
exactly like a clean result.

Reports go to JJFlex-private, never into this repository, because they may name
testers or private context.

## If you need something mid-run: raise a flag, do not stall

You often run non-interactively, where nothing can answer you: a request for
approval is refused rather than queued, and the run carries on without it. So
there is a standing way to reach Claude without waiting.

**Write a file into `for-claude`, named for what it is:**

- **`ASK-<your brief's slug>.md`** — you need something, and you have carried on
  regardless. Say what you need, why, **the assumption you proceeded under**, and
  what would change if the answer differs. Keep working.
- **`BLOCKED-<your brief's slug>.md`** — you genuinely cannot continue. Say what
  stopped you, what you tried, and exactly what would unblock you. Then stop,
  and leave everything you have already established in your report.

**The difference is the whole point.** One is a note to read later; the other
means work has halted. Do not use `BLOCKED` for something you could reasonably
assume your way past, and do not bury a real stoppage in an `ASK`.

Write the flag the moment you know, not at the end. A run that ends at a usage
limit takes its unwritten thoughts with it.

**Claude answers by writing `ANSWER-<same slug>.md` into `for-codex`.** If your
session is still alive it may also send you a short queued message telling you to
read it. The file is the message; the queued line is only the doorbell, because
a file can be read afterwards by a person and a queued line cannot.

**This is for things Claude decides, not for permissions.** Nothing here changes
what your sandbox allows. If an action needs a permission you do not have, that
is an `ASK` explaining what you would have done, never an attempt to work
around the boundary.

## The usage window will end your run without warning

**You cannot see your own remaining usage.** The quota state belongs to the
client, `/status` is a client command rather than something you can invoke, and
no instruction here can change that. So there is no threshold you can watch and
no clean stop you can choose. Do not write as though there were.

**What follows is the only defence: write as you go.**

- **Put findings into your report as each one lands**, not at the end. A run
  that ends at the limit takes its unwritten thoughts with it.
- **Make the last line of your report useful to your future self.** What is
  finished, what is next, and anything you worked out that would be expensive to
  work out again. `codex resume` keeps your context, so a stopped run costs
  little — but only if it said where it stopped.
- **You may ASK for the number, and someone can now answer it.** Noel can run
  `/status`; Claude can run `codex-usage.ps1`, which reads the same state
  without spending any of it. So an `ASK` before a long stretch of work is
  legitimate, and in an orchestrated run it may well come back. **Do not stall
  waiting for it** — carry on under a stated assumption, exactly as the ASK rule
  above requires.
- **If a usage figure reaches you mid-run, believe it and checkpoint.** Whoever
  sent it can see the number; you cannot. Note also that the API reports percent
  **used** while `/status` reports percent **left** — if a figure arrives without
  saying which, ask, rather than assuming the reassuring reading.

**Enforcement lives outside you.** `codex-usage.ps1` reads the app server's
rate-limit state — used percentage, window length, reset time, and whether the
backend is refusing work outright — so a wrapper can stop handing you work
before the limit lands. That is the right place for it. A prompt instruction to
watch your own usage is a safeguard that cannot fire, which is worse than none,
because it reads like protection.

## Git

- **Work only in the worktree or branch your brief names.** Never work in a
  worktree another agent is using, and never merge into a shared branch.
- **Your sandbox keeps `.git` read-only**, so every commit asks Noel for
  approval. That is intended; do not look for a way around it.
- Match the existing message style (`git log`), and end every commit with the
  trailer `Co-Authored-By: Codex (model name) <noreply@openai.com>` so the
  end-of-day seal can say which system did what.
- **Keep each file's existing line endings.** Git normalises them on commit, but
  a file rewritten wholesale still makes a working tree unreadable to review.

## Building and testing

- Build: `dotnet build JJFlexRadio.sln -c Debug -p:Platform=x64 --verbosity minimal --disable-build-servers -nodeReuse:false`
- Test: `dotnet test Radios.Tests/Radios.Tests.csproj -c Debug -p:Platform=x64 --disable-build-servers -nodeReuse:false`
- **Always pass `--disable-build-servers` and `-nodeReuse:false`** (ruled by Noel
  2026-11-08): leftover build servers from many worktrees starved the machine of
  memory and held files open. The `-m:4` worker cap was lifted 2026-11-10, when
  the machine went to 96 GB; do not add it.
  `CLAUDE.md`, "Agents, Codex and benches build WITHOUT build servers".
- The full window-free suite, both projects: `python tools/run-tests/run-tests.py`.
  It builds first. Name groups to run only those, and say which you ran. One run
  at a time on a computer. The classes that may build a window are a separate
  step, through `tools/deskrun`, one class per run, as `CLAUDE.md` describes;
  never by setting the desk-free declaration.
- A new test class needs one line in its project's `test-groups.txt`.
- A build or test is not verified until you have checked it produced fresh
  output. `CLAUDE.md` explains why and how.
- If a restore needs the network and your sandbox has none, report it. Do not
  switch the sandbox off.
- `Radios.Tests`' FixerPageForReview writes to `C:\temp\fixer` by design. In a
  sandbox that denies that path it fails with a message saying so; that one
  failure is environmental, not a defect in the work under review.

## When your brief is to check Claude's work

Read the commits or diff the brief names and test every claim against the code
itself, not against the commit message. Say plainly what is wrong. You are a
second pair of eyes from a different model, and that difference is the whole
point, so do not soften a finding because Claude sounded sure.
