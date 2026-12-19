using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using JJFlexWpf.Controls;
using Radios;

namespace JJFlexWpf.Dialogs;

/// <summary>
/// Check your audio: the reference audio section — a known recording sent in
/// place of the microphone, and the recorder that makes one (Sprint 33 Track
/// I; moved from the Audio Workshop's Hear Yourself page in #835).
/// </summary>
/// <remarks>
/// <para>
/// WHY IT SITS BETWEEN THE TEST TONE AND THE AUDIO CHECK. The test tone above
/// answers "is the path alive and calibrated". The Audio Check below answers
/// "how do I sound". This answers the question in between, which nothing has
/// answered until now: "did that change help?" A tone cannot tell you, because
/// nothing in a sine responds to a compressor. A person talking cannot tell
/// you either, because they say it differently every time — and two
/// measurements of two different signals are not a comparison. A known
/// recording is the only stimulus that makes the answer an observation instead
/// of an impression.
/// </para>
/// <para>
/// It follows the test tone's ARM model exactly, and that is a safety decision
/// as much as a consistency one: arming does not transmit. The operator keys
/// the radio themselves, and the recording rides that transmission the way the
/// tone does. Nothing here ever puts a signal on the air on its own.
/// </para>
/// <para>
/// The recorder in this section goes through <see cref="RecordingNarrator"/>,
/// which is the only thing in the application that can open a microphone for
/// recording, and which always says so. This section never touches
/// <c>MicRecorder</c> itself.
/// </para>
/// </remarks>
public partial class CheckYourAudioDialog
{
    #region Reference Audio Section (Sprint 33 Track I)

    private ComboBox? _refPickControl;
    private CheckBox? _refArmCheck;
    private Button? _refRecordButton;
    private Button? _refFolderButton;
    private TextBlock? _refInfo;

    /// <summary>The choices behind <see cref="_refPickControl"/>, in order.</summary>
    private readonly List<string> _refPaths = new();
    private readonly Dictionary<string, (DateTime Stamp, int Rate, TxAudioFile.Loaded File)> _refPrepared = new();

    /// <summary>The file currently handed to the rig's player, or empty.</summary>
    private string _refLoadedPath = "";

    /// <summary>True while the last armed pass has not yet been reported as finished.</summary>
    private bool _refPassRunning;

