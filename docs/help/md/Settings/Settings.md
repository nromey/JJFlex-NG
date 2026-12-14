---
keywords:
  - settings
  - radio setup
  - profiles
  - ask me at the next connect
---

# Settings and Profiles

JJ Flexible Radio Access has a Settings dialog that lets you customise the application to fit your operating style.

## Opening the Settings Dialog

Open the **Tools** menu and choose **Settings**. The dialog opens on a list of its categories — PTT, Tuning, License, Audio, Network and the rest — with whichever category you pick filling the rest of the window. Arrow through the list to move between them, or press **Ctrl+Tab** and **Ctrl+Shift+Tab** from anywhere in the dialog, which works even while you are sitting in a text box. Tab moves from the list into that category's own settings and never changes category by itself. There is more on this on the Keyboard Reference page, under "Moving between categories".

Status and result lines in Settings give a screen reader the message itself, such as a firmware status or a diagnostic log result. An empty line uses its label until a message is available. Use the screen reader's review commands to read lines that are not Tab stops.

## OK, Apply, and Cancel

Every screen in Settings uses the same three buttons, and they always mean the same thing:

- **OK** applies your changes and closes the dialog.
- **Apply** applies your changes and leaves the dialog open, so you can keep working.
- **Cancel** closes without applying anything you have not already applied. (Cancel does not undo an Apply you already pressed — once applied, a change is real.)

There are no per-screen variants — no separate "save this" or "apply that" buttons to hunt for. If you changed it, OK or Apply keeps it.

Select **OK** or **Apply** to save preferences such as speech verbosity, alert levels and braille settings even when no radio is connected. The saved preferences are available when JJ Flexible Radio Access starts again and when a radio connects. A change to **Speak connection progress** applies to the next connection attempt.

Some settings describe a radio that is disconnected. Under **Per-radio settings**, you can save a radio name or a REM ON power jack choice for the next connection. JJ Flexible tells you when it has saved a change to apply at that connection.

## Key Settings Tabs

- **PTT** — transmit-lock timeout and warning timing.
- **Tuning** — coarse and fine steps, band memory, frequency speech units, spoken filter-width units, keyer speed, filter presets and tuning speech debounce (see below).
- **License** gives you the US license class list, band boundary announcements and the two transmit-rule switches.
- **Audio** — the radio's own outputs, radio audio through this computer, alert sounds, meter tones, the recorder, the countdown before a check keys, and the braille status line.
- **Network** — SmartLink port forwarding, connection tiers, and network diagnostics.
- **Per-radio settings** keeps each radio’s connection preferences, name, S-meter units, remote administration allowances, REM ON setting and physical access choice with that radio. You can open these settings while the radio is disconnected.
- **Radio Setup** provides an ordered checklist for setting up a radio so that it can be reached through the network from anywhere.
- **Verbosity and notifications settings** includes speech verbosity, alert sounds and connection progress announcements.
- **Accessibility timing and input preferences** — includes Double-Tap Tolerance and **Speak offset in**. Choose **Kilohertz** or **Megahertz** for the offset announcements on Home. Kilohertz is the default. At Terse verbosity, you hear the number without the unit. Always type the offset size in whole kilohertz.
- **Updates** — update channel and automatic update checking.
- **Diagnostics** — the diagnostic log, detailed captures, saved sessions, problem report bundles, and disk space controls. The **Diagnostic Log** item on the **Tools** menu opens this tab. Press the JJ key, `Ctrl+J`, then `Ctrl+D`, to start or stop a detailed capture from anywhere in JJ Flexible. Starting a capture announces how to stop it. See [The Diagnostic Log](DiagnosticLog.md).

## Per-radio settings for reaching a radio from away

Each radio you own gets its own per-radio settings, remembered by serial number, and one of them settles a question the app used to keep asking: do you ever want to reach this radio over the internet?

The **"Reaching this radio from away"** setting has three answers, because "no" genuinely comes in two flavors:

- **Ask me when it comes up** — the starting state. On a local connection to an unregistered radio, JJ Flexible Radio may mention SmartLink registration as an option.
- **I only use this radio here** — the peace-and-quiet answer. Choosing it silences every SmartLink registration prompt for this radio, permanently. Nothing about your local operating changes; registering is only how you reach a radio from somewhere else, and a radio that never leaves your house does not need it.
- **I want to reach it from away** — points you toward SmartLink registration and the Radio Setup checklist.

Your answer is saved per radio, works with no radio connected, and can be changed here any time it stops being true.

## Profiles

Profiles let you save and switch between different configurations — useful if
you operate from different locations, or switch between operating styles, such
as a contest profile with tighter filters and a ragchew profile with more
comfortable bandwidth.

The important thing to know first: **these profiles are stored in the radio, not
in this program.** There are three kinds — global, transmit and microphone — and
a global profile holds the whole station, which means every slice, its frequency
and its mode.

Because they live in the radio, they are shared with everyone who connects to
it. If two of you use the same rig, you are both using the same profiles. That
is worth remembering before you save one.

Open the profile list from the **Radio** menu, then **Profiles**. It shows the
profiles you have told JJ Flexible Radio about, and also any the radio itself is
carrying that you have never adopted — those are marked "on radio". From here
you can select a profile to load it, add a name, update an entry, delete one, or
save the current station into a global profile.

