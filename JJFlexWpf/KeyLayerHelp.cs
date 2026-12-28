using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace JJFlexWpf;

/// <summary>
/// The H surface: "what can I press in the layer I am standing in" — spoken
/// when the layer is short, a navigable list when it is long, and the count
/// first either way. Sprint 44 Track K (#158, #519).
/// </summary>
/// <remarks>
/// <para>
/// <b>Noel, 2026-09-02:</b> <i>"H has always spoken commands. Never really liked
/// how the current help that speaks keys has no way to read at your leisure.
/// All of that needs to be a list."</i> #158 measured what H said until now:
/// 1,576 characters, 255 words, thirty semicolon-separated items — 51 to 85
/// seconds of continuous speech. One utterance, no way back, and missing the
/// one you wanted means starting again.
/// </para>
/// <para>
/// <b>The principle that decides which surface you get: speech is for an
/// ANSWER, a navigable surface is for a SEARCH.</b> Six volume targets are one
/// sentence, and a dialog would be friction for no gain; thirty rows are not a
/// sentence. <see cref="SpokenLimit"/> is the line, in one place, and the count
/// is said first either way so the operator knows immediately which they got
/// and never waits through a recitation wondering whether it will end.
/// </para>
/// <para>
/// <b>This class owns the surface; the keys that reach it belong to the
/// dispatcher.</b> The top-level H calls <see cref="Present"/> with
/// <see cref="LeaderContext"/>; a layer's own H calls it with that layer's
/// inventory Context. Nothing here binds a key. The rows come from
/// <see cref="KeyTree.LayerRows(string)"/>, so a layer that appears in the
/// explorer appears here with the same keys and the same words.
/// </para>
/// </remarks>
public static class KeyLayerHelp
{
    public const string LeaderContext = KeyTree.LeaderContext;

    /// <summary>
    /// The most rows that are still a sentence. #158's own examples set the
    /// range — six targets spoken, thirty listed — and this sits where a
    /// spoken answer stops being one an operator can hold in their head.
    /// Adjust here and nowhere else; the bench decides, not the source.
    /// </summary>
    public const int SpokenLimit = 8;

    public static bool IsShort(int rowCount) => rowCount <= SpokenLimit;

    /// <summary>
    /// Keys this radio cannot use in a layer, and the one sentence that names
    /// them (#726 item 3, ruled by Noel 2026-10-17). The caller builds both,
    /// because only it knows WHY the keys are shut and so which sentence is
    /// honest; see <see cref="SpokenList(string, IReadOnlyCollection{string}?, string?)"/>.
    /// </summary>
    public sealed record LayerGating(IReadOnlyCollection<string> UnavailableKeys, string ClosingSentence);

    /// <summary>Which surface H gives: nothing to list, a sentence, or the list window.</summary>
    public enum HelpSurface { Empty, Spoken, List }

    /// <summary>
    /// What H presents, decided before anything is spoken or shown: the
    /// surface, the spoken text for a short layer, the window's title and
    /// rows for a long one, and the closing sentence naming the lifted keys.
    /// </summary>
    public sealed record HelpPresentation(
        HelpSurface Surface,
        string Spoken,
        string Title,
        IReadOnlyList<(string key, string description)> Rows,
        string? ClosingLine)
    {
        /// <summary>
        /// The list the window draws and every key of it works through: the
        /// same keys as <see cref="Rows"/>, by name and in groups. Null when
        /// the surface is not the list.
        /// </summary>
        public LayerKeyList? List { get; init; }
    }

    /// <summary>
    /// The seam where <see cref="Present(string, LayerGating?)"/> hands its
    /// model to the window. Null in the product. A windowless test sets it
    /// to take the model instead of a window being built (#741).
    /// </summary>
    internal static Action<HelpPresentation>? PresentationSink { get; set; }

    /// <summary>
    /// Speak the layer's keys if there are few, open the list if there are
    /// many, and say the count first either way. The caller plays whatever
    /// cue its layer uses; this only speaks or shows.
    /// </summary>
    public static void Present(string layerContext) => Present(layerContext, null);

