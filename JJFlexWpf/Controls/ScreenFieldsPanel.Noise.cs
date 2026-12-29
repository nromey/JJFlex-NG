using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Radios;

namespace JJFlexWpf.Controls;

/// <summary>
/// The Home expander's noise reduction fields (Sprint 49 Track E, E9).
/// </summary>
/// <remarks>
/// <para>
/// Ruled shape: Side has three positions, Radio, Computer spectral and
/// Computer neural (2026-11-07, question 3); the arrows choose, Tab moves to
/// the chosen engine's options (2026-10-18 17:21: the per-reducer checkboxes
/// go); a level is never collapsed when its engine is off (S6).
/// </para>
/// <para>
/// <b>Every field calls <see cref="NoiseController"/></b>, as the Audio
/// menu and the noise layer do: nothing here decides a rule, so the three
/// roads cannot disagree. A lever field lists exactly the values the layer's
/// Up and Down step through (<see cref="NoiseController.LeverSteps"/>).
/// </para>
/// <para>
/// The radio's blankers, notches and Audio Peak Filter stay below these
/// fields, where they were (their move is held work), so the expander keeps
/// its name.
/// </para>
/// </remarks>
public partial class ScreenFieldsPanel
{
    private const string NoiseSource = "home";
    private TextBlock _noiseActive = null!;
    private CycleFieldControl _noiseSide = null!;
    private CycleFieldControl _noiseEngine = null!;
    private CheckBox _noiseOn = null!;
    private StackPanel _noiseLevers = null!;
    private CheckBox _noiseAdvanced = null!;
    private StackPanel _noiseAdvancedLevers = null!;
    private TextBlock _noiseDelay = null!;
    private Button _noiseDefaults = null!;
    private CheckBox _noiseFavourite = null!;
    private CycleFieldControl _noisePreset = null!;
    private Button _noiseSavePreset = null!;
    private ValueFieldControl _captureLength = null!;
    private readonly List<(CycleFieldControl Field, NoiseLever Lever, IReadOnlyList<(double? Shown, string? Choice, string Text)> Steps)> _noiseLeverFields = new();
    /// <summary>Listen to what was removed, when the engine shown has it revealed: a checkbox, as ruled (question 13).</summary>
    private (CheckBox Box, NoiseLever Lever)? _noiseListen;
    private IReadOnlyList<DenoiseEngineEntry> _noiseEngines = Array.Empty<DenoiseEngineEntry>();
    private string? _noiseFieldsFor;
    private IReadOnlyList<string> _noisePresetNames = Array.Empty<string>();
    private bool _noiseRebuilding;

    private NoiseController? NoiseCtl => FindMainWindow()?.Noise;

    /// <summary>The family behind each Side position; null is the radio.</summary>
    private static readonly DenoiseFamily?[] SideFamilies = { null, DenoiseFamily.Spectral, DenoiseFamily.Neural };

    private DenoiseFamily? CurrentSideFamily => SideFamilies[Math.Clamp(_noiseSide.SelectedIndex, 0, SideFamilies.Length - 1)];

    private string? CurrentNoiseEngine =>
        _noiseEngines.Count == 0 ? null : _noiseEngines[Math.Clamp(_noiseEngine.SelectedIndex, 0, _noiseEngines.Count - 1)].Id;