    private void BuildReferenceAudioSection()
    {
        _sections.OpenRadio(CheckContent, "Reference Audio");

        _refPickControl = new ComboBox
        {
            ItemsSource = new[] { "(none available)" }, SelectedIndex = 0,
            Margin = new Thickness(2), MinWidth = 280
        };
        AutomationProperties.SetName(_refPickControl, "Reference recording");
        _refPickControl.SelectionChanged += (s, e) =>
        {
            if (_polling) return;
            ReferenceSelectionChanged();
        };
        JJFlexHelp.SetText(_refPickControl,
            "Which known recording gets sent instead of your microphone. The "
            + "one that ships with JJ Flexible is the same audio on every "
            + "station, so a measurement here means the same thing as a "
            + "measurement there. A take you record yourself is the honest "
            + "reference for YOUR station — your microphone, your room, your "
            + "voice — and is the one to use when you want to know whether "
            + "your audio is better than it was last month.");
        _sections.Add(CheckContent, _refPickControl);

        _refArmCheck = MakeToggle("Send the reference instead of my microphone");
        _refArmCheck.Checked += (s, e) => ReferenceArmChanged(true);
        _refArmCheck.Unchecked += (s, e) => ReferenceArmChanged(false);
        JJFlexHelp.SetText(_refArmCheck,
            "Arms the recording. It does not transmit anything by itself — "
            + "you key the radio as usual and the recording goes out in place "
            + "of your microphone, through exactly the same processing your "
            + "voice goes through. It starts from the beginning each time you "
            // DRAFT PROSE (#864, round four): the transmission ends with the
            // reference (Noel, 2026-11-04), and silence is sent until the radio
            // is receiving (2026-11-05); the microphone is not handed back.
            + "key. When it finishes, the transmission ends, and silence goes "
            + "out until the radio is receiving, never your microphone. If "
            + "your own push to talk is still held, you are asked to let go.");
        _sections.Add(CheckContent, _refArmCheck);

        _refRecordButton = new Button
        {
            Content = "Record a reference take",
            Padding = new Thickness(8, 4, 8, 4),
            MinWidth = 200,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(2)
        };
        AutomationProperties.SetName(_refRecordButton, "Record a reference take");
        _refRecordButton.Click += (s, e) => ReferenceRecordClicked();
        JJFlexHelp.SetText(_refRecordButton,
            "Records your microphone to a file you can send down the transmit "
            + "path afterwards. Nothing is transmitted while you record. It "
            + "says when it starts and when it stops, and the file is kept on "
            + "this computer — never on the radio. Read the shipped script and "
            + "say the same words if you want your take to compare with "
            + "everyone else's.");
        _sections.Add(CheckContent, _refRecordButton);

        _refFolderButton = new Button
        {
            Content = "Open recordings folder",
            Padding = new Thickness(8, 4, 8, 4),
            MinWidth = 200,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(2)
        };
        AutomationProperties.SetName(_refFolderButton, "Open recordings folder");
        _refFolderButton.Click += (s, e) =>
        {
            if (!RecordingStore.OpenFolder())
                ScreenReaderOutput.Speak(Lexicon.Get("audio.reference.folder_open_failed"),
                    VerbosityLevel.Critical, interrupt: true);
        };
        JJFlexHelp.SetText(_refFolderButton,
            "Opens the folder your recordings live in, so you can play, "
            + "rename, share or delete them with the tools you already use. "
            + "A WAV file you drop in there yourself shows up in the list "
            + "above with no importing.");
        _sections.Add(CheckContent, _refFolderButton);

        _refInfo = new TextBlock
        {
            Text = "",
            Margin = new Thickness(2, 2, 2, 4),
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap
        };
        AutomationProperties.SetName(_refInfo, "Reference audio status");
        AutomationProperties.SetLiveSetting(_refInfo, AutomationLiveSetting.Polite);
        _sections.Add(CheckContent, _refInfo);

        RecordingNarrator.StateChanged += OnRecordingStateChanged;
        RecordingNarrator.RecordingSaved += OnRecordingSaved;

        RefreshReferenceList(selectPath: null);
    }

    /// <summary>
    /// Rebuild the picker from what is actually on disk: the shipped
    /// reference, then the operator's own takes, newest first.
    /// </summary>
    private void RefreshReferenceList(string? selectPath)
    {
        if (_refPickControl == null) return;

        _refPaths.Clear();
        var labels = new List<string>();

        if (ReferenceVoice.IsInstalled)
        {
            _refPaths.Add(ReferenceVoice.FilePath);
            labels.Add("JJ Flexible reference voice (shipped)" + ReferenceListDetails(ReferenceVoice.FilePath));
        }

        foreach (var rec in RecordingStore.Enumerate())
        {
            _refPaths.Add(rec.Path);
            labels.Add(rec.Describe() + ReferenceListDetails(rec.Path, includeLength: false));
        }

        if (labels.Count == 0)
        {
            labels.Add("(none available)");
            _refLoadedPath = "";
        }

        int want = 0;
        if (!string.IsNullOrEmpty(selectPath))
        {
            int found = _refPaths.IndexOf(selectPath!);
            if (found >= 0) want = found;
        }
        else if (!string.IsNullOrEmpty(_refLoadedPath))
        {
            int found = _refPaths.IndexOf(_refLoadedPath);
            if (found >= 0) want = found;
        }

        _polling = true;
        try
        {
            _refPickControl.ItemsSource = labels;
            _refPickControl.SelectedIndex = want;
        }
        finally { _polling = false; }

        UpdateReferenceStatus();
    }

