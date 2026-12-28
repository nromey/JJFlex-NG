---
keywords:
  - JJ key
---

# JJ Key Commands

The JJ key — `Ctrl+J`, J for JJ — gives you quick access to DSP toggles, audio controls, meter controls, status readouts, and other frequently used features of JJ Flexible Radio Access without having to memorise dozens of hotkeys. You press `Ctrl+J` and then a second key. The set of commands it opens up is the JJ key layer.

The second key follows a grammar, and the grammar is the point: you work out a chord instead of memorising it. Four rules cover nearly everything. A plain letter opens a layer — a set of keys about one thing, like the filter or your audio, with arrows to adjust and Escape to put things back. Shift plus a letter jumps to that slice, from anywhere, even from inside a layer: `Shift+C` is slice C and never anything else. Ctrl plus a letter switches on or off the thing whose initial it is — `Ctrl+G` is the test tone, `Ctrl+T` meter tones, `Ctrl+E` the alert sounds, `Ctrl+D` a detailed capture. Alt plus a letter does something that is neither a layer nor a switch — `Alt+V` speaks the version, `Alt+K` is the mic check, `Alt+M` opens the memories. Inside any layer, `H` reads that layer's keys and the slash key opens the JJ key explorer. If you knew the old map: the noise switches moved into the noise layer in this release, so `B` for the blanker is `N` then `B` now, and the one-shots moved one modifier over, so `K` is `Alt+K`, and so on. Press an old one-shot key and the layer names the new chord; if that letter now has a Ctrl chord of its own as well, it names both: `K` names `Ctrl+K`, the switch for **Sends key the radio when VOX is on**, and `Alt+K`, the mic check, and `Q` and `E` name `Ctrl+Q` and `Alt+Q`, and `Ctrl+E` and `Alt+E`; press an old noise key and it names the nearest chord it still has, which may not be the one you wanted — `N` then `H` is the surer road to a noise switch. One switch has not found its place yet, and it is listed last, with the reason.

## How It Works

1. Press `Ctrl+J`. You will hear a rising "bink" tone — the JJ Command layer is now open.
2. Press one of the command keys listed below.
3. A one-step command runs and the JJ key layer closes. If the key opens the audio, filter, or noise layer, that layer stays open until you press `Enter` to keep your changes, `Escape` to cancel them, or the JJ key to leave it.

If you change your mind, press `Escape`. You will hear a soft falling tone letting you know that the JJ Command layer has closed. The layer waits patiently until you press a key or cancel — there is no timer sneaking you out of it.

The JJ key also works from another program. Press `Ctrl+Shift+J` while a contest logger or anything else has the keyboard, then the second key, and both are kept from that program — the same layer with a second door, so every command below works from outside except the ones that open a layer of their own, which need this window and say so. The key is a default you can change in Settings, under System-wide keys (the Tools menu item of the same name takes you there); the keyboard reference has the details. From another program the layer closes on its own after about ten seconds of waiting with nothing on screen, so a forgotten one cannot eat a keystroke you meant for your logger; inside this window it waits as long as you like, until you switch to another program, when it lets go quietly so the key you press on your way back does its ordinary job.