    /// <summary>
    /// <see cref="Present(string)"/>, with the keys this radio cannot use
    /// lifted out and named in one closing sentence, in the WINDOW as well
    /// as the spoken form (#741). Until this took the gating, a long layer's
    /// list was built from the ungated rows, so the noise layer's H opened
    /// "Noise layer, 15 keys" with every refused switch listed as ordinary
    /// and no sentence, on a radio where three were shut.
    /// </summary>
    public static void Present(string layerContext, LayerGating? gating) => Present(layerContext, gating, host: null);

    /// <summary>
    /// The same, with the live layer the list was opened from: its keys then
    /// work from the list (#158, ruled by Noel 2026-12-27). Null for the JJ
    /// key's own list, which has no layer behind it.
    /// </summary>
    internal static void Present(string layerContext, LayerGating? gating, ILayerListHost? host)
    {
        var model = Prepare(layerContext, gating, host);
        var sink = PresentationSink;
        if (sink != null)
        {
            sink(model);
            return;
        }

        if (model.Surface != HelpSurface.List)
        {
            // Never silent: a key that says nothing reads as a key that does
            // nothing. And never a window whose whole content is "nothing".
            Radios.ScreenReaderOutput.Speak(model.Spoken, Radios.VerbosityLevel.Terse, true);
            return;
        }

        var dialog = new Dialogs.ShowHelpDialog
        {
            // The count rides in the title, which is the first thing a screen
            // reader says about a new window — count first, by construction.
            Title = model.Title,
            KeyList = model.List,
            SecondaryActionLabel = Radios.Lexicon.Get("leader.help.explore_button"),
            SecondaryAction = host != null ? host.OpenExplorer : () => Dialogs.KeyExplorerDialog.Open(layerContext),
        };
        dialog.ShowModalDialog();
    }

    /// <summary>
    /// The model <see cref="Present(string, LayerGating?)"/> acts on. Pure:
    /// it builds no window and speaks nothing.
    /// </summary>
    /// <remarks>
    /// <para>The count is the count of keys this radio can use, in the title
    /// and in the spoken form alike, and whether the layer is short enough to
    /// speak is decided on that same count. The closing sentence is there
    /// only when something was actually lifted.</para>
    /// <para>In the window the sentence is the LAST row, after the keys:
    /// where a reader of the list arrives at its end, and where the spoken
    /// form says it too.</para>
    /// </remarks>
    public static HelpPresentation Prepare(string layerContext, LayerGating? gating = null)
        => Prepare(layerContext, gating, host: null);

    internal static HelpPresentation Prepare(string layerContext, LayerGating? gating, ILayerListHost? host)
    {
        var all = Rows(layerContext);
        if (all.Count == 0)
        {
            return new HelpPresentation(HelpSurface.Empty,
                Radios.Lexicon.Get("leader.help.empty", ("layer", LayerName(layerContext))),
                "", Array.Empty<(string, string)>(), null);
        }

        var unavailable = gating?.UnavailableKeys;
        var shown = all.Where(r => unavailable == null || !unavailable.Contains(r.key)).ToList();
        bool lifted = shown.Count < all.Count;
        string? closing = lifted && !string.IsNullOrWhiteSpace(gating?.ClosingSentence)
            ? gating!.ClosingSentence
            : null;

        if (IsShort(shown.Count))
        {
            return new HelpPresentation(HelpSurface.Spoken,
                SpokenList(layerContext, unavailable, gating?.ClosingSentence),
                "", shown, closing);
        }

        return new HelpPresentation(HelpSurface.List, "",
            ListTitle(layerContext, shown.Count), shown, closing)
        {
            List = new LayerKeyList(LayerName(layerContext), ListRows(layerContext, unavailable, closing), host),
        };
    }

    // ────────────────────────────────────────────────────────────────
    //  The list's rows: named, grouped, alphabetical inside each group
    //  (#158, ruled by Noel 2026-12-27 10:53 to 10:55 and 13:04)
    // ────────────────────────────────────────────────────────────────

    private const string HelpGroup = "help";

    /// <summary>The groups in the order a list shows them. The help rows and the way out come last.</summary>
    private static readonly string[] GroupOrder =
    {
        "radio", "spectral", "neural", "mode", "adjust", "switch", "move", "action",
    };