    private string ReferenceListDetails(string path, bool includeLength = true)
    {
        if (!TryPrepareReference(path, out var loaded, out _)) return ", unavailable";
        string details = includeLength ? ", " + RecordingStore.DescribeLength(loaded!.Seconds) : "";
        if (loaded!.PeakDb > JJPortaudio.MicProbe.SilenceDb)
            details += ", peak " + loaded.PeakDb.ToString("F1") + " dBFS";
        if (loaded.IntegratedLufs > JJPortaudio.LufsMeter.Floor)
            details += ", loudness " + loaded.IntegratedLufs.ToString("F1") + " LUFS";
        return details;
    }

    private bool TryPrepareReference(string path, out TxAudioFile.Loaded? loaded, out string trouble)
    {
        loaded = null;
        trouble = "";
        DateTime stamp = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : default;
        int rate = (int)FlexBase.OpusTxSampleRateSetting;
        if (_refPrepared.TryGetValue(path, out var cached) && cached.Stamp == stamp && cached.Rate == rate)
        {
            loaded = cached.File;
            return true;
        }
        _refPrepared.Remove(path);
        if (!TxAudioFile.TryLoad(path, rate, out loaded, out trouble)) return false;
        _refPrepared[path] = (stamp, rate, loaded!);
        return true;
    }

    /// <summary>The file the picker currently names, or empty.</summary>
    private string SelectedReferencePath()
    {
        int idx = _refPickControl?.SelectedIndex ?? -1;
        return (idx >= 0 && idx < _refPaths.Count) ? _refPaths[idx] : "";
    }

    private void ReferenceSelectionChanged()
    {
        // Changing the recording under an armed pass would swap what is going
        // out mid-transmission, which is exactly the sort of surprise this
        // section exists to remove.
        if (_rig?.TxFilePlaying == true || _refArmCheck?.IsChecked == true)
            DisarmReference(speak: true);

        _refLoadedPath = "";
        UpdateReferenceStatus();
    }

    /// <summary>
    /// Decode the selected file into the rig's player. Returns false with a
    /// spoken reason.
    /// </summary>
    private bool LoadSelectedReference()
    {
        var rig = _rig;
        if (rig == null)
        {
            ScreenReaderOutput.Speak(Lexicon.Get("audio.no_radio_connected"), VerbosityLevel.Critical, interrupt: true);
            return false;
        }

        string path = SelectedReferencePath();
        if (string.IsNullOrEmpty(path))
        {
            ScreenReaderOutput.Speak(
                Lexicon.Get("audio.reference.nothing_to_send"),
                VerbosityLevel.Critical, interrupt: true);
            return false;
        }

        if (string.Equals(path, _refLoadedPath, StringComparison.OrdinalIgnoreCase)
            && rig.TxFilePlayer.HasContent)
            return true;

        if (!TryPrepareReference(path, out TxAudioFile.Loaded? loaded, out string trouble))
        {
            EarconPlayer.Warning2Beep();
            ScreenReaderOutput.Speak(
                Lexicon.Get("audio.reference.load_failed", ("reason", trouble)),
                VerbosityLevel.Critical, interrupt: true);
            return false;
        }

        rig.TxFilePlayer.Load(loaded!.Mono, loaded.SampleRate, loaded.Name);
        _refLoadedPath = path;
        _refLastDescription = loaded!.Describe();
        return true;
    }

    private string _refLastDescription = "";

