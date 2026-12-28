using System;
using System.Collections.Generic;
using System.Windows.Forms;

namespace Radios;

/// <summary>
/// Parses the human-readable chord strings the leader-key inventory carries
/// ("Ctrl+J, Shift+N", "Ctrl+J, /", "Ctrl+J, H or ?", "Ctrl+J, Shift+A through Shift+H")
/// into the <see cref="Keys"/> values the dispatcher actually switches on.
/// </summary>
/// <remarks>
/// <para>
/// Sprint 35 Track E (#183, #206). Two consumers, on purpose:
/// </para>
/// <para>
/// 1. <c>KeyInventory.TryFindLeaderNearMiss</c> uses it to answer "is this
/// letter bound at another modifier level?" when a leader chord falls through
/// to the unknown-command arm — so "Ctrl+G is not a command" can continue
/// "G: arm or disarm the TX test tone" instead of dead-ending (#206).
/// </para>
/// <para>
/// 2. The leader-layer consistency test parses the advertised chord strings
/// out of the inventory SOURCE and runs them through this same parser, then
/// compares the result against the chords <c>DoLeaderCommand</c>'s switch
/// handles — both directions. That is the check whose absence let "H or ?"
/// advertise a dead "?" for months (#183): the help said it, the switch
/// carried a bare <c>Keys.Oem2</c> that a shifted "?" never matches, and
/// nothing compared the two.
/// </para>
/// <para>
/// Lives in Radios rather than JJFlexWpf so Radios.Tests can exercise it
/// directly — the same placement reasoning as <see cref="KeyMapIntegrity"/>.
/// </para>
/// </remarks>
public static class LeaderChordParser
{
    private const string LeaderPrefix = "Ctrl+J, ";

    /// <summary>
    /// Every chord one inventory KeyDisplay advertises, exclusions removed.
    /// </summary>
    /// <param name="keyDisplay">
    /// The display string, with or without the "Ctrl+J, " prefix. A string
    /// that does not parse contributes nothing rather than throwing — the
    /// consistency test is what catches an unparseable entry, loudly.
    /// </param>
    /// <param name="excluded">
    /// Chords written inside this entry's RANGE that do not belong to it, as
    /// exact KeyDisplay strings ("Ctrl+J, Shift+F"). Matches the inventory's
    /// ExcludedKeys field.
    /// </param>
    public static IReadOnlyList<Keys> ParseDisplay(string keyDisplay, IEnumerable<string>? excluded = null)
    {
        var result = new List<Keys>();
        if (string.IsNullOrWhiteSpace(keyDisplay)) return result;

        string body = StripPrefix(keyDisplay);

        // Range form: "Shift+A through Shift+H".
        int through = body.IndexOf(" through ", StringComparison.Ordinal);
        if (through >= 0)
        {
            if (TryParseChord(body.Substring(0, through), out Keys from) &&
                TryParseChord(body.Substring(through + " through ".Length), out Keys to))
            {
                Keys mods = from & Keys.Modifiers;
                Keys fromCode = from & Keys.KeyCode;
                Keys toCode = to & Keys.KeyCode;
                if ((to & Keys.Modifiers) == mods && fromCode <= toCode)
                {
                    for (int c = (int)fromCode; c <= (int)toCode; c++)
                        result.Add((Keys)c | mods);
                }
            }
        }
        else
        {
            // Alternate form: "H or ?". Each alternate is one chord — except
            // the slash key, written "/" or "?", which contributes BOTH
            // Oem2|Shift and bare Oem2: "?" is the shifted form of that key on
            // a US layout, and the dispatcher carries both cases so the key
            // lands with or without Shift. Advertising both keeps the
            // consistency test honest in both directions. "/" is the JJ key
            // explorer's door (#519) and gets the same pair for the same
            // reason: the physical key means one thing however it arrives.
            foreach (string alt in body.Split(new[] { " or " }, StringSplitOptions.RemoveEmptyEntries))
            {
                string a = alt.Trim();
                if (a == "?" || a == "/")
                {
                    result.Add(Keys.Oem2 | Keys.Shift);
                    result.Add(Keys.Oem2);
                }
                else if (a == "=")
                {
                    // One key with or without Shift, as the slash key is (#1316).
                    // The bare form leads: it is what Enter on the row presses.
                    result.Add(Keys.Oemplus);
                    result.Add(Keys.Oemplus | Keys.Shift);
                }
                else if (TryParseChord(a, out Keys chord))
                {
                    result.Add(chord);
                }
            }
        }

        if (excluded != null)
        {
            foreach (string ex in excluded)
            {
                if (TryParseChord(StripPrefix(ex), out Keys exChord))
                    result.Remove(exChord);
            }
        }

        return result;
    }

