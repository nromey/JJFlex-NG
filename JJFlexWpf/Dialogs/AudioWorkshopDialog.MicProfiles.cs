using System;
using System.Collections.Generic;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using JJFlexWpf.Controls;
using Radios;

namespace JJFlexWpf.Dialogs;

/// <summary>
/// Audio Workshop, TX Audio tab: the microphone profile section — save,
/// load, apply and delete a named capture-plus-sculpt setup, plus the
/// silent-transmit note and its operator-initiated repair.
///
/// Split out of AudioWorkshopDialog.xaml.cs in Sprint 32 Track A, with no
/// change to any member.
/// </summary>
public partial class AudioWorkshopDialog
{
    #region Microphone Profiles (Track F, 2026-08-16)

    // A microphone profile is MICROPHONE-first: "what does this mic need",
    // not "what does this radio remember" (see Radios.MicrophoneProfile for
    // the model rationale). The capture half — device identity, Windows
    // input level, boost, the gate to come — is applied here, because this
    // dialog owns the Windows endpoints. The radio half is a per-radio
    // binding: on a Flex it REFERENCES one of the radio's own mic profiles
    // by name (the radio already stores its TX chain; not ours to
    // duplicate), and only a radio with a binding gets touched at all —
    // which is exactly the guest-operator rule, falling out of the
    // architecture rather than being enforced by it.

    private static string NoMicProfilesOption => Lexicon.Get("audio.micprofile.none_saved_yet");

    // ── Ownership, and what it gates (Sprint 31 Track S, #94) ──
    //
    // Two destinations, two verbs. Saving a microphone profile stays PC-side
    // and is safe on anybody's radio — it is always offered, on every radio,
    // with no question asked. CREATING something on the radio itself is a
    // different act with a different name, and it is the one ownership gates.
    //
    // Applying an existing binding is deliberately NOT gated: the binding was
    // made by this operator, on this radio, earlier, and that is the consent.
    // See RadioConfig.MayCreateRadioSideState.

    /// <summary>How to name the current radio in a question about it.</summary>
    private string CurrentRadioLabel()
    {
        string serial = LiveRig?.SelectedRadioSerial ?? "";
        if (string.IsNullOrEmpty(serial)) return Lexicon.Get("audio.micprofile.this_radio");
        string name = RadioConfig.LoadForRadio(serial).DisplayName;
        if (string.IsNullOrWhiteSpace(name)) name = LiveRig?.RadioNickname ?? "";
        return string.IsNullOrWhiteSpace(name) ? Lexicon.Get("audio.micprofile.this_radio") : name;
    }

    /// <summary>
    /// May JJ Flex create new state on this radio right now? Asks once if the
    /// question has never been answered for it, and takes no for an answer.
    /// </summary>
    /// <remarks>
    /// The account the current session signed in with is deliberately NOT
    /// passed as the operator's own account. That is the exact derivation this
    /// design rejects: Noel connected to Margaret's radio using Margaret's
    /// account, so to SmartLink he WAS the owner, and feeding the session's
    /// account back in would make every radio suggest "yours". The suggestion
    /// falls back to a weaker, honest signal instead.
    /// </remarks>
    private bool MayCreateOnRadio(string radioId, string reason)
    {
        if (string.IsNullOrEmpty(radioId)) return false;
        var cfg = RadioConfig.LoadForRadio(radioId);
        if (cfg.Ownership == RadioOwnership.Mine) return true;
        if (cfg.Ownership == RadioOwnership.SomeoneElses) return false;
        return RadioOwnershipDialog.Ask(radioId, CurrentRadioLabel(), reason)
               == RadioOwnership.Mine;
    }