    private void ReferenceArmChanged(bool armed)
    {
        if (_polling) return;

        if (!armed)
        {
            DisarmReference(speak: true);
            return;
        }

        var rig = _rig;
        if (rig == null)
        {
            SetReferenceArmSilently(false);
            ScreenReaderOutput.Speak(Lexicon.Get("audio.no_radio_connected"), VerbosityLevel.Critical, interrupt: true);
            return;
        }

        // The reference would replace the microphone under a plain carrier (#860).
        if (TuneDoors.Up(rig))
        {
            SetReferenceArmSilently(false);
            TuneDoors.RefuseSend();
            return;
        }

        if (rig.TxToneEngaged)
        {
            SetReferenceArmSilently(false);
            EarconPlayer.Warning2Beep();
            ScreenReaderOutput.Speak(
                Lexicon.Get("audio.reference.not_armed",
                    ("reason", Lexicon.Get("audio.reference.tone_already_armed"))),
                VerbosityLevel.Critical, interrupt: true);
            return;
        }

        // A send or Play from computer has the same transmit player: arming now
        // would load the reference over the recording going out (round three).
        if (rig.TxFilePlaying && !rig.TxReferenceArmed)
        {
            SetReferenceArmSilently(false);
            EarconPlayer.Warning2Beep();
            // DRAFT PROSE (#864, round three): awaiting Noel.
            ScreenReaderOutput.Speak(
                Lexicon.Get("audio.reference.not_armed",
                    ("reason", Lexicon.Get("audio.check.send_already_playing"))),
                Radios.Speech.SpeechIntent.Interrupt, VerbosityLevel.Critical,
                subject: Radios.Speech.SpeechSubject.ReferenceAudio);
            return;
        }

        // The last pass ended and the radio has not yet said it is receiving:
        // the player is holding silence for it, and arming would load over it
        // (round four).
        if (rig.TxReferenceEndSilenceHeld)
        {
            SetReferenceArmSilently(false);
            EarconPlayer.Warning2Beep();
            // DRAFT PROSE (#864, round four): awaiting Noel.
            ScreenReaderOutput.Speak(
                Lexicon.Get("audio.reference.not_armed",
                    ("reason", Lexicon.Get("audio.check.reference_end_silence_held"))),
                Radios.Speech.SpeechIntent.Interrupt, VerbosityLevel.Critical,
                subject: Radios.Speech.SpeechSubject.ReferenceAudio);
            return;
        }

        // The reference rides the PC-audio transmit path, exactly as the test
        // tone does, so it needs the identical preconditions — and goes through
        // the identical helper (#458) rather than growing a second opinion
        // about them. Whatever that helper learns to clear, both arms inherit.
        WithInjectionPath(rig,
            whenReady: pathNote => ArmReferenceNow(rig, pathNote),
            whenRefused: reason =>
            {
                SetReferenceArmSilently(false);
                EarconPlayer.Warning2Beep();
                ScreenReaderOutput.Speak(
                    Lexicon.Get("audio.reference.not_armed", ("reason", reason)),
                    VerbosityLevel.Critical, interrupt: true);
            });
    }

    /// <summary>
    /// Arm the reference for real: the path is clear and the radio has said so.
    /// </summary>
    private async void ArmReferenceNow(FlexBase rig, string pathNote)
    {
        // Same guard as the tone's: clearing the path can take up to a second,
        // and an arm nobody still wants must not go through.
        if (!StillWantsToArm(rig, _refArmCheck))
        {
            RestoreInjectionPath(rig, out _);
            return;
        }

        if (!LoadSelectedReference())
        {
            SetReferenceArmSilently(false);
            // Nothing is going out, so anything the path helper changed to get
            // here has to go back.
            RestoreInjectionPath(rig, out _);
            return;
        }

        bool voxWasOn = rig.CurrentVoxSettingIfOn() == FlexBase.VoxSetting.SimpleVox;
        // The wait for the radio's VOX-off reply is an arm in flight: a ticked
        // box with nothing engaged yet. Without the pending flag the status
        // poll reads it as out of step, unticks it, and the arm then cancels
        // itself silently (bench 2026-10-24).
        bool started;
        _injectionArmPending = true;
        try { started = await rig.TxReferenceStartAsync(); }
        finally { _injectionArmPending = false; }
        if (!started)
        {
            SetReferenceArmSilently(false);
            RestoreInjectionPath(rig, out _);
            // A tune that came up while the path was cleared is why, not VOX.
            if (TuneDoors.Up(rig)) TuneDoors.RefuseSend();
            else ScreenReaderOutput.Speak("VOX disabled when reference is enabled.",
                VerbosityLevel.Critical, interrupt: true);
            return;
        }
        if (!StillWantsToArm(rig, _refArmCheck))
        {
            rig.TxFileStop();
            RestoreInjectionPath(rig, out _);
            return;
        }
        _refPassRunning = true;
        // Held while armed, so a hardware push to talk pressed under the
        // app's own key still reads as hardware when the pass ends (round
        // four; FlexLib's own source goes stale under our key). Let go when
        // the silence after the pass ends, or on any disarm.
        ReleaseReferencePttWatch();
        _refPttWatch = rig.WatchPttSource();

        // #128 sweep audit (2026-08-21): arm answers back, mirroring the test
        // tone checkbox one tab over — the two arms are siblings on the same
        // transmit path and must sound alike. Only the success path tones;
        // every declined path above reverts the checkbox and warns instead.
        EarconPlayer.FeatureOnTone();
        string line = Lexicon.Get("audio.reference.armed");
        if (voxWasOn) line += " VOX disabled when reference is enabled.";
        ScreenReaderOutput.Speak(line, VerbosityLevel.Critical, interrupt: true);
        UpdateReferenceStatus();
    }

