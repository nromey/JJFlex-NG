---
keywords:
  - hotkeys
  - keyboard shortcuts
  - S meter field
  - offset field
---

# Keyboard Reference

Welcome to your one-stop reference for every keyboard shortcut in JJ Flexible Radio Access. You can also press `Ctrl+/` at any time to open the Command Finder, which lets you search for commands by name. And here's the newest trick: while you're in the JJ Flexible Home, press `?` on any field and the app speaks the keys that work right there.

Almost every shortcut below can be changed. Open Tools, then Hotkey Editor, pick a command, and press the new key you want — the app tells you about any conflict and asks before taking a key away from another command. While it waits for the new key, `Escape` cancels, `Tab` and `Shift+Tab` stop waiting and move on as they always do, and `Enter` is refused, because Enter, Tab and Escape can never be assigned. You land on the list of commands; `Shift+Tab` from there reaches Arrange by and Category, and `Tab` goes straight to Change Key and the other buttons. Help → Key Assignments opens the same list for browsing. Commands listed as having no key can be given one there too.

JJ Flexible Radio Access has three operating scopes: some keys work anywhere inside the application, including its dialogs; some work only while you are controlling the radio (Radio scope, including Classic and Modern tuning); and some work only in Logging mode. A separate set of keys works even while another program has the keyboard.

## Keys That Work Anywhere in JJ Flexible

These keys work anywhere inside JJ Flexible, including in dialogs. For a long while one of these keys pressed inside a dialog quietly did nothing, or worse, landed on a dialog button that happened to share the keystroke (Alt+Shift+S inside the Audio Workshop used to save a preset instead of speaking your transmit status). That's fixed: press one of these keys anywhere in the application and its command answers. A dialog's own keys still come first, so nothing a dialog needs is taken away from it. For keys that work while another program has the keyboard, see "Keys that work from any program" below.

- **F1** — Open this help file
- **Ctrl+F1** — Explain the control you are sitting on — the longer story its short name leaves out, plus whatever the note beneath it currently says. If there's nothing extra, it says so honestly
- **Ctrl+/** — Open Command Finder (search all commands)
- **Ctrl+J** — The JJ key (press, release, then press a second key)
- **Ctrl+Shift+M** — Switch between Classic and Modern tuning mode
- **Ctrl+M** — Show or hide the meters panel. This opens and closes the panel and nothing else — it no longer starts or stops your meter tones. The tone switch is Ctrl+J then Ctrl+T
- **Ctrl+Shift+W** — Open the Audio Workshop
- **Ctrl+Shift+S** — Speak full status (multi-slice aware)
- **Ctrl+Alt+S** — Open the status dialog
- **Alt+Shift+S** — Speak your current transmit (TX) status
- **Ctrl+F4** — Repeat what was just spoken — and keep pressing it. Within about six seconds each further press steps back through the last ten messages, wrapping round at the oldest. Leave it longer and the next press starts again from the most recent
- **Ctrl+F5** — Step the other way, back toward the newest message. Handy when you overshoot the one you were after — `Ctrl+F4` goes back in time, `Ctrl+F5` comes forward again, and the keys sit next to each other in that order
- **Ctrl+Shift+V** — Cycle speech verbosity (Chatty, Terse, Off)
- **Ctrl+Shift+B** — Toggle the braille status line
- **F12** — Stop CW transmission immediately
- **Ctrl+L** — Open the Callbook / station lookup utility

## Keys that work from any program

Three keys work while another program has the keyboard — a contest logger, a browser, anything — and that program never sees them. They exist because during a contest your hands are in the logger, and a key you can only press inside JJ Flexible Radio is a key you cannot reach. Each one is the system-wide twin of a key you already know, with Alt added to mark the difference, and the in-app key is unchanged.

- **Ctrl+Shift+J** — The JJ key from any program. Press it, release it, then press the second key exactly as you would after `Ctrl+J`; both keys are kept from the program you are in. A second key that opens a layer, like `V` for audio, is refused out loud, because the arrows that drive a layer would go to the other program — switch to JJ Flexible Radio for those
- **Ctrl+Alt+Space** — Push to talk from any program: transmit while held, let go to receive
- **Alt+Shift+Space** — Transmit lock from any program: on or off

Those are the defaults, and they are provisional on purpose. A system-wide key is taken from every program on this computer, so if one collides with your logger, your screen reader, or anything else, change it: Settings, **System-wide keys** (the Tools menu item of the same name opens that tab, and so does Change Key or Enter on a system-wide row in the Hotkey Editor). Pick a role, press Change, press the new key. Every key needs two of Ctrl, Alt and Shift plus a key, and the dialog refuses anything less — an accidental press of the push-to-talk key puts you on the air. When you assign a key it reads back four checks: whether any JJ Flexible command already uses it, whether another program has registered it with Windows, a reminder that Windows cannot see programs that watch the keyboard directly (screen readers included), and the one test that can see them, which is switching to another program and pressing it. There are two switches at the top, not one: the JJ key from other programs, and push to talk with the transmit lock from other programs. They are separate on purpose, because if the JJ key collides with your logger you can switch that off and keep the push to talk that was the point. Both are on to begin with; while a switch is off, nothing under it is taken from anybody.

The JJ key layer opened from another program closes on its own if you leave it waiting for about ten seconds with nothing on screen, so a layer you forgot about cannot swallow a keystroke you meant for your logger. Every key you press restarts that clock, and while the key list or the key explorer is open the clock is paused entirely — read for as long as you like. It closes quietly; the next key simply goes to the program you are in. Inside the JJ Flexible window the layer still waits as long as you like, until you switch to another program: then it lets go quietly, so the key you press when you come back does its ordinary job.

With no radio connected, the push-to-talk and lock keys say so instead of doing nothing. A held push to talk from another program is watched the whole time: if the release is ever missed, the transmit is ended on its own and you are told.

## The JJ Key Commands

This application's got a problem. We own it, it's true. There's a ton of keyboard shortcuts that you can use in this application. Problem is, we have too many keyboard shortcuts for the number of keys on your keyboard. Enter the JJ key.

The JJ Key, `Ctrl+J` in JJ Flexible Radio Access, can be used to activate various toggles, options, and other commands throughout the JJ Flexible Radio Access application. Similar to pressing layered commands in JAWS (JAWS Key+J then another key), the JJ key is our flavor of command-key layering you can use to access functions we couldn't fit onto single-keypress hotkeys. The JJ Command layer is our secret cheat code — it lets you reach commands we couldn't squeeze into a single keypress. We hope the JJ layer keeps you from needing to use three fingers on one hand, your right pinky finger, and your left big toe to activate neural noise mitigation or turn on the audio peak meter. Who wants to be a contortionist — both physically and mentally — when you're trying to rack up points in a busy contest or chase DX? I know I sure don't.

Press `Ctrl+J` and then release it to enter the JJ key layer. You'll hear a rising tone to let you know that you've opened the layer and it's ready for you to press one of these keys to perform an action in the app.

The second key follows a grammar, and the grammar is the point: you work out a chord instead of memorising it. Four rules cover nearly everything. A plain letter opens a layer — a set of keys about one thing, like the filter or your audio, with arrows to adjust and Escape to put things back. Shift plus a letter jumps to that slice, from anywhere, even from inside a layer: `Shift+C` is slice C and never anything else. Ctrl plus a letter switches on or off the thing whose initial it is — `Ctrl+G` is the test tone, `Ctrl+T` meter tones, `Ctrl+E` the alert sounds, `Ctrl+D` a detailed capture. Alt plus a letter does something that is neither a layer nor a switch — `Alt+V` speaks the version, `Alt+K` is the mic check, `Alt+M` opens the memories. Inside any layer, `H` reads that layer's keys and the slash key opens the JJ key explorer. If you knew the old map: the noise switches moved into the noise layer in this release, so `B` for the blanker is `N` then `B` now, and the one-shots moved one modifier over, so `K` is `Alt+K`, and so on. Press an old one-shot key and the layer names the new chord; if that letter now has a Ctrl chord of its own as well, it names both: `K` names `Ctrl+K`, the switch for **Sends key the radio when VOX is on**, and `Alt+K`, the mic check, and `Q` and `E` name `Ctrl+Q` and `Alt+Q`, and `Ctrl+E` and `Alt+E`; press an old noise key and it names the nearest chord it still has, which may not be the one you wanted — `N` then `H` is the surer road to a noise switch. The one switch that has not found its place yet is listed last, with the reason.

<!-- LEADER-KEY-TABLE: every key line from here to the END marker is checked against KeyInventory.LeaderCommands by Radios.Tests/LeaderDocCoverageTests. Add a chord to the layer and this list fails until it has a line; delete a chord and a leftover line fails too. The wording is yours — only the set of keys is checked. The groups below are the tiers of the grammar (#515) — layers, slices, toggles, actions, the ones still finding a layer, then help — in the same order as KeyInventory.LeaderCommands and JJKey.md: it is one map read three ways, so it should be the same walk three times.

     ONE LINE PER CHORD, and the shape is load-bearing, not a style: a hyphen, a
     space, the chord in bold, a space, an em dash, a space, then the meaning.

         - **Shift+N** — Toggle NR Filter

     The chord is the KeyDisplay string with the "Ctrl+J, " prefix dropped. Write
     it any other way — a hyphen instead of the em dash, no bold, a markdown
     table — and the reader will not see the line at all; the chord then reads as
     undocumented and the build goes red naming it. That is deliberate. A reader
     that quietly accepts several shapes is one that eventually accepts none and
     reports perfect agreement about an empty set. -->

### Layers — a plain letter

- **A** — Enter the audio layer — a letter picks what to adjust, the arrows adjust it, Home, End and `0` place it at once, Escape reverts changes, Enter accepts (see "The audio layer" below)
- **V** — The same audio layer, by the letter your fingers may know from volume mode — a second door to one room, kept as a courtesy
- **Alt+P** — Enter the audio layer with pan already picked — Left and Right, or Up and Down, place the slice you're on in the stereo field, Shift moves by one, 0 centers, Home and End are hard left and hard right, Escape reverts changes, Enter accepts. Speaks the number every time, on a 0-to-100 scale. The one Alt chord that opens a layer rather than doing something; pan's home is `A` then `P`
- **F** — Enter the filter layer — hold Left Shift for the low edge or Right Shift for the high edge, the arrows move it, Home and End send it straight to its limit, `T` and `R` switch between the transmit and receive filters, and `S` speaks it (see "The filter layer" below)
- **N** — Opens the noise layer for engine switches and settings. It starts on receive; `T` switches between receive and transmit. The arrows adjust the last engine selected, `Space` reports the active settings, `Enter` keeps changes, and `Escape` restores the layer's engine settings, favourites and transmit gate and closes it. See “The noise layer” for the keys and cancellation limits.
<!-- DRAFT (#1429) -->
- **T** — Enter the tuning layer: C or F picks a step for the arrows, Control or Shift with the arrows tunes, S speaks, K rounds to the kilohertz, Control+D switches tuning speech debounce
- **B** — Enter the band layer: Up and Down step bands, Home and End go to 160 and 6 meters, F3 to F9 and Shift+F3 to Shift+F6 jump to a band, C picks the 60 meter channels, S speaks the band and frequency, Escape goes back to where you started
- **M** — Enter the mode layer: U is USB, L is LSB, C is CW, A is AM, F is FM, S is SAM, D is digital USB, Shift+D is digital LSB, Alt+D is DSB, the brackets are the previous and next mode, Space says the mode, Escape goes back to the mode you started in

### Slices — Shift plus the letter

- **Shift+A through Shift+H** — Jump to that slice from anywhere, even from inside a layer — the letter is the slice, all eight of them

### Toggles — Ctrl plus the initial

- **Ctrl+X** — Toggle full duplex for the whole radio. The new state is announced when the radio reports it. Home, Transmit and the Transmit menu show the same control. If the radio has not reported full duplex, the control says so.
- **Ctrl+G** — Arm or disarm the TX test tone (it replaces your microphone while transmitting)
- **Ctrl+R** — Record the active slice, or stop recording it — the radio's own recorder keeps one recording per slice, up to the last two minutes
- **Ctrl+P** — Play the active slice's recording, or stop it. During a transmission, playback goes over the air until you unkey; otherwise it plays through your speakers. Play does not key the radio itself, unless VOX is on and **Sends key the radio when VOX is on** is checked: then it keys the radio, sends the whole recording, and hands back to VOX
- **Ctrl+Shift+R** — Record to file: record what the radio plays through this computer, or stop — the Shift form of Ctrl+R, the other recorder
- **Ctrl+Shift+P** — Play from computer: play your last recording on this computer — the Shift form of Ctrl+P. While you are transmitting it sends the recording over the air, and with VOX on and **Sends key the radio when VOX is on** checked it keys the radio itself. Pressed again, on your speakers or on the air, it pauses the recording; once more and it carries on from the same place. Escape stops it
- **Ctrl+K** — Turn **Sends key the radio when VOX is on** on or off — K for key. It says which way it went; the same box is in Home's Transmission group after VOX gain and delay, and in Settings on the PTT tab
- **Ctrl+T** — Toggle meter tones on/off
- **Ctrl+E** — Toggle alert sounds (earcons) on/off — E for earcons; it was `Shift+T`
- **Ctrl+Q** — Start or stop the QSO signal analyzer — watch the S-meter, then hear what the signal did, QSB and all (see "QSO signal analyzer" below)
- **Ctrl+S** — Switch the connected radio's S-meter between S-units and dBm. It tells you which one you landed on, and it stays that way for this radio until you change it back — so `Ctrl+S` on its own reads the meter in whichever unit you chose. One S-unit is 6 dB, so "S7" covers a lot of ground; dBm is what you want when you're asking whether that antenna change actually helped. The same setting is **Signal strength unit** on the Per-radio settings tab in Settings, where you can check the selected unit without switching units.
- **Ctrl+D** — Start or stop a detailed capture of what the app is doing — works with no radio connected, and from inside any dialog. Stopping saves the capture as its own session in Saved Diagnostic Logs
- **Ctrl+L** — Enter or exit Logging mode

### Actions — Alt plus the initial

- **Alt+K** — Mic check — speak your mic-audio verdict and level, nothing else (see "Mic check" below)
- **Alt+Q** — Capture a noise profile for PC Spectral NR — press `Alt+Q` again while it runs to cancel (see "Noise capture" below)
- **Alt+E** — Echo the CW notifications you just heard — press again to step further back (see "CW echo" below)
- **Alt+L** — Speak log statistics
- **Alt+M** — Open the memories dialog — M for memories
- **Alt+O** — Say what is still running and what it is costing — recording, captures, meter tones (see "What is still running" below)
- **Alt+R** — Read the problems recorded this session — everything that has gone wrong since you started, in case you missed an announcement
- **Alt+V** — Speak the version, the build type and the date this copy was built (see "Which build am I on" below)
- **Alt+W** — Open a list of every window on your screen — the one with the keyboard first, then this program's own windows, then the rest — with the program that owns each and whether it is still running (see "What is on my screen" below)
- **Alt+N** — Open the tracking notch filters, where you place a notch yourself instead of letting Auto Notch hunt for one (see "Tracking notch filters" below)
- **Alt+F** — Open Recorded QSOs, your computer recordings — F for files. Play one, trim it, save it as another format, delete it or prune old ones (see "Recorded QSOs" below)
- **Alt+C** — Open the Check Your Audio tool — C for Check. It opens the window and never starts a check by itself (see "Check Your Audio tool" below)
- **Alt+T** — Open Play takes, every take of your audio, newest first — T for takes. Play one, compare two, read the details, add a note, save a copy or delete one. Opening it never keys the radio

### Still finding their layer

One switch is left here: tuning speech debounce wants `Ctrl+D`, which is the detailed capture, and its home is a tuning layer that does not exist yet. The noise family went into the noise layer (`N`); the compander and the speech processor went into the audio layer beside their levels (`A`, then `Ctrl+C` or `Ctrl+S`), and PC audio's switch with them (`A`, then `Ctrl+P`). Two Ctrl chords sit here too, because they are not switches: `Ctrl+C` copies because `Ctrl+C` copies everywhere in Windows, and `Ctrl+F` is waiting on a decision about the Alt tier.

- **Ctrl+C** — Copy what was just spoken to the clipboard — walk back with `Ctrl+F4` to the message you want first, then copy it (see "Copying what the app said" below)
- **Ctrl+F** — Enter a frequency
<!-- DRAFT (#1429) -->
- **Home** — Go to Home's Frequency field, as F2 does

### Help

- **H** — Open the list of JJ key commands, one per row, to arrow through at your own pace
- **/** — Open the JJ key explorer — every layer and its keys, at your own pace. The same key with Shift held, the question mark, does the same thing
- **Escape** — Close the JJ key layer

