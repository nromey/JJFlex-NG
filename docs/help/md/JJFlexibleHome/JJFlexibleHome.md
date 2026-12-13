---
keywords: []
---

# JJ Flexible Home

JJ Flexible Home is the main interactive destination in JJ Flexible Radio Access — the place your frequency, slice controls, S-Meter, and other tuning-related fields live. Think of it as the radio's front panel brought inside the application, the destination your hand goes to when you want to operate the rig.

## Getting to the JJ Flexible Home

Press `F2` at any time to move focus to the JJ Flexible Home. Your screen reader will announce the destination along with the name of the sub-field you have landed on.

## What the JJ Flexible Home Contains

The JJ Flexible Home presents a sequence of fields that you move between by pressing the left and right arrow keys. The fields, in arrow-navigation order, are:

- **Slice** — the slice that is currently active (A, B, C, and so on)
- **Slice Operations** — tuning, selection and mute controls for the active slice
- **Frequency** — the current receive or transmit frequency
- **Mute** — the mute state of the active slice
- **Volume** — the audio volume of the active slice
- **S-Meter** — the signal strength indicator
- **Squelch** — whether squelch is currently on or off
- **Squelch Level** — the squelch threshold value. The number stays visible whether squelch is on or off; when squelch is off, it is the level that will take effect as soon as you turn squelch back on.
- **Split** — whether split operation is currently engaged
- **VOX** — whether VOX is currently on or off
- **Transmit slice** — the slice selected for transmission
- **Record** — press Space or Enter to start or stop recording this slice
- **Recording length** — the recorded duration, when known; an older recording with no reported length has no duration shown
- **Offset** — sets the direction and size of your FM repeater offset. This moves your transmit frequency by the offset you set. Type the size in whole kilohertz and press `Enter`, or finish with a direction key to set both at once. Press `Escape` to cancel the size you are typing. While the offset is in use, a plus or minus sign follows the frequency on Home and in braille. See [Offset Field Keys](../KeyboardReference/KeyboardReference.md#jj-flexible-home-offset-field-keys).
- **RIT** — Receiver Incremental Tuning
- **XIT** — Transmitter Incremental Tuning

Use the left and right arrow keys to move between fields. Each field announces its name and its current value as soon as focus arrives.

## How the JJ Flexible Home Announces Itself

When focus arrives at the JJ Flexible Home, your screen reader speaks the destination name followed by the sub-field you are on. The exact announcement depends on your speech verbosity setting:

- **Terse** — "Home, slice" (or whichever field you are currently on)
- **Moderate** — "Home, slice"
- **Chatty** — "JJ Flexible Home, slice, 14.225.000" — the Chatty announcement includes the current frequency for full context

You can set your verbosity under **Settings > Notifications > Speech verbosity**.

## Universal Keys in the JJ Flexible Home

Every field on the Home slice row accepts `Ctrl+Up` and `Ctrl+Down` to tune by the coarse step, and `Shift+Up` and `Shift+Down` to tune by the fine step. Both pairs also work elsewhere in the main window in Classic tuning mode and Modern tuning mode, except where a control uses those arrows for its own value or selection. See [Tuning and Frequency](TuningAndFrequency.md) for the exceptions.

Plain `Up` and `Down` switch slices on the Slice field and tune by the coarse step on the Slice Operations field by default. Settings, **Accessibility**, **Slice list** offers **Tune with Up and Down on the Slice field** and **Tune with Up and Down in Slice operations** to choose each field's behavior. Clearing the Slice Operations checkbox makes those arrows adjust slice volume. The Classic Frequency field uses the digit under the cursor for plain arrows.

`Ctrl+Shift+Up` and `Ctrl+Shift+Down` change the active slice's volume from every field on the Home slice row. `Ctrl+Shift+Left` and `Ctrl+Shift+Right` change its pan. The Slice field's `Page Up` pans fully right, `Home` centers the pan, and `Page Down` pans fully left. The Slice Operations field's page keys adjust pan in steps. The page keys on other slice-row fields give the pan shortcuts. The Volume field also adjusts slice volume. The audio layer offers both controls: press the JJ key, then `A`, then `V` for volume or `P` for pan.

A small set of letter keys works the same way from most fields inside JJ Flexible Home:

- `M` — toggle mute on or off for the currently active slice
- `Shift+M` — toggle mute on or off across every slice at once (multi-slice earcon: a rising or falling tri-tone, distinct from the single-slice mute sound so you can tell the two actions apart by ear)
- `V` — cycle to the next slice
- `R` — toggle Receiver Incremental Tuning (RIT) on or off
- `X` — toggle Transmitter Incremental Tuning (XIT) on or off
- `Q` — toggle squelch on or off
- `=` — make the current slice transceive (receive and transmit on the same slice)
- `Shift+S` — Speak both coarse and fine step sizes in Modern tuning mode. Classic tuning mode announces that this key does nothing on the current field; the coarse and fine tuning arrow pairs still work.
- `.` (period) — create a new slice
- `,` (comma) — release the current slice. On the Frequency field, period and comma are slice keys only until you type a digit; after that you are entering a frequency, the period is its decimal point, and the comma is a thousands separator, so 14,225.000 is 14.225 megahertz. So type the zero first for a frequency under one megahertz: 0.5, not .5
- `Shift+Comma` (the `<` key on US keyboards) — release every slice except the one you are currently on, so you end up cleanly on a single-slice setup. Handy when you want to reset back to one slice in one keystroke.

These universal keys let you make quick adjustments without having to arrow to the exact field.

### Per-field overrides

A couple of fields take some letter and digit keys for their own purposes. The universal keys still work from elsewhere in the JJ Flexible Home, but on these fields specifically the field-local meanings win:

- **Slice field** — digit keys `0` through `9` and letter keys `A` through `H` jump directly to the slice with that index or letter, instead of being treated as universal-key inputs. So pressing `B` on the Slice field selects Slice B; pressing `B` on the Frequency field does nothing — and says so, so you're never left wondering whether the key is broken.
- **Slice Operations field** — `M` mutes and unmutes, the same as it does everywhere else on Home, `A` activates the current slice as the receive slice, and `T` makes it the transmit slice. `A` and `T` are deliberate overrides of the universal-key meanings, taken from Jim Shaffer's original slice-status-row vocabulary so that long-time JJ Flex users do not have to relearn the field. `Space` does the same thing as `M` here. The old `S` for "sound" — an explicit unmute — is gone: on a slice that was already unmuted it did nothing but announce, and Space covers unmuting.

If you find yourself wanting the universal behaviour on one of these fields, just arrow to a different Home field first and press the key from there.

## Returning to the JJ Flexible Home from Anywhere

- `F2` — return to the JJ Flexible Home from anywhere in the application.
- `Escape` — if you are inside an expanded field group (DSP, Audio, Receiver, Transmission, or Antenna), a single Escape collapses the group and places focus on its header.
- `Escape` pressed twice quickly — collapses every open field group and returns you directly to the JJ Flexible Home.

## Recording

The Record field follows the slice you select, including a muted slice. A new recording replaces that slice's previous one. The Slice menu's Recorder rows show each slice's recording length. Play uses the transmit slice when you press it during your transmission, and stops when you unkey; a local listen stops if transmission begins. JJ Flexible pauses VOX or CW break-in for local playback and restores it when playback stops.

The Audio and Slice group also has Record to file, with **Record what you heard** and **Record in stereo** checkboxes. Both start off: the default is the radio's audio in mono. Choose before recording; the choices cannot change during a take. What-you-heard includes computer volume and noise reduction at 48 kHz; the default uses 24 kHz. Stereo preserves panned slices.

Ctrl+Tab and Ctrl+Shift+Tab move through the Home slice strip and the visible group headers, whether their controls are expanded or collapsed.

## Related Topics

- [Tuning and Frequency](TuningAndFrequency.md)
- [Slice Management](SliceManagement.md)
- [Escape and Collapse](EscapeAndCollapse.md)
- [Keyboard Reference](KeyboardReference.md)
