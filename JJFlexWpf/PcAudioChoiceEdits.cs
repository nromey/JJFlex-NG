using System;
using System.Collections.Generic;
using Radios;

namespace JJFlexWpf;

/// <summary>Which Audio tab control saved PC audio for a radio (#694).</summary>
internal enum PcAudioAudioTabSave
{
    /// <summary>The "When this radio connects" combo: saves the mode.</summary>
    Mode,
    /// <summary>The live checkbox: saves the remembered choice and leaves the mode alone.</summary>
    RememberedChoice,
}

/// <summary>
/// PC audio on the Per-radio settings tab (#694), without its window: what each
/// radio's PC audio was loaded as in this dialog, whether a choice is a change
/// worth saving, which edit wins when the Audio tab saves for the same radio,
/// and a choice whose save failed. Settings are intents: PC audio is edited for
/// the radio the picker names, with or without a connection, and saved on OK or
/// Apply to that radio's own file. Its words are DRAFT Lexicon keys.
/// </summary>
/// <remarks>
/// <para><b>The pending choice itself is not held here.</b> It is a field of the
/// tab's own edit record (<c>SettingsDialog.RadioProfileEdit.PcAudio</c>), so it
/// follows a typed serial through the tab's existing stash, merge and settle
/// exactly as every other per-radio control does (junk box batch 34 lane B), and
/// no second typed-serial mechanism exists. What this class adds is the one thing
/// the record cannot say: what the choice is being compared WITH. Every other
/// control on the tab is compared with the file at commit; PC audio cannot be,
/// because the Audio tab saves the same fields at once, and comparing values
/// cannot tell which of two edits came later.</para>
/// <para><b>The later deliberate edit wins.</b> When the Audio tab saves for a
/// radio, its new file value becomes the baseline here, and a pending Per-radio
/// choice that the save overlaps is dropped: any pending choice after a mode
/// save; after a checkbox save only a "then as I leave it" choice, since the
/// checkbox writes the remembered choice and leaves the mode alone. A pending
/// Always choice survives a checkbox toggle.</para>
/// </remarks>
internal sealed class PcAudioChoiceEdits
{
    private readonly record struct Baseline(PcAudioConnectOutcome Outcome, bool Unreadable);