    private static readonly Lazy<DenoiseEngineCatalog> Engines = new(() => new DenoiseEngineCatalog());

    private static IReadOnlyList<LayerKeyRow> ListRows(
        string layerContext, IReadOnlyCollection<string>? unavailable, string? closing)
    {
        var opener = KeyTree.OpenerOf(layerContext);
        var rows = new List<(int Order, LayerKeyRow Row)>();
        foreach (var entry in KeyTree.LayerRows(layerContext))
        {
            string key = KeyTree.KeyWithin(entry, opener);
            if (unavailable != null && unavailable.Contains(key)) continue;
            string group = GroupOf(entry);
            rows.Add((OrderOf(group), new LayerKeyRow(group, GroupName(group), NameOf(entry), key,
                ChordOf(entry), IsKeptByTheList(entry), () => Explain(entry), NoiseEngineHelp.ForGroup(group))));
        }
        var sorted = rows.OrderBy(r => r.Order)
            .ThenBy(r => r.Row.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(r => r.Row).ToList();
        if (closing != null)
        {
            // The keys this radio cannot use, named once, last of all (#741).
            // A row, and not a key, so it is in no count.
            sorted.Add(new LayerKeyRow(HelpGroup, GroupName(HelpGroup), closing, "",
                System.Windows.Forms.Keys.None, useInLayer: false, () => closing));
        }
        return sorted;
    }

    /// <summary>
    /// A row's name: its own (<see cref="KeyInventory.FixedKeyEntry.ListName"/>),
    /// the layer a door opens, or the head of its description, less the "on or
    /// off" a switch's state now answers.
    /// </summary>
    internal static string NameOf(KeyInventory.FixedKeyEntry entry)
    {
        if (entry.ListName.Length > 0) return entry.ListName;
        if (EngineOf(entry) is string id) return Radios.Lexicon.Get(Engines.Value.Find(id)!.LabelKey);
        if (entry.OpensLayer.Length > 0) return LayerTitle(entry.OpensLayer);
        string name = entry.Description;
        foreach (string mark in new[] { " — ", ": ", "; ", " (" })
        {
            int i = name.IndexOf(mark, StringComparison.Ordinal);
            if (i > 0) name = name.Substring(0, i);
        }
        name = name.TrimEnd('.', ' ');
        foreach (string tail in new[] { ", on or off", " on or off" })
        {
            if (name.EndsWith(tail, StringComparison.Ordinal)) name = name.Substring(0, name.Length - tail.Length);
        }
        return name;
    }

    /// <summary>What Ctrl+F1 says on a row: the noise engine's or the mode's own explanation, otherwise the row's description.</summary>
    internal static string Explain(KeyInventory.FixedKeyEntry entry)
        => EngineOf(entry) is string id ? NoiseEngineHelp.For(id)
            : entry.Context == KeyInventory.ModeLayerContext && ModeLayerKeys.Modes.TryGetValue(ChordOf(entry), out string? mode)
                ? ModeHelp.For(mode) ?? entry.Description
            : entry.Description;

    private static string? EngineOf(KeyInventory.FixedKeyEntry entry)
        => entry.Context == KeyInventory.NoiseLayerContext
           && NoiseLayerKeys.EngineKeys.TryGetValue(ChordOf(entry), out string? id) ? id : null;

    /// <summary>The one key a row stands for, or None for a range or a pair.</summary>
    private static System.Windows.Forms.Keys ChordOf(KeyInventory.FixedKeyEntry entry)
    {
        var chords = Radios.LeaderChordParser.ParseDisplay(entry.KeyDisplay, entry.ExcludedKeys);
        if (chords.Count == 0) return System.Windows.Forms.Keys.None;
        // The slash key reads as two chords, with Shift and without, and is one key.
        bool oneKey = chords.All(c => (c & System.Windows.Forms.Keys.KeyCode) == (chords[0] & System.Windows.Forms.Keys.KeyCode));
        return oneKey ? chords[0] : System.Windows.Forms.Keys.None;
    }

    /// <summary>Is any key of this row one the list spends on itself?</summary>
    private static bool IsKeptByTheList(KeyInventory.FixedKeyEntry entry)
        => entry.KeyDisplay.Split(new[] { " / " }, StringSplitOptions.None)
            .Any(part => Radios.LeaderChordParser.TryParseChord(part, out var chord) && LayerKeyList.KeptByList(chord));

    internal static string GroupOf(KeyInventory.FixedKeyEntry entry)
    {
        if (entry.Context == LeaderContext) return "tier." + KeyTree.TierOf(entry);
        var chord = ChordOf(entry);
        if (string.Equals(entry.Group, HelpGroup, StringComparison.OrdinalIgnoreCase)
            || chord == System.Windows.Forms.Keys.Return || chord == System.Windows.Forms.Keys.Escape)
            return HelpGroup;
        if (entry.ListGroup.Length > 0) return entry.ListGroup;
        if (EngineOf(entry) is string id)
        {
            var engine = Engines.Value.Find(id);
            return engine?.Family == DenoiseFamily.Spectral ? "spectral"
                : engine?.Family == DenoiseFamily.Neural ? "neural" : "radio";
        }
        var code = chord & System.Windows.Forms.Keys.KeyCode;
        if (code >= System.Windows.Forms.Keys.A && code <= System.Windows.Forms.Keys.Z)
        {
            var mods = chord & System.Windows.Forms.Keys.Modifiers;
            if (mods == System.Windows.Forms.Keys.None) return "adjust";
            if ((mods & System.Windows.Forms.Keys.Control) != 0) return "switch";
            return "action";
        }
        foreach (string word in new[] { "Up", "Down", "Left /", "Home", "End", "Tab" })
        {
            if (entry.KeyDisplay.Contains(word, StringComparison.Ordinal)) return "move";
        }
        return "action";
    }

    private static int OrderOf(string group)
    {
        if (group == HelpGroup) return int.MaxValue;
        if (group.StartsWith("tier.", StringComparison.Ordinal))
            return Array.FindIndex(KeyTree.TierOrder, t => "tier." + t == group);
        int i = Array.IndexOf(GroupOrder, group);
        return i < 0 ? GroupOrder.Length : i;
    }

    private static string GroupName(string group) => group switch
    {
        HelpGroup => KeyTree.TierLabel(KeyTier.Help),
        "radio" => Radios.Lexicon.Get("audio.noise_help.group.radio"),
        "spectral" => Radios.Lexicon.Get("audio.noise_help.group.spectral"),
        "neural" => Radios.Lexicon.Get("audio.noise_help.group.neural"),
        "mode" => Radios.Lexicon.Get("leader.help.group.mode"),
        "adjust" => Radios.Lexicon.Get("leader.help.group.adjust"),
        "switch" => Radios.Lexicon.Get("leader.help.group.switch"),
        "move" => Radios.Lexicon.Get("leader.help.group.move"),
        _ when group.StartsWith("tier.", StringComparison.Ordinal)
            && Enum.TryParse(group.Substring("tier.".Length), out KeyTier tier) => KeyTree.TierLabel(tier),
        _ => Radios.Lexicon.Get("leader.help.group.action"),
    };

    /// <summary>
    /// The layer's rows as the list shows them: the key as spoken inside this
    /// layer, and the inventory description, in inventory order.
    /// </summary>
    public static IReadOnlyList<(string key, string description)> Rows(string layerContext)
    {
        var opener = KeyTree.OpenerOf(layerContext);
        return KeyTree.LayerRows(layerContext)
            .Select(r => (KeyTree.KeyWithin(r, opener), r.Description))
            .ToList();
    }

    /// <summary>The short form: "{count} keys in {layer}: key, what it does; ..."</summary>
    public static string SpokenList(string layerContext)
        => SpokenList(layerContext, null, null);

    /// <summary>
    /// The short form, with keys this radio cannot use lifted out of the
    /// recitation and named together in one closing sentence.
    /// </summary>
    /// <param name="unavailableKeys">
    /// Keys to lift out, matched against the same strings the recitation would
    /// have spoken. Null or empty behaves exactly as the plain overload.
    /// </param>
    /// <param name="closingSentence">
    /// Said after the rows when anything was lifted out. It is the caller's job
    /// to name the keys in it, because only the caller knows WHY they are shut
    /// and therefore which sentence is honest.
    /// </param>
    /// <remarks>
    /// <para>
    /// <b>Ruled by Noel 2026-10-17</b>, choosing this over marking each gated
    /// row "not available on this radio" in place. The reasoning was length and
    /// usefulness: the noise layer already recites fifteen full sentences, and
    /// marking three of them in place makes the longest thing in the layer
    /// longer while scattering the useful part — the alternative that DOES work
    /// — across three fragments. One closing sentence says it once.
    /// </para>
    /// <para>
    /// <b>This is not hiding, and the distinction is the ruling.</b> Noel's
    /// standing rule is that an unavailable feature stays present, marked, and
    /// self-explaining — "I hesitate to hide menu items / expanders" — and that
    /// is about removing a CONTROL. These keys are still bound, still pressable,
    /// and still explain themselves when pressed; they are named in the closing
    /// sentence rather than deleted from the operator's world. What changes is
    /// only where they are named.
    /// </para>
    /// <para>
    /// <b>The known cost, accepted when it was ruled:</b> the count now varies
    /// by radio — twelve on a 6300, fifteen on a licensed 8600 — so the list is
    /// not the same length everywhere.
    /// </para>
    /// </remarks>
    public static string SpokenList(
        string layerContext,
        IReadOnlyCollection<string>? unavailableKeys,
        string? closingSentence)
    {
        var rows = Rows(layerContext);

        bool anyLifted = false;
        var sb = new StringBuilder();
        bool first = true;
        int count = 0;

        foreach (var (key, description) in rows)
        {
            if (unavailableKeys != null && unavailableKeys.Contains(key))
            {
                anyLifted = true;
                continue;
            }

            if (!first) sb.Append("; ");
            sb.Append(Radios.Lexicon.Get("leader.help.row", ("key", key), ("description", description)));
            first = false;
            count++;
        }

        string spoken = Radios.Lexicon.Get("leader.help.spoken",
            ("count", count), ("layer", LayerName(layerContext)), ("rows", sb.ToString()));

        // Only when something was actually lifted. A closing sentence about
        // nothing would be a sentence the operator has to listen past on every
        // radio that has no problem at all.
        if (anyLifted && !string.IsNullOrWhiteSpace(closingSentence))
        {
            spoken = spoken + " " + closingSentence;
        }

        return spoken;
    }

    /// <summary>
    /// "R", "R and S", "R, S and Ctrl+N" — the spoken form of a key list.
    /// </summary>
    /// <remarks>
    /// Spelled out rather than comma-joined because a screen reader reads a
    /// trailing comma list as an unfinished thought, and the closing sentence
    /// is the one place the gated keys are named at all.
    /// </remarks>
    public static string SpeakKeyList(IReadOnlyList<string> keys)
    {
        if (keys == null || keys.Count == 0) return string.Empty;
        if (keys.Count == 1) return keys[0];
        if (keys.Count == 2) return keys[0] + " and " + keys[1];

        var sb = new StringBuilder();
        for (int i = 0; i < keys.Count - 1; i++)
        {
            if (i > 0) sb.Append(", ");
            sb.Append(keys[i]);
        }
        sb.Append(" and ").Append(keys[keys.Count - 1]);
        return sb.ToString();
    }

    public static string ListTitle(string layerContext, int count)
        => Radios.Lexicon.Get("leader.help.list_title",
            ("layer", LayerTitle(layerContext)), ("count", count));

    /// <summary>
    /// The layer as named mid-sentence: "the JJ key layer", or the inventory's
    /// own label for a sub-layer ("Volume mode").
    /// </summary>
    public static string LayerName(string layerContext)
    {
        if (layerContext == LeaderContext)
            return Radios.Lexicon.Get("leader.help.layer_name");
        return LayerTitle(layerContext);
    }

    /// <summary>The layer as a title: "JJ key layer", "Volume mode".</summary>
    public static string LayerTitle(string layerContext)
    {
        if (layerContext == LeaderContext)
            return Radios.Lexicon.Get("leader.help.layer_title");
        var row = KeyTree.LayerRows(layerContext).FirstOrDefault(r => r.ContextLabel.Length > 0);
        return row?.ContextLabel ?? layerContext;
    }
}