<!-- LEADER-KEY-TABLE: every key line from here to the END marker is checked against KeyInventory.LeaderCommands by Radios.Tests/LeaderDocCoverageTests. Add a chord to the layer and this list fails until it has a line; delete a chord and a leftover line fails too. The wording is yours — only the set of keys is checked. The groups are the TIERS of the grammar (#515), in the same order as KeyInventory.LeaderCommands and KeyboardReference.md: layers, slices, toggles, actions, the ones still finding a layer, then help. Keep the three in step — it is one map read three ways.

     ONE LINE PER CHORD, and the shape is load-bearing, not a style: a hyphen, a
     space, the chord in bold, a space, an em dash, a space, then the meaning.

         - **Shift+N** — Toggle NR Filter on or off (model-specific)

     The chord is the KeyDisplay string with the "Ctrl+J, " prefix dropped. Write
     it any other way — a hyphen instead of the em dash, no bold, a markdown
     table — and the reader will not see the line at all; the chord then reads as
     undocumented and the build goes red naming it. That is deliberate. A reader
     that quietly accepts several shapes is one that eventually accepts none and
     reports perfect agreement about an empty set. -->

## Layers — a plain letter

A plain letter after the JJ key opens a layer: a set of keys about one subject, where the arrows adjust, `H` lists the layer's own keys, Enter keeps what you changed and Escape puts it all back. Three layers exist today — audio, filter and noise — and `M` is spoken for: the mode layer is ruled and not yet built, so pressing `M` tells you where the memories went instead.

- **A** — Enter the audio layer — pick a level with one letter (`V` slice volume, `Ctrl+H` headphone, `O` PC output, `M` mic, `L` line out, `C` compander, `S` processor, `X` VOX gain, `D` VOX delay, `P` pan), ride Up and Down and place it at once with Home, End or `0`; flip a switch with one press (`Ctrl+M` mute, `Ctrl+P` PC audio on or off, `Ctrl+B` binaural, `Ctrl+C` compander on or off, `Ctrl+S` processor on or off). Escape reverts changes - all of them, not just the last - and Enter accepts. Plain `H` lists the layer’s keys. The full walk is on the Keyboard Reference page
- **V** — The same audio layer, by the letter your fingers may already know from volume mode. A second door to one room, kept as a courtesy until `V` is wanted for a layer of its own
- **Alt+P** — Enter the audio layer with pan already picked — Left and Right, or Up and Down, place the slice you're on in the stereo field, Shift moves by one, 0 centers, Home and End are hard left and hard right, Escape reverts changes, Enter accepts. Speaks the number every time, on a 0-to-100 scale. The one chord on Alt that opens a layer rather than doing something: pan lives in the audio layer now (`A`, then `P`), and this door stays open for the fingers that learned pan mode
- **F** — Enter the filter layer — hold Left Shift for the low edge or Right Shift for the high edge, the arrows move it, Home and End send it straight to its limit, `T` and `R` switch between the transmit and receive filters, and `S` speaks it. Plain `H` lists the layer’s keys
- **N** — Opens the noise layer for engine switches and settings. It starts on receive; `T` switches between receive and transmit. A radio engine uses a plain letter, while a computer engine uses Control and its key. Up and Down Arrow adjust the selected engine's current setting, `Tab` and `Shift+Tab` change the setting, and `Space` reports what is active. `Enter` keeps the changes; `Escape` restores the layer's engine settings, favourites and transmit gate and closes it. See [The noise layer](KeyboardReference.md#the-noise-layer-ctrlj-then-n) for the full key list and cancellation limits.

The noise layer also controls transmit cleanup: press `Ctrl+J`, then `N`, then `T`. The same computer engine keys and adjustment keys now act on microphone cleanup; press `T` again for receive. Radio engines and Captured noise remain receive only. A reply that says a change waits until unkey means the current transmission keeps its existing settings until then. Each new noise-layer session starts on receive.

<!-- DRAFT (#1429) -->
- **T** — Enter the tuning layer: C or F picks a step for the arrows, Control or Shift with the arrows tunes, S speaks, K rounds to the kilohertz, Control+D switches tuning speech debounce
- **B** — Enter the band layer: Up and Down step bands, Home and End go to 160 and 6 meters, F3 to F9 and Shift+F3 to Shift+F6 jump to a band, C picks the 60 meter channels, S speaks the band and frequency, Escape goes back to where you started
- **M** — Enter the mode layer: U is USB, L is LSB, C is CW, A is AM, F is FM, S is SAM, D is digital USB, Shift+D is digital LSB, Alt+D is DSB, the brackets are the previous and next mode, Space says the mode, Escape goes back to the mode you started in

## Slices — Shift plus the letter

- **Shift+A through Shift+H** — Jump straight to that slice from anywhere, even from inside a layer — the letter is the slice, all eight of them

## Toggles — Ctrl plus the initial

Ctrl plus a letter switches something on or off, and the letter is the thing's own initial. Each one says which way it went.

- **Ctrl+X** — Toggle full duplex for the whole radio; X for dupleX. The new state is announced after the radio reports it. The same control is in Home, Transmit and the Transmit menu.
- **Ctrl+G** — Arm or disarm the TX test tone (replaces your microphone while transmitting)
- **Ctrl+R** — Record the active slice, or stop recording it. This is the radio's own recorder, which keeps one recording per slice, up to the last two minutes
- **Ctrl+P** — Play the active slice's recording, or stop it. If you are already transmitting, it plays over the air until you unkey; otherwise it plays locally. JJ Flexible pauses VOX or CW break-in for local playback and restores it when playback stops. Play never keys the radio, unless VOX is on and **Sends key the radio when VOX is on** is checked
- **Ctrl+Shift+R** — Record to file: record what the radio plays through this computer, or stop. The Shift form of Ctrl+R, because it is the other recorder
- **Ctrl+Shift+P** — Play from computer: play your last recording on this computer. The Shift form of Ctrl+P. While you are transmitting it sends the recording over the air; with VOX on and **Sends key the radio when VOX is on** checked, it keys the radio itself. Pressed again, on your speakers or on the air, it pauses the recording, and once more carries on from the same place; Escape stops it
- **Ctrl+K** — Turn **Sends key the radio when VOX is on** on or off — K for key. It says which way it went. The same box is in Home's Transmission group, after VOX gain and delay, and in Settings on the PTT tab
- **Ctrl+T** — Toggle meter tones on or off
- **Ctrl+E** — Toggle alert sounds (earcons) on or off — E for earcons. It was `Shift+T`
- **Ctrl+Q** — Start or stop the QSO signal analyzer — watch the S-meter, then hear what the signal did, QSB and all. Saved captures live under Tools, Signal captures
- **Ctrl+S** — Switch the connected radio's S-meter between S-units and dBm. One S-unit is 6 dB, which is a factor of four in power hiding inside a single reading, so dBm is what you want for "did that antenna change help?" and S-units are the comfortable everyday scale. The chord says which unit you landed on, and the choice sticks for that radio — so `Ctrl+S` on its own reads the meter in whichever one you're in, and says the unit either way. The same setting is **Signal strength unit** on the Per-radio settings tab in Settings, where you can check the selected unit without switching units.
- **Ctrl+D** — Start or stop a detailed capture of what the app is doing. Works with no radio connected, and from inside any dialog. Stopping saves the capture as its own session in Saved Diagnostic Logs
- **Ctrl+L** — Enter or exit Logging mode

## Actions — Alt plus the initial

Alt plus a letter does something that is neither a layer nor a switch: speaks a reading, opens a list, sends something, captures something.

- **Alt+K** — Mic check — speak your mic-audio verdict and level, nothing else
- **Alt+Q** — Capture a noise profile for PC Spectral NR — Q for "quiet." Press `Alt+Q` again while it runs to cancel. See the PC-Side Noise Reduction help page
- **Alt+E** — Re-send the CW notifications you just heard — E for echo. Press it again to step back to an earlier one
- **Alt+L** — Speak log statistics
- **Alt+M** — Open the Flex memory list — M for memories
- **Alt+O** — Say what is still running and what it is costing — recording, captures, meter tones. O for "what's on"
- **Alt+R** — Read the problems recorded this session — everything that has gone wrong since you started, in case you missed an announcement
- **Alt+V** — Speak the version, the build type and the date this copy was built. The answer to "which build are you on?" without leaving what you are doing
- **Alt+W** — Open a list of every window on your screen: the one that has the keyboard first, then JJ Flexible Radio's own windows, then everything else. Each row names the program that owns the window, says whether that program is still running and answering, and whether the window is a dialog blocking the rest of its program. W for Windows. Works with no radio connected, and from inside any dialog
- **Alt+N** — Open the tracking notch filters. Auto Notch hunts a carrier for you; this is the one where you point at it yourself. Add drops a notch on your current receive frequency, and you set how wide and how deep it is. Set Keep to Yes and the radio holds that notch through band changes and power cycles, which is what you want for a birdie that lives in the same place forever. N for Notch, with Alt because it opens something rather than switching something
- **Alt+F** — Open Recorded QSOs, the recordings you made with Record to file. Choose one to play from computer, play it here, trim it, save it as MP3 or another format, delete it or prune old ones. F for files, with Alt because it opens something. Works with no radio connected
- **Alt+C** — Open the Check Your Audio tool, every way of checking how you sound: test your microphone with nothing going on the air, hear yourself live, record yourself and hear it back, and on radios that can, hear what you transmitted off the air. C for Check, with Alt because it opens something. It opens the window and nothing more: the check starts only when you press Start or `Ctrl+Enter` inside it. Works with no radio connected
- **Alt+T** — Open Play takes, every take of your audio on this computer, newest first, from any radio: play one, compare it with another, read its details, add a note, rename its test, save a copy as WAV or FLAC, or delete it. T for takes, with Alt because it opens something. Opening it never keys the radio, and it works with no radio connected

## Still finding their layer

One switch is left here. Tuning speech debounce wants `Ctrl+D`, which is the detailed capture, and its home is a tuning layer that does not exist yet. Everything else that used to wait in this section has found its room — the noise family in the noise layer (`N`), the compander and the speech processor in the audio layer beside their levels (`A`, then `Ctrl+C` or `Ctrl+S`), and PC audio's switch with them (`A`, then `Ctrl+P`). Two Ctrl chords sit here on purpose, because they are not switches: `Ctrl+C` copies because `Ctrl+C` copies everywhere in Windows, and `Ctrl+F` is waiting on a decision about what the Alt tier should mean.

- **Ctrl+C** — Copy the message the history walk is sitting on to the clipboard. Walk to the one you want first with `Ctrl+F4` (back) and `Ctrl+F5` (forward), or press it straight away to copy the most recent thing said. Works with no radio connected — the moment you most want to paste an error is usually just after the radio has gone away
- **Ctrl+F** — Open the direct frequency-entry box
<!-- DRAFT (#1429) -->
- **Home** — Go to Home's Frequency field, as F2 does

## Help

- **H** — Open the list of JJ key commands, one per row, to read at your own pace
- **/** — Open the JJ key explorer — every layer and its keys, at your own pace. The same key with Shift held, the question mark, does the same thing
- **Escape** — Close the JJ key layer

<!-- END LEADER-KEY-TABLE -->

## When the JJ layer doesn't know the key you pressed

Press `Ctrl+J` and then something the layer has no command for, and you'll hear a low thunk. What comes after it depends on your speech verbosity (`Ctrl+Shift+V` cycles it). On Chatty, the thunk is followed by the whole lesson: "Unknown key. Press H for the list of JJ key commands, or slash for the JJ key explorer. Escape to cancel." On Terse, and on Off, the thunk is the whole answer — after a while you know what it means, and you know `H` is where the list lives, so the app stops telling you.

<!-- DRAFT (#693): this paragraph describes Noel's ruled near-miss sentences; the surrounding prose is a draft for his review. -->
A near miss is different, because there the layer knows which key you probably meant, and a thunk can tell you a key did nothing but never which key to press instead. `K` isn't assigned, and `Alt+K` is the mic check, so pressing `K` gets you, on Chatty: "You pressed K which isn't assigned. Pressing Alt+K launches Mic check if that was what you were looking for, otherwise use JJ H to hear keys you can use with the JJ key." On Terse it is the short form: "Alt+K launches Mic check, not K." On Off the thunk is still the whole answer. Either way it names the chord; it never runs it for you.

Turning verbosity down never leaves you with nothing, though. If you've switched earcons off — all of them, or just the command tones — there's no thunk to hear, so the app speaks the short form instead at every level: "Unknown key. H for the list, Escape to cancel." A key you pressed always answers somehow. And the level only changes what the app *says*, never what it *does*: the three waiting keys below are the same on Terse as on Chatty.

Here's the part that matters, because it used to be a small lie. That sentence tells you to press `H` — and until now, by the time it finished saying so, the layer had already closed behind you. `H` did whatever `H` does wherever you happened to be standing. You were told to do the one thing that couldn't work.

Now the layer waits. After an unknown key it stays open for exactly three keys: `H`, which opens the command list, the slash key, which opens the JJ key explorer, and `Escape`, which closes it. After a near miss it waits for those three and one more: the chord it just named, so pressing `Alt+K` straight away runs the mic check without pressing `Ctrl+J` again. That holds where you made the slip: inside this window, or in another program if you got there with the system-wide JJ key. A slip made in this window does not follow you to another program, and switching away lets go of it. Press any other key and the layer is already gone — that key does the ordinary thing it always does, nothing swallowed, nothing surprising.

## Reading the list at your own pace

`H` used to read you every command in the layer in one go — thirty-odd of them, most of a minute, and if the one you wanted went past, you started again from the top. Speech is the right medium for an answer you already know you want; it's the wrong one for looking for something. So `H` now opens a list instead. It says how many commands there are first, so you know what you're getting, then puts one command per row in a window you can arrow through: hear each one on its own, go back to the one you missed, type a letter to jump to that key, and press Escape when you're done. Inside the audio layer, `H` reads its ten targets: V, Ctrl+H, O, M, L, C, S, X, D, and P.

From the list, **Explore the JJ key** (`Alt+X`) opens the explorer: the whole layer as a tree. The top branches are the kinds of key — plain letters, Shift letters, Control letters, Alt letters, and help — and under a chord that opens a mode of its own, such as `V` for volume mode, sit the keys that only work once you're in it. Right arrow opens a branch, Left closes it, Enter does either, and a letter jumps to the next key that starts with it. It's the same table the list reads from, so the two can't disagree.

Three keys, or four after a near miss, and no more, on purpose. A layer that keeps hold of your keyboard without saying so is a trap, and you can't see whether you're still in one. These all lead *out*: two to help, one to the door, and after a near miss the one chord the layer has just told you about. There's no way to get stuck, and the layer only ever lingers right after it has told you it's doing so — in words on Chatty, in words on Terse after a near miss, and otherwise with the thunk those words taught you.

A note on how these keys get spoken. You'll notice the app says "slash" or "Shift slash" rather than "question mark" or a bare `?` character. That's deliberate. If your screen reader's punctuation level is set low, a lone `?` may not be spoken at all — so an instruction can quietly lose the very key it's naming. Naming the key also just describes what your hands do, which is the whole job of an instruction. You'll see the same wording anywhere the app asks you to press a punctuation key.

## Audio Feedback

Every JJ key action has its own audio feedback:

- **Feature toggled on** — a two-step rising tone (bonk-bink), then speech confirming the new state: for example, "On-Radio Neural NR on."
- **Feature toggled off** — a two-step falling tone (bink-bonk), then speech: "On-Radio Neural NR off."
- **Information spoken** — no earcon, just speech with the requested information.
- **Invalid or unavailable key** — a dull buzz (the thunk), then speech: for example, "Audio Peak Filter is CW only" or "On-Radio Neural NR not available on this radio." Those reasons are about your radio and are always spoken. A key the layer simply doesn't know, or a wrong arrow inside the audio or filter layer, is different: on Chatty the thunk is followed by the lesson, on Terse the thunk is the answer. See "When the JJ layer doesn't know the key you pressed" above.
- **Cancelled** — a soft descending tone.

## Why a JJ Key?

If you use JAWS or NVDA, you already know the idea as layered keystrokes — press one key, then a second key that does the work. Instead of needing a unique modifier combination for every feature (which would quickly exhaust the available Ctrl, Alt, and Shift combinations), you press the JJ key and then a letter you can work out. The modifier says what kind of thing you want — nothing for a layer, Ctrl to switch something, Alt to do something — and the letter is the thing's initial: `N` then `B` for the Blanker inside the Noise layer, `Ctrl+G` for the test-tone Generator, `Alt+Q` for a quiet-band capture, `Alt+M` for Memories. You derive it rather than remember it.

**Tip:** Press `Ctrl+J`, then `H` for the list of JJ key commands, or the slash key for the explorer, at any time. You do not need to memorise this page.
