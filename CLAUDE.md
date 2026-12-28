# JJ Flexible Radio Access

Windows desktop application for controlling FlexRadio transceivers (6000/8000 series). Alternative UI to SmartSDR, created by Jim Shaffer, maintained by Noel Romey (K5NER). Current version: 4.1.16. **FlexLib version depends on which branch you are on, and this matters:**

- **`main` vendors FlexLib v4.3.19.42208**, as of **2026-12-22**: the 4.3 arc's three-way merge from 4.2.20 (`fourthree/flexlib-4319`), every MIGRATION.md item accounted for (item 34 retired into vendor code; items 37 and 38 added). Before that, main vendored v4.2.20.41343 from **2026-08-11**, when the long-pending clean fast-forward from the audio arc landed 349 commits and brought `track/flexlib-4220` fully onto main. **A branch cut before 2026-12-22 is still on 4.2.20.**
- **`track/flexlib-4220`** — where 4.2.20 originally landed 2026-08-03 in `b2d75f63` (3-way merge from `track/flexlib-42`, all patches carried). Retained for history.
- **Historical:** main sat on **v4.1.5.39794** from 2026-03-18 (`506c2ff9`, for 8000-series/Aurora compatibility) until the 2026-08-11 fast-forward. The 4.2.18 merge was reverted 2026-05-15, restoring 4.1.5 — that revert is why main lagged for so long.

**Check your branch before citing a FlexLib line number or behaviour.** This paragraph has been wrong **four** times: it claimed 4.1.5 unconditionally until 2026-08-09, six days after 4.2.20 landed on the track branch, and a session acted on the wrong version as a result; before that it said "4.1.15 / FlexLib v4.0.1" until 2026-08-03; and it described main as 4.1.5 and 305 commits behind until the 2026-08-11 merge made that false. **Verify rather than trusting it** — `git log --oneline -1 -- FlexLib_API/` and a diff against the branch you are on take seconds.

