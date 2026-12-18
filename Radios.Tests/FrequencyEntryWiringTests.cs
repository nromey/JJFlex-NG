using System;
using System.IO;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// #1429 step 3: how the window hands the Frequency field's keys to a
    /// typed change (<see cref="FrequencyFieldEntry"/>, whose rules
    /// <see cref="FrequencyFieldEntryTests"/> holds). Read from source,
    /// because the handlers take a WPF key event and this suite builds no
    /// window. Each of the three blockers Codex's check of #1414 found has its
    /// own test here, beside the rule test that holds its behaviour.
    /// </summary>
    /// <remarks>
    /// None of this replaces typing a frequency on a real build; the press
    /// list is in the build report.
    /// </remarks>
    public sealed class FrequencyEntryWiringTests
    {
        private static string Read(params string[] parts) =>
            File.ReadAllText(Path.Combine(IntegrationPassTree.Root, Path.Combine(parts))).Replace("\r\n", "\n");

        private static string Handlers => Read("JJFlexWpf", "FreqOutHandlers.cs");
        private static string Main => Read("JJFlexWpf", "MainWindow.xaml.cs");

        private static string AdjustFreq =>
            SourceMember.CSharpBlock(Handlers, "public void AdjustFreq(FrequencyDisplay.DisplayField field, KeyEventArgs e)");

        /// <summary>
        /// Blocker one: an abandoned digit joined the next number. No buffer
        /// of typed characters exists any more; a digit goes to the entry,
        /// which overtypes the frequency, and only a digit does.
        /// </summary>
        [Fact]
        public void Blocker_one_a_digit_goes_to_the_entry_and_nothing_keeps_typed_characters()
        {
            string body = AdjustFreq;
            int digit = body.IndexOf("if (ch >= '0' && ch <= '9')\n        {\n            Entry.Digit(posInField, ch);", StringComparison.Ordinal);
            Assert.True(digit >= 0, "a digit on the Frequency field no longer goes to the typed change");
            Assert.Equal(1, body.Split("Entry.Digit(").Length - 1);
            string all = Handlers;
            Assert.DoesNotContain("_quickTypeBuffer", all);
            Assert.DoesNotContain("_inQuickType", all);
            Assert.DoesNotContain("HandleQuickTypeKey", all);
            Assert.DoesNotContain("EnterFreqDigit", all);
        }

        /// <summary>
        /// Blocker two: a first Escape closed an open Home field group and left
        /// the entry pending. The window's Escape rule asks one question, a
        /// number pending on the focused slice-row field, and the Frequency
        /// entry is part of it.
        /// </summary>
        [Fact]
        public void Blocker_two_Escape_reaches_a_pending_entry_before_an_open_field_group()
        {
            Assert.Contains("!(FreqOut.IsKeyboardFocusWithin && _freqOutHandlers?.SliceRowEntryPending == true) &&", Main);
            Assert.Contains("internal bool SliceRowEntryPending => OffsetSizeBeingTyped || FrequencyEntryPending;", Handlers);
            Assert.Contains("internal bool FrequencyEntryPending => _entry?.Pending == true;", Handlers);
            string body = AdjustFreq;
            Assert.Contains("if (key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None && Entry.Escape())", body);
            Assert.Contains("if (key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None && Entry.Enter())", body);
        }

        /// <summary>
        /// Blocker three: bare F was swallowed as a letter of the number. The
        /// entry takes no letter at all; F during a typed change reports what
        /// is typed and where the radio is.
        /// </summary>
        [Fact]
        public void Blocker_three_F_is_never_taken_into_the_number()
        {
            string body = AdjustFreq;
            int f = body.IndexOf("else if (ch == 'F' && Keyboard.Modifiers == ModifierKeys.None)", StringComparison.Ordinal);
            Assert.True(f >= 0);
            string branch = SourceMember.CSharpAt(body, f);
            Assert.Contains("_entry?.Report() is string report", branch);
            Assert.Contains("_window.SpeakFrequency();", branch);
            string entry = Read("Radios", "FrequencyFieldEntry.cs");
            Assert.Contains("if (digit < '0' || digit > '9') return;", entry);
        }

        [Fact]
        public void A_tuning_key_during_an_entry_sends_its_one_tune_through_the_entry()
        {
            string step = SourceMember.CSharpBlock(Handlers, "public void TuneByStep(bool coarse, int direction, FlexBase.TuneTarget target = FlexBase.TuneTarget.Shown)");
            int entry = step.IndexOf("if (target == FlexBase.TuneTarget.Shown && _entry?.TuningKey(direction > 0 ? step : -step) == true) return;", StringComparison.Ordinal);
            int tune = step.IndexOf("TuneFreq(direction > 0", StringComparison.Ordinal);
            Assert.True(entry >= 0 && tune > entry, "the tuning chords tune from the radio during a typed change");
            Assert.Contains("if (!Entry.TuningKey(-(long)step)) TuneFreq(unchecked((ulong)(-(long)step)));", AdjustFreq);
        }

        [Fact]
        public void The_poll_watches_the_entry_and_leaves_its_working_copy_on_screen()
        {
            string show = SourceMember.CSharpBlock(Main, "private void ShowFrequency()");
            int watch = show.IndexOf("_freqOutHandlers?.WatchFrequencyEntry();", StringComparison.Ordinal);
            int suppress = show.IndexOf("_freqOutHandlers.FrequencyEntryPending", StringComparison.Ordinal);
            Assert.True(watch >= 0 && suppress > watch, "the poll writes the radio's frequency over a typed change");
        }

        [Fact]
        public void The_entry_follows_the_caret_and_leaving_the_field_cancels_it()
        {
            Assert.Contains("FreqOut.FrequencyPlaceRested += place => _freqOutHandlers?.FrequencyPlaceRested(place);", Main);
            string display = Read("JJFlexWpf", "Controls", "FrequencyDisplay.xaml.cs");
            Assert.Contains("FrequencyPlaceRested?.Invoke(offset);", SourceMember.CSharpBlock(display, "private void NoteFrequencyPlace()"));
            string left = SourceMember.CSharpBlock(Handlers, "public void FieldLeft(string fromKey, string? toKey)");
            Assert.Contains("_entry.FieldLeft();", left);
            // Leaving ends amounts whether or not a change is pending (Q6,
            // repair round 1): the call is not behind the pending question.
            Assert.DoesNotContain("|| !FrequencyEntryPending) return;", left);
        }

        /// <summary>
        /// Step 4's wiring: Delete carries the key's auto-repeat flag (a held
        /// key is never the second press), every other key breaks a double
        /// press, the double-tap tolerance is the operator's, the clunk is
        /// silent when the typing sound is Off, and the cleared field reads its
        /// text as the Ctrl+F box does.
        /// </summary>
        [Fact]
        public void Delete_and_Backspace_reach_the_entry_with_what_it_needs()
        {
            string body = AdjustFreq;
            Assert.Contains("Entry.Delete(posInField, e.IsRepeat);", body);
            Assert.Contains("Entry.Backspace(posInField);", body);
            // One rule for what breaks a double press, on the field's route
            // and the row's notice alike (repair round 2).
            Assert.Contains("if (BreaksDoubleDelete(key)) _entry?.OtherKey();", body);
            Assert.Contains("internal static bool BreaksDoubleDelete(Key key) => key != Key.Delete && !IsModifierOnly(key);", Handlers);
            int other = body.IndexOf("_entry?.OtherKey();", StringComparison.Ordinal);
            Assert.True(other < body.IndexOf("Entry.Delete(", StringComparison.Ordinal));
            string all = Handlers;
            // The operator's tolerance is the entry's own default, so the
            // handler file keeps no tolerance read (FilterEdgeGrabTests holds
            // the retired bracket double tap to that).
            Assert.DoesNotContain("DoubleTapMs =", all);
            Assert.Contains("public Func<int> DoubleTapMs { get; init; } = () => AccessibilityConfig.Current.DoubleTapToleranceMs;",
                Read("Radios", "FrequencyFieldEntry.cs"));
            Assert.Contains("if (TypingSound != TypingSoundMode.Off) EarconPlayer.FrequencyClunkTone();", all);
            Assert.Contains("ClearSound = () => EarconPlayer.FrequencyClearTone(),", all);
            // One reader since step 6 (TypedFrequencyTests holds the rest).
            Assert.Contains("ReadTyped = text => Radios.TypedFrequency.TryRead(text, out ulong hz) ? hz : null", all);
            Assert.Contains("if (Entry.NavigationKey()) e.Handled = true;", body);
        }

        /// <summary>
        /// Step 5's wiring: plus and minus reach the entry as amounts, and
        /// underscore is Shift with the minus key by the raw key (a shifted
        /// minus has no character here); the step multiplier is gone, and a
        /// connect turns amounts off (Q6).
        /// </summary>
        [Fact]
        public void Plus_minus_and_underscore_are_amounts_and_the_multiplier_is_gone()
        {
            string body = AdjustFreq;
            Assert.Contains("if (ch == '+') { Entry.Plus(); e.Handled = true; return; }", body);
            Assert.Contains("if (ch == '-') { Entry.Minus(); e.Handled = true; return; }", body);
            Assert.Contains("if (key == Key.OemMinus && Keyboard.Modifiers == ModifierKeys.Shift)", body);
            Assert.Contains("Entry.Underscore();", body);
            Assert.Contains("ulong step = baseStep;", body);
            string all = Handlers;
            Assert.DoesNotContain("_stepMultiplier", all);
            Assert.DoesNotContain("_inStepEntry", all);
            Assert.DoesNotContain("_stepBuffer", all);
            string connected = SourceMember.CSharpBlock(all, "public void FrequencyEntryConnected()");
            Assert.Contains("_entry?.AmountsOff();", connected);
            // A change typed for the connection that went ends first, with words (repair round 1).
            Assert.True(connected.IndexOf("_entry?.Watch();", StringComparison.Ordinal) is int w && w >= 0
                && w < connected.IndexOf("_entry?.AmountsOff();", StringComparison.Ordinal));
            string power = Main;
            int reset = power.IndexOf("if (wasOff) FreqOut.ResetFrequencyPlace();", StringComparison.Ordinal);
            int off = power.IndexOf("if (wasOff) _freqOutHandlers?.FrequencyEntryConnected();", StringComparison.Ordinal);
            Assert.True(reset >= 0 && off > reset, "a connect no longer turns amounts off");
        }

        [Fact]
        public void The_two_sounds_are_embedded_and_catalogued()
        {
            string project = Read("JJFlexWpf", "JJFlexWpf.csproj");
            Assert.Contains("Include=\"Resources\\Sounds\\clear-field.wav\" LogicalName=\"JJFlexWpf.Sounds.clear-field.wav\"", project);
            Assert.True(File.Exists(Path.Combine(IntegrationPassTree.Root, "JJFlexWpf", "Resources", "Sounds", "clear-field.wav")));
            string player = Read("JJFlexWpf", "EarconPlayer.cs");
            Assert.Contains("internal const string FrequencyClunkResource = \"JJFlexWpf.Sounds.click.wav\";", player);
            Assert.Contains("_frequencyClearSound = LoadEmbeddedSound(FrequencyClearResource);", player);
            Assert.Contains("[Earcon(\"Frequency digit cleared\", EarconCategory.TuningAndFilters", player);
            Assert.Contains("[Earcon(\"Frequency cleared for entry\", EarconCategory.TuningAndFilters", player);
        }

        [Fact]
        public void The_apply_pause_is_read_from_the_settings_and_the_typed_tune_waits_for_the_radio()
        {
            string all = Handlers;
            Assert.Contains("PauseMs = () => _window.CurrentAudioConfig?.FrequencyApplyPauseMs ?? Radios.FrequencyApplyPause.DefaultMs,", all);
            Assert.Contains("Apply = hz => SendTypedTune(hz, FlexBase.TuneTarget.Shown),", all);
            string send = SourceMember.CSharpBlock(all, "private void SendTypedTune(ulong freqHz, FlexBase.TuneTarget target)");
            Assert.Contains("rig.TuneAwaitingAnswer(freqHz, target,", send);
        }
    }
}