### Asking About Profiles at the Next Connection

Open the **Radio** menu, choose **Profiles on This Radio**, then choose **Ask Me at the Next Connect** to undo an earlier answer about profiles. The choice is remembered for that radio, including a radio marked as yours.

The next connection asks about profiles again. JJ Flexible loads no profiles and makes none of its automatic changes to that radio's setup while the question remains unanswered. Radio setup protection takes priority: the profile question waits while protection is on.

Choosing another answer under **Profiles on This Radio**, answering the question at connect, or choosing a saved transmit-audio profile under **Which Transmit Audio** replaces the request to be asked again. **Leave This Radio's Profiles Alone** is a lasting answer; **Ask Me at the Next Connect** leaves the question open.

### Saving your station without opening this dialog

Adding or releasing a slice does not change anything permanently: the radio puts
its stored setup back the next time you connect. The quickest way to keep a
change is **Save Station Setup to Radio** on the **Radio** menu. The command saves into
whichever global profile the radio currently has loaded. The explanation names
that profile and asks before saving. Selecting **Don't show this explanation again** and
confirming the save hides the explanation for later saves; restore the explanation
through [Messages You Have Silenced](SilencedMessages.md) under **Verbosity and notifications settings**.

You can also have JJ Flexible Radio ask you on the way out. Turn on **Offer to save my setup to the radio when I disconnect** under **Verbosity and notifications settings**. The app asks before saving. It skips the question when you changed nothing, another operator is connected to the same radio, or you haven’t marked the radio as yours under **Per-radio settings**.

There is more about all of this on the Slice Management help page.

## The Tuning Tab

The **Tuning** tab brings together tuning steps, frequency and filter announcements, and the radio's keyer speed:

- The **Coarse step default** and **Fine step default** combo boxes choose the operator's coarse and fine tuning steps. The last choices are remembered across restarts and radio changes. Edit the available lists in the **Tuning Steps** window opened with `S` on the Modern Frequency field; see [Tuning Steps](TuningSteps.md).
- The **Enable band memory** checkbox makes band jumps recall the last frequency used on that band in the current mode. Clearing the checkbox makes band jumps use the band's starting frequency.
- The **Frequency speech units** combo box chooses dotted digits, kilohertz or megahertz for frequency announcements.
- The **Say hertz when reading filter widths** checkbox adds the word hertz to spoken filter widths. The checkbox starts checked and is saved for the Windows user, across operators and radios. Clearing the checkbox leaves the number format unchanged, including the shortened kilohertz form.
- The **Keyer speed, words per minute** box accepts a whole number from 5 to 100 for the radio's CW keyer. **Apply** or **OK** saves a changed speed for the operator and sends the change to a connected radio marked as that operator's own. A disconnected, borrowed or unclassified radio is left unchanged; the saved speed is applied at a later connection only when the operator's settings are loaded onto their own radio. The **CW notification speed** control on the Audio tab sets the application's Morse announcements instead.
- **Edit filter presets** opens your operator’s [Filter Presets](FilterPresets.md), even with the radio disconnected.
- The **Debounce tuning speech (group rapid steps)** checkbox groups rapid tuning steps into one frequency announcement, spoken after tuning stops. Press the JJ key, `Ctrl+J`, then `D`, to toggle the same setting during operation.
- The **Debounce delay (ms)** box sets that wait from 50 to 1,000 milliseconds and is available while debounce is checked. A shorter delay gives faster feedback; a longer delay leaves more time between tuning steps before the announcement.

## The License Tab

The **License** tab holds your class, band boundary announcements and two independent transmit checks.

- **FCC license class** offers Extra, General, Technician, Advanced and Novice. Advanced and Novice are marked as held but no longer issued. The app uses the class you select for the TX band lockout and sub-band announcements.
- **Country** currently offers United States. JJ Flexible has a US band plan and a US 60 meter plan.
- **TX band lockout** starts off. Your screen reader calls it **Prevent transmitting outside licensed bands**. When you turn it on, it checks where your signal falls and which modes the app’s US band plan allows for your class. See [License and transmit rules](License.md).
- **Enforce 60 meter transmit rules** starts checked for each operator. It checks frequency, mode and signal fit on the four channels and the segment. It runs independently of **TX band lockout**. Tune and the antenna tuner have their own checks, and you set the power yourself. See [60 Meter Operation](../JJFlexibleHome/SixtyMeters.md).

## Configuration Files

JJ Flexible Radio Access stores its configuration in your user profile folder at `%AppData%\JJFlexRadio\`. (That folder keeps the older `JJFlexRadio` name even though the program file is now `jjflexible.exe` — your settings stay put when you update.) If you ever need to start from scratch, you can rename or delete that folder while the application is closed, and JJ Flexible Radio Access will create fresh default settings the next time it launches.

**Warning:** Back up your configuration folder before making any destructive changes to it. Deleting the folder means losing your saved settings, your CW messages, and your profiles.

## Related Topics

- [Audio Workshop](AudioWorkshop.md)
- [Band Navigation](BandNavigation.md)
