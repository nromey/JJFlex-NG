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

    /// <summary>
    /// The radio's echo of the layer's own step, while that step is still
    /// outstanding, is the answer to it and not a move from elsewhere: Escape
    /// still puts back.
    /// </summary>
    [Theory]
    [InlineData("T")]
    [InlineData("B")]
    public void The_echo_of_the_layer_s_own_pending_step_is_the_layer_s(string layer)
    {
        var s = NewStation();
        var commands = Open(s, layer);
        Move(commands, layer);
        ulong asked = s.Tunes().Single().Hz;
        s.Reports(0, asked / 1_000_000d);                       // the radio reports our own step, unanswered yet
        Assert.Equal(asked, s.Rig.RXFrequency);

        Assert.Null(SpokenAfter(() => Press(commands, Keys.Escape)));
        var tunes = s.Tunes();
        Assert.Equal(2, tunes.Count);
        Assert.Equal((0, 14_100_000UL), tunes[1]);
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
