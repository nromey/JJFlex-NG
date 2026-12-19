using System.Windows.Forms;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// #1429, the steps 6 to 8 repair round, repair 3 (the layers check's
/// blockers): a tuning or band layer's Escape puts back only what the layer
/// itself moved, only on the slice it opened on, and says "put back" only
/// when the radio acknowledges it. A refusal, here or at the radio, no
/// answer, a slice that moved since to a frequency the layer never asked
/// for, and a slice that is no longer the one the layer opened on are each
/// said as what they are. Codex's nine adverse cases and its same-position
/// replacement case live here as permanent tests, with its explicit
/// Shift+letter jump control.
/// </summary>
/// <remarks>
/// <para><b>Windowless, proved:</b> an MTA thread
/// (<see cref="NoiseReductionPerChannelTests.AssertWindowless"/>), an
/// uninitialized <see cref="MainWindow"/>, and
/// <see cref="TuningDoorTargetTests.Station"/>'s vendored radio on a fake
/// transport that writes nowhere: its replies are FlexLib's own reply parsing
/// of a reply line, and another client's tune is FlexLib's own status parsing.
/// The layers are the real ones, through
/// <see cref="KeyCommands.DoCommand(Keys, bool)"/>. <see cref="QuietRun"/>
/// diverts every earcon and utterance, and what would be said is read from
/// <see cref="ScreenReaderOutput.RecentMessages"/>.</para>
/// <para><b>What this cannot see:</b> a radio's real timing, and what a screen
/// reader does with a sentence said after the layer closed.</para>
/// </remarks>
public sealed class LayerEscapeTests : IDisposable
{
    private readonly VerbosityLevel _verbosityBefore;
    private readonly List<IDisposable> _owned = new();