    private void BuildMicProfileSection()
    {
        // "MICROPHONE SETUPS", NOT "MICROPHONE PROFILES" (#446). Two different
        // things were called a microphone profile a few controls apart: OUR
        // saved settings for one microphone on THIS COMPUTER, and the radio's
        // own stored transmit-audio chains. Noel: "audio workshop, it says no
        // mic profiles are saved, there are actually 27 or so profiles on this
        // radio." Both statements were true, which was the problem. The RADIO's
        // keeps "mic profile" — it is FlexRadio's word, it is in SmartSDR, and
        // hams already know it — and ours takes a different one.
        AddSectionHeader(ThisComputerContent, "Microphone Setups");

        // The silent-transmit warning (#99) leads the section, because when it
        // applies it outranks everything below it: no microphone profile the
        // operator applies here can produce transmit audio while the radio has
        // no mic profile of its own loaded. Collapsed unless the radio reports
        // that state, so a working setup never sees it.
        _silentTxNote = new TextBox
        {
            IsReadOnly = true,
            IsReadOnlyCaretVisible = true,
            TextWrapping = TextWrapping.Wrap,
            AcceptsReturn = true,
            Margin = new Thickness(2),
            MinWidth = 300,
            Visibility = Visibility.Collapsed,
        };
        AutomationProperties.SetName(_silentTxNote, "Transmit audio warning");
        JJFlexHelp.SetText(_silentTxNote,
            "A Flex keeps its transmit-audio settings — mic gain, equaliser, "
            + "compander, processor — in named mic profiles that live on the "
            + "radio itself and are shared with every program connected to it. "
            + "When none of them is loaded, the transmit chain is unconfigured, "
            + "and audio arriving from this computer has nothing to travel "
            + "through. It is not a fault in your microphone, your levels, or "
            + "your network. A radio can come out of the box this way, and "
            + "loading a global profile that was saved without a mic profile "
            + "leaves it this way too. Other programs never show it because "
            + "they keep a profile named Default selected at all times.");
        AddToSection(ThisComputerContent, _silentTxNote);

        // The repair, and it is a BUTTON on purpose (#94/#99). Loading a mic
        // profile writes ProfileMICSelection, which is shared radio state, so
        // it happens because the operator pressed something — never at connect,
        // never on its own, on any radio, owned or not.
        _silentTxFixButton = new Button
        {
            Content = "Load a Mic Profile on the Radio",
            Padding = new Thickness(8, 4, 8, 4),
            Margin = new Thickness(2, 0, 2, 4),
            Visibility = Visibility.Collapsed,
        };
        AutomationProperties.SetName(_silentTxFixButton, "Load a mic profile on the radio");
        JJFlexHelp.SetText(_silentTxFixButton,
            "Tells the radio to load one of the mic profiles it already has, "
            + "which is what gives transmit audio from this computer a chain to "
            + "travel through. It creates nothing — the profile already exists "
            + "on the radio. It does change a setting the radio shares with "
            + "every program connected to it, so on a radio JJ Flexible Radio Access does not "
            + "know to be yours it asks first.");
        _silentTxFixButton.Click += (s, e) => LoadMicProfileForSilentTx();
        AddToSection(ThisComputerContent, _silentTxFixButton);

        _micProfileControl = MakeCycle("Microphone setup", new[] { NoMicProfilesOption });
        JJFlexHelp.SetText(_micProfileControl,
            "One microphone on this computer, saved by name: its computer "
            + "settings, plus which of the radio's own mic profiles to load "
            + "when you use it on that radio. These are stored here, not on any "
            + "radio. Apply puts one into effect; nothing changes until you do.");
        AddToSection(ThisComputerContent, _micProfileControl);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2) };

        // No Alt mnemonics on any of these, deliberately — WPF access keys
        // also match with Shift held, and every new letter here would need
        // auditing against the global Alt+Shift chords (see the toolbar note
        // at the top of the XAML).
        var applyBtn = new Button { Content = "Apply Setup", Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(0, 0, 4, 0) };
        AutomationProperties.SetName(applyBtn, "Apply microphone setup");
        applyBtn.Click += (s, e) => ApplyMicProfile();
        buttons.Children.Add(applyBtn);

        var saveBtn = new Button { Content = "Save Setup...", Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(0, 0, 4, 0) };
        AutomationProperties.SetName(saveBtn, "Save microphone setup");
        saveBtn.Click += (s, e) => SaveMicProfile();
        buttons.Children.Add(saveBtn);

        var deleteBtn = new Button { Content = "Delete Setup", Padding = new Thickness(8, 4, 8, 4) };
        AutomationProperties.SetName(deleteBtn, "Delete microphone setup");
        deleteBtn.Click += (s, e) => DeleteMicProfile();
        buttons.Children.Add(deleteBtn);

        AddToSection(ThisComputerContent, buttons);
        RefreshMicProfileOptions();
    }

    /// <summary>
    /// Show or hide the silent-transmit warning to match what the radio is
    /// reporting right now (#99). Announce-only: this method reads the radio
    /// and writes nothing to it.
    /// </summary>
    /// <remarks>
    /// Called from every poll, so the note appears the moment the radio's
    /// answers land and disappears the moment a profile is loaded — including
    /// when the operator loads one from SmartSDR on another screen. The text is
    /// compared before it is assigned: reassigning identical text to a control
    /// with an automation name is a UIA property change, and a live region
    /// re-announcing the same warning every second is worse than no warning.
    /// </remarks>
    private void UpdateSilentTxNote()
    {
        if (_silentTxNote == null) return;

        string? advisory = LiveRig?.SilentTxMicProfileAdvisory();
        if (string.IsNullOrEmpty(advisory))
        {
            if (_silentTxNote.Visibility != Visibility.Collapsed)
            {
                _silentTxNote.Visibility = Visibility.Collapsed;
                _silentTxNote.Text = "";
            }
            HideSilentTxFixButton();
            return;
        }

        if (_silentTxNote.Text != advisory)
        {
            _silentTxNote.Text = advisory;
            AutomationProperties.SetName(_silentTxNote, advisory);
        }
        _silentTxNote.Visibility = Visibility.Visible;
        ShowSilentTxFixButton();
    }

    /// <summary>
    /// Offer the repair. Present on every radio, owned or not — the failure is
    /// real either way and hiding the fix from a guest operator helps nobody.
    /// What ownership changes is how much is asked before it runs, never
    /// whether the offer exists.
    /// </summary>
    private void ShowSilentTxFixButton()
    {
        if (_silentTxFixButton == null || LiveRig == null) return;
        string pick = LiveRig.SuggestedMicProfileName;
        if (string.IsNullOrEmpty(pick)) { HideSilentTxFixButton(); return; }

        // Naming the profile in the label is the difference between "press
        // this and something happens to your radio" and a decision the
        // operator can make from the button alone.
        string label = $"Load Mic Profile {pick} on the Radio";
        if ((_silentTxFixButton.Content as string) != label)
        {
            _silentTxFixButton.Content = label;
            AutomationProperties.SetName(_silentTxFixButton, label);
        }
        _silentTxFixButton.Visibility = Visibility.Visible;
    }

    /// <summary>
    /// Withdraw the offer, keeping focus somewhere real. A control that
    /// vanishes from under the keyboard leaves focus nowhere, and a screen
    /// reader then has nothing to read — the operator presses a key and the
    /// application appears to have died.
    /// </summary>
    private void HideSilentTxFixButton()
    {
        if (_silentTxFixButton == null) return;
        if (_silentTxFixButton.Visibility == Visibility.Collapsed) return;
        bool hadFocus = _silentTxFixButton.IsKeyboardFocusWithin;
        _silentTxFixButton.Visibility = Visibility.Collapsed;
        if (hadFocus) _micProfileControl?.Focus();
    }

    /// <summary>
    /// The silent-transmit repair, ownership-gated per the design ratified
    /// 2026-08-19.
    /// </summary>
    /// <remarks>
    /// <para><b>Operator-initiated, always.</b> Branch diag/don-audio-708 did
    /// this same write automatically inside GetProfileInfo, and its mechanism
    /// is right — pcap-diffed against SmartSDR on the same radio. What is not
    /// right is doing it at connect: ProfileMICSelection is shared radio state,
    /// so on a guest connection that silently rearranges someone else's
    /// transmit chain, and an empty selection on their radio may be their
    /// deliberate arrangement. So the mechanism ships behind a press.</para>
    ///
    /// <para><b>What the flag changes.</b> On a radio marked yours it runs on
    /// the press, with a receipt and no further question — housekeeping on your
    /// own equipment. On a radio that has never been asked about, the ownership
    /// question comes first. On a radio marked someone else's, the write is
    /// still available (this is a declaration of intent, not a lock) but it is
    /// confirmed first, with the consequence named: everyone connected to that
    /// radio gets the change.</para>
    /// </remarks>
    private void LoadMicProfileForSilentTx()
    {
        if (LiveRig == null)
        {
            ScreenReaderOutput.Speak(Lexicon.Get("audio.no_radio_connected"), VerbosityLevel.Critical);
            return;
        }

        string pick = LiveRig.SuggestedMicProfileName;
        string radioId = LiveRig.SelectedRadioSerial ?? "";
        if (string.IsNullOrEmpty(pick))
        {
            ScreenReaderOutput.Speak(
                Lexicon.Get("audio.micprofile.radio_offers_none"), VerbosityLevel.Critical);
            return;
        }

        if (!MayCreateOnRadio(radioId,
                Lexicon.Get("audio.micprofile.load_reason",
                    ("profile", pick), ("radio", CurrentRadioLabel()))))
        {
            // Not marked as this operator's radio — offered, never silent.
            var confirm = new ConfirmActionDialog(
                Lexicon.Get("audio.micprofile.someone_elses_title"),
                Lexicon.Get("audio.micprofile.someone_elses_body", ("profile", pick)),
                new[]
                {
                    Lexicon.Get("audio.micprofile.someone_elses_shared"),
                    Lexicon.Get("audio.micprofile.someone_elses_deliberate"),
                },
                question: Lexicon.Get("audio.micprofile.someone_elses_question", ("profile", pick)),
                yesLabel: Lexicon.Get("audio.micprofile.someone_elses_yes"),
                noLabel: Lexicon.Get("audio.micprofile.someone_elses_no"))
            {
                Owner = this,
            };
            if (confirm.ShowDialog() != true)
            {
                ScreenReaderOutput.Speak(
                    Lexicon.Get("audio.micprofile.radio_left_alone"), VerbosityLevel.Terse);
                return;
            }
        }

        var selected = LiveRig.SelectMicProfileIfPresent(pick);
        if (selected == GuardedOutcome.Done)
        {
            JJTrace.Tracing.TraceLine(
                $"SilentTxFix: operator asked for mic profile '{pick}' on {radioId}.",
                System.Diagnostics.TraceLevel.Info);
            // The radio answers on its own schedule, so the receipt says what
            // was ASKED FOR. The warning line above clears itself on the next
            // poll, when the radio confirms — which is the honest order.
            ScreenReaderOutput.Speak(
                Lexicon.Get("audio.micprofile.loaded_on_radio", ("profile", pick)),
                VerbosityLevel.Critical);
            PollTxAudio();
        }
        // Refused: the change-nothing hold has said so, naming the setting;
        // "no longer listed" after it was untrue (#486).
        else if (selected != GuardedOutcome.Refused)
        {
            ScreenReaderOutput.Speak(
                Lexicon.Get("audio.micprofile.no_longer_listed", ("profile", pick)),
                VerbosityLevel.Critical);
        }
    }

    /// <summary>
    /// Re-read the store and rebuild the picker's options, keeping (or
    /// setting) the selection by name where possible.
    /// </summary>
    private void RefreshMicProfileOptions(string? selectName = null)
    {
        if (_micProfileControl == null) return;
        selectName ??= _micProfileControl.SelectedOption;

        var store = GetMicProfilesCallback?.Invoke() ?? new MicrophoneProfileStore();
        _micProfileControl.SuppressEvents = true;
        try
        {
            if (store.Profiles.Count == 0)
            {
                _micProfileControl.SetOptions(new[] { NoMicProfilesOption });
                return;
            }
            var names = new string[store.Profiles.Count];
            for (int i = 0; i < store.Profiles.Count; i++)
                names[i] = store.Profiles[i].Name;
            _micProfileControl.SetOptions(names);
            int idx = Array.FindIndex(names, n =>
                string.Equals(n, selectName, StringComparison.OrdinalIgnoreCase));
            if (idx > 0) _micProfileControl.SelectedIndex = idx;
        }
        finally
        {
            _micProfileControl.SuppressEvents = false;
        }
    }

    /// <summary>The profile the picker currently names, freshly loaded, or null.</summary>
    private MicrophoneProfile? SelectedMicProfile()
    {
        string name = _micProfileControl?.SelectedOption ?? "";
        if (string.IsNullOrEmpty(name) || name == NoMicProfilesOption) return null;
        var store = GetMicProfilesCallback?.Invoke();
        return store?.FindByName(name);
    }

    /// <summary>
    /// Apply the selected profile: capture half always (it is this
    /// computer's to set), radio half only where a binding for this radio
    /// exists — and every "could not" is said out loud, never guessed
    /// around.
    /// </summary>
    private void ApplyMicProfile()
    {
        var profile = SelectedMicProfile();
        if (profile == null)
        {
            ScreenReaderOutput.Speak(Lexicon.Get("audio.micprofile.none_selected_save_one"),
                VerbosityLevel.Terse);
            return;
        }

        var capture = ApplyCaptureHalf(profile.Capture, profile);
        var radioResult = profile.ApplyRadioHalf(LiveRig, LiveRig?.SelectedRadioSerial ?? "");
        if (radioResult.RadioHalfApplied) PollTxAudio();

        // Queued, never interrupting: under the change-nothing hold the
        // hold's own sentence is speaking.
        ScreenReaderOutput.Speak(MicProfileAppliedSentence(profile.Name, radioResult, capture),
            radioResult.Warning ? VerbosityLevel.Critical : VerbosityLevel.Terse);
    }

    /// <summary>
    /// What applying a saved microphone setup says. When the change-nothing
    /// hold refused the radio half it has said so, naming the setting, so
    /// this claims only what the computer half actually did (#486, repairs
    /// one and two): all of it, some of it, or, when nothing was changed on
    /// this computer (a different microphone in use, a level Windows would
    /// not set, nothing recorded), no claim at all, only the notes saying
    /// why. Pure, so the windowless tests can hold it.
    /// </summary>
    internal static string MicProfileAppliedSentence(string profileName, MicProfileApplyResult radioResult, CaptureHalfResult capture)
    {
        var parts = new List<string>();
        if (!radioResult.HoldRefused)
            parts.Add(Lexicon.Get("audio.micprofile.applied", ("profile", profileName)));
        else if (capture.Outcome == CaptureHalfOutcome.Applied)
            parts.Add(Lexicon.Get("settings.audio.mic_setup_computer_half_applied", ("profile", profileName)));
        else if (capture.Outcome == CaptureHalfOutcome.Partly)
            // DRAFT (repair two).
            parts.Add(Lexicon.Get("settings.audio.mic_setup_computer_half_partly", ("profile", profileName)));
        if (!string.IsNullOrEmpty(radioResult.Message)) parts.Add(radioResult.Message);
        if (!string.IsNullOrEmpty(capture.Notes)) parts.Add(capture.Notes);
        return string.Join(" ", parts);
    }

    /// <summary>What the capture half changed on this computer.</summary>
    internal enum CaptureHalfOutcome
    {
        /// <summary>Something was changed and nothing was left undone.</summary>
        Applied,
        /// <summary>Something was changed, and the notes say what was not.</summary>
        Partly,
        /// <summary>Nothing was changed: skipped (a different microphone),
        /// failed, needing a radio, or nothing recorded to apply.</summary>
        NothingApplied,
    }

    /// <summary>The capture half's outcome and its spoken-ready notes.</summary>
    internal sealed record CaptureHalfResult(CaptureHalfOutcome Outcome, string Notes)
    {
        internal static CaptureHalfResult From(bool changedSomething, List<string> notes)
        {
            string text = string.Join(" ", notes);
            var outcome = !changedSomething ? CaptureHalfOutcome.NothingApplied
                : notes.Count == 0 ? CaptureHalfOutcome.Applied
                : CaptureHalfOutcome.Partly;
            return new CaptureHalfResult(outcome, text);
        }
    }

    /// <summary>
    /// Save (or update) a microphone profile. The capture half is read from
    /// this computer now; the radio half is the operator's explicit choice —
    /// including whether to CREATE a profile on the radio, which is offered
    /// and never done automatically, because that is writing to someone's
    /// equipment.
    /// </summary>
    private void SaveMicProfile()
    {
        var dialog = new JJFlexDialog { Title = "Save Microphone Setup", Width = 480, Height = 320 };
        dialog.ResizeMode = ResizeMode.NoResize;
        var panel = new StackPanel { Margin = new Thickness(12) };

        var prompt = new TextBlock
        {
            Text = "Name this microphone (an existing name updates that setup):",
            Margin = new Thickness(0, 0, 0, 8),
            TextWrapping = TextWrapping.Wrap,
        };
        panel.Children.Add(prompt);

        var nameBox = new TextBox { Margin = new Thickness(0, 0, 0, 8) };
        AutomationProperties.SetName(nameBox, "Microphone setup name");
        string current = _micProfileControl?.SelectedOption ?? "";
        if (!string.IsNullOrEmpty(current) && current != NoMicProfilesOption)
            nameBox.Text = current;
        panel.Children.Add(nameBox);

        // The radio-half choice. Options depend on what is true right now:
        // with no radio there is nothing to offer beyond the computer half,
        // and the reference option names the actual profile it would bind.
        var choiceLabel = new TextBlock
        {
            Text = "Radio settings to store for this radio:",
            Margin = new Thickness(0, 4, 0, 4),
        };
        panel.Children.Add(choiceLabel);

        string radioProfileName = LiveRig?.CurrentMicProfileName ?? "";
        bool haveRig = LiveRig != null;

        RadioButton? referenceOption = null;
        RadioButton? createOption = null;
        RadioButton? snapshotOption = null;
        var pcOnlyOption = new RadioButton
        {
            Content = "Computer settings only (leave any stored radio half as it is)",
            Margin = new Thickness(0, 2, 0, 2),
            GroupName = "MicProfileRadioHalf",
        };

        // Marked as somebody else's radio, which changes two things below: the
        // create-on-radio option is not offered, and the conservative choice
        // becomes the default (#94).
        bool notMyRadio = haveRig
            && RadioConfig.LoadForRadio(LiveRig!.SelectedRadioSerial).Ownership
               == RadioOwnership.SomeoneElses;

        if (haveRig)
        {
            if (!string.IsNullOrEmpty(radioProfileName))
            {
                referenceOption = new RadioButton
                {
                    Content = $"Reference the radio's current mic profile: {radioProfileName}",
                    Margin = new Thickness(0, 2, 0, 2),
                    GroupName = "MicProfileRadioHalf",
                    IsChecked = true,
                };
                JJFlexHelp.SetText(referenceOption,
                    "The radio keeps its own mic profiles; this setup just names "
                    + "which one to load. Nothing is copied, so other clients and "
                    + "this app always agree.");
                panel.Children.Add(referenceOption);
            }
            else if (notMyRadio)
            {
                // Marked as somebody else's: the option is not offered at all
                // (#94 — writing to the radio is surfaced only on radios the
                // operator has marked as theirs). A read-only line takes its
                // place so the absence is explained rather than merely felt,
                // and it names where the answer can be changed. A disabled
                // radio button would sit in the visual order saying nothing.
                var notOffered = new TextBox
                {
                    Text = "Creating a mic profile on the radio is not offered here because "
                         + "you have marked this radio as someone else's. A mic profile lives "
                         + "on the radio and is shared with everyone connected to it. Your "
                         + "computer settings still save normally. You can change your answer "
                         + "in Settings, under Per-radio settings.",
                    IsReadOnly = true,
                    IsReadOnlyCaretVisible = true,
                    TextWrapping = TextWrapping.Wrap,
                    AcceptsReturn = true,
                    Margin = new Thickness(0, 2, 0, 2),
                };
                AutomationProperties.SetName(notOffered,
                    "Why creating a mic profile on the radio is not offered");
                panel.Children.Add(notOffered);
            }
            else
            {
                createOption = new RadioButton
                {
                    Content = "Create a mic profile ON THE RADIO with this name, and reference it",
                    Margin = new Thickness(0, 2, 0, 2),
                    GroupName = "MicProfileRadioHalf",
                };
                JJFlexHelp.SetText(createOption,
                    "Writes a new mic profile to the radio itself, holding its "
                    + "current TX settings. Offered because no radio mic profile "
                    + "is loaded right now — done only if you choose it here. "
                    + "A mic profile lives on the radio and is shared with every "
                    + "program connected to it, so on a radio JJ Flexible Radio Access does not yet "
                    + "know to be yours, it asks whose it is before creating one.");
                panel.Children.Add(createOption);
            }

            snapshotOption = new RadioButton
            {
                Content = "Snapshot the radio's TX settings into this setup",
                Margin = new Thickness(0, 2, 0, 2),
                GroupName = "MicProfileRadioHalf",
                // Snapshotting writes nothing to the radio — it copies the
                // radio's values into OUR file. But a stored-values binding is
                // applied back to the radio later, and bindings are ungated by
                // design, so on a radio the operator has told us is not theirs
                // it should not be the answer they get by pressing OK without
                // reading. Still offered; just not pre-chosen.
                IsChecked = referenceOption == null && !notMyRadio,
            };
            JJFlexHelp.SetText(snapshotOption,
                "Copies mic gain, EQ, compander, processor and filter values "
                + "into this setup, here on this computer. Nothing is written to "
                + "the radio by saving — but applying this setup later would set "
                + "those values on the radio, so on a radio that is not yours the "
                + "computer-settings-only choice is the safe one. The shape "
                + "used for radios that have no mic profiles of their own; "
                + "on a Flex, referencing is usually the better choice.");
            panel.Children.Add(snapshotOption);
        }

        if (!haveRig || (referenceOption == null && notMyRadio))
        {
            pcOnlyOption.IsChecked = true;
        }
        panel.Children.Add(pcOnlyOption);

        var okBtn = new Button { Content = "OK", MinWidth = 80, Height = 28, Margin = new Thickness(0, 0, 8, 0), IsDefault = true };
        var cancelBtn = new Button { Content = "Cancel", MinWidth = 80, Height = 28, IsCancel = true };
        AutomationProperties.SetName(okBtn, "OK");
        AutomationProperties.SetName(cancelBtn, "Cancel");
        okBtn.Click += (s2, e2) =>
        {
            string name = nameBox.Text.Trim();
            if (string.IsNullOrEmpty(name))
            {
                ScreenReaderOutput.Speak(Lexicon.Get("audio.please_enter_a_name"), VerbosityLevel.Terse);
                return;
            }

            var store = GetMicProfilesCallback?.Invoke() ?? new MicrophoneProfileStore();
            var profile = store.FindByName(name);
            bool isNew = profile == null;
            if (profile == null)
            {
                profile = new MicrophoneProfile { Name = name };
                store.Profiles.Add(profile);
            }

            profile.Capture = CaptureCurrentPcSettings();

            string radioHalfSpoken = "";
            string radioId = LiveRig?.SelectedRadioSerial ?? "";
            // The transmit cleanup goes into this radio's named setup (Sprint
            // 49 Track H, item F): the one this microphone already names here,
            // or a new one named after the microphone. Conditioning above is
            // still written, for an older build reading the same file.
            if (LiveRig != null) SaveTransmitNoiseSetup(profile, radioId);
            if (LiveRig != null && !string.IsNullOrEmpty(radioId))
            {
                if (referenceOption?.IsChecked == true)
                {
                    profile.SetSetupFor(new RadioProfileReference
                    {
                        RadioId = radioId,
                        RadioModel = LiveRig.RadioModel,
                        ProfileName = radioProfileName,
                    });
                    radioHalfSpoken = Lexicon.Get("audio.micprofile.references_radio_profile",
                        ("profile", radioProfileName));
                }
                else if (createOption?.IsChecked == true)
                {
                    // The explicit offer, taken — and the first moment the app
                    // needs to know whose radio this is (#94). The question is
                    // asked here rather than when the option was ticked, so it
                    // fires exactly once per save instead of on every change of
                    // mind, and so it arrives attached to a commit the operator
                    // just made.
                    if (MayCreateOnRadio(radioId,
                            Lexicon.Get("audio.micprofile.create_reason", ("profile", name))))
                    {
                        // SelectProfile's mic case creates the profile on the
                        // radio when it is missing and loads it; the radio
                        // autosaves its current TX settings into it from here on.
                        LiveRig.SelectProfile(new Profile_t(name, ProfileTypes.mic, false));
                        profile.SetSetupFor(new RadioProfileReference
                        {
                            RadioId = radioId,
                            RadioModel = LiveRig.RadioModel,
                            ProfileName = name,
                        });
                        radioHalfSpoken = Lexicon.Get("audio.micprofile.created_on_radio", ("profile", name));
                    }
                    else
                    {
                        // Declined, or the radio is marked as someone else's.
                        // The computer half still saved — refusing the whole
                        // save would punish the operator for answering
                        // honestly — and the radio was not touched. Say both.
                        radioHalfSpoken = Lexicon.Get("audio.micprofile.nothing_created_on_radio");
                    }
                }
                else if (snapshotOption?.IsChecked == true)
                {
                    profile.SetSetupFor(new RadioTxValues
                    {
                        RadioId = radioId,
                        RadioModel = LiveRig.RadioModel,
                        Values = AudioChainPreset.CaptureFrom(LiveRig, name, ReadSavedPcInputName()),
                    });
                    radioHalfSpoken = Lexicon.Get("audio.micprofile.snapshotted");
                }
                // pcOnly: existing bindings deliberately untouched.
            }

            bool saved = SaveMicProfilesCallback?.Invoke(store) ?? false;
            if (saved)
            {
                RefreshMicProfileOptions(selectName: name);
                string verb = isNew
                    ? Lexicon.Get("audio.micprofile.verb_saved")
                    : Lexicon.Get("audio.micprofile.verb_updated");
                ScreenReaderOutput.Speak(
                    Lexicon.Get("audio.micprofile.save_receipt", ("profile", name), ("verb", verb)) +
                    (string.IsNullOrEmpty(radioHalfSpoken) ? "" : " " + radioHalfSpoken),
                    VerbosityLevel.Terse);
            }
            else
            {
                ScreenReaderOutput.Speak(
                    Lexicon.Get("audio.micprofile.save_failed",
                        ("profile", name), ("reason", PresetSaveFailed)),
                    VerbosityLevel.Critical);
            }
            dialog.Close();
        };
        cancelBtn.Click += (s2, e2) => dialog.Close();

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
        buttons.Children.Add(okBtn);
        buttons.Children.Add(cancelBtn);
        panel.Children.Add(buttons);

        dialog.Content = panel;
        dialog.ShowDialog();
    }

    private void DeleteMicProfile()
    {
        var profile = SelectedMicProfile();
        if (profile == null)
        {
            ScreenReaderOutput.Speak(Lexicon.Get("audio.micprofile.none_selected"), VerbosityLevel.Terse);
            return;
        }

        var confirm = new ConfirmActionDialog(
            Lexicon.Get("audio.micprofile.delete_title"),
            Lexicon.Get("audio.micprofile.delete_body", ("profile", profile.Name)),
            question: Lexicon.Get("audio.micprofile.delete_question"),
            yesLabel: Lexicon.Get("audio.micprofile.delete_yes_label"));
        if (confirm.ShowDialog() != true) return;

        var store = GetMicProfilesCallback?.Invoke() ?? new MicrophoneProfileStore();
        store.Profiles.RemoveAll(p =>
            string.Equals(p.Name, profile.Name, StringComparison.OrdinalIgnoreCase));

        bool saved = SaveMicProfilesCallback?.Invoke(store) ?? false;
        RefreshMicProfileOptions();
        if (saved)
            ScreenReaderOutput.Speak(
                Lexicon.Get("audio.micprofile.deleted", ("profile", profile.Name)),
                VerbosityLevel.Terse);
        else
            ScreenReaderOutput.Speak(
                Lexicon.Get("audio.micprofile.deleted_but_not_saved",
                    ("profile", profile.Name), ("reason", PresetSaveFailed)),
                VerbosityLevel.Critical);
    }

    /// <summary>
    /// The chosen capture device from audioDevices.xml — name plus the host
    /// API id WindowsMicLevel's matcher wants. A file read, never a
    /// PortAudio enumeration.
    /// </summary>
    private (string Name, int HostApiTypeId) ReadSavedPcInput()
    {
        try
        {
            string? path = AudioDevicesPath?.Invoke();
            if (string.IsNullOrEmpty(path) || !System.IO.File.Exists(path))
                return ("", -1);
            var devices = new JJPortaudio.Devices(path);
            devices.LoadSavedSelection();
            return (devices.InputDevice?.Name ?? "", devices.InputDevice?.hostApiTypeId ?? -1);
        }
        catch
        {
            return ("", -1);
        }
    }

    /// <summary>
    /// Read this computer's current capture settings for the chosen device:
    /// the stage-one half of a microphone profile. Missing pieces are
    /// recorded as missing (level -1, boost unrecorded), never as zeros.
    /// </summary>
    private MicCaptureSettings CaptureCurrentPcSettings()
    {
        var (name, hostApi) = ReadSavedPcInput();
        var capture = new MicCaptureSettings { DeviceName = name };

        // The transmit cleanup chain (PC NR + gate), captured only while a
        // chain is attached — detached, TxAudioConditioning answers with
        // defaults that describe nothing, and recording those as this
        // microphone's tuning would be the confident lie. Null means "not
        // recorded", same contract as level -1 and boost unrecorded below.
        // (Track B, 2026-08-18, #44 — until this line the cleanup knobs were
        // session-only and every restart lost them.)
        if (TxAudioConditioning.Conditioner != null)
            capture.Conditioning = TxAudioConditioning.CaptureSettings();

        if (string.IsNullOrEmpty(name)) return capture;

        var level = WindowsMicLevel.TryFindByName(name, hostApi, out _);
        if (level == null) return capture;
        try
        {
            capture.InputLevelPercent = (int)Math.Round(level.Percent);
            if (level.HasBoost)
            {
                capture.BoostRecorded = true;
                capture.BoostDb = level.BoostDb;
            }
        }
        catch
        {
            // The device vanished between match and read; identity alone is
            // still worth keeping.
        }
        finally
        {
            level.Dispose();
        }
        return capture;
    }

    /// <summary>
    /// Apply the capture half to this computer. Returns spoken-ready notes
    /// for anything that was NOT done — a different device in use (identity
    /// is never switched from here), a level that could not be set — and ""
    /// when everything landed quietly. Gate settings are carried, not yet
    /// driven: the gate engine is transmit-conditioning work and reads them
    /// from the profile when it arrives.
    /// </summary>
    private CaptureHalfResult ApplyCaptureHalf(MicCaptureSettings capture, MicrophoneProfile? profile = null)
    {
        var (currentName, hostApi) = ReadSavedPcInput();
        // Since Sprint 49 Track H the transmit cleanup lives in a named
        // transmit noise setup per radio, which this microphone points at
        // (item F): with a radio connected, move the old per-microphone
        // settings into a setup once, then apply the setup the microphone
        // names on this radio. With no radio, "not now", said out loud.
        string radioId = LiveRig?.SelectedRadioSerial ?? "";
        bool namesSetup = !string.IsNullOrEmpty(profile?.NoiseSetupNameFor(radioId));
        return ApplyCaptureHalfTo(capture, currentName,
            conditioning =>
            {
                // Sprint 49 Track H2: old settings apply as the whole setup they
                // are; the Workshop's PC Cleanup section is a door to Home now,
                // so there is no section of its own to poll.
                if (TxAudioConditioning.Conditioner == null) return false;
                ApplyOldCleanup(conditioning);
                return true;
            },
            (target, percent, boostRecorded, boostDb) => SetWindowsLevel(target, hostApi, percent, boostRecorded, boostDb),
            namesSetup,
            () =>
            {
                if (TxAudioConditioning.Conditioner == null) return (false, null);
                string? said = profile != null
                    ? ApplyTransmitNoiseSetup(profile, radioId)
                    : ApplyOldCleanup(capture.Conditioning!);
                return (true, said);
            });
    }

    /// <summary>
    /// Set the Windows input level (and boost, when recorded) on one device.
    /// Says whether anything was changed and, when something was not, why.
    /// </summary>
    private static (bool Changed, string? WhyNot) SetWindowsLevel(string targetName, int hostApi,
        int percent, bool boostRecorded, float boostDb)
    {
        var level = WindowsMicLevel.TryFindByName(targetName, hostApi, out string whyNot);
        if (level == null) return (false, whyNot);
        bool changed = false;
        try
        {
            level.Percent = percent;
            changed = true;
            if (boostRecorded && level.HasBoost)
                level.BoostDb = boostDb;
            return (true, null);
        }
        catch (Exception ex)
        {
            return (changed, ex.Message);
        }
        finally
        {
            level.Dispose();
        }
    }

    /// <summary>
    /// The capture half's decisions, with this computer's two writers passed
    /// in (repair two), so every branch can be driven without touching the
    /// operator's audio devices: <paramref name="applyConditioning"/> answers
    /// false when there is no live chain to take it, and
    /// <paramref name="setLevel"/> answers what it changed and why not.
    /// </summary>
    internal static CaptureHalfResult ApplyCaptureHalfTo(MicCaptureSettings? capture, string currentName,
        Func<TxConditioningSettings, bool> applyConditioning,
        Func<string, int, bool, float, (bool Changed, string? WhyNot)> setLevel,
        bool namesSetup = false,
        Func<(bool Applied, string? Said)>? applyCleanup = null)
    {
        var notes = new List<string>();
        if (capture == null) return CaptureHalfResult.From(false, notes);
        bool changed = false;

        bool deviceMismatch = !string.IsNullOrEmpty(capture.DeviceName)
            && !string.IsNullOrEmpty(currentName)
            && !string.Equals(capture.DeviceName, currentName, StringComparison.OrdinalIgnoreCase);
        if (deviceMismatch)
        {
            // A level tuned for one microphone means nothing on another —
            // moving the current device's level to the old device's number
            // would be confidently wrong. Say it, do not do it. The same
            // argument covers the cleanup chain below: a gate tuned for
            // that microphone's room noise is not this microphone's gate.
            // Two whole sentences rather than one with a spliced clause: a
            // fragment like " and the transmit cleanup settings were" cannot be
            // translated, or even read, on its own. Same words either way.
            // Both keys spelled out at the call site rather than picked into a
            // variable, so the static key check can see them: it reads source,
            // and a key chosen before the call is invisible to it.
            notes.Add(capture.Conditioning != null
                ? Lexicon.Get("audio.micprofile.device_mismatch_with_cleanup",
                    ("device", capture.DeviceName), ("current", currentName))
                : Lexicon.Get("audio.micprofile.device_mismatch",
                    ("device", capture.DeviceName), ("current", currentName)));
            return CaptureHalfResult.From(false, notes);
        }

        // The transmit cleanup half (PC NR + gate). Applied to the live
        // chain when one is attached; the chain only exists while a radio is
        // connected, so with no radio the truth is "not now", said out loud
        // rather than silently no-opped — TxAudioConditioning's setters
        // swallow writes when detached, which is exactly the kind of
        // confident silence this dialog exists to end.
        // (Track B, 2026-08-18, #44.)
        // Sprint 49 Track H, item F: a microphone that names a transmit noise
        // setup on this radio has a cleanup half even with no old settings,
        // and applyCleanup applies the setup (or the old settings) as a whole,
        // with what it says about the timing.
        if (capture.Conditioning != null || namesSetup)
        {
            if (applyCleanup != null)
            {
                var (applied, said) = applyCleanup();
                if (applied)
                {
                    changed = true;
                    if (!string.IsNullOrEmpty(said)) notes.Add(said);
                }
                else
                    notes.Add(Lexicon.Get("audio.micprofile.cleanup_needs_a_radio"));
            }
            else if (capture.Conditioning != null && applyConditioning(capture.Conditioning))
                changed = true;
            else
                notes.Add(Lexicon.Get("audio.micprofile.cleanup_needs_a_radio"));
        }

        string targetName = !string.IsNullOrEmpty(currentName) ? currentName : capture.DeviceName;
        if (capture.InputLevelPercent >= 0 && !string.IsNullOrEmpty(targetName))
        {
            var (levelChanged, whyNot) = setLevel(targetName, Math.Clamp(capture.InputLevelPercent, 0, 100),
                capture.BoostRecorded, capture.BoostDb);
            if (levelChanged) changed = true;
            if (whyNot != null)
                notes.Add(Lexicon.Get("audio.micprofile.level_not_set", ("reason", whyNot)));
        }

        return CaptureHalfResult.From(changed, notes);
    }

    #endregion

    /// <summary>
    /// The transmit noise half of applying a microphone on the connected radio
    /// (Sprint 49 Track H, item F): move its old settings into a named setup
    /// once (and save the microphone store), then apply the setup it names
    /// here. Returns what to say, or "" for nothing.
    /// </summary>
    /// <summary>
    /// A microphone's old cleanup settings, applied as the whole setup they are
    /// (Sprint 49 Track H2 repair round 1, item 4: the fallback roads speak the
    /// timing too). Returns the at-unkey sentence when it waits, else "".
    /// </summary>
    private static string ApplyOldCleanup(TxConditioningSettings conditioning) =>
        TxAudioConditioning.ApplySetup(TxNoiseSetupMigration.FromConditioning("", conditioning)).Timing == TxChangeTiming.AtUnkey
            ? Lexicon.Get("audio.denoise.tx.at_unkey") : "";

    private string ApplyTransmitNoiseSetup(MicrophoneProfile profile, string radioId)
    {
        var store = TxNoiseSetupStore.Default();
        if (store == null || store.PathFor(radioId) == null)
        {
            return profile.Capture?.Conditioning != null ? ApplyOldCleanup(profile.Capture.Conditioning) : "";
        }
        var said = new List<string>();
        var moved = TxNoiseSetupMigration.Migrate(profile, radioId, LiveRig?.RadioModel ?? "", store);
        if (moved.ProfileChanged)
        {
            var mics = GetMicProfilesCallback?.Invoke();
            if (mics != null && ReferenceEquals(mics.FindByName(profile.Name), profile)) SaveMicProfilesCallback?.Invoke(mics);
            if (moved.Outcome == TxNoiseMigrationOutcome.Created)
                said.Add(Lexicon.Get("audio.denoise.tx.setup_moved", ("setup", moved.SetupName)));
        }
        else if (moved.Outcome == TxNoiseMigrationOutcome.NotSaved && profile.Capture?.Conditioning != null)
        {
            // The setup could not be written: the old settings still apply, as they did before.
            return ApplyOldCleanup(profile.Capture.Conditioning);
        }
        string name = profile.NoiseSetupNameFor(radioId);
        var applied = TxAudioConditioning.ApplyNamedSetup(radioId, name, store);
        if (applied.Outcome == TxSetupApplyOutcome.Missing && applied.FirstTime)
            said.Add(Lexicon.Get("audio.denoise.tx.setup_missing", ("setup", name)));
        if (applied.Timing == TxChangeTiming.AtUnkey)
            said.Add(Lexicon.Get("audio.denoise.tx.at_unkey"));
        return string.Join(" ", said);
    }

    /// <summary>
    /// Save the live transmit noise state into the setup this microphone names
    /// on the connected radio, or into a new one named after the microphone,
    /// and point the microphone at it (Sprint 49 Track H, item F). The caller
    /// saves the microphone store afterwards, as it does for every other half.
    /// </summary>
    private void SaveTransmitNoiseSetup(MicrophoneProfile profile, string radioId)
    {
        var store = TxNoiseSetupStore.Default();
        if (store == null || store.PathFor(radioId) == null) return;
        string name = profile.NoiseSetupNameFor(radioId);
        if (string.IsNullOrEmpty(name)) name = profile.Name;
        if (!store.Save(radioId, TxAudioConditioning.CaptureSetup(name)).Succeeded) return;
        var binding = profile.FindSetupFor(radioId);
        if (binding == null)
        {
            binding = new RadioProfileReference { RadioId = radioId, RadioModel = LiveRig?.RadioModel ?? "" };
            profile.RadioSetups.Add(binding);
        }
        binding.NoiseSetupName = name;
    }
}
