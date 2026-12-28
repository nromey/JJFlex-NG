using System;
using System.Collections.Generic;
using System.Linq;
using Radios;
using Keys = System.Windows.Forms.Keys;

namespace JJFlexWpf;

/// <summary>
/// The mode layer's keys (JJ key M, #518, ruled by Noel 2026-10-05 and
/// 2026-12-27): a letter for each mode, the brackets for the previous and next
/// mode in the mode cycle, and Space to say the mode. Every one asks for a mode
/// by the window's own road (<see cref="MainWindow.SetMode"/>, which refuses a
/// mode the radio does not list, and <see cref="MainWindow.CycleModeQuietly"/>).
/// </summary>
/// <remarks>
/// Shift+D is DIGL here and not the jump to slice D: "shift with letters should
/// switch slices unless, in this case, it makes sense to not do so" (Noel,
/// 2026-12-27 13:08). The other Shift letters still jump. Alt+D is DSB, the one
/// Alt chord the layer takes. S is a mode here, so Space says where you are, as
/// it does in the noise layer.
/// </remarks>
internal sealed class ModeLayerKeys
{
    /// <summary>The radio's mode for each key. The key list's explanations read it too.</summary>
    internal static readonly IReadOnlyDictionary<Keys, string> Modes = new Dictionary<Keys, string>
    {
        [Keys.U] = "USB",
        [Keys.L] = "LSB",
        [Keys.C] = "CW",
        [Keys.A] = "AM",
        [Keys.F] = "FM",
        [Keys.S] = "SAM",
        [Keys.D] = "DIGU",
        [Keys.D | Keys.Shift] = "DIGL",
        [Keys.D | Keys.Alt] = "DSB",
    };

    private readonly FlexBase _rig;
    private readonly MainWindow _window;
    private object? _slice;
    private string _opened = "";
    private string? _asked;

    internal ModeLayerKeys(FlexBase rig, MainWindow window)
    {
        _rig = rig;
        _window = window;
        StartHere();
    }

    /// <summary>What Escape goes back to: the mode of the slice you are on now. Asked again after a slice jump, whose old slice keeps its mode.</summary>
    internal void StartHere()
    {
        _slice = _rig.RXSliceIdentity;
        _opened = Now;
        _asked = null;
    }

    /// <summary>The slice's own mode. Not <see cref="FlexBase.Mode"/>, which on split reads the transmit slice while transmitting.</summary>
    private string Now => _rig.ReceiveSliceMode ?? "";

    internal bool Handle(Keys k)
    {
        if (_window.RegistryKeyIsRepeat && (k is Keys.Oem4 or Keys.Oem6 || Modes.ContainsKey(k))) return true;
        if (Modes.TryGetValue(k, out string? mode))
        {
            Ask(() => { _window.SetMode(mode); return mode; });
            return true;
        }
        switch (k)
        {
            case Keys.Oem6: Step(+1); return true;
            case Keys.Oem4: Step(-1); return true;
            case Keys.Space: Say(MainWindow.NoModeToSay(_rig) ?? ModeWords.Spoken(Now)); return true;
            default: return false;
        }
    }

    /// <summary>Alt+D, the one Alt chord this layer has.</summary>
    internal bool HandleAlt(Keys k) => Modes.ContainsKey(k) && Handle(k);

    private void Step(int direction) => Ask(() =>
    {
        string? next = _window.CycleModeQuietly(direction);
        if (next != null) Say(ModeWords.Spoken(next));
        return next;
    });

    private static void Say(string words) => ScreenReaderOutput.Speak(words,
        VerbosityLevel.Terse, true, Radios.Speech.SpeechSubject.ValueLayer("mode", "speak"));

    /// <summary>Runs one choice and notes what it asked the radio for. A refusal asks for nothing, and Escape must not then put a mode back.</summary>
    private void Ask(Func<string?> choose)
    {
        int before = _window.ModeChoices;
        string? mode = choose();
        if (_window.ModeChoices != before) _asked = mode;
    }

    /// <summary>
    /// Escape: the mode the layer opened in, on the slice it was opened on.
    /// Only the layer's own change is undone: a mode chosen elsewhere since
    /// stays. True when a mode was asked for; a refusal, transmitting included,
    /// is kept for the closing sentence.
    /// </summary>
    internal bool PutBack()
    {
        bool ours = _asked != null && (Same(Now, _asked) || Same(Now, _opened));
        if (!ours || Same(_asked, _opened) || _opened.Length == 0
            || !ReferenceEquals(_slice, _rig.RXSliceIdentity))
            return false;
        RestoreRefusal = _window.AskRadioForMode(_rig, _opened);
        return RestoreRefusal == null;
    }

    /// <summary>Why the way back was refused, or null.</summary>
    internal string? RestoreRefusal { get; private set; }

    /// <summary>True when the layer asked for a mode and the slice is left in another than it opened in.</summary>
    internal bool Changed => _asked != null && !Same(_asked, _opened);

    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// What each operating mode is and when to use it, one lexicon entry per mode,
/// read by Ctrl+F1 on Home's Mode field and by the mode layer's key list (#942,
/// ruled by Noel 2026-12-27 11:49).
/// </summary>
internal static class ModeHelp
{
    // Every mode a radio has been seen to list, in the documented order.
    private static readonly string[] Explained = ModeCycle.FlexLibModes.Concat(new[] { "NFM", "DFM", "RTTY" }).ToArray();

    /// <summary>The mode's explanation, or null for a mode nobody has written one for.</summary>
    internal static string? For(string mode)
    {
        string id = mode.ToLowerInvariant();
        return ModeCycle.Contains(Explained, mode) ? Lexicon.Get($"settings.mode_help.{id}") : null;
    }

    /// <summary>
    /// Ctrl+F1 on the Mode field: the field's keys, as every field gives them,
    /// then each mode this radio has, by name.
    /// </summary>
    internal static string ForField(string label, IReadOnlyList<string>? radioModes)
    {
        var modes = ModeCycle.KnownModes(radioModes)
            .Select(m => For(m) is string help
                ? Lexicon.Get("settings.mode_help.entry", ("mode", ModeWords.Spoken(m)), ("help", help)) : null)
            .Where(s => s != null);
        return KeyInventory.SpeakTextFor("Mode", label) + " " + string.Join(" ", modes);
    }
}
