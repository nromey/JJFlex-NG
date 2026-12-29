using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using WinFormsKeys = System.Windows.Forms.Keys;

namespace JJFlexWpf;

/// <summary>
/// QB Track H (2026-08-07) — the canonical inventory of every key that is NOT
/// a rebindable KeyCommands registry binding: home-field character keys,
/// universal Home keys, filter chords, leader-key commands, PTT keys,
/// navigation keys, and system-reserved chords.
///
/// This is DATA, deliberately in one place, because it drives six surfaces
/// that used to drift apart:
///   1. DisplayField.HelpItems (the per-field F1-style help dialog)
///   2. The '?' speak-keys-here handler on home fields
///   3. The Keys dialog's read-only "Home and field keys" view
///   4. Command Finder informational rows (formerly hand-built in
///      ApplicationEvents.vb)
///   5. The generated key manifest (KeyManifest) reconciled against
///      docs/help/md/KeyboardReference/ (KeyboardReference.md today; one
///      page per scope once it is split, #826)
///   6. Ctrl+F1 context help on the Home fields (#184) — FrequencyContextRows
///      and SpeakTextFor, composed live by MainWindow's help provider
///
/// If a field handler in FreqOutHandlers gains or loses a key, update the
/// tables here — the six surfaces above follow automatically.
/// </summary>
public static class KeyInventory
{
    /// <summary>
    /// One non-registry key behavior. Context is a machine key naming where
    /// the key applies; ContextLabel is the human name spoken/shown.
    /// </summary>
    public sealed class FixedKeyEntry
    {
        public string Context { get; init; } = "";
        public string ContextLabel { get; init; } = "";
        public string KeyDisplay { get; init; } = "";

        /// <summary>
        /// How this key is SPOKEN, when that cannot be the same string as how
        /// it is written. Empty means the two are the same, which is the case
        /// for all but a handful of rows.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>Why a second string exists at all (#303).</b> KeyDisplay is both
        /// shown and read aloud, and two rows carry a bare "?". A literal
        /// question mark may not be voiced AT ALL when a screen reader's
        /// punctuation level is set low — so the row that tells an operator
        /// which key to press is exactly the row that can lose the key.
        /// </para>
        /// <para>
        /// <b>The convention this serves, which outlives the two rows:</b>
        /// anywhere the app tells somebody to PRESS a punctuation key, name
        /// the KEYSTROKE, not the glyph. "Shift slash", never "?" and never
        /// "question mark". It is the better wording even at high punctuation,
        /// because it is what the hands do; "question mark" names a character
        /// and leaves the operator to work out how to produce it.
        /// </para>
        /// <para>
        /// <b>Why the display form cannot simply be replaced.</b> The leader
        /// row's KeyDisplay is PARSED — <see cref="Radios.LeaderChordParser"/>
        /// turns a form like "Ctrl+J, Shift+A through Shift+H" into the chords the
        /// dispatcher switches on,
        /// and the consistency test compares both directions against the
        /// switch. Rewriting the glyph out of it would silently un-advertise
        /// Oem2 and break the very check that caught the dead "?" (#183). So
        /// the display form stays machine-readable and this one is what an
        /// operator hears.
        /// </para>
        /// </remarks>
        public string KeySpoken { get; init; } = "";

        /// <summary>
        /// The form to put in front of a screen reader: <see cref="KeySpoken"/>
        /// where a row defines one, otherwise <see cref="KeyDisplay"/>.
        /// </summary>
        public string SpokenKey => KeySpoken.Length > 0 ? KeySpoken : KeyDisplay;

        /// <summary>The key this row ships with, where the operator can change it. Empty where the key is fixed.</summary>
        public string DefaultKeyDisplay { get; init; } = "";

        public string Description { get; init; } = "";
        public string[] Keywords { get; init; } = Array.Empty<string>();
        public string Scope { get; init; } = "Radio";
        public string Group { get; init; } = "FieldKeys";

        /// <summary>
        /// Menu path for Command Finder door rows (see <see cref="FinderDoors"/>).
        /// Empty for ordinary key entries — keys are keys, not menu items.
        /// </summary>
        public string MenuText { get; init; } = "";

        /// <summary>
        /// Chords that fall inside this entry's written RANGE but do not belong
        /// to it, as exact KeyDisplay strings ("Ctrl+J, Shift+F"). Stated as
        /// data because a Description aside is invisible to every tool that
        /// expands ranges: on 2026-08-21 jjprobe expanded "Ctrl+J, Shift+A
        /// through Shift+H" into eight chords and pressed Ctrl+J, Shift+F
        /// believing it was a slice jump — "(Shift+F is reserved)" was right
        /// there in the Description, and no parser can be asked to read English
        /// prose. The aside stays in the Description for human ears; this field
        /// is the same fact for machines.
        /// </summary>
        public string[] ExcludedKeys { get; init; } = Array.Empty<string>();

        /// <summary>
        /// The inventory Context this chord OPENS, when pressing it enters a
        /// layer of its own ("AudioLayer" on the Ctrl+J, V row). Empty for a
        /// chord that does one thing and returns.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Sprint 44 Track K (#158, #519). The JJ key tree explorer derives its
        /// structure from this table — a tier, then a chord, then the keys
        /// that only mean something after that chord — and it has to know
        /// which chords are doors. Two rows can say so without this field:
        /// volume mode's rows are written "Ctrl+J, V, H", so the chord prefix
        /// links them to "Ctrl+J, V" on its own (see
        /// <see cref="KeyTree"/>). Pan mode's rows are written "Left / Right",
        /// which no prefix can link to "Ctrl+J, Alt+P" — and the only other
        /// way to find the parent is to read "Enter pan mode" out of the
        /// Description, which is the prose-parsing this file already refused
        /// once (<see cref="ExcludedKeys"/>).
        /// </para>
        /// <para>
        /// So the link is data. A layer whose rows carry the full chord prefix
        /// needs nothing here; a layer whose rows are written as bare keys
        /// sets this on its opening chord. Either way the explorer follows.
        /// </para>
        /// </remarks>
        public string OpensLayer { get; init; } = "";

        /// <summary>
        /// The row's NAME, where a key list starts it (#158; Noel, 2026-12-27
        /// 13:04: "of course I wouldn't want to put the verbs first"). Empty
        /// means the name is the head of the Description, which is so wherever
        /// a row is written "name, dash, explanation" or "name on or off". Set
        /// it on a row whose Description starts with a verb. See
        /// <see cref="KeyLayerHelp.NameOf"/>.
        /// </summary>
        public string ListName { get; init; } = "";

        /// <summary>
        /// The key list's group for this row, by id. Empty means the group its
        /// key's shape gives it (<see cref="KeyLayerHelp.GroupOf"/>): a plain
        /// letter picks, Ctrl and a letter switches, the arrows and Home and
        /// End move. Set it on a row where that is not so.
        /// </summary>
        public string ListGroup { get; init; } = "";

        public FixedKeyEntry() { }
        public FixedKeyEntry(string context, string contextLabel, string key,
            string description, string[] keywords, string scope = "Radio", string group = "FieldKeys")
        {
            Context = context;
            ContextLabel = contextLabel;
            KeyDisplay = key;
            Description = description;
            Keywords = keywords;
            Scope = scope;
            Group = group;
        }
    }

    // ────────────────────────────────────────────────────────────────
    //  Universal Home keys — work from ANY field in the JJ Flexible Home
    //  (TryHandleUniversalHomeKey + inline duplicates in the field handlers).
    // ────────────────────────────────────────────────────────────────
    private static readonly FixedKeyEntry[] UniversalHome =
    {
        // Tuning from every field on the slice row, Frequency included, in
        // both tuning modes (#703, #877; Noel, 2026-11-08 16:24-16:27). Run by
        // FreqOutHandlers.TryHandleSliceRowKey ahead of each field's own map,
        // through the same code as the four tuning commands. Read first in
        // this list because tuning is what an operator does most.
        // DRAFT PROSE: awaiting Noel.
        new("Home", "Any Home field", "Ctrl+Up / Ctrl+Down", "Tune by your coarse step",
            new[] { "tune", "tuning", "coarse", "step", "control", "frequency" }),
        new("Home", "Any Home field", "Shift+Up / Shift+Down", "Tune by your fine step",
            new[] { "tune", "tuning", "fine", "step", "shift", "frequency" }),
        new("Home", "Any Home field", "Ctrl+Shift+Up / Ctrl+Shift+Down", "Raises or lowers the active slice's volume in ten-point steps.",
            new[] { "slice volume", "louder", "quieter", "volume" }),
        new("Home", "Any Home field", "Ctrl+Shift+Left / Ctrl+Shift+Right", "Pans the active slice left or right in ten-point steps.",
            new[] { "slice pan", "pan", "balance", "stereo" }),
        // Slice and Slice operations list their direct pan actions separately.
        new("Home", "Any Home field", "Page Up / Page Down", "Announces the pan shortcuts on Home slice-row fields other than Slice and Slice operations.",
            new[] { "pan", "stereo", "balance", "audio layer", "page up", "page down" }),
        new("Home", "Any Home field", "M", "Mute or unmute the active slice",
            new[] { "mute", "unmute", "audio", "slice" }),
        new("Home", "Any Home field", "V", "Cycle to the next slice",
            new[] { "slice", "cycle", "next", "vfo" }),
        new("Home", "Any Home field", "R", "Toggle RIT on or off",
            new[] { "rit", "toggle", "offset", "receive" }),
        new("Home", "Any Home field", "X", "Toggle XIT on or off",
            new[] { "xit", "toggle", "offset", "transmit" }),
        new("Home", "Any Home field", "Q", "Toggle squelch on or off",
            new[] { "squelch", "toggle" }),
        new("Home", "Any Home field", "=", "Transceive: receive and transmit on the current slice",
            new[] { "transceive", "equals", "rx", "tx", "slice" }),
        // Period and comma left the Slice field for every field (Noel,
        // 2026-10-25 19:31). On the Frequency field they do nothing at all
        // (ruled 2026-12-16 17:23, #1429), so these rows say so, and the
        // Frequency field's own "Period / Comma" row replaces them in its
        // lists (UniversalHomeFor). DRAFT PROSE (#1429 step 8): Codex writes
        // the words.
        // Shift+S left the Modern Frequency field for every field (Noel,
        // 2026-10-25 20:51), and for everyone since the tuning modes went
        // (#1430). DRAFT PROSE: awaiting Codex.
        new("Home", "Any Home field", "Shift+S", "Speak the coarse and fine step sizes",
            new[] { "step", "speak", "coarse", "fine" }),
        new("Home", "Any Home field", "Period", "Create a new slice, on any Home field but Frequency",
            new[] { "slice", "create", "new", "add", "period" }),
        new("Home", "Any Home field", "Comma", "Release the current slice, on any Home field but Frequency",
            new[] { "slice", "release", "remove", "close", "comma" }),
    };

    // Per-field tables. Context keys match FrequencyDisplay.DisplayField.Key.
    // One Frequency context since the tuning modes went (#1430, 2026-12-16).
    private static readonly FixedKeyEntry[] FieldKeys =
    {
        // ── Slice field ──
        new("Slice", "Slice field", "Space", "Next slice (wraps around)",
            new[] { "slice", "next", "cycle" }),
        // The bare arrows switch slices in the slice arrow order. They were a
        // choice in Settings (#517, 2026-11-09) until the box retired with the
        // tuning modes (ruled by Noel 2026-12-16 17:22). DRAFT PROSE, awaiting
        // Codex.
        new("Slice", "Slice field", "Up / Down", "Switch slices, in the direction set in Settings, under Accessibility timing and input preferences",
            new[] { "slice", "next", "previous", "cycle", "switch" }),
        // 0-9, not 0-7: the handler answers every digit, and a digit past
        // your last slice says "no such slice" instead of going quiet (#358).
        // No supported radio has more than 8 slices, so 8 and 9 only ever
        // answer back — but a key that answers is a key worth declaring.
        new("Slice", "Slice field", "0-9 or A-H", "Jump straight to that slice — a slice you don't have says so",
            new[] { "slice", "jump", "letter", "number", "digit" }),
        new("Slice", "Slice field", "T", "Make this slice the transmit slice",
            new[] { "transmit", "tx", "slice" }),
        // Pan is back on this field (#517, Noel 2026-11-09 20:51), with the
        // rows it had before the 2026-11-09 batch.
        new("Slice", "Slice field", "Page Up", "Pan hard right",
            new[] { "pan", "right", "stereo" }),
        new("Slice", "Slice field", "Home", "Pan center",
            new[] { "pan", "center", "stereo" }),
        new("Slice", "Slice field", "Page Down", "Pan hard left",
            new[] { "pan", "left", "stereo" }),

        // ── Slice operations field ──
        // The bare arrows change the slice's volume, as before the 2026-11-09
        // batch; the Settings box that let them tune (#517) retired with the
        // tuning modes (ruled by Noel 2026-12-16 17:22). DRAFT PROSE, awaiting
        // Codex.
        new("SliceOps", "Slice operations field", "Up / Down", "Adjust the slice's volume",
            new[] { "volume", "gain", "louder", "quieter" }),
        // Pan is back on this field (#517, Noel 2026-11-09 20:51).
        new("SliceOps", "Slice operations field", "Page Up / Page Down", "Pan right or left",
            new[] { "pan", "stereo", "balance" }),
        new("SliceOps", "Slice operations field", "Space", "Toggle mute",
            new[] { "mute", "unmute", "toggle" }),
        new("SliceOps", "Slice operations field", "M", "Mute or unmute",
            new[] { "mute", "unmute", "silence" }),
        // No explicit-unmute row. Jim's "S — sound" leg was deleted on
        // Noel's ruling (#345): on an already-unmuted slice it did nothing
        // but announce, so it read as a dead key. Space toggles; the
        // asymmetry (fast mute, no explicit unmute) is deliberate.
        new("SliceOps", "Slice operations field", "A-H", "Jump straight to that slice",
            new[] { "slice", "jump", "letter", "active" }),
        new("SliceOps", "Slice operations field", "T", "Make this slice the transmit slice",
            new[] { "transmit", "tx", "slice" }),

        // ── Frequency field ──
        //
        // One context since the tuning modes went (#1430). These rows are the
        // keys the field has after the sweep: Classic's digit keys, with
        // Modern's step keys (S, Shift+S, and the sizing chords) for everyone.
        // Order matters — Ctrl+F1 reads them in sequence. DRAFT PROSE for the
        // rows new to this context (S, Shift+S, the sizing pairs, which were
        // Modern's wording): awaiting Codex.
        new("Freq", "Frequency field", "Up / Down", "Tune by the digit under the cursor",
            new[] { "tune", "frequency", "cursor", "digit" }),
        new("Freq", "Frequency field", "U / D", "Tune up or down (same as Up and Down)",
            new[] { "tune", "frequency" }),
        new("Freq", "Frequency field", "Alt+Left / Alt+Right", "Make your coarse step smaller or larger",
            new[] { "step", "coarse", "size", "smaller", "larger", "bigger", "change", "set",
                    "increment", "tuning", "alt" }),
        new("Freq", "Frequency field", "Shift+Left / Shift+Right", "Make your fine step smaller or larger",
            new[] { "step", "fine", "size", "smaller", "larger", "bigger", "change", "set",
                    "increment", "tuning", "shift" }),
        // A typed change (#1429, design 4.3 and 4.4): overtype from the
        // cursor, applied after the apply pause or on Enter, cancelled by
        // Escape. Period and comma do nothing on this field (ruled 2026-12-16
        // 17:23); the universal rows say what they do everywhere else. DRAFT
        // PROSE, awaiting Codex.
        new("Freq", "Frequency field", "Digits", "Type over the digit under the cursor; the change applies after a pause or on Enter",
            new[] { "frequency", "enter", "type", "digits", "overtype", "change" }),
        new("Freq", "Frequency field", "Enter", "Apply a typed change now",
            new[] { "apply", "enter", "typed", "frequency" }),
        new("Freq", "Frequency field", "Escape", "Cancel a typed change",
            new[] { "cancel", "escape", "typed", "frequency" }),
        new("Freq", "Frequency field", "Period / Comma", "Do nothing on this field",
            new[] { "period", "comma", "slice" }),
        // Delete, Backspace and the cleared field (#1429, design 4.5 and 4.6).
        // DRAFT PROSE, awaiting Codex.
        new("Freq", "Frequency field", "Delete", "Set the digit under the cursor to zero; press twice quickly to clear the field and type a whole frequency",
            new[] { "delete", "zero", "clear", "erase", "type", "frequency" }),
        new("Freq", "Frequency field", "Backspace", "Set the digit to the left of the cursor to zero and move onto it",
            new[] { "backspace", "zero", "erase", "left" }),
        new("Freq", "Frequency field", "K", "Round to the nearest kilohertz",
            new[] { "round", "kilohertz", "khz" }),
        // Amounts (#1429, design 4.7), replacing the step multiplier and
        // minus's "plus only" answer. DRAFT PROSE, awaiting Codex.
        new("Freq", "Frequency field", "Plus / Minus", "Turn amounts on, adding or subtracting: digits then tune by that many of the place under the cursor",
            new[] { "amount", "plus", "minus", "add", "subtract", "up", "down", "by", "step", "multiplier" }),
        new("Freq", "Frequency field", "Shift+Minus", "Underscore: turn amounts off (so does 0 typed as an amount's first digit)",
            new[] { "amount", "underscore", "off", "zero" }),
        new("Freq", "Frequency field", "F", "Speak the current frequency (with a split, choose which slice in Settings, Verbosity and notifications settings, F reads)",
            new[] { "frequency", "speak", "read", "transmit", "split", "slice" }),
        new("Freq", "Frequency field", "S", "Choose both step sizes from a list",
            new[] { "step", "steps", "size", "sizes", "coarse", "fine", "choose", "pick", "set",
                    "list", "picker", "tuning" }),
        // Kept on the Frequency field's own list too: the field's help reads
        // the step values beside it (TuningContextHelp). The universal row is
        // left out of the Frequency field's lists (UniversalHomeFor), so it is
        // said once there (#1429 step 8).
        new("Freq", "Frequency field", "Shift+S", "Speak the coarse and fine step sizes",
            new[] { "step", "speak", "coarse", "fine" }),
        // P carries split (#344) — the Jim-era S only turned split on.
        new("Freq", "Frequency field", "P", "Toggle split on or off",
            new[] { "split", "toggle", "on", "off" }),
        new("Freq", "Frequency field", "T", "Toggle showing the transmit frequency",
            new[] { "transmit", "frequency", "show", "tx" }),

        // ── S Meter field ──
        new("SMeter", "S Meter field", "Space", "Speak the current S meter reading, or forward power while transmitting",
            new[] { "s meter", "signal", "speak", "read", "power", "watts" }),

        // ── Squelch field ──
        new("Squelch", "Squelch field", "Space, Up, Down, or Q", "Toggle squelch on or off",
            new[] { "squelch", "toggle" }),

        // ── Squelch Level field ──
        new("SquelchLevel", "Squelch Level field", "Up / Down", "Adjust the squelch level",
            new[] { "squelch", "level", "adjust" }),
        new("SquelchLevel", "Squelch Level field", "Q", "Toggle squelch on or off",
            new[] { "squelch", "toggle" }),

        // ── Split field ──
        new("Split", "Split field", "Space, Up, or Down", "Toggle split mode",
            new[] { "split", "toggle" }),
        new("Split", "Split field", "S", "Turn split on",
            new[] { "split", "on" }),
        new("Split", "Split field", "T", "Show the transmit frequency",
            new[] { "transmit", "frequency", "show" }),
        // Same letter, same toggle, as the frequency field in both tuning
        // modes (#344, #361) — the split letter must not fail on the field
        // named Split.
        new("Split", "Split field", "P", "Toggle split on or off",
            new[] { "split", "toggle", "on", "off" }),

        // ── VOX field ──
        // V toggles VOX here rather than cycling slices (#361): the field's
        // own mnemonic outranks the universal V on the one field that owns
        // the concept. Everywhere else in Home, V still cycles slices.
        new("VOX", "VOX field", "Space, Up, Down, or V", "Toggle VOX on or off",
            new[] { "vox", "toggle", "voice" }),

        // ── Transmit slice field (QB Track I; absorbed here by QB Track L) ──
        // T here matches the T the Slice and Slice Operations fields already
        // teach — the transmit letter works on the field that owns transmit
        // (#361).
        new("TXSlice", "Transmit slice field", "Space or T", "Set transmit to the active slice",
            new[] { "transmit", "tx", "slice", "set" }),
        new("TXSlice", "Transmit slice field", "Up / Down", "Move transmit to another slice",
            new[] { "transmit", "tx", "slice", "move" }),
        new("TXSlice", "Transmit slice field", "A-H", "Set the transmit slice by letter",
            new[] { "transmit", "tx", "slice", "letter", "jump" }),
        new("TXSlice", "Transmit slice field", "Delete or Backspace", "Clear the transmit slice",
            new[] { "transmit", "tx", "slice", "clear", "keying", "lockout" }),

        // ── Offset field ──
        new("Offset", "Offset field", "Space, Up, or Down", "Cycle offset direction: off, plus, minus",
            new[] { "offset", "repeater", "direction" }),
        new("Offset", "Offset field", "Plus / Minus", "Set offset direction directly",
            new[] { "offset", "plus", "minus" }),
        new("Offset", "Offset field", "Digits", "Type the offset size in kilohertz, then press Enter to set it or a direction key to set both",
            new[] { "offset", "size", "repeater", "kilohertz", "digits", "enter" }),
        new("Offset", "Offset field", "Escape", "Cancel the offset size you are typing",
            new[] { "offset", "size", "cancel" }),

        // ── RIT and XIT fields ──
        new("RIT", "RIT field", "Space", "Toggle RIT on or off",
            new[] { "rit", "toggle" }),
        new("RIT", "RIT field", "Up / Down or U / D", "Adjust by the digit under the cursor, or by the chosen scale in scale-adjust mode",
            new[] { "rit", "adjust", "offset" }),
        new("RIT", "RIT field", "1 2 3 4", "Enter scale-adjust mode at 1, 10, 100, or 1000 hertz",
            new[] { "rit", "scale", "adjust", "mode" }),
        new("RIT", "RIT field", "0 or Escape", "Exit scale-adjust mode",
            new[] { "rit", "scale", "exit" }),
        new("RIT", "RIT field", "5-9", "Type a digit at the cursor position",
            new[] { "rit", "digit", "type" }),
        new("RIT", "RIT field", "Plus / Minus", "Make the offset positive or negative",
            new[] { "rit", "positive", "negative", "sign" }),
        new("RIT", "RIT field", "=", "Copy RIT to XIT",
            new[] { "rit", "xit", "copy" }),
        new("XIT", "XIT field", "Space", "Toggle XIT on or off",
            new[] { "xit", "toggle" }),
        new("XIT", "XIT field", "Up / Down or U / D", "Adjust by the digit under the cursor, or by the chosen scale in scale-adjust mode",
            new[] { "xit", "adjust", "offset" }),
        new("XIT", "XIT field", "1 2 3 4", "Enter scale-adjust mode at 1, 10, 100, or 1000 hertz",
            new[] { "xit", "scale", "adjust", "mode" }),
        new("XIT", "XIT field", "0 or Escape", "Exit scale-adjust mode",
            new[] { "xit", "scale", "exit" }),
        new("XIT", "XIT field", "5-9", "Type a digit at the cursor position",
            new[] { "xit", "digit", "type" }),
        new("XIT", "XIT field", "Plus / Minus", "Make the offset positive or negative",
            new[] { "xit", "positive", "negative", "sign" }),

        // DRAFT PROSE (#787): awaiting Noel
        new("Record", "Record field", "Space / Enter", "Start or stop recording this slice",
            new[] { "record", "recorder", "slice" }),
        new("Recorded", "Play recording field", "Space / Enter", "Play or stop this slice's recording.",
            new[] { "play", "recording", "recorder", "slice" }),

        // ── Mode field (#753, both tuning modes) ──
        // DRAFT PROSE (#753): awaiting Noel
        new("Mode", "Mode field", "Space or Up", "Next mode",
            new[] { "mode", "next", "change", "cycle", "usb", "lsb", "cw" }),
        new("Mode", "Mode field", "Down", "Previous mode",
            new[] { "mode", "previous", "change", "cycle" }),

        // ── Mute field (#753) ──
        new("Mute", "Mute field", "Space or M", "Toggle mute",
            new[] { "mute", "toggle" }),

        // ── Volume field (the 2026-10-25 bench ruling) ──
        new("Volume", "Volume field", "Up / Down", "Adjust volume",
            new[] { "volume", "adjust", "gain" }),
    };