    /// <summary>Build the fields, in Tab order, at the top of the expander.</summary>
    private void BuildNoiseFields()
    {
        _noiseActive = new TextBlock { Margin = new Thickness(4, 6, 4, 2), Focusable = true, IsHitTestVisible = true };
        _noiseActive.GotFocus += (s, e) =>
        {
            // The same summary the Space key and the menu item speak. The
            // screen reader reads the name on focus; nothing is spoken here.
            string text = Lexicon.Get("audio.noise_home.active", ("summary", NoiseCtl?.ActiveSummary() ?? ""));
            _noiseActive.Text = text;
            AutomationProperties.SetName(_noiseActive, text);
        };
        _noiseActive.Text = Lexicon.Get("audio.noise_home.active", ("summary", ""));
        AutomationProperties.SetName(_noiseActive, _noiseActive.Text);
        JJFlexHelp.SetText(_noiseActive, Lexicon.Get("audio.noise_help.home.active"));
        DspContent.Children.Add(_noiseActive);

        _noiseSide = MakeCycle(Lexicon.Get("audio.noise_home.side"), new[]
        {
            Lexicon.Get("audio.noise_home.side_radio"),
            Lexicon.Get("audio.noise_home.side_spectral"),
            Lexicon.Get("audio.noise_home.side_neural"),
        });
        _noiseSide.SelectionChanged += (s, i) =>
        {
            // Changing the side changes nothing on the radio or the computer;
            // it changes which engines the next field lists.
            if (_noiseRebuilding) return;
            ShowNoiseSide(selectEngine: null);
        };
        JJFlexHelp.SetText(_noiseSide, Lexicon.Get("audio.noise_help.home.side"));
        // The group the field is on first (#1552); then how the field works.
        JJFlexHelp.SetProvider(_noiseSide, () => NoiseEngineHelp.ForGroup(CurrentSideFamily switch
        {
            DenoiseFamily.Spectral => "spectral",
            DenoiseFamily.Neural => "neural",
            _ => "radio",
        }) + " " + Lexicon.Get("audio.noise_help.home.side"));
        DspContent.Children.Add(_noiseSide);

        _noiseEngine = MakeCycle(Lexicon.Get("audio.noise_home.engine"), Array.Empty<string>());
        _noiseEngine.SelectionChanged += (s, i) =>
        {
            if (_noiseRebuilding || NoiseCtl is not { } noise || CurrentNoiseEngine is not string id) return;
            if (CurrentSideFamily is DenoiseFamily family)
            {
                // A computer side: arrowing chooses the slot's engine, applied
                // only once the choice settles (#769), so arrowing past an
                // engine never starts it.
                noise.NoteSlotChoicePending(family, id);
                noise.ChooseSlotEngine(family, id, NoiseSource);
            }
            ShowNoiseEngine(id);
        };
        JJFlexHelp.SetText(_noiseEngine, Lexicon.Get("audio.noise_help.home.engine"));
        // The engine the field is on first, in the words the noise layer's key
        // list uses (#1552); then how the field works.
        JJFlexHelp.SetProvider(_noiseEngine, () => CurrentNoiseEngine is string engine
            ? NoiseEngineHelp.For(engine) + " " + Lexicon.Get("audio.noise_help.home.engine")
            : null);
        DspContent.Children.Add(_noiseEngine);

        _noiseOn = MakeToggle(Lexicon.Get("audio.noise_home.on", ("engine", "")));
        _noiseOn.Checked += (s, e) => NoiseOnChanged(true);
        _noiseOn.Unchecked += (s, e) => NoiseOnChanged(false);
        JJFlexHelp.SetText(_noiseOn, Lexicon.Get("audio.noise_help.home.on"));
        DspContent.Children.Add(_noiseOn);

        _noiseLevers = new StackPanel();
        DspContent.Children.Add(_noiseLevers);

        _noiseAdvanced = MakeToggle(Lexicon.Get("audio.noise_home.advanced"));
        _noiseAdvanced.Checked += (s, e) => NoiseAdvancedChanged(true);
        _noiseAdvanced.Unchecked += (s, e) => NoiseAdvancedChanged(false);
        JJFlexHelp.SetText(_noiseAdvanced, Lexicon.Get("audio.noise_help.home.advanced"));
        DspContent.Children.Add(_noiseAdvanced);

        _noiseAdvancedLevers = new StackPanel();
        DspContent.Children.Add(_noiseAdvancedLevers);

        _noiseDelay = new TextBlock { Margin = new Thickness(4, 2, 4, 2), Focusable = true, IsHitTestVisible = true };
        _noiseDelay.GotFocus += (s, e) =>
        {
            if (CurrentNoiseEngine is string id && NoiseCtl is { } noise)
            {
                _noiseDelay.Text = noise.DelayText(id);
                AutomationProperties.SetName(_noiseDelay, _noiseDelay.Text);
            }
        };
        JJFlexHelp.SetText(_noiseDelay, Lexicon.Get("audio.noise_help.home.delay"));
        DspContent.Children.Add(_noiseDelay);

        _noiseDefaults = new Button
        {
            Content = Lexicon.Get("audio.noise_menu.defaults"),
            Margin = new Thickness(0, 2, 0, 2), Padding = new Thickness(8, 4, 8, 4),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        AutomationProperties.SetName(_noiseDefaults, Lexicon.Get("audio.noise_menu.defaults"));
        _noiseDefaults.Click += (s, e) =>
        {
            if (CurrentNoiseEngine is string id) NoiseCtl?.ReturnToDefaults(id, NoiseSource);
            RefreshNoiseValues();
        };
        JJFlexHelp.SetText(_noiseDefaults, Lexicon.Get("audio.noise_help.home.defaults"));
        DspContent.Children.Add(_noiseDefaults);

        _noiseFavourite = MakeToggle(Lexicon.Get("audio.noise_home.favourite", ("engine", "")));
        _noiseFavourite.Checked += (s, e) => { if (!_polling && !_noiseRebuilding && CurrentNoiseEngine is string id) NoiseCtl?.SetFavourite(id, true, NoiseSource); };
        _noiseFavourite.Unchecked += (s, e) => { if (!_polling && !_noiseRebuilding && CurrentNoiseEngine is string id) NoiseCtl?.SetFavourite(id, false, NoiseSource); };
        JJFlexHelp.SetText(_noiseFavourite, Lexicon.Get("audio.noise_help.home.favourite"));
        DspContent.Children.Add(_noiseFavourite);

        _noisePreset = MakeCycle(Lexicon.Get("audio.noise_home.preset"), new[] { Lexicon.Get("audio.noise_home.preset_none") });
        _noisePreset.SelectionChanged += (s, i) =>
        {
            if (_noiseRebuilding || _polling || i <= 0 || i > _noisePresetNames.Count) return;
            NoiseCtl?.ApplyPreset(_noisePresetNames[i - 1], NoiseSource);
            RefreshNoiseValues();
        };
        JJFlexHelp.SetText(_noisePreset, Lexicon.Get("audio.noise_help.home.preset"));
        DspContent.Children.Add(_noisePreset);

        _noiseSavePreset = new Button
        {
            Content = Lexicon.Get("audio.noise_home.save_preset"),
            Margin = new Thickness(0, 2, 0, 2), Padding = new Thickness(8, 4, 8, 4),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        AutomationProperties.SetName(_noiseSavePreset, Lexicon.Get("audio.noise_home.save_preset"));
        _noiseSavePreset.Click += (s, e) => FindMainWindow()?.ShowNoisePresetSave(fromNoise: true);
        JJFlexHelp.SetText(_noiseSavePreset, Lexicon.Get("audio.noise_help.home.save_preset"));
        DspContent.Children.Add(_noiseSavePreset);

        // Sprint 49 Track I (#1240, ruled S2): the receive equaliser's flat rows,
        // the same three the transmit side has: on, the editor's door, a summary.
        _rxEqOn = MakeToggle(Lexicon.Get("audio.noise_home.eq_on"));
        _rxEqOn.Checked += (s, e) => { if (!_polling) { NoiseCtl?.SetEqualizerOn(DenoiseDirection.Receive, true, NoiseSource); RefreshReceiveEqualizer(); } };
        _rxEqOn.Unchecked += (s, e) => { if (!_polling) { NoiseCtl?.SetEqualizerOn(DenoiseDirection.Receive, false, NoiseSource); RefreshReceiveEqualizer(); } };
        JJFlexHelp.SetText(_rxEqOn, Lexicon.Get("audio.noise_help.home.eq_on"));
        DspContent.Children.Add(_rxEqOn);
        _rxEqEdit = new Button
        {
            Content = Lexicon.Get("audio.noise_home.eq_edit"),
            Margin = new Thickness(0, 2, 0, 2), Padding = new Thickness(8, 4, 8, 4),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        AutomationProperties.SetName(_rxEqEdit, Lexicon.Get("audio.noise_home.eq_edit"));
        _rxEqEdit.Click += (s, e) => FindMainWindow()?.ShowEqualizerEditor(DenoiseDirection.Receive);
        JJFlexHelp.SetText(_rxEqEdit, Lexicon.Get("audio.noise_help.home.eq_edit"));
        DspContent.Children.Add(_rxEqEdit);
        _rxEqSummary = new TextBlock { TextWrapping = TextWrapping.Wrap, Focusable = true };
        JJFlexHelp.SetText(_rxEqSummary, Lexicon.Get("audio.noise_help.home.eq_summary"));
        DspContent.Children.Add(_rxEqSummary);

        // Captured noise's capture length (the capture button, the profile
        // readout and the Noise Profiles button follow, as they always have).
        _captureLength = MakeValue(Lexicon.Get("audio.noise_home.capture_length"), 1, 5, 1);
        _captureLength.Unit = Lexicon.Get("audio.unit.seconds");
        _captureLength.ValueChanged += (s, v) =>
        {
            if (_polling || FindMainWindow() is not { } mw || mw.CurrentAudioConfig is not { } cfg) return;
            cfg.SpectralSubSampleDuration = v;
            mw.PersistDspSettings();
        };
        JJFlexHelp.SetText(_captureLength, Lexicon.Get("audio.noise_help.home.capture_length"));
        DspContent.Children.Add(_captureLength);
    }

    /// <summary>Fill the Engine field for the current side and show an engine's controls.</summary>
    private void ShowNoiseSide(string? selectEngine)
    {
        if (NoiseCtl is not { } noise) return;
        var family = CurrentSideFamily;
        _noiseEngines = noise.Engines(DenoiseGroup.NoiseReduction)
            .Where(e => family == null ? e.Side == DenoiseSide.Radio : e.Side == DenoiseSide.Pc && e.Family == family).ToList();
        string? id = selectEngine;
        if (id == null && family is DenoiseFamily f) id = noise.SlotEngine(f);
        NameNoiseEngines(noise, Math.Max(0, _noiseEngines.ToList().FindIndex(e => e.Id == id)));
        ShowNoiseEngine(CurrentNoiseEngine);
    }

    /// <summary>What kept NVIDIA noise reduction from running when the Engine field's rows were named: a graphics card may come or go while they stand (#768).</summary>
    private Unavailability _noiseEnginesNamedFor;

    private void NameNoiseEngines(NoiseController noise, int index)
    {
        _noiseEnginesNamedFor = noise.CardReason;
        _noiseRebuilding = true;
        try
        {
            _noiseEngine.Setup(Lexicon.Get("audio.noise_home.engine"),
                _noiseEngines.Select(e => EngineOption(noise, e)).ToArray(), index);
        }
        finally { _noiseRebuilding = false; }
    }

    private static string EngineOption(NoiseController noise, DenoiseEngineEntry e) => noise.MarkedName(e.Id);

    /// <summary>Rebuild the engine's own fields: On's name, its levers, Advanced, defaults, favourite, presets.</summary>
    private void ShowNoiseEngine(string? id)
    {
        if (NoiseCtl is not { } noise || id == null) return;
        _noiseFieldsFor = id;
        _noiseRebuilding = true;
        try
        {
            var e = noise.Find(id)!;
            string name = Lexicon.Get(e.LabelKey);
            string onName = Lexicon.Get("audio.noise_home.on", ("engine", name));
            _noiseOn.Content = onName;
            AutomationProperties.SetName(_noiseOn, onName);
            _noiseOn.IsChecked = noise.IsOn(id);

            _noiseLeverFields.Clear();
            _noiseListen = null;
            _noiseLevers.Children.Clear();
            _noiseAdvancedLevers.Children.Clear();
            foreach (var lever in noise.Levers(id, includeAdvanced: false))
                _noiseLevers.Children.Add(MakeLeverField(noise, lever));

            bool hasAdvanced = e.Side == DenoiseSide.Pc;
            _noiseAdvanced.Visibility = hasAdvanced ? Visibility.Visible : Visibility.Collapsed;
            bool advanced = hasAdvanced && noise.IsAdvanced(id);
            _noiseAdvanced.IsChecked = advanced;
            if (advanced)
                foreach (var lever in noise.Levers(id, includeAdvanced: true).Where(l => l.Advanced))
                    _noiseAdvancedLevers.Children.Add(lever.Kind == NoiseLeverKind.ListenRemoved
                        ? MakeListenCheck(noise, lever) : MakeLeverField(noise, lever));
            _noiseDelay.Visibility = advanced ? Visibility.Visible : Visibility.Collapsed;
            _noiseDelay.Text = advanced ? noise.DelayText(id) : "";
            AutomationProperties.SetName(_noiseDelay, _noiseDelay.Text);

            // Return to defaults is not offered on a switch-only radio engine (D4).
            _noiseDefaults.Visibility = noise.OffersDefaults(id) ? Visibility.Visible : Visibility.Collapsed;

            string favName = Lexicon.Get("audio.noise_home.favourite", ("engine", name));
            _noiseFavourite.Content = favName;
            AutomationProperties.SetName(_noiseFavourite, favName);
            _noiseFavourite.IsChecked = noise.IsFavourite(id);

            IReadOnlyList<Radios.AudioChainPreset> presets;
            try { presets = noise.PresetsFor(id); } catch { presets = Array.Empty<Radios.AudioChainPreset>(); }
            _noisePresetNames = presets.Select(p => p.Name).ToList();
            _noisePreset.Setup(Lexicon.Get("audio.noise_home.preset"),
                new[] { Lexicon.Get("audio.noise_home.preset_none") }.Concat(_noisePresetNames).ToArray(), 0);

            _captureLength.Visibility = id == "spectral_capture" ? Visibility.Visible : Visibility.Collapsed;
        }
        finally { _noiseRebuilding = false; }
    }

    private CycleFieldControl MakeLeverField(NoiseController noise, NoiseLever lever)
    {
        var steps = noise.LeverSteps(lever);
        var field = MakeCycle(noise.LeverName(lever), steps.Select(s => s.Text).ToArray());
        // A lever is a range with two ends, not a ring: Up is more, an end
        // stays put, Home and End go to the ends.
        field.Wraps = false;
        field.HomeEndJump = true;
        field.SelectedIndex = CurrentStep(noise, lever, steps);
        JJFlexHelp.SetText(field, Lexicon.Get(NoiseController.HelpKey(lever)));
        field.SelectionChanged += (s, i) =>
        {
            if (_polling || _noiseRebuilding || i < 0 || i >= steps.Count) return;
            noise.Set(lever, steps[i].Shown, steps[i].Choice, NoiseSource);
            if (lever.Descriptor?.Name == "gain_method") ShowNoiseEngine(lever.EngineId); // the trained values come and go
        };
        _noiseLeverFields.Add((field, lever, steps));
        return field;
    }

    /// <summary>
    /// Listen to what was removed as the checkbox it was ruled to be
    /// (question 13; repair round 1): two states, not a cycle field. The
    /// controller turns it on and off and says the warning, as the layer's
    /// keys do.
    /// </summary>
    private CheckBox MakeListenCheck(NoiseController noise, NoiseLever lever)
    {
        var box = MakeToggle(noise.LeverName(lever));
        box.IsChecked = noise.NumberOf(lever) == 1;
        JJFlexHelp.SetText(box, Lexicon.Get(NoiseController.HelpKey(lever)));
        box.Checked += (s, e) => { if (!_polling && !_noiseRebuilding) noise.Set(lever, 1, null, NoiseSource); };
        box.Unchecked += (s, e) => { if (!_polling && !_noiseRebuilding) noise.Set(lever, 0, null, NoiseSource); };
        _noiseListen = (box, lever);
        return box;
    }

    private static int CurrentStep(NoiseController noise, NoiseLever lever, IReadOnlyList<(double? Shown, string? Choice, string Text)> steps)
    {
        if (lever.Descriptor is { Kind: EngineSettingKind.Choice })
            return Math.Max(0, steps.ToList().FindIndex(s => s.Choice == noise.ChoiceOf(lever)));
        double? now = noise.NumberOf(lever);
        if (now == null || steps.Count == 0) return 0;
        int best = 0;
        for (int i = 1; i < steps.Count; i++)
            if (Math.Abs(steps[i].Shown!.Value - now.Value) < Math.Abs(steps[best].Shown!.Value - now.Value)) best = i;
        return best;
    }

    private void NoiseOnChanged(bool on)
    {
        if (_polling || _noiseRebuilding || NoiseCtl is not { } noise || CurrentNoiseEngine is not string id) return;
        if (CurrentSideFamily is DenoiseFamily family && FindMainWindow()?.FieldsPanel.AudioPipeline is { } p)
        {
            var slot = family == DenoiseFamily.Spectral ? p.SpectralSlot : p.NeuralSlot;
            // The slot's own switch. With no explicit choice made here, the
            // first time in a mode group decides the engine (its starting point).
            if (!on || slot.ChosenEngineId == id) noise.SetSlotOn(family, on, NoiseSource);
            else noise.SetOn(id, on, NoiseSource);
            ShowNoiseSide(selectEngine: noise.SlotEngine(family));
            return;
        }
        noise.SetOn(id, on, NoiseSource);
    }

    private void NoiseAdvancedChanged(bool on)
    {
        if (_polling || _noiseRebuilding || NoiseCtl is not { } noise || CurrentNoiseEngine is not string id) return;
        noise.SetAdvanced(id, on);
        ShowNoiseEngine(id);
    }

    /// <summary>Refresh every noise field's value from the controller, silently (the poll, and after an action).</summary>
    private CheckBox _rxEqOn = null!;
    private Button _rxEqEdit = null!;
    private TextBlock _rxEqSummary = null!;

    /// <summary>The receive equaliser's rows from the controller (Sprint 49 Track I).</summary>
    private void RefreshReceiveEqualizer()
    {
        if (NoiseCtl is not { } noise || _rxEqOn == null) return;
        bool wasPolling = _polling;
        _polling = true;
        try
        {
            _rxEqOn.IsChecked = noise.EqualizerOn(DenoiseDirection.Receive);
            string summary = noise.EqualizerSummary(DenoiseDirection.Receive);
            if (_rxEqSummary.Text != summary)
            {
                _rxEqSummary.Text = summary;
                AutomationProperties.SetName(_rxEqSummary, summary);
            }
        }
        finally { _polling = wasPolling; }
    }

    private void RefreshNoiseValues()
    {
        RefreshReceiveEqualizer();
        if (NoiseCtl is not { } noise || _noiseFieldsFor == null) return;
        bool wasPolling = _polling;
        _polling = true;
        try
        {
            _noiseOn.IsChecked = noise.IsOn(_noiseFieldsFor);
            _noiseFavourite.IsChecked = noise.IsFavourite(_noiseFieldsFor);
            foreach (var (field, lever, steps) in _noiseLeverFields)
            {
                field.SuppressEvents = true;
                try { field.SelectedIndex = CurrentStep(noise, lever, steps); }
                finally { field.SuppressEvents = false; }
            }
            if (_noiseListen is { } listen) listen.Box.IsChecked = noise.NumberOf(listen.Lever) == 1;
            if (FindMainWindow()?.CurrentAudioConfig is { } cfg) _captureLength.Value = Math.Clamp(cfg.SpectralSubSampleDuration, 1, 5);
        }
        finally { _polling = wasPolling; }
    }

    /// <summary>
    /// The poll's part (#1148): the fields follow the controller, whatever road
    /// changed it. On a computer side the engine shown follows the slot (a
    /// choice still settling is the slot's), and the shown engine's lever set
    /// follows its settings; a rebuild that would take away the lever the
    /// operator is standing on waits for them to leave it
    /// (<see cref="HomeNoiseFieldsSync"/>, the receive twin of Track H2's
    /// <c>PollTransmitNoise</c>). Then the values.
    /// </summary>
    private void PollNoise()
    {
        if (NoiseCtl is not { } noise) return;
        if (_noiseFieldsFor == null) { ShowNoiseSide(selectEngine: null); return; }
        if (noise.CardReason != _noiseEnginesNamedFor) NameNoiseEngines(noise, _noiseEngine.SelectedIndex);
        var side = CurrentSideFamily;
        string slotEngine = side is DenoiseFamily family ? noise.SlotEngine(family) : "";
        bool standingInLevers = _noiseLevers.IsKeyboardFocusWithin || _noiseAdvancedLevers.IsKeyboardFocusWithin;
        switch (HomeNoiseFieldsSync.Decide(side, _noiseFieldsFor, slotEngine, _noiseEngines.Select(e => e.Id),
            _noiseLeverFields.Where(f => f.Lever.Kind != NoiseLeverKind.ListenRemoved).Select(f => f.Lever.Key),
            HomeNoiseFieldsSync.WantedLevers(noise, _noiseFieldsFor), standingInLevers))
        {
            case HomeNoiseFieldsSync.Action.ShowSlotEngine: ShowNoiseSide(selectEngine: slotEngine); return;
            case HomeNoiseFieldsSync.Action.RebuildEngine: ShowNoiseEngine(_noiseFieldsFor); break;
        }
        RefreshNoiseValues();
    }

    /// <summary>
    /// The menu's "settings on Home" rows and "Advanced settings...": open
    /// the expander at this engine (or at Side for none), with Advanced
    /// revealed when asked, and put focus there.
    /// </summary>
    /// <remarks>
    /// <b>Focus waits for layout (Track E follow-up E3, ruled S11).</b> After
    /// the Audio menu's "Advanced settings..." focus stayed on the frequency
    /// display (the Track S walk). The focus was asked for at Normal priority,
    /// before the expander had laid out the fields this call had just built:
    /// a new field is not yet visible to WPF then, and Focus() on it simply
    /// fails, leaving focus where <see cref="MainWindow.FocusHome"/> put it.
    /// Now the panel is shown if the operator had hidden it (as
    /// <see cref="ToggleCategory"/> does), and focus is asked for at Loaded
    /// priority after a layout pass, with one more try at idle; a focus that
    /// still does not land is traced. Not verifiable without a window: the
    /// live check is the orchestrator's, with jjprobe.
    /// </remarks>
    public void OpenNoise(string? engineId, bool advanced)
    {
        if (Visibility != Visibility.Visible) Visibility = Visibility.Visible;
        DspExpander.IsExpanded = true;
        var noise = NoiseCtl;
        if (noise == null) return;
        if (engineId != null && noise.Find(engineId) is { } e && e.Group == DenoiseGroup.NoiseReduction)
        {
            _noiseRebuilding = true;
            try { _noiseSide.SelectedIndex = e.Side == DenoiseSide.Radio ? 0 : e.Family == DenoiseFamily.Spectral ? 1 : 2; }
            finally { _noiseRebuilding = false; }
            if (advanced && !noise.IsAdvanced(engineId)) noise.SetAdvanced(engineId, true);
            ShowNoiseSide(engineId);
            FocusNoiseWhenLaidOut(() => NoiseOpenTarget(advanced, _noiseAdvancedLevers, _noiseEngine), advanced ? "the first Advanced lever" : "Engine");
            return;
        }
        if (engineId != null)
        {
            // A blanker or notch: those fields stay below, as they were.
            FocusNoiseWhenLaidOut(() => _nbCheck, "Noise Blanker");
            return;
        }
        ShowNoiseSide(selectEngine: null);
        FocusNoiseWhenLaidOut(() => _noiseSide, "Side");
    }

    /// <summary>
    /// Where opening an engine's fields lands: its first Advanced lever when
    /// Advanced was asked for and it has one, otherwise the Engine field.
    /// </summary>
    internal static UIElement NoiseOpenTarget(bool advanced, Panel advancedLevers, UIElement engine) =>
        advanced && advancedLevers.Children.Count > 0 ? advancedLevers.Children[0] : engine;

    /// <summary>
    /// Focus a noise field once the panel has laid it out (E3): at Loaded
    /// priority after a layout pass, then once more at idle, through
    /// <see cref="DeferredNoiseFocus"/>, which drops the request the moment it
    /// is no longer the operator's (repair round 1): a later request, focus
    /// moved, another engine shown, or the panel hidden, collapsed or unloaded.
    /// </summary>
    private void FocusNoiseWhenLaidOut(Func<UIElement?> target, string what) =>
        NoiseFocus.Request(() => target() is { } element ? (Func<bool>)element.Focus : null, what);

    private DeferredNoiseFocus? _noiseFocus;

    /// <summary>
    /// Every keyboard focus change in the app, to the noise focus request (repair
    /// round 2): a class handler, so a move anywhere counts, including one that
    /// later comes back. Handled events too, because a control that marks its
    /// focus event handled has still taken focus. LostKeyboardFocus with no new
    /// element is the app losing focus to another window.
    /// </summary>
    private static void WatchKeyboardFocus(Action<object?> changed)
    {
        EventManager.RegisterClassHandler(typeof(UIElement), System.Windows.Input.Keyboard.GotKeyboardFocusEvent,
            new System.Windows.Input.KeyboardFocusChangedEventHandler((s, e) => changed(e.NewFocus)), true);
        EventManager.RegisterClassHandler(typeof(UIElement), System.Windows.Input.Keyboard.LostKeyboardFocusEvent,
            new System.Windows.Input.KeyboardFocusChangedEventHandler((s, e) => { if (e.NewFocus == null) changed(null); }), true);
    }

    /// <summary>The panel's one focus request, wired to the dispatcher, WPF's keyboard focus and the panel's state. Hiding, collapsing or unloading the panel cancels it.</summary>
    private DeferredNoiseFocus NoiseFocus
    {
        get
        {
            if (_noiseFocus != null) return _noiseFocus;
            _noiseFocus = new DeferredNoiseFocus(
                afterLayout: act => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => { UpdateLayout(); act(); }),
                whenIdle: act => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, act),
                focused: () => System.Windows.Input.Keyboard.FocusedElement,
                shownEngine: () => _noiseFieldsFor,
                ready: () => IsVisible && DspExpander.IsExpanded && PresentationSource.FromVisual(this) != null,
                trace: line => JJTrace.Tracing.TraceLine(line, System.Diagnostics.TraceLevel.Info),
                watchFocus: WatchKeyboardFocus);
            IsVisibleChanged += (s, e) => { if (e.NewValue is false) _noiseFocus.Cancel(); };
            Unloaded += (s, e) => _noiseFocus.Cancel();
            return _noiseFocus;
        }
    }

    private readonly List<(CycleFieldControl Field, NoiseLever Lever, IReadOnlyList<(double? Shown, string? Choice, string Text)> Steps)> _radioExtraFields = new();
    private CheckBox? _standardNotchCheck;

    /// <summary>
    /// The rows beside the radio's blankers and notches that this build newly
    /// exposes: the Standard Auto-Notch switch and level, and the Legacy
    /// Auto-Notch and Audio Peak Filter levels. Through the controller, so
    /// they gate, step and speak as the layer's keys do.
    /// </summary>
    private void BuildRadioNoiseExtras()
    {
        if (NoiseCtl is not { } noise) return;
        _radioNoiseExtras.Children.Clear();
        _apfLevelHolder.Children.Clear();
        _radioExtraFields.Clear();
        string anfName = Lexicon.Get("audio.denoise.radio_anf");
        _standardNotchCheck = MakeToggle(anfName);
        _standardNotchCheck.IsChecked = noise.IsOn("radio_anf");
        _standardNotchCheck.Checked += (s, e) => { if (!_polling) NoiseCtl?.SetOn("radio_anf", true, NoiseSource); };
        _standardNotchCheck.Unchecked += (s, e) => { if (!_polling) NoiseCtl?.SetOn("radio_anf", false, NoiseSource); };
        _radioNoiseExtras.Children.Add(_standardNotchCheck);
        foreach (var (id, holder) in new[] { ("radio_anf", _radioNoiseExtras), ("radio_anfl", _radioNoiseExtras), ("radio_apf", _apfLevelHolder) })
        {
            var lever = noise.Levers(id, false).FirstOrDefault();
            if (lever == null) continue;
            var steps = noise.LeverSteps(lever);
            string label = Lexicon.Get("audio.noise_home.engine_level", ("engine", noise.NameOf(id)));
            var field = MakeCycle(label, steps.Select(x => x.Text).ToArray());
            field.Wraps = false;
            field.HomeEndJump = true;
            field.SelectedIndex = CurrentStep(noise, lever, steps);
            field.SelectionChanged += (s, i) =>
            {
                if (_polling || i < 0 || i >= steps.Count) return;
                NoiseCtl?.Set(lever, steps[i].Shown, steps[i].Choice, NoiseSource);
            };
            _radioExtraFields.Add((field, lever, steps));
            holder.Children.Add(field);
        }
    }

    /// <summary>
    /// Home's Audio Peak Filter checkbox (repair round 1, B8): the controller
    /// decides and speaks, refusing outside CW, and the box then shows what
    /// the radio holds, so it never sits ticked over a refused write.
    /// </summary>
    private void SetApfThroughController(bool on)
    {
        if (_polling || NoiseCtl is not { } noise) return;
        noise.SetOn("radio_apf", on, NoiseSource);
        bool wasPolling = _polling;
        _polling = true;
        try { _apfCheck.IsChecked = noise.IsOn("radio_apf"); }
        finally { _polling = wasPolling; }
    }

    private void PollRadioNoiseExtras()
    {
        if (NoiseCtl is not { } noise) return;
        if (_standardNotchCheck != null) _standardNotchCheck.IsChecked = noise.IsOn("radio_anf");
        foreach (var (field, lever, steps) in _radioExtraFields)
        {
            field.SuppressEvents = true;
            try { field.SelectedIndex = CurrentStep(noise, lever, steps); }
            finally { field.SuppressEvents = false; }
        }
    }

    /// <summary>Listen to what was removed is never left on: leaving the expander clears it.</summary>
    private void OnDspExpanderCollapsed()
    {
        NoiseCtl?.ClearListening();
        _noiseFocus?.Cancel();
    }
}