<!-- END LEADER-KEY-TABLE -->

Don't worry if you press the JJ key by accident or if you simply don't want to access the command layer. Press Escape to leave the JJ Command layer — you'll hear a little descending tone, and you can go back to whatever you were doing previously in JJ Flexible Radio. The layer waits patiently until you press a key or cancel; there's no timer sneaking you out of it.

Press a key the layer doesn't know and it now says "Unknown key. H for the list, Escape to cancel." — and then it actually waits for you. After an unknown key the layer stays open for three keys only: `H` opens the command list, the slash key opens the JJ key explorer, and `Escape` closes it. Any other key and the layer has already let go, so that key does its ordinary job. Press a key that isn't assigned but sits one modifier away from one that is, such as `K` when `Alt+K` is the mic check, and the layer names the right chord and waits for it too, so `Alt+K` straight away runs the mic check without `Ctrl+J` again. The full story is on the JJ Key Commands page.

One more thing worth knowing: the JJ key's built-in help (`Ctrl+J` then `H`) used to read you every command in the layer in one breath — thirty-odd of them, the better part of a minute, with no way to go back to the one you missed. It's a list now. It tells you how many commands there are first, then opens a window with one command per row: arrow up and down, hear each one by itself, and type a letter to jump straight to that key. Escape closes it and you're back exactly where you were. A short layer — volume mode, with its handful of targets — is still simply spoken, because six things are a sentence and a window would be more trouble than the answer. The list has an **Explore the JJ key** button (`Alt+X`) that opens the JJ key explorer, a tree of the whole layer: plain letters, Shift letters, Control letters, Alt letters, then help — and under any chord that opens a mode of its own, the keys that only work inside it. Right arrow opens a branch, Left closes it, and a letter jumps to that key.

If what you actually want is help for the control you're sitting on, that's Ctrl+F1 — F1 on its own opens this file. If you want to search every command in the app by name, that's `Ctrl+/` for the Command Finder. The JJ help announcement ends by pointing you at both.

### Inside a value layer

- Enter, Escape or the JJ key leaves a layer. Other keys play a tone and keep you in the layer.
- Ctrl+Space is push to talk, on Home and in the app's dialogs, even with a layer open.
- Shift+Space locks the transmitter from Home; it doesn't work in dialogs yet.
- Escape while keyed unkeys first; a second Escape closes the dialog.
- The number keys 1 to 9 do nothing inside a layer. 0 still jumps to the centre.

### The audio layer — Ctrl+J, then V (Alt+P lands you on pan)

Volume mode and pan mode were two doors into the same room, so they're one layer now. Press `Ctrl+J`, then `V`, and you're in the audio layer: pick a target with a letter, then ride Up and Down. Every press speaks the new value. The layer stays put while you adjust and while you switch targets — set your mic, hop to PC output, nudge it, hop back — and Enter or Escape ends it. If you're a JAWS or NVDA user this layered-keystroke pattern will feel like home.

Entering it tells you where you are and what's picked, and stops there. `H` does the rest: it opens the layer's keys as a list you can arrow through, count first.

The levels — pick one, then ride Up and Down:

- **V** — slice volume, for the slice you're on: how loud that slice sits in the mix, 0 to 100. This is the volume most people mean, and it is *not* the PC output volume below — one is the slice, the other is your computer. It follows you when you jump slices.
- **Ctrl+H** — on-radio headphone volume. The headphone jack on the radio itself. Plain `H` is help in this layer and in every layer, so headphone wears Ctrl.
- **O** — PC output volume, in dB of boost. O for output — the computer’s. This is how loud radio audio plays *through your computer* — the one remote operators actually want. Ranges 0 to 24 dB; the long-time default is 12 dB.
- **M** — mic level, your transmit audio level. Applies to PC audio too.
- **L** — on-radio line out volume. The line out jacks on the radio itself.
- **C** — compander level. (`Ctrl+C`, below, turns the compander itself on or off.)
- **S** — speech processor mode: Up and Down step through Normal, DX, and DX plus. (`Ctrl+S`, below, turns the processor itself on or off.)
- **X** — VOX gain, 0 to 100: how loud your voice has to be before VOX keys the radio. Too low and room noise keys you up; too high and it never trips. X because `V` is already slice volume. If VOX is off it says so after the number, so you can set the threshold before you arm it — which is the right order. (Turn VOX itself on or off on the VOX field in Home, with the VOX checkbox in the Transmission group, or from the menu.)
- **D** — VOX delay: how long the radio stays keyed after you stop talking, in milliseconds, up to two seconds. Up and Down move it 100 ms at a time; Shift moves it one radio step, 20 ms, which is the finest the radio can do. Too short and it drops between your words; too long and the other station waits on you. In CW both of these say "not used in CW" — the VOX switch means break-in there, and these two numbers are not in play.
- **P** — pan, for the slice you're on. Pan mode lived on `P` before the layers, so this is the letter your hands already know. Left and Right move it too — for pan, direction means something real — and `0` snaps it back to center.

The switches — one press flips it, and it tells you which way it went:

- **Ctrl+M** — mute or unmute the slice you're on. The same mute as `M` on Home, reachable from in here.
- **Ctrl+P** — PC audio on or off: whether radio audio plays through this computer at all. `O` above sets how loud; this is the switch. It reads the radio back before answering, so if turning it on couldn't find a sound device it tells you that rather than claiming success. This used to have a second door at the top level, `Ctrl+J`, `Ctrl+P`; that door is closed, and the switch lives here beside its level.
- **Ctrl+C** — compander on or off. `C` above sets its level; when the compander is off, the level says so after the number. The top-level `Ctrl+J`, `C` used to do this.
- **Ctrl+S** — speech processor on or off. `S` above picks its mode; when the processor is off, the mode says so after the name. The top-level `Ctrl+J`, `Shift+P` used to do this.
- **Ctrl+B** — binaural receive on or off, the radio's own stereo widening of what you hear. It is a property of the radio rather than of one slice, so it changes every slice at once. There are two other ways to reach it if you would rather see it than remember it: **Binaural** in Home's Audio and Slice group (`Ctrl+Shift+U`), and **Binaural** on the Audio menu. All three say the same thing when they flip.

