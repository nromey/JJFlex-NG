#nullable enable
using System;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// #571 and #800: the parts that cannot be driven from this assembly —
    /// the controller's doors, the voice-message door, the kill switch's
    /// gate, the rig's VOX write — pinned from source, stated as pins. The
    /// behaviour behind each pin is driven in <c>ReflectedCutHoldTests</c>
    /// (the hold) and <c>JJFlexWpf.Tests.LockSafetyHoldTests</c> (the real
    /// controller and MainWindow edges).
    /// </summary>
    public sealed class LockSafetySourcePinTests
    {
        [Fact]
        public void Every_door_the_ruling_names_consults_the_hold_and_the_tune_carrier_does_not()
        {
            // Noel, 2026-10-21 21:16: nothing re-keys in the window — the lock
            // key, push to talk, the system-wide keys, the Transmit button,
            // VOX; the voice message keys and the transmit checks by the
            // 2026-10-22 reading. The tune carrier is NOT held (05:42: "you
            // should be able to tune right away to rectify the problem").
            string ctl = ReadSource("JJFlexWpf/PttSafetyController.cs");

            // Inside the controller: ToggleLock (Home's Shift+Space through
            // LockKeyDown, the system-wide lock, the Transmit button through
            // ToggleTransmit, the Audio Check's start) and PttDown (Home's
            // Ctrl+Space, the dialog door, the system-wide push to talk). Both
            // only from Idle: an unlock is never refused.
            Assert.Contains("if (State == PttState.Idle && RefuseIfHeldAfterCut(\"the lock key\")) return;", SourceMember.CSharp(ctl, "public void ToggleLock()"));
            Assert.Contains("if (State == PttState.Idle && RefuseIfHeldAfterCut(\"push to talk\")) return;", SourceMember.CSharp(ctl, "public void PttDown()"));

            // The Audio Check's start reaches that same body through its own door,
            // so the hold still answers it (a rig at 0 watts does not: #859).
            Assert.Contains("try { ToggleLock(); }", SourceMember.CSharp(ctl, "public void KeyForCheck()"));

            // Outside it: the voice message keys, before the recording is even looked for.
            string voice = ReadSource("JJFlexWpf/VoiceMessageSender.cs");
            Assert.Contains("ptt.RefuseIfHeldAfterCut(\"a message key\")", voice);
            Assert.True(voice.IndexOf("RefuseIfHeldAfterCut", StringComparison.Ordinal)
                        < voice.IndexOf("RecordingStore.PathForName", StringComparison.Ordinal),
                "the hold must be consulted before the voice message is loaded");

            // And the transmit checks, at the one write that puts their RF on the air.
            string ks = ReadSource("Radios/TransmitKillSwitch.cs");
            // The two-argument overload only forwards (an expression body), so
            // the hold is pinned in the overload that holds it, and the hand-off
            // is pinned separately: a forwarder that stopped forwarding would
            // otherwise leave this green while reading the wrong member (#1256).
            Assert.Contains("=> RaiseCarrier(rig, carrier, null);", SourceMember.CSharp(ks, "public static bool RaiseCarrier(FlexBase rig, Carrier carrier)"));
            // Repair round 5 of junk box batch 31 (#1307, J3): the three-argument
            // overload now only forwards too, to the one that also carries the Fix
            // tool's rules Yes; the hold is pinned there, and the hand-off here.
            Assert.Contains("=> RaiseCarrier(rig, carrier, admission, rulesYes: null);", SourceMember.CSharp(ks, "public static bool RaiseCarrier(FlexBase rig, Carrier carrier, object admission)"));
            string raise = SourceMember.CSharp(ks, "internal static bool RaiseCarrier(FlexBase rig, Carrier carrier, object admission,");
            Assert.Contains("HeldAfterCut()", raise);
            Assert.True(raise.IndexOf("HeldAfterCut()", StringComparison.Ordinal) < raise.IndexOf("_carrierRaised = true;", StringComparison.Ordinal),
                "the hold must be consulted before the carrier is recorded as raised");
            Assert.Contains("TransmitKillSwitch.TransmitHeld = door =>", ctl);

            // The Transmit button and the system-wide lock reach the hold ONLY
            // through ToggleLock, so this pins that each still goes there and
            // not around it. A bypass writing RigControl.Transmit directly would
            // be invisible to LockSafetyHoldTests on a bare rig (the command
            // queue drops a write made outside its loop), which is why it is a
            // pin and not a behaviour test.
            string main = ReadSource("JJFlexWpf/MainWindow.xaml.cs");
            Assert.Contains("_pttController.ToggleLock();", SourceMember.CSharp(main, "private void ToggleTransmit()"));
            Assert.Contains("_pttController.ToggleLock();", SourceMember.CSharp(main, "internal void HandleSystemWideLockToggle()"));
            Assert.Contains("_pttController?.ToggleLock();", SourceMember.CSharp(main, "internal void LockKeyDown(bool isRepeat)"));

            // The tune carrier keys the radio directly and consults nothing: as main has it.
            string tune = SourceMember.CSharp(main, "public void ToggleTuneCarrier()");
            Assert.Contains("RigControl.TxTune = newState;", tune);
            Assert.DoesNotContain("RefuseIfHeldAfterCut", tune);
            Assert.DoesNotContain("CutHold", tune);
        }

        [Fact]
        public void A_transmit_checks_reflected_power_cut_starts_the_same_hold()
        {
            // Astra B1. The watcher hands what it knew to Request through the
            // pending notice; Request raises the hook for the reflected source
            // after RF is off and before the confirm wait; the controller
            // publishes the hook and begins the hold from any thread.
            string ks = ReadSource("Radios/TransmitKillSwitch.cs");
            string watch = SourceMember.CSharp(ks, "private static void WatchReflectedPower()");
            Assert.Contains("_pendingCut = new ReflectedCutNotice(cut, reading, antenna);", watch);
            // Since #1470's repair round 3 the notice is set inside the cut's
            // sentence callback, which Request runs after both offs and the
            // disarm (the antenna it carries takes FlexLib's slice lock), and
            // before Request reads it for the hold.
            Assert.True(watch.IndexOf("_pendingCut = new ReflectedCutNotice", StringComparison.Ordinal)
                        > watch.IndexOf("Request(Source.ReflectedPower,", StringComparison.Ordinal));
            string request = SourceMember.CSharp(ks, "public static void Request(Source source, string spokenOverride = null)");
            Assert.True(request.IndexOf("spokenOverride = build(voxOn);", StringComparison.Ordinal) > 0
                        && request.IndexOf("spokenOverride = build(voxOn);", StringComparison.Ordinal)
                           < request.IndexOf("notice = _pendingCut ??", StringComparison.Ordinal),
                "the cut's callback, which sets the notice, must run before the hold reads it");
            Assert.Contains("if (source == Source.ReflectedPower)", request);
            Assert.Contains("NotifyReflectedCut(notice);", request);
            Assert.True(request.IndexOf("NotifyReflectedCut(notice);", StringComparison.Ordinal)
                        < request.IndexOf("ConfirmDown(rig)", StringComparison.Ordinal),
                "the hold must start before the 1,500 ms confirm wait");
            Assert.True(request.IndexOf("DisarmSources(rig);", StringComparison.Ordinal)
                        < request.IndexOf("NotifyReflectedCut(notice);", StringComparison.Ordinal),
                "RF off first, then the hold");

            string ctl = ReadSource("JJFlexWpf/PttSafetyController.cs");
            Assert.Contains("TransmitKillSwitch.ReflectedCutHappened = BeginCutHoldFromKillSwitch;", SourceMember.CSharp(ctl, "private void PublishHoldGate()"));
            Assert.Contains("BeginCutHold(rig, notice, voxNoteNow: false);", SourceMember.CSharp(ctl, "private void BeginCutHoldFromKillSwitch(ReflectedCutNotice notice)"));
        }

        [Fact]
        public void The_apps_own_snapshot_writes_are_told_to_the_hold_as_the_apps()
        {
            // Astra B2: the three snapshot setters report who wrote them; the
            // app's go to the app-write event, the operator's to the hook as
            // before; the controller feeds the app-write event to AppWrote.
            string flex = ReadSource("Radios/FlexBase.cs");
            Assert.Contains("NoteRadioSettingWritten(\"XmitPower\", value.ToString());", SourceMember.CSharp(flex, "public int XmitPower"));
            Assert.Contains("NoteRadioSettingWritten(\"TunePower\", value.ToString());", SourceMember.CSharp(flex, "public int TunePower"));
            Assert.Contains("NoteRadioSettingWritten(\"TXAntennaName\", value);", SourceMember.CSharp(ReadSource("Radios/FlexBase.Antennas.cs"), "public string TXAntennaName"));
            string multi = ReadSource("Radios/FlexBase.MultiUser.cs");
            string note = SourceMember.CSharp(multi, "internal void NoteRadioSettingWritten(string what, string value)");
            Assert.Contains("if (_appInitiatedSettingDepth > 0)", note);
            Assert.Contains("AppInitiatedRadioSettingWritten?.Invoke(what, value ?? \"\");", note);
            Assert.Contains("NoteOperatorChangedRadioSetting(what);", note);

            string ctl = ReadSource("JJFlexWpf/PttSafetyController.cs");
            Assert.Contains("rig.AppInitiatedRadioSettingWritten += OnAppWroteDuringCutHold;", ctl);
            Assert.Contains("_cutHold.AppWrote(what, value);", ctl);
        }

        [Fact]
        public void The_normal_disconnect_restores_VOX_while_the_rig_is_still_alive()
        {
            // Astra B3. CloseTheRadio: UnwireRadioEvents, THEN Power=False and
            // RigControl.Dispose. UnwireRadioEvents' first act is the
            // controller's teardown release, which abandons the hold with an
            // IMMEDIATE write. RequestShutdown reaches the same method; so does
            // the power-off path through Dispose.
            string globals = ReadSource("globals.vb");
            string close = globals.Substring(globals.IndexOf("Friend Sub CloseTheRadio()", StringComparison.Ordinal));
            close = close.Substring(0, close.IndexOf("End Sub", StringComparison.Ordinal));
            int unwire = close.IndexOf("WpfMainWindow?.UnwireRadioEvents()", StringComparison.Ordinal);
            int dispose = close.IndexOf("RigControl.Dispose()", StringComparison.Ordinal);
            Assert.True(unwire >= 0 && dispose > unwire, "CloseTheRadio must unwire before it disposes the rig");

            string main = ReadSource("JJFlexWpf/MainWindow.xaml.cs");
            string unwireBody = SourceMember.CSharp(main, "public void UnwireRadioEvents()");
            int release = unwireBody.IndexOf("_pttController?.ReleaseRigForTeardown(\"radio events unwired\");", StringComparison.Ordinal);
            int handlers = unwireBody.IndexOf("RigControl.TransmitChange -= TransmitChangeHandler;", StringComparison.Ordinal);
            Assert.True(release >= 0 && release < handlers, "the hold must be released before the radio's handlers come off");
            Assert.Contains("UnwireRadioEvents();", SourceMember.CSharp(main, "public bool RequestShutdown()"));

            string ctl = ReadSource("JJFlexWpf/PttSafetyController.cs");
            Assert.Contains("_cutHold.Abandon(why, Environment.TickCount64, immediate: true);", SourceMember.CSharp(ctl, "public void ReleaseRigForTeardown(string why)"));
            Assert.Contains("ReleaseRigForTeardown(\"the PTT controller is going away\");", SourceMember.CSharp(ctl, "public void Dispose()"));

            // And the immediate write is a direct FlexLib write, the pattern
            // the old scratch setup (removed with #59) used for these two properties.
            string vox = ReadSource("Radios/FlexBase.VoxHold.cs");
            Assert.Contains("if (immediate)", vox);
            Assert.Contains("radio.SimpleVOXEnable = on;", vox);
            Assert.Contains("radio.CWBreakIn = on;", vox);
        }

        [Fact]
        public void The_hold_pauses_and_restores_the_setting_not_the_mode_resolved_Vox_and_CW_keying_is_a_door()
        {
            // Astra B5.
            string ctl = ReadSource("JJFlexWpf/PttSafetyController.cs");
            Assert.Contains("ReflectedCutHold.LeversFor(rig,", ctl);
            Assert.DoesNotContain("rig.Vox = ", ctl);
            string hold = ReadSource("Radios/ReflectedCutHold.cs");
            Assert.Contains("_pausedSettings", hold);
            Assert.Contains("PauseVoxIfOnLocked(firstTime: false);", hold);   // a mode change re-pauses

            string flex = ReadSource("Radios/FlexBase.cs");
            Assert.Contains("if (CwKeyingRefused(\"a CW message\")) return false;", SourceMember.CSharp(flex, "public bool SendCW(string str)"));
            Assert.Contains("if (CwKeyingRefused(\"CW typing\")) return false;", SourceMember.CSharp(flex, "public bool SendCW(char c)"));
            string mainThread = ReadSource("Radios/FlexBase.MainThread.cs");
            Assert.Contains("if (CwKeyingHeldSilently()) return;", SourceMember.CSharp(mainThread, "private void sendCWChar(char c)"));
            Assert.Contains("if (CwKeyingHeldSilently()) return;", SourceMember.CSharp(mainThread, "private void sendCWString(string str)"));
            Assert.Contains("FlexBase.RefuseIfTransmitHeld = RefuseIfHeldAfterCut;", SourceMember.CSharp(ctl, "private void PublishHoldGate()"));
            Assert.Contains("FlexBase.IsTransmitHeld = () => _cutHold.Holding;", SourceMember.CSharp(ctl, "private void PublishHoldGate()"));
        }

        [Fact]
        public void Every_allowed_RF_source_tells_the_episode()
        {
            // Astra B6, plumbing only. The tune carrier is NOT held and keys as
            // on main; it now also tells the episode, as do the ATU cycle and
            // the radio's own transmit status.
            string main = ReadSource("JJFlexWpf/MainWindow.xaml.cs");
            string tune = SourceMember.CSharp(main, "public void ToggleTuneCarrier()");
            Assert.Contains("RigControl.TxTune = newState;", tune);
            Assert.Contains("_pttController?.NoteTuneCarrier(newState);", tune);
            Assert.DoesNotContain("RefuseIfHeldAfterCut", tune);
            Assert.Contains("_pttController?.NoteAtuTuning(true);", SourceMember.CSharp(main, "private void TunePressFor(bool ours)"));
            // Batch 14 repair round 4: the ATU note follows the one rule for an ATU
            // cycle's start (the radio's own ATU status), not every InProgress.
            string handler = SourceMember.CSharp(main, "private void FlexAntTuneStartStopHandler(FlexBase.FlexAntTunerArg e)");
            Assert.Contains("bool atuStart = IsAtuCycleStart(e.Status, atuRunning);", handler);
            Assert.Contains("_pttController?.NoteAtuTuning(atuStart);", handler);
            // The handler judges a rise where it was raised, then hands on (#1392).
            Assert.Contains("OnTransmitChange(transmit, rise);", SourceMember.CSharp(main, "private void TransmitChangeHandler(object sender, bool transmit)"));
            string tx = SourceMember.CSharp(main, "private void OnTransmitChange(bool transmit, FlexBase.CarrierRise rise)");
            Assert.Contains("_pttController?.NoteRadioTransmit(transmit, rise);", tx);

            string ctl = ReadSource("JJFlexWpf/PttSafetyController.cs");
            Assert.Contains("_transmitEpisode.RfIs(_rfCommandedOn || _externalWatchers > 0 || _radioReportsTransmit || _tuneCarrierOn || _atuTuning)",
                SourceMember.CSharp(ctl, "private void NoteRf()"));
            Assert.Contains("if (!on) { _tuneCarrierOn = false; _atuTuning = false; }", SourceMember.CSharp(ctl, "public void NoteRadioTransmit(bool on, Radios.FlexBase.CarrierRise rise = default)"));
        }

        [Fact]
        public void The_hold_is_locked_and_generation_stamped_and_the_raise_refusal_is_per_thread()
        {
            string hold = ReadSource("Radios/ReflectedCutHold.cs");
            Assert.Contains("private readonly object _gate = new object();", hold);
            Assert.Contains("public event Action<int, EndReason, string>? Ended;", hold);
            foreach (string method in new[] { "public bool RefusePress(string door, long nowMs, Func<bool>? stillValid)",
                                              "public bool Tick(in TransmitSetup now, long nowMs)",
                                              "public void OperatorChanged(string what, long nowMs)",
                                              "public void AppWrote(string what, string value)",
                                              "public void Abandon(string why, long nowMs, bool immediate = false)" })
                Assert.Contains("lock (_gate)", SourceMember.CSharp(hold, method));
            string ctl = ReadSource("JJFlexWpf/PttSafetyController.cs");
            Assert.Contains("if (generation != _cutHoldWiredGeneration) return;", SourceMember.CSharp(ctl, "private void OnCutHoldEnded(int generation, ReflectedCutHold.EndReason reason, string detail)"));
            Assert.Contains("[ThreadStatic] private static string _lastRaiseRefusal;", ReadSource("Radios/TransmitKillSwitch.cs"));
        }

        // ── Repair round 2 (Opus N1 to N7) ──

        [Fact]
        public void The_operator_chosen_scope_sits_on_the_menus_Dummy_Load_Mode_command_and_nowhere_in_a_setter()
        {
            // N1 and R1. The scope is opened by the operator's COMMAND, the
            // Transmit menu's Dummy Load Mode item, around its write of the
            // setter; the setter itself declares nothing, so the Audio Check's
            // own engage and release of the same setter stay the app's and
            // cannot lift the hold. Round 2 had the scope in the setter, which
            // let the Audio Check's engage lift it (Opus R1); round 2's pin only
            // checked that the Audio Check FILE never named the scope, which
            // was true and beside the point.
            string menu = ReadSource("JJFlexWpf/NativeMenuBar.cs");
            // Repair round eight (#1444): the write is asked through the check's
            // hold, so the menu learns it was refused; the scope is still around it.
            Assert.Matches(@"using \(Rig\.OperatorChoseThisChange\(\)\)\s*refusedByCheck = Rig\.OperatorWriteRefusedByCheck\(\(\) => Rig\.DummyLoadMode = !Rig\.DummyLoadMode\);", menu);

            // Every operator-facing route to dummy load: the menu item is the
            // only one. No key table row, no VB command, no Settings control
            // writes DummyLoadMode; the Audio Check's three writes are the app's.
            foreach (string file in new[] { "JJFlexWpf/KeyCommands.cs", "globals.vb", "JJFlexWpf/Dialogs/SettingsDialog.xaml.cs" })
                Assert.DoesNotContain("DummyLoadMode =", ReadSource(file));

            string flex = ReadSource("Radios/FlexBase.cs");
            // The setter's comment names the scope to say it is NOT opened here; the assertion is on the using, not the word.
            Assert.DoesNotContain("using (OperatorChoseThisChange())", SourceMember.CSharp(flex, "public bool DummyLoadMode"));
            Assert.Equal(0, Regex.Matches(flex, @"using \(OperatorChoseThisChange\(\)\)").Count);
            // The scope is opened in exactly one production place, the menu.
            int opens = 0;
            foreach (string file in new[] { "JJFlexWpf/NativeMenuBar.cs", "JJFlexWpf/KeyCommands.cs", "JJFlexWpf/MainWindow.xaml.cs",
                                            "JJFlexWpf/PttSafetyController.cs", "JJFlexWpf/Dialogs/CheckYourAudioDialog.Check.cs",
                                            "JJFlexWpf/Dialogs/CheckYourAudioDialog.InjectionPath.cs", "Radios/FlexBase.cs",
                                            "Radios/FlexBase.MultiUser.cs", "Radios/FlexBase.Antennas.cs", "Radios/FlexBase.VoxHold.cs" })
                opens += Regex.Matches(ReadSource(file), @"OperatorChoseThisChange\(\)\)").Count;
            Assert.Equal(1, opens);

            string multi = ReadSource("Radios/FlexBase.MultiUser.cs");
            string note = SourceMember.CSharp(multi, "internal void NoteRadioSettingWritten(string what, string value)");
            Assert.True(note.IndexOf("if (_operatorChoseSettingDepth > 0)", StringComparison.Ordinal)
                        < note.IndexOf("if (_appInitiatedSettingDepth > 0)", StringComparison.Ordinal),
                "the operator's choice must be asked before the app scope");
            Assert.Contains("OperatorChangedRadioSetting?.Invoke(what);", note);
            // R4: the method's doc comment sits on the method.
            int doc = multi.IndexOf("/// One of this class's operator-facing setters wrote a radio-persisted", StringComparison.Ordinal);
            int method = multi.IndexOf("internal void NoteRadioSettingWritten(string what, string value)", StringComparison.Ordinal);
            Assert.True(doc >= 0 && method > doc && method - doc < 1200, "NoteRadioSettingWritten's summary must sit directly on it");
            Assert.DoesNotContain("private int _operatorChoseSettingDepth", multi.Substring(doc, method - doc));
        }

        [Fact]
        public void A_CW_message_key_asks_the_hold_before_it_sends_shows_or_says_anything()
        {
            // N2. KeyCommands.SendCWMessage, the one production caller of the
            // rig's SendCW (the log form's handler is this same method through a
            // delegate), asks the hold ahead of _context.SendCW, WriteTextX and
            // the "Sending" sentence. KeyCommandContext.SendCW now answers
            // whether the radio queued the message (#1364, step 2a).
            string kc = ReadSource("JJFlexWpf/KeyCommands.cs");
            string send = SourceMember.CSharp(kc, "protected void SendCWMessage()");
            int ask = send.IndexOf("ptt.RefuseIfHeldAfterCut(\"a CW message\")", StringComparison.Ordinal);
            int cw = send.IndexOf("_context.SendCW(msg)", StringComparison.Ordinal);
            int shown = send.IndexOf("_context.WriteTextX(1, msg, 0, false);", StringComparison.Ordinal);
            int said = send.IndexOf("settings.cw.sending", StringComparison.Ordinal);
            Assert.True(ask >= 0 && ask < cw && cw < shown && shown < said, "the hold must be asked before the send, the display and the sentence");
            Assert.Contains("public Func<string, bool> SendCW { get; init; }", ReadSource("JJFlexWpf/KeyCommandContext.cs"));
        }

        [Fact]
        public void The_expiry_branch_of_a_refused_press_raises_Ended_outside_the_lock()
        {
            // N3. The class's contract: Ended is raised outside the lock, because
            // the owner's handler takes the wiring lock, which the owner takes
            // first when it begins a hold.
            string hold = ReadSource("Radios/ReflectedCutHold.cs");
            string refuse = SourceMember.CSharp(hold, "public bool RefusePress(string door, long nowMs, Func<bool>? stillValid)");
            int lockOpen = refuse.IndexOf("lock (_gate)", StringComparison.Ordinal);
            int lockClose = refuse.IndexOf("// Outside the lock", StringComparison.Ordinal);
            Assert.True(lockOpen >= 0 && lockClose > lockOpen);
            Assert.DoesNotContain("RaiseEnded(", refuse.Substring(lockOpen, lockClose - lockOpen));
            Assert.Equal(1, Regex.Matches(refuse, @"RaiseEnded\(").Count);
        }

        [Fact]
        public void On_the_kill_switchs_path_the_VOX_note_waits_for_the_cut_sentence()
        {
            // N4.
            string ks = ReadSource("Radios/TransmitKillSwitch.cs");
            string request = SourceMember.CSharp(ks, "public static void Request(Source source, string spokenOverride = null)");
            Assert.Equal(3, Regex.Matches(request, @"if \(source == Source\.ReflectedPower\) NotifyReflectedCutSpoken\(\);").Count);
            string ctl = ReadSource("JJFlexWpf/PttSafetyController.cs");
            Assert.Contains("TransmitKillSwitch.ReflectedCutSpoken = _cutHold.SpeakPendingVoxNote;", SourceMember.CSharp(ctl, "private void PublishHoldGate()"));
            Assert.Contains("BeginCutHold(rig, notice, voxNoteNow: false);", SourceMember.CSharp(ctl, "private void BeginCutHoldFromKillSwitch(ReflectedCutNotice notice)"));
            // The controller's own cut keeps the note immediate: the rung overload defaults voxNoteNow true.
            Assert.Contains("voxNoteNow: true);", SourceMember.CSharp(ReadSource("Radios/ReflectedCutHold.cs"),
                "public int Begin(TransmitSafety.ReflectedCut rung, in TransmitPowerReading reading, string? antennaName,"));
        }

        [Fact]
        public void The_rigs_mode_event_reaches_the_hold_during_a_hold()
        {
            // N6. FlexBase.ModeChanged fires for the ACTIVE slice's mode, so the
            // handler re-reads the TX slice's mode; the poll stays as backstop.
            string ctl = ReadSource("JJFlexWpf/PttSafetyController.cs");
            Assert.Contains("rig.ModeChanged += OnModeChangedDuringCutHold;", SourceMember.CSharp(ctl, "internal void BeginCutHold(FlexBase rig, in ReflectedCutNotice notice, bool voxNoteNow = true)"));
            Assert.Contains("rig.ModeChanged -= OnModeChangedDuringCutHold;", SourceMember.CSharp(ctl, "private void EndCutHoldWiringLocked()"));
            Assert.Contains("rig.TXModeAsReported", SourceMember.CSharp(ctl, "private void OnModeChangedDuringCutHold(string mode)"));
            Assert.Contains("_cutHold.NoteMode(txMode, Environment.TickCount64);", SourceMember.CSharp(ctl, "private void OnModeChangedDuringCutHold(string mode)"));
            Assert.Contains("if (s.Active)", ReadSource("Radios/FlexBase.cs").Substring(ReadSource("Radios/FlexBase.cs").IndexOf("case \"DemodMode\":", StringComparison.Ordinal), 600));
        }

        [Fact]
        public void Only_the_reflected_power_cut_starts_a_hold()
        {
            // Noel, 2026-10-22 05:14: not the timeout, the ALC release, the
            // hard kill, nor a temperature over-run.
            string ctl = ReadSource("JJFlexWpf/PttSafetyController.cs");
            Assert.Equal(1, Regex.Matches(ctl, @"\bBeginCutHold\(rig, cut, reading, cutAntenna\);").Count);
            string reflected = SourceMember.CSharp(ctl, "private bool CutOnReflectedPower(FlexBase rig, out TransmitPowerReading reading, out bool tuning)");   // the cut's half (#1470, repair round 5)
            Assert.Contains("BeginCutHold(rig, cut, reading, cutAntenna);", reflected);
            // The other producer of a hold is the kill switch's reflected cut,
            // through the hook, and nothing else in the controller.
            Assert.Equal(1, Regex.Matches(ctl, @"\bBeginCutHold\(rig, notice, voxNoteNow: false\);").Count);
            foreach (string other in new[]
            {
                "private void EnterHardKillFromTimeout()",
                "private void AlcTimerTick(object? sender, EventArgs e)",
                "private void FinishOwnedKill()",
                "private void StartHardKillTimer()",
            })
                Assert.DoesNotContain("BeginCutHold", SourceMember.CSharp(ctl, other));
        }

        [Fact]
        public void The_hold_begins_after_the_cut_sentence_so_the_VOX_note_queues_behind_it()
        {
            string ctl = ReadSource("JJFlexWpf/PttSafetyController.cs");
            string reflected = SourceMember.CSharp(ctl, "private bool CutOnReflectedPower(FlexBase rig, out TransmitPowerReading reading, out bool tuning)");   // the cut's half (#1470, repair round 5)
            int goIdle = reflected.IndexOf("GoIdle(TransmitSafety.ReflectedCutTextFor(cut, reading, cutAntenna,", StringComparison.Ordinal);
            int begin = reflected.IndexOf("BeginCutHold(rig, cut, reading, cutAntenna);", StringComparison.Ordinal);
            Assert.True(goIdle >= 0 && begin > goIdle);
        }

        [Fact]
        public void The_VOX_switch_is_an_app_initiated_write_so_the_hold_cannot_lift_itself()
        {
            // The hook that lifts the hold is NoteOperatorChangedRadioSetting,
            // which the Vox setter calls; the hold's own write goes inside
            // AppInitiatedSettingChanges, where that hook returns before it
            // does anything — and before the event the hold listens to.
            // The write is FlexBase.WriteVoxSetting, which wraps itself in the
            // app scope; the controller hands the rig's own levers to the hold.
            string voxHold = ReadSource("Radios/FlexBase.VoxHold.cs");
            // WriteVoxSetting only forwards to WriteVoxSettingTo, which holds the
            // scope; pin the hand-off and the scope each in its own member (#1256).
            Assert.Contains("WriteVoxSettingTo(theRadio, which, on, immediate);", SourceMember.CSharp(voxHold, "public bool WriteVoxSetting(VoxSetting which, bool on, bool immediate)"));
            string voxWrite = SourceMember.CSharp(voxHold, "private bool WriteVoxSettingTo(Radio? radio, VoxSetting which, bool on, bool immediate)");
            Assert.Contains("using (AppInitiatedSettingChanges())", voxWrite);
            Assert.True(voxWrite.IndexOf("using (AppInitiatedSettingChanges())", StringComparison.Ordinal)
                        < voxWrite.IndexOf("FunctionDel write", StringComparison.Ordinal),
                "the app scope must be opened before the VOX write is built");
            string ctl = ReadSource("JJFlexWpf/PttSafetyController.cs");
            Assert.Contains("ReflectedCutHold.LeversFor(rig, () => EarconPlayer.ToggleTone(false), EarconPlayer.CutHoldEndedTone)", SourceMember.CSharp(ctl, "internal void BeginCutHold(FlexBase rig, in ReflectedCutNotice notice, bool voxNoteNow = true)"));

            string multi = ReadSource("Radios/FlexBase.MultiUser.cs");
            string note = SourceMember.CSharp(multi, "internal void NoteOperatorChangedRadioSetting(string what)");
            Assert.True(note.IndexOf("if (_appInitiatedSettingDepth > 0) return;", StringComparison.Ordinal)
                        < note.IndexOf("OperatorChangedRadioSetting?.Invoke(what);", StringComparison.Ordinal),
                "the event must be raised after the app-initiated guard");

            string flex = ReadSource("Radios/FlexBase.cs");
            Assert.Contains("NoteOperatorChangedRadioSetting(\"Vox\");", SourceMember.CSharp(flex, "public OffOnValues Vox"));
        }

        [Fact]
        public void The_hold_goes_with_its_owner()
        {
            string ctl = ReadSource("JJFlexWpf/PttSafetyController.cs");
            Assert.Contains("ReleaseRigForTeardown(", SourceMember.CSharp(ctl, "public void Dispose()"));
        }

        [Fact]
        public void The_refusal_is_Noels_wording_and_the_separate_VOX_note_is_gone()
        {
            string hold = ReadSource("Radios/ReflectedCutHold.cs");
            Assert.Contains("subject: SpeechSubject.ReflectedPowerCut", hold);
            Assert.DoesNotContain("subject: SpeechSubject.VoxPausedAfterCut", hold);
            // Noel answered question 2 on 2026-10-22 at 09:05: the reason clause and the refusal are his
            // wording now ("Unable to key the transmitter." opens it, no "a moment ago"). Only the VOX
            // note (round 2, N5) is still a draft.
            Assert.Equal(0, Regex.Matches(hold, @"// DRAFT PROSE \(#571\): awaiting Noel").Count);
            Assert.Equal(2, Regex.Matches(hold, @"// Noel's wording \(#571, 2026-10-22 09:05").Count);

            string audio = ReadSource("Radios/Lexicon/audio.json");
            foreach (string key in new[]
            {
                "audio.ptt.cut_hold_reason_share", "audio.ptt.cut_hold_reason_watts", "audio.ptt.cut_hold_reason_unknown", "audio.ptt.cut_hold_refused",
                "audio.ptt.cut_hold_refused_last_second", "audio.ptt.cut_hold_the_antenna",
            })
            {
                Assert.Contains("\"" + key + "\"", audio);
                Assert.Contains("\"" + key + "\"", hold);
            }
            Assert.Equal(2, Regex.Matches(audio, @"""Unable to key the transmitter\. \{reason\}, so keying is held for ").Count);
            Assert.DoesNotContain("a moment ago", audio);
        }

        [Fact]
        public void The_keyboard_change_is_the_repeat_rule_alone_and_no_binding_moved()
        {
            // #800: the only key-handling change is that a repeat is not a
            // press. The audit's grep targets are unchanged by construction:
            // no table row, no leader chord, no inventory line.
            string main = ReadSource("JJFlexWpf/MainWindow.xaml.cs");
            string edge = SourceMember.CSharp(main, "internal void LockKeyDown(bool isRepeat)");
            Assert.Contains("if (isRepeat) return;", edge);
            Assert.True(edge.IndexOf("if (isRepeat) return;", StringComparison.Ordinal)
                        < edge.IndexOf("ToggleLock()", StringComparison.Ordinal));
            Assert.DoesNotContain("_lockDown", edge);              // no pending state of any kind
            Assert.DoesNotContain("KeyUp", edge);
        }

        // ── plumbing ──

        private static string ReadSource(string relative)
        {
            string path = Path.Combine(RepoRoot(), relative);
            Assert.True(File.Exists(path), "source not found: " + path);
            return File.ReadAllText(path);
        }

        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "JJFlexRadio.sln"))) return dir.FullName;
                dir = dir.Parent;
            }
            return AppContext.BaseDirectory;
        }
    }
}