    // ────────────────────────────────────────────────────────────────
    //  Home navigation — FrequencyDisplay-level keys.
    // ────────────────────────────────────────────────────────────────
    private static readonly FixedKeyEntry[] HomeNavigation =
    {
        new("HomeNav", "JJ Flexible Home", "Left / Right", "Move one character at a time across the fields",
            new[] { "navigate", "cursor", "left", "right" }),
        // Home and End on the Frequency field go to the first or last digit
        // place first, and pressed there on to the first or last field (#1429,
        // design 4.2). The Page Down row that stood after End described a jump
        // to the Frequency field removed on 2026-09-21 (#517); it went with
        // these. DRAFT PROSE, awaiting Codex.
        new("HomeNav", "JJ Flexible Home", "Home", "Jump to the first field (on the Slice field: pan center; on the Frequency field: the first digit place, then the first field)",
            new[] { "navigate", "first", "field", "home", "digit", "place" }),
        new("HomeNav", "JJ Flexible Home", "End", "Jump to the last field (on the Frequency field: the last digit place, then the last field)",
            new[] { "navigate", "last", "field", "end", "digit", "place" }),
        new("HomeNav", "JJ Flexible Home", "?", "Speak the keys for the field you're on",
            new[] { "help", "keys", "question", "shift slash", "field", "speak" })
            { KeySpoken = "Shift slash" },
        new("HomeNav", "JJ Flexible Home", "Shift+M", "Mute or unmute every slice at once",
            new[] { "mute", "all", "slices" }),
        new("HomeNav", "JJ Flexible Home", "Shift+Comma", "Release every slice except the one you are on",
            new[] { "release", "slices", "extra" }),
    };

    // ────────────────────────────────────────────────────────────────
    //  Value fields (ScreenFields expanders).
    // ────────────────────────────────────────────────────────────────
    private static readonly FixedKeyEntry[] ValueField =
    {
        new("ValueField", "Value fields", "Up / Down", "Adjust the value",
            new[] { "value", "adjust" }, "Radio", "ValueField"),
        new("ValueField", "Value fields", "Page Up / Page Down", "Large step adjust",
            new[] { "value", "page", "large", "step" }, "Radio", "ValueField"),
        new("ValueField", "Value fields", "Home / End", "Set to minimum or maximum",
            new[] { "value", "minimum", "maximum" }, "Radio", "ValueField"),
        new("ValueField", "Value fields", "Enter", "Type an exact value",
            new[] { "value", "enter", "type", "exact", "number" }, "Radio", "ValueField"),
        new("ValueField", "Value fields", "Escape", "Collapse the group; press Escape twice quickly to collapse all groups",
            new[] { "escape", "collapse", "group" }, "Radio", "ValueField"),
        new("ValueField", "Value fields", "Ctrl+Tab / Ctrl+Shift+Tab", "Next or previous Home group or slice strip",
            new[] { "category", "next", "previous", "tab" }, "Radio", "ValueField"),
    };

    // ────────────────────────────────────────────────────────────────
    //  Filter bracket chords (active wherever the radio keys are).
    // ────────────────────────────────────────────────────────────────
    private static readonly FixedKeyEntry[] FilterChords =
    {
        new("Filter", "Anywhere in radio modes", "[ ]", "Widen the filter: [ moves the lower edge down, ] moves the upper edge up",
            new[] { "filter", "widen", "edge" }, "Radio", "Filter"),
        new("Filter", "Anywhere in radio modes", "Shift+[ Shift+]", "Slide the passband left or right",
            new[] { "filter", "slide", "passband" }, "Radio", "Filter"),
        new("Filter", "Anywhere in radio modes", "Ctrl+[ Ctrl+]", "Squeeze or pull both filter edges",
            new[] { "filter", "squeeze", "pull", "narrow", "widen" }, "Radio", "Filter"),
        new("Filter", "Anywhere in radio modes", "Alt+[ Alt+]", "Cycle filter presets",
            new[] { "filter", "preset", "cycle" }, "Radio", "Filter"),
        new("Filter", "Anywhere in radio modes", "Alt+Shift+[ Alt+Shift+]", "Grab the low or high filter edge, so brackets move just that edge; the same key again or Escape lets go, the other one switches edges; while an edge is held, Shift and Ctrl with a bracket leave the filter alone",
            new[] { "filter", "edge", "grab", "low", "high", "single", "mode", "hold", "held" }, "Radio", "Filter"),
    };