And the keys that work on whatever you've picked:

- **Up and Down** — adjust it. Shift moves by one. Hold an arrow and it sweeps.
- **Home and End** — hard left and hard right. Minimum and maximum, the same as they mean on every other slider you meet in Windows, and the same on every target in the layer: `Home` on mic level is mic level off, `End` on pan is hard right.
- **0** — center. On a target that has no center — a level that runs from nothing upward — `0` is nothing, which is where the number says it is.
- **Shift+A through Shift+H** — jump to that slice without leaving the layer. Slice volume, mute and pan follow you to it; whatever you'd already done on the old slice stays done.
- **0-9**, then **Enter** — type a number for the setting you are on.
- **Enter** — keep everything and leave.
- **Escape** — put back *everything* you moved in the layer — the switches too — out loud, and leave. Overshot three things? One key.
- **H** — the layer's keys as a list you can arrow through, count first. `Shift slash` opens the JJ key explorer instead: the whole map as a tree, with this layer's branch already open.

`Ctrl+J`, then `Alt+P` opens the same layer with pan already picked, so the old pan mode is one keystroke shorter rather than gone. Stereo placement is how you keep two signals apart — slice A a little left, slice B a little right, and a pileup turns into two conversations instead of one mush. Hard left and hard right aren't separation, they're exile; what you want is *slightly* off center, and that's what the fine control is for. It speaks the number and nothing else: "Pan 40" on a 0-to-100 scale where 0 is hard left, 50 is center, and 100 is hard right, precise enough to jot down and dial in again tomorrow. It used to add a word after the figure at chatty verbosity — "Pan 40, slightly left" — and that word is gone, because "left" covered everything from 15 to 34 and you can't get back to where you were from a word. The scale is the same one slice volume uses, and neither of them announces a unit you'd only hear again on the next nudge.

Three things changed from pan mode, all on purpose. `C` now picks the compander rather than centering. Escape puts back everything you moved in the layer, not only the pan. And **center moved from Home to `0`** — Home and End are the ends now, which is what they mean on every range control you touch outside this app, and there are six other targets in this layer where an end is exactly what you'd want them for. `0` is not a hard reach, and it works on everything.

Press the JJ key, then `A`, then `P` to adjust pan in the audio layer. Press `0` in the layer to center the slice. For direct adjustment from Home, see “Notes on the JJ Flexible Home”.

There's deliberately no numpad shortcut for center, and it's worth saying why, because it comes up: with NumLock off the numpad arrows already *are* the arrows, so numpad navigation works in here for free. The one key that would have needed a binding is numpad 5 — and in NVDA's and JAWS's default desktop layouts that key is the screen reader's own, so it never reaches this app at all. A line in a key reference that only works for some of the people reading it is worse than no line.

A quick word on "on-radio": those two targets move the radio's own jacks — if you're listening over PC audio from across town, they won't change what you hear, and their names say so. Pan is per slice and lives in the radio, not in this app; like the rest of your slice layout, "Save Station Setup to Radio" on the Slice menu is what makes an arrangement survive.

### The filter layer — Ctrl+J, then F

This one feels like turning knobs. The modifier picks *what* you're holding, and the key says *what to do with it*: Left Shift is the low edge of the filter, Right Shift is the high edge, and no Shift at all is the whole filter. The left Shift key is on the left of your keyboard and grabs the left edge — that isn't something to memorise, it's something your hands already know.

Press `Ctrl+J`, then `F`, and you're on the receive filter of the slice you're on. The keys:

- **Left Shift with Left or Right** — walk the low edge down or up.
- **Right Shift with Left or Right** — walk the high edge down or up.
- **Up and Down**, or plain **Left and Right** — slide the whole filter, width intact.
- **Ctrl+Up and Ctrl+Down** — widen or narrow it about its center.
- **Home and End** — send whatever you're holding straight to its limit, no walking. `Left Shift+Home` puts the low edge on the floor, `Right Shift+End` puts the high edge on the ceiling, plain `Home` and `End` slide the whole filter to one end of the band with its width intact, and `Ctrl+Home` and `Ctrl+End` are the narrowest and the widest the mode allows. The modifier picks what you're holding here exactly as it does for the arrows, so there's nothing new to learn — the keys just stop asking you to hold an arrow down for a while.
- **0** — the same idea, aimed at zero hertz: the carrier. It's the third of the three placing keys and it works here for consistency rather than because you'll reach for it often; on an upper-sideband filter it puts the low edge exactly where `Home` does. Escape puts back anything you didn't mean.
- **S** — speak the whole filter. `Left Shift+S` speaks the low edge, `Right Shift+S` the high edge. Ask twice, get two answers.
- **T** — work on the transmit filter instead. There's one for the whole radio, so it's the same whichever slice you're on.
- **R** — back to the receive filter. The layer starts here, because receive is where you live and transmit is a visit.
- **Shift+A through Shift+H** — jump to that slice without leaving the layer. The receive filter follows you to it.
- **0-9**, then **Enter** — type a number for the setting you are on.
- **Enter** — keep everything and leave.
- **Escape** — put back everything you moved, on both sides, out loud, and leave.
- **H** — list the layer's keys, count first. `Shift slash` does the same for now.

The edges step by a fixed amount and never speed up, however long you hold the key — an edge is placed by the number, and your ear won't tell you when you've reached 2,700 hertz. The step is the same one the bracket keys use, chosen by how wide the filter is right now: 10 hertz under 200 wide, 25 under 500, 50 under 3,500, 100 under 5,000, and 200 above that. Transmit steps by that same ladder, so pressing `T` changes which filter you're working on and nothing else.

Two things there are new. The 50 hertz rung used to stop at 2,000 wide, which sounds harmless until you notice that an ordinary SSB filter is 2.7 kilohertz — so the step you were using most of the time was the 100, and every SSB edge moved twice as far as it should have. It's 50 now. And the transmit side used to step by a flat 50 of its own, which meant that pressing `T` quietly changed what an arrow was worth without saying so. One rule now, both sides, in a layer that presents them as the same thing.

When an edge can't go any further it says so — "Low edge 2650, at the limit" — rather than going quiet, because a control that silently refuses to move sounds exactly like a broken one. The transmit edges are constrained against each other by the radio: the low edge stops 50 hertz short of the high edge, and narrowing hits that rail. If you hold a Shift and the app can't tell which one — both, or none — it asks rather than guessing, because walking the wrong edge without saying so is the one thing this layer must never do.

The bracket keys you already know are untouched: `[` and `]` still widen, `Shift` slides, `Ctrl` squeezes and pulls, `Alt` cycles your presets, and a double-tap still grabs a single edge. The layer is a second door into the same filter, not a replacement.

### The noise layer — Ctrl+J, then N

Press `Ctrl+J`, release it, then press `N` to open the noise layer. It starts on receive. Engine keys switch an engine on or off; after selecting an engine, use Up and Down Arrow to adjust its current setting. `Tab` moves to its next setting and `Shift+Tab` to the previous one. `Home` and `End` choose the setting's minimum and maximum. These controls use the same settings as the menus and Home.

Press `T` to switch the layer to transmit. The computer engine keys and adjustment keys will then act on the microphone cleanup settings. Press `T` again for receive. Each time the layer opens it starts on receive, and switching direction clears the engine selected for adjustment; choose an engine before using the arrows again. Transmit cleanup processes the computer microphone in voice modes and is bypassed in CW and digital modes. It does not process a microphone plugged into the radio.

The radio's engine keys work on receive:

- **L** switches Legacy NR on or off.
- **N** switches Standard NR on or off.
- **R** switches Neural NR on or off.
- **S** switches Spectral NR on or off.
- **F** switches NR Filter on or off.
- **B** switches Noise Blanker on or off.
- **W** switches Wideband Noise Blanker on or off.
- **A** switches FFT Auto-Notch on or off.
- **O** switches Standard Auto-Notch on or off.
- **Shift+Alt+A** switches Legacy Auto-Notch on or off.
- **P** switches Audio Peak Filter on or off where the radio's mode permits it.

The computer's engine keys use Control:

- **Ctrl+R** switches RNNoise on or off.
- **Ctrl+D** switches DeepFilterNet3 on or off.
- **Ctrl+N** switches NNR on or off.
- **Ctrl+2** switches NR2 on or off.
- **Ctrl+4** switches NR4 on or off.
- **Ctrl+S** switches Captured noise on or off on receive. Capture and manage its noise profiles through the Noise Profiles window.
- **Ctrl+G** requests NVIDIA noise reduction. This version lists the engine but cannot run it, and says so.

After `T`, the same computer keys work on transmit except `Ctrl+S`: Captured noise is receive only. The radio keys are also receive only; pressing one in the transmit direction leaves its setting unchanged and says so. `Ctrl+B` and `Ctrl+W` have no binding in either direction.

The other keys work in the current direction:

- **T** switches between receive and transmit.
- **Up / Down Arrow** increases or decreases the current setting. Increasing Noise floor mixes more original audio back in; it does not mean stronger reduction.
- **Tab / Shift+Tab** moves to the next or previous setting of the selected engine.
- **Home / End** chooses the current setting's minimum or maximum.
- **[ / ]** switches to the previous or next favourite. On transmit, receive-only favourites are skipped. If no favourites apply to transmit, the brackets step through the transmit engine list instead.
- **Space** reports the active noise settings without changing them.
- **0** turns the computer noise reduction engines off; press it again to restore the engines it turned off during this layer session. It does not switch the radio engines or the transmit gate off.
- **Shift+Alt+F** adds or removes the selected engine, including its model where applicable, from the shared favourites list.
- **Shift+Alt+R** restores the selected engine's default settings.
- **Backspace** returns the level you are on to its default.
- **Shift+Alt+[ / Shift+Alt+]** applies the previous or next noise preset. A preset applies every section it contains, even if it includes both receive and transmit settings.
- **Shift+A through Shift+H** selects that slice without leaving the layer. A radio change already made on the slice being left is kept. Computer receive settings follow the new active slice's mode group; transmit has no per-mode memory.
- **0-9**, then **Enter** — type a number for the setting you are on.
- **Enter** keeps the changes and closes the layer.
- **Escape** restores the layer's engine settings, favourites and transmit gate and closes the layer. The transmit engine and gate settings return when the radio is unkeyed if Escape is pressed during a transmission. Saved presets and transmit noise setups are kept.
- **H** opens the noise layer's key list. **Shift+/** opens the JJ key explorer at this layer.

