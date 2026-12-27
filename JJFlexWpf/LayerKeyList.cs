using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Keys = System.Windows.Forms.Keys;

namespace JJFlexWpf;

/// <summary>
/// The live layer behind a key list, as the list needs it: send it a key, ask
/// whether one of its switches is on, open the explorer on it. Implemented by
/// <see cref="KeyCommands"/> over the layer's own handler, so the list holds no
/// second idea of what any key does.
/// </summary>
internal interface ILayerListHost
{
    /// <summary>Is the layer the list was opened from still open?</summary>
    bool IsLive { get; }

    /// <summary>Send one key to the layer. False when the layer let it go.</summary>
    bool Press(Keys chord, bool isRepeat);

    /// <summary>Even a navigation key can be the operator's Tune stop.</summary>
    bool StopTune(Keys chord) => false;

    /// <summary>The row's name with its switch's state after it ("NR2, selected"), or null when the key is not a switch.</summary>
    string? StatedName(Keys chord, string name);

    /// <summary>The JJ key explorer, opened on this layer.</summary>
    void OpenExplorer();

    /// <summary>A number is being typed in the layer (#778).</summary>
    bool IsTypingANumber => false;

    /// <summary>Drop that number: the operator moved on.</summary>
    void DropTypedNumber() { }
}

/// <summary>One row of a layer's key list: its name first, then its state, then its key.</summary>
public sealed class LayerKeyRow : INotifyPropertyChanged
{
    internal LayerKeyRow(string groupId, string groupName, string name, string key, Keys chord,
        bool useInLayer, Func<string> explain, string? groupExplanation = null)
    {
        GroupId = groupId;
        GroupName = groupName;
        Name = name;
        KeyText = key;
        Chord = chord;
        UseInLayer = useInLayer;
        _explain = explain;
        GroupExplanation = groupExplanation;
        Refresh(null, speakable: true);
    }

    private readonly Func<string> _explain;

    public string GroupId { get; }

    /// <summary>The heading a screen reader says on moving into the group.</summary>
    public string GroupName { get; }

    public string Name { get; }

    /// <summary>The key as spoken: "Ctrl+N", "Shift slash".</summary>
    public string KeyText { get; }

    /// <summary>The one key this row stands for, or None for a range ("Shift+A through Shift+H").</summary>
    public Keys Chord { get; }

    /// <summary>The list keeps this key for itself, so the row says to use it in the layer.</summary>
    public bool UseInLayer { get; }

    public string Explanation => _explain();

    /// <summary>What everything in the row's group has in common, or null where no group says.</summary>
    public string? GroupExplanation { get; }

    /// <summary>What the row shows. Always current.</summary>
    public string Text { get; private set; } = "";

    /// <summary>
    /// What a screen reader reads as the row's name. The same words as
    /// <see cref="Text"/>, except that the row the operator is ON keeps its
    /// old words until they move: a reader speaks a rename of the object it is
    /// focused on, and the layer has just said the result (see
    /// <see cref="ListNaming"/>, the same rule for a list's own name).
    /// </summary>
    public string SpokenText { get; private set; } = "";

    public override string ToString() => Text;

    public event PropertyChangedEventHandler? PropertyChanged;

    internal void Refresh(string? statedName, bool speakable)
    {
        string text = KeyText.Length == 0 ? Name
            : Radios.Lexicon.Get(UseInLayer ? "leader.help.list.row_in_layer" : "leader.help.list.row",
                ("name", statedName ?? Name), ("key", KeyText));
        if (text != Text)
        {
            Text = text;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Text)));
        }
        if (speakable && SpokenText != Text)
        {
            SpokenText = Text;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SpokenText)));
        }
    }
}