    /// <summary>
    /// One chord: "N", "Shift+N", "Ctrl+A", "Escape". "?" parses as
    /// Oem2|Shift (its US-layout arrival form), "/" as bare Oem2 and "=" as bare Oemplus — the
    /// other twin of each is <see cref="ParseDisplay"/>'s business, not this
    /// method's.
    /// </summary>
    public static bool TryParseChord(string text, out Keys chord)
    {
        chord = Keys.None;
        if (string.IsNullOrWhiteSpace(text)) return false;

        Keys mods = Keys.None;
        string[] parts = StripPrefix(text.Trim()).Split('+');
        for (int i = 0; i < parts.Length - 1; i++)
        {
            switch (parts[i].Trim())
            {
                case "Ctrl":
                case "Control": mods |= Keys.Control; break;
                case "Shift": mods |= Keys.Shift; break;
                case "Alt": mods |= Keys.Alt; break;
                default: return false;
            }
        }

        string keyName = parts[parts.Length - 1].Trim();
        if (keyName.Length == 0) return false;

        if (keyName == "?")
        {
            chord = Keys.Oem2 | Keys.Shift | mods;
            return true;
        }
        if (keyName == "/")
        {
            chord = Keys.Oem2 | mods;
            return true;
        }
        if (keyName == "=")
        {
            chord = Keys.Oemplus | mods;
            return true;
        }
        if (keyName.Length == 1 && keyName[0] >= 'A' && keyName[0] <= 'Z')
        {
            chord = (Keys)keyName[0] | mods;
            return true;
        }
        // A bare digit is the fifth tier (Sprint 48: JJ key 1 sends message
        // 1) and must be caught HERE, before Enum.TryParse — which would read
        // "1" as the enum's numeric value 1, Keys.LButton, and a row written
        // "Ctrl+J, 1" would advertise a mouse button nobody can press.
        if (keyName.Length == 1 && keyName[0] >= '0' && keyName[0] <= '9')
        {
            chord = (Keys)('0' + (keyName[0] - '0')) | mods;   // Keys.D0 is '0' (0x30)
            return true;
        }
        if (Enum.TryParse(keyName, out Keys named) && named != Keys.None &&
            (named & Keys.Modifiers) == 0)
        {
            chord = named | mods;
            return true;
        }
        return false;
    }

    /// <summary>
    /// The same letter at other modifier levels, most-likely-intent first:
    /// bare, then Ctrl, then Alt, then Shift, the pressed chord itself
    /// excluded.
    /// </summary>
    /// <remarks>
    /// <para>
    /// #206's ordering rule, verbatim from the task: "Name at most one
    /// alternative — the bare form first, since that is the most likely
    /// intent." The caller takes the first candidate that is actually bound.
    /// </para>
    /// <para>
    /// The order after the bare form changed in Sprint 48 Track C, when the
    /// JJ key's chords moved onto the tiers #515 derives for them. It was
    /// bare, Shift, Ctrl — written when Shift+letter meant "the other one of
    /// the pair" and was the likeliest slip. Shift now means ONLY jump to that
    /// slice, and the slice row is bound for every letter A to H, so a Shift
    /// candidate placed early would win every bare press in that range and
    /// name a slice jump to an operator who pressed E meaning the CW echo.
    /// Ctrl (the toggles) and Alt (the actions) are where the chords live
    /// now, so they come first; Shift stays last rather than being dropped,
    /// because a letter bound at no other tier still has a slice worth naming.
    /// </para>
    /// </remarks>
    public static IReadOnlyList<Keys> NearMissCandidates(Keys pressed)
        => Candidates(pressed, Keys.None, Keys.Control, Keys.Alt, Keys.Shift);

    /// <summary>
    /// The same key at other modifier levels for a VALUE SUB-LAYER, most
    /// likely intent first: the bare form, then Ctrl, then Shift.
    /// </summary>
    /// <remarks>
    /// <para>
    /// #547. Inside a layer a plain letter PICKS a level, Ctrl+letter FLIPS a
    /// switch on the same subject, and Shift+letter changes SLICE (#515) — a
    /// different subject entirely, advertised as one range row covering all
    /// eight letters. There is no Alt tier here: a value layer passes Alt
    /// chords through untouched, so an Alt candidate could never be bound.
    /// (Until Sprint 48 Track C this order differed from
    /// <see cref="NearMissCandidates"/> by one swap; the leader's order has
    /// since come round to the same reasoning, with Alt added.)
    /// </para>
    /// <para>
    /// So the operator who reached for binaural and pressed a bare B was one
    /// modifier from Ctrl+B, not from "jump to slice B". Under the leader's
    /// order the slice jump would win every bare letter A through H and the
    /// recovery line would name the wrong thing, in the exact case the task
    /// was reported for. Shift stays last rather than being dropped: a letter
    /// with no Ctrl form still has a slice jump worth naming.
    /// </para>
    /// <para>
    /// A pressed chord that already carries a modifier gets the same answer
    /// from both methods, because the bare form leads in either.
    /// </para>
    /// </remarks>
    public static IReadOnlyList<Keys> LayerNearMissCandidates(Keys pressed)
        => Candidates(pressed, Keys.None, Keys.Control, Keys.Shift);

    /// <summary>
    /// The pressed key's code at each named modifier tier, in the order
    /// given, with the pressed chord itself left out. One body for both
    /// orderings so they cannot drift in anything but the order.
    /// </summary>
    private static IReadOnlyList<Keys> Candidates(Keys pressed, params Keys[] tiers)
    {
        var result = new List<Keys>();
        Keys code = pressed & Keys.KeyCode;
        if (code == Keys.None) return result;

        foreach (Keys tier in tiers)
        {
            Keys candidate = code | tier;
            if (candidate != pressed)
                result.Add(candidate);
        }
        return result;
    }

    private static string StripPrefix(string s) =>
        s.StartsWith(LeaderPrefix, StringComparison.Ordinal)
            ? s.Substring(LeaderPrefix.Length)
            : s;
}