    private readonly Dictionary<string, Baseline> _loaded = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Choices whose save failed, kept so they stay pending (the "not saved" note, #1088).</summary>
    private readonly Dictionary<string, PcAudioConnectOutcome> _unsaved = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// <paramref name="serial"/>'s PC audio as just read from its file, now its
    /// baseline. A read that failed (<see cref="RadioConfig.ReadFailure"/>) is not
    /// a baseline worth comparing with: any choice then counts as a change.
    /// </summary>
    /// <returns>The outcome the radio shows with no edit pending: a choice whose
    /// save failed, else the file's.</returns>
    public PcAudioConnectOutcome Read(string serial, PcAudioConnectOutcome onFile, bool unreadable)
    {
        if (string.IsNullOrEmpty(serial)) return onFile;
        _loaded[serial] = new Baseline(onFile, unreadable);
        return _unsaved.TryGetValue(serial, out var kept) ? kept : onFile;
    }

    /// <summary><see cref="Read(string, PcAudioConnectOutcome, bool)"/> from a loaded config.</summary>
    public PcAudioConnectOutcome Read(string serial, RadioConfig cfg) =>
        Read(serial, PcAudioConnectChoice.From(cfg), cfg.ReadFailure != null);

    /// <summary>
    /// What a radio with a stashed edit shows when it is shown again: the stashed
    /// choice when it is a change, else the file as it is now (an untouched radio
    /// re-reads its file).
    /// </summary>
    public PcAudioConnectOutcome Shown(string serial, PcAudioConnectOutcome onFile, bool unreadable,
        PcAudioConnectOutcome stashed) =>
        IsChange(serial, stashed) ? stashed : Read(serial, onFile, unreadable);

    /// <summary>True when the radio's file could not be read when it was loaded.</summary>
    public bool Unreadable(string serial) =>
        !string.IsNullOrEmpty(serial) && _loaded.TryGetValue(serial, out var b) && b.Unreadable;

    /// <summary>What <paramref name="serial"/> was loaded as, or null when this dialog has not read it.</summary>
    public PcAudioConnectOutcome? Loaded(string serial) =>
        !string.IsNullOrEmpty(serial) && _loaded.TryGetValue(serial, out var b) ? b.Outcome : null;

    /// <summary>
    /// True when choosing <paramref name="chosen"/> for <paramref name="serial"/> is
    /// a change to save: it differs from what the radio was loaded as, or the load
    /// failed. Not chosen yet is never a change: it means "keep what was loaded".
    /// A radio this dialog never read has nothing to compare with, so nothing is
    /// saved for it.
    /// </summary>
    public bool IsChange(string serial, PcAudioConnectOutcome chosen)
    {
        if (chosen == PcAudioConnectOutcome.NotChosenYet || string.IsNullOrEmpty(serial)) return false;
        if (!_loaded.TryGetValue(serial, out var b)) return false;
        return b.Unreadable || chosen != b.Outcome;
    }

    /// <summary>The items the combo offers for <paramref name="serial"/>: Not chosen yet
    /// only while it is the loaded state.</summary>
    public IReadOnlyList<PcAudioConnectOutcome> Offered(string serial) =>
        PcAudioConnectChoice.Offered(Loaded(serial) ?? PcAudioConnectOutcome.NotChosenYet);

    /// <summary>The item to select for <paramref name="shown"/>: Not chosen yet, when it
    /// is not offered, means "keep what was loaded", so the loaded item is selected.</summary>
    public PcAudioConnectOutcome Displayed(string serial, PcAudioConnectOutcome shown)
    {
        var offered = Offered(serial);
        foreach (var o in offered) if (o == shown) return shown;
        return Loaded(serial) ?? PcAudioConnectOutcome.NotChosenYet;
    }

    /// <summary>
    /// The Audio tab just saved PC audio for <paramref name="serial"/>, and its file
    /// now reads <paramref name="onFileNow"/>. That becomes the baseline. A pending
    /// Per-radio choice the save overlaps is dropped (see the remarks on the class).
    /// </summary>
    /// <param name="pending">The Per-radio choice pending for the radio before the
    /// save (on screen or stashed), or null when there is none.</param>
    /// <returns>What the Per-radio tab shows for the radio now: the pending choice
    /// when it survives, else the saved value.</returns>
    public PcAudioConnectOutcome AudioTabSaved(string serial, PcAudioConnectOutcome onFileNow,
        PcAudioAudioTabSave what, PcAudioConnectOutcome? pending)
    {
        if (pending is PcAudioConnectOutcome p && !IsChange(serial, p)) pending = null;
        bool keep = (pending is PcAudioConnectOutcome.AlwaysOn or PcAudioConnectOutcome.AlwaysOff)
            && what == PcAudioAudioTabSave.RememberedChoice;
        if (!string.IsNullOrEmpty(serial))
        {
            _loaded[serial] = new Baseline(onFileNow, false);
            if (!keep) _unsaved.Remove(serial);
        }
        return keep ? pending!.Value : onFileNow;
    }

    /// <summary>The choice for <paramref name="serial"/> is saved: it is the baseline now.</summary>
    public void Saved(string serial, PcAudioConnectOutcome chosen)
    {
        if (string.IsNullOrEmpty(serial)) return;
        _loaded[serial] = new Baseline(chosen, false);
        _unsaved.Remove(serial);
    }

    /// <summary>The commit is about to decide <paramref name="serial"/>'s PC audio
    /// afresh from its stash, so a choice kept from an earlier failed save is spent.</summary>
    public void Committing(string serial)
    {
        if (!string.IsNullOrEmpty(serial)) _unsaved.Remove(serial);
    }

    /// <summary>The save of <paramref name="chosen"/> for <paramref name="serial"/> failed:
    /// it stays pending, and the radio shows it until it is saved or replaced. Not for a
    /// serial that is not one (a typed serial still being typed): RadioConfig refuses it
    /// every time, so keeping it would say "not saved" on every later Apply.</summary>
    public void SaveFailed(string serial, PcAudioConnectOutcome chosen)
    {
        if (!RadioConfig.IsWellFormedRadioId(serial) || !IsChange(serial, chosen)) return;
        _unsaved[serial] = chosen;
    }

    /// <summary>Radios with a choice whose save failed, still pending.</summary>
    public IReadOnlyCollection<string> Unsaved => _unsaved.Keys;

    // ---------------------------------------------------------------- words (DRAFT)

    /// <summary>The combo item for <paramref name="outcome"/>.</summary>
    public static string ItemLabel(PcAudioConnectOutcome outcome) => Lexicon.Get(outcome switch
    {
        PcAudioConnectOutcome.OnThenAsLeft => "settings.profile.pc_audio_item_on_then_left",
        PcAudioConnectOutcome.OffThenAsLeft => "settings.profile.pc_audio_item_off_then_left",
        PcAudioConnectOutcome.AlwaysOn => "settings.profile.pc_audio_item_always_on",
        PcAudioConnectOutcome.AlwaysOff => "settings.profile.pc_audio_item_always_off",
        _ => "settings.profile.pc_audio_item_not_chosen",
    });

    /// <summary>The combo's spoken name, for the radio it is bound to, or for none.</summary>
    public static string ComboName(string? radioSpokenName) =>
        string.IsNullOrEmpty(radioSpokenName)
            ? Lexicon.Get("settings.profile.pc_audio_combo_name_no_radio")
            : Lexicon.Get("settings.profile.pc_audio_combo_name", ("radio", radioSpokenName));

    /// <summary>
    /// The PC audio clause of the spoken radio summary, from the choice on screen
    /// (<paramref name="shown"/>), not from the file: a choice not saved yet says so.
    /// Empty when nothing is chosen, as the summary's other clauses are silent at
    /// their defaults; a radio whose file could not be read says that instead.
    /// </summary>
    public string SummaryClause(string serial, PcAudioConnectOutcome shown)
    {
        if (Unreadable(serial) && !IsChange(serial, shown))
            return Lexicon.Get("settings.profile.describe_pc_audio_unreadable");
        if (shown == PcAudioConnectOutcome.NotChosenYet) return "";
        string unsaved = IsChange(serial, shown) ? Lexicon.Get("settings.profile.describe_pc_audio_not_saved") : "";
        return Lexicon.Get(shown switch
        {
            PcAudioConnectOutcome.OnThenAsLeft => "settings.profile.describe_pc_audio_on_then_left",
            PcAudioConnectOutcome.OffThenAsLeft => "settings.profile.describe_pc_audio_off_then_left",
            PcAudioConnectOutcome.AlwaysOn => "settings.profile.describe_pc_audio_always_on",
            _ => "settings.profile.describe_pc_audio_always_off",
        }, ("unsaved", unsaved));
    }

    /// <summary>
    /// The commit's note for a saved PC audio choice. Always a waiting note, for a
    /// connected radio too: saving what the next connect does is not turning PC
    /// audio on or off now, and OK does not touch the live stream.
    /// </summary>
    public static string WaitingNote(string disp, PcAudioConnectOutcome chosen) => Lexicon.Get(chosen switch
    {
        PcAudioConnectOutcome.OnThenAsLeft => "settings.profile.saved_pc_audio_on_then_left",
        PcAudioConnectOutcome.OffThenAsLeft => "settings.profile.saved_pc_audio_off_then_left",
        PcAudioConnectOutcome.AlwaysOn => "settings.profile.saved_pc_audio_always_on",
        _ => "settings.profile.saved_pc_audio_always_off",
    }, ("disp", disp));
}