/// <summary>
/// A layer's key list as a thing with keys, with no window in it: the rows in
/// their groups, where the operator is, and what each key does here (#158,
/// ruled by Noel 2026-12-27 10:53 to 10:55). <see cref="Dialogs.ShowHelpDialog"/>
/// draws it and hands it every key.
/// </summary>
/// <remarks>
/// <para>
/// <b>A layer's key pressed in its list does what it does in the layer</b>
/// ("pressing l to find legacy nr if it jumps to the list should jsut freaking
/// toggle it"), and Enter runs the row the operator is on. Both go to the live
/// layer's own handler through <see cref="ILayerListHost"/>, the layer says the
/// result, and the list stays open.
/// </para>
/// <para>
/// <b>What the list keeps for itself</b> is <see cref="KeptByList"/>: the plain
/// Up and Down, Home, End, the page keys, Tab, Enter, Escape and Ctrl+F1. Those
/// keys' layer meanings are not reachable from here and their rows say so. A
/// modified arrow (the tuning layer's Ctrl+Up) is not one of them and goes to
/// the layer.
/// </para>
/// <para>
/// <b>The JJ key's own list has no layer behind it</b> (<paramref name="host"/>
/// null): the same groups, order and paging, and Enter names the key instead of
/// running it, because that list holds doors and commands that transmit.
/// </para>
/// </remarks>
public sealed class LayerKeyList
{
    /// <summary>What the window does with a key the list has judged.</summary>
    public enum Answer
    {
        /// <summary>Not the list's key and not the layer's: leave it to the window.</summary>
        LeaveAlone,

        /// <summary>Done; nothing moves.</summary>
        Handled,

        /// <summary>Put focus on the row at <see cref="Index"/>.</summary>
        Move,

        /// <summary>The layer is gone, so its list goes too.</summary>
        Close,

        /// <summary>Close, then open the explorer (the ? key, as the Explore button does).</summary>
        CloseToExplorer,
    }

    /// <summary>Page Up and Page Down move this many rows (ruled 2026-12-27 10:55).</summary>
    public const int PageRows = 10;

    private readonly ILayerListHost? _host;
    private int _index;
    private bool _explainedRow;   // the last key was Ctrl+F1, and it explained this row

    internal LayerKeyList(string layerName, IReadOnlyList<LayerKeyRow> rows, ILayerListHost? host)
    {
        LayerName = layerName;
        Rows = rows;
        _host = host;
        RefreshStates(focused: -1);
    }

    /// <summary>The test seam for what the list itself says. Production speaks.</summary>
    internal Action<string> Say { get; set; } = text => Radios.ScreenReaderOutput.Speak(text,
        Radios.Speech.SpeechIntent.Interrupt, Radios.VerbosityLevel.Critical,
        subject: Radios.Speech.SpeechSubject.LayerKeyList);

    public string LayerName { get; }

    public IReadOnlyList<LayerKeyRow> Rows { get; }

    /// <summary>Is there a live layer for the keys to act on?</summary>
    public bool RunsKeys => _host != null;

    /// <summary>How many of the rows are keys. A closing sentence is a row and not a key.</summary>
    public int KeyCount => Rows.Count(r => r.KeyText.Length > 0);

    /// <summary>The row the operator is on. The window writes it when focus moves by itself.</summary>
    public int Index
    {
        get => _index;
        set
        {
            int left = _index;
            _index = Rows.Count == 0 ? 0 : Math.Clamp(value, 0, Rows.Count - 1);
            // Not the row being left: it still has the focus until the window
            // moves it, and a rename of it would be spoken.
            if (_index != left) RefreshStates(focused: left);
        }
    }

    /// <summary>How the list works, in one sentence; H says it again.</summary>
    public string HowItWorks
    {
        get
        {
            string how = Radios.Lexicon.Get(RunsKeys ? "leader.help.list.how" : "leader.help.list.how_leader");
            return Rows.Any(r => r.GroupExplanation != null)
                ? how + ". " + Radios.Lexicon.Get("leader.help.list.how_group") : how;
        }
    }

    /// <summary>The keys the list spends on itself, so the layer never sees them from here.</summary>
    public static bool KeptByList(Keys k) => k switch
    {
        Keys.Up or Keys.Down or Keys.Home or Keys.End or Keys.PageUp or Keys.PageDown => true,
        Keys.PageUp | Keys.Control or Keys.PageDown | Keys.Control => true,
        Keys.Tab or Keys.Tab | Keys.Shift or Keys.Return or Keys.Escape => true,
        Keys.F1 | Keys.Control => true,
        _ => false,
    };