**Naming, as of the 2026-08-04 rename:** the shipped executable is `jjflexible.exe` (renamed ahead of the first code-signed release so SmartScreen reputation accrues to the final file identity). Everything else keeps the `JJFlexRadio` name on purpose — AppData (`%AppData%\JJFlexRadio\`), the HKLM registry keys, the install directory (`Program Files\JJFlexRadio`), the Start Menu/desktop shortcut names, `JJFlexRadio.chm`, the solution and project filenames, and the support DLLs (`Radios.dll`, `JJFlexWpf.dll`, …). Existing installs upgrade in place and keep their settings. `RootNamespace` stays `JJRadio`.

## Decision-Making Mindset

You are a pair coder, not a human contractor. Do NOT constrain decisions by human limitations:
- **Never give time estimates** or say "a couple hours of work" — you type at machine speed.
- **Always choose the right solution**, not the fastest to implement. If Option B is cleaner but more code, choose Option B. You are not tired, you are not billing hourly.
- **Don't propose incremental patches** when a proper fix is clearly better. Patching legacy code just to replace it next sprint is wasted work.
- **Parallel tracks are cheap** — the user has compute credit and can run multiple CLI sessions. Don't artificially serialize work to "keep scope small."
- Think in terms of **what's the right architecture** not **what can I get done before lunch**.

## Quick Reference

| Item | Value |
|------|-------|
| Solution | `JJFlexRadio.sln` |
| Build x64 (Release) | `dotnet build JJFlexRadio.sln -c Release -p:Platform=x64` |
| Build (Debug) | `dotnet build JJFlexRadio.sln -c Debug -p:Platform=x64` |
| Rebuild (Release) | `dotnet clean JJFlexRadio.sln -c Release -p:Platform=x64 && dotnet build JJFlexRadio.sln -c Release -p:Platform=x64` |
| Installer | Runs automatically after Release build |
| Output x64 | `bin\x64\Release\net11.0-windows\win-x64\jjflexible.exe` (ask the build rather than typing it: `dotnet msbuild JJFlexRadio.vbproj -getProperty:OutputPath -p:Configuration=Release -p:Platform=x64`) |
| Installer x64 | `Setup JJFlex_[version]_x64.exe` |

**Note**: Use `dotnet build` (preferred) or `msbuild` if in VS Developer shell. Add `--verbosity minimal` to reduce output noise.

**Important**: Close running JJFlexRadio before building (Radios.dll lock). Only a copy running from the folder you are building locks anything: an app open from another checkout or worktree does not stop your build, so leave it alone.

## Tech Stack

- **Languages**: VB.NET (main app) + C# (libraries)
- **Framework**: `net11.0-windows` (.NET 11, SDK pinned by `global.json` at 11.0.101 with `latestFeature` roll-forward and no prereleases; moved from .NET 10 in 4.3, #1271). Six tools (LufsHarness, RigSurface, TxFactAudit, TxGateHarness, prose and its tests) target plain `net11.0`. **Scripts and tests never type the framework folder**: scripts ask MSBuild (`dotnet msbuild <project> -getProperty:OutputPath`), and `Radios.Tests` reads the app's folder from `JJFlexRadio.vbproj` through one helper, `Radios.Tests/BuiltApp.cs`
- **Platforms**: x64 only. **32-bit (x86) was retired in 4.3** (#1260): no x86 build, no `runtimes/win-x86/`, and the installer refuses 32-bit Windows. The last x86 builds stay in the NAS history
- **UI**: WinForms (primary), WPF (UiWpfFramework)
- **Auth**: WebView2 (Edge/Chromium) for SmartLink Auth0
- **Native deps**: **Opus main pinned at `02ba31e11009478dfde4a0604f2e56a8cefd7548` (2026-12-18, 139 past `v1.6.1`; x64 built 2026-12-21 with `tools/native-build/build-opus.bat`, static runtime, DRED/OSCE/Deep PLC/PFA off by Noel's ruling; its string reads `libopus 1.6.1-139-g02ba31e1`, from `git describe` at configure time)**, **PortAudio master pinned at `628552c` (`628552cae0e9fefc3d035cc86ad93fa7574928cf`, 2026-12-09; x64 built 2026-12-21)**, **Prism v1.0.0-rc1 pinned at `4f5d359a887c7e67ac730685585450b37baf95c9` (master HEAD, exactly the tag `v1.0.0-rc1`, a prerelease; x64 built 2026-12-21 from a clean tree; `PrismConfig` grew to 56 bytes with it, so the DLL and `Radios/Speech/PrismNative.cs` move together or the app crashes at launch)**, **RNNoise v0.1.1 pinned at `6cbfd53eb348a8d394e0757b4025c6ded34eb2b6`** (Sprint 49 Track D, built here with clang-cl and a static C runtime; it has no version string, so identify a copy by the README pin, the PE machine field and the hashes) — under `runtimes/win-x64/native/`. **Prism's `prism_version_string()` has the PortAudio trap in a different coat:** it reports CMake's PROJECT_VERSION, stamped at configure time, so a build made past the tag still reports the tag — the DLL shipped until 2026-08-21 said `0.17.3` while being 46 commits newer (`v0.17.3-46-g9ae0ece`) and exporting functions a genuine 0.17.3 could not have. The string is honest ONLY under the build policy in `runtimes/win-x64/native/README.md` (build exactly at the pinned tag, clean tree); **the pinned SHA here is the record, the string is a convenience.** After the 2026-08-21 swap the string read `0.18.1` on both arches; the x64 DLL built 2026-12-21 reads `1.0.0-rc1` (from the repository's `VERSION` file, still stamped at configure time); there is no x86 DLL any more (#1260). Prism appears in NO project file — it is P/Invoked from `Radios/Speech/PrismNative.cs` and resolved by `NativeLoader.vb`; grepping `*.csproj` for it proves nothing. **PortAudio has no release newer than 19.7.0 (March 2021)**, so we build from master; the pinned SHA is recorded in `runtimes/win-x64/native/README.md` (the tracked record; `build-native/portaudio-pinned-commit.txt` is a local note in a gitignored folder, so a commit cannot update it) and stamped into the DLLs themselves via `-DPA_GIT_REVISION`, so `Pa_GetVersionText()` reports `"PortAudio V19.7.0-devel, revision 628552c"`. **Do not trust the 19.7.0 in that string — upstream never bumped it, and a five-year-old build reports the identical text.** The revision suffix is the only honest identifier; always stamp it when rebuilding (`cmake -DCMAKE_C_FLAGS=/DPA_GIT_REVISION=<sha>`). **Provenance of the old build, confirmed by Noel 2026-08-12:** the DLL we shipped until then was **his own compile**, made after he inherited Jim's code in early 2026 — which is why it read `-devel` (built from a working tree rather than a packaged release) with `revision unknown` (nobody injected the SHA). **The source he compiled sits at commit `147dd72`, whose own date is 2021-04-01 — essentially the 19.7.0 stable release point.** Note the two dates are different things: he compiled it recently, from source that was already five years stale. **That is not a mistake, it is the trap** — PortAudio's newest *release* is 19.7.0 from March 2021, so anyone doing the conventional right thing and taking the latest stable download lands exactly there, while every Windows backend fix since lives unreleased on master. Hence the current policy above: build from a pinned master commit and stamp the revision. This line claimed Opus 1.5.2 until 2026-08-11 and was wrong — the shipped DLLs were 1.6.1 on **both** x64 and x86 until the x64 DLL moved to main on 2026-12-21. **Verify, do not trust this line:** the DLLs carry no Win32 version resource, but both embed a readable version string, so `opus_get_version_string()` / `Pa_GetVersionText()` — or simply searching the binary for `libopus 1.` / `PortAudio V` — gives the truth in seconds. PortAudio reports "revision unknown", meaning it was built without git revision info; if it is ever rebuilt from a master snapshot, record the snapshot date here the way FlexLib's version is pinned above.
- **Installer**: NSIS via `install.bat` + `install template.nsi`

## Project Structure

```
JJFlexRadio.vbproj      Main WinForms app (VB.NET entry point)
Radios/                 Radio abstraction layer (Flex-only)
  FlexBase.cs           Base class for Flex radios
  AllRadios.cs          Rig table and discovery
  Flex6300Filters.cs    Filter/DSP controls UI
FlexLib_API/            Vendor FlexLib v4 + wrappers
  FlexLib/              Core Flex radio API
  Util/                 Utilities (audio, network, etc.)
  Vita/                 VITA-49 protocol implementation
  UiWpfFramework/       WPF MVVM helpers
JJPortaudio/            PortAudio wrapper
P-Opus-master/          Opus codec wrapper
JJLogLib/               Logging library
JJTrace/                Trace/debug utilities
docs/                   Extended documentation
```

## Key Patterns

### TLS Enforcement
Custom TLS 1.2+ wrapper enforces modern TLS without editing vendor FlexLib:
- Wrapper: `FlexLib_API/FlexLib/SslClientTls12.cs`
- App-wide floor: `ApplicationEvents.vb` sets `ServicePointManager.SecurityProtocol`
- **After FlexLib upgrades**: Reapply wrapper per `MIGRATION.md`

### Feature Gating
Use FlexLib APIs to check feature availability before exposing UI:
```csharp
// Check license
if (theRadio.FeatureLicense?.LicenseFeatDivEsc?.FeatureEnabled == true) { ... }

// Check hardware capability
if (theRadio.DiversityIsAllowed) { ... }  // 2-SCU radios only

// Check resources (MultiFlex awareness)
if (theRadio.AvailableSlices >= 2) { ... }
```

**`theRadio.MaxSlices` CAME BACK 0 FROM A REAL REMOTE 6300. Measured 2026-10-10 over
SmartLink**, in `AnnounceSliceCensus:2/2 (radio.MaxSlices=0 model=2 mine=2 ...)`. The census
announced the correct 2 of 2 **only because it does not trust FlexLib here** — it used a
model-derived value instead. **So a slice gate written the way the line below recommends
would evaluate `0 >= 2` and switch the feature off, silently, as a capability simply not
offered.** Cross-check a model-derived count before gating on a slice number, and treat a
zero as "not reported" rather than as "none".

**`AvailableSlices` degrades the same way, by FlexLib's source** (read 2026-11-11, not yet off a
radio): only local discovery sets either count (`API.cs` 198-199 copies them from the discovered
radio; `Discovery.cs` parses `available_slices` and `max_slices`), and a SmartLink radio is built
from the WAN radio list without them. So on every SmartLink connection both read 0, and the
`AvailableSlices >= 2` example above would switch the feature off. This said "NOT established"
until then. Confirm it off a remote radio's trace when one is next at hand.

### Naming a namespace under `Radios`

**Check `Radios.<X>` against `System.<X>` before you write it.** In VB a
`Radios.<X>` namespace SHADOWS `System.<X>` for every file with `Imports
Radios`, silently — no warning, no error, the wrong type simply gets used, and
the build breaks in a file you never opened. Sprint 32 Track C named its
namespace `Radios.Diagnostics`, the Radios project compiled clean, and the
solution build failed with four errors in `PersonalData.vb`. It renamed to
`Radios.ChainChecks`.

The natural name for a subsystem is very often a `System.` child — Diagnostics,
Threading, Text, IO, Timers, Net, Security, Runtime, Globalization,
Collections, Reflection, Media, Windows, Xml, Linq. (Deliberately unbackticked:
those are words in a warning, not symbols to go and find, and the instruction
sweep rightly reads a backticked name as the latter.) The C# side compiles
either way, so a project-level build tells you nothing.

`Radios.Tests/RadiosNamespaceShadowingTests.cs` now refuses the collision:
it reads the second-level names under `Radios` (committed AND untracked, so a
brand-new file counts) and compares them against every namespace reachable
from the `<Import>` list in `JJFlexRadio.vbproj`. **Nothing collides today** —
verified 2026-08-27 — and the one near-miss, `Radios.Speech` versus
`System.Speech`, is held open only because the VB app does not reference that
package. A second test says so, so the day somebody adds it, a test explains
why rather than `PersonalData.vb`.

### Accessibility Guidelines
- Remove `&` from menu labels (interferes with screen readers)
- Always Set `AccessibleName` and `AccessibleRole` on controls
- Keep unsupported/disabled controls out of tab order
- Use Feature Availability tab to explain why radio features are unavailable due to subscription unavailable or model spec deficiencies

### Changelog Conventions
The changelog (`docs/CHANGELOG.md`) is **user-facing** — it's read by hams, not developers. Write it accordingly:

- **Warm, personal, first-person tone**: "I fixed...", "You can now...", "This one's been on my list forever." The voice is a funny nerdy ham radio developer talking to friends. Read the existing entries for the vibe.
- **No internal jargon**: No track labels (Track A/B/C), sprint numbers, bug IDs (BUG-017), WPF, WinForms, ElementHost, async patterns, AutomationPeer, interop, or framework names. Users don't care about the plumbing.
- **No tester names, from 2026-10-31 on** (Noel: *"we need to stop mentioning names in the change log from now"*). Describe the change, not who found it. **The older entries that name testers are EDITED, not dropped** (ruled by Noel 2026-12-13, #1411: *"yes a full history with names removed is what I'm looking for"*). The full history keeps every version back to the start, with the tester names taken out; Codex does that wording when the history file is built. This said they "stay until the changelog is cut at the alpha/beta boundary, when that history is dropped rather than edited" until 2026-12-14. The repo is PUBLIC, and commit messages are part of it: before any push, grep the outgoing messages for tester names and raise a hit with Noel first. On 2026-10-31 a push carried `fbd7cb44`, naming Don and his radio, out of a branch the previous seal had held for exactly that ruling; Noel ruled to leave it.
- **Explain the *what*, not the *how***: "DSP toggles now tell you on or off" — not "Fixed async property pattern using local variable to capture toggled state before FlexLib round-trip."
- **Screen reader details are OK**: Our users *are* screen reader users. "Your screen reader now announces the callsign" is fine. Just don't say "added AutomationProperties.Name to the DataGrid row template."
- **Technical details live in planning docs**: Sprint plans, test matrices, `JJFlex-TODO.md`, and `Agent.md` are the developer record. The changelog is the user record.
- **Describe a new feature briefly before anything else.** Ruled by Noel 2026-12-13: *"If we're introducing a new feature either in changelog or debug builds, we need to describe it to the user in brief."* One or two sentences on what it does for the operator, then where to find it. Never open with a control's name or make a key the subject of the sentence; say where the reader is and what the thing is for. Arrow keys in full words ("the Up Arrow key", Page Up, Page Down); punctuation keys as the character (`[`, `]`); tool names in title case ("the Check Your Audio tool"); a default said as "on unless you turn it off". Detail: `memory/feedback_user_facing_prose_voice.md`.
- **Bullets report user state, not developer action**: A bullet that starts with a past-tense verb ("Fixed X", "Added Y") reads as a developer log entry. Restructure to article + noun + state ("The X is now fixed", "Y is now available") so the subject is a thing the reader interacts with, not the developer's action on it. This centers the reader's current reality, not the developer's past timeline. Noun-phrase-starting bullets that already describe state ("Slice cycling no longer wraps", "The Status Dialog holds your place") are fine as-is — the rule specifically targets action-verb openers. Bolded label bullets (**SWR after tune now gets announced**, **Crash fix: Callouts NRE**) follow a separate label+em-dash pattern and don't need restructuring.

## Build Notes

### Build Commands
```batch
# Build x64 Release (recommended)
dotnet build JJFlexRadio.sln -c Release -p:Platform=x64

# Minimal output (recommended for CI/automation)
dotnet build JJFlexRadio.sln -c Release -p:Platform=x64 --verbosity minimal

# Clean + rebuild (guaranteed fresh output)
dotnet clean JJFlexRadio.sln -c Release -p:Platform=x64 && dotnet build JJFlexRadio.sln -c Release -p:Platform=x64 --verbosity minimal
```

### NEVER run `dotnet test` without naming a project

```batch
dotnet test                          # NO
dotnet test JJFlexRadio.sln          # NO
dotnet test Radios.Tests/Radios.Tests.csproj -c Debug -p:Platform=x64      # yes
dotnet test JJFlexWpf.Tests/JJFlexWpf.Tests.csproj -c Debug -p:Platform=x64  # yes, deliberately
```

At solution scope `dotnet test` builds and runs **every** test project, and
`JJFlexWpf.Tests` **constructs real WPF dialogs on the interactive desktop.**
On 2026-08-25 a background agent ran the bare command and put a stream of
dialogs on Noel's screen while he was working; he had to close the application
to stop it. The same thing happened on 2026-08-20.

A guard now makes `JJFlexWpf.Tests` refuse rather than show windows
(`JJFlexWpf.Tests/Infrastructure/DeskGuard.cs`, commit `62356dc2`), and it
fails closed. Name the project anyway — a guard is a last line, not a licence.

`JJFLEX_TIER1_DESK_FREE=1` lifts the refusal. **It is a declaration by a human
who has stepped away from the machine.** Never set it in a script, never set
it in an agent brief, never set it "to get the tests running."

**Window-building classes have their own route now: `tools/deskrun`** (#906, merged 2026-11-24 on Noel's word, with junk box batch 27's harness repairs). It runs `dotnet test` for ONE named project on a hidden desktop, inside a Windows job that kills everything when the run ends, with the desk-free declaration stripped from the child, so the window-building classes of `JJFlexWpf.Tests` can run while someone is at the desk. Build first (`deskrun` always adds `--no-build`), with the usual flags:

```
dotnet build JJFlexWpf.Tests/JJFlexWpf.Tests.csproj -c Debug -p:Platform=x64 --disable-build-servers -nodeReuse:false
dotnet build tools/deskrun/DeskRun.csproj -c Debug -p:Platform=x64 --disable-build-servers -nodeReuse:false
tools/deskrun/bin/x64/Debug/net11.0-windows/deskrun.exe JJFlexWpf.Tests/JJFlexWpf.Tests.csproj -c Debug -p:Platform=x64 --disable-build-servers --filter "FullyQualifiedName~DialogEarlyExitTests"
```

- **One class per run, named in the filter.** Pass `--disable-build-servers` only: deskrun refuses a forwarded `-nodeReuse:false` and sets `MSBUILDDISABLENODEREUSE=1` in the child itself.
- **Exit codes:** the child's own on a normal finish; 72 a job window or a new crash box reached the visible desktop; 73 the job made sound; 74 a watch could not measure; 71 something was left behind; 124 timeout; 64 and 70 nothing was started. A watch result outranks the rest.
- **What it guarantees, and what only watches:** windows are born on the hidden desktop, and a crashing process ends without an error box (a job limit and an inherited error mode); the window, sound and crash-box watches are sampling tripwires, and the crash list in its report is a sample that never decides the result. It is not containment for hostile code. `tools/deskrun/README.md` has the detail.
- **The dialog sweep runs to the end now** (#907): the country data file reaches the test output, and a dialog whose own code throws becomes a finding instead of ending the test host. The WebView2 dialogs run with the browser runtime hidden from the test process (#1286), so they take their plain fallback and never touch the operator's WebView2 folder. `HarnessTests.Findings_inventory_is_written` still writes into this public repository's tree (#842); leave it out of a run.
- **The desk-free declaration is unchanged:** still a human's alone, consulted only when Windows positively reports the run started on the real desktop.

**WHEN BRIEFING AN AGENT, WRITE THE PROHIBITION, NOT JUST THE GOAL.** The brief
that caused this said "`dotnet test Radios.Tests/Radios.Tests.csproj` must stay
green" — which names success and leaves the dangerous route wide open. A goal
tells an agent what to achieve; only a prohibition tells it which paths are
closed, and an agent takes the shortest route to the goal. That route is
frequently the one nobody thought to forbid.

**AND A PROHIBITION MUST CARRY EVIDENCE YOU OPENED. This is the other half of
the rule above, not a retraction of it.** An agent can TEST a goal — run it, see
whether it passed. **There is no experiment that returns "actually you may do
that,"** so a prohibition is accepted on authority alone and must arrive
carrying its source.

**Never write a task number into a brief without opening the task. A citation is
a promise that you read it.** Added 2026-09-20, after a design brief told Codex
*"do not solve it by unbinding things — per-slice volume on the arrows is
deliberate Jim-parity vocabulary (#345)."* **#345 is "Delete the Slice Operations
*sound* key"**: same field, same theme, different key. It was written from memory
of a neighbouring fact. Codex reasoned impeccably from the false premise and put
TUNING behind an explicitly entered layer — making the most frequent action on a
radio cost a declaration of intent — and Noel reversed it in one sentence once he
saw it. An xhigh run spent most of a five-hour window on it.

**Note which direction the citation pushed.** "Gain on the arrows is deliberate"
reads as an opinion and invites challenge; **"(#345)" reads as already-verified
and suppresses it.** The number made the error more durable, which is the
opposite of what a citation is for. When it is your judgement, say so in a form
that invites the check — *"I believe X; verify before relying on it."*

**Give every brief a sanctioned way to disagree**, because that is the only
thing that caught this. The brief asked for *"what evidence would settle each
open question"* and for *"speculation marked as speculation"*, so the doubt had
somewhere to go: Codex opened #345, found the mismatch and raised an ASK instead
of building on it. An agent with no route to object either obeys silently or
ignores silently, and both are invisible.

### Agents, Codex and benches build WITHOUT build servers. Ruled by Noel 2026-11-08

**Every `dotnet build` and `dotnet test` an agent, a Codex run or a bench script
starts carries `--disable-build-servers -nodeReuse:false`** (or sets
`MSBUILDDISABLENODEREUSE=1` and `UseSharedCompilation=false` in that process's
environment). Noel's own builds at the desk keep the default.

Build servers (the MSBuild nodes and the VB/C# compiler server) stay resident
after a build so the NEXT build in the same folder starts warm. That pays for
one person rebuilding one folder; it does not pay for several windows and
agents each building their own worktree once or twice, and every folder leaves
its own set behind. On 2026-11-07 at 21:39 the pile-up left about 5.5 GB of 32
free and Claude Code killed a test run and three Codex lanes mid-flight. With
the servers off, a build starts cold and costs a minute or two more, and
nothing lingers. Noel: *"especially when multiple agents work on stuff. That's
where things build up."* Put the flags in every brief's build command, not just
this paragraph: an agent copies the command it is shown.

**There is NO worker cap any more: the `-m:4` rule of 2026-11-09 was LIFTED by
Noel on 2026-11-10 16:44**, after the machine went from 32 GB to 96 GB
(*"drop m and two windows"*). The cap existed only to save memory: an uncapped
build starts one worker per processor core, about sixteen here, and uses about
1.7 GB while it compiles, which mattered on 32 GB when two or three windows built
at once and costs nothing on 96. **The windows' agreement to run heavy work two
at a time, made after the 2026-11-10 00:42 low-memory kill, is lifted with it.**
So the set for an agent, Codex or bench `dotnet build` or `dotnet test` is
`--disable-build-servers -nodeReuse:false` again. **Build servers stay OFF**:
memory was only half their cost. Agents build each worktree once or twice, so the
servers rarely help, every folder leaves its own set behind, and they hold files
open. A script that fans out workers (the 2026-11-09 17:40 kill was a ten-worker
Python sweep) still sizes its pool to the machine on purpose.

### WARNING: `--no-incremental` Does NOT Guarantee Fresh Builds

**Do NOT rely on `--no-incremental` to produce fresh binaries.** It only disables incremental *compilation* but the build system can still skip projects entirely if it believes outputs are up-to-date. This means:

- Output files may retain old timestamps
- The NSIS installer post-build step won't run (it only triggers when the project actually compiles)
- You can end up distributing stale binaries

**Always use `dotnet clean` before `dotnet build` when you need fresh output.** Or use `build-installers.bat` which deletes the output folder before building.

### CRITICAL: Verify Build Output After Every Build

**After every build, verify the exe timestamp matches the current time.** Stale binaries have wasted entire testing sessions. Run:

```batch
powershell -Command "(Get-Item 'bin\x64\Release\net11.0-windows\win-x64\jjflexible.exe').LastWriteTime.ToString('yyyy-MM-dd HH:mm:ss')"
```

If the timestamp doesn't match the current time, the build did NOT produce a fresh binary. Also note: building the **solution** (`JJFlexRadio.sln`) may skip the main project — always build the **project** directly (`JJFlexRadio.vbproj`) to be safe.

**THIS IS A BUILD-MACHINE CHECK AND IT DOES NOT SURVIVE DELIVERY.** On a
tester's disk the same timestamp means nothing at all: Dropbox re-stamps a
delivered file with the moment it finished syncing on the recipient's machine,
so the date drifts from every other tester's copy of the same build. Don read
his copy as a 2 AM publish; nobody had been awake (#268). Never ask a tester
"what's the date on the file?" and never reason from one.

What a delivered artifact IS good for: **`BUILD-INFO.txt`**, written into the
build tree before zipping so it travels inside the artifact, and the `Built:` /
`Commit:` lines in `NOTES-<version>-debug.txt` and `LATEST.txt`. All three are
produced by `build-debug.bat` and all three say the same thing, because they
are rendered from one identity block stamped with the exe's own last-write
time. The zip filename's 4-part version identifies the build exactly.

### Platforms
- x64 only. 32-bit (x86) was retired in 4.3 (#1260); every project, solution
  and script builds x64 alone, and `Radios.Tests` refuses an x86 run outright
- Framework: `net11.0-windows` only (`net10.0-windows` until 4.3)

### Installer Generation
Installer runs automatically as post-build step for Release builds. Creates:
- `Setup JJFlex_[version]_x64.exe` (64-bit installer)

**Note the name is `JJFlex`, not `JJFlexRadio`.** This doc said `JJFlexRadio_` until
2026-08-03; a release script globbing the old pattern finds nothing and silently
ships nothing.

The installer:
- Packages the folder MSBuild names as the project's `OutputPath`
  (`install.bat` asks it; nothing types the framework folder)
- Installs to the 64-bit Program Files folder
- Refuses to run on 32-bit Windows, in its first moment, before the welcome
- Includes the architecture suffix in its filename

### Self-contained .NET (Sprint 29 Track J onward — 4.2.0+; .NET 11 from 4.3)

`JJFlexRadio.vbproj` sets `<SelfContained>true</SelfContained>` plus
`<PublishReadyToRun>true</PublishReadyToRun>`, so `dotnet build` (not just
`dotnet publish`) drops the .NET runtime alongside the app. This is the
firm ship shape from 4.2.0 onward — no separate .NET install for users.

Expected output shape per Release build:
- **Raw publish dir:** ~180-190 MB, 364 files
- **Compressed installer (LZMA solid):** ~50-55 MB
- Top-level runtime DLLs you should see: `coreclr.dll`, `clrjit.dll`,
  `hostfxr.dll`, `hostpolicy.dll`, plus WPF natives (`wpfgfx_cor3.dll`,
  `D3DCompiler_47_cor3.dll`)
- Top-level subdirs: `runtimes/`, `help/`, `Resources/`, plus 13
  satellite-resource dirs (`cs/`, `de/`, `es/`, `fr/`, `it/`, `ja/`,
  `ko/`, `pl/`, `pt-BR/`, `ru/`, `tr/`, `zh-Hans/`, `zh-Hant/`)

If the runtime DLLs are missing from publish output, the build is NOT
self-contained — re-check that the vbproj `<SelfContained>` block is
intact and that no per-configuration override is suppressing it.

`generate-deletelist.ps1` (called by `install.bat`) walks the publish
output to build the NSIS uninstaller's deleteList — every file gets a
`Delete` line, every top-level subdir gets `RMDir /r`. So new subdirs
introduced by future SDK upgrades clean up automatically.

**Fresh-VM verification (mandatory before public release):** install on
a Windows VM that has never had .NET 11. jjflexible.exe must launch and
display Home without prompting for a runtime install. The first user
install is the load-bearing accessibility test.

### Native DLLs
The native libraries are in `runtimes/win-x64/native/` (portaudio.dll,
libopus.dll, prism.dll and the noise engines); there is no 32-bit tree
since 4.3 (#1260).

`NativeLoader.vb` resolves them at runtime, and every engine's default path
composes from `Radios.NativeRuntimeFolder`, the one place the folder is
spelled. In a 32-bit process `NativeRuntimeFolder.ProcessCanLoad` traces one
plain ERROR line and the loader wires nothing, so each engine reports its
library missing instead of failing with a bare BadImageFormatException.
Self-contained publishing leaves the `runtimes/` tree intact.

### Known Warnings (safe to ignore)
- CA1416 platform compatibility warnings (Windows-only APIs)
- System.Drawing.Common version conflicts
- WPF assembly resolution warnings

### Security Notes
- TLS 1.2/1.3 enforced via `SslClientTls12.cs` wrapper
- WebView2 replaces legacy IE WebBrowser for Auth0
- DotNetZip is gone: no project references it, and `BannedSymbols.txt` keeps its types commented out as a record. Archives are read and written with `System.IO.Compression` (Zip Slip CVE). The `NU1903` suppression that covered its advisory left the root `Directory.Build.props` in 4.3, so a package with a published high-severity advisory now WARNS instead of being silenced (#1271)

## Radio Support

| Model | SCUs | Diversity | Max Slices | Notes |
|-------|------|-----------|------------|-------|
| FLEX-6300 | 1 | No | 2 | Entry-level, optional ATU |
| FLEX-6400(M) | 1 | No | 2 | 3rd-order preselectors |
| FLEX-6500 | 1 | No | 4 | 30dB bandpass filters |
| FLEX-6600(M) | 2 | Yes | 4 | 7th-order filters, full duplex |
| FLEX-6700(R) | 2 | Yes | 8 | Flagship 6000 series |
| FLEX-8400(M) | 1 | No | 2 | 8000 series entry |
| FLEX-8600(M) | 2 | Yes | 4 | 8000 series mid-range |
| AU-510(M) | 1 | No | 2 | Aurora 500W, based on 8400 |
| AU-520(M) | 2 | Yes | 4 | Aurora 500W, based on 8600 |

Detection: Use `theRadio.Model`, `theRadio.DiversityIsAllowed`, `theRadio.MaxSlices` rather than hardcoding.

## Migration Status (.NET 10 + x64) - COMPLETED

*Historical. Main moved to .NET 11 and dropped 32-bit on 2026-12-22 (#1271, #1260); see Tech Stack.*

**All phases complete:**
- Phase 0: Legacy cleanup (removed Icom, Kenwood, Generic radio support)
- Phase 0.5: Added FLEX-8400 and Aurora AU-510 to RigTable
- Phase 1-2: All C# projects converted to SDK-style
- Phase 3: All projects updated to `net10.0-windows` only
- Phase 4: Native DLL loading with architecture detection (`NativeLoader.vb`)
- Phase 5: WebView2 migration for Auth0 (`AuthFormWebView2.cs`)
- Phase 6: Dual x86/x64 build support with architecture-specific installers
- Phase 7: Cleanup (removed conditional compilation, updated documentation)

## Related Documentation

| File | Description |
|------|-------------|
| `MIGRATION.md` | FlexLib upgrade guide, TLS wrapper notes |
| `docs/CHANGELOG.md` | Version history |
| `C:/dev/jjf-private/planning/` | Product vision, design proposals, sprint plans — **PRIVATE, not in this repo** (2026-08-25) |
| `Agent.md` | Recent work summary (session context) |

## Releases

### Version Bump Checklist (IMPORTANT!)

**Edit `JJFlexRadio.vbproj` only** — update this line:

```xml
<Version>4.1.X</Version>
```

**Do NOT touch `My Project\AssemblyInfo.vb`.** Since the .NET 10 migration, version attributes are SDK-generated from the project file via `GenerateAssemblyInfo`. Only the vbproj's `<Version>` element matters. The 4-part build number (e.g. `4.1.16.42`) is computed automatically at build time from `<Version>` + `git rev-list --count HEAD` + `BUILDNUM_OFFSET`, so you never specify the 4th component by hand.

**Why this changed:** Pre-migration CLAUDE.md required updating both `.vbproj` AND `AssemblyInfo.vb` because the VB attributes overrode the project file. Post-migration, AssemblyInfo.vb no longer carries version attributes — they're SDK-generated. If you see older scripts or docs reference both files for version bumps, they're stale. Only the vbproj is the version source of truth now.

### Building Clean Installers

**Problem:** Incremental builds may use cached binaries with old version numbers. The `--no-incremental` flag does NOT reliably fix this (see warning above).

**Solution:** Always do a clean build when creating release installers:

```batch
# Option 1: Use the build script (recommended)
build-installers.bat

# Option 2: Manual clean build
dotnet clean JJFlexRadio.vbproj -c Release -p:Platform=x64 && dotnet build JJFlexRadio.vbproj -c Release -p:Platform=x64
```

**Verify the version before distributing:**
```batch
powershell -Command "(Get-Item 'bin\x64\Release\net11.0-windows\win-x64\jjflexible.exe').VersionInfo.ProductVersion"
```

### Creating a GitHub Release

1. **Bump version** in both files (see checklist above)

2. **Commit the version bump**:
   ```batch
   git add JJFlexRadio.vbproj
   git commit -m "Bump version to 4.1.X"
   ```

3. **Create and push a tag**:
   ```batch
   git tag -a v4.1.X -m "Release 4.1.X - Brief description"
   git push origin main --tags
   ```

4. **Build installers locally**:
   ```batch
   build-installers.bat
   ```

5. **Create GitHub Release and upload**:
   - Go to GitHub → Releases → "Create a new release"
   - Select your tag, add release notes
   - Upload the x64 installer .exe file
   - Or use gh CLI:
   ```batch
   gh release create v4.1.X --repo nromey/JJFlex-NG --title "JJFlexRadio 4.1.X" --notes "Release notes here" "Setup JJFlex_4.1.X_x64.exe"
   ```

   **IMPORTANT gh CLI gotchas:**
   - MUST use `--repo nromey/JJFlex-NG` — gh defaults to `upstream` (KevinSShaffer/JJFlexRadio) otherwise
   - MUST use `--notes` not `--body` (this version of gh)
   - There is one installer since 4.3 (x64); no x86 installer exists to upload
   - Always push tags to `origin` (nromey), not `upstream` (KevinSShaffer)

### Local Build Scripts

| Script | Purpose |
|--------|---------|
| `build-installers.bat` | Clean build + create the x64 installer |
| `build-installers.bat x64` | The same (`both` is accepted and means x64; `x86` is refused) |
| `install.bat` | Low-level installer script (called by build-installers.bat) |

### Nightly Debug Builds (end-of-dev-day to private testers)

At the end of a dev session that produced testable changes, stage a Debug build for private testers (currently Don) in the Dropbox folder. This is a deliberate act, not automatic — only run when Noel confirms.

**Channel purpose:**
- **Nightly Debug** = work-in-progress builds, testers accept instability, daily cadence
- **Stable Release** = milestone installers, periodic, goes top-level in Dropbox
- **Public Release** = GitHub Releases + jjflexible.radio (future)

Content flows forward: nightly → stable → public. Nothing skips tiers. See `memory/project_distribution_channels.md` for full model.

**Nightly procedure (run at end of dev day when asked):**

1. Verify a fresh Debug x64 build exists:
   - `dotnet build JJFlexRadio.sln -c Debug -p:Platform=x64 --verbosity minimal`
   - Confirm exe timestamp is current: `powershell -Command "(Get-Item 'bin\x64\Debug\net11.0-windows\win-x64\jjflexible.exe').LastWriteTime"`

2. Zip the build folder and archive to the NAS historical tree:
   - **Invariant:** a nightly build IS a Debug build, stamped with the full 4-part version. Release installers go through `build-installers.bat` and land in the same per-version historical tree, just under `installers\` / `x64\` instead of `x64-debug\` (the `x86\` folders of versions before 4.3 stay as history) — do not conflate Debug and Release subfolders.
   - Filename pattern: `JJFlex_<version>_<arch>_debug.zip` (e.g. `JJFlex_4.1.16.1_x64_debug.zip`), mirroring the Release installer naming.
   - Version comes from the exe's `FileVersion`. `build-debug.bat` computes it automatically from `<Version>` in `JJFlexRadio.vbproj` + `git rev-list --count HEAD` + `BUILDNUM_OFFSET`, and passes it to `dotnet build -p:Version=...`. (For manual builds, use the same formula — see `build-installers.bat`.)
   - **NAS (always, every build — history layer):** `build-debug.bat` copies the zip, NOTES, exe, and pdb to `\\nas.macaw-jazz.ts.net\jjflex\historical\<version>\x64-debug\`. Zip + NOTES are timestamped and never overwrite; exe + pdb refresh per version. Full bisectable build history lives here.
   - **Dropbox (only on `--publish` / tester-broadcast — current layer):** copy
     the new zip + NOTES, **verify they landed by reading them back at the
     destination, and only then delete** any older `JJFlex_*_debug*.zip` and
     `NOTES-*-debug*.txt`. Keeps Dropbox holding only the latest debug — testers
     never have to guess which is current. Rollback comes from NAS history, not
     from Dropbox. `LATEST.txt` names the current pair outright.

     **The order was the reverse of this until 2026-08-26, and the reversal is
     the fix (#230).** Deleting first meant a failed or partial copy left the
     testers with NOTHING, and the script printed "Done." either way — it checked
     neither the copy nor the purge. Copy-verify-purge cannot strand a tester: a
     failed copy leaves yesterday's build in place, which is a worse build but a
     working one. Exit codes 8 and 9 now report a publish that did not happen;
     do not "restore" the old order.
   - All private testers (Don, Justin, etc.) read from the shared Dropbox `debug\` folder.

2b. **READ `debug-notes.txt` BEFORE EVERY `--publish`, and check it describes THIS build.**
   It is an input to the generated NOTES and **nothing fails when it goes stale**, because a
   stale template produces a perfectly well-formed file. Added 2026-10-05: on 2026-10-03 it
   had not been touched since **2026-08-25**, so the build carrying the two defects Don
   personally reported handed him notes about the JJ Flexible Fix tool and mentioned neither.
   The same text had already ridden the earlier publish of the build he reported one of them
   on. **Every automated check passed** — uncommitted-tree refusal, 426 verified zip entries,
   both files verified at the destination before the old pair was purged, correct
   Version/Built/Commit read from the exe itself. **The one part a tester actually reads is
   the one part nothing validates.** `git log --since=<its mtime>` answers it in a second.
   See `memory/feedback_the_publish_validates_everything_but_the_prose.md`.

   **And write it for the tester who reported the defect, naming their report** — but never
   explain the operator's own domain back to them. The 2026-10-03 rewrite had to be rewritten
   because it told a ham what VOX does; see
   `memory/feedback_explain_our_decisions_not_the_operators_domain.md`.

3. Write a brief `NOTES-YYYYMMDD.txt` next to the zip — plain text, screen-reader friendly:
   - Date and current version from vbproj
   - What changed today (1-3 bullets)
   - Specific things to test
   - Known issues

**Rules:**
- Do NOT bump the version for nightlies — nightlies share the current dev version. The date in the filename disambiguates multiple nightlies that share a version.
- Do NOT auto-publish to public channels (GitHub, website). Only Noel initiates public releases.
- Do NOT ping testers — Noel handles communication with Don and other testers.
- Only run the nightly procedure after Noel confirms. Distribution is a deliberate act.

**Dropbox layout:**
- **The Dropbox root is machine-dependent** — `D:\Dropbox` on the ms-02 (the old hardcoded default, `C:\Users\nrome\Dropbox`, is wrong there). Resolve it from `%LOCALAPPDATA%\Dropbox\info.json` (`personal.path`) before any hand-drop; `build-debug.bat` and `publish-nightly-to-dropbox.ps1` do this themselves as of 2026-08-06. A hardcoded C:\ path on the ms-02 writes to an unsynced dead folder that looks like success.
- `<DropboxRoot>\JJFlexRadio\` — stable installers AND the latest end-of-day "nightly" debug zip (top level)
- `...\debug\` — shared debug nightlies + NOTES-YYYYMMDD.txt (all private testers read from here)
- `...\don\` — Don-specific artifacts (his crash dumps, custom builds, saved
  configs) **and the note channel.** Notes to Don are plain-text files named
  `READ-ME-FIRST-YYYY-MM-DD.txt`, sitting beside whatever they describe. This
  is a REGULAR channel, not an exception — Noel and Don correspond this way
  often, and only with Don. **Match the house style**, which the existing
  notes establish: plain ASCII (no em dashes or smart quotes), ALL-CAPS
  section headings, wrapped near 70 columns, and a
  `WHAT IS IN THIS FOLDER` section first. The voice is Noel's, first person,
  ham to ham, and it tells Don plainly when he can ignore something.
  **Do NOT underline the headings.** This line said "underlined with hyphens"
  until 2026-09-26, when Noel ruled it out — *"No need to underline stuff"* —
  and the reason generalises to every plain-text artifact a tester reads: a
  row of hyphens is punctuation a screen reader announces, so it is noise
  between the heading and the text it introduces. The capitals already mark
  the heading. `build-debug.bat`'s generated NOTES was already doing this
  correctly; only this sentence was wrong.
  **Claude may write these when asked; Claude never sends anything else to a
  tester** — the standing rule that Noel handles tester communication is
  unchanged, and this folder is the one place he delegates the drafting.
- `...\justin\` — Justin-specific artifacts (as he comes online as a tester)
- `...\old\` — archived previous stables (for rollback)
- `...\crash\` — user-submitted crash dumps

**WHEN A TESTER RESULT IS EXPECTED, CHECK THE DROPBOX TOP LEVEL AND `crash\` AS WELL AS
their own folder.** A tester drops a file where it is convenient, not where the convention
says. Added 2026-10-05: Don verified both of his own reported defects on his 6300 over
SmartLink on 2026-10-03 — the one path nobody else could test — and left the trace at the
**top level** rather than in `don\`. It sat there for two days while three separate
documents were written saying "untested on his 6300". **Looking in the agreed place found
nothing and read as no result.** See `memory/feedback_absence_is_not_evidence.md`.

**End-of-day "done developing" workflow (distinct from per-tester `--publish`):**

When Noel says "done developing" or equivalent, that's the seal-the-day trigger. This is separate from the tester-broadcast nightly publish (`build-debug.bat --publish` to the `debug\` subfolder). End-of-day publishes a "nightly" debug snapshot to the Dropbox TOP LEVEL — a single artifact that represents today's state, replacing any prior day's nightly.

**Step 0 — Pre-seal cross-surface sweep (MANDATORY).** The current Claude session may not have observed all of today's work. Other Claude sessions may have run on rarbox, on parallel-track worktrees, on different machines. Memory entries get authored across sessions. Before writing Agent.md's seal entry or the AAR, sweep these surfaces:

- **Memory files modified today — READ ALL OF THEM, don't grep for relevance.** Check mtimes in `C:\Users\nrome\.claude\projects\c--dev-JJFlex-NG\memory\` for files touched today. **Read every memory entry that's new or modified today, every one, even if the title doesn't seem topic-relevant.** Memory cross-references mean unrelated-titled entries often hold load-bearing facts (the 2026-05-08 R2 work was captured in `project_blindhams_data_layer_migration.md`, NOT in a `project_phase_0_*.md` entry — anchoring on title-relevance would miss it). The cost of reading 5-10 today-modified entries is minutes; the cost of missing one is a permanent gap.
- **Every worktree's git log since midnight.** `git log --since=midnight` on main + every active track worktree (`jjflex-braille`, `jjflex-flexlib-42`, `jjflex-multi-radio`, plus any spawned that day). Cherry-pick origins, taeraflops-driven branches, and in-flight feature work all surface here. Do this PER worktree — each has its own HEAD.
- **Other local repos beyond JJFlex-NG.** `ls C:\dev\` and check git log on any sibling repos with today-mtime activity (e.g. `jjf-data`, `jjflexible-connect` (scaffolded 2026-08-03), future `bh-data`, others). These are separate clones, not worktrees of JJFlex-NG, so they don't show up in `git worktree list`. **The 2026-05-08 gap that exposed this sub-rule:** the entire Phase 0 B-E work landed in `nromey/jjf-data` (cloned to `C:\dev\jjf-data`), which never appears under JJFlex-NG; sealing only against JJFlex-NG missed the GitHub Action + R2 sync entirely.
- **The other major projects — Freight Fate and Civ VI Access.** These are full parallel projects, not side repos, and they routinely out-produce JJFlex on a given day. Check **main project roots only, not their worktrees** (`C:\dev\Freight-Fate`, `C:\dev\Civ-vi-access`); Freight Fate alone spawns a dozen `ff-*` worktrees whose work lands in the main repo anyway. For each, report branch, dirty count, and **unpushed commit count** (`git log --branches --not --remotes --oneline`). **The 2026-08-01 gap that exposed this sub-rule:** Freight Fate was sitting on 16 unpushed commits and Civ VI on 45 — months of work existing on exactly one machine — while the seal SOP looked only at JJFlex. The NAS dev mirror preserves `.git`, so mirroring covers the durability; **pushing those repos is Noel's call, not the sealing session's**, because they have outside contributors and pushing is outward-facing.
- **External infrastructure activity.** Look for today-dated changes on rarbox/roarbox/Cloudflare/R2/NAS. Memory entries are the primary record of on-box-Claude work; NAS folder mtimes also reveal activity beyond just the seal backup itself; Dropbox top level + debug/ may have publishes from earlier in the day. Cloudflare dashboard activity (R2 bucket creates, custom-domain hookups, cache rules) is captured indirectly via memory entries authored by the session that did the work — see the all-memory-read rule above.
- **Active planning docs modified today.** `find JJFlex-private/planning/active/ -newermt today` — walkthroughs, runbooks, briefings, agendas. The session that authored these may not be the session sealing the day; their mtimes reveal what work happened. Specifically the 2026-05-08 `phase-0-bcde-walkthrough.md` was sitting in active/ with a same-day mtime explicitly stating what got done; not opening it was part of why the second-pass also missed B-E.
- **For-claude / for-noel deltas.** New pull-docs landed today? Existing ones processed today? Each round-trip reflects decisions that need durable absorption.
- **Codex activity.** Codex works under Claude's lead (see "Working with Codex" under Workflow), so its day is part of this sweep, not a separate one:
  - **Commits carrying the Codex trailer**, in every repo and worktree: `git log --since=midnight --all --grep="Co-Authored-By: Codex"`. Attribute them by system in Agent.md and the AAR.
  - **Codex reports in `JJFlex-private/planning/for-claude/`** (file names containing `codex`). Process each before sealing — memory, register, evaluation log — or list it as carried over.
  - **Briefs still in `for-codex/`** rather than `for-codex/done/`. Each is either in progress or was cut off at the usage limit, which gives no warning. List them.
  - **Every Codex run today has an entry in `JJFlex-private/planning/codex-evaluation.md`**, and its running tally is updated. That log is the evidence for whether the plan is worth upgrading, so an unlogged run is a hole in the decision.

**AND DO NOT TRUNCATE THE SWEEP'S OWN OUTPUT. A cut-off list reads exactly like a complete
one.** Added 2026-10-12, its first instance: the sweep that opened that seal ran
`git log --since=<last seal> --oneline | head -20` over a 22-commit span, concluded that
**2026-10-07 was idle, and nearly sealed a work day out of existence** - #704's live-microphone
finding was commit 21 of 22. Nothing failed; `head` is not an error. **Count first, then list**
(`git log ... | wc -l`), or sort by day and print the per-day counts (`--date=format:'%Y-%m-%d'
| sort | uniq -c`), which makes an absent day visibly absent rather than merely unlisted. Same
shape as `feedback_absence_is_not_evidence.md` and the `JJFlexRadioTrace-2026*.txt` glob trap
above: **name every cause of the empty result before concluding from it, and a pager or a
`head` is one of the causes.**

**The anchoring failure mode that motivated the "read all" rule:** the reflexive search-for-topic-relevant-artifact pattern finds ONE file and treats it as the answer. The right starting prompt is "show me everything modified today, then synthesize," not "find the artifact about X." See `feedback_anchoring_on_first_relevant_artifact.md` for the lesson + corrective.

The seal entry's "Cross-surface activity" bullet list MUST cover everything found in the sweep, not just what this session directly did. The AAR's per-surface section MUST do the same. **A 5-minute thorough sweep prevents a permanent gap in the durable record.**

1. **Promote latest debug zip to Dropbox top level as nightly:** Run `publish-nightly-to-dropbox.ps1`. Copies the newest debug zip from NAS `<version>\x64-debug\` to Dropbox top level, replacing any existing `JJFlex_*_x64_nightly.zip` and `NOTES-nightly.txt` there. This is the easy-to-find "what's today's build?" artifact, distinct from the `debug\` subfolder tester distribution. **Skip this step on docs/memory/planning-only days** where no new debug build was produced — the prior day's nightly still represents current code state.

   **ALSO SKIP IT WHEN THE DAY'S ONLY TESTABLE CHANGE IS UNVERIFIED AND COULD BE UNSAFE,
   and say in the seal entry that you did.** Added 2026-10-02, its first instance: the day
   produced one commit, a **transmit-path** change (#565, the microphone now streams
   continuously while receiving) that had never been exercised on a radio, and the first
   check on the next morning's bench sheet existed precisely because it could prove the fix
   unsafe — a continuously open microphone can let a shack fan key the radio unattended.
   Promoting that to the Dropbox top level puts it where a tester looks for "today's build".

   **The reasoning, so it generalises past transmit:** a nightly promote is a soft
   publish — nobody is told, but the artifact is where Don goes when he wants the current
   bit. The NAS archive is the durability layer and it is already complete, so skipping
   costs nothing and leaves the tester on a build that works. **A build is promotable when
   its changes have been exercised, not when it compiles.**
1a. **Memory index check (before the memory backup):** check the size of
`C:\Users\nrome\.claude\projects\C--dev-JJFlex-NG\memory\MEMORY.md`. Hard read
limit ~24.4KB, harness warns near 19.5KB; treat **~12KB as the seal threshold**
now that the index is split.

**Structure, as of 2026-08-19.** MEMORY.md is an always-loaded CORE, not a full
index. It holds current state, the rules that fire with no topic cue
(accessibility, description drift, no time estimates, build safety), Noel's
trigger phrases, terminology, user preferences and project history — plus one
pointer line per topic index. The ~200 topic pointers live in
`index_product_identity.md`, `index_radio_hardware.md`, `index_dsp_audio.md`,
`index_build_release.md`, `index_testing.md`, `index_infrastructure.md`,
`index_workflow_process.md`, `index_dev_practices.md` and
`project_closed_history_index.md`.

**A new memory therefore goes in the matching topic index, NOT in MEMORY.md.**
The core only grows when something must fire without a cue. The triage line is:
*topic-triggered knowledge can move one hop; reflex-triggered rules cannot.*

Each pointer line in the core NAMES the contents of its index on purpose. The
recurring failure is not being unable to fetch a memory, it is not realising
one exists — see `feedback_grep_memory_before_asserting.md`. Preserve that
naming when editing a pointer line, or the index stops doing its only job.

**Verify after any restructure:** every file on disk must be reachable from
MEMORY.md or exactly one index, and no link may dangle. Diff the link set
against the previous MEMORY.md before overwriting it — the first attempt on
2026-08-19 silently dropped one entry, caught only by that check.

**Archive sweep — do this every seal, it is where the headroom comes from.**
The index shrinks in proportion to work that FINISHES, but only if closure was
recorded. So:

- When today's work closed something a memory describes, stamp that memory now,
  with a banner at its top: `> **RESOLVED / SHIPPED / SUPERSEDED — <who>,
  <date>: <what changed>**`. Stamp the *reasoning*, not just the fact — see
  `project_as_retry_pathway_regression.md`, filed as a networking regression and
  actually closed by authentication work nobody had connected to it.
- Then sweep for the BANNER, not the word. Anything stamped, whose work nothing
  live still depends on, moves into `project_closed_history_index.md` and out of
  the core.

  **This step said `grep -lin "RESOLVED\|SHIPPED\|SUPERSEDED\|CLOSED" *.md`
  until 2026-10-18, and that search is worse than useless.** Run on 318 entries
  it returned twenty-plus hits, nearly all false positives, because it matches
  the word anywhere in a body — it flagged
  `feedback_grep_memory_before_asserting.md`, one of the most-consulted rules in
  the tree, merely because the entry discusses things that were resolved. **A
  sweep whose output you must skim is a sweep that finds nothing**, which is the
  failure this step exists to end. Match the banner form this step prescribes
  two paragraphs above — `> **RESOLVED` / `> **SHIPPED` / `> **SUPERSEDED` at
  the top of the entry, after the frontmatter — which on the same tree returned
  six hits and no noise. Of those six, three were already archived and two were
  partial or were themselves the resolution, so **expect the honest yield to be
  one or two entries, not a cull.**
- Age is NOT the signal. `project_anti_patterns_from_blindcat.md` is one of the
  oldest entries and is consulted constantly. Closure is the only signal.

Without the stamp this sweep finds nothing: the four entries archived on
2026-08-19 were discovered only because earlier sessions happened to write those
words into them by chance, and anything that closed quietly stayed in the
always-loaded core indefinitely.

Added 2026-08-06 after the index hit the warning threshold; rewritten
2026-08-19 when the flat index reached 18.5KB and was split into a 9.8KB core.
2. **Memory backup — ALL projects, not just JJFlex:** `backup-memory-to-nas.ps1` snapshots **every** per-project Claude memory tree found under `C:\Users\nrome\.claude\projects\`. JJFlex keeps its legacy flat path (`historical\memory\memory-<ts>.zip`) so its dated series stays unbroken; every other project lands at `historical\memory\projects\<slug>\memory-<ts>.zip`. As of 2026-08-01 this picks up **Freight Fate** (`C--dev-Freight-Fate`, ~118 files) and **Civ VI Access** (`c--dev-Civ-vi-access`, ~175 files), neither of which had ever been backed up. Pass `-PrimaryOnly` for the old JJFlex-only behaviour. **Critical:** these trees live under the user profile, so the `C:\dev` mirror in step 3a does NOT cover them — this script and step 2a are their only backup paths. Keep running it even though 2a also sweeps up `memory\`: this one produces the per-project dated series that `memory-<ts>.zip` history depends on.
2a. **Claude Code state backup:** `backup-claude-state-to-nas.ps1` snapshots the whole `C:\Users\nrome\.claude` tree plus `~\.claude.json` to NAS `historical\claude-state\claude-state-<ts>.zip`. Keeps the last 12, prunes older. This is the **session transcripts** — the `.jsonl` files under `.claude\projects\<slug>\` that hold every conversation Claude Code has had, and the only thing `claude --resume` can read. Nothing else backs them up: step 3a mirrors `C:\dev` and these live under the user profile; step 2 takes `memory\` only; git covers none of it. They are also on a retention timer — Claude Code sweeps transcripts older than `cleanupPeriodDays` at startup, and on 2026-08-01 that removed nine June sessions across Civ VI Access and the flashdrive project. `cleanupPeriodDays` is now pinned to **365** in `~\.claude\settings.json`, but retention only widens the window; it is not a backup. Excludes regenerable state (`cache`, `plugins`, `shell-snapshots`) and `.credentials.json` — that is a live OAuth token, and re-auth is one `claude` launch. `file-history\` (the ~150 MB `/rewind` snapshot tree) is opt-in via `-IncludeFileHistory`. **Re-measured 2026-10-12: 600 MB compressed from 1,927 MB raw, across 2,424 files** (2026-09-30: 575 MB / 1,813 MB / 2,353 files). This line said "~180 MB compressed from ~415 MB raw" and was roughly 4x low -- long sessions with large contexts grow the transcript tree fast, so budget minutes for the step and several GB on the NAS for the twelve retained snapshots. Re-measure rather than trusting this number. **A single long-running session can dominate the total** - on 2026-10-12 one transcript was 836 MB of the 1,927 MB raw, because a session resumed across 61 days keeps appending to one `.jsonl` and compaction shrinks the context, never the file.

   **Codex's home folder, `%USERPROFILE%\.codex`, is NOT covered by this or any other script yet (#575).** It holds `config.toml`, written by hand with its reasoning in the comments, and Codex's session history. Whatever eventually backs it up must leave out `auth.json` — a live ChatGPT sign-in token, excluded for the same reason as `.credentials.json` above — and must not copy the SQLite files while Codex is running.
3. **Private docs backup:** `backup-private-to-nas.ps1` snapshots `C:\Users\nrome\JJFlex-private\` to NAS `historical\private\<date>\`. Captures easter eggs, unlock codes, and other private-docs state.
   **Run it ON ITS OWN, never chained with another script, and read its exit code** (#872): 0 complete; 5 a snapshot was made but some held files were left out (it names them); 2, 3 and 4 mean no snapshot. It copies to a staging folder before zipping, so one locked file no longer fails the whole run, and it leaves out regenerable build trees. **It keeps the newest 30 snapshots** (ruled by Noel 2026-11-11); the 119 older ones were moved, not deleted, to `historical\private-archive\` that night, out of the prune's reach.
3a. **Dev directory mirror:** `backup-dev-to-nas.ps1` mirrors `C:\dev` to NAS `historical\dev-mirror\` (single rolling snapshot, overwrites previous). Captures non-git-recoverable material: vendor research clones (smartsdr-extracted, Dot Pad SDK, AetherSDR), per-project `.claude\` state, uncommitted worktree work. Excludes build artifacts (bin/obj/.vs) and dependency caches (node_modules/packages/target). Recovery window is "today only" — git is the time machine for source repos, dated history for memory and private already exists.

> **Invocation note for these (and any other repo-root) .ps1 scripts:** they live at the **repo root** (`C:\dev\JJFlex-NG\`), NOT in a `scripts/` subdirectory. Invoke with PowerShell's call operator: `& "C:\dev\JJFlex-NG\backup-memory-to-nas.ps1"`. Avoid `powershell -File <path>` — when the path is invalid the failure still looks like success, but **not for the reason this line used to give.** Measured 2026-08-27: the wrapper exits **-196608**, not 0. That matters because batch files test it with `if errorlevel 1`, which is a **greater-than-or-equal** test, so a negative exit code sails straight through it. Guard by testing the file exists before calling it, not by checking the exit code afterwards. The same applies to other repo-root .ps1 helpers (build scripts, publish scripts).
>
> **The repo-root `.bat` files have their own trap, hit 2026-08-31:** from the
> Bash tool, `cmd //c build-debug.bat` reports *"is not recognized as an internal
> or external command"* even standing in the repo root. Run them through the
> **PowerShell tool** with the call operator instead — `& "C:\dev\JJFlex-NGuild-debug.bat"`
> — which works and gives you the script's own output.
3b. **Dependency vulnerability check:** run `dotnet list package --vulnerable
   --include-transitive` from the repo root. Two seconds, and it is the only
   security gate in the seal. Any `NU1902`/`NU1903` line names a package with a
   published advisory — record it in the seal entry and fix it, or say
   explicitly why not. **Run it on the tracked projects OUTSIDE the
   solution as well, one at a time** (`git ls-files '*.csproj'`, less the ones
   `JJFlexRadio.sln` names; sixteen on 2026-12-22). The solution alone reads as
   clean without them: on 2026-12-21 `tools/record-index` carried two published
   advisories this step could not show. `ComPortPTT` cannot restore and is dead;
   report it as not read, never as clean. **Freshness is a different question and does NOT belong
   here** — `--outdated` returns twenty-odd packages that move on a scale of
   months, and reading that list daily trains you to ignore it. Freshness is
   Dependabot's job; this step is only about advisories. Added 2026-08-17 after
   SharpCompress 0.40.0 sat in the tree with a known moderate-severity
   vulnerability, surfacing in eighteen projects, unnoticed because nobody ever
   ran the check.

   **Freshness has its own WEEKLY sweep now, ruled by Noel 2026-11-23** (#867):
   a track takes every STABLE release (never a prerelease) after writing down
   its changelog delta, and the build tools are updated, every week, by
   `C:\dev\jjf-private\planning\dependency-sweep\WEEKLY-SWEEP.md`. This step
   cannot see the gap that prompted it: the app ships its own .NET runtime, so
   the build machine's SDK decides what users get, and on 2026-11-22 that
   runtime was four security releases behind with this check green. NuGet
   advisories say nothing about the runtime or the hand-pinned native DLLs.

3b-bis. **Is the weekly sweep due? Ask the date, not anyone's memory.** Ruled by
   Noel 2026-12-21, *"every week after this without fail"*, because the weekly
   rule of 2026-11-23 did not run once in four weeks: Python's default was
   three releases behind and none of that month's package updates had gone in.
   Run it on its own and read the exit code:

   ```
   & "C:\dev\JJFlex-NG\check-dependency-sweep-age.ps1"
   ```

   0 current; 1 due (the newest `dependency-sweep/YYYY-MM-DD.md` record is over
   seven days old, or none exists); 2 not measured (the folder was not found,
   which is never "current"). It reads the date in the record's NAME, never the
   file's modification time, so editing an old record cannot make it look new.

   **When it says due, the seal entry says so, and the sweep's READ half runs
   next: an audit and a report for Noel, nothing applied.** Ruled the same
   morning: *"it should probably produce a report for me to look at and then we
   can apply the updates."* The report goes to `planning/for-noel/`, decisions
   first; the update track launches only after he has read it. Procedure:
   `WEEKLY-SWEEP.md`, as above.
3c. **Memory drift check:** run `& "C:\dev\JJFlex-NG\check-memory-drift.ps1"`.
   Seconds, and it is the only automated defence against the project's dominant
   defect class. It walks every memory entry, extracts the file paths each one
   names, and reports the ones no tree contains. **These are CANDIDATES, not
   errors** — a missing path can mean the entry is stale, or that it describes
   something deliberately removed. Judge, then either fix the entry or stamp it
   `RESOLVED`/`SHIPPED`/`SUPERSEDED` so it stops flagging and the archive sweep
   in 1a can find it.

   **It also checks SYMBOLS now, as of 2026-08-27 (#272)** — backticked
   identifiers in memory entries **and in the task register**, against every
   identifier in the code. Same discipline, same "candidates, not errors", same
   "do not chase the count to zero". A stale symbol in a TASK is the expensive
   one, because tasks are read by agents about to write code: **fix the task in
   `tasks.md` directly.** There is no regeneration step any more — see 3c-bis.

   Its header claimed symbol extraction from the day it was written and had
   none for six days — the tool's own defect class, in the tool. Anyone relying
   on it to catch a rename got a green result for nothing.

   **Two checkers, split by corpus, and neither should grow into the other.**
   This script owns the memory tree and the task register, which live outside
   every repo. `Radios.Tests/IntegrationPassInstructionTests` owns this file
   and `MIGRATION.md`, and is scoped by `git ls-files` on purpose. Do not point
   the drift checker at CLAUDE.md, and do not give the integration pass a walk
   into the user profile.

   Added 2026-08-21. Its first run found three real drifts in minutes, **two of
   them in this file**: the keyboard audit told you to grep `KeyCommands.vb`
   (it is `JJFlexWpf/KeyCommands.cs`, and a literal grep returns nothing, which
   reads as "no key bindings changed" and silently skips the audit); the
   SmartLink section promised a legacy `AuthForm.cs` fallback that was deleted
   in `ba6b2e2b`; and eleven memory entries named `KeyCommands.vb` or
   `publish-daily-to-dropbox.ps1`, neither of which exists.

   **IT DOES NOT SWEEP WORKTREES, so a sprint manufactures false positives.** Verified
   2026-09-30: it walks six fixed trees (`JJFlex-NG`, `jjf-data`, `jjflexible-connect`,
   `rigmeter`, `prism`, `JJFlex-private`) and no `jjflex-*` worktree. A memory entry or task
   naming a symbol that exists only on an unmerged track branch therefore reads as stale --
   `ClientRowPhrase` flagged that day purely because it lives on `sprint45/track-l`. **Check a
   flagged symbol against the track branches (`git grep <name> <branch>`) before calling an
   entry stale**, and expect the count to rise during a sprint and fall at the merge.

   **IT DOES NOT SWEEP THE RESEARCH CLONES EITHER, and that now costs a false positive on
   brand-new entries.** Added 2026-10-18: the AetherSDR survey entry, written that day, flagged
   immediately because it names paths inside `C:\dev\AetherSDR` — a clone this machine holds and
   the checker does not walk. **That matters more than an ordinary false positive**, because the
   one signal this tool offers is "a NEW entry appeared", and a vendor-research entry will always
   trip it on the day it is written. Either add the clones to the tree list or expect every survey
   entry to arrive pre-flagged.

   **AND IT DOES NOT CHECK THE `[[link]]` GRAPH AT ALL.** It walks file paths and code symbols.
   Measured 2026-10-18: **94 dangling wiki-links across 38 memory entries**, 43 of them a plain
   hyphen-for-underscore mismatch against a file that exists, which is mechanically repairable and
   was. **51 remain and need judgement.** Step 1a already requires that "no link may dangle" after
   a restructure; nothing was enforcing it, so the graph had been quietly rotting.

   **Do not chase the count to zero.** Roughly half the remaining hits are
   entries legitimately naming files in estates this machine does not hold
   (Blind Hams data, rarbox triage) or planning docs that were archived on
   purpose. The number to watch is a NEW entry appearing, not the total.

3c-bis. **The task register is a FILE now, and it is the source of truth.**

   - `C:/dev/jjf-private/planning/active/tasks.md` — open tasks.
   - `C:/dev/jjf-private/planning/active/tasks-archive.md` — closed ones, plus
     the old BUG- number mapping.

   Migrated 2026-08-27. Both are git-tracked in JJFlex-private (**no remote, and
   a `pre-push` hook refuses outright** — it is a private estate, not a repo
   waiting to be published). `C:\dev\jjf-private` is a junction to the same
   tree, so either path reaches it.

   **Edit them by hand. There is nothing to regenerate and nothing to sync.**
   Every task carries a status line of the form
   `> #264 · OPEN · opened 2026-08-26`, and all 327 of them are substring-unique
   within their file — the middle dot right after the number is what makes `#10`
   not match inside `#100`. Closing a task is one literal replacement.

   **THE TASK TOOL IS NOT THE REGISTER, AND IT IS NOW EMPTY.** Emptied
   2026-08-28: it still held all ~300 numbers with statuses frozen at the
   migration, and it is injected into every session, so it read as live. That is
   the drifted-mirror failure the migration existed to end — an agent consulting
   it would have seen `#236` open after it shipped and would not have seen
   `#310`–`#333` at all. One sentinel entry remains, pointing here.

   **Its ids are a separate space and they collide.** The sentinel was
   auto-assigned 310; `#310` in `tasks.md` is an unrelated task. Never read a
   task-tool id as a register number. Use the tool freely for a session's own
   throwaway checklist; **anything that must outlive the terminal goes in
   `tasks.md`.**

   **Numbering never restarted, and must not.** `#1`–`#309` came across from the
   old store unchanged so that every reference in memory entries, `Agent.md`,
   commit messages and code comments still resolves; `#310`+ are new. Renumbering
   would strand all of them, which is exactly what the abandoned `BUG-` scheme
   did — its only mapping now lives at the end of `tasks-archive.md`. **Never
   assign a new `BUG-` number.**

   `export-task-register.ps1` is **SUPERSEDED**; `task-register.md` is left in
   place carrying that stamp so a stray run overwrites the dead file rather than
   the live one. Retiring the script outright is Noel's call, not a sealing
   session's.

   **Why this replaced a generated mirror.** The old check existed because the
   task store lived under the user profile, outside git, and vanished with the
   terminal — so the file was a mirror, and *a drifted mirror looks identical to
   a correct one*. That was not theoretical: `research-queue.md` carried an OPEN
   WORK REGISTER created 2026-08-14 with the instruction "keep this current",
   and nine days later it said 34 open while the store held 77. The same
   reconciliation found the drift also runs the *other* way — a section headed
   "Not yet in the task store" was 11 of 15 already done. **A stale list
   understates progress as readily as it overstates it.**

   **There IS still one mirror, and it is generated: regenerate it at every
   seal.** `open-tasks-summary.md` is the one-line-each list of OPEN tasks Noel
   prioritises from, built from `tasks.md` by `regen-open-tasks-summary.py`
   beside it. One command, about a second:

   ```
   python "C:\Users\nrome\JJFlex-private\planning\active\regen-open-tasks-summary.py"
   ```

   **Check it by mtime, not by memory** — if the summary is older than
   `tasks.md`, it is stale, and no judgement is required to see that.

   **Added 2026-09-20 after it drifted for 18 days.** A memory already said to
   regenerate it after any turn that touched the register, and that memory's
   stated defence was that regenerating is "one command rather than a
   discipline" — which is false, because **running a command at the right moment
   IS a discipline.** It was last built 2026-09-02, the same day that memory was
   written. It claimed 264 open tasks, highest #533; the truth was 303, highest
   #591, so everything from #534 up was invisible, including #590 (harm-others)
   and #589 (the gate on Don's test script). **The stale list was SHORTER**, so
   it understated the work by 39 tasks while reading as complete. A turn can be
   forgotten; the seal is a place someone always stands.

   **A hand-edited file cannot drift from itself**, which is why the mirror
   check is gone rather than repointed. If a checker is ever wanted here, the
   one with ongoing value validates `tasks.md`'s own invariants — unique status
   lines, no duplicate numbers, heading and status in agreement.

   **The migration read the STORE, not the previous export.** The generated file
   had flattened all 168 closed tasks to one-line subjects; going back to the
   store recovered **4,135 lines of decision record** that a file-to-file
   migration would have dropped without anything noticing.

3c-ter. **Junk box intake. Ruled by Noel 2026-11-02:** *"we need to add an event so
   that we re-process the junkbox and add, categorize, and prioritize junkbox items as
   we are adding new tasks to the register."* Run it after 3c-bis, before the summary
   is regenerated for the last time.

   - **Every entry opened since the last seal gets a TARGET.** Find them by the
     `opened <date>` on their status lines. Read each one and decide: JUNKBOX,
     a sprint, RULING, DESIGN or DEFER. A new entry with no target is how the junk
     box loses things.
   - **Every JUNKBOX entry gets a `**PRIORITY:**` line** (`high`, `medium` or `low`,
     then the reason in a few words): this seal's new ones first, then work the
     unprioritized backlog down, newest first. The rubric is in the handoff below.
     Category is the summary script's title grouping; if an entry sits in the wrong
     group, retitle it rather than adding a field.
   - **Close what a merged junk box batch fixed**, with its commits, and file the
     batch report's "For the register" list.
   - **Regenerate.** The same command as 3c-bis now also writes
     `open-junkbox.md`, the junk box sorted by priority and category. **The junk box
     has no file of its own: it is every open entry whose TARGET says JUNKBOX**, so
     the generated view cannot drift from the register.
   - **Report in the seal entry:** how many entries were targeted, how many
     prioritized, and how many JUNKBOX entries remain unprioritized. That last number
     should fall seal by seal.

   How a batch is picked and run, start to merge:
   `C:\dev\jjf-private\planning\junkbox-harness\JUNKBOX-HANDOFF.md`, with the brief
   template beside it.

3c-quater. **Move old for-claude files to the NAS. Ruled by Noel 2026-11-19:** *"no need
   to have thousands of files just hanging out."* Entries older than a week go to
   `historical\for-claude\` as one LZMA2 `.tar.xz` per ISO week, each with a plain file
   list; never a local archive. Dry run first, then `--go`:

   ```
   python -I C:\Users\nrome\JJFlex-private\tools\archive-for-claude.py --go
   ```

   It keeps anything an open task cites, removes nothing until the archive lists the same
   files and the NAS copy's hash matches, stages the deletions in JJFlex-private for the
   seal's commit, and tags each citation of a moved file with its archive. Run it before
   the private-docs backup in step 3, so the snapshot does not carry what just left. Detail:
   `memory/feedback_for_claude_old_files_go_to_the_nas.md`.

3d. **AppData config backup:** run `& "C:\dev\JJFlex-NG\backup-appdata-to-nas.ps1"`.
   Snapshots the operator's CONFIGURATION out of `%AppData%\JJFlexRadio\` to
   `historical\appdata\` as a dated zip. **Measured 2026-10-17: 32 files and
   0.03 MB compressed**, so it costs nothing and can be run freely. Keeps 24 by
   default. This line said "about 73 files and 0.07 MB" until then; the filter
   is intact — the five staged categories sum exactly to 32 — and the drop is
   explained by connection profiles going from 51 to 7. **Re-measure rather
   than trusting either number**, and when a count looks low, establish which
   of "the doc is stale" and "the backup silently covers less than it used to"
   is true before reasoning from it. They call for opposite responses.

   **Nothing else covers this directory.** `backup-dev-to-nas.ps1` mirrors
   `C:\dev`; `backup-claude-state-to-nas.ps1` takes `~\.claude`;
   `backup-private-to-nas.ps1` takes JJFlex-private. All three live outside
   `%AppData%`, so until 2026-08-21 the operator's key map, audio config, radio
   entries and 51 connection profiles existed in exactly one place.

   **AND CONFIG IS ONLY FIVE OF FOURTEEN SUBFOLDERS, so parts of this tree are
   still in exactly one place — see #728.** Found 2026-10-17 while checking the
   count above. `alarm-journal` holds 27 files and 6.5 MB of dated journals and
   preroll captures from real sessions, and `output-transcripts`, `FixerRuns`,
   `SignalCaptures` and `profile-reports` are likewise untaken. **A measurement
   cannot be re-taken from a later state**, which is the same reasoning that
   created this step. `WebView2` (37 MB of regenerable cache) and `Recordings`
   (155 MB) are correctly excluded and should stay that way.

   **Added 2026-08-21 after a background agent's worktree build rewrote
   `KeyDefs.xml`.** Every instance shares `%AppData%` regardless of which binary
   started it, so an agent that launches its own build runs that build's
   config migrations against the operator's LIVE settings. Nothing was
   obviously broken, but with no prior copy anywhere, "did that damage
   anything?" could not be answered — and still cannot, for that day.

   Config only by default. `-IncludeDiagnostics` adds `Errors\*.zip` and
   `Traces\`; raw `.dmp` files are NEVER taken — measured 2026-08-21 at 428 to
   516 MB each, and the `.zip` bundle beside them is what a support
   conversation actually reads.

3e. **NVDA speech transcript: take it, then archive it.** Ruled by Noel
   2026-09-05, after four exchanges were spent trying to characterise a doubled
   announcement from memory and one transcript settled it, killed a plausible
   wrong hypothesis, and surfaced two defects nobody was hunting (#521's first
   captured reproduction, and #551).

   **Before a session that will press keys, restart NVDA into IO level:**

   ```
   nvda -r -l 12
   ```

   - **`-r` is load-bearing.** `-l` alone does NOT replace a running instance:
     the log carries on at the old level, with no error and no clue. Verified
     2026-09-05 - same PID, same start time, nothing changed.
   - **12, not 10.** Speech is logged at **IO (12)**. DEBUG (10) captures it too
     and buries it under thousands of lines of internals. The ladder is DEBUG 10,
     IO 12, DEBUGWARNING 15, INFO 20, WARNING 30, ERROR 40.
   - **Verify with a positive control before spending a test on it.** Read the
     last few `Speaking` lines back and confirm they are things the operator has
     just heard. Do not assume the level took.
   - **Mark the byte offset of `%TEMP%\nvda.log` before the test** and read only
     what follows, or the session's own chatter swamps the capture.

   **Why it is worth the noise:** it captures what NVDA says, including the
   announcements NVDA generates ITSELF - window titles, focus changes, title
   rewrites - which our own trace structurally cannot see, because we never said
   them. It also removes the operator as the instrument: "was that the same
   sentence twice, or two different ones?" is a question a transcript answers and
   a person should not have to.

   **At seal time, archive both logs, dated.** `%TEMP%\nvda.log` is the live
   session and `nvda-old.log` the previous one, and **both are recycled every
   time NVDA restarts** - so they are taken at the seal or they are lost. Plain
   text, compresses hard.

   **They go to JJFlex-private or the NAS, NEVER the repo.** The log holds
   everything NVDA spoke in EVERY application - window titles, mail, whatever was
   on screen - so it is personal data by construction rather than by accident,
   and this repo is PUBLIC.

   **JJFlex-private already keeps them out of ITS git too, and that is deliberate** -
   `nvda-logs/` is excluded at `.gitignore:5`, verified 2026-10-12, so the files sit in the
   working tree and travel only in the `backup-private-to-nas.ps1` zip. **Do not "fix" the
   untracked status by committing them.** Convention is
   `nvda-logs/<YYYY-MM>/<YYYY-MM-DD>-nvda.log` and `-nvda-old.log`.

   **And check the level BEFORE trusting the capture, not after.** `grep -c Speaking` on the
   log answers it in a second, and zero means the session was never at IO 12. On 2026-10-10 a
   three-hour session at the radio ran entirely at INFO, so the one sentence that would have
   settled #712 - the Step 2 registration line, verbatim - was never recorded, and the operator
   had disconnected before reading it out. **The capture is cheap; discovering afterwards that
   it was not armed costs the measurement.**

3f. **Codex can still read what Claude writes.** No model call, seconds each.

   ```
   dotnet test Radios.Tests/Radios.Tests.csproj -c Debug -p:Platform=x64 --filter "FullyQualifiedName~CodexInstructionFileTests|FullyQualifiedName~IntegrationPassInstructionTests"
   ```

   That fails if `AGENTS.md` grows past three quarters of Codex's 32 KiB read limit (Codex truncates silently), if a rule it restates stops appearing in this file, or if it sends Codex to a memory folder this file does not name. **Whenever this file's wording of a rule changes, change `AGENTS.md` in the same commit** — this test is what notices when that was forgotten.

   Then the positive control that Codex really loads it, from the repo root:

   ```
   codex debug prompt-input | findstr /c:"Claude Code leads this"
   ```

   No output means every Codex session is starting without the rules. (`codex` only resolves in a terminal opened after the install; otherwise call it by full path. **Measured 2026-09-30, it installs to `%LOCALAPPDATA%\Programs\OpenAI\Codex\bin\codex.exe`** -- this line said `%USERPROFILE%\.codex\packages\standalone\releases\`, which is not where it lives. Resolve it with `Get-Command codex` and search both trees before concluding Codex is absent.)

   **Sandbox health: `%USERPROFILE%\.codex\.sandbox\setup_error.json` must not exist.** Do not use `codex doctor` for this — its "sandbox backend" line reports the CONFIGURED mode, and on 2026-09-16 it said `elevated` the whole time every command was failing (#576, upstream openai/codex#36475). A Codex update can bring that failure back; the recovery recipe is in the evaluation log.

4. **Agent.md update:** Record what happened today and what's next, so the resume path for the next session is clear.
4a. **Rigmeter snapshot in the seal entry.** Rigmeter lives at
   `C:\dev\rigmeter` (extracted Sprint 30 Track G, 2026-08-18) and still
   targets this repo by default. **It has NO GIT REMOTE** — its only copies are
   this machine and the `backup-dev-to-nas.ps1` mirror, so do not treat its
   commits as pushed.

   Two commands, not three:

   ```
   python C:\dev\rigmeter\rigmeter.py today --fun --languages
   python C:\dev\rigmeter\rigmeter.py snapshot
   ```

   `today --fun --languages` replaced a `today` + `all` pair on 2026-08-25.
   Both flags are new that day and both matter here:

   - **`--languages`** breaks the day down by file type, which is what turns a
     net figure into a readable sentence. The 2026-08-25 seal reported net
     **-57,129** — meaningless until the breakdown showed 67,501 lines of
     markdown leaving for private against 18,467 lines of C# arriving. Costs one
     `--numstat` call; available on every span.
   - **`--fun`** scopes its comparisons to THE SPAN rather than the whole
     codebase, which is the number a daily entry actually wants. Whole-codebase
     fun stats barely move day to day and were noise in a daily seal.
     **It works on ANY span, at any length, including `start`.** It counts
     **authored work only**; `rigmeter lens` prints what that excludes and why.

     **This line said "only on `today`, `week` and `month` — a year is punishing
     and project start absurd" until 2026-09-02, and nobody had ever timed it.**
     Full project history renders in **8.7 seconds** (2,326 commits, 424,690,701
     bytes), and under **two seconds** once vendor trees are excluded at the
     pathspec. The 89 seconds an earlier session measured was **Git Bash's pipe
     on Windows**, not git — an elapsed time also claims the harness cost
     nothing, and that one cost eighty seconds of the ninety. Noel overruled the
     restriction on the reasoning that a cost a person can choose to spend is not
     a cost the tool should refuse on their behalf, and the measurement then
     found the restriction had been hiding a correctness bug: a long span was
     never slow, it was **meaningless**, because 83% of this repository's
     lifetime insertions are a GnuWin32 tree committed in Jim's era and later
     deleted — an English dictionary, gcc's HTML docs, bzip2's PostScript
     manual. `Radios/FlexBase.cs` is ninth on the churn list. See #509 in
     `tasks-archive.md`.

   **Spans are no longer fixed.** As well as `today`, `week`, `month`, `year` and
   `start`, rigmeter takes `last 3 days`, `two weeks` (the word `last` is
   optional), `last 2 months`, and `from <date> to <date>` with the end date
   INCLUSIVE and optional. **Useful on a second seal in one calendar day:**
   `rigmeter from <first-seal-date>` measures the delta the second seal actually
   wants, rather than the calendar day that double-counts the first session.

   Run **`all`** only when the grand totals are wanted (authored vs vendor,
   per-project breakdown). It scans the whole tree and is much slower; the daily
   entry rarely needs it.

   **Report BOTH figures the span commands now print, and label which is
   which.** "Work done, summed across every commit" and "Repository size change"
   are different measurements. Until 2026-08-25 every span command printed only
   the snapshot delta under the word "activity", and `start` therefore reported
   **zero deletions across 1,933 commits**; the real figure is over five
   million. Noel found it by playing with the tool. Do not collapse the two back
   into one number.

   `snapshot` writes structured JSON to
   `\\nas.macaw-jazz.ts.net\jjflex\historical\stats\<commit-date>-<short-sha>.json`
   — the durable time-series behind `rigmeter growth --use-snapshots <a> <b>`.
   Falls back to `%LOCALAPPDATA%\rigmeter\snapshots\` if NAS is unreachable;
   reconcile later with `rigmeter snapshot --sync`. Agent.md text is
   human-readable history, the NAS JSON is machine-queryable, and both
   accumulate.

   Paste a condensed version into a "Rigmeter snapshot — end of YYYY-MM-DD"
   subsection at the bottom of today's Agent.md entry. Skip on docs-only days
   where the values would be unchanged from yesterday.

4b. **After-Action Report (AAR).** Write `C:\Users\nrome\JJFlex-private\after-action-reports\YYYY\MM\YYYY-MM-DD.md` capturing the day's cross-surface activity (main repo + each worktree + external infrastructure). **Lives in JJFlex-private, NOT in the public `docs/` tree** — the file routinely names testers by personal/medical context, references internal sequencing, and would leak through `nromey/JJFlex-NG`. JJFlex-private is already backed up to NAS via `backup-private-to-nas.ps1`. Sections: Snapshot, Theme, Per-surface activity, Decisions and scope changes, Rigmeter today (with branch-scope caveat), Setup for tomorrow. Use bulleted lists / prose only — NEVER tables (screen-reader hostile). Closes the gap rigmeter and Agent.md leave on heavy research days where parallel worktrees accumulate thousands of lines of docs while main sees one commit. Skip rule: if every surface was idle AND no external work AND rigmeter today is empty, no file that day. See `memory/project_after_action_reports.md` for the full convention.
5. **Commit the day's changes and push the feature branch to origin.** Stage specific files (never `-A` / `.`), commit with the end-of-day seal message format (`End-of-day seal YYYY-MM-DD: <summary>`), then `git push origin <current-branch>`. Pushing is durability insurance — without it, an unbacked-up local repo loses every un-pushed commit if the machine fails. Push to `origin` (nromey's fork), NEVER `upstream` (KevinSShaffer). Feature-branch pushes are backup moves, not release moves — no merge to main implied.

   **Push EVERY live track branch too, not just the current one.** Sprint track
   branches live in worktrees and are easy to forget precisely because they are
   not checked out where you are standing. One command covers them:
   `git push origin sprintN/track-a sprintN/track-b ...`, then verify each with
   `git rev-parse` local against `origin/`. Do NOT assume merging a track into
   the sprint branch makes pushing it redundant — that assumption is only true
   if the merge actually happened, which is what step 4 of Phase 4 now checks.
   **Added 2026-08-20:** the Sprint 33 seal found two tracks unmerged, and the
   only reason the discovery cost minutes rather than a day's work is that all
   eleven branches had just been pushed.
6. **CLAUDE.md drift check:** If the day's work exposed stale guidance in CLAUDE.md (e.g. referenced a retired script, missed a new workflow), flag for update.
   `AGENTS.md` belongs to this check too: it restates a handful of this file's rules, and step 3f's test fails the day the two disagree.

**When a second seal runs on the same calendar date.** Late-night sessions that
cross midnight get sealed under the new date, so a day that starts with a
post-midnight seal and then has a normal working session ends up sealing twice.
That is fine and expected — do not skip the second one. Handle the collisions:

- **Scope the sweep to the delta, not the calendar day.** Diff against the first
  seal's commit (`git diff --shortstat <first-seal-sha>..HEAD`), not against
  midnight. Say which commit you measured from.
- **Agent.md** gets a *new* entry marked as the second seal, with a note at the
  top saying which window it covers and which commit the delta starts at. Don't
  edit the first seal's entry — it was true when written.
- **The AAR is one file per date, not per seal.** Append a `# Part two` section
  to the existing `YYYY-MM-DD.md` rather than overwriting it or inventing a
  `-2` suffix. Add a pointer at the top of the file saying two sessions ran and
  which part is current.
- **Rigmeter `today` spans both seals** because it counts from local midnight.
  Report both numbers — the since-midnight figure and the since-first-seal
  figure — and label which is which. Reporting only the first double-counts the
  earlier session's work.
- **Re-run the private-docs backup after writing the AAR** (true of every seal,
  but easy to miss on the second): step 3 runs early in the sequence and would
  otherwise snapshot the tree without that day's report in it.

**Key distinction — two layers of debug distribution:**
- `build-debug.bat --publish` writes to Dropbox `debug\` subfolder. This is tester distribution — Don, Justin, etc. read from here. Can run multiple times a day if you have testers actively hammering a specific fix.
- `publish-nightly-to-dropbox.ps1` writes to Dropbox TOP LEVEL. This is the end-of-day seal — one artifact per dev day, the "this is where things stand tonight" marker. Not tester-directed; more like a convenient top-level pointer for anyone checking in.

Both can coexist. Tester `--publish` satisfies tester needs; end-of-day nightly satisfies "what's the current state of the dev branch" without hunting through subfolders.

## Common Tasks

### Add new DSP feature
1. Check if FlexLib exposes the property (e.g., `Slice.RNNOn`)
2. Add wrapper property in `FlexBase.cs`
3. Check license with `Radio.FeatureLicense`
4. Add UI control in appropriate Filters form
5. Update Feature Availability tab if gated

### Update FlexLib
1. Copy new FlexLib to `FlexLib_API/`
2. Reapply `SslClientTls12.cs` wrapper
3. Update `TlsCommandCommunication.cs` to use wrapper
4. Verify TLS negotiation in remote connect
5. Update version references

### Testing against a throwaway settings tree (JJFLEX_CONFIG_DIR)

**Set `JJFLEX_CONFIG_DIR` to an absolute path and that run uses it as the whole
settings root instead of `%AppData%\JJFlexRadio`.** For automated runs, for
agents that launch their own build, and for anything where the operator's live
configuration must not be in the blast radius.

**This is a TESTING mechanism. Never tell a user to set it, never surface it in
the UI, and never document it as a feature.** It is deliberately not a setting
and not a UI toggle: it decides *which* settings file to read, so it cannot live
in one; and a persistent "use throwaway settings" switch is a footgun pointed at
the thing it protects. It is per-launch, and the isolation evaporates with the
process.

Measured 2026-08-22, on the same build twelve seconds apart: an ordinary launch
modified **17 files** in the live folder — rewriting `KeyDefs.xml`, rewriting the
8600's per-radio `config.xml`, adding a trace and deleting seven older ones. The
same launch under `JJFLEX_CONFIG_DIR` modified **0 of 702**. That gap is why
yesterday's agent-rewrote-KeyDefs.xml incident was never a freak event.

Guards, because a half-working isolation is worse than none:

- A **relative** path is refused (it would resolve against whatever directory the
  launcher happened to be in) and the refusal is traced.
- A path equal to the **real** settings folder is refused — allowing it would
  report "temporary settings in use" while writing live ones.
- Any refusal falls back to normal and says so. The app never ends up with
  nowhere to read from.
- When it engages, the diagnostic log carries a `ConfigLocation:` line stating
  the tree in use and that the operator's settings are not being touched.

**If you add any new store under the settings root, resolve it from
`Radios.RadioConfig.AppDataRoot` — never from
`Environment.GetFolderPath(SpecialFolder.ApplicationData)` plus `"JJFlexRadio"`.**
A sweep on 2026-08-22 found **nineteen** places doing the latter; every one
worked perfectly and every one was invisible to relocation, which is how the
first isolated run could truthfully report itself isolated while twenty stores
wrote the live folder anyway. Deliberately still independent: `JJFlexUpdater`
(does not reference Radios, never runs in a test), `ImportSetup.vb` (extracts an
operator-chosen zip to the AppData *parent*), and
`FlexBase.FirmwareVersionCheckBypassed` in `Radios/FlexBase.Firmware.cs` (points at
FlexRadio's own folder, not ours). This said `FlexBase.cs:4078` until 2026-10-19,
already stale before the FlexBase split moved the code; cite it by symbol.

### Trace File Location
- Boot trace: `%AppData%\JJFlexRadio\JJFlexRadioTrace.txt` (enabled when `BootTrace = True` in `globals.vb`)
- **THE LIVE RUN'S TRACE HAS NO TIMESTAMP IN ITS NAME. Every finished run's does.**
  `JJFlexRadioTrace.txt` is the file a running instance is writing right now; it is renamed
  to `JJFlexRadioTrace-YYYYMMDD-HHMMSS.txt` only when the session is archived
  (`RenameTraceToStamped`, `globals.vb:413` — *"so the next session opens a fresh
  JJFlexRadioTrace.txt"*). **So a glob for `JJFlexRadioTrace-2026*.txt` matches every PAST
  run and never the current one**, and an empty result reads as "the app isn't running"
  when in fact it is. Noel was told "nothing's running" twice on 2026-10-02 for exactly
  this reason, while `jjflexible.exe` was live in front of him. **Check the process, not
  the glob** — and when reading a live session, read the un-timestamped file.
  Same shape as `memory/feedback_absence_is_not_evidence.md`: name every cause of the empty result
  before concluding from it.
- Multi-instance: `%AppData%\JJFlexRadio\JJFlexRadio2Trace.txt` (instance 2+)
- User-initiated capture: **Settings → Diagnostics**, reached from the Tools menu's
  **"Diagnostic Log"** item, which deep-links there rather than opening its own modal
  (`NativeMenuBar.cs`, `AddWired(tools, "Diagnostic Log", () => ShowSettingsDialog("Diagnostics"))`).
  **This line said "Tools → Diagnostics" until 2026-10-06 and that item was RENAMED on
  2026-08-25** — its own code comment says *"the rename is the point"*, because a thing called
  "Diagnostics" beside a thing called "Fix" invited the wrong one. **A reader hunting the old
  label finds nothing and concludes the route is gone.** Saved sessions live in the **Saved Diagnostic Logs** window, opened from that tab. `Ctrl+J, Ctrl+D` starts and stops a detailed capture from anywhere, including inside a dialog. **This line has been wrong twice.** It said "Operations → Tracing" until 2026-08-11; it then said "Help → Tracing (`TraceAdmin.vb`)" until Sprint 30 Track D landed 2026-08-19, and that was wrong in both halves — the menu item is now deleted, and it never opened `TraceAdmin.vb` anyway, it opened the WPF `TraceAdminDialog`
- The always-on log is still governed by `BootTrace` in `globals.vb`, but it is **no longer a code-level Boolean with no UI behind it** — as of Sprint 30 it ANDs in the operator's `KeepDiagnosticLog` setting from `diagnosticsConfigV1.xml`, which the Diagnostics tab edits. Find it by symbol, not by line number; the file has grown by hundreds of lines and every line reference in this document's orbit has moved
- Tracing code: `JJTrace\Tracing.cs`

### Debug Remote/SmartLink
1. Check `Radios/AuthFormWebView2.cs` for Auth0 flow (uses WebView2/Edge)
2. **There is no fallback.** The IE-based `AuthForm.cs` was DELETED in `ba6b2e2b`
   ("Delete the IE-based AuthForm; WebView2 has been the real auth path for
   months"). This line claimed it was "kept as fallback, marked `[Obsolete]`"
   until 2026-08-21 — do not go looking for it, and do not plan a fallback path
   around it
3. Verify TLS 1.2+ in network traces
4. See `docs/remote-migration.md` for current state

## Workflow

### Sprint Lifecycle (Standard Operating Procedure)

Every sprint follows this lifecycle. Claude (in the Desktop/orchestrator session) drives planning, setup, and merging. The user spawns CLI sessions to execute tracks.

#### Phase 1: Planning (Claude Desktop + User)
1. **Scope discussion** — User and Claude discuss what the sprint should accomplish
2. **Plan file creation** — Claude writes a detailed sprint plan to
   **`C:\Users\nrome\JJFlex-private\planning\agile\`** (named with ham-radio
   words, e.g. `barefoot-qrm-trap.md`)

   > **PLANNING DOCUMENTS GO IN JJFlex-private, NOT IN THE REPO. RULED BY NOEL
   > 2026-08-25.** `nromey/JJFlex-NG` is a **PUBLIC** repository — verified with
   > `gh repo view`, `"visibility":"PUBLIC"`. Planning documents name testers
   > (Don, Justin, Doug, Patrick, Mark), say where Don's radio physically
   > lives, carry personal and medical context, and record internal sequencing
   > and release strategy. **None of that belongs in a public repo.**
   >
   > This is the SAME reasoning step 4b already applies to the After-Action
   > Report — and that is the lesson: the rule was written down correctly,
   > applied to one file, and never generalised, while 232 other files with
   > identical properties stayed public.
   >
   > Noel's ruling: *"we need to stop all this junk, we can keep a billion
   > lines in private on the nas / hard drive for all I care."* So there is no
   > size discipline to observe in private — only a location one.
   >
   > **History is not retractable and that is accepted.** Noel: *"course
   > someone could rewind and get older copies."* The rule stops FUTURE
   > additions; it does not un-publish what is already pushed. Do not claim
   > otherwise.
   >
   > **STAYS in the repo:** `docs/help/` (a build input — `build-help.bat`
   > builds the CHM and the HTML help from `docs/help/outline.md` and the
   > pages under `docs/help/md/`), `docs/CHANGELOG.md` (the user record),
   > `MIGRATION.md`, `Agent.md`. Moving the existing 70,124 lines out is #260.
3. **Track decomposition** — Claude analyzes the work and splits it into parallel tracks:
   - Identify independent work units (dialogs, features, files that don't overlap)
   - Group into tracks. **There is no fixed track limit** — Noel, 2026-10-18: twelve have run at once. The real limits are his attention, the single desktop and build collisions (see `memory/user_usage_headroom_is_not_the_constraint.md`)
   - Identify dependencies between tracks (e.g., "Track A must complete Phase X before B/C can start")
   - Identify merge order (which tracks merge first, any conflict-prone areas)
4. **User approval** — User reviews track split, adjusts if needed

#### Phase 2: Setup (Claude Desktop)
Claude performs ALL setup before the user spawns any CLI sessions:

1. **Create branches** from the current base (usually `main`):
   ```batch
   git checkout -b sprintN/track-a
   ```

2. **Create worktrees** for each parallel track:
   ```batch
   # Track A stays in main repo: C:\dev\JJFlex-NG
   git worktree add ../jjflex-Nb sprintN/track-a -b sprintN/track-b
   git worktree add ../jjflex-Nc sprintN/track-a -b sprintN/track-c
   # ... one per track
   ```
   **Naming convention:** `../jjflex-Nx` where N = sprint number, x = track letter.

3. **Write TRACK-INSTRUCTIONS.md** in each worktree root:
   - Complete file list with WinForms source → WPF target mapping (or equivalent)
   - Architecture rules and patterns to follow
   - Build commands specific to that worktree
   - Commit strategy (how often, what message format)
   - Any track-specific notes (dependencies, gotchas, special handling)

4. **Update the plan file** with track assignments, worktree paths, and branch names

5. **Report to user — MUST include execution order AND merge plan:**
   - Number of tracks to run
   - **Execution order** — Claude MUST explicitly tell the user which tracks to start first and which to start later:
     - If tracks have dependencies: specify the order (e.g., "Start Track A first. When Track A reports Phase 9.0 committed, start Tracks B and C.")
     - If all tracks are independent: say "Start all N tracks simultaneously."
     - If mixed: group them (e.g., "Start A and B now. Start C after A completes Step 1.")
   - The directory to `cd` into for each track
   - The exact prompt to type in each CLI session (always just: `Start Sprint N Track X from TRACK-INSTRUCTIONS.md`)
   - **Merge plan** — Claude MUST tell the user the planned merge order if it's non-trivial:
     - Which track is the merge target (usually Track A)
     - Whether merges can happen as tracks complete or must wait for all tracks
     - Any merge order constraints (e.g., "Track B must merge before Track C because C depends on B's DataGrid patterns")
     - If merge order doesn't matter: say "Tracks merge in any order as they complete."
     - This lets the user know what to expect and whether completing Track C before Track B changes anything

#### Phase 3: Execution (two launcher models)

**Model B — orchestrator-spawned background agents (proven 2026-08-07,
now the default).** The orchestrator session spawns every track as a
background subagent (Agent tool, one spawn per track, model per track's
weight), keeps the task list as the user's live progress board, relays
cross-track facts to in-flight agents, and processes completion reports.
The user watches one window instead of N terminals. Same worktrees, same
TRACK-INSTRUCTIONS contract, same merge train — only the launcher
differs. Full pattern and load-bearing practices:
`memory/project_background_agent_fleet_model.md`. Thirteen agents in one
evening is proven scale.

**Model tier order, highest first: Fable, then Opus, then Sonnet, then
Haiku.** Corrected by Noel 2026-08-25, after a track plan assigned Opus
as the ceiling and Sonnet as the floor — both were off by one and every
track had to shift up.

- **Fable** — design, architecture, user-facing prose, anything
  safety-critical, anything shipping to a real user.
- **Opus** — specified work in known files: real code needing care,
  where the judgement is already extracted into a plan or design doc.
  **Opus means `claude-opus-5-6[1m]`, pinned by full ID** (Noel,
  2026-10-19; moved from 5.5 to 5.6 at his word 2026-12-22). The bare alias `opus` resolves to whatever the harness maps
  it to and announces nothing — this window ran Opus 5 all of 2026-10-18
  without anyone noticing. `.claude/agents/jjflex-track-ruled.md` carries the
  pin; **never pass `model: "opus"` on a spawn**, because that override
  silently undoes it.
- **Sonnet** — genuinely mechanical work.

**The orchestrator window runs Opus on purpose, and that says nothing
about Opus being the top.** Noel: *"We're running this window on Opus,
but that's because we haven't had to run main stuff here on Fable, we
delegate when we need fable."* Conversation, planning and orchestration
happen here; heavy lifting goes out to spawned agents, and that is where
Fable belongs.

**NO MODEL IS CHOSEN BY CATEGORY. Ruled by Noel 2026-10-23.** *"I
wouldn't use fable just because it's safety etc. Use opus to determine and
check with me, we can figure out which model goes for what tracks."* The
list above says what each tier is good for; it is not a sorting rule.
**The orchestrator proposes a model per track, with a one-line reason, and
Noel decides.** Safety work and the transmit path do not by themselves
mean Fable (or Astra).

**Fable has its own meter, capped at HALF the weekly allowance.** Hitting
it locks Fable until the reset while Opus and Sonnet still run: Fable was
used up by Wednesday in the week of 2026-10-19, with the total at 76%.
Weigh the Fable reading, not just the total, when proposing.

The total allowance is generous, so do not under-scope WORK to save cost —
see `memory/user_usage_headroom_is_not_the_constraint.md`. The constraints
are the operator's attention, the single desktop, build collisions, and
now the Fable meter. Detail: `memory/project_model_tiers_and_delegation.md`.

**Model A — user-spawned CLI sessions (the original).** Use when tracks
need live user interaction mid-flight (radio-seat work, testing
conversations) or the user wants to drive a session directly.

User opens Claude CLI sessions (one per track) following the execution order Claude specified.

Each CLI session:
- User `cd`s to the track's worktree directory
- User types: `Start Sprint N Track X from TRACK-INSTRUCTIONS.md`
- CLI reads its own `TRACK-INSTRUCTIONS.md` for full context
- Works independently in its own worktree directory
- Builds and commits within its own branch
- Reports completion when done

**The user reports track completion to Claude Desktop:** "Track A is done" / "Track B is done" etc.

#### Phase 4: Merging (Claude Desktop)
As tracks complete, Claude Desktop handles merges and keeps the user informed:

1. **Merge order** — Claude follows the merge plan communicated in Phase 2. If circumstances change (unexpected conflicts, track completing out of order), Claude informs the user before proceeding with an adjusted merge strategy.
2. **Standard merge process:**
   ```batch
   git checkout sprintN/track-a
   git merge sprintN/track-b --no-ff -m "Merge Track B into Track A"
   # Resolve conflicts if any (Claude Desktop handles this)
   git merge sprintN/track-c --no-ff -m "Merge Track C into Track A"
   ```
3. **Post-merge build verification** — clean build after each merge to catch integration issues. If build fails, Claude fixes conflicts/issues before merging the next track.
4. **CONTAINMENT SWEEP — mandatory before declaring a sprint merged.** Prove every
   track branch is an ancestor of the target. A clean merge is evidence about the
   branches you merged and says NOTHING about one you never invoked:

   ```bash
   for b in b c d e f g h i j k; do
     h=$(git rev-parse sprintN/track-$b)
     git merge-base --is-ancestor $h HEAD \
       && echo "track-$b: contained" || echo "track-$b: NOT CONTAINED"
   done
   ```

   If a track is not contained, `git log --oneline HEAD..sprintN/track-X` says
   whether it legitimately advanced past its merge point or was never merged at
   all — **if the track's FIRST commit is in that list, the merge never ran.**

   **Added 2026-08-20, after Sprint 33 sealed with two of eleven tracks
   unmerged** — Track D (11 commits, 3,085 insertions, including the sprint's
   headline fix) and Track G (442 insertions touching vendored FlexLib). Nothing
   flagged it: no operation failed, the build passed because absent code is
   referenced by nothing, and every track agent genuinely finished and reported
   done. Worst of all, **the two missing files were TEST files, so the suite was
   smaller and greener** — a falling test count reads as success. The gap lives
   between "track finished" and "track landed" and nobody owned that edge.
   See `memory/feedback_verify_merge_containment.md`.
4-bis. **INTEGRATION PASS — duplication, not collision.** The containment sweep
   proves every branch landed. It says nothing about whether two tracks built
   the same thing twice.

   **A clean merge is evidence about CONFLICTS, and duplication does not
   conflict.** Two agents implementing one idea in two files produce no merge
   conflict, no build error, and two working implementations. Nothing fails.

   So once the merge builds, run a pass that reads the RESULT, not the diff:

   - **Concept dedup.** One idea implemented twice; a helper with exactly one
     caller that ought to have several; two vocabularies for one thing.
   - **A blind end-to-end walk of anything an operator touches.** NOT a code
     review — an absence is invisible in a diff. Render the surface, move
     through it in order, and ask at every state: *what can a person do next
     from here, and how would they know?*

   **Added 2026-08-25, after the Fixer Tool's first session with a real
   operator produced fourteen findings in one evening.** Every component was
   individually correct and every automated test passed — the buttons worked,
   the wire contract held, the analyzers were right. Five separate times a
   helper existed and the next author built beside it (`HostApiPhrase`, the
   `speakNow`/`speakDone` pair, the `Sequence`/`RunId` resume semantics, tune
   power read but never displayed, `JJTrace/SessionArchive`). **Every one of
   those pairs sat in DISJOINT files**, so no orchestrator watching file
   assignments could have caught them. The real damage was all in the seams:
   no stage offered a way to the next one, and the skip control was rendered
   on a stage that had already passed — where pressing it silently destroys
   the measurement, which on a transmit stage was paid for with RF.

   **Do not delegate this to the tracks.** Each track's brief is correct and
   local; the defect is precisely that none of them can see the others. This
   is a separate job with the whole merged tree in front of it.
   **RUN `JJFlexWpf.Tests`, FILTERED. It is otherwise never run at merge time
   at all.** `DeskGuard` refuses the project on a live desk, so every merge
   verification covers `Radios.Tests` and nothing else — and a guard that makes
   a project unrunnable also makes it unwatched. Four `KeyTreeTests` sat red
   across three Sprint 44 merges because of this; two separate tracks found it
   independently, days later, by stashing and re-running.

   Filtering to classes that construct no window is safe on a live desk:

   ```bash
   dotnet test JJFlexWpf.Tests/JJFlexWpf.Tests.csproj -c Debug -p:Platform=x64      --filter "FullyQualifiedName~KeyTreeTests|FullyQualifiedName~LayerHelpRowsTests|FullyQualifiedName~KeyLayerHelpTests|FullyQualifiedName~LeaderNearMissTests|FullyQualifiedName~HomeFieldChordTests|FullyQualifiedName~DelegateSurfaceTests|FullyQualifiedName~NoiseReductionPerChannelTests|FullyQualifiedName~PerChannelDenoiserBankTests|FullyQualifiedName~DeepFilterNet3EngineTests|FullyQualifiedName~EngineLatencyTests|FullyQualifiedName~HomeLayoutRestoreTests|FullyQualifiedName~QuickTypeCommitTests|FullyQualifiedName~ValueLayerRoutingTests|FullyQualifiedName~DialogTransmitKeysTests|FullyQualifiedName~MetersReconnectTests|FullyQualifiedName~LoggingModeKeyboardTests|FullyQualifiedName~LockSafetyHoldTests|FullyQualifiedName~RecorderRoundEightTests|FullyQualifiedName~RecordedQsoTransportTests|FullyQualifiedName~RecordedQsoBrowserTests|FullyQualifiedName~LeaderFocusLossTests|FullyQualifiedName~ManageMessagesRowsTests|FullyQualifiedName~HotkeyEditorCaptureTests|FullyQualifiedName~StationSaveOfferConfigTests|FullyQualifiedName~WarningSoundsGateTests|FullyQualifiedName~SendsRound1030WindowlessTests|FullyQualifiedName~RecordedQsoEnterSendTests|FullyQualifiedName~CountdownWiringTests|FullyQualifiedName~CycleFieldSequenceTests|FullyQualifiedName~AlertBufferSettingTests|FullyQualifiedName~PrerenderedSoundsTests|FullyQualifiedName~SoundTimingTests|FullyQualifiedName~LayerOutsideItsWindowTests|FullyQualifiedName~AlertDeviceGuardTests|FullyQualifiedName~TuneDoorsTests|FullyQualifiedName~CheckCtrlEnterTests|FullyQualifiedName~TuneReminderEdgeTests|FullyQualifiedName~ZeroPowerDoorsTests|FullyQualifiedName~KeyDropWithConnectionTests|FullyQualifiedName~NoRadioHomeKeysTests|FullyQualifiedName~DeleteKeyRemovesTests|FullyQualifiedName~SendLoadSkipsMeasureTests|FullyQualifiedName~OperatorChoicesPersistTests|FullyQualifiedName~NoticeRepairTwoTests|FullyQualifiedName~NoticeRepairThreeTests|FullyQualifiedName~FallingToneRepairFourTests|FullyQualifiedName~FallingToneRepairFiveTests|FullyQualifiedName~FallingToneRepairNineTests|FullyQualifiedName~NoiseLayerHelpRoadTests|FullyQualifiedName~RadioInfoIdentityEditTests|FullyQualifiedName~CommandFinderOpenTests|FullyQualifiedName~TrackingNotchKeepTests|FullyQualifiedName~EarconTrimReachTests|FullyQualifiedName~ModeCycleSettingsTests|FullyQualifiedName~MeterCategoryPickerTests|FullyQualifiedName~MetersPanelSaveTests|FullyQualifiedName~ValueFieldReaderAwayTests|FullyQualifiedName~NotchListAndIdentityRefusalTests|FullyQualifiedName~JunkboxRepairOneTests|FullyQualifiedName~JunkboxRepairTwoTests|FullyQualifiedName~MetersPanelGlobalsTests|FullyQualifiedName~AudioConfigBeforeLoadTests|FullyQualifiedName~AnotherStationTransmittingTests|FullyQualifiedName~QuietKeyingLineTests|FullyQualifiedName~RadioListItemTextTests|FullyQualifiedName~SetModeRefusalTests|FullyQualifiedName~SliceRowKeysTests|FullyQualifiedName~CallsignDoorsTests|FullyQualifiedName~AssociationsAccountWordsTests|FullyQualifiedName~FieldGroupsNewRadioTests|FullyQualifiedName~SixtyMeterBandNoticeTests|FullyQualifiedName~AnotherStationHeldKeyTests|FullyQualifiedName~StatusTextNameTests|FullyQualifiedName~DefaultButtonAccessKeyTests|FullyQualifiedName~RefusalFinalSentenceTests|FullyQualifiedName~SliceOverwriteWarningTests|FullyQualifiedName~PendingOverwriteChoiceStoreTests|FullyQualifiedName~LastConnectedRadioSettingTests|FullyQualifiedName~CheckRefusesBeforeCountdownTests|FullyQualifiedName~CheckWindowCurrentRadioTests|FullyQualifiedName~DeferredReleaseTraceTests|FullyQualifiedName~OneSentencePerRefusalTests|FullyQualifiedName~RefusedTuneArrivalTests|FullyQualifiedName~PlayAfterStopTests|FullyQualifiedName~StepSizeMemoryTests|FullyQualifiedName~TuningChordYieldTests|FullyQualifiedName~DialogLoadedFocusKeptTests|FullyQualifiedName~MemoriesDetailsFollowSelectionTests|FullyQualifiedName~SameFileStopSaidOnceTests|FullyQualifiedName~WorkshopDepartureTests|FullyQualifiedName~DepartedCheckLinesTests|FullyQualifiedName~HostedDispatcherTests|FullyQualifiedName~PickerIdentityCardFollowsTests|FullyQualifiedName~HeldKeyLimitTests|FullyQualifiedName~WindowLossHeldKeyTests|FullyQualifiedName~StationSaveExplanationTests|FullyQualifiedName~ReferenceEndHeldKeyTests|FullyQualifiedName~FilterUnitsWithNoRadioTests|FullyQualifiedName~CommandFinderDigitalRowsTests|FullyQualifiedName~EscapeKillHeldKeyTests|FullyQualifiedName~StepListCloseAskTests|FullyQualifiedName~OperatorSwitchKeepsLimitsTests|FullyQualifiedName~FirmwareUnreportedTests|FullyQualifiedName~RadioComboBoxNameTests|FullyQualifiedName~CategoryListWholeNameTests|FullyQualifiedName~TuneKeyCarrierTests|FullyQualifiedName~HeldSpeechLeakTests|FullyQualifiedName~SliceRecordingLengthLabelsTests|FullyQualifiedName~UpdateExitCancelledTests|FullyQualifiedName~FirmwareFamilyTableTests|FullyQualifiedName~CheckYourAudioAboutLineTests|FullyQualifiedName~CheckYourAudioComputerMicStateTests|FullyQualifiedName~CheckYourAudioCtrlF1Tests|FullyQualifiedName~SendPieceLoaderTests|FullyQualifiedName~TransmitGainBindingTests|FullyQualifiedName~StartingDesktopJudgementTests|FullyQualifiedName~DeskRunRulesTests|FullyQualifiedName~DeskGuardDecisionTests|FullyQualifiedName~LaunchOriginTests|FullyQualifiedName~CountryFileInOutputTests|FullyQualifiedName~NoWebView2RuntimeTests|FullyQualifiedName~CallsignCheckOffButtonTests|FullyQualifiedName~CallsignCheckSettingTests|FullyQualifiedName~DocumentViewsWebView2FolderTests|FullyQualifiedName~ModeComboRadioListTests|FullyQualifiedName~NoCallsignReminderTests|FullyQualifiedName~PortForwardShownTests|FullyQualifiedName~PowerOnPttControllerTests|FullyQualifiedName~ReplayedArrivalLandingTests|FullyQualifiedName~AccountWindowOverPickerTests|FullyQualifiedName~BandWordsTests|FullyQualifiedName~FixerRulesPromptAnswerTests|FullyQualifiedName~FixerRunRequestRenderTests|FullyQualifiedName~OffsetFieldAnswerTests|FullyQualifiedName~OffsetMarkRowTests|FullyQualifiedName~SettingsChoicesKeptTests|FullyQualifiedName~SliceAudioChordsTests|FullyQualifiedName~TransmitRulesDoorsTests|FullyQualifiedName~TransmitRulesGateTests|FullyQualifiedName~VerbosityWithNoRadioTests|FullyQualifiedName~FrequencyHelpUniversalKeysTests|FullyQualifiedName~ItemPeerOwnerTests|FullyQualifiedName~ChangelogPieceDefaultsTests|FullyQualifiedName~CwMessageHonestyTests|FullyQualifiedName~RadioPowerFlagTests|FullyQualifiedName~RadioKeyedItselfToneTests|FullyQualifiedName~VerbositySaveBeforeLoadTests|FullyQualifiedName~RadioRefusalWatchTests|FullyQualifiedName~OwnReleaseAtTheBytesTests|FullyQualifiedName~OrdinaryReleaseAtTheBytesTests|FullyQualifiedName~OwedReleaseIdentityTests|FullyQualifiedName~OwedReleaseNewestTests|FullyQualifiedName~TypedRadioOwnSettingsTests|FullyQualifiedName~FingerprintTransmitSliceModeTests|FullyQualifiedName~DenoiseContractTests|FullyQualifiedName~PcDenoiseSlotTests|FullyQualifiedName~ReceiveDenoiseMigrationTests|FullyQualifiedName~SpectralCaptureTests|FullyQualifiedName~DenoiserTimingTests|FullyQualifiedName~RnnoiseBindingTests|FullyQualifiedName~RnnoiseVoiceDetectorTests|FullyQualifiedName~SpecbleachEngineTests|FullyQualifiedName~CapturedNoiseWolaTests|FullyQualifiedName~HelperProtocolTests|FullyQualifiedName~HelperEngineTests|FullyQualifiedName~HelperLifecycleTests|FullyQualifiedName~HelperSlotTests|FullyQualifiedName~HelperStateKeyTests|FullyQualifiedName~NoiseCatalogTests|FullyQualifiedName~NoiseControllerTests|FullyQualifiedName~NoiseModeMemoryTests|FullyQualifiedName~NoiseSlotResultTests|FullyQualifiedName~NoiseLayerKeysTests|FullyQualifiedName~NoiseMenuTests|FullyQualifiedName~NoisePresetTests|FullyQualifiedName~NoiseResidueTests|FullyQualifiedName~NoiseRepairRoundOneTests|FullyQualifiedName~NoiseLayerRouteTests|FullyQualifiedName~NoiseSliceJumpSeamTests|FullyQualifiedName~NoiseFloorFlipTests|FullyQualifiedName~NoiseFloorMoveTests|FullyQualifiedName~RnnoiseModelTests|FullyQualifiedName~RnnoiseModelSettingTests|FullyQualifiedName~SharedLoaderMoveTests|FullyQualifiedName~AdvancedDepthResetTests|FullyQualifiedName~AlignedSwitchTests|FullyQualifiedName~AuditionAnalysisWindowTests|FullyQualifiedName~AuditionNewTakeOwnershipTests|FullyQualifiedName~AuditionNextTakeDuringPlaybackTests|FullyQualifiedName~AuditionPendingPlaybackTests|FullyQualifiedName~AuditionPendingRadioPlayTests|FullyQualifiedName~AuditionTakeReaderTests|FullyQualifiedName~AuditionToneEndTests|FullyQualifiedName~ChainAuditionHostIsolationTests|FullyQualifiedName~ChainAuditionTwinTests|FullyQualifiedName~CheckPowerAcceptedBeforeKeyTests|FullyQualifiedName~CheckYourAudioAuditionButtonsTests|FullyQualifiedName~ClarityMoreDetailsTests|FullyQualifiedName~ClearCarryMarkerTests|FullyQualifiedName~EngineKeepUpHelperTests|FullyQualifiedName~EngineKeepUpMeasurementTests|FullyQualifiedName~EngineKeepUpPipelineTests|FullyQualifiedName~EngineKeepUpRuleTests|FullyQualifiedName~EngineKeepUpWarningTests|FullyQualifiedName~EngineSpeedDeliveryTests|FullyQualifiedName~EngineSpeedTestTests|FullyQualifiedName~EngineSwitchCueTests|FullyQualifiedName~EscapeClosingOwnershipTests|FullyQualifiedName~ExpanderFloorPolicyTests|FullyQualifiedName~ExpanderStrengthMonotoneTests|FullyQualifiedName~FavouriteCheckFocusKeptTests|FullyQualifiedName~GateThresholdHoldTraceTests|FullyQualifiedName~HelperModelCostTests|FullyQualifiedName~LagShifterRendersTests|FullyQualifiedName~LagShifterSlotTests|FullyQualifiedName~ModeBounceHoldTests|FullyQualifiedName~ModeBounceTimerTests|FullyQualifiedName~NoiseFavouritesSharedTests|FullyQualifiedName~NoiseLayerStageKeysTests|FullyQualifiedName~OfflineCatalogTests|FullyQualifiedName~ParametricEqualizerSurfaceTests|FullyQualifiedName~ProvisionalCwModelTests|FullyQualifiedName~RadioEqualizerShadowTests|FullyQualifiedName~ReceiveNoiseRoundTests|FullyQualifiedName~ReceiveOffAudioWriterTests|FullyQualifiedName~ReceiveSeamTimelineTests|FullyQualifiedName~ReceiveTallyPipelineTests|FullyQualifiedName~ReceiveWalkFollowUpTests|FullyQualifiedName~RulingsRepairOneTests|FullyQualifiedName~RulingsRoundTests|FullyQualifiedName~RxContentClassifierTests|FullyQualifiedName~SharedDelayFiguresTests|FullyQualifiedName~SharedDelayPlanChangeTests|FullyQualifiedName~SharedDelayRowsTests|FullyQualifiedName~SlotTallyTests|FullyQualifiedName~SwitchRendersTests|FullyQualifiedName~TransmitNoiseSurfaceTests|FullyQualifiedName~TransmitSlotTests|FullyQualifiedName~TxClaritySurfaceTests|FullyQualifiedName~TxDelayLineCapacityTests|FullyQualifiedName~TxDynamicsSurfaceTests|FullyQualifiedName~TxGateOwnerTests|FullyQualifiedName~TxLatchFadeMeasurementTests|FullyQualifiedName~TxLatchTests|FullyQualifiedName~TxNoiseChainTests|FullyQualifiedName~TxSoundStagesRepairOneTests|FullyQualifiedName~TxSoundStagesRepairTwoTests|FullyQualifiedName~TxSoundStagesTests|FullyQualifiedName~TxWdspExpanderRepairOneTests|FullyQualifiedName~TxWdspExpanderTests|FullyQualifiedName~TxWdspExpanderTwinTests|FullyQualifiedName~AnotherStationsTuneDoorsTests|FullyQualifiedName~StrandedTuneNoticeTests|FullyQualifiedName~HookCallbackTraceTests|FullyQualifiedName~UnboundNoteRoutesTests|FullyQualifiedName~ControllerDropBlockedTraceTests|FullyQualifiedName~CommandFinderWordsTests|FullyQualifiedName~MeterChoicesBeforeLoadTests|FullyQualifiedName~SettingsDeviceChoiceKeptTests|FullyQualifiedName~SettingsConnectionFollowTests|FullyQualifiedName~SplitKeySentenceTests|FullyQualifiedName~BandFieldTests|FullyQualifiedName~BandLayerTests|FullyQualifiedName~FrequencyAmountsLeaveTests|FullyQualifiedName~FrequencyApplyPauseSettingTests|FullyQualifiedName~FrequencyCaretOffPlaceTests|FullyQualifiedName~FrequencyDeleteKeyBetweenTests|FullyQualifiedName~FrequencyEntryRefusedStepTests|FullyQualifiedName~FrequencyEntryTargetTests|FullyQualifiedName~FrequencyFieldAtRestTests|FullyQualifiedName~FrequencyPointerLeaveTests|FullyQualifiedName~LayerEscapeTests|FullyQualifiedName~LeaderHomeHostTests|FullyQualifiedName~LeaderHomeJumpTests|FullyQualifiedName~LoggingPaneStepsShownTests|FullyQualifiedName~LoggingPaneTuningKeysTests|FullyQualifiedName~OldKeyMapScopesTests|FullyQualifiedName~TuningDoorTargetTests|FullyQualifiedName~TuningLayerTests|FullyQualifiedName~SleepAcrossTransmitLimitTests|FullyQualifiedName~SleepAcrossSendAndHoldLimitsTests|FullyQualifiedName~LayerKeyListTests|FullyQualifiedName~FilterLayerBracketTests|FullyQualifiedName~PressedKeyDispatchTests|FullyQualifiedName~ModeLayerTests|FullyQualifiedName~ModeKeyMapTests|FullyQualifiedName~NoiseLevelTruthTests|FullyQualifiedName~TypedLayerNumberTests|FullyQualifiedName~TxCleanupBoxPressTests|FullyQualifiedName~BandPlaceTests|FullyQualifiedName~SixtyMeterStepSpeechTests|FullyQualifiedName~SplitStateSentenceTests|FullyQualifiedName~CancelledWhileAwayTests|FullyQualifiedName~ZeroBeatKeyTests|FullyQualifiedName~ProfileWindowTests|FullyQualifiedName~LayerKeyBridgeTests|FullyQualifiedName~LayerForegroundTests"
   ```

   **Say which classes the run covered**, because the set grows and a class
   nobody names silently drops out of coverage the day it is added. See #531.

   **AND THE FILTER COVERS FOURTEEN OF TWENTY-SEVEN. Re-measured 2026-10-21 from
   source** (class names ending `Tests` in the 26 files carrying `[Fact]`/`[Theory]`;
   not from the harness's own view, which would need a test run): the junkbox merge
   added four classes and put all four in the filter, so **the same thirteen are
   unwatched at merge time**. It said "ten of twenty-three" from 2026-10-18 until then: `CaptureArchivedDialogTests`, `CwCloseTests`, `DeskGuardDecisionTests`,
   `DialogEarlyExitTests`, `DialogInvariantTests`, `FixerFixDecisionTests`,
   `HarnessTests`, `LayerNearMissTests`, `ProblemLogUpdateTests`, `QuietRunTests`,
   `RadioRowWordingTests`, `RxDuckTimingTests`, `UndeliveredDetailsSurfaceTests`.
   That is the same gap #531 describes, grown.

   **DO NOT simply paste those into the filter.** The filter is a list of classes
   asserted to construct no window on a live desk, and several of those names are
   about dialogs. Adding one blind puts windows on the operator's screen mid-session,
   which is the exact harm this whole section exists to prevent. Establishing which
   are desk-safe is a real piece of work and belongs to the harness that already owns
   the question (`JJFlexWpf.Tests/Infrastructure/`: `DeskGuard`, `DialogCatalog`,
   `RealizedDialog`, `DelegateSurfaceScan`) — not to a grep, and not to this file.

   **`NoiseReductionPerChannelTests`, `PerChannelDenoiserBankTests`, `DeepFilterNet3EngineTests` and
   `EngineLatencyTests` were added 2026-10-17** with Sprint 48 Track G (#731, #732). They exercise
   audio buffers and native engines only; no window. Sprint 49 Track D supplies genuine x86 and x64 RNNoise DLLs built from xiph/rnnoise
   v0.1.1. The per-channel RNNoise tests, odd-buffer test and measured-latency test now pass on both
   architectures. The obsolete old-provider parity test was retired because it asserted the double
   scaling and undelayed blend; the new real-speech level and Strength-1 tests replace it. **The
   filtered set can now run on x86 as well as x64.** (History since 4.3: x86 is retired, #1260, and the filter runs on x64 only.)

   **`HomeLayoutRestoreTests`, `QuickTypeCommitTests`, `ValueLayerRoutingTests` and `DialogTransmitKeysTests`
   were added 2026-10-21** with the junkbox merge (#410, #520, #778). The iterator lane ran all four on a
   live desk through the junkbox; none constructs a window (`ValueLayerRoutingTests` asserts it in
   `AssertTheDeskIsSafe`). The filter now names fourteen classes, 208 tests on the merge.

   **`MetersReconnectTests`, `LoggingModeKeyboardTests` and `LockSafetyHoldTests` were added 2026-10-23** with the merges of #788, #801 and the lock-safety branch (#571/#800). All three ran on a live desk with no window; the filter now names seventeen classes, 250 tests on main at `8497aba7`.

   **`RecorderRoundEightTests` was added 2026-10-24** with the recorder merge (#787). It reaches the Audio Workshop's poll on an uninitialized dialog object (`RuntimeHelpers.GetUninitializedObject`), so no window is built; the filter now names eighteen classes.

   **`RecordedQsoTransportTests`, `RecordedQsoBrowserTests`, `LeaderFocusLossTests`, `ManageMessagesRowsTests` and `HotkeyEditorCaptureTests` were added 2026-10-25** with the merges of Tape Deck track 4 and the junk box batch. The first two assert an MTA thread (`NoiseReductionPerChannelTests.AssertWindowless`) or build dialogs as uninitialized objects; the other three were written windowless. The filter now names twenty-three classes, 352 tests on main at `b592c154`.

   **`StationSaveOfferConfigTests` was added 2026-10-29** with the merge of the 2026-10-27 junk box batch (#759). It reads and writes config XML in a temporary folder and asserts `NoiseReductionPerChannelTests.AssertWindowless` in every test. The filter now names twenty-four classes.

   **`WarningSoundsGateTests` was added 2026-10-29** with the merge of the 2026-10-29 junk box batch (#810). It drives the earcon player's gate and an NAudio mixer only, and asserts `AssertWindowless` (an MTA thread) in every test. The filter now names twenty-five classes.

   **`SendsRound1030WindowlessTests`, `RecordedQsoEnterSendTests`, `CountdownWiringTests` and `CycleFieldSequenceTests` were added 2026-10-30** with the merge of Check your audio (#835, #853). Each asserts `AssertWindowless` (an MTA thread) or reads source only; the round ran all four on a live desk throughout. The filter now names twenty-nine classes, 435 tests on main at `e31ff124`.

   **`AlertBufferSettingTests`, `PrerenderedSoundsTests` and `SoundTimingTests` were added 2026-10-30** with the merge of sound timing (#855). All three assert `AssertWindowless`; they drive the alert channel's buffers, the offline renderer and the timing lines, never a window. The filter now names thirty-two classes, 465 tests on main at `6e4c6b89`.

   **`LayerOutsideItsWindowTests`, `AlertDeviceGuardTests`, `TuneDoorsTests`, `CheckCtrlEnterTests`, `TuneReminderEdgeTests` and `ZeroPowerDoorsTests` were added 2026-11-02** with the merge of the 2026-10-31 junk box batch (#846, #408, #860, #859). Each asserts `AssertWindowless` or builds its window as an uninitialized object; the batch ran all six on a live desk throughout. The filter now names thirty-eight classes, 589 tests on the batch's tip.

   **`KeyDropWithConnectionTests`, `NoRadioHomeKeysTests`, `DeleteKeyRemovesTests`, `SendLoadSkipsMeasureTests`, `OperatorChoicesPersistTests`, `NoticeRepairTwoTests`, `NoticeRepairThreeTests`, `FallingToneRepairFourTests`, `FallingToneRepairFiveTests` and `FallingToneRepairNineTests` were added 2026-11-07** with the merge of the 2026-11-02 junk box batch (#774, #372, #718, #642, #863, #596). Each asserts `AssertWindowless` in every test, directly or through its `AssertTheDeskIsSafe`; `KeyDropWithConnectionTests` builds its `MainWindow` as an uninitialized object. The filter now names forty-eight classes, 714 tests on main at `76175a60`.

   **`NoiseLayerHelpRoadTests` and `RadioInfoIdentityEditTests` were added 2026-11-07** with the merge of the 2026-11-06 junk box batch. Every test in both asserts `AssertWindowless`. The filter now names fifty classes, 726 tests on the merge.

   **`CommandFinderOpenTests`, `TrackingNotchKeepTests`, `EarconTrimReachTests`, `ModeCycleSettingsTests` and `MeterCategoryPickerTests` were added 2026-11-07** with the merge of the second 2026-11-07 junk box batch. `EarconTrimReachTests` asserts `AssertWindowless`; the other four build their dialog or panel as an uninitialized object or an unhosted control on an STA thread with no presentation source, and the batch ran all five on a live desk. The filter now names fifty-five classes, 753 tests on the merge.

   **`MetersPanelSaveTests`, `ValueFieldReaderAwayTests`, `NotchListAndIdentityRefusalTests`, `JunkboxRepairOneTests` and `JunkboxRepairTwoTests` were added 2026-11-08** with the merge of the third 2026-11-07 junk box batch. Each asserts `AssertWindowless` or builds its dialog or control as an uninitialized object; Codex confirmed each windowless in its checks. The filter now names sixty classes, 812 tests on main at the merge.

   **`MetersPanelGlobalsTests` and `AudioConfigBeforeLoadTests` were added 2026-11-08** with the merge of `junkbox/2026-11-08-opus-findings` (#945, #942: fixes an Opus comparison checker found after the batch merged). Both are windowless and ran on a live desk throughout. The filter now names sixty-two classes, 832 tests on main at the merge. **These runs used `--disable-build-servers -nodeReuse:false`**, after leftover build-server processes from several windows starved the machine of memory on 2026-11-07 (Noel's call whether that becomes the rule).

   **Thirteen classes were added 2026-11-09** with the merges of the three stacked junk box batches: `AnotherStationTransmittingTests`, `QuietKeyingLineTests`, `RadioListItemTextTests` and `SetModeRefusalTests` (the 2026-11-08 batch); `SliceRowKeysTests`, `CallsignDoorsTests`, `AssociationsAccountWordsTests` and `FieldGroupsNewRadioTests` (the 2026-11-09 batch); `SixtyMeterBandNoticeTests`, `AnotherStationHeldKeyTests`, `StatusTextNameTests`, `DefaultButtonAccessKeyTests` and `RefusalFinalSentenceTests` (the second 2026-11-09 batch). Each asserts `AssertWindowless` or builds its controls unhosted on a private STA thread with no presentation source, and Codex confirmed each windowless. The filter now names seventy-five classes, 926 tests on main at `757b7e7e` (Radios.Tests 8,588 of 8,588 there).

   **`SliceOverwriteWarningTests`, `PendingOverwriteChoiceStoreTests` and `LastConnectedRadioSettingTests` were added 2026-11-09** with the merge of #999 (the radio's slice recordings). Each builds its controls unhosted or tests stores in a temporary settings root, with no window; Codex ran all three windowless in its round 3 and round 4 checks. The filter now names seventy-eight classes, 966 tests on main at the merge (Radios.Tests 8,705 of 8,705 there).

   **`CheckRefusesBeforeCountdownTests`, `CheckWindowCurrentRadioTests`, `DeferredReleaseTraceTests`, `OneSentencePerRefusalTests` and `RefusedTuneArrivalTests` were added 2026-11-10** with the merge of the third 2026-11-09 junk box batch (#335, #897, #704, #486, #1022), and **`PlayAfterStopTests`** with the merge of Check your audio's #913 branch. Each asserts `AssertWindowless` in every test, directly or through its `AssertTheDeskIsSafe`; `DeferredReleaseTraceTests` and `PlayAfterStopTests` build their window as an uninitialized object. The filter now names eighty-four classes.

   **`StepSizeMemoryTests` and `TuningChordYieldTests` were added 2026-11-11** with the merge of junk box batch 4 (#346, #703). Both are windowless; batch 9 ran them on a live desk throughout. The filter now names eighty-six classes, 1,050 tests on main at the merge (Radios.Tests 8,773 of 8,773 there).

   **Thirteen classes were added 2026-11-11** with the merges of junk box batches 6, 5, 8 and 9: `DialogLoadedFocusKeptTests`, `MemoriesDetailsFollowSelectionTests` and `SameFileStopSaidOnceTests` (batch 6); `WorkshopDepartureTests`, `DepartedCheckLinesTests`, `HostedDispatcherTests` and `PickerIdentityCardFollowsTests` (batch 5); `HeldKeyLimitTests`, `WindowLossHeldKeyTests`, `StationSaveExplanationTests`, `ReferenceEndHeldKeyTests`, `FilterUnitsWithNoRadioTests` and `CommandFinderDigitalRowsTests` (batch 8). Each asserts `AssertWindowless` or builds its dialog or control as an uninitialized object with no presentation source, and every merge that night ran them on a live desk. The filter now names ninety-nine classes, 1,153 tests on main at `bc9e0788` (Radios.Tests 8,954 of 8,954 there). **The machine blue-screened (a graphics driver timeout) about a minute into one of these runs**, on batch 5's merge; none of these classes renders anything, the same run passed on retry, and two new graphics drivers had arrived the night before, so treat it as unconnected unless it recurs during a test run.

   **`EscapeKillHeldKeyTests`, `StepListCloseAskTests`, `OperatorSwitchKeepsLimitsTests`, `FirmwareUnreportedTests` and `RadioComboBoxNameTests` were added 2026-11-12** with the merges of junk box batches 10 and 11. Each asserts `AssertWindowless` or builds its controls unhosted with no presentation source; both batches and their Codex checks ran them on a live desk throughout. The filter now names one hundred and four classes, 1,219 tests on main at the merge (Radios.Tests 9,057 of 9,057 there, after the help table-ban list was corrected).

   **`CategoryListWholeNameTests` and `TuneKeyCarrierTests` were added 2026-11-18** with the merge of junk box batch 12 (`b3ed488a`). Both are windowless: the first lays out a lone `ListBox` on a private STA thread with no presentation source and asserts the test thread MTA; the second asserts `AssertWindowless`. The filter now names one hundred and six classes, 1,236 tests on main at the merge (Radios.Tests 9,102 of 9,102 there).

   **`HeldSpeechLeakTests` was added 2026-11-19** with the merge of junk box batches 13 and 14 (`c9c17926`; #1139, test speech held by one test no longer leaks into the next). It is windowless: batch 13's checks, batch 14's runs and the merge's own run used it on a live desk throughout. Batch 14 added no new class. The filter now names one hundred and seven classes.

   **`SliceRecordingLengthLabelsTests` and `UpdateExitCancelledTests` were added 2026-11-21** with the merge of junk box batches 16 to 18 and the 60 meter table (`d4222749`, `2133ee33`). Both assert `AssertWindowless`; `UpdateExitCancelledTests` builds its `MainWindow` as an uninitialized object. The filter now names one hundred and nine classes. **The merge also caught a gap worth knowing:** `Radios.Tests/OperatorAddSaveFirstTests` loads the app from this checkout's own `bin\x64\Debug` build, so a stale app build fails it (`SaveThenAdd is missing`) although the code is right; build `JJFlexRadio.vbproj` before trusting a red run of it.

   **`FirmwareFamilyTableTests`, `CheckYourAudioAboutLineTests`, `CheckYourAudioComputerMicStateTests`, `CheckYourAudioCtrlF1Tests`, `SendPieceLoaderTests` and `TransmitGainBindingTests` were added 2026-11-24** with the merge of junk box batches 21 to 24 and 26. The first is new (#1265: it compares the firmware family fallback with FlexLib's own model table and asserts `AssertWindowless`); the other five existed in no filter until #1168's verdicts (batch 21) showed each windowless by reading (uninitialized dialogs, unhosted controls on a private STA thread, or `AssertWindowless`), and Codex ran each alone (24 of 24). The filter now names one hundred and fifteen classes.

   **`StartingDesktopJudgementTests`, `DeskRunRulesTests`, `DeskGuardDecisionTests`, `LaunchOriginTests`, `CountryFileInOutputTests` and `NoWebView2RuntimeTests` were added 2026-11-24** with the merge of #906 and junk box batch 27. The first four are pure (they judge the guard's and the launcher's rules on values); `CountryFileInOutputTests` checks the country file beside the test assembly; `NoWebView2RuntimeTests` asks WebView2's loader which runtime it would use, which starts no browser. `HiddenDesktopLaunchTests`, `DialogEarlyExitTests`, `CaptureArchivedDialogTests`, `SweepContainmentTests` and `WebView2InJobTests` build real windows (the last starts a browser) and run only through `tools/deskrun`, never in this filter. The filter now names one hundred and twenty-one classes.

   **`CallsignCheckOffButtonTests`, `CallsignCheckSettingTests`, `DocumentViewsWebView2FolderTests`, `ModeComboRadioListTests`, `NoCallsignReminderTests`, `PortForwardShownTests`, `PowerOnPttControllerTests` and `ReplayedArrivalLandingTests` were added 2026-12-11** with the merge of junk box batches 28 to 30 (`3350ebde`). Every one asserts `AssertWindowless` or builds its window as an uninitialized object; `DocumentViewsWebView2FolderTests` only reads a folder path and starts no browser. The filter now names one hundred and twenty-nine classes, 1,890 tests on main at the merge (Radios.Tests 10,261 of 10,261 there).

   **`AccountWindowOverPickerTests`, `BandWordsTests`, `FixerRulesPromptAnswerTests`, `FixerRunRequestRenderTests`, `OffsetFieldAnswerTests`, `OffsetMarkRowTests`, `SettingsChoicesKeptTests`, `SliceAudioChordsTests`, `TransmitRulesDoorsTests`, `TransmitRulesGateTests` and `VerbosityWithNoRadioTests` were added 2026-12-12** with the merge of junk box batch 31, batch 32 (lanes A to E) and #1377 (`6c5dc04e`). Each asserts `AssertWindowless` or builds its window as an uninitialized object; none constructs a window, and the merge rehearsal of 2026-12-11 and the merge itself ran all eleven on a live desk. `FixerRulesPrompt` itself is a real dialog and is swept only through `tools/deskrun`. The filter now names one hundred and forty classes, 1,997 tests on main at the merge (Radios.Tests 10,786 of 10,786 there).

   **`FrequencyHelpUniversalKeysTests` was added 2026-12-14** with the merge of the tester build's words (`junkbox/2026-12-12-words`, #1363). It reads the Frequency field's Ctrl+F1 text and the command registry, and asserts `AssertWindowless` in every test; the rehearsal merge of 2026-12-13 ran it on a live desk. The filter now names one hundred and forty-one classes.

   **`ItemPeerOwnerTests` and `ChangelogPieceDefaultsTests` were added 2026-12-15** with the merge of junk box batch 33 lanes A, C, D and E and the offset's repair 9 (#1297, #1383, #1387, #1385, #1288). `ItemPeerOwnerTests` builds its controls unhosted on a private STA thread and asserts no presentation source; `ChangelogPieceDefaultsTests` asserts `AssertWindowless` in every test. The filter now names one hundred and forty-three classes. **Lane C's seal self-test needs Python on PATH for `Radios.Tests`.**

   **`CwMessageHonestyTests`, `RadioPowerFlagTests`, `RadioKeyedItselfToneTests`, `VerbositySaveBeforeLoadTests`, `RadioRefusalWatchTests`, `OwnReleaseAtTheBytesTests`, `OrdinaryReleaseAtTheBytesTests`, `OwedReleaseIdentityTests` and `OwedReleaseNewestTests` were added 2026-12-17** with the merge of junk box batch 34 lane A (`4fa0a7be`; #1364, #1419, #1442, #1405). Each ran windowless in lane A's baselines and Codex checks through ten repair rounds. The filter now names one hundred and fifty-two classes, 2,205 tests on main at the merge (Radios.Tests 10,996 of 10,996 there).

   **`TypedRadioOwnSettingsTests` and `FingerprintTransmitSliceModeTests` were added 2026-12-18** with the merge of junk box batch 34 lane B (#1161, #1418, #1390, #1448). The first builds the Settings dialog as an uninitialized object and drives its typed-serial record helpers; the second reads the Fix tool's evidence host on an unconnected rig. Both ran windowless through lane B's baselines and both Codex rechecks of round 11. The filter now names one hundred and fifty-four classes.

   **`DenoiseContractTests`, `PcDenoiseSlotTests`, `ReceiveDenoiseMigrationTests` and `SpectralCaptureTests` were added 2026-11-02** with Sprint 49 step zero (#808). Each asserts `AssertWindowless`; they drive the engine contracts, the two receive slots, the settings migration and the wrapped capture, never a window. Their two DeepFilterNet3 native tests follow the process architecture since the step zero follow-ups (merged 2026-11-02); `PcDenoiseSlotTests.Real_native_engines_survive_repeated_background_swaps_and_disconnect` now passes on x86 as well as x64 after Track D's RNNoise repair. The filter named forty-two classes, 659 tests on `sprint49/integration` at `8cfcb5d6`.

   **Nine classes were added 2026-11-03** with the merges of Sprint 49 Tracks D, C and B (#808): `DenoiserTimingTests` and `RnnoiseBindingTests` from D, `SpecbleachEngineTests` and `CapturedNoiseWolaTests` from C, and `HelperProtocolTests`, `HelperEngineTests`, `HelperLifecycleTests`, `HelperSlotTests` and `HelperStateKeyTests` from B. Each asserts `AssertWindowless`; B's helper classes start a stub helper process, which the run leaves none of. The filter now names fifty-one classes, 833 tests, passing on both x64 and x86 on `sprint49/integration` at `70c78bf0`. (`Radios.Tests` is x64-only by its project file, so an x86 run of it finds no tests; that is not a failure.)

   **Eleven classes were added 2026-11-08** with the merge of Sprint 49 Track E (the receive noise reduction surface): `NoiseCatalogTests`, `NoiseControllerTests`, `NoiseModeMemoryTests`, `NoiseSlotResultTests`, `NoiseLayerKeysTests`, `NoiseMenuTests`, `NoisePresetTests`, `NoiseResidueTests`, `NoiseRepairRoundOneTests`, `NoiseLayerRouteTests` and `NoiseSliceJumpSeamTests`. Each asserts `AssertWindowless`; `NoiseSlotResultTests` starts Track B's stub helper, and `NoiseSliceJumpSeamTests` drives a real `FlexBase` over vendor Radio and Slice objects with a command channel that refuses to connect. The filter now names sixty-two classes.

   **`RnnoiseVoiceDetectorTests` was added 2026-11-08** with the merge of Sprint 49 Track R (RNNoise 0.2 at `70f1d256` as the engine, and the v0.1.1 voice detector stored as `rnnoise_vad011.dll`). Its constructor asserts `AssertWindowless`, so all eleven tests run on an MTA thread and touch only native code; it ran green on x64 and x86 on the trial merge. The filter now names sixty-three classes, 1,075 tests on the merge.

   **`NoiseFloorFlipTests`, `NoiseFloorMoveTests`, `RnnoiseModelTests`, `RnnoiseModelSettingTests` and `SharedLoaderMoveTests` were added 2026-11-09** with the merge of Sprint 49 Track S (the noise floor flip and the RNNoise model choice, #1019). Each asserts `AssertWindowless` in its constructor and touches only config files, native libraries and fakes; a Codex check confirmed every one windowless and ran the 68-class filter green on x64 and x86 (1,135 tests) at the merged tip. The filter now names sixty-eight classes.

   **Sixty-seven classes were added 2026-12-19** with the merge of Sprint 49 into main (`sprint49/words` at `02c73f84` onto main `ed39ef7d`; #1444's whole-life transmitter hold, #736's JJ Clarity and the noise layers): `AdvancedDepthResetTests`, `AlignedSwitchTests`, `AuditionAnalysisWindowTests`, `AuditionNewTakeOwnershipTests`, `AuditionNextTakeDuringPlaybackTests`, `AuditionPendingPlaybackTests`, `AuditionPendingRadioPlayTests`, `AuditionTakeReaderTests`, `AuditionToneEndTests`, `ChainAuditionHostIsolationTests`, `ChainAuditionTwinTests`, `CheckPowerAcceptedBeforeKeyTests`, `CheckYourAudioAuditionButtonsTests`, `ClarityMoreDetailsTests`, `ClearCarryMarkerTests`, `EngineKeepUpHelperTests`, `EngineKeepUpMeasurementTests`, `EngineKeepUpPipelineTests`, `EngineKeepUpRuleTests`, `EngineKeepUpWarningTests`, `EngineSpeedDeliveryTests`, `EngineSpeedTestTests`, `EngineSwitchCueTests`, `EscapeClosingOwnershipTests`, `ExpanderFloorPolicyTests`, `ExpanderStrengthMonotoneTests`, `FavouriteCheckFocusKeptTests`, `GateThresholdHoldTraceTests`, `HelperModelCostTests`, `LagShifterRendersTests`, `LagShifterSlotTests`, `ModeBounceHoldTests`, `ModeBounceTimerTests`, `NoiseFavouritesSharedTests`, `NoiseLayerStageKeysTests`, `OfflineCatalogTests`, `ParametricEqualizerSurfaceTests`, `ProvisionalCwModelTests`, `RadioEqualizerShadowTests`, `ReceiveNoiseRoundTests`, `ReceiveOffAudioWriterTests`, `ReceiveSeamTimelineTests`, `ReceiveTallyPipelineTests`, `ReceiveWalkFollowUpTests`, `RulingsRepairOneTests`, `RulingsRoundTests`, `RxContentClassifierTests`, `SharedDelayFiguresTests`, `SharedDelayPlanChangeTests`, `SharedDelayRowsTests`, `SlotTallyTests`, `SwitchRendersTests`, `TransmitNoiseSurfaceTests`, `TransmitSlotTests`, `TxClaritySurfaceTests`, `TxDelayLineCapacityTests`, `TxDynamicsSurfaceTests`, `TxGateOwnerTests`, `TxLatchFadeMeasurementTests`, `TxLatchTests`, `TxNoiseChainTests`, `TxSoundStagesRepairOneTests`, `TxSoundStagesRepairTwoTests`, `TxSoundStagesTests`, `TxWdspExpanderRepairOneTests`, `TxWdspExpanderTests` and `TxWdspExpanderTwinTests`. Every one ran on a live desk, under `DeskGuard`, which fails closed, in the full windowless baselines of `sprint49/words` on 2026-12-18 (3,922 of 3,922 at `44a3d83f`), and again in this merge's own run. The five dated paragraphs from 2026-11-02 to 2026-11-09 above record Sprint 49's own filter on its branch, and their class counts are that branch's; at the merge its thirty classes joined main's one hundred and fifty-four. The filter now names two hundred and fifty-one classes, 4,161 tests on the merge.

   **`AnotherStationsTuneDoorsTests`, `StrandedTuneNoticeTests`, `HookCallbackTraceTests`, `UnboundNoteRoutesTests`, `ControllerDropBlockedTraceTests`, `CommandFinderWordsTests`, `MeterChoicesBeforeLoadTests`, `SettingsDeviceChoiceKeptTests` and `SettingsConnectionFollowTests` were added 2026-12-20** with the merge of the stranded Tune fix (#1452), junk box batches 35 and 36 and the #1498 pin (`c5bcbae53`, ruled by Noel, nap J1). Each ran windowless in the side branch's full baseline at `33c29fa6d` on a live desk, and Codex's merge checks ran them by name. `SettingsConnectionFollowRealizedTests` builds real windows and runs only through `tools/deskrun`, never in this filter. The filter now names two hundred and sixty classes, 4,346 tests on the merge.

   **`SplitKeySentenceTests` was added 2026-12-20** with the merge of the split work (#1468, ruled by Noel, nap J2). It runs on an MTA thread and builds `MainWindow` as an uninitialized object; Codex ran it alone and its branch's baseline ran it with the filter. The filter now names two hundred and sixty-one classes.

   **Eighteen classes were added 2026-12-21** with the merge of the tuning build (`merge/tuning-into-main` at `0486d7f6a`; #1429, #1430, one tuning model and the tuning and band layers): `BandFieldTests`, `BandLayerTests`, `FrequencyAmountsLeaveTests`, `FrequencyApplyPauseSettingTests`, `FrequencyCaretOffPlaceTests`, `FrequencyDeleteKeyBetweenTests`, `FrequencyEntryRefusedStepTests`, `FrequencyEntryTargetTests`, `FrequencyFieldAtRestTests`, `FrequencyPointerLeaveTests`, `LayerEscapeTests`, `LeaderHomeHostTests`, `LeaderHomeJumpTests`, `LoggingPaneStepsShownTests`, `LoggingPaneTuningKeysTests`, `OldKeyMapScopesTests`, `TuningDoorTargetTests` and `TuningLayerTests`. Each ran windowless in the branch's own runs and in the orchestrator's full baseline at `0486d7f6a` on a live desk (4,656 of 4,656 with the filter; Radios.Tests 13,941 of 13,941). The filter now names two hundred and seventy-nine classes.

   **`SleepAcrossTransmitLimitTests` and `SleepAcrossSendAndHoldLimitsTests` were added 2026-12-22** with the merge of 4.3 step 2 track A (.NET 11 and 64-bit only, `2c390b629`; #1260, #1271). Both assert `AssertWindowless` and simulate a sleep with injected clocks; nothing sleeps and nothing is keyed. The filter now names two hundred and eighty-one classes.

   **`LayerKeyListTests`, `FilterLayerBracketTests`, `PressedKeyDispatchTests`, `ModeLayerTests`, `ModeKeyMapTests`, `NoiseLevelTruthTests`, `TypedLayerNumberTests`, `TxCleanupBoxPressTests`, `BandPlaceTests`, `SixtyMeterStepSpeechTests`, `SplitStateSentenceTests`, `CancelledWhileAwayTests`, `ZeroBeatKeyTests`, `ProfileWindowTests`, `LayerKeyBridgeTests` and `LayerForegroundTests` were added 2026-12-27** with the merge of the five 4.3 repair lanes (`af5c81f47`). Each ran windowless on a live desk in its lane and in the merge rehearsal, whose tree is identical to the merge. `LayerKeyListWindowTests` and `LayerWindowRealizedTests` build real windows and run only through `tools/deskrun`, never in this filter. The filter now names two hundred and ninety-seven classes, 4,972 tests on main at the merge (Radios.Tests 14,234 of 14,234 there).

   **`HomeFieldChordTests` and `DelegateSurfaceTests` were added 2026-09-20**,
   both verified to construct zero windows. **Do not check that by grepping for
   `new SomethingDialog`** — the harness in `JJFlexWpf.Tests/Infrastructure/`
   already owns this question (`DeskGuard`, `DialogCatalog`, `RealizedDialog`,
   `DelegateSurfaceScan`), and starting from a grep is starting from zero next
   to a tool that was built for it.

   **`DelegateSurfaceTests` IS GREEN as of 2026-10-15, and both of the things this paragraph
   used to warn about are fixed.** Sprint 48 Track D rebuilt the scan rather than tuning it: the
   corpus is now `git ls-files -z` plus `ls-files -z --others --exclude-standard` with a floor
   that throws under 300 files, **so it no longer reads whatever is lying on the disk** — the
   defect that made its own count depend on the working copy rather than on the commit. The unit
   is now `(owner type, hook name)`, so a `Cleanup()` that nulls a field reads as teardown and not
   as never-wired. Dead hooks on reachable surfaces went **101 to 11**, with 21 unconstructed
   types and 11 idle.

   **It is still named here, and the instruction is unchanged: do not drop it from this filter.**
   The reason has changed, which matters. It used to be here because a project a guard refuses is
   a project nobody watches. **It is here now because a green test with an exception list is the
   shape that rots** — a hook gets wired or renamed and its excuse stays behind forever. Track D
   built the guard against that itself:
   `Nothing_on_the_exception_lists_has_quietly_been_wired_or_renamed()` fails the day it happens,
   and `The_scan_sees_each_shape_of_wiring_it_claims_to_see()` holds six permanent positive
   controls pinning each attribution shape the scan could silently stop seeing. **Read those two
   before trusting a green run**, and see
   `memory/feedback_a_test_can_pin_the_bug_as_desired_behaviour.md`.

   **Historical, because the numbers are still quoted in #591 and elsewhere:** it was RED from
   2026-09-20 with ~100 findings — 101 in a clean worktree and 100 in the main checkout, the
   difference being `flexlib4218/`, an untracked gitignored vendor tree only the main checkout
   held. **Do not quote 100 as a current number**; the triage that cleared it is #591's.

   **And a merge note with two clauses needs two ticks.** Sprint 44's Track J
   wrote "take K's `LeaderKeyHelp` body, AND replace `OpenKeyExplorer()`'s body
   with `KeyExplorerDialog.Open()`". The merge verified the first, found it
   correct, and stopped — so `JJ key slash` opened the LIST for the whole
   sprint and Track K's tree explorer never ran once. Nothing caught it: both
   chords were bound, both documented, both opened something navigable. The
   consistency tests check that a key HAS a meaning, not that it has the RIGHT
   one.
5. **Status updates** — Claude tells the user after each merge completes (e.g., "Track B merged into A, build clean. Waiting for Track C.")
6. **Final merge to main:**
   ```batch
   git checkout main
   git merge sprintN/track-a --no-ff -m "Sprint N: [description]"
   ```

#### Phase 5: Cleanup (Claude Desktop)
1. **Remove worktrees:**
   ```batch
   git worktree remove ../jjflex-Nb
   git worktree remove ../jjflex-Nc
   ```
2. **Delete track branches** (optional, after merge is confirmed good)
3. **Do NOT delete TRACK-INSTRUCTIONS.md files. They are NOT in git history and
   deleting one destroys the only copy.** This step said "delete them, they're in
   git history if needed" until 2026-09-02, and that was false from Sprint 34
   onward.

   **Where the exclusion lives:** `.gitignore`, **line 501**, verified 2026-10-06. **This said
   484 until then** — the file grows, so find it by searching for `TRACK-INSTRUCTIONS.md` rather
   than by line. It was `.git/info/exclude` in the COMMON gitdir when added
   in `9103cf16` because six tracks carry a different file at the same path and
   committing it collides at merge for no gain. (That commit also records the
   trap it hit first: an exclude placed in a *worktree's* gitdir is not read —
   git reads the common one.)

   **Two consequences that matter more than the deletion:**

   - **It TRAVELS now: the rule sits in the tracked `.gitignore`, so a fresh clone is covered.** Before that move it did not, and a fresh
     clone has no such rule, and a `git add -A` there would commit the briefs.
     They name testers, quote the operator, and cite private planning paths, and
     **this repo is PUBLIC** — so the standing "stage specific files, never
     `-A`" rule is load-bearing here, not merely tidy.
   - **Anything from before Sprint 34 IS in history**, which is why the old
     sentence looked true to anyone who checked casually. Verify against the
     sprint you are actually in.

   Keep the briefs, or copy them to `JJFlex-private/planning/agile/` if a
   worktree is being removed.
4. **Final cleanup phase** (sprint-specific: delete dead code, update docs, etc.)
5. **Clean build** x64, verify the installer
6. **Update Agent.md** with sprint completion status
7. **Archive sprint plan** to `C:/dev/jjf-private/planning/agile/archive/`
8. **Create test matrix** at `C:/dev/jjf-private/planning/agile/sprintN-test-matrix.md`
9. **Keyboard audit** (required if the sprint touched any key bindings — see below)

#### Keyboard Audit — Definition of Done for key-map changes

Any sprint that adds, removes, or remaps a keyboard binding MUST pass this audit before merging to main. The cost of a missed audit is a shipped hotkey nobody can discover through help — which violates the BlindCat anti-pattern #1 ("no in-app key reference") we specifically exist to avoid.

Audit checklist:

1. **Grep the sprint's diff for key-binding changes.** Search for new or modified
   entries in `JJFlexWpf/KeyCommands.cs` — specifically `BuildKeyTable()`, the
   `_defaultKeys` array, `_unboundNotes`, and `DoLeaderCommand` (where every
   Ctrl+J chord lives; leader chords are a `switch`, NOT registry rows) — plus
   `JJFlexWpf/KeyInventory.cs`'s `LeaderCommands[]`, `KeyScope` on any entry,
   and any Modern/Classic menu builders. Produce a list of affected keys + their
   new meanings.

   **This said "RegisterScope" until 2026-08-26 and NO SUCH SYMBOL EXISTS**
   — deliberately unbackticked, because a backticked name reads as an
   instruction to go and find it, and the symbol checker rightly treats it
   as one —
   not in any `.cs` or `.vb` file, only in this sentence. Scope is a FIELD
   (`KeyScope`, `Radios/KeyCommandTypes.cs:216`, 252 uses in `KeyCommands.cs`),
   never a registration call. Exactly the `KeyCommands.vb` failure again: a
   literal grep returns nothing, which reads as "no key bindings changed" and
   silently skips the audit. Found by a research agent surveying the leader
   layer, and verified before this correction.

   **This said `KeyCommands.vb` until 2026-08-21 and no such file exists** — it
   is C#, and it lives in `JJFlexWpf/`. A literal grep for the old name returns
   nothing, which reads as "no key bindings changed" and silently skips the
   audit. Six memory entries carried the same wrong name; all corrected.

2. **Update the keyboard reference, which is a FOLDER now: `docs/help/md/KeyboardReference/`.** Every new binding gets a line in the appropriate scope section (Global / Radio / Logging / Home / Home Region sub-sections). Every removed binding gets its line deleted. Every remapped binding has its meaning updated.
   - Today the scopes still sit on one page, `docs/help/md/KeyboardReference/KeyboardReference.md`, and the JJ key's chord list sits on `docs/help/md/KeyboardReference/JJKey.md` as well — `LeaderDocCoverageTests` holds the two copies to the inventory and to each other.
   - The folder is being split into one page per scope and one per JJ key layer (#826). `docs/help/outline.md` names every page in the folder, which ones exist and which are still planned; once a scope has its own page, its lines go THERE, not on the hub.
   - **The page names changed on 2026-10-27** (`keyboard-reference.md` and `leader-key.md` are gone). A grep for either old name returns nothing, which reads as "no help to update" and silently skips this step — the same trap as `KeyCommands.vb` above.

3. **Update Command Finder search keywords.** The Command Finder (`Ctrl+/`) must return the new command when searched by name, synonym, or action verb. Check the registration metadata for the affected commands.

4. **Update context-sensitive help (F1).** If the new binding operates on a specific control or field, the F1 help for that control should mention the new hotkey.

5. **Update the changelog.** User-visible key changes get a line in `docs/CHANGELOG.md` under the current in-progress version. Key *removals* need heads-up language since someone somewhere may rely on them.

6. **Verify the CHM build rebuilds the keyboard reference page** so users who installed the previous release see updated help after updating.

7. **PRESS THE KEY.** A keyboard change is not verified by compiling. On
   2026-08-13 an Alt+L binding shipped completely dead, one build after being
   added: the handler tested `e.Key == Key.L`, which is *never* true while Alt
   is held, because WPF reports `Key.System` and puts the real key in
   `e.SystemKey`. It compiled, it reviewed clean, and the chord was simply never
   handled — so the screen reader read the focused control and the key appeared
   to do nothing at all. **Every new or changed binding gets pressed on a real
   build before it is called done.** The same applies to anything that claims to
   move focus: watch where focus actually lands, and listen to what is announced
   when it gets there.

   **Press it under BOTH screen readers whenever the binding involves holding a
   key, repeating a key, or push-to-talk.** JAWS and NVDA do not deliver held
   keys the same way: JAWS synthesises down/up PAIRS roughly 250 ms apart
   (measured 242-272 ms, first pair at the Windows repeat delay of about 512 ms)
   while NVDA passes a genuine hold. Any handler that asks "is the key still
   down" therefore works on one and fails on the other, **and the failure is
   invisible to whichever one you happen to use.** Two bugs of exactly this
   shape surfaced on 2026-08-25 — Freight Fate's hold-to-accelerate, and JJ
   Flexible's push-to-talk unkeying four times a second. Noel runs NVDA daily
   but tests under JAWS when a binding is in this class, so this work is never
   blocked on a tester and must not be sequenced as if it were. Detail:
   `memory/project_jaws_does_not_deliver_held_keys.md`.

   Related trap from the same day: `AutomationProperties.HeadingLevel` does NOT
   give a screen reader's single-letter navigation inside a dialog. `H` and
   friends live in **browse mode** — web pages and documents — while a WPF dialog
   runs in focus mode where `H` types a letter. Section navigation inside a
   dialog needs a real key (F6 / Shift+F6 is the Windows convention, and is what
   the Audio Workshop uses). Heading levels are still worth setting; they are
   just not navigation.

When to skip the audit: sprints that don't touch key bindings (pure UI tweaks, under-the-hood refactors, build-system changes). If in doubt, grep the diff — "did any file named `KeyCommands` or `KeyBinding*` change?" is a fast answer.

Future automation (not blocking — deferred): a build-time pass that introspects the KeyCommands registry, emits a canonical manifest, and fails the build if the `KeyboardReference/` pages are out of sync. Sprint 29+ candidate if the manual audit proves reliable.

---

### Parallel Track Rules

**CRITICAL: Always use `git worktree` for parallel CLI sessions.** Do NOT just check out different branches in the same working directory — CLI sessions will fight over files, lose changes, and produce checkout races.

**Lesson learned (Sprint 6):** Using branches without worktrees caused CLI sessions to collide — multiple sessions sharing one working directory led to file corruption and build issues. Worktrees are mandatory, not optional.

| Rule | Details |
|------|---------|
| Concurrent tracks | No fixed limit (twelve have run at once; ruled 2026-10-18) |
| Worktree naming | `../jjflex-Nx` (N=sprint, x=track letter) |
| Branch naming | `sprintN/track-x` |
| Track instructions | `TRACK-INSTRUCTIONS.md` in each worktree root |
| CLI prompt format | `Start Sprint N Track X from TRACK-INSTRUCTIONS.md` |
| Build isolation | Each worktree builds independently |
| Commit style | Track-specific prefix: `Sprint N Track X: description` |

### Track Dependency Handling

When tracks have dependencies (e.g., Track A creates a base class that B and C need):
- **Option 1:** Track A completes the shared work first, user reports done, Claude merges into B/C branches, then user starts B/C
- **Option 2:** Dependent tracks create a minimal stub version and note in their instructions that Track A's version is canonical at merge time
- **Option 3:** Serial-then-parallel — Track A runs solo first, then B/C/D/E/F run in parallel after A merges

**Telling a track to reuse a symbol creates an invisible dependency on that
symbol staying put.** Learned 2026-08-12: one track was told to call
`AudioWorkshopDialog.MicAudioVerdict` so it could not grow a second vocabulary
for the same measurement — a good instruction that prevented a real duplication.
Meanwhile another track *moved* that method into a new shared class, which was
also right. Both merged with **zero textual conflict** and the build then failed.
Git cannot see this class of collision, so it will not warn you.

When a track instruction names a symbol to reuse, add: **"reuse X; if you
conclude X should move or change signature, report it instead of doing it."**
And after any multi-track merge, **build before declaring the merge clean** — a
clean `git merge` is not evidence that the result compiles.

### Working with Codex

**Codex (OpenAI) works on this project under Claude's lead**, since 2026-09-16. Claude owns the task register, the memory tree, this file, `AGENTS.md`, the seal, and every merge into a shared branch. Codex works the briefs Claude writes, and checks Claude's work when asked. Full reasoning and the facts verified on this machine: `memory/project_codex_interop.md`.

- **`AGENTS.md` is Codex's entry point, and it is a pointer, not a copy.** Codex reads at most 32 KiB of instruction files and says nothing when it truncates, and this file is about three times that. So `AGENTS.md` sends Codex here, to the memory core and to the register, and restates only the rules that must never be missed. Codex does not read this file on its own — measured, not assumed.
- **Claude is the only writer for the memory tree and the register.** Codex's Windows sandbox can read both, and a write into the memory folder is refused by the operating system — verified with a real Codex session. Codex puts what it learned under "For the memory" and "For the register" in its report, and Claude files it.
- **The mailbox is files, not messages.** Briefs go in `JJFlex-private/planning/for-codex/`; Codex moves a finished one into `for-codex/done/` and reports into `for-claude/` with `codex` in the file name. As with for-noel, the folder name says who acts next. What a brief must contain: `for-codex/README.md`.
- **Brief Codex the way this file says to brief any agent: write the prohibitions, not just the goal** — plus the model, the worktree, the register entry, and how to survive being cut off. **Then run `& "C:\dev\JJFlex-NG\check-brief-citations.ps1"` before launching it.** Two seconds, and it prints every `#NNN` the brief cites beside that task's real heading and marks the closed ones. It caught both errors in the 2026-09-20 key-ownership brief — a prohibition citing #345, which is about a different key entirely, and #19 named as a live symptom five weeks after it closed. **It cannot catch a citation you failed to make**, which is the worse error: that same brief contradicted #514, a standing ruling nobody looked for. Grep the register for the SUBJECT, not just the numbers you already have.
- **Model tiers, ruled by Noel 2026-09-16:** `gpt-6.2-sol` is the default, the Opus of the pair.
  (Moved to the 6.2 models 2026-12-11 at Noel's word, *"let's move everything to use 6.2 models"*;
  before that `gpt-6.1-sol` from 2026-10-27 and `gpt-6-sol`, and it said `gpt-5.6-sol` until
  2026-10-18. `config.toml` reads `model = "gpt-6.2-sol"`, and the config is the thing Codex
  actually loads. **Both 6.2 models default to `low` reasoning**, so the pin in dial two matters.)
  `gpt-6.3-astra` (the `astra` profile; 6.3 from 2026-12-13 at Noel's word, "Go ahead and default astra calls to 6.3 then", while Sol stays 6.2 because no 6.3 Sol exists) is named explicitly, and only for a job that got stuck on Sol (see dial one below). No other model without a ruling.
- **Two dials, not one, and they move independently. Ruled by Noel 2026-09-20.** *Which model* and *how hard it reasons* are separate decisions, and conflating them produces both wasted runs and under-powered ones.
  - **Dial one, the model: Sol for nearly everything, Astra only when a job gets stuck.** Ruled by Noel 2026-10-23, replacing "the same decision tree as Opus versus Fable": *"just cause we touch the transmit path doesn't mean we have to run on frontier. Really, we might want to run most things on sol, and if we get stuck ... then we can call in frontier."* **The transmit path, safety work and design do not by themselves mean Astra.** The reason is the budget: Codex is ChatGPT Pro 5x, a quarter of Claude's 20x, and Noel will not move to the $200 tier. On 2026-10-23 two Astra rounds took Codex's WEEKLY meter from 3% to 24% in one morning. **Sol is the right tool, not a compromise.** **Several Codex runs may go at once** (Noel, 2026-10-27, lifting the one-at-a-time rule of 2026-10-23): *"We do not need to have only one track going because it's likely to get reset by openai or by me."* The weekly meter is reset often, by OpenAI and by Noel. Each run still launches on his word.
  - **Dial two, the reasoning level:** `low`, `medium`, `high`, `xhigh`, `max`, `ultra`. **Never rely on the model's own default — pin the level.** The vendor default has already
    moved under us once: this line read "BOTH Sol and Astra default to `low`" until 2026-10-18,
    while `config.toml`'s own comment records that the GPT-6 models all default to `medium`,
    read from the account 2026-09-22. **Verify against the account, not against this file or
    that comment** — both are dated readings of someone else's product. The instruction is
    unchanged either way, which is the point: naming a model is NOT enough. `config.toml` pins `medium` as the everyday floor and `astra.config.toml` pins `high`; raise per run with `-c model_reasoning_effort="high"` or `"xhigh"`. **Ruled by Noel 2026-09-20: medium or high at least, `low` only when we really need low.** This line said only "Astra's default is low" for one day, and in that day every Sol run was still executing at `low` because the config set no effort at all — the fix had been applied to one instance instead of to the class.
  - **When a run comes back wrong, escalate BOTH.** Noel: *"if we're seeing errors, we might want to run it with vitamin C and maybe extra pea flakes."* A re-run of a failed brief at the same model and the same reasoning is a re-run, not an escalation.
  - **Down-tiering for FIT is correct; down-tiering for COST is the defect.** Record the reason in `codex-evaluation.md` when it was cost — that sentence is the signal the plan needs upgrading, and it is the only one worth writing down.
- **A Codex run can stop at the account's usage limit, with no warning and no resume.** Bulk use is fine; design for interruption. A non-interactive `codex exec` run cannot commit at all — its sandbox keeps `.git` read-only and it never stops to ask — so the progress notes it writes into its report are what survive.
- **Every Codex run gets an entry in `JJFlex-private/planning/codex-evaluation.md`**: what it was for, the model, tokens, the outcome, and whether it earned its cost. That log is the evidence for any decision to upgrade.
- **Codex commits end with `Co-Authored-By: Codex (model) <noreply@openai.com>`**, so the seal can say which system did what.
- **Start Codex from an ordinary terminal, never an administrator one.** Its sandbox needed administrator approval once, for setup; Codex itself never should.

### Commits
- Commit and push after completing each phase or significant chunk of work
- No PR required for work on feature branches
- Use descriptive commit messages following existing style

### Plan File Names
Plan files are named with three random ham-radio-flavored words, e.g. `barefoot-qrm-trap`. Use ham radio terms (QRM, QSO, ragchew, barefoot, rig, shack, pileup, splatter, etc.) mixed with random fun words. Keep it lighthearted — this is a ham radio project!

### Test Matrices
Create a separate test matrix file for each sprint: `C:/dev/jjf-private/planning/agile/sprintN-test-matrix.md`. This keeps the test checklist accessible during testing without having to dig through the full sprint plan. Include per-track functional tests, integration tests, and a screen reader matrix (JAWS + NVDA). Archive alongside the sprint plan when done.

### Bench steps go to the harness first. Ruled by Noel 2026-10-28, project-wide

**Noel's attention is the scarcest thing on this project. A bench step a tool can judge is a step he should never be handed.** Ruled after a bench evening spent walking him through window, focus, Escape, microphone-switch and keyed-send checks that the harness could have run: *"This would have saved hours today."* And: *"Can't find any problems with the harness if we're not exercising it."*

- **Sort every step before it reaches him.** He gets only what needs his ear (judging audio), his hands on hardware (a physical PTT, a footswitch), or a judgement only he can make. Everything else runs through the tools: `tools/uia-probe` (`jjprobe`: press chords into the running app, walk the UIA tree, watch focus), `tools/RigSurface` (read the radio's own state back), `tools/radiocheck`, the live trace, the code, and the saved take files.
- **Transmitting is not a reason to hand him a step.** The bench load is rated 400 W continuous, and any transmit test may run into it under the unattended keying authorization (`memory/project_unattended_keying_authorization.md`). Generated audio (the test tone, the long reference recordings) stands in for his voice. **"No agent keys a radio" in track briefs binds IMPLEMENTATION agents, not bench runs.**
- **Prefer a private desktop**, so he can keep working while tests run. **When a test needs the real desktop**, tell him to keep his hands off the keyboard first, then press whatever the test needs. **Screen readers are instruments too:** silencing NVDA to read its IO-level log, or closing NVDA and starting JAWS, is allowed after the same heads-up. Noel: *"as long as you tell me that I need to be hands off and it's not a surprise, I'll do it because it'll be better for the application."*
- **Fix rounds get these tests automatically, before a sheet goes to him** (#842). Ctrl+F1 everywhere, Tab reading the right labels, keys still working: all are candidates.
- **If the harness is in the way, fix the harness.** If a test does not make sense, ask him.

The larger aim is his: methods where an AI tests accessibility and usability through automated, agent-guided runs.

### Resuming Work
If a session ends mid-task, tell Claude: "Resume [phase/task name] from `docs/barefoot-qrm-trap.md`"

Claude will:
1. Read the plan and `git status` to see what's done
2. Check `Agent.md` for recent work context
3. Continue from where work left off

To help resumption, Claude should:
- Update `Agent.md` with current progress before ending sessions
- Commit partial work with clear "WIP:" prefix if mid-phase
- Note the current step in commit messages when practical