    /// <summary>
    /// Release the reference and restore the microphone. Runs on operator
    /// unarm, on a pass stopped before its end, and on radio teardown (pass
    /// the departing rig for that case, where _rig is null). A closing window
    /// and a switch to another radio come here too, unless the reference is
    /// past its end and holding silence: that goes to the radio's own receive
    /// wait instead (round five, 7b, <see cref="ReleaseReferenceLeavingWindow"/>).
    /// </summary>
    private void DisarmReference(bool speak, FlexBase? rig = null)
    {
        FlexBase? live = rig ?? _rig;
        // Also ends the silence after a finished pass, if it is still held:
        // a disarm, a closing window and a departing radio never leave it on.
        live?.TxFileStop();
        _refPassRunning = false;
        _refSilenceToken++;
        ReleaseReferencePttWatch();
        SetReferenceArmSilently(false);
        // #458: put the transmit input back if arming moved it, on every exit
        // path — same rule, same helper, as the test tone's release.
        RestoreInjectionPath(live, out string pathNote);
        // #128: tone only on the spoken (operator-visible) path — the silent
        // callers are the recording finishing on its own, dialog close, and
        // radio teardown, none of which is the operator toggling (#58 rule).
        if (speak)
        {
            EarconPlayer.FeatureOffTone();
            string line = Lexicon.Get("audio.reference.disarmed");
            if (!string.IsNullOrEmpty(pathNote)) line += " " + pathNote;
            ScreenReaderOutput.Speak(line, VerbosityLevel.Critical, interrupt: true);
        }
        UpdateReferenceStatus();
    }

    /// <summary>Set the arm checkbox without firing its handlers.</summary>
    private void SetReferenceArmSilently(bool value)
    {
        if (_refArmCheck == null) return;
        _polling = true;
        try { _refArmCheck.IsChecked = value; }
        finally { _polling = false; }
    }

    private void ReferenceRecordClicked()
    {
        // Arming and recording at once would have the operator transmitting a
        // recording while making another one. Nothing breaks, but nobody means
        // to do it.
        if (!RecordingNarrator.IsRunning && _refArmCheck?.IsChecked == true)
            DisarmReference(speak: false);

        RecordingNarrator.Toggle(Lexicon.Get("audio.reference.recording_purpose"));
    }