    // ────────────────────────────────────────────────────────────────
    //  The JJ key (Ctrl+J, then one more key). Truth source:
    //  KeyCommands.DoLeaderCommand; the two are checked against each other
    //  both ways by Radios.Tests/LeaderLayerConsistencyTests, and against
    //  the four-tier grammar by Radios.Tests/JjKeyGrammarTests.
    //
    //  THE GRAMMAR (#515, Noel's ruling, 2026-09-02) — so a chord is derived
    //  rather than memorised:
    //    plain letter  — opens a LAYER (JJ key A audio, F filter, N noise)
    //    Shift+letter  — JUMPS TO THAT SLICE, from anywhere, in any layer
    //    Ctrl+letter   — TOGGLES the thing whose initial it is
    //    Alt+letter    — an ACTION that is neither: speak, open, send, capture
    //    digit         — the fifth tier (Sprint 48): sends that message slot.
    //                    Bare digits only, top level only; no rows yet
    //  Every layer answers H with its own list and the slash key with the
    //  explorer.
    //
    //  THE ROWS ARE GROUPED BY TIER, and that order is load-bearing: it is
    //  the order H lists them in and the order both help pages walk, so an
    //  operator reading top to bottom meets the rule before the exceptions.
    //  The last group before Help is the debt — chords the grammar cannot
    //  yet place, each with its reason — and JjKeyGrammarTests holds that
    //  list in both directions, so it can only shrink.
    //
    //  Context stays "Leader" — a machine key other code matches on — and
    //  the label is "JJ key", which is what the thing is called (#512).
    // ────────────────────────────────────────────────────────────────
    private static readonly FixedKeyEntry[] LeaderCommands =
    {
        // ── Plain letters open a LAYER ─────────────────────────────────
        // JJ key A — the audio layer's door under the four-tier grammar (#515):
        // a plain letter opens a layer, and A is ruled for audio. Wired by the
        // Sprint 44 integration pass; Track I built the layer and Track J freed
        // the letter (Auto Notch moved to Ctrl+A), and neither could reach the
        // other's worktree to join them.
        new("Leader", "JJ key", "Ctrl+J, A", "Enter the audio layer: a letter picks what to adjust, arrows adjust, Enter keeps it, Escape puts it back",
            new[] { "audio", "layer", "volume", "level", "pc", "output", "headphone", "mic", "pan", "compander", "processor", "adjust", "leader" }, "Radio", "Audio")
            { OpensLayer = AudioLayerContext },
        // Audio Arc Track A (2026-08-11) — "adjust how I sound and what I hear".
        // Sprint 44 Track I (#514): volume mode and pan mode became ONE audio
        // layer on the value sub-layer engine. V still opens it — a second
        // door to the same room, conformant (a plain letter opening a layer)
        // and redundant, kept as a courtesy under #513 until V is wanted.
        new("Leader", "JJ key", "Ctrl+J, V", "Enter the audio layer: a letter picks what to adjust, arrows adjust, Enter keeps it, Escape puts it back",
            new[] { "volume", "audio", "level", "pc", "output", "headphone", "mic", "pan", "adjust", "mode", "layer", "leader" }, "Radio", "Audio")
            { OpensLayer = AudioLayerContext },
        // Sprint 37 Track C (#304) — the fine stereo-pan control, as a value
        // sub-layer (#305). Alt+P because the other tiers were taken: plain P is
        // APF, Shift+P the Speech Processor, and Ctrl+P became PC audio in
        // Sprint 44 Track J (#513). Since Track I this door opens the audio
        // layer with pan already picked. OUTSIDE THE GRAMMAR: a layer door on
        // the Alt tier, which only a plain letter should be. Pan's home is JJ
        // key A then P; this is a courtesy to the fingers that learned pan
        // mode, and retiring it is Noel's call (JjKeyGrammarTests.AltTierLayerDebt).
        new("Leader", "JJ key", "Ctrl+J, Alt+P",
            "Enter the audio layer on pan: arrows place the slice in the stereo field, Enter keeps it, Escape puts it back",
            new[] { "pan", "stereo", "balance", "left", "right", "center", "centre", "place",
                    "placement", "position", "field", "audio", "slice", "separate", "separation",
                    "apart", "ear", "mode", "layer", "leader" }, "Radio", "Audio")
            { OpensLayer = AudioLayerContext, ListName = Radios.Lexicon.Get("leader.help.name.jj_pan") },
        // Plain F and Shift+F spoke the TX and RX filter widths until Sprint
        // 44. Plain F is the filter layer's door now (#512) and both readouts
        // live inside it; Shift+F is slice F, per the Shift tier (#504). The
        // RX readout keeps its flat Ctrl+Alt+F as well, and the TX one is also
        // on the Radio menu. Wired by the Sprint 44 integration pass.
        new("Leader", "JJ key", "Ctrl+J, F", "Enter the filter layer: hold Left Shift for the low edge or Right Shift for the high edge, arrows move it, S speaks it",
            new[] { "filter", "layer", "width", "bandwidth", "edge", "low", "high", "narrow", "wide", "passband", "transmit", "receive", "leader" }, "Radio", "DSP")
            { OpensLayer = FilterLayerContext },
        // JJ key N — the noise layer (#518; ruled by Noel 2026-10-05, free
        // and the subject's own initial). Sprint 48 Track F: the ten noise
        // switches that spent eight plain letters and all four tiers at this
        // level are its residents, and no second door stays out here (ruled
        // 2026-10-10). Keywords carry what an operator HEARS — hiss, static,
        // crackle, birdie — as well as what the features are called.
        new("Leader", "JJ key", "Ctrl+J, N", "Enter the noise layer: a letter flips a noise filter on or off, Enter keeps it, Escape puts it back",
            new[] { "noise", "layer", "nr", "nb", "reduction", "blanker", "notch", "neural", "spectral",
                    "peak", "apf", "filter", "wideband", "hiss", "static", "crackle", "birdie", "leader" }, "Radio", "DSP")
            { OpensLayer = NoiseLayerContext },
        // JJ key T — the tuning layer (#518, the letter ruled 2026-11-09 20:42)
        // and JJ key B — the band layer (#1429 step 7, design 9.3 and 9.4;
        // both ruled 2026-12-16 17:32, Q5). DRAFT descriptions (#1429):
        // Codex writes the words.
        new("Leader", "JJ key", "Ctrl+J, T", "Enter the tuning layer: C or F picks a step for the arrows, Ctrl or Shift with the arrows tunes, S speaks, Ctrl+D tuning speech debounce",
            new[] { "tuning", "tune", "layer", "step", "coarse", "fine", "debounce", "round", "kilohertz", "leader" }, "Radio", "General")
            { OpensLayer = TuningLayerContext },
        new("Leader", "JJ key", "Ctrl+J, B", "Enter the band layer: Up and Down step bands, F3 to F9 and Shift+F3 to Shift+F6 jump to one, C the 60 meter channels, S speaks",
            new[] { "band", "bands", "layer", "jump", "meter", "sixty", "60", "channel", "channels", "leader" }, "Radio", "General")
            { OpensLayer = BandLayerContext },
        // JJ key M, the mode layer (#518, #515: "JJ key M A for AM, JJ key M S
        // for SAM"). WORDING PLACEHOLDER: awaiting Codex.
        new("Leader", "JJ key", "Ctrl+J, M", "Enter the mode layer: a letter for each mode, the brackets for the previous and next mode, Space says the mode",
            new[] { "mode", "modes", "layer", "usb", "lsb", "cw", "am", "fm", "sam", "dsb", "digital", "digu", "digl", "sideband", "leader" }, "Radio", "General")
            { OpensLayer = ModeLayerContext },

        // ── Shift+letter JUMPS TO THAT SLICE ───────────────────────────
        // The Shift tier (#515): Shift+letter is that slice, from anywhere,
        // inside any layer, and nothing else — all eight, F included (#504).
        new("Leader", "JJ key", "Ctrl+J, Shift+A through Shift+H", "Jump to that slice from anywhere — the letter is the slice",
            new[] { "slice", "jump", "leader", "letter", "go", "switch", "select" }, "Radio", "General")
            { ListName = Radios.Lexicon.Get("leader.help.name.slice_jump") },

        // ── Ctrl+letter TOGGLES the thing whose initial it is ──────────
        // Sprint 48 Track C moved the DSP toggles whose initial was free on
        // the Ctrl tier here from their plain letters — N, B, W, R, G, T —
        // and the earcons from Shift+T. Each is derived: the modifier says
        // "toggle", the letter says what. Sprint 48 Track F then moved the
        // five NOISE toggles among them — Ctrl+N, Ctrl+B, Ctrl+W, Ctrl+R,
        // Ctrl+A — INTO the noise layer (#518, ruled 2026-10-10: no second
        // door; the layer is where the infrequent lives), which is why this
        // group is shorter than the tier's rule suggests and Ctrl+N is free
        // again for #628.
        // Ctrl+P (PC audio on or off) had a row here from Sprint 44 Track J
        // until Sprint 48 Track F. The same switch sits inside the audio layer
        // on the same chord, beside O, which sets how loud it plays — two
        // doors into one toggle, and Noel's ruling of 2026-10-05 (#518) closed
        // the top-level one: the audio layer holds the switch for anything
        // whose level it already holds. The AudioLayerCommands row carries it.
        // Audio Arc Keys Track (2026-08-11) — the tone generator; a toggle on
        // its own initial since Sprint 48 Track C (it was plain G).
        new("Leader", "JJ key", "Ctrl+J, Ctrl+X", Radios.Lexicon.Get("audio.full_duplex.command"),
            new[] { "full", "duplex", "fdx", "toggle", "switch", "enable", "disable", "on", "off", "receive", "transmit" }, "Radio", "Audio")
            { ListName = Radios.Lexicon.Get("leader.help.name.jj_duplex") },
        new("Leader", "JJ key", "Ctrl+J, Ctrl+G", "Arm or disarm the TX test tone (replaces your microphone while transmitting)",
            new[] { "tone", "test", "generator", "arm", "disarm", "440", "transmit", "tx",
                    "audio", "check", "calibrate", "leader", "toggle" }, "Radio", "Audio")
            { ListName = Radios.Lexicon.Get("leader.help.name.jj_test_tone") },
        // #787, Tape Deck track 2: the radio's per-slice recorder, on the
        // ACTIVE slice. Record and play are switches on their own initials.
        // Group "Slice": Noel ruled slice record and play live under Slice
        // (2026-10-21 11:01), which is where the Command Finder files them.
        new("Leader", "JJ key", "Ctrl+J, Ctrl+R", "Record the active slice, or stop recording it — the radio's own recorder keeps one recording per slice, up to the last two minutes",
            new[] { "record", "recording", "recorder", "slice", "active", "capture", "tape", "save",
                    "buddy", "listen", "back", "radio", "leader", "toggle" }, "Radio", "Slice")
            { ListName = Radios.Lexicon.Get("leader.help.name.jj_slice_record") },
        // Check your audio Track B (#835): with VOX on and the VOX send box ticked,
        // Play keys the radio itself. DRAFT PROSE (#835): awaiting Noel
        new("Leader", "JJ key", "Ctrl+J, Ctrl+P", "Play the active slice's recording, or stop it — locally while receiving, on the air when already keyed, or keying the radio itself when VOX is on and sends key the radio",
            new[] { "play", "playback", "replay", "recording", "recorder", "slice", "active", "hear",
                    "listen", "back", "radio", "leader", "toggle" }, "Radio", "Slice")
            { ListName = Radios.Lexicon.Get("leader.help.name.jj_slice_play") },
        // Check your audio Track B (#835): the VOX send box, on its JJ key chord
        // (Noel, 2026-10-27 20:49: "ctrl+k is fine"). K for key. Group
        // "Audio", where the command is filed; Global, because the box is an
        // operator preference that needs no radio to change.
        // DRAFT PROSE (#835): awaiting Noel
        new("Leader", "JJ key", "Ctrl+J, Ctrl+K", "Sends key the radio with VOX, on or off — with it on and VOX on, a voice message or a played recording keys the radio itself, goes out whole, and hands back to VOX",
            new[] { "vox", "send", "sends", "key", "keys", "keying", "box", "play", "recording", "message",
                    "voice", "air", "transmit", "dropout", "leader", "toggle" }, "Global", "Audio"),
        new("Leader", "JJ key", "Ctrl+J, Ctrl+T", "Toggle meter tones",
            new[] { "meter", "tones", "leader", "toggle" }, "Global", "Audio")
            { ListName = Radios.Lexicon.Get("leader.help.name.jj_meter_tones") },
        // E for Earcons, the feature's own name; A for alert is Auto Notch.
        // It was Shift+T, the pre-grammar "other one of the pair".
        new("Leader", "JJ key", "Ctrl+J, Ctrl+E", "Toggle alert sounds (earcons)",
            new[] { "earcon", "earcons", "alert", "sounds", "leader", "toggle", "mute", "quiet" }, "Global", "Audio")
            { ListName = Radios.Lexicon.Get("leader.help.name.jj_alert_sounds") },
        // Sprint 36 Track C (#271) — the QSO signal analyzer. A start-or-stop
        // toggle on the letter "QSO" reaches for; the noise capture is Alt+Q,
        // one modifier away, and the modifier says which is the switch.
        new("Leader", "JJ key", "Ctrl+J, Ctrl+Q",
            "Start or stop the QSO signal analyzer — watch the S-meter, then hear what the signal did, QSB and all (press it again to stop and hear the report)",
            new[] { "qso", "signal", "analyzer", "analyse", "analyze", "capture", "watch",
                    "qsb", "fade", "fading", "fades", "flutter", "swing", "strength",
                    "smeter", "meter", "report", "peak", "trough", "average", "trend",
                    "rising", "falling", "coming", "up", "down", "leader" }, "Radio", "General")
            { ListName = Radios.Lexicon.Get("leader.help.name.jj_analyzer") },
        // Sprint 38 Track C (#337) — switch the S-meter's unit and keep it.
        // Ctrl+S because the chord echoes the flat key it CHANGES: Ctrl+S
        // reads the meter, this decides what it reads in. The description
        // names both units so a search for either idea finds it.
        //
        // For one day (#306, Sprint 37 Track G) this chord took a one-shot dBm
        // reading instead. Noel ruled the second reading out of scope on
        // 2026-08-28 — one unit is live at a time.
        new("Leader", "JJ key", "Ctrl+J, Ctrl+S",
            "Switch the S-meter between S-units and dBm — remembered for this radio",
            new[] { "dbm", "db", "signal", "strength", "smeter", "meter", "s-meter", "level",
                    "units", "unit", "toggle", "switch", "change", "s", "reading",
                    "precise", "precision", "fine", "exact",
                    "antenna", "compare", "comparison", "weak", "strong", "leader" },
            "Radio", "General")
            { ListName = Radios.Lexicon.Get("leader.help.name.jj_smeter_units") },
        // #362, ruled by Noel 2026-12-27 13:09: Logging mode's key, off
        // Ctrl+Shift+L. The registry row's own words.
        new("Leader", "JJ key", "Ctrl+J, Ctrl+L", "Enter or exit Logging mode",
            new[] { "logging", "log", "mode", "enter", "exit", "toggle", "leader" }, "Global", "General")
            { ListName = Radios.Lexicon.Get("leader.help.name.jj_logging") },
        // Sprint 30 Track D. A start-or-stop toggle on D for Diagnostics —
        // and the one of the two D toggles (tuning debounce is the other)
        // that has to work from inside a misbehaving dialog.
        new("Leader", "JJ key", "Ctrl+J, Ctrl+D",
            "Start or stop a detailed capture — everything the app is doing",
            new[] { "capture", "detailed", "diagnostic", "diagnostics", "trace", "tracing", "log",
                    "record", "bug", "problem", "report", "verbose", "leader" }, "Global", "General")
            { ListName = Radios.Lexicon.Get("leader.help.name.jj_capture") },

        // ── Ctrl+Shift+letter is the VARIANT of its Ctrl chord ──────────
        // #515, ruled 2026-10-05: Ctrl is the feature, Ctrl+Shift its
        // variant, for true siblings that share an initial. The computer's
        // recorder is the other recorder (#787): record to file beside
        // Ctrl+R, play from computer beside Ctrl+P. Group "Audio": computer
        // recording lives under Audio (Noel, 2026-10-21 11:01).
        new("Leader", "JJ key", "Ctrl+J, Ctrl+Shift+R", "Record to file: record what the radio plays through this computer, or stop",
            new[] { "record", "recording", "file", "computer", "save", "conversation", "qso", "capture",
                    "tape", "audio", "leader", "toggle" }, "Radio", "Audio"),
        // Tape Deck phase 2 (#835): keyed, it goes to the air.
        // DRAFT PROSE (#835): awaiting Noel
        new("Leader", "JJ key", "Ctrl+J, Ctrl+Shift+P", "Play from computer: play your last computer recording, or pause it and carry it on — on your speakers while receiving, on the air when already keyed, or keying the radio itself when VOX is on and sends key the radio; Escape stops it",
            new[] { "play", "playback", "replay", "recording", "file", "computer", "last", "listen",
                    "back", "audio", "leader", "toggle" }, "Global", "Audio"),

        // ── Alt+letter is an ACTION: speak, open, send, capture ────────
        // Sprint 48 Track C moved K, Q, E, L, M and O here from their plain
        // letters, and "read the recorded problems" from Ctrl+R. Alt+V, Alt+W
        // and Alt+N were already here.
        new("Leader", "JJ key", "Ctrl+J, Alt+K", "Mic check: speak your mic-audio verdict and level, nothing else",
            new[] { "mic", "check", "microphone", "audio", "level", "verdict", "gain", "query",
                    "how", "sound", "hot", "peak", "dbfs", "leader" }, "Radio", "Audio"),
        // DSP controls track (2026-08-11) — Q for "quiet": capture what the
        // band sounds like with nobody talking, so Spectral NR can subtract it.
        // #515 names this chord as the Alt tier's own example.
        new("Leader", "JJ key", "Ctrl+J, Alt+Q", "Capture a noise profile for Captured noise (press Alt+Q again to cancel)",
            new[] { "noise", "profile", "capture", "quiet", "qrn", "sample", "spectral", "sub",
                    "subtraction", "baseline", "leader", "captured", "pc spectral nr" }, "Radio", "DSP")
            { ListName = Radios.Lexicon.Get("leader.help.name.jj_noise_capture") },
        // Sprint 33 Track F (#153). E for echo, and E is a single dit — the
        // smallest character in Morse, for the one chord that only ever answers
        // in Morse. Shift+E is slice E and Ctrl+E the earcons: three verbs on
        // one letter.
        new("Leader", "JJ key", "Ctrl+J, Alt+E", "Re-send recent CW notifications — press again for earlier ones",
            new[] { "repeat", "cw", "morse", "echo", "again", "history", "recent", "earlier",
                    "back", "previous", "missed", "resend", "code", "leader" }, "Global", "Audio")
            { ListName = Radios.Lexicon.Get("leader.help.name.jj_cw_again") },
        new("Leader", "JJ key", "Ctrl+J, Alt+L", "Speak log statistics",
            new[] { "log", "statistics", "stats", "leader" }, "Global", "Logging")
            { ListName = Radios.Lexicon.Get("leader.help.name.jj_log_statistics") },
        // Alt+M since Sprint 48 Track C: plain M is ruled for the mode layer.
        new("Leader", "JJ key", "Ctrl+J, Alt+M", "Open the memories dialog",
            new[] { "memory", "memories", "leader" }, "Radio", "Dialog")
            { ListName = Radios.Lexicon.Get("leader.help.name.jj_memories") },
        // Sprint 35 Track D (#253). O for "what is On". The diagnostics family
        // is Ctrl+D (record), Alt+R (read what went wrong) and this one (read
        // what is running and costing something right now).
        new("Leader", "JJ key", "Ctrl+J, Alt+O",
            "Say what is still running and what it is costing — recording, captures, meter tones",
            new[] { "running", "on", "still", "what", "recording", "record", "instrumentation",
                    "capture", "meter", "stream", "transcript", "tones", "cost", "costing",
                    "size", "megabytes", "disk", "left", "forgot", "diagnostic", "diagnostics",
                    "leader" }, "Global", "General")
            { ListName = Radios.Lexicon.Get("leader.help.name.jj_still_running") },
        // Sprint 31 Track Q (#100). R for "Recorded problems". It was Ctrl+R,
        // chosen when that was the only free R; reading a list is an action,
        // so Sprint 48 Track C moved it here and gave Ctrl+R to Neural NR.
        new("Leader", "JJ key", "Ctrl+J, Alt+R",
            "Read the problems recorded this session",
            new[] { "problem", "problems", "recorded", "failure", "failed", "error", "errors",
                    "wrong", "issue", "issues", "went", "missed", "notification", "diagnostic",
                    "diagnostics", "history", "leader" }, "Global", "General")
            { ListName = Radios.Lexicon.Get("leader.help.name.jj_problems") },
        // Sprint 36 Track F (#269). V for Version; Alt because bare V opens the
        // audio layer. The first Alt chord in the layer — WpfKeyConverter
        // resolves Key.System before the switch sees it, so the trap that
        // killed the 2026-08-13 Alt+L binding does not reach here.
        new("Leader", "JJ key", "Ctrl+J, Alt+V",
            "Speak the version and build date of this copy",
            new[] { "version", "build", "which", "number", "release", "debug", "nightly",
                    "date", "built", "tester", "report", "identify", "about", "copy",
                    "running", "installed", "update", "updated", "leader" }, "Global", "General")
            { ListName = Radios.Lexicon.Get("leader.help.name.jj_version") },
        // Sprint 44 Track Q (#154): the window census, in the operator's
        // hands. W for Windows, on the Alt tier because it is an action
        // (#515); Ctrl+W is the Wideband NB toggle. Global: it answers "what
        // is on my screen" whether or not a radio is talking to us, and the
        // time you ask is usually when nothing is.
        new("Leader", "JJ key", "Ctrl+J, Alt+W",
            "List every window on your screen — which one has the keyboard, which program owns each, and whether that program is still running",
            new[] { "windows", "window", "screen", "foreground", "focus", "keyboard", "stuck", "frozen",
                    "hung", "dialog", "which", "what", "where", "program", "process", "alive", "dead",
                    "responding", "lost", "invisible", "orphan", "census", "on", "my", "leader" },
            "Global", "General")
            { ListName = Radios.Lexicon.Get("leader.windows.list_name") },
        // Sprint 46 Track D (#482): N for Notch on the Alt tier, because
        // opening a manager is an action rather than a layer or a toggle
        // (#515). Keywords carry "birdie" and "carrier" on purpose — an
        // operator hunting the steady tone sitting on top of a signal will
        // search for what they can hear, not for what the feature is called.
        new("Leader", "JJ key", "Ctrl+J, Alt+N", "Tracking notch filters: place a deep narrow notch on a birdie and let the radio hold it there",
            new[] { "tnf", "tracking", "notch", "filter", "birdie", "carrier", "heterodyne", "tone",
                    "whistle", "interference", "qrm", "permanent", "deep", "narrow", "leader" },
            "Radio", "DSP"),
        // Tape Deck track 4 (#787): F for Files, ruled by Noel 2026-10-24
        // 15:50. Opening a dialog is an action. Works with no radio.
        new("Leader", "JJ key", "Ctrl+J, Alt+F", "Recorded QSOs: your computer recordings, to play, trim, save as another format, delete or prune",
            new[] { "recorded", "recordings", "recording", "qso", "qsos", "files", "file", "list", "trim",
                    "save", "export", "mp3", "delete", "prune", "computer", "leader" },
            "Global", "Audio"),
        // #835: C for Check, ruled by Noel 2026-10-27 14:59. Opening a window
        // is an action. It opens Check your audio and never starts the check
        // (13:57). Keywords are the words an operator hunting "how do I sound"
        // would try, including the method names' own words.
        new("Leader", "JJ key", "Ctrl+J, Alt+C", "The Check Your Audio tool — test your microphone, hear yourself, or record and play back. Opening it never keys the radio",
            new[] { "check", "audio", "hear", "myself", "yourself", "sound", "microphone", "mic", "test",
                    "monitor", "record", "playback", "loopback", "off-air", "verdict", "level", "leader" },
            "Global", "Audio")
            { ListName = Radios.Lexicon.Get("leader.help.name.jj_check") },
        // Unified takes (#864): T for takes, ruled by Noel 2026-11-07 (C17),
        // with Alt+Shift+T as the flat key. Opens Play takes; never starts a check or keys.
        new("Leader", "JJ key", "Ctrl+J, Alt+T", "Play takes: every take of your audio, to play, compare, read, note, rename its test, save a copy or delete. Opening it never keys the radio",
            new[] { "takes", "take", "play takes", "compare takes", "recordings of my audio", "compare", "test",
                    "heard on the air", "radio recording", "looped back", "diagnostic", "leader" },
            "Global", "Audio"),

        // ── Not yet in the grammar — each with the reason, and a home ──
        // A toggle whose Ctrl initial is spoken for cannot derive a chord,
        // and a plain letter cannot be a one-shot under #515. JjKeyGrammarTests
        // lists every one of these as debt and fails if one is missing or
        // paid. Sprint 48 Track F paid nine lines of this list into the noise
        // and audio layers (#518); #1429 step 7 paid the last plain letter,
        // D for tuning speech debounce, into the tuning layer as its Ctrl+D.
        // Two Ctrl chords that are not toggles, kept on purpose. Ctrl+C is
        // copy because it is copy everywhere in Windows (#433), and that rule
        // outranks ours. Ctrl+F stays where it is: Alt+F, where the grammar
        // would put it, was held for #515's UNRULED "Alt means speak it"
        // proposal and has been spent on Recorded QSOs (Noel, 2026-10-24
        // 15:50), so there is nowhere on the Alt tier for it to go.
        new("Leader", "JJ key", "Ctrl+J, Ctrl+C", "Copy the message the history walk is sitting on",
            new[] { "copy", "clipboard", "paste", "spoken", "speech", "message", "report",
                    "text", "share", "leader" }, "Global", "General")
            { ListName = Radios.Lexicon.Get("leader.help.name.jj_copy") },
        new("Leader", "JJ key", "Ctrl+J, Ctrl+F", "Enter a frequency",
            new[] { "frequency", "enter", "leader" }, "Radio", "General")
            { ListName = Radios.Lexicon.Get("leader.help.name.jj_frequency") },
        // The JJ key route to F2's "Go to Home" (#1429 step 7, design 6; Q5,
        // ruled 2026-12-16 17:32): the Home key itself. Not a letter, so it
        // sits on no tier; JjKeyGrammarTests.NonLetterArms declares it.
        // DRAFT description (#1429): Codex writes the words.
        new("Leader", "JJ key", "Ctrl+J, Home", "Go to Home's Frequency field, as F2 does",
            new[] { "home", "go", "jump", "frequency", "field", "f2", "back", "return", "leader" }, "Radio", "General")
            { ListName = Radios.Lexicon.Get("leader.help.name.jj_home") },

        // ── Help, and the way out ───────────────────────────────────────
        // The two help doors every layer has (#514, #519). H lists this
        // layer's commands; the slash key opens the JJ key explorer, a map of
        // every layer you move through at your own pace. Two rows because they
        // are two surfaces — "?" was once a second door to the list and is the
        // explorer's now, so the physical key means one thing however it
        // arrives. KeyDisplay keeps the glyph because LeaderChordParser reads
        // it; the spoken form names the keystroke (#303).
        new("Leader", "JJ key", "Ctrl+J, H", "Open the list of JJ key commands — one per row, to arrow through at your own pace",
            new[] { "leader", "jj", "help", "list", "commands", "keys", "what" }, "Global", "help")
            { ListName = Radios.Lexicon.Get("leader.help.name.key_list") },
        new("Leader", "JJ key", "Ctrl+J, /", "Open the JJ key explorer — every layer and its keys, at your own pace",
            new[] { "leader", "jj", "help", "explorer", "explore", "browse", "tree", "map",
                    "layer", "layers", "keys", "slash", "question", "shift slash" }, "Global", "help")
            { KeySpoken = "Ctrl+J, slash", ListName = Radios.Lexicon.Get("leader.help.name.explorer") },
        new("Leader", "JJ key", "Ctrl+J, Escape", "Close the JJ key layer",
            new[] { "leader", "cancel", "escape" }, "Global", "help")
            { ListName = Radios.Lexicon.Get("leader.help.name.jj_leave") },
    };