- **Ctrl+E** — Switch the radio's own nine-band graphic equaliser on or off for the direction you've selected in the noise layer. Press Left or Right Arrow, or Tab or Shift+Tab, to select a band. Press Up or Down Arrow to change its level by one decibel, within minus 10 to plus 10 decibels. Press Space to hear the band's frequency and level. The nine fixed bands run from 32 hertz to 8 kilohertz. Bands cannot be added or removed. You can change the radio's equaliser during a transmission.
- **Ctrl+Shift+E** — Switch the computer's parametric equaliser on or off for the direction you've selected in the noise layer. Press Left or Right Arrow to select a band. Press Tab or Shift+Tab to select a field within that band. Press Up or Down Arrow to change the selected field. Press Space to hear the selected band. Press Delete to remove that band.
- **Ctrl+K** — In the transmit direction, switch the computer's compressor on or off. Press Tab or Shift+Tab to select a setting. Press Up or Down Arrow to change it. Press Space to hear the value currently in use. Split-band settings appear only in split-band mode. If you switch the compressor on or off while transmitting, the change waits until you unkey. If you press Ctrl+K in the receive direction, you'll hear why the compressor settings stayed as they were.
- **Ctrl+L** — In the transmit direction, switch the computer's limiter on or off. Press Tab or Shift+Tab to select a setting. Press Up or Down Arrow to change it. Press Space to hear the value currently in use. If you switch the limiter on or off while transmitting, the change waits until you unkey. If you press Ctrl+L in the receive direction, you'll hear why the limiter settings stayed as they were.
- **Ctrl+P** — In the transmit direction, turn on or off the option to switch off the radio's speech processor while the computer's compressor is on. JJ Flexible saves your choice straight away. If you're transmitting, any resulting change to the radio's speech processor waits until you unkey. If you press Ctrl+P in the receive direction, you'll hear why the option stayed as it was.
- **Shift+Alt+L** — In the transmit direction, run the Learn the Room command to measure room noise at your microphone for the expander. You can also choose the Learn the Room button in Home's Transmission section or the Learn the Room item in the Transmit menu. Stay quiet while the app measures the room. If you ask during a transmission, the measurement waits until you unkey. If you press Shift+Alt+L in the receive direction, you'll hear why the app skipped the measurement.

Press Escape to close the noise layer. JJ Flexible puts back changes you made with these keys if the current settings still match the last values set through the layer. It checks the radio's whole equaliser for receive and the whole equaliser for transmit separately. If either direction now differs from the last change you made in the layer, that whole equaliser stays as it is. This includes any bands you changed in the layer. If you press Escape while transmitting, the computer's compressor and limiter settings and the option for the radio's speech processor are put back when you unkey. The radio's equaliser can be put back during a transmission. The room-noise measurement and any threshold it set are kept.

Transmit engine switches, changes that rebuild a transmit engine, named transmit noise setups and a preset's transmit noise section take effect when unkeyed if requested while transmitting. The reply will say when a change is waiting. Noise floor and other continuous adjustments can change live unless an earlier change is already waiting. Read the particular control's help with `Ctrl+F1` for its purpose and range.

The Transmit menu and Home's Transmission section provide the same transmit noise reduction controls. Home also has the noise gate, Listen to cleanup and named transmit noise setups. Show advanced noise gate settings to reach the monitor and setup fields. There is no gate toggle key in the noise layer.

The compander remains in the audio layer, with its level. Tracking notch management remains a separate command at `Ctrl+J`, then `Alt+N`, and a quiet-band noise capture remains `Ctrl+J`, then `Alt+Q`.

### Tracking notch filters — Ctrl+J, then Alt+N

N for Notch, with Alt on it because it opens something rather than switching something on and off. Plain `N` opens the noise layer, described above, so the Alt is the whole difference between the two.

A tracking notch is the tool for one specific misery: the steady carrier. A birdie from a switching supply, a heterodyne from a station a little off frequency, the whistle that appears on 40 at the same spot every evening. Auto Notch goes hunting for that on its own, and when it works it's lovely. When it doesn't — when it keeps grabbing the wrong tone, or lets go every time the signal fades — this is where you point at the thing yourself and tell the radio to leave it alone.

Press `Ctrl+J` then `Alt+N` and you get a list of the notches your radio is currently holding, named by frequency. Arrow through them. For whichever one you're on you can set two things: the width, in hertz, from 50 up to 5000; and the depth, from 1 to 3. Both take up and down arrows, and both say the new number as you change it. Narrow and deep is usually what you want for a carrier — you're trying to remove one tone, not a slice of the band.

Add drops a new notch at whatever frequency you're receiving on, so tune onto the offending tone first and then press Add. The radio is the one that actually creates it, so the app waits for the radio to say it's there and then tells you "Notch added" and drops you on the new one in the list, where your screen reader reads you the frequency it landed on. If the radio doesn't place it, you hear that instead, rather than getting a silence you have to interpret. Remove takes out the one you're on and leaves you on the next one, so clearing several in a row doesn't mean re-entering the list between each.

The last setting is Keep, and it's the one worth understanding. Set it to No and the notch is a passing thing. Set it to Yes and the radio stores it — through band changes, through turning the radio off and on, and it belongs to the radio rather than to this program, so it's still there if you use something else to operate. That's exactly right for a birdie that lives at the same frequency forever, and exactly wrong for a station that will have moved on by tomorrow. If you ever find a notch you don't remember making, this is why: it's one you kept.

Escape closes the list. Anything you changed is already on the radio — there's no OK to press and nothing to lose by leaving.

### Mic check — Ctrl+J, then Alt+K

The binding you ride while setting mic gain. One chord, one answer: your mic-audio verdict and level — "Good. That's the sweet spot, right there. Peak minus 9 dBFS" — and nothing else in front of it. While you're transmitting it follows the last second and a half of audio, so each gain change is audible in the next check; while you're receiving it reports your last transmission's peak. You can change how the answer reads (plain English, decibels, or both) under Settings, Notifications, "Mic audio readout."

### Test tone — Ctrl+J, then Ctrl+G

Arms or disarms the Audio Workshop's TX test tone from anywhere, using your saved frequency and level — no need to open the workshop first. Same honesty rules as the workshop: if the tone can't reach the transmitter (PC audio off, transmit input not set to PC, CW mode), it refuses to arm and tells you why; if your tone frequency sits outside the transmit filter, it arms but warns you loudly that nothing will go out. While armed, every key-down announces that the tone is riding your transmission instead of your voice.

### Noise capture — Ctrl+J, then Alt+Q

Captures a noise profile for PC Spectral NR: three seconds (adjustable, 1 to 5) of what your band sounds like with nobody talking, so the spectral engine knows exactly what to subtract. Find a quiet spot on the band, press `Ctrl+J` then `Alt+Q`, and listen — it announces the start, counts the seconds out loud as they pass, and tells you when the profile is captured and whether Spectral NR is using it. Press `Alt+Q` again mid-capture to cancel. The capture listens to the radio audio playing through this computer, so PC audio has to be on — if it isn't, the capture says so instead of pretending. A finished capture saves itself and comes back on your next connect; naming and managing profiles lives in the Noise Profiles dialog (Slice menu, DSP, PC Noise Reduction). The full story is on the PC-Side Noise Reduction help page.

### Copying what the app said — Ctrl+J, then Ctrl+C

Every so often the app says something you want to keep — a QSO signal report to
paste into your log, a fault message to send to somebody who can help, the
station conditions at the moment something went wrong. This copies it to the
clipboard.

It copies whichever message the history walk is sitting on, so the usual move is
to walk to the one you want first: `Ctrl+F4` steps back through the last ten
things the app said, `Ctrl+F5` comes forward again if you go too far, and then
`Ctrl+J`, `Ctrl+C` copies the one you are on. Press it without walking anywhere
and you get the most recent message, which is what you want most of the time.

Walking normally forgets where you were after about six seconds, but copying does
not — you can walk back, think about it, and still copy the message you actually
heard rather than whatever the timer reset you to.

It says "Copied" so you know it worked. A clipboard is invisible, and a copy that
said nothing would be indistinguishable from a key that did nothing. If another
program has the clipboard locked, it tells you that instead.

This works with no radio connected, which is deliberate: what the app said is the
app's, not the radio's, and the moment you most want to paste an error message is
usually right after the radio has gone away.

### QSO signal analyzer — Ctrl+J, then Ctrl+Q

"Is he fading? Is that QSB? Is he coming up?" You can't answer that by
listening to a stream of spoken meter readings — a pattern over time is
exactly what a human can't extract from numbers read one at a time, and the
speech would sit on top of the very signal you're trying to hear. So this one
works like a stopwatch instead: press `Ctrl+J` then `Ctrl+Q` when a station
starts talking, work the contact in silence, and press it again when you want
the answer. You'll hear the story of the signal: "Peaked S 9, fell to S 4,
averaged S 6. Deep fades about every 5 seconds." That's a real signal report
with evidence behind it — the kind of thing that goes straight in your log or
right back on the air.

It runs until you stop it — there's no timer, because a capture that quit
early mid-fade would hand you a confident answer built on half the story. The
safety net is the running-cost machinery: `Ctrl+J` then `Alt+O` will tell you a
capture is going, it speaks up on its own if you leave it running past
fifteen minutes, and closing the app asks about it on the way out.