    public LayerEscapeTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Assert.True(TestSettingsRoot.Isolated, "Refusing: " + TestSettingsRoot.Failure);
        Lexicon.Load(Lexicon.Partitions);
        _verbosityBefore = ScreenReaderOutput.CurrentVerbosity;
        ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Chatty;
    }

    public void Dispose()
    {
        ScreenReaderOutput.CurrentVerbosity = _verbosityBefore;
        foreach (var d in _owned) { try { d.Dispose(); } catch { } }
    }

    /// <summary>A station whose shown frequency is slice A's 14.100 MHz, with B on 21.200 MHz when <paramref name="twoSlices"/>.</summary>
    private TuningDoorTargetTests.Station NewStation(bool twoSlices = false)
    {
        var s = new TuningDoorTargetTests.Station(split: twoSlices);
        _owned.Add(s);
        s.Rig.ShowingXmitFrequency = false;
        s.Main.CurrentAudioConfig = new AudioOutputConfig { TuneDebounceEnabled = false };
        s.Tuning.ApplyStepSizes(1000, 10, speak: false);
        Assert.Equal(14_100_000UL, s.Rig.VirtualRXFrequency);
        return s;
    }

    private static KeyCommands Open(TuningDoorTargetTests.Station s, string layer)
    {
        var commands = new KeyCommands(new KeyCommandContext
        {
            GetRigControl = () => s.Rig,
            GetPower = () => true,
            GetMainWindow = () => s.Main,
        }, setDefault: true);
        commands.LayerWindowProbe = () => null;
        Press(commands, Keys.J | Keys.Control);
        Press(commands, layer == "T" ? Keys.T : Keys.B);
        Assert.NotNull(commands.LiveValueLayer);
        return commands;
    }

    /// <summary>The layer's own move: the coarse step up in T, a band up in B.</summary>
    private static void Move(KeyCommands commands, string layer) =>
        Press(commands, layer == "T" ? Keys.Up | Keys.Control : Keys.Up);

    private static void Press(KeyCommands commands, Keys k) => Assert.True(commands.DoCommand(k, fromDialog: false));

    private static string Pick(string layer, string tuning, string band) => layer == "T" ? tuning : band;

    private static string Closed(string layer) =>
        Lexicon.Get(Pick(layer, "settings.tuning_layer.closed", "settings.band_layer.closed"));

    private static string Restored(string layer) =>
        Lexicon.Get(Pick(layer, "settings.tuning_layer.restored", "settings.band_layer.restored"));

    private static string Nothing(string layer) =>
        Lexicon.Get(Pick(layer, "settings.tuning_layer.restored_nothing", "settings.band_layer.restored_nothing"));

    private static string Outcome(string key, string layer) => Lexicon.Get(key, ("closed", Closed(layer)));

    private static string? SpokenAfter(Action press)
    {
        string marker = "marker " + Guid.NewGuid().ToString("N");
        ScreenReaderOutput.Speak(marker, VerbosityLevel.Critical, true);
        Assert.Equal(marker, ScreenReaderOutput.RecentMessages.FirstOrDefault());
        press();
        string? first = ScreenReaderOutput.RecentMessages.FirstOrDefault();
        return first == marker ? null : first;
    }

    /// <summary>
    /// What is said after <paramref name="press"/>, waiting for it: the
    /// no-answer bound's continuation runs on the test host's scheduler, not
    /// inside the call that ran the bound out.
    /// </summary>
    private static string? SpokenAfterWaiting(Action press)
    {
        string marker = "marker " + Guid.NewGuid().ToString("N");
        ScreenReaderOutput.Speak(marker, VerbosityLevel.Critical, true);
        press();
        var until = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < until)
        {
            string? first = ScreenReaderOutput.RecentMessages.FirstOrDefault();
            if (first != marker) return first;
            Thread.Sleep(10);
        }
        return null;
    }

    /// <summary>Open, make the layer's own move, and have the radio acknowledge it.</summary>
    private static KeyCommands OpenAndMove(TuningDoorTargetTests.Station s, string layer)
    {
        var commands = Open(s, layer);
        Move(commands, layer);
        s.AnswerLastTune(ok: true);
        var tunes = s.Tunes();
        Assert.Single(tunes);
        Assert.NotEqual(14_100_000UL, tunes[0].Hz);
        return commands;
    }

    // ---------------- The positive case ----------------

    [Theory]
    [InlineData("T")]
    [InlineData("B")]
    public void Escape_puts_back_the_layer_s_own_move_and_says_so_when_the_radio_acknowledges(string layer)
    {
        var s = NewStation();
        var commands = OpenAndMove(s, layer);

        string? atEscape = SpokenAfter(() => Press(commands, Keys.Escape));
        Assert.Null(commands.LiveValueLayer);
        Assert.Null(atEscape);                                  // nothing claimed before the radio answers
        var tunes = s.Tunes();
        Assert.Equal(2, tunes.Count);
        Assert.Equal((0, 14_100_000UL), tunes[1]);

        Assert.Equal(Restored(layer), SpokenAfter(() => s.AnswerLastTune(ok: true)));
    }

    // ---------------- Codex's adverse cases ----------------

    [Theory]
    [InlineData("T")]
    [InlineData("B")]
    public void A_restore_the_radio_refuses_is_said_as_refused(string layer)
    {
        var s = NewStation();
        var commands = OpenAndMove(s, layer);
        Assert.Null(SpokenAfter(() => Press(commands, Keys.Escape)));
        Assert.Equal(Outcome("settings.layer_restore.refused", layer), SpokenAfter(() => s.AnswerLastTune(ok: false)));
    }

    [Theory]
    [InlineData("T")]
    [InlineData("B")]
    public void A_restore_with_no_answer_says_so_and_a_later_answer_is_still_said(string layer)
    {
        var s = NewStation();
        var commands = OpenAndMove(s, layer);
        Assert.Null(SpokenAfter(() => Press(commands, Keys.Escape)));
        Assert.Equal(Outcome("settings.layer_restore.no_answer", layer), SpokenAfterWaiting(s.ElapseWaits));
        Assert.Equal(Restored(layer), SpokenAfter(() => s.AnswerLastTune(ok: true)));
    }

    [Theory]
    [InlineData("T")]
    [InlineData("B")]
    public void A_restore_refused_here_writes_nothing_and_is_said_as_refused(string layer)
    {
        var s = NewStation();
        var commands = OpenAndMove(s, layer);
        s.Lock(0);                                              // another client locks the slice
        Assert.Equal(Outcome("settings.layer_restore.refused", layer), SpokenAfter(() => Press(commands, Keys.Escape)));
        Assert.Single(s.Tunes());
    }

    [Theory]
    [InlineData("T")]
    [InlineData("B")]
    public void Another_client_s_move_with_no_layer_move_is_left_alone(string layer)
    {
        var s = NewStation();
        var commands = Open(s, layer);
        s.Reports(0, 7.150);
        Assert.Equal(7_150_000UL, s.Rig.RXFrequency);
        Assert.Equal(Nothing(layer), SpokenAfter(() => Press(commands, Keys.Escape)));
        Assert.Empty(s.Tunes());
    }

    [Theory]
    [InlineData("T")]
    [InlineData("B")]
    public void Another_client_s_move_after_the_layer_s_own_is_left_alone_and_said(string layer)
    {
        var s = NewStation();
        var commands = OpenAndMove(s, layer);
        s.Reports(0, 7.150);
        Assert.Equal(7_150_000UL, s.Rig.RXFrequency);
        Assert.Equal(Outcome("settings.layer_restore.moved_elsewhere", layer), SpokenAfter(() => Press(commands, Keys.Escape)));
        Assert.Single(s.Tunes());
    }

    [Theory]
    [InlineData("T")]
    [InlineData("B")]
    public void A_changed_tuning_target_gets_nothing_written(string layer)
    {
        // Codex's wrong-target case: the frequency shown turns to the
        // transmit slice after the layer opened, with the receive position
        // unchanged.
        var s = NewStation(twoSlices: true);
        var commands = OpenAndMove(s, layer);
        s.Rig.ShowingXmitFrequency = true;
        Assert.Equal(Outcome("settings.layer_restore.target_changed", layer), SpokenAfter(() => Press(commands, Keys.Escape)));
        Assert.Single(s.Tunes());
    }

    [Theory]
    [InlineData("T")]
    [InlineData("B")]
    public void A_slice_replaced_at_the_same_position_gets_nothing_written(string layer)
    {
        var s = NewStation();
        var commands = OpenAndMove(s, layer);
        s.Replace(0, 7.150);
        Assert.Equal(0, s.Rig.RXVFO);
        Assert.Equal(Outcome("settings.layer_restore.target_changed", layer), SpokenAfter(() => Press(commands, Keys.Escape)));
        Assert.Single(s.Tunes());
    }

    [Fact]
    public void Steps_put_back_are_never_said_as_the_frequency_put_back()
    {
        var s = NewStation();
        var commands = OpenAndMove(s, "T");
        Press(commands, Keys.C);
        Press(commands, Keys.Up);
        Assert.NotEqual(1000, s.Tuning.CoarseTuneStep);
        s.Lock(0);
        string? said = SpokenAfter(() => Press(commands, Keys.Escape));
        Assert.Equal(1000, s.Tuning.CoarseTuneStep);
        Assert.Equal(Lexicon.Get("settings.tuning_layer.steps_restored") + " "
            + Outcome("settings.layer_restore.refused", "T"), said);
        Assert.Single(s.Tunes());
    }

    // ---------------- Repair 4: the band layer names the receive slice ----------------

    /// <summary>
    /// A split station with the transmit frequency showing: the frequency
    /// shown is slice B's 21.200 MHz, the receive slice is A at 14.100 MHz.
    /// </summary>
    private TuningDoorTargetTests.Station SplitShowingTransmit()
    {
        var s = new TuningDoorTargetTests.Station(split: true);
        _owned.Add(s);
        s.Main.CurrentAudioConfig = new AudioOutputConfig { TuneDebounceEnabled = false };
        typeof(MainWindow).GetField("_radioPowerOn", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(s.Main, true);
        Assert.True(s.Rig.ShowingXmitFrequency);
        Assert.Equal(21_200_000UL, s.Rig.VirtualRXFrequency);
        Assert.Equal(14_100_000UL, s.Rig.RXFrequency);
        return s;
    }

    [Fact]
    public void Under_split_a_60_metre_channel_step_is_put_back_on_the_receive_slice_it_moved()
    {
        var s = SplitShowingTransmit();
        var commands = Open(s, "B");
        Press(commands, Keys.C);
        Press(commands, Keys.Up);
        s.AnswerLastTune(ok: true);
        var step = s.Tunes().Single();
        Assert.Equal(0, step.Slice);                            // the channel step moves the receive slice
        Assert.InRange(step.Hz, 5_300_000UL, 5_410_000UL);

        Assert.Null(SpokenAfter(() => Press(commands, Keys.Escape)));
        var tunes = s.Tunes();
        Assert.Equal(2, tunes.Count);
        Assert.Equal((0, 14_100_000UL), tunes[1]);              // and Escape puts back that slice, not the transmit one
        Assert.Equal(Restored("B"), SpokenAfter(() => s.AnswerLastTune(ok: true)));
    }

    [Fact]
    public void Under_split_the_band_layer_s_band_step_moves_and_puts_back_the_receive_slice()
    {
        var s = SplitShowingTransmit();
        var commands = Open(s, "B");
        Press(commands, Keys.Up);
        s.AnswerLastTune(ok: true);
        var step = s.Tunes().Single();
        Assert.Equal(0, step.Slice);
        Assert.InRange(step.Hz, 18_068_000UL, 18_168_000UL);    // 20 m up to 17 m, as the Band field does

        Assert.Null(SpokenAfter(() => Press(commands, Keys.Escape)));
        Assert.Equal((0, 14_100_000UL), s.Tunes()[1]);
        Assert.Equal(Restored("B"), SpokenAfter(() => s.AnswerLastTune(ok: true)));
    }

    [Fact]
    public void The_channel_step_is_noted_as_the_window_s_own_tune()
    {
        string src = TuningDoorTargetTests.Source("JJFlexWpf", "MainWindow.xaml.cs");
        int at = src.IndexOf("public void SixtyMeterChannelNavigate(int direction)", StringComparison.Ordinal);
        Assert.True(at >= 0);
        string body = src.Substring(at, src.IndexOf("#endregion", at, StringComparison.Ordinal) - at);
        int refused = body.IndexOf("if (RigControl.TuneAdmittedHere == false)", StringComparison.Ordinal);
        int noted = body.IndexOf("_freqOutHandlers?.NoteOwnTune(stop.FrequencyHz);", StringComparison.Ordinal);
        Assert.True(refused >= 0 && noted > refused, "only an admitted channel stop is the window's own tune");
    }

    // ---------------- Repair round 2, repair 2: provenance, not numbers ----------------
    //
    // The layers recheck of repair round 1 (Codex's blocker 1): the layer kept
    // every number it had asked for, and a number is not proof the layer set
    // the frequency on the slice now. Its two reproductions, in both layers.

    [Theory]
    [InlineData("T")]
    [InlineData("B")]
    public void Another_client_s_move_back_to_an_earlier_step_of_the_layer_is_left_alone(string layer)
    {
        var s = NewStation();
        var commands = OpenAndMove(s, layer);
        Move(commands, layer);
        s.AnswerLastTune(ok: true);
        var tunes = s.Tunes();
        Assert.Equal(2, tunes.Count);
        Assert.NotEqual(tunes[0].Hz, tunes[1].Hz);

        // Another client steps back to the layer's first step.
        s.Reports(0, tunes[0].Hz / 1_000_000d);
        Assert.Equal(tunes[0].Hz, s.Rig.RXFrequency);

        Assert.Equal(Outcome("settings.layer_restore.moved_elsewhere", layer), SpokenAfter(() => Press(commands, Keys.Escape)));
        Assert.Equal(2, s.Tunes().Count);                       // nothing written over the other client's move
    }

    [Theory]
    [InlineData("T")]
    [InlineData("B")]
    public void Another_client_s_move_to_the_number_of_a_refused_step_is_left_alone(string layer)
    {
        var s = NewStation();
        var commands = Open(s, layer);
        Move(commands, layer);
        ulong asked = s.Tunes().Single().Hz;
        s.AnswerLastTune(ok: false);                            // the radio refuses the layer's step
        Assert.Equal(14_100_000UL, s.Rig.RXFrequency);

        s.Reports(0, asked / 1_000_000d);                       // another client tunes to that very number
        Assert.Equal(asked, s.Rig.RXFrequency);

        Assert.Equal(Outcome("settings.layer_restore.moved_elsewhere", layer), SpokenAfter(() => Press(commands, Keys.Escape)));
        Assert.Single(s.Tunes());                               // only the refused step, no restore
    }

    /// <summary>
    /// A refused request never counts as the layer's, even with no report
    /// from elsewhere: another door of ours (here the Ctrl+F box's tune) puts
    /// the slice on the number of the layer's refused step, and Escape leaves
    /// it. The reachability control for the fate check, which the report
    /// check otherwise stands in front of.
    /// </summary>
    [Theory]
    [InlineData("T")]
    [InlineData("B")]
    public void Another_door_s_tune_to_the_number_of_a_refused_step_is_not_the_layer_s(string layer)
    {
        var s = NewStation();
        var commands = Open(s, layer);
        Move(commands, layer);
        ulong asked = s.Tunes().Single().Hz;
        s.AnswerLastTune(ok: false);
        Assert.Equal(14_100_000UL, s.Rig.RXFrequency);

        s.Tuning.TuneTypedFrequency(asked);                     // not one of the layer's keys
        s.AnswerLastTune(ok: true);
        Assert.Equal(asked, s.Rig.RXFrequency);
        Assert.Equal(2, s.Tunes().Count);

        Assert.Equal(Outcome("settings.layer_restore.moved_elsewhere", layer), SpokenAfter(() => Press(commands, Keys.Escape)));
        Assert.Equal(2, s.Tunes().Count);
    }

    /// <summary>
    /// A step the radio refused leaves nothing to put back, and the refusal's
    /// own follow-up (the handler run again on the radio's number) is not a
    /// move from elsewhere: Escape says nothing changed.
    /// </summary>
    [Theory]
    [InlineData("T")]
    [InlineData("B")]
    public void A_refused_step_alone_leaves_nothing_to_put_back(string layer)
    {
        var s = NewStation();
        var commands = Open(s, layer);
        Move(commands, layer);
        s.AnswerLastTune(ok: false);
        Assert.Equal(14_100_000UL, s.Rig.RXFrequency);
        Assert.Equal(Nothing(layer), SpokenAfter(() => Press(commands, Keys.Escape)));
        Assert.Single(s.Tunes());
    }

    // ---------------- Repair round 3, repair 1: a status is never our own receipt ----------------
    //
    // The layers recheck of repair round 2 (Codex's blocker 1): a frequency
    // status equal to a request of ours still outstanding was taken as that
    // request's echo. The radio sends the tuning client only its
    // sequence-bearing reply and every OTHER client the status (MIGRATION.md
    // item 26, the 8600 bench of 2026-11-06), so a status is always a report
    // from elsewhere, whatever its number. Codex's six reproductions (three in
    // each layer), its two same-app reproductions and its 65-step ones.

    /// <summary>
    /// Replaces round 2's "The_echo_of_the_layer_s_own_pending_step_is_the_layer_s",
    /// which pinned the unsafe premise: another client's status at the number
    /// of the layer's own step, still unanswered, is that client's move, and
    /// Escape leaves it.
    /// </summary>
    [Theory]
    [InlineData("T")]
    [InlineData("B")]
    public void Another_client_s_report_of_the_layer_s_own_pending_number_is_a_move_from_elsewhere(string layer)
    {
        var s = NewStation();
        var commands = Open(s, layer);
        Move(commands, layer);
        ulong asked = s.Tunes().Single().Hz;
        s.Reports(0, asked / 1_000_000d);                       // another client takes the same step, ours unanswered yet
        Assert.Equal(asked, s.Rig.RXFrequency);

        Assert.Equal(Outcome("settings.layer_restore.moved_elsewhere", layer), SpokenAfter(() => Press(commands, Keys.Escape)));
        Assert.Single(s.Tunes());                               // nothing written over the other client's move
    }

    [Theory]
    [InlineData("T")]
    [InlineData("B")]
    public void Another_client_s_report_of_an_older_pending_step_after_a_newer_acknowledgement_is_a_move_from_elsewhere(string layer)
    {
        var s = NewStation();
        var commands = Open(s, layer);
        Move(commands, layer);
        Move(commands, layer);
        var tunes = s.Tunes();
        Assert.Equal(2, tunes.Count);
        Answer(s, 1, ok: true);                                 // the newer step answered, the older one not yet
        Assert.Equal(tunes[1].Hz, s.Rig.RXFrequency);

        s.Reports(0, tunes[0].Hz / 1_000_000d);                 // another client puts the slice on the older step's number
        Assert.Equal(tunes[0].Hz, s.Rig.RXFrequency);

        Assert.Equal(Outcome("settings.layer_restore.moved_elsewhere", layer), SpokenAfter(() => Press(commands, Keys.Escape)));
        Assert.Equal(2, s.Tunes().Count);
    }

    [Theory]
    [InlineData("T")]
    [InlineData("B")]
    public void An_earlier_visit_s_pending_step_never_masks_a_report_in_a_newer_visit(string layer)
    {
        var s = NewStation();
        var commands = Open(s, layer);
        Move(commands, layer);
        Move(commands, layer);
        Answer(s, 1, ok: true);                                 // the first step's answer never comes
        Press(commands, Keys.Return);                           // the first visit keeps its moves
        Assert.Null(commands.LiveValueLayer);
        var first = s.Tunes();
        Assert.Equal(2, first.Count);

        Press(commands, Keys.J | Keys.Control);
        Press(commands, layer == "T" ? Keys.T : Keys.B);
        Assert.NotNull(commands.LiveValueLayer);
        Press(commands, layer == "T" ? Keys.Down | Keys.Control : Keys.Down);
        s.AnswerLastTune(ok: true);
        Assert.Equal(first[0].Hz, s.Tunes()[2].Hz);             // the first step down lands on the old pending number
        Press(commands, layer == "T" ? Keys.Down | Keys.Control : Keys.Down);
        s.AnswerLastTune(ok: true);
        Assert.Equal(4, s.Tunes().Count);

        s.Reports(0, first[0].Hz / 1_000_000d);                 // another client puts it back on that number
        Assert.Equal(first[0].Hz, s.Rig.RXFrequency);

        Assert.Equal(Outcome("settings.layer_restore.moved_elsewhere", layer), SpokenAfter(() => Press(commands, Keys.Escape)));
        Assert.Equal(4, s.Tunes().Count);
    }

    /// <summary>
    /// A later tune of ours from another door (the typed box) means the layer
    /// no longer owns the frequency, even on the number of one of its own
    /// accepted steps: Codex's same-app reproduction.
    /// </summary>
    [Theory]
    [InlineData("T")]
    [InlineData("B")]
    public void Another_door_s_later_tune_means_the_layer_no_longer_owns_the_frequency(string layer)
    {
        var s = NewStation();
        var commands = OpenAndMove(s, layer);
        Move(commands, layer);
        s.AnswerLastTune(ok: true);
        var tunes = s.Tunes();
        Assert.Equal(2, tunes.Count);

        s.Tuning.TuneTypedFrequency(tunes[0].Hz);               // not one of the layer's keys
        s.AnswerLastTune(ok: true);
        Assert.Equal(tunes[0].Hz, s.Rig.RXFrequency);
        Assert.Equal(3, s.Tunes().Count);

        Assert.Equal(Outcome("settings.layer_restore.moved_elsewhere", layer), SpokenAfter(() => Press(commands, Keys.Escape)));
        Assert.Equal(3, s.Tunes().Count);
    }

    /// <summary>
    /// The door check on its own: the typed box takes the slice away and then
    /// back onto the layer's latest step, so the slice stands on the layer's
    /// latest request again, but the frequency there is the typed box's.
    /// </summary>
    [Theory]
    [InlineData("T")]
    [InlineData("B")]
    public void Another_door_s_tune_back_onto_the_layer_s_latest_step_is_still_not_the_layer_s(string layer)
    {
        var s = NewStation();
        var commands = OpenAndMove(s, layer);
        ulong step = s.Tunes()[0].Hz;
        s.Tuning.TuneTypedFrequency(7_150_000UL);
        s.AnswerLastTune(ok: true);
        s.Tuning.TuneTypedFrequency(step);
        s.AnswerLastTune(ok: true);
        Assert.Equal(step, s.Rig.RXFrequency);
        Assert.Equal(3, s.Tunes().Count);

        Assert.Equal(Outcome("settings.layer_restore.moved_elsewhere", layer), SpokenAfter(() => Press(commands, Keys.Escape)));
        Assert.Equal(3, s.Tunes().Count);
    }

    /// <summary>
    /// The positive control for the fate check: an accepted step, then a step
    /// the radio refused, leaves the slice on the accepted step, which is
    /// still the layer's own, so Escape puts back.
    /// </summary>
    [Theory]
    [InlineData("T")]
    [InlineData("B")]
    public void A_refused_later_step_leaves_the_earlier_accepted_step_the_layer_s(string layer)
    {
        var s = NewStation();
        var commands = OpenAndMove(s, layer);
        ulong accepted = s.Tunes()[0].Hz;
        Move(commands, layer);
        s.AnswerLastTune(ok: false);
        Assert.Equal(accepted, s.Rig.RXFrequency);

        Assert.Null(SpokenAfter(() => Press(commands, Keys.Escape)));
        var tunes = s.Tunes();
        Assert.Equal(3, tunes.Count);
        Assert.Equal((0, 14_100_000UL), tunes[2]);
        Assert.Equal(Restored(layer), SpokenAfter(() => s.AnswerLastTune(ok: true)));
    }

    /// <summary>
    /// Builder's choice (repair round 3): a status at the frequency already
    /// standing did not move the slice, so it is not a move from elsewhere and
    /// Escape still puts back. The radio repeats a slice's frequency in status
    /// lines that change something else.
    /// </summary>
    [Theory]
    [InlineData("T")]
    [InlineData("B")]
    public void A_report_of_the_frequency_already_standing_is_not_a_move(string layer)
    {
        var s = NewStation();
        var commands = OpenAndMove(s, layer);
        ulong step = s.Tunes()[0].Hz;
        s.Reports(0, step / 1_000_000d);                        // the same number again
        Assert.Equal(step, s.Rig.RXFrequency);

        Assert.Null(SpokenAfter(() => Press(commands, Keys.Escape)));
        Assert.Equal((0, 14_100_000UL), s.Tunes()[^1]);
        Assert.Equal(Restored(layer), SpokenAfter(() => s.AnswerLastTune(ok: true)));
    }

    /// <summary>
    /// Codex's 65-step reproduction: the oldest of 65 unanswered requests is
    /// dropped from the slice's bounded table. Its fate is then Unknown, and
    /// its late answer never leaves the copy the layer keeps Pending.
    /// </summary>
    [Theory]
    [InlineData("T")]
    [InlineData("B")]
    public void A_request_dropped_from_the_table_has_an_unknown_fate_and_its_late_answer_never_leaves_it_pending(string layer)
    {
        var s = NewStation();
        var commands = Open(s, layer);
        Move(commands, layer);
        var oldest = s.Rig.LastTuneRequestHere;
        Assert.NotNull(oldest);
        for (int i = 1; i < 65; i++)
            Press(commands, layer == "T" ? Keys.Up | Keys.Control : (i % 2 == 1 ? Keys.Down : Keys.Up));
        Assert.Equal(65, s.Tunes().Count);
        Assert.Equal("Unknown", oldest!.Fate.ToString());

        Answer(s, 0, ok: false);                                // its answer comes after all
        Assert.Equal("Unknown", oldest.Fate.ToString());
    }

    /// <summary>
    /// A request of Unknown fate never qualifies for a put-back: 65 tuning
    /// steps, every one after the first refused with the first step's number
    /// as the frequency the radio kept, so the slice stands on the first
    /// step's number while its request has been dropped unanswered.
    /// </summary>
    [Fact]
    public void A_request_of_unknown_fate_never_qualifies_for_a_put_back()
    {
        var s = NewStation();
        var commands = Open(s, "T");
        for (int i = 0; i < 65; i++) Move(commands, "T");
        var tunes = s.Tunes();
        Assert.Equal(65, tunes.Count);
        string kept = (tunes[0].Hz / 1_000_000d).ToString("F6", System.Globalization.CultureInfo.InvariantCulture);
        for (int i = 1; i < 65; i++) Answer(s, i, ok: false, body: kept);
        Assert.Equal(tunes[0].Hz, s.Rig.RXFrequency);

        Assert.Equal(Outcome("settings.layer_restore.moved_elsewhere", "T"), SpokenAfter(() => Press(commands, Keys.Escape)));
        Assert.Equal(65, s.Tunes().Count);
    }

    /// <summary>
    /// A connection fall settles every request still outstanding as Unknown,
    /// even when the slice object itself survives, and the layer's Escape
    /// then writes nothing.
    /// </summary>
    [Fact]
    public void A_connection_fall_settles_every_outstanding_request_as_unknown()
    {
        var s = NewStation();
        var commands = Open(s, "T");
        Move(commands, "T");
        var pending = s.Rig.LastTuneRequestHere;
        Assert.NotNull(pending);
        Assert.Equal("Pending", pending!.Fate.ToString());

        // The rig's own fall handling, as the radio's Connected falling runs
        // it; the fixture's slice objects survive it.
        typeof(FlexBase).GetMethod("dropTransmitWithConnection",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(s.Rig, new object[] { (Action<string, System.Diagnostics.TraceLevel>)((_, _) => { }) });
        Assert.Equal("Unknown", pending.Fate.ToString());
        Assert.Equal(Outcome("settings.layer_restore.target_changed", "T"), SpokenAfter(() => Press(commands, Keys.Escape)));
        Assert.Single(s.Tunes());
    }

    /// <summary>
    /// The radio answers the <paramref name="nth"/> <c>slice tune</c> written
    /// (from 0): success, or the refusal code with <paramref name="body"/>,
    /// which for a refusal is the frequency the radio kept.
    /// </summary>
    private static void Answer(TuningDoorTargetTests.Station s, int nth, bool ok, string body = "")
    {
        s.RunQueue();
        string[] lines;
        lock (s.R.Transport.Written) lines = s.R.Transport.Written.ToArray();
        string wire = lines.Where(l => l.Contains("|slice tune ", StringComparison.Ordinal)).ElementAt(nth);
        int seq = int.Parse(wire.Substring(0, wire.IndexOf('|')).TrimStart('C', 'D'), System.Globalization.CultureInfo.InvariantCulture);
        typeof(Flex.Smoothlake.FlexLib.Radio).GetMethod("ParseReply",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)!
            .Invoke(s.R.Radio, new object[] { "R" + seq + "|" + (ok ? "0" : "50000015") + "|" + body });
    }

    /// <summary>
    /// The positive controls for the provenance cases above: Escape pressed while the
    /// layer's own steps are still on their way, one or two of them, still
    /// puts the opening frequency back, because nothing but the layer has
    /// moved the slice.
    /// </summary>
    [Theory]
    [InlineData("T", 1)]
    [InlineData("T", 2)]
    [InlineData("B", 1)]
    [InlineData("B", 2)]
    public void Escape_before_the_layer_s_own_steps_are_answered_still_puts_back(string layer, int steps)
    {
        var s = NewStation();
        var commands = Open(s, layer);
        for (int i = 0; i < steps; i++) Move(commands, layer);
        Assert.Equal(steps, s.Tunes().Count);

        Assert.Null(SpokenAfter(() => Press(commands, Keys.Escape)));
        var tunes = s.Tunes();
        Assert.Equal(steps + 1, tunes.Count);
        Assert.Equal((0, 14_100_000UL), tunes[^1]);
        Assert.Equal(Restored(layer), SpokenAfter(() => s.AnswerLastTune(ok: true)));
    }

    // ---------------- Repair round 2, repair 3: the visit an answer belongs to ----------------
    //
    // The layers recheck of repair round 1 (Codex's blocker 2): Escape, then
    // the same layer opened again before the radio answers the put-back, and
    // the late answer said "layer closed" while the new visit was open.

    /// <summary>Escape with the put-back waiting, then open the same layer again on the same key table.</summary>
    private static void EscapeAndReopen(TuningDoorTargetTests.Station s, KeyCommands commands, string layer)
    {
        Assert.Null(SpokenAfter(() => Press(commands, Keys.Escape)));
        Assert.Null(commands.LiveValueLayer);
        Assert.Equal((0, 14_100_000UL), s.Tunes()[^1]);
        Press(commands, Keys.J | Keys.Control);
        Press(commands, layer == "T" ? Keys.T : Keys.B);
        Assert.NotNull(commands.LiveValueLayer);
    }

    [Theory]
    [InlineData("T")]
    [InlineData("B")]
    public void An_earlier_visit_s_late_acknowledgement_says_nothing_while_the_layer_is_open_again(string layer)
    {
        var s = NewStation();
        var commands = OpenAndMove(s, layer);
        EscapeAndReopen(s, commands, layer);
        var live = commands.LiveValueLayer;
        Assert.Null(SpokenAfter(() => s.AnswerLastTune(ok: true)));
        Assert.Same(live, commands.LiveValueLayer);             // the new visit is untouched
    }

    [Theory]
    [InlineData("T")]
    [InlineData("B")]
    public void An_earlier_visit_s_late_refusal_says_what_happened_but_never_that_the_layer_closed(string layer)
    {
        var s = NewStation();
        var commands = OpenAndMove(s, layer);
        EscapeAndReopen(s, commands, layer);
        string? said = SpokenAfter(() => s.AnswerLastTune(ok: false));
        Assert.Equal(Lexicon.Get("settings.layer_restore.refused", ("closed", "")).TrimEnd(), said);
        Assert.DoesNotContain(Closed(layer), said!, StringComparison.OrdinalIgnoreCase);
        Assert.NotNull(commands.LiveValueLayer);
    }

    [Theory]
    [InlineData("T")]
    [InlineData("B")]
    public void An_earlier_visit_s_no_answer_says_what_happened_but_never_that_the_layer_closed(string layer)
    {
        var s = NewStation();
        var commands = OpenAndMove(s, layer);
        EscapeAndReopen(s, commands, layer);
        string? said = SpokenAfterWaiting(s.ElapseWaits);
        Assert.Equal(Lexicon.Get("settings.layer_restore.no_answer", ("closed", "")).TrimEnd(), said);
        Assert.DoesNotContain(Closed(layer), said!, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The control: once the newer visit has closed too, the earlier visit's
    /// late answer says the layer closed, which is true again.
    /// </summary>
    [Theory]
    [InlineData("T")]
    [InlineData("B")]
    public void An_earlier_visit_s_late_answer_after_the_newer_visit_closed_says_the_layer_closed(string layer)
    {
        var s = NewStation();
        var commands = OpenAndMove(s, layer);
        EscapeAndReopen(s, commands, layer);
        Press(commands, Keys.Return);                           // the newer visit keeps and closes
        Assert.Null(commands.LiveValueLayer);
        Assert.Equal(Restored(layer), SpokenAfter(() => s.AnswerLastTune(ok: true)));
    }

    /// <summary>
    /// Checked again when the window delivers it, as the typed entry is: a
    /// put-back answered after the window's radio is no longer the rig the
    /// layer opened on says nothing.
    /// </summary>
    [Theory]
    [InlineData("T")]
    [InlineData("B")]
    public void A_late_answer_for_a_radio_the_window_no_longer_holds_is_not_said(string layer)
    {
        var s = NewStation();
        var commands = OpenAndMove(s, layer);
        Assert.Null(SpokenAfter(() => Press(commands, Keys.Escape)));
        var other = new ReportingRadio();
        _owned.Add(other);
        s.Main.RigControl = other.Rig;
        Assert.Null(SpokenAfter(() => s.AnswerLastTune(ok: true)));
    }

    // ---------------- Repair round 3, repair 2: a late success after "no answer" ----------------
    //
    // The layers recheck of repair round 2 (Codex's blocker 2): an earlier
    // visit's put-back said "No answer from the radio yet", the layer was open
    // again, and the radio's late acknowledgement said nothing, so the
    // uncertainty the operator heard never ended.

    [Theory]
    [InlineData("T")]
    [InlineData("B")]
    public void An_earlier_visit_s_late_success_after_no_answer_is_said_while_the_layer_is_open_again(string layer)
    {
        var s = NewStation();
        var commands = OpenAndMove(s, layer);
        EscapeAndReopen(s, commands, layer);
        var live = commands.LiveValueLayer;
        Assert.Equal(Lexicon.Get("settings.layer_restore.no_answer", ("closed", "")).TrimEnd(), SpokenAfterWaiting(s.ElapseWaits));

        string? said = SpokenAfter(() => s.AnswerLastTune(ok: true));
        Assert.Equal(Lexicon.Get("settings.layer_restore.back_after_no_answer"), said);
        Assert.DoesNotContain(Closed(layer), said!, StringComparison.OrdinalIgnoreCase);
        Assert.Same(live, commands.LiveValueLayer);             // the new visit is untouched
        Assert.Equal(14_100_000UL, s.Rig.RXFrequency);
    }

    /// <summary>
    /// The control: the same late success, said while no newer visit is open
    /// any more, is the layer's own restored sentence, which says it closed.
    /// </summary>
    [Theory]
    [InlineData("T")]
    [InlineData("B")]
    public void An_earlier_visit_s_late_success_after_no_answer_and_the_newer_visit_closed_says_the_layer_closed(string layer)
    {
        var s = NewStation();
        var commands = OpenAndMove(s, layer);
        EscapeAndReopen(s, commands, layer);
        Assert.Equal(Lexicon.Get("settings.layer_restore.no_answer", ("closed", "")).TrimEnd(), SpokenAfterWaiting(s.ElapseWaits));
        Press(commands, Keys.Return);
        Assert.Null(commands.LiveValueLayer);
        Assert.Equal(Restored(layer), SpokenAfter(() => s.AnswerLastTune(ok: true)));
    }

    // ---------------- Repair round 4, repair 1: a pending return to the opening frequency ----------------
    //
    // The layers recheck of repair round 3 (Codex's blocker): an acknowledged
    // step away, a step back to the opening frequency, and Escape before that
    // step's reply. The optimistic frequency equals the opening one, so Escape
    // said "No tuning changes made" (or "No band changes made") and sent
    // nothing, and a refusal of the return then left the radio on the first
    // step. Escape may say unchanged or restored only when the radio is known
    // to be back: it now waits on the return's own answer, and never writes it
    // a second time. The band layer needs band memory on, so its step down
    // returns to the saved opening frequency rather than the band's centre.

    /// <summary>
    /// A station for the round trip: the band layer with band memory on, so
    /// Down after Up recalls the opening 14.100 MHz.
    /// </summary>
    private TuningDoorTargetTests.Station RoundTripStation(string layer)
    {
        var s = NewStation();
        if (layer == "B")
        {
            s.Tuning.BandMemoryEnabled = true;
            s.Tuning.BandMem = new BandMemory();
        }
        return s;
    }

    /// <summary>The layer's own step back: the coarse step down in T, a band down in B.</summary>
    private static void MoveBack(KeyCommands commands, string layer) =>
        Press(commands, layer == "T" ? Keys.Down | Keys.Control : Keys.Down);

    /// <summary>
    /// Open, step away (acknowledged), and step back to the opening frequency,
    /// with the return still unanswered: two <c>slice tune</c> lines, the
    /// second to 14.100 MHz, and the first step's frequency returned.
    /// </summary>
    private static (KeyCommands Commands, ulong Away) StepAwayAndBackPending(TuningDoorTargetTests.Station s, string layer)
    {
        var commands = OpenAndMove(s, layer);
        ulong away = s.Tunes()[0].Hz;
        MoveBack(commands, layer);
        var tunes = s.Tunes();
        Assert.Equal(2, tunes.Count);
        Assert.Equal((0, 14_100_000UL), tunes[1]);              // the precondition: the step back IS to the opening frequency
        Assert.Equal(14_100_000UL, s.Rig.RXFrequency);          // optimistic: what the old shortcut read
        Assert.Equal(away, (ulong)Math.Round(s.Slices[0].Freq * 1_000_000d));   // the radio's last word: still away
        return (commands, away);
    }

    [Theory]
    [InlineData("T")]
    [InlineData("B")]
    public void A_pending_return_to_the_opening_frequency_waits_for_its_answer_and_an_acceptance_is_said(string layer)
    {
        var s = RoundTripStation(layer);
        var (commands, _) = StepAwayAndBackPending(s, layer);

        string? atEscape = SpokenAfter(() => Press(commands, Keys.Escape));
        Assert.Null(commands.LiveValueLayer);
        Assert.Null(atEscape);                                  // nothing claimed before the return is answered
        Assert.Equal(2, s.Tunes().Count);                       // and never written a second time

        Assert.Equal(Restored(layer), SpokenAfter(() => s.AnswerLastTune(ok: true)));
        Assert.Equal(14_100_000UL, s.Rig.RXFrequency);
        Assert.Equal(2, s.Tunes().Count);
    }

    /// <summary>Codex's T and B reproductions: the return refused after Escape.</summary>
    [Theory]
    [InlineData("T")]
    [InlineData("B")]
    public void A_pending_return_to_the_opening_frequency_refused_after_escape_is_said_as_refused(string layer)
    {
        var s = RoundTripStation(layer);
        var (commands, away) = StepAwayAndBackPending(s, layer);

        Assert.Null(SpokenAfter(() => Press(commands, Keys.Escape)));
        Assert.Equal(2, s.Tunes().Count);

        Assert.Equal(Outcome("settings.layer_restore.refused", layer), SpokenAfter(() => s.AnswerLastTune(ok: false)));
        Assert.Equal(away, s.Rig.RXFrequency);                  // the radio stayed on the first step, as said
        Assert.Equal(2, s.Tunes().Count);
    }

    [Theory]
    [InlineData("T")]
    [InlineData("B")]
    public void A_pending_return_to_the_opening_frequency_with_no_answer_says_so_and_a_later_answer_is_still_said(string layer)
    {
        var s = RoundTripStation(layer);
        var (commands, _) = StepAwayAndBackPending(s, layer);

        Assert.Null(SpokenAfter(() => Press(commands, Keys.Escape)));
        Assert.Equal(Outcome("settings.layer_restore.no_answer", layer), SpokenAfterWaiting(s.ElapseWaits));
        Assert.Equal(2, s.Tunes().Count);                       // no answer is never a reason to write again

        Assert.Equal(Restored(layer), SpokenAfter(() => s.AnswerLastTune(ok: true)));
        Assert.Equal(14_100_000UL, s.Rig.RXFrequency);
        Assert.Equal(2, s.Tunes().Count);
    }

    /// <summary>
    /// Both steps still on their way when Escape is pressed: the return is
    /// the layer's latest request, so Escape waits on it and writes nothing.
    /// </summary>
    [Theory]
    [InlineData("T")]
    [InlineData("B")]
    public void A_round_trip_with_both_steps_pending_waits_for_the_return_s_answer(string layer)
    {
        var s = RoundTripStation(layer);
        var commands = Open(s, layer);
        Move(commands, layer);
        MoveBack(commands, layer);
        var tunes = s.Tunes();
        Assert.Equal(2, tunes.Count);
        Assert.Equal((0, 14_100_000UL), tunes[1]);

        Assert.Null(SpokenAfter(() => Press(commands, Keys.Escape)));
        Assert.Equal(2, s.Tunes().Count);
        Answer(s, 0, ok: true);                                 // the step away, then the return
        Assert.Equal(Restored(layer), SpokenAfter(() => Answer(s, 1, ok: true)));
        Assert.Equal(14_100_000UL, s.Rig.RXFrequency);
    }

    /// <summary>
    /// The control: the return acknowledged BEFORE Escape is a known round
    /// trip. Nothing more is written, and the layer says it changed nothing.
    /// </summary>
    [Theory]
    [InlineData("T")]
    [InlineData("B")]
    public void An_acknowledged_round_trip_writes_nothing_more_and_says_nothing_changed(string layer)
    {
        var s = RoundTripStation(layer);
        var (commands, _) = StepAwayAndBackPending(s, layer);
        s.AnswerLastTune(ok: true);

        Assert.Equal(Nothing(layer), SpokenAfter(() => Press(commands, Keys.Escape)));
        Assert.Equal(2, s.Tunes().Count);
        Assert.Equal(14_100_000UL, s.Rig.RXFrequency);
    }

    /// <summary>
    /// An Unknown fate at the opening frequency is not "unchanged" either: a
    /// step away, a step back to the opening frequency, and 64 more steps
    /// every one refused with the opening frequency as the number the radio
    /// kept. The return has been dropped from the table unanswered, so its
    /// fate is Unknown; the slice reads the opening frequency, but nothing the
    /// layer did is known to have put it there.
    /// </summary>
    [Fact]
    public void A_return_of_unknown_fate_at_the_opening_frequency_is_not_said_as_unchanged()
    {
        var s = RoundTripStation("T");
        var commands = Open(s, "T");
        Move(commands, "T");
        MoveBack(commands, "T");
        var back = s.Rig.LastTuneRequestHere;
        Assert.NotNull(back);
        Assert.Equal(14_100_000UL, back!.Hz);
        for (int i = 0; i < 64; i++) Move(commands, "T");
        Assert.Equal(66, s.Tunes().Count);
        Assert.Equal("Unknown", back.Fate.ToString());
        for (int i = 2; i < 66; i++) Answer(s, i, ok: false, body: "14.100000");
        Assert.Equal(14_100_000UL, s.Rig.RXFrequency);

        Assert.Equal(Outcome("settings.layer_restore.moved_elsewhere", "T"), SpokenAfter(() => Press(commands, Keys.Escape)));
        Assert.Equal(66, s.Tunes().Count);
    }

    // FlexBase.AwaitAnswerTo, the wait on a request already made, directly.

    /// <summary>One tuning-layer step, its request, and the answers told for it so far.</summary>
    private static (FlexBase.TuneRequest Request, List<string> Told) OneStep(TuningDoorTargetTests.Station s)
    {
        var commands = Open(s, "T");
        Move(commands, "T");
        var request = s.Rig.LastTuneRequestHere;
        Assert.NotNull(request);
        return (request!, new List<string>());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Awaiting_a_request_already_answered_tells_its_answer_at_once_and_only_once(bool ok)
    {
        var s = NewStation();
        var (request, told) = OneStep(s);
        s.AnswerLastTune(ok);
        Assert.Equal(ok ? "Accepted" : "Refused", request.Fate.ToString());

        Assert.True(s.Rig.AwaitAnswerTo(request, (answer, _) => told.Add(answer.ToString())));
        Assert.Equal(new[] { ok ? "Accepted" : "Refused" }, told);
        s.ElapseWaits();
        Thread.Sleep(50);                                       // a bound's continuation, had one been started
        Assert.Single(told);
        Assert.Single(s.Tunes());                               // nothing sent
    }

    [Fact]
    public void Awaiting_a_pending_request_tells_its_own_reply_and_sends_nothing()
    {
        var s = NewStation();
        var (request, told) = OneStep(s);

        Assert.True(s.Rig.AwaitAnswerTo(request, (answer, tune) => told.Add(answer + " " + tune.Hz)));
        Assert.Empty(told);
        Assert.Single(s.Tunes());
        s.AnswerLastTune(ok: true);
        Assert.Equal(new[] { "Accepted " + request.Hz }, told);
        Assert.Single(s.Tunes());
    }

    [Fact]
    public void A_request_that_is_not_the_slice_s_latest_or_already_awaited_cannot_be_awaited()
    {
        var s = NewStation();
        var commands = Open(s, "T");
        Move(commands, "T");
        var first = s.Rig.LastTuneRequestHere!;
        Move(commands, "T");
        var second = s.Rig.LastTuneRequestHere!;
        var told = new List<string>();

        Assert.False(s.Rig.AwaitAnswerTo(first, (answer, _) => told.Add("first " + answer)));
        Assert.True(s.Rig.AwaitAnswerTo(second, (answer, _) => told.Add("second " + answer)));
        Assert.False(s.Rig.AwaitAnswerTo(second, (answer, _) => told.Add("again " + answer)));
        Answer(s, 0, ok: true);
        Answer(s, 1, ok: false);
        Assert.Equal(new[] { "second Refused" }, told);
        Assert.Equal(2, s.Tunes().Count);
    }

    // ---------------- Controls ----------------

    [Theory]
    [InlineData("T")]
    [InlineData("B")]
    public void An_explicit_slice_jump_keeps_the_first_slice_s_move_and_puts_back_the_second(string layer)
    {
        var s = NewStation(twoSlices: true);
        var commands = OpenAndMove(s, layer);
        Press(commands, Keys.B | Keys.Shift);
        Assert.Equal(1, s.Rig.RXVFO);
        Assert.Equal(21_200_000UL, s.Rig.VirtualRXFrequency);
        Move(commands, layer);
        s.AnswerLastTune(ok: true);
        Assert.Null(SpokenAfter(() => Press(commands, Keys.Escape)));
        var tunes = s.Tunes();
        Assert.Equal(3, tunes.Count);
        Assert.Equal(1, tunes[1].Slice);
        Assert.Equal((1, 21_200_000UL), tunes[2]);
        Assert.Equal(1, tunes.Count(t => t.Slice == 0));        // the first slice's move is kept
        Assert.Equal(Restored(layer), SpokenAfter(() => s.AnswerLastTune(ok: true)));
    }

    [Theory]
    [InlineData("T")]
    [InlineData("B")]
    public void Enter_keeps_the_move_and_writes_nothing_more(string layer)
    {
        var s = NewStation();
        var commands = OpenAndMove(s, layer);
        Press(commands, Keys.Return);
        Assert.Null(commands.LiveValueLayer);
        Assert.Single(s.Tunes());
    }
}