    /// <summary>
    /// Follow the recorder's state so the button says what pressing it will
    /// do. The narrator has already spoken; this only relabels.
    /// </summary>
    private void OnRecordingStateChanged()
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_refRecordButton == null) return;
            bool running = RecordingNarrator.IsRunning;
            string label = running ? "Stop recording" : "Record a reference take";
            _refRecordButton.Content = label;
            AutomationProperties.SetName(_refRecordButton, label);
            UpdateReferenceStatus();
        }));
    }

    /// <summary>
    /// A take just landed. Put it in the list and select it, so the obvious
    /// next thing — sending it — is one arm away.
    /// </summary>
    private void OnRecordingSaved(string path)
    {
        // An audition take is not a reference take until it is kept (#262); its
        // path is not in the list, and refreshing to it would move the pick.
        if (InAuditionFolder(path)) return;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            RefreshReferenceList(selectPath: path);
        }));
    }

    /// <summary>
    /// If the pass on <paramref name="rig"/> has played to its end and the
    /// window has not said so yet: say so, stand down, and end the transmission
    /// it rode. True when it did. The poll's end, and since round five repair
    /// (7h-2) a radio switch's too, so a switch inside a pass's last half
    /// second still lets go of the departing radio's key.
    /// </summary>
    private bool FinishPassIfItEnded(FlexBase rig)
    {
        if (!_refPassRunning || rig.TxFilePlaying || !rig.TxFilePlayer.ReachedEnd) return false;
        // Played to the end. Say so and stand down — leaving the box armed
        // after the recording has run out would promise a second pass that
        // would happen, silently, at the next key-down. The player is
        // already sending silence, and the microphone and the transmit
        // input (#458) come back only once the radio receives (round four,
        // ReferenceEnd.cs). The transmission it rode ends (Noel,
        // 2026-11-04): a check stops as Stop stops it, a key the app holds
        // is let go; a hardware line is asked to let go.
        var holder = ReferenceHolderNow(rig);
        FinishReferencePass(rig, holder, hardwareLine: rig.PttSourceIsHardware);
        if (holder is ReferenceEndHolder.Check or ReferenceEndHolder.App)
            EndTransmissionAfterReferenceTail(rig, holder);
        return true;
    }

    /// <summary>
    /// Reference housekeeping, run from the meter tick on every tab: notice
    /// when a pass has played out so the operator hears that it finished
    /// rather than wondering, and keep the arm box honest against the engine.
    /// </summary>
    private void SyncReferenceUi()
    {
        var rig = _rig;
        if (rig == null || _refArmCheck == null) return;
        // Same reason as the tone's sync: an arm waiting on the radio is a
        // ticked box with nothing running yet, and correcting it here would
        // cancel the arm the operator just asked for (#458).
        if (InjectionArmPending) return;

        bool engaged = rig.TxFilePlaying;
        bool armed = _refArmCheck.IsChecked == true;

        if (FinishPassIfItEnded(rig)) return;

        if (_refPassRunning && !engaged)
        {
            DisarmReference(speak: false);
            return;
        }

        if (armed != engaged && !_refPassRunning)
        {
            SetReferenceArmSilently(engaged);
            UpdateReferenceStatus();
        }
    }

    /// <summary>
    /// The status line: what is selected, whether it is armed, and anything
    /// standing between it and the transmitter.
    /// </summary>
    private void UpdateReferenceStatus()
    {
        if (_refInfo == null) return;

        if (RecordingNarrator.IsRunning)
        {
            _refInfo.Text = "Recording now — "
                + RecordingStore.DescribeLength(RecordingNarrator.ElapsedSeconds)
                + " so far. Nothing is being transmitted.";
            return;
        }

        string path = SelectedReferencePath();
        if (string.IsNullOrEmpty(path))
        {
            _refInfo.Text = "No reference recording yet. Record a take, or drop a WAV "
                + "file into the recordings folder.";
            return;
        }

        var line = new System.Text.StringBuilder();
        line.Append(Path.GetFileNameWithoutExtension(path));
        if (!string.IsNullOrEmpty(_refLastDescription)
            && string.Equals(path, _refLoadedPath, StringComparison.OrdinalIgnoreCase))
        {
            line.Append(" — ").Append(_refLastDescription);
        }

        var rig = _rig;
        if (rig != null)
        {
            if (rig.TxFilePlaying)
            {
                line.Append(". Sending now.");
            }
            else
            {
                string trouble = rig.TxTonePathTrouble;
                line.Append(string.IsNullOrEmpty(trouble)
                    ? ". Ready to arm."
                    : ". " + trouble);
            }
        }

        _refInfo.Text = line.ToString();
    }

    /// <summary>
    /// Let go of the narrator's events. Called from the dialog's teardown, so
    /// a closed workshop cannot keep relabelling a button that is gone.
    /// </summary>
    private void DetachReferenceAudio()
    {
        RecordingNarrator.StateChanged -= OnRecordingStateChanged;
        RecordingNarrator.RecordingSaved -= OnRecordingSaved;
    }

    #endregion
}