Every capture saves itself when you stop it. The full report — peak, trough,
average, swing, fade rhythm and depth, trend, how long you transmitted, and
exactly how each number was measured — lives under Tools, then Signal
captures, where you can read it, rename it (a capture named "Weak signal on 40
meters" beats "the one from 9:14" a week later), export it as a web page or
plain text to send to someone, or delete it. Anything the capture could NOT
determine says so in as many words: a ten-second capture doesn't guess at a
fade rhythm, it tells you it was too short to see one.

Your own transmissions are left out of the measurements automatically — while
you're keyed up, the S-meter isn't describing the other station. And if no
readings arrive at all, the report says exactly that, because "no data" and
"a quiet band" should never sound the same.

### CW echo — Ctrl+J, then Alt+E

Ctrl+F4 walks back through the last ten things the app *said*. This is the same idea for the last ten things it *sent in CW* — the slice census, "SL A USB", anything the app keyed at you. Press `Ctrl+J` then `Alt+E` and it re-sends the most recent one. Press it again and you step back another message, and another, wrapping round to the newest when you run off the end.

The two histories are kept apart on purpose. If you're running with speech off and CW notifications on, everything you've heard is in the CW list and nothing is in the speech list, so one key for both would spend most of its presses telling you about messages you never heard.

Two things worth knowing. The prosigns — AS, BT, SK — stay out of the history. They're punctuation, not information, and re-sending "closing" out of the blue tells you nothing you can act on. And "press again to step back" gives you the same generous window the speech version does, but measured from the moment the CW *finishes* rather than from when you pressed. That matters if you run slow code: at 10 words per minute "SL A USB" takes nearly nine seconds to send, and a window that started ticking at the keypress would have expired before you'd finished listening to it.

### Silencing CW — Ctrl, the key you already press

Ctrl has silenced your screen reader since forever — you press it without thinking. It now silences CW notifications too, in the same press. No new key to learn, no separate reflex: one tap of either Ctrl and both channels go quiet, whatever window you're in. Your screen reader still gets the key and still stops its own speech, exactly as before.

While we were at it, CW notifications stopped piling up. Arrow across four slices quickly and you hear the slice you *landed on*, not a recital of everywhere you passed through — a newer message replaces the one still waiting, finishing the character in flight first so you never hear a mangled half-letter. The connect and disconnect prosigns are the exception: BT and the 73 sign-off always play out in full. Some things you don't cut off.

### What is still running — Ctrl+J, then Alt+O

O for "what's on". Press `Ctrl+J` then `Alt+O` and JJ Flexible Radio tells you every expensive thing it currently has switched on, and what each one has cost so far: "Meter stream recording, 218,000 meter lines into the log, and it will still be on the next time you start. The diagnostic log, 1.2 megabytes." If nothing is running, it says that too.

This one exists because sighted operators get it for free. They have a recording light in the corner of the screen, a meter they can watch moving, a panel that's obviously open. We don't, and a switch that stays on across restarts, quietly changes what the app writes to disk, and never says a word about itself is exactly the kind of thing this program is supposed to fix.

There's more to it than the key. If something you left on grows past a sensible size, JJ Flexible Radio now says so on its own — once, when it actually crosses the line, not on a nagging timer. And if you close the app with recording still going, it tells you what's still on before it goes, and offers to turn it off for you on the way out.

### Which build am I on — Ctrl+J, then Alt+V

V for Version, with Alt on it because plain `V` opens the audio layer (it was volume mode for a long while) and isn't moving.

Press `Ctrl+J` then `Alt+V` and JJ Flexible Radio says the version number, whether it's a test build or a release build, and the date it was built: "Version 4.1.16.1024, Debug, built August 27, 2026." That's it — short enough to read straight back to me in an email.

This is the answer to a question that comes up in every single bug report, and until now the only place to find it was Help, About — a dialog you have to go and open, which is a nuisance when you're already in the middle of describing something that just went wrong. Now it's one chord from wherever you are, including from inside a dialog.

The build date matters more than you'd think. File dates lie: by the time a test build has travelled through Dropbox to you, the date on the file is the date it arrived, not the date I built it. The date this key speaks is stamped inside the build itself, so it's the real one no matter how the build reached you.

If you want the whole picture — every component version, the exact commit, where your trace file lives — that's still Help, About, and it's still the right place for it.

One more thing about the JJ layer: it works inside dialogs now. Press `Ctrl+J` in the Audio Workshop — or any other dialog — and the layer answers exactly as it does from Home. The mic check was built with that in mind, since the workshop is precisely where you sit while adjusting mic gain.

### What is on my screen — Ctrl+J, then Alt+W

W for Windows, with Alt on it because plain `W` is the Wideband Noise Blanker.

Press `Ctrl+J` then `Alt+W` and JJ Flexible Radio opens a list of every window on your screen as it was the moment you pressed the key. It tells you how many there are first, then one window per row, and the rows are in the order you'd want them: the window that has the keyboard first, JJ Flexible Radio's own windows next, then everything else. Each row gives the window's title, the program that owns it in plain words where we know it ("Windows File Explorer", "NVDA, your screen reader", "JJ Flexible Radio Access, this program"), and anything worth knowing about its state: that it has the keyboard, that it's a dialog holding the rest of its program until you answer it, that it's waiting behind a dialog of its own, that its program isn't responding, or — the one that deserves its own sentence — that its program has exited and the window is still sitting there anyway. Arrow through it at your own pace, press `F5` or the Refresh button to look again, and Escape when you're done. It changes nothing; it only tells you what's there.

This exists because sighted operators get the answer by looking. Two Explorer windows and a security prompt, and they know instantly which one is talking to them and whether any of it belongs to the program they're using. Your screen reader tells you about the control you're on, which is true and useless for that question — it says "list" or "OK button" and not which window, which program, or whether that program is even still alive. I sat one keystroke away from answering an unidentified file dialog once, and another time I sat in a perfectly healthy Select Radio dialog for minutes convinced the app had frozen, when the truth was that another program had quietly taken the keyboard. A key that answers "what is actually in front of me?" is the missing piece, and it's most useful precisely when something unexpected has appeared and you need to know what it is before you press anything.

About that second story, because it's fixed too and it isn't a key. If one of JJ Flexible Radio's dialogs is up waiting on you, and another program takes the keyboard while you weren't touching anything — no Alt+Tab, no click, nothing; Windows allows this once you've been idle for a few minutes — the app now notices within a few seconds, takes the keyboard back, and tells you what happened: "Another program had taken the keyboard. You are back in Select Radio" — naming the program when it can. It only does this when you were idle. If you went to your email on purpose, it leaves you there, always. It never takes the keyboard away from a password, security or permission prompt. And if something keeps grabbing it back, it stops after two tries rather than fighting all evening — and the window list above will tell you who it was, and when.

## Band Jumping

These keys let you switch bands on your radio instantly. They work in both Classic and Modern tuning. Something that may help you remember which keys do what when it comes to band switches is that you can switch to standard amateur radio bands by pressing F-keys without any modifiers. WARC bands like 30, 17, and 12 meters — plus 60 meters — are accessed by pressing F-keys with the Shift modifier.

- **F3** — 160 meters
- **F4** — 80 meters
- **F5** — 40 meters
- **F6** — 20 meters
- **F7** — 15 meters
- **F8** — 10 meters
- **F9** — 6 meters
- **Shift+F3** — 60 meters
- **Shift+F4** — 30 meters
- **Shift+F5** — 17 meters
- **Shift+F6** — 12 meters
- **Alt+Up** — Next band up
- **Alt+Down** — Next band down
- **Alt+Shift+Up** — 60m channel up (when on 60 meters)
- **Alt+Shift+Down** — 60m channel down (when on 60 meters)

## Radio Control (Classic and Modern Tuning Modes)

These keys work when you're in either Classic or Modern tuning mode:

- **F2** — Go to Home (this is where you adjust frequencies or other radio options — see more information about the JJ Flexible Home below)
- **Ctrl+F** — Set frequency (direct entry)
- **Ctrl+S** — Read the S meter, or forward power in watts while transmitting
- **Ctrl+Shift+F** — Toggle the frequency speech readout on/off
- **Ctrl+Alt+F** — Speak the RX filter values
- **Ctrl+Shift+C** — Clear RIT offset
- **Alt+Z** — Activate the CW zero beat option (requires an SDR-Plus subscription)
- **Ctrl+P** — Adjust audio panning
- **Ctrl+Shift+Up** — Raise the active slice's volume.
- **Ctrl+Shift+Down** — Lower the active slice's volume.
- **Ctrl+Shift+Left** — Pan the active slice to the left.
- **Ctrl+Shift+Right** — Pan the active slice to the right.

These four default shortcuts work in the main window in either tuning mode, including Home's field groups and the meters. They adjust the setting in ten-point steps and announce the new value. Text boxes, including the read-only waterfall, keep these arrow combinations for their own keys. Dialogs and the Logging radio pane keep their own keys. Search for “slice volume” or “slice pan” in the Command Finder to find the four commands.

- **Ctrl+Shift+T** — Toggle the tune carrier on/off
- **Ctrl+T** — Start an automatic tuning unit (ATU) tune cycle
- **Ctrl+Alt+M** — Toggle meter tones on or off. The same switch as Ctrl+J then Ctrl+T, and it now says the same thing either way
- **Ctrl+Alt+P** — Cycle the meter tone preset (RX, TX, Full Monitor)
- **Ctrl+Alt+V** — Speak the current meter values
- **Shift+M** — Mute or unmute every slice at once
- **Shift+Comma** — Release every slice except the one you are on
- **Escape** — Collapse the field group you're in, or return to Home
- **Double tap Escape (quickly)** — Collapse all open field groups and return to Home

### TX Filter Sculpting

- **Ctrl+Shift+[** — Move the TX filter low edge down
- **Ctrl+Shift+]** — Move the TX filter low edge up
- **Ctrl+Alt+[** — Move the TX filter high edge down
- **Ctrl+Alt+]** — Move the TX filter high edge up

These step by the same width-chosen ladder everything else that moves a filter edge uses — 50 hertz for an ordinary transmit filter — so an edge moves the same distance whether you come at it from here, from the Radio menu's TX Filter submenu, or from inside the filter layer. They used to have a step of their own.

### Push to Talk

These work while your focus is in the JJ Flexible Home or in Home's field groups (the DSP, Audio, Receiver, Transmission, and Antenna expanders) — so you can key up while you're riding Mic Level without tabbing back to Home first:

- **Ctrl+Space** — Push to talk — transmit while held
- **Shift+Space** — Toggle a transmit lock on or off
- **Escape** — Stop transmitting (while a transmit lock is on)

`Ctrl+Space` also keys the radio from the app's own dialogs, such as Settings. [PTT and Transmission](PttAndTransmission.md) explains the callsign requirement, the refusal while another station is transmitting, and using the transmit lock for a long transmission under JAWS or NVDA.

### RX Filter Adjustment

The bracket keys shape your receive filter from anywhere in the radio modes:

- **[ or ]** — Widen the filter: [ moves the lower edge down, ] moves the upper edge up
- **Shift+[ or Shift+]** — Slide the passband left or right
- **Ctrl+[ or Ctrl+]** — Squeeze or pull both filter edges
- **Alt+[ or Alt+]** — Cycle filter presets
- **[[ or ]] (double-tap)** — Enter single-edge adjust mode — brackets then move just that edge, Escape exits

## Notes on the JJ Flexible Home

Press `F2` to reach JJ Flexible Home. These tuning keys work throughout the main window in Classic tuning mode and Modern tuning mode, including every field on the Home slice row:

- `Ctrl+Up` and `Ctrl+Down` tune up or down by the coarse step.
- `Shift+Up` and `Shift+Down` tune up or down by the fine step.

Lists, grids, trees, combo boxes and text boxes keep their own arrow-key actions, as do Home group controls that adjust a value or cycle through choices. The Frequency field on the Home slice row still uses these pairs for tuning. Dialogs and the Logging radio pane keep their own keys. The Command Finder and Hotkey Editor show these chords beside **Tune up by your coarse step**, **Tune down by your coarse step**, **Tune up by your fine step** and **Tune down by your fine step**.

`Page Up` and `Page Down` on slice-row fields other than Slice and Slice Operations announce "The default pan keys are Ctrl+Shift+Left and Ctrl+Shift+Right. Press the JJ key, A, then P for the audio layer." The Slice and Slice Operations fields use those keys to change pan, as described in their sections.

An unassigned modifier combination with `Up` or `Down` on the slice row announces that the key does nothing on the current field. `Ctrl+Shift+Up` and `Ctrl+Shift+Down` change the active slice's volume, while `Ctrl+Shift+Left` and `Ctrl+Shift+Right` change its pan. The two Slice list arrow settings govern plain `Up` and `Down` on their respective fields. Home value controls still use `Shift+Up` and `Shift+Down` for their own fine steps. The four slice-audio shortcuts follow the exceptions in “Radio Control (Classic and Modern Tuning Modes)”.

The following letter and punctuation keys also work across Home, except where a field has its own meaning for the key:

- **M** — Toggle mute on the active slice
- **V** — Cycle to the next slice (except on the VOX field, where V toggles VOX — the letter belongs to the field that owns it)
- **R** — Toggle RIT on/off
- **X** — Toggle XIT on/off
- **Q** — Toggle squelch on/off
- **=** — Transceive current slice (set both RX and TX to this slice)
- **. (period)** — Create a new slice
- **, (comma)** — Release the current slice
- **`Shift+S`** — Speak both coarse and fine step sizes in Modern tuning mode. Classic tuning mode announces that this key does nothing on the current field; `Ctrl+Up` and `Ctrl+Down` still use the coarse step, and `Shift+Up` and `Shift+Down` still use the fine step.
- **Shift+M** — Mute or unmute every slice at once
- **Shift+Comma** — Release every slice except the one you are on
- **?** — Speak the keys for the field you're on

Period and comma work on the Frequency field too, and there they go by what you are doing. Before you type a digit, they are the slice keys like everywhere else. Once you have typed a digit you are entering a frequency, so the period is the decimal point and the comma is a thousands separator: type 14.2 and press Enter and you are on 14.200, or type 14,225.000 in kilohertz and you are on 14.225. A period with no digit in front of it is never a decimal point, so for a frequency under one megahertz, type the zero first: 0.5, not .5.

Navigation along the Home slice row uses `Left` and `Right` to move between fields, or between digits in a position-sensitive field. `Home` moves to the first field, except on the Slice field, where `Home` centers the pan. `End` moves to the last field.

No letter on the Home surface is ever silent. Press a letter that isn't bound on the field you're on and JJ Flexible Radio says so — "S does nothing on the Volume field" — and points you at Shift slash, which speaks the keys that do work right there. With no radio connected, these keys answer "No radio connected" instead of pretending to be broken.

That promise covers Shift and Ctrl too. A letter with a modifier held is never mistaken for the plain letter: on the Slice field, A selects slice A, while Shift+A and Ctrl+A do only what they are bound to — and if that is nothing, you hear "Control A does nothing on the Slice field." Alt plus a letter belongs to the menus and the mode keys, so Home leaves it alone.

## JJ Flexible Home — Slice Field Keys

When focused on the Slice field specifically:

- **Space** — Cycle to the next slice (wraps around)
- **`Up` / `Down`** — Switch slices in the configured slice arrow direction by default. Check **Tune with Up and Down on the Slice field** in Settings, **Accessibility**, **Slice list** to tune by the coarse step instead. `Ctrl+Up` and `Ctrl+Down` always use the coarse step; `Shift+Up` and `Shift+Down` use the fine step.
- **0-9 or A-H** — Jump directly to the desired slice by number or letter (you'll hear "not created" if it doesn't exist yet, and "no such slice" for a number past what any radio holds)
- **T** — Make this slice the TX slice
- **. (period)** and **, (comma)** — Create a new slice, or release the current one. These work from every Home field now, not just this one; see the keys above
- **`Page Up`** — Pans fully right.
- **`Home`** — Centers the pan.
- **`Page Down`** — Pans fully left. These pan keys work regardless of the arrow-tuning checkbox.

`Ctrl+Shift+Up` and `Ctrl+Shift+Down` raise and lower the active slice's volume. `Ctrl+Shift+Left` and `Ctrl+Shift+Right` pan in steps. Use `Home` to center the pan directly from this field.

## JJ Flexible Home — Slice Operations Field Keys

The Slice Operations field provides tuning, slice selection and mute controls:

- **`Up` / `Down`** — Tune by the coarse step by default. Clear **Tune with Up and Down in Slice operations** in Settings, **Accessibility**, **Slice list** to adjust slice volume instead. `Ctrl+Up` and `Ctrl+Down` always use the coarse step; `Shift+Up` and `Shift+Down` use the fine step.
- **Space** or **M** — Mute or unmute this slice
- **A-H** — Jump directly to that slice
- **T** — Set the currently selected slice to transmit (TX)
- **=** — Transceive the currently selected slice

`Page Up` and `Page Down` move pan right or left in steps. `Ctrl+Shift+Right` and `Ctrl+Shift+Left` make the same pan adjustments, and `Ctrl+Shift+Up` and `Ctrl+Shift+Down` raise and lower slice volume. These pan and volume keys work regardless of the arrow-tuning checkbox. **Slice arrow direction** applies to plain arrows when they switch slices on the Slice field.

There is deliberately no explicit "unmute" key here any more — the old S for "sound" mostly announced a state the slice was already in, so it read as a dead key and it's gone. M silences a slice fast without you having to know its current state, and Space toggles, which covers unmuting.

## JJ Flexible Home — Mode Field Keys

The Mode field sits after the S Meter, in both Classic and Modern tuning, and shows the active slice's mode. Arrow to it to hear the mode; change it right there:

- **Space** or **Up** — Next mode
- **Down** — Previous mode

These go through the same list as Alt+M and Alt+Shift+M, so you hear the new mode the same way.

## JJ Flexible Home — S Meter Field Keys

On the S Meter field, press **Space** to hear the current signal reading. While transmitting, Space speaks forward power instead. The reading uses the S-units or dBm you selected for this radio; `Ctrl+J`, then `Ctrl+S` switches between them.

## JJ Flexible Home — Squelch and Squelch Level Field Keys

On the Squelch field, Space, Up, Down, or Q all toggle squelch on and off. On the Squelch Level field:

- **Up / Down** — Raise or lower the squelch level
- **Q** — Toggle squelch on/off

## JJ Flexible Home — Split and VOX Field Keys

On the Split field:

- **Space, Up, or Down** — Toggle split mode
- **P** — Toggle split on or off (the same P that toggles split from the Frequency field, in both tuning modes)
- **S** — Turn split on
- **T** — Show the transmit frequency

The VOX field's `Space`, `Up`, `Down` and `V` toggle VOX, or CW break-in in CW mode. The app checks for an operator callsign when turning either one on if **Require a callsign to transmit** is checked in **Tools**, **Settings**, **License**. Enter the callsign under **Operators** on the **Radio** menu. The callsign check allows either one to be turned off. The radio's own controls work independently of this check.

Heads-up for long-time users: V used to cycle slices on the VOX field, like it does everywhere else in Home. It doesn't any more — standing on VOX and pressing V now toggles VOX, which is what your fingers meant. V still cycles slices from every other field, and the Slice field is always there for moving between slices.

## JJ Flexible Home — Frequency Field Keys (Classic tuning mode)

When focused on the Frequency field in Classic tuning mode:

- **`Up` / `Down`** — Tune by the digit under the cursor.
- `Ctrl+Up` and `Ctrl+Down` tune up or down by the coarse step, independently of the cursor position.
- `Shift+Up` and `Shift+Down` tune up or down by the fine step, independently of the cursor position.
- **U / D** — Same as Up and Down
<!-- DRAFT (#1429), awaiting Codex's words: the four lines below are the one tuning model's typed change, written as the minimum the key inventory's test needs. -->
- **Digits** — Type over the digit under the cursor; the change applies after a pause or on Enter
- **Enter** — Apply a typed change now
- **Escape** — Cancel a typed change
- **Period / Comma** — Do nothing on this field
- **Delete** — Set the digit under the cursor to zero; press twice quickly to clear the field and type a whole frequency
- **Backspace** — Set the digit to the left of the cursor to zero and move onto it
- **K** — Round to the nearest kilohertz
<!-- DRAFT (#1429), awaiting Codex's words: amounts, the minimum the key inventory's test needs. -->
- **Plus / Minus** — Turn amounts on, adding or subtracting: digits then tune by that many of the place under the cursor
- **Shift+Minus** — Underscore: turn amounts off (so does 0 typed as an amount's first digit)
- **F** — Speak the current frequency
- **P** — Toggle split on or off
- **T** — Toggle showing the transmit frequency

Heads-up for long-time users: split used to be S here, and S only turned it on. Split is P now, it toggles both ways, and it's the same P on this field in Modern tuning — S belongs to the step-size keys there, and one letter meaning two different things depending on your tuning mode was a trap.

Press Ctrl+F1 on the Frequency field for the live picture: it confirms Classic mode is active, names the digit your cursor is sitting on, reads this key map, and names the key that switches to Modern tuning.

## JJ Flexible Home — Frequency Field Keys (Modern tuning mode)

When focused on the Frequency field in Modern tuning mode:

- **Up** — Tune up by your coarse step
- **Down** — Tune down by your coarse step
- `Ctrl+Up` and `Ctrl+Down` also tune up or down by the coarse step.
- **Shift+Up** — Tune up by your fine step
- **Shift+Down** — Tune down by your fine step
- **Alt+Left** — Make your coarse step smaller
- **Alt+Right** — Make your coarse step larger
- **Shift+Left** — Make your fine step smaller
- **Shift+Right** — Make your fine step larger
- **Digits** — Type a frequency, then Enter to apply
- **F** — Speak the current frequency
- **S** — Choose both step sizes from a list
- **Shift+S** — Speak both your coarse and fine step sizes. In Modern tuning this works from every Home field, not just this one
- **P** — Toggle split on or off

There's one rule under all four arrow pairs, and it's worth learning once: **up and down tune, left and right size, and adding Shift makes it fine instead of coarse.** Up and Down move the frequency by your coarse step; Shift with them moves by your fine step. Left and Right change the step sizes themselves — Shift for the fine step, Alt for the coarse one. Left is always smaller, Right is always larger.

Alt is on the coarse pair rather than Shift because plain Left and Right already move your cursor across the Home fields, in both tuning modes, and that isn't going anywhere.

The sizes follow the operator's own coarse and fine lists, remembered across application restarts and radio changes. The starting coarse list contains 500 hertz, then 1, 2, 5 and 10 kilohertz; the starting fine list contains 1, 5, 10, 50 and 100 hertz. Neither list wraps: the smallest and largest steps are announced at the ends.

Press `S` to choose both step sizes or edit the available lists. `Enter` in a new-step box adds the typed step and leaves the window open. **OK** keeps the choices and list edits; **Cancel** or `Escape` discards changes made in the window. Settings, **Tuning** shows the same lists for choosing steps. See [Tuning Steps](TuningSteps.md) for adding, removing and restoring entries.

Press Ctrl+F1 on the Frequency field for the live picture: it confirms Modern mode is active, speaks your actual coarse and fine step values, reads this key map, and names the key that switches to Classic tuning.

## JJ Flexible Home — Offset Field Keys

In FM, the Offset field changes your transmit frequency by the offset you set.

- **Space**, **Up**, or **Down** cycles through simplex, positive, and negative.
- **Plus** selects a positive offset. **Minus** selects a negative offset.
- **Digits** enter a whole number of kilohertz, from 1 to 99,999. Press **Enter** to set the size with the current direction. Press **Plus**, **Minus**, **Space**, **Up**, or **Down** to set the size and select a direction in the same press.
- **Escape** cancels the size you are typing. Moving to another field also cancels it.

If the slice has no offset size, the default is 100 kilohertz on 10 meters, 600 kilohertz on 2 meters, and 5 megahertz on 70 centimeters. On 6 meters, set the size yourself. With no size set, a direction request on 6 meters leaves the slice simplex.

## JJ Flexible Home — RIT and XIT Field Keys

When focused on the RIT or XIT field, the digits 1, 2, 3, and 4 enter a quick scale-adjust mode for offset tuning. It lets you follow a drifting correspondent without having to navigate through decade fields:

- **1** — Enter scale-adjust mode at 1 Hz
- **2** — Enter scale-adjust mode at 10 Hz
- **3** — Enter scale-adjust mode at 100 Hz
- **4** — Enter scale-adjust mode at 1 kHz
- **Up / Down** — Apply the chosen scale to the offset — or, outside scale-adjust mode, adjust by the digit under the cursor
- **5–9** — Type a digit at the cursor position (legacy field behaviour)
- **Space** — Toggle RIT or XIT on/off
- **+ / -** — Make the offset positive or negative
- **=** — On the RIT field only: copy RIT to XIT
- **0** — Exit scale-adjust mode
- **Escape** — Exit scale-adjust mode
- **R or X** — Toggle RIT or XIT off — also exits scale-adjust mode

You'll hear a rising mode-enter tone when scale-adjust starts and a descending mode-exit tone when it ends. The mode is also exited automatically when you navigate to a different field — there's no inactivity timeout to surprise you mid-QSO.

## JJ Flexible Home — Transmit Slice Field Keys

The Transmit slice field sits after VOX and shows which slice keys the radio ("-" when none does). These keys work while it has focus:

- **Space or T** — Set transmit to the active slice (the same T that does this on the Slice field)
- **Up / Down** — Move transmit to another slice
- **A–H** — Set the transmit slice by letter
- **Delete or Backspace** — Clear the transmit slice (no slice keys the radio — a soft transmit lockout)

On a receive-only connection these keys speak a refusal instead of acting silently. The same controls live in the Slice menu under Transmit Slice.

## JJ Flexible Home — Mute and Volume Fields

On the Mute field, Space or M toggles mute. It sits after XIT in both Classic and Modern tuning, so you can arrow to it and hear whether the slice is muted without changing anything. The Volume field sits right after Mute, in both Classic and Modern tuning: arrow to it to hear the slice's volume, and press Up or Down to change it.

`Ctrl+Shift+Up` and `Ctrl+Shift+Down` also change the active slice's volume on this field. `Ctrl+Shift+Left` and `Ctrl+Shift+Right` adjust pan from here.

## Mode Switching

- **Alt+M** — Next mode (cycles through available modes)
- **Alt+Shift+M** — Previous mode
- **Alt+Shift+U** — Switch to Upper Side Band (USB)
- **Alt+Shift+L** — Switch to Lower Side Band (LSB)
- **Alt+Shift+C** — Switch to CW mode
- **Alt+Shift+A** — Switch to AM mode
- **Alt+Shift+F** — Switch to FM mode
- **Ctrl+J, M, then D** — Switches to Digital USB (DIGU) mode; USB means Upper Side Band.
- **Ctrl+J, M, then Shift+D** — Switches to Digital LSB (DIGL) mode; LSB means Lower Side Band.

## Audio Controls

Volume, headphone level, and line-out level live in the Audio expander. Press `Ctrl+Shift+U` to open the Audio expander, then arrow to the level you want and use Up / Down (or Page Up / Page Down for big jumps, Home / End for minimum / maximum, and Enter to type an exact value).

`Ctrl+Shift+Up` and `Ctrl+Shift+Down` adjust the active slice's volume in ten-point steps. `Ctrl+Shift+Left` and `Ctrl+Shift+Right` adjust its pan by the same amount. Use the Audio expander or **PC Audio Levels** for the computer's output level.

The Audio menu's **PC Audio Levels** and **On-Radio Levels** items each open a dialog with the same riding keys — Up / Down to nudge, Shift + Up / Down for steps of one, Page Up / Page Down for big jumps, Home / End for the ends, Escape to close. The dialog stays open while you adjust, which is the point.

The previous `Alt+Page Up`, `Alt+Shift+Page Up`, and `Shift+Page Up` shortcuts (and their `Page Down` counterparts) no longer adjust audio. The slots are reserved on purpose so a future feature can claim them deliberately.

Two rows on the Audio menu start with "Audio", which is one row too many for a single letter to sort out. So Audio Workshop now has a mnemonic of its own: with the Audio menu open, `A` goes to **Audio Devices** and `W` goes to **Audio Workshop**. Nothing is renamed, and `Ctrl+Shift+W` still opens the workshop from anywhere without visiting the menu at all. **Check Your Audio** sits right after it, and `C` reaches it, since nothing else on the menu starts with C.

## Audio Workshop

These keys are active anywhere inside the Audio Workshop window (`Ctrl+Shift+W` opens it). They are workshop-only accelerators; they do not work from other JJ Flexible windows or other programs.

- **Ctrl+S** — Save an audio preset
- **Ctrl+O** — Load an audio preset
- **Alt+E** — Export a preset to a file you can share
- **Alt+I** — Import a preset from a file (it joins your saved presets — nothing changes on the radio until you load it)
- **Alt+R** — Reset the TX audio chain to defaults
- **Alt+C** — Open the Check Your Audio tool, the same window `Ctrl+J`, then `Alt+C` opens from anywhere
- **F6 / Shift+F6** — Move between the sections in the current category and hear each section's name. The keys wrap at both ends and skip hidden sections
- **Ctrl+Tab / Ctrl+Shift+Tab** — Move between workshop categories. Use F6 to move among the sections within the selected category

The **Close** button, last in the tab order, closes the workshop the way its title bar does: a check running in the Check Your Audio tool carries on.

The Audio Check used to live here, on the Hear Yourself category, with `Ctrl+Enter` to start it and a two-press Escape. It has a window of its own now, the Check Your Audio tool, and those keys went with it. The **Check your audio** button at the end of the workshop's toolbar opens it.

Inside the Load Preset picker, the `Delete` key (or the Delete button) deletes the preset you're on — it asks before doing anything, and deleting never touches the radio.

A note for anyone whose fingers learned the old way: Save Preset used to respond to its `Alt+S` button mnemonic, which also swallowed `Alt+Shift+S` — the Speak Transmit Status key that works anywhere inside JJ Flexible — while the workshop was focused. That mnemonic is gone; `Ctrl+S` is the Save key now, and the transmit status query is no longer blocked by the workshop.

## Check Your Audio tool

These keys work anywhere inside the Check Your Audio tool (`Ctrl+J`, then `Alt+C` opens it, and so do the Audio menu and the button in the Audio Workshop). They do not work from other windows.

- **Ctrl+Enter** — Start the check with the method shown, or stop the one that's running
- **Escape** — While a check is transmitting, the first press unkeys and stays in the window; press again to close. Escape never leaves you transmitting. While the check of this computer's microphone is listening, the first press stops it and you hear the verdict; press again to close
- **Control**, pressed and let go on its own, during the countdown — Skip the rest of the count and transmit now. Escape, Start and `Ctrl+Enter` during the count still stop the check without transmitting. Control is only a skip when no other key goes with it, so `Ctrl+Enter` stays a stop. A screen reader command pressed with Control during the count, such as one of NVDA's, can also skip it, because the screen reader keeps the rest of its command to itself
- **F6 / Shift+F6** — Move between the sections of the window and hear each section's name. The keys wrap at both ends and skip hidden sections

- **Down Arrow / Up Arrow** on the method — The next method, or the one before. The methods run in order from checking whether Windows hears your microphone to the most involved, and do not wrap: you hear the boundary sound as you arrive at the first or the last method, and a further press there stays put and plays the sound alone
- **Home / End** on the method — The first method, or the last

Focus lands on the method when the window opens, and `Shift+Tab` from there reaches the Start button. The **Close** button, last in the tab order, closes the window the way its title bar does, which stops a running check and puts back what it changed.

## Transmit tests

The transmit tests (Tools, then Fix) key your radio on purpose, so the way out matters more here than anywhere else in the app.

**Escape** stops the test. While the carrier is up it drops it first and asks questions afterwards — no confirmation stands between you and stopping your own transmission. The Stop everything button at the top of the page does the same thing — it stops whatever is happening right now, transmit included, which is why it isn't called plain "Stop".

Leaving the tests is a separate decision, and it's never silent once you've recorded anything: press Escape with nothing running, or close the window, and you choose what happens to the run — keep going, exit without saving, or stop and pick it up later from View or resume saved test runs on the Fix menu. The run saves itself as it goes, so stopping part-way loses nothing you've already measured.

Escape reaches the transmitter even while a test is mid-measurement and the window is busy, and it tells you what happened: an alert tone the moment you press, then either "Transmit stopped" or — if the radio didn't obey — that it still says it's transmitting and you should switch it off at the front panel. Those two are deliberately different sentences, because a stop that failed must never sound like one that worked.

## Scanning

Scanning commands mostly live in the Command Finder these days. Stopping a scan has a key out of the box; you can give the others keys in the Hotkey Editor:

- **Ctrl+Z** — Stop scan

Start scan, saved scan, and memory scan have no default keys — find them in the Command Finder (`Ctrl+/`), or bind your own keys in Tools → Hotkey Editor.

## DX and Spotting

- **Ctrl+Alt+R** — Open Reverse Beacon Network

## Messages

Your messages — a CQ, your exchange, a sign-off — live in one list, and one key sends each of them whatever mode the radio is in. By convention they sit on `Ctrl+1` through `Ctrl+9` and `Ctrl+0`; the editor offers the next free one of those when you add a message, and you can press any other free key instead.

A message can carry CW text, a recording, or both. In CW the key hands the text to the radio's keyer. In a voice mode it sends the recording in place of your microphone: the radio keys, the recording goes out, and the radio unkeys when it ends. If you are already transmitting — holding PTT, or on VOX — the recording simply replaces your microphone for its length and your microphone comes back afterwards. Press the same key again to pause a recording where it is, and once more to carry on from there; Escape stops it. A message that has nothing for the mode you are in says so rather than doing nothing.

Recordings come from your recordings folder, the same one the Audio Workshop records into, so a take you made there is ready to choose with no extra step. To add, change or remove messages, open Tools, then Manage Messages. Each message has a label, the key that sends it, its CW text and its recording; a key already used by something else is refused, so pick a free one. The list is where you land: arrow through your messages, Tab to reach the Add, Update, Delete and Close buttons, and press Escape to close. Every change is saved as you make it, so there is nothing to confirm on the way out. With no messages yet, the list says so. Ctrl+F1 on the list says all of this again whenever you want it; nothing is read out when you simply land there.

## Logging Mode

Press `Ctrl+J`, then `Ctrl+L` to enter Logging mode, and press it again to leave. The keys below work in Logging mode, whether or not focus is in the logging pane. The field keys open the full log entry form at the named field. Some keys that do something different in Radio mode (like Alt+C and Alt+D) switch to logging functions here.

- **Alt+C** — Open the full log entry form at the Call field
- **Alt+T** — Open the full log entry form at the His RST field
- **Alt+R** — Open the full log entry form at the My RST field
- **Alt+N** — Open the full log entry form at the Name/Handle field
- **Alt+Q** — Open the full log entry form at the QTH field
- **Alt+S** — Open the full log entry form at the State field
- **Alt+G** — Open the full log entry form at the Grid field
- **Alt+E** — Open the full log entry form at the Comments field
- **Alt+D** — Set date/time to now
- **Ctrl+W** — Save/finalize QSO
- **Ctrl+N** — Open a new entry in the full log entry form
- **Ctrl+Shift+F** — Search log
- **F6** — Switch between log panes
- **Ctrl+Shift+N** — Log characteristics dialog
- **Ctrl+Alt+L** — Open full log entry form

Log statistics has no default key — press `Ctrl+J` then `Alt+L` to hear your stats, or bind a key in the Hotkey Editor.

The radio pane inside the logging view has its own tuning keys: Up and Down tune by one step, Shift+Up and Shift+Down tune by ten steps, Left and Right change the step size, and Ctrl+F enters a frequency directly.

## ScreenFields Quick Access

The ScreenFields panel has five expandable categories you can toggle open and closed instantly:

- **Ctrl+Shift+R** — Receiver
- **Ctrl+Shift+N** — DSP
- **Ctrl+Shift+U** — Audio
- **Ctrl+Shift+X** — Transmission
- **Ctrl+Shift+A** — Antenna

**Tip:** Each category expands to show its controls. Press the hotkey again to collapse it. Remember that you can also collapse any field group by pressing Escape. Press Escape twice quickly to close all field categories. `Ctrl+Tab` and `Ctrl+Shift+Tab` move between categories and the Home slice strip, whether the categories are open or closed.

## View Controls

- **Ctrl+Shift+F3** — Move focus to the received text box
- **Ctrl+Shift+F4** — Move focus to the CW send text box
- **Ctrl+Shift+F5** — Move focus to the CW send text box (currently the same as Ctrl+Shift+F4 — a distinct direct-keying mode is planned for a future release)

## Radio Selector

These keys are active in the Select Radio dialog — the window that opens at startup and whenever you connect to a radio. They are dialog accelerators: they work only while the selector is open.

- **Enter** — Connect to the selected radio along its preferred connection path, announcing the account for a SmartLink connect. If the path needs SmartLink and this session has not looked yet, one Enter signs in, finds the radio, and connects — no second press. On a radio that uses a different SmartLink account, it switches to that account and refreshes the list
- **F2** — Speak which halves of the list have loaded — local and remote — and how many radios are online right now
- **Up / Down arrow** — Move through the radio list. Arrows stay inside the list at both ends
- **Tab** — Leave the radio list. Shift+Tab returns you to the row you left
- **Applications key, or Shift+F10** — Open the radio's context menu: Connect, Connect Locally, Connect over SmartLink, Default Connection Path, Add or Remove Favorite, Auto-Connect Settings, Preferred Account, and Show Remote Radios (Refresh Remote List once they are listed)
- **Alt+N** — Connect
- **Alt+L** — Low bandwidth for the selected radio
- **Alt+P** — Connection path for the selected radio — Automatic, Local network first, or SmartLink first. Saved with the radio; Connect tries the chosen path first and falls back to the other, saying so
- **Alt+S** — Opens the SmartLink account choice. The label follows the saved accounts: **Sign in to SmartLink**, **SmartLink Account**, or **Switch Account**. **Switch Account** opens the **SmartLink Accounts** dialog. Select **Cancel** or press `Escape` to return to the radio list.
- **Alt+T** — Test the connection to the selected radio
- **Alt+A** — Auto-connect settings for the selected radio
- **Delete** — Take the selected radio off your list. It always asks first, and the choice it offers you starts on the one that deletes nothing — see below
- **Alt+C, or Escape** — Cancel and close the selector

**About the Delete key and what it asks you.** Delete opens a confirmation with
two choices: remove the radio from the list only, which keeps every setting you
have for it, or remove the radio and its settings, which cannot be undone. The
safe one is chosen for you before you touch anything, and that is deliberate —
it is what makes a bare Delete keypress safe in the first place.

Both choices are on the Tab ring. That is worth saying because until Sprint 32 they were not: the pair counted as a single stop, so Tab landed on the safe choice and the next Tab went straight to the Remove button. If you tabbed, you never met the second option at all. Now Tab visits each in turn — press Space to take the one you land on — and Up and Down arrow move between them and choose as they go.

**Heads-up: Alt+R is retired.** The Remote button is gone — Connect now opens SmartLink by itself whenever a radio's connection path asks for it, so the button had one job left, showing the remote list, and that lives in the context menu as Show Remote Radios / Refresh Remote List (Shift+F10 on the radio list). If Alt+R was in your fingers, Shift+F10 then R gets you the same list.

## Moving between categories in Settings and the Audio Workshop

Settings holds eleven categories and the Audio Workshop holds several, so both windows navigate the same way — the way NVDA's own settings dialog does. There is a list of categories down the left-hand side, and the category you pick fills the rest of the window.

- **Ctrl+Tab** moves to the next category and **Ctrl+Shift+Tab** to the previous one. Both work from anywhere in the window, including from inside a text box, so you never have to find your way back to the list first.
- Either one puts you **on the list**, so you hear the category's name and where it sits — "Network, 5 of 11". Tab from there moves into the category's own controls.
- Both wrap. Past the last category you are on the first; before the first you are on the last.
- **Up and Down arrow** move through the list in the ordinary way when you are sitting on it.
- Plain **Tab** is still plain Tab. It moves through the controls of the category you are on and never changes category by itself.
- Settings opens on the list rather than on a button, so the first thing you hear is where you are and what else there is.

Inside Settings and the Audio Workshop, **F6** and **Shift+F6** then move between the sections of whichever category you are on, and say the section's name. Categories are the big divisions, sections are the groups within one. Tabbing into a section says its name too.

If you knew the old tab strip: it is gone, and the list replaces it. Nothing you could reach before is out of reach — the same categories, in the same order, with a key that works from anywhere instead of only when the strip happened to have focus.

## Commands With No Default Key

Some commands ship without a key, and it is worth knowing that this is not one list but several. Every one of them runs from the Command Finder (`Ctrl+/`), and you can give any of them a key of your own in Tools → Hotkey Editor.

**Already have a key, just not their own one.** These answer to the JJ key, so
you may not need to bind anything: show memories (`Ctrl+J`, `Alt+M`), log
statistics (`Ctrl+J`, `Alt+L`), toggle meter tones (`Ctrl+J`, `Ctrl+T`), PC audio on/off
(`Ctrl+J`, `A`, then `Ctrl+P`, inside the audio layer), echo recent CW (`Ctrl+J`, `Alt+E`), and speak the version and
build (`Ctrl+J`, `Alt+V`). Speak TX filter width used to be `Ctrl+J`, `F`; that
letter is the filter layer's door now. Press `T`, then `S` inside that layer to
hear the transmit filter, or use Read TX Filter in the Radio menu, under Transmit, then TX Filter.

**Live somewhere better than a key.** Audio devices, ATU memories, and reboot
radio open from menus. Transmit controls open from the Command Finder. Reboot is deliberately kept off a chord: it
interrupts everyone on a MultiFlex radio, and the confirmation naming the other
stations connected is the point of the slower route. Operator alarms — the
dialog where you set a line on PA temperature or supply voltage and get a
warning when a reading crosses it — opens from the Tools menu, and the Command
Finder finds it by "alarm", "temperature", "voltage" or "warning". It has no
default key; if you check your alarms often, give it one in Tools → Hotkey
Editor.

**Waiting in the Command Finder on purpose.** Start scan, saved scan,
collect debug info, start audio check, and undelivered details.
Most of these are either rare, or better reached where you already are — the
Audio Check has `Ctrl+Enter` inside the Check Your Audio tool, which is where you are
when you want it, and `Ctrl+J`, `Alt+C` opens that window from anywhere. Undelivered details is the odd one out: it is new, and it has
no key yet because which chord it deserves is still being decided rather than
because it does not want one. It opens the list of things the radio told you
that did not land — a warning that got cut off, something that arrived while
your screen reader was busy, anything you asked to be quiet — and it opens with
no radio connected and with a radio that has just dropped, which is the point,
because that is exactly when you go looking for something you think you missed.
The Status dialog (`Ctrl+Alt+S`) has a button for it that is always there,
whether or not a radio is on the other end. Bind a key of your own in the
Hotkey Editor if you want one now.

**Deliberately empty.** The six audio-level slots (`Alt+Page Up` and friends)
are held open rather than reassigned, so a future feature has to make its case
before claiming them. Audio levels live in the Audio expander (`Ctrl+Shift+U`)
and the audio layer (`Ctrl+J`, `V`).

**Honestly unbound.** Memory scan and speak frequency each once claimed a chord
that another command was quietly eating first. Rather than leave a key listed
that never worked, they have none — and the `F` key on the Frequency field
speaks the frequency, which was the working route all along.

The remaining log fields — log file name, log mode, log rig, and log antenna — are in the full log entry form, where Tab reaches them.

## Audio Devices dialog

These work only while the Audio Devices window is open.

- **Alt+M** starts or stops the microphone check.
- **Alt+L** speaks the current reading — level, verdict and loudness — from
  anywhere on the page. This is the one you want while setting your level: it
  means you can sit on the input-level slider, adjust, talk, and hear the
  result without ever tabbing away and losing your place.
- **Alt+S** shows every sound endpoint, every audio system at once, with the
  audio system named on each row. Off by default, which is when the lists hold
  only the audio system you chose at the top of the dialog and only devices you
  could actually talk into. It is also how you put your microphone on one audio
  system and your receive audio on another.
- **Alt+R** refreshes the device list.
- **Alt+U** unmutes the microphone in Windows, and appears only when Windows
  has it muted.
- **Alt+W** opens the Windows microphone privacy settings.

## Trace Archive Browser

These keys are active when focus is on the row list in Saved Diagnostic Logs. Open Tools, then Diagnostic Log, then Saved Diagnostic Logs to reach the archive list.

- **Enter** — Open the selected trace in your default text viewer
- **Ctrl+C** — Copy the selected trace's full file path to the clipboard
- **Delete** — Delete the selected trace(s), with a confirmation prompt
- **Ctrl+A** — Select every row in the current filter


## Home recorder

- On each slice's **Record** field, **Space** or **Enter** starts or stops recording that slice. The next field plays its recording with **Space** or **Enter**, and shows the length when known. Press again to stop playback.
- **Ctrl+Tab / Ctrl+Shift+Tab** includes the Home slice strip as well as the field-group headers.
- **Ctrl+J, Ctrl+R** records the active slice; **Ctrl+J, Ctrl+P** plays it. Play pressed during your transmission sends the recording over the air until you unkey; otherwise it plays locally. JJ Flexible pauses VOX or CW break-in for local playback and restores it when playback stops. Play never selects a transmit slice, and it never keys the radio unless VOX is on and **Sends key the radio when VOX is on** is checked.
- **Ctrl+J, Ctrl+Shift+R** records to a computer file; **Ctrl+J, Ctrl+Shift+P** plays the selected or last computer recording. Unkeyed it plays on your speakers; pressed during your transmission it sends the recording over the air, you hear it through the radio's transmit monitor as it goes, and your microphone comes back when it ends. Pressed again, on your speakers or on the air, it pauses, holding its place, and once more it carries on; Escape stops it. A recording longer than three minutes asks first, and a send pauses by itself after ten minutes so you can identify.
- With VOX on and **Sends key the radio when VOX is on** checked, either Play keys the radio itself, sends the whole recording so VOX cannot drop out in its pauses, unkeys, and hands back to VOX. Pressing push to talk while it goes out stops the recording and leaves you transmitting. See Push to Talk and Transmission for the whole story.
- **F11** records the active slice; **Ctrl+F11** plays it. **Alt+F11** records to a file; **Ctrl+Alt+F11** plays from the computer. These are flat keys for the same four JJ key commands above.
- **Ctrl+Alt+Shift+F11** opens Recorded QSOs, the list of your computer recordings. **Ctrl+J, Alt+F** opens it too. Computer playback pauses VOX or CW break-in while it plays, the same as slice playback.

## Recorded QSOs

These keys work inside the Recorded QSOs window (**Ctrl+Alt+Shift+F11**, or **Ctrl+J, Alt+F**).

- **Up Arrow / Down Arrow** — Select a recording. Play from computer plays the selected recording
- **Home / End** — The newest or the oldest recording
- **Enter** — Start or pause playback of the selected recording, from the play head
- **S** — Stop, and return the play head to the beginning of the file, from anywhere in the window
- **Ctrl+Left Arrow / Ctrl+Right Arrow** — Move the play head backward or forward by the selected step size from anywhere in the window, including during playback
- **Left Arrow / Right Arrow** — Move the play head backward or forward by the selected step size, including during playback
- **[** (left bracket) — Set the trim start mark at the play head, even while it plays
- **]** (right bracket) — Set the trim end mark at the play head, even while it plays
- **Shift+[ / Shift+]** — Clear the trim start mark or the trim end mark
- **Backspace** — Clear the selection: both trim marks go, and the whole recording is selected
- **Delete** — Move the selected recording to the Recycle Bin. It is never deleted outright
- **Escape** — Stop playback if a recording is playing, as S does; press again to close. While paused, close the window straight away. If you are transmitting, Escape unkeys first
- **Space** only selects in the list and never plays, and **Ctrl+Space** is still push to talk

## Related Topics

- [Tuning Steps](TuningSteps.md)
- [Slice Management](SliceManagement.md)
- [PTT and Transmission](PttAndTransmission.md)