    // ────────────────────────────────────────────────────────────────
    //  Leader near-miss lookup (#206, Sprint 35 Track E)
    // ────────────────────────────────────────────────────────────────

    /// <summary>
    /// Chord → (spoken key name, description) for every advertised leader
    /// follow-on, built once from <see cref="LeaderCommands"/> via
    /// <see cref="Radios.LeaderChordParser"/>.
    /// </summary>
    private static Dictionary<WinFormsKeys, (string KeyName, string Description)>? _leaderChords;

    private static Dictionary<WinFormsKeys, (string KeyName, string Description)> LeaderChords()
    {
        var table = _leaderChords;
        if (table != null) return table;

        table = new Dictionary<WinFormsKeys, (string, string)>();
        foreach (var e in LeaderCommands)
        {
            foreach (var chord in Radios.LeaderChordParser.ParseDisplay(e.KeyDisplay, e.ExcludedKeys))
            {
                // Brief, not the full description: this table exists only to
                // answer the near-miss, and the near-miss is a one-breath
                // recovery line, not a help entry (#206). See LeaderPhrase.
                if (!table.ContainsKey(chord))
                    table[chord] = (KeyManifest.FormatKey(chord), Radios.LeaderPhrase.Brief(e.Description));
            }
        }
        _leaderChords = table;
        return table;
    }

    /// <summary>
    /// The head of a row's description - the short name, without the clause
    /// that explains it. Rows are written "Short NAME — the long explanation",
    /// so the head is what a near-miss wants: the operator pressed the wrong
    /// key and needs to hear which key is right, not a paragraph about it.
    /// </summary>
    /// <remarks>
    /// Both near-miss paths call this, deliberately. When the value
    /// layer and the leader each rendered their own sentence they drifted into
    /// two vocabularies for one idea, which is the same shape as the pan words
    /// scale (#536) and the restore list's two renderers - so the shortening
    /// lives in ONE place and both callers take it from here.
    /// </remarks>
    internal static string ShortDescription(string description)
    {
        if (string.IsNullOrWhiteSpace(description)) return "";
        int dash = description.IndexOf(" — ", System.StringComparison.Ordinal);
        if (dash > 0) return description.Substring(0, dash).Trim();
        int semi = description.IndexOf(';');
        if (semi > 0) return description.Substring(0, semi).Trim();
        return description.Trim();
    }

    /// <summary>
    /// When an unbound leader chord is one modifier away from a bound one,
    /// name the bound neighbour so "Unknown command" becomes a recovery.
    /// </summary>
    /// <remarks>
    /// <para>
    /// #206: the JJ layer mixes bare, Shift and Ctrl tiers on the same
    /// letters, so the muscle memory built by Ctrl+A and Ctrl+D carries
    /// straight into Ctrl+G, where nothing is bound. Noel pressed exactly
    /// that on 2026-08-23 and got "Unknown command. Press H for help." — a
    /// dead end that asks a blind operator standing inside a modal layer to
    /// leave it and listen to thirty entries for the one letter they nearly
    /// pressed, when the registry already knows the answer.
    /// </para>
    /// <para>
    /// At most ONE alternative comes back, bare form first — that is the most
    /// likely intent (see <see cref="Radios.LeaderChordParser.NearMissCandidates"/>).
    /// Returns false when the pressed chord is actually bound (not this
    /// method's business) or when no neighbouring tier is bound either.
    /// </para>
    /// </remarks>
    public static bool TryFindLeaderNearMiss(WinFormsKeys pressed,
        out string altKeyName, out string altDescription)
        => TryFindLeaderNearMiss(pressed, out _, out altKeyName, out altDescription);

