# Agent Summary

This document captures the current state of JJ-Flex repository and active work.

**Repository root:** `C:\dev\JJFlex-NG`
**Branch:** **`main`, as of 2026-10-26** (work has merged to main daily since the junk box landed 2026-10-21; this line still named `sprint48/*` until the 2026-10-26 seal). *(as of 2026-10-05 current work is on `sprint48/*` branches; the merge target is `sprint48/track-a`, which as of 2026-10-15 carries **all six Sprint 48 tracks — A, B, C, D, E and F** (containment proven per branch; this line said "A, B and C" until that merge). This line said `sprint45/*` until then — and said `honest-tx-audio` long after that stopped being true, which is the same drift the note below warns about. Run `git rev-parse --abbrev-ref HEAD`.)* *(historical: as of 2026-09-30 work was on `sprint45/*`; integration was `sprint45/integration`. This header named `honest-tx-audio` as "where all current work lives" long after that stopped being true -- the same drift the note below warns about. Run `git rev-parse --abbrev-ref HEAD`.)* `honest-tx-audio` — historically this era's trunk, 867 commits ahead of `main` and 0 behind (corrected 2026-08-25; it said 19, and had said so for a long time). **The FlexLib fast-forward is DONE:** `main` vendors **FlexLib 4.2.20.41343** as of 2026-08-11, so main and the old track branch no longer diverge and the "305 commits behind" warning that stood here is retired. Verified 2026-08-12: `main` and `honest-tx-audio` share the same last FlexLib commit (`625bdbae`).

*This header claimed work lived on `track/flexlib-4220` with main 305 commits behind until 2026-08-12 — a day after the merge made that false. It is the same drift documented in `memory/project_description_drift_pattern.md`; check `git rev-parse --abbrev-ref HEAD` rather than trusting this line.*

*Superseded history, kept for context: main was reverted off `track/flexlib-42` on 2026-05-15 after Don's LAN trace exposed a vendor-side station-name regression; that era's notes are `memory/project_flexlib_4218_*.md` and `memory/project_main_branch_41_posture.md`. 4.2.20 supersedes all of it and works.*

## END-OF-DAY SEAL — 2026-12-28 (COVERS 2026-12-25 09:10 TO 2026-12-28 23:50, MEASURED FROM `8264bca35`; NO SEAL ON 2026-12-26 OR 2026-12-27) — THE 4.3 REPAIR ROUND, THE 4.3 INSTALLER, NVIDIA NOISE REDUCTION, JUNK BOX BATCHES 37 TO 39 AND THE SIDE-BY-SIDE TEST RUN IN MAIN AND PUSHED; BATCH 40 STARTED; THE TWENTY-FOURTH NIGHT MODE

*Night mode began 2026-12-28 20:48; this seal was made inside it, on Noel's word of that evening, with the push. One window: the junk box orchestrator. No work on 2026-12-26.*

**Main (`bcdcd5089` plus this seal; origin was at `38e44ae5f`):**
- **The 4.3 repair round** (2026-12-27 and 28; lanes 1, 2, 3, 4, 4b, 5 and 5b): what Noel and the bench found in the guided 4.3 sheet. Layers, keys and noise levels; 60 meters, split and cancelled connects; sends, checks and profiles; one name for the program (#851); layers opened from another program (#749).
- **The 4.3 installer** (2026-12-28 10:37), after it had been run in Windows Sandbox.
- **NVIDIA noise reduction** on receive and transmit (`bcdcd5089`, 23:40; #768): twelve rounds, 14 of 14 on the real card, recorded voices through receive in the app, overs at 2 W. NNR stays the default. Grey, with the reason, where the computer cannot run it.
- **Junk box batches 37, 38 and 39.** Batch 39, tonight: Home after a drop (#1596), recorded messages while another station transmits (#1590), releases (#1597), system-wide keys (#1598), the inner window name (#1606), saving one audio choice at a time (#1583, #1599), the no-speech box (#1591), missing test rows (#1609), the helper's source in the debug zip (#1522), the solution in a fresh folder (#1610).
- **The test run in groups, side by side** (#1561), and its repaired tests (#1354, #1563): every window-free test with one command.
- Two new seal steps: keep every transcript for good, back up Codex's folder.

**Tests:** the merged tree 20,700 passed, none failed, all listed tests ran. Window classes on batch 39: 40 known failures in `DialogInvariantTests` (#1402, #1297) and 1 in `LayerNearMissTests` (#1589), nothing new.

**Built, not in main:** the two code checkers updated (`maintenance/2026-12-28-code-checkers`, #867), whole run passed; question J1. `bench/nvidia-rx-voice` is a bench tool and is never merged.

**Running over the seal:** junk box batch 40, lane A (computer noise: NNR first for voice on receive #1604, the operator's own defaults #1608, #1605, #1603, #1599's last road) and lane B (slices, the drop, JJ Clarity: #1617, #1618, #1619, #1566 with #1539).

**Bench tonight on the 8600** (22:09 to 22:24, dummy load, 2 W set, peak 1.97 W, worst reflected 10 percent): 11 overs. NNR on transmit was bypassed in two of five while builds ran on the computer (#1611). Radio, NVDA and settings put back.

**Found and filed:** #1541 to #1623. High: when the radio drops by itself nothing says so (#1615, question J2). 829 open, 386 junk box entries, 0 unprioritized; every new entry has a target.

**Rulings this span, the larger ones:** the program is "JJ Flexible Radio Access" on the title, installer and About, "JJ Flexible" elsewhere; complete junk box batches go into local main without asking; NNR first for voice on receive; the noise helper's source inside the debug zip; the operator's own noise defaults; a recorded message refuses while another station transmits; "Transmitting" only when it is really on the air; NVIDIA disabled where it cannot run; the test plan's map starts as a trial on one group. All in the register.

**Seal checks:** no vulnerable packages in the solution or in the tracked projects outside it (`ComPortPTT` cannot restore, so it was not read). Dependency sweep current (`2026-12-28.md`). Codex can read its instructions, sandbox healthy. No tester names in the outgoing commits. **No nightly promote and no publish:** Noel gave no word for one, and batches 38, 39 and the final NVIDIA rounds have not been pressed in the app. Unpushed elsewhere: Freight Fate 16, rigmeter 13 (no remote), jjf-data 1.

**CLAUDE.md to correct, not changed here:** the current version (4.1.16; the project file says 4.3.0) and the installer's size (50 to 55 MB; now about 89).

**Rigmeter, from 2026-12-25:** work done across 251 commits, +51,074 / -7,299 (net +43,775); repository size change +43,799 lines. C# 46,812 lines added, a large part of it tests.

**Next:** the quiet test timing (test plan step 4), with no agents running. In the morning a session with Noel's own voice, NVIDIA and NNR, the card off and on, and the missing-download window (`for-noel/2026-12-29-your-voice-and-nvidia.md`); then the questions, the words sheet, the tester build.

## END-OF-DAY SEAL — 2026-12-25 (COVERS 2026-12-22 05:50 TO 2026-12-25 09:05, MEASURED FROM `e3f237620`; NO SEAL ON 2026-12-23 OR 2026-12-24) — ALL FIVE 4.3 UPDATES IN MAIN AND PUSHED; THE SPRINT 49 WORDS IN LOCAL MAIN; THE 4.3 INSTALLER BUILT AND CHECKED BUT NEVER RUN; THE 4.3 SHEET'S HARNESS BENCH, 56 OF 66; THE TWENTY-SECOND NIGHT

*No work on 2026-12-23. The night ran from 02:51 on 2026-12-25 to 09:04 ("morning"). Two windows: the 4.3 orchestrator (this seal) and audio processing, which did no work in this span (wrapped up 09:05). Every main merge and the push were on Noel's word.*

**Main (`6d16e29ad`, plus this seal; origin is at `be25a409f`, pushed 2026-12-22 10:57):**
- `12bdeda74`, `8f75b46c5`, `4df931fe6` (2026-12-22 06:34): the native libraries (Prism 1.0 rc1, Opus and PortAudio at master, DeepFilterNet main, libspecbleach 0.5.0, the NVDA 2026.3.3 client), WDSP 2.2.0, and the remaining packages (NAudio 3.4.0, WebView2, analyzers, test packages). `be25a409f` corrects the records. **All of 4.3 step 2's five updates are in.** Full tests: Radios.Tests 14,031 of 14,031, windowless 4,682 of 4,682.
- `6d16e29ad` (2026-12-24 20:43; #1495): Codex's reviewed Sprint 49 words. **Not pushed;** held to go out with the installer. Windowless 4,683 of 4,683; Radios.Tests 14,033 of 14,034, the one failure #1354's known test race.

**Built, not in main:**
- **The 4.3 installer** (`fourthree/installer`, `04498dbe8`, `C:\dev\jjflex-43f`; #1506, #1522, #1319): removes an old 32-bit copy and keeps the settings, says the app is 64-bit only, and carries the WDSP helper from its public commit. Two repair rounds, Codex MERGE. **It has never been run.** Windows Sandbox blocked every installer, old and new, because Smart App Control is on there and ours are unsigned.
- **Two unreliable tests repaired** (`tests/1354-races`, `33e875295`; #1354): the old ones fail with forced timing, the repaired ones pass. Radios.Tests 14,034 of 14,034.

**Benches on the 8600, all into the dummy load at 2 W set:**
- 2026-12-22 06:17 to 06:33: transmit works on FlexLib 4.3.19 with firmware 4.2.20 (16 keys). The keying stop of the last seal is lifted; the load is good.
- 2026-12-22 07:10 to 07:58: all five updates together, nothing broken (11 keys).
- 2026-12-25 03:10 to 06:08: the harness steps of the guided 4.3 sheet. 236 keys, peak 2.28 W, worst reflected 7.9 percent. No check keyed above its promise and nothing stayed keyed. **66 steps: 56 passed or recorded, 10 failed; no failure is a transmit safety fault.**

**Found and filed (#1529 to #1540).** High: after a Loopback Check and a new slice, the next connect brings slice A back receiving on the transverter port (#1529, cause inferred); NR2 and NNR pass the voice unprocessed the first time they are chosen for transmit (#1536); the power fields talk over a check's refusal (#1530).

**Register:** #1523 to #1540 opened, all targeted, every JUNKBOX one prioritized. #1525, #1527 and #1528, with #733 and #786, hold Noel's ideas written down on 2026-12-25 (Windows on ARM, a time station and speech from the radio, Tailscale in the radio, connecting by address): recorded, not scheduled. #739 was closed at the last seal. 857 open; 400 junk box entries, 0 unprioritized.

**Rulings this span:** the installer removes the old 32-bit copy, keeps settings and says 64-bit only; one installer later for ARM, downloading the ARM part when needed, and no ARM copy now; push main (2026-12-22); merge the Sprint 49 words.

**Seal checks:** no vulnerable packages in the solution or in the tracked projects outside it (`ComPortPTT` cannot restore, so it was not read). Dependency sweep current, four days old; next due 2026-12-28. Codex instruction tests 5 of 5; Codex 0.179.0, sandbox healthy, prompt-input control present. Memory: 483 entries, all reachable; no new drift candidate. **No nightly promote:** no new debug build was packaged, and the bench's three high faults are open. Unpushed elsewhere: Freight Fate 16, rigmeter 13, jjf-data 1, all Noel's call.

**Rigmeter, from 2026-12-22** (whole days, so it includes the last seal's own night): work done across 28 commits, +11,146 / -7,882 (net +3,264); repository size change +3,249 lines. Authored: 4,535 added lines. The installer branch is not counted.

**Next:** Noel's three night questions (`for-noel/2026-12-25-night-questions.md`): Smart App Control inside the Sandbox, so the installer can be tested; one repair round for the bench's faults; Escape in the noise layer. Then the 4.3 words sheet (`for-noel/2026-12-25-words-43.md`), the test repairs' merge, the installer's merge after a real test, and pushing main.

## END-OF-DAY SEAL — 2026-12-22 (COVERS 2026-12-21 05:50 TO 2026-12-22 05:50, MEASURED FROM `7c69f3e3a`) — .NET 11, 64-BIT ONLY AND FLEXLIB 4.3.19 IN LOCAL MAIN; THE NATIVE LIBRARIES, WDSP 2.2.0 AND THE REMAINING PACKAGES BUILT, CHECKED AND WAITING ON A TRANSMIT BENCH; THE TWENTY-FIRST NIGHT MODE

*Night mode ran from 20:29 on 2026-12-21 to 05:33 ("morning"), with Noel up from about 00:22 to 00:51. Two windows: the 4.3 step 2 orchestrator (this seal) and audio processing (wrapped up 05:33). The two morning merges were on Noel's word; the night's were under his 20:07 permission for these tracks only. Nothing is pushed.*

**Main (`fe1ad9d7c`, local only; origin is at `233d41b5e`):**
- `7c69f3e3a`: the seal asks whether the weekly dependency sweep is due, by its newest record's date.
- `76ff6b98e` and `61c08ab79` (07:40): SharpCompress 0.50.12, twelve published advisories, and FlexLib's dead and redundant packages removed as MIGRATION.md item 36.
- `10178895b` (02:46; #1271, #1260): **.NET 11 and 64-bit only.** SDK 11.0.101, runtime 11.0.1 in the app. Codex found that .NET 11's clocks leave out time asleep, which could stretch a transmit limit; every transmit limit now counts sleep (`Radios/SleepInclusiveClock.cs`). Full tests 13,993 and 4,678, all green. The 8600 bench passed with keying into the dummy load; a 10 second limit cut at 10.04 and 10.16 s.
- `fe1ad9d7c` (03:36; #706): **FlexLib 4.3.19.42208**, every recorded patch carried, items 37 to 39 new. Five repair rounds, all on the firmware send: a refused update is announced again, one attempt per radio, and an image goes only to a radio of its family. Full tests 14,027 and 4,679. On the 8600 at firmware 4.2.20, receive passed: 5 min 40 s of audio, no gap. **Transmit on this build is not tested yet.**

**Built, Codex MERGE, not in main:** the native libraries (C, `eb91a9b68`: Prism 1.0 rc1, Opus and PortAudio at master, DeepFilterNet main, libspecbleach 0.5.0, the NVDA 2026.3.3 client), WDSP 2.2.0 and FFTW master (D, `3dab2f0dd`, with the helper repository's `245351a`), and the remaining packages (E, `1ad477132`: NAudio 3.4.0, WebView2, the analyzers and test packages, record-index). `merge/fourthree-e` (`06a40dcef`, `C:\dev\jjflex-m43e`) holds all five: Radios.Tests 14,031 of 14,031; windowless 4,681 of 4,682, the one failure #1483's known test fault. The rehearsals of C (`2b7965d4b`) and D (`79ad91e20`) were run whole too. C had three failures from one test race, now explained in #1354.

**KEYING IS STOPPED** since 02:36: two script tunes at 2 W read 50 and 87 percent reflected, and two more made 0.05 and 0.32 W. It may be a meter sampling fault. No keying until Noel says the antenna 1 cable and the dummy load are checked. Then: `agile/worktree-briefs-2026-12-22/bench-43b-transmit.md`, then C, D and E into main one at a time.

**Measured:** the radio's own transmit timeout cuts a software key and a tune on time (#1508). Left at 0.

**Audio processing window:** the Sprint 49 words (#1495) are done on `words/1495-s1-placeholders` (`fbdae8af9`): Codex MERGE, full tests green. It waits for Noel's word, and is no longer a fast-forward.

**Register:** #1506 to #1522 opened, all targeted; the seven JUNKBOX ones prioritized. #739 closed (32-bit is gone). Ten entries updated. 386 junk box entries, 0 unprioritized. Most important: #1506 (the installer leaves an old 32-bit copy behind; blocks shipping 4.3), #1508 (time and warn about every transmission, the hand mic included) and #1517 (4.3's new words).

**Rulings this span:** the dependency policy (every new version; the current repository build for libraries built from source; a report every week before anything is applied); the five-track split and its merge permission; A first and alone; ruled-words briefs launch without asking; the orchestrator launches tracks, not Noel; Opus's machine-learning features stay off; NAudio's new sound stays; agents and this window on Opus 5.6; repairs stay simple and edge cases are tracked.

**Seal checks:** no vulnerable packages in the solution. Outside it, `tools/record-index` still carries one moderate advisory in main, fixed by track E. Step 3b and `WEEKLY-SWEEP.md` now read the projects outside the solution. The sweep's age: current, one day. Memory: 482 entries, all reachable; none removed or changed overnight (compared with the 00:48 backup). Drift: no new candidate that is wrong. Codex 0.179.0, sandbox healthy, prompt-input control present. for-claude: nothing old enough to archive. **No nightly promote:** main's build has not been transmitted on yet. Freight Fate holds 16 unpushed commits, rigmeter 13 and the WDSP helper 6, all Noel's call.

**Rigmeter, since 2026-12-21** (from midnight, so it includes the last seal's own night): work done across 34 commits, +26,032 / -7,223 (net +18,809) over 389 files; repository size change +18,817 lines. C# +25,134 / -4,565; vendor trees hold 5,899 of the added lines. Authored: 20,132 added lines, about half a Moby Dick. The tracks still outside main are not counted.

**Next:** Noel checks the load; the transmit bench; C, D and E into main. Then the harness checks and Sprint 49's bench that waited for .NET 11 (#1271), and Noel's listen (NAudio, Opus, Prism's fallback voice, DeepFilterNet, NR4, NR2, NNR). Open for Noel: pushing main; the words merge (#1495); night questions J1 to J5, W1 and W2 (`for-noel/2026-12-21-night-questions.md`).

## END-OF-DAY SEAL — 2026-12-21 (COVERS 2026-12-19 07:51 TO 2026-12-21 05:50, MEASURED FROM `304b7d421`; NO SEAL ON 2026-12-20) — SPRINT 49 IN MAIN; THE STRANDED TUNE FIX, JUNK BOX BATCHES 35 AND 36 WITH THEIR WORDS, THE SPLIT WORK, THE TUNING BUILD AND THE CANCEL SENTENCE ALL IN LOCAL MAIN; NOTHING PUSHED; A NAP AND THE TWENTIETH NIGHT MODE

*This seal covers two days. On 2026-12-19 Sprint 49 went into main in the morning; nap mode ran from 11:34 on the 19th until Noel came back at 17:12 on the 20th, and a nap does not seal. Night mode then ran from 21:55 to 05:39 on the 21st ("morning"). Two windows: the junk box (this seal) and sound processing (wrapped up 05:40). Every main move below was on Noel's word. Nothing is pushed.*

**Main (`0fa56b50a`, local only; origin is at `833432981`, 711 commits behind):**
- `c7bc6d9ed` and `bb0778ac7` (2026-12-19 11:27, S5 and S6): Sprint 49, release 4.3's base, and a comment reworded so it names no tester.
- `c5bcbae53` and `54e35bf28` (2026-12-20 17:13, nap J1): the side branch `merge/1452-into-main` at `99f73ff47`. It holds the stranded Tune fix (#1452: another station's unkey, a dropped connection or a teardown no longer leaves our own Tune carrier up unnoticed), junk box batch 35 with its approved words (the microphone hold across an operator switch, the startup cancel landing on our window, the Network tab's SmartLink port sentences, the Band Plans picker's labels, the exported key list's routes, and the key hook and receive meter traces), batch 36 (every emergency stop asks the radio to unkey before anything that can wait; Settings keeps an unplugged device choice and follows the connection; the Command Finder matches every word) and the sound window's tightened pin (#1498). Nine windowless classes joined CLAUDE.md's filter.
- `9bf328540` and `eda83f7e2` (17:16, nap J2): the split work (#1468: split with one slice no longer floods the trace, and the split keys say what really happened). The transmit-slice change fix (#1474) was pulled out after two Codex checks found six wrong-slice paths, and is folded into the push-to-talk safety track (#1491, J4). J3: a transmit-slice change asked for while keyed is refused, not queued.
- `07344ffcd` (21:37, Noel's "yes please"): batch 36's approved words (J5, item 13 dropped and the app's full name used), and words repair 1 (Settings' close withdraws its own pending network-test notice).
- `0486d7f6a` and `babd56b2e` (2026-12-21 02:37, Noel's word of 21:38): the tuning build (#1429, #1430): one tuning model, the Frequency field's digit keys, and the tuning and band layers. Repairs 1 to 3 were made at the merge. Inside the tuning layer, Ctrl+F closes the layer and opens the frequency box on Home, in a dialog, in Logging mode and in the log entry window; other layers refuse it (Noel's 21:53 ruling). Eighteen classes joined the filter, which now names 279.
- `0fa56b50a` (03:52, Noel's word of 21:39): the cancel sentence said on return (#1453, repairs 4 to 6). The watch samples the foreground while the sentence is owed, because the activation events fire during the app's own background activation and not on the real return. It retires at the record's one clear, and closes at shutdown.
- Verification on main: Codex MERGE on each piece (r3 for the tuning build, r5 for the cancel fix). Full baseline at `0fa56b50a`: Radios.Tests 13,987 of 13,988 (the one failure a #1502 flake, 20 of 20 alone three times); windowless filter 4,656 of 4,656; `SettingsConnectionFollowRealizedTests` 6 of 6 through deskrun. Harness benches passed: tuning in Logging mode and a dialog; the cancel sentence by return, by staying, and by closing while owed.

**Sound window:** Sprint 49 into main (S5, S6); the guided 4.3 hands-on sheet `C:\dev\jjf-private\planning\agile\sprint49-test-matrix.md` folded in the junk box and tuning steps, and now has nothing pending (T1 to T6 and X1 to X3 cleared; X4 to X6 added: switching away and back, a quick second connect, closing while the sentence waits). The #1498 pin was tightened on `sprint49/pin-1498`. Placeholder words that reached main were filed (#1495). S1 was ruled at this seal: Codex's words go in as written, handed to the sound window, and main moves after the seal on Noel's word.

**Found and filed:** #1492 to #1505. Most important: #1503 (high), where coming back to the app after a cancelled startup connect is silent on main. Its likely cause, the welcome's focus grab, is unverified. Noel asked whether it must go before the dependency work; recommended not, because nothing ships before 4.3 and .NET 11 replaces the window libraries it lives in. Also #1502 (four flaky allocation and timing tests), #1504 (Escape on "Log File Does Not Exist" leaves focus on a nameless pane) and #1505 (the return watch closes after the exit callback, low).

**Register:** 37 entries opened since the last seal, all targeted, every JUNKBOX one prioritized; 22 closed and archived (the merged work above, plus #1462's status word corrected from CLOSED to DONE); four left open with what they still owe (#1355 a low ruling, #1429 and #1430 the tuning words pass, #1498 a behaviour test). 379 junk box entries, 0 unprioritized.

**Rulings this span:** J1 to J5 (nap) as above; batch 36's words; the 21:38 and 21:39 main moves; Ctrl+F in layers (21:53); #1467 waits for the Logging rewrite (#1500); no new junk box batch until .NET 11, the dependency updates and older-firmware connection are done (2026-12-19); the .NET 11 and dependency work starts this morning in new sessions, with a handoff written after this seal; S1 as above.

**Tools:** Claude Code updated and every window restarted (2026-12-19); Codex is at 0.179.0, its sandbox healthy and the prompt-input control present. NVDA updated to 2026.3.3 on both of Noel's machines (the portable copy not yet). The update restarted NVDA at 05:39, so the night's NVDA logs were recycled before archiving; today's two short logs are archived.

**Seal checks:** no vulnerable packages; the Codex instruction tests 5 of 5; outgoing commits and added code grepped for tester names, clean (the "Mark" hits are a method name and two library authors). Memory drift: one new path candidate, in the C, C++ and C# learning entry (a path in Noel's own book folder); the rest are as before. for-claude weeks 48 and 50 archived to the NAS (30 entries). AppData snapshot to the NAS (598 files, 492 MB: it now takes everything except WebView2 and raw dumps). **No nightly promote:** no new debug build was made, and the cancel and tuning work has had harness benches but not Noel's ear. Freight Fate holds 16 unpushed commits and rigmeter 13, both his call.

**Rigmeter, since 2026-12-19** (spans both days; mostly Sprint 49's branch history arriving on main): work done across 79 commits: +252,663 / -21,201 (net +231,462) over 1,005 file touches; repository size change +231,722 lines over 1,009 files. By type: C# +208,353 / -19,724; C +25,175 and headers +9,226 (the vendored native noise engines); markdown +2,674. Authored only: 215,969 added lines, about 6 Moby Dicks. Snapshot `2026-12-21-0fa56b50.json` on the NAS.

**Next:** Noel's word on pushing main to origin. Then the .NET 11 and dependency work (#1271) in new Claude windows with the junk box window as orchestrator and no sound window (ruled by Noel at this seal), from the handoff written after the seal. The sound window applies S1's words. #1503's diagnostic bench goes right after the .NET 11 move. The guided 4.3 pass waits for the move.

## END-OF-DAY SEAL — 2026-12-19 (COVERS 2026-12-18 09:23 TO 2026-12-19 07:51, MEASURED FROM `ed39ef7d9`) — MAIN UNMOVED; SPRINT 49'S MAIN MERGE CHECKED MERGE AND WAITING ON S5; #1452 AND JUNK BOX BATCH 35 PASSED THEIR CHECKS AND THE 8600 BENCH; THE TUNING BUILD BENCHED; JUNK BOX BATCH 36 BUILT AND THROUGH FOUR REPAIR ROUNDS; THE NINETEENTH NIGHT MODE

*Night mode from 2026-12-18 21:48 on Noel's word, ended 07:46 2026-12-19 ("morning"). Two windows: junk box (this seal) and sound processing (wrapped up 07:48). Nothing merged into main and nothing was pushed: neither was authorized for this night. Claude Code was updated before night mode; the Codex update waits for Noel.*

**Main (`ed39ef7d9`):** unchanged since the last seal.

**Sound window (Sprint 49, 4.3):** S4 answered; #1444 repair rounds 14 to 18 merged into `sprint49/words` (`02c73f843`): FlexLib marks when a slice or transverter starts and stops existing, and a slice counts as known only once the radio has reported every field the check reads. The main merge is staged on `sprint49/main-merge` (`d70337866`, `C:\dev\jjflex-49main`): one repair carried the check's 1 W setup into main's power-limit records; Codex recheck says MERGE with no safety finding open; full tests 13,283 and 4,162. Waits only on S5 (Noel's word to move main). #1481 to #1483 filed.

**#1452 stranded Tune (`junkbox/2026-12-17-1452-stranded-tune`, `4d7c95d3a`):** repair rounds 5 to 9; both Codex rechecks MERGE AFTER CHECKS, orchestrator baseline green; the 8600 dummy-load harness bench passed (the automatic unkey six of six, one unkey each time, never over another station). Merges after Sprint 49 on Noel's word. Open for Noel: whether an unkey still queued when the 1,500 ms deadline passes may go out after "did not take" (#1475 is the cut-off sentence).

**Tuning build (`tuning/1429-one-model`, `c46ab06fd`):** repair rounds through 4 on steps 6 to 8; receive-only harness bench on the 8600, 21 checks passed and 4 failed (filed). Waits on Noel's ear.

**Junk box batch 35 (`junkbox/2026-12-18-batch`, `570285243`):** nine entries; five passed first checks, three repaired over three rounds (the microphone hold across an operator switch, built on one atomically published word; the startup cancel landing on JJ Flexible's window; the Network tab's SmartLink ports); the 8600 receive-only bench passed both bench items. Waits on J4's words, #1357's naming ruling and the merge order. **Lane 35b** (`junkbox/2026-12-18-1467-1468`, `8d84ea094`): all three Codex checks FIX FIRST, every fix in Sprint 49's code, so its repair waits for Sprint 49 in main.

**Junk box batch 36 (`junkbox/2026-12-19-batch`, `C:\dev\jjflex-jb1219`, stacked on batch 35; tip `f23356295`):** ten entries built at 03:22. Five Codex first checks: seven items pass (#1469, #1359, #1457, #1356, #1437, #1408, #1480 apart from its words). Four repair rounds since, each with two Codex rechecks and an orchestrator baseline (latest 11,670 and 2,340 by the builder; 11,670 and 2,319 at round 3 by the orchestrator):
- #1470, emergency carrier drops: Escape, the kill switch, the watchdog, the reflected-power watcher and the slice playback stop now ask the radio to unkey before any trace, lock, antenna read or speech can wait, confirmed by both checkers with probes that hold the other thread (the recorder status lock, FlexLib's slice lock, the warning alarm). Still open: the push-to-talk controller judges its cut and time limits on WPF timer ticks, and a real owed keying line's words or speech can hold the tick (measured). Round 5 (in-tick order, the delayed warning's validity, the playback give-back) is running. The root, an independent safety scheduler, is #1491 (DESIGN, J6).
- #1384, #1382, #1487 (devices) and #1355 (Settings following the connection): round 4 built; a pending device unplugged before the picker opens is kept, and a name typed for a dropped radio is reported not sent. Round 4's Codex rechecks are held for the Codex update. Noel's choice: queue that name for the radio's return (a new store) or keep "not sent".

**Register:** #1464 to #1491 opened, all targeted; 390 junk box entries, 0 unprioritized. Questions waiting: J1 to J6, S5 to S7 (`for-noel/2026-12-18-night-questions.md`; the recap is at the top of `2026-12-18-night-status.md`).

**News:** SmartSDR and FlexLib 4.4 are out but not yet downloadable (J1).

**Seal checks:** no vulnerable packages; memory drift candidates as before, none in an entry written this window; memory core trimmed to 12.4 KB (terminology, the build checks and the `codex exec` line moved to their topic indexes); Codex sandbox healthy and the prompt-input control present (main unchanged, so the instruction tests were not rerun); for-claude W50 archived to the NAS (18 entries); NVDA log archived (16,347 Speaking lines); backups to NAS. No nightly promote: no new debug build. Freight Fate still holds 16 unpushed commits and rigmeter 13 (both his call). Noel added `C:\dev\c-cpp-c# book` for his book work, so the dev mirror covers it.

**Rigmeter:** main did not move since the last seal. Branch work against main: batch 36 alone 22 commits (+5,248 / -356, 47 files); batch 35 22 (+4,227 / -250); #1452 60 in all (+8,921 / -73); the tuning build 51 (+13,217 / -2,684); lane 35b 3 (+660 / -13). Snapshot written to the NAS.

**Next:** Noel answers S5 first, then J1 to J6, S6 and S7. On S5 the sound window moves main onto Sprint 49, then the harness checks and the 8600 bench. Then the Codex update, round 4's rechecks and round 5's, and the merge order for #1452, batch 35, lane 35b, the tuning build and batch 36.

## END-OF-DAY SEAL — 2026-12-18 (COVERS 2026-12-17 07:55 TO 2026-12-18 09:20, MEASURED FROM `9e7afd77c`) — JUNK BOX BATCH 34 BOTH LANES IN MAIN; #1462 FOUND IN MAIN AND FIXED; #1452 THROUGH FOUR REPAIR ROUNDS; THE TUNING BUILD'S STEPS 6 TO 8 BUILT; SPRINT 49'S #1444 THROUGH ROUND 13, WAITING ON S4; THE EIGHTEENTH NIGHT MODE

*Night mode from 2026-12-17 21:28 on Noel's word, ended 09:07 2026-12-18 ("morning"). Two windows: junk box (this seal) and sound processing (wrapped up 09:12). Noel authorized pushing to origin and merging checked junk box lanes into main for night mode (21:19).*

**Main (`f3df1de1d`):**
- Batch 34 lane A merged 21:29 on Noel's word (`4fa0a7be4`; #1364, #1419, #1442, #1405, #1014, #1436); CLAUDE.md filter to 152 classes (`11e598709`).
- Lane B merged 00:20 after eleven repair rounds (`608e7991a`; #1161, #1418, #1390, #1448); filter to 154 classes (`833432981`). Pushed during night mode.
- #1462 merged 09:08: every transmit refusal had been announced as "Tune refused" because lane B's merge note's second clause (switch the transmit callers) was never done at the merge. `TuneAnswer.NotKeyedSentence`'s `tune` argument is now required. Codex MERGE AFTER CHECKS; orchestrator baseline 11,551 and 2,236. Post-merge full tests on main: 11,551 of 11,551 and windowless 2,236 of 2,236 (154 classes), 09:22. #1462 closed..
- Batch 34's entries are left OPEN with merge notes: their DRAFT words wait on #1461's words pass (Codex draft awaiting Noel).

**#1452 / #1455 stranded Tune key (`C:\dev\jjflex-1452`, `592c7f414`):** repair rounds 2 to 4 overnight (late own key after the bound, owed release over a foreign no-op, queue refusal and drop, named old end). Baseline 11,105 of 11,106 (one unrelated recorder flake, 63 of 63 alone) and 2,241. Codex recheck 4: unasked MERGE AFTER CHECKS, stranded FIX FIRST (a late own key through a returning tone; an unwritten retry discarding the late watch because `DecideLateOwnKey` counts asks not writes; Home's Tune button not re-checked). Round 5 running. Then the 8600 dummy-load harness bench, then main.

**Tuning build (#1430, #1429, #518; `C:\dev\jjflex-1429`, `tuning/1429-one-model` `9bd0a70b0`):** steps 1 to 5 repaired twice; steps 6 to 8 built (one typed-frequency reader, Ctrl+F waits for the radio, Logging pane chords, JJ key T and B layers, JJ key Home, Home's Band field). Baseline 11,228 and 2,333. Both Codex checks FIX FIRST: under split the Ctrl+F box, Logging pane and Band field tune the transmit slice (`TuneAwaitingAnswer` wraps `VirtualRXFrequency`); layer Escape trusts admission, overwrites another client's move and lacks target identity; Ctrl+J Home misses the WinForms log window. Repair round 1 running. Not for main until clean and Noel has heard it.

**#694 PC audio while disconnected (`e4bd64ab2`):** baseline 11,679 and 2,271; Codex words pass done; waits on Noel.

**Sound window (Sprint 49):** #1444 rounds 6 to 13 merged into `sprint49/words` (now `7a5bf6c5c`, full tests 12,293 and 3,914), Codex rechecks 8 to 17. Only S4 is left (may we change FlexLib so one check sees every outgoing command); Codex advises against merging the words branch for release until it is answered. #736 cleared to merge. S1 to S3 answered.

**Register:** #1452 to #1463 opened, all targeted and prioritized; #1462 closed; 365 junk box entries, 0 unprioritized. Questions waiting: J1 to J6, S4 (`for-noel/2026-12-17-night-questions.md`).

**Missed:** five Codex reports landed 04:21 to 05:24 and were not processed until 09:07, so about three and a half hours of night mode went unused.

**Seal checks:** no vulnerable packages; memory drift candidates as before, nothing new; Codex instruction tests 5 of 5 and the prompt-input control present; Codex sandbox healthy; backups to NAS: memory (10 projects), Claude state (1.6 GB), AppData (601 files), dev mirror, private docs; NVDA logs archived (10,379 Speaking lines). No for-claude files old enough to archive. No nightly promote: no new debug build, and that is Noel's word. Freight Fate holds 16 unpushed commits (unchanged; his call).

**Rigmeter (main, since 2026-12-17):** 88 commits, 136 files; work done +24,223 / -1,985; repository size change +22,240; nearly all C# (+23,745 / -1,882, 123 files). Branch work since the last seal: tuning 34 commits, #1452 25, #694 10, sprint49/words 43, sprint49/tx-zero 42.

**Next:** Noel answers S4, then J1 to J6, and reads the #694 and #1461 words. Process #1452 round 5 and the tuning repair as they land; #1452 to the bench and main when clean. After Sprint 49 merges, the 4.3 sequence.

## END-OF-DAY SEAL — 2026-12-17 (COVERS 2026-12-16 07:00 TO 2026-12-17 07:55, MEASURED FROM `a28ffaeb`) — JUNK BOX BATCH 34 THROUGH TEN REPAIR ROUNDS ON LANE A AND NINE ON LANE B; LANE A CHECKED MERGE-READY; LANE B HELD ON TWO AURORA WORDING FINDINGS; #1444 BUILT THROUGH FIVE ROUNDS ON SPRINT 49; THE SEVENTEENTH NIGHT MODE

*Nap mode from 2026-12-16 14:00, night mode from 23:11 on Noel's word ("run all the checks and repairs on both windows"), ended 06:08 2026-12-17 ("morning, back"). Two windows: junk box (this seal) and sound processing (wrapped up 06:28). Main did not move except the last seal (`a28ffaeb`); all work is on branches.*

**Junk box batch 34, lane A (`junkbox/2026-12-15-batch-34`, `C:\dev\jjflex-jb1215`), `7a21b0a4`-based, now `62490fe4`, 60 commits since the last seal:**
- #1419 RULED 2026-12-16 13:59: refuse at the press from the radio's own NotReady/TXAllowed, say Transmitting only on confirmation. Built, then hardened round by round.
- #1442 (an owed own-carrier release): rounds 5 to 10 moved from guarding instances to a class rule. Every ordinary release goes through `ReleaseOwnCarrier`; the newest owed obligation is kept and only a request that reached the bytes voids one; a request continues a carrier only when it reached its writer. `OwnReleaseInventoryTests` lexes the source; contrived shapes are pinned limits (orchestrator's decision, Noel may overrule).
- The Connecting window speaks only when its cancel wins (`ConnectAttempt.TryCancel`/`TryCommit`).
- **Codex: MERGE AFTER CHECKS** (own release, words, escape). Orchestrator's baseline at `62490fe4`: Radios.Tests 10,996 of 10,996; windowless filter + nine new classes 2,205 of 2,205. Leftover narrow windows filed as #1451.

**Lane B (`junkbox/2026-12-15-power-caps`, `C:\dev\jjflex-jb1215b`), now `8aa567ad`, 91 commits:**
- The power caps, the 60 m filter hold (J3, J4 rulings) and the Dummy Load receipts. Rounds 6 to 9 converted every place a power SETTING was said as watts (an Aurora's 0 to 100 setting), then made the figure band-aware through a words-only `PowerWordsScale` beside the untouched caps' `PowerScale`; the Fix tool fingerprint stores the raw setting again; the off receipt says only "Dummy load mode off." (#1449).
- **Codex round 9: FIX FIRST on two Aurora-only findings, held for Noel per his 07:37 word:** a PA maximum report filed under the band just left (6 m then said at the HF figure until a changed report); Past Runs labels an old Aurora record's raw setting as watts. Orchestrator's baseline at `8aa567ad`: 11,334 and 2,043.
- New rulings pending: #1448 (Fix tool 10 W gate on an Aurora), #1450 (power fields' units).

**Sound window (Sprint 49, `sprint49/words` `ccb92508`, `sprint49/tx-zero` `8d383fe2`):** #736 (noise favourites, JJ Clarity) merged into words after Codex's fifth recheck; bench on the 8600 receive-only passed every noise-layer case; repair 6 (Settings favourites focus). #1444 (Test your microphone keys only after the radio accepts its power) built through five rounds: one watts conversion shared with lane B, transverter port confirmed, Transmitting said only on the radio's report. Full tests green at `ccb92508` (12,053 and 3,832). Round 5's merge, tests and ninth recheck wait until after this seal.

**Register:** #1448 to #1451 opened; every entry opened since the last seal targeted and prioritized; 345 junk box entries, 0 unprioritized. #1427 RULED (one baseline per lane by the orchestrator; checkers run focused tests).

**Seal checks:** no vulnerable packages; memory drift: candidates as before, nothing new urgent; backups to NAS: memory (10 projects), Claude state (1.5 GB), AppData (601 files, 492 MB: the script now takes everything but WebView2 and dumps, so CLAUDE.md step 3d's "config only, 32 files" is stale), dev mirror, private docs. No nightly promote: no new debug build today.

**Rigmeter:** main moved one commit (the seal, +47 lines .md). The work is on branches since the last seal: lane A 60 commits, 81 files, +10,777 / -582; lane B 91 commits, 84 files, +11,527 / -438; sprint49/words 35 commits, +6,013 / -156; sprint49/tx-zero 39 commits, +7,648 / -178. Snapshot `historical\stats\2026-12-16-a28ffaeb.json`.

**Next:** Noel answers the questions (J1 to J7, S1 to S4, plus lane B's two findings), then lane B round 10, merge both lanes on his word, full tests, the 8600 dummy-load harness check (second client keying while JJ Flexible releases; Escape during connect), then a nightly on his word.

## END-OF-DAY SEAL — 2026-12-15 (COVERS 2026-12-14 04:40 TO 2026-12-15 21:30, MEASURED FROM `b4f41ef1`; SEALED THE MORNING OF 2026-12-16) — THE TESTER BUILD MERGED, CHECKED KEYED AND PUBLISHED; BATCH 33 AND REPAIR 9 ON MAIN; 60 METERS MEASURED ON THE 8600; JUNK BOX BATCH 34 BUILT IN TWO LANES; SPRINT 49'S WORDS APPLIED AND THE S3 EXPANDER ON THE 4.3 BRANCH

*No night mode ran. Noel worked briefly after the last seal on 2026-12-14 (the words merge, by 05:30), then from about 12:17 to 21:30 on 2026-12-15, across two windows (junk box and sound processing). He said "morning" at 06:57 on 2026-12-16 and asked for this seal, which the junk box window ran.*

**Main, `7a21b0a4`, pushed:**
- The words for the tester build merged on his word (`25f428fa`, 2026-12-14 05:16), with the CLAUDE.md filter update (`4b0d4e3d`, 141 classes).
- The tester build's keyed checks into the dummy load all passed (VOX at an owner connect, the Fix tool's rules question and its double press, the repeater offset on a real key). The reconcile after a dropped connection could not run and keeps #1288 open. Then the build was published as 4.1.16.3839; its publish found four help links naming a folder path (`c11c32c6`).
- Repair 9 (#1288) and batch 33 lanes A, C, D and E (#1297, #1383, #1387, #1385) merged on his word at 14:18, rehearsed first. Radios.Tests 10,839 of 10,839; the WPF filter, now 143 classes, 2,031 of 2,031 (`7a21b0a4`).

**Rulings of 2026-12-15:**
- Keyed harness checks into the dummy load are NOT a supervised category; they run like any harness test.
- A typed frequency stays open until Enter or Escape (#1414).
- 60 meters: work if licensed, otherwise say why; the 2.8 kHz limit covers the segment as well as the channels (Part 97, saved locally the same day); narrow the receive filter as well as the transmit filter (#1418).
- Dummy Load mode holds the lowest power the radio allows, says so and never refuses (1 W on the 6300); the microphone test stays at 0 W (#1390).
- The noise layer's Escape undoes only that layer's own favourite changes (#736, 19:43).
- Every Claude and Codex transcript is kept forever on the NAS, compressed, with a second copy on the D drive (#1422).

**60 meters, measured on the 8600 with no keying:** the radio's interlock judges the passband's edges, not its width. The channel window is dial to dial plus 3,000 Hz. The interlock gives an empty reason until a key request, and a filter change flips it live. The tester's findings came from the new build.

**Junk box batch 34, unmerged, both lanes stopped for Codex checks:**
- Lane A, `junkbox/2026-12-15-batch-34` at `0c8ce977`, 14 commits: ten items (#1414, #1364, #1266, #1392, #1358, #1014, #1415, #1405, #1383's follow-up, #1419). Radios.Tests 10,880 of 10,880; the filter with six new classes 2,092 of 2,092.
- Lane B, `junkbox/2026-12-15-power-caps` at `07aab11b`: part B1 in five commits (the power judge, the hold, Dummy Load mode, the key-down backstop, the 60 m filter hold). Radios.Tests 10,974 of 10,974; filter 2,034 of 2,034; 31 mutations, 30 red. Part B2 waits on the Codex check.

**Sprint 49 (sound window):**
- The approved words were applied to the audio lexicon on `sprint49/words` (588 rows reworded, 72 added).
- The average-loudness expander detector (S3) merged onto the 4.3 branch after Noel heard it and Codex returned MERGE (`f8b8cdb8`).
- The words branch had one repair round. Codex's recheck at `31ebfd24` says MERGE AFTER FIXES: two Escape problems still go against the 19:43 ruling. The layer claims an add that changed nothing on disk, so Escape can remove a favourite another copy of the app added; and the "Some noise settings stay changed" notice is chosen from an out-of-date list. Whether to run a second repair round waits on Noel.

**Register:** #1412 to #1426 opened (fifteen, one a duplicate), every one targeted and prioritized. Two entries were both numbered #1422; the CW message reflected-power watch was renumbered #1426 on 2026-12-16. 768 open; 335 junk box entries, 0 unprioritized.

**Codex:** four Sol runs on 2026-12-15 (the reply to the tester's December findings, the Sprint 49 words check and recheck, the S3 check), all logged in `codex-evaluation.md`.

**Seal checks:**
- The nightly promote is SKIPPED: the tester build is already published, and nothing newer on main has been exercised.
- No vulnerable packages. Memory drift: 99 path and 64 symbol candidates, no new entry flagged.
- Codex instruction tests 5 of 5, the prompt check positive, the sandbox healthy.
- Six week-50 for-claude entries moved to the NAS. Both NVDA logs archived as `2026-12-15-*`.
- MEMORY.md is 13.2 KB after its current-state line was trimmed (from 13.6), still over the 12 KB threshold; the banner sweep found nothing new to archive. A further cut is for a seal with time to choose what leaves the core.
- **Drift flagged, not fixed:** CLAUDE.md step 2a says nothing backs up `%USERPROFILE%\.codex` (#575), but `backup-codex-to-nas.ps1` exists and has never run (there is no `historical\codex\` on the NAS). Its first run, and a read of its `auth.json` exclusion, are Noel's call (#1422). Step 3d's "32 files and 0.03 MB" is also stale: the AppData backup took 604 files and 492 MB, because #728 widened it on 2026-11-20.
- Backups: memory, Claude state and AppData exited 0; the private tree exited 0 before and after the AAR. The Claude state backup pruned its oldest snapshot (2026-11-10) as usual, which is the behaviour #1422 means to end.

**Next:** Codex checks on batch 34 lane A and lane B's B1 (Noel, 2026-12-16 06:58: no need to ask before launching today's runs); then B2, the repair rounds, the harness checks and the merge on his word. Noel's rulings on #1419, #1161, `FailureKind`, #1426 and #1423. The design session on #1416 and #1421. The Sprint 49 words second repair, on his word.

### Rigmeter snapshot — end of 2026-12-15
- **Main, since 2026-12-14:** 15 commits, +5,824 / -794 summed across commits (net +5,030). The repository size change is the same net +5,030 across 234 files. By type: C# +3,855 / -254, markdown +954 / -223, Python +753 / -138.
- Batch 34's two lanes and Sprint 49 are unmerged and not counted.

## END-OF-DAY SEAL — 2026-12-14 (COVERS 2026-12-13 07:26 TO 2026-12-14 04:40, MEASURED FROM `085528c2`) — THE TESTER BUILD'S WORDS FINISHED AND REHEARSED GREEN; SPRINT 49 RULED AS 4.3 AND ITS PLACEHOLDER WORDS INVENTORIED; THE SIXTEENTH NIGHT MODE

*Noel worked at the desk from 07:14 on 2026-12-13 and started night mode at 22:25. Two windows ran overnight: junk box and sound processing. He said "Morning." at 04:34 on 2026-12-14. Both windows replied wrapped up, and the junk box window ran this seal.*

**Main, `858d3afa`:** one commit past the last seal, CLAUDE.md moving Codex's Astra profile to gpt-6.3-astra (Sol stays at 6.2). The previous seal's push took main to `085528c2`; this seal pushes `858d3afa`.

**Rulings of 2026-12-13:**
- Sprint 49 is 4.3, and nothing reaches users until 4.3 works end to end (#1261). The 4.3 work starts after Sprint 49 merges. There are four update channels.
- The prose rules for every user-facing word: describe a new feature briefly first; keys and control names are never the subject; arrow keys in full words; `[` and `]` as characters; tool names in title case; no continuation indent; "on unless you turn it off".
- #1411: a full history file in SecureCRT's style, every version kept, names removed.
- New register entries: #1408 to #1411.

**The words branch, `junkbox/2026-12-12-words` at `e37f9eab` (#1363), ready for Noel's word (J1):**
- The final tester notes (`7728e750`).
- 75 changelog pieces reworded by Codex (`75e8fd88`).
- Nine stale facts corrected against the code (`c570cfe7`, `e37f9eab`).
- The 221-item full feature list for Noel's read (J2) is in for-noel; it fills `<<BUILD>>` at publish.
- Rehearsal merge with main on `rehearse/words-2026-12-13` (`206575ac`): Radios.Tests 10,789 of 10,789; the windowless WPF filter 2,005 of 2,005.
- At the real merge:
  - add `FrequencyHelpUniversalKeysTests` and `ChangelogPieceDefaultsTests` to the filter;
  - add the CHANGELOG Conventions bullet on describing a new feature briefly first;
  - reconcile "drop tester-named entries at the cut" with the names-removed full history.

**Sprint 49 (sound window), `sprint49/main-trial-newvoice` at `2a1817c6`:** builds clean with a fresh exe. Radios.Tests 11,969 of 11,969; the WPF filter with Sprint 49's classes (233) 3,664 of 3,664. Containment: 44 of 51 Sprint 49 branches are in it, and the other seven are trials or records. Codex's placeholder inventory found 586 operator-reachable placeholder lines and drafted words for 283; the apply brief corrects 25 rows where round four wins. The apply agent waits on S1, S2 and S4; the expander trial waits on Noel's ears (S3).

**Codex:** the words pass took five Sol high runs, about 816,000 tokens. The sound window ran Codex word rounds two to four and the inventory. Every run is logged in `codex-evaluation.md`; all commits carry the Codex trailer.

**Seal checks:**
- The nightly promote is SKIPPED: there is no new build of main, and the batch 31 and 32 transmit-path changes still await their supervised keyed checks.
- No vulnerable packages. Memory drift: 100 path and 66 symbol candidates, and no new entry flagged.
- Codex instruction tests 5 of 5, the prompt check positive, the sandbox healthy.
- Register intake: four entries opened since the last seal, all targeted and prioritized. 761 open; 335 junk box entries, 0 unprioritized.
- One for-claude entry (week 50) moved to the NAS. NVDA logs archived.
- Backups: memory, Claude state and AppData exited 0. The dev mirror is reported in the seal report, and the private tree is backed up after the AAR.
- MEMORY.md is 12.9 KB; the banner sweep found nothing new to archive.

**Next:** Noel's nine questions (J1 to J5, S1 to S4); the words merge on his word; the supervised keyed checks; `--publish`; repair 9 and batch 33; the Sprint 49 merge as 4.3.0, then the 4.3 briefs. Removing the worktrees (the rehearsal one and `jjflex-cx1213w` among them) waits on his word.

### Rigmeter snapshot — end of 2026-12-14
- **Main only, since 2026-12-13:** 2 commits, +29 / -1 summed across commits, all markdown. The repository size change is the same net +28.
- The words branch (+912 / -371 across 126 files against main over its life, mostly docs) and Sprint 49 are unmerged and not counted.
- Snapshot: `historical\stats\2026-12-13-858d3afa.json` on the NAS.

## END-OF-DAY SEAL — 2026-12-13 (COVERS 2026-12-08 22:10 TO 2026-12-13 07:21, MEASURED FROM `8a919f5d`) — BATCHES 28 TO 32 AND #1377 MERGED TO MAIN (UNPUSHED); SPRINT 49'S THREE BRANCHES ON INTEGRATION AND A TRIAL MERGE INTO MAIN; JUNK BOX BATCH 33 BUILT AND CHECKED; THE WORDS FOR THE TESTER BUILD; THE FIFTEENTH NIGHT MODE

*2026-12-09 and 2026-12-10 were idle (no commits anywhere). Noel worked 2026-12-11 and 2026-12-12 at the desk, ran a net on the morning of 2026-12-12, and started night mode at about 22:14 that evening. Two windows ran: junk box and sound processing. He said "Morning." at 07:14 on 2026-12-13; both windows replied wrapped up and the junk box window ran this seal.*

**Main, now `78152f59`, NOT pushed (origin/main is still `8a919f5d`):**
- 2026-12-11: junk box batches 28 to 30 merged with Noel's final words (`3350ebde`); Codex moves to the 6.2 models and eight windowless classes join the merge filter (`8685141b`); two changelog lines rewritten (`8d528c32`, `106d7007`).
- 2026-12-12 08:51 to 08:52, on Noel's word: batch 31 (`6429f7da`, #1307 including the Fix tool's yes-or-no past the transmit rules, where a declined answer now ends the run refused), batch 32 lanes A to E (#1339 no-radio settings, #1233 the accounts window, #1376 the Fix tool's second Run press, #1288 the repeater offset, #1375 VOX at connect), and #1377, the active slice's volume and pan chords (`6c5dc04e`). Eleven more windowless classes join the filter (`78152f59`). A harness check at rest on main passed what could run without keying (the 2026-12-12 harness checks report in for-claude).
- The merged entries stay OPEN in the register until their supervised keyed checks pass; each carries a seal note saying so.

**Junk box, ready for Noel's word, not merged:**
- The words branch `junkbox/2026-12-12-words` (`993fcced`, #1363): Noel's approved words for the tester build, the rewritten `debug-notes.txt`, and Ctrl+F1 on Frequency listing the four new chords (Codex FIX FIRST, repaired, diff read by the orchestrator).
- Repair 9, `junkbox/2026-12-12-offset-r9` (`e4c38fbf`): a held Enter sent as pairs answers once, and the digit limit is heard. Waits on night question J2.
- Batch 33: lane A `99d6df6e` (#1297, the dialog sweep was wrong about tab items; harness only), lane C `101ea0bb` (#1383, changelog pieces carry front matter checked against the code; three repair rounds; the main test project will need Python 3 on PATH), lane D `62d2e294` (#1387, Connect to Radio knows whether the SmartLink list arrived), lane E `91560215` (#1385, the microphone is held from the radio while the callsign check is on and no callsign is saved; Codex and Opus both MERGE AFTER CHECKS). Lane B was a proposal only (#797: a Windows message box presses its focused button on Ctrl+Space; six questions, J6). #1386, the Fix tool pausing VOX, is not built; it waits on J7.
- At the merge, add `FrequencyHelpUniversalKeysTests` and `ChangelogPieceDefaultsTests` to the WPF filter, and note the Python requirement and the self-test `python -I tools/changelog-pieces/test_rulings_after_pieces.py` (25 checks).

**Sprint 49 (sound window), not pushed:** noise keys, the expander floor and JJ Clarity level 2 merged into `sprint49/integration` (`4d76779b`, 2026-12-11 10:15; origin still `41dafef0`). A trial merge into main sits on `sprint49/main-trial` (`b9868ae1`, with the #1394 allocation-test fix; three full Radios.Tests runs 11,969 of 11,969) and its alternative on `sprint49/main-trial-newvoice` (`e0b173ce`). The real merge waits on Noel's answers to S1 (the words sheet), S3 and S4.

**The tester build** waits on Noel's read of the notes and the full list, the supervised keyed checks (the VOX hold, the Fix tool decline, the offset reconcile), his word to merge, and `build-debug.bat --publish`.

**Seal checks:** the nightly promote is SKIPPED: main's batch 31 and 32 transmit-path changes have not had their supervised keyed checks. No vulnerable packages (33 projects). Memory drift: new entries flag only names that live on unmerged branches (`MicFrameHeld` and friends on batch 33 lane E) or private files this seal commits. Codex instruction tests 5 of 5, the prompt check positive, the sandbox healthy. Register intake: 35 entries opened since the last seal, all targeted, every junk box one prioritized; 0 junk box entries unprioritized (333 junk box, 758 open). No for-claude entries old enough to archive (125 recent, 472 cited by open tasks). NVDA logs archived. Backups: memory (exit 0), Claude state (exit 0), AppData (exit 0) and the private tree (exit 0, re-run after the AAR); the dev mirror is reported in the seal report. MEMORY.md is 12.9 KB, just over the 12 KB seal threshold; the banner sweep found nothing to archive.

**Next:** Noel's night questions (J2 to J7, S1 to S4; J2 and S1 unblock the most); his read of the tester notes; the merges on his word; the supervised keyed session; the presses (About live, Ctrl+F1 on Frequency under NVDA and JAWS, the SmartLink refresh-then-Enter); the leftovers listed on #1383 (temp folders, a 250 MB test dump, two Python caches) wait for his word to delete; the push.

### Rigmeter snapshot — end of 2026-12-13
- **Main only, since 2026-12-09:** 38 authored commits, +23,034 / -2,124 summed across commits (net +20,910), 199 files touched, almost all C# (+22,532 / -1,941 across 153 files). The repository size change over the span is the same net +20,910, since nothing was reverted.
- Batch 33, the words branch, repair 9 and the Sprint 49 trial are on unmerged branches and not counted.
- Snapshot: `historical\stats\2026-12-12-78152f59.json` on the NAS.

## END-OF-DAY SEAL — 2026-12-08 (COVERS 2026-12-07 01:00 TO 2026-12-08 22:10, MEASURED FROM `a7f29567`) — BATCHES 28 TO 30 GET NOEL'S FINAL WORDS; BATCH 31'S TUNER REPAIR CHECKED CLEAN; THREE SPRINT 49 BRANCHES CODEX MERGE; THE BENCH KEYING HARNESS GIVEN A LASTING HOME AND HELD FOR SUPERVISION; THE FOURTEENTH NIGHT MODE

*Noel came back after Covid on 2026-12-07, answered the 26 November night questions and the edits sheet, and started night mode at 02:51 in the junk box window. Two windows ran: junk box and sound processing. He returned the evening of 2026-12-08 and asked for the seal; the restarted sound window sent its wrap-up (`for-claude/2026-12-08-sound-window-wrapped-up.md`).*

**Main:** unchanged at `a7f29567`; nothing merged. The stray uncommitted `LogEntry.vb` still sits in the main checkout, Noel's to drop; not staged by this seal.

**Junk box (unmerged):**
- **Batches 28 to 30: Noel's final words placed**, all ten items word for word, each checked against his sheet: batch 28 `1716a331`, batch 29 `64e4bbe0` + `efba8811` (the profile restore tests follow the new words), batch 30 `a50f6f14` (a new key for the port box name when only TCP is forwarded). Stack refreshed to `30e31e11`, no conflicts; Radios.Tests 10,261 of 10,261, the windowless WPF filter 1,890 of 1,890. Merging waits on #1355 and Noel's word, then the nightly (his J3).
- **Batch 31 repair 4 (#1307, Noel's J9):** the antenna tuner gets tune's treatment, never refused by the TX band lockout or the 60 meter rules, still refused by a closing sound check, no callsign or zero tune power (`59ff8014`, comments `24df75b6`). Codex and an Opus second checker both MERGE AFTER CHECKS. Still owed: the Fix tool's yes-or-no (night question J3), the words pass (#1363), the harness walk, the sheet.
- **The bench, no keying:** batch 30's Network tab passed with no radio and with the 8600 connected; the station's RF power set to 0 on 20 m through the app (J2) and held across a reconnect; the bench settings tree moved to a lasting home with Local first in its connection order.
- **The 31 settings lost with no radio (J7)** sorted: all are the operator's or this computer's, none is a radio's; two doubtful ones are J1 and J2. New: #1369 (PC volume slider may undo itself at OK), #1370 (the Power dialog's profile-save sentence is untrue).
- **#1364's one CW message press** is step 6 of the supervised bench session (`for-noel/2026-12-07-supervised-bench-session-plan.md`), with VOX read back off first.

**Sprint 49 (sound window), none merged into integration, none pushed:** `sprint49/noise-keys` `a7ebcf02`, `sprint49/expander-floor` `929ceb12` and `sprint49/clarity-level-2` `a5ed5e34`, each repaired and Codex MERGE (the radio equaliser no longer hides a newer change; a stronger expander setting never turns noise down less, and WDSP mode reports the right threshold; JJ Clarity's peak guard trims an offer instead of discarding it, offers a lower named starting frequency, and its report matches every outcome). `sprint49/expander-trial-s3` `3f572548` is a listening trial, merged only after Noel listens.

**The bench keying harness** now lives in `JJFlex-private/tools/bench-keying/` after its scratchpad copy was swept; three Codex reviews, still NOT YET (its test audio could have keyed the radio through VOX). All keying waits on Noel's supervised session (S3) and S9.

**The radio:** the 8600 has run straight from the battery stack since 2026-12-07 02:17 with no drop; Noel's phone is now subscribed to the watchdog and a test push arrived.

**Seal checks:** no vulnerable packages; memory drift unchanged in kind (no new entry flags beyond a long-standing one); Codex instruction tests 5 of 5, prompt check positive, sandbox healthy; register intake, 13 entries opened since the last seal all targeted and prioritized, 0 junk box entries unprioritized (304 junk box, 723 open); 687 for-claude entries archived to the NAS (`2026-W47-3`, `2026-W48`); NVDA logs archived; backups run. The nightly promote is skipped: main has no new build, and Noel wants to read the notes first.

**Next:** Noel's night questions J1 to J5 and S1 to S9 (S3 first); #1355; the nightly's notes and contents (Sprint 49 first, or small fixes now); the supervised bench session; merges on his word.

### Rigmeter snapshot — end of 2026-12-08
- **Main only**, since `a7f29567`: 0 commits. The night's code is on branches: Sprint 49's three repairs +3,293 / -166, the S3 trial +109 / -37, batch 31 repair 4 +204 / -143, batches 28 to 30's words +33 / -30.
- Snapshot: `historical\stats\2026-11-27-a7f29567.json` on the NAS.

## END-OF-DAY SEAL — 2026-11-27 (COVERS 2026-11-26 11:35 TO 2026-11-27 06:40, MEASURED FROM `03e75ef5`) — BATCHES 28 TO 30 GET NOEL'S WORDS; JUNK BOX BATCH 31 BUILT THROUGH THREE REPAIR ROUNDS, EVERY CHECK MERGE; CW MESSAGE KEYS FOUND SILENT SINCE FEBRUARY (BY READING); SPRINT 49 CLARITY, EXPANDER AND NOISE KEYS BUILT; THE THIRTEENTH NIGHT MODE

*2026-11-26 was a working day; Noel finished the batch 28 to 30 sheets in the evening and started night mode at 21:11 in the junk box window. Two windows ran: junk box and sound processing. He said "morning" at 06:23; the sound window replied "received" and "wrapped up".*

**Main:** unchanged at `03e75ef5`; nothing merged. **A stray uncommitted `LogEntry.vb` (nine lines) sits in the main checkout**: batch 31's repair 3 builder ran a relative-path edit from the default folder; its undo was refused by the permissions, and the orchestrator left it for Noel rather than revert it on the agent's behalf. Not staged by this seal.

**Junk box (unmerged):**
- **Batches 28 to 30** got Noel's approved words (`bc8aa837`, `94002a80`, `e557160c`), Codex having made his own edits ship-ready; batch 30 item 13's repair (with no radio, the port boxes keep their plain labels). Stacked on `junkbox/2026-11-26-stack` (`d80f0fb1`). The batch 30 harness read of the Network tab is still owed, and #1355 is Noel's call.
- **Batch 31** (`junkbox/2026-11-26-batch-31` at `c7bc7272`, +5,428 / -212 on the stack): Noel's callsign and lockout rulings. The US band table from 2 m up and the LF bands (#1282); all five classes, Novice kept as Novice (#1309); the band words (#1312); the lockout judges mode (#1310); the 60 m rules really enforced, on by default (#1161); the lockout and 60 m rules on every route the callsign check asks on, except tune (#1307); the meter stream's frequency and width (#758); verbosity and filter presets with no radio (#1339, #1341). **Three repair rounds**, every brief read cold (repair 2's twice): the ownership principle (the lockout owns class privileges, the 60 m box owns channels, dials and width), CW judged at 150 Hz, the lockout judging sideband by the transmit filter, tuner and CW message doors that say only the refusal, the ADIF band key for export and duplicate checking, and the duplicate warning never borrowing the previous contact's band (found by an integration pass, confirmed by a probe running the real code). **Every check MERGE AFTER CHECKS** (Codex on every fix; Opus second checks on the transmit fixes). Codex worded every draft; **Noel's sheet: `for-claude/2026-11-27-junkbox-b31-sheet.md`.** Owed before merge: the harness walk (held all night; that was a miss, night time is the hands-off slot), the sheet, the words placed.
- **#1364, found by reading and confirmed across every branch:** `globals.Power` has not been set True since `456fa3d8` (2026-02-15), so a CW message key says "Sending" and sends nothing, the full log form never fills frequency, band or mode, and two scan commands open nothing; 0 `charSent:` lines in 1,310 traces. Design note and bench plan: `planning/readings/2026-11-27-design-note-1364-power-flag.md`. One dit into the dummy load confirms it.
- Night questions J1 to J10 (`for-noel/2026-11-26-night-questions.md`); J9 (the 18 and 26 November tuner rulings disagree) and J10 (the 60 m rules on for every operator, because the country is always US) are new.

**Sprint 49 (sound processing window), all local, none merged:**
- `sprint49/clarity-level-2` (+1,526 / -105): Clarity's first commit reworded, defaults drive 20 and mix 50, and a suggest pass that predicts its lift. `sprint49/expander-floor` (+984 / -76): the expander closes at its defaults (#1349). `sprint49/noise-keys` (+1,185 / -12): Ctrl+E, Ctrl+Shift+E, Ctrl+K, Ctrl+L, Ctrl+P and Shift+Alt+L in the noise layer.
- Codex checked all three: each MERGE AFTER FIXES (the expander's stronger settings fall short on varying noise, three blockers; Clarity's offer thrown away near mix 100; the noise keys' two-second echo window). Filed on #1349, #736, #490 and #1278.
- The speech processor at normal drive costs no power (#1278); full drive untested. #1351 and #1352 filed. The second voice session's script and helper (`JJFlex-private/tools/voice-session/`), the measurement brief draft, and NVIDIA's runtime note are written.
- A firewall prompt from a new bench folder is still open on the desktop (night mode cannot answer it; Cancel is fine).

**Seal checks:** no vulnerable packages; memory drift, the two new entries flag only branch-only symbols; Codex instruction tests 5 of 5, prompt check positive, sandbox healthy; register intake, 16 entries opened since the last seal all targeted and prioritized, 0 junk box entries unprioritized (302 junk box, 717 open); 250 for-claude entries archived to the NAS (`2026-W47-2`); NVDA logs archived; backups run (memory, AppData, Claude state, dev mirror, private). The nightly promote is skipped: no new debug build, and batch 31's transmit changes are unbenched.

**Next:** Noel's batch 31 sheet and J9, J10; the harness walk on batch 31 and batch 30's Network tab; the #1364 bench press; the Sprint 49 repair rounds; the merges on his word.

### Rigmeter snapshot — end of 2026-11-27
- **Main only**, since `03e75ef5`: 0 commits. The night's code is on branches: batch 31 +5,428 / -212 across 62 files; Sprint 49 +3,695 / -193 across 39 files; batches 28 to 30's words +182 / -92.
- Snapshot: `historical\stats\2026-11-26-03e75ef5.json` on the NAS.

## END-OF-DAY SEAL — 2026-11-26 (COVERS 2026-11-25 05:55 TO 2026-11-26 11:35, MEASURED FROM `a5e87898`) — BATCH 30'S REPAIRS AND WORDS; JJ CLARITY MEASURED ON A REAL VOICE AND ITS LEVEL FIX BUILT; THE TWELFTH NIGHT MODE

*2026-11-25 was a working day; night mode ran from 22:19 with one window, sound processing. Noel said "morning" at 10:37 in that window; no other window had been in night mode, so none was woken. This seal measures from the previous seal's commit.*

**Main:** unchanged at `607aca13` apart from the last seal's own commit; nothing merged.

**Junk box (unmerged):**
- **Batch 30** (`junkbox/2026-11-25-batch-30`, now at `52a5962f`): two repair rounds on #1065 (with port forwarding on and an external port unknown, Settings and Radio Setup say so, and a port the radio did not report is labelled as a suggestion; `259a539d`, `52a5962f`), each re-checked and worded by Codex. Waits on Noel's sheet and the harness read of the Network tab.
- Batches 28 and 29 unchanged, waiting on Noel's sheet.

**Sprint 49 (sound processing window):**
- **JJ Clarity measured on a real voice for the first time** (a private headset take, kept in JJFlex-private). The original design was square-law below a level control that only turned down, so at an everyday speaking level three of four presets changed the presence region by 0.1 dB or less.
- **The level fix, built in night mode** on `sprint49/clarity-level` from `41dafef0` (`ca71cc22`, `b826363b`, `fecac63a`; Opus): the band is normalised by its own envelope (a sliding-maximum detector) before the shaper, with a -60 dBFS soft floor and a relative floor against filter leakage; presets retuned to measured targets. Level-independent to 0.1 dB on the take. Radios.Tests 7,598 of 7,598 (the agent's run); the orchestrator re-ran the Clarity classes (131 of 131) and `TxClaritySurfaceTests` (89 of 89). Not pushed: its first commit's code comment names the operator beside his recording, so it waits on his ruling (question 36).
- **Offline intelligibility:** a same-size EQ lift scored at least as well as Clarity by STOI and a simplified SII in all 24 scenarios. Brighter, not clearer, on these measures; the name waits on Noel's listening (question 31).
- **Running at the seal:** a Fable research run deciding how to measure each other transmit stage (expander, EQ, de-esser, compressor, limiter) on real speech, and checking each against established tools (`research/2026-11-26-tx-chain-yardsticks/` in JJFlex-private). An Opus measurement run follows it.
- Register: #1348 ("Learn my voice", a guided audition; the first run explains its beep cues, then "don't show this again"); #736 updated.

**Questions:** the three night questions files were merged into one, `for-noel/2026-11-25-all-open-questions.md`, 36 questions, each split into question, background, what it blocks and the recommendation.

**Seal checks:** no vulnerable packages (33 projects); memory drift, no new candidate from today's entries; Codex instruction tests 5 of 5, prompt check positive, sandbox healthy; register intake, 20 entries opened since the last seal all targeted and prioritized, 0 junk box entries unprioritized; 507 for-claude entries (week 47) moved to the NAS; backups of memory, Claude state, settings and NVDA logs; the nightly promote skipped (no new debug build, and the only code change is unmerged and untested on a radio).

**Next:** Noel's answers to the 36 questions and his sheets; the research report, then the measurement run; a second voice recording session, scripted from the research, with beep cues.

### Rigmeter snapshot — end of 2026-11-26
- **Main only**, since 2026-11-25: 1 commit (the last seal), +95 / -153. The day's code is on branches: `sprint49/clarity-level` +487 / -88 across 4 files, batch 30's repairs +534 / -11 across 8 files.
- Snapshot: `historical\stats\2026-11-25-a5e87898.json` on the NAS.

## END-OF-DAY SEAL — 2026-11-25 (COVERS 2026-11-22 07:15 TO 2026-11-25 05:55, MEASURED FROM `f762db5e`) — BATCHES 19 TO 24, 26 AND 27, #906, THE SMARTLINK TIERS AND #1244 ON MAIN; BATCHES 28 TO 30 BUILT AND CHECKED; THE CALLSIGN CHECK MADE OPTIONAL; SPRINT 49 JJ CLARITY PHASE 2 ON INTEGRATION; TWO NIGHT MODES

*No seal ran between 2026-11-22 07:15 and now. 2026-11-23 was a working day with the eleventh night mode after it; the morning of 2026-11-24 merged and pushed main without a seal (the register's commit at 07:02 says so); 2026-11-24 was a working day; night mode ran from 22:34. Noel said "morning" at 05:47 on 2026-11-25 in the junk box window; the sound processing window replied received and wrapped up within two minutes. Recap: the top of `for-noel/2026-11-24-night-status.md` in JJFlex-private. Cross-surface sweep: `for-claude/2026-11-25-seal-sweep.md`.*

**Main (62 commits since the last seal; main equals origin at `607aca13`, pushed 2026-11-24 morning):**
- 2026-11-23: CLAUDE.md seal step 3b points freshness at the new weekly dependency and build tools sweep (#867, ruled that morning: every stable release, its changelog delta read first; `dcb293b9`); the .NET SDK pinned to 10 with `global.json` (#1267, `eb06a299`); junk box batches 19 and 20 merged (`cda5e586`).
- 2026-11-24 morning: batches 21 to 24 and 26 (`028884cc`); #906 and batch 27, the hidden-desktop test runner `tools/deskrun` (`a5bf73f4`); the SmartLink connection tiers (`df7cd288`); #1244, a cancelled SmartLink sign-in says "Login cancelled" (`607aca13`). Each with Noel's approved words; the register closed what each fixed.

**Junk box (unmerged, each ready for or past its checks):**
- **Batch 25** (`#1244` redo on the tiers trial) merged as #1244; its branch keeps five local commits.
- **Batch 28** (`junkbox/2026-11-24-batch-28` at `1d48f46e`): the callsign check becomes one computer-wide switch on Settings, License, **off by default** (#1306, Noel's rulings of 2026-11-24); a refusal offers a turn-off button; a startup reminder with "Don't show this again"; dead code (#1307). Five repair rounds, each found by Codex or the harness walk: Settings writing the old value back (twice), the reminder on the very first launch, the arrival said twice after the reminder, and silence at verbosity Off. Final: Codex MERGE AFTER CHECKS, harness PASS at Off, Terse and Chatty. **The held nightly waits on this batch and Noel's sheet** (J1). One edge judged below the bar, filed low (#1329, J9).
- **Batch 29** (`junkbox/2026-11-24-batch-29` at `7e5b7f91`): seven fixes (#1292, #1221, #1291, #901, #564, #1298, #990); #1297 diagnosed as a harness misreading. One repair round; all MERGE AFTER CHECKS; harness PASS. The walk showed #901 was common: every Disconnect then Connect left a second push-to-talk controller.
- **Batch 30** (`junkbox/2026-11-25-batch-30` at `9abed3e9`): nine low fixes (#1065, #276, #332, #346, #314, #1089, #390, #1017, #1335). All nine Codex MERGE AFTER CHECKS (#1089 also the Opus second checker); harness PASS, never keyed. **Its words pass has not run yet.**
- Sheet for 28 and 29: `for-noel/2026-11-25-junkbox-b28-b29-sheet.md`. Filed tonight: #1329, #1330, #1335 to #1339, #1341; #1339 (Settings does not save speech verbosity with no radio) is high.
- At the merge, add to the windowless filter: `CallsignCheckSettingTests`, `CallsignCheckOffButtonTests`, `NoCallsignReminderTests`, `ReplayedArrivalLandingTests` (batch 28); `PowerOnPttControllerTests`, `DocumentViewsWebView2FolderTests` (batch 29).

**Sprint 49 (sound processing window):** `sprint49/integration` at `41dafef0` (local merge, not pushed, not main) carries JJ Clarity phase 2 (Fable-built, three Codex blockers repaired, re-check MERGE), on top of the compressor and limiter (Track CL) and the transmit sound tracks. The four-walks bench ran with Noel's new watchdog (45-second quiet wait, re-run the interrupted test, ask after three). Filed #1313 to #1328, #1331 to #1334, #1340 (the held-change toggle flaw in six older switches), #1342 to #1344. Two Codex words passes for 281 sentences; Noel's sheet `for-noel/2026-11-25-clarity-compressor-words-sheet.md`.

**Other:** research for #1308 (worldwide licences: no CEPT privilege table exists, no openly licensed worldwide dataset), the Part 97 classes and Novice (#1309), the lockout's mode gap (#1310); the radio watchdog pushes to Noel's phone through ntfy when the 8600 stops answering (2026-11-23, after it sat off for three nights because its supply was switched off at the shack); the RTX 5060's two losses on 2026-11-23 were a pulled power cable; #1263 prepared on `jjf-data` `fix/1263-sync-owned-folders` (one unpushed commit, a dry run at the desk first).

**Seal checks:** no vulnerable packages; memory drift, the one new candidate (`feedback_a_held_change_must_be_seen_by_the_next_toggle`) names symbols that live on `sprint49/track-j2`; Codex instruction tests 5 of 5, prompt check positive, sandbox healthy; register: all 72 entries opened since the last seal targeted and prioritized, 0 of 328 junk box entries unprioritized; MEMORY.md 12.5 KB, at the threshold. No new debug build, so no nightly promote (and the nightly stays held for batch 28). Codex lane H (#1065) wrote its report at 03:11 but its process was still alive at 05:47; left running.

**Next:** Noel's sheets (batches 28 and 29 first, since J1 releases the nightly); batch 30's words pass; the 14 night questions; S2 (the 8600's station RF power left at 10); the merges of 28 to 30; JJ Clarity's harness walk on the real desktop; #1339.

### Rigmeter snapshot — end of 2026-11-25
- Span from 2026-11-22, **main only**: 78 commits, work done +40,490 / -3,799 (net +36,691) across 262 files; repository size change net +36,687. C# +28,506 / -3,079 across 200 files; text data +8,968 (14 files). About 24.8 hours read aloud, 21.5 braille volumes. Unmerged batches 28 to 30 and `sprint49/integration` are not in these numbers.
- Snapshot: `historical\stats\2026-11-24-607aca13.json` on the NAS.

## END-OF-DAY SEAL — 2026-11-22 (COVERS 2026-11-20 11:00 TO 2026-11-22 07:10, MEASURED FROM `e28a01ca`) — BATCHES 16 TO 18 AND 60 METERS ON MAIN; BATCHES 19 AND 20 BUILT AND CHECKED; SPRINT 49 TRACKS Q PHASE B AND P PHASE 2 ON INTEGRATION; THE TENTH NIGHT MODE

*2026-11-20 afternoon and 2026-11-21 ran as working days with no seal between them; night mode ran from 02:39 on 2026-11-22. Noel said "morning" at 07:07 in the junk box window; the sound processing window replied received and wrapped up by 07:10. Both of last night's windows had moved to new sessions by morning. Recap: the top of `for-noel/2026-11-22-night-status.md` in JJFlex-private.*

**Main (40 commits since the last seal; main equals origin at `1f8dd703`, pushed 2026-11-21 morning):**
- Junk box batches 16 to 18 merged (`d4222749`) and the 60 meter table, the FCC's 2026 rule (`2133ee33`), each with Noel's approved words. 15 register tasks closed; #937, #1189, #1198 and #1222 stay open for their unmerged halves. CLAUDE.md: `SliceRecordingLengthLabelsTests` and `UpdateExitCancelledTests` join the windowless filter, and a stale app build fails `OperatorAddSaveFirstTests` (`1f8dd703`).

**Junk box (unmerged, stacked; batch 20 carries 19):**
- **Batch 19** (`junkbox/2026-11-21-batch-19` at `a88aef1c`, eight fixes): an unknown amplifier's stale refusal reason (#1247), the browser sign-in closed during start-up (#1245), the notch Depth box (#1198), isolated runs keeping exports in their own tree (#1066), a capture naming its build (#1057), the operator rename loading twice (#1241), Jim's retired optional-message wiring (#1108), source tests reading whole methods (#604). Codex passed all eight; the harness passed the three no-radio checks. The two radio checks never ran: **the 8600 has not answered on the network for three nights.** Sheet waiting.
- **Batch 20** (`junkbox/2026-11-22-batch-20` at `2788d96c`, nine fixes, night mode): an unreadable or read-only operator file no longer stops every operator loading (#1253), three source tests passing by accident (#1256), the AppData backup taking every folder but the cache and dumps (#728), a Codex settings backup that never takes the sign-in token (#575), the prose tool on a frozen fixture (#390), isolated test runs opening nothing (#1255), and more. Three repair rounds; every fix has passed Codex. Its no-radio harness check is next in the radio queue, on Noel's word. Sheet waiting. **No batch 21, on purpose:** nearly every remaining junk box entry waits on Sprint 49, the tiers, a ruling or the radio.

**Sprint 49 (sound processing window):** `sprint49/integration` at `f0cd949d` (not pushed, not main): Track Q phase B (the audition renders a take through an offline twin of the real transmit chain; three repair rounds) and Track P phase 2 (one receive speed-up for drop-outs, late bursts, clock drift and engine changes; four repair rounds). A new lesson, from P2's flakes: per-stream buffers over 85,000 bytes start background collections that skew zero-allocation tests anywhere in the process; segmented to 64 KB, renders bit-identical. The audition's no-radio walk passed steps 1 to 4 and 6 and found two medium problems (no Play buttons reachable without a radio; Start sometimes cancels its own countdown). Draft briefs, not launched: the transmit sound track (expander, parametric EQ, de-esser; WDSP has none of the three) and the audio-thread trace and speed-test-list tracks.

**Other:** the SmartLink tiers' approved words (`tiers/track-b` at `dd1379de`); a braille trial (`braille/trial`: a stand-in Home line, an NVDA app module and a draft JAWS script, with a README for Noel's four steps); x86 is to be dropped after Sprint 49 merges (#1260, ruled 2026-11-21); the dependency report (#867: the shipped .NET is four security releases behind, and libopus needs a runtime nothing ships, #1266) and the release infrastructure inventory (#1261: the R2 data sync would erase published updates, #1263; the updater's helper is never shipped, #1264).

**Seal checks:** no vulnerable packages (32 projects); memory drift, no new entry flagged; Codex instruction tests 5 of 5, prompt check positive, sandbox healthy; register: all 43 entries opened since the last seal targeted and prioritized, 0 unprioritized junk box entries; for-claude archive had nothing old enough to move; NVDA logs archived but held no speech lines (NVDA was not at IO 12). No new debug build since 4.1.16.2859, so no nightly promote.

**Next:** the 22 night questions (S1 to S3 unblock the most, then J11 and J9); the 8600 back on the network; the batch 19 and 20 sheets and batch 20's harness check; Sprint 49's radio walks once the radio answers.

### Rigmeter snapshot — end of 2026-11-22
- Span 2026-11-21 to now, **main only**: 13 commits, work done +5,114 / -898 (net +4,216) across 85 files; C# +4,888 / -828. Repository size change the same, net +4,216. About 3.3 hours read aloud, 2.8 braille volumes.
- Unmerged, measured against main: `sprint49/integration` +129,653 / -2,963 (581 files), batch 20 with 19 under it +13,801 / -910, `tiers/track-b` +12,355 / -754, `braille/trial` +3,676.
- Snapshot: `historical\stats\2026-11-21-1f8dd703.json` on the NAS.

## END-OF-DAY SEAL — 2026-11-20 (COVERS 2026-11-19 05:41 TO 2026-11-20 11:00, MEASURED FROM `7b91eb9d`) — BATCHES 13 TO 15 ON MAIN; BATCHES 16 TO 18 AND 60 METERS BUILT, CHECKED AND BENCHED; THE SMARTLINK TIERS A TO D; THE 3B MAIN WINDOW RULED AND PLANNED; BRAILLE HOME DESIGNED; THE NINTH NIGHT MODE

*2026-11-19 ran as a working day with a nap mode in the afternoon, then night mode from about 20:32. Noel said "morning" at 10:49 in the junk box window; the Audio Processing window replied received and wrapped up (nothing running). The recap is at the top of `for-noel/2026-11-19-night-status.md`; the still-open questions alone are in `for-noel/2026-11-20-open-questions.md`. Claude Code was updated mid-night (about 04:30) so agents could run Fable 5.2.*

**Main (45 commits since the last seal; with this seal, main is 46 ahead of origin):**
- Junk box batches 13 and 14 merged (`c9c17926`) and batch 15 (`ee46fd85`), each with Noel's approved words, heard on the harness. CLAUDE.md: `HeldSpeechLeakTests` joins the windowless filter (`a380ac78`); a new seal step 3c-quater moves week-old for-claude files to the NAS (`1e9e1671`).

**Junk box (unmerged; batch 18 carries 16 and 17 underneath):**
- **Batch 16** (`48af6a2e`): in-app updates close the app so the new version installs (#1204, one repair); the SmartLink sign-in reaches the UI thread through an invoker (#1205); a failed operator save says so plainly (#1195); the ATU switch keeps the operator's choice across a bypass and a connect (#1188); the Ant Tune button's name after every tune end (#1193); the TX band lockout follows XIT (#1194); the notch window's Width and an out-of-range typed notch (#1198, #1189); jjprobe's exit codes (#1067). Benched PASS.
- **Batch 17** (`dde8ad5c`, seven fixes): a failed automatic tune leaves the ATU switch on Automatic and no longer sends the radio a bypass, as SmartSDR does (#1188, Noel's J4); a transmit file stopped mid-play fades out over 10 ms (#1128); every record door's sentence when Back up first is unfinished (#1044); a recording's length in tenths below ten seconds (#1051); the Audio Devices trace names the opening window (#1210); the held-lists helpers moved to one file (#1094). Benched PASS. Sheet `for-noel/2026-11-19-junkbox-b17-sheet.md`.
- **Batch 18** (`d3f0b2f0`): Escape closes the browser sign-in page, and a close during the token exchange cancels it (#1222; the brief had said to ignore Escape there, which breaks the dialog Escape rule; Codex caught it and repair 1 cancels); test runs keep files in their own folder (#937); FlexLib patch 31 keeps the Power Genius XL interlock reason so the tune refusal names the amplifier (#1225). Benched 5 of 5. Sheet `for-noel/2026-11-20-junkbox-b18-sheet.md` (one Escape press for Noel).
- **60 meters** (`junkbox/2026-11-19-sixty-meters` at `7340aa08`, #1172): the table follows the FCC's 2026 rule; on the 8600 the radio allows transmit at all ten new dial points and not at the old 5332.0 USB.
- **MIGRATION.md numbering collides on merge:** main has patch 28, tiers Track A 30, batch 18 and tiers Track B both 31. Renumber at the merge.

**SmartLink connection tiers (#1157; `tiers/track-b` at `22447bd6` carries C and A):** Track A (the tier offer, attempt identity, `QualifiedUdpObservation`, FlexLib patch 30) and Track C (the three-part network diagnostic, its failed-connect probe behind an off switch) checked; Track B (Fable 5.2: per-attempt ownership and cancellation, proof = the open plus qualified UDP on the attempt's own socket, walk on to the next allowed method, teardown between attempts) built, Codex FIX FIRST, repair 1, re-check MERGE AFTER CHECKS; Track D: Codex's 167 word proposals, sheet `for-noel/2026-11-20-tiers-words-sheet.md`. **Before main: Noel's words, then one real SmartLink connect on the 8600 (bench E2).** Open: the TCP-stage cancel is untested; Escape still waits out FlexLib's up-to-5-second client-ip wait; the remote retry ladder repeats a failed-proof leg.

**The main window (#550):** shell probe rounds 2 and 3 (`shell/probe-gate` at `8203bb2d`): a plain Win32 frame owning the menu with the WPF content hosted in it passes under NVDA and JAWS; Noel ruled it at 01:57 (J7), the NVDA add-on to quiet "unavailable". Fable 5.2's build plan: `planning/agile/main-window-3b-plan.md` (questions J9 to J15).

**Braille Home (#347):** Fable 5.2's design `planning/agile/braille-home-design.md`: Home stays one text box with a silent peer; the app publishes a braille view, the NVDA add-on and JAWS script lay it out and post routing back (questions J16 to J25). Noel: fix it first, standards later; the reader capture ships in the add-on and script, off unless switched on.

**Sprint 49 (Audio Processing window):** `sprint49/integration` at `45a90516` (Tracks K3, L2, Q3 and T merged; not pushed, not main); night benches of Premium CW in stereo and the spoken speed test; Codex worded the audition (`for-noel/2026-11-20-audition-words-sheet.md`); briefs drafted for Track P phase 2 and Track Q phase B. New: #1228, #1229, #1232. Noel named the audio processing, waterfall sonification and full braille support as JJ Flexible's three leading features.

**Other:** the Ctrl+F1 inventory (566 entries, #1202) and its style guide; Codex fixed 144 of 146 flagged texts. ATU sounds rendered for Noel (#1223). PGXL and TGXL research (#1224 to #1227). Ner Knob BT filed (#1230); a JAWS scripting skill (#1231). for-claude's old weeks moved to the NAS (W40 to W46).

**Incidents and lessons:** Track B's first report claimed a green run that predated its commit; the dedup test reads tracked files only, so test the committed tip. Its tests also held the production SmartLink client-id slot for about 18 minutes (fixed). Two agents ran each other's same-named script from the shared scratchpad (memory). A firewall prompt from a never-run build folder held the foreground and stopped desktop benches (memory: bench only in allowed folders). Track B died on a login expiry and resumed. Claude told Noel to go to sleep repeatedly after he had said good night (memory strengthened).

**Seal checks:** no vulnerable packages (32 projects); memory drift candidates only (the new ones name untracked JJFlex-private files, committed with this seal); Codex instruction tests 5 of 5, prompt-input positive, no sandbox error file; NVDA logs archived; for-claude W46 to the NAS (157 entries, verified); backups run (memory, Claude state, AppData, dev mirror; private after this entry). Junk box intake: every entry since the last seal has a target; 280 junk box entries, 0 unprioritized. MEMORY.md 12.35 KB (two preference lines moved to the workflow index). No nightly promote: no new build of main. 163 worktrees are left for a cleanup on Noel's word.

**Next:** the 29 open questions; the sheets (b16 and 60 m, b17, b18, audition words, tiers words, Ctrl+F1, ATU sounds); merges of batches 16 to 18 and 60 m on his word; bench E2 before the tiers reach main; briefs for the main window's steps 1 and 2 and braille N1 and J1 shown to him before launch. Pushing main waits on his word.

### Rigmeter snapshot — end of 2026-11-20

- `rigmeter from 2026-11-19` on main: 39 commits; work done +4,353 / -460 (net +3,893), 4,183 of it C#; repository size change +3,894 across 68 files.
- All branches since the last seal (git, no merges, `third_party` excluded): 116 commits, +49,135 / -4,075. Branch work is most of the night, and rigmeter's main-only count does not see it.
- Snapshot: NAS `historical/stats/2026-11-19-1e9e1671.json`.

## END-OF-DAY SEAL — 2026-11-19 (COVERS 2026-11-12 07:58 TO 2026-11-19 05:40, MEASURED FROM `3911d53c`) — BATCH 12 ON MAIN; JUNK BOX BATCHES 13, 14 AND 15 BUILT, CHECKED AND BENCHED; THE RECEIVE-AUDIO TRACK ON SPRINT 49'S INTEGRATION; THE EIGHTH NIGHT MODE

*Two working days in that span: 11-13 to 11-17 are empty (Noel's second eye surgery on 11-16). 2026-11-18 ran as night mode by day from 10:30 at Noel's word, then night mode from 21:16; Noel said "morning" at 05:25 in the junk box window; the Audio Processing window replied received and wrapped up (its Track N2 repair 2 agent still running, local only). The cross-surface sweep is `JJFlex-private/planning/for-claude/2026-11-19-seal-sweep.md`; the morning recap is at the top of `for-noel/2026-11-18-night-status.md`.*

**Main (23 commits since the last seal; 15 unpushed: batch 12 and one CLAUDE.md filter line):**
- Junk box batch 12 merged at Noel's word 2026-11-18 09:34 (`b3ed488a`): the tune key's own carrier and its words (#1127), #1106, #1113, #1068. CLAUDE.md's filter gained `CategoryListWholeNameTests` and `TuneKeyCarrierTests` (`6b0ec0dc`).

**Junk box (unmerged, stacked, each waiting on Noel's sheet and merge word; `junkbox/2026-11-19-batch-15` at `b53bf3d1` carries all three):**
- **Batch 13** (`d71f6082`): #567, #1105, #1086's rest, #1139 with #1095, #1079; Codex clean, benched, words done. Sheet `for-noel/2026-11-18-junkbox-b13-your-sheet.md`.
- **Batch 14** (`0927d31f`, 8 fixes, six repair rounds, four benches into the dummy load): the ATU switch turns back on (#1136); Ctrl+T and the Ant Tune button one rule, a stop never refused, a held key never re-keys, a queued tuner start revoked on a stop (#1141, #1144); a Home field's name after a dialog (#1013); moving a tracking notch (#773); test statics (#1160); 60 m lockout units (#1171); Filter menu names and native preset check (#960). Radios.Tests 9,187, windowless 1,311. Two rare races filed low under the everyday-use bar rather than repaired (#1191, #1192; a repair round 7 was sent and called back). **JAWS limit:** a held Ctrl+Shift+T stops its carrier at the first JAWS pair. Sheet `for-noel/2026-11-19-junkbox-b14-your-sheet.md`.
- **Batch 15** (5 fixes; the pool was exhausted without rulings): the TX band lockout judges the transmit slice on a split (#1173); one has-an-ATU source (#1164); the manual settle off the caller's thread (#1163); the ATU note and timer on disconnect (#1183); a failed operator rename keeps the old entry (#1175). Codex clean, benched. On top of batch 14: Radios.Tests 9,217, windowless 1,316. Sheet `for-noel/2026-11-19-junkbox-b15-your-sheet.md`.
- **When they merge:** CLAUDE.md's filter gains batch 13's `HeldSpeechLeakTests` (the builders found no other new class).

**Receive-audio track (#1156, #1155, #1145):** built on `rxaudio/2026-11-18`, four Codex checks clean, benched (the receive thread fell from 93.2% to 8.6% of a core), MERGED into `sprint49/integration` at 23:44 (`93f2a94e`) at Noel's 21:36 word with the Audio Processing window's agreement. #1155's premise was false (gaps were spliced, not doubled). Sheet `for-noel/2026-11-18-rxaudio-your-sheet.md`.

**Sprint 49 (Audio Processing window):** integration at `f3beb60b` (rxaudio, then Tracks N and K), verified, walked on the radio; H2's join paused for Noel's call (main has newer unkey code than the sprint base). The WDSP helper's `sprint49/track-k` is unmerged and unpushed.

**Decisions and research:** #1140 ruled no change (tuning outside the license stays allowed); #1136 ruled (on automatic, off bypassed); #1157 ruled build what the tiers promise, plan `planning/agile/ladder-qsy-elmer.md` revised after Codex (13 decisions); #694's design `planning/design/pc-audio-while-disconnected-694.md` (J40, revised after Codex). Found: the FCC's 2026 change to 60 m (#1172), the band lockout's hertz units bug (#1171, fixed), the doubled title is the ElementHost taking focus (#550, J7). Closure sweep: 9 closed, 18 retargeted. Questions J5 to J8 and Audio Processing's H1, V1-V7, S18, W1, X1-X12 open.

**Incidents and lessons:** the batch 13 bench was missed for hours under day night mode (memory: never pause in night mode); batch 14's builder waited two hours on a background notice (memory: foreground); four Codex re-checks blocked on a `git checkout` request (memory); a Codex probe put an "Exception" box on the live desktop about 04:50 (memory: no probe may reach UI); a register number collision between windows (renumbered #1177, #1178).

**Seal checks:** no vulnerable packages (32 projects); memory drift candidates only; Codex instruction tests 5 of 5, prompt-input positive, no sandbox error file; NVDA logs archived; backups run (memory, Claude state, AppData; private and dev mirror after this entry). MEMORY.md 12.4 KB, over the 12 KB threshold, with no stamped entry left to archive. Rigmeter `from 2026-11-12` on main: 42 commits, +4,892/-618 work done (net +4,274), 4,367 of it C#; branch work is not counted.

**Next:** Noel's three junk box sheets (batch 14 first), the receive-audio sheet, J5 to J8, the two plans, H1. Pushing main waits on his word.

## END-OF-DAY SEAL — 2026-11-12 (COVERS 2026-11-11 05:00 TO 2026-11-12 07:50, MEASURED FROM `78956e9f`) — JUNK BOX BATCHES 4 TO 9 AND #1058 ON MAIN, THEN THE SEVENTH NIGHT MODE: BATCHES 10 AND 11 BENCHED AND READY, WORDS, HELP AND TOOLS BRANCHES READY, SPRINT 49 NOISE ROUNDS E2 TO E4 ON INTEGRATION, FREIGHT FATE WORKTREES ARCHIVED

*Covers the 2026-11-11 day session (merges at Noel's word from 19:30) and night mode from 20:55. Noel said "Morning" at 07:40 in the junk box window; the Audio Processing window wrapped up at 07:41 (the other listed sessions were offline). Noel leaves for an eye doctor appointment this morning. The nightly promote (step 1) was SKIPPED: no debug build was produced (the newest on the NAS is 4.1.16.2859, 2026-11-02), and the night's work is on unmerged branches.*

**Main (102 commits since the last seal, 11 first-parent, all unpushed; +16,765/-1,253 across 218 files; main is 224 ahead of origin):**
- At Noel's word: Check your audio's #1058 (`72bfd3eb`), then junk box batches 4, 6, 7, 5, 8 and 9 (`dcb37a06` to `bc9e0788`), each built and tested; all six contained. On `bc9e0788`: Radios.Tests 8,954 of 8,954, the windowless filter 1,153 of 1,153 (99 classes).
- **The machine blue-screened at 20:22** (a graphics driver timeout) about a minute into a filtered WPF run on batch 5's merge; nothing was lost and the run passed on retry.
- CLAUDE.md: fifteen filter classes (`62eb8e8c`, `a47a100e`); step 3's private-backup instructions (#872) and AGENTS.md's #603 sentence (`b21bb188`); both slice counts read 0 over SmartLink, by FlexLib's source (`a2e574e6`).

**Junk box (night mode), all unmerged and ready on Noel's word, in this order:**
1. `junkbox/2026-11-11-words-b567` (`10d50aab`): Codex's words for batches 5 to 7, eighteen sentences checked word for word, plus thirteen missing changelog lines.
2. `junkbox/2026-11-11-batch-10` (`7e9f1222`, 21 commits): the step window asks before dropping edits, Enter in an empty box presses OK, Settings' category names, "don't show again" per operator, five repairs and the Alt+D rider. Nine Codex checks, an Opus second check of the held push-to-talk latch (#1089), one repair round (nine repairs, among them an operator switch mid-transmission stretching the time limit, the license read from a different file from the one Settings saves, and three save failures that said "saved"), Codex's 48 words applied. **Benched on the 8600** (00:18 to 01:00, dummy load, 0 W): everything reached passed; **#947 closed** (5 of 5). The unclassified-count line against branch 1 resolves to 3037.
3. `junkbox/2026-11-12-batch-11` (`ff0358e1`, stacked on batch 10): #1086 (`AtomicFile`, fourteen stores), #1107, #1120, #898 (first commit kept, the second reverted after the Opus checker's case), #327 (the tuner latch follows the carrier in manual tuner type), #1125. Codex passed all six; repair round 1; Codex's 8 words applied. **Benched** (04:44 to 04:51): two tune carriers into the dummy load at tune power 0, SWR 1.01; #898 not benched (no harness route to a file send). Radios 9,054, windowless WPF 1,219.
4. `help/junkbox-1111` (`8364f804`): fifteen help pages for batches 4 to 9, written by Codex, facts checked against the code.
5. `junkbox/2026-11-12-tools` (`9ac53781`): eleven scripts used `Write-Error` under `Stop`, so every failure exited 1 and the seal could not tell "NAS offline" from anything else; now `[Console]::Error.WriteLine` and their own codes, guarded by `ScriptErrorExitCodeTests` (#1092); #1091 tool docs; the nightly publish reads the backups' exit codes.
- After batches 10 and 11 merge, the filter gains `EscapeKillHeldKeyTests`, `StepListCloseAskTests`, `OperatorSwitchKeepsLimitsTests`, `FirmwareUnreportedTests` and `RadioComboBoxNameTests`.
- **Rule broken, about 03:50:** an Opus second checker built the JJFlexWpf.Tests filter in a shell step; it came out empty and the project ran unfiltered once. DeskGuard appears to have refused (every failure printed was the refusal's shape, under 1 ms); nobody can prove no window or sound reached the desk. The agent reported it. Every brief template now says the filter is pasted literally; `feedback_windowless_filter_must_be_literal.md`.
- Integration pass over merged main: no duplication across the six batches meets the bar; three items filed (#1097 to #1099).
- Questions J1 to J4 (a new operator starts with nothing silenced; six Settings categories' shorter on-screen words; the disconnect question's "don't ask again" per operator; what Ctrl+T says in manual tuner type). Noel's sheet: `for-noel/2026-11-12-junkbox-your-hands.md`.

**Audio Processing (Sprint 49, `sprint49/integration` at `9e942d71`, not main):** the Track E follow-up (`72604cce`), e3 (`99f612b4`) and e4 (`9e942d71`) merged, each after Codex MERGE and harness listens (ten in all, receive only, never keyed). Post-merge on `9e942d71`: Radios.Tests 6,540 of 6,540, filtered WPF 1,231 of 1,231. Track H (transmit noise reduction) brief drafted with a clean reading; S1 to S12 for Noel; two sets of Codex wording drafts unread. **Main and Sprint 49 now conflict in ten places**; the two semantic ones are written in `planning/agile/sprint49-merge-notes.md`. Bench note saved: on the bench identity the 8600 stores 100 W for 30 m and 60 m.

**Freight Fate:** the sixteen `ff-*` worktrees and `ff-sounds-backup` archived to `\\nas.macaw-jazz.ts.net\jjflex\historical\dev-archive\freight-fate-worktrees-2026-11-12\` (17 zips, about 2.3 GB, regenerable caches left out). Every zip's file count equals its source's; ff-audio and ff-radio were extracted in full and compared byte for byte, uncommitted files included (empty folders are not stored). An `INDEX.md` there names each folder's branch and tip. Then `git worktree remove` on all sixteen (ff-audio and ff-radio with `--force`, their uncommitted files archived). All 39 branches kept; `C:\dev\Freight-Fate` and `ff-sounds-backup` stay..

**Seal checks:**
- Step 1 nightly promote: SKIPPED (above).
- No dependency advisories.
- Memory drift: 99 path candidates (44 not in history entries), 59 symbols. Tonight's four new flags are all relative `for-claude/...` paths or branch-only symbols; the files exist.
- Codex instruction tests 5 of 5; Codex loads AGENTS.md; no sandbox setup error.
- NVDA logs archived as `2026-11-12-*` (4,379 Speaking lines).
- Backups, each exit 0: memory (10 of 10 projects), Claude state (1,107 MB from 4,053 MB raw, 3,680 files), AppData (34 files), the dev mirror (51.3 GB, robocopy 3; it overlapped the Freight Fate worktree removal, so this mirror may hold part of those folders, which the NAS archive covers), and private docs after the AAR.
- Codex evaluation log: every junk box run tonight logged; Codex usage was 13% of the week at 02:39.

**Junk box intake (3c-ter):** 76 entries carry an opening date of 2026-11-11 or 11-12 (#1060 to #1135; the first few were in the last seal; 73 still open); every open one targeted, every junk box one prioritized. Closed tonight: #947, #680, #709, plus 26 at the merges. #704 and #1026 lowered, #1008 retargeted to a bench item. Regenerated: 595 open, 288 in the junk box, 0 unprioritized.

**Memory written:** `feedback_windowless_filter_must_be_literal.md`, `project_harness_ctrl_esc_and_modal_invoke.md` (Ctrl+Esc belongs to Windows; drive Jim's WinForms dialogs by keys, never a UIA Invoke); by Audio Processing, `feedback_never_move_a_radio_write_to_fix_speech.md`, `project_transmit_nr_bench_recipe.md`, `project_flex_transmit_settings_are_per_gui_client.md` and others.

**Cross-surface:** 115 commits on all refs since the last seal. Freight Fate still holds 16 unpushed commits on its main checkout's branches, plus 10 on `sound/ring-rebuild-2` and one each on two others, kept in the branches (Noel's call); Civ VI Access none; rigmeter 13 local commits (no remote).

**Waiting on Noel:**
- The push, after the tester-name grep.
- The five merges above, in order; then the five filter classes in CLAUDE.md, the batch closes, and batch 10's help pass (#826).
- J1 to J4, S1 to S12, the hands sheet, the Windows Firewall prompt on the desktop.

### Rigmeter snapshot — end of 2026-11-12

Main, `rigmeter from 2026-11-11`: 59 commits; work done +16,485/-1,833 (net +14,652) across 207 files; C# +15,796/-1,664 in 170 files. Measured from the last seal's commit, main is +16,765/-1,253 across 218 files.

Not counted on main: words b567 (+143/-89), batch 11 with batch 10 under it (+4,957/-457; batch 10 alone +3,311/-365), help (+202/-87), tools (+216/-54), `sprint49/integration` (132 commits, +71,422/-1,870 over its merge base with main).

Snapshot `historical\stats\2026-11-11-a2e574e6.json`.

## END-OF-DAY SEAL — 2026-11-11 (COVERS 2026-11-10 06:03 TO 2026-11-11 05:00, MEASURED FROM `042f7578`) — BATCH 3 AND #913 ON MAIN, 96 GB AND THE WORKER CAP LIFTED, THEN THE SIXTH NIGHT MODE: JUNK BOX BATCH 6 CLEAN WITH A MEMORIES DATA FIX, BATCH 7 NEARLY BUILT, A WINDOWS UPDATE RESTART

*Covers the 2026-11-10 day session, a nap from 16:44 that ran into the night (so it ended as night mode), and the restart. Noel said "Morning" at 04:53 in the junk box window; all three windows (junk box, Check your audio, sound processing) wrapped up by 04:55. **Windows Update restarted the machine at 03:30** (KB5132061; two more short restarts at 03:32 and 03:33, back at 03:34): it stopped only the junk box's batch 7 builder, which was resumed. No build was published; the nightly promote (step 1) was SKIPPED, since no debug build was produced and everything new is on unmerged branches.*

**Main (33 commits since the last seal, 6 first-parent, all unpushed; +3,709/-210 across 99 files):**
- At Noel's word, junk box batch 3 merged with its words (`1dbc9e8c`, `7b086ba5`, `17b894d9`), and Check your audio's #913 and #1040 (`464d4e7c`); the merge filter grew by six classes (`4df531b1`).
- **The ms-02 went from 32 GB to 96 GB.** Noel ruled 16:44 that the `-m:4` worker cap and the two-at-a-time limit are lifted; build servers stay off (`3d30ad38`, CLAUDE.md and AGENTS.md).

**Junk box:**
- **Batch 5** (`junkbox/2026-11-10-batch`, `b9113051`, on top of batch 4) is clean at the code-check level after three repair rounds on #398. Its harness waits on the 8600; it merges after batch 4, which waits on J7.
- **Batch 6** (`junkbox/2026-11-11-batch`, `7b3d9515`, 14 commits, +1,555/-50): #1055, #996 (seven dialogs keep their Loaded focus; only Memories and the key listing are live), #164 first half (FlexLib patch 28), #691 items 1 and 7, #601/#701, #869, #636, #930; #718 measured only. Codex passed all eight; an Opus second check passed #996. Two repair rounds:
  - Round one: the key listing (every JJ key layer's H list) and Memories land on the selected row, per Noel's 2026-11-09 ruling on #1018 item 3, which moved here from Sprint 49 by agreement.
  - Round two: **#1062, found by the integration pass, pre-existing:** after Delete in Memories the details kept the deleted memory's values, and tabbing through wrote them into another memory, silently. Now the details always follow the selection and a field writes only when changed. Codex re-check passed.
  - My own runs match: Radios 8,767 of 8,767, the windowless filter 1,049 of 1,049 (87 classes). The no-radio harness passed every step it could reach (Ctrl+J, H lands on "1 of 37"; Tab, Shift+Tab, a letter, Enter, Escape). Reading for Noel: `for-noel/2026-11-11-reading-junkbox-2026-11-11-batch-6-report.md`.
- **Batch 7** (`junkbox/2026-11-11-batch-2`, 8 commits so far, +2,000/-86): #210 (the test tone without a microphone, tone only), #595, #323, #1061, #603, #989 with #1063, #429, #59, #629 (trivial half). Its second reading caught a false premise: **#474's "dead" CW monitor code compiles** (`#define CWMonitor` at the top of `FlexBase.cs`) and is the live typed-CW sidetone; dropped and corrected on #474. The builder was resumed after the restart.

**Check your audio:** #1058 (the stray "Mic Gain 39") fixed on `checkaudio/1058-speech-reset` (`1ce59a54`); merge before or with batch 6. #1049 research: NVDA's late cancel lands on our next sentence every time we interrupt with nothing playing (100 of 100). #1042: JAWS reads most of the app's windows twice on opening. #1041 waits on the 8600, which has been off the network since 2026-11-10 17:43.

**Sound processing (Sprint 49):** Track S rounds 5 to 7 merged into `sprint49/integration` (`8d374562`, Codex MERGE on its eighth check). The SSB tuner's second press is right within 10 Hz 97% of the time on real recordings (the earlier cause was wrong; the tuner's own 250 Hz band edge). The first KiwiSDR noise harvest worked (19 minutes, 5 receivers); a kiwiclient redirect loop hammered one proxy for about two minutes before it was stopped.

**Seal checks:**
- Step 1 nightly promote: SKIPPED (above).
- No dependency advisories.
- Memory drift: 95 path candidates (40 not in history entries) and the symbol list; tonight's new entries flag only Sprint 49 branch symbols and the JAWS script.
- Codex instruction tests 5 of 5; Codex loads AGENTS.md; the sandbox is healthy.
- NVDA logs archived as `2026-11-11-*`, but both are from after the restart (0 Speaking lines); **the night's IO-level log was recycled by the restart and is lost.** The harness report quotes what it needed.
- **MEMORY.md trimmed from 18.1 KB to 12.5 KB** (Noel asked): Current State rewritten, Always-applies condensed, every link kept (link sets compared equal). The archive sweep moved nothing (eight stamped entries were already in closed history; three carry partial banners on live entries).
- Backups: memory, Claude state (1,067 MB), AppData, the dev mirror, and private docs after the AAR.
- Codex evaluation log: every junk box run tonight logged (eleven runs); the other windows logged their own.

**Junk box intake (3c-ter):** 12 entries opened since the last seal (#1052 to #1063); every one targeted and prioritized. **Eleven closed** as built on main: #698, #744, #760, #656, #658, #655, #763, #408, #506 (found by batch 7's pick, commits checked) and #913, #1040 (merged 2026-11-10). Regenerated: 553 open, 264 in the junk box, 0 unprioritized.

**Memory written:** by the junk box window, `project_ms02_has_96gb_from_2026_11_10.md` and corrections to the build-server, worker-cap and register-escape entries (the register is CRLF now, not LF). By the other windows: `project_kiwisdr_client_facts.md`, `project_trace_lines_before_boot_log_are_lost.md`, the CORRECTED banner on `project_ssb_tuner_slips_on_real_audio.md`, and additions to the NVDA cancel, JAWS and bench-launch entries.

**Cross-surface:** 57 commits on all refs since the last seal (none with the Codex trailer). JJFlex-private: 34 commits by the windows, plus this seal's. Freight Fate still holds 16 unpushed commits (Noel's call); Civ VI Access none; rigmeter 13 local commits (no remote).

**Waiting on Noel:**
- The push (main is 121 commits ahead of origin, plus this seal), after the tester-name grep.
- Merging `checkaudio/1058-speech-reset`, then batch 6 (its sheet and the 8600 harness first).
- J7 (restarting batch 4's checks), J8 to J13, S1 to S4, C5, C6, and the night's S8 to S12.
- The 8600 back on the network.

### Rigmeter snapshot — end of 2026-11-11

Main, `rigmeter from 2026-11-10`: 11 commits; work done +3,179/-406 (net +2,773) across 99 files; C# +2,933/-361 in 56 files. Measured from the last seal's commit, main is +3,709/-210 across 99 files.

Not counted on main: batch 5 (+3,674/-262 over its base), batch 6 (+1,555/-50), batch 7 so far (+2,000/-86), #1058 (+49), Track S rounds 5 to 7 (5 commits on `sprint49/track-s`).

Snapshot `historical\stats\2026-11-10-3d30ad38.json`.

## END-OF-DAY SEAL — 2026-11-10 (COVERS 2026-11-09 06:26 TO 2026-11-10 06:00, MEASURED FROM `44d85de8`) — THREE MERGES AND #999 ON MAIN, THE WORKER CAP, THEN THE FIFTH NIGHT MODE: JUNK BOX BATCH 3 READY, BATCH 4 BUILT AND REPAIRED TWICE, A MEMORY STOP

*Covers the 2026-11-09 day session, nap mode (16:44 to 21:01) and the fifth night mode (21:01 to 05:55). Noel said "Morning" at 05:55 in the junk box window, which woke the other two; both replied wrapped up by 05:56. Three windows: junk box, Check your audio, sound processing. No build was published. The nightly promote (step 1) was SKIPPED: no debug build was produced, and everything new tonight is on unmerged branches.*

**Main (87 commits since the last seal, 8 on the first-parent line, all unpushed; +14,196/-809 across 188 files):**
- At Noel's word, the three stacked junk box batches merged at 06:37 (`bf67a655`, `c8e62191`, `757b7e7e`), and CLAUDE.md's merge filter grew by thirteen windowless classes (`a387817a`).
- #999, the radio's slice recordings (`e55aabac`), and its follow-up (`2826f645`: a waiting overwrite choice keeps its radio, the warning's opening line is said once, Escape and Cancel close it with nothing said). The filter now names seventy-eight classes (`45378515`).
- **Ruled by Noel 2026-11-09 21:12, in CLAUDE.md and AGENTS.md (`f1d3cc87`):** agent, Codex and bench builds add `-m:4`.

**Junk box:**
- **Batch 3** (`junkbox/2026-11-09-batch-3`, `fb4da9bb`, 14 commits, +2,699/-129) is ready for Noel's word to merge.
  - Every check passed: Codex-clean on all eight fixes after two repair rounds; the harness on the 8600 passed (six of six, plus the #897 check); the integration pass found nothing that blocks (six follow-ups filed as #1043).
  - It merges cleanly with main and with Check your audio's #913 branch, and that combination's tests are green (Radios 8,758 of 8,758).
  - Codex wrote its help and changelog words (`5426af1f` on `docs/junkbox-1109b3-words`). Four changelog fragments also exist on `docs/junkbox-1109-words`, so they must be joined at merge.
- **Batch 4** (`junkbox/2026-11-09-batch-4`, `9d414e70`, 26 commits, +5,473/-438) was built from the night's rulings: #517, #1026, #335, #1022, #346, #703 and #405.
  - Clean: #1026, #335 and #1022 on the first Codex check, and #703 after one repair.
  - #517, #405 and #346 were repaired twice. Their third Codex checks are written and wait on Noel's word.
  - Its 37 sentences are in a reading for Noel (J5). #1020, #879 and #518 were held for his answers (J1 to J4).
- **#913's cause was found by batch 3's harness:** a Play press just after Stop lands as the automatic playback starts, so it stops it. It was handed to Check your audio.

**Check your audio:**
- `checkaudio/913-play-after-stop` (`c1afc7d6`, 10 commits): Play last take after Stop (#913) and the failed-backup sentence (#1040). It passed on the bench two of two and waits on C4.
- A round-2 change to the shared speech delivery was BLOCKED by Codex and reverted. It read a late NVDA cancel as ours, so a transmit notice never heard could count as heard. The wider defect is filed as #1049 (memory `project_nvda_cancel_lands_on_our_next_utterance.md`).
- The countdown stall is explained: NVDA's own focus announcement waits ahead of "4" (#1050, C5; memory `project_nvda_io_log_is_handover_not_speech.md`).
- A JAWS check ran on the harness with nobody at the keyboard (memory `project_jaws_checks_on_the_harness.md`). Under JAWS, the overwrite warning is read twice (#1042).

**Sound processing (Sprint 49):**
- Track S repair rounds 3 and 4 merged into `sprint49/integration` (`3974795b`, `724f984d`), Codex-clean and verified on x64 and x86. Nothing went to main.
- On real off-air LSB (Paderborn, CC BY 4.0), the SSB tuner is 81% within 10 Hz at 3 seconds (memory `project_ssb_tuner_slips_on_real_audio.md`).
- The WDSP blankers are dropped (#1027 closed).
- The Track E follow-up brief is drafted and revised and NOT launched (S8 to S12).

**Memory stop, 00:42:** Claude Code's low-memory guard killed three Codex lanes: two junk box lanes and one Check your audio lane, each building and running full suites at once. None was restarted, as the guard requires. `-m:4` caps one build's workers, not how many builds run together. The windows now stagger heavy runs two at a time by agreement; whether that becomes a rule is Noel's call.

**Seal checks:**
- Step 1 nightly promote: SKIPPED (above).
- No dependency advisories.
- Memory drift: 102 path and 60 symbol candidates. Tonight's new entries flag only branch names, NVDA's upstream source and an AppData file.
- Codex instruction tests 5 of 5; Codex loads AGENTS.md; the sandbox is healthy.
- NVDA logs archived to JJFlex-private as `2026-11-10-*` (1,249 Speaking lines in the live log).
- Backups: memory, Claude state, AppData, the dev mirror, and private docs after the AAR.
- MEMORY.md is 18.1 KB, still over the 12 KB threshold. The trim pass is still owed.
- Codex evaluation log: the stopped batch 4 re-checks were added at this seal. Every other run was already logged by its window.

**Junk box intake (3c-ter):** 28 entries opened since the last seal (#1023 to #1051, #1027 and #1030 since closed). Every one is targeted, and every JUNKBOX one is prioritized. Three (#1028, #1029, #1035) had the bare `**TARGET:**` line again and were fixed. Regenerated: 553 open, 265 in the junk box, 0 unprioritized. Nothing was closed by a merge.

**Memory written:**
- By the junk box window: `project_key_traces_cover_home_only.md` and `project_connect_ownership_tests_compile_source_against_stubs.md`, plus additions to the per-GUI-client and build-server entries.
- By the other windows: `project_application_current_is_null_in_this_app.md`, `project_last_connected_radio_is_the_connection_cache.md`, `project_rtx5060_is_an_external_oculink_gpu.md`, `project_sdr_receive_support_why.md`, `project_wdsp_blankers_useless_after_agc.md`, `project_transmit_nr_bench_recipe.md` and `feedback_cap_workers_and_memory_in_experiment_briefs.md`, as well as the NVDA, JAWS and SSB tuner entries above.

**Cross-surface:**
- 76 commits on all refs since the last seal (5 with the Codex trailer).
- JJFlex-private: 37 commits by the windows, plus this seal's.
- Freight Fate still holds 16 unpushed commits (Noel's call); Civ VI Access none; rigmeter 13 local commits (it has no remote).

**Waiting on Noel:**
- The push (main is 87 commits ahead of origin, plus this seal).
- Merging batch 3 with its words, and C4.
- Restarting batch 4's third checks.
- J1 to J6, C4, C5, S8 to S12 (`for-noel/2026-11-10-night-questions.md`).
- The Full duplex refusal by ear, and #1042 under JAWS.

### Rigmeter snapshot — end of 2026-11-10

Main, `rigmeter from 2026-11-09`: 38 commits; work done +9,424/-909 (net +8,515) across 111 files; C# +9,224/-839 in 84 files. This counts from midnight, so it overlaps the last seal's early-morning merges. Measured from the last seal's commit, main is +14,196/-809 across 188 files.

Not counted on main: batch 3 (+2,699/-129), batch 4 (+5,473/-438), #913 (+872/-55).

Snapshot `historical\stats\2026-11-09-2826f645.json`.

## END-OF-DAY SEAL — 2026-11-09 (COVERS 2026-11-08 07:48 TO 2026-11-09 06:25, MEASURED FROM `ad9791fa`) — THE OPUS-FINDINGS MERGE AND THE BUILD-SERVER RULE, THEN THE FOURTH NIGHT MODE: THREE JUNK BOX BATCHES STACKED AND CHECKED, A WPF EVENT THE TESTS COULD NOT SEE

*Covers the 2026-11-08 day session and nap (07:48 to 19:32) and the fourth night mode (19:32 to 06:10; Noel said "Morning" at 06:10 in the junk box window, which woke the other two; both replied wrapped up). Three windows: junk box, Check your audio, sound processing. No build was published; the nightly promote (step 1) was SKIPPED: no debug build was produced, and everything new tonight is on unmerged branches.*

**Main (35 commits since the last seal, 9 unpushed):** at Noel's word on 2026-11-08, the third 2026-11-07 junk box batch (`e7d8fd32`) and its Opus-findings follow-up (`fc2b1926`: #945 saved meters and send-box choices kept before the first connect, #942 modes said in words in the status key and connect briefing), each with full Radios.Tests and the windowless WPF filter green; CLAUDE.md's merge filter grew to sixty-two classes (`8a1dba00`, `1c5d3ac6`). **Ruled 2026-11-08 ~11:48 and written into CLAUDE.md and AGENTS.md (`3267ca10`): agents, Codex and benches build with `--disable-build-servers -nodeReuse:false`.** A second memory stop at 17:28 showed the limit that does not fix: concurrency (four Codex lanes plus two Opus checkers, about 115 dotnet processes); from then on, at most two build lanes per window.

**Checker practice, ruled 2026-11-08 12:32 to 13:37:** an Opus checker was run beside Codex on the same fixes once, as an experiment (`for-claude/2026-11-08-checker-comparison-opus-vs-codex.md`); the standing rule is now selective: Codex checks every fix, and a second independent checker is added only where a miss is expensive (transmit safety, someone else's radio).

**Junk box, three batches stacked and waiting for Noel's word to merge, in this order:**
- `junkbox/2026-11-08-batch` (`93b9855e`, 16 commits, +2,153/-120): the firmware warning, PA temperature in keyed checks, the push-to-talk watchdog, the Home lock while another station transmits, the radio list keeping a gone radio, and five more. Codex-clean after one repair; Opus second checks of #704 and #911 clean; harness passed. The radio list's cable and power cases (#1008) need Noel's hands. Found by the #704 check: a HELD push to talk has no time limit (#1020, question J1).
- `junkbox/2026-11-09-batch` (`62b37df0`, 16 commits, +3,322/-438): Ctrl and Shift with Up and Down tune on the slice row (no default keys yet), plain arrows tune on Slice and Slice operations, no callsign no transmit (#335, every keying JJ Flexible starts), the account Radio Associations names, a new radio closing Home's groups, the connect's two waits side by side, one owner for the radio object, the Workshop's Reset confirming. Codex-clean after one repair round; Codex wrote the help correction (seven pages, `62b37df0`, the night's only Codex-trailer commit besides #999's words); harness all pass (the different-radio half of #895 not run: it needs a tester's radio).
- `junkbox/2026-11-09-batch-2` (`faeb0820`, 22 commits, +3,431/-218): the 60 m band notice on steps, the transmitter check reading dBm as watts (Codex and an Opus second check clean; harness at 0 W and 5 W into the dummy load), one refusal sentence per refused press across seven guarded writes, a held key saying the other-station refusal once, status lines read by their text, Cancel and default buttons no longer handing the screen reader a control character, the dialog notice once per split, a value field's stale value between digits, the Status window's preset line off the dial. Three repair rounds. **The access key fix passed unit tests and two Codex checks and did nothing in the running app:** WPF's Loaded broadcast never reaches a plain button that has only a class handler, and every check had raised Loaded by hand; repair two (each dialog's own Loaded walks its tree) passed the harness; repair three (keep a button's own underlined letter) failed in the app because WPF reports a button's registered keys in an order that varies by launch, and was reverted at Noel's go (`faeb0820`). Today no button reports a control character, and a Cancel or default button with its own letter no longer announces it (question J13).

**Measured, not built:** the held-tuning write flood (#264, #199): nine held keys over SmartLink and LAN all landed exactly, so a latest-wins write slot now only saves load; the radio's write queue must stay first in, first out. SmartLink looped back inside the house, so a truly remote link is unmeasured.

**Bench safety, twice:** a non-GUI client's reading of transmit and tune power can differ from the app's own (per-GUI-client view), in either direction and by one change. Read power in the APP's view before keying (memory `project_flex_transmit_settings_are_per_gui_client.md`, `junkbox-harness/BENCH-GUI-IDENTITY.md`). The 8600 did not come back from one `radio reboot` on 2026-11-08 (memory `project_8600_reboot_did_not_return.md`, #1007): no unattended reboots.

**Sound processing (Sprint 49):** Track R's trial merge onto a copy of the sprint branch is green (Radios 6,494, the filtered tests 1,075 on 64 and 32 bit) and waits on S1; the noise bench tool compiles again (#1016, its own branch); the noise floor design draft and the Track S build brief (#1019) wait on S2 to S4 and S7; ham RNNoise training researched; Windows does not see the NVIDIA card (needs hands).

**Check your audio, #999:** Codex wrote the slice recording words, the save-playback help and the changelog (`23360dc2`, Noel's ruling 2026-11-08 16:35); the Codex check of round 3 and the trial merge into main wait on C1.

**Rulings and new entries from this morning (06:15 to 06:21), all queued, none built:** #1024 Radio Setup's opening line becomes "These steps help you set your radio up so that it can be reached through the network from anywhere."; #1025 DIGU and DIGL are said "Digital USB" and "Digital LSB" (replacing his "Digital upper"/"Digital lower" of 2026-11-07); #1026 "Change nothing is on for this radio" cannot be parsed by ear (high; Codex proposes wordings across the nine sentences, Noel picks); #95 and #659 the registration and firmware bench test, registration first, before release at the latest.

**Seal checks:**
- Step 1 nightly promote: SKIPPED (above).
- No dependency advisories.
- Memory drift: the two entries written tonight flag only symbols that live on the unmerged batch branch or inside WPF's own source; the standing set otherwise (98 path, 59 symbol candidates).
- Codex instruction tests 5 of 5; Codex loads AGENTS.md; sandbox healthy.
- NVDA logs archived to JJFlex-private as `2026-11-09-*` (41.7 MB, 33,727 Speaking lines; the old log is empty).
- Backups: memory, Claude state, the dev mirror, AppData, private docs after the AAR.
- MEMORY.md 18.1 KB, still over the 12 KB threshold; nothing new to archive. The trim pass is still owed.
- Codex evaluation log: every junk box Codex run tonight logged (first checks about 1.71 million tokens, re-checks about 0.97 million, third and fourth checks about 0.53 million).

**Junk box intake (3c-ter):** 20 entries opened since the last seal (#1007 to #1026); every one targeted, every JUNKBOX one prioritized. Found at this seal: seven entries written tonight had a bare `**TARGET:**` line, which the summary script does not read (it needs `> **TARGET:**`), so they were missing from the junk box view; fixed. Regenerated: 542 open, 261 in the junk box, 0 unprioritized. Nothing closed (no batch merged).

**Memory written:** `project_wpf_loaded_class_handler_and_access_keys.md`, `project_speech_arbiter_salvage_and_retire_latest.md`, `feedback_scope_shared_file_edits_to_own_section.md`, and additions to the keying authorization and per-GUI-client entries.

**Cross-surface:** 89 commits on all refs since the last seal: main 35, the three junk box batches 16, 32 and 54 (counted from main), #999 4, Sprint 49 Track R 5, its trial merge 7, the noise bench fix 1. JJFlex-private: 79 commits by the day windows, plus this seal's. Freight Fate still holds 16 unpushed commits (Noel's call); Civ VI Access none.

**Waiting on Noel:** the push (main is 9 commits ahead of origin, plus this seal); the three junk box merges, in order, with their wording sheets; J1 to J13, S1 to S7, C1 (`for-noel/2026-11-09-night-questions.md`); the radio list's cable and power test (#1008); the graphics card.

### Rigmeter snapshot — end of 2026-11-09

Main, `rigmeter from 2026-11-08`: 23 commits; work done +18,252/-1,057 (net +17,195) across 149 files; size change net +17,202; C# +17,900/-972 in 132 files. Everything from tonight is on the three batch branches (+8,906/-776 between them), which main's figures do not count. Snapshot `historical\stats\2026-11-08-1c5d3ac6.json`.

## END-OF-DAY SEAL — 2026-11-08 (COVERS 2026-11-07 07:16 TO 2026-11-08 07:39, MEASURED FROM `788b59fc`) — FOUR JUNK BOX BATCHES AND TAKES ON MAIN, THE THIRD NIGHT MODE: TRACK E CODEX-CLEAN INTO INTEGRATION, #999 CODEX-CLEAN, THE 8600 OFF THE LAN, A MEMORY STOP

*Covers the 2026-11-07 day session, nap and evening (07:16 to 21:20) and the third night mode (21:20 to 07:39; Noel said "Morning" at 07:39 in the junk box window, which woke the other two; both replied wrapped up). Three windows: junk box, Check your audio, sound processing. No build was published; the nightly promote (step 1) was SKIPPED by Noel's word, 2026-11-07 10:18 ("I'd wait on the nightly until tomorrow's work"), and because the third junk box batch is built but unverified.*

**Main (13 first-parent commits, 287 commits reachable, +61,079/-2,742 across 448 files, all unpushed):** at Noel's word, the 2026-11-02 batch (`76175a60`, 07:35), the changelog fold (`4e2c846f`, 10:23), the 2026-11-06 batch (`bb677154`), the first and second 2026-11-07 batches (`f3870e8e`, `915c2d6a`), each with full Radios.Tests and the windowless WPF filter green; CLAUDE.md's merge filter grew to fifty-five classes (`6996ddb1`, `2c84062d`, `1ee383af`); the operator's email address left the drop window before its merge (`d18e3c75`, J37). Unified takes (#864) fast-forwarded onto main at 20:19 (`cf2f3dd6`, `372a330b` alignments, `42b0b1c7` Alt+Shift+T and #927 Delete lands on the next take), then two take-backs at Noel's 17:12-17:16 ruling (`eebc7fe7`, `b0424d9b`): Claude-written help and changelog lines for Alt+Shift+T removed; Codex writes them with the Play takes help.

**Noel's ruling, 17:12 to 17:44: Claude never writes help or any public-facing text** (help, website, release notes, READMEs, every NEW changelog bullet); Codex writes, Claude supplies and checks facts, Noel's edit is final. App labels and spoken wording stay with the implementation agent; Ctrl+F1 lines go in as placeholders for Codex (memory `feedback_claude_never_writes_help_text.md`, style guide `agile/help-style-guide.md`). The changelog fold was written by a Fable agent before the ruling; its lines stay, and a Codex cleanup (`for-codex/2026-11-07-changelog-cleanup.md`: fold the remaining fragments, thirteen verified corrections) waits on Noel's word.

**Junk box, third 2026-11-07 batch (`junkbox/2026-11-07-batch-3`, 13 commits, tip `9f93af9e`, worktree `C:\dev\jjflex-jb1107-3`).** Twelve of thirteen built on Opus (#943, #944, #946, #945, #980, #978, #950, #942/#994, #680, #477/#976, #941/#983, #181); #992 not built, its premise false (closed at this seal, below). Report `for-claude/2026-11-07-junkbox-batch-3-report.md`; twelve per-fix Codex briefs written. **At 21:39 Claude Code stopped the window's test run and all three Codex lanes (`jjflex-cx1107e/f/g`) for critically low memory** (about 5.5 GB free of 32, dozens of leftover dotnet build-server processes from every window). Not restarted; waits on Noel's word, one lane at a time. Noel had the build servers shut down at 07:40 (21 GB free after).

**Check your audio, #999 (`slices/999-recordings`, 14 commits, tip `40559f5f`).** The radio's slice recordings in Play takes with Play and Back up, F11's overwrite warning, the setting. Codex found three blockers (slice Play could join a transmission; a partial backup counted as complete; the setting hid with no radio); repair round 1 closed two; round 2 closed the interlock-before-Mox race at the command boundary (memory `project_flexlib_interlock_before_mox.md`) and a quick-toggle regression; Codex CLEAN at 22:35. **Waits on Noel's word to merge; wording still placeholders (C4).** Both 8600 bench scripts (muting, restart) written and dry-run; never run.

**Sound processing, Sprint 49 Track E (`sprint49/track-e`, 14 commits).** The receive noise reduction surface on Opus, every brief question ruled at 20:42-21:19. Codex found eight real defects the 1,021 green tests passed; four repair rounds, each fix shown red without it; Codex CLEAN at 00:59 (five runs, 1,110,757 tokens). Merged into `sprint49/integration` at `7cf3b5b2` (NOT main), eleven new test classes into the integration branch's filter (`876b91d5`); a harness walk on the real desktop with throwaway settings and no radio passed the Audio menu, Settings noise group and Advanced tab, and its two readout fixes merged (`7c251cc6`). Codex wrote the 49 Ctrl+F1 drafts on `sprint49/track-e-ctrlf1` (`049feb0c`, not merged, for Noel's edit). #1000 to #1006 filed.

**The 8600 has not answered on the LAN since about 20:53.** No radio check ran all night in any window (C1, S1). Nothing was sent to it, and the approved restart is unused.

**Rulings recorded 2026-11-07:** #477 amplifier operate and standby are operating, not settings; #195 the drive curve across operators; #980 shape (b), label and number together (confirmed 20:26); #181 strip the dump from older unanswered reports, keep the report (corrected premise, 20:24); #826 Noel edits the whole changelog at the real release; #999 S1 to S4; Track E's six brief questions; #768 the NVIDIA card stays off, card-off becomes a Feature Availability case.

**Recommended to Noel (open):** build agents and Codex briefs build with `--disable-build-servers` (or `-nodeReuse:false`) so build servers do not pile up across windows. This seal's own test run used it.

**Seal checks:**
- Step 1 nightly promote: SKIPPED (above).
- No dependency advisories (every project "no vulnerable packages").
- Memory drift: neither memory entry written since the last seal flags; 96 path and 54 symbol candidates, the standing set.
- Codex instruction tests 5 of 5; Codex loads AGENTS.md; sandbox healthy (no `setup_error.json`).
- NVDA logs archived to JJFlex-private as `2026-11-08-*` (live log 21 MB at speech level, 17,391 Speaking lines; the old log is the INFO-level one already taken on 11-07).
- Backups: memory (10 projects), Claude state (972 MB zip from 3,529 MB raw, 3,237 files), the dev mirror, AppData (49 files), private docs after the AAR.
- MEMORY.md 18.1 KB, still over the 12 KB threshold; the banner sweep found nothing new to archive. The trim pass is still owed.
- Codex evaluation log: every run tonight logged by its window; the three stopped junk box lanes added at this seal.

**Junk box intake (3c-ter):** 58 entries opened since the last seal (#949 to #1006); every one already carried a target and every JUNKBOX one a priority when the seal looked, so none changed. #992 closed (premise false: `JJFlexWpf/AudioOutputConfig.cs` keeps one canonical `audioConfig.xml` via `CanonicalDir`, so a connect has no per-radio copy to load over the operator's choices). Regenerated: 535 open, 261 in the junk box, 0 unprioritized.

**Cross-surface:** 73 commits on all refs since the last seal; per branch beyond main: Track E 14 (integration +17 incl. merges), its Ctrl+F1 branch 1 (the only Codex-trailer commit), #999 14 (+3,175/-21), junk box batch 3 13 (+2,737/-400). JJFlex-private: 28 commits (Track E brief rulings, #999 design and questions, register, help style guide). Codex: 26 report and log files for #999 and Track E, plus the Ctrl+F1 drafts; thirteen briefs still in `for-codex/` from tonight (twelve verify3, the changelog cleanup). Freight Fate still holds 16 unpushed commits (Noel's call); Civ VI Access none; no other sibling repo moved.

**Waiting on Noel:** the push (main is 287 commits ahead of origin, plus this seal); C1 and S1 (the 8600); restarting the batch 3 checks; #999's merge and C2 to C5; the 13 blanker questions and his edit of the 49 Ctrl+F1 lines; the changelog cleanup's launch; the eight junk box afternoon questions; #1006; the build-server recommendation.

### Rigmeter snapshot — end of 2026-11-08

Main, `rigmeter from 2026-11-07` (calendar span, so it also counts the last seal itself): 69 commits; work done +66,932/-8,768 (net +58,164); size change net +58,171 across 442 files; C# +65,763/-8,419 in 345 files, markdown +568/-222. `today` (since midnight 2026-11-08): 0 commits, everything tonight is on branches. Snapshot `historical\stats\2026-11-07-b0424d9b.json`.

## END-OF-DAY SEAL — 2026-11-07 (COVERS 2026-11-06 08:39 TO 2026-11-07 07:20, MEASURED FROM `1bc44703`) — THE SECOND NIGHT MODE: FOUR JUNK BOX BATCHES CLEAN UNDER NOEL'S NEW BAR, JJPROBE PRESSES AGAIN, BENCHES STOP CONNECTING AS NOEL

*Covers nap mode 2 (19:01 to 23:07), the second night mode (23:08 to 05:59; Noel said good morning at 05:59 in the junk box window, which woke the other windows; all wrapped up by 06:00), and the morning question session (06:05 to 07:09). No build was published.*

**Main:** nothing since `1bc44703` but this entry. All work is on branches, none merged, none pushed.

**Noel's bar, 2026-11-06 23:24 and 23:26.** Repair rounds stop once a thing works in everyday use: a finding blocks only if it is unsafe, untrue in ordinary use, or likely in everyday use; rare races, transmit-path ones included, are filed as "fix only if seen in use" and never picked by the junk box on its own. 23:44: every Codex finding states its trigger and timing window; frequency is the working window's call, Noel's word final. 2026-11-07 05:53: those entries are now listed apart from the work in the generated views (521 open to work, 14 noted).

**Junk box 2026-11-02 (`junkbox/2026-11-02-batch`, 44 commits, to `b18065c0`).** Round six Codex check (re-run after a memory-guard kill) closed E1, M2, T2; its other findings filed (#921 to #925). Merge prep (#774 Delete key in the Command Finder and Ctrl+F1; changelog fragments; `8a0d9811` narrowed one overpromise). Benches 3 and 4 on the 8600 over LAN: the speaker put-back, J28's refused typed frequency, and round seven (a refused send no longer says where it would have transmitted; a notice NVDA cut before its first word is handed again once; a local connect without PC audio puts the shack speaker back). NVDA's 8 s stall on the long-recording question is NVDA's (#933); a plain split send's sentence is cut by Home (#934). **Ready for Noel's word after its help lines.**

**Junk box 2026-11-06 (`junkbox/2026-11-06-batch`, 20 commits, `60d2043f`).** Round thirteen Codex MERGE AFTER CHECKS; round fourteen withdrawn under the bar (#916 filed); merge prep (Settings double-tap sentence, the edge-grab inventory row, the FM preset line) checked clean. **Ready after its help lines; merges after 11-02.**

**Junk box 2026-11-07 (`junkbox/2026-11-07-batch`, 21 commits, `3255cc5b`).** Thirteen picked, eleven built: #875 (FlexLib `dax_clients` break), #570, #711, #239, #909 (`Radios/LocalDataRoot`), #634, #452, #625, #632 (comments and a pin), #593, #914. Ten per-fix Codex checks: seven clean, three repaired (#452 capture edges, #625 a false note, #593 a lost grouped alarm); an integration read found the drop window spoke of a capture during the standing log and promised every measurement explained (repaired, J39); harness benches over LAN passed. #325 not built (FrontPanelMacAddress is the M front panel's), #181 not built (too big; J36). **Waits on Noel's wording sheet** (`for-noel/2026-11-07-reading-junkbox-2026-11-07-report.md`) and J37's address removal.

**Junk box 2026-11-07 second (`junkbox/2026-11-07-batch-2`, 20 commits, `16b31e3d`).** Eight picked (only eight qualified with eight branches unmerged), seven built: #935, #773, #483, #371, #621 (IScreenReader.Silence reports acceptance), #263 (mode cycle setting, saved at launch, filtered to the radio's own list after the 8600 bench caught DSB spoken while the radio went to DIGU), #124 (meters by category). Codex clean after six small repair rounds; benched on the 8600. #694 stopped as briefed (no radio identity when disconnected; J40 answered). Needs its reading and wording sheet.

**Harness.** jjprobe's press delivered nothing for weeks: `INPUT` was 32 bytes on x64 where `SendInput` needs 40, and the return was ignored (`0821acfe`); verified on the real app (Ctrl+/ opened the Command Finder 3 of 3, the old probe 0). Every bench settings tree carried Noel's own 8600 GUI client id, so benches connected as him (found by Check your audio, #931); all now use `BE887730-77C3-4B5A-A7EF-E6465AF6BB28` (C19). The 8600 holds transmit settings per GUI client (memory `project_flex_transmit_settings_are_per_gui_client.md`). Benches will build into `C:\dev\jjflex-bench`, allowed once (J34).

**Sound processing (#737, Sprint 49).** S19 and S10 answered; the 6300 has none of the radio's NR; NVIDIA NR researched (licence needs Noel's sign-in, #768); the CW bench reached round 6 and Noel chose a guided redesign (S22, 06:16). New learning project #948. Track E's 18 design questions wait until after this seal.

**Check your audio and takes (#864).** #915 measured and filed; merge prep done; merged-build benches on the 8600 passed twice; waits on Noel's review of its help and changelog drafts. C13 to C19 answered.

**Rulings this morning (queued, not built):** J31 thunk is right; J32 the Enter ding means entry taken; J33 typed entry waits 3 s; J34 one bench folder; J35 count heard at the next hand-over; J36 unanswered crash reports kept, configurable; J37 no address (k5ner if one is ever needed); J38 Ctrl is momentary, not remembered across a reconnect (revises 2026-09-26); J39 the standing-log drop-window wording approved; J40 per-radio settings while disconnected through the Radios tab's picker; J41 Digital lower / Digital upper, plus a clear spoken form for SAM, NFM and DFM and Ctrl+F1 explaining every mode; C13 to C19 as recommended; S22 (b); "spoken transcript" one name everywhere (#944); "Transmission problems" (#943).

**Seal checks:**
- No dependency advisories (every project "no vulnerable packages").
- Memory drift: one new candidate (`project_flex_transmit_settings_are_per_gui_client.md`, a raw API command, not a code symbol).
- Codex instruction tests 5 of 5; sandbox healthy.
- NVDA logs archived as `2026-11-07-*` (the live log at speech level, 6,911 Speaking lines).
- Backups: memory, Claude state (951 MB), the dev mirror, AppData; private docs after the AAR.
- MEMORY.md 17.9 KB, still over the 12 KB seal threshold; Current State rewritten. Banner sweep found nothing new to archive. A dedicated trim pass is owed.

**Junk box intake (3c-ter):** 52 entries opened 2026-11-06 and 07 (through #948), all targeted and every JUNKBOX one prioritized. A slip found and fixed: seventeen of the junk box's own entries carried TARGET in a bullet the summary cannot read (memory `feedback_register_target_must_be_a_quoted_line.md`).

**Cross-surface:** Codex wrote 54 reports dated 2026-11-07 and more on 2026-11-06, all logged in `codex-evaluation.md`. Branch work since the last seal: junk box 11-02 44 commits (+7,134/-1,135), 11-06 20 (+6,334/-1,019), 11-07 21 (+2,861/-532), 11-07 second 20 (+3,650/-153), takes 5 (+1,331/-89), Sprint 49 bench-cw 7 (+2,157/-329), harness/process-desktop 13 (+5,589/-504). Freight Fate holds 16 unpushed commits on `feat/career-1.9` (Noel's call); Civ VI Access has none.

**Waiting on Noel:** the merges (11-02 then 11-06 after their help lines; 11-07 after its wording sheet; the second 11-07 batch after its reading; takes after its drafts); the Track E design questions; the NVIDIA sign-in; the WDSP helper README edit; allowing `C:\dev\jjflex-bench` at its first launch.

### Rigmeter snapshot — end of 2026-11-07

Main only: 1 commit since 2026-11-06 (the last seal), +38 lines of markdown. Every line of the night's code is on unmerged branches (totals above), which rigmeter's main-branch view does not count.

## END-OF-DAY SEAL — 2026-11-06 (COVERS 2026-11-04 23:45 TO 2026-11-06 08:39, MEASURED FROM `f5a6fa10`) — THE FIRST NIGHT MODE: BOTH JUNK BOX BATCHES CODEX-CLEAN, UNIFIED TAKES ROUND FIVE CLEAN, SPRINT 49 FOLLOW-UPS CHECKED, WW1USA RECORDED

*Covers Noel's surgery day (2026-11-05, light until the evening) and the first night mode, 01:33 to 08:26 on 2026-11-06, run under `JJFlex-private/planning/NIGHT-MODE.md` (approved 00:53). Noel said "morning" at 08:26 in the sound processing window, which messaged the junk box and Check your audio windows; both replied "received" and then "wrapped up" (08:28 and 08:39). The orchestrator and Maestro windows were offline all night. The recap is at the top of `for-noel/2026-11-06-night-status.md`.*

**Main:** nothing since `f5a6fa10` but this entry. All work is on branches, none merged to main.

**Junk box 2026-11-02 (`junkbox/2026-11-02-batch`, 42 commits since the last seal, to `8d0716ff`).** Every fix passed Codex: #596 at re-check 12, #861 with #600 at 13, #863 at 10, #642 (rebuilt, merged in from `junkbox/2026-11-02-r5-tuning`) at 11, #774 earlier. Three FlexLib patches, MIGRATION.md items 21 to 23, under Noel's ruling of 2026-11-05 23:54 that FlexLib may be patched without asking when the patch is listed (`memory/feedback_flexlib_patches_are_allowed_when_listed.md`). A fresh integration read found eight more things; their round 16 finished at 08:39, its Codex re-check NOT run. Tests at the tip: Radios.Tests 7,436, the windowless filter 703. The 8600 harness bench has not run; plan in `for-claude/2026-11-06-junkbox-1102-bench-plan.md`. Measured on the 8600 at 06:30: an unkey from receive is answered within 0.1 to 0.2 s.

**Junk box 2026-11-06 (`junkbox/2026-11-06-batch`, 30 commits, `d683feaf`, worktree `jjflex-jb1106`).** The next nine, picked at 01:49 by the handoff: #798 with #613, #747, #741, #680, #889, #477, #713 built, each Codex-clean after up to five re-checks; #748 and #888 wait on questions J2 and J1. Its integration read found two blockers (registration's background check switches the active SmartLink account; both batches numbered a FlexLib patch 23, renumbered to 24); the fix round finished at 08:39, re-check not run. Radios.Tests 6,673, filter 601.

**Unified takes (#864, `takes/unified`, 23 commits, `253f0576`).** Round four's harness and SmartLink benches passed (01:33, 01:37 to 01:41, 8600, zero watts into the load); Codex FIX FIRST (a mic leak in the reference's final 10 ms fade); repair 6e then PASS. Round five built at 04:42 (Noel's answers to C1 to C3 plus four carried items), then four repairs on one ownership mechanism (7h, 7i, 7j, 7k) until Codex passed it at 07:53. Waiting: question C4, a ten-minute hands-off bench regression on the real desktop, and F2 (needs the window harness). New entries #897, #898, #900, #901.

**Sound processing (#737, Sprint 49).** WW1USA recorded on Don's 6300 over SmartLink, 80 m CW, receive only (two takes; take 2's last 13 s hold a 1.9 s carrier from an accidental Ctrl+Shift+T, about 10 W into SWR 2.2, recorded in the notes). Night work: the priority script (#896, running hidden); the bench given every helper engine and a CW measure (`sprint49/bench-cw`, 2 commits) and 36 renders of the takes; Track B's side of Contract 2 (`sprint49/track-b-contract2`, 5 commits, first runs against the real helper, an x86-only race found and fixed). **Neither merged:** Codex found the CW measure scores deleting a faded weak station as improvement (not sound for ranking), and Track B classifies a fatal error before the handshake as a version mismatch (one blocker, four follow-ups). New entries #886 to #896 from the evening's listening and Don's radio, among them #888 (no AGC-off gain control), #892 (typed CW does not send) and #894 (the CW sprint, ahead of Connect).

**Seal checks:**
- No dependency advisories.
- Memory drift: 92 paths and 55 symbols, unchanged from the last seal.
- Codex instruction tests not re-run: main, CLAUDE.md and AGENTS.md are unchanged since `f5a6fa10`. Sandbox healthy.
- NVDA logs archived as `2026-11-06-*` (the live log at speech level, 888 lines).
- Backups: memory (10 projects), AppData (49 files), Claude state and the dev mirror, private docs (after the AAR).
- MEMORY.md 17.1 KB, still over 12 KB; Current State rewritten; no banners awaiting archive.

**Junk box intake (3c-ter):** sixteen entries opened since the last seal (#886 to #901), all targeted; the eight JUNKBOX ones all prioritized. 250 junk box entries, 0 unprioritized, 496 open.

**Cross-surface:** Codex wrote 72 reports since the last seal (15 dated 2026-11-05, 57 dated 2026-11-06, in `for-claude/`), logged in `codex-evaluation.md` by the window that ran each; one was stopped by OpenAI's security filter and resumed with plainer wording. The WDSP helper repository (`C:\dev\jjflex-wdsp-helper`, no remote) has 29 commits since the last seal, from Track A's repair rounds on 2026-11-05. JJFlex-private 196 commits. Freight Fate 16 unpushed and one dirty file, Civ VI two dirty files: Noel's call. No debug build and no nightly promote.

**Waiting on Noel:** 28 night questions (J1 to J13, S1 to S14, C4), J1 and J2 first; the four Track A rulings of 2026-11-05; the archiving of six old top-level planning files.

**Carried over:**
- Codex re-checks of both junk box integration rounds; the 1102 harness bench on the 8600; then the merges, each with its keyboard audit and changelog.
- Unified takes: C4 and the hands-off bench regression, then the merge.
- Sprint 49: the Track B blocker repair; the bench's fade controls and the other three findings before S10's blind listen means anything.
- Old Codex check worktrees (`jjflex-cx*`) to remove once their branches merge.

### Rigmeter snapshot — end of 2026-11-06

Main did not move since `f5a6fa10`, so rigmeter's main-only figures are zero for the span (snapshot re-written for `f5a6fa10`). Branch work, measured against each branch's merge base with main: `junkbox/2026-11-02-batch` 138 files, +21,574 / −873 overall; `junkbox/2026-11-06-batch` 63 files, +6,544 / −575; `takes/unified` 98 files, +13,628 / −232. The two Sprint 49 follow-ups are 5 and 2 commits on top of `sprint49/integration`.

## END-OF-DAY SEAL — 2026-11-04, SECOND SEAL (COVERS 00:30 TO 23:45, MEASURED FROM `c549eb1f`) — THE JUNK BOX THROUGH REPAIR ROUND 4, UNIFIED TAKES ROUND THREE BENCHED, NOEL'S UNDO JOURNAL AND COMMAND LANGUAGE

*Second seal under this date. The first (below) covers the evening before; this one covers the working day after it.*

**Main:** nothing since the first seal but this entry. Branch work: the junk box 20 commits (`1ea05255..b9eb5dc0`, 65 files, +6,776 / −427); unified takes 4 (`de0daa90..c3728e73`, 18 files, +1,349 / −64).

**Junk box batch 2026-11-02 (`junkbox/2026-11-02-batch`), repair round 4 done, not merged.**
- **The loop ran three more turns today:** round-1 re-checks done at 00:59 (#237, #651/#718 and #496 passed; five FIX FIRST); repair round 2 (to `423537c2`); Codex round-2 re-checks 11:47 to 12:10; repair round 3 (to `4a6f1cee`, five mechanism rules); Codex round-3 re-checks 20:30 to 20:58, all five still FIX FIRST but narrower; repair round 4 (22:29 to 23:29, to `b9eb5dc0`, every blocker confirmed and fixed, plus a self re-check that closed three of its own gaps).
- **Noel's rulings today:** at 18:44, #642's tuning gaps fixed in the batch, a click is a new Delete intent only after a real release (#774), and VOX box-off sends get tri-tones on the radio's edges (#863). At 22:20 to 22:26: the selected-slice refusal says "The selected slice changed, so nothing was transmitted."; a withheld mic put-back is logged only (#861); and **every falling transmit cue waits for the radio's receive report**, the three-note tone and, at his own extension, the ordinary push-to-talk chirp. Ordinary voice under VOX plays no tones.
- **The orchestrator re-ran both suites at `b9eb5dc0`:** Radios.Tests 7,205 of 7,205; the windowless filter (CLAUDE.md's 38 classes plus `KeyDropWithConnectionTests`, `NoRadioHomeKeysTests`, `DeleteKeyRemovesTests`, `SendLoadSkipsMeasureTests`, `OperatorChoicesPersistTests`, `NoticeRepairTwoTests`, `NoticeRepairThreeTests`, `FallingToneRepairFourTests`) 664 of 664. Exactly the agent's counts.
- **Next:** the Codex round-4 re-check, on Noel's word. Reports in `for-claude/2026-11-04-junkbox-repair{2,3,4}-report.md`; Codex's in `for-claude/2026-11-04-codex-reverify{2,3}-junkbox-*.md`.

**Unified takes (#864, `takes/unified`): round three built and benched, not merged.** 5a a new capture continuity model (`Radios/Listenback/AudioPacketContinuity.cs`), 5b the reference's end ends the transmission (ruled 11:36, and at 18:45 also when the key is held through the app), 5c a trace label, 5d a whole LAN take closes clean. The bench: every take whole, the unkey by itself, both LAN takes clean on 5d; SmartLink to re-run on 5d at the merge bench. Three questions wait for Noel (in #864). Its report's finding on main is **#885** (the receive continuity meter reports about 3 s of false loss on every LAN session, at error level).

**Sprint 49 window (#808), private only:** delay at every stage (#873); WDSP 2.11 ruled for NNR's CW models; NNR CW rulings; per-slice audio research (#874). **A receive-only session on a tester's 6300 over SmartLink during the CWT** (about 20:55 to 21:40; Noel tuned, Claude recorded main's build by process loopback; nothing transmitted) made the first off-air CW recordings and found #875 to #883, among them #879 (no working keyer speed control) and #881 (Escape in a layer undoes everything). **#884 is Noel's idea**, which he called "one of my more brilliant ideas": undo for every radio change as a browsable journal, and a command language for JJ Flexible, with scripts, a CLI, the phone controller, natural language and AI with the operator's own key. The journal is its own sprint, designed first; the language follows, after current work. Plan: `agile/logbook-ragchew-rewind.md`.

**Seal checks:**
- No dependency advisories.
- Memory drift: 92 paths and 55 symbols are candidates (94 and 55 at the first seal). Today's new entries do not flag.
- Codex instruction tests 5 of 5; Codex loads `AGENTS.md`; the sandbox is healthy.
- NVDA logs archived as `2026-11-04-evening-*` (the live log at speech level, 4,594 lines).
- Backups: memory (10 projects), Claude state (873 MB), AppData (57 files), private docs (after the AAR), dev mirror.
- MEMORY.md 16.7 KB, still over 12 KB; no banners awaiting archive.

**Junk box intake (3c-ter):** fourteen entries opened since the first seal (#872 to #885), all targeted; the eleven JUNKBOX ones all prioritized. #885 was filed at this seal. That leaves 241 junk box entries, 0 unprioritized, and 480 open.

**Cross-surface:** No Codex commits; two re-check rounds, both logged. Freight Fate 16 unpushed commits and one dirty file, Civ VI two dirty files: Noel's call. No debug build and no nightly promote. `C:\jjtest`, moved aside by the takes bench, is back in place.

**Pushed:** main; `junkbox/2026-11-02-batch`; `takes/unified`, after a tester-name grep of every outgoing message. **Not pushed:** `sprint49/track-f-fix`, `merge-trial` and `followups` (Noel's call, as before).

**Carried over:**
- **Noel is at the surgery center at 8:30 AM Thursday**; back in the afternoon at the earliest.
- The junk box: the round-4 re-check, then the harness bench checks, his sheet, the merge (add `FallingToneRepairFourTests` to CLAUDE.md's filter), the keyboard audit (KeyboardReference.md lines 550 and 571) and the changelog; file the "For the register" items from all the reports. For his review: round 4's design for a falling cue whose receive report never comes (silence plus a trace line).
- Unified takes: the three questions, a SmartLink run on 5d, the merge (add `ReferenceEndTests` to the filter).
- Sprint 49: Track A on his word; the integration merge.
- #884's two open rulings: a flat Ctrl+Z (Stop Scan today) and #881's Escape default.
- The ~22 likely-done junk box entries.

### Rigmeter snapshot — end of 2026-11-04, second seal

Main did not move since `c549eb1f`, so rigmeter's main-only figures are unchanged and no new snapshot was taken. Branch work is given above.

## END-OF-DAY SEAL — 2026-11-04 (COVERS 2026-11-03 14:00 TO 2026-11-04 00:30) — THE JUNK BOX REPAIRED AND RE-CHECKING, UNIFIED TAKES ROUND TWO PUSHED, SPRINT 49 D, C AND B MERGED INTO INTEGRATION

**Main:** nothing since the last seal but this entry. **Twenty-five commits landed on three branches**, and rigmeter (main only) does not see them: the junk box 6, unified takes 13, Sprint 49 integration 6.

**Junk box batch 2026-11-02 (`junkbox/2026-11-02-batch`, worktree `jjflex-jb1102`), repaired, re-checking, not merged.**
- **Codex checked each fix separately** (ten checks, 18:06 to 18:31, `gpt-6.1-sol` high, 1.93 M tokens). Four passed: #237, #651, #718, #372. Six came back FIX FIRST, sixteen blockers in all, on #596, #861/#600, #863, #642, #496 and #774.
- **Noel's rulings, 2026-11-03 17:55 to 18:04, on #863:**
  - push to talk in a dialog keeps "go, then say";
  - voice message sends with the box off get the notice too;
  - the notice speaks once per split, and again only when the transmit slice, the selected slice or the transmit frequency changes;
  - three-note tones;
  - wording by verbosity;
  - a three-way setting, with Check your audio speaking even when it is off.
- **He also confirmed that "SWR 4 everywhere" covers the Fix tool's `high-swr` rule (#237).**
- **Repair round 1 (Opus, one agent, 21:54 to 22:53), six commits to `1ea05255`.** All sixteen blockers were confirmed real in the code and fixed:
  - one slice reader names the designated transmit slice;
  - every teardown unkeys first and waits for receive;
  - a drop stops every local transmit source;
  - a held lock key cannot re-key;
  - #863's gate covers every door and builds the rulings;
  - one Delete press removes one item, in the WinForms lists too;
  - `high-swr` moved to SWR 4.
- **The orchestrator re-ran both suites at `1ea05255`:** Radios.Tests 6,575 of 6,575 and the windowless filter 624 of 624 (CLAUDE.md's 38 classes plus five new ones), exactly the agent's counts. **Pushed to origin** after a tester-name grep of all 17 commit messages and the added lines; the same grep finds names on main, as a positive control.
- **Codex re-checks launched 00:20 on Noel's go, still running at the seal:** eight checks in three lanes, at `jjflex-cx1102b`, `-c` and `-d`.

**Unified takes (#864, `takes/unified`): round two built, PUSHED, not merged.** Parts 4a to 4g, the playback-take wiring, are built to `de0daa90`. The other window re-verified them: Radios 6,596 of 6,596, windowless 589 of 589. **The history was rewritten before the push, so no commit carries the tester's name;** the orchestrator confirmed that `e1d97c59` is not in the pushed history. **The "do not push" note is retired.** Merge on Noel's word.

**Sprint 49 (#808): Track D's dummy-load bench PASSED on x64 and x86, under the harness on the 8600.** D, C and B then merged into `sprint49/integration` (`867e8745`, `bf82b046`, `4d118ad1`, and a CLAUDE.md commit `520b2804` naming fifty-one windowless classes). The integration branch is pushed. Not on main. The bench recipe is in memory `project_transmit_nr_bench_recipe.md`, and the results in `planning/agile/sprint49-track-d-bench-results.md`. The bench found **#870**: a reused client identity makes every off-air take refuse with `pan-iq-in-use`. JUNKBOX, high.

**Seal checks:**
- No dependency advisories.
- Memory drift: 94 paths and 55 symbols are candidates. The only new memory entry (the bench recipe) does not flag.
- Codex instruction tests 5 of 5; Codex loads `AGENTS.md`; the sandbox is healthy.
- NVDA logs archived; the old log is at speech level (54 lines).
- Backups: memory (10 projects), Claude state, AppData (65 files), private docs (after the AAR), dev mirror.
- MEMORY.md 16.2 KB, still over 12 KB; no banners awaiting archive.

**Junk box intake (3c-ter):** two entries opened since the last seal, both targeted and prioritized when filed:
- #870, JUNKBOX high;
- #871, rigmeter across the whole estate, JUNKBOX low.

That leaves 233 junk box entries, 0 unprioritized, and 466 open. Nothing merged, so nothing closed.

**Cross-surface:** No commit carries a Codex trailer; Codex ran checks only. Every run is in `codex-evaluation.md`; the re-check entry is open until the lanes finish. Freight Fate has 16 unpushed commits (one dirty file) and Civ VI two dirty files: Noel's call. No debug build and no nightly promote: nothing testable reached main.

**Pushed:** main; `junkbox/2026-11-02-batch`. Already pushed by their windows: `takes/unified`, `sprint49/integration` and `sprint49/track-d`. **Not pushed:** the other `sprint49/*` branches (Noel's call).

**Carried over:**
- **The Codex re-checks.** When they finish: their verdicts, any second repair, the harness bench checks, then Noel's sheet. The sheet covers the #863 wording and tri-tones, the drop sentence and the high-SWR sentence.
- **The repair agent's seven questions for Noel**, one at a time:
  - the verbosity mapping;
  - whether the tri-tones obey the PTT chirp switch;
  - once per split in Check your audio;
  - `high-swr` shadowed at SWR 4;
  - the quiet-release rule for a hold never seen released (#596);
  - Home push to talk tones only;
  - a sentence of its own for a changed transmit slice.
- **Not yet filed:** the "For the register" items from the ten Codex reports and the repair report.
- **Unified takes:** the merge on Noel's word, the flat key for Play takes, and the help edits.
- **Sprint 49:** the integration branch's merge to main.
- The ~22 likely-done junk box entries.
- **Noel's eye surgery Thursday 2026-11-05.**

### Rigmeter snapshot — end of 2026-11-04

Main since 2026-11-03 midnight: 1 commit, the previous seal's Agent.md entry (+47 lines of docs). **Branch scope:** rigmeter counts main only.
- **The junk box repair:** `5cb24086..1ea05255` is 49 files, +2,781 / −192.
- **Unified takes round two:** 63 files, +5,112 / −97.
- **Sprint 49 integration:** the merges carry 260 files, +47,659 / −154, mostly work built before this window.

Snapshot `historical/stats/2026-11-03-b34f4dd2.json`.

## END-OF-DAY SEAL — 2026-11-03 (COVERS 2026-11-02 06:40 TO 2026-11-03 14:00) — THREE LANES BUILD ON THEIR BRANCHES, NOTHING NEW ON MAIN BUT THE JUNK BOX PROCESS

**Why this is a day late:** Noel gated the 2026-11-02 seal on this window and the Check your audio window both finishing (20:18). This window then waited to be told rather than asking the other windows, and nothing ran overnight. Noel, 2026-11-03 13:52: *"You need to query the other windows to check this kind of thing."* Recorded in memory `feedback_query_other_windows_for_seal_readiness.md`; both windows were asked, and both answered done.

**Main:** one commit since the last seal, `c490a7b0` (CLAUDE.md step 3c-ter, junk box intake), plus this seal. **59 commits landed across all branches in the span; 57 of them are on unmerged branches**, and rigmeter (main only) does not see them.

**The junk box, now a standing process (Noel's request, 2026-11-02 afternoon).** The handoff and brief template are at `jjf-private/planning/junkbox-harness/`. `regen-open-tasks-summary.py` now also writes `open-junkbox.md`: the junk box is every open entry targeted JUNKBOX, with no list of its own. All 229 junk box entries got a priority. The seal gained step 3c-ter.

**Junk box batch 2026-11-02, built, not merged:** `junkbox/2026-11-02-batch` (worktree `jjflex-jb1102`), eleven commits to `5cb24086`, one Opus ruled track. Ten items: #237 the SWR ladder (warning now SWR 4 everywhere, 36 percent reflected), #651, #596 (the key drops when the radio drops; a held key cannot re-key), #861 with #600, #642 (F reads by setting), #496, #863 (say which slice, then key), #372, #774 (Delete in lists), #718 step one. Noel's rulings at 17:36 are in the entries. The agent reports Radios.Tests 6,529 passed and the windowless filter 612 passed; **not yet re-run by the orchestrator, and no Codex check yet.** One ruling owed: push to talk in a dialog can't wait for #863's sentence.

**Unified takes (#864), built, not merged:** `takes/unified` (worktree `jjflex-takes`), to `fcf2c2b0`. Seven of eight parts built; part 4's capture is an unwired engine. **Do not push it as it stands: `e1d97c59` has a tester's name in its diff;** it is to be squashed at merge. Three tests fail on purpose until the help changes.

**Sprint 49 (#808), the second wave, paused by Noel at 19:57:** Track D (RNNoise built for x64 and x86, the level and comb fixed), Track C (NR4 through libspecbleach), Track B (JJ Flexible's side of the WDSP helper), and a bench fix round on `sprint49/integration`. Codex checks: B and C MERGE, D MERGE AFTER FIXES (applied), not merged until D's dummy-load bench. A trial merge of D, C and B (`sprint49/merge-trial`) is green on x64. Two real defects were caught by checks: the helper outliving the app at launch, and a stale-warming race. One trap: Codex runs reusing each other's MSBuild nodes (memory `feedback_codex_runs_poison_each_others_msbuild_nodes.md`).

**Seal checks:**
- No dependency advisories.
- Memory drift: three new flags, all false positives (example paths, Claude Code setting names).
- The register holds no control characters. **But a text-mode Python write had turned `tasks.md` and the archive into CRLF** against an LF index (every line showed as changed). Fixed before commit, and recorded in the register-editing memory.
- Codex instruction tests pass (5), Codex loads `AGENTS.md`, the sandbox is healthy.
- NVDA logs archived; the old log is at speech level (54 lines).
- Backups: memory (10 projects), AppData (65 files), Claude state, private docs (after the AAR), dev mirror.
- MEMORY.md 16.2 KB, still over 12 KB.

**Junk box intake (3c-ter), its first run:**
- Six entries opened since the last seal (#864 to #869), all targeted.
- #866 and #867 had each been given out twice. The junk box pair is renumbered #868 and #869; the Sprint 49 documents cite the originals.
- Both of those are JUNKBOX low; 0 JUNKBOX entries are unprioritized, 231 in the junk box, 464 open.
- 24 closed entries, #859 among them, moved from `tasks.md` to `tasks-archive.md`.
- **Carried over:** the reading pass's list of about 22 junk box entries that look already done, which need checking against main before closing.

**Cross-surface:** Codex: 9 commits carry its trailer, and every run is logged in `codex-evaluation.md` by its lane. Briefs left in `for-codex/` are the same older carry-overs as before (#638, the tape deck T4 design, ANSWER files). Freight Fate 16 unpushed (one dirty file), Civ VI two dirty files, rigmeter 13 unpushed with no remote: Noel's call. jjf-data and jjflexible-connect idle. No debug build and no nightly promote: nothing testable reached main.

**Pushed:** main only. **Not pushed:** the eight `sprint49/*` branches, `takes/unified` (tester name) and the junk box branch. The Sprint 49 lane left pushing its branches to Noel, and the junk box branch has not been grepped for names.

**Carried over:**
- Re-run the junk box batch's tests, then Codex checks each fix, then repair, harness, and Noel's sheet.
- #863's push to talk ruling.
- Unified takes: tests, the flat-key question, part 4's wiring, the squash, the help edits, and the merge on Noel's word.
- Sprint 49: D's bench, then the D, C, B merge.
- The ~22 likely-done junk box entries.
- Changelog fragments not yet folded.
- **Noel's eye surgery Thursday 2026-11-05.**

### Rigmeter snapshot — end of 2026-11-03

Main since 2026-11-02 midnight: 8 commits, 19 files, +739 / −125 (net +614): C# +646 / −96 across 13 files, docs +56. About 5,400 authored words. **Branch scope:** this counts main only; the 57 commits on the junk box, takes and Sprint 49 branches are not in it. Snapshot `historical/stats/2026-11-02-c490a7b0.json`.

## END-OF-DAY SEAL — 2026-11-02 (COVERS 2026-10-31 AFTER ITS SEAL TO 2026-11-02 06:40) — THE 2026-10-31 JUNK BOX MERGES, THE 6300 GETS ITS ZERO-WATT AND TUNE FIXES, AND THE TESTERS GET A BUILD

**Measured from the 2026-10-31 seal (`376ff2c8`, 05:26):** 62 commits on main, 133 files, +8,910 / −416. Two of them (`f88032c2`, `03c5e599`, #855's countdown pip and alert delay wording) were pushed after that seal; the rest are the junk box batch and this morning.

**The 2026-10-31 junk box, merged `b1688ed1` on Noel's word (06:21):** 57 commits from one Opus ruled track and its repairs, each item checked by Codex (`gpt-6.1-sol` high) before merging. #859: a 6300 records no audio at 0 W (proven on the radio), so Check your audio runs it at Low power from 1 W and the app can't set it to 0; a press that would key a rig that really reads 0 refuses with a tone and a sentence, on evidence of a real zero, never on elapsed time (Codex caught the first version certifying a placeholder). #447 tune says what the radio did; #860 tune doors (recording refused, playback says it won't go out) and the 25-second reminder; #846 a layer closes when a dialog takes the keyboard; #848 the title after disconnect; #849 Logging mode focus; #760 Save Station Setup on the Radio menu; #851 "JJ Flex" wording; #858 transmit mode known at connect; #408 the connect tone; Ctrl+Enter after a take. Prep commit `4ba8c657`: six windowless test classes added to the CLAUDE.md filter (thirty-eight classes, 589 tests), a changelog line, one comment corrected.

**The tune Escape fix, found by the harness 2026-11-01 and ruled by Noel 2026-11-02 04:51:** with tune up, Check your audio's Escape blamed a hardware PTT line and stayed; Ctrl+Shift+T did nothing there. Now Escape turns tune off and stays, and the tune key works in the window. Three Codex rounds (`8a1fb8c0` four blockers, `dfa4dcfc` two queue blockers, `bb85031d` one point Noel ruled acceptable: a sent ON and the OFF sent behind it can't be recalled). The lasting change is in `FlexBase.EnqueueTuneWrite`: a later tune write revokes a queued ON, and a queued ON counts as up until it runs or is revoked; `TuneWriteLifetimeTests` drive the real queue.

**Bench:** 2026-11-01 harness on the 8600 (all passed) and the 6300 (everything that doesn't key). 2026-11-02 on the 6300, Noel control operator and told before each key: the 1 W check keyed, recorded 5.8 s and restored power; **but it went out on the transmit slice A, 14.100 (the beacon frequency), about 0.87 W for 6 s, while the S meter and Noel's ear were on slice B, 14.175.** Harness error, and product finding #863 (a check doesn't say where it transmits); memory `feedback_key_the_slice_you_listened_to.md`. Test your microphone on the 6300 keys its dummy-load mode at 0 W. Then the tune fix on the 8600 into the load: all five cases passed. Live settings untouched in every run.

**Rulings:** the tester's 6300 on a weekday: Noel asks the tester first unless Select Radio shows 0 connected clients. Refusals at 0 W and under tune are told the usual way, tone and sentence each under the operator's settings. The sent-but-unanswered tune pair is accepted.

**Build:** debug 4.1.16.2859 from `67090d74`, `debug-notes.txt` rewritten for it, published to Dropbox `debug\` (verified) and promoted as the nightly. Every transmit change in it was exercised on a radio.

**Seal checks:** no dependency advisories; drift's one new flag (the harness-scripts reference) updated; Codex instruction tests pass (5), Codex loads `AGENTS.md`, sandbox healthy; NVDA logs archived (the old log at speech level, 54 lines). Backups: memory (10 projects), Claude state (828 MB), private docs, AppData, dev mirror. Worktrees `jjflex-cx1031b/c/d` removed; `jjflex-jb1029` back on its branch. MEMORY.md 15.7 KB, still over 12 KB.

**Cross-surface:** the noise processing session refreshed the Sprint 49 step zero brief against `03c5e599`; its second reading (`for-noel/2026-11-01-second-reading-sprint49-step-zero.md`) says not ready to launch, six gaps. Codex: about twenty-five check runs, all logged. Freight Fate 16 unpushed on `feat/career-1.9` (one dirty file), Civ VI two dirty files, rigmeter 13 unpushed with no remote: Noel's call. jjf-data and jjflexible-connect idle. **Eye surgery Thursday 2026-11-05.**

**Carried over:** #863 ruling; DRAFT wording pass (the zero-watt and tune sentences); the doors at a real 0 on the 6300 (needs another client); real JAWS for held chords; #857; #854 key setup; changelog fragments in `docs/changelog.d` still not folded into `CHANGELOG.md`; the solution build skipped rebuilding Radios.Tests on main this morning, so a stale test binary failed a run of tests until the project was built directly.

### Rigmeter snapshot — end of 2026-11-02

Since the 10-31 seal, main: 62 commits, 133 files, +8,910 / −416. Since 2026-10-31 midnight: 66 commits, +13,824 / −1,122 (net +12,702), C# +13,337 / −882 across 133 files; about 72,000 authored words, 8 hours read aloud. Today since midnight: 6 commits, +687 / −125. Snapshot `historical/stats/2026-11-02-67090d74.json`.

## END-OF-DAY SEAL — 2026-10-31 (COVERS 2026-10-28 TO 2026-10-31) — CHECK YOUR AUDIO, SOUND TIMING, BOTH JUNK BOXES AND THE RECORD INDEX LAND ON MAIN, PUSHED, AND A NIGHTLY GOES OUT

**No seal ran on 10-28, 10-29 or 10-30, so this one covers four days, measured from the 2026-10-27 seal (`f52b3867`).** 152 commits on main in the span (42 on 10-28 and 61 on 10-29, though some of those were dated on their branches; 46 on 10-30; the rest this morning). Main is pushed through `b80f2662` (05:11, on Noel's word, 154 commits), and this seal pushes the rest.

**Check your audio (#835), merged `e31ff124` 2026-10-30 10:46.** Track A (the window, Ctrl+J Alt+C), Track B (every send to the air through one host, and the VOX send box, Ctrl+J Ctrl+K) and Track C (the countdown) went through fix rounds on 10-28, round 1029 (three tracks) and round 1030 (sends, put-back, P2, and repairs RP, RS and TD), with Codex checks each round (`gpt-6.1-sol` high; round 5 MERGE STANDS). TD fixed a transmit-safety defect found on the bench: the off-air take's own restore ran with the radio keyed by the hand mic. The harness bench of 10-30 (Claude driving jjprobe and RigSurface, Noel hands off, keying into the dummy load) passed the paused-recording sends and the Fix tool with the countdown off; Noel did the hand-mic-held-through-Disconnect check himself. His wording ruling: one sentence at a keyed disconnect, and "restore" everywhere for "put back" (`c9daf5f0`). JAWS reads spin fields (#853, merged with it). On 2026-10-31 a declined long-send warning keeps the recording paused (`b80f2662`).

**Sound timing (#855), merged `6e4c6b89`:** every sound writes a timing line, the alert sound delay is an operator setting (30 ms by 3 by default), frequent sounds are made once and played from memory, and `tools/soundtiming` measures what reaches the speakers. No Codex check was run on it before the merge.

**Junk boxes:** the 2026-10-27 batch merged `a7ce59fd` on 10-29 after Noel's bench; the 2026-10-29 batch (eight fixes, each checked by Codex in four parallel lanes) merged and was pushed 10-29 17:07. **#803** (the nightly promote copies and verifies before it purges) merged 10-30.

**Record index (#854), merged `b1114254` this morning:** an encrypted SQLite full-text index of the NAS historical record, unlocked by YubiKey or a recovery key in 1Password; 34 tests pass. Not yet created: Noel's key setup, written out step by step in `planning/for-noel/2026-10-31-record-index-setup-steps.md` (the agent's own summary had only pointed at its report).

**Rulings and new work filed:** #857, a hand mic's PTT on the radio's jack keys with the radio's own mic, so the computer mic is silent; Noel's design: hold, double click and triple click switch between hand mic and computer with a ready tone, plus a mic/computer toggle on all three surfaces (menu, JJ key, Home). #858, the transmit mode is never learned at connect, so the Fix tool's tone ladder skips itself; its VOX refusal reads as "passed". **Noel 05:25: no tester names in the changelog from now on**, and outgoing commit messages are checked before every push (CLAUDE.md changelog conventions, `memory/feedback_no_tester_names_in_public_text.md`). The trigger: this morning's push carried `fbd7cb44`, naming a tester, from a branch the last seal had held for that ruling; Noel ruled to leave it.

**Research and plans written in the span (JJFlex-private):** the sound system plan (`for-noel/2026-10-30-sound-system-plan.md`), the DSP menu proposal, a JAWS speech-completion hook study, and the disconnected Settings save (#856).

**Unmerged, by design:** `help/rewrite-batch1` (Codex batch 1, waiting on Noel's style edits), `help/style-sol61` and `help/style-terra` (samples, kept as record), `probe/746-replies` (never merge). Pushed with this seal as backup.

**Nightly:** 4.1.16.2796 built from `74c2e11b`, archived on the NAS, and promoted to the Dropbox top level; `debug-notes.txt` rewritten for it (it was last written 10-25). Every transmit change in it was exercised on the bench except the one-line pause fix, which only stops the speakers later.

**Seal checks:** no dependency advisories; memory drift's only new flag is a false positive (an entry that quotes a corrupted path as its example); the register holds no control characters; the Codex instruction tests pass (5), Codex loads `AGENTS.md`, and its sandbox is healthy. NVDA logs archived, neither at speech level. Backups: memory (10 projects), Claude state, AppData, private docs (re-run after the AAR) and the dev mirror.

**Memory index:** 15.6 KB after condensing Current State and archiving the junk box entry; still over 12 KB. The remainder is the reflex rules, which need a deliberate pass, not a seal.

**Cross-surface:** JJFlex-private 25 commits (register, briefs, reports). Codex: about twenty runs, all checks or help copy, all logged in `codex-evaluation.md`; two Codex-trailer commits. jjf-data, jjflexible-connect and prism idle. Freight Fate still 16 unpushed on `feat/career-1.9` with one dirty file, Civ VI two dirty files, rigmeter 13 unpushed with no remote; pushing those is Noel's call. **Eye surgery Thursday 2026-11-05:** front-load anything that needs him.

**Carried over:** #857 build (toggle on three surfaces plus gestures), #858 in the next junk box, #835's window-close wording, the record index key setup, a Codex check of sound timing, the stash on main ("main: jaws-spin experiment edit", superseded), the many finished Check your audio worktrees (copy their TRACK-INSTRUCTIONS before removing), and changelog entries for everything in this span: the changelog was not updated for Check your audio, sound timing or either junk box.

### Rigmeter snapshot — end of 2026-10-31

Span since 2026-10-28, main only: 152 commits, 314 files touched, +44,459 / −5,995 (net +38,464); repository size change +38,476. By type: C# +42,508 / −5,111 across 265 files, Markdown +364, JSON +249, PowerShell +215, VB +204, XAML +105. About 259,000 authored words, 28.8 hours read aloud. Snapshot `historical/stats/2026-10-31-74c2e11b.json`.

## END-OF-DAY SEAL — 2026-10-27 — THE HELP FRAMEWORK LANDS, CODEX CHECKS AND REWRITES THE HELP, DISCLOSURE CLEANUP MERGES, AND TWO BRANCHES WAIT FOR THE BENCH

**Main went from `e3a0a41c` to `0f6b540b` (17 commits) plus this seal, pushed.** Three other windows worked in parallel today; their branches are unmerged and listed below.

**The help rework (#826, #834), on main:**
- The outline and the ten open questions were answered early (`planning/agile/help-outline.md`). #834 ruled: the help becomes HTML pages with JavaScript search and index, an in-app window first and the browser as fallback; the CHM goes once the window exists. Every page opens with "Skip to main help", a search box, and links to the contents and the index.
- #830 fixed (`3ca483e9`): the help build fails when the help compiler or pandoc reports an error.
- The framework track merged (`66150702`): pages moved whole into the outline's folders, and one self-checking build writes both the CHM and the HTML help.
- Codex accuracy pass, batch 1 (Sol, read-only): found every planted known error unprompted; findings checked against the code by Claude and ruled by Noel. Codex fix run, batch 1: six pages corrected (`933ee29c`), one menu path fixed by Claude.
- **Style sample:** Noel ruled that Codex writes the help copy and his edits become the template. Sol 6.0 rewrote four pages but its sandbox could not build the tests and it dropped a pinned phrase (kept as a record on `help/style-sample`). **Noel moved the Codex default to `gpt-6.1-sol`** (`521891a7`), and Sol 6.1 rewrote the four pages (`help/style-sol61`, `1b5b73ce`); Terra 6.1 rewrote TX Sculpting alone for comparison (`help/style-terra`, `bd90981e`). Claude checked every key, quoted phrase and number on all five: none lost or added. Noel's first verdict: better than Claude's. Copies are in `planning/for-noel/help-samples/` for his edit.
- From Noel's first listen: NVDA read the page header's Contents and Index links as one line; they are now a list (`0f6b540b`). His style note: cut "you can".

**Disclosure cleanup (#468, #826), merged `44cbe31a`:** task numbers out of every string the app ships, with a test (`TaskNumbersStayOutOfShippedTextTests`) that refuses one in any C#/VB string literal, Lexicon value or XAML/resx text; Noel's addresses out of the public tree; every real radio serial replaced with `1234-5678-9012-3456` or words. Full Radios.Tests on the merge: 5,528/5,529, the one failure the known flaky #601, green alone three times.

**CLAUDE.md:** several Codex runs may go at once (`67a2b167`); the Codex default is `gpt-6.1-sol` (`521891a7`). There is no Astra 6.1.

**Unmerged, waiting for Noel's bench tomorrow, not pushed:**
- **Check your audio (#835)**, `checkaudio/integration` at `3d771427` (worktrees `jjflex-cya-a`, `jjflex-cya-b`, `jjflex-cya-int`): Track A, the Check your audio window, six Codex rounds ending BENCH IT; Track B, sending recordings to air through one host, Codex round 3 FIX FIRST on two questions for Noel. Radios.Tests 5,718/5,718; the desk-safe WPF filter plus `TransmitGainBindingTests` and `SendPieceLoaderTests` 362/362 (both windowless; add them to the filter at the merge). Bench sheet: `planning/for-noel/2026-10-27-check-your-audio-bench.md`. **Held from the push:** one commit message on Track B names a tester; Noel decides whether to reword it before the branches go public. The dev mirror backs them up tonight.
- **Junk box batch 2026-10-27**, `junkbox/2026-10-27-batch` at `2b0c4bed` (worktree `jjflex-jb1027`): #744, #746, #759, #763, #506, #655 built; #568, #641, #779 not built (premise false or needs a trace); four rounds of repair after per-fix Codex checks; bench sheet `planning/for-noel/2026-10-27-junkbox-bench-rounds-2-3.md`. **At its merge, strip any task number from new shipped strings,** or `TaskNumbersStayOutOfShippedTextTests` fails.

**Seal checks:** no dependency advisories; memory drift flags nothing written today; the Codex instruction tests pass (5) and Codex loads `AGENTS.md`; open-tasks summary regenerated (441 open). NVDA logs archived; neither was at speech level, so they hold no transcript. No nightly promote: no debug build was made today, and the one new build (check your audio) has never been on a radio.

**Memory index:** 14.9 KB, still over the 12 KB seal threshold. The long lines are reflex rules; trim them in a deliberate pass, not at a seal. Current State line brought up to date.

**Carried over:** Noel's edit of the five sample pages, then the style guide from his edits; the remaining accuracy batches; the help-window prototype; Agent.md's move to JJFlex-private (#468 a); the finished help worktrees (`jjflex-accuracy`, `jjflex-helpfix`, `jjflex-disclose`, `jjflex-help`, `jjflex-helpstyle`) to remove after copying their TRACK-INSTRUCTIONS. Freight Fate still holds 16 unpushed commits on `feat/career-1.9`, and rigmeter 13, which has no remote; pushing Freight Fate is Noel's call.

### Rigmeter snapshot — end of 2026-10-27

Main only, since midnight: 17 commits, 154 files, +5,948 / −1,300 (net +4,648). By type: JavaScript +2,136 (help search), C# +1,303 / −269 (disclosure test and string edits), PowerShell +1,048 (help build), Markdown +923 / −103, and the CHM project files shrinking as the build generates them. About 88,000 authored words, 9.8 hours read aloud. **Not counted, because unmerged:** check your audio, 97 files, +11,704 / −3,430; the junk box batch, 34 files, +2,017 / −127. Snapshot `historical/stats/2026-10-27-0f6b540b.json`.

## END-OF-DAY SEAL — 2026-10-26 — A PLANNING DAY: THE HELP SYSTEM REWORK IS PLANNED, RULED AND RESEARCHED, AND THE OUTLINE WAITS ON NOEL

**No code changed today.** Main is still at `e3a0a41c` (the 2026-10-25 seal); no commits on any branch or worktree. All of today's work is in JJFlex-private (the register, plans, research reports) and the memory tree.

**Usage:** Noel read 10% total and 8% Fable at 20:39. The Fable spend was the morning planner plus three research tracks that ran on Fable because the `jjflex-research` agent type is pinned to Fable (memory `feedback_research_agent_type_runs_fable.md`). Noel 20:42: there is no default tier for any category; propose a model per agent and decide together, Fable leaning to bigger planning and complex implementation.

**The help rework (#826), from Noel's finding that the Audio Workshop page sent operators to Settings for a device button that sits in the workshop:**
- Ruled through the day: one Markdown outline file drives the table of contents (heading level = depth, filename on the line below); one level of PascalCase folders, a hub named for its folder, filenames unique across the tree; links written by bare name and resolved by the build; the outline wins and the build fails on any page it does not name; index keywords in a block at the top of each page; the keyboard reference split into its own folder this round; Codex writes the copy, Claude plans and builds; old changelog entries annotated, not rewritten; tester names out of the help and changelog, with an Acknowledgments page as the only place names may appear, each by consent.
- Fable wrote the plan (`planning/agile/help-rework-signpost-ragchew.md`); Noel answered it inline; three research tracks checked it (toolchain, census, reachability); an Opus pass amended it and wrote the outline for approval.
- **Waiting on Noel:** `planning/for-noel/2026-10-26-help-outline-for-approval.md` (114 pages) and `planning/for-noel/2026-10-26-help-open-questions.md` (ten questions). Next after his approval: the framework build.

**Found by the research, filed:**
- **#830, a live build defect:** `hhc.exe` writes a complete CHM even when it reports errors, so `build-help.bat` prints SUCCESS and stamps an errored CHM as fresh. Fix ahead of the framework.
- **#829:** Alt+Shift+X (DX cluster) and Ctrl+Shift+F2 (resume scan) do nothing and say nothing. Both verified in code.
- **#831:** wrong menu "roads" in the Command Finder notes, a rig-less second Audio Workshop from Settings, a logging bridge never assigned (unverified).
- **#828** Memories and Scanning (census of what works today, modernise later); **#832** Aurora in Know Your Radio (panel layout now sourced from FlexRadio's quick start guide); **#833** a help page on the Maestro and M models (they share the radio as a MultiFlex station; no accessibility documented); **#827** a periodic audit (personal data, help against the app, keys, context help, translations).
- **#468 ruled:** Agent.md moves to JJFlex-private with a stub; task numbers banned from anything an operator hears or sees; radio serials come out rather than being faked. Not yet executed.

**Seal checks:** no dependency advisories (32 projects clean); memory drift flags nothing written today; the Codex instruction tests pass (5), Codex still loads `AGENTS.md`, its sandbox is healthy. NVDA logs archived to JJFlex-private (both at INFO level: no `Speaking` lines, so nothing was captured). Nightly promote skipped: no build today. Rigmeter skipped: no commits in this repo today.

**Memory index:** reshuffled at Noel's request. The 25 topic pointers in the core's Current State moved to the topic indexes; the core went from 15.6 KB to 14.4 KB with no link lost and none dangling. It is still over the 12 KB seal threshold because what remains is reflex rules; the banner sweep found nothing new to archive. Also fixed a list item that had landed inside `index_build_release.md`'s frontmatter.

**Carried over:** yesterday's seal left its JJFlex-private files (the 2026-10-25 AAR, seal report, Codex reports) uncommitted; committed tonight. Freight Fate holds 16 unpushed commits on `feat/career-1.9`; pushing it is Noel's call.

## END-OF-DAY SEAL — 2026-10-25 — RECORDED QSOs BENCHED AND MERGED, A SEVEN-ITEM JUNK BOX BATCH, DIALOG TONES, AND SETTINGS IN REAL GROUPS

**Usage:** the weekly reset arrived at 04:00. Noel read 2% total and 0% Fable at 16:29. Today's guidance (memory `project_model_tiers_and_delegation.md`): Fable for planning and briefs, Opus for defined execution. Everything today ran on Opus, in this window and in one `jjflex-track-ruled` agent; Codex Sol (high) ran two read-only checks.

**Main (`b592c154`, then this seal's commit), pushed with the branches:**
- **Tape Deck track 4, Recorded QSOs (#787)**, merged as `27e47b47` after a whole day on the bench. It has:
  - its own description and a single title;
  - stepping that really seeks while playing, and a slider that follows quietly;
  - Escape while paused closes; Ctrl+Left and Ctrl+Right work window-wide;
  - Opus playback through our own Ogg reader and libopus (Windows has no Ogg Opus decoder);
  - shorter saved-file rows, a File name box, and "original QSO recording" on the recorder's own rows;
  - "-copy" and "-copy2" for duplicate names;
  - Delete defaulting on Enter, labelled Delete;
  - Prune's three choices, including "Keep the newest", worded Delete;
  - the band lowered during any playback (RxPlaybackLevel: a Settings combo, Unchanged / 6 / 12 / 18 / 24 dB / Muted), with an equal-power crossfade on pause and stop. Noel's design was "it pauses a bit and can then smoothly crossfade", tuned twice by ear until he said "perfect".
  - Settings became 28 real GroupBoxes, with F6 and Shift+F6 through a shared SectionNavigator (#822, used by the Workshop too).
- **The junk box batch** (`junkbox/2026-10-25-batch`, merged `f6684ea8`):
  - #650 trace numbers in the invariant culture;
  - #584 the Slice menu count;
  - #693 the near-miss wording, and a layer that lets go on WM_ACTIVATEAPP;
  - #717 Manage Messages;
  - #705 the Hotkey Editor: Tab during capture, tab order, and a window description;
  - #753 Mode, Mute and Volume on Modern's slice row;
  - #463 the menu shortcut agreement test;
  - plus Noel's rulings: period and comma by context (a comma is a thousands separator while typing; leaving the field cancels the entry), and Shift+S anywhere in Modern.
- **#821, dialog tones**, merged `efc388f2`. JJFlexDialog.PlaysOpenCloseTones lets a window opt out; the radio list and "Searching for radios" do.
- CLAUDE.md: the desk-safe filter gains five classes (twenty-three, 352 tests).
- `debug-notes.txt` rewritten for this build.
- **Nightly published:** 4.1.16.2568 to the Dropbox top level at Noel's 21:47 word ("this can go to dropbox ... as nightly"); NAS archive verified.

**Codex, two checks, both earned:**
- Recorded QSOs got FIX FIRST. Blocker 1: Claude's `$Recycle.Bin` fast path weakened the never-permanent-delete guarantee; it was withdrawn, and the next delete measured 0.16 s, so the earlier 4.5 s freeze is still unexplained. Blocker 2: `Newest()` could pick a Save As FLAC.
- The junk box got five pass and two FIX FIRST (#693 focus loss, #463 test strength). All four blockers were fixed and benched.

**The agent:** round 3 was stopped by Noel's request when Claude Code's agent timer printed each tick on a new line under NVDA. Claude checked the worktree for a half-applied mutation and finished the round inline. Memory `feedback_background_agent_timer_floods_the_screen_reader.md`, corrected by Noel: agents are fine while he is present.

**Register:**
- Closed: #649 (already on main), #650, #584, #693, #717, #705, #753, #463, #821, #822.
- Opened: #823 (the control help audit, including dialogs whose labels get scraped), #824 (Customize Home, Settings tab, Ctrl+Up/Down plus the ordinal combo chain), #825 (decimal and thousands separator setting).
- The combo-reorder idea from 2026-10-20 had never been registered; it was recovered from the transcripts and saved as memory `project_reorder_by_ordinal_combos.md`.
- 431 open.

**Worktrees:**
- Nine merged worktrees removed, with their briefs copied to `agile/worktree-briefs-2026-10-25/`.
- Kept: `jjflex-jb803` (#803, two commits NOT in main; branch now on origin).
- `jjflex-base`, Jim's comparison tree with a broken worktree link, moved to the NAS `historical\dev-orphans\` with a README. The empty `jjflex-bug-bundle` was removed.

**Not done:** the changelog review of rounds 4 to 12 (Noel's "later today" did not come round); #820; the record-start sentence ("Recording to the computer"?) still unanswered; the Ogg reader's validation follow-up; MEMORY.md at 15.6 KB, restructure carried. Today's NVDA IO log was recycled by NVDA restarts before the seal (the archived pair is 5 KB and 8 KB).

**Cross-surface:** Freight Fate 16 unpushed (dirty 1), rigmeter 13 unpushed, Civ VI dirty 2, all unchanged today; pushing them is Noel's call. No Codex commits.

### Rigmeter snapshot — end of 2026-10-25
Main since midnight: 38 commits (Track 4's day of commits now merged), 119 files; work done +11,392 / -1,973 (net +9,419); C# +9,950 / -1,040, XAML +928 / -814 (the Settings re-indent). About 7.5 hours read aloud.

## END-OF-DAY SEAL — 2026-10-24 — THE RECORDER LANDS ON MAIN AFTER SIX BENCHED ROUNDS, TRACK 4 IS BUILT AND CHECKED, AND THE NIGHTLY GOES OUT

**Usage regime (until Sunday 04:00):** Codex Sol built every recorder round; Claude orchestrated, committed, fixed and checked. Claude total 84% at 15:18 (Noel's /usage); the Track 4 build then ran on Opus (~636k tokens). Codex weekly 10% to 16% across the day, resets Fri 10-30 13:42; Noel holds two banked Codex resets.

**Main (`13d92ed5`):**
- Merged the recorder (`172e3706`, `tape-deck/t3-computer-capture`, which contains track 2): Codex rounds 7 to 12 on top of rounds 3 to 6. Benched today in five sheets (for-noel/2026-10-24-bench-round7, -round8, -round10, -round11): the reference/VOX safety fix (the reference takes a VOX lease; Claude fixed an arm-pending race found on the bench, `abac5a8a`), the reference staying armed like the tone, VOX restored only after the transmit path drains, Record and play back's 120 s limit as its own quiet stop (Claude narrowed Codex's version, which had switched off the operator's timeout for every check), a narrow FlexLib patch exposing `Slice.RecordTimeRaw` (MIGRATION item 20, authorized by Noel), saved radio-take times, the Play last take label ("Play 8:35 PM take" / "Play October 23 take"), no Play last take with Monitor, the click before every playback, the Workshop's "active slice" wording. Containment proven for t2 and t3. Radios.Tests 5,415/5,415, WPF filter 288/288.
- CLAUDE.md: `RecorderRoundEightTests` joins the desk-safe filter (eighteen classes).
- `debug-notes.txt` rewritten (it was 2026-10-21 and listed three fixed bugs as known issues).
- **Nightly published:** 4.1.16.2519 to the Dropbox top level at Noel's 22:47 word ("Put it in as nightly, I'll let him know"); NAS archive verified. The tester `debug\` folder was NOT published.

**Track 4, `tape-deck/t4-recordings-dialog` (`C:\dev\jjflex-tdr4`, `6aafa15e`, NOT merged, NOT pushed):** Codex Sol designed the recordings dialog; Noel ruled every question (rulings at the end of agile/tape-deck-briefs/t4-recordings-dialog.md); Claude Opus built it in eight commits; a Codex Sol check found two deletion BLOCKERS (permanent delete possible through the shell fallback; a junction could expose files outside Recorded QSOs); a Codex repair fixed both, red-first against a real junction; Claude fixed a duplicated sentence the dedup test caught; a fresh Codex recheck says READY FOR BENCH. Bench tomorrow (for-noel/2026-10-24-bench-t4-pointer.md). Open: ASK-tape-deck-t4-mp3 (Noel's "I'd do that" answered two options).

**Filed:** #819 the radio keys itself ~0.3 s just after VOX is enabled (radio-side on a detailed capture; SC_MIC silent); #820 take testers' names out of the current files (~212 lines on main; history not rewritten; Noel 17:09). Decided: the recorder branch's one transient tester mention is not rewritten.

**Not done tonight:** the Loopback Check bench (sheet ready, for-noel/2026-10-24-bench-loopback-check.md); Track 4's bench; #820; MEMORY.md is 15.7 KB (the banner sweep found nothing new to archive; it needs a restructure, carried); the changelog fragment for rounds 4 to 12 is a draft for Noel; the JJ key layers and logger research readings.

**Tomorrow:** bench the Loopback Check and Track 4, then cleanup (Noel), maybe start sound processing. After 04:00 delete MEMORY.md's usage-floor line.

**Cross-surface:** Freight Fate 16 unpushed (dirty 1), rigmeter 13 unpushed, Civ VI dirty 2: all unchanged today, pushing is Noel's call. Codex runs today: recorder rounds 7, 7b, 8, 9, 10, 11, 12; Track 4 design, check, repair, recheck (all Sol, high; one session self-identified as gpt-6.1-sol). Claude agents: a plain-reading of the Track 4 design; the Track 4 build (Opus).

### Rigmeter snapshot — end of 2026-10-24
Main since midnight: 13 commits, 49 files; work done +13,071 / -2,329 (net +10,742); C# +12,501 / -2,233. Track 4's branch is not on main and not counted. Snapshot `historical\stats\2026-10-24-13d92ed5.json`.

## END-OF-DAY SEAL — 2026-10-23 — CODEX BUILDS THE RECORDER TO ROUND 6, LOCK SAFETY AND FOUR JUNKBOX FIXES LAND ON MAIN, AND THE MODEL RULES CHANGE

**Usage regime (Fable spent until Sunday 04:00):** Codex built and first-checked; Claude briefed, committed, merged and relayed. Claude total went 77% to 82% across the day. Codex's weekly window restarted twice on its own (OpenAI global resets, 22:20 Wed and 13:42 today); Noel's 05:04 Tuesday reset was his banked one.

**Main (`f89b33a5`, unpushed before this seal):**
- Merged after Noel's bench or his word: #802 (NVDA contractions), #788 (meters after reconnect), #801 (Logging mode from the keyboard), #656/#658 (one owner and a lock per radio's settings file; RadioInTheLoop fix), and the lock-safety branch (#571/#800) with its VOX round (bb47127d: `VoxPauseOwner`, the VOX note, spaced tones). Each Opus-checked: KEEP/MERGE.
- CLAUDE.md: models are proposed per track and Noel decides (no model by category); Codex runs Sol, Astra only when stuck; Fable has its own half-week cap; the merge-time WPF filter gains MetersReconnectTests, LoggingModeKeyboardTests and LockSafetyHoldTests (17 classes).
- `backup-claude-state-to-nas.ps1`: a machine other than the desktop gets its own NAS subfolder (for the laptop backup, owed).

**Recorder branch `tape-deck/t3-computer-capture` (`4dcd2e40`, NOT merged, NOT pushed):** Codex Sol rounds 3 to 6 plus main and the last two listen-back commits merged in. Play to air with intent, VOX paused through the shared owner with the radio's real reply (FlexLib's VOX setter has no reply handler), Audio Check records the transmit slice, Home record/play fields and lengths (now from the radio's `record_time`), F11 family, recorder beeps and speech settings, tape-deck clicks, short cut sentence, test tone disables VOX. Full Opus check: MERGE AFTER BENCH, 0 blockers, 11 follow-ups. Noel's evening bench passed 9 of 10, but found a SAFETY defect: **with VOX on and "Send the reference" ticked, the radio re-keyed itself through VOX 40 ms after unlock, into the empty port.** Merge held until round 7 fixes it. Also tonight: Claude hot-fixed a connect failure from round 6 (the record_time tap enabled FlexLib telnet tracing, which throws on the space-less `info`).

**Filed:** #812 Escape closes expanders (built), #813 Tune carrier only (built), #814 no-log-file dialogs, #815 F12 as emergency stop for every transmission, #816 key-conflict checker, #817 V toggles VOX and a JJ key slice layer, #818 key explorer by function.

**Research done:** logger modernization (Codex: the Logging-mode quick-entry pane is wired to no log session, so typed QSOs are likely never saved; a four-round sprint), JJ key layers (report ready for Noel).

**Not done tonight:** the nightly promote (paused by Noel until Don's complete audio build); the laptop Claude-state backup (Noel, tomorrow); the logger planning sweep; MEMORY.md is 15.7 KB, over the 12 KB seal threshold (archive sweep carried); `jjflex-456` has one uncommitted change in `Radios/Listenback/IqRadioCapture.cs`, origin unknown, left alone.

**Tomorrow:** launch round 7 (brief ready: for-codex/2026-10-24-recorder-round7.md; the reference/VOX safety fix first), bench, merge the recorder to main, publish Don's build for his Sunday microphone test.

**Cross-surface:** Freight Fate 16 unpushed (Noel stepping back from it), rigmeter 13 unpushed, Civ VI dirty 2. Codex runs today: lock VOX round (Astra), recorder rounds 3 (Astra), 4, 5, 6 (Sol), logger and JJ key research (Sol), plus the iterator lane's #802, #801, #788, #656/#658 (and round 2/3), #803 (unmerged, exit-code renumber owed).

### Rigmeter snapshot — end of 2026-10-23
Main only, since midnight: 15 commits, 47 files; work done +7,198 / -826 (net +6,372); C# +7,121 / -760. The recorder branch's 21 commits today are not on main and not counted. Snapshot `historical\stats6-10-23-f89b33a5.json`.

## END-OF-DAY SEAL — 2026-10-22 — LOCK SAFETY BENCHED, THE RECORDER BUILT BY CODEX, AND VOX FOUND KEYING THE PLAYBACK

**Main did not move today (839ac1a2).** All work is on four unmerged branches; nothing was merged, nothing promoted to
the Dropbox top level (no new main build; the branch builds are mid-bench), and no tester publish.

**Usage regime, ruled by Noel this morning, in force until Sunday 2026-10-25 04:00:** Fable spent (96% at 10:54), total
Claude 79% at 20:41 with a 92% floor; Codex does the coding and first checks, Claude checks on Opus or Sonnet only. Codex's
weekly window reset at about 20:22 (47% before). Detail: memory `project_fable_rationed_until_2026_10_25.md`.

### Per branch
- **`feature/456-iq-listenback`** (`C:\dev\jjflex-456`), listen-back round 14, 5 commits today, benched by Noel and
  **DONE**: tone controls hide when the tone is off (an untick bug found and fixed on the bench), the comparison box is
  remembered per radio and now sits just before Listen method, takes of different kinds refuse in one sentence, setup
  changes are named before the numbers, the automatic comparison stays inside this session (ruled 07:10), "1 watt".
  #809 logged: the tone warning is replayed after a take ends.
- **`junkbox/571-800-lock-safety`** at `66325a66` (`C:\dev\jjflex-jb571`, iterator lane, Fable then Opus), 20 commits:
  the five-second hold after a reflected-power cut, held Shift+Space toggles once (#800). Codex first check (6 blockers),
  two Opus re-checks, MERGE. **Benched 19:44-19:58: passes under NVDA and JAWS.** Noel's answers to all its questions
  are in its report. **Not merged yet:** a small VOX round first (the VOX note is lost when the cut sentence is flushed;
  the off tone is buried under the alarm; play the on tone when VOX returns; a quiet tone when the hold ends), and the
  two approved one-line changelog bullets replace its long draft. #810 filed (critical alarms play with sounds off,
  own checkbox, default on), for after the merge.
- **`tape-deck/t2-recorder-controls`** (`C:\dev\jjflex-tdr2`), the slice recorder controls: built by Opus; Codex
  Astra first check found a re-key-after-Stop race (B1) and 8 follow-ups; Codex repaired twice (`3ae8b4f3`,
  `5ba2e9d8`); a narrow Opus re-check confirmed B1 fixed and found the disconnect deadlock that round 2 fixed.
  **Do not push this branch as is:** its first four commits carry tester provenance in comments (removed from the
  tree, not from history). Squash or rewrite before any push.
- **`tape-deck/t3-computer-capture`** (`C:\dev\jjflex-tdr3`), the computer recorder engine, built by Codex Sol
  (`14c0cd2f`): FLAC capture (radio audio 24 kHz default, what-you-heard 48 kHz), in-app FLAC playback, Save As to
  FLAC/WAV/MP3/Ogg Opus/HE-AAC M4A, libFLAC 1.5.0 packaged. Track 2 merged in (`60f25b4d`) for one bench build. Only 3
  new tests; the capture queue and gap silence are untested. Not pushed, same reason.

### The evening bench's findings (`JJFlex-private/planning/for-noel/2026-10-22-bench-lock-safety-and-recorder.md`)
- **Slice Play keyed the 8600.** Codex research, then Noel's controlled check at 20:36: **VOX was on**, and the radio
  plays to air when keyed, so the playback tripped VOX. With VOX off, play is clean. Ruled: play to air is wanted now;
  local play suspends VOX through one per-radio VOX owner shared with the lock-safety hold. Memory
  `project_flex_slice_recorder_facts.md`.
- The Audio Check's Record and play back (Don's mic check) works with VOX off, but records the ACTIVE slice, not the TX slice.
- Home: a record field on each slice line with its length ("Play slice recording, 12 seconds"); #811, Ctrl+Tab never
  stops on Home's slice strip.
- Build A stopped taking keys after the bench; a heap dump is in the session scratchpad, not analysed.

### Track 3's six recording decisions, all ruled (end of `for-claude/2026-10-22-tape-deck-t3-research-report.md`)
- The radio's own audio by default.
- FLAC.
- Mono or stereo, selectable.
- Gaps kept as silence.
- Save As converts.
- The folder is "Recorded QSOs".

### Next (Friday)
1. Codex: the lock-safety VOX round, then Noel's merge.
2. Codex: recorder round 3:
   - the VOX owner and play to air;
   - record the TX slice;
   - the Home strip field and lengths;
   - #811;
   - the refusal sentence.
3. If stuck: functional fixes or the small safety items.

### Cross-surface
- The iterator (separate window) ran the lock-safety lane.
- Codex ran seven jobs, logged in `codex-evaluation.md`.
- Freight Fate: 16 unpushed. rigmeter: 13 unpushed. Both are Noel's call.
- Rigmeter on main shows nothing today. The branches above total about 13,800 insertions across 49 commits.

## END-OF-DAY SEAL — 2026-10-21 — THE JUNKBOX LANDS ON MAIN, LISTEN-BACK TO ROUND 13, AND A BENCH THAT FOUND TWO TRANSMIT-SAFETY DEFECTS

**Written 2026-10-21 at about 21:20.** Covers midnight 2026-10-21 to now; the previous seal was `d9a079cf` (2026-10-20
22:37), so this is a one-seal day. Main gained 22 commits; `feature/456-iq-listenback` gained 2.

### What the day produced

- **The junkbox merged to main** (`d45deb11`, 18:55, Noel: "merge first and press after"): eleven fixes and the layer
  keys from `junkbox/integration`. The morning finished #778c (push to talk from dialogs, Escape unkeys first, Tab
  refused in a layer) in three repair rounds; Codex re-check 3 said MERGE once the dialog lock was removed rather than
  guarded, on Noel's 10:55 "wait for the bench". Seven changelog fragments and #778's were folded in Noel's own wording
  (`2478ebfe`, `cdea6ea7`). `00b2573c` adds the four junkbox test classes to the merge-time WPF filter (fourteen classes,
  208 tests). All eleven junkbox branches were proven contained; the jb778c, jbint and jbfold worktrees are removed and
  their briefs kept in JJFlex-private.
- **Help pages follow the changelog rule (Noel 18:43-18:44):** one sentence per key; edge cases go in the register.
  `8a85ca12` names Alt+Shift+Space as the system-wide lock, makes the digit bullet true, and says Ctrl+Space works in
  dialogs.
- **#456 listen-back, rounds 12 and 13 on `feature/456-iq-listenback`, both benched by Noel on the 8600:** round 12
  (`9566f14a`) made close-together takes clean (the late prior-stream packet is no longer zero-filled), muted the slice
  before the click, started playback sooner, and made the comparison heard. Round 13 (`e0815a16`) speaks a difference
  under half a dB as no change, in full sentences, queued after the take summary, with separate subjects for
  take-against-take and received-against-sent. Noel: "It works." A voice-against-voice comparison was clean tonight.
- **Tape Deck Ragchew Replay** (the listen-back upgrade): plan and five track briefs drafted (`agile/tape-deck-*`), not
  launched. Track 1 gained four items tonight: the comparison box remembers, the tone controls hide while the tone is
  off, the comparison box moves up the tab order, and every take records its source (tone, reference or voice, plus
  mic profile and input), refusing unlike comparisons and naming a mic change (ruled 20:17-20:18). A required SmartLink
  check on Don's 6300 joined its bench steps.

### Tonight's bench (main, Noel's 8600, NVDA at IO 12): `agile/junkbox-press-results-2026-10-21.md` in JJFlex-private

Every layer refusal step passed. The findings, all in the register and ordered at the top of the junkbox queue:

- **TRANSMIT SAFETY, #571 (ruled 20:47): a Shift+Space 149 ms after the reflected-power cut re-locked into the same
  fault**, sending 25 W back into an empty port for two more seconds, and the "Transmit stopped" explanation was
  withdrawn unheard. Fix: a short fixed window after a cut in which the lock repeats why instead of keying, lifted at
  once if the antenna, power, band, frequency, tuner or amplifier changed.
- **TRANSMIT SAFETY, #800 (ruled 20:46): a held Shift+Space on Home toggled the lock on every repeat**, eight lock/unlock
  pairs in under a second. A held press must be one toggle. Pre-existing on main. Tonight's trace has no KEYTIME lines
  (no detailed capture was running) and KEYROUTE doesn't log IsRepeat, so how NVDA delivered that hold is not
  established.
- **#801, new: Logging mode is dead from the keyboard.** `KeyCommands` reads the VB `ActiveUIMode`, which logging
  enter/exit never update, so every Logging-scope key is "key not found", Ctrl+Alt+L never opens the full log form, and
  Ctrl+Shift+L can't leave. Way out today: the Mode menu.
- **#802, new: under NVDA every contraction is split** ("can t") because `NvdaCompletionChannel.Escape` writes `&apos;`
  into SSML text, in since `831d9131` (2026-09-06).
- **Rulings:** layers work from other programs with Prism speech and a floating indicator for sighted users (#749,
  option one); typed numbers wherever a layer function takes one, with a lone 0 still jumping to centre (#778); Alt
  and F1 refused inside a layer (reverses the 06:29 keep); naming the key pressed at Chatty, with a setting to turn it
  off. The knob bench waits until the knob can be connected and tune (#520).
- **A process miss, filed in memory:** the refusal steps were regression a SendInput run could have done. Press lists
  are triaged from now on: keying, screen-reader timing and judgement go to Noel; the rest is harness-run. No
  contortion steps (holding a chord while Alt+Tabbing).

### Nightly promote: DONE on Noel's ruling (21:11)

Noel: "It can probably do a nightly promote this time. These are small changes." **The NAS had no debug build since
4.1.16.2208 on 2026-10-03**, so `build-debug.bat` ran twice: once with the stale `debug-notes.txt` (still describing
the 10-03 VOX fixes), then with Noel's approved replacement (`7801e077`, approved 21:13). **4.1.16.2435 is promoted**
to the Dropbox top level; zip hash matches the NAS copy, 430 entries. Its NOTES name the known issues: the two safety
defects, the logging keys, the split contractions, and that the dialog keys are checked under NVDA only, with the JAWS
presses first thing 2026-10-22. Noel at 21:13-21:14: nightly notes need his approval only for a major nightly Don
will read.

### Codex today

Eight runs, about 1.61 million tokens: listen-back rounds 12 and 13 with their review fixes (`gpt-6-sol` high) and
four #778c checks (`gpt-6-astra` high). Commits carrying the Codex trailer: 2. All logged in `codex-evaluation.md`.

### Cross-surface activity

- Main: 22 commits. `feature/456-iq-listenback`: 2, pushed. No other worktrees remain.
- Memory: 8 entries written or changed. The Tony-present rule for Don's radio is lifted (archived); the JJ-layer rule is
  corrected to "every function also on the JJ layer, quick functions also get a flat key"; new rules on help-page
  length and on bench lists.
- The iterator drafted the #571/#800 lock-safety brief at 21:14
  (`agile/junkbox-briefs/2026-10-21-track-571-800-lock-safety-DRAFT.md`): one Fable track in two phases, the second
  waiting on the JAWS measurement. Not launched; four questions for Noel open it.
- Freight Fate: 16 unpushed commits, 1 dirty file. Civ VI Access: 2 dirty files. Pushing those is Noel's call.

### Seal checks

Dependency advisories: none (32 projects clean). Memory drift: 90 path and 56 symbol candidates, none from today's
entries. MEMORY.md is 15.3 KB, over the 12 KB seal threshold; its trim stays on the can-wait list. Codex instruction
tests 5/5; Codex loads AGENTS.md; sandbox healthy. CLAUDE.md's filter paragraph re-measured: fourteen of twenty-seven
classes. NVDA logs archived to JJFlex-private.

### Next

First thing 2026-10-22: the five JAWS presses and the JAWS measurement (`junkbox-press-results-2026-10-21.md`). Then
Noel reads the lock-safety brief; then more junkbox waves and the Tape Deck tracks.

## END-OF-DAY SEAL — 2026-10-20 — LISTEN-BACK HEARD ITSELF, SEVEN JUNKBOX MERGES, AND "IT'S RARE" OVERRULING THE MERGE BAR

**Written 2026-10-20 at about 22:40.** Covers the window from the previous seal's commit (`150f64be`, 2026-10-19 night) to
now. Main itself gained no commits today except this seal; all the code is on `feature/456-iq-listenback` (pushed) and
the `junkbox/*` branches (pushed by this seal).

### What the day produced

- **#456, listen-back, rounds 7 to 11 on `feature/456-iq-listenback`, all benched by Noel on the 8600:**
  - **Round 7 (`fd387bd4`): the loopback was silent because the radio sends exact digital zeros to an ears slice on the
    SAME transverter port it transmits from.** The ears moved to the other port (XVTB) through a shared chooser
    (`OtherTransverterReceiveInput`). Noel heard himself: "worked a treat".
  - **Round 8 (`cee9031c`)** plus Claude's fix: the off-air gain applies to the off-air render only.
  - **Round 9 (`c41882da`):** the off-air restore puts back every setting the shared setup changed (round 7 had left
    slice A muted, a regression Claude's round-7 review missed); SmartLink refuses an off-air take at once; +30 dB.
  - **`ad1552aa` (Claude, from the 13:46 bench): playback never ended.** NAudio's `MixingSampleProvider` drops an input
    on its first SHORT read; the end signal waited for a zero read. Round 9's test read its own input to zero and pinned
    the wrong assumption; the new test uses a real mixer and was shown failing on the old code.
  - **Round 10 (`e11c95f5`):** "Hear yourself during the take" (default off, ruled 14:02); the ears ask the radio
    `display pan rfgain_info`, which answered **-8 to 32 in steps of 8**, so 32 is the top; Compare falls back to an
    overall average for live speech (Noel: two live takes never line up).
  - **Round 11:** **`5da42d4c`: a second take in a row now works.** The refusal Noel hit at 22:02 was stale FlexLib caches after the previous take's reply-only raw restore, confirmed by a test that failed first: take two would have saved `XVT-A` as the antenna to put back. Setup now goes by raw command with checked replies and true prior values come from the reply-proven restore. Also the tape-deck click, brighter/darker wording, "Tell me how my sound changed compared to my last take", and a copyable take-measurements box (LUFS, dBFS). Not yet benched.
- **IQ over SmartLink is dead at the vendor:** the radio accepts the stream and sends nothing; FlexRadio says there is no
  plan to provide it. Remedies are a tailnet or VPN connecting as local (#786) or Connect.
- **The noise sprint became the audio processing sprint** (`agile/noise-floor-quartet.md`): transmit EQ, expander,
  de-esser, transmit NR, Clarity, AetherSDR parity, and now the off-air take plus Compare as its measuring tool, and
  per-take analysis (LUFS, dBFS, balance, punch, splatter, hum, sibilance).
- **New register entries #784 to #796**, including #794 (an off-air take using Reference Audio as its source, Noel's
  flow) and #795/#796 (rare follow-ups split out of merges). #787 gained Noel's idea to put the slice recorder on Home,
  the JJ key layer and the menus, with a Save.

### The junkbox iterator lane — second day

Merged into `junkbox/integration` (NOT main; the wave merge is Noel's call): **#686 + #649, #410 + #312, #778b, #639,
#520, #469, and the #686 follow-up** (`bff65c77`). Every branch is contained in integration. Lane Codex spend:
6,007,712 tokens. #469 and the #686 follow-up merged over Codex's DO NOT MERGE on Noel's rulings that the remaining
blockers were rare; #520 was parked, then unparked on his "wait until the knob calms down" ruling.

### Rulings that change how we work

- **Noel 22:15: every brief asking for a merge verdict states how often its cases happen** (`for-codex/README.md`). A
  sub-second stop-then-restart race on a borrowed radio is a follow-up unless shown on an ordinary path. Noel: "we're not
  headlining stuff that's likely to happen every 3.7 billion years".
- **Noel 22:16-22:17: a question written to a for-noel file is not a question asked.** #778b's five layer-key questions
  sat unasked for a day. The working window puts every queued question to him in conversation, one at a time.
- **Rare cases point to the manual fix** (#469 "Rube goldberg"); **"did the radio take it?" is send, verify later,
  speak only on refusal** (the full-duplex pattern, #686).

### Codex today

Listen-back rounds 7 to 11 on `gpt-6-sol` high (round 10 about 391k tokens, round 11 about 371k); the lane's
verify and re-verify runs. Commits carrying the Codex trailer: 6. All logged in `codex-evaluation.md`.

### Cross-surface activity

- Main: no commits before this seal. `feature/456-iq-listenback`: 5 commits before round 11, pushed. `junkbox/*`: 65 commits
  on integration, pushed tonight.
- Memory: 16 entries written or changed today (all by this window), all indexed.
- Freight Fate: 16 unpushed commits, 1 dirty file; Civ VI Access: 2 dirty files; rigmeter: 13 unpushed (no remote).
  Pushing those is Noel's call. No activity in jjf-data or jjflexible-connect.
- Dropbox nightly promote: SKIPPED. Today's only testable changes are on unmerged branches with transmit-path work
  benched only on the 8600; main is unchanged.
- Memory index: MEMORY.md is 15.1 KB, over the ~12 KB seal threshold (unchanged today); two resolved entries reachable from no index were added to the closed-history index. A trim is owed.
- Vulnerability check: none. Memory drift: no new path flags beyond the AetherSDR survey's known clone paths. Codex
  instruction tests 5 of 5; no sandbox setup error.
- Left in `for-codex/` (not in `done/`): the #456 round briefs (completed via `codex exec resume`, which does not move
  them) and four older briefs that predate the lane.

### First thing tomorrow (Noel's order)

1. **#778b's five layer-key questions, one by one in conversation:** Alt and F1 inside a layer, push to talk in a
   dialog, Tab on Home, band and message keys, the fine-step sentence.
2. **The junkbox merge cleanup questions**, gathered by the iterator into `for-noel/junkbox-queue.md`, then put to him.
3. **The integration-to-main merge**, on his word, with the keyboard audit (#778b and #520 change key behaviour).
4. **The slice recorder fact-finding on Don's 6300**, receive only, never keyed (#787).
5. Round 11's bench: two off-air takes back to back; the tape-deck click; the automatic comparison; the take details.

### Rigmeter snapshot — end of 2026-10-20

Main had no commits today, so these are per branch, measured from midnight:
- `junkbox/integration`: 65 commits, 18,248 insertions, 5,336 deletions, net +12,912 across 75 files (C# +18,006
  -5,211). About 10.6 braille volumes, 13.3 hours read aloud.
- `feature/456-iq-listenback` before round 11: 5 commits, 1,870 insertions, 274 deletions, net +1,596 across 34 files.
  Round 11 (`5da42d4c`) then added 9 files, about 351 insertions and 68 deletions.

## END-OF-DAY SEAL — 2026-10-19 — LISTEN-BACK TO ROUND SIX, THE CLIENT ID MERGED, AND A RADIO THAT NEVER ECHOES FULL DUPLEX

**Written 2026-10-19 at 21:20.** Covers the window from the previous seal's commit (`c4343d99`, 05:21) to now.
Rigmeter's "today" counts from midnight and so includes that seal commit, which was docs only.

### What the day produced

- **#782 is on main (`61dac225`, 17:56): JJ Flexible tells the radio who it is**, with a saved GUI client ID per
  radio. Benched on the 8600 over LAN and SmartLink before the merge, and bench step 1 passed on both. **It stays
  OPEN** for two things: one returning connect in five got no ping ACK (the send needs logging), and the refusal
  path is untested. The bench sheet's step 4 could not be run, because JJ Flexible is single-instance for an
  ordinary launch.
- **The FlexBase partial-class split merged (`defbf746`, 09:35).** Fourteen regions moved into their own
  `FlexBase.*.cs` files, Codex verified it, and the source-guard tests now read every partial. Code in these files
  is now cited by symbol, not by line number (`6d12b9f7`).
- **The sentence guard got stricter in five commits.** It now asks the C# parser what a comment is. It skips only
  text that every possible combination of build symbols switches off, and Release builds define `RELEASE`. It also
  reads MSBuild response files. Each step came from a Codex re-verify finding.
- **#456, listen-back, went through six rounds on `feature/456-iq-listenback` (`bda589ea`, pushed).** Steps 1 to 3
  landed at 12:36, with repair rounds at 13:13, 13:52, 18:29 (round 4), 19:54 (round 5) and 21:10 (round 6).
  Rounds 4 to 6 came from the bench:
  - **B1, a stale first IQ packet.** It is now discarded only if the next two packets agree.
  - **B2/R4-3: the radio NEVER echoes `full_duplex_enabled` to the client that set it.** Measured twice. That is
    why FlexLib's own setter is optimistic.
  - **B3, the listening slice and pan were never tuned.** The vendor setters skip the send when the local value
    already matches, and swallow the reply. Round 5 sends raw `slice tune` and `display pan set` commands and logs
    each reply.
  - **B4, the radio hung and needed a power-supply cycle.** Causation is unproven.
- **Measured from a separate read-only client: a repeat `sub radio all` on a subscribed connection returns reply 0
  and NO status.** A repeat `sub tx all` resends only part of its status (2 of 8 lines); a repeat `sub xvtr all`
  resends. So the app's own connection can never read full duplex back. Round 5's read-back would always have
  timed out, and it would have broken the shipped Loopback Check.
- **Noel's proof ruling, ~20:50 (filed under #456 and #783):** a reply of 0 is the proof. The app updates its state
  and speaks at once, and a nonzero reply is spoken as refused. On LAN only, a quiet read-back on a separate
  connection speaks only if the radio disagrees. SmartLink skips it. Round 6 builds exactly this.
- **#783 is new: a full duplex control.** It lives in the Transmission expander and the Transmit menu, and on
  `Ctrl+J, Ctrl+X`. Built in round 4.
- **"I've checked, clear it" stays** (Noel: "yes, keep it for sure") until cleanup that cannot be confirmed is fixed.

### The junkbox iterator lane — first night

- **#778, half one, merged into `junkbox/integration` (13:21):** a key a value layer does not take stays in the
  layer.
- **#777 merged (19:16):** profiles on a radio that is not yours are refused, and "saved" now means sent.
  - The refusal covers Save, Delete, Select, and the transmit and microphone profiles.
  - Checked by Codex in several rounds (verify, then re-verifies through `reverify4`).
- **#778b (layer exits) is PARKED, not merged.** Round three's Sol check found B4: with sounds off and verbosity
  Off, a refused push to talk is silent, while the new help text promises words. **Noel answered at 21:18**: speak
  at every level when the tone cannot play. **Round four runs tomorrow** (ruled 21:17): an Opus repair of B4 and
  F1, a test that checks past the speech gate, and a narrow Sol check.
- `junkbox/integration` is at `6a81ac4f`. None of the four junkbox branches had been pushed. This seal pushes them.
- Spend ledger (in `ITERATOR-LANE-HANDOFF.md`): **Codex 1,555,256 tokens** over nine runs, and **Claude subagents
  4,107,296**. The #456 arc's Codex total is **2,095,721** (round 4: 333,337; round 5: 429,116; round 6: 220,102).
  **Tier ruling, 18:15:** repairs go to Opus or Sol. Astra or Fable only when a frontier model hasn't already
  covered the ground, or when a pass is troubled.

### Cross-surface activity

- **Main:** 41 commits since midnight. **`feature/456-iq-listenback`:** 44. **Junkbox branches:** jb777 45, jb778 31,
  jb778b 52, integration 46. Those counts overlap, because the branches share history. **`refactor/flexbase-partials`:**
  22, merged. The Sprint 48 worktrees were idle.
- **13 commits carry the Codex trailer.**
- **Still in `for-codex/`:** the brief `2026-09-29-build-638-ownership-at-connect.md` (carried over, not
  started), plus Claude's ANSWER files for #456 rounds 1 to 6 and older ones.
- **Planning written today:**
  - `SPRINT-CLOSEOUT-45-TO-48.md`: all four sprints are merged, but none of the post-merge cleanup is done for 46,
    47 or 48. That means test matrices, a joint keyboard audit, and an x86 build (none since 2026-08-21).
  - Draft test matrices for Sprints 46 to 48, with a reconciliation report.
  - The AetherSDR DAX IQ facts.
  - Listen-back design compared against the code.
  - Bench sheets in `for-noel/`.
- **Memory written or changed today:**
  - a closed blocker does not tell its entry
  - hub files are owned by neighbourhood
  - Delete removes the selected item (Noel's ruling, #774)
  - a bare path reads as a command
  - don't restate settled facts to him
  - the Opus 5.5 1M pin
  - the worktree-build firewall block
  - one reviewer per artifact
  - the DAX IQ findings (the same-SCU note softened)
  - new tonight: a counted say is not a heard say
- **Other repos:**
  - AetherSDR: 2 upstream commits. It is a research clone.
  - Freight Fate: **16 unpushed** on `feat/career-1.9`. Pushing it is Noel's call.
  - Civ VI Access: 2 dirty files.
  - rigmeter: 13 commits, with no remote by design.
- **Infrastructure:**
  - `radio-command.ps1` is in JJFlex-private (`409342b`). It is a narrow, allowlisted script for writing to the
    radio, and it never keys. **Noel still has to add its permission rule himself.** Claude was denied writing to
    the radio and did not work around it.
  - A Windows Firewall Block on a never-run worktree exe hid LAN discovery. Noel flipped it. There is a memory
    entry for it.

### Seal checks

- **Nightly Dropbox promote SKIPPED, on Noel's instruction.** Claude's reading of why that is right: main's new #782 changes connect behaviour, and its
  refusal path has never been exercised. The NAS archive is unaffected.
- **Vulnerability check:** 32 projects, 0 vulnerable.
- **Memory drift:** 88 paths and 56 symbols. Nothing new beyond expected false positives (bare names outside the
  walked trees, and the deliberately excluded credential file).
- **MEMORY.md:** 15,140 bytes, which is over the ~12 KB seal threshold. Trimming it is carried over.
- **Archive sweep:** five bannered entries, three already archived. The other two are the partial or resolution
  entries noted at the last seal.
- **3f:** CodexInstructionFileTests and IntegrationPassInstructionTests passed 5 of 5. The Codex prompt carries "Claude
  Code leads this". There is no sandbox `setup_error.json`.
- **AppData backup:** 51 files, 0.05 MB, with 25 connection profiles (7 on 2026-10-17). CLAUDE.md's figure of 32
  is stale.
- **NVDA logs archived** to `nvda-logs/2026-10/2026-10-19-nvda.log` and `-nvda-old.log`. The live log had 2,864
  Speaking lines, so it was armed.
- **Stale guidance to fix:** Agent.md and memory still describe the own-handle fence as the default, but #782
  changed the station phase to wait for a post-connect fence. Fix that next session.

### Tomorrow

- **The iterator runs at full speed.** The first item is #778b round four.
- **Round-6 listen-back bench on the 8600.** Codex's report holds the sheet ("Round 6 bench sheet for Noel"). Check:
  - the full duplex control confirms on reply 0
  - the LAN probe
  - no client-joined announcement from the probe
  - speech timing
  - the keyed Loopback Check (Noel only)
- **Clarity, #736.**
- **The listen-back goal is Don's 6300 in half duplex, over SmartLink.** Noel's guess is that it needs one free
  slice, and he says not to take that as settled. Capturing IQ while transmitting was measured on 2026-08-09 on the
  8600's transmitting SCU, with full duplex off. Keying on Don's radio needs Tony present.
- **#782:** log the ping send, so the missing ACK can be read.

### Rigmeter snapshot — end of 2026-10-19

Main only, so the #456, #778, #778b and #777 branches are not in these figures.
- **41 commits, 116 files.**
- **Work done:** +21,167 / −13,206, net +7,961. Nearly all of it is C#: +20,762 / −13,194 across 107 files. The
  FlexBase split's moves inflate both sides.
- **Repository size change:** net +7,961 across 113 files.
- **For scale:** 11.0 braille volumes, about 12.7 hours of read-aloud.
- **Snapshot:** `historical\stats\2026-10-19-61dac225.json`.

## END-OF-DAY SEAL — 2026-10-18, SEALED 2026-10-19 — THE JUNKBOX READ, TWELVE RULINGS, AND A MEASUREMENT THAT WITHDREW ITS OWN RECOMMENDATION

**Written 2026-10-19 at 05:15.** Covers the window from the previous seal's commit
(`9be61032`, 2026-10-18 00:35) through this morning. **Delta measured from `9be61032`**, not
from midnight, so the previous seal's own post-midnight session is not counted twice. Sealed on
a Monday morning because the working session ran 2026-10-18 evening and was still open.

### What the day produced

**The junkbox got READ, and that is the whole day's headline.** Nine delegated readers read
**225 register entries against the code** rather than against themselves. Every one now carries
a dated `READ 2026-10-18` block giving what has already shipped, what remains in one briefable
line, whether its blocker still holds, and the files it touches. Conservation was reconciled in
both directions: 225 reported, 225 filed, nothing reported that was not filed and nothing filed
that was not reported.

**Verdicts: 201 FINISH, 12 RULING, 8 CLOSE, 4 not-junkbox.** The classification pass earlier the
same day had gone over all 475 open entries, closed 81 and archived Sprint 45 — so the read ran
against a register that had already been cleaned once, and still found this much stale state.

**All twelve rulings were taken from Noel the same evening.** Seven were his outright: an
Amplifier section in Settings with three connection kinds rather than two; the key drops when the
radio drops (*"if the key drops, you know you're not talking"*); inside JJ Flexible the ordinary
transmit keys work everywhere, including in dialogs; `F` speaks the TRANSMIT frequency, with a
three-value setting — Active, Transmit, or Both; the radio is the source of a profile on a radio
you own and the local copy exists to save on close; three menu labels, which turned out to be
five announcements; and focus owns the braille display. One was settled by consequence, three
were Claude's within granted authority, and one was half-and-half — filed as a `PART-RULED`
correction saying so.

**The unblocking sweep is the day's most expensive single finding.** Four entries carried a
standing *"Blocked on #125"* line between **19 and 59 days** after that blocker had closed or had
turned out never to apply. The readers' own blocks said the blocker was stale; the entry's
STANDING line still said it was blocked, and a standing line is what the next agent sees first.
That is work that was buildable for two months and was never offered to anyone. Four standing
lines rewritten, in both directions, and `#772` — an Amplifier section in Settings — created to
carry the half that genuinely remained.

### The track split, measured — and the premise it killed

**File-disjoint partitioning of this work is not difficult, it is impossible.**
`Radios/FlexBase.cs` is named by **55 of the 201** finishable entries; twenty files are claimed by
five or more; and excluding every registry file AND all the mega-hubs, **103 of the 201 are still
ONE connected component.** The plan had been built on grouping by files, so that premise is gone
and merge safety has to come from elsewhere.

What the numbers do support: **76 entries touch no contested file at all**; 125 touch at least one
of twenty hubs; roughly **25 to 30 tracks** at seven or eight entries each, with **12 to 15 able
to run at once**. The registry files leave the tracks entirely — each track writes a changelog
and keyboard-reference fragment and integration merges them once, which also turns the keyboard
audit into ONE deliberate pass instead of twelve partial ones. Waves, each merged and verified
before the next starts, with Codex verifying each track. **This is a programme, not a sprint**,
and saying so is what stops it ending with two tracks unmerged and nothing flagging it.

**The `FlexBase.cs` region measurement came back negative, and the recommendation it was run to
support was withdrawn within the hour.** Resolved from the SYMBOLS each entry names — not line
numbers, which nine readers warned are drifting — against the 1,229 member declarations in the
file: 53 of 55 resolve, the **median entry's symbols span 16,884 lines of a 24,958-line file**,
and only **5 of the 43** entries naming two or more keep all of them inside any 2,000-line
window. No cut into partials would separate these entries.

**The negative result improved the plan rather than damaging it.** The measurement cannot tell
reading from editing — which is exactly why 22 of 53 entries land in the top band, where `Name`,
`Radio` and `theRadio` are named by nearly everything, and those are reads. And **git merges by
hunk, not by file**, so two tracks editing one file ten thousand lines apart do not conflict. Hub
ownership becomes **neighbourhood ownership**: a track's brief names the symbols it may edit, two
tracks may hold `FlexBase.cs` at once when their neighbourhoods are disjoint, and the concurrency
ceiling therefore goes UP. The partial-class extraction stays worth doing for readability, on its
own schedule, off the critical path.

### The repo

**10 commits on `sprint48/track-a`, +1,053 / -142 across 20 files**, 1,050 of those lines C# in 15
files. Codex's `#745` completion merged (one ladder with three callers, the tier-aware seams and
the queued-target fix), the diversity/ESC split finished with the licence gating one of them as
measured at the radio, and a duplicated marker key hoisted to one seam with two callers after
`IntegrationPassDedupTests` caught it. The sprint procedure's six-track ceiling was dropped —
Noel, 2026-10-18: twelve have run at once.

**Four verified-false guidance claims corrected, and one deliberately NOT acted on.** The Codex
default model is `gpt-6-sol`, not `gpt-5.6-sol` (config.toml is what Codex loads); the "both
models default to `low`" claim was replaced with *never rely on the model's own default — pin the
level*, recording that both readings are dated readings of someone else's product; and two
`MIGRATION.md` vendor paths pointed at a `FlexLib/FlexLib/` directory that does not exist.
**The desk-safe test filter was left alone on purpose**: it covers ten of twenty-three
`JJFlexWpf.Tests` classes, several unlisted names are dialog-named, and adding one blind puts
windows on the operator's live desk mid-session — the exact harm that section exists to prevent.
The CLAIM was corrected and the gap named honestly instead.

### Cross-surface activity

- **`sprint48/track-a`** — the 10 commits above. Clean tree at seal. Six Sprint 48 worktrees
  (`48b` through `48g`) all sit at their own heads, idle, nothing uncommitted.
- **`jjflex-codex` worktree** — idle on `codex/745-diversity-esc`, now merged. Holds an untracked
  `BRIEF.md`; **left in place deliberately**, same reasoning as TRACK-INSTRUCTIONS files.
- **JJFlex-private: 42 commits**, the register at 405 entries and roughly 2.95 MB, carrying 225
  dated READ blocks and 13 dated RULED blocks. `open-tasks-summary.md` regenerated at 19:30 and
  verified fresher than `tasks.md` by mtime, so step 3c-bis needed no rerun.
- **The noise sprint ran in its own window and produced about 25 of those commits** — step-zero
  contracts, a clean-window reading, and nine rulings of its own (named settings with descriptors,
  no jump on engine dropout, direct keys and favourites across both sides, day-one default engine,
  CW/digital auto-disable, GPL-2.0-or-later helper, public helper repository, warm-up cross-fade,
  new spectral windowing with old profiles converted on load, DeepFilter standing in while the
  NVIDIA card is absent). That window correctly did not write `tasks.md`; its register items are
  queued in `for-claude/2026-10-18-noise-window-for-register.md`.
- **Codex** — one trailered commit (`53c3ba77`), logged in `codex-evaluation.md` with its outcome
  and the one defect caught at the merge. **Tokens were not captured**, which that entry says
  plainly: an evaluation log without cost can say a run was worth having but not what it was
  worth.
- **Freight Fate and Civ VI Access: both idle on 2026-10-18.** Freight Fate sits on **16 unpushed
  commits** and one dirty file; Civ VI has two dirty files and nothing unpushed. Pushing those is
  Noel's call, not a sealing session's — the NAS dev mirror covers durability.
- **rigmeter: 13 unpushed commits and no remote**, unchanged; its only copies are this machine and
  the mirror.
- **Two untracked reports** were sitting in `for-claude/` from the noise window (the NVIDIA AFX
  terms research and the step-zero clean reading) and are committed with this seal.

### Decisions and scope changes

- **The junkbox programme runs BEFORE the move to FlexLib 4.3**, agreed by Noel. The cheap
  pre-commitment check is still owed: whether 4.3 moves the APIs the 201 entries call.
- **Codex's role on this programme is verification, not bulk coding.** The evaluation log's
  evidence: 0 tracks completed, 9 real defects found that Claude missed, 0 false alarms, and 3 of
  3 reviews ending DO NOT MERGE on tracks that had each reported themselves complete with a green
  named test project. `codex exec` cannot commit at all — its sandbox keeps `.git` read-only.
- **Hub files are owned by neighbourhood**, per the measurement above. Filed as a memory entry.

### What this seal is leaving open, stated rather than buried

- **MEMORY.md is 15,140 bytes against a 12 KB seal threshold, and the threshold is no longer
  reachable under the triage rule as written.** The "Always applies" section alone is **7,325
  bytes, 48.4% of the core**, and those are reflex rules that by the stated rule cannot move one
  hop. Even moving ALL of Current State (1,965 bytes) leaves 13,175. The core is still well short
  of the 19.5 KB warning and the ~24.4 KB hard limit, so nothing is at risk — but the number to
  act on needs re-deriving, and that is a decision for Noel rather than a restructure performed
  quietly at 5 AM.
- **The archive sweep's honest yield this seal was ZERO.** Six banner-stamped entries, five
  already archived, and the two that remain live (`project_daxiq_iq_findings`,
  `reference_rim_remote_access`) are **partial** supersessions whose index lines still state live
  rules and which still have live inbound links. Archiving them would have removed working
  guidance to hit a number.
- **A reachability check that counts one link syntax reports 24 false orphans.** The first run of
  the 1a invariant check counted only markdown `](file.md)` links and flagged 24 entries as
  unreachable — including `feedback_grep_memory_before_asserting.md`, one of the most-consulted
  rules in the tree — because the core links some entries in wiki-bracket form. Counting both
  gives **zero unreachable and zero dangling.** Same shape as the trace-glob trap: the tool's
  blind spot and a real absence print the same thing.
- **The drift check found a live standing-line drift and it was fixed this morning:**
  `memory/project_codex_interop.md` still said `gpt-5.6-sol` was the default in its STANDING model
  line, with the correction appended 240 lines below. That is the same defect shape as the stale
  blockers above, in our own memory, one day after the same claim was corrected in `CLAUDE.md` —
  a fix aimed at the named instance left the class. Corrected with a dated note.
- **Neither NVDA log was armed.** `grep -c Speaking` returns **0** for both `nvda.log` and
  `nvda-old.log`, so the evening produced no speech capture, and the evening session's own log had
  already been recycled by this morning's restart. Both archived dated anyway.
- **Still owed to Noel from earlier passes:** the VOX reset on every connect in Don's build; the
  still-silent reflected-power check; the system-wide PTT's missing foreground check; the sixteen
  non-standard-status entries (`#771`); `NativeMenuBar.cs:1451`'s checked-state half; the ruled
  safety threshold never applied; the five-minute chord-swallowing check; the complete-but-unwired
  key-ownership code; and four agent-worktree firewall Allow rules needing filing.
- **One question still unanswered:** whether to add inverse merge containment to `CLAUDE.md` — a
  check that a branch deliberately EXCLUDED from a sprint is not an ancestor of main, written as
  one command that has to FAIL.

### Setup for Monday 2026-10-19

Noel is at work and cannot type much. His own framing: the FlexBase partial-class refactor is
reasonable work to run while he is unavailable, and what runs first gets decided after this seal.
The eight CLOSE verdicts still need the deliberate treatment the earlier nine `CLOSE?` entries
got, two entries name no resolvable symbol (`#316`, `#439`) and need a reading pass before
briefing, and the wave-one brief — 76 hub-free entries plus about a dozen narrow hub entries, each
track's brief naming its edit neighbourhood — is the thing every measurement was run to unblock.
**No track launches without Noel's word**, and any brief goes through
`check-brief-citations.ps1` first.

### Rigmeter snapshot — end of 2026-10-18

Measured over the explicit span `from 2026-10-18 to 2026-10-18`, because `today` at seal time
spans 2026-10-19 and reports zero.

- **Work done, summed across every commit: 11 commits, 21 unique files, +1,239 / -177, net
  +1,062.** By type: 1,050 added lines of C# across 15 files, 186 lines of markdown across 3, with
  trivial JSON and TSV movement.
- **Repository size change over the span: net +1,062 across 21 files differing**, so nothing large
  left the tree.
- For scale: 1,238 added lines, 8,233 words, about 55 minutes read aloud, roughly 0.7 of a braille
  volume.
- **Branch-scope caveat, and it is large today.** Rigmeter measures `JJFlex-NG` only. The day's
  bulk was in JJFlex-private — 42 commits and a register near 2.95 MB carrying 225 new READ
  blocks — none of which appears in any figure above. Authors line reads `JJ Flexbot: 11
  commits`.
- Snapshot JSON written to the NAS stats series.

## END-OF-DAY SEAL — 2026-10-17, SEALED 2026-10-18 — A GATE VERIFIED ONLY ON ITS REFUSING SIDE, AND A FLAG THAT GOVERNS A DIFFERENT PROFILE

**Written 2026-10-18 at 00:30.** Covers the window from the previous seal's commit (`5fe45721`,
2026-10-17 07:30) through 2026-10-18 00:30. **Delta measured from `5fe45721`**, not from midnight,
because the previous seal's own morning would otherwise be counted twice.

### What the day produced

**Sprint 48 Track G merged, and the capability-gate class built and verified at the radio.** 17
commits on `sprint48/track-a`, +5,600 / -371 across 38 files, 4,668 of those lines C# in 21 files.
Track G brought the DeepFilterNet3 engine slot, the per-channel noise-reduction fix and the offline
bench; the capability-gate class went in as six commits ending `a6003971`, and `87023780` held
DeepFilterNet3 out of the release installer until it can be chosen.

**The subscription-lie defect is SHIPPED and verified by pressing keys.** All three on-radio noise
reduction switches were pressed by all three roads on the 8600 — the noise layer's `R`, `S` and
`Ctrl+N`, the Home DSP expander's checkboxes, and Slice then DSP then Noise Reduction. Every one
refused, with the tone, a spoken reason, and the switch not reporting on afterwards. Markers correct
on both surfaces, nothing grayed, nothing missing.

**But the verification covers only the refusing half, and that is this seal's main caveat.** Every one
of those nine presses was on a radio whose licence is DISABLED. The allow path has never been
exercised by anything, and the project's own memory says why that matters: *"a gate that refuses
everything also looks correct on an unsubscribed radio."* Don's licensed 6300 over SmartLink is the
only positive control this project has, and Noel confirmed access is a phone call rather than a
schedule.

**The profile autosave question, open since 2026-09-01, is SOLVED.** `profile autosave` governs
TRANSMIT and MICROPHONE profiles; the radio reports `auto_save_unsaved_changes_tx` and the `_mic`
equivalent and has no global one, so global station state was never in its scope. Measured both
directions: frequency, mode and mute all reverted across a clean disconnect AND across a profile
deselect, while turning the speech processor off on a TX profile survived a profile round trip.
**The answer was already in a doc comment** in `FlexBase.UnsavedProfileChangesFor`: *"Global profiles
have no such report, so global reads false. That is an honest gap, not a claim of safety."*

**A two-layer save design was settled from it.** Local record every change (power-failure insurance,
our own disk, two generations so revert means undo-this-session); the radio's global profile on
disconnect and exit (cross-client durability, and a flash write); Noel's interval control available
and defaulting off. The frequent writes go in the private layer and the rare ones in the shared layer,
matching write frequency to blast radius.

### The register

**24 new entries.** Not a count worth reciting: **nine are behaviour defects**, **five are facts the
app reads and never records**, **six are rulings from Noel**, **three are unexplained and need one
reading each**, and one is the register's own defect. Plus the subscription-lie entry SHIPPED, Don's
profiles-not-honoured entry CLOSED on his evidence that it was ownership all along, and the guest-radio
profile design SOLVED.

**The five missing-log-line entries are the cheapest work on the list, and each one cost a bench
reading today**: no S-meter value is recorded anywhere; the disconnect save offer declines silently in
four of its five branches; the station-layout flush omits mute and names slices positionally; the two
unsaved-changes flags are read and never traced; and no trace enumerates the thirteen licence items.

**One entry is the register criticising itself, at Noel's diagnosis:** *"we file first, then we forget
we filed it, and we don't plan where we would want to possibly fix it / what priority it is."*
Measured across all 468 open entries: **186 have neither a sprint route nor a ruling** — 40%, on a
generous test. Seventeen of the day's own 24 went in unrouted, which is the defect demonstrated by the
session that filed it.

### Cross-surface activity

- **JJFlex-NG `sprint48/track-a`:** 16 commits since the last seal, now pushed.
- **`sprint48/track-g`:** 9 commits, and **it had never been pushed at all** — Track G's whole day
  existed on one disk until 23:00. Pushed. Both branches verified on origin by SHA.
- Other worktrees (`jjflex-45h`, `48b` through `48f`, `jjflex-codex`): no commits.
- **Memory: 16 files touched today, seven by earlier sessions**, all read per the read-all rule — the
  AetherSDR feature survey, the waterfall entry's port-to-AetherSDR ruling and its data methods, the
  TCI addendum to the DAX/CAT driver ladder, the brief-review correction (the orchestrator LAUNCHES
  the reader rather than handing over the command), and the AskUserQuestion ruling.
- **Two new memory entries:** diversity is hardware while ESC is the licensed layer inside it; and
  flipping a code default is invisible once the value has been persisted. Don's tester tier corrected
  in two entries that disagreed with each other, and the v4 licence-tier reference extended with the
  release-by-release map and FlexRadio's move away from the word "subscribe".
- **43 dangling wiki-links repaired** across 12 memory files (hyphens where filenames use
  underscores); **51 remain and need judgement, not a rule.** The drift checker does not look for
  these at all.
- **JJFlex-private: 17 planning files touched** — two sprint plans from a parallel window
  (`noise-floor-quartet.md` for Sprint 49 and `squelch-tail-sieve.md`), two clean-window readings, the
  AetherSDR survey, the Flex licence matrix, tonight's bench sheet and its results, and a
  session-state handoff.
- **Codex: no commits today.** One genuine unfinished brief sits in `for-codex/`
  (`2026-09-29-build-638-ownership-at-connect.md`); the other files there are `ANSWER-*` outputs and a
  README that want moving to `done/`.
- **Freight Fate: 16 unpushed commits** on `feat/career-1.9`, mirrored across every `ff-*` worktree.
  **Civ VI Access: clean, nothing unpushed.** **rigmeter: 13 unpushed**, and it has no remote, so the
  NAS mirror is its only other copy. **Pushing those is Noel's call, not a sealing session's.**
- **The NVDA capture worked and earned its keep the same evening.** Armed at IO 12 before the bench
  session; the archived log is 8.63 MB and is the sole evidence for three of the day's defects,
  including an 8-to-24 ms NVDA cancellation of spoken text that no trace of ours could have shown.

### Checks

Dependency advisories: **none** across the solution. Codex instruction gates: **5 of 5 passed**, the
positive control confirms Codex loads the rules, and no sandbox error file exists. Memory drift check:
positive control passed; 42 path and 56 symbol candidates, flat against the standing
do-not-chase-zero rule. The one new flag is today's AetherSDR entry naming paths inside
`C:\dev\AetherSDR`, **a research clone the drift checker does not sweep** — the same gap as the
worktrees it does not sweep.

**Nightly promote SKIPPED, and not as a judgement call: `build-debug.bat` was never run today**, so no
archived zip exists to promote. Worth noting that the build which verified the capability gates at the
radio was made at 12:31 from `a6003971` and lives only in `bin/`, where the next build overwrites it.

### Setup for tomorrow

Noel's order. **First, build the Debug x64 with `hasLicense` dropped from `DiversityReady`, and he
tests it.** He cannot test diversity in SmartSDR — it is not reachable there with NVDA or JAWS, which
is why the vendor's client is not an available control group for this project, and why the one-line
change is both the test and the fix. Then review sprint and track state. Then the routing catch-up
pass over the 186. Full handoff:
`JJFlex-private/planning/active/SESSION-STATE-2026-10-17.md`.

### Rigmeter snapshot — end of 2026-10-17

Span measured from 2026-10-17 (two calendar days, since this seal ran past midnight). **Work done,
summed across every commit: +5,600 / -371, net +5,229, 38 files, 17 commits.** Repository size change
over the same span is also +5,229. By type: C# +4,668 in 21 files, text data +440 in 4, docs +349 in
4, VB +55, build files +81. For scale, 5,600 added lines is about 2.6 braille volumes and three and a
half hours of read-aloud time. Structured snapshot written to the NAS as
`2026-10-17-87023780.json`. **JJFlex-private is not in this figure** — its own delta tonight was
+1,596 / -19 in the register alone, plus twelve new planning files.

## END-OF-DAY SEAL — 2026-10-16, SEALED 2026-10-17 — A GATE THAT TESTED THE WRONG THING, AND THE CLASS BEHIND IT

**Written 2026-10-17 at 07:30.** Covers the window from the previous seal's commit (`20310faf`,
2026-10-15 05:49) through 2026-10-16 01:20. **Delta measured from `20310faf`, not from midnight**,
because the previous seal's own morning would otherwise be counted twice.

**Why this seal is late:** the 2026-10-15 seal committed at 05:49 that morning, and a full working
day followed it — the noise-layer walk at the radio, then the subscription-gating design past
midnight. Noel returned on the morning of 2026-10-17 and asked to seal before moving forward.
**Nothing in that window was committed to `JJFlex-NG`**, which is exactly why it needed sealing:
all of its output lives in `JJFlex-private` and the memory tree, where no build or test would ever
have noticed it missing.

### What the window produced

- **One commit in `JJFlex-NG`:** `5de9ba5a`, +27/-5 in one file — correcting a finding that had
  been attributed to a tester who never had the feature in his build.
- **Three register entries: #725, #726 and #727.** #726 is track-sized and holds the design.
  #727 was found by the seal itself, not reported.
- **Register: 448 status lines, 436 OPEN, 3 SHIPPED, 8 CLOSED, 1 RULED, no duplicates, highest
  #727, zero bare LF.** `open-tasks-summary.md` regenerated and verified newer by mtime.
- **Two memory entries written across the window**
  (`feedback_address_noel_in_second_person.md`,
  `project_subscription_gating_is_centralised_and_nothing_hides.md`), each reachable from exactly
  one index.
- **A 133-line walk sheet**, `planning/agile/sprint48-noise-layer-walk.md`.

### The substance: #725 under #726

**Noel pressed `R` and `S` in the new noise layer on his own 8600 and both announced a toggle**, on
a radio whose licence does not include advanced noise reduction. The radio had said so outright —
the walk trace carries `nrLicenceReported=True, nrLicenceEnabled=False`, which is the strong case
rather than the ambiguous one.

**All three gates test a model-string prefix** (`NeuralNRHardwareSupported`, `FLEX-8*` / `AU-5*`)
instead of the licence. The property that answers the right question, `NoiseReductionLicensed`,
sits eleven lines above the wrong one in the same file with a docstring telling you to use it.

**The expensive finding is structural, and it is Noel's ruling:** the gate is re-implemented at
every presentation site, so the newest road always forgets. The expander writes straight from its
checkbox handler with only a visibility gate; the layer is hardware-only; the menu is correct but
only at build time; `ToggleDSP` and the `FlexBase` setters have no gate at all. **The correct
three-state ladder already existed and was `private` to `NativeMenuBar`**, which is why a second
surface could not reuse it. The house pattern it should have followed, `DiversityGateMessage`, is
a public property on `FlexBase`.

**Two rulings, both his:** one class that gates the **write**, so no road can bypass it; and
**nothing hides** — graying is a worse hiding than marking, because a disabled item cannot be
invoked and so cannot explain itself or offer the alternative.

### Cross-surface activity

- **`JJFlex-NG`:** 1 commit, clean tree, 0 unpushed. Branch `sprint48/track-a`.
- **`JJFlex-private`:** 2 commits in the window, plus the register growth sealed today.
- **Worktrees:** eight exist (`jjflex-45h`, `48b` through `48f`, `jjflex-codex`). **No commits in
  any of them** in this window. All six Sprint 48 tracks remain contained in `sprint48/track-a`.
- **`jjf-data`, `jjflexible-connect`, `prism`:** idle, clean.
- **`rigmeter`:** idle, **13 unpushed commits**, no remote — carried, and pushing is Noel's call.
- **Freight Fate:** idle, on `feat/career-1.9`, **16 unpushed commits**, 1 dirty file. **Civ VI
  Access:** idle, 2 dirty files, 0 unpushed. Both carried; both Noel's call.
- **Codex:** no runs, no commits carrying the trailer, no new reports in `for-claude`, nothing
  moved in `for-codex`. `codex-evaluation.md` untouched since 2026-10-01, correctly.
- **External infrastructure:** nothing. No NAS or Cloudflare activity beyond this seal's own
  backups.

### Seal gates

- **Dependency advisories: clean.** No `NU1902`/`NU1903` in any project.
- **Codex instruction tests: 5 passed, 0 failed.** Positive control confirmed Codex really loads
  `AGENTS.md` (`codex debug prompt-input` returns the leading line). Sandbox healthy, no
  `setup_error.json`.
- **Memory drift check: 87 missing paths (41 in non-history entries), 56 missing symbols** —
  within the normal band, no new cluster. **Two flagged register symbols checked and both are
  false positives:** #154's are Win32 window class names (`CabinetWClass`, `PickerHost`,
  `Shell_SystemDialogProxy`), and #245 is already archived.
- **Archive sweep: nothing to move.** All three genuinely-closed banner-stamped entries are
  already in `project_closed_history_index.md`; the other three banners read "superseded in part"
  and are still live guidance.
- **`MEMORY.md` was 15,209 bytes, over the ~12KB seal threshold.** Reduced to 14,829 and **a
  real contradiction was fixed in the process** — see below. **Still over threshold**, and the
  remaining reduction is an architecture decision for Noel rather than a sweep.
- **Nightly promote: DELIBERATELY SKIPPED.** The only build in the window is the 06:42 Debug from
  `5de9ba5a`, and the walk that exercised it **found a defect in it** — the three gated NR
  switches announce a toggle they cannot perform. A build is promotable when its changes have been
  exercised; this one was exercised and failed. NAS history is complete, so skipping costs
  nothing.

### The contradiction the seal found in the memory core

**The always-loaded core said the `AskUserQuestion` form is fine (Noel, 2026-10-05). The entry it
points at still had a section headed "Never use the AskUserQuestion tool's structured form —
2026-08-21."** The correction had been written into the pointer line and never into the entry.

This is the exact failure `MEMORY.md` warns about in its own text — the index line is fresher
because it gets rewritten during maintenance while long entries get appended to rather than
revised — and it is self-concealing: the core is loaded automatically, so behaviour was correct
while the stale version waited for whoever followed the link to resolve a doubt.

Fixed by moving the ruling into the entry with the two findings that are **not** retracted (ASCII
previews remain forbidden; four questions at once is still four questions at once) plus the
2026-10-16 nuance that prose is better when the question itself may be wrong. The core line was
then compressed to its naming job. **Every one of the 105 links was verified preserved by diffing
the link set before overwriting.**

### #727, found by the seal

**The NVDA speech capture has now missed four consecutive sessions at the radio.** Counting
`Speaking` lines in the archived logs: 2026-10-12 zero, 2026-10-15 zero — that is the
noise-layer walk — and the live 2026-10-16 log zero across 28 KB of real content. 2026-10-10 was
the same failure and is already written into `CLAUDE.md` step 3e.

**Every property of the step is on the wrong side of the failure:** armed by hand before a session,
fails silently, looks identical to success, and the only tell is a count somebody must think to run
afterwards — by which time NVDA has recycled the log. The instruction to check it has been in
place through two further misses, so the instruction is not the fix. Three options are recorded in
#727 and the call is Noel's; option 1, making the seal report the count every time, is purely
additive and is what produced this finding.

### Rigmeter snapshot — end of 2026-10-16

- **Since midnight 2026-10-17: 0 commits**, nothing to measure.
- **`from 2026-10-15`: 6 commits, +3,576 / -619, net +2,957**, 36 files — but **five of those six
  commits were already counted by the previous seal**, which committed at 05:49 that morning.
- **The honest delta for this seal is one commit: +27 / -5, one file.** The window's real output
  was 385 lines of register and two memory entries, which rigmeter does not see because
  `JJFlex-private` is a different repository.
- Snapshot written to the NAS time series as `2026-10-15-5de9ba5a.json`. One incidental: rigmeter
  warns that tokei language `INI` is in neither its language map nor its ignore list, so those
  lines are dropped — harmless here, worth a fix when rigmeter is next touched.

### Setup for next

1. **#726 is the live decision: a track brief read in a clean window, or built in session.**
2. **The `H` list policy** is the one small open ruling; a recommendation is on the table and is
   reversible.
3. **#727's option 1** — have something report the `Speaking` count so a missed capture is
   recorded rather than invisible.
4. **`MEMORY.md` is still over the seal threshold** at 14,829 bytes. The remaining candidates are
   topic-triggered clusters that could move one hop: the build/publish cluster, the three
   announcement entries, the Ctrl+J pointer and the Jim-era pointer. **Not moved** — relocating
   rules that shape behaviour is Noel's call, not a sweep's.
5. **Still owed at the radio, Noel only:** #659's flash pair before any 4.3 install; the Step 2
   registration line verbatim to settle #712 against #713; a DVK download over SmartLink.

## END-OF-DAY SEAL — 2026-10-14 AND 2026-10-15 — THREE TRACKS BUILT, THREE TRACKS MERGED, AND A GATE THAT HAD BEEN RED FOR FIVE DAYS

**Written 2026-10-15 at 05:50, covering both unsealed work days.** The previous seal was written
2026-10-12 at 04:57 and covered 2026-10-07 and 2026-10-10. **2026-10-12 after that commit and the
whole of 2026-10-13 were genuinely idle on every surface** — counted rather than eyeballed: 20
commits exist across all refs since that seal, 16 dated 2026-10-14 and 4 dated 2026-10-15, and no
other repo in `C:\dev` has a commit in the span. Per-day counts were taken with
`git log --date=format:'%Y-%m-%d' --format='%ad' | sort | uniq -c` **specifically so an absent day
is visibly absent rather than merely unlisted**, which is the trap the 2026-10-12 seal nearly fell
into.

**Theme: the sprint's second round went out as three parallel tracks and came back whole.** D, E
and F each ran as a background `jjflex-track` agent on Fable in its own worktree, all three
reported complete and clean, and all three merged today with one conflict — the one that could not
be resolved by picking a side.

### 2026-10-14 — sixteen commits across three track branches

- **Track F (`sprint48/track-f`, 5 commits) — the noise switches became a layer.** Ten switches
  now live on `Ctrl+J`, `N`, one letter each; compander and speech processor moved into the audio
  layer beside their levels; the `Shift`-tier debt went **4 to 0** and plain-letter debt **4 to
  1**; `Ctrl+N` is free again. Item 1 (the digit arms) stayed on **HOLD**, its gate closed by
  measurement rather than opinion — Noel pressed `Ctrl+1` on the bench 8600 into the dummy load at
  09:24 and it transmitted: *"control 1 does work."* **Every letter in the new layer is
  PROVISIONAL and wants Noel's hands on it**, including the three-way `N` collision (noise
  reduction, radio neural, NR filter).
- **Track E (`sprint48/track-e`, 8 commits) — the transmit safety paths.** #698 hands a held
  transmit to `SystemWidePttWatch.HandOffHold` instead of dropping it; #699's kill switch now
  disarms every armed transmit source; and the #151 VOX half means **a voice message can key a
  radio on VOX, which it could not before** — so Don's VOX sends had been doing nothing at all,
  silently. Also the ten-second timeout for a leader layer opened from another program, two
  separate enable switches, and the system-wide key picker moved into a Settings tab.
- **Track D (`sprint48/track-d`, 3 commits) — the dead-delegate scan rebuilt rather than tuned.**
  The corpus is `git ls-files` plus untracked-not-ignored with a floor that throws under 300
  files, so **the scan no longer reads whatever is lying on the disk** — the defect that made its
  own count depend on the working copy. Dead hooks on reachable surfaces went **101 to 11**, and
  **36 hooks were wired**, including all 22 in Memories (#700) and `RadioPaneControl`'s ten
  (#483) — where **the Radio menu's ATU Memories item had been opening the frequency Memories
  dialog instead.** Its best move was a refusal: it would not wire
  `AboutDialog.LaunchConnectionTest`, because that runs 25 connect/disconnect cycles while About
  is reachable mid-QSO.

### 2026-10-15 — four commits: the merge, and what the merge found

**Merged F, then E, then D**, so D's triage landed against a tree that already had F's hooks.
**Containment proven for all five Sprint 48 track branches.** Solution build clean, 0 errors.
**`Radios.Tests` 4,499 passed / 0 failed. Filtered `JJFlexWpf.Tests` 60 passed / 0 failed**, and
**`DelegateSurfaceTests` is green for the first time since it was written** — legitimately, with
six permanent positive controls plus an inverse guard that fails the day an excused hook is
quietly wired or renamed.

- **The one conflict: the lexicon's unclassified constant.** From a base of 3,131, F alone said
  3,145, E alone 3,129, D alone 3,141. **The merged value is 3,153, read off the gate on the
  merged tree**, then **shown reachable** by mutating it to 3,154 and watching it fail before
  restoring. Arithmetic agrees — which is exactly why it was not trusted alone, a day after two
  numbers agreed by coincidence over CRLF counting.
- **#719 — the lexicon gate had been RED on `sprint48/track-a` since 2026-10-10.** `90627164`
  applied Noel's *"when you're away from home"* wording and reworded three strings whose text the
  migration manifest fingerprints, without updating those lines. **The merge did not break it, the
  merge revealed it** — all three tracks were cut from `0f2de8ce`, which predates that commit, so
  all three were honestly green. **The reason nobody noticed for five days is that the seal has no
  step that runs the test suite**, and a docs-and-strings day is exactly the day skipping it feels
  free. Recommendation filed; not added to `CLAUDE.md` unilaterally because lengthening the seal
  is Noel's call.
- **#720 — twenty-four strings were frozen against Noel's classify-don't-freeze ruling.** D froze
  ten, F fourteen, each citing the every-track-so-far precedent that the ruling names and
  overrules. **D's brief never cited #151 at all; F's did, and still missed it**, because the
  ruling sits deep inside an enormous entry about voice messages. **Track E, whose brief carried
  the rule in its own words, not only obeyed it but classified the first seven keys ever
  classified outside `facts.*`** — so the technical excuse for freezing is gone.
- **#721 — a chord was toggling the wrong noise reducer.** The old top-level chord called
  `rig.NoiseReduction` "Legacy Noise Reduction"; `rig.NoiseReduction` is the slice's `NROn`, the
  **standard** reducer, while the real Legacy LMS switch is `NoiseReductionLegacy` / `NRLOn`. F
  corrected the name on the way in. What remains: the real Legacy LMS switch is reachable from the
  DSP menu and the Home fields panel and **by no keyboard chord at all.**
- **#722 — the near-miss mis-advises an old-map hand for ten of the thirteen moved chords**,
  because its vocabulary names top-level chords and the new homes are two keys deep. Derived from
  the tables, **not measured by pressing**, and it must be confirmed by pressing. It matters
  because the changelog promises outright that pressing an old key tells you the new one.
- **#723 — a track agent wrote its test mutation into the main repo instead of its worktree.** An
  orphaned `case Keys.F7:` was found in `JJFlexWpf/KeyCommands.cs` on the merge target, mtime
  2026-10-14 12:06, while Track F's own worktree was clean. **This is the missing half of a line in
  F's report**: it said its first plant *"silently did not land and the test passed green"* — it
  landed here, and the test was green because the test ran elsewhere. It also stripped the file's
  UTF-8 BOM. Nothing was damaged, and the floor that held is narrow: git refuses a merge that would
  overwrite local changes to a file the merge touches, and F's merge touched that file heavily.

### Cross-surface activity

- **JJFlex-NG:** 20 commits since the last seal (16 on 10-14 across three track branches, 4 today
  on `sprint48/track-a`). All five Sprint 48 track branches contained. Tree clean.
- **Every other repo in `C:\dev`: zero commits in the span.** Freight Fate still sits on **16
  unpushed commits** and rigmeter on 13; both have been carried for a while and **pushing them is
  Noel's call, not a sealing session's.** `jjf-private` shows 655 unpushed, which is correct and
  permanent — it has no remote and a `pre-push` hook that refuses.
- **Memory:** three entries appended today, **no new files**, so `MEMORY.md` and the topic indexes
  are unchanged — today's lessons were new mechanisms inside families that already had a home
  (`feedback_prohibitions_in_briefs_need_opened_evidence`,
  `feedback_mutation_testing_needs_an_isolated_worktree`,
  `feedback_agent_worktrees_are_cut_from_a_stale_base`). One cross-reference corrected in
  `reference_smartsdr_v4_license_tiers` — Noel's 8600 has no Plus license today, where that entry
  still said TBD. Yesterday's three memory writes (SmartSDR Plus tester access, the v4 license
  tiers, and the testing index pointer) were read in full as part of this sweep.
- **Register:** #719 through #723 appended. **444 status lines, 432 OPEN, 3 SHIPPED, 8 CLOSED, 1
  RULED, no duplicate numbers, highest #723.** `open-tasks-summary.md` regenerated and verified
  newer by mtime than `tasks.md`.
- **Codex:** no runs in the span. All four checks green — `CodexInstructionFileTests` and
  `IntegrationPassInstructionTests` 5 passed / 0 failed, the `codex debug prompt-input` positive
  control finds *"Claude Code leads this"*, `AGENTS.md` is 10,984 bytes (33.5% of the 32 KiB
  ceiling, test fails above 75%), and no sandbox `setup_error.json`. `codex/coverage-563` is clean
  and already contained in `track-a`.
- **Dependency advisories:** zero `NU1902`/`NU1903` lines, counted rather than paged.
- **Memory drift:** positive control passed. 400 path references checked, 86 missing (41 in
  entries not marked history); 851 symbol references, 56 named nowhere. **Two of those are in
  TASKS rather than memory — #154 and #245 — which is the expensive kind, because agents read
  tasks before writing code.**
- **NVDA: no speech was captured, and has not been since 2026-10-10.** The process has been up
  since 01:51 that day with **zero `Speaking` lines** in its log, so it is at INFO, not IO 12.
  Both logs archived to `JJFlex-private/nvda-logs/2026-10/` dated today; `nvda-logs/` is excluded
  at that repo's `.gitignore:5`, which is deliberate.
- **Backups:** AppData config (31 files, 0.03 MB), memory (all 10 projects, JJFlex 312 files /
  767 KB), Claude state, private docs and the `C:\dev` mirror.
- **Memory index:** 14.4 KB — over the 12 KB advisory threshold, 5 KB under the harness warning.
  **Archive sweep run and nothing moved, deliberately:** four entries carry genuine closure
  banners and two more are "superseded in part" so they still hold live content, and **none of the
  four is linked from the always-loaded core**, so archiving them buys no headroom where it
  matters. The only way to shrink the core from here is to demote reflex-triggered rules, which
  `CLAUDE.md` forbids.

### THE NIGHTLY PROMOTE WAS DELIBERATELY SKIPPED

**Not run, and the reason is the rule added 2026-10-02.** This merge's testable surface is
**unexercised in both of the ways that rule cares about**: every chord in the new noise layer is
unpressed — F's own changelog text says *"Every chord in it wants pressing before this ships"* —
and Track E's three changes are all **transmit paths** (#698's held-transmit hand-off, #699's
source disarm, and a VOX send that keys the radio) which have never been exercised on a radio.
**A build is promotable when its changes have been exercised, not when it compiles.** The NAS
archive is the durability layer and is complete, so skipping costs nothing and leaves Don on a
build that works — which matters this week, because the New York QSO Party is ~2026-10-17 and
**Don must not update to 4.3.16 before it.**

### Rigmeter snapshot — end of 2026-10-15

**Two spans, because a seal four days after the last one needs both.**

- **Today only (since local midnight):** 4 commits. Work summed across commits **+3,340 / -599,
  net +2,741**, 36 files touched. Repository size change **+2,762**. By type: C# +2,768/-542 over
  24 files, Markdown +508/-45 over 6, JSON +33/-5, TSV +29/-5, XAML +2/-2.
- **The seal's real span, `from 2026-10-12`:** 22 commits, **+5,551 / -1,096, net +4,455**, 56
  files. C# +5,150/-1,040 over 45 files. **Report this one when asked what the span did** — the
  today-only figure omits all sixteen of the track commits.
- Authored scale for the span: ~3.2 braille volumes, 4.3 hours of read-aloud, 110 printed pages.
- Snapshot written to `historical\stats\2026-10-15-779cbd47.json`. **Tool note:** rigmeter warned
  that tokei language `INI` (1 file) is in neither its language map nor its ignore list, so those
  lines are being dropped — a small gap in the tool, not in the measurement of code.

### Setup for tomorrow — two decisions of Noel's, and one of them has a deadline

1. **The system-wide noise door, asked three times now and still open, and Saturday is the
   reason it keeps being asked.** Track F moved the ten noise switches into a layer, and
   `SystemWideLeaderKey` refuses to open a layer from outside the app — it drops the layer, plays
   the invalid tone and says *"That opens a layer, which needs the JJ Flexible Radio window."*
   **Verified against the base commit, not assumed**: `case Keys.B | Keys.Control:` was at line
   3721 of `0f2de8ce` and is gone, and the same goes for all ten switches.

   **CORRECTED 2026-10-15, SAME SESSION, BEFORE NOEL ACTED ON IT. There is no tester impact and
   no deadline, and the earlier framing of this item was wrong.** It said
   *"`Ctrl+Shift+J, Ctrl+B` from N3FJP toggled Don's noise blanker yesterday and now tells him to
   switch windows."* **`JJFlexWpf/SystemWideKeys.cs` does not exist in Don's build at all** — he
   is on `4.1.16.2208`, commit `d5ac8b95`, built 2026-10-03, and that file was CREATED by Sprint
   48 Track B in `c4e9992d` on 2026-10-05, two days later. **The whole system-wide keys feature is
   unreleased.** Don has never had a system-wide JJ key, has never had `Ctrl+B` for the blanker
   either (his build reaches it on plain `B`, and calls `rig.NoiseReduction` "Legacy Noise
   Reduction" on `N`, which is #721's mislabelling), and loses nothing on Saturday because the
   nightly promote was skipped and he stays on that build.

   **The mechanism, recorded because it is the one that matters:** the diff was read correctly and
   then described in terms of a person's lived experience without checking which build that person
   has. **Attaching a tester's name and a date made it read as a field report and stopped it being
   questioned**, including by me — the same effect `CLAUDE.md` describes when it says "(#345)"
   reads as already-verified and suppresses scrutiny. The sentence *"nothing is published, so this
   is a bench fact and not yet a Don fact"* was carried alongside the claim through three
   retellings; **being true next to a wrong claim is not the same as correcting it**, and it should
   have been the prompt to go and look at the published build.

   **What survives: a real narrowing of an UNRELEASED feature, and a design question with no
   deadline.** When system-wide keys do ship, should the noise switches be reachable from outside
   the app? The choice is to
   **accept the door closing**, or to **give the two or three mid-run chords a top-level binding
   under #702's per-operator mechanism**, which reaches a command directly instead of through a
   layer. Letting a switch-only layer open from outside is the option that looks obvious and is
   not: for `B` to reach the layer the global hook must swallow it before N3FJP sees it, and **in a
   contest logger, letters are callsigns.** The question that needs Noel: **which chords does Don
   actually need mid-run?** F speculates the APF and the blanker.
2. **#720's twenty-four keys.** Roughly fourteen are static names and labels and are mechanical;
   the rest are receipts, refusals and errors, and the **past-tense perishable ones need a
   `HistoryKey` in wording that is Noel's.** The three re-frozen SmartLink fingerprints join that
   pass. Never batch-defaulted — #617 names a wrong default applied to hundreds of strings at once
   as the expensive mistake.
3. **Owed at the radio, and only Noel can run them:** #659's flash pair (4.2.18 `875d604b` →
   4.2.20 `0aa22ff0`, both hash-verified in `C:\temp`) **before any 4.3 install**; the Step 2
   registration line verbatim to settle #712 against #713; and a DVK download over SmartLink,
   which is the one thing that would confirm whether the radio's dial-out transport survives NAT.
4. **Still unpressed, and the keyboard audit requires it:** every chord in the noise layer, the
   three moved in-layer audio chords, and #722's near-miss behaviour for the ten moved chords.

## END-OF-DAY SEAL — 2026-10-07 AND 2026-10-10 — TWO WORK DAYS, ELEVEN FINDINGS, AND SIX STRINGS OF PRODUCT CODE

**Written 2026-10-12, and it covers both unsealed work days at once.** Noel lost 2026-10-11 to
headaches and the rest of 2026-10-10 to being busy, so neither day was sealed at the time.
Nothing was lost — every tree was clean, the work was committed, it simply was not recorded.
**2026-10-08, 2026-10-09 and 2026-10-11 were genuinely idle on every surface:** no commits in
any repo or worktree, no memory writes, no planning edits, no backup runs, no Dropbox publish.

**Theme: eleven register entries and six reworded strings.** Every one of the findings started
with **Noel noticing something while trying to do something else** — #708 while checking
something unrelated on Don's 6300, #705 while designing #702, #709 from a trace he captured at
04:05, and #710 through #714 from a single attempt to flash firmware that never flashed
anything. The output of both days was diagnosis. The only product code that changed was a
wording fix.

### 2026-10-07 — two commits, one finding

- **#704** — the system-wide PTT watchdog **says the wrong thing twice, duplicates the transmit
  timeout, and leaves two seconds of live microphone after the operator lets go.** Noel read the
  three verdicts himself and ruled on them.
- The second commit is the better habit: it records that the **mic-exposure frequency is
  unknown**, defers it to field use, and **names the evidence that would settle it** rather than
  estimating a number nobody measured.

### 2026-10-10 — twenty commits in jjf-private, two in JJFlex-NG, ten findings

**The hotkey design arc (01:28–01:57), seven commits.** Ctrl-tier noise toggles moved into the
leader layer, rescuing **#628**, and **#702** was pinned down as Noel's two-path design in which
**the default makes a key conflict impossible.** Along the way: one assignment mechanism for
every hotkey (#702/#518, and most of it already built), four picker categories, modifiers as
checkboxes, Win refused with evidence, a live preview, and the quick-entry path stopped being
modal.

- **#705 filed and ruled in the same hour** — the Hotkey Editor's capture mode **eats the Tab
  key only to announce that Tab is for navigation.** Noel's ruling: Enter, Tab and Escape are
  never hotkeys, **but they want three different behaviours.** Found while designing #702 and
  independent of it.

**The 2026-10-17 cluster (02:26–02:45).** The **N3FJP key check had been filed as unanswerable
and is not** — corrected and marked urgent before 2026-10-17. Don's 6300 was measured over
SmartLink, two asks were placed on briefs, and **#456**'s IQ diagnostic was added to an open
sprint with Don's radio time recorded as standing.

- **#706 is the one to read before anything else, and it corrected itself in four minutes.**
  Filed 02:42 as *SmartSDR 4.3 shipped — hold everything*; **corrected by Noel at 02:45 to 4.3
  being TALKED ABOUT on YouTube, not confirmed released.** The hold on Don's firmware stands
  either way: we vendor a 4.2.x FlexLib, so his radio updating past it is a mismatch days before
  a contest. **Verify the release before acting on anything downstream of it.**

**Design and defect findings (02:49–04:12).**

- **#707** — CW decode: where it runs is a real tradeoff, and **the presentation is ours wherever
  it runs.** Design only, nothing to build yet. The second commit makes the quality question
  measurable: pileups say what class the algorithm is.
- **#708** — **entering a frequency does not set the mode, nothing maps frequency to mode at all,
  and `EnforceTxRules` governs nothing.** Found on Don's 6300 at 03:20 while checking something
  else.
- **#709** — the remote-firmware warning is **80 words, it dies around word 42, and the half
  nobody hears is the half that says don't do it.** Captured live on the 8600 at 04:05 in an
  archived trace. Our own focus handling is eating the speech.

**The bench session (05:13–08:31) — #710 through #714, and nothing was flashed.** Noel sat down
at the 8600 to run the #659 firmware test and could not reach the *Choose a file* button.
Everything below came out of asking why.

- **#710** — declaring that a radio **CAN** use SmartLink silently stored a preference to
  **PREFER** it, so a radio on the bench connected over the internet and every firmware control
  left the tab order. Ruled out and recorded: not discovery, not a learned trend, not two rows.
- **#711** — **Noel's ruling: local radios on top.** The roster's WAN clause carries his own
  2026-08-05 attribution, and **the Remote mode that justified it no longer exists** — he ruled
  on a question that is no longer asked. Two traps noted: `RosterOrderTests` asserts the current
  order, and #254 shows deleting the clause is the wrong fix.
- **#712** — Step 2 tells the operator his radio is not registered **while the app's own check
  says it IS, twice, and names the account.** Observed live at 08:22 in a Verbose capture. The
  fall-through renders the exact string Sprint 45 Track L3 was written to stop showing.
- **#713** — registration asks the globally-signed-in account, **not the radio's own** — and
  connect, in the same app, already does it right, with an anti-ping-pong guard. Noel's
  hypothesis, confirmed in code the same morning. **His conclusion that this is why his first
  registration failed is recorded as plausible and NOT proven:** the 8600's MIC jack carries no
  PTT without the second RCA plug, so a `WaitingForPTT` death looks identical, and the deciding
  trace is gone.
- **#714** — **every Discovery line in a trace is missing its timestamp**, and one in
  thirty-five is corrupted by a concurrent write. Measured in
  `JJFlexRadioTrace-20261010-074908.txt`. It blocked the #710 question, which had to be settled
  from a config file instead — an instrument nobody reading a tester's trace has.

**The product code: `90627164`, Noel's wording, six places.** Reading Step 2 at the radio he
stopped on the blurb above the Register button and dictated the replacement himself. Every
*"from away from home"* in the app was preceded by *"from"*, so the fix was the class rather
than the sentence he named — including **the spoken registration-success line in
`FlexBase.cs`**, which was being heard rather than merely seen. The two lexicon files are LF and
the XAML and C# are CRLF; the script asserted each file's own convention and refused rather than
normalising, after an earlier check of mine wrongly reported all six as CRLF.

**`28ef0c97`** records a CLAUDE.md drift the day exposed: **`theRadio.MaxSlices` came back 0
from a real remote 6300**, while this file's feature-gating section told you to gate on it. A
gate written as the old line recommended would evaluate `0 >= 2` and switch the feature off
silently, as a capability simply not offered.

### Cross-surface activity

- **JJFlex-NG:** 2 commits on `sprint48/track-a`, both on 10-10. Tree clean. **Now pushed.**
- **jjf-private:** 22 commits — 2 on 10-07, 20 on 10-10. Tree clean. No remote by design.
- **Eight worktrees present** (`jjflex-45h`, `48b`–`48f`, `jjflex-codex`); none advanced in the
  window.
- **Other repos:** Freight Fate on `feat/career-1.9`, 1 dirty file, **16 unpushed** — unchanged,
  and pushing it is Noel's call. Civ VI Access on `main`, 2 dirty, **0 unpushed** (was 45 at the
  2026-08-01 seal, so that resolved). `jjf-data`, `jjflexible-connect` clean and current.
  `rigmeter` clean, no remote.
- **Codex:** no runs in the window — no trailer commits, no new report in `for-claude`, nothing
  new in `for-codex`. Nothing owed to `codex-evaluation.md`.
- **Memory:** three entries touched on 10-10, plus two corrected during this seal (below).
- **External infrastructure:** no rarbox, Cloudflare, R2 or Dropbox activity in the window.

### Checks

- **Dependency advisories: none**, across all 20 projects.
- **Codex instruction tests: 5 of 5 pass.** Positive control confirmed — `codex debug
  prompt-input` really does load `AGENTS.md`. Sandbox `setup_error.json` absent.
- **Register invariants clean:** 435 status lines, **424 open**, highest **#714**, **zero
  duplicate numbers**. `open-tasks-summary.md` is 17 seconds newer than `tasks.md` at the same
  count, so **no regeneration was needed** — checked by mtime, not by memory.
- **Memory drift is FLAT, which is the number that matters:** path candidates in non-history
  entries went **43 to 41**, symbol candidates **56 to 56**. **No new entry appeared.** Eight
  worktrees the checker does not sweep are still inflating the symbol side.
- **`MEMORY.md` is 14,697 bytes**, above the 12 KB seal threshold. **The archive sweep again
  yields nothing**, and this time it was verified rather than assumed: of three core-linked
  entries that matched on closure words, only `project_closed_history_index` carries a real
  banner, and that is the template line documenting the stamp format. No stamped entry remains
  in the core. The size is live reflex-rules.
- **`claude-state` re-measured: 600 MB compressed from 1,927 MB raw across 2,424 files**, against
  CLAUDE.md's 575/1,813/2,353 from 2026-09-30. That line already says re-measure rather than
  trust, so it is behaving as designed — but **one session transcript is now 836 MB on its own.**
- **Two memory drifts fixed, both exposed by this seal's own checks.** See below.

### Two memory corrections, and one of them is this project's signature defect

**`project_firmware_update_transport_protocol.md` contained the answer to its own open question,
in a different section, for ten weeks.** Section 2 says firmware is LAN-only and that *the
workaround for a remote radio is to port-forward TCP 4995, which must be set up while someone is
on-site.* The Pi section further down the same entry says *the Pi is a Tailscale subnet router,
so JJFlex on a tailnet-attached PC reaches the radio's LAN IP directly.* **Both facts, one
document, never connected** — so the recorded plan for Don was an on-site visit and an exposed
port when his tailnet already solves it with no forwarding at all. Corrected, with the real
constraint named: **the radio must be LAN-reachable; the operator need not be on the LAN.** The
core pointer now says so too.

**And the guard is wrong in both directions.** `BeginFirmwareUpdate` refuses on
`IsWanConnection`, which asks about the session's path rather than about reachability — so it
refuses an operator who has a working tailnet route and waves through a LAN operator with nobody
at the rig. There is no client-side version check anywhere in that path. Recorded in the entry
against #706.

**`project_smartlink_login_silent_validation_bug.md` was gating a pre-test on a version that is
no longer what is installed.** It said *NVDA 2026.1 on Noel's dev machine may already surface the
Auth0 error text* — the machine now runs **2026.2**, which is also Noel's develop-for target from
2026-09-07. The floor is satisfied, so **the pre-test is unblocked, not deferred.** Reworded to
name a floor rather than an installed version, and the core pointer is now version-proof.

**Verified rather than "corrected":** the other 2026.1 references in memory are **deliberate
floors**, not stale current-version claims — the zero-size browse-mode fix genuinely landed in
2026.1. The drift checker was right to call them candidates and wrong to be obeyed blindly.

### NVDA speech capture: NOT ARMED, and it cost this session a measurement

Both NVDA logs hold **zero `Speaking` lines** — NVDA was at INFO, never restarted into IO level
12. Archived anyway, dated, to `JJFlex-private/nvda-logs/2026-10/`, because they recycle on
restart.

**This is the day it would have paid for itself.** The one question still blocking #712 is what
the Step 2 registration line actually said, verbatim — and Noel disconnected before reading it
out. **An armed transcript would have captured that sentence whether or not anybody read it
aloud.** The SOP says to arm it before a session that presses keys; this session pressed keys at
the radio for three hours.

### NIGHTLY PROMOTE: SKIPPED, DELIBERATELY

**The window's only product change is six unbuilt strings**, one of which is spoken aloud. The
10-10 Debug build at 07:44 predates the wording commit at 08:31, so no artifact exists that
contains it, and by the rule added 2026-10-02 **a build is promotable when its changes have been
exercised, not when it compiles.** The NAS archive is the durability layer and is complete.

### Rigmeter — both figures, labelled

- **JJFlex-NG, 10-10 only:** 2 commits, 5 unique files. Work summed across commits **+18 / -6,
  net +12**. Repository size change **net +12**, 5 files differing. By type: Markdown +12, JSON
  +3/-3 across two lexicons, XAML +2/-2, C# +1/-1.
- **JJFlex-NG, whole window since 2026-10-06:** 4 commits, 6 files, **+207 / -10, net +197** —
  but **two of those four commits are the ones that wrote the previous seal**, so the +197 is a
  window figure and not a work figure.
- **jjf-private, the real volume:** 22 commits, **+1,909 / -41 across 3 files** — `tasks.md`
  +1,836/-21, a Track F brief +56/-14, the summary +17/-6. **Rigmeter does not see any of
  this**, which is why the JJFlex-NG net of +12 understates two work days by two orders of
  magnitude.
- Snapshot written.

### Setup for 2026-10-12

**The contest is the clock: the New York QSO Party is around 2026-10-17, five days out, and five
open tasks hang on it** — **#151** (Don's second ask, and the three-chord N3FJP check our hook
swallows), **#307** (his third ask), **#565**, **#675** (the N3FJP slot measurement on the 8600
over LAN), and **#706** (Don must not update past 4.2.x before it). **#706 gates the rest:
confirm whether SmartSDR 4.3 is actually released before acting on anything downstream.**

**Two things at the radio are still owed, and only Noel can run them.**

- **The #659 firmware flash never happened.** Both FLEX-9600 images sit hash-verified in
  `C:\temp` — 4.2.18.41174 (`875d604b`) and 4.2.20.41343 (`0aa22ff0`). The plan is unchanged:
  downgrade to 4.2.18, read Step 2, restore 4.2.20, read Step 2 again, **because if a flash
  clears registration then remote firmware updates are structurally unsafe** — re-registration
  needs physical keying, and the 8600's MIC jack has no PTT without the second RCA plug. Verified
  zero `BeginFirmwareUpdate`, zero `SendUpdateFile`, zero `file upload`: nothing was sent.
- **One sentence decides between two defects.** Read the Step 2 registration line verbatim. If it
  begins *"Not confirmed. SmartLink is not offering this radio to your account…"* it is #713,
  the account bug. If it begins *"Ready to register to … Checking with SmartLink whether it
  already is…"* it is #712's fall-through and the account logic is innocent. **Arm NVDA at IO
  level first** (`nvda -r -l 12`) so the answer is captured even if it goes by too fast.
- **Do not press Register until the account question is settled.** The confirm dialog names the
  account and can be cancelled there.

**Noel's rulings owed**, carried: the Enter-key refusal wording; whether modifier checkboxes name
the tiers in the JJ namespace; tab, button or combo for quick entry; whether frequency entry SETS
the mode (#708); the noise layer's three-way `N`; whether `SystemWideKeysDialog` folds into the
Hotkey Editor; whether #711's WAN clause should become conditional rather than deleted; and
whether *"you're"* is the right contraction in the six reworded strings.

**Offered and not done:** searching the roughly 100 archived trace zips under `Traces/2026/` for
the original failed registration attempt; killing orphan `claude.exe` PID 2816, a five-day
orphan from 2026-10-05 holding session `0b3126f0` and 436 MB.

## END-OF-DAY SEAL — 2026-10-05 — SPRINT 48 MERGED, AND THE REVIEWS OF THE NEXT THREE BRIEFS FOUND MORE THAN THE TRACKS DID

**Written 2026-10-06. The day was not sealed at the time** — the session ran to about 20:30 and
stopped without the procedure, so this entry is retrospective. Nothing was lost: all trees were
clean and all branches pushed, it simply was not recorded.

**Theme:** Sprint 48's three tracks merged into one tree, and then **three clean-window reviews
of the NEXT three briefs found a live operator-facing bug, a broken ruling of Noel's, and two
test-suite defects — none of which any track could have seen.** The day's most valuable output
was not code.

### The merge

Tracks B and C merged into A. **Four conflicts, all resolved by keeping both sides**: the
lexicon frozen-string count twice (3,075 + 17 - 1 + 39 + 1 = **3,131**, confirmed by running the
test rather than by arithmetic), two changelog bullets landing at the same position, and
`leader-key.md`'s table comment. Containment proved for both branches. Build clean, 0 errors.
`Radios.Tests` **4,448 passed**. The filtered `JJFlexWpf.Tests` set 55 of 56, the one red being
`DelegateSurfaceTests` (#591), which Noel ruled was not a merge blocker.

**An error worth keeping: the merge commit shipped three conflict markers.** The resolution
script printed *"markers left: 3"* and it was read past. **The reason the BUILD did not catch it
is the durable part:** `dotnet build JJFlexRadio.sln` reports 0 errors with markers in
`Radios.Tests`, because **that project is not in the solution.** A merge verified only by a
solution build is not verified against the test projects at all — the same shape as the
`DeskGuard` blindness, one layer further out.

### What the integration pass found, and what the reviews found

- **#699 — the hard-kill path drops the carrier and leaves an armed source armed.**
  `KillTransmitNow` drops MOX and Tune independently and never calls `TxFileStop`; its three
  callers are all on normal paths. **It needs Track A's gate change, Track B's watchdog and
  Noel's VOX ruling of the same afternoon to exist at all**, so no single track could see it and
  no merge or build would flag it. Filed with its mechanism marked as needing a bench check
  rather than asserted — **and that caution was right**, because the review later showed the
  "still draining" half was Track A's FINDING restated as current behaviour after Track A's FIX
  removed it.
- **#700 — the Memories dialog lists memories correctly and cannot change one.**
  `MainWindow.xaml.cs:5448` wires **ten hooks, every one a getter**; every mutator is left null
  and invoked with `?.Invoke()`. The dialog is reachable from the menu. **Found because a
  reviewer checked whether #591's EXAMPLE OF A FALSE POSITIVE was real.** It was not: #591
  dismissed `AddMemory` as *"called from flexlib4218"*, which is **an untracked, gitignored tree
  present only in the main checkout** — so the scan's findings depend on what is lying on the
  disk rather than on the commit. **A real bug hid behind a plausible dismissal for two weeks.**
- **#628's ruled chord was taken.** Noel ruled `Ctrl+J, Ctrl+N` for the notifications buffer on
  2026-09-26 **explicitly because it was free in the leader layer**; Track C bound `Ctrl+N` to
  legacy Noise Reduction. Neither Track C's brief nor the orchestrator's review of it cited
  #628.
- **#697 diagnosed, and it was never a race.** The captured trace line carries an
  elapsed-milliseconds prefix, and two tests assert `DoesNotContain("61")` / `("63")` against
  the whole line — so they also match the TIMESTAMP at 610-619, 461, 561, 1061. **The product
  was correct on every failing run.** Two theories were reasoned about at length and both were
  wrong (cross-talk through global trace state; a window-boundary budget); **printing one real
  captured line settled it in seconds.** Fixed in the helper so all 39 tests read the sentence,
  not the prefix. **Verified over 16 full-suite runs.**
- **#701 — a second flake**, `PacedSpeechDeliveryTests.SecondEscape_TurnsTheChannelOff`, one in
  ten. **It is why #697's fix read as incomplete:** a red run landed immediately after it and
  the obvious reading was "the fix did not work." It was a different test.

### Noel's rulings

- **Nesting answers the crowded top level, not `Ctrl+Shift`** (#515). The grammar presumes
  unique initials **per LAYER, not per product** — and the filter layer already proves it, with
  plain `S`, `R` and `T` all taken at the top level and all free inside. `Ctrl+Shift` is
  admitted but reserved for true siblings.
- **Top-level residency is decided by FREQUENCY, not availability or importance.** *"things like
  noise reduction can hang out in that layer"*.
- **The noise layer is `N`; the compander stays in the audio layer** (#518). One of the four
  unsited layers is now sited.
- **Track C's first two asks approved** — `Ctrl+E` for the earcons, and the bare/Ctrl/Alt/Shift
  near-miss order, with its consequence stated.
- **Absorption is dropped** (#695), reversing his own ruling of hours earlier — **not a
  correction: Track C removed the ruling's premise by binding `Ctrl+G`.**
- **The VOX half of the voice send ships**; **#697 gets fixed**; **#591 comes into the sprint as
  its own track.**

### Three briefs written, reviewed, and rebuilt

Tracks D (#591), E (the fault paths) and F (the grammar) got worktrees off the merged tree and
briefs. **All three clean-window reviews returned "not safe as written" and all three were
substantially right.** Rebuilt the same evening.

**Four orchestrator errors the reviews caught**, all corrected in the register and the briefs:
the Track B rulings were cited to #151 three times when they are **inside #689's body** — the
exact filing error documented in #307's banner that morning and repeated that evening; #699's
mechanism was stale against Track A's own fix, which would have made its headline bench check
**pass vacuously**; Track E's Item 3 was scoped as *"a branch on the same send"* when **#151's
own body says the ruling and the gate fix "pull opposite ways on one code path"**; and the VOX
ruling was labelled **#696**, which is a different idea — *an opt-in MOX-driven transmit
earcon*, and **a mitigation for #699**.

**And a hole the reviews closed that mattered more than any of them:** two briefs permitted
launching the application under `JJFLEX_CONFIG_DIR`. **That isolates settings. It does not
isolate the machine-wide keyboard hook, which ships `Enabled = true`, and it does not isolate
the radio.** An agent's build would have eaten `Ctrl+Shift+J` and `Ctrl+Alt+Space` out of
whatever Noel was doing, one connect from RF. **Launching is now forbidden outright in all
three.**

**One place a review was wrong, and checking it mattered:** it filed `SaveStepSizes` as
deliberately unassigned *"awaiting a ruling under #302"*. **#302 is closed**; the live entry is
**#346**, which says step sizes do not persist at all — a live defect, not a design choice.

### Cross-surface activity

- **JJFlex-NG:** 14 commits. **`jjflex-48b`:** 5. **`jjflex-48c`:** 3. The 48d/e/f worktrees
  were created from the merged head and carry its history, not new work.
- **JJFlex-private:** 31 commits — the three track reports, three readings, three briefs.
- **Memory:** five files touched — `MEMORY.md`, `index_build_release.md`,
  `index_dev_practices.md`, `feedback_an_unanswered_placeholder_ships.md`,
  `feedback_the_publish_validates_everything_but_the_prose.md`, plus an append to
  `feedback_explain_our_decisions_not_the_operators_domain.md`.
- **Codex:** no activity, no commits carrying its trailer. **Six briefs sit in `for-codex/`
  rather than `for-codex/done/`** and want triaging.
- **`jjf-data`, `jjflexible-connect`, `rigmeter`, `prism`:** no commits.
- **Freight Fate:** `feat/career-1.9`, 1 dirty, **16 unpushed**, no activity on 10-05.
  **Civ VI Access:** `main`, 2 dirty, 0 unpushed, no activity. **Pushing those is Noel's call.**
- **A 456 handoff landed in `for-claude/` and said *"nothing now; when Sprint 48 has merged"*.
  Sprint 48 has now merged, so its checklist is live.** Its two open items were chased down at
  this seal: the section-16 wording drifts are still Noel's and still unapplied, and the
  *"show it more than once"* ownership fix **had not slipped** — it is recorded in #638, parked
  to Sprint 46 by his own ruling, and Sprint 46 has not been worked.

### Checks

- **Dependency advisories: none**, across every project.
- **Open tasks: 413**, summary regenerated. New yesterday and this morning: **#697–#703**.
- **Memory drift:** 43 path candidates in non-history entries and 56 symbol candidates — the
  standing set, dominated by estates this machine does not hold. **Five live worktrees, which
  the checker does not sweep**, so expect inflation until the sprint merges.
- **`MEMORY.md` is 14,430 bytes**, above the 12 KB seal threshold. **The archive sweep yields
  nothing**: all seven stamped entries are already out of the core. **The size is live
  reflex-rules**, so the next lever is triaging topic-triggered items out of Current State — a
  restructure deliberately not attempted at the end of a long session.

### NIGHTLY PROMOTE: SKIPPED, DELIBERATELY

**The day's testable change is a merged transmit path that no finger has touched** — Track A's
gate fix, Track B's system-wide PTT, and #699 found open in the kill path. By the rule added
2026-10-02, **a build is promotable when its changes have been exercised, not when it
compiles.** The NAS archive is the durability layer and is complete; promoting this to the
Dropbox top level would put it where a tester looks for "today's build".

### Rigmeter — 2026-10-05 only

- **Commits:** 14. **Unique files:** 85.
- **Work done, summed across every commit:** +6,551 / -598, **net +5,953**.
- **Repository size change:** net **+5,970**, 85 files differing.
- **By type:** C# **+5,860 / -420** across 58 files; Markdown +375 / -115 across 14;
  VB +126 / -17; plus the lexicon `.tsv` and `.json` manifests and four XAML files.
- Authored scale: 6,480 added lines, 42,027 words — about 4.7 hours read aloud at 150 wpm.
- Snapshot: `historical\stats6-10-05-fbc85c82.json`.

### Setup for 2026-10-06

**Three tracks are briefed and waiting, with worktrees cut from the merged head.** D and E are
ready to launch. **F is blocked on two of Noel's decisions**: whether the five `Ctrl`-tier noise
toggles move into the noise layer (which frees `Ctrl+N` and saves #628's ruling, or does not),
and the three-way `N` collision inside the layer between legacy NR, the radio's neural NR and
the NR filter.

**Owed to Noel, both prose:** the near-miss sentence in `leader-key.md`, which is committed and
still describes speech the app does not produce — `leader.near_miss` is `"{alt}: {what}"` and
has no *"is not a command"* half — and the past-tense `HistoryKey` for Track B's watchdog
sentence once it is classified.

**And a filing gap to close:** the code comment at `KeyCommands.cs:4363` attributes that
near-miss behaviour to *"#558, ruled by Noel 2026-09-06"*. **#558 names nothing**, and is one of
four such citations already recorded in **#616**. The behaviour is real; the citation is not.

## END-OF-DAY SEAL — 2026-10-03 — VOX VERIFIED AT THE RADIO, AND AN OWNER GOT SLICES FOR THE FIRST TIME IN ELEVEN DAYS

> **SEALED RETROACTIVELY ON 2026-10-05.** Saturday's session ran roughly 08:00 to 11:50 and
> was never sealed; Noel was unwell from Saturday afternoon through Sunday. **Nothing had
> snapshotted the register, the memory tree or AppData since Friday night**, which is the
> part that actually mattered. Four commits, `e3bba41e` through `d5ac8b95`, measured from
> Friday's seal commit `bef5c9dc`.

### #565 is VERIFIED AT THE RADIO. Five checks of five, plus the one that was missing.

Noel ran the bench sheet on the 8600 into the dummy load with build 4.1.16.2201. **VOX off
and idle stays unkeyed. VOX on with the microphone live and nobody talking stays unkeyed.
VOX on and speaking KEYS IT.** The tone still stops dead on unkey, so the 2026-08-24 ruling
survives the change. PC audio off opens nothing.

**He ran check two twice, and the second run is the one that counted.** The first was with
the microphone muted, which proves only that a muted microphone cannot key a radio. He
re-ran it with the boom swung away and the room as it normally is — *"unmuted mic vox on
not speaking for 30 seconds ... it works"* — and that is Don's scenario: set VOX, walk off.

**The trace proves it harder than the ear can.** PC audio on once at 19.5 s and off once at
503.8 s — one continuous 484-second window — with **eighteen** `Mox:True`/`Mox:False` pairs
inside it and the microphone channel opening and closing **three** times, not eighteen. The
three were the test tone taking the shared Opus encoder in check four. **Zero stops
attributable to unkeying**; before the fix there would have been eighteen.

### AND THE ZERO-SLICES REPORT TURNED OUT TO BE #639, WITH A ONE-LINE CAUSE

Noel has had zero slices on his own radio for weeks. The trace named the cause on every
connect: *"no fresh allocation because the end of initial materialization is not
established"*, with `materialization: unknown until bench D` in the policy line.

**His ownership was correct the whole time**, which is why answering the intent gate never
helped Don either. He asked the right question — *"if my owner is right, why were we getting
the no slices thing, how did this regress?"* — and the answer is that the gate was never
about ownership. It asked whether the radio had finished delivering its initial station.

**It regressed on 2026-09-21**, when Sprint 45 Track G replaced station establishment
(`868c49b3`, *"one Boolean for seven different outcomes"*) with a coordinator whose three
policies all shipped **deliberately fail-closed** awaiting bench measurements. **Don filed
it on 2026-09-29 as #639, "A REGRESSION, and worse than what it replaced", and #639's own
note predicted today's answer:** *"There is a second cause downstream of the intent."*

**Eleven days from the gate landing to bench D's answer; two more to the swap.**

### THE PLACEHOLDER WAS DOING THREE JOBS AND ONLY ONE WAS WRITTEN DOWN

Swapping it in (`e3bba41e`) fixed the slices and immediately exposed the rest:

- It decided when materialization ends — the documented job.
- It also **blocked any allocation under an UNKNOWN roster**, which nobody had stated.
- And it hid that the unknown-roster case **had no slice bound at all.** Opened, it asked
  for the radio's whole free capacity — **four** slices on the 8600, against two for a
  guest, two for an owner with no remembered layout, and three for the layout Noel actually
  had.

**Noel's question dissolved the safety half of that:** *"couldn't the radio check to see how
many slices are available prior to allocating slices."* It already does — `Allocate` clips
every target to `PanadaptersRemaining`, so a slice another operator holds is never free to
take. **The problem was never safety; it was that the COUNT came from which radio you
connected to rather than from your own station.** He ruled two, and `a1461abd` bounds every
refused route to the remembered layout's own count.

**My first attempt at that bound missed his case entirely** — it tested for an Unknown
roster, and the intent refusal returns at step 2, before the roster is read at step 3.
Bounding the ROUTE covers both.

**Four tests changed and three had pinned the placeholder as desired behaviour**, one
saying so in its own name (`...PlacesNothing_BecauseNoSliceIsAllocated`) and another in its
comment (*"D is closed: no fresh allocation"*). The fourth earned its keep: it asserted a
MATERIALIZATION stop while testing a ROSTER policy, and each time I made it greener it
reported a further real change. **I tried twice to fix it by editing the test before
reporting instead** — the third failure was the one that stopped me.

### THE OWNERSHIP PATH RAN END TO END FOR THE FIRST TIME

Noel switched the per-radio intent to **Load All My Profiles Here** and reconnected:

```
own station layout recorded (place flush):
  21195000 Hz USB, 7175000 Hz LSB, 7175000 Hz LSB (profile 'JJRadioDefault')
```

**His station came back off the radio's own global profile and repaired, by itself, the
14.100 overwrite from the earlier connect.** The AppData snapshot I had lined up as the
recovery was not needed — the correct answer turned out to be "connect properly once".

**And his question found decision 4's argument for me.** He asked *"how do I set my owner
correctly"*; his owner was already right, and the control he needed was the profile INTENT,
hiding under a menu named `Profiles on This Radio` — **the exact menu decision 4 says should
stop being a menu**, because a standing policy rendered as an action reads wrong. The design
case arrived as evidence rather than as my opinion.

**Bench B is now the only placeholder left, and it penalises the path that works.** The
successful connect ends `Unconfirmed ... established=False`, while the connect that gave
four slices at 14.100 reported `established=True`. Backwards as a signal, correct in both
halves, safe in its failure direction.

### FOUR NEW REGISTER ENTRIES, three of them from pressing keys

- **#692** — the TX test tone has no menu route. Found because he *used* it as an
  instrument for check four and noticed the only door was `Ctrl+J, G`.
- **#693** — the leader near-miss names the chord you wanted but no longer says the key you
  pressed was not one. **He had pressed this same key on 2026-08-23**; the near-miss feature
  exists because of that press, and it still left him unsure.
- **#694** — PC audio cannot be turned on while disconnected, which broke
  [[project_settings_are_intents_not_commands]] and made the sheet's check five
  unexecutable as written.
- **#695** — Ctrl on a leader SECOND key. **RULED: absorb it** (*"just do it. Of course if
  we need the control key for something, we'll grab it"*), and the existing
  `table.ContainsKey(pressed)` guard makes that scoping free.
- **#696** — an opt-in transmit earcon driven by the radio's MOX rather than only our PTT.

### I OSCILLATED, HE CALLED IT, AND THAT IS THE DAY'S PROCESS LESSON

On #693 I changed position three times in twenty minutes — wording defect, then held
modifier, then back, then absorb. *"So tell me in plain language what we're doing here
because we're oscillating here."* He was right. **The facts never conflicted; only one
question was ever live — act or explain — and stating it once got a ruling in a sentence.**
He also told me twice I was being verbose, and both times he was right.

### THE PUBLISH, AND THE PART OF IT NOTHING VALIDATES

On his explicit go, **4.1.16.2208 went to Dropbox `debug\`** carrying both of Don's
reports. It took three publishes to get right:

**`debug-notes.txt` had not been touched since 2026-08-25**, so the first NOTES Don received
described the JJ Flexible Fix tool and said nothing about VOX or slices. **Every automated
check passed** — uncommitted-tree refusal, 426 verified zip entries, both files verified at
the destination before the old pair was purged, correct Version/Built/Commit from the exe.
**A stale template produces a perfectly valid artifact**, so there was nothing malformed to
notice. The same text had ridden the 4.1.16.2054 publish — the build Don reported #639 on.

**And my framing of that was wrong too.** Noel: *"We gave him releases previously in the don
folder so it's been less than 6 weeks."* His live channel is
`don\READ-ME-FIRST-YYYY-MM-DD.txt`, most recently 2026-09-29. Only the shared template was
stale.

**Then the rewrite had to be rewritten.** It warned Don that a live microphone keys the
radio unattended; Noel cut it — *"Really though ... this is how vox works ... I'd hope that
Don knows how vox works."* **VOX keying on sound is VOX working, not a hazard we
introduced**, and telling a ham what VOX does is explaining his own domain back to him.
`feedback_explain_our_decisions_not_the_operators_domain` says exactly that and I wrote past
it.

**He then supplied the constructive version, which became #696:** do not explain the radio,
report its state. The rejected paragraph and the accepted feature answer the same worry; the
difference is whose fact it is.

### Cross-surface activity

- **JJFlex-NG:** four commits, `e3bba41e` `a1461abd` `d7e547da` `d5ac8b95`. 265 insertions,
  50 deletions, six files. Clean tree.
- **Worktrees:** `jjflex-45h`, `jjflex-codex` — both idle and clean.
- **JJFlex-private:** 604 insertions / 447 deletions. Register **31,594 CRLF lines, 407
  open**, highest **#696**. Five new entries plus #639's cause and #565's verification.
- **Memory:** nothing was written on Saturday — a real gap, filled during this seal with
  `feedback_an_unanswered_placeholder_ships` and
  `feedback_the_publish_validates_everything_but_the_prose`, plus the constructive half
  appended to `feedback_explain_our_decisions_not_the_operators_domain`.
- **Dropbox:** `debug\` holds 4.1.16.2208 and its NOTES; the 2054 pair was purged after the
  new files were verified at the destination.
- **jjf-data, jjflexible-connect, rigmeter, prism:** idle, clean.
- **Freight Fate:** `feat/career-1.9`, 1 dirty, **16 unpushed**, idle. **Civ VI Access:**
  `main`, 2 dirty, 0 unpushed, idle. Pushing Freight Fate remains Noel's call.
- **Codex:** no runs, no commits, no reports. No evaluation-log entry owed.
- **Mailboxes:** both annotated documents came back (`01-BENCH` 08:50, `02-REVISION` 10:21),
  were processed the same morning, and are now in `for-claude/done/`.
- **NVDA:** both logs archived as `seal-20261005-0417-*`; `nvda-old.log` is Saturday
  08:15, the bench session itself.

### Seal gates

- **Vulnerable packages:** none.
- **Memory drift:** 86 paths (43 non-history), 56 symbols — unchanged from Friday, and
  **neither new entry appears**, so Saturday added no drift.
- **Instruction tests:** 5 passed, 0 failed.
- **`open-tasks-summary.md`:** regenerated; 407 open.
- **Backups:** memory (756 KB, 10 of 10 projects), AppData (53 files), Claude state, dev
  mirror, private docs, rigmeter snapshot `2026-10-03-d5ac8b95.json`.

### Rigmeter — 2026-10-03 only

- **Work done, summed across every commit:** 265 insertions, 50 deletions, net +215, six
  files.
- **Repository size change:** net +215, six files differing.
- **By file type:** C# +191 / −31 across five files; `.txt` +74 / −19 (the tester notes).
- **Scale:** 2,379 words, 16,264 characters, about sixteen minutes read aloud, five pages.
- **Branch-scope caveat:** rigmeter measures JJFlex-NG. The private tree took another 604
  insertions, so the day was roughly twice this.
- **Span measured** `from 2026-10-03 to 2026-10-03`, not `today`, because the seal is two
  days late.

### Setup for next

1. **Don on 4.1.16.2208.** Both his reports are fixed and neither is verified on a 6300 over
   SmartLink — the one path neither of us has exercised.
2. **Sprint 46's briefs can be written.** Track A's scope was ruled Saturday (*"I'd like
   both"*), which was the only blocker. **#551's duplicate is the one small ruling left.**
3. **#456 is Sprint 47 material and blocks nothing** — Noel asked to walk it together
   because it is dense, which is a fair verdict on how it was written.
4. **Queued, needing nothing:** the speech fix for the 14.100 case, the read-ignore-overwrite
   defect, #693 and #695 implementation.

---

## END-OF-DAY SEAL — 2026-10-02 — THE VOX GATE IS FIXED AND COMMITTED, THE FLEX PROFILE MODEL IS REBUILT ON THE VENDOR'S OWN TABLE, AND TWO SETTLED QUESTIONS GOT ASKED A SECOND TIME

**One commit in this repo, `07624aec`, and it is the fix four weeks of VOX reports were
about.** Everything else today landed in JJFlex-private: 1,589 insertions across 11
tracked files plus five new documents, and **fifteen new register entries, #677 to #691**,
taking the register to 402 open and 30,999 lines.

### #565 — the microphone now streams while the radio is receiving

`remoteAudioProc` started the Opus input channel only inside `if (Transmit)` and stopped
it in the `else`, so **while receiving the radio's VOX detector was thresholding digital
silence.** Gain is irrelevant to zero signal, which is why Noel swept it past 100 with no
effect and why Don's 6300 behaved identically.

**Proved from a Verbose capture rather than reasoned:** the channel started **exactly
twice in 75 seconds** (51911 ms, 72297 ms), each bracketed by `Mox:True`/`Mox:False` —
1.6 seconds of open microphone, both of them manual keys — and `Mox:True` always
*precedes* the channel start.

**The gate was Jim's, not a consequence of Noel's 2026-08-24 ruling**, and I claimed
otherwise before checking. He pushed back — *"I don't get the safety thing ... I think I
ruled such on the 24th because we were tracking something else"* — and he was right:
`git log -L` over those lines returns only `18769f3c` (08-24, #208, the tone's clock) and
`e68dabc5`, the original import, and `git show 18769f3c^` carries the identical
`if (Transmit) start; else stop;` shape. **A code comment's framing was read as the
ruling's scope.** The 08-24 ruling governs which SOURCE stops at unkey, and it is intact.

**Ruled by Noel the same session:** stream whenever PC audio is on, regardless of VOX
state — *"that way if we add features, the stream's always available."* The rejected
alternative was a predicate ORing the feature flags, which fails silent for whichever
feature forgets to join it. Cost: about 8.75 KB/s and one complexity-1 encode.

`Radios.Tests`: **4357 passed, 0 failed** — the same count as before, so nothing had
pinned the old behaviour. Debug x64 **4.1.16.2201** built at 21:21 and archived to the NAS.
**Not published to Dropbox** — see the deliberate omission below.

### The Flex profile model was rebuilt on FlexRadio's published table, and four entries share one cause

**I concluded from four profile loads, each with a positive control, that VOX lived in the
radio's NVRAM outside every profile.** Noel asked for the manual — *"I know others have
been confused by profiles"* — and FlexRadio's own guide (Ed Gonzalez KG5FBT, January
2016) says **VOX Enabled, Level and Delay are in the MICROPHONE profile**, along with the
TX filter, PROC, DEXP and the monitor.

**None of the four loads had touched the mic profile.** The controls proved each load
*took effect*; they never proved a load could *reach* VOX. Filed against
`feedback_show_the_mutation_is_reachable` as its bench-experiment instance.

Then it was proved both directions inside one session — `ProfileMICSelection:EMPTY` then
`SimpleVOXEnable:False`, and later `Default` then `True`, **21 ms apart** — and mic
profiles turned out to **autosave**: VOX came back on with the profile across a full power
cycle with no explicit save. Noel: *"Which also tells me that mic gets auto saves."*

**Four register entries (#679, #681, #678, #690) share one cause: a profile vocabulary
invented before anyone knew what a Flex profile contained.** Name after the model; rule on
copy after the surface.

### Sprint sequence settled, and a numbering collision resolved by annotation

**46** = the five speech tracks plus #571's power floors. **47** = the portable station and
the transmit stream. **48** = DVK, the JJ key collapse, global hotkeys.

**A Sprint 46 plan had existed since 2026-09-07 and nobody looked**, so this window
independently rebuilt its premise from scratch. Two `sprint47-briefs/` files were
**annotated in place rather than renamed**, because a rename strands every register
citation.

### TWO SETTLED QUESTIONS GOT ASKED A SECOND TIME, and that is this day's real lesson

**Noel corrected the same false claim twice.** Document 6 in `for-noel/upcoming/` offered
him *"You have a line to Jamie Teh"* about asking Prism for a quiescence signal. He had
already said, on 2026-09-24, *"Jamie Teh does not make prism"* — it is recorded in
`feedback_grep_memory_before_asserting` as that entry's worst instance. Tonight:
*"impossible since Jamie has nothing to do with Prism."*

**Two mechanisms, both now fixed:**

- **#621 contradicted itself.** Its banner said the Prism route was declined and must not
  be re-proposed; its options list 200 lines below still offered it. **The correction had
  been applied to the top of the entry and never to the bottom** — the
  instance-not-the-class failure, inside the register that exists to prevent it. Option 3
  is now struck in place, annotated rather than deleted.
- **A `for-noel/` document is a snapshot and nothing updates it.** Written 2026-09-24,
  corrected the same day in conversation, moved from `priority/` into `upcoming/` today
  **without being re-read against the correction.** New memory entry:
  `feedback_for_noel_docs_go_stale_on_the_shelf`.

He caught two more stale items in that same file in one pass — a chord superseded by
#628's ruled `Ctrl+J, Ctrl+N`, and a question #628's data model dissolves — and said so
himself: *"I think number 6 was stale ... pretty sure we decided this before."* **Right
all three times.**

### His rulings tonight, recorded in #621

**Options 1 and 2 together:** keep the Prism stop-call error instead of discarding it, and
narrow the guarantee per backend — NVDA strong, JAWS stated weaker. **Option 4 rejected,
"nope"** — and the difference is the whole ruling: option 2 states the weaker guarantee
and keeps working on it, option 4 stops there. *"It's worth a try."*

**Half of it is already built** — `NvdaControllerClient.cs`, `NvdaCompletionChannel.cs`
and `ISpeechCompletionChannel.cs` are in the tree. What remains is the JAWS side saying so,
and `PrismScreenReader.Silence()` at `Radios/Speech/PrismScreenReader.cs:746`, which drops
its `PrismError` in a `catch` inside a `void` while the method one above it runs the same
call shape through `Report(...)`.

### Tomorrow's bench sheet, and the check that is mine rather than the plan's

`for-noel/upcoming/01-BENCH-2026-10-03-three-tests-before-the-net.md`. Three tests,
cheapest first, destructive last: **#565** (five checks), **#678** (two mic-profile loads),
**#691** (unregister then register, needs the MIC button, can leave the radio needing
re-registration).

**The fifth #565 check is new and is not in any earlier plan.** Before today the radio
heard digital silence while receiving, so a PC noise floor could never reach the VOX
threshold. **Now it hears the real input continuously** — so a shack fan or a biased mic
with nobody in front of it can key the radio unattended. VOX on, mic input PC, say nothing
for thirty seconds. **The fix introduces that risk, so the fix owes the check.**

**And #678 part B decides whether we can tell Don anything at all.**
`r.SimpleVOXEnable = false` runs in owner initialisation **whenever the station is
established**, and Noel's station read Unconfirmed on every connect yesterday — which is
the only reason his deliberate VOX survived. **If Don's connects establish his station, he
will set VOX, reconnect, find it off, and report that VOX still does not work, and today's
fix will look wrong when it was not.** Readable from the same capture; no extra bench time.

### Sprint 46's five speech briefs, revised rather than rebased

`for-noel/upcoming/02-REVISION-sprint46-speech-briefs.md`. I ran
`check-brief-citations.ps1` over all five instead of reading them by eye: **six of
twenty-one task references have closed** (#541, #539, #548, #544, #552, #543).

**Track B is hollowed out** — #539, #548 and #544 all closed, and **#551's five named VB
sites no longer exist**: every surviving grep hit is a comment *describing* the repair, or
a test. An agent handed that brief would fix comments.

**And #643, opened 2026-09-29, did not exist when any of them was written.** It inverts the
set's premise: composed speech is cancelled before word one all session long and the
rescue machinery loses every race, so *"load-bearing information must not live only in a
speech queue."* **Today's #688 proved it by accident** — *"NERSTATION connected"* and
*"NERSTATION disconnected"* are two-word sentences, at the lowest verbosity tier, cut at
word 1 and word 0. The earcon survived because an earcon cannot be cancelled, and Noel
read a bare tone as a toggle, **which was the only reading the evidence allowed.**

**Track A cannot be briefed until he rules** on whether it builds the honest ledger or the
event surface #643 and #628 both point at. All five briefs annotated in place; nothing
deleted.

### DELIBERATE OMISSION: no Dropbox nightly promote tonight

A fresh Debug build exists, so step 1 of the seal would normally promote it to the Dropbox
top level. **It was not promoted, and this is a judgement rather than an oversight.** The
only testable change in 4.1.16.2201 is a **transmit-path** change that has never been
exercised on a radio, and check one of tomorrow's sheet exists precisely because it could
prove the fix unsafe. **Don keeps yesterday's build until the bench says otherwise.** The
NAS archive is complete, so nothing is lost.

### Cross-surface activity

- **JJFlex-NG:** one commit, `07624aec`. 51 insertions, 7 deletions, one C# file.
- **Worktrees:** `jjflex-45h` (`sprint45/track-h`) and `jjflex-codex`
  (`codex/coverage-563`) — both clean, no commits today.
- **JJFlex-private:** 1,589 insertions / 357 deletions across 11 tracked files, plus five
  new documents and the whole `for-noel/upcoming/` folder. The register went from 29,015
  to **30,999 CRLF lines**; **402 open**, highest **#691**.
- **Memory:** two new entries (`feedback_for_noel_docs_go_stale_on_the_shelf`,
  `reference_smartlink_registration_is_a_transfer`), both pointered from their topic
  index; `reference_flex_profile_scope_table` corrected on two points — its opening
  contradicted its own enumeration method, and the mic-profile autosave question is now
  answered rather than open.
- **jjf-data, jjflexible-connect, rigmeter, prism:** all clean, no activity.
- **Freight Fate:** `feat/career-1.9`, 1 dirty, **16 unpushed**, idle today. **Civ VI
  Access:** `main`, 2 dirty, **0 unpushed** (was 45 — it has since been pushed), idle
  today. Pushing Freight Fate remains Noel's call; both are covered by the dev mirror.
- **Codex:** no runs, no commits, no reports. Six loose briefs still in `for-codex/`,
  unchanged. No `codex-evaluation.md` entry owed.
- **External:** nothing on rarbox, Cloudflare, R2. NAS received the memory snapshot, the
  AppData config snapshot, the Claude-state snapshot, the dev mirror, the rigmeter
  snapshot and the 4.1.16.2201 debug archive.
- **NVDA:** the live and previous NVDA logs archived to `JJFlex-private/nvda-logs/` as
  `seal-20261002-2131-*`. Today's two captures — the 379 KB IO transcript and **the
  project's first JAWS Speech History** — are already there.

### Seal gates

- **Vulnerable packages:** none, across every project.
- **Memory drift:** 86 missing paths (43 in non-history entries), 56 symbols. **Neither of
  today's new entries appears in either candidate list**, so nothing today added drift.
- **Memory reachability:** 308 files, **0 orphans, 0 dangling links.** The archive sweep
  found nothing new to move — the stamped entries whose work is closed are already in
  `project_closed_history_index.md`. MEMORY.md is **13,922 bytes**, above the 12 KB seal
  threshold but with the headroom source already exhausted.
- **Instruction tests:** `CodexInstructionFileTests` + `IntegrationPassInstructionTests`
  — 5 passed, 0 failed. `codex debug prompt-input` confirms `AGENTS.md` is loaded; no
  sandbox `setup_error.json`.
- **`open-tasks-summary.md`:** regenerated at 21:28 against a 21:18 register. 402 open.

### Rigmeter snapshot — end of 2026-10-02

- **Work done, summed across every commit:** 51 insertions, 7 deletions, net +44, one file.
- **Repository size change:** net +44, one file differing.
- **By file type:** C# +51 / -7.
- **Scale:** 403 words, 3,438 characters, about three minutes read aloud, one printed page.
- **Branch-scope caveat, and it is the whole story today:** rigmeter measures JJFlex-NG.
  **Today's volume was in JJFlex-private** — roughly 1,589 tracked insertions plus about
  2,000 lines of new documents — so the +44 here understates the day by two orders of
  magnitude and says nothing about it.
- Snapshot written to `historical/stats/2026-10-02-07624aec.json`.

### Setup for tomorrow

1. **The bench sheet, at the radio, before the net.** Three tests, in order.
2. **Then `02-REVISION`**, which has the one decision blocking Sprint 46 Track A.
3. **Then documents 1 and 2** in `upcoming/` — Sprint 47's seven decisions and #456
   section 15.
4. **Do not tell Don his VOX is fixed until #678 part B is read.**

---

## END-OF-DAY SEAL — 2026-10-01 — SPRINT 45 FULLY MERGED, AND A FOUR-WEEK VOX MYSTERY TURNED OUT TO BE A GATE IN JIM'S ORIGINAL CODE

**Sealed 2026-10-01 on `sprint45/integration` at `8eff46a2`.** Two sessions in one
day: a merge-and-bench morning that closed Sprint 45, and an evening at the radio
that found the VOX root cause and then exposed that our whole profile model was
built on a wrong guess.

**45 commits on integration, 39 on `sprint45/track-k`, 8 on `sprint45/track-n`,
3 on `sprint45/track-l`. Nothing on `main`.** jjf-private: 36 commits.
Rigmeter `today`: **32,840 insertions, 2,682 deletions, net +30,158** across 118
files touched, 72 unique — **+32,263 / -2,512 of it C# across 110 files**.
Repository size change over the same span: **net +31,494**. Register **392 open**;
**five tasks opened tonight** (#677–#681) on top of this morning's #671–#676.
Dependency advisories: **zero**. **No build published and no tester pinged** —
the Dropbox nightly was skipped deliberately, see below.

### The morning: Sprint 45 merged, and the IJK arc closed on a filing rather than a seventh round

**`Radios.Tests` 4,357 passed / 0 failed** on merged integration. The
`JJFlexWpf.Tests` desk-safe filter — `KeyTreeTests`, `LayerHelpRowsTests`,
`KeyLayerHelpTests`, `LeaderNearMissTests`, `HomeFieldChordTests`,
`DelegateSurfaceTests` — **52 passed / 1 failed**, that failure being
`DelegateSurfaceTests` at **exactly 100 hooks**: the known-red #591, unchanged by
either merge and deliberately still in the filter. Build exit 0, exe stamped
13:39:20. **Containment 19 of 20**, with track-m proven superseded by **file
existence** rather than by commit titles — several track-m2 commits are also
titled "Sprint 45 Track M", so titles could not have settled it.

**IJK merged at `adbf9fe3`** with zero conflicts, track-i and track-j verified as
ancestors of track-k first. **Track N merged at `8eff46a2`** with one conflict in
`LexiconEnvelopeTests`, resolved to **3,075** (base 2,828 + IJK's 244 + Track N's
3) and **verified by running the test before committing** — the arithmetic alone
had already been wrong once that morning, when resolving one conflicting key made
a three-key addition look like one.

**The IJK arc took six Astra gates and every one came back NOT CLEAN**, each
finding defects introduced by the previous round's repairs: seven blockers, then
three, then two, then one, then one. **The bound fired on the last round, so the
G15 midpoint-ulp edge was FILED as #672 — with its known fix — instead of opening
round seven.** The six runs are now in `codex-evaluation.md`; see the seal
mechanics below for why they were not there already.

**Harness repaired on track-n.** `ConnectOwnershipTests` was failing at `Emit()`
before any assertion, because the test harness aliases `Radios` to `Headless` and
the picker had grown `Radios.`-qualified types with no `Headless` twin. Fixed by
mirroring the production row (`PickerRowPaths`, with `IsLive` computed rather than
settable so a stub cannot disagree with the shipped rule) and **forwarding**
`PickerSighting.AutoConnectMayChoose` rather than stubbing it — a stub would have
made the test read the test file's opinion instead of Track L12's rule. Proved by
a positive control: the same three tests go red with the predicate reverted.

### The morning at the radio

**#638's ownership dialog read correctly under BOTH readers** — NVDA first, then
JAWS, both clean. **#667 was witnessed exactly as predicted:** Noel answered
"someone else's" and the application offered no way back, which is also why a
hand edit of `config.xml` is not a recovery for a blind operator.

**The no-radios chain resolved completely, and it was two faults stacked.** A
fresh config tree had no SmartLink account bound, so nothing listed. Separately,
**two inbound Block rules on the 45n binary** meant `Discovery.SyncDrain` saw
zero non-local packets. His own GUI attempt could not fix it because **deny beats
allow and 36 rules share the display name "JJ Flexible Radio Access"**, so the
interface cannot tell them apart. Reading rules needs no elevation; only repair
does. **The elevated repair script was written for Noel to run — firewall rules
are not Claude's to change.** Both paths appeared afterwards.

**Also learned the hard way: the self-test's five probes are the host's own
loopback traffic**, which Windows does not filter, so they pass under a Block rule.
A control that can only exercise the working half is not a control.

**Rulings taken:** use local when it is available; **warn before the connect
rather than alarming after it** (#671); per-radio Settings is where an
operator-owned fact is DEFINED and the picker is a one-off override (#673, filed
as a CLASS with #667 as first instance); the firewall gap belongs in the installer
**and** in a Settings troubleshooter he named **the Connection Doctor**, which
should elevate in-app while saying what it will do (#674).

**Don's New York QSO Party conversation processed** — three asks, contest around
2026-10-17: VOX working, voice recording for contest CQ, and N3FJP co-existence
(#675, the long-lead one). The F1–F12 collision is why the leader-key shape
matters: claiming those globally would steal N3FJP's own macros.

### The evening: VOX, and why it could never have worked

**ROOT CAUSE, #565.** The PC transmit-audio stream only runs **while the operator
is already transmitting**. `remoteAudioProc` calls `startOpusInputChannel()`
inside `if (Transmit)` and stops it in the `else`, so while receiving the radio's
VOX detector is thresholding silence — and **gain is irrelevant to zero signal**,
which is exactly what Noel measured sweeping it to 100.

**Proved twice.** In his Verbose capture the channel started **exactly twice in 75
seconds**, 51911 ms and 72297 ms, each bracketed by `Mox:True`/`Mox:False` —
**1.6 seconds of open microphone, both of them manual keys.** And `Mox:True`
always *precedes* the channel start: transmit causes audio, audio can never cause
transmit.

**I claimed this collided with Noel's 2026-08-24 ruling and retracted it within
the hour, on his challenge** — *"I don't get the safety thing ... I think I ruled
such on the 24th because we were tracking something else."* He was right. `git
log -L` over the gate returns two commits: the 08-24 one (#208, the tone's clock)
and **`e68dabc5`, the original import**, and `18769f3c^` carries the identical
gate. **The gate is Jim's.** The ruling governs which SOURCE stops at unkey, in
its own words *"whichever source was feeding it"* — nothing about capturing the
microphone while receiving. **A code comment's framing was read as the ruling's
scope**, which is the expensive direction of error: a false "needs Noel's ruling"
note spends his attention on a question that was never open.

**Positive control, run by Noel on the bench into the dummy load:** mic input MIC,
hand mic, VOX armed — **the radio keyed immediately and repeatedly.** The
detector is alive; *"the radio refuses VOX"* is off the table. A hot electret
under bias voltage also demonstrated a hazard this entry had only listed as
speculation: **a mic hot enough to key on room noise is hot enough to key on the
screen reader.**

**RULED, and it supersedes the narrower shape I proposed:** stream whenever PC
audio is on, **regardless of VOX state**, because the recorder and the 30-second
pre-record buffer need the microphone captured while receiving too. His reason is
the durable part — *"That way if we add features, the stream's always
available"* — and the rejected alternative, a predicate ORing the feature flags,
fails silent for whichever feature forgets to join it. **Which is the defect this
entry already cost four weeks on.**

### Then the profile model came apart, and the vendor had published the answer all along

**Noel asked for the Flex manual.** It overturned my conclusion inside ten
minutes. **VOX is in the MICROPHONE profile** — so are the TX filter, PROC, DEXP
and the monitor, all the things that sound like transmit settings. The full field
lists for all three profile types are now in
`reference_flex_profile_scope_table` and
`planning/active/2026-10-01-profile-scope-ground-truth.md`.

**My "radio NVRAM, outside every profile" claim is withdrawn, and the reasoning
error is worth keeping.** It rested on VOX surviving four loads — a global
profile, a power cycle, a reconnect and two TRANSMIT profiles. **None of them
touched the mic profile.** Each load had a positive control proving it *took
effect*; not one proved the load could *reach* VOX. The controls were spent on the
wrong axis, and that lesson is now appended to
`feedback_show_the_mutation_is_reachable` as its bench-experiment instance.

**Noel's competing hypothesis was the better one to test**, and our own code had
already named the mechanism: `ProfileSkipReason.RadioDidNotReportAutosave` says *"a
live change made while autosave is **secretly on** lands in the owner's profile
permanently."* That is his *"you just don't see it"*, written down in this
repository. It should have been grepped before asserting.

**Four entries filed, all with one shared cause:** we had to invent a vocabulary
and a scope model before knowing what a Flex profile contained. **#678** profile
scope and the enumeration method — load a profile and read the propertyChanged
burst, because the radio announces every property a load changes. **#679** the two
menu names are INVERTED: `Radio > Profiles` holds the radio's profiles while
`Radio > Profiles on This Radio` holds the computer's presets and cannot select
the radio's at all. **#680** the three profile intents go in through `AddChecked`,
which appends `": On"`/`": Off"` to the label, so a mutually exclusive group
announces itself as three switches — `AddRadioChecked` exists in the same file for
exactly this — plus no route back to `NotAnswered` and an intent that can be armed
with no profile chosen. **#681** `AudioChainPreset` is a lossy copy of a mic
profile, missing VOX, ACC, DAX enable, Show Meter in RX and AM Carrier Level, so
"use my transmit audio" would not carry VOX to Don's 6300 and cannot put it back
either.

**The design question left for tomorrow, deliberately:** on a borrowed radio the
live-state path is forced, but on the operator's OWN radio a real mic profile is
strictly better — the radio persists it, it survives power cycles, SmartSDR sees
it, and our field list stops mattering because a real profile is complete by
construction. **Noel's call, and the session stopped there on purpose:** *"I don't
want to solve it tonight."*

### Two more findings from the same traces

**#643 narrowed, and the narrowing is the useful part.** Two launches a minute
apart cut `'Searching for radios'` at word 2 of 3 after **91 ms both times** — an
operator cannot press a key at the same millisecond twice, so **the cut is ours**,
our own window lifecycle, not the operator. That halves the entry's open question,
which the trace could not previously distinguish because it records no focus
changes. Also recorded: `'Detailed capture started. Reproduce the problem, then
stop the capture…'` cut at word 4 of 17, so **the tool used to report defects is
inside the blast radius.**

**#677 answered rather than left open.** The provisional-change receipt says a
change will not survive disconnect; VOX survived a disconnect, two reconnects and
a full power cycle with no profile save. The trace proves nothing of ours wrote it
(`owner initialisation ... NOT run`, station Unconfirmed). **The sentence is false,
not mis-worded**, and the fix is a split by category — which is #678. SmartSDR's
own answer is better than ours: it marks a modified profile `*Default`, **a
persistent state rather than a transient utterance**, and the non-visual
equivalent sidesteps #643 entirely.

**#551 is working as designed** and the remaining half is a scheduling decision:
`RetitleForHandoff` pins the spoken name on purpose so the caption change cannot
become a cut-off or doubled announcement. Two windows exist, so two get announced.
The single-window redesign is the fix and it has no register number yet.

### Cross-surface sweep

- **Worktrees:** integration 45 commits today, track-k 39, track-n 8, track-l 3.
  track-f, -g, -h, -i, -j, -m, -m2 idle, all clean. `jjflex-codex` on
  `codex/coverage-563` idle and clean — **it is not a Sprint 45 worktree and is
  not part of the cleanup.**
- **Sibling repos:** `jjf-data`, `jjflexible-connect`, `rigmeter`, `AetherSDR`,
  `Hamlib` all idle and clean. **`rigmeter` still has no git remote** — this
  machine and the NAS dev mirror are its only copies.
- **Freight Fate:** `feat/career-1.9`, idle today, 1 dirty, **16 unpushed
  commits.** **Civ VI Access:** `main`, idle today, 2 dirty, 0 unpushed. Pushing
  those is Noel's call, not a sealing session's; the dev mirror covers durability.
- **Codex:** eight runs today, **zero Codex commits** — every run was a review and
  left source and HEAD unchanged, which is the sandbox design working. **Six of the
  eight were unlogged** in `codex-evaluation.md` until this seal.
- **Mailboxes:** 14 `for-claude` reports from the IJK arc are still outside
  `done/`; their work landed and merged, so they are processed-but-unfiled rather
  than carried over. `for-codex` holds 2 real briefs and 4 `ANSWER-` files outside
  `done/`.
- **Memory:** 11 files touched today. One **orphan** found by the reachability
  check — `feedback_rulings_must_reach_the_register_writer`, authored 07:35 and
  never indexed — now indexed beside its near-twin
  `feedback_relay_rulings_immediately`, and **the two are cross-linked**: they were
  written the same minute by two different sessions, so neither author could see
  the other's. Zero dangling links across 306 files and 10 indexes.

### Seal mechanics

- **Dependency advisories: zero** across all 20 projects.
- **Memory drift:** 44 non-history path candidates, 56 symbol candidates — both
  consistent with the standing "do not chase to zero" guidance. **One NEW flag
  appeared and it was mine:** tonight's reference entry wrote a JJFlex-private path
  with the tree name prefixed, which the checker cannot resolve. Fixed, because a
  false positive in that tool is how people learn to ignore it.
- **Codex gates:** `CodexInstructionFileTests` + `IntegrationPassInstructionTests`
  **5 passed**; `codex debug prompt-input` positive control **PASSED** (Codex does
  load the rules); no `setup_error.json`, sandbox healthy. Codex resolves at
  `%LOCALAPPDATA%\Programs\OpenAI\Codex\bin\codex.exe`.
- **Backups:** memory **10 of 10 projects**; `.claude` state tree; AppData config
  43 files; `C:\dev` mirror; JJFlex-private after the AAR.
- **NVDA logs archived** to `JJFlex-private\nvda-logs\nvda-logs-20261001-214225.zip`
  — both the live log and `nvda-old.log`, which are recycled on every NVDA restart
  and are taken at the seal or lost. Never in the repo: this one is public.
- **Rigmeter snapshot** written to
  `historical\stats\2026-10-01-8eff46a2.json`.
- **MEMORY.md is 13,922 bytes, still above the ~12KB seal threshold.** The archive
  sweep found **six stamped entries and none of them is linked from the core**, so
  archiving them yields no headroom. **The core is over threshold because of
  always-fires RULES, not because closed work is lingering in it** — which means
  the next reduction has to be a judgement about which rules still need to fire
  without a cue, and that is Noel's call rather than a sweep's.
- **DELIBERATELY SKIPPED: the Dropbox nightly publish.** Noel deferred it this
  morning pending VOX testing; VOX testing then found a root cause rather than a
  pass, so there is nothing a tester should be handed tonight. **Also held:** the
  merge to `main`, and the `jjflex-45h` worktree.

### Setup for 2026-10-02

**The profile design session, interactive and deliberate.** Noel: *"let's go
through this design tomorrow deliberately and interactively ... a good model will
not only make sense but manage radio ownership, profiles and settings, and making
sure that we don't mess up Don's profile later."*

**Start from `planning/active/2026-10-01-profile-scope-ground-truth.md`**, whose
first section is the plain-language statement of what each Flex profile actually
holds, and whose acceptance test is the one to hold the design to: **it is done
when Noel can state it in a few sentences he finds obvious, without naming Flex's
profile types at all.** Reconcile it against
`2026-09-29-design-profile-system-as-intended.md` — that doc asked tonight's
question first (*"does our local record hold everything a Flex mic profile
holds?"*, flagged as the thing that decides whether the feature is lossy and
*"should not be guessed"*), and **its prescribed mic/transmit split does not match
Flex's**, which is a consequence it could not have known.

**The five decisions, in dependency order:** does 4.x autosave mic and TX profiles
(a two-step bench test, and everything else depends on it); owner versus guest
mechanism; our three axes versus Flex's three types; naming and the written
explanation, both his; then the mechanical fixes, which are small and independent.

**Ready to build independently of all that:** #565's streaming change is specified
with its bench verification listed, including the step that could surprise us —
PC audio on, VOX off, not transmitting, and the radio must stay unkeyed.

**Still owed from the morning:** the operator-facing walk of the alarm prose, and
Don's nightly release notes once there is something worth handing him.

## END-OF-DAY SEAL — 2026-09-30 — FIVE DAYS SEALED AT ONCE, TWO RULINGS RECOVERED FROM SIX WEEKS AGO, AND THE FIFTH ROUND OF ONE BUG POINTS AT AN UNBUILT FIX

**Sealed 2026-09-30 on `sprint45/integration` at `23523697`, covering FIVE days —
2026-09-26 through 2026-09-30.** The previous seal was 2026-09-25, so 09-26
onward had no record. **09-27 and 09-28 were completely idle**: zero commits on
any branch, zero tasks opened. The substance is three working days.

**12 commits on integration, 27 on `sprint45/track-l`, 2 on `sprint45/track-n`.
Nothing on `main` in five days.** jjf-private: 5 commits today.
`Radios.Tests` **3,834 passed / 0 failed** on merged integration; the
`JJFlexWpf.Tests` desk-safe filter **52 passed / 1 failed** — the known-red
`DelegateSurfaceTests` (#591), unchanged from the 09-25 seal and deliberately
still in the filter. Tasks **#640 through #669** opened across the window,
**38 in all**; register **381 open**. Dependency advisories: **zero**. No build
published, no tester pinged.

### What landed on integration

**09-26.** Don's notes stop underlining their headings, and the reason
generalises to every plain-text artifact a screen reader reads — a row of hyphens
is punctuation the reader announces, so it is noise between a heading and its
text (`1bce7216`). Then `seal` became `archive` throughout Track H (`dcce4838`,
#626), because *seal* is the operator's own ritual word and should not be spoken
back to him as a feature name.

**09-29, Track H16 through H19, then the merge.** The drop window stopped
describing the saved file and the file began describing itself in a header
(#625). `txMeters` numbers are now written identically on every machine, so a
culture that formats decimals differently no longer produces a trace its own
auditor cannot read. The rate limiter moved off a 32-bit `TickCount`, so a
machine up 25 days still limits correctly (#649). A connection forgets the
previous radio's meters before hooking the new one's, so nothing it reports can
be erased. And `TxFactAudit` keeps tune and transmit apart, so a tune's carrier
never reads as a transmission's power (#625). **Track H merged** at `442a506a`,
3,834 / 0, and the lexicon gate was fixed to print the fingerprints it had been
leaving to be worked out by hand (`23523697`, #629).

### The theme — the register learns what the mailboxes already knew

**Two unrelated threads converged on one disease: a decision that existed, in
writing, somewhere nothing would look.**

A triage of `for-noel` found the mic-profile ownership design complete and dated
**2026-08-18**, with answers to all six of its questions dated **2026-08-19** —
including the single word *"ratified"*, and including the Margaret test's
conclusion that ownership cannot be derived from a SmartLink account, because
connecting to someone else's radio with their account makes you the owner as far
as SmartLink can tell. **That same conclusion was reached again from first
principles on 2026-09-29.** The answer file had been processed and archived;
processing had meant *built*, not *recorded*.

The iterator lane's fifth consecutive round on the same #619 ruling pointed the
same way. Every round fixed a consumer of stale WAN evidence. **The source fix
was ruled YES on 2026-09-25 as #620 and is unbuilt.**

**A shipped implementation is not a record of the ruling behind it.** Code says
what was built, never what was chosen or chosen against. That is now the second
clause of the disposal test in
`memory/feedback_important_stuff_gets_archived_or_annotated.md`: not "has this
been acted on?" but "is the DECISION recorded where a future session will look?"

### #619 after five rounds — the blocker is a second evidence path

**The picker learns WAN availability two ways**, and every fix since L6 hardened
one of them:

1. a `RadioFound` sighting carrying `WanListProvenance`, which
   `PickerSighting.Decide` and `Reassess` both understand; and
2. `ReconcileAvailability`, reading the process-wide static `_wanRadiosBySerial`
   bank, **which sets `WanAvailable` and leaves the sighting null.**

`Reassess` guards on `wanSighting is FlexBase.RigData`, so a bank-fed row falls
through to `Ignored` — it has nothing to be asked about. After a drop it still
reads online and `AutoConnectMayChoose` accepts it, so the timer can dial a
handle the server has already forgotten. **An ordinary saved-radio path, not an
artificial state.**

**#620 is the fix and it is not a redesign.** The bank already clears itself on
every teardown the application initiates — `CycleWanSession` and a forced
`apiInit`, three call sites — and the invariant is written down twice by its own
author, including *"a stale handle must never be dialled."* **The gap is one
event class: the far end dying never reaches machinery that already exists and
already states the right rule.**

### #634 — the defect was ROUTING, and a wording fix could not reach it

Three of the operator's own rewrites had moved a fact, and correcting them was
still not enough: **one lexicon key served two states**, so the corrected
sentence 6 remained false for a client the radio HAD identified but which may
have left since. Fixed in L11 and verified by review.

**No wording of a single key is true for two states that differ in the thing the
sentence asserts.** So the review question is not "is this sentence true?" but
**"how many states reach this key, and is it true for every one?"** Reading the
string cannot answer that; the call sites can. Recorded in
`memory/feedback_read_assembled_sentences_not_source_lines.md`.

### Two sentences that pull against each other

**#663 asks to shorten the discovery count for terse verbosity. #555 records
that the operator diagnosed an eight-hour power outage 400 miles away using that
count alone.** Shortening it to "3 radios" is terse and deletes a diagnostic
already used in anger; "3 radios, 1 offline" satisfies both. Both tasks now say
so, because either one fixed alone would undo the other.

### Unmerged and why

`track-l` (31 ahead, NOT CLEAN, one blocker), `track-n` (1 ahead, needs a rebase
50 behind plus the corrected predicate), `track-i`/`-j`/`-k` (one unit, awaiting
a GO), `track-m` (retired rather than merged, #627). **Every uncontained branch
has a recorded reason** — the containment sweep passed with no surprises.

### Housekeeping worth knowing

- **Mailbox retention ran for the first time.** `for-claude` went from 13 live
  files to 1; `for-noel` from 46 to 3. Every transfer is an exact rename with a
  manifest naming where each file's content is annotated. **All nine older `ASK-`
  files turned out to be already answered** — one of them six days after its
  question was ruled.
- **NVDA transcripts were archived for the first time in five days**, compressed
  because today's is 11 MB where the 09-25 precedent was 10 KB.
- **The drift checker sweeps six fixed trees and no worktrees**, so during a
  sprint any entry naming a branch-local symbol reads as stale. Today's two new
  symbol flags are exactly that and should not be "fixed".
- **`open-tasks-summary.md` was stale when checked** — the register was appended
  to after the regeneration. The mtime check caught it, which is the whole reason
  that check is written as an mtime comparison.

### Setup for tomorrow

**Four things wait on the operator:** the I/J/K carry-forward GO; a new draft
sentence for the may-have-left disconnect reason; whether "3 clients connected:"
may head a list containing a may-have-left row; and confirmation that
auto-connect waiting for a current list is the intended trade — **if it waits, it
should say what it is waiting for.**

**The recommended next build is #620, not a sixth scoped patch.**

**Three threads now converge on one unruled question** — whether autoconnect may
act on evidence it has not confirmed. #638's startup bypass, #619's bank-fed row,
and L11's startup-drop bench question. **One ruling closes all three.**

## END-OF-DAY SEAL — 2026-09-25 — THE FACT STORE MERGES, SIX RULINGS ARRIVE AND FIVE OF THEM DELETE WORK, AND A RULING NOBODY COULD MAKE UNTIL IT WAS TOLD AS A STORY

**Sealed 2026-09-25 on `sprint45/integration` at `bb253022`.** 3 commits on
integration, 6 on `sprint45/track-h` and 1 on `sprint45/track-m2` (all overnight, from
the iterator lane, which stopped at 01:28). jjf-private: **15 commits**.
`Radios.Tests` **3611 passed, 0 failed** on merged integration; the `JJFlexWpf.Tests`
desk-safe filter **52 passed, 1 failed** (known-red `DelegateSurfaceTests`, #591).
Tasks **#625 through #630** opened; register **343 open**. Rigmeter today: 535
insertions, 252 deletions, net +283 across 9 files. No build published, no tester
pinged.

### The fact store merged, and the branch it merged from was not the one named

`sprint45/track-m2` (Tracks M through M4) is on integration. **The handoff pointed at
the wrong branch**: it named `sprint45/track-m` as "the fact store's foundation", and
that branch **also contains Tracks I, J and K** — Track I gated on #611, and **the
very track whose 222 keys the same evening's ruling quarantines BECAUSE it is not
merged**; Track K refused by review. `track-m2` carries none of the three and is a
strict superset of m's fact-store work.

**This is the containment sweep INVERTED and it belongs in the SOP.** That sweep asks
whether a track that should have landed did. Here a track that must NOT land rides
inside another branch, and **nothing fails** — build fine, tests green, sprint reads
as merged. Recorded in #627.

### Six rulings, and five removed work rather than specifying it

- **#625** the drop window stops describing the saved file; **the file describes
  itself in a header.** Three review rounds had produced three more precise false
  sentences — the signature of a claim the app cannot structurally verify, because it
  asserts properties of a file written by several independent writers. The rule
  generalises: **put the claim where the knowledge is.** Noel's question sharpened it
  further — that file's whole purpose is to LEAVE the machine, and a header travels
  with it where a window's sentence cannot follow.
- **#626** `seal` becomes `archive`. Noel tripped on his own word — *"Why would the
  system need a seal while someone's using the product, that's something I do"* — and
  **the replacement was already in the code**: what the operation produces is called
  an archive everywhere. About 1,000 occurrences over 20+ files; Sol work.
- **#627** the 222 Track I keys are **quarantined, not deleted**, because a deletion a
  later merge must reverse is an absence and absences are what this project fails to
  notice. `LexiconSchema.cs:188` already skips comment lines, so no format change.
  **The guard got three facts rather than one**, including one not in the ruling:
  nothing may be quarantined except Track I's alarms, or "comment it out" becomes a
  general way to silence a failing key.
- **#628** a **notifications/event buffer** replaces the dialog-with-buttons. Noel
  proposed it after three exchanges spent polishing that dialog's label, help text and
  name — and **the buffer deletes those questions instead of answering them**, which
  is the test of a better design. **He then refined it twice**: the win is the
  navigation idiom and NOT the absence of a visible surface (a good list is both at
  once, and structure helps a blind operator rather than conceding to sighted ones);
  and *"events that happened"* is the bigger half, because it makes delivery an
  ATTRIBUTE of an event rather than the reason the record exists.
- **#629** found by tripping it: **changing any lexicon string now breaks two tests**,
  because every unclassified string is frozen by a fingerprint of its TEXT. The
  evening's own heartbeat rename was green on integration, the fact store was green on
  track-m2, **the merge was clean, the build passed, and two tests failed.** The
  collision class git cannot see — and the gate working exactly as designed.
- **#630** vendor patches move into our own file via `partial` plus `partial void`
  hooks, so each patch shrinks to one line and the logic survives an upgrade. **The
  half that matters more is a test**, because `MIGRATION.md` item 2 still calls itself
  *"the only code edit inside the vendor tree"* while patch markers sit in six files.
  A document drifts silently; a test cannot.

### #620 approved, and HOW it was approved is the lesson

The three-line `Radio.Connect` re-hook is a yes. **The mechanism was explained
correctly three times and could not be ruled on** — Noel: *"You haven't really
explained what it does yet."* One paragraph of operator experience earned an immediate
*"Hell yeah that makes sense and should be done."*

The paragraph: Don drops once, reconnects on a reused object, and **from then on the
app can never tell him he has lost the radio again** — it still shows CONNECTED, the
keepalive runs into nothing, the meters simply stop, and nothing is announced because
nothing was detected. **The app actively asserts something false**, which is the
hardest failure for an operator with no screen to glance at: silence from the radio
and a working radio with nothing to report are the same experience.

Filed as `feedback_rulings_need_the_experience_not_the_mechanism.md`. **A correct
mechanical explanation is not a decidable one.**

### The AM power question closed, then reopened, then closed properly

Yesterday's 21 W reading at a setting of 100 was written up as *"the number is not
watts, and that settles #444."* **Noel's own counter-hypothesis exposed it as
underdetermined** — a clamp and a rescale both predict 21 W there — and the
discriminating test was his: set 25, read forward power. **4.8 W. Rescale.** The field
is a percentage of the mode's maximum.

**And it falsified the fix he proposed in the same breath**: capping the AM field at
25 would have cut his AM output to a fifth. The test he designed killed his own
answer, which is the test doing its job. Three stamps were rolled back and re-earned.
Also established: the cap is **amplitude headroom, not duty cycle**, and the radio's
cap is a different thing from the operator's choice.

### Cross-surface activity

- **Iterator lane, overnight to 01:28:** Tracks H10 through H15 on `sprint45/track-h`
  (6 commits), Track M4 on `track-m2`, about 14 reports into `for-claude`, and a
  `00-START-HERE` index that was genuinely well built.
- **Memory:** two entries written today and one **extended**.
  `feedback_build_instrument_traps_that_print_success.md` came from Track H11's
  session — **and this session walked into its trap hours later**, so it gained two
  instances: a pipeline's exit code is the LAST command's (`dotnet test` piped to
  `tail` reported success on a run with two failures), and the CA1806 flood contains
  the word `error`, so a filter on it swallows the verdict entirely.
- **jjf-private:** 15 commits. Priority queue **13 to 8**; five settled, two retired
  as already answered.
- **Bench, no transmit:** `daxiq_available=16` and `daxiq_capacity=16` (a live answer
  for #456), `max_internal_pa_power` **not reported** (so the PA maximum is not
  readable, which supports #608's numberless fix), and `external_pa_allowed=1` unread
  by us.
- **Sibling repos** (jjf-data, jjflexible-connect, rigmeter, Freight Fate, Civ VI): no
  commits today.
- **Dependency check:** no vulnerable packages. **Codex instruction tests:** 5 passed.
- **Drift check:** 85 missing paths, 56 missing symbols; **nothing written today is
  flagged**, which is the number that matters. `project_codex_interop.md` and
  `feedback_model_allocation_one_reviewer_per_artifact.md` want a look tomorrow.

### Decisions and scope changes

- **#456 reshaped twice by Noel, and the second changed what it is FOR.** *"Rock solid
  ... it hinges on a lot of things that we'll need later"* makes it a FOUNDATION.
  Then: *"transmit and receive streams are synced ... and that it can be used to
  listen back to transmissions."* **Listening back is now the primary requirement**,
  because an operator cannot judge their own audio while producing it — speaking
  occupies the faculty they would judge with. So **the recording layer is not support
  for the feature, it IS the feature.** A prototype is authorised. Both folded into
  the brief before it launched.
- **The #620 patch and #630's refactor are decoupled** — #630 makes the NEXT patch
  cheap and does not block this one.
- **Claude's weekly meters were reset** using the one free reset, so there is no
  safety net before the natural reset. Fable had maxed.

### Rigmeter snapshot — end of 2026-09-25

**Branch-scope caveat:** measured on `sprint45/integration`; the 6 overnight
`track-h` commits are not in these totals.

- Commits 3, unique files 5, insertions 535, deletions 252, net **+283**
- By type: `.tsv` +244/-224 (the quarantine), `cs` +288/-25 (the guard test and two
  corrected tests), `.json` +2/-2, `xaml` +1/-1
- Snapshot: `historical\stats\2026-09-25-bb253022.json`

### Setup for 2026-09-26

**Noel returns to this window in the morning and will be monitoring the Blind Hams net
while working** — he is net manager and dealing with a volatile NCO, so his attention
is divided. `for-noel/priority/00-START-HERE-2026-09-26.md` is built for that: **eight
items, one question each, recommendation attached**, ordered by what they unblock. Two
recommendations come straight from rulings he has already made.

Also ready: **#620's build brief** (Sol or a ruled track, the plan already written),
**#626's rename** (mechanical, Sol, independent of #620), and a proper audit of unread
radio capability — FlexLib parses **231 status keys** and we consume a fraction. **He
offered bench time.**

## END-OF-DAY SEAL — 2026-09-23 — THE PROFILE WORK MERGES, THE OPERATOR FINDS IN FIVE MINUTES WHAT NO READER COULD, AND DON'S RADIO TURNS OUT TO BE A CONNECTOR

**Sealed 2026-09-23 evening, on `sprint45/integration` at `d106c992`. Written
alongside the 2026-09-22 seal below — neither day was sealed at the time, and
this entry covers 2026-09-23 only.** 14 commits across all branches today, 9 of
them reachable from integration. Radios.Tests **3468** on the merged
integration branch, 3487 on `sprint45/track-j`. jjf-private: 27 commits. Tasks
**#604 through #611** opened; register now **325 open**. Build
**4.1.16.2026** produced at 05:24 and **HELD** — nothing published to Dropbox,
by Noel's ruling. 73 unpushed commits in JJFlex-NG; pushing is his call. Zero
vulnerable packages. **THREE TRACKS WERE STILL RUNNING WHEN THIS WAS WRITTEN:
Track K (`sprint45/track-k`, the safety-speech boundary), Track H2
(`sprint45/track-h`, the capture bridge's three refusals) and Track L
(`sprint45/track-l`, the SmartLink registration verdict). None of their work is
in the figures above.**

### The day in one line

Three weeks of station-first work merged before dawn; Noel connected to his own
8600 and found four things wrong in the first quarter of an hour that four
reviewers could not have found; Astra at `xhigh` proved the speech "repetition"
is three interrupted beginnings with the real sentence never spoken once; and
Don's months of undervoltage shutdowns turned out to be a Powerpole connector.

### Four rulings before five in the morning, all in `tasks.md` in his words

- **04:41 — the profile intent DOES govern the owner's TNF write, and the
  register was wrong, not the code.** *"If the owner says to leave stuff alone
  we need to leave junk alone."* TNF gets no gate of its own, so the shared
  test guarding microphone input, VOX and the keyer is not loosened. **This
  removed one of Astra's four named changes with nothing to build.**
- **04:44 — a guest takes two slices, whatever their layout says.** *"if I'm
  coming into a radio that's not mine, the max number of slices it grabs on
  startup should be two."* An owner with company gets their remembered layout
  back, up to what is free. Neither pads beyond free capacity (#587).
- **04:44 — the no-layout sentence stops claiming why.** It said *"only one
  slice was free"* and never checked capacity — it asserted something it did
  not know. It now says what happened: *"...so you have one slice on the
  radio's own default frequency."* Third named change closed.
- **04:42 — no commas in the supply-voltage names, and the place phrase gets
  two lengths.** "Low supply voltage before fuse" normal, "before" terse. The
  phrase cannot be dropped: both radios publish `+13.8A` and `+13.8B` and mean
  different points by them, so the identity is name AND description
  (`project_meter_identity_is_name_plus_description`).

**And two more that are about how we work:** *"even though there is more cost
to keep codex going ... it saves me a ridiculous amount of time"* (04:52), and
*"it can escalate to Astra in the parts that it needs to, not always the whole
thing"* (07:05) — every review brief from here asks for a per-section verdict
and an explicit "this one needs a harder reader, and here is why".

### The merge — Tracks G3, G4 and G5 land on integration (`06016112`, 05:17)

Track G5 (five commits) applied the surviving named changes from Astra's
review: the speaker teardown bound to its originating audio run; the deferred
live-audio apply given its own captured batch identity instead of a mutable
field; the abandoned apply no longer deleting an earlier operation's snapshot
and records; the preset's receipt about what it could not apply faithfully
carried to the announcement and the trace instead of being dropped. **All three
of that last group are the same shape — work that outlives the thing it belongs
to.** Then `913cff86` says at the TNF write why it is gated, in Noel's words,
so nobody "fixes" it back.

Two tasks opened by the merge itself:

- **#604** — source-shape tests read a fixed-size window of a method, the
  methods grew past it, and the assertions went **vacuously green**. G5 bounded
  the two it touched by the next symbol; the rest of the sweep is open.
- **#605 — mine.** `SpokenAgeTests` was missing its statics collection and was
  verified with a filter naming only the classes the change touched. **The
  filter excluded the one guard whose job is to notice a class it has never
  heard of.** Caught by the unfiltered merge run a day later. The habit: after
  adding or moving a test class, run the named project unfiltered once.

### Noel at the radio, 05:29 to 05:45 — four findings, none of them reachable by a reviewer

1. **#551 / #550 — the duplicate has two owners.** We say
   `connect.discovery.searching`; NVDA says "Searching for radios" six seconds
   later because that is the window caption. Neither owner knows about the
   other, so no arbiter can collapse them. The 09-02 wording ruling could never
   have fixed it.
2. **#606 — seven utterances before he could press Enter**, and announcements
   surfacing during whatever he did next. *"we're back to repeating stuff
   that's been spoken before."*
3. **#607 — which profile did I just get?** It took twenty minutes and a trace
   to answer, and **the app knew the whole time**: `ProfileGlobalSelection:
   JJRadioDefault`, `station outcome=Unconfirmed`, `autosave=True`, all logged,
   none spoken. The entry was opened saying "always global, no choice"; **both
   halves were wrong** — the operator's Default-flagged profile decides, and
   the per-radio choice is built, persisted, tested and called by nothing.
4. **#352 hit live — his registered 8600 told him it is not registered.** Not a
   regression and not the merge: sixty files changed and none in the
   registration path. **The trigger is location** — a remote connect is exempt
   by construction, a local connect is the only path that asks. And he answered
   "I only use this radio here", which records `LocalOnly` per radio **for
   good**, so a question with a possibly false premise collected a permanent
   answer.

### The transcript, and what it turned the speech defect into

An NVDA speech transcript was taken at IO level for the run
(`JJFlex-private/diagnostics/nvda/nvda-speech-20260923-0545-startup-speech.log`)
and briefed to Astra at `xhigh` with byte offsets and utterance counts —
measurements, where four earlier register entries had each carried an accurate
description and no count.

- **The repetition is not repetition.** All three submissions of the listening
  sentence were **interrupted**, at four, four and two words of ten. Behind
  them sat a clause saying the station restore was unconfirmed, **withdrawn
  unstarted every time and never spoken once.** The lost information is the
  defect; the stutter is the symptom. Neither instrument shows this alone.
- **It killed my hypothesis by name.** I had written the three-windows-at-
  startup explanation into the register as the live one. The observed replay
  triggers are ordinary app interrupts; a new window is not required. **The
  brief asking for disagreement is the only reason that surfaced in twenty
  minutes rather than in another month.**
- **The SmartLink half is a different mechanism:** the run received an
  explicitly **empty** radio list and the application promoted that absence
  into a registration verdict, then collected a lasting preference under that
  premise.

### Track J built the rule, and Sol refused it

Five commits on `sprint45/track-j` (07:20 to 07:30), 3468 to 3487 tests:
recovery attaches to the obligation rather than to the next utterance, three
tests inverted because **they had pinned the defect as the contract**, and the
dialog title no longer outlives the window it names. Sol's review at 07:47:
**DO NOT MERGE.** A definite startup regression — closing the outgoing search
window can withdraw the incoming picker's still-unsent title, which is exactly
the insurance the track kept. Protected safety speech has real loss paths, the
claimed priority holds only within the held train, and **three** direct
safety calls carry no subject, not the two the report claimed. It also found
the report's `#562` is a phantom: no such register entry exists, in either
file, though source and tests repeat the number.

### #611 — the gate, and why the two tracks cannot simply merge

Astra's scoped safety-speech design (09:03 to 09:17, `xhigh`, read-only) found
that **Tracks I and J merged as they stand can erase the transmit-cut warning
with no radio fault and no elapsed estimate**: an old alarm's late completion
collapses the shared urgent deadline, the waiting alarm runs the full discard
that really does clear protected entries, and the cut is gone along with its
attempt. The fix it asks for is a speech-boundary integration, not an alarms
redesign — one coordinator holding one speaking-turn token, and the destructive
discard replaced by an ordinary cancellation that cannot delete facts. **#611
blocks both merges. #589's delivery gate stays closed.** That design is Track
K's brief, running tonight.

Its own idea, worth keeping: **a safety episode is a fact; speech is only an
attempt to present it.** Failed delivery, silence, a timeout or a reader swap
cannot erase the fact and none of them is proof the operator heard it.

### Don — root cause found, and the channel behind it

- **It was a Powerpole connector** (06:52). *"he connected and reconnected the
  power pole connectors and it works now, no undervoltage anymore, no
  shutdowns."* It fits every symptom: fine at receive current, sagging when the
  PA draws. **The alarm subsystem moves from diagnosis to insurance** — lower
  urgency, same value, and it does not excuse Astra's six defects in it.
- **Three new notes → #608** (AM shows 100 W while the radio does about 25,
  which turns #426's units question into something an operator hits on every
  mode change), **#609** (the equaliser can no longer be adjusted while
  transmitting, named as a regression), **#610**.
- **#610 is the one that stings.** Every private tester is on `4.1.16.1921`,
  built 2026-09-05. Don's first item this morning was VOX settings not being
  visible — **that surface shipped 2026-09-07 and he has never had it.** A
  stale tester does not merely delay feedback, it produces feedback that cannot
  be trusted in either direction. **Ruled 06:59: the gap was deliberate** —
  surgery, and then a build not fit to send. *"releasing it with these issues
  isn't helpful even though it fixes some things."* What is worth fixing is
  only that **nobody can see how stale the channel is**; the seal should read
  the published build's version and say how far behind HEAD it is.
- **I argued the other way and was wrong twice** — the speech defect is in his
  current build too, so shipping does not add it, **but the profile SELECTION
  is not fixed either**, as #607 proved on this very build. "His loudest
  complaint is fixed" was half true, and the visible half is the half that is
  not.

### Seal mechanics

Vulnerable packages: **zero**. Memory drift check: run, only pre-existing
candidates, no new entries. MEMORY.md is **13,011 bytes**, over the ~12 KB
threshold, and the archive sweep found nothing newly stamped — carried again.
Rigmeter snapshot written to `historical/stats/2026-09-23-d106c992.json`;
memory backup `memory-20260923-183719.zip`. **Two of today's Codex runs are not
yet in `codex-evaluation.md`** — the Track J verification and the safety-speech
episode design — which is a gap in the log the seal is supposed to close;
carried to tomorrow.

### Rigmeter snapshot — end of 2026-09-23

On `sprint45/integration`: 9 commits, 14 unique files, **+1,021 / -72, net
+949**; C# +818/-56 across 14 files, markdown +191/-10, VB +7/-1. **Branch-scope
caveat: this misses Track J's five commits on its own branch and everything the
three tracks running tonight will produce.** Across both sealed days together
rigmeter reports 33 commits, 62 unique files, **+16,696 / -1,731, net +14,965**
— 8.9 hours read aloud, 334 printed pages.

### Setup for tomorrow

1. **Collect the three running tracks** — K, H2 and L — and read each report in
   a clean window before deciding anything. Track L's first half is an
   investigation that may contradict its own brief; that has happened twice
   this week and both times the brief was wrong.
2. **#611 is the merge order.** Nothing from Tracks I or J lands until one
   coordinator owns the speaking turn. Track K is that work.
3. **Log the two missing Codex runs** in `codex-evaluation.md`.
4. **#607's cheap half ships alone:** say which profile loaded, through the
   lexicon, at a verbosity that can be turned down — and say honestly when the
   load could not be confirmed.
5. **Then the publish question.** #610 wants a staleness number somebody sees
   daily; the build itself still waits on the SmartLink symptom being
   explained, which is Track L.

## END-OF-DAY SEAL — 2026-09-22 — FOUR REVIEWS IN ONE EVENING, THREE REFUSALS, AND EVERY REFUSED TRACK WAS GREEN

**Sealed retrospectively on 2026-09-23 evening; nothing was sealed on the night
itself, by design — Noel went to bed at 22:31 and the tracks ran on his
standing word.** 36 commits across all branches, 24 of them reachable from
`sprint45/integration`. jjf-private: 55 commits. Tasks **#593 through #603**
opened; 314 open at end of day. **Nothing merged and nothing pushed** —
applying a reviewer's named changes is new code, and that waited for him.

### The day in one line

Track G2 cleared Astra's first review in the morning; three more tracks landed
in the evening, all green, all self-reported complete; **and three of the four
reviews that read them said DO NOT MERGE.**

### Morning — Track G2, the station-first fixes (13 commits, 07:52 to 08:44)

Twelve defects from Astra's 09-21 review, each one a variant of the same
mistake: the allocator arming its observation when it queued a request rather
than when it was sent; completion evidence arriving in the same delivery as a
cancellation being taken as a confirmed restore; callbacks stamping whichever
attempt was current when they ran, so a radio object we had left could feed the
next connect; an import that completed reported as failed; a queued selection
called Sent. Astra re-verified it at 18:58 and moved it up a rung.

### Evening — three tracks landed, then two more, none merged

- **Track G3** (`sprint45/track-g`, 7 commits to `8f025724`, 3417 tests) — the
  profile build's last code step, including the finding that **FlexLib's
  setters assign their cache first and discard the success reply**, so a
  correctly tuned slice and a profile load that took both reported nothing
  (`project_flexlib_suppresses_equal_value_success`).
- **Track H** (`sprint45/track-h`, 3 commits, 3088 tests) — PA temperature in
  the capture, which was **genuinely absent from every capture anybody ever
  took, and not for the reason written down**: the gate was `RecordMeterStream`,
  off by default, not the detail level.
- **Track I** (`sprint45/track-i`, 6 commits, 3232 tests) — the operator-alarm
  subsystem, judging any meter the radio publishes, with nothing loading it yet.
- **Track I2** (3 commits) and **Track G4** (3 commits, 3433 tests) followed,
  applying the evening's rulings.
- On integration, `1be38b0f`: spoken ages say "1 second", and a short capture
  is "under a minute" rather than "about under a minute".

### The four verdicts, 22:31 to 23:07

- **Reflected-power alarm and transmit cut — not trustworthy as protection.**
  The cut says the transmitter stopped **on the strength of our own command
  echo**; the two-sample rule counts polls rather than readings; the warning
  sentence can be lost permanently after an interruption. All three confirmed
  independently in the code.
- **Track H — DO NOT MERGE**, from Sol, the cheap model, with a race nobody had
  looked for. The seal can archive the wrong session, and **the open
  temperature window is never flushed**, so a drop inside the first second
  records no temperature at all **while the dialog tells the operator the file
  holds the radio's last readings.** #596, #597 and #598 opened.
- **Track I — DO NOT MERGE**, from Astra reading the build of its own design:
  speech called from the meter thread on overflow, which the design forbade; a
  reachable deadlock; an acknowledged alarm that worsens plays the tone and
  drops the sentence; reminders lost after a reconnect; a stale callback taken
  as the new connection's reading.
- **Tracks G3 and G4 — MERGE AFTER NAMED CHANGES**, four of them, with the
  reviewer stating its own boundary unprompted: *"source-review approval
  conditional on those changes, not permission to deliver a build or clear any
  radio-bench gate."*

**The sentence the evening turns on:** every refused track had reported itself
complete with a green suite, and this session had verified those counts
independently and found nothing wrong with them. **Counting tests is not
reading code.**

### The seam between the two worst findings

A late completion in the alarm subsystem collapses a shared urgent deadline, so
a queued alarm can be released **into** the reflected-power cut announcement —
and that cut sentence is already the one that cannot survive an interruption.
Two separate reviews, one mechanism. It became #611 the next morning.

### A register banner that repeated a summary contradicting its own detail

**The register was wrong and I wrote it.** The 21:36 banner in #590 said G3's
judgement that the profile intent does not govern TNF was confirmed. It does
govern it. G3's detailed section claimed intent-independence only for the two
shack-speaker writes, correctly; **its own closing summary swept TNF into the
same sentence**, I carried the summary into the register, and Noel's ruling was
then fastened to a claim that was a track's paraphrase of its own detail. Astra
found it. Same shape as
`feedback_a_comment_attributing_a_ruling_is_not_the_ruling` — read the source,
not the summary of the source, even when the summary is in the same document.

### Noel's rulings that evening

No remembered layout: give the radio's default slices and **say so**. The shack
speaker follows PC audio, owner and guest alike; G3's company exception on the
mute is reverted. TNF: owner's connect sets it; a non-owner alone may set it
only if it is off; never with the owner connected — with two limits written
down as assumptions, because the app cannot see who turned it on. Alarm presets
stand, operators can save their own, and Command Finder is the front door.

**And the allocation ruling, in force from that night:** one reviewer per
artifact; Fable only for judgement not yet made; ruled work, document reads,
merges and verification on Opus or Codex Sol; **the orchestrator never
re-reviews what a reviewer already read.** The evening spent no Fable at all.
`memory/feedback_model_allocation_one_reviewer_per_artifact.md`.

### Codex — six runs, and the two-way protocol's first real use

Six runs: the G2 re-verification at 18:58 (the last on Plus), the alarms design
at 19:28 (the first on Pro, and it corrected the register from Don's own
capture), and the four reviews above, **three of them running at once with no
rate limiting observed.** The account upgraded to `prolite` at 19:10.

The G3/G4 review **could not establish fresh compilation** — its sandbox denied
the clean — so it completed under a stated assumption, put the limitation in
the report rather than only in the ASK, and asked for the run to be redone
properly. Done at 23:11 on this account: clean succeeded, **3,433 passed, 0
failed.** The limitation was lifted and the four source findings stood
untouched. **The ASK/ANSWER protocol worked exactly as designed, on its first
real use.**

### Tasks opened

#593 coalescing simultaneous warnings, #594 the alarm journal into the archive,
#595 the journal on Diagnostics (three ruled follow-ups, not defects) · #596
`FlexBase.Transmit` stays true after the radio disappears, so every
"don't interrupt a transmission" guard fails in the one case that matters ·
#597 the capture's voltage field cannot say zero and says "none" on a radio
that has the meter · #598 the lost final temperature window · #599 the Yes/No
box Escape cannot close, at nine sites · #600 disconnecting leaves the shack
speaker muted for whoever is in the room · #601 a flaky speech test · **#602 an
agent deleted `for-claude/README.md` and nothing noticed until a routine `git
status`** · #603 the Fixer review-page test fails in any sandboxed reviewer's
environment and the failure does not say so.

### Rigmeter snapshot — end of 2026-09-22

On `sprint45/integration`: 24 commits, 58 unique files, **+15,865 / -1,668, net
+14,197**; C# +15,836/-1,667 across 54 files, plus one JSON file. **Branch-scope
caveat: this counts only what is reachable from integration — 36 commits landed
across all branches that day.** No snapshot JSON was written for this date; the
day was not sealed at the time.

### Setup for the next morning

1. Read the four reviews in `for-noel/`, **the reflected-power one first** — it
   is the safety one.
2. Answer the TNF question the register got wrong: should TNF be set on an
   owner's connect when that owner's intent is "leave my stuff alone"?
3. Rule on the prose Track I2 is holding: the comma in the supply-voltage
   names, the three no-layout sentences, "fast PA temperature rise".
4. Apply the named changes to G3/G4, then merge the profile work.

## END-OF-DAY SEAL — 2026-09-21 — THE CONNECT GETS A COORDINATOR, THE BENCH CATCHES THE PADDING LIVE, AND TWO WRONG ATTRIBUTIONS COME OUT OF THE CODE

**Sealed 2026-09-21 late evening, on `sprint45/integration`. This seal covers
2026-09-16 through 2026-09-21 — nothing was sealed between the 07 seal and now,
and the 19th and 20th were heavy days.** Integration branch: 19 commits in the
window (1 / 7 / 7 / 4 by day). jjf-private: 13 commits today alone. Radios.Tests
2,867 -> 3,051 on integration (Track F merged), 3,205 on `sprint45/track-g`
(unmerged). JJFlexWpf.Tests filtered set 53: KeyTreeTests, LayerHelpRowsTests,
KeyLayerHelpTests, LeaderNearMissTests, HomeFieldChordTests, DelegateSurfaceTests
— 52 pass, 1 fails, and the failure is #591, known, unchanged. Solution builds
clean x64 Debug. 21 unpushed commits; pushing is Noel's call. Nothing published
to Dropbox. **Track G is NOT merged. Astra's review of it is the gate, and the
gate is CLOSED: five of eight sections landed before a usage cutoff at 22:20,
and they find real errors dormant only behind the fail-closed defaults. Read
`SESSION-STATE-2026-09-20.md` first thing; the review resumes at 03:11.**

### The window in one line

Astra designed key ownership and station-first connect; Noel ruled the arrows,
the owner-only restore, the verbosity dial and the release order; Track F built
the key-ownership engine and Track G the connect coordinator; the bench caught
the slice-padding line in the act over SmartLink; and two things the code said
Noel had ruled turned out to be things nobody had asked him.

### Rulings this window, all in `tasks.md` in Noel's words

- **#517 — bare arrows on Home TUNE**, everywhere. Gain and pan move to the
  audio layer (`JJ key A`, then `V` / `P`), slice selection to `Shift`+letter in
  the JJ key tier and to the future slice layer. **The arrows become derivable
  the way #515 made the letters derivable**: an arrow acts on wherever you are
  standing. Freed PageUp/PageDown SPEAK where pan went. Cross-referenced from
  #515.
- **#517 — a release that ends a transmit ALWAYS runs** before any "where does
  this key belong" refusal. Refusing a key that starts a transmit fails safe;
  refusing one that ends it fails dangerous.
- **#590 — only the DECLARED OWNER's connection restores a station.** Anyone
  else writes nothing shared, regardless of the roster. This removes the
  design's guest global-load route and, with it, the check-to-firmware race
  Astra called its most important limit — a guest never sends a load, so there
  is nothing to race. `UseMyTransmitAudio` unchanged.
- **#322 / #592 — speech the operator ASKED FOR is never silenced by
  verbosity.** The dial governs what the app volunteers, nothing else.
- **#518 — the slice layer speaks in three levels** (count, short roster, full
  line on request) — Noel's proposal, recorded, not yet ruled. **#592 new**:
  status utterances per layer, and a PROPOSAL in #515 that the JJ key's `Alt`
  tier means "speak it".
- **Don readiness order**: profiles first (#587/#588/#590 reach his radio the
  moment we connect), alarms second, meters third. No upgrade to ChatGPT Pro
  until building starts in earnest; every limit hit gets logged.

### Track F — the key-ownership decision engine (merged `cbe19a76`)

`Radios.KeyOwnership`: twelve new files, nothing the running app loads. The
eight-step precedence from Astra's design as one pure function; the ruled Home
map as declarations; 184 tests that assert the exact action AND zero of each
competitor. The agent distrusted its own first-run green and broke the engine
three ways to prove the tests notice: 4, 30 and 1 failures. **Astra's design
absorbed Noel's arrow ruling as a declaration change with the machinery
untouched** — its own last line had anticipated exactly that.

### Track G — station-first connect (`sprint45/track-g`, three commits, UNMERGED)

The complete fix in the design's own integration order, 5,900 insertions:
#577's roster guard becomes a live, generation-stamped observation; #578's
missing global gets an honest outcome and a correctly-named deferred create;
`Radios.StationConnect` holds a seven-outcome `StationCoordinator` with three
pluggable policies (roster authority, load completion, initial
materialization), each defaulting fail-closed; the allocator is bounded, one
request in flight, and **never tops up a restored profile** (#587, #588);
`GetProfileInfo`'s body is replaced and `setupFromScratch` is reachable from no
outcome (#582 confirmed dead). 154 tests added, mutation checks 12 / 2 / 1.
**The agent flagged the consequence the brief had not traced: with all three
policies at fail-closed, an OWNER connects to zero slices on a radio that sends
nothing.** The bench then answered two of the three (below); the third is
honestly unanswerable.

### The bench, 2026-09-21 21:23–21:29, Noel's 8600 over SmartLink

Throwaway config under `JJFLEX_CONFIG_DIR`, SmartSDR 4.2.20 driven by UI
Automation as the second client, **0 of 943 live files changed**. Findings in
`JJFlex-private/planning/active/bench-2026-09-21-station-first/FINDINGS.md`:

- **B, does anything prove a load finished: NO.** Inventory and selection land
  1.2 s before the first slice; `PersistenceLoaded` before any slice; the app
  declared the load done 51 ms after the last saved slice, by luck. #579 seen
  live. **Load completion stays `NotProvable`** and the coordinator's
  short-circuit is correct.
- **The padding, caught in the act**: `GetProfileInfo: allocating free slices
  1` one line after declaring the restore complete, autosave on. Noel's saved
  profile is THREE slices, not two (#587 corrected). Same over SmartLink as on
  the bench, so Don's connect does it.
- **D, initial materialization: no boundary.** The implementer's positive-
  control policy would declare it ended a second before the saved slices land.
  Rejected. Stays `Unknown`.
- **A, "only us": knowable enough.** FlexLib client add/update/remove are
  discrete with stable handles both ways and lead discovery by 0.5–1 s. That is
  what the owner's defence-in-depth guard needs.

**So the honest product on SmartLink is: restore what the radio sends, never
pad, allocate nothing, say so when completion cannot be confirmed.** That is a
real change in what an operator experiences and it is Noel's to accept in the
morning.

### Two attributions that were not his, and what caught them

- **`M` on Slice Operations only ever muted.** The method's comment said the
  asymmetry was "the point (#345, ruled by Noel 2026-08-28)". The transcript
  has his words: he ruled `S` deleted and nothing else; the idempotent-`M`
  rationale was written by whoever recorded the task. Fixed (`354aada1`), the
  comment now QUOTES him, help and key inventory updated, **built but not yet
  pressed — the keyboard audit is open until it is.** Memory:
  `feedback_a_comment_attributing_a_ruling_is_not_the_ruling`.
- **The key-ownership brief cited #345 for a gain-arrow constraint #345 does
  not contain**, cited #19 as live (closed 08-11), and named `AdjustVFO` as a
  method to read (deleted). Astra caught all three unprompted. It also found
  the brief contradicted #514, which Noel HAD ruled and nobody cited.
  `check-brief-citations.ps1` now prints every cited task's real heading and
  flags closed ones and phantom symbols; it caught two of the three, and says
  plainly it cannot catch the missing citation. CLAUDE.md carries the rule: a
  prohibition needs evidence you opened.

### #583 is an armed trap, not a hunt

Did not reproduce remotely OR at the physical keyboard on the instrumented
build (`1a8bad9a`, five `KEYROUTE` trace sites). Two guessed mechanisms ruled
out by trace. What survives: the disturbed app state that night (#584, #587) or
an unremembered key sequence. The trace sites stay in; `Ctrl+J`, `Ctrl+D` on
recurrence.

### Also this window

- `open-tasks-summary.md` had drifted 18 days (264 claimed, 303 true); now a
  seal step and checked by mtime. **The stale list was SHORTER.**
- Codex resume does NOT restore the session's model — both dials every time
  (`project_codex_interop`). Fable at `high`, Opus at `xhigh` in settings.
- Justin's CTR2-MIDI: MIDI over USB/BLE, plus a direct Flex WiFi mode since
  v2.00.00. MIDI learn discussed, deliberately NOT registered.
- New memories: `feedback_prohibitions_in_briefs_need_opened_evidence`,
  `feedback_a_comment_attributing_a_ruling_is_not_the_ruling`,
  `project_bench_instance_launch_recipe`. MEMORY.md 12,637 bytes, over the
  ~12 KB threshold; the archive sweep found nothing stamped — carried.

### Codex

Four Astra runs in the window, all logged in `codex-evaluation.md`: the
station-first design (09-19), Don's test-script hardening (09-20 04:37, xhigh),
the key-ownership design across a usage cutoff (09-20 07:52 xhigh, resumed
09:43 high, 595,818 tokens), and **the Track G verification (09-21 22:10, high,
282,244 tokens, CUT OFF at section 5 of 8 — the day's second limit hit,
logged)**; its brief is the one file in `for-codex/` not in `done/`, on purpose,
because the run resumes. Zero Codex-trailer commits (Astra writes documents, not code). Weekly
meter 46% at seal, resets Wed 06:48. Two reset credits held, none spent. Codex
instruction-file tests green, `AGENTS.md` still loads, sandbox healthy.

### Cross-surface activity

Integration branch, `jjflex-45f` (merged), `jjflex-45g` (unmerged), jjf-private
(13 commits). `jjflex-codex` worktree idle. Freight Fate and Civ VI not checked
this seal — carried. No rarbox/roarbox/Cloudflare activity observed.

### Rigmeter snapshot — end of 2026-09-21

`today` on the integration branch: 4 commits, +3,630 / -27, 15 C# files.
**Branch-scope caveat: this misses Track G's 5,900 insertions on its own
branch and the 14 commits of the 19th and 20th.** Snapshot written:
`historical/stats/2026-09-21-cbe19a76.json`.

### Setup for tomorrow

1. **Read the top of `SESSION-STATE-2026-09-20.md`.** Astra's review says do not
   merge Track G, and lists why. Then decide whether a Track G2 brief from its
   findings goes to Fable tonight or after you have read the review yourself.
2. **Accept or push back on the SmartLink product**: restore-what-arrives,
   never pad, allocate nothing, speak the uncertainty.
3. **Press `M` twice on Slice Operations** on the 14:38 build. That closes the
   keyboard audit for `354aada1`.
4. Wire the bench answers: roster policy to live membership; completion and
   materialization stay at their defaults, by evidence.
5. Then alarms (#566, #571/#224), then meters (#270), then the Don script
   rehearsal on the 8600.

## END-OF-DAY SEAL — 2026-09-07 — THE DAY A REGRESSION WE SHIPPED GOT FOUND, AND THE INSTRUMENTS STOPPED ARGUING WITH EACH OTHER

**Sealed 2026-09-07 21:00. 16 commits in JJFlex-NG, 28 in jjf-private. Radios.Tests
2,818 -> 2,860; JJFlexWpf.Tests filtered set 43 (KeyTreeTests, LayerHelpRowsTests,
KeyLayerHelpTests, LeaderNearMissTests). Solution builds clean x64 Debug. Sprint 47
scoped, briefed, spawned, merged and verified inside one evening. Nothing published
to Dropbox — held deliberately, see below.**

### The day in one line

A bench test characterised #453 with 194 samples and killed my own explanation of
it; three planning agents then read the register against the code, and one of them
found that **the profile defect Don has been living with is a regression we
shipped on 2026-09-01.**

### #563 — root-caused, fixed, and it was never anecdotal

`1f44cef4` (Sprint 43 Track B, #450/#451) replaced the connect's unconditional
`SelectProfile(crnt[0])` with `ProfileStewardship.PlanConnect`. Every decision that
commit makes about PROFILES is correct. What nobody accounted for is that **a global
profile carries the STATION** — slices and panadapters — and the radio keeps the
snapshot's NAME across a client teardown while dropping the station with it. So the
plan sees the wanted name already selected, skips as `AlreadyLoaded`, writes nothing,
and the app then allocates fresh slices at the radio's own defaults. That
unconditional load was the only thing that had ever rebuilt an operator's station.

**Verified two ways before a line was written:** the commit really did remove
`SelectProfile(crnt[0])`, and five of Noel's own traces show
`sliceAdded:mine 1:0` through `4:3` at `14.100000 USB [100,2800]` on every connect
since. **It has been happening to him too, not only to Don.** Don's builds bracket
the commit exactly — 1781 (`9c64ca3a`, 08-31) before, 1921 (`ece6a11e`, 09-05)
after — so his report that older versions did not do this was never anecdotal, and
I should not have needed five traces to stop treating it as such.

Fixed by `StationPresent` on `ProfileSituation`, gating the `AlreadyLoaded` skip for
the **global profile only**. Transmit and microphone profiles are settings — their
name IS the whole of what they claim — so nothing about them changes. The field
defaults to FALSE on purpose: not having established that the station is there must
not read as having established that it is.

**The test that covered this asserted the defect and called it "the best outcome
there is."** New memory entry `feedback_a_test_can_pin_the_bug_as_desired_behaviour`.

**It does NOT fix Don yet.** His 6300 is `NotAnswered`, and `PlanConnect`
short-circuits every profile decision on an unanswered radio by design. He needs the
opt-in question actually asked at connect (#574 item 2), or the manual menu route —
and that route only works AFTER this fix, because opting in today produces
`AlreadyLoaded` and the same empty station.

### #453 — the mechanism was the power floor, and my first reading was wrong

The morning capture showed reflected RISING while forward collapsed, and I read that
as a stale sample. 194 samples at 100 W into the 400 W dummy load settled it: the
coherence gate rejected **1 of 194**, and every one of the seven false highs came
from a sample whose forward power had collapsed into a trough between words. Rising
reflected is equally consistent with noise near the coupler's resolution, and I had
picked the more interesting reading.

### Sprint 47 — two tracks, both landed

**Track B, VOX (#565).** `VoxDelayMS` was 50; FlexLib has said value-times-20 in
every vendored copy this repository has ever held, and `ProfileReporter` was already
printing the wrong figure into the #227 export. The arithmetic settles it without a
bench test: the raw scale clamps at 100, so at 20 ms per step the true range is
**0 to 2000 ms — exactly the range Jim wrote.** He knew the range and got the
divisor wrong. Noel's objection is the proof: nobody would choose 5000 ms, and
nobody has to, because 5000 is what our wrong divisor PRINTS at the genuine maximum.
`VoxLimitAgreementTests` now reads FlexLib's own source for the clamp and the unit,
so the two cannot drift again silently. Surface: two number boxes in the Transmission
group where Jim had them, two audio-layer targets on X and D.

**Track C, power (#571).** The two floors that contradicted each other in two files
are one function now, EBU R128's two-gate shape, and it survived all three measured
cases — both recorded faults warn at the **same tick** they warned at before. Three
absolute floors collapsed to one, and it is the LARGEST of them, so nothing
protective was lowered by a refactor. **Tier 1 exists**: an absolute reflected-watts
rung beside the untouched share rung, firing where the share rung structurally cannot
— 100 W at SWR 2.5 is 18 W coming back at 18 percent, #237's own case, under
everything the warning listened for.

Its own new discovery rule matched `EndsWith("Watts")` and therefore could not see
`MinForwardWattsAbsolute`, the very constant that had hidden from the old sweep, so
the break proof passed when it should have failed. Corrected to `Contains` and
re-proved red. Twice in one day a guard was blind to the thing it existed to catch.

### Held deliberately

**No build went to Don.** Noel's call, and the right one: what Don most needs is the
profile fix, and the profile fix changes what happens on every connect and has not
been pressed by any person. It ships after he presses it in Memphis.

### Cross-surface activity

Five memory files modified today (all read, two written by earlier sessions: the
NVDA 2026.2 target ruling and the no-transmit-on-Don's-radio rule); one new entry
tonight. `MEMORY.md` 12,016 -> 12,208 bytes, at the seal threshold but well under
the 19.5 KB warning. Dependency check clean. Drift check run — and it caught the
new memory entry within minutes for naming a test renamed an hour earlier, which is
the tool working. Both NVDA logs archived to JJFlex-private, one carrying 562
utterances. Freight Fate 16 unpushed commits, unchanged and still Noel's call; Civ
VI clean and idle. No other sibling repo active.

### Setup for tomorrow, in Memphis

**Press the profile fix first.** Connect and confirm the station comes back instead
of four slices at 14.100. That is the one press that unblocks Don's build.

**Then rule on the opt-in question** (#574 item 2), which is a design call — a
prompt interrupting every connect on an unanswered radio — and deliberately not
built without review.

**Then listen, in one pass:** the VOX delay unit, spoken as "ms" (NVDA will most
likely say "M S"; "milliseconds" is one lexicon value away); the audio layer's
mis-press sentence, now ten letters long; the watts-cut sentence end to end with its
earcon; and the SWR display saying "not measured" below 1 W forward, which at 5 W
commanded is a fifth of commanded and will be met in ordinary QRP voice troughs.

**Blocked on one measurement:** tier 3's gated integrator needs the meter callback
cadence, which nobody has taken. The 194 samples were the 1000 ms trace throttle;
`Meter.FPS` is never assigned. Record meter stream, transmit thirty seconds, read the
per-second count.

### Rigmeter snapshot — end of 2026-09-07

**16 commits, +2,753 / -285, net +2,468 across 39 files.** An earlier reading taken
before the two track merges said +979/-54 across 12 files, so roughly two thirds of
the day arrived in the last hour.

**Branch-scope caveat:** JJFlex-NG only. The 28 jjf-private commits — the register
entries carrying today’s three research reports and every ruling in them — are not in
that number, and on a day this research-heavy they are most of the writing.

## END-OF-DAY SEAL — 2026-09-06 — THE PROBE ANSWERED THE QUESTION, FIVE TRACKS BUILT ON THE ANSWER, AND THE OPERATOR FOUND THE HOLE IN IT

**Sealed 2026-09-07 05:15 (the day ran past midnight; see the note on the clock
below). 26 commits in JJFlex-NG, 5 in jjf-private. +9,577 / -514, net +9,063
across 74 files. C# +5,986/-340 in 39 files. 6.0 hours read aloud; 169 printed
pages. Sprint 46 planned, briefed, spawned, merged and verified in one day:
Radios.Tests 2,722 -> 2,818, JJFlexWpf.Tests filtered 43. Register 288 open ->
273, sixteen entries closed.**

### The gate that had never been opened

**#521 rested on an assumption nobody had tested: that NVDA reports COMPLETION.**
Track M had measured `nvdaController_speakSsml` many times and got **1223
cancelled every single time**, which proves cancellation is reported and says
nothing about completion — the half the whole design stands on.

Noel gave five quiet minutes. Measured 12:15, NVDA 2026.2:

```
short           10 chars    COMPLETED rc=0     551 ms   marks 2/2
the 521 batch  164 chars    COMPLETED rc=0    8079 ms   marks 28/28
medium          77 chars    COMPLETED rc=0    2587 ms   marks 13/13
```

**Every mark fired to the last word**, so the channel carries progress as well as
a verdict. The transcript's own gaps agree with the probe's stopwatch to within
**9 ms** on the long one — two instruments, one event, neither trusted.

**Track M only ever saw 1223 because a live keyboard cancels NVDA constantly.**
The probe refuses to start until `GetLastInputInfo` reports 8 seconds of silence,
and stamps any run with input during it. A countdown would have raced the
operator reading the instruction and stepping away.

**#557 fell out of it:** the arbiter's 80 ms/character model is ~60 percent high,
and that is the direction that keeps stale utterances alive — it pushes
`_readerBusyUntilUtc` out, so pruning runs late, so entries survive after the
reader has finished. Per-character cost is not even monotonic with length (55.1,
33.6, 49.3), because sentence breaks and expansions like `FLEX-8600` cost far
more than their character count.

### Sprint 46 — five tracks, planned and landed the same day

**Track A (#521, #541, #557).** The delivery ledger. Tri-state where `WasHeard`
is `Completed` and nothing else and an `Unknown` without a reason THROWS; a
capability bit, never a version check; a dedicated delivery thread with a real
escape ladder. The client ships properly — official 2026.2 archive hashed, Track
M's DLLs match byte for byte, **and there is no `DllImport` by name anywhere in
the tree**, enforced by a test. Its own tests found two defects before it ever
ran on a desk.

**Track B (#550, #551, #555).** #551's old wording was in `ApplicationEvents.vb`
and `globals.vb` — **VB, which is why Sprint 44's fix reached `connect.json` and
the WPF caption and missed it.** The register named five literals; the sweep
found eight. Startup went five utterances to four. **And Track B overturned
#550's premise**: the second announcement carries no role and
`is foreground obj False`, so it is a FOCUS event on the `ElementHost`, not a
caption rewrite — and it happens on ordinary Alt+Tab with no connect in sight.

**Track C.** The transcript harness — and its headline is that **my `——` repeat
flag never fired on #554's own capture.** It measured utterance-to-utterance
(4,083 ms and 1,284 ms); the 611 and 606 in the register are measured **from the
interrupt**, which is what the salvage waits on. It also found the extractor
matched single-quoted payloads only, while NVDA writes Python repr — **337 of
1,545 utterances dropped or mangled**, and a dropped utterance is
indistinguishable from one never spoken.

**Track D (#482).** The Tracking Notch Filter is reachable — and four
accessibility defects were found INSIDE the dialog being revived, including
arrow keys that set text from code and so never reached a screen reader.
Recommends NOT reviving the watt meter or the pan list, with reasons. New
`DialogReachabilityTests` covers **27 dialog classes, not the six #482 named**,
and an exemption must NAME its live WinForms original and assert it exists.

**Track E (#556).** The CHM is untracked. **`build-installers.bat` never built
the help at all** — only `build-debug.bat` did, so released builds packaged
whatever copy happened to be committed. That is most of #543's mechanism. And
`hhc.exe` output is **not reproducible** — three builds over an unchanged tree
gave 547,362 / 547,266 / 547,264 bytes, so the tracked file could never have
converged.

### What the operator found that five agents could not

**#559.** After the merge I told Noel #521 was fixed, on one clean run. He then
connected while Alt+Tabbing through File Explorer, and the transcript showed:

```
19:40:47  Disconnecting from K5NER, goodbye
19:40:48  JJ Flexible Access disconnected from radio
19:40:49  <the connect lead>
```

**Every step was individually correct.** The Alt+Tab cut the lead; #521's channel
correctly reported it unheard; the salvage correctly re-spoke it. Nothing had
told the ledger it had stopped being TRUE — `ConnectLead`'s contract says only
that "the next connect's lead replaces an unheard one", **and a disconnect is not
a next connect.**

Fixed in `RadioGone()`, which already existed and was already called on an
ordinary disconnect — it just did nothing after settle. The subject list is built
at the moment of SAYING, not hand-written at the call site, so it cannot drift
when a briefing line is added. **Proved by disabling the supersession loop and
watching the new test fail.**

**My error is the lesson: one clean run is not evidence about a bug that only
appears under interruption.** His first run had nothing cancelling anything, so
it could not have reproduced it either way. I read a passing test as a passing
test when it was a test that never ran the case.

### Decisions Noel made

**"I'd do the real fix over an interim stop gap"** — so #554's rescue cap was
dropped and #521 was built instead. **Pan says the number and only the number**,
with the words scale DELETED (#536) — and the deciding argument was consistency
with slice volume, which is also 0-100 and also announces no unit. **Escape says
"All changes reverted"** rather than reciting values, which deleted a defect
rather than fixing one: the restore list had grown two renderers with drifted
casing. **A near miss says the RECOVERY** (#558) — "Ctrl+B: Binaural receive on
or off", at every tier, because the refusal earcon already said the key did
nothing. **#549 NOT DOING** — the project has one clock, the dev machine's.
**Route 3 declined** — no Prism contribution.

### Cross-surface

**No memory files modified on the 6th.** `MEMORY.md` at **12,016 bytes**, at the
seal threshold. Freight Fate unchanged at **16 unpushed**, still Noel's call;
Civ VI clean and idle. Dependency check: **no vulnerable packages**. Drift check
ran with its positive control; no new candidates from the day's work.
**Three NVDA transcripts archived**, including the one carrying #559's evidence.
`C:\dev\prism` is now a tree the drift checker scans (503 files).

### A note on the clock

The day ran past midnight and was sealed on the morning of the 7th. Under #549's
ruling the machine's clock is the project's clock, so this entry is dated for the
work, not for the writing.

### Setup for next

**#559's fix is BUILT AND UNHEARD.** Relaunch, connect, Alt+Tab while it talks,
disconnect: the connect lead must not follow the goodbye. **Don is still on
1921 with the full runaway**, and the nightly was deliberately NOT published in
this seal because the speech rewrite has not been heard by a person.

**Then the presses nobody has done:** `Ctrl+J, Alt+N` for the notch filter, the
near-miss and layer-contract wording, the pan wording, and Track B's #550 focus
routing — which was written from a transcript without launching and is the one
its own author is least sure of.

**Still open and worth naming:** the pump-queue half of #559 (supersession
reaches the ledger, not `PacedSpeechDelivery`'s queue); "Disconnecting, goodbye"
spoken twice; the arrival count spoken twice; #550's window title still doubled
8 ms apart. **And the content question underneath all of it** — the connect
narration is fourteen seconds long and always was; the runaway was hiding it.

### Rigmeter snapshot — end of 2026-09-06

Plus 9,577, minus 514, net **+9,063** across 74 files and 26 commits. Both
figures agree. C# +5,986/-340 across 39 files; PowerShell +718/-80; a 1,027-line
`.psm1` that is Track C's harness; markdown +354/-21; VB +126/-12. **6.0 hours
read aloud**; 169 printed pages; 4.3 braille volumes. Snapshot on the NAS at
`2026-09-06-de94fe43.json`.

**Branch-scope caveat:** JJFlex-NG only. The five jjf-private commits — sixteen
register closures, two new entries and the sprint plan — are not in that number.

## END-OF-DAY SEAL — 2026-09-05 — TEN TRACKS IN TWO FLIGHTS, AND AN INSTRUMENT THAT MADE THE OPERATOR STOP BEING ONE

**Sealed 21:0x machine time (CENTRAL — Noel is in East Tennessee, an hour ahead;
see #549). 30 commits in JJFlex-NG, 16 in jjf-private. +5,208 / −279, net
+4,929 across 58 files. C# +3,864/−204 in 37 files. 4.1 hours read aloud; 104
printed pages. Ten tracks merged and contained across two flights: 2,738 Radios
tests and 71 JJFlexWpf tests passing. Register 281 → 296 open, fourteen new
entries. TWO builds to Don — 4.1.16.1894 this morning, 4.1.16.1921 tonight.**

### The headline: a transcript replaced the operator as the instrument

Every test in this project has run the same way — press this, tell me what you
heard, characterise it well enough to separate two hypotheses. **Noel asked the
obvious question nobody had: "Don't you have a way to get what NVDA says?"**

There is. `nvda -r -l 12` restarts NVDA at **Input/Output** level, which logs
every utterance, every braille write and every input gesture. One capture then
did what four rounds of guessing could not:

- **Settled the doubled announcement** and **killed my confident wrong
  hypothesis** — I predicted the second title would be LONGER (gaining the slice
  and frequency); it is SHORTER, losing the callsign. #550.
- **Caught #521 red-handed**, in a transcript, for the first time: *"Connected to
  FLEX-8600, SmartLink, 4 slices"* spoken **between two disconnect
  announcements.**
- **Found #551**, a ruling of Noel's from 2026-09-02 that reached the window
  title and never reached the three spoken lines before it.
- **Found #553**, a braille message we emitted that NVDA dropped — which
  reframes #521 as a *reader* problem, not a speech problem, before the braille
  work has even started.

**Two traps cost measurements before it worked, both silent:** `-l` alone does
NOT replace a running instance (the log carries on at the old level with no
error), and a capture at the wrong level is indistinguishable from a working one
until you look for speech that is not there. Both are now in seal step 3e, in
`start-speech-capture.ps1`'s own remarks, and in #552.

### #554 — the finding of the day, and it makes #521 urgent

```
20:32:42.393  Connected to FLEX-8600, SmartLink, 4 slices.
20:32:42.394  This radio had no mic profile, so I loaded Default.
20:32:42.396  PC audio on.
20:32:42.397  JJ Flexible Home, Modern tuning mode      <- four lines in 4 ms
20:32:45.865  (interrupt)
20:32:46.476  Connected to FLEX-8600, SmartLink, 4 slices.   <- +611 ms
20:32:47.154  (interrupt)
20:32:47.760  Connected to FLEX-8600, SmartLink, 4 slices.   <- +606 ms
```

**611 ms and 606 ms. #503's salvage settle window is 600 ms.** Interrupt, wait,
conclude it went unheard, re-speak — **and it can never stop, because nothing
reports delivery.** The block is emitted in 4 ms and takes 13 seconds to say, so
the operator only ever hears *"Connected to FLEX-8600, SmartLink, 4 sli—"*
before it restarts, which reads as chatter rather than as a fault.

**Noel's own hypothesis was right and he reached it first:** *"that kind of
follows when I'd hear repeated stuff from previous things. I'm guessing in those
cases, the values weren't being stepped on / cancelled out?"* Exactly — with
nothing interrupting, the rescued block runs to completion and IS audible.

It explains why Track B2's correct `"Shift A does nothing"` never reached his
ears, why connect phase lines get cut, and why stale picker announcements land
mid-connect. **It does NOT explain #550** (19 ms apart, not 600) **or #544**
(a 626 ms window genuinely closing) — those stay separate on purpose.

**There is an interim fix that needs none of #521's work: cap the rescues.**

### Flight one (A–E) and flight two (A2–E2)

**Flight one** rebuilt the connect front door's window handoffs (#545 verified
at the radio tonight — no Explorer, handoff before close), made pan speak the
number at every tier, gave binaural two visual doors, turned the duck's timing
into a named ladder, and produced Track E's route recommendation for #521.

**Flight two** finished the front door (#544 threshold rule, #545, #548), fixed
the Home modifier collision (#546), gave value layers a near-miss instead of a
silent exit (#547), built the watchdog's off switch, and cleaned house —
including finding the CHM **21 pages behind since 2026-08-30**.

### Corrections — and two of them were agents correcting me

- **#539 was mine.** The 2026-09-02 letter ruling had three moves; two landed.
  Both `pcOutput` and `pan` carried `Keys.P`, `FirstOrDefault` gave it to
  pcOutput, and **pan was unreachable by its own letter on every build for three
  days, including the one queued for Don.** Found by Track C reading the shipped
  key map. Note the direction: the prompt string, both help pages and the
  changelog were all CORRECT — reading the documentation confirmed the intended
  design perfectly, which is why nobody caught it.
- **#546's diagnosis was overstated, and Track B2 corrected it with evidence.**
  I claimed `e.Handled` consumed keys before the registry saw them. The registry
  runs FIRST — Preview tunnels root-first and `MainWindow_PreviewKeyDown` is at
  window level. Backed by the #338 bench capture, not by reading.
- **My CHM ruling was impractical** and I reversed it the same evening: I said
  rebuild only at release from reviewed prose, then discovered every build
  regenerates it. See #556 — the tracked artifact makes the publish loop
  non-convergent.
- **Three wrong letters in the published changelog**, found by Track C2: `P` for
  PC output, `Ctrl+P` for pan, `Ctrl+A` for PC audio. Corrected; voice untouched.

### Decisions Noel made

**Ship from `78e8f6df`, not the Sprint 45 merge**, for Don's morning build — the
framing that settled it was *which failures can a re-release rescue?* A watchdog
misfiring is loud and reportable; a broken connect returns no information at all.
**"Nothing picked" and "Nothing moved" are the engine describing itself** —
entry is now "Audio layer." and exit "No audio changes made", applied to BOTH
layers so one vocabulary cannot become two. **Run NVDA at IO level before a test
session and archive the logs in the seal** (#552, now step 3e). **Nightlies are
a normal channel** — *"There's nothing saying that we can't start dropping
nightlys like we are supposed to. Don knows what nightly builds are."*
**Don't pause mid-seal** — start and run to the end.

### Cross-surface activity

One memory file modified today: `reference_rim_remote_access.md`, narrowing a
rule I had hardened past its evidence — **RIM is Noel's normal working
environment, at home and away, not a compromised instrument.** `MEMORY.md` at
**12,016 bytes**, at the seal threshold. rigmeter unchanged and still no remote.
**Freight Fate holds 16 unpushed commits**, unchanged, still Noel's call; Civ VI
clean. Dependency check: **no vulnerable packages**. Memory drift check ran with
its positive control; no new candidates from today. **NVDA speech logs archived
for the first time** — 1,258 utterances, verified on the NAS.

### Setup for tomorrow

**#554's interim fix first** — cap the rescues. It is small, it is measured, and
Don is living with the defect now.

**Then the presses nobody has done:** bare `B` in the audio layer, the watchdog
switch, the three string changes, and `Ctrl+J, A` under the new near-miss.

**Two rulings waiting:** whether `Shift+A`–`H` should jump slices from Home as a
real binding (they did until today, by accident), and the prepared pan patch —
**eight lines across three files**, not one.

**Unreviewed prose from four tracks**, plus Track D2's new help page. Written,
flagged, not approved.

### Rigmeter snapshot — end of 2026-09-05

Plus 5,208, minus 279, net **+4,929** across 58 files and 30 commits. Both
figures agree. C# +3,864/−204 across 37 files; VB +676/−54; PowerShell +425 in
4 files (three of them new instruments); markdown +138/−14. **4.1 hours read
aloud**; 104 printed pages. Snapshot on the NAS at `2026-09-05-962115d6.json`.

**Branch-scope caveat:** JJFlex-NG only. The **16 jjf-private commits** — every
register entry and every ruling of the day — are not in that number, and the
day's real product is arguably there rather than here: fourteen new entries,
each carrying measured evidence rather than a description.

**Against 2026-09-02's +17,501:** today produced about a quarter of the lines and
found why several of Wednesday's sixteen tracks did not behave as designed.

## END-OF-DAY SEAL — 2026-09-02 — SIXTEEN TRACKS IN THREE FLIGHTS, AND THE THIRD FLIGHT'S SCOPE CAME ENTIRELY FROM PRESSING THE SECOND FLIGHT'S KEYS

**Sealed 21:12. 51 commits in JJFlex-NG, 20 in jjf-private, 6 in rigmeter.
Rigmeter +20,345 / −2,844, net +17,501 across 94 files — both figures agree, so
nothing was reverted. C# is +19,780 / −2,695 across 76 files. 13.7 hours read
aloud; 407 printed pages. Sixteen tracks merged and contained: 2,685 Radios tests
and 43 JJFlexWpf tests passing. Register #520 through #533. NO build shipped to
Don — his call, and he gave a reason.**

### The headline

**Three flights, and only the first was planned.** Flight one (A–F) delivered the
sprint plan written the night before. Flight two (G–K) delivered what that plan
named as follow-on. **Flight three (M–Q) exists entirely because Noel pressed the
keys flight two shipped**, and found the audio layer thin, the filter step too
coarse, the layers ignoring verbosity, and himself trapped in an invisible dialog.

Noel asked whether that should still be Sprint 44. **It should**, and the rule is
worth keeping: *a flight that fixes the sprint's own output is the same sprint; a
flight that takes on unrelated work is a new one.* Three of flight three's five
tracks repair flight two. Only Track Q is a passenger — a four-month-old focus bug
that got adopted because it bit him tonight.

### The Flex Control knob, characterised from nothing to a full spec

The knob came out of its box and we probed it read-only across four runs before
writing a line against it (#520).

**84 detents per revolution, on a 15.6 ms / 64 Hz report clock.** The clock is the
load-bearing finding and it was confirmed twice independently: every gap in a turn
is an integer multiple of it, and two buttons pressed together arrive **exactly two
ticks apart**. So SilkTune's velocity and acceleration must be computed from tick
counts, not arrival times — the wrist is already sampled at 64 Hz before we see it.

**All fourteen codes now measured, none assumed.** Three capability answers, all
negative and all useful: **press-and-turn emits nothing at all** (four seconds of
holding and turning produced zero rotation events, and no undecoded code either);
**there is no chord code**, simultaneous presses arriving as two independent
shorts; and **pressing the knob emits a phantom rotation step**, reproducible in
two of three double-presses. **So the knob must be modal** — the same shape as the
JJ key grammar, one mental model across two input devices.

**Events buffer while nothing is listening and replay on connect**, proven by
presence when he had handled it and by absence when he had not. Noel ruled that
they must be discarded, and the rule is wider than connect: the same burst arrives
whenever our reader stalls. **`F0304`** arrives undecoded at every connect and is
still unexplained.

### What the three flights delivered

**Flight one** fixed the speech channel (#503), the binding class (#496/#502), the
alarm's settling rule (#453) and the guest-radio granularity — all verified at the
radio that morning.

**Flight two** composed the connect narration down from **711 characters and 56.9
seconds of speech in a five-second window to 159 characters**, with a healthy
connect at 56; built the salvage settle window at a bracketed 600 ms; extended
`ValueSubLayer` to four selection policies including the two-axis form; landed the
four-tier grammar; and built the tree explorer and navigable help.

**Flight three** established what NVDA can actually report, gave the audio layer
the four targets it was missing, moved Home and End to the ends with `0` as the
middle, wired verbosity into the layers, and built a focus watchdog.

### The finding that will shape the next sprint

**NVDA can tell us exactly what it said.** `nvdaController_speakSsml` with
`asynchronous = FALSE` blocks and returns **0 spoken to the end** or **1223
cancelled**, calling back for every `<mark>` the synth reaches — so we learn not
just *whether* an utterance was cut off but **how far it got**. Proved with a
positive control, and **`SPEECH_PRIORITY_NOW` already does #503's salvage
natively**, resuming a suspended queue from the last mark.

**Prism as pinned cannot reach any of it.** Its `nvda.cpp` calls four functions and
the DLL exports no `nvdaController_*`; 0.18.2 is byte-identical. That is the
decision waiting for tomorrow.

### Corrections — four, and three were mine

- **My 89-second measurement was wrong by a factor of ten.** Full history renders
  in **8.7 seconds**; the rest was Git Bash's pipe. An elapsed time also claims the
  harness cost nothing.
- **"The April stuck-connect design was never built" was false.** It shipped
  2026-05-04. It is WinForms in the main project, so searching `JJFlexWpf/Dialogs/`
  found nothing and I reported that absence as global.
- **There is no "Normal" verbosity level.** I described a three-tier rule, Noel
  agreed, and the engine has Off, Terse and Chatty. Track P refused to invent a
  fourth, correctly.
- **`JJ key slash` opened the list, not the explorer, for the entire sprint.**
  Track J's merge note had two clauses; I verified the first and stopped. Track K's
  explorer had never run once.

### Decisions Noel made

**No build to Don until these are fixed** — his call, unprompted. **The audio
layer's letters:** PC output to `O`, pan back to plain `P`, PC audio on/off to
`Ctrl+P` so that chord means one thing everywhere. **Chatty stops reciting** and
points at `H` instead. **Home and End are the ends**, because that is what they
mean on every slider in Windows, and **the numpad is not ours** — both NVDA and
JAWS claim it, measured at the keyboard. **The knob remembers the intent and
discovers the address**, because a stored COM port is description drift in
hardware form.

### Cross-surface activity

**No memory files modified today** — unusual for a day this size, and worth noting
because the durable record is therefore entirely in the register and here.
`MEMORY.md` is **12,016 bytes, at the seal threshold**. rigmeter took 6 commits
(Track L) and still has no remote. **Freight Fate holds 16 unpushed commits**,
unchanged, still Noel's call; Civ VI is clean; neither was active. Dependency
check: **no vulnerable packages**. Memory drift check ran with its positive
control; no new candidates from today's work.

### Setup for tomorrow

**Nothing is pressed.** Sixteen tracks of keyboard work merged and not one binding
has been physically pressed on a real build — `Ctrl+J, A`, `Ctrl+J, F`, `0` in the
value layer, the filter layer's Shift chords under **both** readers, `Ctrl+J,
Alt+W`, and the focus watchdog's positive and negative cases.

**Three probes are written and unrun**, awaiting a quiet keyboard, to settle what
160 characters really costs against the 12.8-second model.

**Open for Noel:** whether to add a middle verbosity level; whether the window
census also wants a Diagnostics button; whether `.claude/agents/` should be
un-ignored so the three new agent definitions travel.

### Rigmeter snapshot — end of 2026-09-02

Plus 20,345, minus 2,844, net **+17,501** across 94 files and 51 commits. Both
figures agree. By type: **C# +19,780 / −2,695 across 76 files**, markdown
+312/−88, JSON +174/−59, plus XAML and VB. **13.7 hours read aloud**; 407 printed
pages. Snapshot on the NAS at `2026-09-02-fbb89a7a.json`.

**Branch-scope caveat:** this counts JJFlex-NG only. The **20 jjf-private commits**
— fourteen register entries and every ruling of the day — and rigmeter's **6** are
not in that number. rigmeter's own work is invisible to it twice over, since it
does not measure itself.


## END-OF-DAY SEAL — 2026-09-01 — TWELVE TRACKS SHIPPED, AND AN EVENING AT THE RADIO FOUND WHAT NONE OF THEM COULD

**Sealed 22:35. 53 commits in JJFlex-NG, 56 in jjf-private. Rigmeter +14,476 /
-925, net +13,551 across 120 files — both figures agree, so nothing was
reverted. Twelve parallel tracks built, merged, green: 0 build errors, 2,389
tests passing. Eighteen findings registered, #485 through #502. NO build
shipped — deliberately.**

### The headline

**Twelve tracks ran and merged cleanly, and then four hours of live operating
produced findings none of them could have reached.** Every agent worked without a
radio; every one of the evening's most consequential defects was invisible
without one.

**The single most important thing found: the speech channel is lossy.** Nine
messages were generated and never delivered in one session — `Connected to
K5NER. Waiting…`, `This radio's profiles we…`, `Heads up: this radio has…`,
`PC audio on.`, `Entering 10 meter band`, and **`SWR 1.7`**, the tuner reading an
hour had been spent trying to obtain. **In an application where speech IS the
interface, the primary output channel is dropping about nine messages a session,
several of them safety-relevant.** It also means past findings need re-reading:
how often has "the app didn't tell me X" actually been "the app told you and the
arbiter binned it"?

### What the twelve tracks delivered

Track A rebuilt the reflected-power alarm on paired readings and rewrote the mic
warning to Noel's latch-the-success design. Track B built guest-radio profile
stewardship. Track C found the equaliser dialog built in February and never
wired, and connected it — nine bands, ruled by Noel. Track D inventoried the
unwired surfaces and found the **Tracking Notch Filter has no operator surface at
all**. Track E swept eight speech-correctness defects. Track F shipped the
startup-stall fix — proven by deliberate reproduction, 0.020 ms baseline against
**10,003.542 ms** with the fault induced. Track G found the Fixer's remedy text
was a static string with no access to the walk's own findings, and gave rules a
way to retract. Track H fixed playback and the injection path. Track I found
#436's premise false and refused to execute it. Track J found the receive queue
**ratchets** — silence inserted on starvation is never reclaimed. Track K swept
the changelog. Track L found the disclosure question underneath the housekeeping
one.

### The evening at the radio

**Four hours, four wrong hypotheses of mine, and every correction came from
Noel.**

The reflected-power alarm appeared broken. It was not: **the transmit antenna was
being applied to a slice that was not transmitting**, so every measurement into
what he believed was a bare port was actually going into a matched load. 100 W,
0.1% reflected, no foldback — physically impossible into an open circuit, and the
radio's own protection not acting is what proved it.

Corrected, the alarm **fired exactly as designed**: 5 W into a genuine open port,
**76% reflected — matching the 2026-08-22 bench figure precisely** — with
`skew 0 ms`, `floor 1.0 W`, three judged samples. Track A's work is validated on
real measurements.

Then the same defect in another subsystem: **`FindMeterByName` is
`FirstOrDefault`**, and Don's 6300 publishes **three SC_MIC meters across two
transmit sources.** We bound to an arbitrary one, read −150, and reported "no
transmit audio" while the transmit monitor proved audio was arriving. **Bind to
one instance of a per-source thing, the radio uses another, everything reports
success, and the symptom is silence** — twice, in unrelated code.

### The explanation for Don's bug, arrived at by Noel

**His 6300 has no internal ATU.** He drives a remote tuner by transmitting a
carrier — so `ATUTuneInProgress`, the flag the alarm stands down on, **is never
set on his station.** He keys, the remote tuner hunts, reflected power is
genuinely high, the alarm fires and cuts, the tuner settles to 1.7, and he sees
1.7 and concludes the alarm was wrong. **It was not wrong. It was unsuppressed.**

And the rule that follows is better than any threshold: **a bad antenna's
reflected power is STABLE; a tuner searching produces reflected power that
CHANGES and TRENDS DOWN.** That needs no declaration, no timer, and no visibility
into a tuner we do not own.

### Decisions

**No build shipped.** Noel: *"I don't want to ship the profile stuff until we're
absolutely sure it's right."* Don has the workaround already in his notes, and
the band was unusable anyway.

**Nine bands for the equalisers**, not eight — *"the surface covers the radio"* is
verifiable; *"we left one out on purpose"* is not remembered.

**The guest-radio design is replaced** (#499): profiles kept locally, applied to
live state, nothing saved, no marker profile. Noel's headline finding is that the
current implementation *"is way more intrusive than it has to be"* — demonstrated
when he needed one transmit setting and the only lever was "load all my
profiles."

**The transmit-slice fact gets three channels and extends the EXISTING
announcement** rather than adding one.

### Cross-surface activity

No memory files modified today. Twelve worktrees, all merged and contained.
jjf-private took 56 commits — the entire finding register. **Freight Fate still
holds 16 unpushed commits, unchanged, still Noel's call; Civ VI clean.** No
external infrastructure work. Dependency check: **no vulnerable packages.**
`MEMORY.md` is at **12,016 bytes — at the seal threshold**, worth a sweep.

### Setup for tomorrow

Plan written: `planning/agile/ragchew-splatter-hamburger.md`. **Ordered by what
needs Noel at the radio rather than by severity**, because he wants to test early
and has an appointment in the afternoon.

**Speech channel first** — not because it is the worst, but because every other
observation is measured through it.

Then the binding class as one defect, then the alarm's settling rule. Guest-radio
granularity and the missing instrumentation run alongside. Features last, and the
best of them is **speaking SWR while the tuner settles** — a sighted operator
watches the needle fall, and right now a blind one gets one number at the end.

**Still blocked on one ruling: the layer letter allocation.** The Sprint 43
proposal was checked against the inventory and **nine of ten toggle moves
collided** — rework from what is actually free, then walk it with Noel one letter
at a time.

### Rigmeter snapshot — end of 2026-09-01

Plus 14,476, minus 925, net **+13,551** across 120 files and 53 commits. Both
figures agree. By type: **C# +13,633 / −653 across 98 files**, VB +434/−39,
markdown +203/−149, plus XAML, text and JSON. Roughly **10.5 hours read aloud**;
290 printed pages. Snapshot on the NAS at `2026-09-01-7ac257b1.json`.

**Branch-scope caveat, and it matters today:** this counts JJFlex-NG only. The
**56 jjf-private commits — the entire eighteen-finding register, the Sprint 43
and 44 plans, and the layer design** — live in a separate repository and are not
in that number.

## END-OF-DAY SEAL — 2026-08-31 — DON'S RADIO TRANSMITS, AND IT WAS NEVER OURS TO FIX

**Sealed 21:20. Fourteen commits in JJFlexRadio-NG, 27 in jjf-private. Rigmeter
+641 / -106, net +535, 31 files — both figures agree, no reverts. Build
`4.1.16.1781` staged for Don. Twenty-five findings registered.**

### The headline

**Don's FLEX-6300 transmits over SmartLink for the first time.** Tony ran a
factory reset; Noel keyed it and heard a tone come back. *"Holy crap dude … I
heard a tone for the first time on his radio."*

**This closes an investigation open since 2026-08-14**, where two suspects sat at
even odds: Tony's router eating sustained inbound UDP, or something radio-side
sitting undisturbed because the feature had never been used. **The reset touched
one of them. It was the radio.**

Measured, before and after, same radio, from the saved Fixer runs:

- `Reached the radio` — **no → yes**
- Radio transmit mic meter (SC_MIC) — **-150 → -31.81 dBFS**
- Compression peak — **-150 → -10.21 dBFS**
- Stage 12, RF out — ***"this is where it stops" → "checked, nothing wrong"***
- 105 of 143 readings byte-identical, so the differences are signal

**The reframing from 2026-08-14 is what cracked it**: Don had never completed a
voice QSO over SmartLink, so nothing had regressed — the remote path had never
been commissioned. You do not factory-reset a radio to fix a regression; you do
it to clear first-time state nobody has exercised. **JJ Flexible was never
implicated** — it failed identically from SmartSDR throughout.

**And the reset preserved his profiles**, 27 → 26, so the morning's worry about
losing them was unfounded.

### Twenty-five findings, and where they came from

**Almost none came from reading code.** They came from Noel operating: running a
test, tuning to 29.800, pressing Tab, listening to a warning arrive twice. A day
of source reading would not have produced this list; a day of operating produced
it without either of us trying. **That is the argument for the guided-testing
sessions, made empirically.**

The sharpest ones:

- **#449** — the Fixer's focus landing set `tabindex="-1"` on the **Run button**.
  Correct for headings, which need it to take script focus; destructive on a
  `<button>`, which is focusable already. Landing focus on Run removed Run from
  the tab order. **A blind operator could not reach the control that starts a
  test.** Fixed today.
- **#447** — tune announces "tune on" and does not key, with no reason. 29.800 is
  above the 10 m band and the radio is right to refuse. `Radio.TXAllowed` is
  published by FlexLib and **read nowhere in our tree**. This is #164's lesson
  — the ack is not proof — unlearned in the transmit path.
- **#446** — "microphone profile" means two different things in adjacent
  surfaces: ours is a mic on this computer, the radio's is stored TX settings.
  The Workshop truthfully says "no mic profiles saved" about a radio holding 26.
- **#450 / #451** — we load our profiles onto a guest radio at connect and
  **never put theirs back**. Same principle as "the slices are not ours",
  not yet applied to profiles.
- **#437, #443, #448** — three cases of the Fixer's remedy text not reading the
  evidence beside it, including advice refuted two stages earlier in the same
  document.
- **#434** — startup stalled at ~10,000 ms PER STEP, 220 s and climbing, no
  window ever created. Same machine, same binary, 397 ms an hour earlier and
  453 ms an hour later. Traces preserved; cause unknown.

### The other thing that got built: an architecture

A conversation that started at "tuning should be easier" became a design.
**Layers** entered from the JJ key, each modal, all sharing one grammar — arrows
do the thing, Shift is fine, a letter picks the target, `?` reports, Enter keeps,
Escape reverts, any other key exits cleanly. **Pan and volume already work this
way**, so it is the third instance of a proven pattern, not a new one.

Noel's argument is the one that carries it: *"problem with the keys as they are,
I forget them."* **A flat hotkey table costs memorisation once per feature,
forever. A grammar costs learning once, ever.**

He named the thing, too: **an invisible interface**, in the tradition of the
screen-reader-first social clients. That settles arguments "accessibility" cannot
— a box may MIRROR a mode, and may not BE it. Captured as
`project_invisible_interface_principle`.

Proposal at `for-noel/2026-08-31-tuning-mode-proposal.md`; the slice-status design
(#415) was ruled today, all five, full flag set.

### Also shipped

#419 and #418 merged from last night's agents. **#421 solved** — four days of an
intermittent that moved between test classes was ONE probe file written into the
repo root while fifteen other tests walked that tree; the suite runs sequentially
now. Noel's prose applied (#417). The help swept so every page leads with the
full name, 191 bare shorthands replaced with five proper nouns protected by a
follower census. Copy-what-was-just-spoken on `Ctrl+J, Ctrl+C`, speech history
forward on `Ctrl+F5` (#433).

### Cross-surface activity

- **Memory:** 7 files touched, all this session. Two new entries — the invisible
  interface, and explain-our-decisions-not-the-operator's-domain. The naming rule
  reversed by Noel and re-recorded with the old reasoning kept. Index 11.7 KB.
- **jjf-private:** 27 commits — the register, four for-noel docs, and the
  incident folders holding the startup-stall traces and the before/after runs.
- **Worktrees:** all six quiet, nothing uncommitted.
- **Freight Fate:** 16 unpushed, unchanged, still Noel's call. **Civ VI:** clean.
- **No external infrastructure work. No vulnerable packages. Drift check clean** —
  one new symbol candidate, `aria-braillelabel`, correctly absent from our code.

### Setup for tomorrow

**Collate the 25 findings into tracks.** Noel: *"we'll have to slow down and
actually figure out what gets built. A lot is ok with me."* The buckets that
sorted themselves today: things that can harm someone else's station (#450, #451,
#447, #445) — these gate using Don's radio routinely; **#434 alone**, because it
has no workaround and is already in Don's hands; things that mislead (#437, #443,
#444, #446, #448, #438); things merely missing (#430, #431, #439, #440); prose.

**Waiting on Don** — whether he has made a QSO. That closes the investigation
properly rather than on a bench measurement.

### Rigmeter snapshot — end of 2026-08-31

- Work done, summed across every commit: **+641 / -106, net +535**
- Repository size change: **net +535**, 31 files differing — the two agree
- 14 commits; by type: **cs +561 / -58** (14 files), .md +72 / -42 (15 files),
  .json +8 / -6
- Scale: 0.4 braille volumes, 42 minutes read aloud
- Snapshot at `2026-08-31-9c64ca3a.json`
- **Branch-scope caveat:** JJFlex-NG only. The 27 jjf-private commits — the
  entire finding register for the day — live in a separate repository and are
  not counted here.

## END-OF-DAY SEAL — 2026-08-30 — ONE BUG, THREE SYMPTOMS, AND THE RADIO WAS NEVER AT FAULT

**Sealed 21:26. Forty-six commits in JJFlexRadio-NG, 13 in jjf-private. Eleven
background agents. Tests 1,862 → 2,098.**

Rigmeter today: **+10,405 / -527, net +9,878**, 64 files, 46 commits — both
figures agree, no reverts. **10,077 of the added lines are C#.** Snapshot at
`2026-08-30-6f42ad79.json`. Build `4.1.16.1760`.

### The theme

**A guard that disarmed itself, and three symptoms nobody connected.**

`RunConnectPhaseOffUiThread` exists to keep connects off the UI thread. Its first
line asked `Application.MessageLoop` — "is a WinForms loop running here?" At
startup that is FALSE, **on the very thread that is about to become the UI
thread**. So the guard read "no loop" as "not the UI thread" and ran the entire
connect inline, exactly when it mattered most.

From that one mistake:

- **The UI thread blocked** — no speech, no keyboard, 45 s at a time.
- **FlexLib's read loop wedged.** A licence message fired a handler that did a
  synchronous `Dispatcher.Invoke` onto that blocked thread. FlexLib has ONE
  sequential reader, so the radio's reply sat unread in the TLS buffer forever
  and the station-name wait timed out. **The radio had applied the name in 122
  ms and said so over UDP discovery** — a channel we had stopped listening to.
- **Typing degraded across the whole of Windows.** Two global `WH_KEYBOARD_LL`
  hooks lived on that thread, so every keystroke on the machine waited on the
  low-level-hook timeout. **Measured: 314 ms per keystroke while blocked, 1.9 ms
  after the fix**, with a control run (suspend the new hook thread instead)
  reproducing the 314 ms to prove the hooks were still live.

Noel: *"When 'setting up' it's hard to do anything on the computer. I can't type
into Claude, it kind of locks stuff down."* That sentence is what turned this
from an accessibility defect into "the application makes the operator's computer
unusable while it is broken."

**Verified fixed, both paths, by Noel on 4.1.16.1760.**

### What the register believed, and what was wrong

- **The station-name fault is NOT about remote radios.** It reproduced on his own
  8600. It is path-independent; the SmartLink framing was insufficient.
- **Track A's intake hypothesis is contradicted.** Nothing was received and
  discarded — the bytes were never read off the socket.
- **We remove the radio from discovery ourselves.** `Disconnect()` always ends in
  `API.RemoveRadio`, so that log line was never a statement about the radio — and
  it made the retry read the empty roster as "not on the LAN" and skip its local
  leg. Now classified.

### Shipped today, beyond the headline

Sprint 42's six tracks merged this morning. Then: the transmit-cut off switch;
the Fixer's mode control (four modes, ruled); **"Change nothing on this radio"**
gating ~30 writers and finding one the audit missed; **occupancy in the roster**,
verified in the field with a real second client; **the radio picker naming
radios** instead of reciting serials; **a restore-grade export** that walks
profiles into an INI-shaped file; the stranded-focus sentinel; and
**`RadioInTheLoop`**, a harness that connects to a real radio and asserts the UI
thread stays responsive — the check that would have caught all of this.

### The reasoning failure worth keeping

**I concluded from absences four times and was wrong every time.** No occupancy
clause meant "nobody connected" (the push was being dropped). No `DoCommand`
lines meant "thread blocked" (keys in a modal never reach that pipeline). No
entry in a combo meant "radio missing" (our speech was interrupting the reader).
No reply to `client station` meant "the radio is silent" (we were deaf).

Noel corrected the same class three times and had to repeat himself to do it.
Written up as `feedback_absence_is_not_evidence`; the mechanism half is
`project_read_loop_wedge_hazard`.

### Cross-surface activity

- **Memory:** two entries written and indexed (the two above). Index 11.7 KB,
  under threshold.
- **jjf-private:** 13 commits — register entries #403 through #416, the reset
  plan, the prose review file, the slice-status design, the integration findings.
- **Freight Fate and Civ VI:** both clean on branch, nothing unpushed. Civ VI's
  45-commit backlog was pushed yesterday.
- **No external infrastructure work.** No vulnerable packages.

### Deferred, deliberately

**Don's factory reset.** Noel: *"I think I just leave it until everything's
settled. If I have to, I'll call Tony tomorrow and reset."* Correct call —
resetting a remote station on a build that could lock the operator out was a bad
trade. The capture tool now exists; the reset does not need to be rushed.

### Setup for tomorrow

1. **Rehearse the reset on his OWN 8600** — his idea, and much better than
   mine. Export, reset, restore by hand from the file. Every place the file does
   not tell him enough is the spec for the replayer. Cost: a GPSDO re-lock.
2. **Then Don's radio** — export first, THEN arm the hold (the hold makes the
   export skip the profile walk), then the Fixer's transmit chain walk, which is
   what he actually needs.
3. **Rulings waiting:** the slice-status design (letters, capital for active,
   routing that navigates but never acts) and #416, the walk announcing
   "trying SmartLink" for a radio answering LAN discovery in front of it.
4. **`RadioInTheLoop` has never been run against a radio.** Its first run is his.

### Rigmeter snapshot — end of 2026-08-30

- Work done, summed across every commit: **+10,405 / -527, net +9,878**
- Repository size change: **net +9,878**, 64 files differing
- 46 commits; by type: **cs +10,077 / -507** (53 files), .md +137, .json +62,
  vb +48, xaml +40, .csproj +41
- Scale: 5.1 braille volumes

## END-OF-DAY SEAL — 2026-08-29 — THE DAY FRICTION TURNED OUT TO BE LOAD-BEARING, TWICE

**Sealed 21:41. Forty-one commits in JJFlex-NG, 35 in jjf-private. One sprint of
six tracks, all merged; five hours on a tester's radio that found four faults
and wrote the sprint that followed.**

Rigmeter today: **+16,148 / -1,871, net +14,277**, 95 files, 41 commits — and
both of rigmeter's figures agree, because the day was linear with no reverts.
**10,343 of the added lines are C#**, 5,114 markdown. Snapshot at
`2026-08-29-7b33489e.json`. Read aloud at 150 wpm that is 11.5 hours.

### The theme

**Two failures today, opposite in kind, both caused by removing the same
friction.** Sprint 27 auto-applied a per-ACCOUNT forwarded port to whatever radio
connected. It never fired for weeks, because reaching Don's radio REQUIRED
switching to his account, and his account carries no port preference. #382
removed that switch. Then:

- **The protection went.** We wrote Noel's port into Don's radio two
  milliseconds after connect. `wan set public_tls_port` persists in firmware, so
  his 6300 advertised a port nothing at his site forwards. **Five hours off the
  air**, repaired only by a third party booting a PC on site, because the router
  is ISP-managed.
- **The timing went too.** The account switch also took long enough that a quick
  reconnect never happened — and Track A proved the station-name hang correlates
  with reconnects inside about five minutes, not with any build. **1693 itself
  succeeded at 18:13 and failed at 18:18.** The discriminator we had been
  reasoning from dissolved.

**The same removed inconvenience was silently holding a boundary AND a timing
window.** Neither was a guard. Neither left anything behind when it went. Noel
diagnosed the first himself and was right: *"We set up the mechanism to connect
differently… whereas before it never sent the port because I wasn't connecting
as Don."*

### Don's radio — four faults, three of them ours

Recovered and healthy by evening: SWR 1.9. In order found: our port write; no
mic profile selected (`ProfileMICSelection:EMPTY`); the wrong transmit slice;
the wrong antenna. The fix landed as `20804611` — **the forwarded port is now
NEVER written on connect**, only when the operator presses Apply.

### Sprint 42 — six tracks, merged, 1907 tests passing

`honest-tx-audio` at **`7b33489e`**. Clean build, all five branches confirmed
contained by the sweep. **The merge to `main` is deliberately deferred to
2026-08-30**, with the Fable integration pass.

- **Track A (Fable)** — the station-name lockout. Three root causes, both
  failure signatures explained, the 45-second wait moved off the UI thread, and
  `client station` now sends with its reply traced so the next failing reconnect
  says whether the radio refuses or stays silent. 1,071 lines of new tests.
- **Track B (Opus)** — the Fixer runs the 13-stage transmit walk while it holds
  the carrier. It also deleted the hand-copied RF key-up constant and derived it
  from the sound instead. 626 lines of new tests.
- **Track C (Opus, read-only)** — the write-path audit. Report in JJFlex-private,
  NOT in the repo (see below). Four new register entries came out of it.
- **Track D (Fable)** — the connect churn, and it overturned its own task's
  diagnosis: four of the five stray announcements were OUR OWN speech, not a
  screen reader reacting to rebuilds. The 228-item menu rebuild was acquitted.
- **Track E (Opus)** — the countdown is a beat a second; connect tones ship at
  150 ms.
- **Track F (Fable)** — the receive duck and per-sound trims have controls at
  last. #116 is releasable.

### Cross-surface activity

- **Memory:** two entries written today — `feedback_exists_is_not_wired` and
  `project_bench_has_a_dummy_load`, both indexed. MEMORY.md at 11.7 KB, under
  the 12 KB seal threshold; no archive sweep needed.
- **jjf-private:** 35 commits — the register (#403–#411 plus rulings and
  corrections), the Sprint 42 plan, the test matrix, the integration-pass brief,
  and Track C's audit.
- **Civ VI Access: 45 commits PUSHED tonight** to `nromey/civ-vi-access`, after
  months existing on one machine only. Noel's call: *"I'd push those… I had no
  idea there were so many."* Two uncommitted docs left deliberately untouched.
- **Freight Fate: nothing needed pushing**, and the earlier "16 unpushed" was a
  bad measurement — they are all on `backup/i40-corridor-pre-rebase`, a
  deliberate pre-rebase snapshot with no upstream, already covered by the NAS
  mirror. `git log --branches --not --remotes` cannot tell a backup branch from
  abandoned work.
- **No planning docs modified today** beyond the ones this sprint created.

### THE SECURITY AUDIT ALMOST WENT INTO A PUBLIC REPO

Track C's brief told it to write `WRITE-PATH-AUDIT.md` into its worktree and
commit it. **That worktree is JJFlex-NG, which `gh` confirms is PUBLIC.** 1,092
lines mapping every unguarded write path in the application, naming people 18
times.

Caught before any push. Copied to JJFlex-private, verified byte-for-byte, then
the commit was dropped — copy, verify, purge, in that order.

**The rule existed and was applied to exactly one file.** CLAUDE.md's
private-planning ruling covers plan files and the AAR; nothing tells a track
brief where a REPORT goes, and a track writes wherever it is told. That is the
same "written down correctly, never generalised" failure the ruling itself
records. Flagged for the CLAUDE.md drift check.

### Rulings from Noel today

- **The transmit cut gets an off switch.** Cut stays ON by default. He supplied
  the fact that settles it and that no earlier entry held: *"The transmitter
  folds you back and there's an alarm."* Our cut is a THIRD layer over two that
  exist in hardware. Queued, not built.
- **The first connect tone does NOT sound.** *"No, I don't think it's
  necessary."* Track E's patch stays permanently unapplied.
- **The Fixer needs a mode control**, basic modes only; the list needs his nod.
- **The countdown beat is one second** — confirming what shipped.
- **Connect tones at 150 ms**, and a ceiling was found on the way: 250 ms
  collides with the 500 ms phase-announce threshold, so going there is a
  two-part change, not one constant.

### What the tracks caught in each other — four times, before any merge

Every one was a track told it could not reach another's files, reporting instead:
Track E found the RF key-up constant in Track B's file (RF was coming up during
the operator's abort window, and the fix for #396 would have made it worse);
Track D found the real connect-tone killer in Track E's file; Track F flagged a
missing report; Track C found four write paths while forbidden to touch any.

**The Fixer's fourteen findings all came from an operator, after the fact.**
This is what changed.

### Setup for tomorrow

1. **The Fable integration pass.** Brief written and committed at
   `planning/active/sprint42-integration-pass-brief.md`. **It deliberately
   withholds every track report**, and one finding is held back as an instrument
   check. Do not paste the reports in.
2. **Then the merge to `main`.**
3. **The test matrix** at `planning/agile/sprint42-test-matrix.md` — split by
   what runs on the 8600 into the dummy load versus what needs Don's 6300.
4. **Three decisions still open**, explained in full to Noel tonight and
   deliberately not rushed: the account-announcement wording, whether the
   Connecting window should stop announcing itself (quieter versus cancellable),
   and whether Track A's 10-line edit to an unowned file stands.
5. **Hold off connecting to Don's radio** until the profile writes are
   understood — Noel's own ruling. Every connect creates and selects profiles on
   whatever radio you reach, from a list that is not even account-scoped.

### Rigmeter snapshot — end of 2026-08-29

- Work done, summed across every commit: **+16,148 / -1,871, net +14,277**
- Repository size change: **net +14,277**, 95 files differing
- 41 commits, all authored as JJ Flexbot
- By type: **cs +10,343 / -1,079** (77 files), **.md +5,114 / -726**,
  .json +196, vb +156, .txt +116, xaml +116, .csproj +93
- Scale: 7.8 braille volumes, 323 printed pages, 11.5 hours read aloud

## END-OF-DAY SEAL — 2026-08-28 — THE DAY THE OPERATOR OUT-FOUND THE AGENTS

**Sealed 22:20. Fifty commits in JJFlex-NG, 91 in jjf-private. Two full sprints
and a sprintlet, sixteen background agents, and a build published to Don.**

Rigmeter today: **+26,163 / -18,539, net +7,624**, 78 files, 50 commits. 25,553
of the added lines are C#. Noel on the shape of it: *"Lots of churn today with
deletions and tuning... That's healthy because we took out stuff we didn't
need."* Snapshot at `2026-08-28-3b6f86b3.json`.

### The theme

**Almost every finding came from the operator using the thing.** Sixteen agents
ran full suites, built clean and wrote careful reports; what they caught in
themselves came from READING their own code. Focus jumping to the top of the
Fixer page, the disconnect arriving after the landing, `V` meaning VFO, a button
whose accessible name is a sentence, two connect tones that turned out to be one
sound and its near-twin — none are visible in a diff, a test, or a report.

**And three tracks corrected the task they were handed**, each correction worth
more than the fix: Sprint 39 Track A found the connect guard was **dead on
arrival**, not stale on reconnect — verified at every commit that ever contained
it, meaning the connect beep, per-radio PC audio and the queued REM ON intent had
**never once executed** since 7 and 12 August. Track C proved the Fixer's stage-0
report was right all along by reading Noel's actual run off disk. Track G proved
there was no subscription race in the flaky test: `WhenAny` reports whichever
CALLBACK runs first, not whichever task finished, and my "the fix is nearly free,
the clock is already there" claim was wrong in the most expensive way — a fix
built on that clock would have changed nothing and looked principled.

### What shipped

**Sprint 38** (8 tracks): connect narration stopped saying "no active slice"
while slices were arriving; "Pane" replaced by a named landing; Home letters stop
dying in silence; split moved to `P` and toggles; the S-meter unit became a
persisted per-radio setting; the SmartLink account override clears at disconnect;
the Fixer's receive report gained a measurement FlexLib had been publishing to
nobody; a Roslyn checker reconciled the per-field key maps and reported **fifteen
free letters on the busiest Home field** — the scarcity everyone had designed
around was never real.

**Sprint 39** (7 tracks): the power-flag lifecycle; disconnect acknowledges the
press before the teardown; the chain names itself; accessible names became
actions (57 found, 12 fixed, 45 baselined); the flaky test fixed with
`Timeout.InfiniteTimeSpan`, which starts no timer rather than a longer one.
**1818 tests, three consecutive clean runs.**

**Sprint 40** (1 track, a *sprintlet*): the Fixer walked by the operator — focus
carries forward, "Stop everything", a three-way exit that tells the truth about
persistence, and a "Using this page" section that says how to leave.

### Cross-surface

- **jjf-private:** 91 commits. The register went from 173 to **194 open**;
  **fifteen closed at the bench** on Noel's ears rather than on a test.
- **Memory:** six files touched. Three new entries — the "Pane" pattern, queuing
  during a test pass, and sweeping the register by FILE not by report. MEMORY.md
  at 11,670 bytes, under the 12 KB threshold.
- **Freight Fate** 16 unpushed, **Civ VI** 45 unpushed. Unchanged, still Noel's
  call.
- **Dependencies:** clean, no advisories.
- **Drift check:** 39 path candidates in non-history entries, 53 symbol
  candidates. No new class; not chased to zero.
- **Worktrees:** 47 removed (sprints 35 to 38, all merged and clean), branches
  kept.

### Published

`JJFlex_4.1.16.1671_x64_debug.zip`, 84.6 MB, to Dropbox `debug\` — Don's first
build since **1467 on 25 August**, 200 commits back. He was chasing an S-meter
reading low; **he was right, and the fix has been sitting here since this
morning.** NAS archived, destination verified before the old pair was purged.

### The process finding, and it is the one to carry forward

Noel, on Sprint 40: *"We should have added these fixer fixes when we were fixing
it."* **Twenty Fixer-area tasks were open while that track edited those exact two
files. It fixed four — the four he had found an hour earlier — and cited #248 in
its own reasoning while leaving it open.** Scoping by "what did the operator just
find" is a good source of tasks and a bad definition of scope. Filed as
`feedback_sweep_the_register_by_file_not_by_report`.

### Setup for tomorrow

Usage at **75% all models, 87% Fable**; reset 3 AM on the 30th. Opus is the
fallback, and compact more often.

Owed: the Fixer language pass (#380 — stilted and missing words, an agent wrote
most of it in one sitting); checks-versus-tests vocabulary (#381); the connect
tone ladder (#379 — spec settled, pitch rises, count marks arrival); the 4O3A
amp on the bench, which Noel offered to network (#223, corrected — a controllable
amp does not always invalidate the checker). Braille hardware after net control.
And the twenty Fixer tasks, swept properly this time.

---

## END-OF-DAY SEAL — 2026-08-27 — THE CAPABILITY EXISTS AND THE SHAPE IS WRONG

*Sealed 02:10 on 2026-08-28; the session crossed midnight. Measured from the
2026-08-26 seal `29c8ec54`, because 2026-08-27 was never sealed — this entry
covers that whole day.*

**63 commits, `29c8ec54..54663c10`. 231 files.**
**Work done, summed across every commit: +34,362 / -3,034, net +31,328.**
**Repository size change over the same span: +33,875 / -2,534.**
28,800 of the added lines are C#. All sixteen Sprint 37 branches pushed to
origin and each verified equal to its remote.

### Sprint 37 — sixteen tracks, and a theme nobody planned

Merged into `honest-tx-audio` as `54663c10`. The sprint on its own:
34 commits, 141 files, +18,182 / -1,775.

**The theme emerged in report after report, unprompted: a thing was BUILT, was
CORRECT, passed its tests, and was never joined to anything.**

- `FixerEvidenceKit.Begin` had **zero callers**. Store, journal, fingerprints,
  rehydrator, export and the past-runs viewer all worked perfectly, on nothing.
  The viewer was permanently empty and always would have been. #251 turned out
  to be six one-line calls.
- `PttSafetyController`'s guards are all `DispatcherTimer`s while the keying
  stages run synchronously on the UI thread — so Sprint 36's
  `BeginExternalTransmitWatch` was armed and **structurally unable to fire**,
  and so were the page's Stop, Escape, and `OnClosing`. All four queue behind
  the carrier they exist to stop.
- `EarconCwOutput.Cancel()` flushed its queue without decrementing
  `_outstanding`, so `IsBusy` stuck true forever after the first cancel — every
  exit burning its full CW deadline.
- The QSO **export and report paths had no test at all.** Track P proved it by
  gutting the shared `EvidenceExportWriter.PlainText` and watching 1487 tests
  stay green. A neighbouring class being well covered had made the gap
  invisible.
- **`Radios.Tests` is not in `JJFlexRadio.sln`**, so the build gate every track
  brief specified never compiled the unit test project. The sprint's own theme,
  in the sprint's own tooling.

Track N named the shape outright: **a specified handoff across a track boundary
with no gate on the join.** The containment and wire-contract gates check
artifacts; nothing checks that a promised join was made. Four instances in one
sprint.

### The merge, and what the integration pass caught

Containment verified for all fifteen branches **against a negative control that
genuinely fails** — `track/braille-research` reports NOT CONTAINED, so the sweep
can actually distinguish. The first control tried was `sprint36/track-a`, which
is an ancestor of Sprint 37's base and therefore proved nothing.

Two defects survived to the merged tree, with opposite failure modes:

- **Silent.** Track D moved the JJ-layer strings from `settings.json` into a new
  `leader.json`, shortening `settings.leader.*` to `leader.*`. Track C, in a
  different file, added a call site naming the OLD key. Different files, no
  conflict, clean merge, working build. `LexiconKeyCoverageTests` caught it. The
  operator would have heard the raw key name read aloud instead of "JJ".
- **Loud.** Track C's value sub-layer still passed `repeatWhileHeld`, which
  Track A replaced with `SpeechCoalesceKind`. Compile error, exactly as Track A
  predicted. Resolved to `Value` per Track C's own merge note.

**One resolution was something no track could have written alone.** Track Q
added a kill-switch check to `StopRequested`; Track N factored that same method
into a shared `StopAsked` helper with two further callers inside the count-in.
Combining them at the one site Q touched would have left Escape-during-countdown
listening only to the dispatcher-queued hook — silently dead, the exact defect
#236 exists for. The check went into the helper instead.

Final gate: solution 0 errors, `Radios.Tests` **1739 passed / 0 failed**, up
from a 1454 baseline. `NetworkTestRunnerTests.RunAsync_ForceRefreshIgnoresCache`
is confirmed intermittent — 3/3 isolated, green on re-run, flagged independently
by Tracks H and Q.

### The task register became files

`C:/dev/jjf-private/planning/active/tasks.md` is now the source of truth: 159
open, 168 closed in `tasks-archive.md`, git-tracked with a `pre-push` hook that
refuses outright. The migration read **the store, not the previous export**,
recovering 4,135 lines of decision record that a file-to-file migration would
have dropped without anything noticing.

The backlog audit found a **fourth** source nobody had listed — `docs/TODO.md`,
in the public repo — and produced 23 new tasks (#310–#332), each verified in
code first. **Drift ran both ways:** the entire frequency-entry sound section,
DTMF and both easter eggs, had *shipped in full* while the document listed it
open. A stale list understates progress as readily as it overstates it.

CLAUDE.md steps 3c and 3c-bis were rewritten to match; `export-task-register.ps1`
is stamped SUPERSEDED.

### Cross-surface activity

- **JJFlex-NG** — 63 commits: the sprint, the merge, and the integration pass.
- **jjf-private** — 4 commits: the pre-migration snapshot, the migration, and
  two audit passes. New local-only git repo, no remote by design.
- **Memory** — three entries touched on 2026-08-27:
  `project_background_agent_fleet_model.md`, `MEMORY.md` (now 11,670 bytes,
  under the 12 KB seal threshold), and the new
  `project_stale_reader_binding_disguises_other_bugs.md`.
- **Freight Fate** — idle since the 27th, on `feat/career-1.9`, 1 file dirty,
  **16 commits unpushed.** **Civ VI Access** — idle, on `main`, 2 dirty,
  **45 commits unpushed.** Unchanged exposure; pushing is Noel's call, and the
  NAS dev mirror covers durability.
- **Dependency check** — clean. No `NU1902`/`NU1903` in any project.
- **Rigmeter** — snapshot written to NAS as `2026-08-28-54663c10.json`. It
  warned that `tokei` has no mapping for INI, so one file's lines are being
  dropped silently; small, but it is a counter under-reporting without saying so.

### Setup for tomorrow

**Deliberately not done:** the CHM rebuild (#290), because it would bake in prose
nobody has read yet. **No Dropbox publish** — that is always explicit, and was
not asked for.

**Owed a human read:** Track N's three new "what Run does" stage sentences and
`audio.fixer.tune_now`; Track O's rulings on whether remote transmit should be
permitted at all, "someone at the station" versus "the station owner", and
callsign attribution; the new changelog entries from Tracks C, F, G and Q.

**Bench list. Two items changed behaviour and must be heard:**

- **S-meter readings now go UP** — about half an S-unit on HF, three to four
  above 30 MHz. The brief for that track had the direction inverted and Track G
  caught it: a high dBm anchor produces LOW S-numbers, so we had been reading
  low. The values are as ruled; the described consequence was wrong.
- **Holding an arrow against a rail in pan mode now announces once and goes
  quiet** rather than restating it — a consequence of `Value` coalescing
  replacing `repeatWhileHeld`.
- Escape during a keyed transmit check, including during the count-in.
- `Ctrl+J, Ctrl+S` for dBm, then `Ctrl+S` immediately after: both must speak,
  neither silencing the other.
- `Alt+Left`/`Alt+Right` and `Shift+Left`/`Shift+Right` on the Modern frequency
  field, **held, under both NVDA and JAWS**.

**Still open from the reader work:** the JAWS half of the reader-capture
instrument is uncompiled — `scompile.exe` was blocked by the permission
classifier, and installing it writes into the operator's live JAWS settings, so
it needs a human at the keyboard.

## END-OF-DAY SEAL — 2026-08-26 — THE EVENING THE RADIO WROTE THE SPRINT

**88 commits, `59d081c1..9bbb382a`. 156 files, +23,563 / -2,063, net +21,500.**
Pushed to origin, along with all thirteen Sprint 35 track branches.

### What happened

**Sprint 35 merged.** Thirteen tracks, three conflicts, all of the "both tracks
added to the same place" kind. Containment sweep clean on all thirteen. 1,194
tests green.

**The integration pass fired on its first merged tree and found four real
cross-track defects** — which is exactly what Sprint 35's Track F built it for,
and none of them were visible from inside any single track. One sentence built
in two dialogs; two test classes hand-rolling a save/restore and each omitting
a different piece; #249's six baseline entries genuinely closed; and **two
tracks asserting opposite designs** about whether an unrun stage should offer
the next one. Both merged clean. Nothing failed.

**The pass itself was unreliable and is now fixed.** The same commit came back
clean in a worktree and reported 29 findings in the main clone, because the
corpus was a filesystem walk and the main clone carries a gitignored
`flexlib4218/`. Corpus is now `git ls-files`; verified by running one commit in
both checkouts and getting one answer.

**#266 built** — `FrequencyEchoGuard`. It rejects exactly one thing: an echo
equal to the value our write replaced. Nine tests over an injected clock, plus
one that reads `FlexBase.cs` to prove both guards are ARMED and CONSULTED,
verified by deliberately removing the arming and watching it fail.

### The evening at the radio — where the sprint came from

Nine tasks filed, two retracted, one closed as already fixed. Nearly all of it
from Noel pressing something and reporting what he heard.

- **#283 is the root cause of most of the confusion.** We bind a screen reader
  once at startup and never re-detect. He launched under NVDA, switched to
  JAWS, and the app kept talking to NVDA. He proved it himself by relaunching
  with JAWS running first: "JAWS spoke everything ... no problem."
- **#216 CONFIRMED IN A TRACE.** One press and hold keyed and unkeyed the radio
  THREE TIMES before settling. Two episodes, both opening at exactly 353 ms.
- **#282 confirmed in code.** `MinGapMs = 1200` swallows every other deliberate
  tuning press. He suspected the coalescer hours before I did and was right.
- **#284 reproduced twice.** A radio on the LAN connected through SmartLink
  with `forceWanPath=True` while the selector logged `forced=False` one line
  earlier, and the open failed after discovery was disposed.

### Two retractions, both corrected by Noel pressing the key

**#278** — a verbatim JAWS dump showing an ancestor recital on every arrow
press. Real dump, wrong conclusion: it was #283, JAWS reading the tree because
it got nothing from us. *A faithful artifact of a misconfigured system is still
a faithful artifact OF A MISCONFIGURED SYSTEM.*

**#279** — claimed the capture stop announces nothing, from four captures none
of which contained a stop announcement. **A capture cannot contain its own stop
message**; the instrument switches off a moment before the event. Four samples
sharing one defect are not corroboration.

### Cross-surface activity

- **JJFlex-NG:** 88 commits. The only repo with activity today.
- **Freight Fate:** `feat/career-1.9`, 1 dirty, **16 unpushed**, idle today.
- **Civ VI Access:** `main`, 2 dirty, **45 unpushed**, idle today. Pushing both
  remains Noel's call; the dev mirror covers durability.
- **Memory:** five files touched today, all this session. New entry
  `project_smartlink_hairpins_to_own_lan.md` — with port forwarding, choosing
  Remote to his own radio still connects LOCALLY because the router hairpins,
  so the rarbox exit node is the only genuinely remote path this machine has.
- **Planning:** `sprint36-crooked-elmer-pileup.md` written to JJFlex-private.
- **Task register:** 138 open, 141 closed.

### Seal checks

- MEMORY.md 11,501 bytes — under the 12 KB threshold, no archive sweep needed.
- `dotnet list package --vulnerable`: **no vulnerable packages**, any project.
- Memory drift: **7 candidates**, the expected steady state (entries naming
  files in estates this machine does not hold). No new class of hit.
- Backups all complete: memory (10 projects), Claude state (433 MB), private
  docs (434 files), AppData config (59 files), dev mirror (15.82 GB).
- No nightly published — this was a merge-and-diagnose day, and distribution is
  a deliberate act.

### Setup for tomorrow

**ELEVEN SPRINT 36 TRACKS STAGED AND BRIEFED. NOTHING LAUNCHED.** Worktrees
`../jjflex-36a` through `../jjflex-36k`, branches `sprint36/track-a..k`, all cut
from `9bbb382a`. Twenty-three tasks. Every brief leads with PROHIBITIONS before
goals.

A arbiter (#273, #282, #264) · B suppression (#267) · C QSO analyzer (#271) ·
D reader awareness (#283, #216) · E connect path (#284) · F leader layer (#265,
#183, #206, #269) · G instruments that lie (#232, #233, #176) · H build tooling
(#133, #268, #272, #141) · I navigation friction (#211, #213, #214) · J connect
cluster (#212, #203, #254, #93) · K context help (#184, #186, #275).

**Do not launch while Noel is testing** — per-agent token counters are read
aloud and make testing impossible. He stopped two tracks tonight for that.
Suggested staging: A, D, E first, then B, G, J, then C, F, H, I, K.

**Bench list needs the radio:** `Ctrl+J O` after #276; held `Ctrl+Space` under
JAWS for #216; the countdown audition; the reflected-power cut's first firing;
and #266 over a genuinely remote path, which needs the exit node.

---

## END-OF-DAY SEAL — 2026-08-25 — SECOND SEAL — THE NIGHT THE OPERATOR USED IT

**This is the SECOND seal on 2026-08-25.** The first (below, "the day the tone
stopped galloping") covered the overnight session and sealed at 02:38. This one
covers **02:38 to 21:40**, and the delta is measured from **`e59191d0`**, not
from midnight.

**52 commits, `e59191d0..HEAD` (f64006d7). 85 files, +16,343 / -501.**
Rigmeter since midnight, spanning BOTH seals: 63 commits, 100 files,
+19,225 / -525, net **+18,700** — about 5.6% of the authored codebase in a day.

### The headline: the Fixer Tool met an operator, and lost

Noel used the Fixer as an *operator* rather than an author — blind, at speed,
with a real question, against Don's remote 6300 and then his own 8600.
**Fifteen findings in one evening. Don's radio was never keyed.**

**Almost none of it was broken code.** Every button worked; the wire contract
written that morning held; the analyzers returned correct verdicts; the gate
refused to transmit without a declaration. What failed was **composition and
absence** — a heading that was not there, a next step that did not exist, a
helper that existed and was not called, a sentence already written and never
spoken.

The sharpest: **skipping a stage that already passed destroys the measurement**
(#249), and on the transmit stages that measurement was paid for with RF.
`SkipControls` takes the stage, not the result, so it renders in every state;
`SkipStage` never checks status; `Record` is a dictionary assignment.

**Five times a piece of machinery existed and the next author built beside it**
— `HostApiPhrase`, the `speakNow`/`speakDone` pair, the `Sequence`/`RunId`
resume semantics, tune power read but never displayed, `JJTrace/SessionArchive`.
Every pair in **disjoint files**, so no orchestrator watching file assignments
could have caught them. Noel: *"All these were made by various Phil's."*
**That is now CLAUDE.md Phase 4 step 4-bis, the integration pass.**

### The capture: four radio-list bugs became two causes

A deliberate capture later in the evening turned Track C inside out.

- **The app fabricates offline events.** We tore down a SmartLink session and
  670 ms later it said *"6300inshack went offline."* It had not.
- **Noel heard none of it.** Six utterances fired in under 700 ms from two
  threads for one keypress; an `interrupt=True` from `[T36:SmartLink]` flushed
  three queued `[T2]` messages three milliseconds after they were queued. **#197
  caught live: the transcript proves emission, not hearing.**
- **One SmartLink session at a time.** `CycleWanSession: disconnecting session
  533bbff20b92 for a fresh radio list` — so with three saved accounts, two
  thirds of the roster is always guessing, and touching any row from another
  account invalidates what you just learned. That is why Don's radio read
  "offline, last seen six days ago" on the first connect of the day.
- **But presence IS available and we discard it** — one session, four
  `radio list received` pushes over 145 seconds. → **#259, Track K.**
- **#203 confirmed real** on a clean roster, and it is a *consequence* of stale
  presence rather than an independent bug.
- **The phantom row:** serial `2222` with Don's nickname, which is what the
  duplicate actually was. Not a merge failure — **nothing validates that a
  serial is a serial.** Origin predates every trace we hold; narrowed to the
  `RadioConfig` path, since it never appeared in the connection cache.

### A public repository, and 70,124 lines of internal planning in it

**`nromey/JJFlex-NG` is PUBLIC** — verified, `"visibility":"PUBLIC"`.
`docs/planning` is 70,124 lines across 232 files naming testers, saying where
Don's radio physically lives, carrying personal and medical context.

CLAUDE.md step 4b **already** put the AAR in JJFlex-private for exactly this
reason. The rule was written correctly, applied to one file, and never
generalised.

**Ruled by Noel and codified tonight in CLAUDE.md Phase 1 step 2: planning
documents go to JJFlex-private, not the repo.** History is not retractable and
that is accepted. **Three documents written today were still untracked and were
moved before the seal commit — they never entered public history.** #260 moves
the remaining 70K.

### Sprint 35 planned — twelve tracks, nothing spawned

`JJFlex-private/planning/agile/sprint35-elmer-splatter-cobbler.md`. Two opposite
rulings, and the discriminator is where the CAUSE lives: **do not split the
Fixer surface** (its bugs are seams between correct components), **do split the
radio list** (its bugs are symptoms whose causes live in other people's files).
Tracks K (SmartLink presence) and L (speech queue) are new.

**Model tiers corrected by Noel: Fable above Opus above Sonnet.** This
orchestrator window runs Opus deliberately and delegates to Fable. Now in
CLAUDE.md Phase 3 and `memory/project_model_tiers_and_delegation.md`.

### Shipped tonight

- **The tool is renamed by what it checks, not by a product noun.** Eight
  user-facing sites; five derive from `run.Set.Name`, so a future receive set
  reads "Receive checks" with nothing to rename. Internals stay `Fixer`. Both
  projects build clean, 867 tests pass.
- **Stage 1's host-API prose** routed through `HostApiPhrase` — the helper built
  that morning to give the correction one home, which stage 1 never called.

### Ten tasks closed as already shipped

#228, #113, #142, #120, #127, #145, #119, #202, #205, #229, #109 — every one
still marked pending while the code had shipped, some weeks earlier. Found by
three Fable backlog sweeps. **#109 and #229 need a press and an export on a real
build before they are truly proven** (PRESS THE KEY) — both go in the test
matrix.

### Don

**Don reports no key-map problem.** His build is `4.1.16.1467`, published today
13:06, which contains `RepairSlippedKeyMap` *and* the 2026-08-24 fix for the
shift direction being backwards. The repair runs before `SetValues`, so his file
was corrected before anything was applied. **That is the only real-user
confirmation #209's repair works** — and it means Track E's #209 is
implementation-complete, needing verification rather than build work.

### Cross-surface activity

- **JJFlex-NG:** 63 commits today, 51 unpushed before this seal.
- **rigmeter:** 2 commits today — tokei is dead upstream (no release binaries
  since 2023-03-27), so comment counting went native. Historical snapshots read
  0 comment lines because the scanner landed *today*; that is absence of
  measurement, not absence of comments.
- **Freight Fate:** idle, 16 unpushed. **Civ VI Access:** idle, 45 unpushed.
  Both unchanged; pushing is Noel's call.
- **Worktrees:** no activity. **All 11 Sprint 33 and 6 Sprint 34 worktrees are
  still mounted** — Phase 5 cleanup never ran on either sprint. Two stale agent
  worktrees removed; **eight refused because they hold uncommitted SOURCE**
  (7, 17 and 6 modified files in the three sampled) and were NOT forced.
- **Memory:** 22 entries touched today, 15 after the first seal. New tonight:
  `project_model_tiers_and_delegation.md`. Updated:
  `project_8600_unbox_firmware_trigger.md` (a dummy load is ALWAYS on the bench
  8600's port — asked twice, now recorded).
- **task-register.md regenerated:** 252 tasks, 117 open, 135 closed. It had been
  30+ behind despite a same-day stamp.

### Rigmeter snapshot — end of 2026-08-25

Authored **1,304 files, 334,157 lines**, 2.01M words. Vendor 189 files, 55,743
lines. Combined 389,900. Docs-to-code 0.40. Largest: docs 84,453 · JJFlexWpf
82,373 · Radios 55,952 · main_app 40,362 · tools 18,948.
NAS: `historical/stats/2026-08-25-f64006d7.json`.

### Setup for tomorrow

Finish nothing — the plan is read and concurred. **Spawn twelve tracks, merge,
then run Track F's integration pass against that merge.** Then #260, the
planning move. Eight worktrees still need the ancestor check before forcing.

## END-OF-DAY SEAL — 2026-08-25 — THE DAY THE TONE STOPPED GALLOPING

Session ran 2026-08-24 evening through 2026-08-25 02:40, sealed under the new
date because it crossed midnight. **20 commits on `honest-tx-audio`,
`d450939c` through `98931bac`. +5,252 / -174. Suite 378 → 463.**

Don's build shipped: **4.1.16.1414**, Debug x64, no version bump, on Dropbox
under debug/, and on the NAS under historical/4.1.16.1414/x64-debug/. Both verified by byte
size, not by the script's own report.

### The headline

**#208 and #196 are closed. The galloping tone is gone, confirmed at a real
radio.** Noel: *"The tone comes through perfectly, switches to mic, unkey, key
up with tone, unkey. All perfect."*

The cause was that a synthesized tone has no clock and was borrowing the
microphone's. That handed a computed signal every property of a capture device
it never touched — including the device's true sample rate. A device a fraction
of a percent off nominal produces a CONSTANT rate error, and a constant rate
error against the radio's jitter buffer produces a PERIODIC correction. That is
why it was heard as a metronome at roughly 750 ms rather than as something
ragged.

Built as `TxSampleClock` (elapsed-time accumulator, never a per-call delta),
`TxFramePump`, and `TxSelfClockedSource` (background thread, #14's lesson).
Plus `TxFramePipeline` — the one definition of inject/condition/meter/encode/
send, shared by both producers, because with two producers the promise that
"the tone rides the identical path a voice does" stops being checkable prose
and has to become a type.

The gate Noel ratified: **outer is unkey and stops everything regardless of
source; inner selects the producer and asks Idle, not Engaged.** `Idle` is new
on `ITxInputSource` and is deliberately NOT the negation of `Engaged` — the gap
is the ten milliseconds after a release while the source still ramps down.

### The theme, again, and it caught me too

Instruments answering a question nobody asked. Six times:

- The **progress voice I shipped at 18:40 fell silent one second into a
  six-second wait.** Stop was in `DiscoveringRadiosWindow`'s constructor, and
  that constructor is followed immediately by the 5.6 seconds it was meant to
  cover. Constructed is not announced. Zero repeats fired — the repeat being
  the entire reason it exists.
- The **conditioning advice would have been wrong for Don.** Gate, RNNoise and
  spectral subtraction all default OFF, and he arrives with a settings file
  that predates all three. Caught by Noel knowing his tester, not by a test.
- **`ExplainSplit` compared the tones as a bloc before checking whether the two
  tone probes agreed with each other** — a confident answer about the wrong
  comparison. Caught by its own test.
- The **evidence block reorder passed all 448 tests** because nothing guarded
  the order. Now seven tests, mutation-verified four ways.
- The **device enumeration logged everything except the sample rate**, which is
  the number that decides three user-visible behaviours.
- **I reported the NAS unreachable when it was fine.** `Test-Path` returned
  False because my shell had no SMB session; the archive had already succeeded.
  A negative from an instrument I never gave a positive control.

### Also shipped

- **#209 key-map repair verified end-to-end** on the real damaged config.
- **Access keys** in AudioDevicesDialog — seven existed, all on buttons, none
  reaching a device list or the audio system. Alt+A/P/I/Q/D/T now do.
- **Focus lands on the Audio system combo**, which governs both lists.
- **Evidence block reordered (#217)**: operator's SmartSDR claim first, radio
  identity, readings, then our interpretation LAST and labelled as ours.
- **`SmartSdrCrossCheck`** — four states, and the third routes the operator
  AWAY from Flex when it works in SmartSDR, because then the bug is ours.
- **`TxDifferential` / `TxToneLadder` / `TxProbeSet`** — the measuring half of
  #218, fully tested. The UI is not built; the hand-driven procedure is in
  Don's NOTES.
- **PTT JAWS detector (#216)** — detection only, no behaviour change.

### Cross-surface

- JJFlex `honest-tx-audio` only. 18 sprint33/34 worktrees untouched today.
- **Freight Fate**: `feat/career-1.9`, 1 dirty, **16 unpushed**, none today.
  Its JAWS input fix (`e1a656a5`) is what produced SilkTune's redesign.
- **Civ VI Access**: `main`, 2 dirty, **45 unpushed**, none today. Both push
  counts unchanged since 2026-08-01 and both are Noel's call.
- Memory: 9 files written or modified.
- **GAP FOUND: the last AAR is 2026-08-22.** 08-23 and 08-24 appear unsealed.

### Seal mechanics — recorded because two of them were wrong

Everything below ran AFTER this entry was first drafted, so the entry is
amended rather than rewritten.

- **The blocked-scripts diagnosis in `SEAL-IN-PROGRESS.md` was wrong.** It said
  PowerShell execution policy. The real fault: Windows PowerShell 5.1, invoked
  through the Bash sandbox, could not load `Microsoft.PowerShell.Security` at
  all. Run through **pwsh 7 with the call operator** and every script works with
  no policy override. Fourth instance of the day's theme, and I committed it
  while cleaning up the third.
- **NAS given a positive control before being believed this time.** A local path
  known to exist returned True first; only then were the NAS results trusted.
- Backups, all verified from their own output rather than an exit code: memory
  **10 of 10 projects**; Claude state **344.1 MB zip from 935 MB staged**;
  AppData config **73 files**; private docs run **twice**, the second at 129
  files so it captures today's AAR. Dev mirror running at seal time.
- Nightly published to Dropbox TOP LEVEL: `JJFlex_4.1.16.1414_x64_nightly.zip`,
  replacing 4.1.16.861. Byte-verified identical across Dropbox top level,
  Dropbox `debug\`, and NAS — 88,411,040 and 6,039.
- Rigmeter snapshot on NAS as `2026-08-25-98931bac.json`. Totals: 1,253 authored
  files / 316,146 lines, 189 vendor files / 55,743 lines.
- Task register regenerated: **216 tasks, 93 open, 123 closed.**
- **Memory drift check found a real one and it was fixed.**
  `project_jim_era_logger_code_slated_for_replacement` still called
  `Radios/AuthForm.cs` an `[Obsolete]`-marked fallback. It was deleted in
  `ba6b2e2b`; CLAUDE.md carried the same wrong claim until 2026-08-21 and was
  corrected then, the memory entry was not. Now corrected, keeping the shape of
  the error, because "legacy, still present" is exactly the description that
  outlives the file. Count is 24 flagged entries against 15 last seal — most of
  the multi-hit ones name estates this machine does not hold.

### CLAUDE.md drift — two items, flagged not applied

1. **Claude-state backup size is stale.** CLAUDE.md says "expect ~180 MB
   compressed from ~415 MB raw." Actual: **344.1 MB from 935 MB**. The tree has
   roughly doubled; a future session could read a correct result as anomalous.
2. **This file's own header said `honest-tx-audio` was 19 commits ahead of
   `main`.** It is **610** — corrected in this commit. Same description-drift
   class the header itself warns about, three lines below the wrong number.

### Setup for tomorrow

1. **Don runs the build.** His machine is the ONLY thing that can answer #216,
   because he is our only JAWS coverage and Noel has told him to stay on JAWS.
2. **#218's UI** — the two-step flow with the two skip buttons. Engines done.
3. **#215** — the six seconds is `StartLocalDiscovery` into `apiInit` on the UI
   thread. Four startup phases now trace elapsed ms; next launch attributes it.
4. **#220** — Noel writes the SmartSDR keying steps; we do not guess them.
5. **#180 blocks the automated transmit half of #218.** No unattended keying
   until the load is declared.

## END-OF-DAY SEAL — 2026-08-22 — THE DAY A WARNING WORKED AND STILL FAILED

67 commits on `honest-tx-audio`, `cced54c8` through `8c70ac4d`. 139 files,
+9,897 / -3,086. Suite **332 → 351**. Sealed early, under a power outage, with
the ms-02, the radio and the server all going down for battery.

### The shape of the day

The morning shipped #65, the string store: 2,330 keys across six partitions,
2,619 call sites, six agent tracks merged and contained. That was the plan.

Everything after it came from a dummy load arriving, and the theme turned out
to be the same one three times over: **an instrument reporting what it never
measured, and the reporting being indistinguishable from health.**

- The radio's SWR meter read **1.008** while 76 percent of the transmit power
  came back out of an empty ANT1 connector. Two full bench sessions were
  measured through that reassurance before anyone noticed the load — sitting on
  ANT2 — was never getting warm.
- The transmit chain check consulted that meter, so the `high-swr` rule tested
  "above 3" against a number that could not exceed it. Stage 12 read healthy.
  Nothing failed. Nothing warned.
- The meter also publishes **-25** to mean "no reading", mid-transmission.
  `HasReading` is true for it, and -25 is not above 3, so a screaming mismatch
  sorted as a perfect match.
- And the galloping monitor tone, chased since the morning, turned out to be
  playback-queue starvation that **PortAudio structurally cannot report** —
  because *we* supply the silence, not the driver. Every previous check came
  back "no glitches" and was true about the wrong instrument.

### What shipped

**#189, closed.** `SwrFromPower` computes the ratio from forward and reflected
power. Agrees with the radio to three decimals on a good load; reports above 10
where the meter said 1.008. `ReflectedPowerWatts` added beside
`ForwardPowerWatts`, because the raw property is dBm despite its name and that
unit collision already produced one fabricated conclusion today.

**A new `power-coming-back` rule**, firing above 40 percent reflected and naming
a cause rather than a ratio. That threshold is the **first MEASURED one in the
rules file** — 76 percent open versus 0.05 percent loaded, three orders of
magnitude apart — and the file's threshold convention grew a MEASURED marker to
distinguish it from the guesses. An `atu-tuning` fact stands the power rules
down during a tune cycle, because a tuner transmits into a bad match on purpose
and a warning that cries wolf on a routine action is worse than none.

**A live warning during transmit**, in `Radios.TransmitSafety` rather than
inside the WPF controller — deliberately, so a test can drive it with numbers
instead of requiring a real transmitter keyed into a real fault. Verified by
mutation: stubbing the threshold to `return false` fails exactly one test, the
positive control, and nothing else.

### The finding that matters most

**The warning worked and still failed.**

It fired on time. It named the port. The number was right — "80 percent of your
power is coming back on ANT2", against 79.6 measured. The once-per-transmission
latch held. And Noel missed it entirely and had to key a second time, because
key-down had queued 25 words about a test tone and the warning politely waited
its turn.

Correct, unit-tested ten ways, mutation-verified, confirmed present in the
binary — and useless the first time it mattered. **Nothing short of a person
listening would ever have found that.** Fixed twice over: the key-down notice is
now "Transmitting {freq} tone", and the warning speaks at `SpeechIntent.Urgent`,
the flushing tier, so it cuts the preamble off mid-word.

A second flaw was caught the same way, before the bench rather than after. The
warning originally read `if (!rig.DummyLoadMode)`, copied from the dead-carrier
check where skipping is correct. For reflected power it is inverted — a declared
dummy load is where near-zero reflected is MOST expected — so the gate would
have silenced the warning in **precisely the scenario it was written for**. Found
by thinking through how the test would actually run.

### Bench results, ANT1 into the DL2K

The ladder was honest end to end: 5 → 5.10 W, 10 → 9.95, 25 → 24.99, 50 → 48.35,
100 → 98.58. Worst error 3.3 percent, and the **low end is the best part of it**.
That closes one of the two stacked unknowns in #195 — when the PGXL goes in, any
nonlinearity measured will be the amplifier's, not the radio lying about drive.

The load is excellent: 0.03 to 0.06 W reflected regardless of power, SWR 1.04 at
100 W. Total key-down into it was 21.0 s delivering 1.11 kJ — on the order of a
1 K rise for any plausible heatsink mass, which is why it never got warm.

Two accidental validations worth more than the tests that were designed. The
first ladder key-up caught the ramp at 0.086 W forward with 38 percent back —
**over the fraction threshold, and correctly ignored by the 1-watt floor**, which
had been put in on reasoning alone. And the reflected meter turns out to have a
fixed floor near 0.03 W, which is why "percent back" climbs at low power; that
is instrument, not load.

### Gaps found, not closed

- **PATEMP is subscribed and exposed but not recorded** — traced at Verbose and
  absent from the coalesced meter stream, which records seven meters. #192's
  thermal budget specifies "abort on rising PATEMP". Cannot abort on a meter we
  do not record.
- **Output-stream starvations are counted but not timestamped**, so we cannot
  yet tell whether the 20 dropouts cluster during transmit or spread evenly —
  and those point at different causes.
- **FlexLib implements APD fully** (603 lines, live `Radio.APD` instance) and our
  code has never touched it. `APDSamplerPorts` confirms Noel's reading: RX_A and
  RX_B are the sampler paths, fed by the PGXL's own low-level APD A / APD B
  outputs.
- **No drive calibration exists in FlexLib at all.** The amplifier object has no
  gain, drive or target-power concept. That mapping is ours to measure.

### Cross-surface activity

- **JJFlex-NG**: 67 commits, all pushed. Eight branches pushed to origin under
  the outage, including six sprint32 tracks that had **never had a remote**.
  Unpushed count now zero.
- **Freight Fate**: no commits today, 1 dirty file, **16 unpushed** — unchanged,
  still Noel's call.
- **Civ VI Access**: no commits today, 2 dirty, **45 unpushed** — unchanged.
- **rigmeter**: 1 unpushed commit.
- **jjf-data**: clean.
- Memory: 10 project trees snapshotted. AppData config, private docs, session
  transcripts all to NAS.
- Dependency advisory check: **clean**, no NU1902/NU1903.

### Tomorrow

#196 first — timestamp the output starvations, since one capture then answers
whether the gallop clusters during transmit. Then the ATU redesign Noel
specified (on/off only, Ctrl+T context-sensitive, Ctrl+Shift+T always carrier),
#190 detect-antennas, and the read-only APD readout that measures before any
controls get built.

**Don's radio returns Tuesday 2026-08-25.** #179 is the gate.


## END-OF-DAY SEAL — 2026-08-21 — THE DAY THE INSTRUMENTS GOT CHECKED

24 commits on `honest-tx-audio`, `a18617f0` through `dd707a4c`. +22,234 net
lines across 104 files. Suite **249 → 258**. Six tasks closed, seven filed.

### The shape of the day

Yesterday's theme was mechanisms reporting success they had not earned. Today
was the follow-through: almost everything of value came from **checking an
instrument rather than building a feature**, and nearly every check found
something.

Three instruments were corrected, and all three failed the same way — something
*near* the question standing in for the question:

- **Staleness by commit timestamp.** The new runner flagged our own tree stale.
  First guess (compare against HEAD) was wrong: a docs-only commit cannot change
  a binary. Second guess (compare against the last source commit) was *also*
  wrong: build-then-commit is the normal order, and the measured exe was 59
  seconds older than the commit whose source it contained. The real question was
  working-tree mtimes, which also catches what commit times cannot see at all —
  an edit saved and never built.
- **Staleness against the exe alone.** JJ Flexible is an exe plus a dozen
  project DLLs, and MSBuild rebuilds only what changed. Source 12:43:38, exe
  12:43:15, `Radios.dll` 12:43:48 — an exe older than a `Radios/*.cs` edit is
  what a *correct* incremental build looks like. Now compares against the newest
  of our own outputs, identified by matching DLL names to projects so a NuGet
  restore cannot inflate the figure.
- **`intent` on 4 of 32 speech events.** The morning triage argued that
  `intent`/`interrupt` convert I3 from an ear judgement into a field lookup, and
  the case for automating the whole Ctrl+F1 block rested on it. Measured against
  a live connect transcript, the recorder omitted the field whenever a call site
  passed nothing. The field was in the schema; it was not in the data. Now
  always emitted, with an explicit JSON null.

### The firewall, and a conclusion it invented

Two Windows Firewall prompts appeared after the agents ran. Windows blocks
traffic **while a prompt is pending**, not only if denied — so the #128 agent's
UDP discovery hit a muzzled socket, returned empty, and it reported all four
radios offline with the 8600 powered down. The 8600 answered ping with 0% loss
the whole time.

Same family as everything else: an empty result from an instrument that was
quietly disconnected, indistinguishable from a true negative. The fix is the
same too — a sweep that finds nothing must first prove it can find something.

Re-run with standing Allow rules, the same binary found the 8600 immediately and
completed every deferred check.

### What landed

- **#172, `4681c756`** — `tools/radiocheck`, the build test runner. Three tiers,
  graded from the TRX rather than the exit code, zero discovered tests is BROKEN
  not green, app always spawned `--no-render`, auto-connect preflight refuses to
  spawn when a profile would reach the radio, foreground tier DEFERRED not run.
  Test count is the headline and a drop leaves a scar until it recovers. Both
  failure paths confirmed by deliberate negatives.
- **#128, `9592bac0`** — every operator-facing toggle tones on every road.
  Verified at the live 8600: three PC-audio roads, exactly one tone per
  transition, **zero double-tones across 23 recorded earcons**. The chord road
  played two before the fix — introduced by Track E, the sweep that was meant to
  have solved this. `rfpower` read 0 before, during and after.
- **#174, `c9a4b984`** — all 122 `CommandValues` members carry explicit numbers.
  `KeyDefType.i` is that integer and `KeyDefs.xml` stores it, so a mid-enum
  insertion silently re-points saved bindings. Commit `40307951` (2026-08-18)
  did exactly that: diffing the live file against the same-morning NAS snapshot
  **as a mapping, not as text** showed 22 commands each inheriting the previous
  command's key. No damage only because Noel has zero customisations. Guard
  tests plus a positive control — re-inserting the mistake fails 2 of 9.
- **#149, `dc8420b6`** — the master test list triaged: ~20 AUTO, 12 FOREGROUND,
  6 RADIO, 4 needing Noel's ears. Roughly three quarters run without him.
- **#146** — closed as already built. Noel remembered it was; he was right.

### Three tasks were already done and still marked open

#146, #145 and #147 were all built and never closed. Two task descriptions
(#113, #142) pointed at a file split into a partial. #142 turned out to be free
if #113 is done properly. **Five of fifty-eight entries distorted**, found in
fifteen minutes of checking rather than building — which is the answer to "how
do we stop forgetting things": a backlog audited occasionally stays honest; one
only ever appended to drifts, and the drift makes it feel larger and more
hopeless than it is.

I also asked Noel about four things already settled — three in code, one in this
very conversation. The rule written at midday was *grep before asserting*; it
needs widening to **verify before asking**, because a question costs the person
answering it.

### Decisions Noel made

- **Simple and Rich** for the two earcon sound sets, over Classic/Modern — which
  turned out to collide three ways: tuning mode, hotkey scopes, and the earcon
  set, all operator-facing. The CW picker calls the same concept "Sine". So the
  ruling is a **rename collapsing a triple collision**, not a new build.
- **Duck on warnings only.** A duck on every keyclick would pump constantly.
- **No app-generated notification ever reaches the transmitter** — regulatory,
  not aesthetic: an emission with no callsign is an unidentified transmission
  and it is the operator's licence at risk. Enforce in the type system.
- **But the operator starting a test IS attributable**, so identification is the
  obligation rather than avoidance — and CWX can send the callsign, confirmable
  via `CharSent`. Became #178.
- **Load type drives the test regime**: dummy load (confirmed) = full power; no
  dummy load = valid tests at low power, NOT measure-only; antenna = tests with
  test identification, spaced. Band plan from IARU, kept current.
- **Finish the meter model ASAP**, meters chosen by CATEGORY rather than a flat
  list of a hundred, reusing the device picker's fold-not-filter pattern.
- **Saturday is the string store as a fleet job; Sunday is the bench day.**

### Cross-surface activity

- Main repo only: 24 commits, all `honest-tx-audio`. No sibling repo had
  activity today; `jjf-data` and `jjflexible-connect` idle.
- Eleven Sprint 33 track worktrees still present, all merged and contained.
  Three agent worktrees under `.claude/worktrees/` from today's fleet.
- **Freight Fate: 16 unpushed commits, 1 dirty, none today. Civ VI Access: 45
  unpushed, 2 dirty, none today.** Unchanged from the last seal — still on
  exactly one machine plus the NAS mirror. Pushing is Noel's call.
- 23 memory entries touched; `project_cw_notification_system.md` gained the
  no-transmitted-notifications ruling, `feedback_review_one_item_at_a_time.md`
  gained the AskUserQuestion lesson.
- Backups clean: memory (10 projects), Claude state, private (126 files), dev
  mirror, AppData config twice — once at 19:11 before any installer discussion.
- Dependency check: **no vulnerable packages**. Memory drift: 15 entries with
  one missing path each, the expected steady state.

### Setup for 2026-08-22

**Compact first** — Noel asked for it explicitly before starting.

**Saturday is the string store (#65) as a six-track fleet.** Plan at
`docs/planning/for-noel/2026-08-22-string-store-plan.md`. Two serial steps
first — the five design decisions, then the store shipping with zero strings in
it — both merged before any track starts, because they are the shared contract.
Then six domain tracks. Acceptance per track is a **transcript diff**, not a
listen. Three complementary checks: static (every `Strings.Get` key exists),
runtime (no speech text looks like a key), and the diff (changed text). Each
one's blind spot is another's strength.

**Load arrives 14:00–18:00.** When it lands, **Test 0 only** — two keyings, five
minutes, and it gates everything else. Bench plan at
`docs/planning/for-noel/2026-08-22-dummy-load-bench-plan.md`.

**Sunday is the bench day.** Tests 1 through 7.

**Open and waiting on Noel:**
- Does "no antenna" permit transmitting at all, or is it a refuse-to-key
  interlock? (#180 — safety question, do not guess)
- "Run them in the beacon of probably 10 or something" — cadence, or sub-band?
  (#155)
- #161, the CW notification grammar.

**Worth doing before Tuesday:** #137 (the unpadded amplifier handle) is now a
prerequisite for #180, because a silent negative in amplifier detection is a
safety input. #175 (jjprobe key injection) blocks all twelve FOREGROUND tests.
And #140 contradicts the bench plan on whether the TX compression question is
settled — a control-channel capture during a PC-audio transmit resolves it in a
minute.

### Rigmeter snapshot — end of 2026-08-21

Grand totals: authored 1,212 files / 299,065 lines / 1,777,940 words. Vendor
189 files / 55,743 lines. Combined 1,401 files / 354,808 lines.

Largest projects: JJFlexWpf 78,900 lines (266 files), JJPortaudio 7,861,
JJLogLib 5,807, JJFlexUpdater 2,789, JJLogIO 2,868, JJFlexWpf.Tests 2,646.

Today: 24 commits, 104 unique files, 33,842 insertions, 11,608 deletions,
**+22,234 net**, 206 files in diff. Sole author JJ Flexbot.

Trend, code lines: 2026-08-16 144,070 → 08-17 153,584 → 08-18 155,941 → 08-19
161,931 → 08-20 172,641. NAS snapshot `2026-08-21-dd707a4c.json`.

## END-OF-DAY SEAL — 2026-08-20 — THE DAY EVERYTHING REPORTED SUCCESS

*Sprint 33 (`barefoot-harness-pileup`) planned and executed across ELEVEN tracks.
**NINE merged into `sprint33/track-a`; Tracks D and G did NOT — see the
correction immediately below, found during this seal.** On `sprint33/track-a`:
**75 commits today, 113 files, +19,367/−205** against the `honest-tx-audio` base
at `ff6a80ee`. Build clean on what IS merged, `Radios.Tests` 223 passed / 0
failed. The one real merge conflict was F×K, two files, both additive.
`honest-tx-audio` itself took 15 commits. All eleven track branches are pushed
to origin.*

### CORRECTION, found while sealing: two tracks were never merged

**I stated during the day that all tracks were merged. That was wrong**, and I
had already written it into this entry, the AAR, and the pushed seal commit
before the check caught it. The check that caught it was a `merge-base
--is-ancestor` sweep of every track branch against `track-a` — which is now a
mandatory step, because a clean `git merge` of nine branches tells you nothing
about the two you never ran.

`sprint33/track-d` has **11 commits and 3,085 insertions** absent from track-a,
and `sprint33/track-g` has **4 commits and 442 insertions**. Their *first*
commits are missing too, so these were never merged at all — not merged-then-
advanced.

**This matters more than a normal miss, because Track D holds several of the
findings reported tonight as delivered work:**

- `Radios/ChainChecks/TxChainFacts.cs` (+198) — **the seven ungated facts fix**
- `Radios/MeterInventory.cs` (+59) — the meter-list-is-a-moment work
- `Radios/ChainChecks/DiagnosticFact.cs`, `JJFlexWpf/MeterToneEngine.cs`
- **`Radios.Tests/ChainAnalyzerTests.cs` (+124) and
  `Radios.Tests/ForwardPowerUnitsTests.cs` (+107)** — so **the "223 passed"
  figure never included these two files**. They have never run.
- `tools/TxFactAudit/` — an entire new tool, ~2,400 lines across five files
- Commits settling #139 and the nickname-limit findings

Track G's absent work: `FlexLib_API/FlexLib/Radio.cs` (+42),
`TXRemoteAudioStream.cs` (+18), `Radios/FlexBase.cs` (+66), `MIGRATION.md`,
and the upstream TX-compression report.

**Nothing is lost — all eleven branches were pushed to origin during the seal.**
No merge was attempted tonight: 3,500 lines across two tracks, one of which
touches vendored FlexLib, is not a thing to start at the end of a day.

**This is the day's own theme landing on me.** I reported a merge as complete
without verifying containment, which is exactly the ack-is-not-a-measurement
defect catalogued below. Nine successful merges reported success for the whole
operation.

**Theme: silent success — the failure class where a thing reports it worked and
did not.** This was the sprint's stated theme and it kept turning up unbidden,
including three times in my own work during the seal. It is not a bug type, it
is a *reporting* type, and it defeats every check that trusts a return value.

### The catalogue, because the pattern is the finding

- `dotnet test --no-build` exits **0** with nothing to test.
- `stream create` has **no reply handler**, so the radio's answer is discarded.
- A restore path compared **old against old** and passed.
- A meter published its **initialiser as a measurement**.
- `build-help.bat` **silently fell back** to a worse converter when pandoc was absent.
- **#139 CONFIRMED:** `HWALC` returned **7,345 readings of exactly 0.0** across a
  full transmission, against thresholds of 0.5 and 0.8. A meter that never once
  reported a measurement scored as perfect health.
- The analyzer's **seven ungated facts** — the headline. Forward power
  initialised to **−150 dBm**, below the meter's declared floor of 0.0, produced
  a confident *"almost no power is leaving it"*. SWR initialised to **0**, below
  its floor of 1.0, produced a false all-clear.
- **And the radio itself** (evening, #164): `transmit set rfpower=12` returned
  `R|0|` — accepted — and the value never left 0. Sampled every 250 ms for three
  seconds. Not reverted; never applied.

### What the radio taught us

- **The meter list is a property of the moment.** 11 meters with no station
  client, 102 with one. A harness that enumerates before registering sees a
  different radio than the operator does.
- **Every transmit-chain meter appears four times, one per slice, byte-identical
  —** and both of our lookups are first-match.
- **The radio sends no status delta to the client that made the change.** It
  broadcasts to every *other* client. A single-connection harness structurally
  cannot verify its own writes. This is why Tier 3 is an **observer composed
  with Tier 2**, never a standalone driver.

### #140 falsified, and it was mine to get wrong

I had recorded #140 as *"confirmed root cause"* of the honest-tx-audio saga —
the TX stream created with no compression parameter. **Track G falsified it using
evidence already in the repo**: diag 710 got `compression=OPUS`, shipping
SmartSDR sends the identical bare command, and the saga was resolved 2026-08-11
because `MicData` is `COD-/MIC` and blind to PC audio. I had written the brief
from a stale research-queue paragraph without re-reading the resolution.

### The approval pass — seven items, one at a time

Five produced changes, committed as `f9e24cd9`. Disconnect prompt and menu
confirm reworded (the shared-state sentence CUT from the disconnect — Noel:
*"we're saying things over and over. I think they'd probably get it"*). The
slice census now **speaks** instead of existing only in Morse behind a
CW setting that is off by default, and both slice messages open with **SL** so
the numbers arrive with a subject. Remove-dialog body announces "read only"
(a labelled workaround — the honest AutomationPeer fix is ~45 instances across
24 files), and the confirm button's accessible name tracks the selected scope
while the visible label stays "Remove".

Item 6 (`no-power-out` threshold) resolved as **change nothing** → #163.
Item 7 turned out to be **the wrong question** → #158 rewritten.

### The evening probe, and why the control mattered

Noel: *"Why not just try to set the power to like 0.3 or 12.3 something like
that see if it sticks."* Three raw-TCP probes. The first two would have let me
report *"Flex rejects decimals"* — **fabricated**, because the integer control
also failed to stick. The control is the only reason we know the probe was
invalid rather than the answer being no. Filed as #163 and #164.

Established regardless: main `rfpower` is **int** both directions in FlexLib,
and a fractional reading from the radio would hit `int.TryParse`, fail, `continue`,
and **silently keep the stale value** with the only trace going to
`Debug.WriteLine`. Transverter drive is a different command entirely —
`xvtr set N max_power=%.2f`, fractional dBm, −10.00 to +15.00. The 8600's
measured 0.036 W floor is **15.56 dBm**, essentially the top of that range: the
radio's minimum power output *is* the transverter drive spec.

### Cross-surface activity

- **`honest-tx-audio`** — 15 commits. Dirty at seal: `docs/help/build-help.bat`,
  plus the untracked consolidated report and `for-noel/html/`.
- **All eleven sprint33 worktrees committed today** — a:75, b:23, c:19, d:29,
  e:14, f:20, g:19, h:21, i:18, j:19, k:21. All clean at seal.
- **Memory** — 15 entries touched, 239 files total. Two originated in **other
  sessions**: `project_jjflexible_connect` (2c733a0a) and
  `project_waterfall_signature_feature` (a6e8d516). Found and fixed **two literal
  formfeed bytes** in `feedback_deliver_to_reachable_surfaces.md` where
  `docs\planning\for-noel` had been eaten by `\f` — a future session pasting that
  command would have hit a path that does not exist. `MEMORY.md` 9,955 bytes,
  under the 12KB threshold.
- **Other `C:\dev` repos — no commits anywhere today.** Standing unpushed work,
  which is **Noel's call, not the sealing session's**: Civ VI Access 45 unpushed
  + 2 dirty, Freight Fate 16 unpushed + 1 dirty, every `ff-*` worktree 16
  unpushed, rigmeter 1 unpushed, OniAccess 205 dirty (uncommitted).
- **Planning docs touched** — `active/elmer-meter-pileup.md` (08:59),
  `for-noel/2026-08-19-amplifier-bench-session.md` (09:12),
  `active/barefoot-harness-pileup.md` (13:57), consolidated report (17:47).
- **for-noel round trip** — all **24** docs converted to HTML with pandoc 3.10.2.
  Noel: *"They'll get read faster and I can open up the source if I want to
  comment."* `build-help.bat` now **exits 1** on missing pandoc instead of
  silently degrading; `/fallback` is opt-in and prints three warnings.
- **External** — NAS backups all run tonight. **No Dropbox publish** (no new
  debug build produced today). Dependency advisory check: **28 projects, zero
  NU1902/NU1903** — the 2026-08-17 SharpCompress advisory is resolved.

### Two mistakes of mine worth keeping

**I published the consolidated report as an Artifact** — *"Wait the artifact I
can't read"* — and narrated palette and typefaces to a blind user. Memory had
every fact needed to prevent it; a tool's generic framing outranked a specific
known fact about the person. Captured in
`feedback_deliver_to_reachable_surfaces.md`, and verified tonight to be linked
from `index_dev_practices.md` rather than orphaned.

**Also:** attributed #59's stray FM slice to the active slice. Noel: *"No, FM was
slice D and A was active."* The real gap — that nothing announces the slices you
are **not** on — is #160.

### Rigmeter snapshot — end of 2026-08-20

*Branch-scope caveat: measured on `honest-tx-audio` at `ff6a80ee`, which does
**not** include the Sprint 33 merge. The sprint's +19,367 lines sit on
`sprint33/track-a` and are not in these totals.*

- **Authored:** 1,094 files, 264,827 lines, 1,548,460 words, 13,234,317 chars
- **Vendor:** 189 files, 55,683 lines
- **Combined:** 1,283 files, 320,510 lines
- Largest authored projects: `JJFlexWpf` 74,953 lines / 259 files, `docs` 69,597
  lines / 301 files, `Radios` 41,065 lines / 101 files, `main_app` 38,253 lines
- By category, authored: code 172,641 · docs 71,996 · text_data 12,713 · build 7,477
- Languages, authored: C# 140,904 (81.6%), VB 21,445 (12.4%), XAML 7,545 (4.4%),
  Python 2,747 (1.6%)
- **Today, `honest-tx-audio` only:** 15 commits, 12 unique files, +8,446/−1,209,
  net +7,237
- **Today, `sprint33/track-a`:** 75 commits, 113 files, +19,367/−205
- NAS snapshot: `historical\stats\2026-08-20-ff6a80ee.json`

### Setup for tomorrow

1. **FIRST: merge `sprint33/track-d` and `sprint33/track-g` into
   `sprint33/track-a`.** They were never merged (see the correction above).
   Track D is 3,085 insertions including the ungated-facts fix and two test
   files that have never run; Track G is 442 insertions touching vendored
   FlexLib, so re-check the TLS wrapper per `MIGRATION.md` after it lands.
   Build after each merge — a clean merge is not evidence the result compiles —
   and re-run `Radios.Tests`, which should climb above 223 once D's two test
   files are present.
2. **THEN decide whether `sprint33/track-a` merges to `honest-tx-audio`.** Not
   before D and G are in, or the branch ships incomplete.
3. **Re-run the containment sweep after any multi-track merge** —
   `git merge-base --is-ancestor <track> HEAD` for every track. That is what
   caught tonight's gap and nothing else would have.
2. **CW vocabulary as a grammar (#161)** before it grows further, and the
   **keyed dictionary per channel (#162)** — speech, CW, braille, haptics. Noel
   ratified the shape: subject before value, every channel; braille may be
   contracted or uncontracted so we cannot know how much fits; flashed messages
   persist as long as the display is configured to.
3. **#158** — `?` reserved at every layer speaking what is valid there, `H`
   opening the Command Finder scoped, search scope following position, and the
   hard requirement that a scoped search **name its scope and widen on zero
   results** rather than reporting an empty list.
4. **`Ctrl+J, E` has never been pressed on a real build.** Track F's CW repeat.
   Compiling is not verification.
5. **`JJFlexWpf.Tests` still blocked by #159** (ExportDialog sets DialogResult
   from its Loaded handler and took the whole test host down).
6. **Help pages not yet rebuilt with pandoc** — needs a fresh terminal so
   `build-help.bat` sees it on PATH.
7. **When the dummy load arrives**, measure the genuine dead-key floor and pin
   the real number in `tx-chain-rules.txt`. Every threshold in stage 12 is a
   guess until then, and the file's own BENCH comment says so.

---

## END-OF-DAY SEAL — 2026-08-19 — THE DAY EVERY GUARD WAS CORRECT AND EVERY OUTCOME WAS WRONG

*63 commits, 100 files, +14,230/−4,212 on `honest-tx-audio`, all pushed. Working
tree clean at `d2e36155`. Sprint 32 planned and LAUNCHED — four background agents
in flight at seal time on branches `sprint32/track-{a,e,g,h}`, each carrying one
instructions commit and working from there.*

**Theme: correct-by-convention code producing wrong outcomes, found by ear.**
Five defects were diagnosed tonight and not one of them was a mistake in the
usual sense. Every mechanism was textbook, reviewed, and defensible in isolation.
They were wrong about the situation they were in, which is a class of defect that
compiles, reviews clean, and is invisible to static reading — I predicted the
opposite behaviour from source on two of them and Noel's ears were right both
times.

### The morning: a warning earcon, and the memory index split in half

Task #111 shipped: a 750 ms 800 Hz tone with two lower harmonics, synthesised
rather than shipped as a WAV, on Noel's spec. It closed on his ears against live
band noise — *"the warning alarm I could definitely hear"* — at volume 0.30 while
`BandBoundaryBeep` at 0.6 needs enhancing. That single comparison established the
earcon audibility hierarchy: movement beats duration beats panning beats
harmonics beats amplitude, and amplitude alone is useless for short sounds.

`MEMORY.md` went from 18,557 to 9,955 bytes, 219 links to 198, split into eight
topic indexes plus a closed-history index. The triage line: *topic-triggered
knowledge can move one hop; reflex-triggered rules cannot.*

### The afternoon: a live testing session that produced 24 tasks

Tasks #112–#135. Noel drove the app while I read code. Highlights that became
sprint work: the Earcon Explorer reaches 18 of 45 sounds; the meters panel builds
slot UI once at construction and never resyncs (#129, confirmed break); the meter
Test button starts a tone that cannot stop because its stop condition is gated on
meters being disabled and the only way in enables them (#131); the Audio Workshop
is two-thirds read-only (#121, *"audio workshop has no audio, it's all read only
edits lol"*).

### The evening: Sprint 32, and five defects from listening

**Sprint 32 — `docs/planning/active/elmer-meter-pileup.md`.** Seven tracks, no
Track F on purpose (three prior things in this project carry that name). The
analyzer turned out far better prepared than feared: `MIGRATION.md` already held
the exact reviewed FlexLib `GetMeters()` patch, deferred in August with a note
saying to find it rather than rediscover it. The narrowing to eight meters
happens in **our** code, not FlexLib's — `Meter.DataReady` carries the meter
itself and `FlexBase` throws the identity away, after which the same eight
literals are re-declared three times down the stack.

**The five defects, all correct-guard failures:**

- **#132, the remove-radio dialog.** `TabNavigation="Once"` gives the radio group
  one tab stop, so Tab never visits the destructive option at all — an operator
  who tabs does not find it hard to select, they never encounter it, and
  confirming commits the pre-checked default. Textbook-correct WPF. His settings
  were never deleted and the spoken receipt was accurate.
- **#117, slice persistence.** Slice create and delete always worked. The radio
  restores its layout from its global profile; the persistence step exists, is
  fully wired, and Noel could not find it. Underneath, the Profiles dialog wires
  Select/Save/Delete for real while Add and Update speak *"not yet available"*
  only after you have navigated to them and pressed.
- **#58, the CW connect storm.** The `ActiveSlice` guard shipped at 11:37 and was
  in the build he tested at 21:12. It suppressed nothing. Static reading of
  `_slices.Add` plus `ActiveSlice` predicts one announcement where he heard four —
  **still unexplained, deliberately left unexplained rather than guessed at.**
  Superseded anyway: Noel specified a census `<used>/<total>` on connect and
  `SL <letter> <mode>` on change, which replaces filtering with summarising.
- **The exit farewell, disconnected.** `EarconCwOutput.PlayElementsAsync`
  completes on a *computed* duration (`totalMs + 50`), never observed drain, so
  `Wait(5000)` is satisfied early and `Dispose()` kills the tail. The final dit
  goes. **Raising the timeout cannot fix this** — the window is already generous.
- **The exit farewell, connected.** Worse, and the double-fire guard is why. The
  disconnect path fires SK with `_ =`, discarding the task, then sets the flag
  that makes the shutdown handler skip its own wait. **The wait lived only in the
  path the guard suppresses.** Result: "dah dah", the first two elements of a
  two-second string.

### Cross-surface activity

- **Memory:** 25 files touched today across sessions, including the eight new
  topic indexes, the additive-synthesis pattern, the warning-earcon family, the
  grep-before-asserting rule, and the approval-is-not-a-build-order rule. An
  earlier session resolved and archived `project_as_retry_pathway_regression`
  (Noel: the AS storm stopped once tokens were stored — closed by authentication
  work nobody had connected to it).
- **Worktrees:** four new (`jjflex-32a/e/g/h`). **Nine stale worktrees from
  Sprints 30 and 31 are still on disk** and should be removed — flagged, not
  deleted, pending Noel's word.
- **Other repos:** no sibling repo saw commits today. **Freight Fate sits on 16
  unpushed commits** (branch `feat/career-1.9`, 1 dirty) and **Civ VI Access on
  45** (branch `main`, 2 dirty). Unchanged from the 2026-08-01 finding; pushing is
  Noel's call because both have outside contributors. NAS mirror covers durability.
- **Dependency advisories:** clean. All 20 projects report no vulnerable packages.
  The SharpCompress advisory that motivated adding this step is gone.
- **Bench/hardware decisions:** Palstar DL-2000 chosen over the 1500 (400 W
  continuous, 2 kW for a minute; SO-239, 0–30 MHz). TGXL not yet ordered. 4O3A
  confirmed there is no SDK — FlexLib is the whole contract.
- **Connect:** the relay decision reversed. DERP self-hosted, relay free to
  everyone, funded by Plus and donations, with the guard that Plus must never
  gate anything needed to connect at all. Direct and relay paths attempt in
  parallel, never relay-first.

### Setup for tomorrow

**Merge day.** Four agents were still running when this was written, so their
results are not in it — read their completion reports first.

Execution: A blocks B, C and D. **When Track A reports Phase 1 committed**
(FlexLib patch, identity-preserving subscription, `MeterInventory` with change
notification, and the `AudioWorkshopDialog` partial-file split), create worktrees
`jjflex-32b/c/d` off `sprint32/track-a` and launch those three. Track E is
blocked only on A4 and was told to start on `EarconPlayer` meanwhile — **tell it
when A4 lands.**

Merge order: **B, then D, then C, then E, then H, then G.** G last because it
restructures the container A, C and E are all adding tabs to. **Build after every
merge** — Sprint 30 merged with zero textual conflict and still broke.

Still owed by Noel, none of it blocking: the laptop orphan test (#21), and the CW
storm count on his next connect (trace says four, he reported five).

Not done tonight and deliberately so: **no Dropbox publish.** Distribution is an
explicit act and he did not ask. Build 4.1.16.1135 is on the NAS from 18:38 if a
nightly is wanted.

### Rigmeter snapshot — end of 2026-08-19

Taken at `d2e36155`. Sparklines omitted deliberately — they are ASCII art and
this file gets read with a screen reader.

**Grand totals.** Authored: 1,062 files, 252,588 lines, 1,476,540 words.
Vendor: 189 files, 55,667 lines. Combined: 1,251 files, 308,255 lines,
1,632,220 words, 14.6 million characters. So roughly **82 percent of the line
count is ours**, which is the number that matters — the vendor share stopped
growing when FlexLib settled at 4.2.20.

**Largest projects by line count.** JJFlexWpf 69,186 lines across 240 files;
Radios 36,330 across 92; JJFlexUpdater 2,789; JJPortaudio 6,656; JJLogLib
5,807; Radios.Tests 3,318.

**Today.** 63 commits, 81 unique files, 12,255 insertions, 4,243 deletions, net
**+8,012 lines**, 98 files in the diff. Sole author JJ Flexbot. Note this counts
`honest-tx-audio` only — the four Sprint 32 track branches carry one commit each
at seal time and their work lands tomorrow, so tomorrow's figure will include
work that was already in flight tonight.

**Trend across snapshots.** Code lines have climbed steadily from 64,565 on
2026-02-08 to 155,941 on 2026-08-18 — the 2026-01-29 reading of 230,429 code and
967,495 doc lines is the pre-cleanup baseline before the legacy radio support and
old FlexLib versions were removed, so it is not comparable. Docs have grown from
4,470 to 66,586 over the same span, which is the planning-and-memory discipline
showing up as measurable output rather than as overhead.

**Caveat on scope:** these are JJFlex-NG only. Freight Fate and Civ VI Access
were idle today but hold 16 and 45 unpushed commits respectively.

**Tokei is still missing on this machine** — rigmeter warned it could not resolve
a download URL, so comment lines read as 0 across every snapshot. Cosmetic for
now; worth fixing if comment density ever becomes a question worth asking.

## END-OF-DAY SEAL — 2026-08-18 — THE DAY SPEECH GOT AN INTENT, AND THE WINDOW GOT THE LAST WORD

*26 commits, 41 files, +3,184/−210 (net +2,974) on `honest-tx-audio`, all
pushed. Sprint 30 planned, audited, and launched: five background agents in
flight at seal time. Working tree clean at `5429b2d3`.*

**Theme: we stopped asking how loudly to say something and started asking
where the user is standing when we say it.** Every hard bug today came from
the same misconception — that an utterance belongs to the code that produces
it. It does not. It belongs to the window that has focus when it arrives.

### The mechanism: SpeechIntent, and the coalescer that took four tries

The bool `interrupt` became a four-value intent — `Interrupt`, `Queue`,
`Latest`, `Urgent` — behind a single `Emit` funnel so nothing can bypass
suppression or history. Alongside it, a `SpeechTier` (`None`,
`ScreenReader`, `UiaNotifications`, `Synthesiser`) and a Prism backend
selector that can upgrade to UIA at runtime.

The `Latest` coalescer was rebuilt four times. Throttle produced stutter. A
hold ceiling chopped its own speech. Pure debounce produced clicks. What
finally worked was **lead-then-settle** — speak the first value immediately,
coalesce the rest, restart the timer — which is the shape tuning already had
before any of this existed. Noel said so plainly: *"tuning didn't have a
coalescer, but how we did tuning actually worked."* The design was in the
codebase the whole time.

**And the clicks were never our speech.** The root cause was NVDA reacting to
our own UIA renames during value sweeps: the `ValueFieldControl.Value` setter
does not speak, so I cleared it — and stopped one line short of noticing it
*renames*, which makes NVDA speak. The fix is one line:
`if (IsKeyboardFocusWithin) UpdateVisual(); else UpdateDisplay();`.
Investigating whether a code path speaks is not the same as investigating
whether the user hears something.

### The finding that reframes the backlog: queues do not survive windows

A screen reader **flushes its speech queue on any window change**. The
disconnect announcement was tried as Interrupt, then Queue, then Interrupt
again; every time the operator heard the new window's title and nothing else.
The working pattern is to hand the utterance to the **arriving** window —
`PendingDisconnectLead` plus a `lead` parameter folded into
`DiscoveringRadiosWindow`'s `Title`.

This invalidates part of the 429-site speech survey. The ~44 connect-cluster
QUEUE conversions were classified without knowing the rule, and the connect
sequence is nothing but window changes — so those verdicts are evidence of
nothing. Task #93 now carries the re-survey, deliberately deferred until
Rescue-Centre Home lands, because that work changes which window boundaries
exist at all. Captured as `memory/project_speech_flushes_on_window_change.md`.

### The change that achieved nothing, and how we found out

Seventeen long explanations were moved out of `AutomationProperties.Name`
into `HelpText` to stop them being recited on every focus change. **NVDA reads
`HelpText` as the control's description on focus.** Same words, same moment,
same cost, different slot. Ctrl+F1 was wired to read them and appeared to
work, which disguised it completely — I reported it working on trace evidence
that only proved the handler ran.

Noel found it by tabbing onto the control. Task #91 now owns the real fix (a
custom attached property UIA never surfaces) and blocks the entire help track.
Captured as `memory/project_helptext_announced_on_focus.md`.

### Also landed today

- **Startup and shutdown became coherent.** A verbosity-laddered greeting, a
  settling `DiscoveringRadiosWindow` before the picker (Noel: *"discovering
  radios is perfect"*), a foreground grab moved to `OnContentRendered` because
  `Loaded` fires before the window is visible, and an exit that says goodbye
  and lets CW finish.
- **End-stop earcons.** A tone at the top and bottom of a value sweep, always
  sounded, repeating every 500 ms while held, with the words deferred until
  release. Noel's design, and it works: *"the tones do repeat every 500 ms,
  works great."*
- **13 UIA-duplicate speech sites deleted, 27 labels and 2 headings made
  decorative** — the app had been fighting the screen reader for the same words.
- **A double `LocalRadios()` broke connect** and presented as a hang 56 seconds
  later in untouched code. Only the trace's `apiInit:True` adjacency showed it.
- **Version stamping made universal** — the About page had been reporting
  4.1.16.0 regardless.

### Sprint 30 — planned, audited, launched

The day ended in planning because Noel asked for it: *"we should really do
longer coding sessions mainly so that we can feel like we accomplished some
things."* Fix-one-find-two was not converging.

**The audit is the part worth remembering.** All 95 tasks were checked against
the code at `972e1438`: **fourteen marked pending were already done**, eight
were half done with a precise remainder, three had descriptions that would
actively mislead. It deleted an entire planned track — Track C's five items
turned out to be four shipped and one that belonged elsewhere. The drift is
concentrated exactly where work has been heaviest, which is the argument for
auditing before planning rather than after.

Five background agents launched at seal time on `sprint30/track-{a,b,d,e,g}`
in worktrees `../jjflex-30{a,b,d,e,g}`:

- **A — Rescue Centre** (opus): limited offline Home, licence gating,
  registration warning, #85, #79, and #90's real remainder
- **B — Clean Signal** (fable): #12, #29, #17, plus the #44/#94 mic-profile
  design pass, fenced out of `RadioConfig.cs`
- **D — Front Door Diagnostics** (opus): the diagnostic-log surface, #78, #92,
  the fictional `_isTracing`, the duplicate version assembler
- **E — Help** (fable): #91 first and blocking, then coverage, #73, #39+#43, #55
- **G — Rigmeter** (sonnet): #41's `-w -C` blame fix, #42 extraction

Merge order G → B → A → D → E, each followed by a clean build and a
symbol-presence check. **Track F (The Operator's Ear) is deliberately not
spawned** — it is the sprint's only PERCEIVABLE track and runs live with
Noel's ear on the integrated result.

### Cross-surface activity

- **JJFlex-NG (`honest-tx-audio`):** 26 commits, all pushed. Plan, audit and
  speech survey filed to `docs/planning/agile/sprint30-*`.
- **Five new worktrees**, instructions committed and branches pushed to origin.
- **Memory:** two new entries (`project_speech_flushes_on_window_change`,
  `project_helptext_announced_on_focus`) plus
  `project_connect_nat_traversal_design` written earlier in the day. MEMORY.md
  compacted and **13 previously-unindexed memory files given pointers** — they
  had been unreachable from the index.
- **Repo hygiene:** cleanup completed earlier — 12 worktrees down to 1 (now 6
  with the sprint), 56 branches down to 6.
- **External:** Margaret Gaffney's 6300 exercised the SmartLink hole punch for
  the first time; our half is provably correct, her far end never opened.
  Recorded in `memory/project_connect_nat_traversal_design.md`, which is also
  where the Connect architecture answer landed — a Connect client on the
  radio's own LAN removes the NAT problem rather than working around it.
- **Freight Fate and Civ VI Access: no commits today.** Both still carry
  unpushed work (16 and 45 commits respectively) on exactly one machine. NAS
  mirroring covers durability; pushing is Noel's call.
- **`jjf-data`, `jjflexible-connect`, `prism`:** clean, no activity.

### Seal housekeeping

- **Dropbox publish deliberately SKIPPED.** Noel's standing instruction:
  *"Don't create a build for Don yet, we need to at least test meters and
  connect."* Neither channel was written.
- **Dependency vulnerability check: clean** across all 28 projects. The
  SharpCompress advisory that prompted this step is gone.
- **Backups:** memory (10 projects), private docs, and Claude state all to NAS.
  **The `C:\dev` mirror was deferred** — five agents are actively writing to
  `C:\dev\jjflex-30*`, so a mirror tonight would capture a torn snapshot and
  contend for I/O with the fleet. All fleet work is pushed to origin per
  commit, so nothing is at risk. Run it tomorrow after the merge train.
- **MEMORY.md is 18.3 KB**, above the 16 KB seal target and below the 19.5 KB
  warning line. It is now ~84 bytes per link across 217 links, so trimming has
  hit its floor — the next reduction has to come from **merging sibling memory
  files**, which is a consolidation job, not a seal-time trim.
- **Two orphan directories** left from the worktree cleanup: `C:\dev\jjflex-base`
  (a full tree, no `.git`) and `C:\dev\jjflex-bug-bundle` (empty). Not deleted
  — deletion is irreversible and it is Noel's call.
- **Small defect noticed:** rigmeter offers to download tokei and then fails to
  resolve a URL, on every invocation. Harmless, noisy, worth a line to Track G.

### Rigmeter snapshot — end of 2026-08-18

Grand totals, authored: 1,023 files, 242,235 lines, 1,398,110 words,
12,071,417 chars. Vendor: 189 files, 55,667 lines. Combined: 1,212 files,
297,902 lines.

Per-project, the large ones: JJFlexWpf 64,195 lines across 230 files; docs
64,370 lines across 279 files; main_app 36,999 across 174; Radios 34,555
across 88; tools 8,188 across 42; JJPortaudio 6,400 across 16; JJLogLib 5,807
across 22. Vendor: FlexLib_API 50,575 lines across 134 files, PortAudioSharp
3,966 across 36, P-Opus-master 1,126 across 19.

Per-category, authored: code 155,941 lines across 567 files; docs 66,586 lines
across 272 files; text_data 12,365 across 105; build 7,343 across 79.

Language split of authored code: C# 122,997 lines (78.9%), VB 20,609 (13.2%),
XAML 6,572 (4.2%), Python 5,763 (3.7%).

Today's git activity: 26 commits, 41 unique files, +3,184/−210, net +2,974,
all by JJ Flexbot. Note the figure understates the day — the sprint's five
agents began work after this snapshot, on branches not yet merged.

JSON snapshot written to
`\\nas.macaw-jazz.ts.net\jjflex\historical\stats\2026-08-18-5429b2d3.json`.

### CLAUDE.md drift — flagged, not edited

Four stale spots surfaced today. Per the seal procedure these are flagged
rather than corrected unilaterally, and the file's own history of being wrong
four times argues for a deliberate pass rather than a late-night patch.

- **Step 4a invokes rigmeter as `tools/rigmeter/rigmeter.py`.** Track G deletes
  that path. The seal runs every dev day, so this one breaks a daily ritual the
  moment G merges — G is delivering exact replacement text in its report.
- **Phase 2 says "Track A stays in main repo: `C:\dev\JJFlex-NG`".** That
  predates the background-agent launcher. When the orchestrator *is* the main
  repo's session, leaving A there puts an agent and the orchestrator in the
  same tree — the collision worktrees exist to prevent. Every track got a
  worktree tonight.
- **The trace-file section points at `TraceAdmin.vb` for Help → Tracing.** The
  menu actually opens the WPF `TraceAdminDialog` (`NativeMenuBar.cs:1646-1667`);
  the VB form is legacy and its toggle has no explicit `AccessibleName`.
- **The no-ampersand accessibility guideline lacks the documented carve-out.**
  Native Win32 menus render `&` as access keys and NVDA reads them cleanly —
  explained at `NativeMenuBar.cs:952-954`, but the guideline reads as absolute.

### Setup for tomorrow

1. **Read the five track reports** as they arrive. Each ends with a "Needs
   Noel" section; consolidate those before the merge train rather than during it.
2. **Run the merge train: G → B → A → D → E.** Clean build after every merge,
   plus a symbol-presence check per track — a conflict-free merge proves
   nothing, as 2026-08-17 demonstrated.
3. **Message Track E after A, B and D land** with the list of new controls. Its
   final phase exists to sweep help onto them; an E that merges without that
   message has done half its job.
4. **Apply the CLAUDE.md edits agents cannot make** — at minimum Track G's
   step-4a rigmeter paths, which break the daily seal the moment G merges.
5. **Then Track F, live**, on a fresh branch off the integrated result, with
   Noel driving NVDA. It is the only PERCEIVABLE track and the reason the
   train was clearing the line.
6. **Run `backup-dev-to-nas.ps1`** once the fleet is done and the worktrees
   are quiet.
7. **Open questions are batched** in section 7 of
   `docs/planning/agile/sprint30-rescue-squelch-pileup.md` — rescue-page button
   set, mid-session radio loss, licence-gating UX, the #79 threshold, earcon
   mute persistence, and mic-profile ownership. Tracks proceeded on stated
   assumptions; none of them blocked.

## END-OF-DAY SEAL — 2026-08-17 — THE DAY THE APP STARTED TALKING OVER ITSELF, AND WE HEARD IT

*38 commits, 90 files, +12,870/−2,232 (net +10,638) on `honest-tx-audio`,
all pushed. **The ten-track merge landed.** Then the day turned into an
accessibility archaeology dig that ended with Tolk deleted and Prism
speaking.*

**Theme: almost every defect found today was the same defect — something
happened, or failed to happen, and nothing said so.** Eight costumes, one
bug. And the day's most useful instrument turned out to be a text file:
the ear catches what is *jarring*, a transcript catches what is
*incorrect*, and tonight those were different sets.

### The merge, done twice

All ten `bsr/track-*` branches merged, build clean after every one. First
pass was a batch run; Noel called it back to redo slowly and deliberately.
That was right — the careful pass found that the batch had silently
**dropped Track C entirely** (a reset discarded nine merges and A went
onto the bare base), which would have shipped a `RemOnOnConnectModes` that
existed on a branch and nowhere else. **A green build proves internal
consistency, not completeness**; the check that caught it was asserting a
known symbol from each track is present in the merged tree.

Two real conflicts across ten branches. The nickname one needed
understanding rather than a side: A split the operator's CHOSEN name from
the radio's BROADCAST name, C rebuilt the save path so edits survive a tab
switch, and git matched unrelated braces. Taking C's structure and
re-applying A's four substitutions was the only correct move — and it
exposed something neither track could see alone: C's "silent mirror
refresh" is safe ONLY because A's split exists. Under the old single-field
model that line would quietly destroy a chosen name.

### Dependencies: all 21 current, and the argument I lost

Noel: *"we're already in test now, and I'd rather get us up to scratch."*
He was right and I was wrong to want to defer. SharpCompress CVE cleared
(LZMA round-trip verified, not just built). Five framework references
**deleted** rather than upgraded — net10 already supplies them.
**NAudio 3.0**, 13 providers migrated to `Span<float>`, six breaking
changes, verified by ear. WebView2 1,650 builds forward.

**Analyzers upgraded BEFORE the triage, on his argument**, which was the
better call: new rules are fixed detection, not noise, and triaging
against analyzers about to be replaced is wasted work. It immediately
found the OAuth `state` parameter built from `new Random()` — a rule Sonar
10.18 could not see.

### Warnings: 3,455 → 992, and it is now readable

110 rules silenced explicitly, one line each with its site count, grouped
with stated reasons — NOT a blanket category setting, because a decision
nobody can audit is the thing the exercise exists to prevent. Verified by
diffing before/after: exactly 110 codes gone, all intended, zero
collateral, every keep-list rule still firing.

`MA0060` driven to zero: twelve ignored `TryParse` results. **In every
case the fallback was already correct** — the defect was that nothing said
it had been used. Safe and silent are not the same word.

### AuthForm deleted, and Tolk after it

`AuthForm` was labelled a fallback and nothing could reach it. Three
analyzer rules pointed at one dead file, including an OAuth state from
`new Random()`. 322 lines gone. **Description drift wearing a safety
label** is the hardest kind to challenge.

Then Tolk, on Noel's call: it does not respect queuing, it is
unmaintained, and it is a shim that needs four native DLLs per
architecture. Keeping it as a fallback was the tempting middle path and
was worse than either alternative — **a fallback nobody exercises is
untested code that runs only in emergencies**, and because Tolk's queuing
DIFFERS, falling back silently would hand the operator a subtly broken
experience with nothing to explain it.

His framing of why Prism fits: *a radio UI behaves like a game, not a
form.* Buttons cause rapid state changes; announcements arrive faster than
they can be spoken.

**Removing the fallback paid twice within the hour.** It exposed (1) the
DLL resolver was never registered for `Radios.dll`, so Prism could never
have loaded — the fallback made a completely non-functional integration
look like success — and (2) `PrismConfig` was a stale one-byte struct
copied from CAMM. Prism's has grown to ~48 bytes, returned via hidden
pointer; the runtime wrote into stack it did not own. **Access violation,
uncatchable, app vanished on launch.** My error specifically: I read
`prism.h` for the braille signature but trusted CAMM's C# for the struct.
*Reading a reference implementation is not verifying against the header.*

`Speech: backend=Prism, reader=NVDA, speech=True, braille=True`

### The verbose trace, and three inaudible defects

Noel: *"turning on trace to verbose and starting after it happens won't
work"* — correct, and a real hole: Help > Tracing is downstream of
startup. `JJFLEX_BOOT_TRACE_LEVEL` now overrides from the first line.

The transcript showed eight utterances. He had heard about two. Three were
plainly wrong:

- **"Connection attempt cancelled" on a SUCCESSFUL connect** — and not
  merely noise. `CloseForm()` called `Close()` without marking the close
  as ours; WinForms reports a programmatic close as `UserClosing`, so
  every successful connect spoke a cancellation, set `e.Cancel`, **and
  invoked the cancel callback.**
- **"Connecting to Unknown"** for a radio picked by name. `DisplayText`
  guarded the "Unknown" sentinel; `RowName` did not — two readers of one
  field, one informed.
- **"Connecting to SmartLink… Connected"** on a deliberately local
  connect: the background account session narrating its own plumbing.

### The finding that shapes tomorrow

**261 of 703 speech call sites pass `interrupt: true`.** The stomping is
ours, not the backend's. `interrupt` is a *mechanism* pretending to be an
*intent* — every caller had to answer a question about global state that
no local call site can answer.

Noel's split: **a series wants the queue, an action wants the interrupt.**
Three behaviours needed, not two — Interrupt, Queue, and Latest (a pending
utterance of the same kind is REPLACED, so riding a slider does not recite
ten stale values). Migration needs no call-site churn: map the existing
bool onto the enum and migrate deliberately.

### Owed tomorrow

1. **Run the Fable agent first** (task #86) categorising all 261
   `interrupt: true` sites before writing the handler.
2. **Then re-test connect and the meter dialogs** — Noel: *"I suspect I'll
   hear stuff I've never heard."* Tonight's three were inaudible for
   exactly this reason.
3. **Meters and connect at the radio remain the gate** before Don sees a
   build. The ten-track merge is still only compile-and-launch verified.
4. **Civ VI is now mismatched** — its `PrismNative.cs` carries the same
   stale one-byte `PrismConfig`, and today's `prism.dll` was copied into
   its `prism-dist` at Noel's request. Same eight-field fix.

### Cross-surface activity

- **Memory:** 3 files touched — `MEMORY.md` compacted, plus new entries
  for Prism (scheduled for the Connect implementation) and Jim-era
  lookup code being on death row.
- **prism repo:** 4 commits today (Noel's fast-forward); built x64 + x86
  from `9ae0ece`, pinned in `build-native/prism-pinned-commit.txt`.
- **Freight Fate:** 16 unpushed, 1 dirty — no activity today. Unchanged.
- **Civ VI Access:** 45 unpushed, 2 dirty — includes the refreshed
  `prism-dist`. Pushing both remains Noel's call.
- **jjf-data:** quiet. No worktree activity beyond the ten track branches.

### Rigmeter snapshot — end of 2026-08-17

Combined **1,203 files, 294,757 lines** — authored 1,014 files / 239,090
lines; vendor 189 files / 55,667 lines. Largest: docs 63,800 · JJFlexWpf
62,993 · main_app 36,643 · Radios 33,538.

Today: **38 commits, 90 files, +12,870/−2,232, net +10,638**, one author.
Unlike yesterday this figure INCLUDES the ten tracks' code, which landed
in the merge.

*Caveat: rigmeter still cannot fetch tokei ("could not resolve a download
URL"), so code-vs-comment split is unavailable for a second day. The
queued fix — cache tokei rather than re-fetching — is now also a
correctness gap, not just convenience.*

*Memory index compacted 18.5 KB → 17.0 KB, all 203 links intact, zero
broken. Still above the 16 KB seal threshold: the remaining bulk is
filenames, which cannot shrink without dropping entries. Flagged rather
than gutted.*

---

## END-OF-DAY SEAL — 2026-08-16 — TEN TRACKS, AND THE RADIO HAD BEEN TALKING ALL ALONG

*Sealed after all ten track agents reported. Delta from midnight on
`honest-tx-audio`: **29 commits, +2,953/−1 across 5 files** — all planning.
The code lives on **ten unmerged branches carrying 66 further commits**, which
rigmeter cannot see. **Nothing merged, nothing built for Don, no nightly
promoted** — deliberate: connect and meters must be tested first.*

**Theme: the day was spent designing, and the design kept being corrected by
the thing it described.** Almost every firm claim made in the morning was
softened, sharpened or reversed by evidence gathered in the afternoon — and the
single largest finding was that the radio has been reporting its entire signal
chain, at every stage, the whole time.

### The finding that reframes a subsystem

A FLEX-8600 reports **102 meters**, not the eight the app displays. They are not
a grab-bag: they are **a signal-strength probe at every stage of both chains.**
Transmit runs `SC_MIC` → `CODEC` → two filters → `AFTEREQ` → `TX_AGC` →
`RM_TX_AGC` → `COMPPEAK` (just before the clipper) → `ALC` → either side of the
ramp → `POST_P` → `ATTN_FPGA` → forward and reflected power. Receive, per slice,
runs `24kHz` broadband → `ESC` → `OSC` → `NB` → `TNF` → `ANF` → `NR` → `AGC` →
`SQUELCH` → passband `LEVEL`.

So the honest-TX-audio question has been answered at **nineteen points by the
radio itself**, and it closes Noel's complaint from 2026-08-13 that he could not
hear processing versus no processing. He could not. `COMPPEAK` against `POST_P`
**measures** it.

The receive side is the larger claim: **it makes DSP perceivable without sight.**
A sighted operator infers what the noise blanker did from a waterfall changing
shape; this is the same information with no waterfall involved.

### The forward-power defect, caught in the act

Three keyed samples with the radio's power at its default of **zero**: 17.0,
22.4 and 18.7 dBm — **50, 174 and 74 milliwatts of real RF** — all three
displaying **0 watts** through a truncating integer conversion. Both the setting
and the readout say zero while the radio transmits. This gates the transverter
session, which lives in exactly that band.

### Ten tracks, ten branches, 66 commits

- **A — roster and connect** (8): one Connect button on a per-radio ordered path
  chain, force-remote with no fallback, presence surviving FlexLib's fabricated
  record, union merge with a `UserNickname` choice, connection history. Alt+R
  removed; keyboard audit done.
- **B — telemetry honesty** (10): forward power in real sub-watt figures; the
  `hookTxMeters` handler leak; the trace flood; GPS leading with lock plus PPB;
  mic-selection assertion.
- **C — settings that stick** (5): OK/Apply everywhere, per-feature buttons
  removed; REM ON reachable disconnected; port-forward edits surviving OK; the
  no-physical-access flag with an enumerated cascade and a receipt dialog.
- **D1 — Live Meters navigable** (3): eight readings became focusable read-only
  boxes; live region retired with reasoning.
- **D2 — voice engine and meter model** (6): voices as data, fifteen built-ins,
  no enum anywhere; meter = source + range + voice with four source kinds.
- **E — device and rate policy** (7): host-API selector with WASAPI default and
  the folding rule deleted; mono capture; selectable Opus TX rate.
- **F — presets and config truth** (5): microphone-first profiles with a
  discriminated stage-two; corrupt stores sidelined not overwritten; the
  `audioConfig.xml` migration.
- **G — the honest About page** (3): one `DiagnosticSnapshot` feeding About, the
  crash reporter and the debug bundle.
- **I — transmit conditioning** (7): processor hook, noise gate with a
  floor-derived threshold, residual monitor, NR on transmit.
- **Sweep — orphan papercuts** (12): both May audits discharged; installer
  litter; #26's four questions answered.

### What the tracks proved wrong — the honest ledger

**Three of the four roots I gave Track A were wrong.** `PreferRemotePath` was
**session-only — there was no stored preference to erase**; Don never lost one,
he had no way to state one. `RecordSighting` **overwrites the operator's nickname
on disk**, so naming a radio destroyed the name rather than hiding it. ClientHandle
resolution was **already implemented**; the defect was trusting a record FlexLib
fabricates. And `LanAvailable` is **already live-only** — the immortal stale fact
is `AutoConnectConfig.IsRemote`, which matches the 20–30 s hang exactly.

**Other corrections:** `AddSlot()` does have callers — `MetersPanel` is an
existing management surface D3 must absorb. The mic-profile API is **not**
untouched — Jim's `Profile_t`/`SelectProfile` plumbing already uses it. The
`testtone.armed` key leak **does not exist in committed code**; the real string
is "Test tone armed:" and at speed it sounds like a key. The trace-flood fix I
believed had landed **never did** — I reverted it and left the plan claiming
otherwise.

### Defects found that nobody had reported

- **The TX Controls dialog is a dead door** — never assigned since the Sprint 11
  cutover, so its REM ON checkbox was unreachable at runtime.
- **The filter preset editor silently discarded edits** when a mode had no saved
  presets; Delete and Move were dead.
- **The Radios settings tab lost edits on every tab switch.**
- **Signal strength has been mis-announced above S9** — `SMeter` returns dB-over-S9
  plus 9, and six sites multiplied it by 6, `Ctrl+S` by 10.
- **Pan changes never took effect** — baked in at mixer registration, never
  re-registered.
- **The quiet-audio instrument was lying** — it computed output as raw × gain,
  omitting the post-decode processors entirely.
- **The tone-click is a race**: the fade takes 50 ms and teardown waits 50 ms.
- **Two compiler doc files have shipped in every installer** since the .NET 10
  migration.
- **`FlexLib.dll` claimed version 0.0.0.0** since the SDK conversion, so no
  runtime query could ever have been honest.
- **The networking help page taught the misconfiguration** it shared with a
  drifted code comment.

### Design decided with Noel, one item at a time

The connect flow (one button, ordered chain, force-remote as test equipment); the
auth ladder (refresh first, walk the chain before prompting, native form only,
never re-auth on a non-auth failure); Connect holding the owner's audio baseline
so a guest session that dies badly still restores; passkeys as Connect's intended
credential with mandatory 2FA on the password path; the meter model
(source + range + voice, two meters may share a source, the eight are a
*recommended* set); **the readout as a combo plus one box, not N boxes** — the
combo also being the management surface, two tab stops for the whole subsystem;
**Announce** on `A` as a per-meter spoken readout; meter tones as a shared
vocabulary the waterfall will inherit; priority watch; the earcon audit as Track
H; and transmit conditioning as Track I.

### Owed tomorrow

1. **Read Track A's report and diff before merging** — largest change, most
   sensitive path, and its map contradicts the theory it was given.
2. **Merge deliberately, building after each.** D1 before D3. Watch
   `FlexLib.csproj` (G touched it) and `AudioOutputConfig.cs` (D2 and F).
3. **Test meters and connect.** Then, and only then, a build for Don.
4. **Ratify D1's live-region removal** — the Live Meters tab no longer speaks on
   its own.
5. **Press the keys.** A's Enter-resume and menu verbs, C's cascade, I's gate,
   G's browse mode — all compile-verified only.
6. **CLAUDE.md drift, flagged by the sweep and not yet applied:** the
   satellite-resource-dirs claim in the self-contained publish shape (the real
   tree has none, verified against both configs), and the remove-ampersands rule
   needs a **native Win32 menu carve-out** — `NativeMenuBar` uses `&` as the
   mnemonic and it never reaches speech.
7. **Rulings wanted:** `StaticIpControl` keeping its own Apply button; milliwatts
   versus decimal watts for speech; the CLAUDE.md ampersand carve-out for native
   Win32 menus.

### Rigmeter snapshot — end of 2026-08-16

Whole repo at `1604df7f`: **authored 995 files / 227,730 lines**, vendor 188
files / 55,619 lines, **combined 1,183 files / 283,349 lines**. JSON snapshot on
NAS at `historical\stats6-08-16-1604df7f.json`.

Today, `honest-tx-audio` only: **29 commits, 5 files, +2,953/−1**, one author.
**Branch-scope caveat: this counts planning only.** The ten track branches carry
66 further commits and are not merged, so the day's code volume is not in this
figure and will land in whichever day the merge happens.

## END-OF-DAY SEAL — 2026-08-14 — THE DAY THE NETWORK CONFESSED

*Sealed on Noel's call (~2 pm, "the day is still young" — then it ran long
anyway). Delta from midnight: **8 commits, 9 files, +1,533/−1**, all
authored by the master/orchestrator session; the bench session's artifacts
(the RF truth runbook and the rigbench tooling) rode in via `cc3725cc`. No
new app build — Don stays on 4.1.16.861; nightly promotion skipped per SOP.*

**Theme: every layer was honest except the ones nobody had ever tested.**
The day set out to answer one question — does Don's transmit audio become
RF — and never measured a single watt on his radio, yet closed the case
anyway by acquitting everything else, one layer at a time.

### The investigation (bench session, morning to afternoon)

- **The RF truth test** was designed and run against Don's 6300 over
  SmartLink: dead-air control, patterned 700 Hz tone (2s-on/1s-off ×3,
  −10 dBFS, click-free ramps), forward power in dBm as the arbiter.
  Result: coupler floor throughout — but the tone never reached the radio.
- **The wedged Virtual Audio Cable.** VAC's transport was silently
  delivering digital zeroes to every capture client on the ms-02; a
  default-device switch rebuilt the engine stream and revived it. The
  morning's "no RF" was honest silence honestly transmitted. The app's
  check-microphone warning was right both times it fired.
- **PC capture chain calibrated to the decibel:** pattern at −10 dBFS in
  the file reads −10.0 dBFS peak / −11.1 LUFS at the Microphone Check.
- **SmartSDR reproduces Don's failure identically** (mic source PC, MOX,
  silent monitor) — JJ Flexible acquitted by the reference client.
- **The double-NAT excavation.** The 8600 A/B needed a port forward; the
  forward was perfect on the ASUS yet dead from outside. Root cause: the
  BGW320's IP passthrough was DHCPS-fixed to the ASUS's **LAN/base MAC**
  (`…:6C`); a June 20 firmware update moved the WAN to its dedicated MAC
  (`…:70`), and the home network had been silently double-NATed for two
  months. Re-pinned, ASUS rebooted, public IP restored, port 25678
  verified OPEN from rarbox. Full lore + the post-firmware re-verify rule:
  `memory/project_home_network_double_nat_incident.md`.
- **The verdict A/B: WAN TX audio WORKS.** Laptop → exit node → SmartLink
  → forwarded ports → 8600: keyed PC audio came back on the monitor with
  the round-trip delay. Client, SmartLink, and Opus upstream all proven.
  **The fault isolates to Don's site** — Tony's router's inbound-UDP
  handling or the radio, ~even odds. Discriminator ladder designed;
  Don-facing guidance shipped to Dropbox `don\`. State:
  `memory/project_don_remote_tx_audio_investigation.md`; full record:
  `docs/planning/for-noel/2026-08-14-don-6300-rf-truth-test.md` (15-item
  import block, ingested into the master task list).
- **Roster defects pinned with trace evidence along the way:** no
  SmartLink fallback for an unreachable known-local radio (laptop trace:
  zero SmartLink activity, local branch hung); the authority gate denies a
  local operator after the client remove/re-add dance leaves an
  empty-clientId, localPtt=false impostor record (fix: match by
  ClientHandle); double-Enter connect; Settings OK silently discarding
  unapplied port-forward edits; the mono-device-hiding Mic Check picker;
  updater manifest 404. All in the runbook's import block.

### The master session's parallel arc (same day, other window)

Research-queue became the durable home for open work (`cc3725cc`), then
four design captures: the **meters subsystem** (timbre identifies the
meter, pitch carries the value; modulation as a second identity axis —
`kerchunk-sidetone-pileup.md`), the **Elmers** guided-learning product
family with its own menu (`vision/elmers.md`, `elmer-mic-checkin.md` — the
audio setup wizard), and the **roster + connect batch plan**
(`qsy-pileup-handshake.md`).

### Cross-surface activity

- **JJFlex-NG:** 8 commits (master session), branch pushed, tree clean.
  Four lingering worktrees (`jjflex-don-diag`, `-naming`, `-picker`,
  `-threads`), all idle today; picker and threads carry stray
  TRACK-INSTRUCTIONS.md — cleanup candidates.
- **Freight Fate:** idle; `feat/career-1.9`, 1 dirty, **16 unpushed**
  (standing note). **Civ VI Access:** idle; `main`, 2 dirty, **45
  unpushed** (standing note).
- **External infrastructure:** rarbox used as the outside-knock probe
  (SSH, read-only). **The home network itself was the day's big external
  fix** — passthrough restored after two months. AT&T BGW320 + ASUS both
  reconfigured/verified via browser automation with Noel driving logins.
- **Dropbox:** `don\2026-08-14-don-remote-audio-guidance.txt` (operator
  language, discriminator ladder for Don).
- **Memory:** 2 new entries (double-NAT incident; Don investigation
  state), index updated and lightly compacted in place.

### Setup for tomorrow

1. **Hole-punch test on the 8600** — single NAT now; zero risk (LAN
   restore path); tests Tier-0 connectivity and feeds Variant B.
2. **Don discriminators:** his two answers (ever a completed SmartLink
   QSO? which monitor does he hear?), Tony's ten-minute router check.
3. **Roster/connect batch** per `qsy-pileup-handshake.md` — now with
   trace-backed defect list.
4. Meters and Elmers arcs queued in the research queue.

### Rigmeter snapshot — end of 2026-08-14

Authored: **993 files, 223,983 lines, 1,267,941 words**. Vendor: 55,619
lines. Combined: 279,602 lines across 1,181 files. Today: 8 commits, 9
files, +1,533/−1 — docs and bench tooling only, no app code. Biggest
authored trees: docs 58,739 · JJFlexWpf 58,163 · main_app 35,991 ·
Radios 31,102.

## END-OF-DAY SEAL — 2026-08-13 — THE DAY THE USER FOUND EVERYTHING

*Sealed on Noel's call: "go ahead and make a nightly and seal it, we'll keep
movin on it tomorrow and we'll do the transverter tests as well." Delta measured
from local midnight.*

Branch `honest-tx-audio`. **36 commits, 25 files, +3,494/-309.** Debug build
**4.1.16.861** archived to NAS **and published to Dropbox** — Don has a build and
Noel asked to keep it current. Nightly promoted to the Dropbox top level.

**Theme: not one of today's defects was findable from the code.** Every single
one came from Noel sitting in front of the app with NVDA. They all compiled
cleanly, read correctly in source, and would have shipped.

The morning began as one task — #53, the Opus encoder built from the requested
sample rate rather than the negotiated one — and turned into a full audit of the
audio arc's front door the moment he started testing the build that fix went into.

### What shipped

Nine builds went out across the day (842 through 861), most of them answering
something he had found minutes earlier.

**The rate fix (#53).** `Audio.Open` built the Opus encoder and every buffer size
from the rate it *asked* for; the AudioServer thread then discovered the device
would not accept it and silently rewrote the rate. Nothing downstream was told. A
headset refusing 48 kHz got a stream at its own rate feeding a codec still
convinced it was 48 kHz — no error, no log, just ~92 Opus frames per second where
the radio expects 100. That reads as periodic stutter rather than as a broken
feature, which is why it survived. The rate is now settled first, on the thread
that owns every PortAudio call. Opus has no 44.1 kHz mode, so an Opus stream's
candidate ladder contains only rates the codec can actually encode.

**The Workshop became navigable.** Sections were bold TextBlocks — they *looked*
like grouping and were not one in the accessibility tree, so yesterday's
walk-through ordering was invisible to the only audience it was built for (#60).
Now real GroupBoxes, announced on entry, plus **F6 / Shift+F6** section
navigation (#72). That second fix corrected my own half-fix: I gave the sections
HeadingLevel expecting NVDA's H key to jump between them, which can never work —
single-letter navigation lives in browse mode and a dialog runs in focus mode.

**The picker stopped shouting and started filtering** (#62, #63, #64). Loopbacks
and virtual cables hidden in basic mode, keyed on the `[Loopback]` suffix
PortAudio's own backend writes rather than on a name guess. Rows lead with the
device name so type-ahead — which was always enabled and always useless — can
find them. And the app stopped speaking every row that NVDA had just spoken.

**Stage one became adjustable** (#66). Noel's headset came in pinned at 0 dBFS
and the app could name the problem but not fix it: the remedy lived in a legacy
Windows panel he had no reason to know about. There is now a Windows input level
slider in the Microphone Check, and — after he pointed out the hole it left — in
the Workshop's Microphone section too, standing in for Mic Gain whenever the
transmit source is PC. The section always shows the gain that actually applies.

**Verdicts got seven bands and a human voice** (#67), numbers leading and
coaching following, on his instruction: while adjusting, the number is what you
are tracking and it is strictly more informative than the token summarising it.

**Controls stopped narrating around the accessibility tree** (#69). This was a
tidy-up until the GroupBoxes landed and `CycleFieldControl`'s interrupting Speak
began cutting the group announcements off mid-word. Repaired properly — a Spinner
peer implementing `IValueProvider` with value-changed events — and six Speak
calls deleted. **Unlooked-for gain: Tolk's Speak never reached braille. A value
in the accessibility tree does.** Those controls have never shown their label and
value on a braille display until today.

### The bug that mattered most

Silence was being spoken as clipping. `F0` formatting renders anything between
minus 0.5 and 0 as "-0", which a screen reader says as zero — and zero dBFS is
full scale. So the floor and the ceiling could be spoken identically, while
demanding opposite responses: turn it up versus turn it way down. Noel diagnosed
it himself ("it's about what is spoken I think"), and the same defect turned out
to exist in the transmit composer too, feeding six more surfaces. One
observation, closed in seven places.

### Decisions ratified

**Settings are intents, not commands** — `memory/project_settings_are_intents_not_commands.md`.
Never hide a setting because the connection state is wrong; take the change,
persist it, apply it when it can be applied, and say when that will be. Three
separate things he hit today were the same rule being broken.

**Capture then sculpt** — `memory/project_capture_then_sculpt.md`. Two gain
stages, in order, and which control is stage one depends on where the audio is
coming from.

**Speak only what the UI does not convey** —
`memory/feedback_speak_only_when_ui_does_not_convey.md`, now carrying three
sibling rules: tab stops are charged per keypress, speech is triaged while
display is complete, and information has a per-interaction cost the author never
pays.

**Strings to JSON, organised by category rather than by dialog** — his call, and
better than the obvious one: a string's location changes constantly while its
kind does not. Held deliberately until the file layout is workshopped (#65).

### Cross-surface activity

- **JJFlex-NG:** 36 commits, five tracks merged (devices, verdicts, mic level,
  pc gain, speech). All worktrees created and removed cleanly.
- **Freight Fate:** 4 commits today in the `ff-engine-toggle` worktree — engine
  audio, classic voice restored, `sounds.pak` repacked. Main repo
  `feat/career-1.9` unchanged, 1 dirty, **16 unpushed** (unchanged for weeks;
  pushing is Noel's call, the NAS mirror covers durability).
- **Civ VI Access:** idle. `main`, 2 dirty, **45 unpushed** — same standing note.
- **Memory:** four new or rewritten entries. `MEMORY.md` compacted 19.2 KB to
  17.3 KB.
- **External infrastructure:** no rarbox / roarbox / Cloudflare / R2 activity.
- **Planning docs:** the laptop handoff and the test pull, both authored today.

### Setup for tomorrow

Noel: *"we'll keep movin on it tomorrow and we'll do the transverter tests as
well."*

1. **Transverter bench session (#27, #56)** — the real blocker. Everything
   transverter-shaped is parked behind it and it needs the 8600 with zero keying.
2. **#74 REM ON** — expose it in per-radio settings. Don's radio is off right
   now and he has ordered a switch that mechanically presses the front-panel
   button, because the software never offered him the setting while his radio
   was running.
3. **#75 the radio name** — already traced: it saves correctly, but
   `RigSelectorDialog.PaintRoster` skips the roster for any radio currently
   discovered, so his chosen name appears only while the radio is offline.
4. **#73 DSP explanations** via F1 rather than prose — and the explanation should
   say that peak-steady-with-loudness-climbing is how you tell the processor is
   working, since he could not hear it at all in a quiet room with even delivery.

**Needs a human with NVDA:** arrow AGC Mode up and down repeatedly and confirm
each press announces the new value promptly. There is no interrupt any more, so
announcements queuing into a backlog is the one regression the speech rework
could plausibly have introduced.

### Rigmeter snapshot — end of 2026-08-13

Today: **36 commits, 25 unique files, +3,494/-309, net +3,185**, sole author JJ
Flexbot. Grand totals at `68b9136d`: authored **985 files / 222,286 lines**,
vendor 188 files / 55,619 lines, combined 1,173 files / 277,905 lines. JJFlexWpf
alone is 58,163 lines across 222 files. Structured snapshot at
`historical/stats/2026-08-13-68b9136d.json`.

*Caveat: merges are `--no-ff` and a since-midnight diff does not expand them, so
the figure is a floor rather than a total. Branch scope is `honest-tx-audio`
only.*

## END-OF-DAY SEAL — 2026-08-12 — THE DAY THE DESCRIPTIONS GOT AUDITED

*Full working day into the evening, sealed ~21:50 when Noel called it: "I'm kind
of tired right now, I wonder if we should park all this, seal it all now and
then hit it early tomorrow morning." Delta measured from local midnight.*

Branch `honest-tx-audio`. **41 commits, 67 files, +5,098/-389.** Debug build
**4.1.16.823** archived to NAS. **Dropbox NOT published** — the tester broadcast
is Noel's explicit act and he is shipping Don a build tomorrow morning after the
laptop test, not tonight.

**Theme: almost every defect closed today was a description that had come loose
from the thing it described.** Not one was a broken mechanism. The pattern was
named and written up as `memory/project_description_drift_pattern.md` after it
turned up for roughly the twelfth time in this arc — including, during tonight's
seal, in the memory index and in this file's own header.

**Cross-surface sweep.** JJFlex-NG only. Worktrees: `jjflex-naming` (20 commits
today, merged), `jjflex-picker` (10, merged), `jjflex-threads` (15, merged),
`jjflex-don-diag` (idle, **13 commits still unmerged** from the 2026-08-10
diagnostic branch — likely obsolete now the lying meter is root-caused, decide
rather than let it rot). Three new worktrees created and removed cleanly today
(`jjflex-mic`, `jjflex-levels`, `jjflex-presets`). No sibling repo under
`C:\dev` was touched today. Freight Fate idle (`feat/career-1.9`, 1 dirty,
**16 unpushed**); Civ VI Access idle (`main`, 2 dirty, **45 unpushed**) — both
unchanged, pushing remains Noel's call. Memory: five files touched plus two new
ones written tonight. Planning docs: `research-queue.md` and
`honest-tx-audio.md`, both early morning. No for-noel/for-don/for-claude deltas.

**Morning: the Audio Workshop got a front door and a direction of travel.** The
Audio Devices picker was reachable from the Audio menu, from Settings and from a
key command — but not from the Workshop, the one surface whose whole job is
getting your audio right. It now opens there from a new "This Computer" section
that *names* the chosen microphone rather than offering a bare button. And the
TX Audio tab ran backwards: Audio Check stood at the top with every control it
proves underneath. Sections now run outward from the computer to the radio to
the air, so the two that put a signal out land last. The express lane Noel asked
for on 2026-08-11 (focus on Start, press Enter, run) survives — resolved
adaptively rather than traded away, by landing on step one only when no input
device has been chosen, which is the first-run state.

**Then three background tracks in parallel worktrees, all merged.**

- **Presets (Fable).** Import completes the round trip Export could only half
  make, and adds to the list rather than applying — a file arriving is not
  permission to retune a live transmitter. Delete lives in the Load picker.
  `Load` became `TryLoad` because answering a bad file with a blank preset is
  fine for a loader nobody calls and a lie for Import. `Alt+D` was rejected for
  Delete: it would shadow the global `Alt+Shift+D`, the same trap Save's old
  `Alt+S` sprang on Speak Transmit Status.
- **Levels (Opus).** `IntegratedLufs` had **zero consumers** — the meter ran on
  every transmit and published to nothing. Readings now carry peak and loudness
  together, composed in ONE place instead of four. And the noise floor: the
  BS.1770 relative gate computes the level of the quiet stretches *specifically
  in order to discard it*, so naming it was free. Fires only above −55 LUFS with
  under 20 LU of gap, no tone armed, 3+ seconds of evidence. Verified against a
  48-check harness re-run independently at seal time.
- **Microphone check + picker (Opus).** You can now prove a microphone works
  without keying anything. It tells the **three silences** apart, measured on
  real hardware rather than reasoned about: an interface idling on its own noise
  floor reads −105 dBFS with sound present; a dead virtual cable reads −140 with
  exact digital zeroes; a Windows privacy block names the switch and offers
  `ms-settings:privacy-microphone`. The picker stopped listing endpoints and
  started listing devices — 48 raw endpoints fold to 22 on the ms-02, every
  original still behind the advanced toggle. This is what stops Don picking a
  dead pin when his Vocaster enumerates four times tomorrow.

**The merge that git could not see.** All three merged textually clean, then the
build failed: the mic track called `AudioWorkshopDialog.MicAudioVerdict` —
*because it was instructed to*, so the picker could not grow a second vocabulary
— while the levels track moved that method into `MicAudioReport`. Both were
right; neither could see the other. **The instruction that prevented a worse
collision caused this one.** Telling a track to reuse a symbol makes it a
dependency on that symbol staying put; say so in future track instructions.

**The lying receipt, closed by shape rather than by instance.** Preset Save had
been announcing "Preset saved" while dropping the preset, because the callbacks
were instance properties nothing ever assigned. Made static and wired in
MainWindow — then the same bug reappeared wearing different clothes: the wired
callback could *decline* (no operator loaded) and the dialog still said "saved."
Changing `Action` to `Func<..., bool>` closed the shape: there is now no way to
call it and not learn the answer. Wording rule that fell out — **name the cause,
not the symptom.** "Could not be saved" gives an operator nothing; "there is no
operator loaded, so there is no place to keep it yet" tells them what to do.

**Decisions.** Draft marker stays on `audio-two-numbers.md` for Don's build
(Noel: "I'd leave it for sure"), to be struck in the human help pass before
public release. Noise-floor thresholds are physics-calibrated, not
Don-calibrated — two named constants in `MicAudioReport.cs`, to be moved once he
reports. Mic profiles (#44) resolved toward a **split**: "my microphone"
(PC-side, follows the operator) and "this radio's TX chain" (radio-side, follows
the rig), because Connect must let Noel operate Don's radio without overwriting
Don's mic settings — a single blended object cannot express that.

**The shape of tomorrow, set by Noel at the end of tonight.** Not a single-task
day — a volume day. *"We just start knocking off tasks code wise so that we can
build a master test matrix that I can fill or it can be filled in a guided
fashion... I totally think we can do it."* Three strands:

1. **Laptop test first** (laptop mic AND headset mic), then **#53**, then fold
   into Don's build and ship. That order is fixed and Noel set it explicitly.
2. **Knock off code tasks in volume** — fan out background tracks the way
   tonight worked, since three landed cleanly in one evening. The pending queue
   feeds several: #39, #40, #43, #49, #50, #51, #12, #17, #29, #32, plus the
   rigmeter pair #41/#42 (blame-based provenance and its own repo — **not
   started**; tonight only ran the pre-existing snapshot).
3. **Two bench sessions to unblock the last two features (#56).** Track F needs
   **Don's 6300 specifically** — its claim is about 1-SCU half-duplex radios and
   is structurally unprovable on the 8600 — and the transverter's Session One is
   bench-8600, zero keying. **Batch by radio, not by feature.**

The output of all of it is **#55, a master test matrix**: the dense storage
artifact of record, from which each session's for-noel test pull is generated.
Two formats, one source — settled already in
`memory/feedback_test_matrix_vs_guided_paper.md`. It must cover the whole audio
arc plus the **Sprint 29 work that was never finished being tested** (the trace
browser and the hotkey audit especially).

**Hardware.** Noel ordered an **Audio-Technica ATH-M50xSTS** with a phantom
supply; still needs an XLR-to-balanced-quarter-inch cable, after which it works
on both the EVO and the Flex directly. Don is connecting a **Behringer mic to a
Focusrite Vocaster Two** for the first time on tomorrow's build. Captured in
`memory/project_audio_arc_test_microphones.md`.

**Setup for tomorrow, in order.** 1) Laptop test with a headset — the whole
day's work has not met a microphone yet. 2) Ship Don the build with the standing
caveats (transverter not fleshed out, noise gate and RNNoise later). 3) Then
laptop over SmartLink. Open findings worth pulling forward: **#53**, `Audio.Open`
builds the Opus encoder from the *requested* sample rate while the fallback to
the device's real rate happens later on another thread — a confirmed rate
mismatch, and both **#17** (PC audio arrives too quiet) and **#29** (tone monitor
clicks) are symptoms consistent with exactly that. Check whether it explains
either before chasing them separately.

### Rigmeter snapshot — end of 2026-08-12

Grand totals at `e8376608`: **authored 982 files / 218,930 lines / 1,231,942
words**; **vendor 188 files / 55,619 lines**; combined 1,170 files / 274,549
lines / 12,801,604 chars. Docs-to-code ratio **0.41**.

Largest projects by lines: `docs` 56,982 (264 files, 580,365 words) ·
`JJFlexWpf` 55,877 (221 files) · `main_app` 35,576 (174) · `Radios` 31,071 (81)
· `JJLogLib` 5,807 · `JJPortaudio` 4,796 (up today — MicProbe and
MicrophonePrivacy are new) · `JJFlexUpdater` 2,759 · `JJLogIO` 2,868 ·
`Radios.Tests` 2,091.

Today's git activity: **41 commits, 67 unique files, +5,098/−389, net +4,709**,
sole author JJ Flexbot. **Caveat: that diff stat almost certainly undercounts.**
Three tracks landed through `--no-ff` merge commits, and a plain
`git log --since=midnight` diff does not expand merge diffs — the tracks' own
commits are counted, but verify with `rigmeter growth` if the true figure
matters. Structured snapshot written to
`\\nas.macaw-jazz.ts.net\jjflex\historical\stats\2026-08-12-e8376608.json`.

---

## END-OF-DAY SEAL — 2026-08-09 — THE IQ TIER, AND A FEATURE THAT INVERTED TWICE

*Radio-bench day, ~14:00 to 22:45. Delta measured from midnight; note the day
opened with the post-midnight seal of 2026-08-08, so the first two commits below
belong to that session's tail.*

Branch `track/flexlib-4220`. **12 commits, 20 files, +2,680/-1.** No new debug
build — bench tooling and design record only, so **no nightly published** and
testers' `debug\` untouched.

**Theme: the feature inverted twice and ended somewhere better than it started.**
The day began chasing a transverter loopback and ended with a decode
architecture that makes the loopback largely unnecessary.

**Cross-surface sweep.** JJFlex-NG only — one worktree, no sibling repos active
today. Seven memory entries touched, **two from other sessions this session
never saw**: `project_daxiq_iq_findings.md` (17:43) and
`project_dax_cat_driver_strategy.md` (18:46, a full decision landscape — SmartSDR
never needed, Flex's CAT/DAX utilities install standalone and are accessible, no
MIT virtual audio driver ships production-signed, **Trusted Signing does NOT
cover kernel drivers**). Freight Fate idle (`feat/career-1.9`, 1 dirty, **16
unpushed**); Civ VI Access idle (`main`, 2 dirty, **45 unpushed**) — both
unchanged today, pushing remains Noel's call. No for-noel/for-don/for-claude
deltas.

**Morning: a selector bug, root-caused and queued.** Opening on Noel's own
account listed Don's 6300 as if Remote had been pressed. Trace proved remote
never auto-started and the button was honest — **the list was the liar**:
`KnownRadioRoster.Load()` never filters by account, and `WhereText` needs
attribution that only exists in the account list it skips, so a foreign-account
radio renders unattributed. **The label is inverted relative to need.** Design
grew into a unified account-aware roster with per-radio account binding
(`docs/planning/active/qsl-roster-ragchew.md`), queued wave 2. Stage 1 is a
~40-line fix, gated on nothing.

**Afternoon at the radio — three things died, one was born.**
- **`Xvtr.MaxPower` is inert for drive.** Swept its full −10→+15 dBm range twice,
  no audible change. Corroborated from the other side: SmartSDR's own transverter
  control is a **bare pass-through** to the same field. The ratified dBm/mW
  slider is not the loopback's drive control.
- **Receiver RF gain is the real knob** — and **a vendor FlexLib bug hid it.**
  `Slice.cs:213` omits the space in `"slice set" + _index`, emitting
  `slice set1 rfgain=24`, silently discarded. Present in the pristine 4.2.20
  drop, so it is FlexRadio's bug. **RF gain has never been settable by any
  FlexLib client**, and this retroactively falsifies 2026-08-07's "a 32 dB cut
  did nothing" — that was a malformed string, not a measurement. Sent correctly
  the radio validates it: −8/0/8/16/24/32.
- **A clean loopback exists** — TX into XVT A, listen on XVT B, gain to taste.
  Detune-confirmed, splatter-free, milliwatt class.

**Evening: the two-day saga resolved, by Noel's control.** Recording at
**144.500** — 400 kHz off, where nothing can be received — came back with voice.
**The record buffer is a mic tap**, which falsifies 2026-08-07's 1-SCU record
tier outright. Both prior sessions were right about *different paths* and
cross-applied the results: live-with-full-duplex is real RF, record-with-half-
duplex is the mic.

**Then the headline: the IQ stream carries the transmitted signal through the
transmit mute.** Proven with full duplex OFF — energy floor −52.87 dBFS jumping
to −40.52 with a stable spectral peak at +328…+1254 Hz, returning on unkey —
and confirmed by **software detuning** of the recorded IQ at 144.099 / .100 /
.101, which shifts pitch a full kHz each way. **Every Flex, including 1-SCU
radios like Don's, can have genuine RF ground truth.** It is also *cleaner* than
the loopback, because DAX IQ taps upstream of the slice's AGC.

**Design ratified on top of it** (`audio-workshop-plan.md` §4e–4h): software
full duplex with a readiness countdown; a **detune button as a trust
affordance**; trim-to-audio recording; rolling IQ ring for "you said what" with
re-decode rather than replay; spatial default with duck/mute as user options;
24 kHz default (halves bandwidth, loses nothing); active-slice-only on
constrained links, announced not silent; QUIC reliable-then-degrade, measured.
**No new dependencies** — FftSharp, NAudio, P-Opus, PortAudio and our own VITA
layer already cover it; MP3/M4A come from Windows, with LAME as the N-edition
escape.

**Discipline notes, both worth keeping.** I recorded the DAX IQ payload as a
"synthetic test pattern"; it was real quantized noise (LSB 16 at FS 32768) and
**the disconfirming evidence was in my own logs** — per-second means and peaks
varied, which no deterministic generator does. Corrected same day by the
follow-up session. And **instrument validation caught two near-false-negatives**:
running the full-duplex control before trusting a null result is now mandatory
in the plan.

**Housekeeping.** CLAUDE.md's FlexLib line fixed (it claimed 4.1.5
unconditionally for six days after 4.2.20 landed, and misled this session).
`tools/rigbench/.gitignore` added — 59 MB of IQ captures and WAVs fenced out of
git but kept on disk, since raw IQ re-decodes without the radio.
**`MEMORY.md` is 17.3 KB, above the 16 KB seal threshold** — needs a structural
compaction pass, deliberately deferred rather than botched at 22:45.

### Setup for tomorrow — in this order

1. **Fast-forward `main` to `track/flexlib-4220`** (305 commits, zero conflicts)
   *before* anything else, so the guided run validates what would actually ship.
2. **Two keying cycles:** compander A/B (capture at `compander=0`, compare
   against the existing take at 85 — proves whether TX processing rides the IQ)
   and the same-port test (TX and IQ both on XVT A with gain low — if it works,
   the unconnected-port requirement disappears).
3. **The 43-step guided run** (`docs/planning/active/nightowl-guided-testing.md`)
   — the only thing standing between Don and features he can use.
4. MEMORY.md compaction; the qsl-roster Stage 1 fix whenever it fits.

### Rigmeter snapshot — end of 2026-08-09

- **Today:** 12 commits, 20 unique files, +2,680 / −1, net **+2,679**. Sole
  author JJ Flexbot.
- **Tree now:** 130,779 code lines, 52,834 doc lines (from 130,745 / 52,206 on
  2026-08-07 — a docs-heavy day, as expected for a bench-and-design session).
- Structured snapshot on NAS:
  `historical\stats\2026-08-09-91f34e30.json`.

## END-OF-DAY SEAL — 2026-08-08 — DON'S ANSWERS, AND THREE DESIGN RATIFICATIONS

*Session ran 2026-08-08 evening into 2026-08-09 00:35; sealed post-midnight.
Delta measured from the previous seal `6ab1bb88`, not from midnight — see the
rigmeter note below for both figures.*

Branch `track/flexlib-4220`, clean. **10 commits, 6 files, +657/-11.** Nightly
**4.1.16.708** at Dropbox top level (replaces 697) and NAS
`historical\4.1.16.708\x64-debug\`. Testers' `debug\` deliberately untouched —
still 536, and nothing tonight is tester-facing.

**Theme: an absorb-and-decide evening, not a build evening.** Yesterday's
164-commit queue-burn was followed by a night of resolving what it left open.
One real code fix; everything else is durable design record.

**Don's transverter answers came back** (his Dropbox folder; all six answered).
Absorbed into `audio-workshop-plan.md` §4c and the answered doc in `for-don/`.
Provenance corrected a *third* time — no YouTube video and not his own operating,
but an in-person demo by another ham on an unidentified 6000-series radio, so the
1-SCU question is still open and **Don shifts from informant to experiment
subject**. Two findings that matter: the demo drove sub-watt through a *defined
XVTR band* rather than the integer watt control (flipping band definition from
"not needed" to the primary drive mechanism), and Jim's version **never achieved
duplex** — closing that thread, and matching the code archaeology exactly. Also a
new hard requirement for the record tier: match RX bandwidth to TX bandwidth
before recording. Noel then corrected the SDR-tier reading: Don's
"SDR interfaces have inaccessible bandwidth controls" objection dies when *we* are
the SDR client (KiwiSDR is on the roadmap), so in-radio and SDR-listen are **peers,
not ranked** — filed as design input on `project_remote_services.md`.

**The 2026-08-07 crash: dated, already fixed, and it exposed two reporter bugs.**
The crash was 15:35 local on 08-07, mid-loopback-marathon, in *old* code (the
workshop's 2 Hz poll racing radio teardown) — not in the queue-burn work. Track G
fixed it 90 minutes later in `7149ca41`; verified both layers hold, including that
every property `PollTxAudio` touches now survives a null radio. **Why Noel couldn't
tell which build crashed: the report never said.** It read
`GetType(Form).Assembly`, so every crash report ever filed said
`App: System.Windows.Forms 10.0.0.0` and carried no JJFlex version — and `When:`
used `DateTime.Now` with the `u` format, stamping local time with a UTC `Z`.
Both fixed in `b49274d7`; reports now carry App, Build (informational version with
git SHA), FileVersion, honest local time with offset, and a separate true UTC line.

**Three ratifications, all captured:**
- **A dBm/mW drive slider we build ourselves.** Established first by code search
  that *no milliwatt-denominated property exists anywhere in FlexLib* — the only
  fine drive control is `Xvtr.MaxPower` in dBm. Arrowable, speaks both units,
  ceiling computed from the radio (the clamp is model- and IF-dependent, never a
  constant). `audio-workshop-plan.md` §4a.
- **Transverter profiles** — new vision doc
  `docs/planning/vision/moonbounce-mixer-handshake.md`. The load-bearing finding:
  the radio's `Xvtr` model has **no port field**, so with two transverters on two
  ports the radio cannot tell them apart. Confirmation policy: once per session by
  default, checkbox to remember.
- **Transverters as a grantable Connect resource** — `cookie-sked-keydown.md` §14
  (nine subsections). Default off, enabling a port is a deliberate owner act. QO-100
  is the driving case and reframes Connect a third way: **operating a radio you
  could never own, pointed at a sky you cannot see** — Es'hail-2 is permanently
  below the horizon from Memphis. Drive ceiling composes into §13's clipping model;
  transverter drive is **station-layer and must never roam** (the right number for
  your box could destroy someone else's). Generalized rule: *attestations of
  physical reality belong to the owner, never the guest.* §14.7 turns the
  silent-failure blocker into a design — the transmit side can't detect a dead
  transverter, but the receive side can (converter noise + LO leakage), made robust
  by capturing a per-station powered baseline. **§13 (roaming operator settings) was
  sitting uncommitted in the working tree and got swept into `2d1aec41`** — it is
  another session's work, not this one's.

**DSP noise reduction re-queued** after Noel flagged it ("I still haven't forgotten
it" — he means SUB). Verified in code: **the engine is complete and Phase 1 is a
pure UI track with zero engine work.** Thirteen public APIs on `RxAudioPipeline`,
exactly two wired. The damning symptom: `ScreenFieldsPanel.xaml.cs:379` speaks
*"PC Spectral NR on, no noise profile loaded"* while no capture command exists
anywhere — the feature narrates its own broken state with no exit. Full work list
in the queue's wave 2; `project_dsp_controls_design.md` updated with the recheck and
a **training-host correction (ms-02 + NVIDIA, not Mac ARM)**. RNN wants more knobs
and presets once we can train our own.

**Cross-surface sweep:** one worktree (queue-burn trees cleaned up). No sibling-repo
activity — only JJFlex-NG. `for-noel`/`for-claude` unchanged since 08-07, no deltas
to process. Two memory files touched: `project_remote_services.md` (mine) and
`project_jjflexible_connect.md` (00:16, another session absorbing §13/§14 — I
corrected its now-stale "silent failure is an open blocker" line). **Durability
standing, unchanged and still Noel's call: Freight Fate 16 unpushed commits, Civ VI
Access 45.** Both covered by the NAS dev mirror.

**Rigmeter — end of 2026-08-08 (both figures, per the second-seal rule).** Since
local midnight (08-09): 4 commits, 3 files, +438/-1. **Since the previous seal
`6ab1bb88` — the honest session figure: 10 commits, 6 files, +657/-11.** Repo
totals at `31e07ddf`: authored 940 files / 202,787 lines / 1,107,586 words; vendor
188 files / 55,597 lines; combined 1,128 files / 258,384 lines. `docs` is now
51,781 lines across 252 files and is the largest single project by word count
(515k) — tonight was entirely docs and design. Snapshot JSON on NAS at
`historical\stats\2026-08-09-31e07ddf.json`.

**Flags for Noel:**
- `MEMORY.md` compaction **broke even at 16.4 KB** rather than shrinking. It
  absorbed tonight's four new pointers at zero net cost, but the index is mostly
  filenames, which are irreducible. Real reduction means *dropping* entries — a
  judgment call worth doing awake.
- `build-debug.bat` printed `The system cannot find the path specified.` mid-run.
  NAS archive still succeeded and the version stamped correctly (4.1.16.708), but
  something in the script's path handling has drifted.
- `rigmeter` could not resolve a tokei download URL, so code-vs-comment splits are
  unavailable. Line/word counts are unaffected.

**Next session — the transverter test at the radio.** Test card is in this
conversation and in `audio-workshop-plan.md` §6 items 1a/1b. Cheapest first move
needs no XVTR band at all: last night's proven recipe with the ears-slice on
**XVT B instead of XVT A**, at power 1. **Pass/fail is the chipmunk** — detune the
ears-slice down 1 kHz; under front-end overload you get frequency-agnostic envelope
spray (normal voice, which is what misled us twice), but a receiver in its linear
range *must* pitch-shift. If port isolation alone clears the overload, the XVTR
band may not be needed and the feature gets much simpler.

## END-OF-DAY SEAL — 2026-08-07 — THE NIGHTOWL QUEUE-BURN

Branch `track/flexlib-4220`, clean, pushed through `191e5d94` (seal commit
follows). **154 commits today, +17.4k net lines — the largest single day
in the project's history.** Nightly **4.1.16.697** at Dropbox top level
(replaces 536) and NAS `historical\4.1.16.697\x64-debug\`. Testers'
`debug\` folder deliberately still holds **536** — the ensemble build is
untested until Noel's guided run tomorrow. Version build-count jumped
536→697 because the eleven merged track branches carry their commits in.

**What happened:** the entire tactical backlog was burned in one evening
by a background-agent fleet — a new execution model. After an overnight
insomnia session staged eleven worktrees (qb/track-a..k) with committed
TRACK-INSTRUCTIONS, this orchestrator session spawned all eleven track
agents PLUS the rarbox NAT-lab agent as background subagents (Fable:
A/C/D/F/G/H/I/J; Opus: B/E/K), relayed cross-track seams mid-flight, and
ran the eleven-landing merge train the same evening — clean Debug x64
build verified at every stop, four conflicts all resolved per the
agents' own pre-scripted resolutions. Two follow-up finishers (L:
integration tie-ups + changelog stories; M: install manifest +
self-verification replacing the 190MB debug-bundle program dir) also
landed. Full pattern: `memory/project_background_agent_fleet_model.md`.
Landing record + consolidated Needs-Noel: top of
`docs/planning/active/research-queue.md`. Per-track design decisions:
`docs/planning/agile/archive/track-instructions/qb-track-*.md`.

**Headline user-facing wins:** slice identity fixed (press D, get D;
Release All keeps YOUR slice — one root cause, four live symptoms);
Audio Workshop "hear yourself" Audio Check (PttSafetyController-gated,
record-and-playback, loopback on 2-SCU rigs); TX-slice discoverable
(Home field + slice menu); Power dialog with XVTR dBm; connect-failure
honesty (refused vs timed-out, generated router rules, auth-only login
forms); selector roster with favorites/last-seen/dual-homing path choice
(WAN-path discard bug found+fixed); one Keys surface with real rebinding
(legacy editor was orphaned — SaveKeyActionsCallback never assigned);
trace rotation at 256MB parts + crash bundles that actually contain
traces (the 11.7GB "couldn't save a stream" mystery root-caused); radio
output levels in Settings; reboot/firmware on the Radio menu; connect
double-beep on every path; install manifest self-verification.

**Also today:** WireGuard NAT lab LIVE on rarbox (port-restricted
active, client conf in JJFlex-private\natlab, run report committed) —
the source-latch validation rig. CW research round complete (three
memos in docs/planning/research/cw/, copies + cover in for-noel);
**CW pipeline rewrite ratified as the NEXT ARC**, ahead of Connect's
build phase. **Signing + CI track ratified** (evening): adopt the
provisioned Trusted Signing setup via the working Civ VI pipeline —
queued in research-queue Decisions. **Strategic frame captured:** the
infra push serves the eventual "lock JJFlex, all-in on Connect" intent
(memory/project_jjflexible_connect.md). Guided testing doc ready:
`docs/planning/active/nightowl-guided-testing.md` (41 steps, 4
sessions) — Noel runs it TOMORROW with an Oatis window.

**Cross-surface activity (seal sweep):**
- Memory: 7 files touched today — pause-means-whole-lane (new),
  phil/oatis naming (new), roarbox correction (NOT 40-core; ms-02+GPU
  trains), CW keying rewrite update, Connect sequencing intent,
  fleet-model (new), MEMORY.md compacted 17.4KB→~16.6KB.
- Worktrees: eleven qb/* cut, worked, merged, removed same day (l and m
  too). Only the main tree remains. qb/* branches kept on origin.
- Sibling repos: AetherSDR re-pulled by Noel (CW research input). No
  jjf-data / jjflexible-connect activity today.
- Freight Fate: feat/career-1.9, 1 dirty, **16 unpushed** — unchanged,
  Noel's call. Civ VI: main, 2 dirty, **45 unpushed** — unchanged.
- External: rarbox gained the WireGuard NAT lab (additive, UFW 51820/udp
  + wg0 route); Dropbox debug\ = 536 (unchanged), top level = 697
  nightly; NAS gained 4.1.16.697 build + all backup snapshots.
- for-noel: CW research drop added (4 files); May-era docs audited,
  Noel cleared to delete all four (annotations verified absorbed).
- Live testing during the day (Noel + 8600): confirmed Use Now,
  auto-connect announcement, LAN ghost sweep; found the slice-identity
  cluster, TX-slice discoverability gap, dead hotkey editor — all fixed
  by tonight's tracks.

**Next session:** Noel's guided testing run (fresh exe already built,
18:47, manifest verified beside it). Triage findings as they come. Then:
signing+CI mini-track, then the CW design round. Model observations for
staffing live in the AAR and the fleet-model memory.

**Rigmeter snapshot — end of 2026-08-07:** authored 939 files / 202,039
lines / 1.10M words; vendor 55,597 lines; combined 257,636 lines.
Biggest projects: JJFlexWpf 50,611, Radios 30,524. Today: 154 commits,
+20,588 / −3,178 = **+17,410 net** across 147 files (fleet window alone:
119 commits, ~18k lines in ~2 hours wall clock). Yesterday's +4,417 was
the previous benchmark; today nearly quadrupled it.

## END-OF-DAY SEAL — 2026-08-06

Branch `track/flexlib-4220`, clean, pushed through `39bb27b0`. 57 commits
today, +4,417 net lines. Nightly **4.1.16.536** at Dropbox top level
(`JJFlex_4.1.16.536_x64_nightly.zip`, replaces the 390 nightly) and NAS
`historical\4.1.16.536\x64-debug\`. Testers' `debug\` folder deliberately
keeps **517** — the Don-confirmed build — because 536's last change
(RadioRemoved wiring) is untested until morning. Noel chose this split
explicitly.

**Don's verdict on 517: "a winner," profuse thanks.** The sign-in saga is
closed by the operator it locked out. See the pre-compact checkpoint
below for the full rounds-22–27 arc.

**The evening session (post-517, commits `14776662`→`39bb27b0`):**

- **Selector slice shipped and largely confirmed:** Enter-to-connect
  (the list finally honors its own "Press Enter to connect"
  announcement — the first-keypress race from trace 164250 is dead);
  per-account **AutoStartRemote** (remote-first startup, confirmed live
  by Noel); **Use Now** session account override (default untouched;
  picker's Set Default now actually saves); focus lands on a radio ITEM
  after discovery, not the bare list.
- **No-slices clean exit:** connect to a fully-occupied radio now
  speaks who has the slices and backs out on its own (round-27-class
  invisible-dialog deadlock removed from NoSliceErrorHandler); the
  outcome speech is delayed 750ms so it outlives the teardown's focus
  churn; `slice_unavailable` archive outcome finally wired. Mechanics
  proven live (Don's slices were full); announcement retest pending.
- **Remote morphs to Refresh Remote List** (Noel's design: "listed" is
  a state, not a 5-second window): after a successful remote pass, the
  same button (same Alt+R) cycles the WAN session — the only way to get
  a fresh list, since the server sends it once per TLS session — and
  re-discovers. Ghost sweep removes WAN radios absent from a fresh list;
  new static `FlexBase.RadioRemoved` event; selector drops the row and
  speaks "went offline." Confirmed "very quick" live.
- **Bugs killed en route:** cached-WAN-list NRE (checked `myRadioList`,
  dereferenced `radios` — the reopened-selector crash remote-first made
  common); ConnectFailed no longer prescribes an interactive login on a
  healthy session (cycle + silent JWT refresh first); FlexLib's
  `API.RadioRemoved` (17s LAN expiry via RadioListMaid) was never
  subscribed — powered-off LAN radios sat in the selector forever; the
  8600 power-cycle test caught it. Rescan teardown suppressed so
  selector-open doesn't announce the whole list offline.
- **Queue corrections:** PC audio IS auto-enabled on remote connect
  (`FlexBase.cs` ~9875) — the 2026-08-05 note was wrong; Noel's fresh
  ms-02 install disproved it.
- **Connect design input captured (three queue entries):** slice
  brokering (broker knows CAPACITY, not just reachability; radio already
  advertises `available_slices`); two-tier slice-wait (SmartLink camps
  client-side — trace-proven the status stream flows sliceless; Connect
  queues broker-side); messaging is a PLANE (chat is Connect-native;
  presence is free today — and worked live tonight: Don heard "K5NER
  connected" and offered a slice out-of-band). Favorite-radios roster
  queued; dual-homed radios present as "local" (LAN wins the row).

**Cross-surface activity (sweep 21:40):** 7 memory files touched today
(token lineage SHIPPED+CLOSED, remote-admin waivers ratified, 8600
test-mule doctrine, 4.2.18 sequencing update, punch-latch results,
inbox/outbox superseded by for-noel/for-claude/for-don). Parallel
sessions produced `for-noel/2026-08-06-auto-update-research.md` and
`2026-08-06-radio-audio-settings-research.md` plus
`active/signing-track.md` — Noel's reading queue. All six worktrees:
zero commits today. Sibling repos (jjf-data, jjflexible-connect,
hamlib): quiet. Freight Fate: 16 unpushed (unchanged); Civ VI: 45
unpushed (unchanged) — pushing is Noel's call; dev mirror covers
durability. Dropbox: 517 zip+NOTES landed 17:33; 536 nightly tonight.

**NEXT (morning):** 1) Ghost-sweep LAN test on 536: selector open,
power the 8600 off, ~20s, expect "went offline" with zero keystrokes —
then 536 can go to testers' `debug\` if Noel calls it. 2) Queue triage
while Noel reads the Connect protocol documentation
(`for-noel/2026-08-05-connect-protocol-reading-list.md`) — plus the two
new for-noel research docs from today's parallel sessions. 3) Still
open from earlier: busy-radio announcement retest (needs Don's slices
full), Use Now live test, latch validation network, selector slice
remainder (per-radio 1b, Clear Radio Name), build-debug.bat Dropbox
path fix (info.json; publish-nightly took `-DropboxRoot` override
tonight).

**Rigmeter snapshot — end of 2026-08-06:** authored 894 files / 183,746
lines / 966,760 words; vendor 55,597 lines; combined 239,343 lines.
Today: 57 commits, 32 files, +4,608/−191 (net +4,417). Notables:
JJFlexWpf 44,170 lines; Radios 27,631; docs 44,523. JSON snapshot on
NAS: `historical\stats\2026-08-06-39bb27b0.json`.

## EVENING CHECKPOINT — 2026-08-06 (pre-compact #2; not a seal)

Branch `track/flexlib-4220`, clean, pushed through `6b2442d2`. Build
**4.1.16.517** in Dropbox `debug\` (Don's channel) and NAS
`historical\4.1.16.517\x64-debug\`. Don has been messaged; he tests 517
after dinner. His state: NO saved account (his aborted 514 sign-ins never
reached the save), so his first 517 run asks for his password exactly
once (Remember checked by default, spoken "Account saved"), then every
later launch is silent.

**The evening's arc — the SmartLink sign-in saga (rounds 22–27):**
Don's lockout root-caused from his trace: frtest id_tokens live 60
SECONDS; our browser-lineage refresh tokens never returned id_tokens on
refresh; WebView2-profile cookie SSO masked it for months; yesterday's
per-account-profile change (build 468) orphaned the cookie and stranded
Don at the real Auth0 form. Fix shipped and PROVEN live on both machines
(`Token refresh returned new id_token`, ~250ms silent refresh): native
password sign-in (SmartSDR's own ROPG recipe, decompile-verified),
native-first in all four dispatch paths, browser as MFA fallback.
Fought and won en route: focus forcing (WindowFocusForcer, Civ VI Access
AttachThreadInput recipe), keep-foreground watchdog (own-process thieves
only), the ConnectingForm armistice (its 200ms focus-reclaim timer —
built to fight the OLD auth window — now yields while
SignInWindowOpen), the invisible save-MessageBox deadlock (Remember
checkbox on the form; zero dialogs in the post-sign-in tail), the
account-manager singleton (Reset Sign-In was being resurrected by the
rig's stale in-memory copy; now FlexBase.SharedAccountManager), the
empty-ListBox Tab trap in the selector (remote-only users hit it every
launch). Full detail: memory `project_smartlink_token_lineage.md`.

**Also landed today (afternoon):** Radios tab in Settings (per-radio
profiles moved out of Network; radio rename with offline-honesty; Tools
→ Configure Radio), remote-admin waivers (per-radio owner toggles for
remote port/firmware changes, memory `project_remote_admin_waivers.md`),
Reset Sign-In button (Alt+I), name field + remember checkbox on sign-in,
per-radio store BaseDirectory fixed to true startup (was inert at
connect time), changelog sections for all of it.

**NEXT, in rough order:**
- Don's 517 verdict (trace lands in `D:\Dropbox\JJFlexRadio\don\`).
- Queued selector work as one slice: first-keypress race (trace 164250),
  remote-first per account + temporary "use account" button.
- 1b remainder: per-radio IP block, Clear Radio Name (needs 8600 test of
  empty `radio name`), 1c offline diagnostic; then Phase 2 detached ops.
- Latch test on the 8600 (procedure in the mid-day checkpoint below);
  per-radio pinned port now configurable through the real UI.
- `build-debug.bat` Dropbox path is machine-dependent (D:\Dropbox on
  ms-02) — publish steps done by hand today; fix bat to read info.json.

## MID-DAY CHECKPOINT — 2026-08-06 (pre-compact; not a seal)

Branch `track/flexlib-4220`, clean, pushed through `82bb9277`. Build
**4.1.16.497** on NAS (`historical\4.1.16.497\x64-debug\`) — carries the
punch-race fix, the source latch, and the per-radio profile UI.

**Done this session:**
- **Hole-punch validation on the 8600** (rarbox exit node, capture
  `punch-capture-20260806-112030.pcap`, analysis in NAS
  `claude-sync\punch-capture-results-20260806.md`): the punch-race fix is
  CONFIRMED on the wire — TCP punch crossed, TLS up, 226 KB status flowed,
  zero ICMP. New blocker found: the home NAT (**ASUS router**; the AT&T box
  is passthrough) rewrites the radio's UDP source port (40420 → 7604), so
  registration never reached the radio and it FIN'd at its ~10s timeout.
- **Fix committed, UNTESTED: UDP source latch** in VitaSocket (`625bdbae`),
  hole-punch mode only, guarded to the radio's IP. Decompiled SmartSDR does
  NOT have this. An unmodified Tailscale exit node can never validate it
  (port-restricted masquerade) — needs the doorstop DNAT below, a friendly
  NAT (phone hotspot?), or field use.
- **Plan:** `docs/planning/active/barefoot-punch-pathfinder.md` — Phase 1
  network truth bundle → Phase 2 detached ops (the 4.2.0 gate) → Phase 3
  test-all. Two research agents delivered (docs in `for-noel/`).
- **Phase 1a DONE:** serial-keyed store `Radios/RadioConfig.cs`
  (`radios\<serial>\config.xml`); `sendRemoteConnect` resolves per-radio
  profile → legacy account → radio-reported (Auto); profile stub written on
  every successful WAN connect. **Phase 1b slice 1 DONE:** "Per-radio
  connection profile" group atop Settings→Network — picker (offline,
  editable), Auto/ForwardOnly/HolePunch, fixed punch port, no gates.
- **Research + decisions:** auto-update is ~80% built with two silent
  killers (helper exe never ships; client/server manifest schemas diverged —
  fix BEFORE first R2 publish). Noel: **CI + signing precede the updater
  rehearsal**; signing scope = installers + deltas + helper
  (`signing-track.md`, start condition met). Audio: radio-audio picker
  migration researched (device identity must survive reshuffles); Audio
  Workshop hear-yourself conversation queued (TXMonitor facts verified;
  Don's transverter-port loopback intel captured).
- **Memory updated:** 8600 is the test mule for everything, Don's station is
  production-only; Don's firmware already current (4.2.0 gate = detached ops
  + 8600 downgrade cycle); review folders are for-noel/for-claude/for-don
  (inbox/outbox superseded); hole-punch memory refreshed with today's
  findings.

**NEXT — latch test (unblocked; needs Noel seated):**
1. Laptop: run 4.1.16.497, Settings → Network → Per-radio connection
   profile, radio `4925-1213-8600-6245`, fixed hole-punch port **40420**,
   Save. Tailscale exit node rarbox ON, LAN access OFF.
2. ms-02: `ssh ner@rarbox.macaw-jazz.ts.net` (1Password agent, enabled
   today). Doorstop BEFORE the test (radio's punch UDP arrives from a
   rewritten source; this forwards it): `sudo iptables -t nat -A PREROUTING
   -i eth0 -p udp -s 162.200.48.84 --dport 40420 -j DNAT --to-destination
   100.94.248.61:40420` (laptop tailnet IP; add a matching FORWARD accept if
   needed). tcpdump capture per the claude-sync runbook. DELETE the rule
   after (`-D` mirror image).
3. Success looks like: trace line `source latch — radio UDP arrives
   from ...:7604`, then `UDP registration succeeded — VITA data flowing`,
   audio that persists past 10 seconds.

**NEXT — 1b remainder:** per-radio IP settings block (reachable from Radio
Setup AND the per-radio box; tab-SKIPPED when not connected, full when
connected), offline network diagnostic (`RunNetworkDiagnosticAsync` gate),
then retire the old tier-ladder gating.

## END-OF-DAY SEAL — 2026-08-05: Don's radio reachable at last; four FlexLib-layer bugs killed

**Window sealed:** 2026-08-04 midday through 2026-08-05 ~22:00. The Aug 4→5
marathon (through 02:45) was never sealed separately, so this entry covers
both. Branch `track/flexlib-4220`, everything committed and pushed to
`origin` (HEAD `376e3fc9`).

**The headline: JJ Flexible connects to Don's FLEX-6300 and plays audio.**
That station is at Tony's — Don owns the radio and SmartLink account, Tony
owns the site, router and ISP relationship (new memory:
`project_don_radio_lives_at_tonys.md`; several sessions had been treating
them as two separate problems). Proof in trace `20260805-210001`: TLS 1.2
negotiated, `fwdTcp=True fwdUdp=True` from the radio's own probe, "UDP
registration succeeded — VITA data flowing", `start_call` success in 3.8s,
active slice, `PCAudio:True`.

**Bugs root-caused and fixed today (34 commits, +2,406/−233):**

- **Hole-punch race** (`75636860`) — root-caused from a rarbox pcap: the
  radio punches UDP 80ms after TCP accept and gives up at ~904ms with a
  graceful FIN; our first UDP waited for the full TLS+app handshake
  (~992ms) and lost by two milliseconds. Now punches before the TCP
  connect. **UNTESTED against a real punched connection — first job
  tomorrow.**
- **VitaSocket ICMP suicide** (`1d037d3a`) — vendor 4.2.x called
  `Dispose()` from every catch site, so one ICMP bounce during the punch
  window silently killed the whole UDP data plane. Plus `SIO_UDP_CONNRESET`
  and a `TraceSink` so this subsystem finally narrates itself.
- **TLS fallback that could never succeed** (`b83cc7a9`) — the TLS 1.2
  retry reused the poisoned socket. Any radio too old for TLS 1.3 was
  unreachable over SmartLink. Now dials a fresh socket per attempt. This
  is JJFlex's own wrapper, not vendor code; Noel's 8600 masked it by
  negotiating 1.3 on the first try.
- **SmartLink account identity swap** (`c0b392f6`, `5dda1045`) — asking to
  sign in as Don returned Noel's account, silently, because WebView2 has
  one shared cookie store. Now forces a fresh session on account switch and
  refuses a token whose email doesn't match, out loud.
- **Per-account browser profiles** (`1957420b`) — WebView2 multi-profile
  (one user-data folder, named profiles) instead of the March per-folder
  approach that deadlocked and was reverted.
- **Radio picker, three bugs** (`abbfdabf`, `c9c2e316`, `d193637d`) — the
  list reordered itself once a second under the user's fingers; arrow
  announcements went silent (a regression I introduced mid-day, using
  `IsFocused` where WPF puts focus on the item container); remote radios
  now sort first and rows say "local"/"remote" instead of a serial.
- **Phantom 80-second hang** (`2b415e70`) — SmartLink sends its radio list
  once per session; re-entering waited 10s for one that never comes, twice,
  with a retry. Now uses the cached list.
- **Merged `track/small-fixes-4220`** — five finished fixes from a parallel
  session that were sitting unpushed: the full 39-site ActiveSlice NRE
  sweep, profiler `failureReason` reentrancy, spoken firmware-upload
  failure, registration retry, crash-dump retention.

**Root cause of the Don blockage was not ours:** a router passthrough rule
(external 4992 → internal 4992) shadowing the correct translation, so
external traffic reached the radio's *plaintext* control port. Proven by
reading the greeting banner from outside — which also meant Don's
unencrypted control channel was internet-exposed. Deleting that rule fixed
it. Correct config is external(any) TCP → internal 4994, UDP → internal
4993. **I asserted the wrong ports from memory earlier, then "corrected"
myself wrongly by generalizing FlexLib's LAN constants** — recorded in
`feedback_never_assert_config_values_from_memory.md`.

**Designed, not yet built:** detached operations (firmware + registration),
two research memos plus a merged plan in `docs/planning/active/`. The key
finding is that `API.IsGUI = false` is the whole "detached" trick, and that
the radio reports real upload progress that SmartSDR ignores in favour of a
fixed 360-second animation — our progress bar can be genuinely accurate.

**Cross-surface activity:**
- `JJFlex-NG` (main worktree): 34 commits, pushed.
- `jjflex-small-fixes`: 13 commits from a parallel session, merged here and
  pushed to origin.
- `jjflex-dialogs`: uncommitted `TRACK-INSTRUCTIONS.md` carrying eight new
  items filed today (10 network identity card, 11 login live regions, 12
  session-scoped account switch, 13 advisory wording, 14 arrow escaping the
  list, 15 announce active account, 16 audio device pickers, 17 "see the
  message" dead ends). Untracked — preserved only by the dev-mirror backup.
- Other worktrees (braille, flexlib-42, multi-radio, rename): idle.
- Freight Fate: 16 unpushed commits, 1 dirty, no activity today. Civ VI
  Access: 45 unpushed, 2 dirty, no activity today. Pushing those remains
  Noel's call.
- Memory: 7 entries written or updated (Don-at-Tony's, config-values
  lesson, Connect protocol requirement, feedback-session trace selection,
  distribution-channel path + sharing correction, connect earcon, index).
- External: rarbox used for the packet capture (tcpdump installed, /tmp
  cleaned); pcap and analysis archived on the NAS.
- A protocol-spec effort for JJ Flexible Connect started this evening in a
  separate session; `docs/planning/for-noel/2026-08-05-connect-protocol-reading-list.md`
  is its artifact here.

**Deliberately NOT done:** the Dropbox nightly broadcast. Distribution is a
confirmed act, and tonight's build went to Don individually instead
(`D:\Dropbox\JJFlexRadio\don\JJFlex_4.1.16.478_x64_debug.zip` + notes
written in operator language). **Dropbox on ms-02 is `D:\Dropbox`, not the
`C:\Users\nrome\Dropbox` path CLAUDE.md documents** — and the whole
`JJFlexRadio\` tree is group-shared, so "just put it in Dropbox" means the
root plus a share link.

**Tomorrow:** (1) test the hole-punch fix for real — rarbox exit node,
runbook on the NAS; (2) set Don's radio static at 192.168.203.112 once Tony
supplies gateway and netmask; (3) build the detached-operations engine;
(4) auto-update is the highest-leverage remaining feature per Noel — every
build today cost a manual copy.

### Rigmeter snapshot — end of 2026-08-05

- Authored: 885 files, 179,240 lines. Vendor: 188 files, 55,569 lines.
  Combined: 1,073 files, 234,809 lines.
- Largest authored areas: JJFlexWpf 43,313 · docs 42,607 · main_app 33,329
  · Radios 26,263.
- Today: 34 commits, 18 files, +2,406/−233, net +2,173.
- Since 2026-07-20 on this branch: 87 commits, +16,724/−3,641, net +13,083
  — of which the FlexLib 4.1.5 → 4.2.20 vendor leap is +4,986/−2,811.
  Authored-only: +11,521/−767.
- Structured snapshot: `historical\stats\2026-08-05-376e3fc9.json`.

## RESUME HERE — 2026-08-04 midday checkpoint (orchestrator, pre-compact): advisories reworked, tracks B/C2 launching

Working session, not a seal. Branch `track/flexlib-4220`, 6 commits today:
`0dcb8f3d` (NoAccount registration prompt + connect-time firmware advisory),
`29a45373` (AdvisoryDialog: read-only-edit bodies, Open Radio Setup deep link,
persisted don't-show-again via `AdvisorySuppression`), `bb43da4a` (tactile
8400/8600 jack directions in registration preflight — MIC has no PTT, FHM-3
needs both plugs), `dbd60f60` (signing track plan → `docs/planning/active/signing-track.md`),
`74228f3a` ("no SmartSDR needed" advisory text + `docs/planning/active/unattended-mode.md`
design), `020028fc` (auto-connect now shows ConnectingForm — earcons/speech/cancel).

**State right now:**
- Noel is spawning Track B (Opus, `C:\dev\jjflex-rename`, branch
  `track/rename-jjflexible`) and Track C2 (Opus, `C:\dev\jjflex-dialogs`,
  branch `track/dialog-sweep`, ff'd to `74228f3a`). Instructions in each
  worktree root. C2 holds its MessageBox sweep until Noel's verdict on
  AdvisoryDialog (he tests tonight).
- **Exe on disk is STALE (last night's)** — Noel's running app locks the
  output dir. When he closes it: `dotnet build JJFlexRadio.vbproj -c Debug
  -p:Platform=x64`, verify timestamp, then he tests: advisories → SmartLink
  sign-in (Switch Account in radio picker) → register (FHM-3 both plugs: TRS
  → MIC, RCA → PTT; or CW key in KEY) → firmware rehearsal → network steps.
- **This session next (after tracks spawn):** work the two research-queue
  items queued 2026-08-04 — auto-connect announcement inversion ("autoconnect
  enabled" spoken when OFF, silent when ON; desired: announce only when ON,
  with radio name) and radio nickname rename exposure in Radio Setup.
- **Then:** merge B into `track/flexlib-4220` when it reports done (clean
  build after), merge C2 when done, cut signing track worktree per
  `signing-track.md` (needs Noel for az login). NEVER merge main into this
  branch (revert trap — Radio.cs must stay ~15.2k lines).
- New feedback memory: `feedback_orchestrator_files_work_to_tracks.md` —
  "add to tracks" means file it, don't implement inline in orchestrator.

## RESUME HERE — 2026-08-03 SECOND SEAL (late evening): 4.2.20 substrate live, R2 firmware hosting live, regression cleared

> **Two seals ran on 2026-08-03.** The first (`7a1b9a11`, 02:09) closed the session
> that ran from 08-02 into the early hours. This one closes the 16:51–23:20 daytime
> and evening session. Everything below the "Cross-surface activity" heading is the
> delta since `7a1b9a11`, not the whole calendar day.

Supersedes items 2, 3, and 4 of the "Next session" list below — all three happened tonight:

- **Branch `track/flexlib-4220`** (4 commits: `b2d75f63` vendor drop, `a73a74c3` registration detection, `5459450c` publish script + rehearsal doc, plus GPS dialog work earlier). FlexLib 4.2.20 via 3-way merge from `track/flexlib-42`'s patched tree — zero conflicts, procedure recorded in `MIGRATION.md`. Radio.cs = 15,268 lines. R5 MMCSS diagnostic reverted to vendor stock; 4.1.x short-read patch obsolete (4.2.x uses CopyToAsync).
- **Station-name regression FAILED to reproduce**: 8600 (fw 4.1.3, parseable) + 4.2.20 lib on LAN → `station=k5ner` registered instantly, wire-verified. Trigger narrowed to the unparseable-firmware case. Tuesday's firmware update removes that condition from Don's radio.
- **R2 firmware hosting LIVE**: all four images (4.2.20 + 4.2.18, both families) at `data.jjflexible.radio/firmware/` with manifest; every URL byte-count-verified. Blobs upload via `publish-firmware-to-r2.ps1` (manifest-verified, 1Password CLI creds); manifest rides `nromey/jjf-data` git → Action sync. Sync excludes `*.ssdr` (GitHub 100 MB limit — blobs never enter git).
- **Registration detection shipped**: `FlexBase.QuerySmartLinkRegistrationAsync` asks the SmartLink server (the radio cannot answer — probed exhaustively). Post-connect suggestion (speak + message box, once per radio per run) + honest Radio Setup step-2 status.
- **Update policy decided** (memory: `project_sprint29_updater_vision.md` 2026-08-03 section): app = Chrome model (auto-download, message box, install on close); firmware = notify-only, never auto-install, `breaking` flag in manifest schema.
- **Tuesday homework answered**: no stepping-stone enforced for cross-major firmware jumps (community-verified v2.12.1→4.x direct); stale radio profiles are the hazard, factory reset is the cure not a preventive; stuck-at-100% = power cycle, not brick.

**Tomorrow's plan (Noel's sequencing):** (0) **wire local Trusted Signing into `build-installers.bat`** — the Azure side is ALREADY PROVISIONED (account `nromey`, profile `romeycert`, eastus; working OIDC pipeline in `C:\dev\Civ-vi-access\.github\workflows\release.yml` — discovered tonight, it was built for Civ VI during the JJFlex gap). Local hook = `az login` + `Invoke-TrustedSigning` PS module signing exe + NSIS installers; Noel needs click-by-click steps and may need to grant his user the Certificate Profile Signer role. Gets Tuesday's installer SIGNED — no SmartScreen scare on Tony's machine. See `memory/project_microsoft_trusted_signing.md` (updated tonight). Then: (1) dress rehearsal per `docs/planning/active/firmware-dress-rehearsal-2026-08-03.md` — registration + firmware 4.1.3→4.2.20 on the 8600; (2) hole-punch testing for Don's path; (3) once Don's radio is reachable, 1Password service account on roarbox (Noel has free-for-life 1PW with enterprise features). Tuesday build decision (4.1.5 vs 4.2.20) rides on how the rehearsal goes. Tuesday delivery: RIM copy-paste primary, R2 URL fallback (upload installer to `installers/` in the bucket at build time). Note: Civ VI Access also has a working GitHub-Releases auto-updater (`GitHubReleasesClient.cs`) — in-house reference for the Sprint 29 updater.

### Cross-surface activity — second seal of 2026-08-03

- **`JJFlex-NG`** — 13 commits since `7a1b9a11`, 56 files, **+5,736 / -2,858**. Almost all of that volume is the vendor drop; **excluding `FlexLib_API/` the authored delta is 13 files, +773 / -52**. `main` advanced to `a6ff9f3b` (GPS dialog speech work), then `track/flexlib-4220` branched off it at `b2d75f63`. Both branches pushed to `origin`; working tree clean. Content: two CLAUDE.md installer-naming corrections, two GPS receiver-module corrections, the firmware-download ProgressBar, the CLAUDE.md FlexLib-version correction, two GPS dialog speech-throttling commits, the 4.2.20 vendor drop, registration detection, the R2 publish script plus the dress-rehearsal doc, and two Agent.md notes.
- **`nromey/jjf-data`** — one commit, `2f68e2a` at 21:51: firmware manifest for 4.2.20 + 4.2.18, with `*.ssdr` excluded from the sync so blobs never enter git (GitHub's 100 MB limit). Pushed, clean, zero unpushed. Rigmeter does not see this repo.
- **`jjflexible-connect`** — no commits today; clean, zero unpushed. Scaffolded during the *first* seal's session, so it appears here only as a surface now being swept.
- **Worktrees** — `jjflex-braille`, `jjflex-flexlib-42`, `jjflex-multi-radio` all idle. Each carries one uncommitted `TRACK-INSTRUCTIONS.md`; that is worktree scaffolding, not work in progress.
- **Freight Fate** — **7 commits today**, the busiest non-JJFlex surface. Four in the morning from Orinks (clipboard read/write on Linux, the save-restore PR #146 merge, a roadmap doc on the mid-drive-quit gaps that fix leaves open). Three in the evening authored here: the stop bar's steady tone always stopping and sounding calmer (22:20), the merge of Josh's 1.9 release train covering 1.8.6.1 through 1.8.7 (22:40), and `feat/career-1.9` merged into `feat/career-2.0` (22:58). Sits on `feat/career-1.9` with **16 unpushed** and one dirty file (`docs/user-manual-1.9-draft.md`).
- **Civ VI Access** — no commits today; `main`, 2 dirty (`docs/HANDOFF.md` modified, `docs/CAMM_PORTFOLIO_STRATEGY.md` untracked), **45 unpushed**. It was still load-bearing tonight: the Trusted Signing discovery came *out* of this repo, whose `.github/workflows/release.yml` is the working OIDC pipeline JJFlex will copy. The unpushed counts on both projects are unchanged from the 08-01 and 02:09 seals; the dev mirror preserves their `.git`, and **pushing stays Noel's call** because both have outside contributors.
- **Memory** — 12 files touched today, **9 of them after the 02:09 seal**: `project_gps_gnss_oscillator_facts` (second correction — the two receiver modules are mutually exclusive, which dissolves the "which jack feeds which receiver" ambiguity entirely), `project_hole_punch_wiring_gap`, `project_flexlib_exact_firmware_version_pin`, `project_firmware_update_transport_protocol` (**the 8400 is `RadioPlatform.BigBend` and takes the FLEX-9600 image, not the 6x00 image** — an earlier draft had it wrong, and acting on that would have sent the wrong firmware to a radio), `project_flexlib42_branch_merge_trap` (the 4.2.20 procedure that worked), `project_flexlib_4218_station_name_regression` (step 5 executed — see below), `project_sprint29_updater_vision` (the two update contracts), `user_1password_free_for_life` (**new**), and `project_microsoft_trusted_signing` (the PROVISIONED section). Plus the MEMORY.md index.
- **Infrastructure** — **R2 firmware hosting went live tonight**: four images (4.2.20 and 4.2.18, both families) at `data.jjflexible.radio/firmware/` with a manifest, every URL byte-count-verified. NAS reachable throughout; memory snapshotted across all 10 project trees (primary 429.8 KB), Claude state 984 files / 424.5 MB raw → 185.1 MB compressed, private docs 112 files, dev mirror completed. Dropbox `JJFlexRadio\` is **still empty**.
- **Nightly promotion skipped, deliberately.** `build-debug.bat` never ran, so there is no zip to promote — the newest on NAS is from 5/9. The stronger reason to skip: HEAD is on `track/flexlib-4220`, carrying the same 4.2.x substrate class that produced May's station-name regression. That substrate earns a tester-facing label after the dress rehearsal, not before it.
- **Docs and scripts** — `docs/planning/active/firmware-dress-rehearsal-2026-08-03.md` (new), `MIGRATION.md` gained the 4.2.18→4.2.20 3-way-merge procedure, `publish-firmware-to-r2.ps1` added at repo root, CLAUDE.md corrected twice (installer naming across five instances, and the stale FlexLib version line).

### Rigmeter snapshot — end of 2026-08-03 (second seal)

- **Grand totals:** authored 867 files / 174,911 lines / 892,604 words; vendor 188 files / 55,414 lines; combined 1,055 files / 230,325 lines / 10,174,334 chars.
- **Largest projects:** JJFlexWpf 41,997 · docs 40,353 · main_app 33,024 · Radios 25,810 · JJLogLib 5,807 · tools 5,062 · JJFlexUpdater 2,758 · JJFlexControl 1,959.
- **Vendor:** FlexLib_API **50,384** (up from 48,227 at the 02:09 seal — that +2,157 is the 4.2.20 drop) · PortAudioSharp 3,949 · P-Opus-master 1,081.
- **Authored by category:** code 114,995 · docs 40,923 · text_data 12,322 · build 6,671.
- **Languages:** C# 86,250 (75.0%) · VB 18,791 (16.3%) · XAML 5,657 (4.9%) · Python 4,297 (3.7%).
- **Docs-to-code ratio:** 0.36. Stack-of-printed-pages height 14.0 inches. 82.2 braille volumes; 99.2 hours read aloud at 150 wpm.
- **Today, both seals combined (since midnight):** 19 commits, 58 files, +7,340 / -2,910.
- **This seal only (since `7a1b9a11`):** 13 commits, 56 files, +5,736 / -2,858 — or 13 files, +773 / -52 with the vendor drop excluded.
- NAS snapshot: `historical\stats\2026-08-03-3e934fe9.json`.
- **Scope caveat:** rigmeter measures `JJFlex-NG` only. It does not see `jjf-data`, `jjflexible-connect`, or Freight Fate's seven commits, so the day's true output is understated.

## PREVIOUS — 2026-08-03: Radio Setup UI built end to end; registration, hole-punch, GPS and firmware all reachable; 8600 unboxes today

**Context.** Noel's FLEX-8600 (with factory-calibrated GPSDO) is still boxed and gets connected today. Don's 6300 is at Tony's in the Adirondacks; Tony is on site **until August 7**, and Noel remotes into Tony's machine **Tuesday** to install JJ Flex and update Don's firmware. That Tuesday window is the only one — Don will never have physical access, and firmware update is LAN-only by protocol.

**Everything built over 2026-08-02/03 is untested against hardware.** Nine commits, 18 files, +3,908/-52 since the 8/01 seal. Debug x64 builds clean; exe verified fresh.

### Landed — all reachable from Settings now

- **Radio Setup tab, seven steps** — connect → register → firmware → fixed address → way in from the internet → check from outside → restart. Each step carries a live status line, so it doubles as a status board on re-entry. Deliberately a checklist, not a modal wizard: heading navigation gives random access to a single step. Status controls use **semantic** names (`SetupAddressStatus`) not positional ones, so inserting a step stops renumbering code.
- **SmartLink registration** (`FlexBase.PreflightSmartLinkRegistration` / `BeginSmartLinkRegistration` / `BeginSmartLinkUnregistration`). `WanRegisterRadio` existed in FlexLib and **JJ Flex never called it** — a virgin radio could not be registered without SmartSDR. Progress reports through `WanOwnerHandshakeStatus`; the key-the-mic prompt speaks at **Critical** verbosity because missing it times the attempt out. Unregister is present but heavily guarded.
- **Firmware, complete path** — download from the data provider *or* choose a local file; preflight (size, SHA256, Mox, other-clients); confirm; send. **`WatchFirmwareUpdateAsync` is the interesting piece**: FlexLib gives no completion callback, so instead of waiting to be told, it polls `API.RadioList` by serial. Discovery packets carry the firmware version and arrive with **no connection**, which is what lets it see across the reboot. Distinguishes three outcomes — verified / came-back-unchanged (rejected) / never-left (upload did nothing) — where a callback would have said "done" to all three. Runs on a background task that outlives the dialog and speaks the result at Critical.
- **`JJFlexUpdater/Firmware/`** — `FirmwareManifest` + `FirmwareCatalog`. Separate document from the app manifest since radio firmware and JJ Flex releases move independently. Numeric version compare (string compare makes 4.2.9 beat 4.2.20). Downloads to `.partial`, moves into place only after SHA256 matches. Endpoint: `https://data.jjflexible.radio/firmware/manifest.json`.
- **GPS / GNSS** — `Tools → GPS and Reference`. Live view that follows a fix being acquired; only re-announces when the summary text changes. Reference oscillator selectable.
- **Network tab** — hole-punch port (pick random / clear / save; blank = fresh port per connect, recommended), a "what the radio reports" readout written as sentences because it is read aloud, and enforce-private-IP (reads back from the radio rather than trusting the click).
- **`RadioMaintenance.RebootWithConfirmation`** — extracted so the `globals.vb` hotkey and the new Settings button cannot drift.
- **Fixed:** `SettingsDialog.xaml` UPnP help text (the *radio* does UPnP; JJ Flex cannot enable it); `RunNetworkDiagnosticAsync` no longer requires a connected radio (it only ever needed a serial + session — requiring a connection made it useless in the one case it exists for).

### Reference facts established

- **FlexLib pins an EXACT firmware version** (`FirmwareRequiredVersion.cs`, ours reads 3.3.32.8203) and flags any mismatch as `UpdateRequired` — but **nothing in `Connect()` consults it**. A factory-fresh radio on much newer firmware should still connect; it just presents as needing an update. FlexRadio's own bypass is a marker file at `%APPDATA%\FlexRadio Systems\smoothlake_dev` (contents never read). Wrapped as `FirmwareVersionCheckBypassed` / `CreateFirmwareVersionCheckBypass`.
- **GPSDO and GNSS are independent presence flags**, but `enum Oscillator` has only auto/external/gpsdo/tcxo — **no `gnss` value**. A radio with both reads as "gpsdo". **Nothing in the API maps a receiver to a physical antenna connector**; the dialog says so rather than guessing.
- **NEVER `git merge main` into `track/flexlib-42`.** Main carries the 5/15 revert, so the merge replays it and **silently deletes the 4.2.18 vendor drop** — git reports a clean merge. Proven and aborted this session. Check `wc -l FlexLib_API/FlexLib/Radio.cs`: **15,212** = 4.2.18 intact, **14,471** = reverted to 4.0.1. Re-apply the drop on top of main instead.
- **The 4.2.18 station-name regression has a confound nobody has separated.** It was only ever seen against Don's 6300, whose firmware 4.2.18 logged as `0.0.0.0` — unparseable. **FlexLib 4.2.18 has never run against a radio on matching 4.2.x firmware.** The 8600 is the first opportunity.
- **Self-contained confirmed** — 367 files with `coreclr/hostfxr/hostpolicy/clrjit`. Tony's machine needs no .NET install, which is what makes Tuesday tractable.
- `origin` fetch refspec was pinned to a single stale branch, so `origin/main` did not exist locally and push state was invisible. Restored to `+refs/heads/*:refs/remotes/origin/*`.

### Next session — start here

1. **Connect the 8600.** Discover → register → confirm nothing is broken. Read all seven Radio Setup statuses before touching anything; step 3 says whether firmware even needs changing.
2. **Then the 4.2 experiment** — cut a fresh branch off main, re-apply the `flexlib4218/` drop (TLS wrapper + `SendUpdateFile` short-read patch per `MIGRATION.md`), and see whether the station-name regression reproduces against matching firmware.
3. **Firmware files → R2**, then Claude writes the manifest. **Host older versions too** — if Don's 6300 needs a stepping stone Tuesday, the intermediate image must be a URL, not a file in Memphis. Known gap: the manifest holds many versions but `BestImageFor` only offers the newest; a version picker is needed, or use "Choose a file instead".
4. **Homework before Tuesday:** confirm from FlexRadio release notes whether Don's firmware can jump straight to current. Single most likely thing to go wrong.
5. **Tuesday build** — Release installer, not the Debug zip. Decide 4.0.1 vs 4.2 based on how (2) goes; don't gamble the one window.
6. Deferred: firmware-floor *policy* (agreed: per-feature floors surfaced in Feature Availability, **not** a hard "won't run" gate — that would strand exactly Don's case). Test later by downgrading the 8600, but **not before** the clean-firmware baseline is collected — and check with Flex first whether a downgrade touches GPSDO calibration.

### Rigmeter snapshot — end of 2026-08-03

- **Grand totals:** authored 865 files / 174,134 lines / 886,462 words; vendor 180 files / 53,257 lines; combined 1,045 files / 227,391 lines / 10,052,176 chars.
- **Largest projects:** JJFlexWpf 41,750 · docs 40,231 · main_app 32,750 · Radios 25,700 · JJLogLib 5,807 · tools 5,062 · JJFlexUpdater 2,734.
- **Vendor:** FlexLib_API 48,227 · P-Opus-master 1,081.
- **Docs-to-code ratio:** 0.36. Stack-of-printed-pages height 13.9 inches.
- **Session activity (since the 8/01 seal `67ff2bf3`):** 9 commits, 18 files, **+3,908 / -52**. Post-midnight `today` view alone: 5 commits, 7 files, +1,562/-66.
- NAS snapshot: `historical\stats\2026-08-03-659cb988.json`.

### Cross-surface activity

- **`JJFlex-NG` main** — 9 commits. Mine: the Radio Setup / registration / firmware / GPS / network work above. **Other window:** JJ Flexible Connect design sections 10–12 (spectrum + IQ recording + sample-stream boundary; build order + capability tiers + multi-radio dev model; sonification method + capture corpus) into `docs/planning/vision/cookie-sked-keydown.md` (+650), plus host-agent architecture amendments and README corrections.
- **NEW repo `C:\dev\jjflexible-connect`** — scaffolded (`9e3897a`, `JJFlexible.Connect.slnx` + `src`). Clean, pushed. Connect has left the planning tree and become real.
- **Worktrees** — `jjflex-braille`, `jjflex-flexlib-42`, `jjflex-multi-radio` all idle. `flexlib-42` verified intact at 15,212 lines after the aborted merge; one uncommitted `TRACK-INSTRUCTIONS.md` drift.
- **`AetherSDR` 20 commits, `Hamlib` 1** — both **upstream syncs**, not authored work (PR merges, 0 unpushed). Reference clones tracking upstream.
- **Freight Fate** — `feat/career-1.9`, 1 dirty, **16 unpushed**, no activity today. **Civ VI Access** — `main`, 2 dirty, **45 unpushed**, no activity today. Unchanged from the 8/01 seal; pushing remains Noel's call.
- **Memory** — 8 files touched. Mine: `project_gps_gnss_oscillator_facts`, `project_flexlib_exact_firmware_version_pin`, `project_flexlib42_branch_merge_trap`. **Other sessions:** `project_ts590_tester_pool` (a charity, via a man named **Gary**, subsidises ~half the cost of TS-590SG radios for blind operators — the installed base is concentrated *and growing*, which raises the value of TS-590 Hamlib work), `project_jjflexible_connect`, `project_trace_persistence_design` (marked **SHIPPED**, verified in `JJTrace/`), `reference_claude_code_resume_on_windows`.
- **Infrastructure** — NAS reachable; memory (10 projects), Claude state (981 files / 183.4 MB), private docs (111 files) and dev mirror all snapshotted. Dropbox `JJFlexRadio\` is **empty** and no `build-debug.bat` ran, so no nightly to promote — step 1 skipped deliberately.

---

## RESUME HERE — 2026-07-31: hole-punch wiring gap found and fixed; reboot hardened; firmware Phase D core + static IP landed (COMMITTED on `main` in the 2026-08-01 seal)

**Context.** Don's antennas came down in NYC; his 6300 is now at a friend's (Tony's) place in the Adirondacks — great location, zero noise, real antenna. Tony is on-site and reachable, and his ISP requires a phone call to change anything on the router (they will do it, it's lead time not a block). The immediate goal is **connectivity so Don can operate**, not firmware. Firmware can wait for a shipped GL.iNet router or Pi and someone with a laptop.

**The headline — hole punch was dead, and it's very likely why Don can't connect.**
`Radio.NegotiatedHolePunchPort` reads like FlexLib fills it in from a server handshake. It doesn't: it's initialised to `-1` and **never assigned anywhere in FlexLib**, in either 4.0.1 or 4.2.20, while being *read* by `Radio.Connect` and the `VitaSocket` ctor. The decompiled SmartSDR 4.1.3 client shows the client is expected to pick the port itself (`random.Next(25000, 65000)`) and advertise the same number. JJFlex never set it, and branched on local account `ConnectionMode` instead of the radio's own `RequiresHolePunch`. Fixed in `FlexBase.sendRemoteConnect`. **Untested against a real NAT.** Full detail in `memory/project_hole_punch_wiring_gap.md`.

### Landed this session (committed 2026-08-01; see that seal entry)

- **Hole punch fix** — `Radios/FlexBase.cs`. Branches on `r.RequiresHolePunch`, assigns `r.NegotiatedHolePunchPort`, configured-port-else-random per connect (fresh port avoids stale NAT mappings). Added `hole_punch_port_selected` profiler event + trace lines.
- **Reboot hardened** — `globals.vb` + new `JJFlexWpf/Dialogs/ConfirmRebootDialog.xaml{,.cs}`. Presence gate deliberately **removed** (Noel's call: reboot is the primary remote-recovery tool; locking a remote owner out is worse than a guest rebooting after an explicit warning). Fixed a silent no-radio path, added a confirmation that *names* the stations it will disconnect, added a progress announcement, and fixed a real UI-freeze bug (`rebootThread.Join()` immediately after `Start()`).
- **New `FlexBase.OtherConnectedStations`** — reusable; the inline copy in the no-slices error path now uses it.
- **Firmware Phase D core** — `FlexBase.PreflightFirmwareUpdate` (size + SHA256 + Mox + other-clients checks), `BeginFirmwareUpdate`, `IsInRecoveryState`. Plus a **vendor patch** to `FlexLib_API/FlexLib/Radio.cs`: `Private_SendUpdateFile` read the whole image with one un-checked `stream.Read` — a short read would stream a partially-zero firmware image. Now loops and throws on early EOF. Re-apply after any FlexLib upgrade.
- **Static IP** — `FlexBase.PreflightStaticIp` (contiguous-netmask check, network/broadcast rejection, gateway-same-subnet, and a lock-yourself-out warning when the proposed address isn't on the subnet the radio is currently reachable on), `ApplyStaticIp`, `RevertToDhcp`, `SuggestStaticFromCurrent` (refuses over SmartLink — `theRadio.IP` is not the radio's LAN address on a WAN connection), and `EnforcePrivateIPConnections`.

### Next session — start here

1. **Decide branch vs commit.** All of the above is uncommitted on `main`, including a vendor patch. Also a stray untracked `_nul` to delete.
2. **Build the UI.** Nothing above is reachable from Settings yet. Agreed design: build each setting as a reusable UserControl, host in **both** the Network tab and a new **Radio Setup** tab. Radio Setup is an **ordered, numbered checklist with live status per step** ("Step 3 — Remote power: disabled"), NOT a modal next/back wizard — heading navigation gives screen-reader users random access, and a checklist decouples cleanly from future per-radio-class setup. A true first-run "Box to QSO" wizard comes later and reuses the same controls.
3. **Firmware work.** Extract `.ssdr` images from the SmartSDR installers (`FLEX-6x00` for Don's 6300, `FLEX-9600` for Noel's BigBend 8600), hash them, define the manifest, publish to R2 via the `jjf-data` GitHub Action pattern. Then model→filename resolution + version compare + download/verify/upload UI. **Verify from the 4.2.20 release notes that a direct jump from Don's 4.1.15-era firmware is supported with no intermediate step.**
4. **Known small items:** fix `SettingsDialog.xaml:398` help text (claims JJ Flex does UPnP — the *radio* does); consider loosening `RunNetworkDiagnosticAsync` to work without a connected radio so it can diagnose the can't-connect case; optional client-side "last observed restart" per serial (FlexLib exposes no uptime).

### Reference facts established this session

- **FlexLib 4.2.20** (June 2 2026) changes exactly two files vs 4.2.18 — `Radio.cs` (defensive try/catch around VITA dispatch + a post-firmware-reboot keepalive fix) and `RXAudioStream.cs` (Opus stale-packet lockout). `Discovery.cs` is byte-identical; **neither of our blockers is fixed**. Worth taking anyway. Normalise line endings before diffing vendor drops or everything looks changed.
- **No Wake-on-LAN on any Flex series.** REM ON RCA jack only, and it must be enabled in software first (`remote_on_enabled`). `radio reboot` is the **only** power command in the entire API — no shutdown exists. Reboot works purely over the command channel, LAN or SmartLink.
- **UPnP is performed by the radio, not the client.** There is no "enable UPnP" command anywhere in the Flex API. If it's off at the router that's an ISP fix.
- **The radio is a stratum-1 NTP server** when GNSS is fitted — internal to firmware, nothing to configure, requires a fixed IP.
- **MEMORY.md was 59.2 KB against a 24.4 KB read limit** — everything past roughly halfway had been silently dropped for some time. Compressed to 16.6 KB / 144 lines; architecture notes, build lessons and release process moved to `memory/reference_architecture_and_release.md`.

---

## 2026-08-01 end-of-day seal: JJ Flexible Connect designed end to end; 7/31 networking work committed; memory backup extended to all projects

**Scope note.** This seal covers the 2026-07-31 dev day *plus* an overnight design session that ran 01:00–03:30 on 08-01. It is also **the first JJFlex seal since 2026-05-15** — an 11-week gap during which Noel's effort went to Freight Fate and Civ VI Access. Main's HEAD had been sitting at the 5/15 seal commit that whole time.

### What shipped

**Design — JJ Flexible Connect (the session's headline).** A full vision record at `docs/planning/vision/cookie-sked-keydown.md`, arrived at from a "waking up just before sleep" idea. Connect is an opt-in alternative to SmartLink for granting others access to your radio: capability grants (one resource, one grantee, one window, independently revocable) brokered by a **rendezvous** service Noel operates — identity, grants, presence, NAT hole-punch coordination, **never relay**, so no audio or IQ crosses the service. The design was pressure-tested against FlexLib source over ~2.5 hours and got materially better in the process, not worse.

**Code — the 2026-07-31 networking work, now committed to `main`.** Hole-punch fix in `Radios/FlexBase.cs`, reboot hardening in `globals.vb` + new `JJFlexWpf/Dialogs/ConfirmRebootDialog.xaml{,.cs}`, `FlexBase.OtherConnectedStations`, firmware Phase D core (`PreflightFirmwareUpdate` / `BeginFirmwareUpdate` / `IsInRecoveryState`), static-IP support (`PreflightStaticIp` / `ApplyStaticIp` / `RevertToDhcp` / `SuggestStaticFromCurrent` / `EnforcePrivateIPConnections`), and a **vendor patch** to `FlexLib_API/FlexLib/Radio.cs` fixing an unchecked `stream.Read` in `Private_SendUpdateFile` that could stream a partially-zero firmware image. Re-apply that patch after any FlexLib upgrade. Detail in the RESUME HERE section above. Stray untracked `_nul` deleted.

**Tooling — `backup-memory-to-nas.ps1` rewritten for all projects.** It previously backed up only the JJFlex memory tree. It now discovers and snapshots **every** per-project Claude memory folder under `C:\Users\nrome\.claude\projects\`. JJFlex keeps its flat legacy path so its dated series stays unbroken; everything else lands under `historical\memory\projects\<slug>\`. First run captured 10 projects — including **Freight Fate (118 files) and Civ VI Access (175 files), neither of which had ever been backed up anywhere.** These live under the user profile, so the `C:\dev` mirror never covered them.

**SOP — CLAUDE.md updated** in two places: the pre-seal sweep now explicitly requires checking Freight Fate and Civ VI Access main roots (not their worktrees) for branch/dirty/unpushed state, and step 2 documents the all-projects memory backup.

### Cross-surface activity (per pre-seal sweep)

- **JJFlex main** — no commits since 2026-07-28; 10 dirty files carrying the whole 7/31 networking session. Now committed.
- **JJFlex worktrees** — `jjflex-braille` (`track/braille-research`), `jjflex-flexlib-42` (`track/flexlib-42`, parked at `9de45c54` per the 5/15 revert), `jjflex-multi-radio` (`track/multi-radio`). One dirty file each, no commits since 7/28. Nothing in flight.
- **Freight Fate** — by far the most active surface this week. `C:\dev\Freight-Fate` on `feat/career-1.9`, last commit 7/31, **16 unpushed commits**, 1 dirty file (`docs/user-manual-1.9-draft.md`). Fourteen worktrees; recent work spans map packs with LZMA compression and `.ffmap` packaging, a route gap analyzer (856 of 1,287 pairs have a real parallel alternate), radio catalog healing (+13 stream URLs restored, +162 community stations, NPR translator dark-corridor fills), granular audio experiments (closed as a source-material failure, field-recording spec banked), and a divided-highway flag baked onto 1,201 legs. Outside contributors landed PRs (day-garwood, wleicht).
- **Civ VI Access** — `C:\dev\Civ-vi-access` on `main`, **45 unpushed commits**, 2 dirty files, last commit 7/10.
- **Other repos** — `OniAccess` 205 dirty files (no unpushed commits); `Civ-V-Access`, `jjf-data`, `prism`, `rimworld_access` all clean and pushed.
- **Memory** — 6 JJFlex entries touched (5 new for Connect, then consolidated to 2; MEMORY.md reindexed). Freight Fate memory last written 7/31 23:09, so that project had a session the same evening.
- **Private docs** — `C:\Users\nrome\JJFlex-private` was missing its `after-action-reports`, `certs`, and `jaws-dev-guides` subfolders on this box; Noel copied them from the laptop mid-seal over RDP. 110 files / 2.04 MB now present and snapshotted. **The AAR series runs 2026-05-06 → 2026-05-15 and then stops**, matching the JJFlex pause.
- **NAS** — reachable throughout. Memory (10 zips), private, and rigmeter JSON all written this session.

### Decisions made today

- **Connect enforces in JJFlex's layer, not FlexLib's.** Noel's correction, and it reframed everything: "if JJ Flexible won't give you a PTT, there ain't no way you be gonna transmit." This makes Connect radio-independent (a Kenwood over CAT works identically) and unlocks rules the radio cannot express at all — the headline being **license-class-aware frequency limiting**.
- **The only-door invariant.** Rules state what JJFlex *will do*, never what the radio *will accept*; security comes from path exclusivity. **The owner may always have a second door; the guest never may.** Corollary: **guest sessions fail closed** — a direct-connect fallback added for availability reasons would void every rule at once.
- **Record the emission, not the operator** — capture only while keyed. Recording is protective (it is the guest's alibi as much as the owner's record), not surveillance, because an amateur transmission is public by law. Disclosure must be *spoken*, not a red dot.
- **Never paywall accessibility or recording.** Charge for scale and convenience (multiple radios, discoverable listing, extended retention). Never charge for airtime — Part 97.113(a)(2) pecuniary-interest rules.
- **Memory vs docs split corrected mid-session.** Five new memory entries for an unscheduled feature was too much permanent index weight. Collapsed to two: the verified codebase constraint (`project_multiflex_tx_is_a_mutex`) plus a pointer entry; the design narrative moved to the planning doc.
- **Did not push Freight Fate or Civ VI Access.** Durability is covered by the NAS dev mirror (which preserves `.git`), and pushing repos with outside contributors is outward-facing — Noel's call, not the sealing session's.

### Verified facts worth not re-deriving

From reading `FlexLib_API/FlexLib/Radio.cs` directly — full detail in `memory/project_multiflex_tx_is_a_mutex.md`:

- **Transmit is a mutex.** One `TXClientHandle` (`Radio.cs:587`), one exciter, one PA. Two operators cannot transmit at once even on a 6600/6700 — two SCUs means two independent *receive* chains. Mutual exclusion is therefore already solved in the radio; a scheduler decides eligibility, the interlock decides who is keyed. Never write a distributed lock.
- **`TXInhibit` is global, not per-client** (`Radio.cs:8825`). Good owner panic button, useless as a per-guest ACL.
- **Slice visibility cannot be enforced radio-side.** `AddSlice` (`Radio.cs:4931`) does no client filtering — every slice status reaches every client. Any "hide other operators' slices" role is client-side courtesy, not privacy, and must be labelled honestly. Upside: owner metadata monitoring is free today, no new plumbing.

### Open follow-ups

- Does a non-transmitting client receive `TXMonitor` audio? Fifteen-second test with Don.
- MultiFlex simultaneous-GUI-client cap on the 6600 — not verified in source.
- Connect ToS + control-operator disclaimer need drafting, and want a human read before publication.
- Broker hosting undecided (roarbox? Cloudflare?), as is where the identity store lives.
- Hole-punch fix is still **untested against a real NAT**.
- Everything from the 7/31 "Next session" list stands: build the Settings UI for the new networking features, extract `.ssdr` firmware images, fix `SettingsDialog.xaml:398` UPnP help text.
- RHR: ask is for their Pi image (users still pay and log in normally), not an API. Email sent, no reply. Current step is finding a ham with a personal connection — a partnership request from an individual has no natural owner in a small company's inbox.

### Rigmeter snapshot — end of 2026-08-01

**Authored grand totals:** 851 files, 169,566 lines, 860,547 words, 7,940,648 chars
**Vendor:** 180 files, 53,257 lines · **Combined:** 1,031 files, 222,823 lines

**Growth since the 2026-05-15 seal** (752 files / 147,388 lines): **+99 files, +22,178 lines.**

**Per-category totals (authored):**
- code: 111,310 lines (vs 102,689 at last seal — +8,621)
- docs: 39,605 lines (vs 29,007 — +10,598)
- text_data: 12,322 lines (vs 9,824 — +2,498)
- build: 6,329 lines (vs 5,868 — +461)

**Code language breakdown:** C# 74.7%, VB 16.9%, XAML 4.6%, Python 3.9%

**Largest projects:** JJFlexWpf 39,594 lines · docs 39,202 · main_app 32,553 · Radios 24,834

**Today's git activity:** rigmeter `today` reports 0 commits — it measures since local midnight and the seal commit lands after. The real span is the 7/31 dev day, whose ~1,170 insertions across 9 files go in with this seal.

**NAS snapshot JSON:** `2026-05-15-cb1fa5f7.json` (keyed on HEAD's commit date, which was still the 5/15 commit at snapshot time; next run will key on the new commit).

### Setup for next session

**The immediate JJFlex path is unchanged and unblocked:** build the Settings UI for the 7/31 networking work (reusable UserControls hosted in both the Network tab and a new **Radio Setup** tab — an ordered numbered checklist with live per-step status, NOT a modal wizard), then firmware image extraction and the manifest.

**Connect is deliberately unscheduled.** It is a vision doc, not a sprint. It should not displace the foundation work — but the design is now durable enough to survive until there is room for it.

**Two things Noel flagged as his to decide:** whether to push Freight Fate (16) and Civ VI (45) unpushed commits, and whether to tell Don about Connect — he is inclined to keep it quiet and surprise him, which is fitting given Don's "you don't want to change SmartLink for Flex" is what shelved the idea the first time. Don was right about the wrong approach; Connect never touches SmartLink.

---

## 2026-05-15 end-of-day seal: FlexLib 4.2.18 merge reverted after Don's morning trace exposed LAN station-name regression; firmware-update path now gates re-merge

**The headline.** Don submitted a trace at 06:23 saying "audio works, frequency doesn't display, sometimes unresponsive" — yesterday's nightly's first real-world LAN test. Trace analysis revealed FlexLib 4.2.18's TCP reply pipeline delays the radio's `client station` echo by 56+ seconds on Don's older firmware over LAN, while the same path works in 0-102ms on FlexLib 4.0.1 (clean library-version differential, same radio, same firmware — three traces from the May 6 R6 corpus confirm). The Phase 5 audio fix that worked over SmartLink on 2026-05-09 didn't catch this because WAN uses different reply-routing code than direct-LAN-TCP. Reverted the merge, re-cut nightly, Don un-blocked. Strategic move: Sprint 29 Phase D (firmware update UI) becomes the prerequisite to re-merging FlexLib 4.2.18 — once Don updates his radio firmware, the 4.2.18 path becomes the path Flex's QA actually tests.

### What shipped (2 commits to main + 4 memory updates outside repo)

- **`c01549ad`** — Revert "Merge track/flexlib-42 into main: FlexLib 4.2.18 + discovery cascade". Mechanical `git revert -m 1 6d90033e`. Removes FlexLib 4.2.18 + all discovery cascade code (Rungs 1a/1b/1c/1.5a/1.7/4, NetworkChangeWatchdog wiring, CascadeNetworkChangeHandler, RadioConnectionCache LRU additions) + Phase 5 firmware-floor gate + Sprint FlexLib-42 docs. Returns main to substantive equivalence with `cf980569`.
- **`e46aab5f`** — Merge `fix/revert-flexlib-4218-merge` into main with `--no-ff`. Preserves the revert as a deliberate merge event in `git log --first-parent` with rationale + memory pointers in the commit body. Pushed to `origin` (nromey/JJFlex-NG).
- **Build + publish:** v4.1.16.390 (Debug x64) built via `build-debug.bat --publish`. Live in Dropbox `debug\` (tester-distribution) AND top-level (via `publish-nightly-to-dropbox.ps1` end-of-day promotion). Don can grab from either.
- **NOTES corrected in three places** (Dropbox debug, Dropbox top-level, NAS historical) after `build-debug.bat` used a stale R6-era template from `debug-notes.txt`. New NOTES tells Don the regression story in plain ham-friendly prose plus mentions Escape-cancels-stuck-modal (shipped 2026-05-04 but he may not have discovered).
- **Memory updates** (outside repo, backed up to NAS): NEW `project_flexlib_4218_station_name_regression.md` (full trace evidence + remediation chosen + LAN fast-path preserved for future reference); `project_as_retry_pathway_regression.md` disambiguated (2026-05-15 trace is NOT the 2026-04-28 AS-retry regression — different bug, different cause); `project_main_branch_41_posture.md` reality-checked (2026-05-14 lift superseded — firmware-update gate reinstated based on empirical evidence); `project_flexlib_4218_merge_sequencing.md` refreshed (re-merge now gated on Phase D operational). `MEMORY.md` index updated.

### Cross-surface activity (per pre-seal sweep)

- **Memory:** 5 files modified — 4 content updates + MEMORY.md index. All authored by this session, capture the revert decision + rationale + forward path.
- **Main branch:** 2 commits (`c01549ad` revert + `e46aab5f` merge revert). Both pushed to `origin`.
- **Worktrees:** All three (jjflex-braille at `704a36ff`, jjflex-flexlib-42 at `9de45c54`, jjflex-multi-radio at `a3c99f61`) idle today. `track/flexlib-42` parked at its pre-merge tip, preserved off main for continued investigation when Phase D lands.
- **Sibling repos:** `jjf-data` idle (no Data Provider activity). `smartsdr-decompiled-4.1.x` and `smartsdr-v4.2.18-extracted` clones unmodified (vendor research material, non-git). No other C:\dev sibling activity.
- **External infra:** NAS backups for memory (`memory-20260515-223027.zip`, 169 files / 428 KB) + private docs (`private-20260515-223028.zip`, 109 files / 1.5 MB) + dev-mirror (in progress at seal-entry time). Dropbox nightly promoted to `JJFlex_4.1.16.390_x64_nightly.zip` at top level with corrected NOTES. NAS historical NOTES at `\\nas...\historical\4.1.16.390\x64-debug\NOTES-4.1.16.390-debug_20260515-1045.txt` corrected via PowerShell after the bat script ran. Rigmeter JSON snapshot at `historical\stats\2026-05-15-<sha>.json`.
- **For-claude / for-don / for-noel:** all empty.
- **Active planning docs:** none authored today. `docs/planning/vision/JJFlex-TODO.md` mtime today is a side effect of the revert restoring pre-merge content, not original authoring.

### Decisions made today

- **Revert > fix-forward > workaround.** Three options were considered: (A) revert the merge; (B) fix-forward in FlexLib 4.2.18 vendor code (days of archaeology in `TcpCommandCommunication.cs +541` and `Radio.cs +1430`); (C) JJFlex-side LAN fast-path workaround (~21 LOC drafted in `fix/flexlib-4218-station-name-lan-fast-path`, discarded after this decision). Noel chose A + Phase D as the canonical forward path. The fast-path conditional (`!RemoteRig && OnlyStation && MyNumSlices > 0 && elapsed > 5000`) is preserved in `project_flexlib_4218_station_name_regression.md` as a defensive belt for rare edge cases (radios that can't be firmware-updated) — not the path forward.
- **Firmware-update path becomes a hard prerequisite to re-merging FlexLib 4.2.18.** Noel: "We make sure that users know that they MUST upload firmware to use 4.2 which is what Flex told us anyway." Aligns with Flex's own support matrix; avoids accumulating per-firmware workaround layers (Phase 5 audio fix + LAN fast-path + whatever else surfaces against the next radio in the wild).
- **Stuck-modal-escape was already shipped** (2026-05-04, `fdb987e6` + merge `de239328`). The design memory entry caught me about to spawn a redundant track. Don can press Escape during stuck connects today — discoverability gap, not a code gap. NOTES file mentions it to him.

### Open follow-ups

- **Sprint 29 Phase D execution starts tomorrow.** Gates: firmware extraction (Pathway A — authorized 2026-05-07 per `project_firmware_extraction_authorization`), hosting on `data.jjflexible.radio` (R2 already up), JJFlex UI flow (detect outdated firmware + consent + fetch + upload + verify), tester onboarding (Don is first canary; SmartSDR remains fallback firmware-update path), loud user communication.
- The obsolete `fix/flexlib-4218-station-name-lan-fast-path` branch is empty (uncommitted edit was discarded) and parked for cleanup whenever.
- **Uncommitted at seal time:** `debug-notes.txt` (template now describes today's build instead of the May 9 R6 cache writer; future builds will inherit the corrected starting content); `docs/help/JJFlexRadio.chm` (chronic Windows build-artifact noise — typically 2-byte timestamp churn).
- **Workflow foot-gun surfaced:** `build-debug.bat` pulls from repo-tracked `debug-notes.txt` template without validating it matches current build context. Caught today because I was reading what was published; on a less-attentive day the stale R6 cache writer template would have shipped to Don as-is. Worth a future cheap fix: gitignore the template (per-build authoring), OR have the bat warn when template's mtime predates HEAD commit.
- **CLAUDE.md drift check:** no drift identified. CLAUDE.md guidance on seal-day workflow followed correctly; the revert-then-publish path slots into the existing "bundle vs release" model (this was a bundle correction, not a release event).

### Rigmeter snapshot — end of 2026-05-15

**Grand totals (HEAD `e46aab5f` — post-revert):**

- Authored: 851 files, 168,436 lines, 854,226 words
- Vendor: 180 files, 53,240 lines (down ~18K from yesterday's post-merge ~71K — revert removed FlexLib 4.2.18)
- Combined: 1,031 files, 221,676 lines

**Today's git activity:**

- 2 commits (`c01549ad` revert + `e46aab5f` merge revert)
- 72 unique files touched, 2,852 insertions, 8,023 deletions, net **-5,171 lines**
- All by JJ Flexbot (this session)

**Per-project (authored, top by line count):**

- JJFlexWpf: 39,594 lines (188 files)
- docs: 39,202 lines (200 files)
- main_app: 32,074 lines (170 files)
- Radios: 24,183 lines (75 files) — down ~3K post-revert (cascade subtracted)
- JJLogLib: 5,807 lines (22 files)
- tools: 5,062 lines (15 files)

**Trend snapshot:**

- 2026-05-14: 112,780 code lines, 40,331 doc lines (post-merge peak)
- 2026-05-15: 110,623 code lines, ~39K doc lines (post-revert; cascade code subtracted)

**Fun comparison:** today's revert touched 72 files in two commits — roughly the entire footprint of FlexLib 4.2.18 + R6 cascade. Day-of-revert is mechanically the inverse of a day-of-merge.

**NAS snapshot:** `\\nas.macaw-jazz.ts.net\jjflex\historical\stats\` (today's JSON snapshot written via `rigmeter snapshot`; durable time-series for `rigmeter growth` queries).

---

## 2026-05-14 end-of-day seal: track/flexlib-42 merged home + soft-launch strategic frame + Sprint 29 plan synthesis

**The headline.** The day's structural move: `track/flexlib-42` (FlexLib 4.2.18 + discovery cascade v3 Phases 1-3 + NetworkChangeWatchdog) merged to main as a single 30-commit absorption. 4 real conflicts resolved deliberately — most interestingly the `RadioConnectionCache.cs` add/add, where Track A's trace-tagging and Track B's LRU history compose into a richer single class than either branch had alone. Memory captured a new strategic frame: 4.2.0 is a soft launch BECAUSE Sprint 30's TS-590/Kenwood audience is the scaling event we're building support infrastructure for. Sprint 29 plan synthesis ran on top of all this. Civ VI accessibility work happened in parallel on Noel's side (separate session, separate repo).

### What shipped (2 commits to main + 4 memory updates outside repo)

- **`6d90033e`** — Merge `track/flexlib-42` into main: FlexLib 4.2.18 + discovery cascade. Brings 30 commits onto main including the vendor lib swap (v4.0.1 → v4.2.18 with TLS wrapper reapplied per MIGRATION.md), full discovery cascade v3 (Rungs 1a / 1b / 1c / 1.5a ARP / 1.7 SmartSDR config / Rung 4 SmartLink-as-LAN), NetworkChangeWatchdog wiring via `CascadeNetworkChangeHandler`, Phase 5 firmware-version gating, and the cache-version-string fix for round-trip-safe writes.
- **`046ae9f4`** — Sprint 29 plan synthesis + Don's Track-A test doc. Plan doc gains a "Status update 2026-05-14" header (items table, bundle-vs-release distinction, remaining tracks C/E/O, resolved open questions, pre-spawn infrastructure prep for Track E). Don's test doc establishes the new `for-don/` folder convention with 7 numbered radio tests for the trace archive surface, friendly tone, Results section at bottom.
- **Memory updates** (outside repo, backed up to NAS): `project_verbosity_architecture_proposal.md` HOLD lifted (scaffold authorized as Sprint 29 Track O); `project_main_branch_41_posture.md` superseded (4.1-only rule lifted, three gates now gate public release not merge); `project_soft_launch_strategy.md` new entry (audience-scale framing for 4.2.0 → Sprint 30 transition); `MEMORY.md` index updated to match.

### Conflict resolutions worth remembering

The merge had 4 real conflicts. The instructive ones:

- **`Radios/DiscoveryChain/RadioConnectionCache.cs` (add/add):** both branches added this file independently — main's was the 4.1-line write-only backport plus Sprint 29 Track A trace-tagging, track-42's was the full cascade-canonical version with LRU history (Rung 1c). Resolution COMPOSED both: kept track-42's LRU history + `GetLanIpHistory` + `HistoricalLanIp` class + `AppendLanIpHistory` private method, ADDED main's `using JJTrace;` and `TraceSessionContext.SetConnectionTarget(...)` call after `Save()`. Neither feature replaces the other.
- **`Radios/FlexBase.cs`:** two methods doing the same thing with different names (`RecordConnectedRadioForCache` on main, `RecordConnectedRadioForChain` on track-42, plus duplicate `_radioConnectionCache` field + `GetRadioConnectionCache` accessor). Resolution: keep `RecordConnectedRadioForChain` as canonical (doc comment + more accurate post-cascade name), remove the duplicate method/field/accessor, rename the retry-success call site.
- **`docs/CHANGELOG.md`:** track-42 still had stale 4.1.17 framing; main's Foundation Phase framing is canonical per 2026-05-09 decision to skip 4.1.17 → 4.2.0. Kept Foundation Phase heading; preserved track-42's "Under the hood" network-change-watchdog bullet as a Foundation Phase subsection (real shipping content, not stale).
- **`.gitignore`:** orthogonal additions, just concatenated.

Build clean post-merge (0 errors, 1222 warnings, all pre-existing). Not pushed; local-only until Noel eyeballs the merge.

### Cross-surface activity (per pre-seal sweep)

- **Memory:** 4 files modified — `project_verbosity_architecture_proposal.md` (HOLD lifted), `project_main_branch_41_posture.md` (superseded with preserved-history block + new rule), `project_soft_launch_strategy.md` (new, captures audience-scale framing), `MEMORY.md` (index updated for both — verbosity entry, posture entry, plus new soft launch entry near foundation-phase).
- **Worktrees:** All three (jjflex-braille, jjflex-flexlib-42, jjflex-multi-radio) idle today. `jjflex-flexlib-42` worktree's branch is now merged to main, so the worktree itself can be torn down whenever Noel's ready — but no rush; nothing breaks if it sits.
- **Sibling repos:** `Civ-V-Access` got real work according to Noel ("good work on this and the Civ Vi access mod / helper today"), but no commits visible in `git log --since=midnight` — work was either uncommitted or in a different branch / clone. JJFlex rigmeter doesn't count this work since it's a separate repo.
- **External infra:** NAS backups for memory (×2 — once by publish-nightly script, once by my explicit call; harmless redundancy), private (×2 same reason), and dev-mirror (in progress at seal time). Dropbox nightly promoted to `JJFlex_4.1.16.387_x64_nightly.zip` at top level. Rigmeter JSON snapshot at `historical\stats\2026-05-14-046ae9f4.json`. No Cloudflare/R2/rarbox/roarbox changes.
- **For-don / for-noel / for-claude:** Don's Track-A test doc created in new `for-don/` folder (07:38). for-noel and for-claude empty.
- **Active planning docs:** none in `docs/planning/active/` touched today, but `docs/planning/agile/sprint29-pileup-skip-elmer.md` substantially updated with the synthesis header.

### Decisions made today

- **Bundle vs release distinction** (per Noel: "we can bundle, but we only release when we can upload firmware"). Bundle = merge to main, build installer, nightly Debug to testers. Public 4.2.0 release = single gate, firmware-upload-works end-to-end. Captured in updated `project_main_branch_41_posture.md` + new `project_soft_launch_strategy.md`.
- **Soft launch is deliberate, not arbitrary slowness.** Sprint 29 is shipping SUPPORT INFRASTRUCTURE (crash bundles + updater + firmware updater) for the Sprint 30 audience-scaling moment (Kenwood TS-590 / Hamlib). "Tens to hundreds" of blind operators arriving via JJ Radio folding-in is what we're building for. Don't rush 4.2.0; prove foundation on small tester pool first.
- **Self-contained 150 MB installer stays.** Civ VI install-size question prompted a deep look at framework-dependent / R2R / NativeAOT trade-offs. Conclusion: 150 MB is fine in context (SmartSDR is bigger, Civ VI install dwarfs it), and the friction-tax argument for self-contained (blind users on fresh Windows don't have to install .NET separately) dominates. No code changes.
- **Cascade Rungs 5+6 slip to 4.2.x.** Last-resort rungs (subnet probe with consent, manual IP-entry fallback). Most users connect via earlier rungs; absence doesn't block firmware-upload-works release gate. Benefits from real-world rung-failure data 4.2.0 testers will produce.
- **Bundle format binding → trust the build.** Crash-bundle schema gets locked during Track C implementation, not pre-planned. Schema deliberation matters MORE at Sprint 30 audience scale, but locking pre-emptively is over-engineering at our scale.
- **Verbosity scaffold authorized for Sprint 29 (Track O).** HOLD lifted today. Scaffold only — independent speech / CW / future-braille channels with shared verbosity ladder. Full design (per-channel verbosity, "Critical only" rename) stays Sprint 30+.

### Outstanding for tomorrow

- **TRACK-INSTRUCTIONS.md for Tracks C / E / O.** Plan synthesis is done; track-instructions authorship is the next operational step. ~30 minutes for the three files.
- **Worktree + branch setup.** `../jjflex-29c`, `../jjflex-29e`, `../jjflex-29o` on `sprint29/track-c-crash-reporter`, `sprint29/track-e-firmware`, `sprint29/track-o-verbosity-scaffold`. ~5 minutes.
- **Push the day's commits.** Local-only since I deferred to Noel; `git push origin main` when ready.
- **Updater proving in soft-launch period.** Track D merged but hasn't been exercised against a real version-bump manifest end-to-end. Worth adding as explicit "Updater proving" item to the plan; deliberately publish a manifest bump and watch the auto-check + delta + helper handoff fire on Don's nightly.
- **R2 firmware staging.** Pre-spawn dependency for Track E. Decide which firmware versions to host, stage `.ssdr` files in R2 bucket, validate `data.jjflexible.radio/firmware/<model>/<version>.ssdr` resolves.
- **`project_main_branch_41_posture.md` self-prune.** Memory entry's own self-prune rule says "self-prunes when the merge happens." Merge happened. Can delete tomorrow or leave as historical context.
- **Test pass for Phase D firmware update on Don's 6300.** Mitigation: capture exhaustive pre-upgrade trace + .ssdr archive before doing the upgrade (we lose the only known FlexLib 4.2.18 silent-discovery reproducer if upgrade succeeds).

### Rigmeter snapshot — end of 2026-05-14

- **Authored grand totals:** 871 files, 171,413 lines, 870,368 words. Vendor: 188 files, 55,355 lines (up from prior days because FlexLib 4.2.18 has more files than 4.0.1 had).
- **Combined:** 1,059 files, 226,768 lines, 1,024,162 words.
- **Today (main branch only, since midnight):** 2 commits, 74 files in diff, +8,195 / -2,871 / net +5,324. The big delta is the FlexLib 4.2.18 vendor swap landing on main; ~5K of the +8K is vendor source. Authored-side change is modest (memory edits live outside repo, planning docs, conflict resolutions in 4 files).
- **Trend:** code 230,429 → 171,413 (long-term shape dominated by Phase 0 vendor-prune drop; current growth is real). Docs 967,495 → 39,934 (pruning settled long ago; current growth is real prose).
- **NAS snapshot:** `2026-05-14-046ae9f4.json` (20+ historical points).
- **Branch-scope caveat:** Civ VI accessibility work in `C:\dev\Civ-V-Access` is not counted; rigmeter measures HEAD on the current branch only.

### Setup for tomorrow

- Resume context: this entry. The next operational step is authoring TRACK-INSTRUCTIONS.md for Tracks C / E / O, then setting up the worktrees. The plan synthesis at the top of `docs/planning/agile/sprint29-pileup-skip-elmer.md` is the source of truth for what each track should accomplish.
- If picking up where this session left off: I had just finished updating the plan doc; the next message was going to be "should I author all three TRACK-INSTRUCTIONS now (Path A) or checkpoint first (Path B)?" — Noel sealed the day instead.
- If continuing with track instructions: leverage memory entries `project_user_initiated_feedback_session.md` + `project_crash_triage_bundle_flow.md` for Track C, `project_firmware_update_transport_protocol.md` for Track E, `project_verbosity_architecture_proposal.md` for Track O.
- Civ VI work has its own seal record on Noel's side.

---

## 2026-05-11 end-of-day seal: Foundation testing pass with five fixes, K1-K4 verified, two audits captured

**The headline.** Test-driven foundation day. Noel ran the K1-K4 verifications against Don's 6300 in real time, surfacing five distinct bugs across the connect / disconnect / SmartLink / UI surfaces; each got diagnosed and fixed in-session, with verification immediately after. Plus two audit punch lists captured at end of session covering keyboard-reference drift and the JJ+H context-help discoverability problem. Civ VI accessibility breakthrough happened in parallel in `C:\dev\Civ-vi-access/` (separate repo, separate seal).

### What shipped (10 code/doc commits to main + this seal)

- **`4d087709`** — Trace plain-text retention. Plain `.txt` traces now live alongside the LZMA `.zip` archive for 24h, so Don can open recent traces in Notepad without 7-Zip. LZMA archives keep their 30-day retention. Solves the Sprint 29 Track A regression where `deleteSourceAfter=True` removed the testers' familiar workflow.
- **`859139bb`** — SmartLink tri-state `ConnectToSmartLink`. New `SmartLinkConnectResult` enum (Success / NoRadios / ConnectFailed) so `setupRemote` and `TryAutoConnectRemote` can distinguish "server returned empty radio list" from "couldn't connect at all" and skip the fresh-login retry on the empty-list case. Original symptom: ~30 second hangs after Don's radio off because retry-with-fresh-login hit "Invalid state for application registration" on the already-registered session and silently timed out twice.
- **`8a9144f2`** — RigSelectorDialog UX cleanup. Dropped the redundant "No Radios Found" modal (the protocol-layer `Speak` already announces; modal added ~9s of screen-reader OK-button-hunting). Replaced the Low BW button-as-checkbox anti-pattern with a CheckBox bound to the selected radio's `LowBW` flag, disabled when nothing is selected. Per-radio memory preserved via the existing `AutoConnectConfig.SaveAutoConnectSettings` path. Alt+L still the quick-toggle accelerator.
- **`b7d19b52`** — Test matrix section K added: four Don-connected verifications (K1 SmartLink success path, K2 LowBW round-trip, K3 plain-text trace, K4 no-modal-when-found). All four verified PASS later in session.
- **`d690d61b`** — Build: `SatelliteResourceLanguages=en` in vbproj. Drops 13 .NET runtime satellite-resource folders (~17 MB raw, ~3-6 MB compressed installer). Publish folder 194 MB → 176 MB.
- **`d752c4dd`** — MainWindow `RestoreNoRadioShell()` on disconnect. Without it, `FieldsPanel`/`MetersPanel`/`PanadapterPanel` stayed Visible after disconnect — Home expander appeared that wasn't at cold-start, tab order included Home controls, focus landed on slice content. Symmetric fix: hide them back on disconnect, return focus to FreqOut, match cold-start state exactly.
- **`e19ad192`** — `CloseTheRadio` tears down WAN SmartLink session. The bug Noel reproduced deliberately: "Disconnect, then Remote again" timed out for ~27 seconds because Sprint 26 Phase 4 moved session ownership to the Coordinator without giving the user-disconnect path a teardown hook. Same protocol-level "Invalid state for application registration" pattern as the no-radios case. Partial revert of Sprint 26 Phase 4 for the user-initiated path; non-user paths keep the original "coordinator-owns-lifecycle" model.
- **`15990def`** — For-noel: 4.1.17 test matrix sections A through J extracted as a self-paced testing doc for Noel.
- **`2c1e1085`** — Folded Noel's A + B.1-B.20 results back to canonical: A.1/A.3/A.4 PASS, A.2 carries "add to Don's test case" note, B.1 FAIL (F2 missing band name), B.2 PASS-WITH-NOTE (speech anomaly "47.040"), B.10 FAIL-WITH-FINDINGS (three findings, two flagged with `****`), rest PASS. Two new TODO entries (mode-menu-checkbox, 60m digital-segment auto-mode) from the `****`-flagged findings.
- **`167bee11`** — Two audit docs in `active/`: keyboard-reference vs `KeyCommands.cs` (8 missing bindings + 1 scope collision) and JJ+H dispatcher (discoverability problem — `Ctrl+J, H` correctly invokes `LeaderKeyHelp()` which is uncontextualized by design; Noel reached for F1-style context help).

### Cross-surface activity (per pre-seal sweep)

- **Memory:** 2 files modified — new `project_radio_access_scheduling.md` capturing the design need Noel raised for time-bounded auditable radio-access grants (replacing today's credential-sharing pattern), plus the `MEMORY.md` index update.
- **Worktrees:** All three (jjflex-braille, jjflex-flexlib-42, jjflex-multi-radio) idle today. Track B (cascade) still parked on `sprint29/track-b-cascade`.
- **Sibling repos:** `Civ-vi-access/civilization-vi-screenreader-access/` had `.gitignore`, `ScreenReaderAccess.sln`, `TESTING.md` modified — major parallel arc Noel drove from "non-functional" to "navigable menus, EULA acceptable, game startable." Documented in the AAR; not counted in JJFlex rigmeter. `jjf-data`, `Hamlib`, `AetherSDR`, decompiled SmartSDR dirs all idle.
- **External infra:** NAS backups for memory + private + dev mirror. Rigmeter JSON snapshot at `historical\stats\2026-05-11-167bee11.json`. No Dropbox publish (iterative builds, not artifact builds — 2026-05-10 nightly stands per CLAUDE.md skip rule). No Cloudflare/R2/rarbox/roarbox changes.
- **For-noel / for-claude:** Two for-noel docs created today (one processed mid-session and removed after fold; one — the broader A-J test doc — staying in folder for Noel's B.21+ continuation). for-claude empty.
- **Active planning docs:** 4 docs touched today — `4.1.17-test-matrix.md` (Noel's results folded in), `JJFlex-TODO.md` (two new B.10 entries), `2026-05-11-keyboard-reference-audit.md` (new), `2026-05-11-jj-h-context-help-audit.md` (new).

### Decisions made today

- **Promote bool returns to tri-state enums where the call site wants to make different decisions per failure mode.** `ConnectToSmartLink` was the example today; generalizes to anywhere a `bool` conflates qualitatively different outcomes.
- **Protocol-layer Speak owns the announcement when both layers could speak.** RigSelectorDialog's "No Radios Found" modal was redundant against FlexBase's `setupRemote` Speak; modal removed. Pattern: pick a single source of truth for the announcement, let other layers provide focus / labels / button-state context.
- **`****` annotation convention** confirmed as the right escalation primitive for triage. Two of Noel's B.10 findings flagged with `****` became standalone TODOs; the third stayed in the matrix as a related-finding note.
- **Sprint 26 Phase 4 partial revert** for user-initiated disconnect. The `CloseTheRadio` path now explicitly tears down the WAN session via `Coordinator.DisconnectSession`. Non-user paths (crash, app-shutdown) keep the original "coordinator owns lifecycle" model intact.
- **Trace plain-text retention as architectural addition** rather than Track A revert. Plain text retained 24h alongside the LZMA archive. Solves Don's workflow without giving up the compression benefit on older traces.

### Outstanding for tomorrow

- **Noel: continue B.21+ on the for-noel test doc** at his pace. Path `docs/planning/for-noel/2026-05-11-4.1.17-test-matrix-A-through-J.md`. Each batch can be folded back to canonical via the pattern used today.
- **Doc-edit pass** to resolve the two audit punch lists. Both fix paths converge on one keyboard-reference.md edit. ~20-30 minutes when there's a slot.
- **Mode-menu-checkbox and 60m digital-segment auto-mode** are at top of `docs/planning/vision/JJFlex-TODO.md`. Sprint 29+ candidates, not foundation-critical.
- **`error|` frame parsing** in `WanServerAdapter` dispatcher would be the structural fix for the two SmartLink protocol gaps patched today. Worth a Sprint 29+ candidate even though the symptoms are gone.
- **Alt+F4 shutdown CW cutoff** observation captured in conversation tail; elevate to TODO if it surfaces again.

### Rigmeter snapshot — end of 2026-05-11

- **Authored grand totals:** 110,348 code lines, 38,486 doc lines. Docs-to-code ratio 0.35.
- **Today (main branch only, since midnight):** 11 commits, 17 unique files, +1,566 / -79 / net +1,487.
- **Branch-scope caveat:** Civ VI accessibility work in `C:\dev\Civ-vi-access/` is not counted here; rigmeter measures HEAD on the current branch only.
- **NAS snapshot:** `2026-05-11-167bee11.json` (17 historical points; will re-snapshot post-seal commit when SHA settles).
- **Trend:** code 230,429 → 110,348 (Phase 0 vendor-prune drop dominates long-term shape); docs 967,495 → 38,486 (early derived-artifact exclusion; growth since is real prose).

### Setup for tomorrow

- Resume context: this entry. If continuing test-matrix work, jump to `docs/planning/for-noel/2026-05-11-4.1.17-test-matrix-A-through-J.md` at row B.21.
- If picking up the audit doc-edit pass: both audits live at `docs/planning/active/2026-05-11-*.md`, cross-referenced as companions. One pass on `docs/help/md/keyboard-reference.md` resolves both.
- K1-K4 already verified in-session — no re-test needed on those.
- Civ VI work has its own seal record on its side.

---

## 2026-05-10 end-of-day seal: Test matrices for Sprints 28 and 29, dev-mirror NAS backup, branch cleanup

**The headline.** Planning + tooling day, not a code day. Wrote two test matrices (Sprint 29 standalone for Don; 4.1.17 Section C extended with 22 new tests for Noel covering post-Phase-9 Home polish + Sprint 28 design followup). Created `backup-dev-to-nas.ps1` rolling-mirror to NAS, wired into CLAUDE.md end-of-day-seal step 3a. Two feedback memory entries saved (PowerShell colon-path quirk + no-tables-in-screen-reader-artifacts). 27 stale sprint11-25 branches deleted (all merged into main, deleted with safety `-d`).

### What shipped (no code commits to main today; documentation + tooling + cleanup)

- **Sprint 29 test matrix** (`docs/planning/agile/sprint29-test-matrix.md`, NEW) — covers all 7 merged Sprint 29 tracks (A, D, F, G, H, J, M, N). Per-track functional checks + dual-screen-reader checks (JAWS + NVDA, bullet form not tables) + end-to-end integration block for D+M+N+J update flow. Tester notes for Don. Track B (cascade) flagged in-flight, gets its own matrix when it merges.
- **4.1.17 test matrix Section C extension** (`docs/planning/agile/4.1.17-test-matrix.md`, MODIFIED) — added "Post-Phase-9 Home polish (2026-04-24 through 2026-05-09)" subsection: 4 re-runs of fixed FAIL/CAVEAT entries (C.4f-bis, C.7g-bis, C.7h-bis, C.7j-bis) + 11 net-new Home polish tests (C.30-C.41) + 6 tests for Sprint 28 design followup commit `28e2eaec` (`RunsWithoutRadio` opt-out + action-aware no-radio announcements via ShortActionLabel) at C.42-C.47. Build prerequisite documented: needs commit `28e2eaec` or later in the test build.
- **`backup-dev-to-nas.ps1`** (NEW) — rolling-mirror of `C:\dev\` to NAS `historical\dev-mirror\` via robocopy `/MIR`. Excludes build/dependency caches (bin/obj/.vs/node_modules/etc.), KEEPS `.git` so uncommitted refs and stashes survive a drive failure. Initial run: 2.7 GB / 28,533 files in 5.9 min; incremental: 12 sec. Wired into CLAUDE.md end-of-day-seal as step 3a.
- **CLAUDE.md** (MODIFIED) — added step 3a documenting the new dev-mirror backup, with rationale and exclude list reference.
- **Memory** — 2 new feedback entries: `feedback_powershell_native_arg_colon_path.md` (`/FLAG:C:\path` splits at colon under PowerShell 7 native arg splatter; use `*> $logPath` redirection or `--%` stop-parsing) and `feedback_no_tables_in_screen_reader_artifacts.md` (generalizes existing AAR-only "no tables" rule to all screen-reader-navigable artifacts; Excel-plus-prose-pair acceptable when tabular data really is needed).
- **Branch cleanup** — 27 sprint11-25 branches deleted with `git branch -d` (safety: refuses unmerged). Per-branch SHAs preserved in shell history for any future archaeology. Worktree branches (braille-research, flexlib-42, multi-radio) and in-flight `sprint29/track-b-cascade` preserved.

### Cross-surface activity (per pre-seal sweep)

- **Memory:** 3 files modified today — 2 new feedback entries + MEMORY.md index update. No project entries touched today.
- **Worktrees:** All three (jjflex-braille, jjflex-flexlib-42, jjflex-multi-radio) idle today. No commits since 2026-05-09 seal.
- **Sibling repos (`C:\dev\jjf-data` etc.):** All idle today.
- **External infra:** NAS used for three backups (memory snapshot 418 KB; private docs 1.5 MB; new dev mirror 2.7 GB). Rigmeter snapshot also written to NAS (still keyed by yesterday's HEAD `1a517ae7`; will re-snapshot after seal commit). No Cloudflare/R2/rarbox/roarbox changes today.
- **Dropbox:** No publish today (no new debug build produced — docs/tooling-only day, so the existing nightly stands per CLAUDE.md skip rule).
- **For-claude/for-noel:** Folders don't exist; no round-tripping today.
- **Active planning docs:** None modified today (sprint28-design-followup-track-instructions.md and sprint28-bug-bundle-triage.md both untouched).

### Decisions made today

- **Dev backup model = single rolling mirror, not dated snapshots.** Recovery window is "today only" — git is the time machine for source repos with remotes; memory + private already get their own dated history under `historical\memory\` and `historical\private\`. The mirror's job is "everything that would be permanently lost if the drive failed today," which is non-git artifacts: vendor research clones (smartsdr-extracted, AetherSDR, Dot Pad SDK), per-project `.claude\` state, uncommitted worktree work. Excludes build artifacts and dependency caches; keeps `.git` for stash/ref preservation.
- **Test artifact accessibility rule generalized.** "NEVER tables" was previously AAR-specific (per `project_after_action_reports.md`); now applies to all screen-reader-navigable artifacts (test matrices, planning docs, walkthroughs, runbooks). Linear prose + bullets is the default. Tabular data acceptable only when split into Excel-fill + Word/md-prose-read pair. Triggered by Noel flagging the screen-reader sub-tables in today's first draft of the Sprint 29 matrix; converted in-session.
- **`-d` not `-D` for old-branch cleanup.** Safety-first: `git branch -d` refuses unmerged branches, so even with a stale "merged" assumption, no data loss path.

### Outstanding for tomorrow

- **Noel: testing Section C additions to 4.1.17 matrix.** Slotted-in time around catching up after a week out + migraine recovery. Recommended priority: 4 re-runs first (cheapest, highest payoff per minute), then C.42-C.47 (largest behavioural change in the bunch — `RunsWithoutRadio` + action-aware no-radio).
- **Don: testing Sprint 29 matrix when next build available.** Build prerequisite for both matrices' new tests is commit `28e2eaec` or later.
- **Don's preferred test format unknown.** Noel will ask Don whether linear script (current matrix format) or Excel-fill + prose-read split works better. Either is supported by the existing matrix structure with minimal rework.
- **Track B (cascade) still in-flight** on `sprint29/track-b-cascade`. No movement today; preserved.
- **Sprint 29 cascade matrix** still owed when Track B lands (deliberately deferred until merge).
- **Sprint 28 design followup track** in `docs/planning/active/sprint28-design-followup-track-instructions.md` was the source of commit `28e2eaec`; the active/ doc may be ready to archive now that the work has shipped (worth checking next session).

### Rigmeter snapshot — end of 2026-05-10

- **Today (pre-seal):** 0 commits, 0 unique files in git diff. All work was uncommitted at sweep time.
- **Today (post-seal projection):** 1 seal commit covering 4 files — CLAUDE.md (modified), 4.1.17-test-matrix.md (modified), sprint29-test-matrix.md (new), backup-dev-to-nas.ps1 (new). Plus 2 memory files (outside repo, not in rigmeter scope). Net change: ~+700 lines authored docs.
- **Cumulative pre-seal:** 110,348 authored code lines + 38,110 authored doc lines = 148,458 total. Docs-to-code ratio 0.35. Snapshot pre-seal at NAS as `2026-05-09-1a517ae7.json` (still keyed to yesterday's HEAD).
- **Post-seal snapshot** scheduled after commit lands so today's work is captured in time-series.

### Setup for tomorrow

- Resume context: this entry. Read top of Agent.md, then if testing matrix work, jump to `docs/planning/agile/4.1.17-test-matrix.md` Section C "Post-Phase-9 Home polish" subsection.
- Build dependency for Don's Sprint 29 testing: ensure a debug build at commit `28e2eaec` or later is published to Dropbox `debug\` before pinging Don. Sprint 29 matrix expects this build.
- If Noel tests Section C tomorrow: results land in-place via the existing `Result: ___` → `Result: PASS YYYY-MM-DD, Noel.` convention, then commit-and-push as a normal seal-day flow.

---

## RESUME HERE — 2026-05-09 end-of-day seal: Sprint 29 mass parallel landing (six tracks closed two of three 4.2.0 ship gates)

**The headline.** Sprint 29 ran a six-track parallel fan-out that closed two of three 4.2.0 ship gates plus shipped self-contained installers, a trace browser surface for users, and the cascade watchdog wiring. Tracks F + G merged earlier in the day; D + H + J + M + N merged tonight; L committed to track/flexlib-42 (rides into 4.2.0 cut). Plus orchestrator-side fixes including a format-mismatch catch (D used LZMA Alone, N pinned XZ; XZStream patch landed before D's merge).

### What shipped (commits on main today: 83 across 175 files, +27,909 / -886 lines per rigmeter)

- **Track A Phase 2** (3 commits) — killed-session detection + connection target auto-capture + AS-retry key event hooks + crashed outcome marking + manual trace archive prune helper. Trace persistence now captures the originally-motivating stuck-session forensics scenario.
- **Track C** (1 commit) — crash bundle upload to crashes.jjflexible.radio with N=3 recent traces included, Yes/No consent UX, multipart POST via fire-and-forget Task. Closes the "crash reporter is wired up" 4.2.0 ship gate.
- **CrashReporter polish** (1 commit) — Static SharedHttpClient, removed Task.Run double-wrap, dropped status code from speech, speak on prompt failure, 3-attempt retry loop with backoff.
- **Track F** (merge + 2 commits) — tuning unity (Up/Down coarse + Shift+Up/Down fine, no `C` toggle) + audio gain hotkeys retired into Audio expander + RIT/XIT 1-4 scale-adjust mode + StickyAnnouncedMode helper extraction with filter-edge retrofit.
- **Track G** (merge + 1 commit) — stuck-modal escape changelog patch (the implementation already shipped on main 2026-05-04 as `fdb987e6`; Track G discovered this and just patched the missing changelog).
- **Track D** (merge + 16 commits) — app-updater client: manifest fetch, version compare, delta computation, per-file XZ-compressed download with hash verify, staging dir + handoff to Track M's helper exe, full-bundle fallback, Settings → Updates tab with channel selector, auto-check + periodic-check, Tools → Check for Updates command. Closes the "update plan is operational" 4.2.0 ship gate.
- **Track H** (merge + 1 squash commit) — Trace Archive Browser tab in TraceAdmin with filter row, list view, selection detail panel, and action buttons (View, Copy Path, Export, Delete, Prune).
- **Track J** (merge + 3 commits) — self-contained build pipeline: vbproj `<SelfContained>true</SelfContained>` + `<PublishReadyToRun>true</PublishReadyToRun>`, NSIS installer payload covers self-contained subdirs (recursive deleteList), x64 + x86 installers verified at ~55 MB compressed each.
- **Track M** (merge + 11 commits) — JJFlexUpdaterHelper.exe: standalone single-file exe (~71 MB self-contained) for atomic file replacement during JJF restart. Backup-first + .new-rename atomic replace + rollback path + single-instance mutex + helper.log forensic record. Synthetic test pass: clean update, mid-flight SHA mismatch with rollback, mutex contention, backup blocker, all error paths.
- **Track N** (merge + 1 commit) — server-side manifest generation tooling at `tools/jjflex-manifest-gen/`: Python click CLI generates per-version manifest, LZMA-compresses each file with FORMAT_XZ, uploads to R2 at content-addressable URLs, updates app-manifest's channel pointers. Includes pytest suite + R2 client wrapper + dry-run/no-upload modes. App-manifest concurrency racy by design (acceptable; if_match support reserved for future hardening).
- **Track L (track/flexlib-42)** — NetworkChangeWatchdog wiring: `CascadeNetworkChangeHandler` registers OS-level network change subscription in ApplicationEvents.vb, emits `network_change_observed` key event into the active TraceSessionContext for forensic correlation. v1 is observe-only; cache invalidation handled implicitly by existing NLM gating (72cc0edd).
- **Documentation** — CHANGELOG renamed v4-1-17 anchors to "Unreleased / Foundation Phase" (4.1.17 retired in favor of direct-to-4.2.0); Sprint 29 plan updated with Track G + worktree paths; trace navigation design doc authored.

### Cross-surface activity (per pre-seal sweep)

- **Memory:** 12 files modified today across feedback/project types. New entries: `project_2026_05_09_priority_planning.md`, `project_self_contained_runtime_direction.md`, `feedback_track_launch_prompts_must_name_file.md`. Updated entries: `project_sprint29_updater_vision.md` (delta-from-day-one firm-up), `project_stuck_modal_escape_design.md` (SHIPPED status), `project_flexlib_4218_merge_sequencing.md` (4.1.17-skip firm-up).
- **Worktrees:** Six sprint29 worktrees spawned, all five merged ones cleaned up (D, H, J, M, N); track/flexlib-42 retained with Tracks B + L; braille-research and multi-radio quiet today.
- **External infra:** No new R2 / Cloudflare / NAS service changes today (jjf-data repo quiet). NAS used for backups (memory + private archives).
- **Dropbox:** No tester publish today (no new debug build at end-of-day; existing nightly stands). Tomorrow's plan to generate test packages (per Noel) will refresh.
- **For-claude/for-noel:** No new pull-docs round-tripped today; the stuck-modal-escape memory caught up to "shipped" status which retires that for-noel design pull.
- **Sealed cleanup:** D/H/J/M/N branches deleted; B/L preserved on track/flexlib-42; C branch deleted (its work landed directly on main).

### Decisions made today

- **No 4.1.17 release.** Going direct to 4.2.0 with FlexLib 4.2.18 absorbed. CHANGELOG section renamed "Unreleased / Foundation Phase — staging for 4.2.0."
- **Self-contained .NET 10 installer for 4.2.0 from day one.** Was previously framed as "Sprint 30 candidate"; firmed up tonight after the friction-tax-asymmetry argument. Single publish flag + NSIS template adjustment + ~150 MB installers. Defer NativeAOT (WPF reflection patterns block it; SmartSDR's NativeAOT path doesn't apply).
- **Delta updates from day one.** Previously framed as "v2 optimization"; firmed up tonight after Noel's "if it takes a few more tracks why not ship the version that does what we want." Per-file LZMA via FORMAT_XZ at upload + R2 content-addressable storage + client-side decompression. Roarbox cross-file bundling considered then deferred — bandwidth is free on R2, the additional 10-20% dedup gain doesn't justify the operational complexity.
- **Track-launch-prompt convention firmed up.** Memory entry captures: launch prompts MUST name `TRACK-INSTRUCTIONS.md` explicitly. "Follow track instructions" is ambiguous; "read TRACK-INSTRUCTIONS.md" is reliable.

### Outstanding for tomorrow

- **Track E (firmware update Phase D)** — depends on D being on main (now merged). Can spawn whenever ready. Closes the third 4.2.0 ship gate.
- **Test packages** for 4.1 work and 4.2 work — per Noel, generate tomorrow.
- **Track J's deferred items** — fresh-VM install test (need clean VM), real-radio smoke test (need radio session).
- **End-to-end delta update integration test** — once a real release manifest exists on R2, verify D + M + N work together against live infrastructure.
- **Foundation Phase changelog audit** — small polish surface; missed entries for action-aware no-radio announcements, smarter crash + diagnostic data, filter-edge unification.
- **Roarbox NVDA Remote Server install** (per Doug ask 2026-05-08) and ntfy notifier setup — both queued.

### Rigmeter snapshot — end of 2026-05-09

- **Today:** 83 commits, 175 unique files, +27,909 / -886 lines (net +27,023). All 83 commits authored by JJ Flexbot.
- **Cumulative:** 102,689 authored code lines + 29,007 authored doc lines = 131,696 total. Docs-to-code ratio 0.35. Snapshot written to NAS as `2026-05-09-eea25eec.json`.

---

## RESUME HERE — 2026-05-09 (Sprint 29 Tracks F + G merged; Track B Phase 3 in flight on cascade branch)

Today's merges to main:
- **Sprint 29 Track F** (`2e03345e`) — tuning UX bundle: StickyAnnouncedMode helper extracted, filter-edge code retrofitted, tuning unity (Up/Down coarse + Shift+Up/Down fine, no more `C` toggle), audio gain hotkeys retired into Audio expander, RIT/XIT 1-4 scale-adjust mode, Settings split (Coarse step + Fine step). Per memory/project_sprint29_tune_redesign.md and memory/project_sprint29_rit_xit_adjust_mode.md.
- **Sprint 29 Track G** (`1dd2aa32`) — stuck-modal escape changelog patch only. The implementation already shipped 2026-05-04 as `fdb987e6`; Track G discovered this and just patched the missing user-facing changelog entry. Memory `project_stuck_modal_escape_design.md` updated to reflect SHIPPED status.

Build state: clean Debug x64 build verified post-merge. Branches deleted, worktrees removed.

**Track B (`sprint29/track-b-cascade`)** still in flight in worktree `C:/dev/jjflex-flexlib-42`. Latest commit: `6de629b9 NetworkChangeWatchdog (standalone class)` — Phase 3 just started. NetworkChangeWatchdog class exists but is NOT yet wired into the cascade entry points. **Wiring is the next concrete work item** for Track B continuation.

**Track C (`sprint29/track-c-feedback`)** branch exists with no worktree; no recent commits. User-initiated feedback session work scoped per memory but not actively in flight.

Sprint 29 plan: `docs/planning/agile/sprint29-pileup-skip-elmer.md` — Track F and G entries can be marked complete; Track B entry shows Phase 1 + Phase 2 done, Phase 3 partial.

## RESUME HERE — 2026-05-08 (after Phase 0 F3-G ships via rarbox-Claude)

Phase 0 launched 2026-05-07 with the "Claude lives on rarbox" pivot. F1 + F2 done via SSH (nginx/certbot/Python/FastAPI installed). F3-G handed off to rarbox-Claude with full briefing. Resume:

1. On rarbox: `cd /home/ner/jjflex-ng && claude`
2. Paste the kickoff prompt — it tells rarbox-Claude to read `docs/planning/active/rarbox-claude-F3-G-briefing.md` (which references the procedural runbook `rarbox-setup-runbook-for-claude.md`)
3. Watch rarbox-Claude execute F3 → F4 → F5 → G; verify when prompted
4. **F5 confirmation gate:** generate Cloudflare Origin Certificate (Cloudflare dashboard → SSL/TLS → Origin Server → Create Certificate) and install at `/etc/ssl/cloudflare/jjflexible.radio.pem` + `.key` before nginx config goes in
5. After Section G passes, paste the report-back here so the rarbox-operator memory entry can be promoted from tentative to confirmed (or, if it went sideways, lessons recorded)

**Other for-noel pulls still queued (lower priority):**
- `docs/planning/for-noel/2026-05-06-discovery-cascade-v3-design-pull.md` — discovery cascade v3 design (decision: v3 supersedes R6 vs layers alongside)
- `docs/planning/for-noel/2026-05-04-foundation-drop-test-pull.md` — foundation drop test (still untouched)
- `docs/planning/for-noel/2026-05-04-sprint28-bug-bundle-questions-pull.md` — Q2 still open (RunsWithoutRadio + action-aware no-radio)
- `docs/planning/for-noel/2026-05-04-42-release-execution-plan-pull.md` — strategic context (mostly executing now via Phase 0)

---

## 2026-05-07 end-of-day seal: Phase 0 launch + "Claude lives on rarbox" pivot

**The big shifts.** Phase 0 — the Cloudflare R2 + DNS + rarbox setup that every 4.2.0 external dependency hangs on — went from "queued" to "in flight." DNS for `jjflexible.radio` moved to Cloudflare; `crashes.jjflexible.radio` resolves through Cloudflare's edge; nginx + Python + FastAPI installed on rarbox; F3-G handed off to rarbox-Claude as the first concrete trial of the "Claude lives on rarbox" execution model. Three architectural decisions captured (hybrid storage, on-box Claude model, ntfy push architecture).

### External infrastructure (today's primary work)

- **Cloudflare onboarding:** `jjflexible.radio` zone added; nameservers flipped at register.radio. Active in <5 min — `.radio` propagates faster than expected.
- **DNS A record:** `crashes.jjflexible.radio` → `178.156.204.128`, Proxied (orange cloud). Verified resolving via Google DNS to Cloudflare anycast (`104.21.31.128`, `172.67.176.135`, plus IPv6 dual-stack).
- **rarbox F1 — nginx + certbot:** `apt install -y nginx certbot python3-certbot-nginx` → nginx 1.26.3-3+deb13u2, certbot 4.0.0-2, python3-certbot-nginx 4.0.0-2. nginx.service auto-enabled. UFW already had 80/443 open per `project_rarbox_hardening.md`.
- **rarbox F2 — Python venv:** `/opt/jjflex-receiver/venv` with fastapi 0.136.1, uvicorn 0.46.0, pydantic 2.13.4, python-multipart 0.0.27. Imports clean.

### Architectural decisions captured today

- **Storage design (hybrid, approved):** zip on disk (`/var/lib/jjflex-receiver/<date>/<uuid>.zip`) for forensic preservation + SQLite index at `index.db` for triage queries + JSON sidecar per bundle (`<uuid>.json`) as the rebuildable source of truth. Honors auditable-systems preference + preserves byte-perfect user uploads.
- **"Claude lives on rarbox" pivot (tentative pending F3-G validation):** mid-trial shift from SSH-from-elsewhere to local Claude Code session ON rarbox. Triggered by quote-escape pain on F2 verify (PowerShell→bash→python heredoc) plus looking ahead at writing 100+ line app.py via heredoc. `project_claude_as_rarbox_operator.md` updated with full Evolution section; original SSH model preserved as historical context (revertable if F3-G goes sideways).
- **ntfy push architecture (firm decision):** self-hosted ntfy server (likely roarbox per dynamic-services framing) with `upstream-base-url: https://ntfy.sh` for iOS APNs relay. Topic names leak to ntfy.sh; message bodies stay self-hosted. Approved against `project_no_silent_phone_home.md` as user-initiated subscription. New memory: `project_ntfy_push_architecture.md`. Three implementation questions added to research queue (upstream-base-url verification, host decision, v1 use-case scoping).

### Repo additions (committed in this seal)

- **NEW:** `docs/planning/active/rarbox-claude-F3-G-briefing.md` — ~280-line handoff briefing for rarbox-Claude. Inlines load-bearing memory excerpts (crash-triage flow, no-silent-phone-home, auditable-systems) since rarbox-Claude has its own disjoint memory tree. Includes storage schema, endpoint contracts, validation rules, F5 confirmation gates, out-of-scope reminders.
- **MODIFIED:** `docs/planning/active/research-queue.md` — timestamp bumped to 2026-05-07; "In flight" populated with Phase 0 F3-G; Phase 0 entry restructured (Section A done / F in flight / B-E queued); three ntfy items added to Queued — agent-ready.
- **MODIFIED:** `CLAUDE.md` — End-of-day section now anchors `backup-memory-to-nas.ps1` and `backup-private-to-nas.ps1` at repo root with explicit absolute paths + invocation-pattern note (call-operator preferred over `powershell -File`, which silently exits 0 on bad paths). Tonight's seal hit this footgun — caught it because the repeated invocation revealed the silent failure.

### Memory updates (separately backed up to NAS in tonight's seal)

- `project_claude_as_rarbox_operator.md` — added Evolution section (~50 lines) for the on-box pivot; frontmatter description and MEMORY.md index line updated.
- `project_ntfy_push_architecture.md` — NEW. Decision spec, privacy posture, open implementation questions.
- `MEMORY.md` — two index lines updated (ntfy added, rarbox-operator updated).

### Cross-surface state at end of 05-07

- **Main repo** (`feature/cache-writer-backport`): 3 file changes today (briefing + research-queue + CLAUDE.md); pushed in this seal.
- **External (Cloudflare):** zone active for `jjflexible.radio`; one A record live; Sections B-E queued for Noel UI work.
- **External (rarbox):** packages installed, Python venv ready, nothing yet listening on 8000/443. Receiver app NOT yet deployed. nginx still serving the default Debian page on 80/443.
- **rarbox-Claude:** briefing + runbook files dropped at `/home/ner/jjflex-ng/docs/planning/active/`; session not yet kicked off — that's tomorrow.
- **NAS:** memory + private snapshots refreshed (`memory-20260507-235826.zip` + `private-20260507-221459.zip`).
- **Other worktrees:** no activity (`track/flexlib-42`, `track/braille-research`, `track/multi-radio` quiet).

### Skipped today (per CLAUDE.md skip rules)

- **Daily debug publish to Dropbox:** no new debug build (docs + setup work only)
- **Rigmeter snapshot:** docs-only day; values mostly unchanged from yesterday's heavy-doc snapshot

### CLAUDE.md drift check

- **Fixed tonight:** script-path anchoring + invocation-pattern note (see "Repo additions" above).
- **Still pending from 05-06 seal:** stale NAS path reference, sweep pattern reference, step ordering for publish-daily. Queued for next CLAUDE.md polish pass.
- **Still pending from 05-04 seal:** publish-daily → publish-nightly rename across script + CLAUDE.md + filenames.

### What's set up for tomorrow

- **Kick off rarbox-Claude** to execute Phase 0 Section F3-G (resume path in RESUME HERE above).
- **Generate Cloudflare Origin Certificate** at the F5 confirmation gate.
- **Promote rarbox-operator memory entry** from tentative to confirmed after F3-G completes (or record lessons if it goes sideways).
- **Phase 0 Sections B-E** (R2 bucket + `data.jjflexible.radio` custom domain + R2 API tokens + GitHub Action sync) remain queued for Noel UI work.

---

## 2026-05-06 end-of-day seal (sealed 05-07 morning after surgery-recovery pain night)

**The big wins.** R6 cache-writer backport landed end-to-end. Don connected to his radio in 296ms via the cached IP — first real-world validation that the write-then-read chain across the 4.1 / 4.2 line works. Plus discovery cascade v3 — six research streams synthesized into a unified design memo that supersedes R6 — committed and pulled to for-noel/.

### Code that landed (main repo, branch `feature/cache-writer-backport`)

- **e2d4ebea** — Cache writer backport: 4.1 line seeds `radioConnectionCacheV1.xml`. Closes the chicken-and-egg in `project_autoconnect_no_ip_dead_end.md`. Without this, R6's cache-reader has nothing to read on first connect; with this, the 4.1 line lays the cache so R6 (running off 4.2.18) finds the IP on the very next launch. Don's 296ms reconnect proves the write-then-read pipeline.
- **e7e2e3b2** — Cache writer: use `FlexVersion.ToString` for round-trip-safe version string. Polish-only fix: prior code stored the version as a packed long (something like "1127020893346674"), which R6 parses as 0.0.0.0 and trips up FlexLib 4.2.18 feature gating. Doesn't break the connect itself, so Don's 4.1.16.241 build still works fine — but the 4.1.16.242 build with this fix was archived to NAS rather than shipped to Don, since the next public build picks it up automatically.
- **1e21f563** — Discovery cascade v3 research: 6 streams complete, 1 awaiting hardware. 4,276 insertions of memos and synthesis notes.
- **0c5ddf00** — Discovery cascade v3 design memo synthesized. 826 insertions, 6 deletions.
- **f4256aa4** — Archive Don's 2026-05-06 trace corpus + for-noel v3 review pulls. 2,991 insertions. Don's traces preserved in repo for future bisects; v3 pulls added to for-noel/.
- **b46388ec** — Archive 4.1.16.242 polish build — Don doesn't need to act on it. 54 insertions (zip + NOTES on NAS only).

### Code that landed (flexlib-42 worktree, branch `track/flexlib-42`)

- **5bfc6501** — DiscoveryChain: log per-rung outcome at Info regardless of success. Makes per-rung diagnostic visibility unconditional — was Verbose-on-failure, now Info-always.
- **bd3d2035** — RadioConnectionCache: use FlexVersion.ToString for round-trip-safe write. Same fix as e7e2e3b2, applied to the 4.2 line so the cache stays format-compatible across the 4.1/4.2 boundary.

### WIP committed during this seal (Discovery.cs R6 instrumentation)

`Discovery.cs` in the flexlib-42 worktree carries 246 lines of R6 silent-discovery diagnostic instrumentation: unconditional build-marker, NIC enumeration, bind-attempt logging, `SelfTest()` (loopback / NIC-self / limited-broadcast self-test before main Receive loop), and `SyncReceiveDrain()` (5-second sync receive on the bound socket before async handoff). Per `project_flexlib_4218_discovery_investigation.md`, R1–R5 falsified every named source-level suspect and R6 chain-not-gate dissolves the investigation's blocking criticality — so this instrumentation is parked diagnostic work, not a planned shipping feature. Sealed here as a clearly-labeled WIP commit so the experiment stays preserved + pushable rather than living indefinitely as a working-tree edit.

### External infrastructure work (uncommitted on 05-06 EOD; committed in this seal)

A pivot from pure code work into ops planning. Rarbox is the existing VPS hosting `crashes.jjflexible.radio`; roarbox is the newer/faster box being repurposed (see `project_roarbox_vs_rarbox.md`). Five new planning docs:

- `rarbox-bootstrap.md` — Claude Code install runbook for the existing rarbox VPS so the on-box Claude session can take over Phase 0 receiver setup.
- `roarbox-bootstrap.md` — equivalent for roarbox: NOPASSWD setup for `noel`, install Claude Code, then hand off to on-box session.
- `roarbox-account-cleanup-runbook.md` — multi-tenant cleanup procedure (rename `patrick` → `borris`, decide Doug's NOPASSWD status, etc.).
- `roarbox-upgrade-parts-list.md` — CPU upgrade parts shopping list (1× E5-2620 v2 → 2× E5-2697 v2, the official R620 dual-CPU ceiling, plus shroud + fans).
- `chris-roarbox-inspection-questions.md` — four pre-purchase questions for Chris Polk so Noel doesn't ship the wrong shroud or fan complement.

### Helper / workflow updates

- `screen-reader-setup.md` — added one sentence noting NVDA 2026.1 is current and includes accessibility improvements relevant to web-style content (covers the SmartLink WebView2 login path).
- `research-queue.md` — added SmartLink login silent-validation manual-test entry; added NVDA-2026.1-released note in Recently completed.
- `debug-notes.txt` — replaced with the cache-writer-fix note for Don (the F2+M debug-notes content moved to `debug-notes.sprint28-bugbundle.txt` so the canonical `debug-notes.txt` always reflects the latest unsent debug build context).
- `JJFlexRadio.chm` — rebuilt (2-byte change; routine help-content sync).

### Cross-surface state at end of 05-06

- **Main repo** (`feature/cache-writer-backport`): 8 commits ahead of where the day started; sealed and pushed in this run.
- **`track/flexlib-42` worktree**: 2 commits + 1 WIP commit (Discovery.cs R6 instrumentation); pushed in this run.
- **`track/braille-research` worktree**: handoff.md edits committed and pushed in this run; no other 05-06 activity.
- **`track/multi-radio` worktree**: hamlib-integration-spike.md license clarifications (LGPL-vs-MIT phrasing tightened, `send_morse` scope note added, refresh-LICENSE.txt question added) committed and pushed in this run.
- **NAS**: 4.1.16.242 archive already in place; memory + private + stats snapshots refreshed in this seal.

### What's set up for next session

- **Discovery cascade v3 design pull** is the priority for Noel when energy returns. Short pull is `2026-05-06-discovery-cascade-v3-design-pull.md`; full memo is `2026-05-06-discovery-cascade-v3-full-memo.md`. Decision needed on whether v3 supersedes R6 in the chain or layers alongside.
- **Chris Polk has the four inspection questions** — when Chris answers, parts can be ordered, and the roarbox CPU upgrade arc can proceed.
- **rarbox / roarbox bootstraps** are runbooks Noel executes from his Windows machine; either can fire when convenient.
- **No changes pending merge to main**. Foundation/polish work on `sprint28/home-key-qsk` still awaits Noel's foundation-drop test pull. 4.2.0 work on `track/flexlib-42` still gated on the three 4.2.0 ship gates per `project_main_branch_41_posture.md`.
- **R6 instrumentation in flexlib-42** is parked as a labeled WIP commit; can be revived if a future trace surfaces a new lead, or pruned during the next flexlib-42 cleanup pass.

### Rigmeter snapshot — end of 2026-05-06

**Grand totals (authored, excluding vendor):**
- Files: 774 | Lines: 155,602 | Words: 766,534 | Chars: 7,164,564
- Per-category authored: code 102,808 lines; text_data 11,797 lines; docs 35,129 lines; build 5,868 lines
- Vendor totals: code 51,437 lines; text_data 1,211 lines; build 592 lines

**Top languages by authored lines:**
- C#: 77,453 (75.3% authored) — FlexLib wrappers, JJFlexWpf, JJTrace, JJLogLib, JJPortaudio, P-Opus, etc.
- VB.NET: 17,343 (16.9% authored) — main app + globals
- XAML: 4,985 (4.8% authored) — UI controls + dialogs
- Python: 3,027 (2.9% authored) — rigmeter + tools

**Today's git activity (05-06, main + flexlib-42 + WIP committed in this seal):**
- Commits: 8 + 1 WIP + 3 seal-day commits = ~12 across surfaces
- Insertions: ~9,150 across 30+ files
- Deletions: ~110 (mostly debug-notes.txt rewrite)
- **Caveat:** rigmeter `today` ran on 05-07 and reported 0 because we're a day past 05-06 local. Numbers above are reconstructed from `git log --shortstat` per surface.

**Fun comparisons (authored only):**
- Braille volumes (≈100K cells each): 71.6
- Moby Dicks (~210K words): 3.7
- King James Bibles (~783K words): 0.98
- Read-aloud time at 150 wpm: 85.2 hours (5,110 minutes)
- Printed pages (50 lines/page): 3,112
- Stack-of-printed-pages height: 12.4 inches (31.6 cm)
- Docs-to-code ratio: 0.34 (authored docs / authored code, by lines)

**Trend across 12 historical snapshots** — code base grew 102,607 → 102,808 (+201) and doc base grew 28,692 → 35,129 (+6,437) since 05-05. Heavy doc day.

**NAS JSON snapshot:** `\\nas.macaw-jazz.ts.net\jjflex\historical\stats\2026-05-06-b46388ec.json`

### CLAUDE.md drift check — three flagged items (Step 6)

1. **Stale NAS path reference at line 334.** CLAUDE.md says `publish-daily-to-dropbox.ps1` "Copies the newest debug zip from NAS `nightly\` to Dropbox top level." There is no `nightly\` folder on NAS — the actual layout is `historical\<version>\x64-debug\`. The script's own docstring is correct (`\\nas...\jjflex\historical\<expected>\x64-debug\JJFlex_<expected>_x64_debug_*.zip`); only CLAUDE.md is stale.

2. **Stale sweep-pattern reference at line 334.** CLAUDE.md says the publish-daily script replaces `JJFlex_*_debug*.zip` and `NOTES-*-debug*.txt`. Actual top-level Dropbox filenames are `JJFlex_<version>_x64_daily.zip` and `NOTES-daily.txt`, and today's run swept `JJFlex_4.1.16.236_x64_daily.zip` and `NOTES-daily.txt` (matching the `*_daily.*` pattern noted in the 05-04 publish-nightly rename queue, not the `*_debug*.*` pattern). The script source treats both patterns; CLAUDE.md should reflect that.

3. **Step ordering implied vs. required.** CLAUDE.md lists publish-daily as Step 1, but the script refuses on dirty-tree-with-no-matching-NAS-archive (which is the most common state when sealing the day's work). Practically, Step 5 (commit/push) must run first to reach a clean tree, then publish-daily can build and promote. Adding a one-line note about ordering — "if HEAD does not match an existing NAS archive, do Step 5 first so the tree is clean" — would prevent the next-day-Claude from hitting the same gotcha.

Plus the still-pending publish-daily → publish-nightly rename queued from 05-04. Captured in the 05-04 seal "Tomorrow's autonomous-pass" subsection. Surface still uses `daily` naming everywhere in script + CLAUDE.md + filenames.

None of these block the seal as-completed today; flagging for a future tidy-up pass.

---

## 2026-05-04 end-of-day seal: foundation drop merged to sprint28/home-key-qsk + 4.2.0 release plan + format-preference learnings

**Big day.** Two parallel tracks landed and merged: stuck-modal escape (the 200-second-trap-on-Don's-radio fix) and the 7-bug polish bundle from the 2026-04-28 testing session. Both branched from sprint28/home-key-qsk per the new "main = 4.1 working branch" strategic posture (see new memory entries) — testable against current FlexLib 4.1.5 baseline without waiting on 4.2.18 silent-discovery resolution. Strategic execution plan written for the 4.2.0 release covering crash reporter + updater + firmware updater, with Phase 0 runbook for Cloudflare R2 + DNS + rarbox setup. Five new memory entries: two architectural (independent merge events, main = 4.1 posture), three workflow (open questions to for-noel, screen-reader textual markers, test matrix vs guided paper vs for-noel pull). Plus today's substantial format-preference learnings on testing deliverables.

### Code that landed

- **Stuck-modal track** (commit `de239328` merge): 11 files, ~600 LOC. State-aware connecting modal subscribed to `ConnectionProfiler` events, always-honored Escape with Critical-level cancel speech, 60-second escalation with diagnostic-rich text from profiler events, 5-minute hard auto-cancel ceiling, verbosity opt-out toggle in Settings → Notifications, counting earcons (1, 1+1, 1+1+1) for phase progression, gating of phase speech on phases-taking-longer-than-500ms (fast common case stays unobtrusive), 73-Morse-twice fix on the disconnect path. Builds clean.
- **Bug bundle track** (commit `ee8faebb` merge): 4 files, ~187 LOC. CW prosign pause primitive in `MorseNotifier.cs` (so `73 SK <pause> EE` instead of `73 SKEE`); Squelch Level skip in arrow-nav when Squelch off (mirrors RIT/XIT pattern); window-level no-radio guard for universal Home keys (R/M/X/Q/V/=) in `MainWindow.xaml.cs` (so they speak no-radio guidance when no radio connected); Slice and Slice Operations purpose-naming ("Slice selector: slice A active" / "Slice operations: slice A controls"); Classic and Modern field-order parity; `MainContent` named to fix dialog-close "pane" announcement; `PlayCwSK` ee close fires on all three exit paths (re-verify revealed it WAS still broken — Noel's morning-of-04-28 partial retraction was based only on the with-radio path).

Both tracks pushed to origin/nromey on `sprint28/home-key-qsk`.

### Strategic + workflow memory captured today

- `project_main_branch_41_posture.md` — main = 4.1 working branch until three 4.2 ship gates clear (firmware push safety + crash reporter + update plan). Self-prunes when 4.2.0 ships. Pairs with the existing FlexLib 4.2.18 cascade memory.
- `project_independent_merge_events.md` — branch a fix from the version it's TESTABLE against, not the calendar-current major version. Diagnostic question: "what's the minimum baseline this fix can be tested against?"
- `feedback_open_questions_route_to_for_noel.md` — questions for Noel MUST be in `for-noel/`, never buried in active/working dashboards.
- `feedback_screen_reader_textual_markers.md` — NVDA/JAWS default to font-attribute-announcement OFF. Use `////text////` for strikethrough; textual prefixes (`**WARNING:**`, `**CRITICAL:**`) for emphasis; never visual-only formatting alone.
- `feedback_test_matrix_vs_guided_paper.md` — matrices are storage; for-noel test pulls are Noel's preferred execution format; guided walkthroughs are an alternate format for other testers (Don, Justin). Captured after two iterations of wrong-format delivery on the same task.

### Planning artifacts produced

- `docs/planning/active/sprint28-bug-bundle-triage.md` — full status of all 14 entries from 2026-04-28 briefing.
- `docs/planning/active/research-queue.md` — refreshed with completed tracks + new awaiting-Noel items.
- `docs/planning/for-noel/2026-05-04-sprint28-bug-bundle-questions-pull.md` — bug-bundle DESIGN-entries Q2 (RunsWithoutRadio + action-aware no-radio) still open; Q1 + Q3 auto-resolved.
- `docs/planning/for-noel/2026-05-04-42-release-execution-plan-pull.md` — five-phase execution sequence + Phase 0 runbook for Cloudflare R2 + DNS + rarbox. Five open questions; tomorrow afternoon's prep work (Azure signup + Cloudflare R2 enable) addresses some implicitly.
- `docs/planning/for-noel/2026-05-04-foundation-drop-test-pull.md` — Noel's test pull for today's two tracks. **PRIORITY for first session post-recovery.**
- `docs/planning/agile/pre-4.2-foundation-drop-test-matrix.md` — same tests in storage-matrix format for accumulation.
- `docs/planning/agile/pre-4.2-foundation-drop-guided-walkthrough.md` — same tests in guided-walkthrough format (alternate for Don/Justin).

### What's set up for tomorrow

- **Foundation drop is on sprint28/home-key-qsk and pushed.** Awaiting Noel's test results to propose the merge to main as the actual foundation drop event.
- **`track/flexlib-42`, `track/discovery-fallback-chain`, `track/braille-research`, `track/multi-radio` worktrees still parked** — they handle the 4.2.0 work and don't merge to main until firmware + crash reporter + updater are operational per `project_main_branch_41_posture.md`.
- **Bug-bundle DESIGN follow-up queued** — two entries (RunsWithoutRadio + action-aware no-radio) waiting on Noel's Q2 ACK in for-noel pull. When ACK'd, restart CLI session in fresh worktree on a new branch from sprint28/home-key-qsk for ~30-100 LOC.
- **Three days of priority pulls + execution plan await morning reading** when Noel's recovered. Test pull is the load-bearing one; execution plan is strategic context.

### Surgery context

Surgery 2026-05-05 8:30 AM Central, ~1hr procedure per `project_surgery_2026_05_05.md`. Possible light afternoon/evening capacity. Tomorrow afternoon Noel may do Cloudflare R2 + Azure prep work (Q2 + Section B from the 4.2.0 execution plan); that's optional, no pressure. Test pull for today's foundation drop is the priority when energy permits.

### Tomorrow's autonomous-pass: daily → nightly rename

Per `project_sprint29_updater_vision.md` (channel renamed 2026-05-03) and Noel's reminder tonight: the rename of `publish-daily-to-dropbox.ps1` (and its many internal "daily" references) to `publish-nightly-to-dropbox.ps1` is a focused-pass tomorrow item. ACK'd autonomous tonight. Surface includes:

- Script filename: `publish-daily-to-dropbox.ps1` → `publish-nightly-to-dropbox.ps1`
- Internal references in the script (~30 mentions of "daily" in comments, variable names, output strings, file naming patterns: `JJFlex_*_x64_daily.zip`, `NOTES-daily.txt`)
- Dropbox top-level filenames: change to `_nightly.zip` and `NOTES-nightly.txt`
- Sweep patterns: extend to handle BOTH `*_daily.*` (transitional) AND `*_nightly.*` so first post-rename run cleans up the lingering daily artifact
- CLAUDE.md references throughout the End-of-day workflow section
- Tonight's seal artifacts on Dropbox top level still use `daily` naming — they'll be swept on the first nightly-renamed run

### Rigmeter snapshot — end of 2026-05-04

**Grand totals (authored, excluding vendored FlexLib + PortAudio + Opus):**
- Files: 752 | Lines: 147,136 | Words: 689,903 | Chars: 6,587,608
- Per-category authored: code 102,696 lines; text_data 17,322 lines; docs 22,092 lines; build 5,026 lines
- Vendor totals: code 51,437 lines; text_data 1,211 lines; build 592 lines

**Today's git activity (since midnight local 2026-05-04):**
- Commits: 13 (JJ Flexbot)
- Unique files: 35
- Insertions: 4,014 | Deletions: 748 | Net: +3,266 lines

**Top languages by authored lines:**
- VB.NET: 17,343 (16.9% of authored code) — the primary app + globals
- Python: 3,027 (3.0% authored) — rigmeter + tools
- XAML: 4,985 (4.9% authored) — UI controls + dialogs
- C#: rest (FlexLib wrappers, JJFlexWpf, JJTrace, JJLogLib, JJPortaudio, P-Opus)

**Fun comparisons (authored only):**
- Braille volumes (≈100K cells each): 65.9
- Moby Dicks (~210K words): 3.3
- King James Bibles (~783K words): 0.88
- Read-aloud time at 150 wpm: 76.7 hours (4,599 minutes)
- Printed pages (50 lines/page): 2,943
- Stack-of-printed-pages height: 11.8 inches (29.9 cm)

**Docs-to-code ratio:** 0.28 (authored docs / authored code, by lines). Trending up day-over-day as the planning doc surface accumulates.

**Snapshot JSON:** `\\nas.macaw-jazz.ts.net\jjflex\historical\stats\2026-05-04-b055f84e.json`

**Trend across 10 historical snapshots:** doc base lines grew from 22,092 to current — most of today's +3,266 net is the planning doc burst (research-queue, triage, three for-noel pulls, two test-format docs, AAR). Code change today was the bug-bundle merge (~187 LOC) — net code growth is small; the day was design-density, not code-density.

## 2026-05-03 evening seal: nine-doc for-claude ingestion → seven memory entries; API.cs / HAAPI.cs ruled out of R4 investigation; SmartSDR ILSpy decompile authorized as next pivot

**No code on main today; ingestion + investigation day.** Spent the session processing the for-claude doc batch Noel promoted from for-noel during his evening review pass, plus an end-of-day FlexLib API.cs / HAAPI.cs source-diff that was the next-step in the R4 investigation per the existing memory. Seven memory entries landed (three new, four substantively updated); MEMORY.md index refreshed; nine for-claude source docs deleted per protocol; FlexLib 4.2.18 suspect surface narrowed by another pair of files. **Yesterday's seal is captured in commit `e3d877ed` and the 2026-05-02 AAR; that day was the design-backlog clearing day where five engineering tracks got build-now-ship-later authorization.**

### What changed

**Memory store — 3 new + 4 substantively updated:**

NEW:
- `project_smartsdr_decompile_authorization.md` — Noel's "stealing code" framing captured as a generalized authorization. Apply ILSpy/dnSpy on Flex vendor binaries when source diff is exhausted + a working reference implementation exists. Method comparison only, never code transplant. First application: the FlexLib 4.2.18 silent-discovery investigation + the Phase D firmware-update-flow research will inspect the same SmartSDR install for both surfaces.
- `project_brailleelement_jamie_handoff_boundary.md` — JJF builds the brailleElement primitive + JJF's own NVDA add-on. Jamie integrates into OSARA on his own. JJF doesn't author OSARA patches as a default move. Clean cross-AT contribution model that prevents JJF from inheriting OSARA maintenance burden.
- `project_blind_hams_net_helper_redesign.md` — Noel wants the bh-network helper flow (editor → queue → publisher → site) redesigned per friction-tax principle. "Super complicated, worth a re-do." Possibly DB-backed, possibly post-rarbox-migration. Treated as real initiative, not someday item.

UPDATED:
- `project_flexlib_4218_discovery_investigation.md` — added the SmartSDR ILSpy decompile pivot section (parallel investigation path, runs alongside the remaining internal-source-diff candidates). Then end-of-day appended the API.cs + HAAPI.cs diff result: both ruled out (API.cs byte-identical, HAAPI.cs delta is amplifier/metering only). Suspect ranking pivoted again — remaining internal candidates are `HighPriorityTaskScheduler.cs`, `MmcssPipelineScheduler.cs`, `VitaPacketBase.cs`, and the new Filter/NAVTEX/Waveform files.
- `project_sprint29_crash_reporter_vision.md` — full design pass ACK'd with concrete additions: crash + feedback share infrastructure but differ in trigger (crash = automatic + diagnostic-pack-required; feedback = manual + diagnostic-pack-default-on-but-optional); modal-on-next-launch batch pattern (queue crashes mid-session, prompt at next start); "whoopsie" Ctrl+F test command; URL-as-config in code (not user-editable JSON); the three tools (crash + feedback + updater) elevated to load-bearing for any 4.2.x release.
- `project_sprint29_updater_vision.md` — bundle-don't-slice (all 8 phases ship Sprint 29); channel naming RENAMED FROM "daily" TO "nightly" (compile happens overnight, matches GitHub convention for alpha-tier builds; broader rename of `publish-daily-to-dropbox.ps1` + CLAUDE.md references deferred to a focused pass); periodic launch-check OK if not within 2-hour window; silent install desired; Phase D blocked by R4 discovery problem until SmartSDR ILSpy resolves; CI/CD on roarbox → R2 architecture sketched; Phase H visible status bar at bottom-of-window (JAWS/NVDA can read); version cascade target = 4.2.0 (not 4.1.18).
- `project_multi_radio_capability_discovery.md` — added "Add a Radio" UX pattern under the existing Radios menu for surfacing non-Flex backends. Wizard flow: pick vendor + model from Hamlib list, configure connection params, save to per-radio config.
- `project_no_silent_keystrokes_rule.md` — empirical 2026-04-28 retest findings: Ctrl+Up/Down silent (different dispatch path than F3/F4 which work), single-letter R / Squelch silent in Home, Ctrl+F text-entry exception (dialog should still open with no radio so test/diagnostic input remains reachable). No code fixes have landed since 04-28, so the bugs are still open as of 05-03.

**Repo work:**

- LICENSE.txt copyright corrected from placeholder ("Othneil Drew") to Jim Shaffer + Noel Romey + contributors with vendored-third-party-retains-license note. Commit `c3ff88e1`.
- Doc routing snapshot commit `91dc93e7`: 8 for-noel docs promoted to for-claude/ (Noel's review act), 1 new claude-authored pull doc (firmware-install-strategy) staged in for-claude, 3 new priority pulls queued in for-noel/priority/ for tomorrow (CW keying over ethernet, DSP controls, TS-590 menu favorites).
- Memory ingest commit `c92cb145`: nine for-claude source docs deleted post-ingestion (substance now lives in memory entries). Keeps `91dc93e7..HEAD memory/` diffable as the audit trail of "what knowledge each doc contributed."
- New investigation memo at `docs/planning/active/don-flexlib-4218-discovery/api-haapi-diff.md` documenting the API.cs / HAAPI.cs source-diff result + recommended next steps.

### What's set up for tomorrow

- **Three priority pulls await reading**: CW keying over ethernet, DSP controls, TS-590 menu favorites. They're intact in `for-noel/priority/`. CW-keying-over-ethernet is especially worth reading alongside the Hamlib spike notes since the spike review surfaced an open question about CW keying support that referenced AetherSDR.
- **R4 next move:** 30-minute pass through `HighPriorityTaskScheduler.cs`, `MmcssPipelineScheduler.cs`, `VitaPacketBase.cs` in 4.2.18 worktree — these are the highest-suspicion remaining internal source-diff candidates. If clean, escalate to SmartSDR ILSpy decompile per the new authorization memory. Either path resolves the discovery question (success → Phase D firmware-update can proceed; failure → install-strategy concern in `project_firmware_install_dependency_strategy.md` becomes load-bearing).
- **Five engineering tracks still authorized for build-now-ship-later** from 2026-05-02: `track/multi-radio-foundation`, `track/tuning-unity`, `track/rit-xit-adjust`, `tools/brailleElement` v1, `track/stuck-modal-escape`. Plus today added: `track/crash-reporter` ("very load bearing now" per Noel's ACK).
- Memory + private docs snapshotted to NAS at `historical\memory\memory-20260503-201241.zip` and `historical\private\private-20260503-201242.zip`.
- Daily-debug promotion to Dropbox top level: SKIPPED (docs/memory-only day, no fresh debug build produced; per CLAUDE.md rule, prior day's daily still represents current code state).
- Rigmeter snapshot: SKIPPED (docs-only day, rigmeter values unchanged from yesterday per CLAUDE.md rule).

## 2026-05-01 evening seal: 1Password SSH agent stood up end-to-end across rarbox + andre + romeyserv; blind-hams-and-solar exploration brief drafted for next phase

**No code on main today; infrastructure + planning day.** Migrated Noel's SSH from passphraseless on-disk `nertop` key to 1Password vault-served keys, with per-host `~/.ssh/config` stanzas constraining each connection to its specific key (avoids the MaxAuthTries-vs-multi-key-agent footgun that bit during bootstrap). Three servers now reachable by short alias from PowerShell ssh AND SecureCRT, both routing through 1Password with biometric/PIN approval per app per unlock window. Wrote five new memory files (two feedback, two project, one reference) capturing today's lessons, plus a separate planning doc that briefs the next phase: a structured exploration of blind-hams-network + solar tooling currently scattered across his WSL + Andre's `3.onj.me` server, with an eye toward migrating the dynamic pieces to rarbox.

### What changed

**SSH stack — laptop side:**
- 1Password Developer setting "Use the SSH Agent" enabled (single toggle in current 1Password version, no separate system-wide-pipe toggle to flip).
- Critical lesson surfaced: 1Password reports "running" badge but the `\\.\pipe\openssh-ssh-agent` named pipe doesn't actually bind until 1Password is fully QUIT from system tray and relaunched. Closing the window isn't enough — pipe binds at process startup of the long-lived tray process.
- Windows OpenSSH `ssh-agent` service set to **Disabled** (so 1Password owns the standard pipe; otherwise they'd race).
- `VANDYKE_SSH_AUTH_SOCK = \\.\pipe\openssh-ssh-agent` env var set User-scope so SecureCRT delegates agent ops to the 1Password pipe.
- SecureCRT Global Options → SSH2: identity file field cleared (the hint text "(when blank, keys in the SSH Agent are tried)" is the agent fallback).
- Two new ed25519 keys generated in 1Password vault: `nertop-1pw` (Noel's main client identity, used on rarbox + romeyserv) and `andre-1pw` (used only on 3.onj.me — the "exercise" key from when we walked through one-key-per-server compartmentalization before realizing it's enterprise overkill for personal infra).
- Five orphan SSH keys (old 1Password experiments that never got working) deleted from vault. Agent now serves exactly one key per connection request.
- `~/.ssh/config` populated with three host stanzas (andre, rarbox, romeyserv) each pinning `IdentityFile` + `IdentitiesOnly yes` to constrain offerings.
- Two pubkey files on disk: `C:\Users\nrome\.ssh\nertop-1pw.pub` and `andre-1pw.pub`. These are the indirection layer ssh uses to identify which agent-served key to ask for; private halves never touch disk.

**SSH stack — server side:**
- rarbox (`rarbox.macaw-jazz.ts.net`): `nertop-1pw.pub` appended to `~ner/.ssh/authorized_keys`.
- 3.onj.me as `ner` (Andre's server): `andre-1pw.pub` appended to `~ner/.ssh/authorized_keys`.
- `nas.macaw-jazz.ts.net` as `ner` (romeyserv/NAS): `nertop-1pw.pub` appended to `~ner/.ssh/authorized_keys`.
- Old `nrome@nertop` pubkey (the on-disk passphraseless key) is still authorized on all three. Soak-week plan: retire after confidence builds; scheduled remote agent set up to draft a retirement checklist 2026-05-08 (see below).

**Repo work:**
- New planning doc: `docs/planning/blind-hams-and-solar-exploration/README.md`. Captures the next phase brief — Noel's blind-hams-network site (Jekyll, repo `nromey/bh-network`, hosted at `data.blindhams.network` via Andre's `3.onj.me`), the solar tooling (Python wrapping IRI Fortran, generates reports an ElevenLabs voice reads on AllStar), the long-standing vision for a location-aware accessible propagation site (which doesn't currently exist anywhere — PSK-reporter's map is image-only and unreadable to screen readers), and a structured exploration plan with explicit deliverables (inventory.md, categorization.md, migration-plan.md, questions-for-noel.md, risks.md). Pre-decision: hybrid execution path — autonomous overnight subagent for mechanical inventory, interactive morning session for migration-plan judgment.

### Memory updates today (5 new + index)

- **feedback** `feedback_read_hardening_memory_first.md` — when a host has a `project_*_hardening.md` memory entry, READ it before issuing commands. Counters today's miss where I used the public IP for rarbox despite the Tailscale-only lockdown being in both the most recent commit message AND the rarbox hardening memory.
- **feedback** `feedback_match_threat_model_not_textbook.md` — ask threat model before recommending compartmentalization; for personal infra, one key per laptop is usually enough. Counters today's over-architecting of the one-key-per-server pattern.
- **project** `project_1password_ssh_setup.md` — full live state of the 1Password SSH setup as of 2026-05-01. Two keys, three host stanzas, env vars, gotchas, and the not-yet-done rarbox-as-server-outbound work referencing the existing `rarbox-key-setup.txt`.
- **reference** `reference_1password_securecrt_setup_windows.md` — replicate-on-new-machine quick reference. Env var, SecureCRT settings, 1Password developer settings, the tray-quit-relaunch gotcha, the MaxAuthTries pattern, the bootstrap command shape with `IdentitiesOnly=yes` + `IdentityAgent=none` + `StrictHostKeyChecking=accept-new` flags.
- **project** `project_blind_hams_solar_context.md` — strategic context for the blind hams + solar work. The "no other accessible propagation site exists" framing is load-bearing for prioritization decisions in the upcoming exploration phase.
- MEMORY.md index updated with all five entries under appropriate sections (External Resources for the project + reference 1Password entries; Development Practices for the two feedback entries).

### Scheduled remote agent

- Created routine `trig_01PXBVXN45AzoScPg7qCdEk1` ("On-disk nertop SSH key — soak checkpoint") via `/schedule`. Fires once at 2026-05-08T13:00:00Z (Friday, 8am Central) on the standard env. Job: open a PR with `nertop-retirement-checklist.md` containing pre-flight verification commands, local file deletion commands, per-server pubkey cleanup steps, and rollback plan. Self-contained prompt (remote agent has no local access — can't ssh, can't read memory). Noel reviews PR + executes manually.

### What's set up for tomorrow

- Sleep on the blind-hams-and-solar brief at `docs/planning/blind-hams-and-solar-exploration/README.md`.
- Re-read in the morning fresh; if it captures intent, kick off Path 3 hybrid (autonomous mechanical inventory subagent + interactive afternoon migration plan).
- Decision pending: whether to install Claude Code in WSL or just shell into WSL via `wsl <command>` for the inventory phase. Brief recommends Option A for this exploration; defer the WSL install to a separate session.

## 2026-04-30 evening seal: Don's 4.2.18 silent-discovery bug narrowed across four diagnostic rounds; FLEX-8600 unbox trigger fired; firmware-update work unblocked

**Single-thread investigation day.** All session work centered on Don's report that JJFlex's `track/flexlib-42` build cannot discover his 6300 on the local LAN. Through four diagnostic build rounds (R1 → R4), each shipping to Don's Dropbox folder with screen-reader-friendly NOTES, the suspect list collapsed from "external environment / firewall / firmware" to a single specific code-level difference: the cancellation-token-aware `UdpClient.ReceiveAsync(token)` variant introduced in FlexLib 4.2.18's Discovery.cs. R4 is in Don's folder waiting for tomorrow morning's run; Noel is bringing up the FLEX-8600 with new firmware tonight as a parallel test surface on his own machine. No code committed today on main; all diagnostic instrumentation lives uncommitted in `track/flexlib-42`'s working tree, which is the deliberate posture for throwaway diagnostics.

### What happened across the day, sequentially

- **R1 (early morning):** First diagnostic build added one trace line before VITA filtering on Don's existing R2-base. Outcome: ambiguous — no `rx pkt` lines in trace could mean "right build, zero packets" OR "stale build, no instrumentation." Lesson surfaced and saved as feedback memory: *always include a non-conditional build-marker line in diagnostic instrumentation*.
- **R2 (mid-morning):** Added unconditional build marker, NIC enumeration, and bind confirmation. Don's R2 trace was decisive on three points: build verified (marker present 3x), single Ethernet adapter at 192.168.1.21/24 (no virtual junk — confirms clean environment Noel had described), bind succeeds on UDP/4992. But still zero `rx pkt` lines.
- **Firewall hypothesis (mid-day):** Proposed Windows Firewall path-scoped inbound block, since the test build runs from `C:\Users\Don\jjf-test\` (different exe path than installed JJFlex). NOTES round 3 sent Don an `Allow-an-app` PowerShell one-liner. Don ran it. Trace still showed zero packets. Hypothesis falsified — at least in the form proposed.
- **R3 (afternoon):** Added a pre-loop SelfTest sending three probes (loopback, NIC-self, limited broadcast) to the bound socket. Don's R3 trace showed all three probes received successfully on every cycle. Socket is fully healthy. Failure has to be either upstream of the socket OR in how the main async receive loop reads from it.
- **R4 (evening):** Added a 5-second synchronous receive drain after SelfTest, before the main async loop takes over. R4 deployed to Don's Dropbox folder; Don QSY'd to phone for the night, will run R4 tomorrow morning.

### Memory updates today (2 new + 1 rewritten)

- **New:** `feedback_tester_facing_language.md` — for tester-facing artifacts (NOTES files, in-app messages, error dialogs), use ham-operator vocabulary, NOT programmer vocabulary. Allow-list (socket, port, broadcast, firewall, PowerShell, OUI with brief context). Avoid-list (async, await, tokens, .NET version internals, exception type names, code-path-level abstractions). Use radio analogies where they help. Indexed in MEMORY.md under Development Practices.
- **New (saved earlier this session):** none — the language memory was the primary feedback-rule memory of the day.
- **Rewritten:** `project_8600_unbox_firmware_trigger.md` — TRIGGER MET. New firmware dropped on/around 2026-04-30. The 8600's reservation is over. Firmware-upload mechanics work is now unblocked sprint scope; Phase 10-11 positive NR provider tests on >6300-class hardware can run; Sprint 28's deferred 3+slice release-all-extras test can be run on the 8600. Original gating note flipped from "do NOT suggest unboxing" to "in active play."

### FlexLib 4.2.18 diff sweep results (autonomous parallel work)

While waiting for Don's R4 trace, ran a complete diff across FlexLib_API/*.cs between main and `track/flexlib-42`. Findings:

- **UDP / discovery / broadcast / multicast usage in FlexLib 4.2.18 lives in EXACTLY ONE FILE: `FlexLib/Discovery.cs`.** No other source file binds to UDP, joins multicast, or touches broadcast. This dramatically narrows suspect surface.
- **`FlexLib/API.cs` is byte-identical** between main and 4.2.18. `API.Init()` flow has no functional changes that could affect socket state.
- **`Vita/VitaPacketPreamble.cs`** modernized (BinaryPrimitives.ReadUInt32BigEndian replaces BitConverter+ByteOrder.SwapBytes) but semantically identical — same fields parsed from same byte positions.
- **`Vita/VitaDiscoveryPacket`** got refactored to inherit from new `Vita/VitaPacketBase.cs`, but parsing semantics preserved; AND this code runs *after* the OUI/class filter, so it's downstream of where Don's silent failure happens.
- **`FLEX_OUI = 0x1C2D` and `SL_VITA_DISCOVERY_CLASS = 0xFFFF`** — byte-identical between versions. Filter constants unchanged.
- **`Vita/VitaSocket.cs` is only used by `Radio.cs`** (post-discovery command/data connection). Discovery uses raw `UdpClient`, not VitaSocket.

**Conclusion of the diff sweep:** the bug must be in one of *exactly three places* — the cancellation-token-aware `ReceiveAsync(token)` async machinery, some subtle .NET 10 / Windows runtime interaction with the bound socket, or our race-fix patch (already exonerated by R3's self-test success). R4 disambiguates the first two.

### Fix shape, conditional on R4 outcome

- **R4 outcome A (sync drain receives radio packets):** The fix is one line in our wrapper — replace the `#if NET6_0_OR_GREATER` token-aware `await udp.ReceiveAsync(token)` with the no-token `await udp.ReceiveAsync()` (which is the 4.0.1 pattern that already works). Plus a MIGRATION.md note so future FlexLib upgrades don't re-introduce the token variant. ~15-line patch total.
- **R4 outcome B (sync drain also sees nothing):** Hypothesis space tightens to .NET 10 runtime / Windows kernel UDP delivery interaction. Next diagnostic is Wireshark from outside the JJFlex process to confirm whether radio broadcasts even reach the NIC. The 8600 bringup on Noel's machine becomes the highest-priority parallel test for this branch.

Discussed but explicitly DEFERRED: firmware-version-gated discovery code paths. The chicken-and-egg problem (you don't know firmware until after discovery succeeds) means firmware-gating belongs in *post-discovery* code paths (where `radio.Version` is known), not in discovery itself. Discovery should always use whichever receive mechanism is most robust. Per `project_chained_updater_pattern.md`, post-discovery firmware-gating composes cleanly with the chained-updater pattern.

### Side benefits opening from the 8600 trigger firing

Listed in the rewritten `project_8600_unbox_firmware_trigger.md`. Highlights:
- **Firmware-upload mechanics work in JJFlex** is now unblocked sprint scope. Per the original gating spec, it pairs with the unbox event. Sprint 29 firmware-updater scope (`project_sprint29_updater_vision.md`) and the chained-updater pattern (`project_chained_updater_pattern.md`) now have a real test surface end-to-end.
- **Phase 10-11 positive NR provider tests** on >6300-class hardware are unblocked.
- **Sprint 28 release-all-extras with 3+ slices** (deferred 2026-04-24) is now runnable on the 8600 (4 slices).
- **The "older firmware vs. new firmware" axis** of the discovery investigation just gained a real test surface — worth flagging because if the 8600 with new firmware discovers fine while Don's 6300 (probably older firmware) doesn't, the firmware-version-mismatch hypothesis we'd written off may revive in a different form.

### State of artifacts in Don's Dropbox folder (end of day)

`C:\Users\nrome\Dropbox\JJFlexRadio\don\` contains exactly three files:
- `JJFlex_v4.2.18-test_x64_debug.zip` — R4 build (active diagnostic; same filename as R3 was, R3 contents replaced)
- `JJFlex_v4.2.18-test_NOTES.txt` — round-5 instructions in ham-operator language (no async/await jargon; uses "two ways to monitor a frequency" analogy)
- `trace.zip` — Don's R3 trace + auto-connect XML (his last submission, archived to inbox/round4-r3-test/)

Five obsolete files (two large 187+182 MB crash zips from 2026-04-16, one earlier R2 trace zip, one earlier R2 trace txt, one old NOTES copy) cleared with Noel's permission. Recovered ~370 MB.

Investigation paper trail in `docs/planning/inbox/don-trace-418-discovery/`:
- All four diagnostic build zips archived (R1 → R2 → R3 → R4)
- All Don's traces archived per round (`round2/`, `round3-firewall-test/`, `round4-r3-test/`)
- Two extracted XML configs for cross-reference
- Original NOTES file from R1

### Plan for next session (5/1 morning, or tonight if Noel does the 8600 bringup)

1. **Read 8600 R4 trace from Noel's machine** if he ran the bringup test tonight. Outcome shapes whether we proceed with the receive-mechanism fix or pivot to firmware-version investigation.
2. **Read Don's R4 trace** when he runs it tomorrow morning. Outcome A → ship the one-line fix as R5 with proper commit on `track/flexlib-42`. Outcome B → pivot to Wireshark capture or .NET runtime investigation.
3. **If R4 confirms the fix, write the patch commit** with an updated MIGRATION.md note about the receive-mechanism choice. Patch goes on `track/flexlib-42` and unblocks the 4.2.0.x release path.
4. **AAR for today** lives in `JJFlex-private\after-action-reports\2026\04\2026-04-30.md`, capturing the cross-surface activity that the main-repo's zero-commit day undercounts.

### Rigmeter snapshot — end of 2026-04-30

**Skipping the full grand-totals dump per the docs-only-day rule** — no commits today on main or any active worktree. All diagnostic build instrumentation lives uncommitted in `track/flexlib-42` working tree (intentional throwaway pattern). `rigmeter today` reports 0 commits, 0 lines.

**NAS snapshot:** `\\nas.macaw-jazz.ts.net\jjflex\historical\stats\2026-04-29-425e0ef8.json` — note that the snapshot is anchored to yesterday's seal commit because no commit landed today. This is correct behavior; an AAR-style human-readable record (not rigmeter-visible) is the place where today's investigation work gets captured. 10 historical snapshots tracked.

**Cross-surface activity rigmeter doesn't see:**
- `track/flexlib-42` working tree: ~150 lines added in `Discovery.cs` (R1 → R2 → R3 → R4 instrumentation, four edit cycles, all uncommitted on purpose)
- 4 debug builds produced and archived (R1, R2, R3, R4 zips, ~7 MB each in inbox)
- 4 NOTES file rewrites in Don's Dropbox folder (final one in ham-operator-friendly language)
- 2 memory file changes (`feedback_tester_facing_language.md` new, `project_8600_unbox_firmware_trigger.md` rewritten)
- ~10 Don-trace archive operations to investigation paper trail
- Complete diff sweep across 113 FlexLib source files (output saved to investigation context)

This is exactly the kind of day the AAR convention exists to capture. The main-repo rigmeter's "0 commits, 0 lines" reading is technically correct and substantively misleading.

## 2026-04-30 late-night seal: rarbox provisioned + hardened + Tailscale tailnet-only SSH lockdown (parallel session)

**External-infrastructure stream of today's work.** Ran in parallel to the FlexLib 4.2.18 / Don / 8600 stream above. Stood up Noel's first JJFlex-orbit Hetzner box, hardened it to "production cloud baseline" status, joined it to the `macaw-jazz.ts.net` tailnet, and closed public port 22 entirely so SSH is reachable only over the tailnet. Zero JJFlex code touched; all activity was on rarbox + Tailscale + 1Password + memory files.

### What got built on rarbox (Hetzner Cloud Debian 13 trixie)

- **VPS at 178.156.204.128**, hostname `rarbox`, kernel 6.12.85, fully apt-upgraded.
- **Account model**: `root` SSH disabled and password-locked from Hetzner image. `ner` (uid 1000, sudo group) created with NOPASSWD via `/etc/sudoers.d/ner`. Both root and ner now password-locked (`!` in /etc/shadow); SSH key auth is the only path in.
- **Drop-in config files everywhere** (vendor configs untouched, survives `apt upgrade`):
  - `/etc/ssh/sshd_config.d/50-hardening.conf` — PermitRootLogin no, PasswordAuthentication no, KbdInteractiveAuthentication no, X11Forwarding no, MaxAuthTries 3, ClientAlive timers
  - `/etc/sudoers.d/ner` — NOPASSWD: ALL (mode 0440, `visudo -c` validated)
  - `/etc/fail2ban/jail.local` — sshd jail, **`backend = systemd`** (Debian 13 logs to journald only — common gotcha)
  - `/etc/apt/apt.conf.d/52unattended-upgrades-local` + `20auto-upgrades` — auto-apply security patches, no auto-reboot, daily timer at ~06:10 CDT
- **UFW final state**: 80/tcp + 443/tcp public (for future nginx); 22/tcp **only on tailscale0 interface**; default-deny incoming. Public port 22 silently dropped. fail2ban already banned 2 IPs (Tanzania, Russia) within 3 minutes of the box going live — real attacks, not theory.
- **Tailscale 1.96.4** installed via official apt repo, joined the tailnet, tailnet IP `100.68.207.12`, MagicDNS confirmed working at `rarbox.macaw-jazz.ts.net`.

### Cross-machine secret hygiene cleanup

Found seven SSH key files in `C:\Users\nrome\OneDrive\Documents\` (private + public halves of multiple keys, scattered there by SecureCRT's default-save behavior). Moved all to `C:\Users\nrome\.ssh\` with CRLF stripped (SecureCRT's OpenSSH-format export on Windows writes CRLF, breaking OpenSSL's parser — `error in libcrypto`). OneDrive Documents now has zero key files; canonical keystore is `~/.ssh/`. Saved as `feedback_securecrt_crlf_keys.md` so future sessions diagnose this 5-minute confusion in 30 seconds.

### Tailscale DNS surprise diagnosed

After Noel toggled MagicDNS in admin, laptop's NRPT entry for `*.macaw-jazz.ts.net` glitched — `nslookup nas.macaw-jazz.ts.net` failed, SMB to `\\nas.macaw-jazz.ts.net` failed, looked like the NAS had become unreachable. Diagnostic battery (ping by tailnet IP works → network healthy; `Resolve-DnsName` works but `nslookup` doesn't → NRPT-vs-nslookup mismatch; full NRPT dump → forward rule for `.macaw-jazz.ts.net` was actually present, my truncated view had hidden it). Real fix was `tailscale down && tailscale up` to force NRPT re-install; the underlying lesson is that **`nslookup` ignores NRPT on Windows, while every real application respects it** — `Resolve-DnsName` is the trustworthy diagnostic. Operational lore captured in `project_rarbox_hardening.md`.

### 1Password architecture decisions

- Noel chose **single-item layout** for rarbox secrets (consolidate everything into one Hetzner Server item; not three separate Login/Server/SSH-Key items as initially pitched). Memory updated to record this choice so future sessions don't re-pitch the three-item layout.
- **rarbox SSH key item** also created in 1Password — agent-migration-ready. Private key pasted in, passphrase entered once during import (1Password decrypted and stored; passphrase is now operational-cleanup-only, never needed again for that key once 1Password agent is enabled).
- **Migration path to 1Password SSH agent** scoped: enable Settings → Developer → Use the SSH agent + per-session config in SecureCRT; eventually delete on-disk private keys entirely. Not done tonight; queued for tomorrow.

### Memory updates today (this session — 2 new + 1 updated)

- **New:** `project_rarbox_hardening.md` — full rarbox config snapshot, account model, drop-in file pattern, NOPASSWD rationale, UFW final state, Tailscale config, 1Password layout choice, DNS troubleshooting toolchain (operational lore), open follow-ups list.
- **New:** `feedback_securecrt_crlf_keys.md` — `error in libcrypto` symptom = CRLF line endings in OpenSSH-format key from SecureCRT on Windows. `tr -d '\r'` is the fix; `~/.ssh/` is the canonical keystore (not OneDrive).
- **Updated:** `MEMORY.md` — index entries for both new memories under External Resources / Development Practices.

### Scheduled follow-up agent

`trig_01SCvctNhNV5Eb9EM6Ts19SL` — fires once on **2026-05-14T14:00:00Z (Thursday May 14, 9:00am Memphis CDT)** to surface the open todos. View at https://claude.ai/code/routines/trig_01SCvctNhNV5Eb9EM6Ts19SL. The most-important pending action it'll re-surface is **disabling Tailscale key expiry on rarbox in admin** — without it, rarbox auto-disconnects from the tailnet ~6 months after auth.

### Plan for next session (5/1 morning)

1. **FlexLib stream**: read Don's R4 trace when he runs it tomorrow morning. Outcome shapes whether the receive-mechanism fix is one-line or whether we pivot to .NET 10 / Wireshark investigation. (Per the parallel-session entry above.)
2. **rarbox stream**: run `~/.ssh/rarbox-key-setup.txt` commands inside an SSH session to rarbox (generate `~/.ssh/rarbox` Ed25519 keypair with passphrase, ssh-agent auto-start in bashrc, ssh-copy-id to NAS, test).
3. **Tailscale admin** (one-click action): tailscale.com/admin/machines → rarbox → ... menu → Disable key expiry. Most important small todo from today's setup.
4. **SecureCRT + 1Password agent setup** (when ready): enable agent in 1Password Settings → Developer; per-session SSH2 → Authentication settings in SecureCRT to use external Pageant.
5. **Save SSH key passphrase** (when generating tomorrow) to 1Password Hetzner Server item as a Concealed field.

### Rigmeter snapshot — end of 2026-04-30 (this session)

**Skipping per docs/infra-only-day rule** (consistent with the parallel FlexLib-investigation entry's reasoning). Zero JJFlex code lines authored this session. All my output landed in: rarbox config files (live on the server, not the repo), 2 new memory files, 1 MEMORY.md index update, this Agent.md entry, the upcoming AAR. Cross-surface activity that rigmeter doesn't see:
- ~12 config files written/edited on rarbox (sshd_config.d, sudoers.d, jail.local, apt.conf.d, ufw rules)
- Hetzner VPS provisioned + hardened end-to-end
- Tailscale 1.96.4 installed + authenticated + tailnet route validated
- 7 SSH key files migrated out of OneDrive to `~/.ssh/`
- 1Password Hetzner Server item populated; rarbox SSH Key item created
- 1 cloud-scheduled agent armed for 2026-05-14
- 2 NAS backup snapshots fired (memory + private docs)

The AAR captures cross-surface activity from BOTH today's sessions (FlexLib + rarbox).

## 2026-04-29 evening seal: AAR convention + three handoffs landed (FlexLib 4.2.18 / multi-radio / braille) + rarbox + Netlify + Cloudflare R2 game plan locked + firmware extraction recipe verified

**Strategic infrastructure day.** Three large research arcs reached handoff on parallel branches; the evening session sealed with the rarbox + Netlify game plan that converts the JJ Flexible Data Provider from "Andre's server interim" to a two-tier hosting story Noel controls end-to-end. No production code shipped on main today by design — the day's value lives in parked branches, locked-in decisions, and one infrastructure firm-up.

### What landed across the four worktrees today

- **`sprint28/home-key-qsk` (main repo)** — 1 commit (`5d746a2e` evening handoff doc by Track B Claude: rarbox + Netlify game plan + parallel-track posture). This session added CLAUDE.md AAR step + `.gitignore` vendor-staging guards (ride along on tonight's seal commit).
- **`track/flexlib-42`** — 12 commits, all 8 phases complete. FlexLib v4.0.1 → v4.2.18 upgrade tested, audio-confirmed live on Don's 6300 over SmartLink (~600 opus packets in 30s post-fix vs 2 pre-fix). Phase 5 firmware-floor gate stays in permanently. Branch parked at `7aa93e47` pending merge prerequisites (foundation work + firmware-update UI on main first; 4.2.0.x replaces 4.1.17 as next public release). Memory: `project_flexlib_4218_merge_sequencing.md` (SHA refreshed tonight).
- **`track/multi-radio`** — 11 commits, 10 research phase deliverables (~5,500 lines of docs, zero production code). IRadioBackend interface design, radio class taxonomy, Hamlib API survey, per-radio config strategy, audio routing for non-Flex, TS-2000 conformance scope, tester onboarding paths, architecture synthesis. Branch parked. Decision pending from Noel: greenlight Sprint Multi-1 (low-risk refactor introducing the abstraction layer with FlexLibBackend wrapping today's `theRadio`).
- **`track/braille-research`** — 7 commits, 6 phase deliverables. NVDA + JAWS surveys, OSARA prior art, cross-AT primitive design (5-method API: open/update/patch/dismiss/pan), NVDA prototype skeleton, handoff with Noel's interleaved annotations. Noel's locked-in answers captured in `project_braille_primitive_v1_decisions.md`: name `brailleElement`, standalone repo from day one, NVDA add-on first then Jamie outreach, opt-in cursor indicator in v1.

### Infrastructure decisions firmed up tonight

- **Two-tier hosting decided.** Netlify Pro for static CDN (`jjflexible.radio` marketing site); **Cloudflare R2** for `data.jjflexible.radio` (firmware blobs + manifest); Hetzner US "rarbox" for dynamic services + bh-network `data.` migration target. R2 wins for binaries because of zero egress fees and built-in global CDN distribution; Netlify ToS explicitly discourages binary distribution. New memory: `project_data_provider_hosting.md`.
- **Microsoft Trusted Signing adopted** as canonical signing infrastructure (firmware manifests, future installers, all signed JJF artifacts). Memory: `project_microsoft_trusted_signing.md`.
- **App-updater + firmware-updater interlock pattern adopted.** When any update advertises `minClientVersion` higher than running client, chain through app updater first, single combined-consent prompt. Memory: `project_chained_updater_pattern.md`.
- **`nromey/jjf-data` private GitHub repo created** (Noel, evening 2026-04-29) as source-of-truth for the data-provider. Note actual repo name is `jjf-data`, not the `jjflex-data-provider` placeholder some earlier handoff docs used. Memory: `project_jjf_data_repo.md`.
- **DNS for `jjflexible.radio` moves to Cloudflare** (decided tonight) — registration stays at the original registrar (Cloudflare doesn't sell `.radio`), but DNS management consolidates with blindhams.network and Noel's other domain under one Cloudflare account. Steps captured in the data-provider hosting memo.
- **JJ Flex Mac on the roadmap** as a future native SwiftUI port — preserves the .NET accessibility moat by going native-per-platform rather than UI-framework migration. Memory: `project_jjflex_mac_planned.md`.

### Firmware extraction recipe verified (late evening)

While exploring whether to install SmartSDR or extract firmware from the MSI offline, queried the MSI's File table directly via the WindowsInstaller COM object. Conclusion: firmware ships as plain `.ssdr` files in the MSI's File table at `[CommonAppDataFolder]\FlexRadio, Inc.\SmartSDR\Updates\` — NOT embedded in the .NET single-file exes (SmartSDR/DAX/CAT, ~600 MB combined of bundled .NET app code). Two firmware files per release: `FLEX-6x00_v<ver>.ssdr` (61 MB) covers all 6000-series radios; `FLEX-9600_v<ver>.ssdr` (368 MB) covers 9600/8000-series and Aurora. **Two-line extraction recipe** (`msiexec /a` + file copy, no third-party tools) now documented in `project_firmware_distribution_decision.md`. The JJ Flexible Data Provider extraction script is genuinely small.

### AAR convention introduced

End-of-day cross-surface synthesis convention added: write to `JJFlex-private\after-action-reports\YYYY\MM\YYYY-MM-DD.md` (private, not in public repo — names testers by personal context, references internal sequencing, would leak through `nromey/JJFlex-NG`). CLAUDE.md step 4b added; memory `project_after_action_reports.md` documents the rationale (rigmeter is branch-scoped, undercounts heavy-research days like today by ~100x). First instance: tonight's AAR.

### Memory updates today (8 new + 2 updates)

New: `project_after_action_reports.md`, `patrick_bh_network_tester.md`, `project_jjflex_mac_planned.md`, `project_jjf_data_repo.md`, `project_data_provider_hosting.md`, `project_microsoft_trusted_signing.md`, `project_chained_updater_pattern.md`, `project_firmware_distribution_decision.md`. Updates: `project_flexlib_4218_merge_sequencing.md` (SHA refresh from `023a41d4` to `7aa93e47`), `project_jjflex_data_provider.md` referenced from new hosting memo. MEMORY.md index updated.

### Rigmeter snapshot — end of 2026-04-29

**Skipping the full grand-totals dump per the docs-only-day rule.** Main-branch rigmeter today shows just 1 commit, 116 lines on `sprint28/home-key-qsk` (claude b's evening handoff doc). Tonight's seal commit will add a few more (CLAUDE.md AAR step, .gitignore vendor-staging guards, this Agent.md update).

**Cross-branch reality** (the strongest argument for the AAR convention — rigmeter doesn't see this):
- `track/flexlib-42`: 12 commits, several thousand lines of design + handoff docs.
- `track/multi-radio`: 11 commits, ~5,500 lines of research docs.
- `track/braille-research`: 7 commits, ~1,500 lines of design + ~250-line Python prototype.
- main repo: 1 commit pre-seal + tonight's seal commit.

**NAS snapshot:** `\\nas.macaw-jazz.ts.net\jjflex\historical\stats\2026-04-29-5d746a2e.json` (tokei warning harmless; fall-back counter ran). 9 historical snapshots tracked.

### Plan for next session (4/30 morning)

Track-shaped per claude b's handoff doc; the four can run in parallel in independent CLI sessions:

1. **Track A — Radio testing** on whatever foundation-phase items are next on the 4.1.17 test matrix. Noel + main-repo Claude. No prerequisite blockers.
2. **Track B — Data-provider site setup.** Prereqs: (a) transfer `jjflexible.radio` DNS to existing Cloudflare account (Noel may ask Claude to walk through nameserver flip); (b) enable R2 (one-time CC bump); (c) create `jjf-data` R2 bucket; (d) point `data.jjflexible.radio` at it; (e) generate R2 API creds + store as `nromey/jjf-data` repo secret. After that, a Claude session populates folder structure, manifest schema, GitHub Action for R2 sync, and the Windows extract+publish PowerShell script.
3. **Track C — rarbox hardening + bh `data.` migration.** Prereqs: Noel provisions Hetzner CX22 in US region with SSH key, captures IP, confirms SSH alive. Then a Claude session does SSH config tightening, ufw, fail2ban, unattended-upgrades, Caddy, Claude Code on the box, then plans the bh migration.
4. **Track D — bh-network reading + stale GitHub Action fix.** Read `nromey/bh-network` end-to-end, document conventions for Track B to mirror, fix the 2-month-old Action complaint, investigate the 502.

### What was deliberately NOT done tonight

- **R2 setup steps** — gated on Noel's CC-on-file action and bucket creation; tomorrow.
- **DNS nameserver flip for `jjflexible.radio`** — Noel does this when ready; Claude ready to walk through if asked.
- **The extract+publish PowerShell script** — gated on `jjf-data` repo layout decisions tomorrow.
- **Greenlight on Sprint Multi-1** — research handed off, decision queued for Noel.
- **Braille primitive implementation** — research-only this sprint cycle; production work post-foundation.

## 2026-04-28 evening seal: Morning sweep + FlexLib 4.2.18 backlog flag + Help-Escape Win32 hook + Track B hamlib research underway

**Two-track day with a wrap pivot.** Morning was Noel-driven 4.1.17 cleanup (the morning sweep). Evening was a dual-CLI session: a Track B autonomous run starting the hamlib research, plus a foreground Track A session that picked up the Help-dialog Escape bug. JJ Radio user base folding into JJ Flexible became the strategic frame mid-session — multi-radio commitment is now inherited, not optional. Discussion of what that changes deferred to 4/29 morning; today wraps the in-flight code work.

### Code shipped today (3 commits + this seal):

- **`64eac28e` morning sweep (Noel-driven):** C.4i regression fix + KEY CONFLICT one-liner (Ctrl+F duplicate-binding cleanup, Sprint 15+ era) + Disconnect SK notification.
- **`1419bd0b`:** TODO entry logging FlexLib 4.2.18 upgrade as upcoming major work. SmartSDR + FlexLib + ssdr unpack dirs left untracked at repo root for inspection during the upgrade work.
- **`JJFlexWpf/HelpLauncher.cs` (this session, evening):** Low-level Win32 keyboard hook closes the CHM viewer (`hh.exe`) on Escape. Honors `project_dialog_escape_rule.md` for the F1 help path. Filter is foreground-window class name (`HH Parent`); fail-safe — if `SetWindowsHookEx` fails, behavior degrades to today's Alt+F4-only.

### Architectural finding from the Help-Escape work:

The TODO entry's suspected root cause ("dialog uses ShowDialog without Escape handler") was wrong. F1 → `HelpLauncher.ShowHelp()` → `System.Windows.Forms.Help.ShowHelp()` → `hh.exe`, a separate-process OS-owned window. No JJFlex XAML or code-behind exists to add a key handler to. Three options surfaced: (A) Win32 hook the CHM viewer, (B) replace CHM with a WPF/WebView2 help viewer (would require building our own search/TOC/index — non-trivial; CHM gives all of that for free), (C) document Alt+F4 and defer. Picked A as the right 4.1.17-scoped answer; B logged as Sprint 29+ candidate. Decision rationale: CHM's built-in search is a real feature the user values, and the WebView2 path means rebuilding it.

### Strategic frame — JJ Radio folding into JJ Flexible (new memory, end-of-day):

`project_jj_radio_folding.md` captures: JJ Radio's user base migrates into JJ Flexible. The commitment to support whatever rigs they operate is inherited, not optional. Hamlib graduates from "future plan" to "downstream commitment" — Track B's research is no longer speculative architecture. Worth noting: this also reframes the .NET/UIA accessibility-moat memo from "preserve" to "load-bearing for an even larger taxonomy of radios." A cross-platform UI rewrite would now break two user bases mid-transition. Heavier veto.

### Track B status (parallel CLI session, separate context):

Hamlib research started today, output will land at `docs/planning/track-b/`. Already there: `at-scripting-research.md` (NVDA/JAWS scripting survey, Sprint 30+ input). Track B owns its own commits and files; Track A (this session) didn't touch them. Coordination is "two sessions doing unrelated work in the same repo" — closer to Sprint 27 serial pattern than to a parallel sprint with merge ordering.

### Plan for next session (4/29 morning):

1. **Test the Help-Escape hook** — F1 + Escape (expect: CHM closes), Help menu items (each entry point), CHM Find dialog (should not be swallowed because its window class is different), negative cases (Escape outside CHM still does its normal job).
2. **Multi-radio architecture discussion** — implications of JJ Radio folding for the Sprint 30+ radio-abstraction layer, IRadioBackend conformance via TS-2000 testbed, sequencing relative to Sprint 26+27 networking work.
3. **4.1.17 release-cut decision** — substance check on what's in / what's queued for Sprint 29.
4. **Continue 4.1.17 matrix testing** if time and radio access permit.

### What was deliberately NOT done tonight:

- **Stuck-modal escape-path fix** (`project_stuck_modal_escape_design.md`) — was the original Track A pick, pivoted to Help-Escape mid-session. Still a 4.1.17 candidate.
- **Multi-radio architecture discussion** — Noel deferred to tomorrow.
- **Track B file commits** — Track B owns its own commits; not Track A's to ship.

### Memory updates today (1 net new):

- `project_jj_radio_folding.md` — strategic frame for the JJ Radio merge.
- (`project_stuck_modal_escape_design.md` was created earlier in the day — accounted for in the ~2 AM entry below.)

### Rigmeter snapshot — end of 2026-04-28:

**Grand totals (authored, code + docs + build + text_data combined):** 712 files, 138,728 lines, 615,205 words, 6,038,674 chars. Vendor adds 53,240 code lines (FlexLib 48,210; PortAudioSharp 3,949; P-Opus 1,081), bringing the on-disk total to ~191k lines.

**Per-category authored:** code 101,896 / text_data 9,065 / docs 21,908 / build 5,859 lines.

**Top authored projects by line count:** JJFlexWpf 38,602 (185 files); main_app 28,577 (166); Radios 23,733 (74); docs 20,106 (124); JJLogLib 5,807; JJPortaudio 2,361; JJTrace 543; tools 3,631; rest small.

**Code language split (authored):** cs 75.5% (76,944), vb 16.6% (16,956), xaml 4.9% (4,969), py 3.0% (3,027). C# remains the dominant authoring language; the Sprint 22+ WPF rebuild is now a strong majority of the surface.

**Fun comparisons (authored):** ≈60.4 braille volumes (100K cells each), 2.9 Moby Dicks, 0.79 King James Bibles, 68.4 hours read-aloud at 150 wpm, 2,775 printed pages (a stack 11.1 inches tall).

**Docs-to-code ratio:** 0.22 (21,908 doc lines / 101,896 code lines) — keeps climbing as the planning corpus grows.

**Today's git activity:** 3 commits (`19e6d4ef..1419bd0b`), 10 unique files touched, +791 insertions / −30 deletions, net +761 lines. Help-Escape commit will appear in tomorrow's `today` view (it lands as part of this seal's commit).

**NAS snapshot:** `\\nas.macaw-jazz.ts.net\jjflex\historical\stats\2026-04-28-1419bd0b.json` (tokei warning was harmless — fall-back counter ran). 8 historical snapshots tracked now; trend across them is `code 230k → 101k → 78k → 78k → 90k → 100k → 101k` reflecting the early Phase-0 cleanup that pruned Icom/Kenwood/Generic legacy.

## 2026-04-28 end-of-day seal (~2 AM, ran into 4/28): No-radio guard fix + iterative-testing diagnostic chain + foundation findings + dispatcher-paths architectural correction

**Long iterative-testing session, autonomous late-stage.** Started 9 PM on 4/27 as "verify C.2 verbosity ladder Terse setting" — produced **18 distinct findings** across three architectural layers by 2 AM on 4/28. Noel framed it: *"Sometimes testing can be iterative, it sure was today right?"* Each finding got its own TODO entry; the chain is captured in `docs/planning/2026-04-28-morning-briefing.md` as the synthesis.

### Code shipped tonight (3 files, single commit):

- **`Radios/ScreenReaderOutput.cs`** — added `SpeakNoRadioConnected()` helper. Verbosity-aware ("JJ Flexible Home, no radio connected" / "Home, no radio" / "No radio connected" at Off). Tagged Critical-level so it speaks at every verbosity setting.
- **`ApplicationEvents.vb`** — `ExecuteCommandCallback` no-radio guard for Command Finder / menu invocations (initial fix earlier in session).
- **`JJFlexWpf/Controls/FrequencyDisplay.xaml.cs`** — `FocusFrequencyField()` belt-and-suspenders patch for menu-invoked / direct-call paths.
- **`JJFlexWpf/KeyCommands.cs`** — `DoCommand` no-radio guard. **The architectural correction**: earlier ApplicationEvents.vb guard only caught Command Finder / menu paths. Direct keystrokes flow through `DoCommand` at line 1643. Adding the guard there catches Ctrl+F, band keys, mode-switches, and the bulk of Radio-scope keystrokes.

### Test results from the session:

- **C.2 (Terse + radio):** PASS
- **C.2 (Terse + no radio, original symptom):** silent → led to no-radio guard work
- **C.4a (Chatty + no radio + F2):** PASS (after first fix)
- **C.4b (Terse + no radio + F2):** PASS
- **C.4c (Off + no radio + F2):** **DEFERRED-by-dependency** — Off-verbosity tests need mature CW nav or braille output to verify Critical-level routing. Code path exercised by C.4a/C.4b; alt-channel surfacing unverified.
- **C.4d (Ctrl+F + no radio):** **FAILED** — dialog opened anyway. Surfaced the dispatcher-paths architectural finding (my first guard was in wrong layer).
- **C.4e (band keys + no radio):** **FAILED** — silent. Same root cause.
- **C.4f (R + no radio):** **FAILED** — silent. Different sub-case (field-handler-routed, not in dispatcher).
- **C.4g (Ctrl+Shift+V + no radio):** PASS (Global scope, correctly bypasses guard)
- **C.4h (F1 + no radio):** PASS-WITH-FINDING — Help opens, but Escape doesn't close it (only Alt+F4 does).
- **C.4i (F2 + radio connected):** **POSSIBLE REGRESSION, NEEDS VERIFY** — Noel reported missing "Home" prefix at all verbosity levels. May be test-setup issue (focus didn't transition) or real regression from the FocusFrequencyField patch. Top item in morning briefing for first-thing-when-awake check.
- **C.5 / C.6 / C.7 / C.8 (arrow nav with radio):** Multiple findings logged — Slice/Slice Operations naming clarity, Squelch Level should skip when off (matches RIT/XIT pattern), Classic vs Modern field order should mirror.

### TODO entries logged tonight (12 new bugs in `docs/planning/vision/JJFlex-TODO.md`):

1. **Modal connecting state has no escape path** (CRITICAL accessibility blocker — taskkill required)
2. **Slice-acquisition failure presented as "stuck on connecting"** (state-machine bug, MultiFlex collision case)
3. **AS-retry-then-janky-reconnect pathway** — Sprint 26+27 networking-overhaul regression
4. **Connect path takes longer post-Sprint-26+27** — investigation queue with timing breakdown
5. **KEY CONFLICT: Ctrl+F bound to SetFreq AND SpeakFrequency** — clean one-line fix proposed
6. **Help dialog can't be exited with Escape** (only Alt+F4)
7. **Dialog Escape produces "pane" announcement** (focus restoration to unnamed container)
8. **Squelch Level should skip during arrow-nav when Squelch is off** (matches RIT/XIT)
9. **Slice / Slice Operations field announcements lack purpose-naming**
10. **Classic vs Modern field orders not mirrored** (until Customize Home ships)
11. **Universal Home keys silent outside Home with no radio** (field-handler routing gap)
12. **F2 connected case may have lost "Home" prefix** (regression vs test-setup, needs verify)

### New memory entries (5 design-level findings):

- **`project_dialog_escape_rule.md`** — sibling to no-silent-keystrokes; every dialog must respond to Escape AND Alt+F4
- **`project_verbosity_architecture_proposal.md`** — Sprint 30+ design memo: split speech / CW / braille into independent channels with shared verbosity ladder, smart-warn against disabling all channels
- **`project_trace_persistence_design.md`** — Sprint 29 deliverable: manifest-driven archive, LZMA2-compressed, JSON manifest, 30-day auto-prune, local-first with optional NAS mirror
- **`project_as_retry_pathway_regression.md`** — confirmed Sprint 26+27 overhaul regression with code locations and Sprint 29 investigation queue
- **`feedback_iterative_testing_pattern.md`** — pattern captured: 18 findings from one matrix entry; embrace and capture every thread
- **`feedback_dispatch_paths_not_unified.md`** — architectural correction: 4 parallel dispatch paths exist (hard-wired / DoCommand / ExecuteCommandCallback / field-handler), audits must apply to all individually

### Investigation artifacts preserved:

- `.investigation/2026-04-28-marks-radio-stuck/Trace-current-73sk-session.txt` — the actual stuck-on-Don's-radio trace (preserved before relaunch overwrite). Diagnostic gold.
- `.investigation/2026-04-28-marks-radio-stuck/Trace-old-likely-stuck-session.txt` — the brief 73-SK no-radio test (filename outdated; it's the no-radio test, not the stuck session).
- `.investigation/2026-04-28-morning-briefing.md` — synthesis briefing (also copied to `docs/planning/2026-04-28-morning-briefing.md` for git history).
- `.investigation/` is now in `.gitignore` — traces contain JWT fragments, email addresses, IP addresses, and callsigns; they stay local per the no-phone-home principle.

### Plan for next session (when Noel wakes up):

1. **C.4i regression check** (~5 min) — confirm whether F2-prefix loss is real or test-setup. Use C.1 menu-bar-bounce technique.
2. **No-radio guard re-test** (~10 min) — Ctrl+F, band keys, etc. with the new DoCommand-layer guard. Should now produce no-radio announcement.
3. **Continue C.5+ matrix work** if above passes.
4. **Triage 4.1.17 vs Sprint 29 split** for the 12 new TODO entries — stuck-modal-escape and Help-Escape are 4.1.17 candidates; AS-retry investigation, trace persistence, verbosity architecture are Sprint 29+.

### What was deliberately NOT done tonight:

- **Code fixes for the 12 newly-logged bugs.** Each needs design review with Noel. The dispatcher-path fix (KeyCommands.cs DoCommand guard) was the only code shipped because it was the architectural correction with empirical evidence.
- **The KEY CONFLICT one-liner fix.** Want Noel's confirmation of the Sprint 15 design intent before changing the binding.
- **Stuck-modal escape-path fix.** Critical accessibility but multiple design options — needs ~5-min conversation before implementing.

### Tester / public communication path tonight:

- **NAS history:** debug build copied to `\\nas.macaw-jazz.ts.net\jjflex\historical\<version>\x64-debug\`
- **Dropbox top-level daily:** updated with tonight's debug zip + NOTES (real code change shipped, daily promotion warranted)
- **Memory backup:** snapshotted to NAS `historical\memory\`
- **Private docs backup:** snapshotted to NAS `historical\private\`
- **Push:** `sprint28/home-key-qsk` pushed to origin/nromey

---

## 2026-04-26 end-of-day seal: Block A bug tranche + Rigmeter v1.2 + deferred-item pivot (universal `=` toggle, slice-jump, mode-change polish, CW close) + tester daily

**Long autonomous batch session driven by `docs/planning/2026-04-26-evening-batch.md`.** Started against the plan's three-block structure (Block A bug fixes from Section C testing, Block B rigmeter v1.2, Block C end-of-day seal), then mid-session Noel directed scope expansion: pull deferred Sprint 29 candidates into tonight's batch since the deferral was meant to be "until done testing today, not multi-day." Implemented four additional features beyond the plan. End-of-day debug build is `4.1.16.208`, published to NAS history + Dropbox tester debug + Dropbox top-level daily.

### Commits landed tonight on `sprint28/home-key-qsk` (13 total):

**Block A — bug-fix tranche (7 commits):**

- `a29aa127` — Step-entry: `+` triggers entry, `-` is now a no-op with terse "uses plus only" notice (was identical to `+`).
- `c9da95de` — Connection-event speech omits "no active slice" when `MyNumSlices` is still zero post-1.5s delay (race window was real).
- `fa150c67` — `SetupFreqoutModern` doc comment rewritten to reflect post-Sprint-26-Phase-8 reality (Modern carries 11 fields, not the old "Freq + Slice + SMeter only" claim).
- `2dbfb1c5` — Universal `V` slice cycle wraps via `CycleVFO(1, wrap: true)` at three sites (AdjustFreq Classic, TryHandleUniversalHomeKey, AdjustFreqModern). Plan named two; Modern was a third with the same bug.
- `053e8a96` — `AdjustSliceOps` letter-jump now matches Modern semantics (a-h jumps directly to slice 0-7 instead of the old `'A'`-only Jim-parity no-op).
- `46bb2646` — RIT/XIT `+`/`-` now announces "made positive/negative" + chatty `was X` delta (was silent — discoverability bug).
- `f6c00aa2` — `IsPositionSensitive` is RIT/XIT off-state-aware. Off-RIT/XIT now behaves as non-position-sensitive so arrow keys skip out instead of moving silently within the off-field. Investigation found the field width never actually collapses (the plan's diagnosis); the real bug was the unconditional position-sensitivity. Single-helper fix, much smaller than the plan's 1-2h estimate.

**Block B — Rigmeter v1.2 (2 commits):**

- `2a966f05` — Comprehensive v1.2 implementation. Tokei integration with auto-fetch (cache in `%LOCALAPPDATA%\rigmeter\tools\`, `--no-fetch` opt-out), `--verbose` flag with stdlib logging, `--format text|json|markdown|csv` (default text stays bullets, no-tables-rule preserved), four new subcommands (`authors` via git blame with Jim/Noel alias collapse, `sprint <N>` with branch auto-detection, `debt` for TODO/FIXME/HACK/XXX, `forgotten --days N`), docs-to-code ratio in `all` and `growth`, ASCII sparkline trend when ≥5 NAS snapshots exist, interactive menu wizard via `--interactive` (stdlib-only, opt-in; no-args still prints help so scripts stay safe). Schema bumped to v2 with `pure_code`/`comments`/`blanks` fields. ~1,200 net-line addition. Smoke tests passed (debt found 91 markers, forgotten reports 391 stale files >60d, JSON format parseable, verbose routes to stderr).
- `2e86672e` — README rewritten for v1.2 — feature surface, schema-v2 shape, deferrals (TUI explorer, tokei-vs-arbitrary-refs, serve subcommand).

**Pivoted to deferred items per Noel's mid-session direction (4 commits):**

- `1f7a8e65` — Mode-change coach text branches on `CurrentVerbosity` (chatty users get fuller paragraph; terse users get the existing brief hint). Single-Speak branched pattern instead of dual-Speak (which would duplicate for chatty users since both Terse and Chatty pass the filter). Plus PlayCwSK now appends `ee` (two single dits) after the SK prosign for a friendly hand-wave close.
- `a645e931` — Universal `=` transceive becomes a TOGGLE with memory of prior split TX. `ToggleTransceive()` helper centralizes the new behavior; three universal `=` sites now call it. First press from split saves prior TX, sets transceive. Second press restores. Clean idempotent re-announce on transceive-with-no-prior. Two slice-specific `=` sites (AdjustVFO, AdjustSliceOps) keep their existing "set this slice transceive" semantic — those are slice-jump-and-set, not universal toggles.
- `0f902020` — Universal slice-jump from any Home field via `Ctrl+J Shift+A` through `Ctrl+J Shift+H` (skipping `Shift+F` due to the existing RX-filter binding; only affects FLEX-6700 owners which we don't have). `JumpToSlice(int)` validates against `Rig.ValidVFO()`, sets RXVFO without disturbing focus, announces "Slice X active" with confirmation earcon. Out-of-range targets get a polite "not yet created" or "max N slices on this radio" message. Auto-create on missing slice deferred (FlexBase.NewSlice() creates next-available, not a target index — wrapping that for "create up to slice N" is its own state-machine work).

**Plus tonight's seal commit (this one) bundles:** Agent.md update, rigmeter snapshot text below, end-of-day procedure.

### What was NOT addressed tonight, deliberately:

- **`+`/`-` cross-field semantic rationalization** — the TODO entry explicitly frames this as "Decision needed: rationalize or accept. No correctness bug; pure UX-consistency question." With A.1 and A.6 landed, every `+`/`-` press now announces what it did (audible inconsistency replaces silent inconsistency), giving Noel concrete behavior to react to. Picking a rationalization unilaterally without Noel's call would be choosing a product direction. Surfaced for tomorrow's call.

### Tester / public communication path tonight:

- **NAS history:** `\\nas.macaw-jazz.ts.net\jjflex\historical\4.1.16.208\x64-debug\` — JJFlex_4.1.16.208_x64_debug_20260426-2316.zip + NOTES + exe + pdb.
- **Dropbox tester debug folder** (Don, Justin etc. read from here): purged prior, fresh `JJFlex_4.1.16.208_x64_debug.zip` + `NOTES-4.1.16.208-debug.txt`.
- **Dropbox top-level daily** (the easy "what's tonight's build?" pointer): `JJFlex_4.1.16.208_x64_daily.zip` + `NOTES-daily.txt`.
- **Memory backup:** `\\nas.macaw-jazz.ts.net\jjflex\historical\memory\memory-20260426-231654.zip` (71 files).
- **Private docs backup:** `\\nas.macaw-jazz.ts.net\jjflex\historical\private\private-20260426-231641.zip` (93 files).
- **Rigmeter JSON snapshot:** `\\nas.macaw-jazz.ts.net\jjflex\historical\stats\2026-04-26-0f902020.json` (the v1.2 shape — schema_version=2 with optional pure_code/comments/blanks fields, but tokei wasn't run during this snapshot since `--no-fetch` was used to avoid network during the seal; numbers continue the time series via the v1.1 shape and v1.2 features land empty for now).

### Plan for tomorrow:

- Test the 13 commits in real radio operation. Resume Section C of the 4.1.17 matrix (next entry: C.2 verbosity Terse F2 announcement; then C.3-C.6, then non-universal-keys subsections).
- Decision needed from Noel: `+`/`-` cross-field rationalization (rationalize how, or accept as-is).
- Verify universal slice-jump (Ctrl+J Shift+A-H) against the slice-jump-on-uncreated-slice case (announce path); the auto-create path still requires the FlexBase wrapper work to make the slice creation target a specific index.
- Verify universal `=` toggle round-trips correctly across split↔transceive flips.
- If a 6700 user surfaces, resolve the Shift+F slice-F-vs-RX-filter conflict per the strategy noted in the slice-jump commit.
- Continue 4.1.17 matrix through remaining sections (D logging, E remote SmartLink, F networking diagnostics, G settings, H help system, I MultiFlex, J accessibility cross-cutting).

### Rigmeter snapshot — end of 2026-04-26

Captured at `a9731616` (HEAD after the seal commit) and `0f902020` (the snapshot file written to NAS during the seal). v1.2 of rigmeter itself just landed; the totals here are still v1.1-shape since the seal-snapshot was run with `--no-fetch` (no network required during seal), so tokei dimensions are empty in the JSON.

**Authored vs vendor headline:**

```
Authored: 711 files / 137,704 lines / 603,253 words / 5.95M chars
Vendor:   180 files /  53,240 lines / 147,931 words / 1.88M chars
Combined: 891 files / 190,944 lines / 751,184 words / 7.83M chars
```

**Per-category authored:**

```
  code:      101,676 lines (430 files)
  docs:       21,111 lines (131 files)  ← growing fast (TODO additions, plan doc, batch doc)
  text_data:   9,065 lines  (84 files)
  build:       5,852 lines  (66 files)
```

**Code language breakdown (authored):**

```
  cs:    76,736 lines (75.5%)
  vb:    16,944 lines (16.7%)
  xaml:   4,969 lines  (4.9%)
  py:     3,027 lines  (3.0%)   ← rigmeter coming into existence
```

**Today's git activity (since midnight local 2026-04-26):**

```
  Commits:           25
  Unique files:      14
  Insertions:        4,371
  Deletions:           350
  Net line change:  +4,021
  Files in diff:        14
  Authors:           JJ Flexbot ×25
```

**Per-file change breakdown for today:**

```
  tools/rigmeter/rigmeter.py:                       +2,736 / -294   ← v1.1 → v1.2 rewrite
  docs/planning/2026-04-26-evening-batch.md:          +547 /   -0   ← the plan itself
  docs/planning/vision/JJFlex-TODO.md:                +287 /   -0   ← bugs logged today
  Agent.md:                                           +282 /  -24
  JJFlexWpf/FreqOutHandlers.cs:                       +239 /  -43   ← five fixes converged
  tools/rigmeter/README.md:                           +215 / -110
  JJFlexWpf/KeyCommands.cs:                            +65 /   -0   ← slice-jump
  JJFlexWpf/MainWindow.xaml.cs:                        +48 /  -10   ← connect speech, doc comment, mode-change coach, PlayCwSK ee
  Radios/AuthFormWebView2.cs:                          +35 /   -4   ← morning's WebView2 dispose fix
  CrashReporter.vb:                                    +19 /   -0
  ApplicationEvents.vb:                                +10 /   -0
  JJFlexWpf/Controls/FrequencyDisplay.xaml.cs:          +8 /   -5   ← cursor-orphan fix
  CLAUDE.md:                                            +1 /   -1
```

**Growth vs yesterday's seal commit (`53729124`, 2-day span):**

```
  Code base lines:   98,855  →  101,676   (+2,821 lines, +2.9%, +1.41%/day)
  Doc base lines:    19,833  →   21,202   (+1,369 lines, +6.9%, +3.41%/day)
  Docs-to-code ratio:  0.20  →     0.21   (+0.01)
```

Docs growing 2× faster than code in this window — Sprint 28 wrap + plan-doc + TODO-log activity dominates the docs side; the code side was tonight's bug-fix tranche plus the deferred-item pivot.

**Per-language growth (authored, 2-day span):**

```
  py:    568 →  3,027   (+2,459, +432.9%)   ← rigmeter v1 → v1.2 trajectory
  cs:  76,403 → 76,736   (+333,    +0.4%)
  vb:  16,915 → 16,944   (+29,     +0.2%)
  xaml: 4,969 →  4,969   (+0,       0.0%)
```

**Hot files in the 2-day span (top 10 by churn):**

```
  tools/rigmeter/rigmeter.py:                            3,071
  docs/planning/2026-04-26-evening-batch.md:               547
  tools/rigmeter/README.md:                                429
  Agent.md:                                                353
  docs/planning/vision/JJFlex-TODO.md:                     287
  JJFlexWpf/FreqOutHandlers.cs:                            282
  JJFlexWpf/KeyCommands.cs:                                 65
  JJFlexWpf/MainWindow.xaml.cs:                             58
  Radios/AuthFormWebView2.cs:                               39
  test-matrix rename (sprint28 → 4.1.17):                   22
```

**Fun comparisons (authored only):**

```
  ≈ 59.5 braille volumes (was 58 yesterday — modest doc + code growth)
  ≈ 2.87 Moby Dicks
  ≈ 0.77 King James Bibles
  ≈ 67 hours of read-aloud time at 150 wpm
  ≈ 2,754 printed pages
  ≈ 11.0 inches of stack height
```

NAS time-series JSON: `2026-04-26-0f902020.json` (continues the seven-baseline-points series — v4.1.9, v4.1.12, v4.1.15, v4.1.15.1, v4.1.16, last-night's-pre-rigmeter-v1.1-commit, and tonight). Next backfill or seal pass will pick up the v1.2 schema with tokei dimensions populated once tokei is on disk.

## 2026-04-26 (afternoon → evening) — Sprint 28 wrap commits + 4.1.17 matrix runtime testing + design discussion → CONTEXT ROTATION

**Productive long-running session.** Started with the morning's WebView2 runtime confirmation, expanded into universal-keys field audit + KeyToChar fix + WPF dispatcher exception handler, then pivoted to building out the 4.1.17 verification matrix as we ran tests. Closed the session with a context rotation to a fresh Claude Code instance for tonight's loose-end coding (rigmeter v1.2 + bug-fix tranche + end-of-day seal).

### Commits landed today on `sprint28/home-key-qsk`:

- `261f5e2d` — WebView2 Dispose marshals to UI thread to fix SmartLink crash. **Runtime confirmed by Noel this morning.**
- `4cf73823` — Universal Home keys now work from all 7 audited fields (Split, VOX, Offset, Mute, Volume, RIT, XIT). Runtime verified via Section C tests C.7a-C.7l (see matrix).
- `4b94ce47` — Crash reporter: capture WPF Dispatcher exceptions (was falling through to AppDomain). Foundational pre-Sprint-29-crash-reporter work. Untested at runtime (hard to test without forcing a crash; logged as deferred).
- `4bc11596` — Rigmeter v1.1.1: replace pipe-separated tables with screen-reader bullets. Verified end-to-end this morning.
- `7f8f0d48` — KeyToChar: distinguish '=' from '+' on the OemPlus physical key. **Three previously-dead features unblocked** (RIT→XIT copy, AdjustFreq transceive, universal `=`). Runtime verified via test C.7c (RIT field's `=` now copies RIT→XIT correctly).
- `69dac19f` — Backlog: log five fartsnoodle-discovered items from morning testing.
- `5adf19c1` — Test matrix: rename to 4.1.17 + Section C runtime verification + TODO grows. Today's afternoon-session capture.

### What ran at runtime today:

5-of-5 universal-keys directed tests passed (Test 1: M from VOX; Test 2: R from Split; Test 3: `=` from RIT copies RIT→XIT after KeyToChar fix; Test 4: Shift+M from Mute = mute-all; Test 5: Shift+, = release-all-extras). Then continued into Section C of the matrix:

- C.1 PASS — F2 focus landing returns to last Home field with full "JJ Flexible Home" prefix
- C.7a-C.7e PASS — per-field universal-keys verification (M, R, =, Shift+M, Shift+,)
- C.7f PASS — Q from Offset
- C.7g PASS-WITH-CAVEAT — V cycles forward but doesn't wrap (logged TODO)
- C.7h PASS-WITH-CAVEAT — `=` works as transceive but is set-only, not toggle (logged TODO)
- C.7i PASS — `+` from Frequency triggers step-entry (KeyToChar regression check)
- C.7j PASS — `+` from RIT at -30 flips to +30 (abs-value behavior preserved)
- C.7k BUG-OPEN — RIT/XIT cursor-orphaning after toggle-off (logged, pre-existing latent bug exposed by universal R)
- C.7l PASS — F2+M Don's-bug regression check (Classic + Modern both fire mute)

### TODO additions (8 new items today, all logged in `docs/planning/vision/JJFlex-TODO.md`):

1. Step-entry `+`/`-` symmetry bug — recommend Option A (remove `-` from the entry trigger)
2. RIT/XIT `+`/`-` press is silent — captured both terse/chatty announcement options
3. `+`/`-` cross-field inconsistency — pure UX observation, defer to Sprint 30+ review
4. Universal V cycle does not wrap — recommend `wrap: true` (2-line fix)
5. Universal `=` should be a toggle with memory of prior split TX — full design captured (Option A: memory-toggle for ham workflow)
6. Letter slice-jump (a-h) inconsistent between Classic + Modern — Modern's behavior is right
7. **Universal slice-jump from any field — full design discussion captured.** Adopted "Ctrl+J = jump to" as a NEW design principle. `Ctrl+J Shift+A` through `Ctrl+J Shift+H` for slice jump. Multi-channel feedback per `project_multi_braille_output_vision.md`. Layer-help affordances (`?` for list, F1 for full reference). Vim-style inactivity-triggered announcement. Auto-create-on-jump-to-uncreated-slice with distinct earcon.
8. Plus the morning's 5 items (connection-event "no active slice" race, RIT/XIT cursor-orphaning, SetupFreqoutModern stale doc comment, mode-change coach text polish, PlayCwSK "e e" close)

**None of the logged items block 4.1.17 release.** All have workarounds; fixes batch into the post-test polish window.

## RESUME HERE for fresh context (tonight's loose-end coding):

**Single source of truth:** `docs/planning/2026-04-26-evening-batch.md`

That file contains the comprehensive plan for tonight's three blocks of work:
- **Block A** — 7 bug fixes (steps-entry `+`/`-` symmetry, connection-event race, stale doc comment, V wrap, letter slice-jump consistency, RIT/XIT silent `+`/`-` announcement, RIT/XIT cursor-orphaning)
- **Block B** — comprehensive rigmeter v1.2 (tokei + auto-fetch, `--verbose`, `--interactive` BOTH menu and TUI, `--format=json|markdown|csv`, author attribution, sprint detection, TODO counter, docs-to-code ratio, sparkline trend, `forgotten` subcommand, full README + memory updates)
- **Block C** — full end-of-day seal per CLAUDE.md procedure

The plan doc has every implementation detail the fresh context needs: file paths, line numbers, fix recipes, design decisions already made (e.g., RIT/XIT announcement Option A: "made positive/negative"), commit message subjects, verification steps, and explicit auto-mode authorization scope.

### Resume prompt for the fresh context (copy-paste verbatim):

> Read `docs/planning/2026-04-26-evening-batch.md` and execute it end-to-end in auto mode. Commit + push as you go (origin sprint28/home-key-qsk, NEVER upstream). Run the full end-of-day seal at the end. The plan doc has all implementation details, fix recipes, file paths, and authorization scope.

### Why a single batch doc instead of scattered pointers:

Earlier this session the fresh context couldn't find the rigmeter v1.2 details (scattered across memory + TODO + Agent.md) or understand what "fix the bugs we found tonight" referred to (no consolidated list). The batch doc fixes both: every detail in one read. See `feedback_dont_under_design_or_defer_aggressively.md` for the comprehensive-scope feedback that shaped the doc.

### Tomorrow (after fresh context's work seals tonight):

- Resume Section C testing in the 4.1.17 matrix (next entry: C.2 verbosity Terse F2 announcement test, then C.3-C.6, then Section C non-universal-keys subsections)
- Continue testing through remaining matrix sections (D logging, E remote SmartLink, F networking diagnostics, G settings, H help system, I MultiFlex, J accessibility cross-cutting)
- Address Sprint 29 design items if Noel wants to dive into them (universal slice-jump, transceive toggle, +/- cross-field rationalization)

## 2026-04-26 (overnight) tooling: rigmeter v1.1 — NOT a daily for testers

**Late-night work, no radio code touched.** Noel was waiting out medication (~30-45 min) and chose to spend the time on rigmeter v1.1 rather than radio testing. Plan was to commit and push for durability, **skip the Dropbox tester daily** (yesterday's daily still represents radio code accurately — pushing testers a build that's identical-modulo-rigmeter would dilute the signal of "when there's a new daily, there's something to test"), and resume radio data work tomorrow.

**Single commit** on `sprint28/home-key-qsk`:

- `a57a2075` — **Rigmeter v1.1**: vendor split, binary deny-list, growth deltas, JSON snapshots. 1,585 insertions / 260 deletions across 3 files (`tools/rigmeter/rigmeter.py`, `tools/rigmeter/README.md`, `CLAUDE.md`). Headline shrunk from v1's 380K lines to v1.1's 135K authored-only lines (65% reduction). Full feature surface: see commit message + updated `tools/rigmeter/README.md`.

**What ships in rigmeter v1.1** (all baked in tonight, smoke-tested):

- Vendor split: `FlexLib_API/`, `P-Opus-master/`, **and the newly-discovered `PortAudioSharp-src-0.19.3/`** report as a separate "vendor" rollup; headline number means "what Noel and Jim wrote."
- Explicit `BINARY_EXTENSIONS` deny-list (39 binary files now properly tagged, was silently dropped without audit in v1).
- Switch from `os.walk` to `git ls-files` (excludes 237 untracked build-output files v1 was counting; live and ref-mode snapshots now directly comparable for the same SHA).
- Per-language % within `code` (% VB / % C# / % XAML / % Python), authored AND across-all.
- Auto-discover project buckets from top-level git paths (kills the hand-curated `PROJECT_DIRS` list which had drifted — picked up 17 new projects).
- New `growth <ref-a> [<ref-b>] | --since <date> | --use-snapshots <date-a> <date-b>` subcommand: code-base growth % AND doc-base growth % shown separately as headline lines (per Noel's specific ask). Per-day normalized rate when span ≥ 1 day.
- New `snapshot` subcommand: JSON to NAS at `\\nas.macaw-jazz.ts.net\jjflex\historical\stats\<commit-date>-<short-sha>.json` with `%LOCALAPPDATA%\rigmeter\snapshots\` fallback. `snapshot --sync` reconciles local-only files up to NAS later.
- New `backfill --refs <pattern>` subcommand. Tonight: backfilled all 5 v* tags in 3.2 seconds.
- New `installers` subcommand: parses NAS `historical/<version>/installers/Setup JJFlex_*.exe` for size trend (builds-bloat watchdog).
- `release <tag> --growth` and `--explain` flags. `releases` gained "days since prior" column.
- `--explain` flag on `all`/`growth` shows file accounting (which files included/excluded with example paths per skip reason).
- CLAUDE.md step 4a updated: seal workflow now also calls `rigmeter snapshot` for the JSON write alongside the Agent.md text paste. The two-channel approach: Agent.md is human-readable history, NAS JSONs are machine-queryable.

**NAS time-series seeded** (six baseline points written tonight):
- `2026-01-29-76c5f870.json` (v4.1.9)
- `2026-02-08-05856db7.json` (v4.1.12)
- `2026-03-07-35948dea.json` (v4.1.15)
- `2026-03-08-ad9bb1a8.json` (v4.1.15.1)
- `2026-04-19-6d6a0084.json` (v4.1.16)
- `2026-04-24-ebfe6413.json` (current HEAD pre-rigmeter-v1.1-commit)

**Memory updates:**
- UPDATED `project_rigmeter_stats_tool.md` — v1.1 shipped status, headline-shift numbers, design decisions captured, v1.2+ deferred items listed.

**CLAUDE.md drift:** Step 4a updated in this commit to reflect the new JSON snapshot path. No other drift.

**Plan for tomorrow (radio + radio data, hard):**

1. **Resume Sprint 28 Phase 9** (4.1.17 combined test matrix execution at the radio). Last session was Don-on-6300 + Noel-at-radio for the bug-bundle; pick up wherever the matrix was last marked.
2. **WebView2 thread-affinity crash fix** — queued from 2026-04-24 seal. AuthFormWebView2.Dispose runs on a background thread, touches CoreWebView2 which is UI-thread-only. Crash dump: `%APPDATA%\JJFlexRadio\Errors\JJFlexError-20260424-110554.zip`. Fix: marshaling guard (InvokeRequired pattern).
3. **Universal-keys field audit** — Doc claims M/V/R/X/Q/= work from any Home field; reality is only Frequency / Slice / Slice Operations have them universally. Audit Split, VOX, Offset, Mute, Volume, RIT, XIT handlers.
4. **Command Finder** post-deferral verification — yesterday's `3893082b` fix needs another testing pass to confirm the dispatcher.BeginInvoke past-dialog-close pattern actually eliminates the kill-task race.
5. After radio work, run a fresh `rigmeter snapshot` from the post-radio-work state to capture day-N+1 of the time series.

**Note for the morning rigmeter snapshot:** When a real seal happens tomorrow with radio code changes, the snapshot section format below changes — use authored-only headline (the new v1.1 default), include vendor as a separate line, include the per-language breakdown. Format example below.

### Rigmeter snapshot — overnight 2026-04-26 (v1.1 first-write)

Captured immediately after rigmeter v1.1 commit. The headline transition from v1 to v1.1 — same git state, different (more honest) counting:

```
Headline shift (same HEAD, different definition of "what we count"):

  v1:    1,188 files / 380,589 lines / 1,127,323 words / 17.16 M chars
  v1.1:    710 files / 135,025 lines /   583,756 words /  5.80 M chars  (authored only)
                       +  53,240 vendor lines (FlexLib_API, P-Opus, PortAudioSharp)
                       =  890 files / 188,265 lines combined

The 65% line-count drop is real signal:
  - 237 untracked build-output files no longer counted (git ls-files vs os.walk)
  - 53,240 vendor lines moved out of headline into vendor rollup
  - 39 binaries properly tagged (cty.dat, .dll, .pdb, .chm, .png, .ico, .wav, etc.)
  - .dat files reclassified as binary (upstream country-data blobs, not authorship)

Per-category (authored only):
  code      100,123 lines / 330,836 words / 430 files
  text_data   9,065 /  32,663 /  84
  docs       19,985 / 200,736 / 130
  build       5,852 /  19,521 /  66

Per-language within code (authored / all):
  cs    76,403 (76.3% authored, 84.3% all)
  vb    16,915 (16.9% / 11.2%)
  xaml   4,969 ( 5.0% /  3.3%)
  py     1,836 ( 1.8% /  1.2%)

Fun comparisons (authored only):
  Braille volumes (~100K cells each):    58.0   (was 171.7 in v1)
  Moby Dicks (~210K words):               2.8   (was   5.4)
  King James Bibles (~783K words):        0.75  (was   1.44)
  Read-aloud time at 150 wpm:            64.9 hours
  Printed pages (50 lines/page):        2,701
  Stack-of-printed-pages height:         10.8 inches (27.4 cm)

Real growth measured (v4.1.15 → HEAD, 48 days):
  Code base lines:    78,819 → 100,123  (+21,304 lines, +27.0%, +0.563%/day)
  Doc base lines:      9,894 →  20,059  (+10,165 lines, +102.7%, +2.141%/day)
  VB:                 18,448 → 16,915   ( -1,533 lines,  -8.3%) — WinForms→WPF rewrite shrinkage
  C#:                 56,393 → 76,403   (+20,010 lines, +35.5%) — most of the work
  XAML:                3,967 →  4,969   ( +1,002 lines, +25.3%) — UI work
  Python:                 11 →  1,836   ( +1,825 lines, +16,591%) — rigmeter coming into existence

Today's git activity:
  Commits:           1 (a57a2075 — rigmeter v1.1)
  Files in commit:   3
  Insertions:    1,585
  Deletions:       260
  Net change:   +1,325
  Authors:       JJ Flexbot (1)
```

## 2026-04-24 end-of-day seal: bug-bundle day — F2+M, mute-all/release-all, KeyDefs migration, About dialog focus, Command Finder, BT-on-connect delay, plus rigmeter first-draft

**Long testing session with Noel at the radio (and on Don's 6300 via SmartLink before Don signed off mid-day).** Most of today's work emerged organically as test findings — a planned testing session against the 4.1.17 matrix turned into a chain of bug discoveries, fixes, and one feature (multi-slice mute / release universals) that came out of investigating the F2+M bug. End-of-day debug build is 4.1.16.<N> (next build after this seal commit).

**Today's commits on `sprint28/home-key-qsk`** (chronological):

- `0215a675` — Regenerate CHM with today's doc updates (squelch-home + jj-flexible-home).
- `6e8c81d9` — Fix universal Home keys on Frequency field in Classic tuning mode. Don's bug: F2+M didn't mute in Classic. AdjustFreq was missing M, R, X, Q, = handlers; only AdjustFreqModern had them since Sprint 28 Phase 3.9 / Phase 5. Also changed V from delegating to AdjustVFO (memory-mode) to direct CycleVFO(1), matching Modern.
- `2193a2fc` — "Classic tuning mode" / "Modern tuning mode" terminology scrub in operating-modes.md, getting-started.md, settings-profiles.md, slice-management.md. New memory `project_tuning_mode_terminology.md` captures the rule.
- `510e5a64` — debug-notes.txt rewritten for today's bundle.
- `51a0e3c4` / `2bfe41ba` / `80b02fb1` / `86cf2a6a` / `1f163f31` / `7b5550f2` / `f93eb2d1` / `f96e2e30` — interleaved CHM rebuilds (build-debug.bat regenerates CHM each time; tracked separately to keep the binary diff out of substantive commits).
- `b0e067a6` — Plural-slice speech bug ("1 slice active" not "1 slices active") in ScreenFieldsPanel.xaml.cs Create / Release Slice handlers.
- `bd832221` — Squelch Level field always shows the numeric value; "---" placeholder dropped. Adjacent Squelch field carries the active/inactive signal. Eliminates announce-vs-display mismatch for screen-reader users.
- `6263fb13` — Shift+M mute-all and Shift+Comma release-all multi-slice universal Home keys, with new MuteAllOnTone / MuteAllOffTone tri-tone earcons (~major third above the single-slice toggle), wired into all four Home field handlers + Slice menu + ScreenFields buttons.
- `b4761429` — Rewire global Shift+M binding from MuteSlice to MuteAllSlices, add Shift+Comma binding for ReleaseAllExtraSlices, register both as KeyCommands with Command Finder discoverability.
- `a70deb13` — Release-all preserves the currently active slice instead of forcing back to Slice A. Iterates highest index down to 0, skipping the keep index.
- `9c118d08` / `8d479736` — Release-all speech announces the surviving slice's letter; matrix updated with deferred multi-slice release-all test (gated on FLEX-8600 unbox).
- `c2b3285b` — KeyCommands auto-migrate user bindings when a command's default is removed (first attempt; Noel's testing showed it didn't fire because the `saved.Key == saved.SavedDefaultKey` check failed when SavedDefaultKey was Keys.None in older XML writes).
- `6f9e9a91` — KeyCommands robust migration detection: takeover check instead of strict SavedDefaultKey match. The new logic checks "is this key now claimed by another command's default in _defaultKeys?" — if yes, migrate, regardless of SavedDefaultKey state. Verified working on Noel's restored old KeyDefs.xml.
- `f7bac701` — CW BT-on-connect 1-second delay before firing prosign. Audio pipeline initialisation was clipping BT mid-character into perceived "N U" (same elements, audible gap parsed as a character boundary).
- `608689cc` — About dialog close restores focus to JJ Flexible Home (was leaving SR on "pane"); jj-flexible-home.md gets per-field overrides subsection (universal-keys caveat for Slice / Slice Operations).
- `3893082b` — Command Finder Enter on SearchBox activates first/selected result (was inert, requiring Tab into ListView); execute deferred via Dispatcher.BeginInvoke past dialog close to eliminate the race that left the app unable to accept Enter or Escape afterward (kill-task required).

**Today's seal commit** (this one) bundles:
- `tools/rigmeter/rigmeter.py` — v1 first draft of the curiosity-driven source-statistics CLI (per `memory/project_rigmeter_stats_tool.md`). Single-file Python, stdlib only. Subcommands: all, today, week, month, year, start, releases, release, compare, fun. Per-project breakdown across the 10 known top-level dirs; categorisation into code / text-data / docs / build; fun-stats overlay (braille volumes, Moby Dicks, Bibles, read-aloud time, page-stack height). NOT YET tested or smoke-run; no README yet — first-draft only, polish pass scheduled for tomorrow morning.
- This Agent.md update.
- CHM regen.

**Bugs / observations queued for separate later work (not blocking 4.1.17):**

- WebView2 thread-affinity crash when Tab is pressed during SmartLink auth flow. AuthFormWebView2.Dispose runs on a background thread and tries to touch CoreWebView2 which is UI-thread-only. Fix is a marshaling guard (InvokeRequired pattern). Crash dump from today saved at `%APPDATA%\JJFlexRadio\Errors\JJFlexError-20260424-110554.zip`.
- Audit other Home field handlers (Split, VOX, Offset, Mute, Volume, RIT, XIT) for full universal-key set. Doc claims M/V/R/X/Q/= work from any Home field; reality is only Frequency / Slice / Slice Operations have them universally.
- Rigmeter v1 polish: smoke-test all subcommands, write README, decide whether `jj-codestat` rename is preferred over `rigmeter` per Noel's colloquial usage today.

**Memory state additions/updates today:**

- NEW: `project_tuning_mode_terminology.md` — "Classic tuning mode" / "Modern tuning mode", never just "Classic mode" / "Modern mode."
- NEW: `project_utter_output_abstraction.md` — future `OutputProcessor.utter(chatty, terse, cwHaptic, utterSpeech, utterCW)` API for unified speech / CW / haptic output. Refined mid-day with Noel's two-bool addition for selective channel suppression.
- UPDATED: `project_8600_unbox_firmware_trigger.md` — added the deferred multi-slice release-all test to the list of 8600-unbox-gated items.

**Plan for tomorrow:**

1. Smoke-test rigmeter against the repo. Verify all subcommands run cleanly and produce sensible output. Catch any reasonable bugs.
2. Write a short `tools/rigmeter/README.md` with usage examples.
3. Decide rigmeter vs jj-codestat naming. Trivial `git mv` either way.
4. Continue or close out queued items: WebView2 crash fix, broader universal-keys field audit, Command Finder testing post-deferral fix.
5. Resume Phase 9 test-matrix execution at the radio if Noel is in testing mode again.

**CLAUDE.md drift:** none surfaced today. Yesterday's added "verify build compiles" step in the seal procedure is being honoured implicitly — every build today verified clean before subsequent work.

### Rigmeter snapshot — end of 2026-04-24

Snapshot baked into the seal trail per Noel's request 2026-04-24. Future seals should include this section as a standard end-of-day step (run `python tools/rigmeter/rigmeter.py all` and `today`, paste output, commit with seal). Accumulating these per-day in Agent.md gives a queryable time-series across the project's history.

```
=== Grand Total (full repo) ===
  Files:     1,188
  Lines:     380,541
  Words:     1,126,992
  Chars:     17,163,506

=== Per-Project Breakdown ===
  main_app      234,068 lines / 517,235 words / 578 files
  FlexLib_API    47,881 / 128,342 / 120
  JJFlexWpf      38,131 / 129,209 / 185
  docs           26,863 / 239,706 / 173
  Radios         23,202 /  78,787 /  70
  JJLogLib        5,447 /  16,715 /  19
  JJPortaudio     2,241 /   7,594 /  12
  P-Opus-master   1,081 /   2,832 /  18
  tools           1,084 /   5,057 /   5
  JJTrace           543 /   1,515 /   8

=== Per-Category Totals ===
  code         182,209 lines /   580,704 words / 800 files
  text_data    162,436 /   256,181 / 104
  docs          29,658 /   269,846 / 197
  build          6,238 /    20,261 /  87

=== Fun Comparisons ===
  Braille volumes (≈100K cells each):   171.6
  Moby Dicks (~210K words):               5.4
  King James Bibles (~783K words):       1.44
  Read-aloud time at 150 wpm:           125.2 hours (7,513 minutes)
  Printed pages (50 lines/page):        7,611
  Stack-of-printed-pages height:         30.4 inches (77.3 cm)

=== Today's Activity (since midnight local) ===
  Commits:            26
  Unique files:       22
  Insertions:      1,693
  Deletions:         127
  Net line change: +1,566
  Files in diff:      22
  Authors:         JJ Flexbot (26)
```

## 2026-04-23 end-of-day seal: Phase 8c-ii + Phase 11 + full 50-file help audit landed

**Big day, lots of code + lots of docs.** Sprint 28 is now functionally complete except for Phase 9 (the 4.1.17 combined test matrix). Phase 10 was formally deferred to 4.1.18 to ride with Customize Home (decision captured in `memory/project_customize_home_vision.md`). End-of-day debug build is 4.1.16.156 (or whatever the rebuild lands at after the seal commit).

**Today's commits on `sprint28/home-key-qsk`** (chronological):

- `2c4ed40a` — Phase 8c-ii: Wire What's New into Help menu and About dialog. Three discovery paths: Help menu item, in-content version-link via custom `jjflex://` URI scheme, persistent "View What's New" button (Alt+N). About dialog widened 520→620 to fit the new fourth bottom-row button.
- `c7489da1` — Defer Phase 10 to 4.1.18 (sprint plan banner) + remove stale `JJFlexRadioReadme.htm` `<Content Include>` from `JJFlexRadio.vbproj` that was blocking every build since yesterday's seal deleted the file but left the project reference dangling.
- `a4852cad` through `3839098d` — **Sprint 28 help audit, batches 1-9.** Voice + drift pass on 49 of 50 user-facing help docs (whats-new.md skipped per Noel's 5-pass editorial 2026-04-22). One file rename (`home-region.md` → `jj-flexible-home.md`), CHM TOC + HHP file-listing updated. ~25 drift fixes surfaced; major ones below.
- `9daa8c70` — Strip phantom Ctrl+Shift+H Command Finder claim from `keyboard-reference.md` (binding doesn't exist in code; the claim had propagated through 4 docs).
- `073fe21e` — Phase 11: archive Sprint 24-28 plans/test matrices to `docs/planning/agile/archive/`. Six file renames.

**Drift fixes worth remembering** (all surfaced by the help audit close-reading):

- The SmartLink connect flow was wrong in 4 docs (claimed "Connect menu > SmartLink" — actually Radio menu > Connect to Radio > Remote button inside the Select Radio dialog). Fixed everywhere.
- `leader-key.md` had 9 wrong leader-key claims out of ~12. Verified every leader case in `KeyCommands.cs:1776-1936` and rewrote against code.
- `quick-actions.md` described the Ctrl+Tab popup palette as live, but it was disabled in Sprint 28 Phase 3.5-3.6. Rewritten as "Redesign in Progress" with pointer to alternate hotkeys.
- `meter-tones.md` had 3 wrong leader-key shortcuts (M, P, R for meter ops — actually meter operations use Ctrl+Alt+M, Ctrl+Alt+P, Ctrl+Alt+V).
- `about-dialog.md` undercounted tabs (3 vs 4) and missed the new Phase 8c-ii button.
- `getting-started.md` claimed `.NET 8 runtime` — corrected to `.NET 10` (migration shipped 2026-04-13).
- `antenna-switching.md` gave a vague "Menu > Antenna" path — actual is Slice > Antenna > RX Antenna / TX Antenna (3 levels).
- `settings-profiles.md` said "appropriate menu item" for Settings — actually Tools > Settings.
- "Home region" terminology scrubbed everywhere — file rename + 5 prose occurrences + 3 section headers. Memory `project_jjflexible_home_terminology.md` captures the rule (always "JJ Flexible Home" or "JJ Flexible Radio Access Home", never "home region").

**Code-side findings flagged** (not fixed inline — appropriate for Sprint 29 scope):

- `ScreenFieldsPanel.xaml.cs:435,461` — plural-slice speech bug ("1 slices active" instead of "1 slice active"). Two-line ternary fix.
- `globals.vb:619-622` — `DirectCW` flag set by leader keys but never read; `MainWindow.xaml.cs:2851,2867` `SentTextBox_PreviewKeyDown`/`PreviewTextInput` are stubs with `Phase 8.4+`/`Phase 8.6` TODO markers. CW direct-keying mode is un-wired in the WPF port.
- Squelch Level field announces new value when adjusted with squelch off, but visible field stays "---" (no live refresh of the placeholder while squelch is off).
- `Ctrl+Shift+H` for Command Finder — claimed by docs (until today), not actually wired. Either add the binding (one line in KeyCommands.cs ~line 978) or accept that Ctrl+/ is the only path.
- pandoc HTML conversion produces double H1 per page (filename-derived `<h1 class="title">` plus the markdown's own `# Title`). Cosmetic at worst.

**End-of-day artifacts:**

- Debug build `4.1.16.154` produced earlier today, archived to NAS at `\\nas.macaw-jazz.ts.net\jjflex\historical\4.1.16.154\x64-debug\`. A second build at the seal commit follows this Agent.md write.
- Memory backup ran (NAS `historical\memory\`).
- Private-docs backup ran (NAS `historical\private\`).
- Daily Dropbox publish runs after the seal-commit rebuild.

**Memory state additions today:**

- NEW: `feedback_user_facing_prose_voice.md` — drafting voice rules for user-facing help (articles, complete phrases, abbreviation expansion, hear-not-land framing, "you will" tense, explain-why, specificity in headings). Updated mid-day with Noel's sample-edit lessons.
- NEW: `project_jjflexible_home_terminology.md` — "JJ Flexible Home" is correct, "home region" is wrong.
- UPDATED: `project_customize_home_vision.md` — Phase 10 (Network tab progressive disclosure) added as 4.1.18 companion scope.
- UPDATED: `MEMORY.md` — two new pointers added.

**CLAUDE.md drift to address tomorrow:**

The end-of-day ceremony in CLAUDE.md should grow a "verify the build compiles cleanly" step (proposed earlier today). The `JJFlexRadioReadme.htm` orphan that broke this morning's first build was caused exactly by a docs-only seal commit shipping a project-file break un-noticed. The fix is a one-step addition to CLAUDE.md's seal procedure (run `dotnet build` before committing the seal). Not blocking; flagging for tomorrow's work.

**Plan for tomorrow:**

1. Phase 9: build the combined 4.1.17 test matrix (covers Sprints 26+27+28 organised by user flow). Drafting work first, then execute against Don's 6300 and Noel's own rig.
2. Optional: pick off one or two of the small code-side findings (plural-slice fix, Ctrl+Shift+H binding) if there's budget.
3. CLAUDE.md drift update (the build-verify seal step).
4. Help-doc review by Noel — he deferred this to "in a while," so a re-read of the audited content is on his queue at his pace.

## 2026-04-22 end-of-day seal: changelog editorial pass + Sprint 29 scope captured + Customize Home vision + code-signing locked

**No code commits today.** Today was all documentation, memory capture, and planning. Branch `sprint28/home-key-qsk` has the same commit head as 2026-04-21; Sprint 28 phases 8c-ii through 11 remain for tomorrow. Memory + private docs backed up to NAS (`memory-20260422-223433.zip`, `private-20260422-223438.zip`). No Dropbox daily promotion today since no new debug build was made — the 4.1.16.139 daily from 2026-04-21 is still current.

**Changelog editorial (5 passes on `docs/CHANGELOG.md`)**:

- Pass 1 — structural: H1 `{#top}` anchor, version TOC at top with all 21 versions linked, kebab-case `{#foo}` anchors on all section headers in 4.1.17, per-section "Return to version headlines" links, end-of-version "Return to top · Jump to versions" links. Fixed broken `(#CWTextBoxes  go away` paren and `#panel` / `PanelNav` mismatch.
- Pass 2 — prose editorial on 4.1.17: stripped all 7 `****Claude:` meta-notes, fixed ~30 typos, rewrote broken grammar in intro / Escape headline / Network bullets / Port Safety paragraph / Thanks attribution, restructured kitchen-sink bullets to noun+state phrasing per CLAUDE.md rule.
- Pass 3 — `JJ Flex` → `JJ Flexible` normalization (13 substitutions across doc). Line 100 reverted to "older JJ Flex patterns Jim Shaffer set up" for historical accuracy per Noel's call. `JJFlexRadio` internal binary name preserved everywhere.
- Pass 4 — Jim's legacy changelog moved to its own file `docs/CHANGELOG-legacy.md` (versions 1.2.1 through 3.1.12.25, converted from HTML to markdown, preserved as authored). Main CHANGELOG's version TOC links to it.
- Pass 5 — CLAUDE.md updated with a "Keyboard Audit — Definition of Done for key-map changes" section, formalizing the audit discipline as Phase 5 step 9 of the sprint lifecycle.

**Sprint 29 scope captured (three Don feedback items, all target 4.1.17 via Plan B bundle)**:

- `project_sprint29_tune_redesign.md` — "tuning unity" (Noel's canonical name): kill `C` modal toggle, `Up/Down` = coarse, `Shift+Up/Down` = fine, step presets split into two named values. Audio gain / headphones / line-out hotkeys all removed, their values now live as fields in the Audio expander. Net: 1 hotkey pair added, 5 removed, 1 mode deleted.
- `project_sprint29_rit_xit_adjust_mode.md` — RIT/XIT scale-adjust mode. `R` / `X` still toggle, but while focused on the RIT or XIT toggle field, digits `1`-`4` enter scale-adjust at 1 Hz / 10 Hz / 100 Hz / 1 kHz. Exit is focus-bound (leave the field) or `Escape` / `0` / toggle off. Announced enter + descending-chirp exit. Third application of the sticky-but-announced modal pattern (after filter edge grab).
- Memory index updated in MEMORY.md.

**Customize Home captured as second signature flagship (Sprint 30+)**: `project_customize_home_vision.md` — user-configurable Home field layout, reorderable list with show/hide checkboxes, locked Frequency+Slice as anchors, per-operator storage (Flex-only for v1; per-radio-family extension deferred until non-Flex support lands). Targets 4.1.18 with its own release headline.

**Code signing + domain milestones locked**:

- Azure Trusted Signing decided as the signing path ($9.95/mo for 50k signatures; EV-class reputation treatment without hardware token). Build-installers.bat will gain an AzureSignTool step. Code-signing memory updated with concrete plan + driver-signing research flagged for future non-Flex virtual audio.
- `jjflexible.radio` domain acquired 2026-04-22 (DNS/VPS setup deferred). Updater-vision memory updated to reflect domain no longer a blocker.

**Accessibility-end-to-end correction (feedback memory)**: `feedback_accessibility_is_end_to_end.md`. I proposed "Flex users lean on SmartSDR's CAT/DAX as interim" for the virtual-driver question; Noel course-corrected. Interim proposals must pass the end-to-end accessibility test — "functional but inaccessible to set up" is a broken feature, not a fallback. Driver work is a first-class commitment, not deferred-maybe.

**Updater-driven release cadence strategy** (one-liner added to MEMORY.md under updater-vision pointer): once the updater ships in Sprint 29, release friction drops, which enables faster release cadence for small bundles. No standalone memory; the updater entry captures it.

**Keyboard reference proofread**: Noel wrote a new "JJ Leader Key" explanation in `docs/help/md/keyboard-reference.md`; I did a typo/grammar pass preserving voice (contortionist metaphor, "cute little descending tone," "secret cheat code" all intact). Terminology normalized: the *key* is `Ctrl+J` (a.k.a. "the JJ key"); the *mode* is "the JJ layer" or "layered command mode."

**Plan for tomorrow**:

1. **Sprint 28 testing** (main task). Phases 8c-ii, 8d, 9, 10, 11 remaining; Phase 9 is the combined 4.1.17 test matrix execution against Don's radio / Noel's own rig.
2. **A couple more Sprint 28 coding-phase items** (Noel mentioned, didn't specify — will pull up tomorrow).
3. **Keyboard shortcut audit (backfill)**: grep `KeyCommands.vb` + menu builders against `docs/help/md/keyboard-reference.md` to find missing/stale/mismatched bindings. One-time backfill; going forward, the new DoD in CLAUDE.md keeps it in sync. Noel wants this file to stay **user-facing** (skip dev/debug bindings).
4. **SmartCAT / DAX accessibility self-test** (Noel, 30 min at his leisure): install SmartCAT+DAX via Flex's installer with NVDA on, document what's accessible vs. what isn't. Output drives whether the non-Flex driver arc is urgent or can stay loosely scheduled.
5. **VB-Audio commercial licensing email** (Noel, at his leisure): ask about private-label redistribution, accessibility-nonprofit framing, small-scale pricing tiers. Prep for the eventual wrap-a-virtual-audio-driver path when non-Flex support arrives.
6. **Changelog final review** (Noel): read-through of 4.1.17 section end-to-end to spot anything the editorial passes missed before 4.1.17 cuts.

**Sprint plan targets / bundle shape (Plan B)**:

- Sprint 28 + Sprint 29 → ship together as `v4.1.17` ("The Make Yourself at Home Edition")
- Customize Home (Sprint 30+) → ships as `v4.1.18` with its own release headline

**CLAUDE.md drift check:** I added the keyboard-audit DoD section today — CLAUDE.md is fresh, no drift to flag.

**Memory state additions/updates today**:

- NEW: `project_sprint29_tune_redesign.md` (tuning unity)
- NEW: `project_sprint29_rit_xit_adjust_mode.md`
- NEW: `project_customize_home_vision.md`
- NEW: `feedback_accessibility_is_end_to_end.md`
- UPDATED: `project_code_signing_cert_milestone.md` (Azure Trusted Signing concrete plan + driver-signing future)
- UPDATED: `project_sprint29_updater_vision.md` (domain acquired, code-signing cross-link)
- UPDATED: `MEMORY.md` (three new pointers + one cadence note)

## 2026-04-21 end-of-day seal: Sprint 28 large chunk landed, 4.1.17 changelog drafted, cursor routing investigation concluded

**Daily debug build 4.1.16.139** zipped to NAS `historical\4.1.16.139\x64-debug\` and promoted to Dropbox top-level as `JJFlex_4.1.16.139_x64_daily.zip`. Memory + private docs backed up to NAS. Not broadcast to testers (no `--publish` used; this is the end-of-day seal, not a tester distribution).

**Today's total commits on `sprint28/home-key-qsk`:** ~22 commits covering Phase 1 through Phase 8c-i plus extensive sub-phase tuning from runtime testing. Key landed work:

- **Phases 1-7 (DoubleTapTolerance primitive, filter-edge migration, Escape-collapse + 3 earcons, Home rename, keystroke deconflict, RequireOperatorPresence + port-forward Apply gate)** — core Sprint 28 feature work.
- **Phase 3.1-3.4** — earcon audibility tuning (synthesized gavel → two-tone replacement after Noel reported inaudible), focus-order fix for Escape-collapse, Space-re-expand via inner ToggleButton focus.
- **Phase 3.5-3.6** — Ctrl+Tab reclaimed for expander navigation (action toolbar disabled, redesign deferred to post-28 per memory `project_action_toolbar_redesign.md`); CW send/receive text boxes now hidden in non-CW modes.
- **Phase 3.7** — Home sub-field announcement on focus landing, verbosity-scaled per Noel's spec.
- **Phase 3.8** — Gavel redesigned to two-tone PlayToneSequence (1200 Hz → 400 Hz over 500ms) after the synthesized version was still inaudible.
- **Phase 3.9 / 3.9.1-3.9.4** — Squelch and Squelch Level added as Home fields with Q universal hotkey; placeholder "---" when squelch off; speech/braille channel-split extended to new fields; step-name announcement gated when RIT/XIT is off.
- **Phase 3.10-3.12** — cursor routing investigation (diagnostic hook, Ctrl+Shift+B BrailleStatusEngine toggle, peer swap experiment, IsReadOnly=False experiment). Conclusion: vanilla WPF + NVDA doesn't support cursor routing to our custom SilentTextBox-based FreqOut. Experiments reverted; Sprint 29 will build a proper NVDA Python add-on + JAWS script (FSDN) with IPC to JJFlex. Retained: Ctrl+Shift+B toggle (user preference, useful regardless of cursor routing).
- **Phase 8a** — six new help docs (home-region, escape-collapse, settings-double-tap-tolerance, squelch-home, cw-text-boxes, port-forward-ownership) + keyboard-reference.md updates + TOC + hhp updates. CHM grew from 43 to 49 topics.
- **Phase 8b** — 4.1.17 user-facing changelog "The Making Yourself at Home Edition" drafted covering Sprints 26+27+28. Noel will do voice/accuracy pass tomorrow.
- **Phase 8c-i** — CHANGELOG.md imported into CHM as "What's New" topic via build script. Top-level TOC entry right after Welcome. Single source of truth: edit CHANGELOG once, CHM regenerates.

**Phases remaining for Sprint 28 completion (tomorrow and after):**

- **Phase 8c-ii** — Help menu "What's New" item + About dialog version-link + "View What's New" button.
- **Phase 8d** — end-of-sprint help audit: cross-check existing docs for drift against Sprint 28 changes.
- **Phase 9** — combined 4.1.17 test matrix (organized by user-flow, covers Sprints 26+27+28) + execution against Don's radio / Noel's own rig.
- **Phase 10** — Network tab progressive disclosure with auto-select + off-switch. **LARGEST REMAINING PHASE** — substantive UX rework. Noel to decide tomorrow whether this lands in 4.1.17 or slips to 4.1.18.
- **Phase 11** — Sprint archive cleanup (move sprint 24 matrix, 25 matrix, 26 plan+matrix, 27 plan, 28 plan+matrix to `docs/planning/agile/archive/`).

**Plan for tomorrow:** Noel finishes changelog voice/accuracy pass; we land remaining phases with test-matrix execution at radio.

**Memory state additions today** (all captured to `~/.claude/projects/c--dev-JJFlex-NG/memory/`):
- `project_friction_tax_principle.md` — disabled users pay friction tax; minimize for core workflows
- `project_no_silent_phone_home.md` — JJFlex never sends data without explicit user action
- `project_sprint29_updater_vision.md` — updater + channels + firmware + support-package + deaf-blind accessibility + visible status + cursor routing via add-on. Substantial Sprint 29 scope captured with phase-by-phase detail
- `project_kenwood_590g_commitment.md` — Mark's commitment for TS-590G support; neuropathy as design axis
- `project_anti_patterns_from_blindcat.md` — 9-item anti-pattern checklist from competitor product, by behavior not name
- `project_code_signing_cert_milestone.md` — funding-gated, OV tier recommended
- `project_earcon_audibility_rf_environment.md` — design principle for earcons in ham noise context
- `project_action_toolbar_redesign.md` — Ctrl+Tab toolbar deferred to post-28 with design direction sketch
- `feedback_human_review_user_facing_prose.md` — AI-drafted prose gets human review; flag cross-product claims and voice passages
- `feedback_dont_name_competitor_in_repo.md` — BlindCat / Rus never appear in repo-tracked content; memory files can reference
- Plus updates to existing `user_learning_pm_through_project.md` (now covers architecture thinking emerging), `project_sprint29_updater_vision.md` (all Sprint 29 phases A-H detailed including cursor-routing investigation outcome), etc.

**JAWS dev guides staged for Sprint 29:** extracted Basic Scripting Guide (90 HTML chapters + CSS) + FSDN CHM organized under `C:\Users\nrome\JJFlex-private\jaws-dev-guides\` in `basic-scripting\` and `fsdn\` subfolders. Backed up to NAS as part of today's seal.

**CLAUDE.md drift check:** no stale guidance exposed today. The sprint plan + build scripts + release process references all still accurate. Action toolbar redesign memory captures the one deviation (Ctrl+Tab was reclaimed) but that's memory-tracked, not CLAUDE.md-tracked.

## Prior state — 2026-04-21: Sprint 28 Phases 1-7 committed, Phases 8-11 remaining

**Branch:** `sprint28/home-key-qsk` (branched off `sprint27/networking-config` which is code-complete but not yet merged to main). When Sprint 27 testing completes, Sprint 28 either rebases onto new main or merges through.

**Sprint plan:** `docs/planning/agile/sprint28-home-key-qsk.md` — 11 phases, serial execution, no worktrees.

**Phases committed on sprint28/home-key-qsk so far:**

- **Phase 1 (`973afda5`)** — DoubleTapTolerance setting primitive. New `Radios/AccessibilityConfig.cs` (enum + per-operator XML config following PttConfig pattern). Static `Current` accessor for UI-layer consumers. New Accessibility tab in Settings with 4-option radio group (Quick/Normal/Relaxed/Leisurely = 250/500/750/1000 ms), default Normal. Load wired in ApplicationEvents.vb at app startup.
- **Phase 2 (`a271dc78`)** — Filter-edge migration. One-line change at FreqOutHandlers.cs:1768 swaps hardcoded 300 ms for `Radios.AccessibilityConfig.Current.DoubleTapToleranceMs`.
- **Phase 3 (`d5662983`)** — Escape-collapse + 3 new earcons. Single Escape collapses focused group (focus to header); double Escape collapses all + returns to Home (FreqOut). Three new synthesized earcons: PlayExpand (400->1200 Hz chirp + band-pass noise sweep, 350 ms), PlayCollapse (mirror), PlayCollapseAll (140 Hz gavel with harmonic + noise attack transient + exp decay, 450 ms). Two new sample providers: BandPassNoiseSweepSampleProvider (biquad band-pass with sweep), DecayingGavelSynthesizer. Expanded/Collapsed events hooked on all 5 expanders — single source of truth for announcements and earcons.
- **Phase 4 (`e4c3d2c5`)** — Home rename. FrequencyDisplay accessibility names: "JJ Flexible Home" (outer) / "Home, frequency and VFO" (inner). KeyCommands F2 description: "Focus frequency display" -> "Go to Home". Internal class names (FreqOut/FreqOutHandlers) unchanged. Home-key-as-F2-equivalent deferred to Phase 8 or later (needs KeyDefs.xml investigation).
- **Phase 5 (`d468ac7c`)** — Keystroke deconflict. Pan triad moved from L/C/R letters to PgDn/Home/PgUp nav keys on Slice field. R is RIT toggle everywhere (all three home fields). X is XIT toggle everywhere. `=` is transceive on Slice and SliceOps (mnemonic: RX = TX). Home field unchanged (R/X were already correct). Loose unification honored — no gap-fill S/A/T on Home.
- **Phase 6+7 (`d4c079f1`)** — RequireOperatorPresence primitive + port-forward Apply guarded. Primitive in FlexBase.cs: `PresenceLevel.Passive` (checks GUIClient.IsLocalPtt) implemented; `PresenceLevel.ActiveChallenge` declared-but-NotImplementedException-stubbed for future firmware-upload work. `ApplyPortForwardButton_Click` wraps its commit path in `RequireOperatorPresence(Passive, ...)` plus a new `ConfirmPortForwardApplyDialog` (default focus on No) for defense in depth. Extracted commit body into `PerformPortForwardApply` helper.

**Phases remaining (not yet started):**

- **Phase 8** — Help docs for Home / Escape / double-tap tolerance / ownership gate; 4.1.17 changelog covering Sprints 26+27+28; What's New CHM integration; Help menu + About dialog wiring to changelog anchor; end-of-sprint help audit.
- **Phase 9** — Combined 4.1.17 release test matrix (user-flow organized, covers Sprints 26+27+28).
- **Phase 10** — Network tab progressive disclosure with auto-select + off-switch. LARGEST remaining phase. Auto-select rules (pick lowest tier that passes test). User-toggleable "Automatic network discovery" setting. Test / Copy report / Save report always visible in basic view.
- **Phase 11** — Sprint archive cleanup: move sprints 24-28 plans and test matrices to `docs/planning/agile/archive/`.

**No runtime testing yet.** All 7 commits built cleanly (0 errors; warning count stable around 1424). Earcon synthesis code is theoretically sound but hasn't been ear-tested. Port-forward Apply gate's IsLocalPtt behavior needs a Don's-radio test (local operator path + remote SmartLink path). AccessibilityConfig persistence needs a round-trip test.

**Smoke-test punch list for when Noel is at the radio:**

1. Open Settings > Accessibility. Verify new tab exists; four tolerance options announce correctly; change to Relaxed, OK the dialog, reopen Settings — Relaxed should still be selected.
2. Open a ScreenFields group (e.g., DSP via Ctrl+Shift+N). Press Escape — group should collapse, expand earcon plays during expand, collapse earcon plays during Escape, focus should land on DSP header. Press Escape twice quickly (within tolerance) — gavel earcon plays, all groups collapse, focus returns to Home, "All panels collapsed, home" speaks.
3. On Home (F2), press R — RIT should toggle. Press X — XIT should toggle. On Slice field, press R — RIT toggles (not pan right). Press X — XIT toggles (not transceive). Press `=` — transceive. Press PgUp/PgDn/Home — pan right/left/center.
4. On Don's radio via SmartLink (remote): open Settings > Network > Apply. Denial speech expected: "Cannot change SmartLink port settings. You must be the primary operator at the radio." No dialog, no action. On local-at-radio operation: confirmation dialog shown, No is default focus, must Tab to Yes to commit.

If earcons sound wrong (too loud, phase issues, biquad artifacts), flag for fixes before proceeding to Phase 10.

## Prior state — 2026-04-20 sealed: Sprint 27 code-complete + cross-sprint docs audit landed; daily 4.1.16.105 on Dropbox

**Day closed 2026-04-20 ~20:21** (re-sealed after a NOTES-encoding fix bump from 105 → 108).

Dropbox top level holds `JJFlex_4.1.16.108_x64_daily.zip` + `NOTES-daily.txt` (UTF-8 with BOM — em-dashes render correctly in Notepad now). Covers:
- Sprint 27 networking (A/B/C/D/E/F) — code-complete, NOT live-tested. Tester warning included in the notes.
- Cross-sprint help-docs audit — 12 new + 2 updated help topics, CHM grew 77 KB → 101 KB.
- 88 unit tests (up from 14 at Sprint 26 start — 6.3x growth).
- Build-pipeline improvements: Debug builds now refresh CHM via `build-debug.bat` hook; `build-help.bat` delayed-expansion fix.

Backups snapshotted: memory + private docs to NAS `historical\memory\memory-20260420-201720.zip` + `historical\private\private-20260420-201721.zip`.



**Sprint 27 Track A landed 2026-04-20** in four commits on `sprint27/networking-config` (branched off `main` which now includes Sprint 26):

- **A.0 (`28329f23`)** — pre-design audit findings in the sprint plan; revised scope of A.2 + A.3 based on existing codebase (Network tab already existed; FlexLib has no pre-connect port API).
- **A.1 (`f9ba1e40`)** — `SmartLinkAccount.ConfiguredListenPort` (nullable int) + JSON round-trip + `SmartLinkAccountManager.{Get,Set}ConfiguredPort` + `IsValidPort` helper + 13 new tests (all 27 green).
- **A.2 (`a66012f3`)** — auto-apply on connect: `FlexBase.ApplyAccountPortPreferenceIfAny()` invoked from post-connect success branch for `RemoteRig`-only. Silent no-op when no account, no preference, or radio already matches.
- **A.3 (`b49cb750`)** — existing Network tab wired to per-account persistence + new Test button (local validation only — range + common-conflict blocklist) + Tier 1 framing prose. All new UI announcements route through the existing `NetworkCurrentStateText` live region + `ScreenReaderOutput.Speak`.

**Debug build 4.1.16.79** archived to NAS `historical\4.1.16.79\x64-debug\`. No Dropbox publish — Track A has not been smoke-tested against a live SmartLink radio yet, so no tester broadcast.

**Smoke-test outstanding (non-blocking):** run against Noel's radio or Don's 6300 to verify auto-apply-on-connect actually pushes the saved port to the radio's firmware. Auto-apply is trace-instrumented so behavior is observable in the trace log when tested. Defects feed back into Track A as fix-forward; Phase 2 tracks (B/C/E/F) can start in parallel since Track A's auto-apply is a safe no-op when no preference is set.

**Current branch arc (sprint27/networking-config from main tip):**
1. Sprint 26 merge → main (commit `521c1831`) — prior session, 30 commits brought forward from `sprint26/connection-fix`
2. Sprint 27 Phase A.0 findings (`28329f23`)
3. Sprint 27 Phase A.1 persistence (`f9ba1e40`)
4. Sprint 27 Phase A.2 auto-apply (`a66012f3`)
5. Sprint 27 Phase A.3 UI wiring (`b49cb750`)
6. Sprint 27 Phase 1 rollup (this commit) — plan + Agent.md updates

**Execution mode:** Sprint 27 runs **serial on a single branch** (`sprint27/networking-config`) — no worktrees, no parallel CLI sessions. Noel's choice for this sprint; see `memory/project_sprint27_serial_execution.md`. Ignore the sprint-plan template language about "parallel after A".

**Track C landed 2026-04-20** in four commits. C.0 findings revised plan scope (FlexLib NetworkTest exposes only 5 booleans, no NAT-type/backend/auth signals), C.1 added `NetworkDiagnosticReport` + `ToMarkdown()` (9 tests), C.2 added `NetworkTestRunner` with TTL cache + dedup + timeout (13 tests), C.3 wired invocation points (a) post-connect fire-and-forget + (b) Settings "Test _network" button. Scenario (c) post-disconnect heuristic deferred to Track D. `WanSessionOwner` now owns a `NetworkTestRunner`; `IWanSessionOwner` grew three pass-through members.

**Track B landed 2026-04-20** in five commits. B.0 resolved Q27.1 in favor of native Windows UPnPNAT COM. B.1 added `UPnPPortMapper` with internal `IUPnPBackend` seam + `ComUPnPBackend` production impl (15 tests). B.2 added Tier 2 persistence + Settings UI. B.3 wired map-on-connect (private-IP gate) + release-on-disconnect.

**Track F landed 2026-04-20** in three commits. F.0 replaced B.2's `UPnPEnabled` bool with a three-state `SmartLinkConnectionMode` enum (cumulative tier semantics; JSON string-name serialization; ordinal monotonicity pinned by test). F.1 replaced the Tier 2 checkbox with an accessible three-option radio group (per-item explanations inline; mode-change speech; Tier 2/3 gated on Tier 1 port validity). F.2 threaded `holePunchPort` through `IWanServer.SendConnectMessageToRadio` + `IWanSessionOwner.ConnectToRadio`; `FlexBase.sendRemoteConnect` derives the port from the active account's ConnectionMode (AutomaticHolePunch + configured port → that port; otherwise 0). Zero new server infrastructure — Flex's SmartLink coordinates the hole-punch on its side.

**Track E landed 2026-04-20** in two commits. Three networking help docs in `docs/help/networking/` + vbproj wiring to copy to build output.

**Track D landed 2026-04-20** in four commits (the integrator):
- D.0 + D.1 added `SessionStatusMessages.ForStatusRich` + `HelpDocFor` (17 new tests), `MostRecentNetworkReport` on `IWanSessionOwner` / `NetworkTestRunner`, `DiagnosticVerbosityPreference` global toggle, and wired MainWindow's status handler to use the richer form.
- D.2 hooked a post-disconnect NetworkTest auto-run on the transition into Reconnecting (scenario c from Track C, deferred to D).
- D.3 added Copy report / Save report / Help buttons + Verbose checkbox to Settings > Network. Copy uses `Clipboard.SetText(report.ToMarkdown())`. Save uses `SaveFileDialog` with timestamped default filename. Help opens the relevant help doc via `ProcessStartInfo(UseShellExecute=true)`. Verbose flips the preference immediately (no Apply).

**Sprint 27 is code-complete on all six tracks.** Remaining sprint close-out items: test matrix, live smoke test against Noel's or Don's radio, release candidate.

**Debug build 4.1.16.101** archived to NAS `historical\4.1.16.101\x64-debug\`. Dropbox still untouched.

**Next session target:** broader cross-sprint help-docs audit per Noel's 2026-04-20 ask. Survey Sprint 25 + Sprint 26 Phase 8 + pre-existing gaps, propose prioritized list, draft or flag per `memory/feedback_docs_ship_with_features.md` (new working-practice rule: features ship with docs or an explicit 'needs doc' flag from now on).

---

## Prior state — Sprint 26 COMPLETE, merged to main

**Sprint 26 merged to `main` 2026-04-20** (commit `521c1831`, `--no-ff` so the branch history is preserved as a visible bump). All 8 phases landed; full solution builds clean; 14 unit tests green at merge; Sprint 27 Track A added another 13 tests on top.

**Sprint 26 status (2026-04-20):** all 8 phases landed on `sprint26/connection-fix`. Full solution builds clean, 14 unit tests green, no runtime smoke test yet (deferred to Sprint 27 final phase's help audit + pre-release testing).

**Sprint 26 commit arc (23 commits ahead of main):**
- Phase 0: 3 commits (audit findings, R1/R2/R3 decisions, R3-revised)
- Phase 1: 6 commits (interfaces, adapter, session owner, coordinator, sink+tests, harness)
- Phase 2: 3 commits (scaffolding, migration, cleanup)
- Phase 2.5: 2 commits (Symptom 3 fix landed as pre-work; Symptom 6 snapshot-at-subscribe; Symptoms 1/2/4/5 deferred to smoke-test investigation)
- Phase 3: 1 commit (SessionStatusMessages + MainWindow status-change announcements)
- Phase 4: 1 commit (dead wan field + unused Preserve/Restore methods deleted; GUIClient-race band-aids kept per R4)
- Phase 5: 1 commit (test matrix document — TM-1..TM-9 + TM-M1..TM-M5 + TM-R1..TM-R6)
- Phase 6: 1 commit (CW prosign bracket syntax, PlaySignoff, WPM soft cap 60)
- Phase 7: 1 commit (CW dialog investigation — unreachable surface, no-op exit)
- Phase 8: 4 commits (8a SliceOps letters + modern checkbox field parity, 8b Tuning submenu expansion, 8c mode-change announcement, docs + TODO follow-ups)

**Branch discipline:** vbproj holds at 4.1.16 (4.1.17 reserved for post-Sprint-27 release per R3 revised). No external publish, no tag, no Dropbox touch — all internal branch work.

**Next session target:** Sprint 27 kickoff — networking overhaul Tiers 1+2 (port-forward UI, NetworkTest integration, UPnP configuration). Plan doc at `docs/planning/agile/sprint27-barefoot-openport-hotel.md`. Sprint 27's final phase will be the comprehensive help audit covering Sprint 25 legacy + Sprint 26 Phase 8 Jim-parity + Sprint 27 networking features in one pass (per 2026-04-20 scope decision relocating the audit out of Sprint 26).

**Follow-ups captured in JJFlex-TODO.md during Sprint 26 (2026-04-20):**
- BUG-063: `build-installers.bat release` silently skips NAS installer publish (Sprint 27 slip-in)
- FEATURE: Auto-updater with multi-channel + silent download + optional relaunch (ungated, GitHub-only path works)
- FEATURE: On-demand tuning-key announcement hotkey (Phase 8 follow-up)
- FEATURE: First-focus frequency-home orientation announcement (Phase 8 follow-up)

---

## Prior state (pre-Sprint-26) — 4.1.16 SHIPPED

**Status:** Sprint 25 complete, merged to main, 4.1.16.44 released end-to-end on 2026-04-19.

**Release artifacts:**
- **GitHub:** https://github.com/nromey/JJFlex-NG/releases/tag/v4.1.16 with both x64 + x86 installers
- **NAS:** `\\nas.macaw-jazz.ts.net\jjflex\historical\4.1.16.44\` (installers + exe + pdb) + `stable\` (current release)
- **Dropbox top-level:** `Setup JJFlex_4.1.16.44_x64.exe` + `_x86.exe` (stable) + `JJFlex_4.1.16.44_x64_daily.zip` + `NOTES-daily.txt` (debug daily)
- **Dropbox `old\`:** prior 4.1.15.1 stables archived
- **NAS memory backup:** `historical\memory\memory-20260419-231459.zip`
- **NAS private docs backup:** `historical\private\private-20260419-231500.zip`
- **Git:** `main` at `e60cc2c0` (merge of `sprint25/track-a`), tag `v4.1.16` pushed to origin

**Stashes in repo (non-blocking, expected artifacts):**
- `install.nsi` + `deleteList.txt` — auto-regenerated by `build-installers.bat`, stashed to keep working tree clean across builds. Will regenerate on any future build; nothing to commit.

## Sprint 25 → 4.1.16 Close-out Session (2026-04-19)

All-day session: mode-key deconfliction implementation + 4.1.16 user-facing changelog (comprehensive — five sprints of work plus .NET 10 LTS migration) + Sprint 26 plan amendments (BUG-062 MultiFlex fix absorbed as Phase 2.5 + CW processor engine as Phase 6 + CW dialog mode-gating as Phase 7) + CLAUDE.md refresh (user-state-timeline rule, SDK-generated version attrs correction, end-of-day "done developing" workflow + backup hooks) + five post-foundation FEATURE captures in JJFlex-TODO (MultiFlex three-channel awareness, per-slice VFO toggles Jim parity, screen reader auto-detect + sighted support, PC NR fleshout Sprint 27 Track F, Ctrl+F commit band-segment context) + full release sequence (commit, merge --no-ff to main, tag v4.1.16, push origin, build installers + publish NAS + Dropbox, GitHub release, daily debug + backup scripts).

Testing that backed the release:
- Sprint 25 matrix fully green except Phase 10-11 positive NR half (deferred — hardware blocked on 8600 boxed + Justin 8400 SmartLink unverified).
- BUG-062 MultiFlex bugs discovered during Don co-test with WA2IWC on 6300 via SmartLink. Six symptoms logged together (slice visibility, client list propagation, kick-refuse, connect timeout, event announcement misfires, wrong-callsign-on-disconnect). All assigned to Sprint 26 Phase 2.5 rewire through the new coordinator.

Design captures logged during the session:
- MultiFlex three-channel awareness (Status Dialog + slice selector toggle + audio announcement)
- Per-slice VFO toggles (Jim parity restore with accessible nav)
- Screen reader auto-detect + Narrow/NVDA/Narrator peer options for AMD/RP-transitioning operators
- PC NR fleshout scope (RNN modes + strength + spectral presets + noise capture + A/B)
- Ctrl+F commit band-segment speech
- Flexibility principle memory captured (`project_flexibility_principle.md`) — a specific anti-pattern from another blind-operator radio app named as the guiding example (details in the memory file, kept local/non-public).

## Session 2026-04-17 (evening) — Phases 8-10 pass + CW session bookending + end-of-day seal

Final session of the day after Toastmasters. Noel returned with a Focus 40 Blue braille display, and we closed out Sprint 25's functional testing arc.

### Phase 8 — braille status line passes on Focus 40
- Noel's first real-life "watch frequencies tick up and down" moment on a braille display — he called it out as unprecedented in ham radio accessibility. Meaningful.
- Two fixes surfaced during testing:
  - `ApplySettingsChanges` (MainWindow) now re-applies braille config at runtime. Settings toggle didn't take effect without reconnect because `_brailleEngine` fields were only applied at PowerOn.
  - `BrailleStatusEngine` timer interval dropped 1s → 500ms, and the `_lastPushed` change-detection guard removed so we always push on tick. NVDA's own caret/focus-tracking braille redraws were reclaiming the display during stable state; now we continuously reassert ownership.
- Verified on SmartLink to Don's 6300: "3.730 lsb sm8" held steady and updated live to sm9 as NYC urban noise floor moved.
- Memory saved: `project_multi_braille_output_vision.md` — Dot Pad + Focus 40 two-channel tactile output for the waterfall sprint. The three-channel stack (audio + linear braille + graphics braille) makes JJFlex "an audio game with utility" per Noel's framing. MEMORY.md index updated.

### Phase 9 — Ctrl+Tab action palette passes
- Directed test passed: Ctrl+Tab opens Actions dialog, arrow-nav through items (ATU Tune, Start Tune Carrier [= Ctrl+Shift+T equivalent], Start Transmit, Speak Status, Cancel), Enter activates, Escape closes cleanly.
- Noel asked insightful design questions about the toolbar pattern and extensibility. Logged "Ctrl+Tab action palette expansion" as a FEATURE in JJFlex-TODO.md with candidate items (DSP toggles, band jump, audio workshop, mode cycles, etc.) and UX enhancement ideas (recent items, type-to-filter, grouped sections). The palette is the natural home for keyboard-native command discovery.

### Phase 10-11 negative NR gating — verified on Don's 6300
- Ctrl+J R/S/Shift+N each announce "not available on this radio" correctly.
- DSP menu/panel correctly hides RNN, NRS, NRF items on 6300.
- ANF (Ctrl+J A) works normally — positive path confirmed.
- Positive half (features visible on >6300) deferred pending 8600 unbox or Justin's 8400 SmartLink access. Marked in matrix.

### Phase 10 — CW prosign session bookending landed end to end
Big architectural arc. Current state: ham-flavored CW session narrative is complete:
- **AS** (wait / standing by) at connect-start — fires alongside "Connecting to X" speech.
- **BT** (break / ready to receive) at connect-complete — fires at end of MainWindow PowerOn CW setup.
- **CW mode name** alongside speech on mode change (verbosity gate removed — CW is now a parallel notification channel, not a speech-off replacement).
- **73 + SK** or **73 de JJF + SK** at app close depending on WPM (>=25 gets the callsign signature; below gets the short form). Bare SK never sent.

**Architectural moves to make this work:**
1. CW delegates (`PlayCwAS/BT/SK/Mode`) moved from PowerOn to MainWindow constructor. They only need `_morseNotifier` which is field-initialized. Solves the race where AS/BT fired with null delegates on first-connect.
2. User-scope CW config loaded from BaseConfigDir root at MainWindow construction. CwNotificationsEnabled + speed + sidetone set before any connect triggers AS.
3. PowerOn migrates CW settings (CwNotificationsEnabled, CwModeAnnounce, CwSidetoneHz, CwSpeedWpm) from per-radio config to root on every connect. Self-healing: historical per-radio-only CW config propagates to root automatically, so users with CW enabled don't have to open Settings once to seed root.
4. `ApplySettingsChanges` now re-applies CW config at runtime (same pattern as braille). Settings OK takes effect without reconnect.
5. `NativeMenuBar` save-to-root extended with CW fields alongside TuningHash and TypingSound. Ensures Settings OK keeps root authoritative.
6. BT moved from FlexBase connect-success sites (both TryAutoConnect and manual Connect) to end of MainWindow PowerOn CW setup. Semantically correct moment: radio up, delegates live, config applied.
7. AS added at both "Connecting to X" speech sites: FlexBase auto-connect path + RigSelectorDialog manual path.
8. Mode-change Morse verbosity gate removed — CW plays regardless of speech state.
9. `PlayCwSK` smart-branches on speed (>= 25 WPM → "73 de JJF" + prosign SK; below → "73" + prosign SK).
10. ApplicationEvents.vb shutdown SK wait bumped 2s → 5s to cover the richer farewell at lower WPM.

**Known follow-ups captured:**
- **BUG-061** extended with Noel's leading theory: "73 SK" running together because PlayString + PlaySK are two separate rendering passes through the FIFO queue. Inter-utterance gap is queue/mixer latency, not PARIS 7-unit word space. Fix path: single-pass sequence API or prosign bracket syntax in strings (`"73 <SK>"`).
- **FEATURE: Dedicated CW processor/engine** — first-class subsystem for PARIS + alternative timing, unclamped WPM, Farnsworth, single-utterance rendering, prosign bracket syntax, envelope shaping, weight/rhythm controls. Foundation for CW practice mode + on-air keying + iambic/bug/straight-key. One refactor unlocks multiple features.
- **FEATURE: CW message UI modernization** — Jim-era `CWMessageAddDialog` + `CWMessageUpdateDialog` + related VB files. Noel noted seeing them used only for send-CW-over-remote, but Jim may have had other purposes. Investigation first, then likely move to Ctrl+Tab action palette ("Send Message" with mode-aware backend) rather than simple mode-gated hide — preserves Jim's generality.

### Commits landed today on `sprint25/track-a`

1. **`c27d5f15`** — Sprint 25 Phase 3 fixes: ValueFieldControl + NRL reapply workaround + memory backup (morning session)
2. **`82fe262b`** — Sprint 25 Phases 4-7 fixes: Off-at-bottom dropdown + user-scope Settings load + private docs backup (late morning)
3. **`20f05252`** — Sprint 25 Phase 8 braille fixes: Settings-time re-apply + always-push at 500 ms (evening)
4. **`61210edc`** — Sprint 25 Phase 10 CW prosign session + user-scope CW + NR gating verified (evening)
5. **`daef92b7`** — JJFlex-TODO: three CW design captures from end-of-day review (evening)

### What's left for Sprint 25 close-out

- **Phase 22 — user-facing changelog** for 4.1.16. All tested features confirmed green; ready to write.
- **Phase 10-11 positive half** — NR providers visible on >6300. Blocked on hardware (8600 boxed per `project_8600_unbox_firmware_trigger.md`; Justin's 8400 SmartLink needs verification).
- **Sprint 25 → main merge** — after changelog.
- **Flex upstream bug email** — two bug reports ready (`flexlib-discovery-nre-report.txt` has both Discovery NRE + NRL mode reapply; `flexlib-email-cover.txt` is the cover letter).
- **Tomorrow's starter investigations:**
  - SmartLink multi-account — never checked off in matrix, needs Don + Justin.
  - Full integrated CW session smoke test — AS → BT → mode change → SK in a single uninterrupted run.
  - Investigation of Jim-era CWMessage dialogs before deciding between mode-gating vs. Ctrl+Tab action palette modernization.
  - BUG-061 CW timing pass: single-utterance sequence API so "73 SK" gaps are PARIS-compliant.

### CLAUDE.md drift noted

Still carrying from previous session + extended today: CLAUDE.md's "Nightly Debug Builds" section documents the `debug\` subfolder publish (via `build-debug.bat --publish`) but doesn't mention:
- The end-of-day top-level daily workflow that `publish-daily-to-dropbox.ps1` now drives.
- The memory backup + private docs backup hooks that ride the daily publish.

Low-impact doc gap. Worth a short CLAUDE.md update in a future session — not fixing tonight.

## Session 2026-04-17 (late morning) — Phases 4-7 pass + Off-at-bottom polish + private backup + user-scope Settings fix

Continuation of the morning session. Noel paused for a Toastmasters meeting, leaving me to work autonomously.

### Phases 4-7 walked through and passing
- **Phase 4:** earcon mute (Ctrl+J Shift+T) pass; connection menu rebuild already verified prior.
- **Phase 5:** focus-return context announcement pass.
- **Phase 6a:** access key announcements pass on NVDA + JAWS across Radio Selector, Settings, and spot-checked dialogs.
- **Phase 6b:** DSP menu checkbox state pass (Legacy NR, NB, ANF, meter tones — all report On/Off correctly).
- **Phase 7:** typing sounds + easter eggs pass. Two polish items surfaced during testing:

### Phase 7 polish: "Off" pinned to bottom of dropdown
- User observation: when easter-egg modes (Mechanical / DTMF) are unlocked, they appeared *below* "Off" in the Settings → Audio → Frequency Entry Sound dropdown. Preferred layout: Off always at the bottom.
- Fix in `SettingsDialog.xaml.cs` (both `PopulateTypingSoundCombo` and the save-side index mapping in `SaveSettings`). "Off" now added last; its index is computed as `3 + unlocks`, matching both directions of the read/save flow. No magic numbers remain on the save side pretending Off is fixed at index 3.

### Phase 7 polish: BOOM reset word recovery
- Noel designed the reset easter-egg word when he wrote the feature but never documented the plaintext — only AUTOPATCH and QRM ended up in `JJFlex-TODO-detailed.md`.
- Salt (`JJFlex-K5NER-73`) and hash (`3fc741118210...`) are in `CalibrationEngine.cs`. Plaintext was recoverable by brute-forcing a ham-themed wordlist — `ReverseBoomTone()` function name in the reset handler leaked the theme, and BOOM was on the first-pass candidate list.
- All three unlock words + salt + hashes + thematic design notes now documented authoritatively in `C:\Users\nrome\JJFlex-private\easter-egg-manifest.md` under a new "Unlock Reference" section. Future sessions look here, not at the sprawling TODO.
- `reference_private_docs.md` memory updated to point at the manifest as the unlock source of truth.

### Private docs NAS backup
- Paralleling the memory-backup work: new `backup-private-to-nas.ps1` at repo root, snapshots `C:\Users\nrome\JJFlex-private\` to `\\nas.macaw-jazz.ts.net\jjflex\historical\private\private-YYYYMMDD-HHMMSS.zip`.
- Hooked into `publish-daily-to-dropbox.ps1` tail alongside the memory hook. Both backups are non-fatal — if one fails, the daily publish still counts.
- Smoke-tested: 2 files (TODO-detailed + easter-egg-manifest) → 23 KB → `private-20260417-113711.zip`.
- `reference_private_docs.md` documents the backup location and cadence.

### Phase 7 discovered issue: unlock visibility gated on connection
- Noel reported that when disconnected, the Frequency Entry Sound dropdown showed only the three always-on modes (unlocks hidden). When he connected, the unlocks reappeared.
- Root cause in `NativeMenuBar.ShowSettingsDialog`: when `_window.OpenParms` was null (no radio), the reload branch was skipped and `audioConfig ??= new AudioOutputConfig();` kicked in with an empty TuningHash. The unlock handler had always been writing TuningHash to BaseConfigDir (root), but Settings wasn't reading from there when disconnected.
- **Fix:** refactor `ShowSettingsDialog` to resolve `rootConfigDir = handlers?.GetConfigDirectory?.Invoke()` (the VB-side BaseConfigDir, available regardless of connection). Three load branches now: connected loads per-radio + merges user-global from root; disconnected loads from root directly; no-handlers falls back to new config. On Settings OK, user-global fields (TuningHash + TypingSound) are always saved back to root, so root stays authoritative.
- This is a **minimum-viable fix** for Phase 7 acceptance. The broader architectural question — which fields in `AudioOutputConfig` should be user-global vs per-radio — is flagged for a later sprint. See `JJFlex-TODO-detailed.md` for the backlog capture.

### State when Noel returns

- **Phase 3-7 pass** in the matrix. Tasks #1-6 completed. Phase 8 (braille status line) task in-progress but not yet tested.
- **Fresh Debug build at 12:03** (exe + JJFlexWpf.dll). Noel should relaunch and verify two things when back:
  - Open Settings *disconnected* — Audio tab's Frequency Entry Sound dropdown should show Mechanical + DTMF options (unlocks are visible regardless of connection state).
  - Select Touch-tone (DTMF) or Mechanical keyboard, click OK, quit, relaunch (still disconnected), reopen Settings — selected mode should persist.
- **Not touched yet:** Phase 8 (braille), Phase 9 (action toolbar). Directed test steps for both have been prepped in conversation context.

### Backlog items captured (for `JJFlex-TODO-detailed.md`)
- **Earcon audibility under loud radio audio** — Don reports earcons sometimes unhearable; Noel agrees. Three-tier design: (1) raise AlertVolume ceiling above 100 for software amplification, (2) proper audio ducking when earcon fires, (3) better discoverability of already-existing separate-device routing for earcons vs radio audio.
- **User-scope vs per-radio config split** — `AudioOutputConfig` currently mixes user-scope fields (TuningHash, TypingSound, SpeechVerbosity, AlertVolume, CwNotificationsEnabled, EarconsEnabled) with per-radio fields (EarconDeviceNumber, MeterDeviceNumber). Today's minimum fix makes user-scope fields authoritative at root, but the file serialization still writes everything to both locations. Proper fix: split into `userPrefs.xml` (root) and `audioConfig.xml` (per-radio), migration on first load.

## Session 2026-04-17 (morning) — Phase 3 testing fixes + memory-backup wiring + NRL upstream report

Don't-publish commit. Testing-driven fixes landed on `sprint25/track-a`:

### Memory-backup to NAS historicals
- New script `backup-memory-to-nas.ps1` at repo root. Zips `C:\Users\nrome\.claude\projects\c--dev-JJFlex-NG\memory\` to `\\nas...\jjflex\historical\memory\memory-YYYYMMDD-HHMMSS.zip`. Memory gets its own sibling folder under `historical\`, not nested per-version (memory changes on its own cadence, not per build). Builds in local temp then copies to NAS (avoids partial files on network hiccups).
- `publish-daily-to-dropbox.ps1` now invokes the memory backup at the tail, after daily publish succeeds. Non-fatal if memory backup fails. So every "done developing" ceremony auto-seals a memory snapshot.
- Smoke-tested on first run: 38 files → 58,555 bytes → `memory-20260417-061401.zip` on NAS.
- Memory pointer added: `project_memory_backup_location.md`, indexed in MEMORY.md.

### Phase 3 testing — three testing-driven code fixes

Phase 1 + 2 already passed. Phase 3 testing surfaced three bugs:

1. **ValueFieldControl step hardcoded to 1** — `Settings → Audio` volume controls ignored the configured `Step = 5` because `OnPreviewKeyDown` hardcoded `AdjustValue(shift ? 5 : 1)`. Fix: honor `_step` (`ValueFieldControl.xaml.cs:135-145`). Up = Step, Shift+Up = 1 as fine-grain escape hatch.
2. **Surplus cold-Enter re-prompt** — pressing Enter when NOT in number-entry mode restarted number-entry with "Enter {label} value" prompt. Confusing on top of the digit-auto-enter path. Fix: removed the cold Enter case (`ValueFieldControl.xaml.cs:182-187`). Enter is now purely "confirm active entry."
3. **Legacy NR stops processing after DemodMode round-trip** — `Slice.NRLOn` flag reads back as true but firmware silently stops applying NR. Required three attempts to find a working client-side fix:
   - (A) Same-value re-send: ignored.
   - (B) Back-to-back off-then-on via queue: ignored (coalesced somewhere).
   - (C) Task.Run with 150 ms pre-delay then 500 ms mid-delay between off and on: works. Matches user manual uncheck-recheck cadence.
   - Implemented (C) in `FlexBase.cs` DemodMode propertyChanged handler (around line 2290). Fire-and-forget Task.Run with try/catch logging. Adds ~650 ms NR-off window on mode changes, acceptable given mode-change audio discontinuity.
   - RNN and newer NR providers do NOT exhibit this behavior, which is the hint that it's an older NRL-specific code path (FlexLib setter short-circuit or firmware-level coalescing).

### Upstream bug report

- Appended second bug section to `flexlib-discovery-nre-report.txt`. Structure mirrors the Discovery NRE writeup (Summary / Repro / What doesn't work / Likely location / Our workaround). No suggested fix — we don't have FlexLib source or firmware visibility to say where the coalescing lives.
- `flexlib-email-cover.txt` updated to "two bug reports" with concise summaries of each. The three quality-of-life asks (TLS knob, auto-TLS selection, unified tune event) are untouched.
- Filename `flexlib-discovery-nre-report.txt` is now mildly misleading (two bugs inside, not just Discovery) — noted for optional rename next time.

### Sprint 25 testing state

- Phase 1: done (hotkey, ding, slice clamp, status dialog)
- Phase 2: done (slice ops label, modern-mode freq nav)
- Phase 3: done (audio tab ValueFieldControls + DSP refresh on mode change, with the workaround above)
- Phase 4 onward: pending next session

Phase 10-11 (NR providers positive half) deferred: needs a >6300 radio. Noel's 8600 is boxed pending alpha or public firmware trigger (see `project_8600_unbox_firmware_trigger.md`); Justin's 8400 is a candidate once SmartLink access is confirmed (Justin is Mac-side — port forwarding is a router question, not a Mac question).

### Memory updates

- `project_8600_unbox_firmware_trigger.md` — 8600 stays boxed until new firmware drops; unbox + add firmware-upload mechanics to JJFlex in the same pass.
- `project_smartsdr_plus_tester_access.md` — Don and Justin both have paid SmartSDR Plus early access; tester pool covers subscription-gated features end-to-end.
- `project_memory_backup_location.md` — memory backup script and cadence.
- MEMORY.md index updated with all three new pointers; Testing Setup section now mentions Justin's 8400.

### What's still open

- **Earcon audibility design** (Don reports earcons sometimes un-hearable under loud radio audio) — logged in discussion as a Sprint 27-ish item. Three-tier sketch: raise AlertVolume max above 100 (software amp), proper audio ducking on earcon fire, better discoverability of the already-existing separate-device routing. NOT captured in JJFlex-TODO yet (deferred from this session).
- **Phase 4 onwards** — connection menu rebuild, focus-return context, access key announcements, menu checkbox state, easter eggs + typing sounds, braille status line, action toolbar, NR provider positive half (needs >6300 radio).
- **NRL mode-reapply bug report** — ready to send alongside the Discovery NRE writeup when Noel sends the email.

## Session 2026-04-16 (evening) — publish-daily rewrite + 4.1.16.33 daily published

End-of-dev-day seal. Two commits on `sprint25/track-a`:

1. **`cc870072` — `publish-daily-to-dropbox.ps1` made intelligent, always debug.** Old script was stuck in release-tier drift: it scanned `historical\<ver>\installers\` for `Setup JJFlex_*.exe` and renamed to `-daily.exe`. Memory (`feedback_daily_is_debug.md`) already said daily = debug, but the script hadn't been updated. Tonight's rewrite:
   - Computes expected version from HEAD: `base + (git rev-list --count HEAD + offset)`.
   - Looks for matching debug zip at `NAS\historical\<ver>\x64-debug\JJFlex_<ver>_x64_debug_*.zip`.
   - Match found → pure copy to Dropbox top level as `JJFlex_<ver>_x64_daily.zip` + `NOTES-daily.txt`.
   - No match + clean tree → auto-invoke `build-debug.bat`, re-scan, then copy.
   - No match + dirty tree → refuse and **list** the dirty files so the blocker is visible.
   - Purges prior daily zip/NOTES plus any stray `Setup JJFlex_*-daily.exe` left by the old release-oriented version (swept one tonight — `Setup JJFlex_4.1.16.1_x64-daily.exe` from 4/14).
   - Opt-in escape hatch: `-AutoCommit -CommitMessage "<msg>"`. Both flags required — we don't auto-generate commit messages. Stages `git add -A`, commits with the supplied message, then proceeds. Only for narrow "I know exactly what's dirty" cases.
   - `-NoBuild` skips the auto-build step for older-zip promotions.

2. **(commit above was the only code change tonight.)** The matching BUG-058 root-cause fix `a141d043` and the OpenParms/Callouts refactor TODO capture `3297317c` were the backlog that made `4.1.16.33` worth shipping as tonight's daily.

**Build + publish:** `publish-daily-to-dropbox.ps1` (no args) detected clean tree after the commit, expected `4.1.16.33`, found no matching NAS build, invoked `build-debug.bat`, cleanly built (55 s, 0 errors), archived to NAS `historical\4.1.16.33\x64-debug\`, then promoted to Dropbox top level. First real end-to-end exercise of the new flow — every branch of the logic ran clean on the first try.

**Dropbox top level after seal** (exactly what should be there):
- `JJFlex_4.1.16.33_x64_daily.zip` (21:32)
- `NOTES-daily.txt` (21:32)
- Old 4.1.15.1 stable installers (untouched)
- `CHANGELOG.md` (untouched)

**Minor drift noted for a future session:** `CLAUDE.md`'s "Nightly Debug Builds" section documents the `debug\` subfolder publish (via `build-debug.bat --publish`) but doesn't mention the end-of-day top-level daily workflow that `publish-daily-to-dropbox.ps1` now drives. Not fixing tonight — low-impact doc gap, worth a small CLAUDE.md update next session.

## Session 2026-04-16 (morning) — SWR-on-manual-carrier fix + build script gotcha

Don reported the SWR-after-tune feature from f08a1d52 wasn't speaking on his side. He uses Ctrl+Shift+T to key the carrier; an external rooftop manual tuner senses RF and matches; he releases Ctrl+Shift+T. He expected "SWR X.X to 1" — got silence.

Two commits landed on `sprint25/track-a`:

1. **`5582596c` — Fix SWR-after-tune silence on manual carrier (Ctrl+Shift+T).** Root cause: `MainWindow.ToggleTuneCarrier()` writes `RigControl.TxTune` directly. FlexBase's `TXTune` propertyChanged handler (`Radios/FlexBase.cs:2254`) only raises `FlexAntTuneStartStop` on the **rising** edge — the falling edge raises nothing. So the f08a1d52 announce path (which lives in `FlexAntTuneStartStopHandler`) never fired for manual carrier. Auto-ATU works because its OK event comes from `ATUTuneStatus` propertyChanged, a different code path. Fix: in `ToggleTuneCarrier()`'s tune-off branch (line 2141), call `AnnounceSettledSwrAfterTune(isFailure: false)` directly. Reuses the existing helper (settings gate, 200 ms settle, "SWR X.X to 1" wording). Covers both the Ctrl+Shift+T hotkey and the on-screen Tune toggle button (both route through `ToggleTuneCarrier`). Auto-ATU path unchanged.

2. **`0ad30b33` — `build-debug.bat`: use full path to Windows `find.exe`.** Yesterday's session note already flagged this as a known issue; this session it was actually blocking publish, so it had to be fixed. The working-tree-clean check at line 82 used bare `find /c /v ""`. When `cmd.exe` is launched from Git Bash, cmd inherits MSYS's PATH where GNU find shadows Windows `find.exe`. GNU find then reads `/c` as the directory to search and `/v ""` as junk options — and the script silently recurses through the entire C: drive (Recycle Bin permission errors were the giveaway), never reaching the `dotnet build` line. No error output, looks like a hung compile. Wasted 20+ minutes of confusion before the tail of `cat`'d output finally showed the GNU-find error pattern. Fix: pin the call to `%SystemRoot%\System32\find.exe` so PATH order can't substitute the wrong binary. Single defensive change, costs nothing.

**Build + publish:** `build-debug.bat --publish` shipped **`4.1.16.24`** to NAS `historical\4.1.16.24\x64-debug\` (zip + NOTES + exe + pdb, timestamped 2026-04-16 11:25) AND Dropbox `debug\` for Don to grab. Clean build, 0 errors. NOTES auto-generated from git log (no `debug-notes.txt` at repo root for this build).

### Don's morning crash report → BUG-058 + BUG-054 fixes (commit `02a723c0`)

Don dropped `JJFlexError-20260416-072117.zip` (560 MB minidump + 1.7 KB context txt) in his Dropbox folder. He flagged it as "one and done." Inspection: `Terminating: False` — UI thread NRE that the app caught and survived. Stack pointed at `globals.vb:WriteFreq` line 403, called from a leader-key lambda at line 597, dispatched from `KeyCommands.cs:1869` — i.e. the Ctrl+J → Ctrl+F (Enter Frequency) flow. Two bugs co-located on that path got fixed in one commit:

- **BUG-058 (NEW from Don's crash)** — `RigControl.Callouts.FormatFreq` is a delegate field on per-radio `OpenParms` (`AllRadios.cs:2466`), wired by `FormatFreq = p.FormatFreq` at `AllRadios.cs:2566`. If the leader command fires during the connect window before that wire-up, the delegate is null and Invoke throws NRE that surfaces at the call site. Existing code at `MainWindow.xaml.cs:1319` and `:2485` already guards the same field with `OpenParms?.FormatFreq == null`; `WriteFreq` was missed. Fix: null-guard `Callouts?.FormatFreq` and `RigControl` itself before invoking.
- **BUG-054 (logged 2026-04-15, fixed today)** — license sub-band boundary announcement was deferred to the next tune step after a Ctrl+F frequency jump. Root cause: lambda was calling `CheckBandBoundary(CULng(RigControl.VirtualRXFrequency))` after `WriteFreq(input)` — but `VirtualRXFrequency` reads through to the slice and lags behind the FlexLib round-trip, so the boundary check saw the OLD freq. Fix: `WriteFreq` now returns the parsed Hz it already had locally; lambda passes that authoritative value to `CheckBandBoundary`. Arrow-key tuning unaffected (it already passes its own `newFreq`).

**Build:** `build-debug.bat` (no `--publish`) archived **`4.1.16.26`** to NAS `historical\4.1.16.26\x64-debug\` (zip + NOTES + exe + pdb, timestamped 2026-04-16 11:36). Dropbox intentionally untouched per Noel's directive — Don still on 4.1.16.24 for this morning's SWR-fix testing.

### Don hit BUG-058 twice more — not a connect race → **published 4.1.16.28**

While Noel was off-keyboard, Don dropped two more crash zips in his Dropbox folder: `JJFlexError-20260416-124604.zip` (12:46:04Z) and `JJFlexError-20260416-124920.zip` (12:49:20Z). Both identical to the morning crash — NRE in `globals.vb:WriteFreq:403`, same stack, same leader Ctrl+F trigger.

**Important finding:** three crashes across the day (07:21, 12:46, 12:49) disproves my initial "connect-window race" theory for why `Callouts.FormatFreq` was null. If it were only unwired during connect, Don would see it once per session at most. Three hits (two within 3 minutes of each other, 5 hours after the morning crash) means **the delegate is null during normal operation**, not just during the connect handshake. The defensive guard in commit `02a723c0` still makes the crash benign (app speaks/plays nothing for the FormatFreq path and returns the parsed Hz), so Don's session keeps running. But the *root cause* — why `Callouts.FormatFreq` ends up null in a running, connected session — is a separate investigation.

Likely candidates for next session: (a) `Callouts = p` at `AllRadios.cs:2565` vs `Callouts = new OpenParms()` at `:2281` — are both constructors getting the delegate wired? (b) does something replace `Callouts` mid-session (disconnect/reconnect, client-switch, MultiFlex slot change)? (c) is `OpenParms` being deep-copied somewhere and the delegate not being re-pointed?

**Publish:** `build-debug.bat --publish` shipped **`4.1.16.28`** to both NAS `historical\4.1.16.28\x64-debug\` and Dropbox `debug\` (replacing 4.1.16.24; purge-and-push). Y landed at 28 not 27 because two doc commits (`0dad60f0` Agent.md + `05817bcf` FlexLib email cover) ticked the count between builds. Functionally identical to 4.1.16.26 — same code fixes, just intervening doc commits.

### What's still open for next session

- **Don's verification of 4.1.16.24** — manual-tune Ctrl+Shift+T should now announce SWR ~200 ms after tune-off. Setting checkbox in Settings → Notifications → Tune Feedback should silence it when off. Auto-ATU path should be unchanged.
- **Promote 4.1.16.26 to Dropbox when ready** — copy from NAS or rebuild with `--publish`. Ships the BUG-058 + BUG-054 fixes. Likely will fold into tonight's daily ceremony.
- BUG-056 (speech-off silences navigation) — design sketched for Sprint 27 Track F, still open.
- Sprint 25 testing matrix completion, Sprint 25 → main merge, Flex upstream bug report still pending.

## Session 2026-04-15 (evening) — BUG-057 queue + SWR-after-tune + WIP commits

Picked up from `session-next.md` brief. Six commits on `sprint25/track-a`, HEAD advanced from `5e030221` through to the build-publish commit. Plan in order:

1. **`9eb5017f` — Build pipeline + version-attr modernization.** Committed the other agent's in-flight work: `build-debug.bat` / `build-installers.bat` using `NAS_HISTORICAL` layout; new publish scripts (`publish-to-nas.ps1`, `publish-daily-to-dropbox.ps1`, `backfill-historical-debug.ps1`, `migrate-nas-to-historical.ps1`); `JJFlexRadio.vbproj` now has `<GenerateAssemblyInfo>true</GenerateAssemblyInfo>` with Title/Description/etc. opted out so version attrs flow from `<Version>` and `-p:Version=` override; duplicate version attrs removed from `My Project\AssemblyInfo.vb`; `install.bat` reads `FileVersion` (clean 4-part) instead of `ProductVersion` (source-link `+hash` suffix was polluting installer filenames); `install.nsi` `$PROGRAMFILES64` + x64 path; `deleteList.txt` bumped nvda/SAAPI 32→64 and dropped `dolapi32.dll`; `CLAUDE.md` docs of new nightly flow.
2. **`835cc7a4` — Sprint 26/27 planning docs** (hole-punch-lifeline-ragchew vision update + sprint26-ragchew-keepalive-kerchunk + sprint27-barefoot-openport-hotel).
3. **`19df517a` — Fix BUG-057 (CW prosign cancellation race) via FIFO queue.**
   - `EarconCwOutput`: single-consumer `Channel<QueuedSequence>`. `PlayElementsAsync` now enqueues and returns a Task that resolves when *its* sequence finishes. Consumer loop dequeues, submits to the alert mixer, awaits `totalMs + 50` tail, then dequeues the next. Rapid events (AS → BT → mode-Morse → SK) play in arrival order, nothing gets clobbered by the ~50 ms mixer-buffer window.
   - `Cancel()` retained for shutdown-style interrupts — disposes in-flight handle and drains pending. Consumer loop keeps running (later Play calls still enqueue). `Dispose()` is the terminal shutdown.
   - `MorseNotifier`: dropped the `Cancel()` calls at the top of `PlayCharacter` and `PlayString`; dropped the `_cts` field and `IsPlaying` property (neither used externally). Caller's `CancellationToken` passes straight through.
   - Same primitive is the foundation for future on-air CW message send, iambic keyer, bug, straight key, and code-practice-tutor (one primitive, N downstream features).
4. **`f08a1d52` — SWR-after-tune announcement (Don's HIGH priority ask).** `MainWindow.FlexAntTuneStartStopHandler` now defers the SWR speak 200 ms post-transition and reads the fresher `RigControl.SWRValue` (not the event-time snapshot). Wording changed from `SWR 1.3` to `SWR 1.3 to 1` (ratio form). Gated by new `AudioOutputConfig.AnnounceSwrAfterTune` (default true). Checkbox in Settings → Notifications tab under new "Tune Feedback" section.
5. **`f2ee06d0` — CW design doc additions.** Noel raised: extend the on-air CW section beyond iambic to include **bug** (auto-dit paddle + manual dah lever) and **straight key** (one input, Mark for as long as held), covering haptic / gamepad / mobile / HID inputs. Added "Sending grade" section under practice mode — element duration vs PARIS, inter-element spacing, weighting consistency, rhythm variance, per-style grading. Scope stays Sprint 28+ (engine is ready; input adapters + grading scoring are the work).
6. **`c013bf7e` — `.gitignore /debug2/`** (ad-hoc scratch folder was tripping build-debug.bat's working-tree-clean check).

**Build + publish:** `build-debug.bat --publish --no-commit` shipped **`4.1.16.21`** to NAS `historical\4.1.16.21\x64-debug\` (zip + NOTES + exe + pdb, timestamped at 2026-04-15 20:23) AND Dropbox `debug\` (prior `JJFlex_*_debug*.zip` and `NOTES-*-debug*.txt` purged first). Clean build, 0 errors, 1396 warnings (all pre-existing). `--no-commit` was used because `build-debug.bat`'s working-tree-clean check at line 82 uses `git status --porcelain | find /c /v ""` which gets resolved to MSYS Unix `find` (recurses C:\ with permission-denied spam) when the .bat is invoked from a bash-launched cmd.exe. Tree WAS clean before publish (verified via `git status --short` — only `/debug2/` gitignored). Worth fixing build-debug.bat's clean check to not rely on `find /c /v ""` in a future pass.

### What's still open for next session

- **Ear-check 4.1.16.<N> CW on a real connect sequence** — BUG-057 should make BT (connect) + mode-change Morse + SK (app close) all fire audibly now. Disconnect + reconnect should also fire BT again. Speech-off + CW-on is the full CW-assisted experience to confirm.
- **SWR-after-tune UX check** — Ctrl+Shift+T manual tune and ATU auto-tune should each announce "SWR X.X to 1" 200 ms after tuner-off. Test with tuner toggled off via the Settings checkbox (should go silent).
- **Remainder of `docs/planning/agile/sprint25-test-matrix.md`.**
- **BUG-054** (Ctrl+F license sub-band boundary announcement lag) — still logged, small fix.
- **BUG-056** (speech-off silences navigation) — design sketched for Sprint 27 Track F.
- **Sprint 25 merge to `main`** — once testing is fully green.
- **Flex upstream bug report** — `flexlib-discovery-nre-report.txt` ready; Noel to send.

## Session 2026-04-15 — testing, fixes, ship pipeline, design docs

Large session. Everything below landed on `sprint25/track-a` and is pushed to `origin`. Head: `bf2d245c`. Current debug build: **4.1.16.10** (commit `02bc948f`).

### Connection path — diagnosed and unblocked (WAS broken end-of-last-session)

- **Don's UPnP broken** on new UniFi router (`upnp_supported=0` in the DIAG trace we added to `WanServer.ParseRadioListMessage`). Switched to manual port forwarding.
- **FlexRadio internal port reality check:** radio's TLS is fixed-port internal **4994 TCP** + **4993 UDP**. `wan set public_tls_port=X` advertises the external port, the router forwards X→internal 4994/4993. **Never forward external→internal port 4992** — that's the LAN-only plaintext command port, dangerous to expose. Documented in CLAUDE.md's Release section (already there) and Network tab NOTES.
- **FlexLib `Discovery.Receive` NRE race** (pre-existing FlexLib bug, years old) — patched locally. Wrote up `flexlib-discovery-nre-report.txt` at repo root as a bug report for Flex upstream (Noel to send).
- **WAN antenna-list wait raised 5s → 20s** — matches other WAN-aware timeouts in `FlexBase.Start()`. Connection no longer fails with "no RX antenna" on slow SmartLink paths.
- **Noel end-to-end confirmed connect + audio + tuning + mode change + NR toggles over remote.**

### Sprint 25 testing results (new this session)

- **PC Neural NR**: PASS — toggles cleanly, audible noise floor drop, no crackle under rapid toggle stress.
- **PC NR mode auto-disable/re-enable** (SSB → CW → SSB while on): PASS — by-design behavior, confirmed.
- **Arrow-key tuning, Alt+C mode cycle, Ctrl+F freq entry, volume adjust, Legacy NR, mode change with NR on**: PASS x 6 remotely.
- **Waterfall tab-in → Shift+Tab out frequency drift** (200 kHz–1 MHz jumps): FIXED (see below).
- **CW prosign sound quality** (dits weak, dahs short): FIXED (see below).
- **Ctrl+F license sub-band boundary announcement lag**: LOGGED as BUG-054 — arrow-key tuning announces correctly, Ctrl+F Enter does not until next tune step. Fix is small (centralize the boundary check in a set-freq helper).

### Fixes shipped this session

- **Network tab in Settings** (`c40433a3`, earlier in the day) — "Port (TCP and UDP)" field + "Use different TCP and UDP ports (advanced)" checkbox + Apply button. Calls `FlexBase.SetSmartLinkPortForwarding` which wraps `Radio.WanSetForwardedPorts`.
- **Show panadapter toggle** (`c40433a3`) — Settings → Notifications → Display section. Hides the waterfall entirely (Visibility.Collapsed, tab-order removal, braille push suppressed).
- **Waterfall focus-transition tuning bug** (`e0e111b0`) — Tab-in + Shift+Tab out no longer spuriously tunes. Two-part fix: (a) `_panNavLastCursorPos` baseline seeded on `GotFocus`, tick only tunes if cursor actually moved; (b) pan-display callback skips `SelectionStart = pos` while the control has keyboard focus (caller owns the caret).
- **Discovery.Receive NRE fix** (`9410f7dc`) — race fix in vendor FlexLib `Discovery.cs`. Documented in MIGRATION.md for reapply on FlexLib upgrade.
- **RX antenna wait 5 → 20 s** (`553253ad`) — so WAN connects don't false-fail on slow antenna-list round-trip.
- **CW prosign engine rewrite** (`02bc948f`) — root cause was `FadeInOutSampleProvider` misuse that left almost no sustain in each tone. Replaced with:
  - `CwToneSampleProvider` — sine + raised-cosine envelope (ARRL-standard), sample-accurate timing.
  - `ICwNotificationOutput` refactored to element-batch API (was element-by-element, caused Task.Delay jitter).
  - `EarconCwOutput` composes marks + silences into one `ConcatenatingSampleProvider`, submits via `EarconPlayer.SubmitCwSequence`.
  - `MorseNotifier` builds `List<CwElement>`, dispatches.
  - External API (`PlayCwAS/BT/SK/Mode` delegates) unchanged — callers unaffected.

### Build + ship pipeline landed this session

- **`build-debug.bat`** (`10f0f01b` + `ca327e7f` fixes) — builds Debug x64 with Y injected, zips, NAS archive always, Dropbox only on `--publish`. Noel has in-flight further refactor to `historical\<ver>\x64-debug\` layout (`NAS_HISTORICAL` variable) — my `scripts/build-debug-notes.ps1` helper (`bf2d245c`) is ready to wire into that once Noel commits his changes.
- **4.1.16.8 shipped to Dropbox** for Don's test cycle (`c40433a3` contents).
- **4.1.16.10 shipped to NAS** at new historical layout (`\\nas.macaw-jazz.ts.net\jjflex\historical\4.1.16.10\x64-debug\`) — zip + NOTES + exe + pdb all present. **NOT yet published to Dropbox** — awaiting Noel's explicit go (per `feedback_dropbox_publish_is_explicit.md`).

### Design docs written this session

- **`docs/planning/design/cw-keying-design.md`** — full CW audio engine spec. PARIS timing, raised-cosine envelope math, three future-feature sections: on-air CW via SSB+tone (confirmed CW mode rejects audio input), iambic keyer, code-practice tutor. References amateur-radio standards (ARRL Handbook, QRP Labs RC1).
- **`docs/planning/design/session-latency.md`** — per-session RTT + jitter probe. One measurement, five consumers (CW PTT tail, multi-radio mixer, session health, status UI, auto-quality). Lands on `IWanSessionOwner.Latency` in Sprint 26 Phase 1.

### Verbosity testing observations (BUG-056)

- **Speech "off" silences navigation feedback along with status events** — breaks app usability for operators who want CW-assisted + braille mode.
- **"Speech off" doesn't actually silence initial connect speech** — dial is incoherent.
- **Fix path designed**: categorized speech channels (Status / Navigation / Data readout / Hints), three predefined profiles + Custom. Not implemented this session.
- **Sprint placement**: proposed as Sprint 27 Track F (parallel with Tiers 1+2+NetworkTest — new messages get categorized at birth, minimizing retro-tag work). Could punt to Sprint 27.5 / 29 if Sprint 27 tightens.

### Memory entries added this session

- `feedback_numeric_identifiers.md` — prefer monotonic integers over hex hashes in user-facing contexts (Eloquence speaks integers cleanly; hex forces phonetic spellout).
- `feedback_dont_duplicate_platform_warnings.md` — stay in our lane (radio + user interaction); don't nag about UPnP/antivirus/updates/disk.
- `feedback_dropbox_publish_is_explicit.md` — every debug build → NAS auto; Dropbox only on explicit "publish" / "ship to Don" / end-of-day.

### Priority / next-session queue

1. **SWR-after-tune announcement** (Don's ask) — HIGH PRIORITY, bumped in TODO Near-term. Small bounded scope. Probably first thing to build next session.
2. **Verify 4.1.16.10 CW sounds right** by ear. Dropbox publish once confirmed.
3. **Speech verbosity category redesign** — plan for Sprint 27 Track F or its own focused sprint.
4. **Noel's NAS history refactor** — `build-debug.bat` layout + `backfill-historical-debug.ps1` + `migrate-nas-to-historical.ps1` — all in-flight, uncommitted.
5. **Flex upstream bug report** — `flexlib-discovery-nre-report.txt` ready to send.
6. **Sprint 25 merge to main** — once basic testing is fully green.



### Phase 20: RX Audio Pipeline — COMPLETE
Wired RNNoise and spectral subtraction into the live RX audio path:
- Architecture: Opus decode → gain → PostDecodeProcessor delegate → PortAudio queue
- RxAudioPipeline class (JJFlexWpf) orchestrates chain: spectral sub → RNNoise
- Providers got ProcessInPlace() methods + standalone constructors for push-based pipeline
- JJAudioStream.PostDecodeProcessor delegate bridges JJPortaudio ↔ JJFlexWpf (no circular deps)
- FlexBase.AudioPostProcessor forwards to active stream, handles set-before and set-after audio start
- ScreenFieldsPanel creates pipeline on connect, disposes on detach, feeds mode changes
- PC-side NR works on ALL radios (6000/8000/Aurora) — processing runs on PC, not radio hardware
- UI: "PC Neural NR" and "PC Spectral NR" toggles in DSP section
- Hotkeys: Ctrl+J, Shift+R (PC RNNoise), Ctrl+J, Shift+S (PC Spectral NR)
- Foundational for waterfall FFT tap, recording tap, DSP abstraction layer

**Sprint 25 plan:** `docs/planning/barefoot-qrp-ragchew.md`
**Test matrix:** `docs/planning/agile/sprint25-test-matrix.md`

### Completed Phases (original plan)
- Phase 1: Quick fixes (hotkey conflict, ding tone, slice clamp, status dialog)
- Phase 2: Dynamic slice ops label, modern mode freq navigation
- Phase 3: Sliders to ValueFieldControl, ModeChanged event
- Phase 4: Earcon mute toggle, connection state menu rebuild
- Phase 5: Focus-return context announcement
- Phase 6a: Access key announcements (138 buttons, 37 dialogs)
- Phase 6b: Menu checkbox On/Off state announcements
- Phase 7: Easter egg unlock system, typing sounds, DTMF synthesis
- Phase 8: Braille display status line Phase 1
- Phase 9: Action toolbar (Ctrl+Tab)
- Phase 10: RNNoise ISampleProvider (not wired to audio yet)
- Phase 11: Spectral subtraction ISampleProvider (not wired to audio yet)
- Phase 12: Version bump to 4.1.16, library bumps, changelog started

### Additional Work (beyond original plan)
- SmartLink multi-account: per-account WebView2 cookie jars for session isolation
- Switch Account button on RigSelector, Set Default in Manage SmartLink
- FlexLib upgraded to v4.1.5.39794 (8000-series/Aurora compatibility)
- NR gating corrected: NRF/NRS/RNN all 8000/Aurora only, NRF exposed
- CalibrationEngine obfuscation: pre-computed hashes, no plaintext unlock words
- WebView2 retry on folder lock, connection port tracing

### Interactive Fixes (all complete)
- Status Dialog: pauses refresh when focused, deferred first-item focus
- WebView2 auth: moved to UI thread, no-radios dialog, deadlock fix
- WebView2 folder lock: reverted to shared folder (per-account caused E_ABORT)
- Set Default speech: 200ms delay survives focus-return interruption
- Typing sounds: added to Ctrl+F dialog, per-digit pitch beeps
- Band boundary checks on Ctrl+F and quick-type
- Slice boundaries: Space wraps, Up/Down clamps with speech including slice letter
- Modern tuning: F2 focus, letter filtering, frequency speech
- Connection retry: lightweight RetryConnect, revert early abort to 5s
- Live title bar status: Insert+T reads slice/freq/mode
- Mechanical keyboard sound gain boost (4x→8x)

### Foundational Features/Fixes
**DONE (untested — need directed testing session):**
- Phase 13: RigSelector "Press Remote" label fix + "(Default)" indicator in Manage SmartLink
- Phase 14: Expanded typing sounds — Single tone, Random tones, Musical notes (always available)
- Phase 15: CW prosign notifications (AS/BT/SK) + Verbosity & Notifications tab in Settings
  - ICwNotificationOutput abstraction for future haptics/vibration
  - MorseNotifier engine with configurable sidetone/WPM
  - Wired: AS on slow connection, BT on connect, SK on app close, CW mode announce when speech off
- Phase 16: Editable filter presets dialog (Settings → Tuning → Edit Filter Presets)
- Phase 17: Editable tuning step presets dialog (Settings → Tuning → Edit Tuning Steps)
- Phase 18: Braille status line display-size-aware formatting (20/32/40/80 cell profiles)
- Phase 19: MultiFlex management — client list dialog, connect/disconnect earcons + speech, kick clients
- Phase 20: RX audio pipeline — RNNoise + spectral subtraction wired into live Opus decode path, PC-side NR for all radios
- Phase 21: Trace cleanup — removed SmartLink dialog debug traces, connection traces are properly gated

**REMAINING:**
- Phase 22: Changelog finalization — after all testing complete

### Testing Results (so far)
- Earcon mute: PASS
- Menu checkbox On/Off: PASS
- Focus-return context: PASS
- Slice clamping: PASS
- Slice Operations label: PASS
- Modern mode freq skip: PASS
- Action toolbar: PASS
- Ding tone on freq entry: PASS
- Hotkey conflict fixed: PASS
- Access keys: PASS
- SmartLink multi-account (Don): PASS
- SmartLink multi-account (Justin): Auth works, radio connection fails (network/NAT issue, not our code)

### Cleanup
- Delete `FlexLib_API_v4.1.5.39794/` folder (already integrated into FlexLib_API, untracked)

## End-of-day seal — 2026-05-02

**Theme:** Foundation day. Heavy on planning, design review, and investigation; light on JJFlex-NG repo code change. Substantial activity across parallel surfaces (memory store, blind-hams worktree, Andre's server, GitHub Actions, multi-radio worktree).

### Major outcomes

1. **Inbox/outbox protocol refactored** to `for-noel/` and `for-claude/` (folder names answer "who acts next?"). Priority subfolder convention added. Saved as `feedback_batch_big_questions_to_for_noel.md`.

2. **Blind hams + solar autonomous WSL agent run completed.** 5 deliverables produced (inventory, categorization, migration-plan, questions-for-noel, risks). Major reframe: Andre's box is JUST a data broker (5 files), Jekyll site is on Netlify. Drift investigation followed: Andre is AHEAD of WSL by 4 commits (WSL is the stale clone). Migration plan addendum captures revised three-tier architecture (R2 + rarbox + roarbox) with warm-spare DNS failover. Q11 rewrite ships as the structural fix for the 502 + tmpfile leak.

3. **5 priority design pulls processed** in priority batch:
   - Chained updater pattern (ACK + second-instance candidates: drivers/NVDA add-ons/brailleElement)
   - JJ Radio folding (ACK + concrete user-need surfaced: read/change radio menus + save favorites — first-class feature inheriting from JJ Radio)
   - Tuning unity (ACK + Don's external-speakers accessibility constraint captured)
   - RIT/XIT scale-adjust (ACK + formalize-now decision: extract `StickyAnnouncedMode` helper)
   - brailleElement v1 (ACK + license-inherit + implementation milestone: "sample line + cursor routing test")

4. **R4 trace investigation pivoted.** SyncDrain confirmed Outcome B (zero packets externally). Source diff between FlexLib 4.0.1 and 4.2.18 Discovery.cs showed BYTE-IDENTICAL socket setup. **The bug is NOT in Discovery.cs.** Investigation pivots to API.cs / HAAPI.cs / new files in 4.2.18. New strategic concern memo added: `project_firmware_install_dependency_strategy.md` (rollback vs block vs force-firmware-update; conditional on R4 outcome).

5. **502 root cause located.** Publisher's non-atomic file write leaves brief windows where `next_nets.json` is missing/partial; Apache returns 404, Netlify proxy returns 502 to dev-branch users. Q11 rewrite (Python with `os.replace()`) eliminates the window structurally. Currently NOT reproducing (publisher healthy as of investigation time).

6. **Version cascade swept.** 4.1.17 → 4.2.0 across 10 memory files; foundation_phase.md restated; Customize Home repositioned to 4.2.1; Waterfall to 4.2.2+; release-process examples in MEMORY.md updated.

7. **GitHub Actions re-enabled.** Both `CQ Blind Hams Auto-Post` and `Bump Able Player` were disabled-by-inactivity; re-enabled via gh CLI per Tier 2 standing auth.

8. **Build-now-ship-later philosophy saved as memory.** When Noel says "not in [release]," treat as ship-deferral, NOT build-deferral. 5 engineering tracks (`track/multi-radio-foundation`, `track/tuning-unity`, `track/rit-xit-adjust`, `tools/brailleElement` v1, `track/stuck-modal-escape`) all ACK'd for parallel build, ready to spawn when Noel picks first.

9. **Workflow guidance saved:**
   - `feedback_no_human_time_estimates.md` — quote LOC, not human-coder time estimates
   - `feedback_github_authorization_scope.md` — Tier 2 active for nromey/bh-network
   - `feedback_batch_big_questions_to_for_noel.md` — protocol for queueing big questions vs chat-quick

10. **Hamlib spike + multi-radio existing research surfaced.** ~12 design files in `C:\dev\jjflex-multi-radio\docs\research\` reframe tomorrow's multi-radio reading from "design from scratch" to "synthesize existing work."

### Setup for tomorrow

Priority/ folder in for-noel queues morning reading in this order:
1. `2026-05-02-concert-night-autonomous-results.md` — context for everything
2. `2026-05-02-multi-radio-existing-research-index.md` — reframes multi-radio reading
3. `2026-05-02-multi-radio-braille-read-pack.md` — strategic read pack
4. `2026-05-02-hamlib-integration-spike-FROM-WORKTREE.md` — Hamlib design

After morning reading: pick first engineering track to spawn (5 are ACK'd waiting). Strong candidates for fast wins: API.cs/HAAPI.cs source diff (next R4 step), stuck-modal escape implementation, brailleElement v1 prototype.

### Rigmeter note

Skipped per docs-only-day rule. Today's rigmeter shows 0 commits in the JJFlex-NG repo (everything still uncommitted). The substantive change happened in `docs/planning/` and the memory store, plus reading + investigation work that doesn't surface as code metrics.

## End-of-day seal — 2026-05-05

**Theme:** Surgery day yield exceeded expectations. R5 trace analyzed and falsified MMCSS, R6 discovery cascade implemented + assembled + shipped to Don, 4.2.0 release execution plan processed end-to-end, Phase 0 runbook extracted, two new memory entries captured. Despite morning surgery (8:30 AM Central, salivary duct procedure with extra-cautious anesthesia handling for osteopetrosis), the evening produced a full diagnostic-round-plus-architectural-pivot deliverable.

### Major outcomes

1. **R5 trace from Don analyzed; MMCSS exonerated.** R5 redirected `MmcssPipelineScheduler.Instance` to `TaskScheduler.Default` (eliminating the 4 MMCSS Pro Audio threads). Three full discovery retry cycles all silent — SelfTest probes received fine, SyncDrain captured 0 packets, async loop captured 0. The 85% suspect drops to 0%. Investigation memory updated to reflect Outcome B (every named source-level FlexLib 4.2.18 candidate falsified). Resume-path now points at packet-capture / SmartSDR-ILSpy as the only remaining external-evidence routes if root-cause investigation ever resumes. Build-marker hygiene gap noted (R5 binary printed "R4 active" because the Discovery.cs marker line wasn't bumped); fixed for R6 — marker now self-identifies as "R6 active (chain+MMCSS-bypass)".

2. **Discovery-fallback-chain track completed.** Parallel CLI session ran the full TRACK-INSTRUCTIONS scope: FlexLib vendor patch (`Radio.CreateFromIp` + `Radio.CreateFromIpWan` factories, 53 LOC); Phase 1 + 1.5 (cached LAN/WAN rungs + `TryAutoConnect` integration, ~300 LOC); Phase 1.6 (wpfSelectorProc integration with belt-and-suspenders dedupe, 109 LOC). Three commits on `track/discovery-fallback-chain`. Build clean Debug x64 in worktree before merge. Steering directed via dated `ORCHESTRATOR-DIRECTION-2026-05-05.md` file in worktree root (new pattern — durable handoff vs ephemeral prompt-paste).

3. **R6 build assembled and shipped to Don.** `track/discovery-fallback-chain` merged into `track/flexlib-42` (no conflicts, 850 lines, 8 files). Combined with R5 MMCSS patch already on flexlib-42. Discovery.cs marker bumped R4 → R6. Clean build Debug x64 from flexlib-42 worktree, exe timestamp 21:54:23, FileVersion 4.1.16.0, 0 errors / 1467 warnings (all known). Zip + NOTES at `C:\Users\nrome\Dropbox\JJFlexRadio\don\` (overwriting R5). Historical archive at `docs/planning/active/don-flexlib-4218-discovery/JJFlex_4218-discovery-diagnostic-R6_x64_debug.zip`. NOTES written in ham-operator language (no async/IOCP jargon), explains the chain as "remembers your radio's IP from the last time it connected" + asks for trace either way.

4. **for-claude/2026-05-04-42-release-execution-plan-pull.md processed end-to-end.** All 5 questions answered: Q1 Phase 2 (crash reporter) before Phase 1 (updater); Q2 ship updater unsigned to testers, gate public release on Microsoft Trusted Signing cert; Q3 FastAPI receiver + bundle-flow design with future Claude-as-triage-agent built in; Q4 just-in-time drafts of nginx/workflow/receiver code, plus interest in "Claude operates rarbox directly" execution model; Q5 we have R5 info → discovery cascade dissolves the firmware-install-dependency concern. Phase 0 runbook extracted to `docs/planning/active/phase-0-runbook.md` as standalone executable doc.

5. **Two new memory entries captured.** `project_crash_triage_bundle_flow.md` — bundle-flow design pattern from Q3 second note; `project_claude_as_rarbox_operator.md` — execution-model option from Q4 second note (Claude SSHes via Tailscale, executes runbook sections, Noel verifies). MEMORY.md index updated. `project_firmware_install_dependency_strategy.md` rewritten to reflect DECIDED state (chain dissolves dependency).

6. **Track cleanup partial.** `track/discovery-fallback-chain` worktree could not be force-removed tonight because the parallel CLI session that built R6 still has the directory locked. Logged to research-queue.md as "awaiting Noel input — close that CLI session and ping Claude." Branch deletion deferred until worktree is removable.

### Cross-surface activity

- **Main repo (`C:\dev\JJFlex-NG`)** — research-queue.md updates, Agent.md seal, phase-0-runbook.md created, R6 zip archive, for-claude file deleted.
- **flexlib-42 worktree (`C:\dev\jjflex-flexlib-42`)** — merge commit + R6 build artifacts. Discovery.cs marker bump uncommitted (matches established diagnostic-instrumentation-uncommitted pattern).
- **discovery-chain worktree (`C:\dev\jjflex-discovery-chain`)** — three new commits (vendor patch + Phase 1 + 1.5 + 1.6), pending cleanup.
- **Memory store (`C:\Users\nrome\.claude\projects\C--dev-JJFlex-NG\memory\`)** — 4 files modified/created (firmware-install-dependency rewritten, two new entries, MEMORY.md index updated, project_flexlib_4218_discovery_investigation updated).
- **Don's Dropbox folder** — R6 zip + NOTES replace R5.
- **Historical archive (`docs/planning/active/don-flexlib-4218-discovery/`)** — R6 zip added to paper trail.

### Decisions and scope changes

- **Q1 sequencing flip:** Phase 2 (crash reporter) ships before Phase 1 (updater). Means the rarbox receiver becomes the FIRST piece of new infrastructure 4.2.0 relies on. Section F (nginx + receiver) is now critical-path.
- **Q5 firmware-install-dependency:** dissolved by the discovery cascade. Memory entry archived. No install-time gate, no rollback action, no force-firmware-update needed.
- **Discovery cascade is the chosen path forward for 4.2.0** regardless of root-cause resolution. Don's case (and the broader older-firmware population) becomes "Rung 1a wins, UDP silent-fails as today, user never sees the failure" — invisible in production while root-cause investigation parks.
- **"Claude as rarbox operator"** authorized as a model to trial on Phase 0 Section F. Not yet committed-to as a default; first concrete trial.

### Setup for tomorrow

When Noel resumes:

1. **Wait for Don's R6 trace** — R6 is in Don's folder. Trace lands when he runs the build. Three possible outcomes per investigation memory's resume-path section.
2. **Close the parallel CLI session** that locked the discovery-chain worktree, ping Claude — worktree cleanup is one-line then.
3. **Phase 0 runbook is ready to step through** at `docs/planning/active/phase-0-runbook.md`. ~2-3 hours of Cloudflare + rarbox UI work, checkpointable per section. Per Q4 second answer, Section F is also a candidate to trial the "Claude operates rarbox directly" model.
4. **Build-authorized work waiting:** Sprint 28 bug bundle merge to sprint28/home-key-qsk, stuck-modal-escape track, TS-590 metadata catalog Phase 1.
5. **Bug-bundle DESIGN follow-up** still awaiting Noel's yes/no on Q2 (RunsWithoutRadio flag + action-aware no-radio announcement).

### Rigmeter snapshot — end of 2026-05-05

**Grand totals (all-time, pre-seal-commit):**
- Authored: 751 files, 146,828 lines, 6.57M chars
- Vendor: 180 files, 53,240 lines, 1.88M chars
- Combined: 931 files, 200,068 lines, 8.45M chars

**Per-project breakdown (top 5 by authored lines):**
- JJFlexWpf: 38,813 lines (185 files)
- main_app: 29,522 lines (166 files)
- docs: 26,937 lines (163 files)
- Radios: 23,846 lines (74 files)
- JJLogLib: 5,807 lines (22 files)

**Per-category totals (authored):**
- code: 102,607 lines (430 files)
- docs: 28,529 lines (162 files)
- text_data: 9,824 lines (93 files)
- build: 5,868 lines (66 files)

**Code language breakdown:**
- C#: 77,252 lines (75.3% of authored, all-files 83.5%)
- VB: 17,343 lines (16.9%)
- XAML: 4,985 lines (4.9%)
- Python: 3,027 lines (3.0%)

**Today's git activity (main repo, pre-seal-commit):** 0 commits / 0 lines (the substantive code work today landed on `track/flexlib-42` and `track/discovery-fallback-chain` worktrees, not on the main session's branch). Post-commit rigmeter `today` will show the seal-day delta.

**Branch-scope caveat:** main session is on `sprint28/home-key-qsk`. R6 build content (~960 LOC across vendor patch + Phase 1 + 1.5 + 1.6) lives on `track/flexlib-42` after merge. Rigmeter measures the main repo HEAD only, so today's full cross-surface activity isn't captured by rigmeter alone — see the "Cross-surface activity" section above and the AAR for the complete picture.

**NAS snapshot JSON:** `python tools/rigmeter/rigmeter.py snapshot` runs after this seal commits to capture the structured time-series at `\\nas.macaw-jazz.ts.net\jjflex\historical\stats\<commit-date>-<short-sha>.json`.

## End-of-day seal — 2026-05-08 (extended past midnight into 2026-05-09)

**Theme:** ALL of Phase 0 stood up today — `crashes.jjflexible.radio` AND `data.jjflexible.radio` both went LIVE in parallel-session work earlier in the day — AND the foundation drop landed on main with sprint 28 retired. Daily → Nightly terminology cleaned up. The 4.1 trunk now carries everything the 4.1 line has been validating since late April, and tonight's nightly is buildable from a clean main. **Three huge milestones in one calendar day:** the crash-receiver server-side piece AND the data-provider tier (two of the three 4.2.0 external-infrastructure ship gates) both went operational, AND main caught up to where the 4.1 trunk should always have been.

### Phase 0 — full stack stood up today (BOTH halves, parallel sessions)

**Two major pieces of 4.2.0 external infrastructure went LIVE today.** Phase 0 includes Sections A through G; both halves shipped via separate Claude sessions earlier in the day. The original seal entry I wrote tonight missed BOTH of these — pre-seal cross-surface sweep discipline now codified in CLAUDE.md, with an additional "anchoring failure mode" lesson captured in memory entry `feedback_anchoring_on_first_relevant_artifact.md`.

#### Phase 0 Sections A-E — `data.jjflexible.radio` LIVE on Cloudflare R2

- **Section A:** DNS for `jjflexible.radio` zone on Cloudflare (active prior to today; verified).
- **Section B:** R2 bucket `jjflex-data` created via Cloudflare dashboard (account-level R2 storage, not zone-tied).
- **Section C:** Custom domain `data.jjflexible.radio` connected to the bucket. Cloudflare-fronted, TLS via free Universal SSL, proxied through CF edge for global CDN caching.
- **Section D:** R2 API tokens generated and captured in 1Password. Cache rules configured for the right edge TTL on JSON / static content.
- **Section E:** GitHub Action wired up at `nromey/jjf-data` to sync repo content → R2 on push. Two commits today: initial `Initial commit: R2 sync workflow + test file + README` (`1d5118e`) and follow-up `Pass R2 credentials via env vars instead of aws configure set` (`d3f85b9`). Test file pushed and verified arriving at the public URL via CF edge.

**What this unlocks:** The data-provider tier of the JJF infrastructure is now operational. Future content delivery rides this surface: firmware downloads (per `project_firmware_distribution_decision.md`), DSP model packs (per `project_dsp_model_pack_distribution.md`), help system if it goes web-with-offline-fallback (per Q14 of cascade ACK), and other future static content. Egress is zero-cost on R2 + CF edge cache → no marginal cost to scale. Same architecture also unblocks the queued `data.blindhams.network` migration (per `project_blindhams_data_layer_migration.md`, surfaced today as a Phase-0-shaped insight Noel had while verifying cache behavior).

#### Phase 0 F3-G — crash receiver LIVE on rarbox

A separate Claude session ran F3-G via rarbox-Claude (the on-box execution model authorized 2026-05-07 mid-Phase-0). Memory entry at `project_claude_as_rarbox_operator.md` captures full details. Headline:

- **Service active** since 2026-05-08 11:51:34 CDT. Uvicorn bound to `127.0.0.1:8000`; nginx fronts on 443 with TLS valid through 2041-05-04.
- **F3 storage layer:** `app.py` (root-owned), `/var/lib/jjflex-receiver/` (`ner:ner` 0755), SQLite `index.db` initialized with `PRAGMA user_version = 1` and four-index schema. The hybrid-storage design (zip on disk + JSON sidecar + SQLite index) held up under real-traffic test.
- **F4 systemd:** unit clean, service `active (running)`, `/healthz` returned 200 internally.
- **F5 cert/key validation:** modulus pair verified identical, both confirmation gates honored.
- **G end-to-end POST through Cloudflare edge:** HTTP 200 in **67 ms** with structured response. Bundle byte-identical to source (`cmp IDENTICAL`). Sidecar JSON populated. SQLite row written. Structured journald log line emitted.
- **Real-IP fix landed same day:** `set_real_ip_from <Cloudflare ranges>; real_ip_header CF-Connecting-IP; real_ip_recursive on;` at http-level in `/etc/nginx/conf.d/cloudflare-realip.conf`. Verified across three independent hashes: pre-fix Cloudflare-edge `940d7db595699a22`, post-fix rarbox-self IPv4 `3e78427a9bbb1355`, post-fix external Windows-client `a43647f828a2290e`. All distinct → real-IP machinery works for both internal and external paths.

**What this unlocks:** The crash-reporter ship gate for 4.2.0 is now ~50% complete — the server-side receiver is live and proven. Remaining work is client-side: WPF DispatcherUnhandledException handler that bundles a crash zip and POSTs it to `https://crashes.jjflexible.radio/`. That's part of tomorrow's Sprint 29 planning (item 1 of the three priority items Noel called out at end of day).

**Claude-as-rarbox-operator confirmed.** First end-to-end on-box-model trial. Both confirmation gates honored; nothing surprised the orchestrator-Claude during the briefing handoff. Default execution model for ops-shaped rarbox/roarbox work going forward. Drafted-runbook-Noel-executes persists for novel / high-risk work; SSH-from-elsewhere persists for one-off probes.

### Substantive work shipped tonight

**Sprint 28 design followup (RunsWithoutRadio + action-aware no-radio).** Shipped via taeraflops on `sprint28/bug-bundle-design-followup` track, branched from `sprint28/home-key-qsk`. ~110 LOC across 5 files: `Radios/KeyCommandTypes.cs` adds `RunsWithoutRadio` flag + `ShortActionLabel` field; `Radios/ScreenReaderOutput.cs` extends `SpeakNoRadioConnected` with optional action label; `JJFlexWpf/KeyCommands.cs` and `ApplicationEvents.vb` dispatchers honor the flag and pass label through; `globals.vb` `WriteFreq` handler speaks "no radio, can't tune" at apply time, `DisplayMemory` handler speaks `SpeakNoRadioConnected("show memories")` instead of opening empty viewer. ~16 commands got `ShortActionLabel` populated as Session 6 test surface (BandUp/Down, Mode toggles, BandJump40/20, TuneToggle, ATUTune, AudioGainUp/Down, ATUMemories, Reboot, TXControls, ClearRIT). One spec-vs-implementation delta: Test 23 expected silent dialog open for ShowMemory; implementation chose action-aware speech instead since memory data lives radio-side. Test plan revised to match shipped behavior.

**Foundation drop merged to main via cherry-picks.** Code path: 10 commits cherry-picked from sprint28/home-key-qsk to main (LICENSE update + stuck-modal-escape + 7 bug-bundle fixes + design-followup). Doc/seal/memory path: 15 more commits cherry-picked (evening handoff doc, 6 end-of-day seals 2026-04-29 through 2026-05-05, doc routing, memory ingest, foundation drop docs, 2 CHM refreshes, rarbox setup runbook). All clean — no conflicts. Result: main HEAD `1326b58f` carries the full sprint28 state. Foundation-drop test plan extended on main with Session 6 (tests 20-28) for the design-followup; `for-noel/` cleaned up of processed pull-doc.

**Sprint28/home-key-qsk retired.** Branch deleted locally and on origin. Tributary-for-fold framing dropped — main IS the 4.1 trunk now and seals/memory/docs belong here as durable record. Future fold-time event (when 4.2 ships) brings only the 4.2 corpus from `track/flexlib-42`, not the 4.1 docs (which are already on main).

**Discovery cascade v3 ACK locked.** Canonical memo at `docs/planning/design/discovery-fallback-chain-v3.md` §13 captures all 15 round-3 question answers verbatim with Noel's nuances: Q3 three-option toggle, Q5 strict-but-don't-block-updating, Q7 only-ask-when-needed, Q12 SmartSDR-then-alphabetical-then-manual auto-progression, Q14 view/delete-data UX with help-topic + offline help direction, Q15 stuck-tracking + crash-report escalation, AetherSDR closing direction. Frontmatter flipped to `ACK locked 2026-05-08 — build authorized` for `track/discovery-chain-full-buildout` spawn.

**Daily → Nightly terminology rename.** `publish-daily-to-dropbox.ps1` → `publish-nightly-to-dropbox.ps1` via git mv (history preserved). All 21 internal references updated via sed. Dropbox top-level destination filename pattern: `JJFlex_*_x64_daily.zip` → `JJFlex_*_x64_nightly.zip`; `NOTES-daily.txt` → `NOTES-nightly.txt`. CLAUDE.md "End-of-day done developing workflow" updated. Memory file `feedback_daily_is_debug.md` → `feedback_nightly_is_debug.md`; MEMORY.md index updated; `project_sprint29_updater_vision.md` cross-reference updated. Stale legacy `_daily` artifacts at Dropbox top level (from 5/7) manually cleaned up since the script's purge filter shifted to `_nightly` and didn't catch them. Pairs cleanly with the user-facing channel rename `debug` → `beta` coming as part of Sprint 29 updater work.

**Tonight's nightly build.** `JJFlex_4.1.16.242_x64_nightly.zip` from main HEAD `1326b58f`, built `2026-05-09 00:25:31`. NAS-archived at `\\nas.macaw-jazz.ts.net\jjflex\historical\4.1.16.242\x64-debug\`. Dropbox top level holds the nightly + NOTES. Caught a subtle script bug along the way: the existing 4.1.16.242 polish-build from 2026-05-06 (different commit lineage, same version number due to commit count coincidence) was matched by the script's version-only matching logic and would have been published as tonight's nightly. Forced fresh build to overwrite. Worth a future fix to validate commit hash, not just version, before promoting.

**Memory updates landed.** Three new entries: `project_nvda_remote_server_blindhams.md` (Doug's ask: self-host NVDA Remote at nvdaremote.blindhams.network on roarbox, low compute, LA-central US — captured for next roarbox provisioning); rigmeter v2 architecture revision in `project_rigmeter_stats_tool.md` (per-branch tracking, rich + textual + web viewer, deployable-tool not multi-tenant, --port + config file, discoverability fixes, prior "fewer deps" / "VPS-gated" deferrals reversed); plus the daily→nightly memory file rename. New planning doc `docs/planning/active/2026-05-08-foundation-phasing-agenda.md` distills 7 items from Noel's evening musings into actionable scope.

### Cross-surface activity

- **main:** received 27 commits (10 code + 15 docs/seals + test plan extension + for-noel tidy + script rename + this seal). HEAD: `1326b58f` (will advance once seal commit lands). Pushed to origin throughout the evening.
- **track/flexlib-42:** received planning corpus commit `5d0502e6` (cascade v3 ACK + design-followup spec + foundation-phasing agenda). Pushed to origin so on-box claude can read 4.2 planning state.
- **sprint28/bug-bundle-design-followup:** spawned, taeraflops shipped 110 LOC, merged into sprint28/home-key-qsk, then cherry-picked to main, then retired. Branch lifecycle complete.
- **sprint28/home-key-qsk:** retired (local + origin) after cherry-picks.
- **feature/cache-writer-backport:** untouched. Carries pre-existing WIP modifications and untracked planning docs from earlier in the week.
- **NAS:** new snapshot at `2026-05-09-1326b58f.json` (15 historical points now); new debug build at `historical\4.1.16.242\x64-debug\JJFlex_4.1.16.242_x64_debug_20260509-0025.zip`; memory snapshot `memory-20260509-002547.zip`; private docs snapshot `private-20260509-002549.zip`.
- **Dropbox:** nightly slot has `JJFlex_4.1.16.242_x64_nightly.zip` + `NOTES-nightly.txt`; debug/ subfolder still has earlier `4.1.16.239` tester broadcast (stale by 4 commits — will refresh next time `--publish` runs).
- **rarbox (external infrastructure — morning-side; via separate Claude session):** Phase 0 F3-G ran end-to-end. crash receiver service active since 11:51:34 CDT, listening on `127.0.0.1:8000` with nginx fronting on 443; `crashes.jjflexible.radio` POST verified through Cloudflare edge in 67 ms with byte-identical bundle storage; SQLite index populated; real-IP fix landed same day. **`crashes.jjflexible.radio` is operationally LIVE** — server-side piece of crash-reporter ship gate now standing.
- **Cloudflare R2 / `data.jjflexible.radio` (external infrastructure — earlier today via separate session):** Phase 0 Sections B-E completed. R2 bucket `jjflex-data` created; `data.jjflexible.radio` custom domain connected with TLS through CF edge; cache rules configured; API tokens captured; GitHub Action sync wired up at `nromey/jjf-data`. **`data.jjflexible.radio` is operationally LIVE** — data-provider tier ready for firmware, DSP model packs, future content.
- **`nromey/jjf-data` repo (separate local clone at `C:/dev/jjf-data/`):** Created and populated today. Two commits (`1d5118e` initial + `d3f85b9` env-vars fix), `.github/workflows/sync-to-r2.yml` workflow in place, README + test file. Decoupled from JJFlex-NG; lives at its own clone path which is part of the operational footprint going forward (and a sweep surface that needs to be checked at seal time per the new discipline).

### Decisions and scope changes

- **Sprint 28 retired** rather than kept as fold-time tributary. Reasoning: main IS the 4.1 trunk; seals/memory/docs belong here directly, not on a side branch.
- **Cherry-pick-not-merge** for sprint28 → main. Preserves per-commit granularity for future bisection. End state same; history cleaner.
- **Rigmeter v2 deferrals reversed.** Both `rich` (terminal rendering) and `textual` (TUI) authorized to ship. `serve` subcommand for web viewer also authorized. Multi-tenant hosting NOT pursued — deployable-tool model wins (each user runs locally on their own repo, no `stats.jjflexible.radio/SomeoneElsesRepo`). Aligns with no-silent-phone-home.
- **Daily → Nightly** terminology rename completed same evening (was originally scoped as Sprint 29).
- **Sprint28-design-followup test plan** revised post-merge to match shipped behavior on Test 23 (ShowMemory speaks rather than opens empty viewer).

### Rigmeter snapshot — end of 2026-05-08

**Authored grand totals:**
- 752 files, 147,388 lines, 690,787 words, 6,597,094 chars
- 66.0 braille volumes, 3.3 Moby Dicks, 0.88 King James Bibles
- 76.8 hours read-aloud time, 2,948 printed pages

**Per-category totals (authored):**
- code: 102,689 lines (vs 102,607 yesterday — +82 from design-followup)
- docs: 29,007 lines (vs 28,692 yesterday — +315 from foundation drop docs + planning + agenda)
- text_data: 9,824 lines (unchanged)
- build: 5,868 lines (unchanged)

**Code language breakdown:**
- C#: 75.3% of authored
- VB: 16.9%
- XAML: 4.9%
- Python: 3.0%

**Today's git activity (main repo, post-seal-commit will be ~28 commits):** rigmeter `today` (since 2026-05-09 00:00 local time) reports 18 commits / 75 unique files / +7,844 / -40 / net +7,804 lines — all on main from the cherry-pick + rename + test-plan extension flurry that ran past midnight. The 2026-05-08 calendar-day work (design-followup + planning corpus + agenda) lands on track/flexlib-42 + sprint28/bug-bundle-design-followup branches before midnight; rigmeter measures HEAD only, so the AAR captures the full 2026-05-08 cross-surface picture.

**Trend across 15 historical snapshots:**
- Code base lines: 230,429 → 102,689 (cleanup-then-growth pattern; the early Phase 0 vendor prune dropped 100K+ lines)
- Doc base lines: 967,495 → 29,007 (the early drop is the v1.1 derived-artifact exclusion; growth since is real prose)

**NAS snapshot JSON:** `2026-05-09-1326b58f.json` (15 historical points)

### Setup for 2026-05-09

**Foundation drop testing.** Test plan at `docs/planning/for-noel/2026-05-04-foundation-drop-test-pull.md` is on main, complete with 28 tests across 6 sessions. Build the nightly with `git checkout main && git pull && dotnet build JJFlexRadio.vbproj -c Debug -p:Platform=x64 --verbosity minimal` from `C:\dev\JJFlex-NG`. Or grab the pre-built zip at `Dropbox\JJFlexRadio\JJFlex_4.1.16.242_x64_nightly.zip`. Don isn't testing tonight; Sessions 1, 2, 5, 6 are pure solo for Noel.

**Tomorrow's parallel-track candidates (all authorized; pick subset):**
- Discovery cascade full buildout (against locked v3 spec, Phases 2+ rungs)
- Rigmeter v2 (per-branch tracking + man page + RECIPES + rich rendering, in that priority order)
- bh-data migration (private repo + R2 + GHA sync, test on data1.blindhams.network first)
- Sprint 29 plan formalization (4.2 phasing roadmap doc)
- Roarbox warm-spare buildout (mirror jjf-data + bh-data; install ntfy server; install NVDA Remote per Doug's ask)
- Azure Trusted Signing signup walkthrough (interactive; needs Noel at keyboard)
- Multi-radio + Hamlib SWIG groundwork
- Track C / BrailleElement primitive v1 build

Heavy day available — the agenda doc at `docs/planning/active/2026-05-08-foundation-phasing-agenda.md` has scoping for items 1-7 of Noel's musings. Pick what to spawn against taeraflops vs what to drive interactively.