    /// <summary>One key, while the operator is on the list.</summary>
    public Answer Press(Keys k, bool isRepeat = false)
    {
        // A modifier on its own is not a key here, nor to the layer.
        if (Rows.Count == 0 || (k & Keys.KeyCode) is Keys.None or Keys.Menu or Keys.ControlKey or Keys.ShiftKey)
            return Answer.LeaveAlone;
        if (_host?.StopTune(k) == true) return Answer.Handled;
        // Ctrl+F1 explains the row; pressed again there, the row's group.
        if (k != (Keys.F1 | Keys.Control)) _explainedRow = false;
        // A number being typed in the layer: Enter, Escape and Backspace are
        // about it, and the list's own keys drop it, as an arrow does there.
        if (_host?.IsTypingANumber == true)
        {
            if (k is Keys.Return or Keys.Escape or Keys.Back) return ToTheLayer(k, isRepeat);
            if (KeptByList(k)) _host.DropTypedNumber();
        }
        switch (k)
        {
            case Keys.Up: return MoveTo(_index - 1);
            case Keys.Down: return MoveTo(_index + 1);
            case Keys.Home: return MoveTo(0);
            case Keys.End: return MoveTo(Rows.Count - 1);
            case Keys.PageUp: return MoveTo(_index - PageRows);
            case Keys.PageDown: return MoveTo(_index + PageRows);
            case Keys.PageUp | Keys.Control: return MoveGroup(-1);
            case Keys.PageDown | Keys.Control: return MoveGroup(+1);
            case Keys.F1 | Keys.Control:
                string? group = _explainedRow ? Rows[_index].GroupExplanation : null;
                Say(group ?? Rows[_index].Explanation);
                _explainedRow = group == null;
                return Answer.Handled;
            case Keys.Return: return RunRow(Rows[_index], isRepeat);
        }
        return KeptByList(k) ? Answer.LeaveAlone : ToTheLayer(k, isRepeat);
    }

    private Answer MoveTo(int index)
    {
        index = Math.Clamp(index, 0, Rows.Count - 1);
        if (index == _index) return Answer.Handled;   // the end of a list is silent, as in any Windows list
        Index = index;
        return Answer.Move;
    }

    /// <summary>The previous or next group, landing on its first row.</summary>
    private Answer MoveGroup(int direction)
    {
        string here = Rows[_index].GroupId;
        int i = _index;
        while (i >= 0 && i < Rows.Count && Rows[i].GroupId == here) i += direction;
        if (i < 0 || i >= Rows.Count) return Answer.Handled;
        string there = Rows[i].GroupId;
        while (i > 0 && Rows[i - 1].GroupId == there) i--;
        return MoveTo(i);
    }

    private Answer RunRow(LayerKeyRow row, bool isRepeat)
    {
        if (row.KeyText.Length == 0) { Say(row.Text); return Answer.Handled; }
        if (!RunsKeys)
        {
            Say(Radios.Lexicon.Get("leader.help.list.press_after_jj", ("key", row.KeyText)));
            return Answer.Handled;
        }
        // A range, or a key the list keeps: there is no one command to run.
        if (row.Chord == Keys.None || KeptByList(row.Chord))
        {
            Say(Radios.Lexicon.Get("leader.help.list.use_in_layer", ("key", row.KeyText), ("layer", LayerName)));
            return Answer.Handled;
        }
        return ToTheLayer(row.Chord, isRepeat);
    }

    private Answer ToTheLayer(Keys k, bool isRepeat)
    {
        // Ctrl+J goes through the same handoff as in the layer. The old host
        // then ceases to be live, so the list closes before the next key.
        if (_host == null) return Answer.LeaveAlone;
        // The two help keys never open a second list over this one: H says how
        // the list works, and ? goes to the explorer as the button does.
        if (k == Keys.H) { Say(HowItWorks); return Answer.Handled; }
        if ((k & Keys.KeyCode) == Keys.Oem2 && (k & (Keys.Control | Keys.Alt)) == 0) return Answer.CloseToExplorer;

        bool took = _host.Press(k, isRepeat);
        if (!_host.IsLive) return Answer.Close;
        RefreshStates(focused: _index);
        return took ? Answer.Handled : Answer.LeaveAlone;
    }

    /// <summary>Read every switch afresh. The row that has the focus keeps its spoken name.</summary>
    private void RefreshStates(int focused)
    {
        for (int i = 0; i < Rows.Count; i++)
        {
            var row = Rows[i];
            string? stated = _host != null && row.Chord != Keys.None ? _host.StatedName(row.Chord, row.Name) : null;
            row.Refresh(stated, speakable: i != focused);
        }
    }

    internal void OpenExplorer() => _host?.OpenExplorer();
}