    /// <summary>
    /// The near miss, with the bound chord itself as well as its spoken name,
    /// so the leader can stay armed for exactly that chord (#693, ruled
    /// 2026-10-06 under #695: the layer stays armed for H, slash, Escape and
    /// the named chord).
    /// </summary>
    public static bool TryFindLeaderNearMiss(WinFormsKeys pressed,
        out WinFormsKeys altChord, out string altKeyName, out string altDescription)
    {
        altChord = WinFormsKeys.None;
        altKeyName = "";
        altDescription = "";

        var table = LeaderChords();
        if (table.ContainsKey(pressed)) return false;

        foreach (var candidate in Radios.LeaderChordParser.NearMissCandidates(pressed))
        {
            if (table.TryGetValue(candidate, out var hit))
            {
                altChord = candidate;
                altKeyName = hit.KeyName;
                altDescription = ShortDescription(hit.Description);
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// The near miss, and a SECOND chord to name beside it (#835 fix round;
    /// Noel, 2026-10-28 21:25, "the slipped-K near-miss names BOTH Ctrl+K and
    /// Alt+K"). When a bare letter's near miss is its Ctrl chord and the same
    /// letter also has an Alt chord, both are named: the one-shots moved to
    /// Alt (K the mic check, Q the noise profile, E the CW re-send), and a
    /// letter that has since gained a Ctrl switch would otherwise point only
    /// at the switch, away from the thing an operator with the old map was
    /// reaching for. <paramref name="secondChord"/> is <c>Keys.None</c> when
    /// there is no second.
    /// </summary>
    public static bool TryFindLeaderNearMiss(WinFormsKeys pressed,
        out WinFormsKeys altChord, out string altKeyName, out string altDescription,
        out WinFormsKeys secondChord, out string secondKeyName, out string secondDescription)
    {
        secondChord = WinFormsKeys.None;
        secondKeyName = "";
        secondDescription = "";
        if (!TryFindLeaderNearMiss(pressed, out altChord, out altKeyName, out altDescription)) return false;

        WinFormsKeys code = pressed & WinFormsKeys.KeyCode;
        bool bare = (pressed & WinFormsKeys.Modifiers) == WinFormsKeys.None;
        if (bare && altChord == (code | WinFormsKeys.Control)
            && LeaderChords().TryGetValue(code | WinFormsKeys.Alt, out var hit))
        {
            secondChord = code | WinFormsKeys.Alt;
            secondKeyName = hit.KeyName;
            secondDescription = ShortDescription(hit.Description);
        }
        return true;
    }

    // ────────────────────────────────────────────────────────────────
    //  Value sub-layer near-miss lookup (#547, Sprint 45 Track C2)
    // ────────────────────────────────────────────────────────────────

    /// <summary>
    /// Context → (chord → spoken key name, brief description) for the LETTER
    /// chords one layer advertises, built once per layer from its own rows.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Letters only, deliberately.</b> The near-miss answer exists for the
    /// layers' letter grammar — a plain letter picks, Ctrl+letter flips,
    /// Shift+letter jumps to a slice (#515) — and that is the tier where a
    /// slipped modifier is predictable. Everything else keeps the old
    /// unhandled-key answer untouched: Ctrl+Home still means "top of the
    /// document" on its way out, and a layer is never in the business of
    /// refusing Tab, Space or a function key.
    /// </para>
    /// <para>
    /// Without the restriction the behaviour would depend on how a row
    /// happens to be WRITTEN. "Home / End / 0" contributes nothing today only
    /// because the parser cannot read a slash list; rewrite it as "Home or End
    /// or 0" and Ctrl+Home would silently start being refused. A rule that
    /// turns on a punctuation choice in a help string is not a rule.
    /// </para>
    /// </remarks>
    private static readonly Dictionary<string, Dictionary<WinFormsKeys, (string KeyName, string Description)>>
        _layerChords = new Dictionary<string, Dictionary<WinFormsKeys, (string, string)>>();

    private static Dictionary<WinFormsKeys, (string KeyName, string Description)> LayerChords(string context)
    {
        lock (_layerChords)
        {
            if (_layerChords.TryGetValue(context, out var cached)) return cached;

            var table = new Dictionary<WinFormsKeys, (string, string)>();
            foreach (var e in LayerCommands(context))
            {
                foreach (var chord in Radios.LeaderChordParser.ParseDisplay(e.KeyDisplay, e.ExcludedKeys))
                {
                    WinFormsKeys code = chord & WinFormsKeys.KeyCode;
                    if (code < WinFormsKeys.A || code > WinFormsKeys.Z) continue;
                    // Brief, not the full row: the operator has already made a
                    // mistake and wants the name of the key they nearly
                    // pressed, not its paragraph (#206). Same rendering the
                    // leader near-miss uses, from the same rows H lists.
                    if (!table.ContainsKey(chord))
                        table[chord] = (KeyManifest.FormatKey(chord), Radios.LeaderPhrase.Brief(e.Description));
                }
            }
            _layerChords[context] = table;
            return table;
        }
    }

    /// <summary>
    /// When a letter a value sub-layer does not take is one modifier away
    /// from one it does, name the neighbour — so an accidental bare B becomes
    /// a recovery instead of an unannounced exit (#547).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The layer's own answer to "which keys are these?" is
    /// <see cref="LayerCommands"/>, and this reads the same table, so the
    /// recovery line and the H list cannot describe one chord two ways.
    /// </para>
    /// <para>
    /// The candidate ORDER is
    /// <see cref="Radios.LeaderChordParser.LayerNearMissCandidates"/> and not
    /// the leader's: inside a layer the neighbour of a bare letter is its Ctrl
    /// form, on the same subject, and not its Shift form, which changes slice.
    /// </para>
    /// <para>
    /// Returns false when the pressed chord is itself advertised (not this
    /// method's business — the layer handled it), when it is not a letter, or
    /// when no neighbouring tier is advertised either.
    /// </para>
    /// </remarks>
    public static bool TryFindLayerNearMiss(string context, WinFormsKeys pressed,
        out string altKeyName, out string altDescription)
    {
        altKeyName = "";
        altDescription = "";

        WinFormsKeys code = pressed & WinFormsKeys.KeyCode;
        if (code < WinFormsKeys.A || code > WinFormsKeys.Z) return false;

        var table = LayerChords(context);
        if (table.ContainsKey(pressed)) return false;

        foreach (var candidate in Radios.LeaderChordParser.LayerNearMissCandidates(pressed))
        {
            if (table.TryGetValue(candidate, out var hit))
            {
                altKeyName = hit.KeyName;
                altDescription = ShortDescription(hit.Description);
                return true;
            }
        }
        return false;
    }

    // ────────────────────────────────────────────────────────────────
    //  The audio layer (Sprint 44 Track I, #514) — pan and volume, one
    //  layer on the value sub-layer engine. Opened by Ctrl+J, V, and by
    //  Ctrl+J, Alt+P with pan already picked, until Track J's four-tier
    //  allocation (#515) gives it JJ key A. Truth source:
    //  Radios.ValueSubLayer.HandleKey plus the definition in
    //  KeyCommands.EnterAudioLayer; the engine is unit-tested in
    //  Radios.Tests and the H list is generated from THIS table, so a key
    //  missing here is missing from the layer's own help.
    //
    //  Letters pick the target and Up/Down adjust everything; Left/Right
    //  ALSO adjust pan, because for that one target direction means
    //  something real. Plain H is help in every layer (#514), so
    //  headphone wears Ctrl; plain P is PC output, so pan wears Ctrl too.
    //  Shift+letter jumps to a slice from inside the layer (#515) — the
    //  layer never spends A-F on slices.
    // ────────────────────────────────────────────────────────────────
    public const string AudioLayerContext = "AudioLayer";
    public const string FilterLayerContext = "FilterLayer";
    public const string NoiseLayerContext = "NoiseLayer";
    public const string TuningLayerContext = "TuningLayer";
    public const string BandLayerContext = "BandLayer";
    public const string ModeLayerContext = "ModeLayer";

    // Sprint 44 Track N (#524): V, Ctrl+M, Ctrl+A and Ctrl+B are PROVISIONAL
    // letters — Noel has not ruled the map. They sit on keys that were free
    // so nothing that had a letter moved; see the region comment above
    // KeyCommands.EnterAudioLayer.
    private static readonly FixedKeyEntry[] AudioLayerCommands =
    {
        new(AudioLayerContext, "Audio layer", "V", "Slice volume — how loud the slice you're on sits in the mix, 0 to 100; Up and Down adjust; follows a slice jump",
            new[] { "volume", "slice", "level", "loud", "gain", "audio", "mix", "quiet" }, "Radio", "Audio"),
        new(AudioLayerContext, "Audio layer", "Ctrl+H", "On-radio headphone volume — the radio's own headphone jack; Up and Down adjust",
            new[] { "headphone", "headphones", "earphones", "volume", "on-radio", "jack", "level" }, "Radio", "Audio"),
        new(AudioLayerContext, "Audio layer", "O", "PC output volume in dB — how loud radio audio plays through this computer; Up and Down adjust",
            new[] { "pc", "output", "volume", "computer", "playback", "boost", "db", "remote", "audio", "level" }, "Radio", "Audio"),
        new(AudioLayerContext, "Audio layer", "M", "Mic level — your transmit audio level, PC audio included; Up and Down adjust",
            new[] { "mic", "microphone", "level", "gain", "transmit", "audio" }, "Radio", "Audio"),
        new(AudioLayerContext, "Audio layer", "L", "On-radio line out volume — the radio's own line out jack; Up and Down adjust",
            new[] { "line", "out", "lineout", "volume", "on-radio", "jack", "level" }, "Radio", "Audio"),
        new(AudioLayerContext, "Audio layer", "C", "Compander level; Up and Down adjust",
            new[] { "compander", "level", "compression", "transmit" }, "Radio", "Transmit"),
        new(AudioLayerContext, "Audio layer", "S", "Speech processor mode: Normal, DX, DX plus; Up and Down step",
            new[] { "speech", "processor", "proc", "mode", "dx", "transmit" }, "Radio", "Transmit"),
        // #565: the two numbers that make VOX work. X because V is slice
        // volume; D for delay. Both were free letters; Noel vetoes by ear.
        new(AudioLayerContext, "Audio layer", "X", "VOX gain — how loud your voice must be before VOX keys the radio; Up and Down adjust",
            new[] { "vox", "gain", "threshold", "sensitivity", "level", "voice", "trip", "key", "transmit" }, "Radio", "Transmit"),
        new(AudioLayerContext, "Audio layer", "D", "VOX delay — how long the radio stays keyed after you stop talking, in milliseconds; Up and Down adjust, Shift moves one radio step",
            new[] { "vox", "delay", "hang", "hang time", "release", "drop", "milliseconds", "ms", "transmit" }, "Radio", "Transmit"),
        new(AudioLayerContext, "Audio layer", "P", "Pan for the slice you're on — Left and Right, or Up and Down, place it in the stereo field; Shift moves by one, 0 centers",
            new[] { "pan", "stereo", "balance", "left", "right", "center", "centre", "place",
                    "placement", "position", "field", "slice", "separate", "separation", "apart", "ear" }, "Radio", "Audio"),
        new(AudioLayerContext, "Audio layer", "Up / Down", "Adjust the picked target; Shift moves by one",
            new[] { "adjust", "up", "down", "fine", "shift" }, "Radio", "Audio")
            { ListName = Radios.Lexicon.Get("leader.help.name.level") },
        new(AudioLayerContext, "Audio layer", "Home / End / 0", "Place the picked target without hunting for it: Home is minimum, End is maximum, 0 is center — zero on a target with no center",
            new[] { "home", "end", "zero", "minimum", "maximum", "min", "max", "hard", "left", "right",
                    "center", "centre", "full", "off", "jump", "slam", "place" }, "Radio", "Audio")
            { KeySpoken = "Home, End or 0", ListName = Radios.Lexicon.Get("leader.help.name.place") },
        new(AudioLayerContext, "Audio layer", "Ctrl+M", "Mute or unmute the slice you're on — one press, the same mute as M on Home",
            new[] { "mute", "unmute", "silence", "quiet", "slice", "toggle", "switch" }, "Radio", "Audio")
            { ListName = Radios.Lexicon.Get("leader.help.name.slice_mute") },
        new(AudioLayerContext, "Audio layer", "Ctrl+P", "Turn PC audio on or off — whether radio audio plays through this computer at all; O sets how loud",
            new[] { "pc", "audio", "on", "off", "toggle", "switch", "computer", "playback", "hear", "remote", "sound" }, "Radio", "Audio")
            { ListName = Radios.Lexicon.Get("leader.help.name.pc_audio") },
        new(AudioLayerContext, "Audio layer", "Ctrl+B", "Binaural receive on or off — the radio's own stereo widening of what you hear",
            new[] { "binaural", "stereo", "wide", "widening", "receive", "toggle", "switch", "ears", "headphones" }, "Radio", "Audio"),
        // Sprint 48 Track F (#518): the switch beside the level. Plain C in
        // here is the compander LEVEL and plain S the processor MODE; Ctrl
        // flips each on or off. Both chords are provisional like every
        // letter in this table (#524). They were plain C and Shift+P at the
        // top level.
        new(AudioLayerContext, "Audio layer", "Ctrl+C", "Compander on or off — C sets its level",
            new[] { "compander", "compression", "tx", "transmit", "voice", "toggle", "switch" }, "Radio", "Transmit"),
        new(AudioLayerContext, "Audio layer", "Ctrl+S", "Speech processor on or off — S sets its mode",
            new[] { "speech", "processor", "proc", "tx", "transmit", "voice", "toggle", "switch" }, "Radio", "Transmit"),
        new(AudioLayerContext, "Audio layer", "Shift+A through Shift+H", "Jump to that slice without leaving the layer — slice volume, mute and pan follow you to it",
            new[] { "slice", "jump", "letter" }, "Radio", "Audio")
            { ListName = Radios.Lexicon.Get("leader.help.name.slice_jump") },
        // WORDING PLACEHOLDER (#778): awaiting Codex.
        new(AudioLayerContext, "Audio layer", "0-9", "Type a number for the setting you are on, then Enter",
            new[] { "type", "number", "digits", "enter", "exact", "value" }, "Radio", "Audio")
            { ListName = Radios.Lexicon.Get("leader.help.name.type_number"), ListGroup = "adjust" },
        new(AudioLayerContext, "Audio layer", "Enter", "Keep every change and leave the audio layer",
            new[] { "keep", "confirm", "enter", "exit" }, "Radio", "Audio")
            { ListName = Radios.Lexicon.Get("leader.help.name.leave_keeping") },
        new(AudioLayerContext, "Audio layer", "Escape", "Put back everything you moved and leave the audio layer",
            new[] { "cancel", "restore", "undo", "back", "escape", "exit" }, "Radio", "Audio")
            { ListName = Radios.Lexicon.Get("leader.help.name.leave_undoing") },
        new(AudioLayerContext, "Audio layer", "H", "List the audio layer's keys",
            new[] { "help", "list", "keys" }, "Radio", "help")
            { ListName = Radios.Lexicon.Get("leader.help.name.key_list") },
        new(AudioLayerContext, "Audio layer", "?", "Open the JJ key explorer on this layer — the whole map as a tree, this branch open",
            new[] { "help", "explore", "explorer", "tree", "question", "shift slash" }, "Radio", "help")
            { KeySpoken = "Shift slash", ListName = Radios.Lexicon.Get("leader.help.name.explorer") },
    };

    // ────────────────────────────────────────────────────────────────
    //  The filter layer (Sprint 44 Track I, #516) — JJ key F once Track J
    //  wires the door. The modifier picks the TARGET and the key picks the
    //  VERB: Left Shift is the low edge, Right Shift the high edge, no
    //  modifier the whole filter. Truth source: Radios.ValueSubLayer with
    //  the definition in KeyCommands.EnterFilterLayer. The bracket chords
    //  above work in here too, as this layer's own keys (#778).
    // ────────────────────────────────────────────────────────────────
    private static readonly FixedKeyEntry[] FilterLayerCommands =
    {
        new(FilterLayerContext, "Filter layer", "Left Shift + Left / Right", "Walk the low edge of the filter",
            new[] { "filter", "low", "edge", "lower", "walk", "left shift" }, "Radio", "Filter")
            { ListName = Radios.Lexicon.Get("leader.help.name.filter_low_edge") },
        new(FilterLayerContext, "Filter layer", "Right Shift + Left / Right", "Walk the high edge of the filter",
            new[] { "filter", "high", "edge", "upper", "walk", "right shift" }, "Radio", "Filter")
            { ListName = Radios.Lexicon.Get("leader.help.name.filter_high_edge") },
        new(FilterLayerContext, "Filter layer", "Left / Right", "Slide the whole filter down or up, width intact",
            new[] { "filter", "slide", "passband", "shift", "move", "whole" }, "Radio", "Filter")
            { ListName = Radios.Lexicon.Get("leader.help.name.filter_whole") },
        new(FilterLayerContext, "Filter layer", "Up / Down", "Slide the whole filter up or down, width intact",
            new[] { "filter", "slide", "passband", "shift", "move", "whole" }, "Radio", "Filter")
            { ListName = Radios.Lexicon.Get("leader.help.name.filter_whole") },
        new(FilterLayerContext, "Filter layer", "Ctrl+Up / Ctrl+Down", "Widen or narrow the filter about its center",
            new[] { "filter", "width", "widen", "narrow", "wider", "narrower", "bandwidth", "center" }, "Radio", "Filter")
            { ListName = Radios.Lexicon.Get("leader.help.name.filter_width") },
        new(FilterLayerContext, "Filter layer", "Home / End / 0", "Send whatever you're holding straight to a place: Home its lowest, End its highest, 0 zero hertz. The same Shift that walks an edge sends it, no Shift sends the whole filter, Ctrl sends the width",
            new[] { "home", "end", "zero", "limit", "rail", "minimum", "maximum", "min", "max", "hard",
                    "narrowest", "widest", "slam", "jump", "place", "carrier", "edge", "width" }, "Radio", "Filter")
            { KeySpoken = "Home, End or 0", ListName = Radios.Lexicon.Get("leader.help.name.filter_place") },
        new(FilterLayerContext, "Filter layer", "[ / ]", "Widen the filter: [ moves the lower edge down, ] moves the upper edge up",
            new[] { "filter", "widen", "edge", "bracket" }, "Radio", "Filter")
            { ListName = Radios.Lexicon.Get("leader.help.name.filter_wider") },
        new(FilterLayerContext, "Filter layer", "Shift+[ / Shift+]", "Slide the passband left or right",
            new[] { "filter", "slide", "passband", "bracket" }, "Radio", "Filter")
            { ListName = Radios.Lexicon.Get("leader.help.name.filter_whole") },
        new(FilterLayerContext, "Filter layer", "Ctrl+[ / Ctrl+]", "Squeeze or pull both filter edges",
            new[] { "filter", "squeeze", "pull", "narrow", "widen", "bracket" }, "Radio", "Filter")
            { ListName = Radios.Lexicon.Get("leader.help.name.filter_width") },
        new(FilterLayerContext, "Filter layer", "Alt+[ / Alt+]", "Cycle filter presets",
            new[] { "filter", "preset", "cycle", "bracket" }, "Radio", "Filter")
            { ListName = Radios.Lexicon.Get("leader.help.name.filter_presets") },
        new(FilterLayerContext, "Filter layer", "Alt+Shift+[ / Alt+Shift+]", "Grab the low or high filter edge, so brackets move just that edge; the same key again or Escape lets go, the other one switches edges; while an edge is held, Shift and Ctrl with a bracket leave the filter alone",
            new[] { "filter", "edge", "grab", "low", "high", "hold", "bracket" }, "Radio", "Filter")
            { ListName = Radios.Lexicon.Get("leader.help.name.filter_edge_held") },
        new(FilterLayerContext, "Filter layer", "Ctrl+Shift+[ / Ctrl+Shift+]", "Nudge TX filter low edge down or up",
            new[] { "tx", "filter", "low", "transmit", "bracket" }, "Radio", "Filter")
            { ListName = Radios.Lexicon.Get("leader.help.name.filter_tx_low") },
        new(FilterLayerContext, "Filter layer", "Ctrl+Alt+[ / Ctrl+Alt+]", "Nudge TX filter high edge down or up",
            new[] { "tx", "filter", "high", "transmit", "bracket" }, "Radio", "Filter")
            { ListName = Radios.Lexicon.Get("leader.help.name.filter_tx_high") },
        new(FilterLayerContext, "Filter layer", "S", "Speak the whole filter",
            new[] { "filter", "speak", "read", "width", "edges" }, "Radio", "Filter")
            { ListName = Radios.Lexicon.Get("leader.help.name.filter_say"), ListGroup = "action" },
        new(FilterLayerContext, "Filter layer", "Left Shift + S", "Speak the low edge",
            new[] { "filter", "speak", "read", "low", "edge" }, "Radio", "Filter")
            { ListName = Radios.Lexicon.Get("leader.help.name.filter_say_low") },
        new(FilterLayerContext, "Filter layer", "Right Shift + S", "Speak the high edge",
            new[] { "filter", "speak", "read", "high", "edge" }, "Radio", "Filter")
            { ListName = Radios.Lexicon.Get("leader.help.name.filter_say_high") },
        new(FilterLayerContext, "Filter layer", "T", "Work on the transmit filter — one for the whole radio",
            new[] { "filter", "transmit", "tx" }, "Radio", "Filter")
            { ListName = Radios.Lexicon.Get("leader.help.name.filter_transmit"), ListGroup = "action" },
        new(FilterLayerContext, "Filter layer", "R", "Work on the receive filter of the slice you're on — where the layer starts",
            new[] { "filter", "receive", "rx" }, "Radio", "Filter")
            { ListName = Radios.Lexicon.Get("leader.help.name.filter_receive"), ListGroup = "action" },
        new(FilterLayerContext, "Filter layer", "Shift+A through Shift+H", "Jump to that slice without leaving the layer — the receive filter follows you to it",
            new[] { "slice", "jump", "letter" }, "Radio", "Filter")
            { ListName = Radios.Lexicon.Get("leader.help.name.slice_jump") },
        // WORDING PLACEHOLDER (#778): awaiting Codex.
        new(FilterLayerContext, "Filter layer", "0-9", "Type a number for the setting you are on, then Enter",
            new[] { "type", "number", "digits", "enter", "exact", "value" }, "Radio", "Filter")
            { ListName = Radios.Lexicon.Get("leader.help.name.type_number"), ListGroup = "adjust" },
        new(FilterLayerContext, "Filter layer", "Enter", "Keep every change and leave the filter layer",
            new[] { "keep", "confirm", "enter", "exit" }, "Radio", "Filter")
            { ListName = Radios.Lexicon.Get("leader.help.name.leave_keeping") },
        new(FilterLayerContext, "Filter layer", "Escape", "Put back everything you moved and leave the filter layer",
            new[] { "cancel", "restore", "undo", "back", "escape", "exit" }, "Radio", "Filter")
            { ListName = Radios.Lexicon.Get("leader.help.name.leave_undoing") },
        new(FilterLayerContext, "Filter layer", "H", "List the filter layer's keys",
            new[] { "help", "list", "keys" }, "Radio", "help")
            { ListName = Radios.Lexicon.Get("leader.help.name.key_list") },
        new(FilterLayerContext, "Filter layer", "?", "Open the JJ key explorer on this layer — the whole map as a tree, this branch open",
            new[] { "help", "explore", "explorer", "tree", "question", "shift slash" }, "Radio", "help")
            { KeySpoken = "Shift slash", ListName = Radios.Lexicon.Get("leader.help.name.explorer") },
    };

    // ────────────────────────────────────────────────────────────────
    //  The noise layer — JJ key N. Truth source: NoiseLayerKeys (the chords)
    //  and KeyCommands.EnterNoiseLayer (the wiring); the H list, the
    //  explorer, the Hotkey Editor's Built-in keys view and the near miss
    //  all read THIS table, so a key missing here is a key nobody can find
    //  (#702, #524). NoiseLayerKeysTests holds this table and
    //  NoiseLayerKeys.EngineKeys to the same chords, both directions.
    //
    //  Rebuilt in Sprint 49 Track E on the ruled list (2026-11-07, questions
    //  1 and 7; Shift+Alt for Legacy Auto-Notch, favourite, defaults and
    //  presets, 21:07 to 21:08). A description is the NAME and the ACTION
    //  only: no trade-off, no advice. Help is written separately.
    //  Each engine row's keywords carry its name, its subject, "radio" or
    //  "computer", and any name it used to go by, so the Command Finder
    //  finds it by the old name too.
    // ────────────────────────────────────────────────────────────────
    private static string EngineRow(string row, string label)
        => Radios.Lexicon.Get(row, ("engine", Radios.Lexicon.Get(label)));

    private static readonly FixedKeyEntry[] NoiseLayerCommands =
    {
        new(NoiseLayerContext, "Noise layer", "N", EngineRow("audio.noise_help.row.switch", "audio.denoise.radio_nr"),
            new[] { "standard", "nr", "noise", "reduction", "radio", "reducer", "hiss", "toggle", "switch" }, "Radio", "DSP"),
        new(NoiseLayerContext, "Noise layer", "L", EngineRow("audio.noise_help.row.switch", "audio.denoise.radio_nrl"),
            new[] { "legacy", "nr", "lms", "noise", "reduction", "radio", "reducer", "toggle", "switch" }, "Radio", "DSP"),
        new(NoiseLayerContext, "Noise layer", "R", EngineRow("audio.noise_help.row.switch", "audio.denoise.radio_rnn"),
            new[] { "neural", "nr", "rnn", "noise", "reduction", "radio", "reducer", "on-radio", "on-radio neural nr", "toggle", "switch" }, "Radio", "DSP"),
        new(NoiseLayerContext, "Noise layer", "S", EngineRow("audio.noise_help.row.switch", "audio.denoise.radio_nrs"),
            new[] { "spectral", "nr", "nrs", "noise", "reduction", "radio", "reducer", "on-radio", "on-radio spectral nr", "toggle", "switch" }, "Radio", "DSP"),
        new(NoiseLayerContext, "Noise layer", "F", EngineRow("audio.noise_help.row.switch", "audio.denoise.radio_nrf"),
            new[] { "nr", "filter", "nrf", "noise", "reduction", "radio", "reducer", "toggle", "switch" }, "Radio", "DSP"),
        new(NoiseLayerContext, "Noise layer", "B", EngineRow("audio.noise_help.row.switch", "audio.denoise.radio_nb"),
            new[] { "noise", "blanker", "nb", "radio", "blankers", "notches", "pulse", "toggle", "switch" }, "Radio", "DSP"),
        new(NoiseLayerContext, "Noise layer", "W", EngineRow("audio.noise_help.row.switch", "audio.denoise.radio_wnb"),
            new[] { "wideband", "noise", "blanker", "wnb", "radio", "blankers", "notches", "toggle", "switch" }, "Radio", "DSP"),
        new(NoiseLayerContext, "Noise layer", "A", EngineRow("audio.noise_help.row.switch", "audio.denoise.radio_anft"),
            new[] { "fft", "auto", "notch", "anft", "radio", "blankers", "notches", "auto notch", "toggle", "switch" }, "Radio", "DSP"),
        new(NoiseLayerContext, "Noise layer", "Shift+Alt+A", EngineRow("audio.noise_help.row.switch", "audio.denoise.radio_anfl"),
            new[] { "legacy", "auto", "notch", "anfl", "lms", "radio", "blankers", "notches", "toggle", "switch" }, "Radio", "DSP"),
        new(NoiseLayerContext, "Noise layer", "O", EngineRow("audio.noise_help.row.switch", "audio.denoise.radio_anf"),
            new[] { "standard", "auto", "notch", "anf", "basic", "radio", "blankers", "notches", "toggle", "switch" }, "Radio", "DSP"),
        new(NoiseLayerContext, "Noise layer", "P", EngineRow("audio.noise_help.row.switch", "audio.denoise.radio_apf"),
            new[] { "audio", "peak", "filter", "apf", "cw", "radio", "blankers", "notches", "toggle", "switch" }, "Radio", "DSP"),
        new(NoiseLayerContext, "Noise layer", "Ctrl+R", EngineRow("audio.noise_help.row.group_member", "audio.denoise.rnnoise"),
            new[] { "rnnoise", "neural", "computer", "pc", "noise", "reduction", "pc neural nr", "toggle", "switch" }, "Radio", "DSP"),
        new(NoiseLayerContext, "Noise layer", "Ctrl+D", EngineRow("audio.noise_help.row.group_member", "audio.denoise.deepfilternet3"),
            new[] { "deepfilternet3", "deepfilter", "dfn", "neural", "computer", "pc", "noise", "reduction", "toggle", "switch" }, "Radio", "DSP"),
        new(NoiseLayerContext, "Noise layer", "Ctrl+N", EngineRow("audio.noise_help.row.group_member", "audio.denoise.nnr"),
            new[] { "nnr", "neural", "wdsp", "computer", "pc", "noise", "reduction", "cw", "toggle", "switch" }, "Radio", "DSP"),
        new(NoiseLayerContext, "Noise layer", "Ctrl+2", EngineRow("audio.noise_help.row.group_member", "audio.denoise.nr2"),
            new[] { "nr2", "spectral", "wdsp", "emnr", "computer", "pc", "noise", "reduction", "toggle", "switch" }, "Radio", "DSP"),
        new(NoiseLayerContext, "Noise layer", "Ctrl+4", EngineRow("audio.noise_help.row.group_member", "audio.denoise.nr4"),
            new[] { "nr4", "spectral", "specbleach", "computer", "pc", "noise", "reduction", "toggle", "switch" }, "Radio", "DSP"),
        new(NoiseLayerContext, "Noise layer", "Ctrl+S", EngineRow("audio.noise_help.row.group_member", "audio.denoise.spectral_capture"),
            new[] { "captured", "noise", "spectral", "capture", "profile", "subtraction", "computer", "pc", "pc spectral nr", "toggle", "switch" }, "Radio", "DSP"),
        new(NoiseLayerContext, "Noise layer", "Ctrl+G", EngineRow("audio.noise_help.row.group_member", "audio.denoise.nvidia_afx"),
            new[] { "nvidia", "nr", "gpu", "graphics", "neural", "computer", "pc", "noise", "reduction", "toggle", "switch" }, "Radio", "DSP"),
        // Sprint 49 Track H2 (ruled 2026-11-07, question 6). The description
        // is a draft for Codex, like the rest of the noise layer's wording.
        new(NoiseLayerContext, "Noise layer", "T", "Switches the noise layer between receive and transmit.",
            new[] { "transmit", "receive", "direction", "tx", "rx", "microphone", "mic", "cleanup", "gate", "switch" }, "Radio", "DSP")
            { ListName = Radios.Lexicon.Get("leader.help.name.noise_direction"), ListGroup = "action" },
        // Sprint 49 Track I: the parametric equaliser and the de-esser on the
        // layer. PROPOSED chords, descriptions drafts for Codex. Not "on or
        // off" at the end: that suffix marks the engine rows (NoiseLayerKeysTests).
        // Sprint 49 noise keys: RULED by Noel 2026-11-26 13:07 (#490): Ctrl+E is
        // the RADIO's own graphic equaliser and Ctrl+Shift+E OUR parametric one,
        // each in the layer's direction. Track I's proposal had the parametric on
        // Ctrl+E; its row moves to Ctrl+Shift+E with its words unchanged.
        new(NoiseLayerContext, "Noise layer", "Ctrl+E", Radios.Lexicon.Get("audio.noise_layer.row.radio_eq"),
            new[] { "equaliser", "equalizer", "eq", "graphic", "radio", "nine", "bands", "tone", "receive", "transmit", "toggle", "switch" }, "Radio", "DSP")
            { ListName = Radios.Lexicon.Get("leader.help.name.noise_radio_eq") },
        // Worded by Codex (noise keys words, 2026-12-07, item 21), applied in Sprint 49 words.
        new(NoiseLayerContext, "Noise layer", "Ctrl+Shift+E", "Switch the computer's parametric equaliser on or off for the selected receive or transmit direction. Use the arrows to select bands and adjust their fields.",
            new[] { "equaliser", "equalizer", "eq", "parametric", "bands", "tone", "shape", "computer", "toggle", "switch" }, "Radio", "DSP")
            { ListName = Radios.Lexicon.Get("audio.noise_menu.eq") },
        new(NoiseLayerContext, "Noise layer", "Ctrl+Y", "Switch the de-esser, transmit only, and put the arrows on its levers",
            new[] { "de-esser", "deesser", "sibilance", "ess", "s sounds", "transmit", "computer", "toggle", "switch" }, "Radio", "DSP")
            { ListName = Radios.Lexicon.Get("audio.noise_menu.tx.deesser") },
        // Sprint 49 noise keys: RULED by Noel 2026-11-26 (#1278, question 13),
        // the transmit direction; and Learn the room (#1252, question 12), the
        // sixth Shift+Alt command. Words are drafts for Codex (lexicon).
        new(NoiseLayerContext, "Noise layer", "Ctrl+K", Radios.Lexicon.Get("audio.noise_layer.row.compressor"),
            new[] { "compressor", "compression", "dynamics", "squash", "level", "transmit", "computer", "toggle", "switch" }, "Radio", "DSP")
            { ListName = Radios.Lexicon.Get("audio.dynamics_menu.compressor") },
        new(NoiseLayerContext, "Noise layer", "Ctrl+L", Radios.Lexicon.Get("audio.noise_layer.row.limiter"),
            new[] { "limiter", "limit", "ceiling", "peaks", "dynamics", "transmit", "computer", "toggle", "switch" }, "Radio", "DSP")
            { ListName = Radios.Lexicon.Get("audio.dynamics_menu.limiter") },
        new(NoiseLayerContext, "Noise layer", "Ctrl+P", Radios.Lexicon.Get("audio.noise_layer.row.handoff"),
            new[] { "speech", "processor", "proc", "handoff", "radio", "compressor", "off", "transmit", "setting", "toggle", "switch" }, "Radio", "DSP")
            { ListName = Radios.Lexicon.Get("leader.help.name.noise_handoff") },
        new(NoiseLayerContext, "Noise layer", "Shift+Alt+L", Radios.Lexicon.Get("audio.noise_layer.row.learn_room"),
            new[] { "learn", "room", "measure", "noise", "floor", "expander", "gate", "threshold", "quiet", "transmit" }, "Radio", "DSP")
            { ListName = Radios.Lexicon.Get("leader.help.name.noise_learn_room") },
        new(NoiseLayerContext, "Noise layer", "Left / Right", "Previous or next equaliser band",
            new[] { "equaliser", "equalizer", "eq", "band", "next", "previous", "left", "right" }, "Radio", "DSP"),
        new(NoiseLayerContext, "Noise layer", "=", "Add an equaliser band",
            new[] { "equaliser", "equalizer", "eq", "band", "add", "equals", "plus", "new" }, "Radio", "DSP")
            { ListName = Radios.Lexicon.Get("leader.help.name.noise_band_add") },
        new(NoiseLayerContext, "Noise layer", "Delete", "Remove the equaliser band you are on",
            new[] { "equaliser", "equalizer", "eq", "band", "remove", "delete" }, "Radio", "DSP")
            { ListName = Radios.Lexicon.Get("leader.help.name.noise_band_remove") },
        new(NoiseLayerContext, "Noise layer", "Up / Down", "Adjust the lever you are on",
            new[] { "up", "down", "level", "strength", "lever", "adjust", "more", "less" }, "Radio", "DSP")
            { ListName = Radios.Lexicon.Get("leader.help.name.level") },
        new(NoiseLayerContext, "Noise layer", "Tab / Shift+Tab", "Next or previous lever of the engine you are on",
            new[] { "tab", "lever", "next", "previous", "setting", "depth", "model", "limit" }, "Radio", "DSP"),
        new(NoiseLayerContext, "Noise layer", "Home / End", "The lever you are on to its least or most",
            new[] { "home", "end", "minimum", "maximum", "least", "most", "lever" }, "Radio", "DSP")
            { ListName = Radios.Lexicon.Get("leader.help.name.noise_ends") },
        new(NoiseLayerContext, "Noise layer", "] / [", "Next or previous favourite on",
            new[] { "bracket", "favourite", "favorite", "step", "next", "previous", "compare" }, "Radio", "DSP"),
        new(NoiseLayerContext, "Noise layer", "Shift+Alt+F", "Add or remove the engine you are on from favourites",
            new[] { "favourite", "favorite", "add", "remove", "mark", "star" }, "Radio", "DSP")
            { ListName = Radios.Lexicon.Get("leader.help.name.noise_favourite") },
        new(NoiseLayerContext, "Noise layer", "Shift+Alt+R", "Return the engine you are on to its defaults",
            new[] { "defaults", "default", "reset", "return", "factory" }, "Radio", "DSP")
            { ListName = Radios.Lexicon.Get("leader.help.name.noise_defaults") },
        // WORDING PLACEHOLDER (#1553): awaiting Codex.
        new(NoiseLayerContext, "Noise layer", "Backspace", "Return the level you are on to its default",
            new[] { "backspace", "default", "level", "reset", "return" }, "Radio", "DSP")
            { ListName = Radios.Lexicon.Get("leader.help.name.noise_level_default") },
        // WORDING PLACEHOLDER (#1608): awaiting Codex.
        new(NoiseLayerContext, "Noise layer", "Ctrl+Backspace", "Save the level you are on as your own default, the one Backspace goes to; again on that level, clear it",
            new[] { "backspace", "default", "level", "save", "own", "my", "clear" }, "Radio", "DSP")
            { ListName = Radios.Lexicon.Get("leader.help.name.noise_level_default_save") },
        new(NoiseLayerContext, "Noise layer", "Shift+Backspace", "Return the level you are on to its built-in default",
            new[] { "backspace", "default", "level", "built-in", "reset", "return", "factory" }, "Radio", "DSP")
            { ListName = Radios.Lexicon.Get("leader.help.name.noise_level_default_built_in") },
        new(NoiseLayerContext, "Noise layer", "Shift+Alt+] / Shift+Alt+[", "Next or previous noise preset",
            new[] { "preset", "presets", "next", "previous", "step", "apply" }, "Radio", "DSP"),
        // WORDING PLACEHOLDER (#1605): awaiting Codex.
        new(NoiseLayerContext, "Noise layer", "0", "Every computer engine off, and back; on a setting with decimals, the start of a number",
            new[] { "zero", "computer", "off", "back", "bypass", "compare", "helping" }, "Radio", "DSP"),
        new(NoiseLayerContext, "Noise layer", "Space", "Say what noise reduction is active",
            new[] { "space", "active", "say", "what", "status", "which" }, "Radio", "DSP")
            { ListName = Radios.Lexicon.Get("leader.help.name.noise_say") },
        new(NoiseLayerContext, "Noise layer", "Shift+A through Shift+H", "Jump to that slice without leaving the layer",
            new[] { "slice", "jump", "letter" }, "Radio", "DSP")
            { ListName = Radios.Lexicon.Get("leader.help.name.slice_jump") },
        // WORDING PLACEHOLDER (#778): awaiting Codex.
        new(NoiseLayerContext, "Noise layer", "0-9", "Type a number for the setting you are on, then Enter",
            new[] { "type", "number", "digits", "enter", "exact", "value" }, "Radio", "DSP")
            { ListName = Radios.Lexicon.Get("leader.help.name.type_number"), ListGroup = "adjust" },
        new(NoiseLayerContext, "Noise layer", "Enter", "Keep every change and leave the noise layer",
            new[] { "enter", "keep", "accept", "confirm", "done", "leave" }, "Radio", "DSP")
            { ListName = Radios.Lexicon.Get("leader.help.name.leave_keeping") },
        new(NoiseLayerContext, "Noise layer", "Escape", "Put back every change and leave the noise layer",
            new[] { "escape", "cancel", "revert", "undo", "restore", "back", "leave" }, "Radio", "DSP")
            { ListName = Radios.Lexicon.Get("leader.help.name.leave_undoing") },
        new(NoiseLayerContext, "Noise layer", "H", "List the noise layer's keys",
            new[] { "help", "keys", "list", "what" }, "Radio", "help")
            { ListName = Radios.Lexicon.Get("leader.help.name.key_list") },
        new(NoiseLayerContext, "Noise layer", "?", "Open the JJ key explorer on this layer",
            new[] { "help", "explorer", "explore", "tree", "map", "keys", "slash", "question", "shift slash" }, "Radio", "help")
            { KeySpoken = "Shift slash", ListName = Radios.Lexicon.Get("leader.help.name.explorer") },
    };

    // ────────────────────────────────────────────────────────────────
    //  The tuning layer, JJ key T (#1429 step 7, design 9.3; ruled by Noel
    //  2026-12-16 17:32, Q5). The keys inside are the design's proposals;
    //  #518 says the letters are Noel's to walk. DRAFT descriptions (#1429):
    //  Codex writes the words. See KeyCommands.EnterTuningLayer.
    // ────────────────────────────────────────────────────────────────
    private static readonly FixedKeyEntry[] TuningLayerCommands =
    {
        new(TuningLayerContext, "Tuning layer", "Ctrl+Up / Ctrl+Down", "Tune by the coarse step — the same chord as everywhere",
            new[] { "tune", "coarse", "step", "up", "down" }, "Radio", "General")
            { ListName = Radios.Lexicon.Get("leader.help.name.tune_coarse") },
        new(TuningLayerContext, "Tuning layer", "Shift+Up / Shift+Down", "Tune by the fine step — the same chord as everywhere",
            new[] { "tune", "fine", "step", "up", "down" }, "Radio", "General")
            { ListName = Radios.Lexicon.Get("leader.help.name.tune_fine") },
        new(TuningLayerContext, "Tuning layer", "C", "Coarse step size — Up and Down make it larger or smaller along your list, Home and End go to its ends",
            new[] { "coarse", "step", "size", "pick" }, "Radio", "General"),
        new(TuningLayerContext, "Tuning layer", "F", "Fine step size — Up and Down make it larger or smaller along your list, Home and End go to its ends",
            new[] { "fine", "step", "size", "pick" }, "Radio", "General"),
        new(TuningLayerContext, "Tuning layer", "S", "Speak the frequency and both step sizes — changes nothing",
            new[] { "speak", "say", "frequency", "steps", "status" }, "Radio", "General")
            { ListName = Radios.Lexicon.Get("leader.help.name.tune_say"), ListGroup = "action" },
        new(TuningLayerContext, "Tuning layer", "K", "Round to the nearest kilohertz — the Frequency field's own K",
            new[] { "round", "kilohertz", "khz", "even" }, "Radio", "General")
            { ListName = Radios.Lexicon.Get("leader.help.name.tune_round"), ListGroup = "action" },
        new(TuningLayerContext, "Tuning layer", "Ctrl+D", "Tuning speech debounce on or off — it moved here from the JJ key's D",
            new[] { "debounce", "tuning", "speech", "toggle", "switch" }, "Radio", "General"),
        new(TuningLayerContext, "Tuning layer", "Shift+A through Shift+H", "Jump to that slice without leaving the layer — tuning follows you to it",
            new[] { "slice", "jump", "letter" }, "Radio", "General")
            { ListName = Radios.Lexicon.Get("leader.help.name.slice_jump") },
        new(TuningLayerContext, "Tuning layer", "Enter", "Keep every change and leave the tuning layer",
            new[] { "enter", "keep", "accept", "confirm", "done", "leave" }, "Radio", "General")
            { ListName = Radios.Lexicon.Get("leader.help.name.leave_keeping") },
        new(TuningLayerContext, "Tuning layer", "Escape", "Put back the frequency, both steps and the debounce switch, and leave the tuning layer",
            new[] { "escape", "cancel", "revert", "undo", "restore", "back", "leave" }, "Radio", "General")
            { ListName = Radios.Lexicon.Get("leader.help.name.leave_undoing") },
        new(TuningLayerContext, "Tuning layer", "H", "List the tuning layer's keys",
            new[] { "help", "keys", "list", "what" }, "Radio", "help")
            { ListName = Radios.Lexicon.Get("leader.help.name.key_list") },
        new(TuningLayerContext, "Tuning layer", "?", "Open the JJ key explorer on this layer — the whole map as a tree, this branch open",
            new[] { "help", "explorer", "explore", "tree", "map", "keys", "slash", "question", "shift slash" }, "Radio", "help")
            { KeySpoken = "Shift slash", ListName = Radios.Lexicon.Get("leader.help.name.explorer") },
    };

    // ────────────────────────────────────────────────────────────────
    //  The band layer, JJ key B (#1429 step 7, design 9.4; ruled by Noel
    //  2026-12-16 17:32, Q5). The keys inside are the design's proposals; B
    //  for "the bands again" is the build's, because C needs a way back.
    //  DRAFT descriptions (#1429): Codex writes the words. See
    //  KeyCommands.EnterBandLayer.
    // ────────────────────────────────────────────────────────────────
    private static readonly FixedKeyEntry[] BandLayerCommands =
    {
        new(BandLayerContext, "Band layer", "Up / Down", "Next higher or lower band — or, with C picked, the next 60 meter channel",
            new[] { "band", "up", "down", "next", "previous", "channel" }, "Radio", "General"),
        new(BandLayerContext, "Band layer", "Home / End", "The lowest or the highest band, 160 or 6 meters",
            new[] { "band", "lowest", "highest", "160", "6", "first", "last" }, "Radio", "General")
            { ListName = Radios.Lexicon.Get("leader.help.name.band_ends") },
        new(BandLayerContext, "Band layer", "F3 through F9", "Jump to 160, 80, 40, 20, 15, 10 or 6 meters — the window's own band keys",
            new[] { "band", "jump", "160", "80", "40", "20", "15", "10", "6", "function" }, "Radio", "General")
            { ListName = Radios.Lexicon.Get("leader.help.name.band_keys") },
        new(BandLayerContext, "Band layer", "Shift+F3 through Shift+F6", "Jump to 60, 30, 17 or 12 meters — the window's own band keys",
            new[] { "band", "jump", "60", "30", "17", "12", "function" }, "Radio", "General")
            { ListName = Radios.Lexicon.Get("leader.help.name.band_keys_shift") },
        new(BandLayerContext, "Band layer", "C", "60 meter channels — Up and Down then step the channels",
            new[] { "60", "sixty", "channel", "channels", "pick" }, "Radio", "General"),
        new(BandLayerContext, "Band layer", "B", "Bands — Up and Down step the bands again; picked when the layer opens",
            new[] { "band", "bands", "pick" }, "Radio", "General"),
        new(BandLayerContext, "Band layer", "S", "Speak the band and the frequency — changes nothing",
            new[] { "speak", "say", "band", "frequency", "status" }, "Radio", "General")
            { ListName = Radios.Lexicon.Get("leader.help.name.band_say"), ListGroup = "action" },
        new(BandLayerContext, "Band layer", "Shift+A through Shift+H", "Jump to that slice without leaving the layer",
            new[] { "slice", "jump", "letter" }, "Radio", "General")
            { ListName = Radios.Lexicon.Get("leader.help.name.slice_jump") },
        new(BandLayerContext, "Band layer", "Enter", "Keep the band you are on and leave the band layer",
            new[] { "enter", "keep", "accept", "confirm", "done", "leave" }, "Radio", "General")
            { ListName = Radios.Lexicon.Get("leader.help.name.leave_keeping") },
        new(BandLayerContext, "Band layer", "Escape", "Go back to the frequency you started on and leave the band layer",
            new[] { "escape", "cancel", "revert", "undo", "restore", "back", "leave" }, "Radio", "General")
            { ListName = Radios.Lexicon.Get("leader.help.name.leave_undoing") },
        new(BandLayerContext, "Band layer", "H", "List the band layer's keys",
            new[] { "help", "keys", "list", "what" }, "Radio", "help")
            { ListName = Radios.Lexicon.Get("leader.help.name.key_list") },
        new(BandLayerContext, "Band layer", "?", "Open the JJ key explorer on this layer — the whole map as a tree, this branch open",
            new[] { "help", "explorer", "explore", "tree", "map", "keys", "slash", "question", "shift slash" }, "Radio", "help")
            { KeySpoken = "Shift slash", ListName = Radios.Lexicon.Get("leader.help.name.explorer") },
    };

    // ────────────────────────────────────────────────────────────────
    //  The mode layer, JJ key M (#518). The keys are Noel's (2026-10-05 and
    //  2026-12-27); Space is the builder's, because S is a mode here. See
    //  ModeLayerKeys. What each mode is comes from ModeHelp, not from here.
    //  WORDING PLACEHOLDER: the descriptions of S, Alt+D, the brackets and
    //  Space, awaiting Codex; the others are the registry's own.
    // ────────────────────────────────────────────────────────────────
    private static readonly FixedKeyEntry[] ModeLayerCommands =
    {
        ModeRow("U", "USB", "Switch to USB mode", "upper", "sideband", "ssb", "phone"),
        ModeRow("L", "LSB", "Switch to LSB mode", "lower", "sideband", "ssb", "phone"),
        ModeRow("C", "CW", "Switch to CW mode", "morse", "code"),
        ModeRow("A", "AM", "Switch to AM mode", "amplitude", "modulation"),
        ModeRow("F", "FM", "Switch to FM mode", "frequency", "modulation", "repeater"),
        ModeRow("S", "SAM", "Switch to synchronous AM", "synchronous", "amplitude", "modulation"),
        ModeRow("D", "DIGU", "Switch to digital USB", "digital", "usb", "upper", "ft8", "psk"),
        ModeRow("Shift+D", "DIGL", "Switch to digital LSB", "digital", "lsb", "lower", "ft8", "psk"),
        ModeRow("Alt+D", "DSB", "Switch to DSB mode", "double", "sideband"),
        new(ModeLayerContext, "Mode layer", "[ / ]", "Previous or next mode in your mode cycle",
            new[] { "mode", "next", "previous", "cycle", "bracket" }, "Radio", "General")
            { ListName = Radios.Lexicon.Get("leader.help.name.mode_step"), ListGroup = "move" },
        new(ModeLayerContext, "Mode layer", "Space", "Say the mode of the slice you're on",
            new[] { "say", "speak", "mode", "status" }, "Radio", "General")
            { ListName = Radios.Lexicon.Get("leader.help.name.mode_say"), ListGroup = "action" },
        new(ModeLayerContext, "Mode layer", "Shift+A through Shift+H", "Jump to that slice without leaving the layer; Shift+D is digital LSB here",
            new[] { "slice", "jump", "letter" }, "Radio", "General")
            { ListName = Radios.Lexicon.Get("leader.help.name.slice_jump"), ExcludedKeys = new[] { "Shift+D" } },
        new(ModeLayerContext, "Mode layer", "Enter", "Keep the mode you are in and leave the mode layer",
            new[] { "enter", "keep", "accept", "confirm", "done", "leave" }, "Radio", "General")
            { ListName = Radios.Lexicon.Get("leader.help.name.leave_keeping") },
        new(ModeLayerContext, "Mode layer", "Escape", "Go back to the mode you started in and leave the mode layer",
            new[] { "escape", "cancel", "revert", "undo", "restore", "back", "leave" }, "Radio", "General")
            { ListName = Radios.Lexicon.Get("leader.help.name.leave_undoing") },
        new(ModeLayerContext, "Mode layer", "H", "List the mode layer's keys",
            new[] { "help", "keys", "list", "what" }, "Radio", "help")
            { ListName = Radios.Lexicon.Get("leader.help.name.key_list") },
        new(ModeLayerContext, "Mode layer", "?", "Open the JJ key explorer on this layer — the whole map as a tree, this branch open",
            new[] { "help", "explorer", "explore", "tree", "map", "keys", "slash", "question", "shift slash" }, "Radio", "help")
            { KeySpoken = "Shift slash", ListName = Radios.Lexicon.Get("leader.help.name.explorer") },
    };

    private static FixedKeyEntry ModeRow(string key, string mode, string description, params string[] words)
        => new(ModeLayerContext, "Mode layer", key, description,
            words.Prepend(mode.ToLowerInvariant()).Prepend("mode").ToArray(), "Radio", "General")
            { ListName = Radios.ModeWords.Spoken(mode), ListGroup = "mode" };

    /// <summary>
    /// The rows of one layer, in presentation order — what H lists and what
    /// the tree explorer describes. A layer whose context is unknown here is
    /// invisible to both, so a new layer registers its table above and
    /// yields it from <see cref="All"/>.
    /// </summary>
    public static IReadOnlyList<FixedKeyEntry> LayerCommands(string context)
        => All().Where(e => e.Context == context).ToList();

    // A LayerHelpSpeech method, taking a context and a headline, lived here
    // from Sprint 44 Track I until Track N: a second builder of "this
    // layer's keys, spoken", beside
    // KeyLayerHelp, which Track K had already published for exactly that.
    // Both worked, they merged with zero conflict, and the operator got the
    // worse one — 1,100 characters in one breath (#524). The layers call
    // KeyLayerHelp.Present now, and its SpokenList is the one spoken form.

    // ────────────────────────────────────────────────────────────────
    //  Audio Workshop local keys (Threads Track, 2026-08-12). These are
    //  dialog-local accelerators handled in AudioWorkshopDialog's
    //  OnPreviewKeyDown — not registry bindings, not global chords. The
    //  KeyboardReference.md "Audio Workshop" section documents them; this
    //  registration closes the keyboard audit the Workshop track could not
    //  finish because it did not own this file.
    // ────────────────────────────────────────────────────────────────
    private static readonly FixedKeyEntry[] AudioWorkshopKeys =
    {
        new("AudioWorkshop", "Audio Workshop", "Ctrl+S", "Save an audio preset (your TX audio chain settings)",
            new[] { "save", "preset", "profile", "audio", "chain", "settings", "workshop" }, "Global", "Audio"),
        new("AudioWorkshop", "Audio Workshop", "Ctrl+O", "Load an audio preset",
            new[] { "load", "open", "preset", "profile", "audio", "chain", "settings", "workshop" }, "Global", "Audio"),
        new("AudioWorkshop", "Audio Workshop", "Alt+E", "Export an audio preset to a file you can share",
            new[] { "export", "preset", "file", "share", "send", "save", "audio", "workshop" }, "Global", "Audio"),
        new("AudioWorkshop", "Audio Workshop", "Alt+I", "Import an audio preset from a file (added to your saved presets, not applied to the radio)",
            new[] { "import", "preset", "file", "share", "friend", "open", "read", "audio", "workshop" }, "Global", "Audio"),
        new("AudioWorkshop", "Audio Workshop", "Alt+R", "Reset the TX audio chain to default settings",
            new[] { "reset", "default", "audio", "chain", "transmit", "workshop" }, "Global", "Audio"),
        new("AudioWorkshop", "Load Audio Preset picker", "Delete", "Delete the selected preset (asks first)",
            new[] { "delete", "remove", "preset", "audio", "workshop" }, "Global", "Audio"),
        // F6 has moved between the Workshop's SECTIONS since 2026-08-13 and was
        // never registered here, so it appeared in neither the Keys dialog nor
        // the exported key list — a working key nobody could discover. Closed
        // by Sprint 32 Track G's keyboard audit.
        //
        // Worth stating plainly, because it has been got wrong twice: sections
        // move on F6, not on a single letter. AutomationProperties.HeadingLevel
        // does NOT give a screen reader's H navigation inside a dialog — H and
        // friends live in browse mode, for web pages and documents, while a WPF
        // dialog runs in focus mode where H simply types the letter.
        new("AudioWorkshop", "Audio Workshop", "F6", "Move to the next section within this category, and say which one",
            new[] { "section", "next", "move", "navigate", "group", "jump", "workshop" }, "Global", "Audio"),
        new("AudioWorkshop", "Audio Workshop", "Shift+F6", "Move to the previous section within this category",
            new[] { "section", "previous", "back", "move", "navigate", "group", "workshop" }, "Global", "Audio"),
    };

    // ────────────────────────────────────────────────────────────────
    //  Check your audio local keys (#835). The Audio Check's Ctrl+Enter and
    //  two-stage Escape moved here from the Audio Workshop with the check
    //  itself. Dialog-local, handled in CheckYourAudioDialog.OnPreviewKeyDown.
    // ────────────────────────────────────────────────────────────────
    private static readonly FixedKeyEntry[] CheckYourAudioKeys =
    {
        new("CheckYourAudio", "Check your audio", "Ctrl+Enter", "Start the check with the method shown, or stop the one that's running",
            new[] { "audio", "check", "start", "stop", "transmit", "mic", "microphone",
                    "hear", "test", "levels" }, "Global", "Audio"),
        new("CheckYourAudio", "Check your audio", "Escape", "While a check is transmitting: first press unkeys and stays, second press closes. Escape never leaves you transmitting",
            new[] { "escape", "stop", "unkey", "transmit", "close", "check" }, "Global", "Audio"),
        new("CheckYourAudio", "Check your audio", "F6", "Move to the next section of the window, and say which one",
            new[] { "section", "next", "move", "navigate", "group", "jump", "check" }, "Global", "Audio"),
        new("CheckYourAudio", "Check your audio", "Shift+F6", "Move to the previous section of the window",
            new[] { "section", "previous", "back", "move", "navigate", "group", "check" }, "Global", "Audio"),
    };

    // ────────────────────────────────────────────────────────────────
    //  Category navigation — Settings and the Audio Workshop both
    //  (Sprint 32 Track G, task #134). One pattern, two surfaces, so it
    //  is registered once here rather than twice per dialog.
    // ────────────────────────────────────────────────────────────────
    private static readonly FixedKeyEntry[] CategoryNavigationKeys =
    {
        new("Categories", "Settings and the Audio Workshop", "Ctrl+Tab", "Move to the next category, from anywhere in the dialog",
            new[] { "category", "categories", "next", "tab", "section", "page", "move",
                    "navigate", "settings", "workshop" }, "Global", "General"),
        new("Categories", "Settings and the Audio Workshop", "Ctrl+Shift+Tab", "Move to the previous category, from anywhere in the dialog",
            new[] { "category", "categories", "previous", "back", "tab", "section", "page",
                    "move", "navigate", "settings", "workshop" }, "Global", "General"),
        new("Categories", "Settings and the Audio Workshop", "Up / Down", "In the category list: move between categories",
            new[] { "category", "categories", "list", "arrow", "up", "down", "move" }, "Global", "General"),
    };

    // ────────────────────────────────────────────────────────────────
    //  PTT keys (Home focus), CW message keys, logging radio pane.
    // ────────────────────────────────────────────────────────────────
    private static readonly FixedKeyEntry[] OtherKeys =
    {
        // Context widened 2026-08-11 (Audio Arc Keys Track): the PTT keys now
        // also work with focus in the Home field groups (expanders) — an
        // operator riding Mic Level in the Audio group can key without
        // first tabbing back to Home. Field-reported: Ctrl+Space died there.
        new("PTT", "JJ Flexible Home and its field groups", "Ctrl+Space", "Push to talk — transmit while held",
            new[] { "ptt", "transmit", "push", "talk", "space" }, "Radio", "Transmit"),
        new("PTT", "JJ Flexible Home and its field groups", "Shift+Space", "Toggle transmit lock on or off",
            new[] { "ptt", "transmit", "lock", "toggle" }, "Radio", "Transmit"),
        new("PTT", "JJ Flexible Home and its field groups", "Escape", "Stop transmitting (while a transmit lock is on)",
            new[] { "ptt", "transmit", "stop", "escape" }, "Radio", "Transmit"),
        // Sprint 48 Track A (#151): one message library, voice and CW on the
        // same keys. The key sends CW text in CW and the slot's recording in a
        // voice mode. The keys are the operator's to choose in the editor;
        // Ctrl plus a digit is the convention the editor offers first.
        new("CWMessages", "Messages", "Ctrl+1 through Ctrl+9, and Ctrl+0", "Send the message on that key: its CW text in CW, its recording in a voice mode",
            new[] { "cw", "message", "send", "macro", "voice", "recording", "cq", "keyer", "contest" }, "Radio", "CwMessage"),
        // The Logging pane's keys since #1429 step 6 (design 11; Q11): the
        // two tuning chords, through TuneByStep, and Ctrl+F, through the
        // shared box. Its plain arrows stop tuning and its private step list
        // went. DRAFT PROSE (#1429 step 8): Codex writes the words.
        new("LoggingPane", "Logging radio pane", "Ctrl+Up / Ctrl+Down", "Tune by your coarse step",
            new[] { "tune", "tuning", "logging", "coarse", "step", "control" }, "Logging", "Logging"),
        new("LoggingPane", "Logging radio pane", "Shift+Up / Shift+Down", "Tune by your fine step",
            new[] { "tune", "tuning", "logging", "fine", "step", "shift" }, "Logging", "Logging"),
        new("LoggingPane", "Logging radio pane", "Ctrl+F", "Enter a frequency",
            new[] { "frequency", "enter", "logging" }, "Logging", "Logging"),
        // #774 (2026-11-02 junk box): Delete on a list presses that list's own
        // Remove or Delete button. Registered at merge prep so the Command
        // Finder and the key list can find it.
        new("Lists", "Lists with a Remove or Delete button", "Delete",
            "Remove the selected item, the same as the list's Remove or Delete button (it asks first where the button asks)",
            new[] { "delete", "remove", "list", "item", "memory", "memories", "notch", "preset", "message",
                    "operator", "group", "profile", "capture", "run" }, "Global", "General"),
    };

    // ────────────────────────────────────────────────────────────────
    //  System-wide keys (#307, Sprint 48 Track B): the JJ key, push to
    //  talk and the transmit lock reached from ANOTHER program and kept
    //  from it. What each does is here; which key does it, if any, is asked
    //  of SystemWideKeys each time, because the operator can change it, clear
    //  it or switch it off, and another program may have it (#1618). It is
    //  changed under Tools, System-wide keys, which is why every description
    //  says so. Scope is the word
    //  "System-wide", never "Global": KeyScope.Global means every mode
    //  inside this window, and the two must not be confused.
    // ────────────────────────────────────────────────────────────────
    private static IEnumerable<FixedKeyEntry> SystemWideKeyRows()
    {
        yield return SystemWideKeyRow(Radios.SystemWideRole.Leader,
            "The JJ key from any program: opens the JJ key layer and reads the next key, and the program you are in sees neither.",
            new[] { "jj", "key", "leader", "layer", "global", "system", "wide", "anywhere", "other", "program",
                    "logger", "contest", "n3fjp", "background", "hotkey" }, "General");
        yield return SystemWideKeyRow(Radios.SystemWideRole.PushToTalk,
            "Push to talk from any program: transmit while held, and the program you are in never sees the key.",
            new[] { "ptt", "push", "talk", "transmit", "global", "system", "wide", "anywhere", "other", "program",
                    "logger", "contest", "n3fjp", "hotkey" }, "Transmit");
        yield return SystemWideKeyRow(Radios.SystemWideRole.TransmitLock,
            "Transmit lock from any program: on or off, and the program you are in never sees the key.",
            new[] { "ptt", "transmit", "lock", "toggle", "global", "system", "wide", "anywhere", "other", "program",
                    "logger", "contest", "n3fjp", "hotkey" }, "Transmit");
    }

    /// <summary>One of the three, with the key that does it now: "not bound" when none does, and then why.</summary>
    private static FixedKeyEntry SystemWideKeyRow(Radios.SystemWideRole role, string does, string[] keywords, string group)
    {
        var (chord, state) = SystemWideKeys.StateOf(role);
        string rest = state switch
        {
            SystemWideKeyState.LeftToAnotherProgram =>
                Radios.Lexicon.Get("settings.systemwide_keys.left_at_start",
                    ("chord", KeyManifest.FormatKey(chord)), ("role", SystemWideKeys.RoleName(role)))
                + " " + Radios.Lexicon.Get("settings.systemwide_keys.left_at_start_where"),
            SystemWideKeyState.SwitchedOff =>
                Radios.Lexicon.Get("settings.systemwide_keys.row_switched_off", ("chord", KeyManifest.FormatKey(chord)))
                + " Change it under Tools, System-wide keys",
            _ when chord == Radios.SystemWideKeySet.Defaults.For(role) => "This is the default; change it under Tools, System-wide keys",
            _ => "Change it under Tools, System-wide keys",
        };
        return new("SystemWide", "From any program, even while another program has the keyboard",
            KeyManifest.FormatKey(state == SystemWideKeyState.InUse ? chord : WinFormsKeys.None),
            does + " " + rest, keywords, "System-wide", group)
            { DefaultKeyDisplay = KeyManifest.FormatKey(Radios.SystemWideKeySet.Defaults.For(role)) };
    }

    // ────────────────────────────────────────────────────────────────
    //  Command Finder door rows — dialogs and menu paths users must be
    //  able to FIND even though no single fixed key opens them. Emitted
    //  VERBATIM by CommandFinderItems() (no "(on ...)" suffix — their
    //  descriptions already carry any context they need). Deliberately
    //  NOT part of All(): these are doors, not keys, so they stay out of
    //  the key manifest and the Keys dialog's built-in view.
    //  QB Track L (2026-08-07): absorbed from the merge-time inline adds
    //  in ApplicationEvents.vb (QB Track I's discoverability rows).
    // ────────────────────────────────────────────────────────────────
    private static readonly FixedKeyEntry[] FinderDoors =
    {
        // Sprint 49 Track J (#736): JJ Clarity's doors. Its JJ key chords are
        // proposed, not bound (they wait for Noel's ruling with Track CL's),
        // so these rows are how a search for "clarity" finds it. Every
        // description is DRAFT PROSE for Codex, never operator words. The
        // last row is the RADIO's Enhanced Signal Clarity, which had no row
        // at all: a search for "clarity" must return both, each saying which
        // it is.
        new FixedKeyEntry
        {
            Description = "Switches JJ Clarity on or off for transmit. JJ Clarity can add brightness and fullness to your voice.",
            Scope = "Radio", Group = "Transmit",
            MenuText = "Transmit menu, JJ Clarity (also Home, Transmission)",
            Keywords = new[] { "jj", "clarity", "exciter", "brightness", "bright", "fullness", "full", "presence", "harmonics",
                               "transmit", "voice", "computer", "toggle", "switch" },
        },
        new FixedKeyEntry
        {
            Description = "Checks your newest off-air take and looks for JJ Clarity settings that could help your voice. When a preview is available, you can hear your current settings and the suggestion. Opening the check never transmits.",
            Scope = "Radio", Group = "Transmit",
            MenuText = "Transmit menu, JJ Clarity (also Home, Transmission)",
            Keywords = new[] { "jj", "clarity", "suggest", "suggestion", "listen", "voice", "measure", "propose", "before", "after",
                               "take", "off-air", "presence", "brightness", "transmit" },
        },
        new FixedKeyEntry
        {
            Description = "Opens JJ Clarity settings. Choose a preset or adjust the brightness and fullness bands. Each band has its own switch, amount, frequency, drive and harmonics.",
            Scope = "Radio", Group = "Transmit",
            MenuText = "Transmit menu, JJ Clarity (also Home, Transmission)",
            Keywords = new[] { "jj", "clarity", "edit", "editor", "settings", "preset", "presets", "mix", "tune", "drive", "harmonics",
                               "brightness", "fullness", "band", "transmit" },
        },
        new FixedKeyEntry
        {
            Description = "Reports how much JJ Clarity is adding to your transmit audio. It also says when your transmit filter limits either band's frequency.",
            Scope = "Radio", Group = "Transmit",
            MenuText = "Transmit menu, JJ Clarity (also Home, Transmission)",
            Keywords = new[] { "jj", "clarity", "say", "now", "adding", "reading", "status", "transmit" },
        },
        new FixedKeyEntry
        {
            Description = "Opens the radio's Enhanced Signal Clarity controls. When diversity is active, you can adjust the phase and gain used to combine its two receive signals.",
            Scope = "Radio", Group = "Antenna",
            MenuText = "Slice menu, Antenna, Enhanced Signal Clarity",
            Keywords = new[] { "enhanced", "signal", "clarity", "esc", "diversity", "receive", "two", "receivers", "phase", "radio" },
        },
        // Sprint 48 Track B (#307): the door to the system-wide keys dialog.
        // The three key rows above find the KEYS; this finds the place they
        // are changed, by the words an operator hunting it would try.
        new FixedKeyEntry
        {
            Description = "System-wide keys - the JJ key, push to talk and the transmit lock from any program, and where to change them",
            Scope = "System-wide", Group = "General",
            MenuText = "Tools menu, System-wide keys",
            Keywords = new[] { "system", "wide", "global", "hotkey", "hotkeys", "anywhere", "other", "program",
                               "background", "logger", "contest", "n3fjp", "ptt", "push", "talk", "lock",
                               "jj", "key", "leader", "change", "assign", "conflict" },
        },
        // Sprint 45 Track I (#566) put an Operator alarms DOOR here. Track IJK
        // (2026-10-01) replaced it with a registry command,
        // CommandValues.OpenOperatorAlarms, because Noel's 2026-09-22 20:25
        // ruling has two halves — Command Finder is the front door, AND a key
        // can be assigned by us or by the operator — and a door row can be
        // found but neither executed nor bound. The command row carries the
        // same keywords; a second row for the same room would be the
        // duplication the integration pass exists to catch.

        // Sprint 30 Track D. Three doors, because the operator hunting these
        // may search for any of "trace", "log", "diagnostic" or "bug" — the
        // vocabularies of the old surface, the new one, and the problem.
        new FixedKeyEntry
        {
            Description = "Diagnostics settings - what JJ Flexible records, how much detail, and where it goes",
            Scope = "Global", Group = "Diagnostics",
            MenuText = "Tools menu, Diagnostics (also Settings, Diagnostics tab)",
            Keywords = new[] { "diagnostic", "diagnostics", "log", "logging", "trace", "tracing",
                               "detail", "verbose", "record", "problem", "bug", "report", "privacy" },
        },
        new FixedKeyEntry
        {
            Description = "Saved diagnostic logs - find, read, export or delete a past session",
            Scope = "Global", Group = "Diagnostics",
            MenuText = "Settings, Diagnostics tab, Browse saved logs",
            Keywords = new[] { "saved", "diagnostic", "logs", "archive", "browse", "trace", "session",
                               "export", "history", "prune", "delete", "old" },
        },
        new FixedKeyEntry
        {
            Description = "Save a problem report bundle - everything the developer needs, in one file",
            Scope = "Global", Group = "Diagnostics",
            MenuText = "Settings, Diagnostics tab, Save a problem report bundle",
            Keywords = new[] { "problem", "report", "bundle", "debug", "gather", "support",
                               "send", "developer", "zip", "diagnostic" },
        },
        new FixedKeyEntry
        {
            Description = "Transmit slice: set, move, or clear (Transmit slice field)",
            KeyDisplay = "Space, Up/Down, A-H, Delete",
            Scope = "Radio", Group = "FreqOut",
            MenuText = "Slice menu, Transmit Slice submenu",
            Keywords = new[] { "transmit", "tx", "slice", "clear", "keying", "lockout" },
        },
        // Sprint 33 Track K (#117, #59). Two doors, and the keyword lists are
        // the point of them. The operator hunting this does not know the word
        // "profile" — that is the entire finding. They know what happened TO
        // them: the slice came back, the change did not stick, the radio
        // forgot. So the searchable vocabulary has to be the SYMPTOM's and not
        // the mechanism's, or the search surface reproduces the very
        // discoverability failure it exists to fix.
        new FixedKeyEntry
        {
            Description = "Save your station setup into the radio so slice changes survive disconnecting",
            Scope = "Radio", Group = "FreqOut",
            MenuText = "Radio menu, Save Station Setup to Radio",
            Keywords = new[] { "save", "stick", "sticky", "keep", "persist", "permanent", "remember",
                               "forget", "forgot", "back", "returns", "restore", "revert", "lost",
                               "slice", "layout", "setup", "station", "profile", "global",
                               "disconnect", "reconnect" },
        },
        new FixedKeyEntry
        {
            Description = "Profiles stored in the radio - global, transmit and microphone; select, add, rename, delete or save",
            Scope = "Radio", Group = "FreqOut",
            MenuText = "Radio menu, Profiles",
            Keywords = new[] { "profile", "profiles", "global", "mic", "microphone", "tx", "transmit",
                               "save", "load", "select", "rename", "delete", "station", "setup",
                               "contest", "ragchew", "shared" },
        },
        new FixedKeyEntry
        {
            Description = "Power dialog - transmit and tune power (dBm drive on a transverter)",
            Scope = "Radio", Group = "Transmit",
            MenuText = "Radio menu, Transmit, Power (also Slice menu, Transmission)",
            Keywords = new[] { "power", "watts", "dbm", "drive", "rf", "tune", "xvtr", "transverter", "output" },
        },
        new FixedKeyEntry
        {
            Description = "TX antenna selection",
            Scope = "Radio", Group = "Antenna",
            MenuText = "Radio menu, Transmit, TX Antenna (also Slice menu, Antenna)",
            Keywords = new[] { "antenna", "tx", "transmit", "xvtr", "transverter", "ant1", "ant2" },
        },
        new FixedKeyEntry
        {
            Description = "RX antenna selection",
            Scope = "Radio", Group = "Antenna",
            MenuText = "Slice menu, Antenna, RX Antenna",
            Keywords = new[] { "antenna", "rx", "receive", "ant1", "ant2", "rxa", "rxb" },
        },
        // DSP controls track (2026-08-11) — the PC noise reduction room:
        // strengths, floor, capture duration, and the saved-profile shelf.
        new FixedKeyEntry
        {
            Description = "Noise Profiles dialog - PC noise reduction strengths, capture duration, save and load profiles",
            Scope = "Radio", Group = "DSP",
            MenuText = "Audio menu, DSP, PC Noise Reduction, Noise Profiles (also the DSP field group's Noise Profiles button)",
            Keywords = new[] { "noise", "profile", "profiles", "spectral", "neural", "rnn", "strength",
                               "floor", "capture", "duration", "save", "load", "pc", "reduction", "folder" },
        },
        // Threads Track (2026-08-12) — the two levels dialogs (Audio Arc
        // Track A-2's doors). Each stays open while you ride its levels
        // with Up/Down; Ctrl+J, V volume mode is the fast route to the
        // same knobs.
        new FixedKeyEntry
        {
            Description = "PC Audio Levels dialog - how loud radio audio plays through this computer (dB boost) and your mic level",
            KeyDisplay = "Ctrl+J, V is the fast route",
            Scope = "Radio", Group = "Audio",
            MenuText = "Audio menu, PC Audio Levels (also Slice menu, Audio)",
            Keywords = new[] { "pc", "audio", "levels", "level", "volume", "output", "boost", "db",
                               "computer", "playback", "mic", "microphone", "gain", "loud", "remote" },
        },
        new FixedKeyEntry
        {
            Description = "On-Radio Levels dialog - the radio's own headphone and line out volumes, and the headphone, line out, and front speaker mutes",
            KeyDisplay = "Ctrl+J, V is the fast route",
            Scope = "Radio", Group = "Audio",
            MenuText = "Audio menu, On-Radio Levels (also Slice menu, Audio)",
            Keywords = new[] { "on-radio", "radio", "levels", "level", "volume", "headphone", "headphones",
                               "line", "out", "lineout", "speaker", "jack", "mute", "boost", "audio" },
        },
    };

    /// <summary>After the JJ key, does this key open a layer (a row marked <see cref="FixedKeyEntry.OpensLayer"/>)?</summary>
    internal static bool OpensALayer(System.Windows.Forms.Keys k) =>
        LeaderCommands.Any(e => e.OpensLayer.Length > 0 && e.KeyDisplay == "Ctrl+J, " + KeyManifest.FormatKey(k));

    /// <summary>
    /// Every fixed (non-rebindable) key entry, in presentation order.
    /// </summary>
    public static IEnumerable<FixedKeyEntry> All()
    {
        foreach (var e in UniversalHome) yield return e;
        foreach (var e in HomeNavigation) yield return e;
        foreach (var e in FieldKeys) yield return e;
        foreach (var e in ValueField) yield return e;
        foreach (var e in FilterChords) yield return e;
        foreach (var e in LeaderCommands) yield return e;
        foreach (var e in AudioLayerCommands) yield return e;
        foreach (var e in FilterLayerCommands) yield return e;
        foreach (var e in NoiseLayerCommands) yield return e;
        foreach (var e in TuningLayerCommands) yield return e;
        foreach (var e in BandLayerCommands) yield return e;
        foreach (var e in ModeLayerCommands) yield return e;
        foreach (var e in AudioWorkshopKeys) yield return e;
        foreach (var e in CheckYourAudioKeys) yield return e;
        foreach (var e in CategoryNavigationKeys) yield return e;
        foreach (var e in OtherKeys) yield return e;
        foreach (var e in SystemWideKeyRows()) yield return e;
    }

    /// <summary>
    /// The JJ key H spoken help, generated from the LeaderCommands table so
    /// it can never drift from the inventory again (the pre-2026-08-11
    /// hand-written string had quietly dropped six commands). Ends with the
    /// pointer to the two other help surfaces, per the 2026-05-11 JJ+H audit:
    /// users reaching for JJ+H often actually want F1 or the Command Finder.
    /// </summary>
    public static string LeaderHelpSpeech()
    {
        var sb = new StringBuilder("JJ key commands: ");
        bool first = true;
        foreach (var e in LeaderCommands)
        {
            // SpokenKey, not KeyDisplay: this string goes straight to a screen
            // reader, and the help row's display form carries a bare "?" that
            // low punctuation drops on the floor (#303).
            string key = e.SpokenKey.StartsWith("Ctrl+J, ", StringComparison.Ordinal)
                ? e.SpokenKey.Substring("Ctrl+J, ".Length)
                : e.SpokenKey;
            if (!first) sb.Append("; ");
            sb.Append(key).Append(", ").Append(e.Description);
            first = false;
        }
        sb.Append(". For help on the control you are focused on press F1. To search every command press Control slash.");
        return sb.ToString();
    }

    // ────────────────────────────────────────────────────────────────
    //  Surface 1: DisplayField.HelpItems
    // ────────────────────────────────────────────────────────────────

    /// <summary>
    /// Build the HelpItems list for a home field — field-specific keys first,
    /// then the universal Home keys. Feeds the ShowHelpDialog per-field help.
    /// </summary>
    public static List<(string key, string description)> HelpItemsFor(string fieldKey)
    {
        var context = fieldKey;
        // SpokenKey throughout: ShowHelpDialog renders each row as ONE string
        // that is both drawn and read aloud, so whatever goes in the key column
        // has to survive a screen reader with punctuation set low (#303).
        var items = FieldKeys
            .Where(e => e.Context == context)
            .Select(e => (e.SpokenKey, e.Description))
            .ToList();
        if (items.Count == 0)
            items.Add(("This field is read-only", "no field-specific keys"));
        foreach (var u in UniversalHomeFor(fieldKey))
            items.Add((u.SpokenKey, u.Description));
        // Pulled from the row rather than retyped, so the key this list ends
        // with and the key the inventory advertises cannot drift apart.
        var speakList = HomeNavigation.FirstOrDefault(e => e.KeyDisplay == "?");
        items.Add((speakList?.SpokenKey ?? "Shift slash", "speak this list"));
        return items;
    }

    /// <summary>
    /// The rows Ctrl+F1 reads on the Frequency field (#184): the field's map,
    /// verbatim from the same tables that drive every other key surface. The
    /// cursor-movement row is prepended, because the cursor position IS the
    /// tuning step and the movement keys are the thing that sets it — a map
    /// that never mentions Left and Right teaches half the field.
    /// </summary>
    public static List<(string key, string description)> FrequencyContextRows()
    {
        var rows = FieldKeys
            .Where(e => e.Context == "Freq")
            .Select(e => (e.KeyDisplay, e.Description))
            .ToList();
        // Pulled by key display rather than duplicated, so the wording has
        // exactly one home. TuningContextHelpTests holds the positive
        // control proving this lookup still finds its row.
        var leftRight = HomeNavigation.FirstOrDefault(e => e.KeyDisplay == "Left / Right");
        if (leftRight != null)
            rows.Insert(0, (leftRight.KeyDisplay, leftRight.Description));
        return rows;
    }

    // ────────────────────────────────────────────────────────────────
    //  Surface 2: the '?' handler
    // ────────────────────────────────────────────────────────────────

    /// <summary>
    /// Build the '?' speech for a home field: field-specific keys, then the
    /// universal keys. One string so a screen reader user hears it as a
    /// single utterance they can interrupt.
    /// </summary>
    public static string SpeakTextFor(string fieldKey, string fieldLabel)
    {
        var context = fieldKey;
        var sb = new StringBuilder();
        var specific = FieldKeys.Where(e => e.Context == context).ToList();
        sb.Append("Keys on ").Append(fieldLabel).Append(": ");
        if (specific.Count == 0)
        {
            sb.Append("no field-specific keys. ");
        }
        else
        {
            sb.Append(string.Join(", ", specific.Select(e => $"{e.SpokenKey} {e.Description}")));
            sb.Append(". ");
        }
        sb.Append(AnywhereInHomeText(fieldKey));
        return sb.ToString();
    }

    /// <summary>
    /// The universal Home rows a field's list says after the field's own:
    /// every one but a row whose every key the field's own rows already name
    /// (#1429 step 8). The field's handler runs before the universal keys, so
    /// its meaning is the one that happens there; listing the universal one
    /// too said a key twice (Shift+S on Frequency) or said two meanings for it
    /// (Period and Comma on Frequency, which do nothing there; = on RIT,
    /// which copies RIT to XIT).
    /// </summary>
    /// <remarks>
    /// Keys are compared one by one, exactly, after <see cref="SingleKeys"/>
    /// takes a row's display apart (the steps 6 to 8 repair round, repair 6):
    /// splitting on " / " alone left composite rows whole, so VOX's
    /// "Space, Up, Down, or V", Squelch's "Space, Up, Down, or Q" and Mute's
    /// "Space or M" never matched the universal V, Q and M, and each of those
    /// fields' lists said its own key twice with two meanings.
    /// </remarks>
    internal static IEnumerable<FixedKeyEntry> UniversalHomeFor(string fieldKey)
    {
        var own = new HashSet<string>(
            FieldKeys.Where(e => e.Context == fieldKey)
                .SelectMany(e => SingleKeys(e.KeyDisplay)),
            StringComparer.Ordinal);
        return UniversalHome.Where(u => !SingleKeys(u.KeyDisplay).All(own.Contains));
    }

    /// <summary>
    /// The single keys a row's display names, in order: "Up / Down" is Up and
    /// Down, "Space, Up, Down, or V" is Space, Up, Down and V, "Up / Down or
    /// U / D" is Up, Down, U and D. A range such as "0-9" stays one entry,
    /// which matches no single key.
    /// </summary>
    internal static IEnumerable<string> SingleKeys(string keyDisplay) =>
        keyDisplay.Split(new[] { " / ", ", " }, StringSplitOptions.RemoveEmptyEntries)
            .SelectMany(part => part.Split(" or ", StringSplitOptions.RemoveEmptyEntries))
            .Select(key => key.StartsWith("or ", StringComparison.Ordinal) ? key.Substring(3) : key)
            .Select(key => key.Trim())
            .Where(key => key.Length > 0);

    /// <summary>
    /// The universal Home keys as every Home help answer says them: the '?'
    /// key on any field, Ctrl+F1 on every field but Frequency through
    /// <see cref="SpeakTextFor"/>, and Ctrl+F1 on Frequency, which composes its
    /// own answer around the live tuning map and appends this. One
    /// composition, so a row added to <see cref="UniversalHome"/> reaches all
    /// three.
    /// </summary>
    public static string AnywhereInHomeText()
        => AnywhereInHomeText(UniversalHome);

    /// <summary>
    /// <see cref="AnywhereInHomeText()"/> as one field says it: the universal
    /// rows its own rows do not already name (<see cref="UniversalHomeFor"/>).
    /// </summary>
    public static string AnywhereInHomeText(string fieldKey)
        => AnywhereInHomeText(UniversalHomeFor(fieldKey));

    private static string AnywhereInHomeText(IEnumerable<FixedKeyEntry> rows)
        => "Anywhere in Home: "
           + string.Join(", ", rows.Select(e => $"{e.SpokenKey} {e.Description}"))
           + ", Shift+M mute all slices, Shift+Comma release extra slices.";

    // ────────────────────────────────────────────────────────────────
    //  Surface 4: Command Finder informational rows
    // ────────────────────────────────────────────────────────────────

    /// <summary>
    /// Informational (non-executable) Command Finder rows generated from the
    /// inventory. Replaces the hand-built list that lived in
    /// ApplicationEvents.vb and had drifted from the real handlers.
    /// </summary>
    public static List<Dialogs.CommandFinderItem> CommandFinderItems()
    {
        var result = new List<Dialogs.CommandFinderItem>();
        foreach (var e in All())
        {
            result.Add(new Dialogs.CommandFinderItem
            {
                Description = $"{e.Description} (on {e.ContextLabel})",
                // The Command Finder's key column is a rendered cell that a
                // screen reader reads verbatim — one string serving eyes and
                // ears, so it has to be the pronounceable one (#303).
                KeyDisplay = e.SpokenKey,
                Scope = e.Scope,
                Group = e.Group,
                Keywords = e.Keywords,
                Tag = null, // informational — not executable
            });
        }
        // Door rows go out verbatim — their descriptions already name their
        // context, and their MenuText is the road there.
        foreach (var d in FinderDoors)
        {
            result.Add(new Dialogs.CommandFinderItem
            {
                Description = d.Description,
                KeyDisplay = d.KeyDisplay,
                Scope = d.Scope,
                Group = d.Group,
                MenuText = d.MenuText,
                Keywords = d.Keywords,
                Tag = null, // informational — not executable
            });
        }
        return result;
    }

    // ────────────────────────────────────────────────────────────────
    //  Reserved chords — keys the rebind capture must refuse.
    // ────────────────────────────────────────────────────────────────

    /// <summary>
    /// The system-wide keys' answer to "is this chord one of yours", as a
    /// spoken reason, or null. Set by SystemWideKeys.Apply; consulted first
    /// by <see cref="IsReservedForCapture"/>.
    /// </summary>
    public static Func<WinFormsKeys, string?>? SystemWideReservation { get; set; }

    /// <summary>
    /// True if the key can never be assigned to a command, with a spoken
    /// reason. Covers system keys, the leader trigger, PTT chords, and all
    /// unmodified non-function keys (those belong to the Home fields and
    /// text entry — a window-level binding would shadow them).
    /// </summary>
    public static bool IsReservedForCapture(WinFormsKeys k, out string reason)
    {
        var code = k & WinFormsKeys.KeyCode;
        var mods = k & WinFormsKeys.Modifiers;

        // Sprint 48 Track B (#307): a chord the system-wide hook eats never
        // reaches this window, so binding an in-app command to it would be
        // binding it to nothing. The hook publishes its chords here on every
        // Apply; null when the feature is off or not yet installed.
        var systemWide = SystemWideReservation;
        if (systemWide != null)
        {
            string? taken = null;
            try { taken = systemWide(k); } catch { }
            if (taken != null)
            {
                reason = taken;
                return true;
            }
        }

        if (k == (WinFormsKeys.J | WinFormsKeys.Control))
        {
            reason = "Ctrl+J is the leader key and cannot be reassigned";
            return true;
        }
        if (k == (WinFormsKeys.Space | WinFormsKeys.Control) ||
            k == (WinFormsKeys.Space | WinFormsKeys.Shift))
        {
            reason = "That key is reserved for push to talk";
            return true;
        }
        // Refused modifier-independently, deliberately (#705): "Enter, Tab
        // and Escape are never hotkeys" is a rule an operator understands,
        // and "Enter is not but Ctrl+Enter is" is a special case to memorise.
        // The reason names the key that was pressed (#705 split the one
        // sentence that listed all three). In the editor's capture only Enter
        // and a modified Tab reach here: Escape cancels and Tab moves focus.
        if (code == WinFormsKeys.Escape || code == WinFormsKeys.Tab ||
            code == WinFormsKeys.Return)
        {
            reason = Radios.Lexicon.Get("settings.keys.editor.navigation_key_reserved",
                ("key", KeyManifest.FormatKey(k)));
            return true;
        }
        if (k == (WinFormsKeys.F4 | WinFormsKeys.Alt))
        {
            reason = "Alt+F4 is reserved by Windows";
            return true;
        }

        bool isFunctionKey = code >= WinFormsKeys.F1 && code <= WinFormsKeys.F24;
        if (mods == WinFormsKeys.None && !isFunctionKey)
        {
            reason = "Plain keys belong to the Home fields and text entry. Add Ctrl, Alt, or Shift, or use a function key";
            return true;
        }

        reason = string.Empty;
        return false;
    }
}
