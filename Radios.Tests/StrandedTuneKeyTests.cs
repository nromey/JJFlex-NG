using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Flex.Smoothlake.FlexLib;
using Xunit;
using static Radios.Tests.ListenbackRoundTwoTests;

// LEXICON_SCANNER_EXEMPT: the pins below quote source lines, escaped quotes and
// all, so the scanner would read each as a call with a mangled key.

namespace Radios.Tests;

/// <summary>
/// #1452: another client's refused `xmit 0` or `transmit tune 0` makes the
/// radio broadcast `transmit tune=0`. The radio stops the tune tone and keeps
/// OUR transmitter keyed (interlock TRANSMITTING, source TUNE, our handle), in
/// the slice's mode with the microphone path live. That fall is a STRANDED
/// KEY, not the end of our tune: no tuneResult, no TuneCarrierFell, until the
/// interlock lets go.
/// </summary>
/// <remarks>
/// The real FlexBase on the vendor radio fixture, hearing the radio's property
/// changes as a connection wires it, with the status lines the 8600 sent
/// (for-claude/2026-12-17-research-1452-tune-status.md and
/// 2026-12-17-1452-measurements-bench.md). What these cannot see is a radio:
/// that `transmit tune 0` ends a stranded key on the 8600 was measured (M1).
/// </remarks>
[Collection(RadioConfigStaticsCollection.Name)]
public sealed class StrandedTuneKeyTests : IDisposable
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private readonly RadioConfigStaticsScope _scope = new(nameof(StrandedTuneKeyTests));
    private readonly RadioCase _c = new();
    private int _falls;
    private readonly List<long> _fellFor = new();
    private readonly List<long> _stranded = new();

    public StrandedTuneKeyTests()
    {
        var radio = _c.F.Vendor.Radio;
        var binding = new StationConnect.ObservationBindingFor(radio).Binding;
        var handler = typeof(FlexBase).GetMethod("radioPropertyChangedHandler", Any)!;
        radio.PropertyChanged += (s, e) => handler.Invoke(_c.F.Rig, new object[] { s!, e, binding });
        _c.F.Rig.TuneCarrierFell += episode => { _falls++; _fellFor.Add(episode); };
        _c.F.Rig.TuneKeyStrandedBegan += _stranded.Add;
        // The early zero's bound, run by the test rather than a timer (repair round 3).
        _c.F.Rig.StartEarlyZeroBound = (ms, action) => { _boundMs = ms; _bound = action; return null; };
        // The automatic unkey's bound (J1, repair round 6), run by the test too.
        _c.F.Rig.StartStrandedUnkeyBound = (ms, action) => { _unkeyBoundMs = ms; _unkeyBounds.Add(action); return null; };
        _c.F.Rig.TuneKeyStrandedUnkeyed += (episode, took) => _unkeyed.Add((episode, took));
        _c.F.Rig.TuneKeyStrandedUnkeying += _unkeying.Add;
    }

    private readonly List<Action> _unkeyBounds = new();
    private int _unkeyBoundMs;
    private readonly List<(long Episode, bool Took)> _unkeyed = new();
    private readonly List<long> _unkeying = new();

    private Action? _bound;
    private int _boundMs;

    public void Dispose()
    {
        _c.Dispose();
        _scope.Dispose();
    }

    private FlexBase Rig => _c.F.Rig;

    private void Drain()
    {
        while (Rig.q.Count > 0)
            if (Rig.q.Dequeue().Item is FlexBase.FunctionDel action) action();
    }

    private int Sent(string command) => _c.F.Vendor.Transport.Commands.Count(x => x == command);

    private void Status(string body) => _c.F.Vendor.Status(body);

    private static string Hex(uint handle) => "0x" + handle.ToString("X8");

    private const uint Ours = StationConnect.RigOnVendorRadio.OurHandle;
    private const uint Theirs = 0x7679C3EB;

    private bool CycleOpen => (bool)typeof(FlexBase).GetField("_tuneCycleActive", Any)!.GetValue(Rig)!;

    /// <summary>The interlock as the radio reports it.</summary>
    private void Interlock(string state, uint client = Ours, string source = "TUNE") =>
        Status("interlock tx_client_handle=" + Hex(client) + " state=" + state + " reason= source=" + source);

    /// <summary>The radio lets our key go, as the 8600 did about 80 ms after the forced tune off (M1): UNKEY_REQUESTED, then READY.</summary>
    private void TheRadioLetsGo()
    {
        Interlock("UNKEY_REQUESTED");
        Interlock("READY", Ours, "");
    }

    /// <summary>Our tune carrier up and keyed, as the bench had it: the ON written, the radio TRANSMITTING on our handle, source TUNE.</summary>
    private void OurTuneUp()
    {
        Rig.TxTune = true;
        Drain();
        Assert.Equal(1, Sent("transmit tune 1"));
        Assert.True(_c.F.Vendor.Radio.TXTune, "control: our tune flag is up");
        Interlock("TRANSMITTING");
        Assert.True(CycleOpen, "control: the tune cycle opened");
        Assert.Equal(0, _falls);
    }

    /// <summary>The line another client's refused `xmit 0` or `transmit tune 0` made the radio broadcast.</summary>
    private void AnotherClientsRefusedUnkey() =>
        Status("transmit tune=0 tune_mode=single_tone tx_rf_power_changes_allowed=1 max_power_level=100");

    // ---- recognised, not read as the end of our tune ----

    [Fact]
    public void Another_clients_refused_unkey_strands_our_key_and_is_not_the_end_of_our_tune()
    {
        OurTuneUp();
        AnotherClientsRefusedUnkey();

        Assert.False(_c.F.Vendor.Radio.TXTune);              // the tone really stopped
        Assert.True(Rig.TuneKeyStranded);
        Assert.Equal(new[] { Rig.TuneKeyStrandedEpisode }, _stranded);   // said once
        Assert.Equal(0, _falls);                              // no TuneCarrierFell
        Assert.True(CycleOpen);                               // no tuneResult
    }

    /// <summary>M4: its refused `transmit tune 0` broadcasts the same line, and strands us the same way.</summary>
    /// <summary>A stranded key's deferred fall names its own episode (repair round 5), so the window retires only what belongs to it.</summary>
    [Fact]
    public void A_stranded_keys_deferred_fall_carries_its_own_episode()
    {
        OurTuneUp();
        AnotherClientsRefusedUnkey();
        long episode = Rig.TuneKeyStrandedEpisode;
        Assert.True(episode > 0, "control: stranded");
        Interlock("READY");
        Assert.Equal(new[] { episode }, _fellFor);
    }

    /// <summary>The control: our own tune off's fall ends no stranded key, and names none.</summary>
    [Fact]
    public void An_ordinary_fall_carries_no_episode()
    {
        OurTuneUp();
        Rig.TxTune = false;
        Drain();
        Assert.Equal(new[] { 0L }, _fellFor);
    }

    [Fact]
    public void Another_clients_refused_tune_off_strands_our_key_the_same_way()
    {
        OurTuneUp();
        // The 8600 at 22:23:13.97: `S7679C3EB|transmit tune=0`, then E2000000.
        Status("transmit tune=0");
        Assert.True(Rig.TuneKeyStranded);
        Assert.Equal(0, _falls);
    }

    // ---- the deferred fall completes ----

    [Theory]
    [InlineData("READY")]
    [InlineData("RECEIVE")]
    [InlineData("NOT_READY")]
    public void The_deferred_fall_completes_when_the_interlock_leaves_the_keyed_states(string state)
    {
        OurTuneUp();
        AnotherClientsRefusedUnkey();
        Assert.True(Rig.TuneKeyStranded, "control: stranded");

        Interlock(state);

        Assert.False(Rig.TuneKeyStranded);
        Assert.Equal(1, _falls);
        Assert.False(CycleOpen);
        Interlock("READY");
        Assert.Equal(1, _falls);                              // once
    }

    [Fact]
    public void The_deferred_fall_completes_when_the_radio_names_another_client()
    {
        OurTuneUp();
        AnotherClientsRefusedUnkey();
        Assert.True(Rig.TuneKeyStranded, "control: stranded");

        Interlock("TRANSMITTING", Theirs, "SW");

        Assert.False(Rig.TuneKeyStranded);
        Assert.Equal(1, _falls);
    }

    [Fact]
    public void The_interlock_still_keyed_and_ours_keeps_it_stranded()
    {
        OurTuneUp();
        AnotherClientsRefusedUnkey();
        Interlock("TRANSMITTING");                            // keyer4's 22:05:41.789 line
        Assert.True(Rig.TuneKeyStranded);
        Assert.Equal(0, _falls);
    }

    [Fact]
    public void Our_tune_rising_again_clears_it_with_no_fall()
    {
        OurTuneUp();
        AnotherClientsRefusedUnkey();
        Status("transmit tune=1");                            // the tone back (the bench's first recovery press)
        Assert.False(Rig.TuneKeyStranded);
        Assert.Equal(0, _falls);
        Assert.True(CycleOpen);                               // the same tune carries on
    }

    /// <summary>Its end is told, however it ended: the tone coming back raises no fall, so this is the only word that its sentence is no longer true (repair round 2).</summary>
    [Fact]
    public void Its_end_is_told_when_the_tone_comes_back()
    {
        var ended = new List<long>();
        Rig.TuneKeyStrandedEnded += ended.Add;
        OurTuneUp();
        AnotherClientsRefusedUnkey();
        Assert.True(Rig.TuneKeyStranded, "control: stranded");
        Status("transmit tune=1");
        Assert.Equal(new[] { Rig.TuneKeyStrandedEpisode }, ended);
        Assert.Equal(0, _falls);
    }

    [Fact]
    public void Its_end_is_told_when_the_interlock_lets_go()
    {
        var ended = new List<long>();
        Rig.TuneKeyStrandedEnded += ended.Add;
        OurTuneUp();
        AnotherClientsRefusedUnkey();
        Interlock("READY");
        Assert.Equal(new[] { Rig.TuneKeyStrandedEpisode }, ended);
        Interlock("READY");
        Assert.Single(ended);                                 // once
    }

    [Fact]
    public void The_connection_going_completes_it()
    {
        OurTuneUp();
        AnotherClientsRefusedUnkey();
        Assert.True(Rig.TuneKeyStranded, "control: stranded before the connection goes");
        Assert.Equal(0, _falls);
        typeof(FlexBase).GetMethod("ForgetTuneWrites", Any)!.Invoke(Rig, null);
        Assert.False(Rig.TuneKeyStranded);
        Assert.Equal(1, _falls);
        Assert.False(CycleOpen);
    }

    // ---- what must not break ----

    /// <summary>Our own off drops the flag 117 to 136 ms BEFORE the interlock leaves TRANSMITTING (measured): an ordinary fall.</summary>
    [Fact]
    public void Our_own_tune_off_with_the_interlock_still_keyed_is_an_ordinary_fall()
    {
        OurTuneUp();
        Rig.TxTune = false;
        Drain();
        Assert.Equal(1, Sent("transmit tune 0"));
        Assert.False(Rig.TuneKeyStranded);
        Assert.Empty(_stranded);
        Assert.Equal(1, _falls);
        Assert.False(CycleOpen);
        Interlock("UNKEY_REQUESTED");
        Interlock("READY");
        Status("transmit tune=0");                            // the radio's own line, 27 ms after
        Assert.Equal(1, _falls);
    }

    /// <summary>
    /// Provenance: our own forced tune off while the tune is still asked (the
    /// off behind a tune whose NotKeyed answer came while its writer ran,
    /// #1442 repair round 5, which runs this very method) drops the flag on
    /// the writing thread: never a stranded key.
    /// </summary>
    [Fact]
    public void Our_own_forced_off_while_the_tune_is_still_asked_is_an_ordinary_fall()
    {
        OurTuneUp();
        var radio = _c.F.Vendor.Radio;
        long gen = (long)typeof(FlexBase).GetField("_tuneWriteGen", Any)!.GetValue(Rig)!;
        var args = new object?[] { radio, radio.CurrentCommandConnection, gen, null, false, 0L };
        var refused = (string?)typeof(FlexBase).GetMethod("OwnTuneOffOnPinnedTarget", Any)!.Invoke(Rig, args);
        Assert.Null(refused);
        Assert.Equal(1, Sent("transmit tune 0"));            // control: our write went out and dropped the flag
        Assert.False(radio.TXTune);
        Assert.False(Rig.TuneKeyStranded);
        Assert.Empty(_stranded);                              // never recognised, even for an instant
        Assert.Equal(1, _falls);
    }

    /// <summary>A genuine radio-side stop, the interlock first: an ordinary fall.</summary>
    [Fact]
    public void A_radio_side_stop_with_the_interlock_first_is_an_ordinary_fall()
    {
        OurTuneUp();
        Interlock("READY", Ours, "");
        AnotherClientsRefusedUnkey();
        Assert.False(Rig.TuneKeyStranded);
        Assert.Equal(1, _falls);
    }

    /// <summary>A radio-side stop with the tune flag first: stranded for the instant between, then the fall completes. M6 did not measure the order; this is the behaviour chosen.</summary>
    [Fact]
    public void A_radio_side_stop_with_the_tune_flag_first_completes_at_the_interlock()
    {
        OurTuneUp();
        AnotherClientsRefusedUnkey();
        Interlock("UNKEY_REQUESTED");                         // still a keyed state: on its way down
        Assert.True(Rig.TuneKeyStranded);
        Assert.Equal(0, _falls);
        Interlock("READY");
        Assert.False(Rig.TuneKeyStranded);
        Assert.Equal(1, _falls);
    }

    /// <summary>#1419: a tune the radio never keyed on our account cannot be stranded.</summary>
    [Theory]
    [InlineData("NOT_READY")]
    [InlineData("READY")]
    public void A_tune_the_radio_never_keyed_for_us_is_an_ordinary_fall(string state)
    {
        Rig.TxTune = true;
        Drain();
        Interlock(state, Ours, "");
        AnotherClientsRefusedUnkey();
        Assert.False(Rig.TuneKeyStranded);
        Assert.Equal(1, _falls);
    }

    /// <summary>
    /// #1419 with the fall during PTT_REQUESTED (repair round 2): undecided,
    /// so it waits, and the radio never keying (READY or NOT_READY next)
    /// completes it as the ordinary fall it was. Nothing stranded.
    /// </summary>
    [Theory]
    [InlineData("READY")]
    [InlineData("NOT_READY")]
    [InlineData("UNKEY_REQUESTED")]
    public void A_fall_during_ptt_requested_that_never_keys_completes_as_an_ordinary_fall(string next)
    {
        Rig.TxTune = true;
        Drain();
        Interlock("PTT_REQUESTED", Ours, "");
        AnotherClientsRefusedUnkey();
        Assert.Equal(0, _falls);                              // held: the interlock has not decided
        Assert.True(Rig.TuneAskedOrUp);                       // the next press, meanwhile, is a Stop
        Interlock(next, Ours, "");
        Assert.False(Rig.TuneKeyStranded);
        Assert.Empty(_stranded);
        Assert.Equal(1, _falls);
        Assert.False(Rig.TuneAskedOrUp);
    }

    // ---- every replayed report order (repair round 2, Codex's three replays) ----

    /// <summary>
    /// The ON writer race (Codex's stranded check, blocker 1, first replay):
    /// our ON reaches the bytes, and before its writer returns the radio says
    /// TRANSMITTING on our handle, then the refused unkey's tune=0. The fall
    /// must be ours: ownership is recorded at the write boundary, not after
    /// the setter returns. And our ON's own bytes, noted after its writer
    /// returns, must not end the strand that arose behind them.
    /// </summary>
    [Fact]
    public void A_fall_that_beats_the_return_of_our_ON_writer_strands_our_key()
    {
        bool once = false;
        _c.F.Vendor.Transport.CommandWritten = command =>
        {
            if (once || command != "transmit tune 1") return;
            once = true;
            Interlock("TRANSMITTING");
            AnotherClientsRefusedUnkey();
        };
        Rig.TxTune = true;
        Drain();

        Assert.True(once, "control: the replay ran inside our ON's writer");
        Assert.Equal(1, Sent("transmit tune 1"));
        Assert.False(_c.F.Vendor.Radio.TXTune);              // the tone stopped
        Assert.Equal(InterlockState.Transmitting, _c.F.Vendor.Radio.InterlockState);
        Assert.Equal(Ours, _c.F.Vendor.Radio.TXClientHandle);
        Assert.Single(_stranded);                             // recognised (the reachability control)
        Assert.True(Rig.TuneKeyStranded);                     // and still standing after the writer noted its bytes
        Assert.Equal(1, Sent("transmit tune 0"));            // its automatic unkey ran in the same drain (J1), and the key stands until the interlock lets go
        Assert.True(Rig.TuneAskedOrUp, "own keyed transmitter, tone off, stop must remain available");
        Assert.Equal(0, _falls);

        Rig.TxTune = !Rig.TuneAskedOrUp;                      // the Stop still sends one
        Drain();
        Assert.Equal(2, Sent("transmit tune 0"));
        Assert.True(Rig.TuneKeyStranded, "an off of ours written: it stands until the radio lets go");
        TheRadioLetsGo();
        Assert.False(Rig.TuneKeyStranded);
        Assert.Equal(1, _falls);
    }

    /// <summary>Codex's second replay: the fall while the interlock reads PTT_REQUESTED on our handle, then TRANSMITTING on our handle. Held, then stranded.</summary>
    [Fact]
    public void A_fall_during_ptt_requested_then_transmitting_on_our_handle_strands_our_key()
    {
        Rig.TxTune = true;
        Drain();
        Assert.True(CycleOpen, "control: our tune's rise was seen");
        Interlock("PTT_REQUESTED");
        AnotherClientsRefusedUnkey();
        Assert.False(Rig.TuneKeyStranded);                    // not yet: undecided
        Assert.Equal(0, _falls);

        Interlock("TRANSMITTING");

        Assert.True(Rig.TuneKeyStranded);
        Assert.Single(_stranded);
        Assert.Equal(0, _falls);
        Assert.True(CycleOpen);
        Assert.True(Rig.TuneAskedOrUp, "own keyed transmitter, tone off, stop must remain available");

        Interlock("READY");                                   // and it ends as any stranded key does
        Assert.False(Rig.TuneKeyStranded);
        Assert.Equal(1, _falls);
    }

    /// <summary>Codex's third replay: the fall while the interlock reads TRANSMITTING naming no handle yet, then naming ours. Held, then stranded.</summary>
    [Fact]
    public void A_fall_before_the_interlock_names_any_handle_then_names_ours_strands_our_key()
    {
        Rig.TxTune = true;
        Drain();
        Interlock("TRANSMITTING", 0);
        AnotherClientsRefusedUnkey();
        Assert.False(Rig.TuneKeyStranded);
        Assert.Equal(0, _falls);

        Interlock("TRANSMITTING", Ours);

        Assert.True(Rig.TuneKeyStranded);
        Assert.Single(_stranded);
        Assert.Equal(0, _falls);
        Assert.True(Rig.TuneAskedOrUp, "own keyed transmitter, tone off, stop must remain available");
    }

    // ---- an early zero does not erase a written ON (repair round 3, Codex's stranded recheck B1) ----

    /// <summary>Our ON at the bytes, the interlock still reading idle from before it, then the radio's `transmit tune=0`: an early zero.</summary>
    private void OurOnThenAnEarlyZero()
    {
        Rig.TxTune = true;
        Drain();
        Assert.Equal(1, Sent("transmit tune 1"));            // control: our ON reached the bytes
        Interlock("READY", 0, "");
        Status("transmit tune=0");
        Assert.False(_c.F.Vendor.Radio.TXTune, "control: the flag fell");
        Assert.Equal(0, _falls);                              // held: nothing since our ON has decided it
        Assert.True(Rig.TuneAskedOrUp, "held: the next press is a Stop");
        Assert.False(Rig.TuneKeyStranded);
    }

    /// <summary>Codex's first replay: the early zero, then the interlock naming our handle TRANSMITTING. Our key is stranded, and the Stop is there.</summary>
    [Fact]
    public void An_early_zero_then_our_key_strands_our_key()
    {
        OurOnThenAnEarlyZero();
        Interlock("TRANSMITTING", Ours);
        Assert.Equal(Ours, _c.F.Vendor.Radio.TXClientHandle);
        Assert.False(_c.F.Vendor.Radio.TXTune);
        Assert.True(Rig.TuneKeyStranded);
        Assert.Single(_stranded);
        Assert.Equal(0, _falls);
        Assert.True(Rig.TuneAskedOrUp, "own keyed transmitter, tone off, stop must remain available");

        Rig.TxTune = !Rig.TuneAskedOrUp;                      // the Stop: our forced tune off, never a tune ON
        Drain();
        Assert.Equal(1, Sent("transmit tune 0"));
        Assert.Equal(1, Sent("transmit tune 1"));
        Assert.True(Rig.TuneKeyStranded, "an off of ours written: it stands until the radio lets go");
        TheRadioLetsGo();
        Assert.False(Rig.TuneKeyStranded);
        Assert.Equal(1, _falls);
    }

    /// <summary>Codex's second replay: the early zero, then `transmit tune=1` before the interlock names us, then our key. The rise is ours, not another station's.</summary>
    [Fact]
    public void An_early_zero_then_a_rise_then_our_key_is_our_own_tune()
    {
        OurOnThenAnEarlyZero();
        Status("transmit tune=1");
        Assert.True(_c.F.Vendor.Radio.TXTune);
        Assert.False(Rig.TuneRiseHeldAsNotOurs);
        Assert.False(Rig.TuneUpIsAnotherStations);
        Assert.True(Rig.TuneAskedOrUp);
        Assert.True(CycleOpen);
        Interlock("TRANSMITTING", Ours);
        Assert.False(Rig.TuneKeyStranded);
        Assert.Empty(_stranded);
        Assert.Equal(0, _falls);
    }

    /// <summary>
    /// The bound: nothing decides the early zero, so its question ends and it
    /// completes as the ordinary fall it then was, once. Repair round 4
    /// (Codex's stranded recheck 3) reversed this test's second half, which
    /// pinned the defect: the bound ends the question, not the provenance, so
    /// a later report of our key TRANSMITTING without its tone is our key
    /// stranded, with the Stop there. Nothing is sent either way.
    /// </summary>
    [Fact]
    public void An_early_zero_nothing_decides_completes_at_its_bound()
    {
        OurOnThenAnEarlyZero();
        Assert.NotNull(_bound);
        Assert.Equal(FlexBase.EarlyZeroHoldMs, _boundMs);
        Assert.Equal(Radios.TuneAnswer.WaitMs, FlexBase.EarlyZeroHoldMs);
        Interlock("READY", Ours, "");                         // a handle alone, the state still stale: decides nothing
        Assert.Equal(0, _falls);
        _bound!();
        Assert.Equal(1, _falls);
        Assert.False(Rig.TuneAskedOrUp);
        Assert.False(CycleOpen);
        _bound();                                             // once
        Assert.Equal(1, _falls);
        Interlock("TRANSMITTING", Ours);
        Assert.True(Rig.TuneKeyStranded, "a late report of our key, after the bound, is our key stranded");
        Assert.Single(_stranded);
        Assert.True(Rig.TuneAskedOrUp, "own keyed transmitter, tone off, stop must remain available");
        Assert.Equal(0, Sent("transmit tune 0"));            // nothing sent to end it
        Assert.Equal(1, Sent("transmit tune 1"));            // and no tune ON as a way of stopping
    }

    // ---- a late report of our key is never lost to the bound (repair round 4, Codex's stranded recheck 3) ----

    private bool Requested => (bool)typeof(FlexBase).GetField("_tuneRequested", Any)!.GetValue(Rig)!;

    private long OurTuneOnGen => (long)typeof(FlexBase).GetField("_ourTuneOnGen", Any)!.GetValue(Rig)!;

    /// <summary>Our key, reported after the question ended: the radio TRANSMITTING on our handle, source TUNE, the tone still down. Stranded, the Stop there, and the Stop is one forced tune off.</summary>
    private void TheLateReportOfOurKeyIsOurKeyStranded()
    {
        Assert.Equal(1, _falls);                              // control: the question ended, as ordinary
        Assert.False(Rig.TuneAskedOrUp, "control: the question ended");
        Assert.True(Rig.LateOwnKeyWatched, "control: its ON is still watched");

        Interlock("TRANSMITTING", Ours);

        Assert.Equal(InterlockState.Transmitting, _c.F.Vendor.Radio.InterlockState);
        Assert.Equal(Ours, _c.F.Vendor.Radio.TXClientHandle);
        Assert.Equal(PTTSource.TUNE, _c.F.Vendor.Radio.PTTSource);
        Assert.False(_c.F.Vendor.Radio.TXTune);              // the tone is down
        Assert.Equal(0, Sent("transmit tune 0"));
        Assert.True(Rig.TuneKeyStranded);
        Assert.Single(_stranded);                             // the warning's begin, once
        Assert.True(Rig.TuneAskedOrUp, "own keyed transmitter is keyed without tone; Stop must remain available");
        Assert.True(Rig.TuneAskedOrUpWithoutWaiting == true);
        Assert.True(Rig.TuneCarrierUp);
        Assert.False(Rig.LateOwnKeyWatched);

        Rig.TxTune = !Rig.TuneAskedOrUp;                      // the Stop
        Drain();
        Assert.Equal(1, Sent("transmit tune 0"));            // our forced tune off, once
        Assert.Equal(1, Sent("transmit tune 1"));            // never a tune ON
        Assert.True(Rig.TuneKeyStranded, "an off of ours written: it stands until the radio lets go");
        TheRadioLetsGo();
        Assert.False(Rig.TuneKeyStranded);
        Assert.Equal(2, _falls);                              // the key's own end is told
        Assert.False(Rig.TuneAskedOrUp);
    }

    /// <summary>Codex's replay: the early zero, its bound, then our key TRANSMITTING on our handle with the tone down.</summary>
    [Fact]
    public void A_late_report_of_our_key_after_the_bound_strands_our_key()
    {
        OurOnThenAnEarlyZero();
        _bound!();
        TheLateReportOfOurKeyIsOurKeyStranded();
    }

    /// <summary>The same after its NotKeyed answer completed it: the answer ends the question, not the provenance.</summary>
    [Fact]
    public void A_late_report_of_our_key_after_its_notkeyed_answer_strands_our_key()
    {
        OurOnThenAnEarlyZero();
        Rig.RevokeTuneOnsThrough(Rig.TuneOnsAsked, "the tune's answer was NotKeyed");
        TheLateReportOfOurKeyIsOurKeyStranded();
        _bound!();                                            // its bound, cancelled, completes nothing more
        Assert.Equal(2, _falls);
    }

    /// <summary>
    /// A report made after the zero that confirms our key has ended (the
    /// interlock idle, or naming another client, or naming a transmit source
    /// that is not a tune) ends the watch: our key reported after that is not
    /// read as the old tune's. The control is the replay above, the same
    /// history without the ending.
    /// </summary>
    [Theory]
    [InlineData("idle")]
    [InlineData("another client")]
    [InlineData("not a tune")]
    public void A_report_that_our_key_has_ended_ends_the_watch(string ending)
    {
        OurOnThenAnEarlyZero();
        _bound!();
        Assert.True(Rig.LateOwnKeyWatched, "control: watched after the bound");
        switch (ending)
        {
            case "idle":
                Interlock("PTT_REQUESTED", Ours);             // still on its way: the watch waits
                Assert.True(Rig.LateOwnKeyWatched);
                Interlock("READY", 0, "");
                break;
            case "another client":
                Interlock("TRANSMITTING", Theirs, "SW");
                break;
            case "not a tune":
                Interlock("TRANSMITTING", Ours, "SW");        // our handle, but a key of another kind
                break;
        }
        Assert.False(Rig.LateOwnKeyWatched);
        Assert.False(Rig.TuneKeyStranded);
        Interlock("TRANSMITTING", Ours);
        Assert.False(Rig.TuneKeyStranded);
        Assert.Empty(_stranded);
        Assert.False(Rig.TuneAskedOrUp);
        Assert.Equal(1, _falls);
        Assert.Equal(0, Sent("transmit tune 0"));
    }

    /// <summary>A newer tune ON of ours at its bytes ends the old watch: from there, a key reported is the new tune's to judge.</summary>
    [Fact]
    public void A_newer_tune_on_of_ours_ends_the_watch()
    {
        OurOnThenAnEarlyZero();
        _bound!();
        Assert.True(Rig.LateOwnKeyWatched, "control: watched after the bound");
        Rig.TxTune = true;
        Drain();
        Assert.Equal(2, Sent("transmit tune 1"));            // control: the newer ON at the bytes
        Assert.False(Rig.LateOwnKeyWatched);
        Assert.True(CycleOpen);
    }

    /// <summary>
    /// The CAS-then-complete gap (Codex's stranded recheck 3): the bound has
    /// taken its record, and before it completes the fall a newer tune ON of
    /// ours reaches the bytes. The old completion must end nothing of the
    /// newer tune: not its provenance, not its request, not its cycle, and it
    /// raises no fall.
    /// </summary>
    [Fact]
    public void A_newer_tune_on_survives_an_old_bounds_completion()
    {
        OurOnThenAnEarlyZero();
        var field = typeof(FlexBase).GetField("_undecidedTuneFall", Any)!;
        object hold = field.GetValue(Rig)!;
        Assert.NotNull(hold);
        field.SetValue(Rig, null);                            // the bound's compare-and-exchange has taken it

        Rig.TxTune = true;                                    // a newer Tune, before the bound completes
        Drain();
        Assert.Equal(2, Sent("transmit tune 1"));            // control: the newer ON at the bytes
        long newer = OurTuneOnGen;
        Assert.NotEqual(0, newer);
        Assert.True(Requested, "control: the newer ON's request");
        Assert.True(CycleOpen, "control: the newer tune's cycle");

        // The rest of the bound, after its compare-and-exchange.
        var complete = typeof(FlexBase).GetMethod("CompleteUndecidedTuneFall", Any)!;
        bool completed = (bool)complete.Invoke(Rig, new[] { hold, "CarrierOff", "the bound" })!;

        Assert.False(completed);
        Assert.Equal(newer, OurTuneOnGen);
        Assert.True(Requested);
        Assert.True(CycleOpen);
        Assert.Equal(0, _falls);
        Assert.True(Rig.TuneAskedOrUp);
    }

    // ---- an older strand never swallows a newer ON's fall (repair round 6, Codex's stranded recheck 5) ----

    /// <summary>On our newer ON's own bytes, the radio's `transmit tune=0` before its writer returns.</summary>
    private void ZeroOnTheNextTuneOnsBytes()
    {
        bool once = false;
        var prior = _c.F.Vendor.Transport.CommandWritten;
        _c.F.Vendor.Transport.CommandWritten = command =>
        {
            prior?.Invoke(command);
            if (once || command != "transmit tune 1") return;
            once = true;
            AnotherClientsRefusedUnkey();
        };
    }

    /// <summary>The newer ON's key is stranded, on its own episode, and the next press is our one forced tune off.</summary>
    /// <param name="unkeyedInTheDrain">1 when the newer strand was recognised inside a drain of the command queue, which then also ran its automatic unkey (J1, repair round 6): one forced tune off, with the key still stranded until the interlock lets go.</param>
    private void TheNewerOnsKeyIsStranded(long olderEpisode, int strandsBefore, int unkeyedInTheDrain = 0)
    {
        Assert.Equal(2, Sent("transmit tune 1"));            // control: the newer ON reached the radio
        Assert.Equal(unkeyedInTheDrain, Sent("transmit tune 0"));
        Assert.Equal(InterlockState.Transmitting, _c.F.Vendor.Radio.InterlockState);
        Assert.Equal(Ours, _c.F.Vendor.Radio.TXClientHandle);
        Assert.Equal(PTTSource.TUNE, _c.F.Vendor.Radio.PTTSource);
        Assert.False(_c.F.Vendor.Radio.TXTune);              // the tone is down
        Assert.True(Rig.TuneKeyStranded, "the newer ON's key, its tone fallen before its writer returned, is our key stranded");
        Assert.True(Rig.TuneKeyStrandedEpisode > olderEpisode, "on its own episode, not the older strand's");
        Assert.Equal(strandsBefore + 1, _stranded.Count);    // its own warning's begin, once
        // It belongs to the newer ON. Once its automatic unkey's off is
        // written, no ON of ours is on the air, though the key stays stranded.
        if (unkeyedInTheDrain == 0) Assert.Equal(OurTuneOnGen, StrandedOnGen);
        else { Assert.True(StrandedOnGen > 0); Assert.Equal(0, OurTuneOnGen); }
        Assert.True(Rig.TuneAskedOrUp, "own keyed transmitter, tone off, stop must remain available");
        Assert.True(Rig.TuneAskedOrUpWithoutWaiting);
        Assert.True(Rig.TuneCarrierUp);

        Rig.TxTune = !Rig.TuneAskedOrUp;                      // the Stop
        Drain();
        Assert.Equal(unkeyedInTheDrain + 1, Sent("transmit tune 0"));   // our forced tune off, once more
        Assert.Equal(2, Sent("transmit tune 1"));            // no third ON
        Assert.True(Rig.TuneKeyStranded, "an off of ours written: it stands until the radio lets go");
        TheRadioLetsGo();
        Assert.False(Rig.TuneKeyStranded);
    }

    private long StrandedOnGen
    {
        get
        {
            object? s = typeof(FlexBase).GetField("_strandedTune", Any)!.GetValue(Rig);
            return s == null ? 0 : (long)s.GetType().GetProperty("OnGen")!.GetValue(s)!;
        }
    }

    /// <summary>
    /// Codex's replay (stranded recheck 5): after the bound, the operator
    /// retries while the first Tune reads stopped; before the queue runs it,
    /// the first key's delayed report strands the old key; then the retry's
    /// ON is written, and the radio's `transmit tune=0` beats its writer's
    /// return. That zero is the newer ON's own fall. Before this, the old
    /// record swallowed it as a repeat, the newer ON's bytes then ended the
    /// old record, and our transmitter was keyed with no Stop and no warning.
    /// </summary>
    [Fact]
    public void Review5_RetryQueuedBeforeLateRecognitionThenZeroBeatsWriterReturn()
    {
        OurOnThenAnEarlyZero();
        _bound!();
        Assert.False(Rig.TuneAskedOrUp, "control: the first Tune reads stopped");
        Rig.TxTune = true;                                    // the retry, queued
        Assert.Equal(1, Rig.q.Count);
        Interlock("TRANSMITTING", Ours);                      // the first key's delayed report
        Assert.True(Rig.TuneKeyStranded, "control: the old key is recognised stranded");
        Assert.Single(_stranded);
        long older = Rig.TuneKeyStrandedEpisode;
        Assert.Equal(2, Rig.q.Count);                         // control: the retry still waits, and behind it the old key's automatic unkey (J1)

        ZeroOnTheNextTuneOnsBytes();
        Drain();

        // The old key's unkey stands down for the retry asked before it; the
        // newer key, stranded inside this drain, is unkeyed by itself in it.
        TheNewerOnsKeyIsStranded(older, strandsBefore: 1, unkeyedInTheDrain: 1);
    }

    /// <summary>The direct form: an ordinary strand of ours, then a newer tune ON written over it, its zero before its writer returns.</summary>
    [Fact]
    public void A_newer_on_written_over_a_strand_whose_zero_beats_its_writer_strands_on_that_zero()
    {
        OurTuneUp();
        AnotherClientsRefusedUnkey();
        Assert.True(Rig.TuneKeyStranded, "control: our first key stranded");
        long older = Rig.TuneKeyStrandedEpisode;

        ZeroOnTheNextTuneOnsBytes();
        Rig.TxTune = true;                                    // a newer ON, not a press (the press reads Stop here)
        Drain();

        TheNewerOnsKeyIsStranded(older, strandsBefore: 1, unkeyedInTheDrain: 1);
    }

    /// <summary>The same for a held fall: an older ON's fall held at PTT_REQUESTED, then a newer ON written whose zero beats its writer. The zero is the newer ON's, held on its own, and our key named TRANSMITTING strands it.</summary>
    [Fact]
    public void A_newer_on_written_over_a_held_fall_whose_zero_beats_its_writer_is_held_for_the_newer_on()
    {
        Rig.TxTune = true;
        Drain();
        Interlock("PTT_REQUESTED");
        AnotherClientsRefusedUnkey();
        Assert.False(Rig.TuneKeyStranded, "control: held, undecided");
        Assert.True(Rig.TuneAskedOrUp, "control: held");

        ZeroOnTheNextTuneOnsBytes();
        Rig.TxTune = true;                                    // a newer ON, not a press
        Drain();
        Assert.Equal(2, Sent("transmit tune 1"));
        Assert.True(Rig.TuneAskedOrUp, "the newer ON's fall is held, so the Stop is there");
        Assert.Equal(0, _falls);

        Interlock("TRANSMITTING");
        Assert.True(Rig.TuneKeyStranded);
        Assert.Single(_stranded);
        Assert.Equal(OurTuneOnGen, StrandedOnGen);
        Rig.TxTune = !Rig.TuneAskedOrUp;                      // the Stop
        Drain();
        Assert.Equal(1, Sent("transmit tune 0"));
        Assert.Equal(2, Sent("transmit tune 1"));
    }

    /// <summary>The control: the same newer ON with its zero later, after its writer returned, strands on that zero too.</summary>
    [Fact]
    public void A_newer_on_whose_zero_comes_after_its_writer_strands_on_that_zero()
    {
        OurTuneUp();
        AnotherClientsRefusedUnkey();
        long older = Rig.TuneKeyStrandedEpisode;
        Rig.TxTune = true;
        Drain();
        Assert.False(Rig.TuneKeyStranded, "control: the newer ON's rise cleared the older strand");
        AnotherClientsRefusedUnkey();
        TheNewerOnsKeyIsStranded(older, strandsBefore: 1);
    }

    /// <summary>Our key reported while the question was ending (after the bound took its record, before the watch began): judged when the watch begins, not missed.</summary>
    [Fact]
    public void A_late_report_that_lands_while_the_question_ends_is_not_missed()
    {
        OurOnThenAnEarlyZero();
        var field = typeof(FlexBase).GetField("_undecidedTuneFall", Any)!;
        object hold = field.GetValue(Rig)!;
        field.SetValue(Rig, null);                            // the bound's compare-and-exchange has taken it
        Interlock("TRANSMITTING", Ours);                      // lands now: nothing held, nothing watched yet
        Assert.False(Rig.TuneKeyStranded, "control: nothing to recognise it yet");

        var complete = typeof(FlexBase).GetMethod("CompleteUndecidedTuneFall", Any)!;
        Assert.True((bool)complete.Invoke(Rig, new[] { hold, "CarrierOff", "the bound" })!);
        typeof(FlexBase).GetMethod("WatchForOurLateKey", Any)!.Invoke(Rig, new[] { hold, "the bound" });

        Assert.True(Rig.TuneKeyStranded);
        Assert.Single(_stranded);
        Assert.True(Rig.TuneAskedOrUp);
    }

    // ---- only a write replaces the watched ON, never an ask (repair round 5, Codex's stranded recheck 4) ----

    /// <summary>Codex's replay: after the bound, a fresh Tune asked while the command queue takes no work. It writes nothing, so the original ON is still the only explanation for our key reported later.</summary>
    [Fact]
    public void A_fresh_tune_the_queue_refuses_does_not_end_the_watch()
    {
        OurOnThenAnEarlyZero();
        _bound!();
        try
        {
            Rig.q.MainLoop = false;                           // the queue takes no work
            Rig.TxTune = true;                                // a fresh Tune: refused at admission
        }
        finally { Rig.q.MainLoop = true; }
        Assert.Equal(0, Rig.q.Count);
        Assert.Equal(1, Sent("transmit tune 1"));            // control: only the original ON, ever
        Assert.False(Requested, "control: the refused ask stands for nothing");
        TheLateReportOfOurKeyIsOurKeyStranded();
    }

    /// <summary>Codex's open-queue replay: after the bound, a fresh Tune queued, answered NotKeyed and revoked before its bytes, then dropped. An ordinary retry, and it wrote nothing.</summary>
    [Fact]
    public void A_fresh_tune_revoked_before_its_bytes_does_not_end_the_watch()
    {
        OurOnThenAnEarlyZero();
        _bound!();
        Rig.TxTune = true;                                    // a fresh Tune, queued
        Assert.Equal(1, Rig.q.Count);
        Rig.RevokeTuneOnsThrough(Rig.TuneOnsAsked, "the tune's answer was NotKeyed");
        Drain();                                              // dropped at its turn
        Assert.Equal(1, Sent("transmit tune 1"));            // control: the revoked ON never reached the radio
        Assert.False(Requested);
        Assert.False(Rig.TuneAskedOrUp, "control: nothing of the fresh Tune stands");
        TheLateReportOfOurKeyIsOurKeyStranded();
    }

    /// <summary>A key ON of ours that reaches its bytes is a genuine replacement write: it ends the watch, so our handle reported keyed after it is that key's, not the old tune's.</summary>
    [Fact]
    public void A_key_on_of_ours_written_ends_the_watch()
    {
        OurOnThenAnEarlyZero();
        _bound!();
        Assert.True(Rig.LateOwnKeyWatched, "control: watched after the bound");
        Rig.Transmit = true;
        Drain();
        Assert.Equal(1, Sent("xmit 1"));                     // control: our key ON at the bytes
        Assert.False(Rig.LateOwnKeyWatched);
        Interlock("TRANSMITTING", Ours);
        Assert.False(Rig.TuneKeyStranded);
        Assert.Empty(_stranded);
        Rig.Transmit = false;
        Drain();
    }

    /// <summary>The control: the same key ON refused by the queue wrote nothing, and the watch stands.</summary>
    [Fact]
    public void A_key_on_the_queue_refuses_does_not_end_the_watch()
    {
        OurOnThenAnEarlyZero();
        _bound!();
        try
        {
            Rig.q.MainLoop = false;
            Rig.Transmit = true;
        }
        finally { Rig.q.MainLoop = true; }
        Assert.Equal(0, Sent("xmit 1"));
        Assert.True(Rig.LateOwnKeyWatched);
        TheLateReportOfOurKeyIsOurKeyStranded();
    }

    // ---- admission is not delivery (repair round 6, both of Codex's rechecks of round 5) ----

    /// <summary>
    /// Codex's replays: after the bound, a key ON of ours admitted at its
    /// bytes whose writer then fails (TLS reports a failed write without
    /// closing the session). Nothing went out, so our key reported later is
    /// still the watched ON's: stranded, with the Stop and one warning.
    /// </summary>
    [Theory]
    [InlineData("the next write")]
    [InlineData("every xmit 1")]
    public void Review5_FailedMoxWriteDoesNotReplaceWatch(string failure)
    {
        OurOnThenAnEarlyZero();
        _bound!();
        Assert.True(Rig.LateOwnKeyWatched, "control: watched after the bound");
        var transport = _c.F.Vendor.Transport;
        try
        {
            if (failure == "the next write") transport.FailNextWrite = true;
            else transport.FailEveryWriteOf = "xmit 1";
            Rig.Transmit = true;
            Drain();
        }
        finally { transport.FailEveryWriteOf = null; transport.FailNextWrite = false; }
        Assert.Equal(0, Sent("xmit 1"));                     // control: the key ON never reached the radio
        Assert.True(Rig.LateOwnKeyWatched, "admitted and not written: the watch stands");
        TheLateReportOfOurKeyIsOurKeyStranded();
    }

    /// <summary>The same for a fresh tune ON admitted at its bytes and not written: the watch stands, and the tone's next fall with our key still up is our key stranded.</summary>
    [Fact]
    public void A_fresh_tune_on_admitted_and_not_written_does_not_end_the_watch()
    {
        OurOnThenAnEarlyZero();
        _bound!();
        var transport = _c.F.Vendor.Transport;
        try
        {
            transport.FailEveryWriteOf = "transmit tune 1";
            Rig.TxTune = true;
            Drain();
        }
        finally { transport.FailEveryWriteOf = null; }
        Assert.Equal(1, Sent("transmit tune 1"));            // control: only the original ON ever reached the radio
        Assert.True(Rig.LateOwnKeyWatched, "admitted and not written: the watch stands");

        Interlock("TRANSMITTING", Ours);
        AnotherClientsRefusedUnkey();

        Assert.Equal(InterlockState.Transmitting, _c.F.Vendor.Radio.InterlockState);
        Assert.Equal(Ours, _c.F.Vendor.Radio.TXClientHandle);
        Assert.Equal(PTTSource.TUNE, _c.F.Vendor.Radio.PTTSource);
        Assert.False(_c.F.Vendor.Radio.TXTune);
        Assert.True(Rig.TuneKeyStranded, "our key, its tone down, judged against the watched ON");
        Assert.True(Rig.TuneAskedOrUp, "own keyed transmitter, tone off, stop must remain available");
        Rig.TxTune = !Rig.TuneAskedOrUp;                      // the Stop
        Drain();
        Assert.Equal(1, Sent("transmit tune 0"));
        Assert.Equal(1, Sent("transmit tune 1"));
        Assert.True(Rig.TuneKeyStranded, "an off of ours written: it stands until the radio lets go");
        TheRadioLetsGo();
        Assert.False(Rig.TuneKeyStranded);
    }

    // ---- a whole report keeps its freshness through a writer's flight (repair round 7, both of Codex's rechecks of round 6) ----

    private int KeyOnsUnsettled => (int)typeof(FlexBase).GetField("_keyOnsUnsettled", Any)!.GetValue(Rig)!;

    /// <summary>
    /// Codex's unasked recheck 6, blocker 1: after the bound, a key ON of ours
    /// is admitted, and while its writer is in flight the radio's whole report
    /// arrives, our handle TRANSMITTING, source TUNE, the tone down. The watch
    /// rightly decides nothing then. The writer then fails, or throws. The
    /// report was whole and TUNE was on it, so the key is stranded with its
    /// source confirmed, and the automatic unkey runs once. Before round 7 the
    /// settlement judged it again on a cached source, waiting for a line that
    /// need never come. "after" is the control: the same report after the
    /// writer's outcome.
    /// </summary>
    [Theory]
    [InlineData("fails")]
    [InlineData("throws")]
    [InlineData("after")]
    public void Review6_WholeTuneReportWhileAKeyWriterIsInFlightKeepsItsFreshness(string how)
    {
        OurOnThenAnEarlyZero();
        _bound!();
        Assert.True(Rig.LateOwnKeyWatched, "control: watched after the bound");
        var transport = _c.F.Vendor.Transport;
        int calls = 0;
        transport.AdmittedBeforeItsOutcome = command =>
        {
            if (command != "xmit 1" || how == "after") return;
            calls++;
            Assert.True(Rig.LateOwnKeyWatched);
            Assert.False(Rig.TuneKeyStranded);
            Interlock("TRANSMITTING", Ours);
            Assert.Equal(InterlockState.Transmitting, _c.F.Vendor.Radio.InterlockState);
            Assert.Equal(PTTSource.TUNE, _c.F.Vendor.Radio.PTTSource);
            Assert.False(Rig.TuneKeyStranded, "control: deferred while the writer is in flight");
            Assert.Equal(1, KeyOnsUnsettled);
            if (how == "throws") throw new InvalidOperationException("the writer threw (test)");
        };
        transport.FailNextWrite = true;
        try
        {
            Rig.Transmit = true;
            try { Drain(); } catch (InvalidOperationException) { }
        }
        finally { transport.AdmittedBeforeItsOutcome = null; transport.FailNextWrite = false; }
        Assert.Equal(how == "after" ? 0 : 1, calls);
        Assert.Equal(0, Sent("xmit 1"));                     // control: nothing went out
        Assert.Equal(0, KeyOnsUnsettled);
        if (how == "after")
        {
            Assert.True(Rig.LateOwnKeyWatched, "control: admitted and not written, the watch stands");
            Interlock("TRANSMITTING", Ours);
        }
        Assert.True(Rig.TuneKeyStranded);
        Assert.True(Rig.TuneAskedOrUp);
        Assert.Single(_stranded);
        Assert.Single(_unkeying);                             // its source confirmed: unkeyed by itself
        long episode = Rig.TuneKeyStrandedEpisode;
        Drain();
        Assert.Equal(1, Sent("transmit tune 0"));            // once, the automatic unkey
        TheRadioLetsGo();
        Assert.False(Rig.TuneKeyStranded);
        Assert.Equal(new[] { (episode, true) }, _unkeyed);
    }

    /// <summary>
    /// Codex's replay (unasked recheck 7, B1): after the bound, a key ON of
    /// ours is admitted, and while its writer is in flight the radio reports
    /// our key TRANSMITTING, source TUNE, and then READY: a whole key that
    /// came and went. The writer fails. Until round 8 the deferred decision
    /// recorded nothing, so the settlement saw READY (the state the zero was
    /// held on), kept the watch, and a later report of our key with the tone
    /// down was taken for the ended ON's and unkeyed by itself. "after" is
    /// Codex's control: READY read after the writer returns. Either way the
    /// watch is over and nothing is sent for the later key.
    /// </summary>
    [Theory]
    [InlineData("inside")]
    [InlineData("after")]
    public void Review7_CompletedOldKeyCannotAuthorizeOffOfLaterKey(string ready)
    {
        OurOnThenAnEarlyZero();
        _bound!();
        Assert.True(Rig.LateOwnKeyWatched, "control: watched after the bound");
        var transport = _c.F.Vendor.Transport;
        int calls = 0;
        transport.AdmittedBeforeItsOutcome = command =>
        {
            if (command != "xmit 1") return;
            calls++;
            Interlock("TRANSMITTING", Ours);
            Assert.Equal(1, KeyOnsUnsettled);
            Assert.False(Rig.TuneKeyStranded, "control: deferred while the writer is in flight");
            if (ready == "inside") Interlock("READY", Ours, "");
        };
        transport.FailNextWrite = true;
        try
        {
            Rig.Transmit = true;
            RunOne();                                         // the key ON's own item: its writer fails
        }
        finally { transport.AdmittedBeforeItsOutcome = null; transport.FailNextWrite = false; }
        Assert.Equal(1, calls);
        Assert.Equal(0, Sent("xmit 1"));                     // control: nothing went out
        Assert.Equal(0, KeyOnsUnsettled);
        if (ready == "after") Interlock("READY", Ours, "");
        Drain();
        Assert.False(Rig.LateOwnKeyWatched, "the whole key that came and went ended the old ON's watch");
        Assert.False(Rig.TuneKeyStranded);
        Assert.Equal(0, Sent("transmit tune 0"));

        Interlock("TRANSMITTING", Ours);                      // a later key of ours, the tone down, no ON of ours since
        Drain();
        Assert.Equal(0, Sent("transmit tune 0"));            // never unkeyed on the ended ON's evidence
        Assert.False(Rig.TuneKeyStranded);
    }

    /// <summary>
    /// Codex's replay (unasked recheck 8, new blocker 1): after the bound, a key
    /// ON of ours is admitted and its writer fails; while it is in flight the
    /// radio reports another client keying and letting go, with no report of
    /// ours first. Round 8 noted a key that came and went only after a report of
    /// OUR key, so the foreign history collapsed to READY (the state the zero
    /// was held on), the old watch stood, and a later unrelated key of ours with
    /// the tone down was unkeyed by itself. A positively foreign keyed report
    /// ends the old watch as the ordinary decision does ("foreign-inside").
    /// Codex's green controls: another client keyed inside and READY after;
    /// our own whole key inside; our key still keyed after (stranded, one
    /// automatic off); and READY restated before a real key of ours (stranded,
    /// one automatic off).
    /// </summary>
    [Theory]
    [InlineData("foreign-inside")]
    [InlineData("foreign-then-ready-after")]
    [InlineData("own-key-and-release-inside")]
    [InlineData("own-still-keyed")]
    [InlineData("ready-then-own-key")]
    public void Review8_DeferredReportHistoryVariants(string history)
    {
        OurOnThenAnEarlyZero();
        _bound!();
        Assert.True(Rig.LateOwnKeyWatched, "control: watched after the bound");
        var transport = _c.F.Vendor.Transport;
        int calls = 0;
        transport.AdmittedBeforeItsOutcome = command =>
        {
            if (command != "xmit 1") return;
            calls++;
            Assert.Equal(1, KeyOnsUnsettled);
            switch (history)
            {
                case "foreign-inside":
                    Interlock("PTT_REQUESTED", 0, "");
                    Interlock("TRANSMITTING", Theirs);
                    Interlock("UNKEY_REQUESTED", Theirs);
                    Interlock("READY", 0, "");
                    break;
                case "foreign-then-ready-after":
                    Interlock("TRANSMITTING", Theirs);
                    break;
                case "own-key-and-release-inside":
                    Interlock("TRANSMITTING", Ours);
                    Interlock("READY", Ours, "");
                    break;
                case "own-still-keyed":
                    Interlock("TRANSMITTING", Ours);
                    break;
                case "ready-then-own-key":
                    Interlock("READY", 0, "");
                    Interlock("TRANSMITTING", Ours);
                    break;
            }
            Assert.False(Rig.TuneKeyStranded, "control: deferred while the writer is in flight");
        };
        transport.FailNextWrite = true;
        try
        {
            Rig.Transmit = true;
            RunOne();                                         // the key ON's own item: its writer fails
        }
        finally { transport.AdmittedBeforeItsOutcome = null; transport.FailNextWrite = false; }
        Assert.Equal(1, calls);                               // reached: the reports came while the writer was in flight
        Assert.Equal(0, Sent("xmit 1"));                     // control: nothing went out
        Assert.Equal(0, KeyOnsUnsettled);
        if (history == "foreign-then-ready-after") Interlock("READY", 0, "");
        Drain();
        if (history is "own-still-keyed" or "ready-then-own-key")
        {
            Assert.True(Rig.TuneKeyStranded, "control: our key still keyed, its tone down: stranded");
            Assert.Equal(1, Sent("transmit tune 0"));        // the automatic unkey, once
            return;
        }
        Assert.False(Rig.LateOwnKeyWatched, "the old ON's watch is over");
        Assert.False(Rig.TuneKeyStranded);
        Assert.Equal(0, Sent("transmit tune 0"));

        Interlock("TRANSMITTING", Ours);                      // a later key of ours, the tone down, no ON of ours since
        Drain();
        Assert.Equal(0, Sent("transmit tune 0"));            // never unkeyed on the ended ON's evidence
        Assert.False(Rig.TuneKeyStranded);
    }

    /// <summary>
    /// Codex's synthetic two-writer probe (unasked recheck 7, B1): two key ONs
    /// of ours admitted, our key reported TRANSMITTING, source TUNE, the first
    /// writer settled as not written, then READY while the second is still
    /// pending, and the second settled as not written. The key came and went:
    /// the watch is over. The controls: with no READY, the key is stranded
    /// and unkeyed once after the last failure; a second writer that writes
    /// retires the watch.
    /// </summary>
    [Theory]
    [InlineData("ready", false)]
    [InlineData("none", false)]
    [InlineData("none", true)]
    public void Review7_ReadyWhileASecondKeyWriterWaitsEndsTheWatch(string between, bool secondWrites)
    {
        OurOnThenAnEarlyZero();
        _bound!();
        var admitted = typeof(FlexBase).GetMethod("NoteOurKeyOnAdmitted", Any)!;
        var settle = typeof(FlexBase).GetMethod("SettleOurKeyOn", Any)!;
        admitted.Invoke(Rig, new object[] { "xmit 1 (first)" });
        admitted.Invoke(Rig, new object[] { "xmit 1 (second)" });
        Assert.Equal(2, KeyOnsUnsettled);
        Interlock("TRANSMITTING", Ours);
        Assert.False(Rig.TuneKeyStranded, "control: deferred");
        settle.Invoke(Rig, new object[] { "xmit 1 (first)", false });
        Assert.Equal(1, KeyOnsUnsettled);
        Assert.False(Rig.TuneKeyStranded, "control: the second writer still pending");
        if (between == "ready") Interlock("READY", Ours, "");
        settle.Invoke(Rig, new object[] { "xmit 1 (second)", secondWrites });
        Assert.Equal(0, KeyOnsUnsettled);
        Drain();
        Assert.False(Rig.LateOwnKeyWatched);
        if (between == "none" && !secondWrites)
        {
            Assert.True(Rig.TuneKeyStranded, "control: still keyed, no READY, so stranded");
            Assert.Equal(1, Sent("transmit tune 0"));        // the automatic unkey, once
            return;
        }
        Assert.False(Rig.TuneKeyStranded);
        Interlock("TRANSMITTING", Ours);                      // a later report of our key
        Drain();
        Assert.Equal(0, Sent("transmit tune 0"));
    }

    /// <summary>
    /// The deferred report keeps its freshness only while it is still the
    /// last: a later line on our handle that carries no source (so FlexLib
    /// keeps TUNE in its cache) takes it away. The key is stranded with its
    /// warning and its Stop, and is not unkeyed by itself.
    /// </summary>
    [Fact]
    public void A_later_line_without_a_source_takes_the_deferred_reports_freshness_away()
    {
        OurOnThenAnEarlyZero();
        _bound!();
        var transport = _c.F.Vendor.Transport;
        int calls = 0;
        transport.AdmittedBeforeItsOutcome = command =>
        {
            if (command != "xmit 1") return;
            calls++;
            Interlock("TRANSMITTING", Ours);
            Status("interlock tx_client_handle=" + Hex(Ours) + " state=TRANSMITTING reason=");
            Assert.Equal(PTTSource.TUNE, _c.F.Vendor.Radio.PTTSource);   // FlexLib's cache still reads TUNE
        };
        transport.FailNextWrite = true;
        try { Rig.Transmit = true; Drain(); }
        finally { transport.AdmittedBeforeItsOutcome = null; transport.FailNextWrite = false; }
        Assert.Equal(1, calls);
        Assert.True(Rig.TuneKeyStranded, "our key, its tone down: stranded, with its warning and its Stop");
        Assert.True(Rig.TuneAskedOrUp);
        Assert.Empty(_unkeying);                              // its source not confirmed on this report
        Drain();
        Assert.Equal(0, Sent("transmit tune 0"));
    }

    /// <summary>
    /// Codex's replay (stranded recheck 6): the original ON written, an early
    /// zero and its bound, then a newer Tune ON whose write fails. The radio
    /// then reports our handle TRANSMITTING, source TUNE, on a whole line, and
    /// its tune flag falls. Our key is stranded on that whole report, so it is
    /// unkeyed by itself, once.
    /// </summary>
    [Fact]
    public void Review6_FailedTuneOnThenRealLateOwnKey()
    {
        OurOnThenAnEarlyZero();
        _bound!();
        var transport = _c.F.Vendor.Transport;
        try
        {
            transport.FailEveryWriteOf = "transmit tune 1";
            Rig.TxTune = true;
            Drain();
        }
        finally { transport.FailEveryWriteOf = null; }
        Assert.Equal(1, Sent("transmit tune 1"));            // control: only the original ON reached the radio
        Assert.True(Rig.LateOwnKeyWatched, "control: the original watch stands");

        Interlock("TRANSMITTING", Ours);
        AnotherClientsRefusedUnkey();
        Assert.Equal(InterlockState.Transmitting, _c.F.Vendor.Radio.InterlockState);
        Assert.Equal(Ours, _c.F.Vendor.Radio.TXClientHandle);
        Assert.Equal(PTTSource.TUNE, _c.F.Vendor.Radio.PTTSource);
        Assert.False(_c.F.Vendor.Radio.TXTune);
        Assert.True(Rig.TuneKeyStranded);
        Assert.Single(_stranded);
        Assert.Single(_unkeying);
        long episode = Rig.TuneKeyStrandedEpisode;
        Drain();
        Assert.Equal(1, Sent("transmit tune 0"));
        TheRadioLetsGo();
        Assert.Equal(new[] { (episode, true) }, _unkeyed);
    }

    // ---- a fresh TUNE source means TUNE was on THIS report (repair round 7, Codex's stranded recheck 6) ----

    /// <summary>
    /// Codex's replay: our tune up, then a whole line naming our handle
    /// TRANSMITTING with the composite source MIC,SW. FlexLib's parser keeps
    /// its older TUNE for a token it does not know. The tone's fall then
    /// strands the key (the radio still names our handle transmitting, so the
    /// warning and the Stop stand), but the radio never said TUNE for it, so
    /// it is not unkeyed by itself. A line that says TUNE confirms it, once.
    /// </summary>
    [Fact]
    public void Review6_CompositeRawSourceIsNotPositiveTune()
    {
        OurTuneUp();
        Interlock("TRANSMITTING", Ours, "MIC,SW");
        Assert.Equal(PTTSource.TUNE, _c.F.Vendor.Radio.PTTSource);    // control: FlexLib's cache kept the older TUNE
        Assert.Equal(Ours, _c.F.Vendor.Radio.TXClientHandle);
        Assert.Equal(InterlockState.Transmitting, _c.F.Vendor.Radio.InterlockState);
        AnotherClientsRefusedUnkey();
        Assert.True(Rig.TuneKeyStranded, "our handle still transmitting with the tone down: the warning and the Stop");
        Assert.True(Rig.TuneAskedOrUp);
        Assert.Empty(_unkeying);
        Drain();
        Assert.Equal(0, Sent("transmit tune 0"));
        Assert.Equal(0, Rig.OwedOwnReleases);
        Interlock("TRANSMITTING", Ours, "MIC,SW");           // a whole line again, still not TUNE: confirms nothing
        Assert.True(Rig.TuneKeyStranded, "not withdrawn by a source FlexLib cannot read");
        Assert.Empty(_unkeying);

        Interlock("TRANSMITTING", Ours, "TUNE");             // the positive control: a line that says TUNE
        Assert.Single(_unkeying);
        Drain();
        Assert.Equal(1, Sent("transmit tune 0"));
        Interlock("TRANSMITTING", Ours, "TUNE");             // repeated: no second automatic unkey
        Drain();
        Assert.Equal(1, Sent("transmit tune 0"));
        Assert.Single(_unkeying);
    }

    /// <summary>A held fall decided by a whole line naming our handle TRANSMITTING with a composite source: stranded, its warning and its Stop, but not unkeyed by itself.</summary>
    [Fact]
    public void A_held_fall_decided_on_a_composite_source_is_not_unkeyed_by_itself()
    {
        Rig.TxTune = true;
        Drain();
        Interlock("PTT_REQUESTED");
        AnotherClientsRefusedUnkey();
        Assert.False(Rig.TuneKeyStranded);                    // control: undecided
        Interlock("TRANSMITTING", Ours, "MIC,SW");
        Assert.Equal(PTTSource.TUNE, _c.F.Vendor.Radio.PTTSource);
        Assert.True(Rig.TuneKeyStranded);
        Assert.Empty(_unkeying);
        Drain();
        Assert.Equal(0, Sent("transmit tune 0"));
        Interlock("TRANSMITTING", Ours, "TUNE");             // control: a line that says TUNE confirms it
        Assert.Single(_unkeying);
    }

    /// <summary>The same for a whole line that carries no source at all: FlexLib keeps its TUNE, and the radio did not say it.</summary>
    [Fact]
    public void A_line_with_no_source_before_the_fall_is_not_positive_tune()
    {
        OurTuneUp();
        Status("interlock tx_client_handle=" + Hex(Ours) + " state=TRANSMITTING reason=");
        Assert.Equal(PTTSource.TUNE, _c.F.Vendor.Radio.PTTSource);
        AnotherClientsRefusedUnkey();
        Assert.True(Rig.TuneKeyStranded);
        Assert.Empty(_unkeying);
        Drain();
        Assert.Equal(0, Sent("transmit tune 0"));
    }

    /// <summary>
    /// After the automatic unkey is taken, a state-free interlock line names
    /// a composite source. FlexLib's cache still reads TUNE, but the radio's
    /// last word on the source is not TUNE, so the unkey's write sends nothing
    /// and owes nothing; the strand, its warning and its Stop stand.
    /// </summary>
    [Fact]
    public void A_state_free_line_naming_another_source_refuses_the_automatic_unkey()
    {
        OurTuneUp();
        AnotherClientsRefusedUnkey();
        Assert.Single(_unkeying);                             // control: taken on a line that said TUNE
        Status("interlock source=MIC,SW");
        Assert.Equal(PTTSource.TUNE, _c.F.Vendor.Radio.PTTSource);    // control: the cache did not move
        Drain();
        Assert.Equal(0, Sent("transmit tune 0"));
        Assert.Equal(0, Rig.OwedOwnReleases);
        Assert.True(Rig.TuneKeyStranded);
        Assert.True(Rig.TuneAskedOrUp);
    }

    /// <summary>
    /// Codex's replay (stranded recheck 8, noted): after the automatic unkey is
    /// taken on a whole TUNE line, and before its item runs, a state-free line
    /// names MIC,SW and then a state-free line names TUNE. Round 8 matched the
    /// old whole report again (its last named source read TUNE once more) and
    /// sent one off. Only a whole line confirms: "state-free" sends nothing and
    /// owes nothing, and its deadline says it did not take. "then a whole
    /// line": J1 waits for a new whole line, and when one says TUNE on our
    /// handle inside its deadline it asks again and sends one off. "whole" is
    /// the positive control: MIC,SW then a whole TUNE line before the item runs.
    /// </summary>
    [Theory]
    [InlineData("state-free")]
    [InlineData("then a whole line")]
    [InlineData("whole")]
    public void Review8_StateFreeCompositeThenTuneMustNotResurrectWholeReport(string then)
    {
        OurTuneUp();
        AnotherClientsRefusedUnkey();
        long episode = Rig.TuneKeyStrandedEpisode;
        Assert.Single(_unkeying);                             // control: taken on a line that said TUNE
        Status("interlock source=MIC,SW");
        if (then == "whole") Interlock("TRANSMITTING", Ours, "TUNE");
        else Status("interlock source=TUNE");
        Assert.Equal(PTTSource.TUNE, _c.F.Vendor.Radio.PTTSource);    // control: the cache reads TUNE
        Drain();
        if (then == "whole")
        {
            Assert.Equal(1, Sent("transmit tune 0"));
            return;
        }
        Assert.Equal(0, Sent("transmit tune 0"));            // never on the old whole report
        Assert.Equal(0, Rig.OwedOwnReleases);
        Assert.True(Rig.TuneKeyStranded, "the strand, its warning and its Stop stay");
        if (then == "state-free")
        {
            _unkeyBounds.Single()();
            Assert.Equal(new[] { (episode, false) }, _unkeyed);
            return;
        }
        Interlock("TRANSMITTING", Ours, "TUNE");              // a new whole line, inside its deadline
        Drain();
        Assert.Equal(1, Sent("transmit tune 0"));            // asked again, once
        Assert.Equal(0, Rig.OwedOwnReleases);
        TheRadioLetsGo();
        Assert.Equal(new[] { (episode, true) }, _unkeyed);
    }

    /// <summary>
    /// A newer tune ON at its bytes is a write in its writer: until it
    /// returns, the watch decides nothing. Our key reported inside that
    /// writer, then the radio's zero, is the NEWER ON's fall: stranded on it,
    /// so its own writer's return leaves it standing.
    /// </summary>
    [Fact]
    public void A_newer_on_whose_zero_beats_its_writer_after_the_bound_strands_on_the_newer_on()
    {
        OurOnThenAnEarlyZero();
        _bound!();
        Assert.True(Rig.LateOwnKeyWatched, "control: watched after the bound");
        bool once = false;
        var prior = _c.F.Vendor.Transport.CommandWritten;
        _c.F.Vendor.Transport.CommandWritten = command =>
        {
            prior?.Invoke(command);
            if (once || command != "transmit tune 1") return;
            once = true;
            Interlock("TRANSMITTING", Ours);
            AnotherClientsRefusedUnkey();
        };
        Rig.TxTune = true;
        Drain();
        Assert.True(once, "control: the replay ran inside the newer ON's writer");
        Assert.Equal(2, Sent("transmit tune 1"));
        Assert.True(Rig.TuneKeyStranded, "the newer ON's key stranded, still standing after its writer returned");
        Assert.True(StrandedOnGen > 0);                       // the newer ON's: its automatic unkey's off has since been written (J1)
        Assert.Equal(new[] { Rig.TuneKeyStrandedEpisode }, _stranded);   // once, for the newer ON: the old watch never began one of its own
        Assert.False(Rig.LateOwnKeyWatched, "the newer ON was written: the old watch is over");
        Assert.Equal(1, Sent("transmit tune 0"));            // its automatic unkey ran in the same drain (J1)
        Assert.True(Rig.TuneAskedOrUp, "own keyed transmitter, tone off, stop must remain available");
        Rig.TxTune = !Rig.TuneAskedOrUp;
        Drain();
        Assert.Equal(2, Sent("transmit tune 0"));
        Assert.Equal(2, Sent("transmit tune 1"));
    }

    /// <summary>The control: the same key ON written ends the watch at its writer's return, and our key reported after it is that key's.</summary>
    [Fact]
    public void A_key_on_admitted_and_written_ends_the_watch_at_its_writers_return()
    {
        OurOnThenAnEarlyZero();
        _bound!();
        bool watchedWhenWritten = true;
        var prior = _c.F.Vendor.Transport.CommandWritten;
        _c.F.Vendor.Transport.CommandWritten = command =>
        {
            prior?.Invoke(command);
            if (command == "xmit 1") watchedWhenWritten = Rig.LateOwnKeyWatched;
        };
        Rig.Transmit = true;
        Drain();
        Assert.Equal(1, Sent("xmit 1"));
        Assert.False(watchedWhenWritten, "written: the watch ended at the writer's return, before anything parsed after it");
        Assert.False(Rig.LateOwnKeyWatched);
        Interlock("TRANSMITTING", Ours);
        Assert.False(Rig.TuneKeyStranded);
        Rig.Transmit = false;
        Drain();
    }

    // ---- a stranded key is judged on a fresh TUNE source everywhere (repair round 6, Codex's stranded recheck 5) ----

    /// <summary>
    /// Codex's probe (a), the real parser: our ON written and its early zero
    /// held, before the bound; our handle PTT_REQUESTED, source TUNE; then
    /// our handle TRANSMITTING, source MIC. The key the radio names is the
    /// microphone's, not our tune's: never stranded, no Stop, nothing sent.
    /// </summary>
    [Fact]
    public void Review5_HeldFallThenOurKeyOnTheMicrophoneIsNotStranded()
    {
        OurOnThenAnEarlyZero();
        Interlock("PTT_REQUESTED", Ours);
        Assert.True(Rig.TuneAskedOrUp, "control: still held while our key is on its way");
        Interlock("TRANSMITTING", Ours, "MIC");

        Assert.Equal(InterlockState.Transmitting, _c.F.Vendor.Radio.InterlockState);
        Assert.Equal(Ours, _c.F.Vendor.Radio.TXClientHandle);
        Assert.Equal(PTTSource.Mic, _c.F.Vendor.Radio.PTTSource);
        Assert.False(_c.F.Vendor.Radio.TXTune);
        Assert.Empty(_stranded);                              // never recognised, even for an instant
        Assert.False(Rig.TuneKeyStranded);
        Assert.False(Rig.TuneAskedOrUp);
        Assert.False(Rig.TuneAskedOrUpWithoutWaiting);
        Assert.False(Rig.TuneCarrierUp);
        Assert.Equal(1, _falls);                              // the held fall completed, ordinary
        Assert.Equal(0, Sent("transmit tune 0"));
        Assert.Equal(1, Sent("transmit tune 1"));
    }

    /// <summary>The control for (a): the same history whose key names TUNE is stranded, with the Stop.</summary>
    [Fact]
    public void A_held_fall_then_our_key_on_tune_is_stranded()
    {
        OurOnThenAnEarlyZero();
        Interlock("PTT_REQUESTED", Ours);
        Interlock("TRANSMITTING", Ours, "TUNE");
        Assert.True(Rig.TuneKeyStranded);
        Assert.Single(_stranded);
        Assert.Equal(0, _falls);
        Assert.True(Rig.TuneAskedOrUp, "own keyed transmitter, tone off, stop must remain available");
    }

    /// <summary>
    /// Codex's probe (b), the real parser: our ordinary Tune up, the radio
    /// then names our handle TRANSMITTING with source MIC, and another
    /// client's refused unkey drops the tune flag. The key is the
    /// microphone's: an ordinary fall, no warning, no Stop, nothing sent.
    /// </summary>
    [Fact]
    public void Review5_OrdinaryTuneThenOurKeyOnTheMicrophoneThenTheFlagFallsIsNotStranded()
    {
        OurTuneUp();
        Interlock("TRANSMITTING", Ours, "MIC");
        Assert.Equal(PTTSource.Mic, _c.F.Vendor.Radio.PTTSource);
        AnotherClientsRefusedUnkey();

        Assert.False(_c.F.Vendor.Radio.TXTune);
        Assert.Equal(InterlockState.Transmitting, _c.F.Vendor.Radio.InterlockState);
        Assert.Equal(Ours, _c.F.Vendor.Radio.TXClientHandle);
        Assert.Empty(_stranded);
        Assert.False(Rig.TuneKeyStranded);
        Assert.False(Rig.TuneAskedOrUp);
        Assert.False(Rig.TuneAskedOrUpWithoutWaiting);
        Assert.False(Rig.TuneCarrierUp);
        Assert.Equal(1, _falls);                              // ordinary
        Assert.Equal(0, Sent("transmit tune 0"));
        Assert.Equal(1, Sent("transmit tune 1"));
    }

    /// <summary>A stranded key whose own source the radio later names as the microphone is withdrawn, ordinary or late: its warning is retired, and nothing is sent.</summary>
    [Fact]
    public void An_ordinary_strand_whose_source_turns_to_the_microphone_is_withdrawn()
    {
        var ended = new List<long>();
        Rig.TuneKeyStrandedEnded += ended.Add;
        OurTuneUp();
        AnotherClientsRefusedUnkey();
        Assert.True(Rig.TuneKeyStranded, "control: stranded on TUNE");
        Interlock("TRANSMITTING", Ours, "MIC");
        Assert.False(Rig.TuneKeyStranded);
        Assert.Equal(_stranded, ended);
        Assert.False(Rig.TuneAskedOrUp);
        Assert.Equal(new[] { _stranded[0] }, _fellFor);
        Assert.Equal(0, Sent("transmit tune 0"));
    }

    /// <summary>The control: the same strand whose line restates TUNE stays.</summary>
    [Fact]
    public void An_ordinary_strand_whose_line_restates_tune_stays()
    {
        OurTuneUp();
        AnotherClientsRefusedUnkey();
        Interlock("TRANSMITTING", Ours, "TUNE");
        Assert.True(Rig.TuneKeyStranded);
        Assert.True(Rig.TuneAskedOrUp);
    }

    // ---- a CW send and an ATU start are key writes too (repair round 6, Codex's stranded recheck 5) ----

    private void SendCw(string text)
    {
        var field = typeof(FlexBase).GetField("cwx", Any)!;
        if (field.GetValue(Rig) == null) field.SetValue(Rig, _c.F.Vendor.Radio.GetCWX());   // as the connection's own setup does
        // Two parameters since the merge with Sprint 49 (its out int sent, repair round fifteen).
        typeof(FlexBase).GetMethod("SendCwTextCounted", Any)!.Invoke(Rig, new object?[] { text, null });
    }

    private bool WriteCountedAsOurKey(string what, Action write) =>
        (bool)typeof(FlexBase).GetMethod("WriteCountedAsOurKey", Any)!.Invoke(Rig, new object[] { what, write })!;

    /// <summary>Codex's replay: after the bound, the real CW send helper writes `cwx send`. Our transmitter keyed by CW replaces the watched ON: our key reported later is that send's, not our tune stranded.</summary>
    [Fact]
    public void Review5_ActualCwxCommandDoesNotReplaceWatch()
    {
        OurOnThenAnEarlyZero();
        _bound!();
        Assert.True(Rig.LateOwnKeyWatched, "control: watched");
        SendCw("CQ");
        Assert.Contains(_c.F.Vendor.Transport.Commands, x => x.StartsWith("cwx send", StringComparison.Ordinal));   // control: really written
        Assert.False(Rig.LateOwnKeyWatched, "a written CW send replaces the watched ON");
        Interlock("TRANSMITTING", Ours);
        Assert.False(Rig.TuneKeyStranded);
    }

    /// <summary>The control: a CW send whose write fails replaces nothing; the watch stands.</summary>
    [Fact]
    public void A_cw_send_whose_write_fails_does_not_end_the_watch()
    {
        OurOnThenAnEarlyZero();
        _bound!();
        var transport = _c.F.Vendor.Transport;
        try { transport.FailEveryWriteOf = "cwx send"; SendCw("CQ"); }
        finally { transport.FailEveryWriteOf = null; }
        Assert.DoesNotContain(_c.F.Vendor.Transport.Commands, x => x.StartsWith("cwx send", StringComparison.Ordinal));
        Assert.True(Rig.LateOwnKeyWatched);
    }

    /// <summary>The automatic tuner's `atu start`, written through the counted writer, replaces the watched ON; one that fails does not.</summary>
    [Fact]
    public void An_atu_start_written_ends_the_watch_and_one_that_fails_does_not()
    {
        OurOnThenAnEarlyZero();
        _bound!();
        var radio = _c.F.Vendor.Radio;
        var transport = _c.F.Vendor.Transport;
        bool written;
        try { transport.FailEveryWriteOf = "atu start"; written = WriteCountedAsOurKey("an ATU start", () => radio.ATUTuneStart()); }
        finally { transport.FailEveryWriteOf = null; }
        Assert.False(written);
        Assert.True(Rig.LateOwnKeyWatched, "not written: the watch stands");

        Assert.True(WriteCountedAsOurKey("an ATU start", () => radio.ATUTuneStart()));
        Assert.Contains("atu start", _c.F.Vendor.Transport.Commands);
        Assert.False(Rig.LateOwnKeyWatched, "written: replaced");
    }

    /// <summary>The automatic tuner's own `atu start` goes through the counted writer.</summary>
    [Fact]
    public void The_automatic_tuners_atu_start_is_counted_as_our_key()
    {
        string src = System.IO.File.ReadAllText(System.IO.Path.Combine(RepoRoot(), "Radios/FlexBase.cs"));
        // Since the merge with Sprint 49 the counted write sits inside its first-line watch (MIGRATION.md item 35).
        Assert.Contains("if (FirstLineNotWritten(() => WriteCountedAsOurKey(\"an ATU start\", () => theRadio.ATUTuneStart())) is { } notWritten)", src);
        Assert.DoesNotContain("WriteAtuStartIfCurrent(atuGen, \"atu start\", () => theRadio.ATUTuneStart());", src);
        Assert.DoesNotContain("FirstLineNotWritten(() => theRadio.ATUTuneStart())", src);
    }

    // ---- a watch is never published after its own off (repair round 6, Codex's stranded recheck 5) ----

    /// <summary>
    /// Codex's probe: a late strand's record taken as its returning tone's
    /// rise takes it, then an own off of ours drained and written, then the
    /// rise republishes the watch from the record it took before the off.
    /// The ON is older than that off: no watch, and our key reported later is
    /// not read as that ended ON's.
    /// </summary>
    [Fact]
    public void Review5_ReturnedToneRepublishAfterOwnOff()
    {
        OurOnThenAnEarlyZero();
        _bound!();
        Interlock("TRANSMITTING", Ours);
        Assert.True(Rig.TuneKeyStranded, "control: a late strand");
        var field = typeof(FlexBase).GetField("_strandedTune", Any)!;
        object taken = field.GetValue(Rig)!;
        Assert.NotNull(taken.GetType().GetProperty("FromWatch")!.GetValue(taken));   // control: it came from a watch
        field.SetValue(Rig, null);                            // as ClearStrandedTuneKeyOnRise's exchange takes it

        Rig.TxTune = false;                                   // our own off
        Drain();
        Assert.Equal(1, Sent("transmit tune 0"));            // control: written
        Assert.False(Rig.LateOwnKeyWatched, "control: no watch at the off");

        typeof(FlexBase).GetMethod("WatchAgainOnItsRise", Any)!.Invoke(Rig, new[] { taken });
        Assert.False(Rig.LateOwnKeyWatched, "its ON is older than our off: not watched again");

        Interlock("TRANSMITTING", Ours);
        AnotherClientsRefusedUnkey();
        Assert.False(Rig.TuneKeyStranded);
        Drain();
        Assert.Equal(1, Sent("transmit tune 0"));
    }

    /// <summary>The control: the same republication with no off between is watched again, as round 5 built.</summary>
    [Fact]
    public void A_returned_tones_republication_with_no_off_between_is_watched()
    {
        OurOnThenAnEarlyZero();
        _bound!();
        Interlock("TRANSMITTING", Ours);
        var field = typeof(FlexBase).GetField("_strandedTune", Any)!;
        object taken = field.GetValue(Rig)!;
        field.SetValue(Rig, null);
        typeof(FlexBase).GetMethod("WatchAgainOnItsRise", Any)!.Invoke(Rig, new[] { taken });
        Assert.True(Rig.LateOwnKeyWatched);
    }

    /// <summary>
    /// Codex's probe: the early zero's bound completes its fall, and an own
    /// off of ours is asked and drained inside that fall's callback, before
    /// the bound publishes its watch. The watch is not published.
    /// </summary>
    [Fact]
    public void Review5_BoundPublishingWatchAfterOwnOff()
    {
        OurOnThenAnEarlyZero();
        bool once = false;
        Rig.TuneCarrierFell += _ =>
        {
            if (once) return;
            once = true;
            Rig.TxTune = false;
            Drain();
        };
        _bound!();
        Assert.True(once, "control: the off ran inside the bound's fall");
        Assert.Equal(1, Sent("transmit tune 0"));            // control: written
        Assert.False(Rig.LateOwnKeyWatched, "published after its own off: refused");

        Interlock("TRANSMITTING", Ours);
        Assert.False(Rig.TuneKeyStranded);
        Assert.Empty(_stranded);
    }

    /// <summary>The consuming side: a watch whose ON a newer written tune write of ours has since overtaken is ended when next judged, not read as ours.</summary>
    [Fact]
    public void A_watch_judged_after_a_newer_tune_write_was_written_is_ended_not_consumed()
    {
        OurOnThenAnEarlyZero();
        _bound!();
        Assert.True(Rig.LateOwnKeyWatched, "control: watched");
        var newest = typeof(FlexBase).GetField("_newestTuneWritten", Any)!;
        newest.SetValue(Rig, (long)newest.GetValue(Rig)! + 100);   // a write the watch's own retirement did not see
        Interlock("TRANSMITTING", Ours);
        Assert.False(Rig.TuneKeyStranded);
        Assert.False(Rig.LateOwnKeyWatched);
    }

    // ---- J1: a stranded key of ours is unkeyed by itself (repair round 6; ruled by Noel 2026-12-18, "yes") ----

    /// <summary>
    /// The measured case: our Tune up, another client's refused unkey drops
    /// the tone with our key still up. JJ Flexible sends the Stop's own forced
    /// tune off once, by itself, and nothing else; the key stays stranded
    /// until the radio lets go, and then the unkey is told as taken, before
    /// the key's end.
    /// </summary>
    [Fact]
    public void A_measured_tune_strand_is_unkeyed_by_itself_exactly_once()
    {
        var order = new List<string>();
        Rig.TuneKeyStrandedUnkeyed += (_, took) => order.Add(took ? "took" : "did not take");
        Rig.TuneKeyStrandedEnded += _ => order.Add("ended");
        OurTuneUp();
        AnotherClientsRefusedUnkey();
        long episode = Rig.TuneKeyStrandedEpisode;
        Assert.True(Rig.TuneKeyStranded, "control: stranded");
        Assert.Equal(new[] { episode }, _unkeying);           // its first sentence is the unkey's
        Assert.Equal(0, Sent("transmit tune 0"));            // queued, never sent from the read loop

        Drain();
        Assert.Equal(1, Sent("transmit tune 0"));            // the Stop's forced tune off, once
        Assert.Equal(1, Sent("transmit tune 1"));            // and no ON
        Assert.Equal(0, _c.F.Vendor.Transport.Commands.Count(x => x.StartsWith("xmit", StringComparison.Ordinal)));
        Assert.True(Rig.TuneKeyStranded, "stranded until the radio lets go");
        Assert.True(Rig.TuneAskedOrUp, "the Stop is still there");
        Assert.Single(_unkeyBounds);
        Assert.Equal(FlexBase.StrandedUnkeyBoundMs, _unkeyBoundMs);

        Interlock("UNKEY_REQUESTED");
        Interlock("READY");
        Assert.False(Rig.TuneKeyStranded);
        Assert.Equal(new[] { (episode, true) }, _unkeyed);
        Assert.Equal(new[] { "took", "ended" }, order);
        Assert.Equal(1, _falls);

        _unkeyBounds[0]();                                   // its bound, late: nothing more
        Interlock("TRANSMITTING", Ours);                      // a later report of our key, its tone still down
        Drain();
        Assert.Equal(1, Sent("transmit tune 0"));
        Assert.Equal(1, Sent("transmit tune 1"));
        Assert.Single(_unkeyed);
        Assert.Single(_unkeying);
    }

    /// <summary>The same strand restated by the radio is still one episode, and is unkeyed once.</summary>
    [Fact]
    public void A_strand_restated_is_unkeyed_once()
    {
        OurTuneUp();
        AnotherClientsRefusedUnkey();
        Interlock("TRANSMITTING", Ours);
        Drain();
        Interlock("TRANSMITTING", Ours);
        Drain();
        Assert.Single(_unkeying);
        Assert.Equal(1, Sent("transmit tune 0"));
    }

    /// <summary>
    /// The radio stays keyed: at the bound the key is still stranded, so
    /// the operator is told the unkey did not take, and the warning, the
    /// reminder and the Stop remain. The Stop still sends one.
    /// </summary>
    [Fact]
    public void A_strand_still_keyed_at_the_unkeys_bound_keeps_its_warning_and_its_stop()
    {
        OurTuneUp();
        AnotherClientsRefusedUnkey();
        long episode = Rig.TuneKeyStrandedEpisode;
        Drain();
        Assert.Equal(1, Sent("transmit tune 0"));            // control: the unkey went
        _unkeyBounds.Single()();

        Assert.Equal(new[] { (episode, false) }, _unkeyed);
        Assert.True(Rig.TuneKeyStranded);
        Assert.True(Rig.TuneAskedOrUp, "own keyed transmitter, tone off, stop must remain available");
        Assert.True(Rig.TuneAskedOrUpWithoutWaiting);
        Assert.True(Rig.TuneCarrierUp);

        Rig.TxTune = !Rig.TuneAskedOrUp;                      // the operator's Stop
        Drain();
        Assert.Equal(2, Sent("transmit tune 0"));
        Assert.Equal(1, Sent("transmit tune 1"));
        // Repair round 7 (both of Codex's rechecks of round 6): this asserted
        // the strand gone here, at the Stop's writer return, with the radio
        // still reporting our handle TRANSMITTING. The key ends when the radio
        // lets go, so the strand, its Stop and its warning stand until then.
        Assert.True(Rig.TuneKeyStranded, "the radio still reports our key: the strand stands");
        Assert.True(Rig.TuneAskedOrUp, "the next press is still a Stop");
        Interlock("UNKEY_REQUESTED");
        Assert.True(Rig.TuneKeyStranded, "on its way down, not down");
        Interlock("READY", Ours, "");
        Assert.False(Rig.TuneKeyStranded);
        Assert.False(Rig.TuneAskedOrUp);
        Assert.Single(_unkeyed);
    }

    /// <summary>
    /// Codex's replays (stranded recheck 6, and the unasked checker's manual
    /// retry): the automatic unkey did not take at its bound, the operator
    /// presses Stop, and its off is written, with the radio still reporting
    /// our handle TRANSMITTING, source TUNE. Until round 7 that write ended
    /// the strand at once: the next press STARTED a tune and the warning was
    /// gone. Now the strand stands, the next press is another Stop (one more
    /// forced off, never a tune ON), and it ends at the radio's READY.
    /// </summary>
    [Fact]
    public void Review6_ManualStopAfterUnkeyBoundMustNotLoseOwnKey()
    {
        OurTuneUp();
        AnotherClientsRefusedUnkey();
        long episode = Rig.TuneKeyStrandedEpisode;
        Drain();
        Assert.Equal(1, Sent("transmit tune 0"));            // control: the automatic unkey went
        _unkeyBounds.Single()();
        Assert.Equal(new[] { (episode, false) }, _unkeyed);   // control: it did not take
        Rig.TxTune = !Rig.TuneAskedOrUp;                      // the operator's Stop
        Drain();
        Assert.Equal(2, Sent("transmit tune 0"));
        Assert.Equal(InterlockState.Transmitting, _c.F.Vendor.Radio.InterlockState);
        Assert.Equal(Ours, _c.F.Vendor.Radio.TXClientHandle);
        Assert.False(_c.F.Vendor.Radio.TXTune);
        Assert.True(Rig.TuneKeyStranded, "our key is still reported up: the strand stands");
        Assert.True(Rig.TuneAskedOrUp, "own keyed transmitter, tone off, stop must remain available");
        Assert.True(Rig.TuneAskedOrUpWithoutWaiting);
        Assert.True(Rig.TuneCarrierUp);
        Assert.Equal(episode, Rig.TuneKeyStrandedEpisode);
        Assert.Equal(0, _falls);                              // no fall told while it is still up

        Rig.TxTune = !Rig.TuneAskedOrUp;                      // pressed again: a Stop again
        Drain();
        Assert.Equal(3, Sent("transmit tune 0"));
        Assert.Equal(1, Sent("transmit tune 1"));            // never a tune ON
        Interlock("READY", Ours, "");
        Assert.False(Rig.TuneKeyStranded);
        Assert.False(Rig.TuneAskedOrUp);
        Assert.Equal(1, _falls);
        Assert.Equal(new[] { (episode, false) }, _unkeyed);   // nothing more said of the automatic unkey
    }

    /// <summary>
    /// Codex's note (stranded recheck 6): the radio's READY read before the
    /// automatic unkey's writer returns. The unkey was written and the radio
    /// let go, so it took, and is told once, whichever was seen first.
    /// </summary>
    [Fact]
    public void Review6_RadioReadyBeforeAutomaticWriterReturns()
    {
        OurTuneUp();
        AnotherClientsRefusedUnkey();
        long episode = Rig.TuneKeyStrandedEpisode;
        bool once = false;
        var prior = _c.F.Vendor.Transport.CommandWritten;
        _c.F.Vendor.Transport.CommandWritten = command =>
        {
            prior?.Invoke(command);
            if (once || command != "transmit tune 0") return;
            once = true;
            Interlock("UNKEY_REQUESTED");
            Interlock("READY", Ours, "");
            Assert.False(Rig.TuneKeyStranded, "control: the radio let go inside the writer");
        };
        Drain();
        Assert.True(once, "control: READY was read before the unkey's writer returned");
        Assert.Equal(1, Sent("transmit tune 0"));
        Assert.Equal(new[] { (episode, true) }, _unkeyed);
        Assert.Equal(1, _falls);
        _unkeyBounds.Single()();                             // its bound, late: nothing more
        Assert.Single(_unkeyed);
    }

    /// <summary>
    /// The key ends at a fault, a timeout or not-ready as well: it is down. But
    /// the radio stopped for its own reason, so the automatic unkey is not
    /// told as taking (a builder's choice, repair round 7); READY is the
    /// control, in the measured test above.
    /// </summary>
    [Theory]
    [InlineData("TX_FAULT")]
    [InlineData("TIMEOUT")]
    [InlineData("NOT_READY")]
    public void A_strand_that_ends_at_a_radio_stop_of_its_own_is_not_told_as_unkeyed(string state)
    {
        OurTuneUp();
        AnotherClientsRefusedUnkey();
        Drain();
        Assert.Equal(1, Sent("transmit tune 0"));            // control: the automatic unkey was written
        Interlock(state, Ours, "");
        Assert.False(Rig.TuneKeyStranded);
        Assert.Empty(_unkeyed);
        Assert.Equal(1, _falls);
        _unkeyBounds.Single()();
        Assert.Empty(_unkeyed);
    }

    /// <summary>
    /// Codex's note (stranded recheck 7): the automatic unkey is queued, the
    /// radio lets the key go before the queue runs, and then the queue closes
    /// (the real <see cref="FlexBase.CloseCommandQueue"/>, at the main loop's
    /// end), dropping it. Until round 8 the drop told the operator the unkey
    /// did not take, "still transmitting", for a key the radio had let go.
    /// Now a failure is told only while that strand is still up ("live" is
    /// the control: dropped with the key still stranded, it is told).
    /// </summary>
    [Theory]
    [InlineData("let go")]
    [InlineData("live")]
    public void Review7_QueueDropsAfterRadioLetGoMustNotSayStillKeyed(string strand)
    {
        OurTuneUp();
        AnotherClientsRefusedUnkey();
        long episode = Rig.TuneKeyStrandedEpisode;
        Assert.Single(_unkeying);                             // control: the automatic unkey was taken
        Assert.True(Rig.q.Count > 0, "control: it waits on the queue");
        Assert.Equal(0, Sent("transmit tune 0"));
        if (strand == "let go")
        {
            TheRadioLetsGo();
            Assert.False(Rig.TuneKeyStranded, "control: the radio let go");
        }
        Assert.Empty(_unkeyed);
        Rig.CloseCommandQueue();
        Assert.Equal(0, Sent("transmit tune 0"));
        if (strand == "let go") Assert.Empty(_unkeyed);       // nothing said of a key that is down
        else Assert.Equal(new[] { (episode, false) }, _unkeyed);
    }

    /// <summary>
    /// Codex's note (stranded recheck 7): the tone coming back ends a strand
    /// with no fall, and its unkey's deadline was not disposed, as every other
    /// end disposes it. Now it is.
    /// </summary>
    [Fact]
    public void A_strand_whose_tone_comes_back_disposes_its_unkeys_deadline()
    {
        int disposed = 0;
        Rig.StartStrandedUnkeyBound = (ms, action) => { _unkeyBounds.Add(action); return new Disposal(() => disposed++); };
        OurTuneUp();
        AnotherClientsRefusedUnkey();
        Assert.Single(_unkeyBounds);                          // control: its deadline started
        Assert.Equal(0, disposed);
        Status("transmit tune=1");                            // the tone back
        Assert.False(Rig.TuneKeyStranded, "control: the rise ended the strand");
        Assert.Equal(1, disposed);
    }

    private sealed class Disposal : IDisposable
    {
        private readonly Action _then;
        public Disposal(Action then) => _then = then;
        public void Dispose() => _then();
    }

    /// <summary>The automatic unkey's own write, refused by the transport, is not taken for an unkey: at the bound the key is still stranded and the operator is told.</summary>
    [Fact]
    public void An_unkey_whose_write_fails_is_told_as_not_taken()
    {
        OurTuneUp();
        AnotherClientsRefusedUnkey();
        long episode = Rig.TuneKeyStrandedEpisode;
        var transport = _c.F.Vendor.Transport;
        try { transport.FailEveryWriteOf = "transmit tune 0"; Drain(); }
        finally { transport.FailEveryWriteOf = null; }
        Assert.Equal(0, Sent("transmit tune 0"));
        Assert.True(Rig.TuneKeyStranded);
        Assert.True(Rig.TuneAskedOrUp, "the Stop is still there");
        _unkeyBounds.Single()();
        Assert.Equal(new[] { (episode, false) }, _unkeyed);
        // The radio lets go later by itself: no unkey of ours took, so none is told as taken.
        Interlock("READY");
        Assert.False(Rig.TuneKeyStranded);
        Assert.Equal(new[] { (episode, false) }, _unkeyed);
    }

    /// <summary>The radio letting go with no unkey of ours written (the write failed) is not told as taken, even before the bound.</summary>
    [Fact]
    public void A_strand_that_ends_after_a_failed_unkey_write_is_not_told_as_taken()
    {
        OurTuneUp();
        AnotherClientsRefusedUnkey();
        var transport = _c.F.Vendor.Transport;
        try { transport.FailEveryWriteOf = "transmit tune 0"; Drain(); }
        finally { transport.FailEveryWriteOf = null; }
        Interlock("READY");
        Assert.False(Rig.TuneKeyStranded);
        Assert.Empty(_unkeyed);
    }

    /// <summary>A strand withdrawn before the queue runs (its own source names the microphone) is never unkeyed: nothing sent, nothing told.</summary>
    [Fact]
    public void A_strand_withdrawn_before_its_unkey_runs_sends_nothing()
    {
        OurTuneUp();
        AnotherClientsRefusedUnkey();
        Assert.Single(_unkeying);                             // control: taken
        Interlock("TRANSMITTING", Ours, "MIC");
        Assert.False(Rig.TuneKeyStranded, "control: withdrawn");
        Drain();
        Assert.Equal(0, Sent("transmit tune 0"));
        // Its bound started at recognition (repair round 7), and reached
        // after the strand ended it tells nothing.
        _unkeyBounds.Single()();
        Assert.Empty(_unkeyed);
    }

    /// <summary>
    /// Codex's replay (stranded recheck 6): the automatic unkey is taken, but
    /// the command queue is held up behind another item, so its first item
    /// has not run. The deadline runs from recognition, not from the queue:
    /// when it is reached with nothing written, the operator is told the
    /// unkey did not take, and the warning, the reminder and the Stop come
    /// back. When the queue moves again, the unkey's own write still asks its
    /// question, and goes once while the key is still stranded.
    /// </summary>
    [Fact]
    public void Review6_UnkeyTakenButQueueBlockedBeforeOuterItemHasDeadline()
    {
        OurTuneUp();
        AnotherClientsRefusedUnkey();
        long episode = Rig.TuneKeyStrandedEpisode;
        Assert.Single(_unkeying);                             // control: taken
        Assert.True(Rig.q.Count > 0, "control: its first item waits on the queue, not yet run");
        Assert.Equal(0, Sent("transmit tune 0"));
        Assert.Single(_unkeyBounds);                          // the deadline, armed at recognition
        Assert.Equal(FlexBase.StrandedUnkeyBoundMs, _unkeyBoundMs);
        _unkeyBounds[0]();                                   // reached while the queue is held up
        Assert.Equal(new[] { (episode, false) }, _unkeyed);   // told: it did not take
        Assert.True(Rig.TuneKeyStranded, "the warning, the reminder and the Stop remain");
        Assert.True(Rig.TuneAskedOrUp);

        Drain();                                              // the queue moves again
        Assert.Equal(1, Sent("transmit tune 0"));            // its own question still allowed it: once
        Assert.Equal(0, Rig.OwedOwnReleases);
        TheRadioLetsGo();
        Assert.False(Rig.TuneKeyStranded);
        Assert.Equal(new[] { (episode, false) }, _unkeyed);   // one outcome per unkey
    }

    /// <summary>Another station's key is never ours to unkey: a strand whose radio then names another client, before the queue runs, sends nothing.</summary>
    [Fact]
    public void A_strand_the_radio_then_gives_to_another_client_sends_nothing()
    {
        OurTuneUp();
        AnotherClientsRefusedUnkey();
        Interlock("TRANSMITTING", Theirs, "TUNE");
        Assert.False(Rig.TuneKeyStranded, "control: another client's now");
        Drain();
        Assert.Equal(0, Sent("transmit tune 0"));
        Assert.Empty(_unkeyed);
    }

    /// <summary>Another client's own tune dropped while ours is not up: no strand, so nothing sent.</summary>
    [Fact]
    public void Another_clients_key_is_never_unkeyed()
    {
        Rig.TxTune = true;
        Drain();
        Interlock("TRANSMITTING", Theirs, "TUNE");
        AnotherClientsRefusedUnkey();
        Drain();
        Assert.False(Rig.TuneKeyStranded);
        Assert.Empty(_unkeying);
        Assert.Equal(0, Sent("transmit tune 0"));
    }

    /// <summary>The microphone-source histories of Codex's probes, with the queue run: nothing is unkeyed.</summary>
    [Fact]
    public void A_microphone_key_is_never_unkeyed()
    {
        OurTuneUp();
        Interlock("TRANSMITTING", Ours, "MIC");
        AnotherClientsRefusedUnkey();
        Drain();
        Assert.Empty(_unkeying);
        Assert.Equal(0, Sent("transmit tune 0"));

        Rig.TxTune = true;
        Drain();
        Interlock("READY", 0, "");
        Status("transmit tune=0");
        Interlock("PTT_REQUESTED", Ours);
        Interlock("TRANSMITTING", Ours, "MIC");
        Drain();
        Assert.Empty(_unkeying);
        Assert.Equal(0, Sent("transmit tune 0"));
    }

    /// <summary>The operator's own Stop, asked before the queue reaches the unkey, is the only off: the unkey stands down.</summary>
    [Fact]
    public void The_operators_stop_before_the_unkey_runs_is_the_only_off()
    {
        OurTuneUp();
        AnotherClientsRefusedUnkey();
        Rig.TxTune = !Rig.TuneAskedOrUp;                      // the Stop, pressed at once
        Drain();
        Assert.Equal(1, Sent("transmit tune 0"));
        Assert.True(Rig.TuneKeyStranded, "an off of ours written: it stands until the radio lets go");
        TheRadioLetsGo();
        Assert.False(Rig.TuneKeyStranded);
        Assert.Empty(_unkeyed);
    }

    // ---- the automatic unkey keeps its own question to the bytes (repair round 7, both of Codex's rechecks of round 6) ----

    /// <summary>Run only the next item on the command queue.</summary>
    private void RunOne()
    {
        Assert.True(Rig.q.Count > 0, "control: an item is queued");
        if (Rig.q.Dequeue().Item is FlexBase.FunctionDel action) action();
    }

    /// <summary>Our key stranded, and only the automatic unkey's first item run: its forced off is queued behind it, nothing sent yet.</summary>
    private void TheUnkeysFirstItemRuns()
    {
        OurTuneUp();
        AnotherClientsRefusedUnkey();
        Assert.Single(_unkeying);                             // control: taken
        Assert.Equal(0, Sent("transmit tune 0"));
        RunOne();
        Assert.Equal(0, Sent("transmit tune 0"));            // control: the first item sends nothing itself
        Assert.True(Rig.q.Count > 0, "control: the unkey's own write is queued behind it");
        Assert.True(Rig.TuneKeyStranded, "control: still stranded");
    }

    /// <summary>
    /// Codex's replays (stranded recheck 6): the automatic unkey's first item
    /// has queued its write, and then the radio names our key's source as the
    /// microphone or a footswitch. That key is not the stranded tune's: its
    /// strand is withdrawn, and the queued write sends nothing and owes nothing.
    /// </summary>
    [Theory]
    [InlineData("MIC")]
    [InlineData("SW")]
    public void Review6_SourceChangesBetweenUnkeyQueueItems(string source)
    {
        TheUnkeysFirstItemRuns();
        Interlock("TRANSMITTING", Ours, source);
        Assert.Equal(source == "MIC" ? PTTSource.Mic : PTTSource.SW, _c.F.Vendor.Radio.PTTSource);
        Assert.Equal(Ours, _c.F.Vendor.Radio.TXClientHandle);
        Assert.Equal(InterlockState.Transmitting, _c.F.Vendor.Radio.InterlockState);
        Assert.False(Rig.TuneKeyStranded, "control: withdrawn on its own source");
        Drain();
        Assert.Equal(0, Sent("transmit tune 0"));
        Assert.Equal(1, Sent("transmit tune 1"));
        Assert.Equal(0, Rig.OwedOwnReleases);
        Assert.Empty(_unkeyed);
    }

    /// <summary>Codex's replay: between the two items the radio names no handle as the one transmitting. Ours is not positively named, so nothing is sent and nothing owed; the strand, its warning and its Stop stand.</summary>
    [Fact]
    public void Review6_UnknownOwnerBetweenUnkeyQueueItems()
    {
        TheUnkeysFirstItemRuns();
        Interlock("TRANSMITTING", 0, "TUNE");
        Assert.Equal(0u, _c.F.Vendor.Radio.TXClientHandle);
        Assert.Equal(InterlockState.Transmitting, _c.F.Vendor.Radio.InterlockState);
        Drain();
        Assert.Equal(0, Sent("transmit tune 0"));
        Assert.Equal(0, Rig.OwedOwnReleases);
        Assert.True(Rig.TuneKeyStranded, "not ended by an unnamed owner: the Stop stays");
        Assert.True(Rig.TuneAskedOrUp);
    }

    /// <summary>Codex's replay: a same-radio reconnect between the two items, our handle then reported keyed on the new connection. The strand was recognised on the old one, so its unkey sends nothing on the new.</summary>
    [Fact]
    public void Review6_ReconnectBeforeAutomaticOffInnerItem()
    {
        TheUnkeysFirstItemRuns();
        var before = _c.F.Vendor.Radio.CurrentCommandConnection;
        _c.F.Vendor.Transport.Reconnect();
        Assert.NotSame(before, _c.F.Vendor.Radio.CurrentCommandConnection);
        Interlock("TRANSMITTING", Ours, "TUNE");
        Assert.Equal(Ours, _c.F.Vendor.Radio.TXClientHandle);
        Drain();
        Assert.Equal(0, Sent("transmit tune 0"));
        Assert.Equal(0, Rig.OwedOwnReleases);
    }

    /// <summary>
    /// Repair round 9, repair 6 (Codex's stranded recheck 8): the automatic
    /// off written, its deadline reached with the key still stranded, so "did
    /// not take" is posted, and the radio then lets go. "not said": the window
    /// came to say the failure after the key had ended and dropped it; until
    /// round 9 the operator then heard nothing at all. Not said is not told,
    /// so the outcome opens again and "it took" is told, once. "said": the
    /// failure was said while the key was stranded, and stays the only
    /// outcome. "success": an unkey that took has no failure to reopen.
    /// </summary>
    [Theory]
    [InlineData("not said")]
    [InlineData("said")]
    [InlineData("success")]
    public void Review8_LateReadyAfterTheDeadlineIsStillSaid(string failure)
    {
        OurTuneUp();
        AnotherClientsRefusedUnkey();
        long episode = Rig.TuneKeyStrandedEpisode;
        Drain();
        Assert.Equal(1, Sent("transmit tune 0"));            // control: the automatic off was written
        if (failure != "success")
        {
            _unkeyBounds.Single()();                         // its deadline, the key still stranded
            Assert.Equal(new[] { (episode, false) }, _unkeyed);
        }
        TheRadioLetsGo();                                     // the radio's late let-go
        Assert.False(Rig.TuneKeyStranded, "control: the radio let go");
        if (failure == "success")
        {
            Assert.Equal(new[] { (episode, true) }, _unkeyed);
            Rig.TuneKeyStrandedUnkeyFailureNotSaid(episode);
            Assert.Equal(new[] { (episode, true) }, _unkeyed);   // no failure was posted: nothing more
            return;
        }
        Assert.Equal(new[] { (episode, false) }, _unkeyed);   // no second outcome while the failure may be said
        if (failure == "not said")
        {
            Rig.TuneKeyStrandedUnkeyFailureNotSaid(episode);  // the window dropped it: the key had ended
            Assert.Equal(new[] { (episode, false), (episode, true) }, _unkeyed);
            Rig.TuneKeyStrandedUnkeyFailureNotSaid(episode);  // once
        }
        Assert.Equal(failure == "not said" ? new[] { (episode, false), (episode, true) } : new[] { (episode, false) }, _unkeyed);
    }

    /// <summary>
    /// Codex's replay (unasked recheck 8, noted): our key stranded and its
    /// automatic off written, then the operator's Stop asked and still queued
    /// when the same radio reconnects; the rig forgets its tune writes, and the
    /// new connection reports our handle keyed on the microphone. Round 8's
    /// Stop on a strand wrote to whatever connection was current when it ran,
    /// so it went out on the new link over a key that was not its own. Now it
    /// keeps the connection captured when it was asked, and the changed one
    /// takes nothing. "same link" is Codex's control: the Stop, run on the link
    /// it was asked on, is the second off.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Review8_QueuedStrandStopKeepsItsConnection(bool reconnect)
    {
        OurTuneUp();
        AnotherClientsRefusedUnkey();
        Drain();
        Assert.Equal(1, Sent("transmit tune 0"));            // control: the automatic off, once
        Assert.True(Rig.TuneKeyStranded, "control: the radio has not let go");
        Rig.TxTune = !Rig.TuneAskedOrUp;                      // the operator's Stop, asked and not yet run
        Assert.True(Rig.q.Count > 0, "control: the Stop is queued");
        if (reconnect)
        {
            var before = _c.F.Vendor.Radio.CurrentCommandConnection;
            _c.F.Vendor.Transport.Reconnect();
            Assert.NotSame(before, _c.F.Vendor.Radio.CurrentCommandConnection);
            typeof(FlexBase).GetMethod("ForgetTuneWrites", Any)!.Invoke(Rig, null);
            Assert.False(Rig.TuneKeyStranded, "control: the connection's end ended the strand");
            Interlock("TRANSMITTING", Ours, "MIC");            // our handle keyed on the new link, the microphone
        }
        Drain();
        Assert.Equal(reconnect ? 1 : 2, Sent("transmit tune 0"));
    }

    /// <summary>
    /// Codex's replay: another station's key between the two items ends our
    /// strand. The automatic unkey was a decision about that strand, not a
    /// debt: nothing is sent while their key is up, and nothing after the
    /// radio reports READY either.
    /// </summary>
    [Fact]
    public void Review6_ForeignKeyBetweenItemsNeverOwesAutomaticOff()
    {
        TheUnkeysFirstItemRuns();
        Interlock("TRANSMITTING", Theirs, "TUNE");
        Assert.False(Rig.TuneKeyStranded, "control: another client's now");
        Drain();
        Assert.Equal(0, Sent("transmit tune 0"));
        Assert.Equal(0, Rig.OwedOwnReleases);
        Interlock("READY", Theirs, "");
        Drain();
        Assert.Equal(0, Sent("transmit tune 0"));
        Assert.Empty(_unkeyed);
    }

    /// <summary>
    /// The unasked checker's replay (recheck 6, blocker 3): our own handle
    /// reported on the microphone after the transport admitted the unkey's
    /// write and before its bytes. The strand is withdrawn there, and the
    /// question at the bytes refuses: nothing is sent, nothing owed.
    /// </summary>
    [Fact]
    public void Review6_OwnMicrophoneAtTheUnkeysBytesSendsNothing()
    {
        OurTuneUp();
        AnotherClientsRefusedUnkey();
        int hooked = 0;
        var transport = _c.F.Vendor.Transport;
        transport.BeforeTheBytes = command =>
        {
            if (command != "transmit tune 0") return;
            hooked++;
            Interlock("TRANSMITTING", Ours, "MIC");
            Assert.False(Rig.TuneKeyStranded, "control: withdrawn before the bytes");
        };
        try { Drain(); }
        finally { transport.BeforeTheBytes = null; }
        Assert.Equal(1, hooked);                              // reached: the write was admitted
        Assert.Equal(0, Sent("transmit tune 0"));
        Assert.Equal(0, Rig.OwedOwnReleases);
    }

    // ---- J1's decision and its bytes are one moment for the radio's reports (repair round 8, Codex's stranded recheck 7) ----

    private static readonly System.Reflection.MethodInfo ParseStatus =
        typeof(Radio).GetMethod("ParseStatus", BindingFlags.Instance | BindingFlags.NonPublic)!;

    /// <summary>Our handle TRANSMITTING with the composite source FlexLib's parser does not read: its cache keeps TUNE.</summary>
    private static string CompositeLine => "S0|interlock tx_client_handle=" + Hex(Ours) + " state=TRANSMITTING reason= source=MIC,SW";

    /// <summary>
    /// A reader thread dispatching one line as production does, under the
    /// connection's dispatch gate: FlexLib's parser first, then (once
    /// <paramref name="release"/> is set) the app's own reader of the line.
    /// <paramref name="parsed"/> is set, and the automatic unkey's writes so
    /// far recorded in <paramref name="offsAtParse"/>, between the two.
    /// </summary>
    private System.Threading.Tasks.Task ReaderDispatching(string line, System.Threading.ManualResetEventSlim parsed,
        System.Threading.ManualResetEventSlim release, StrongBoxInt offsAtParse) =>
        System.Threading.Tasks.Task.Run(() =>
        {
            var transport = _c.F.Vendor.Transport;
            lock (transport.ConnectionSync)
            {
                ParseStatus.Invoke(_c.F.Vendor.Radio, new object[] { line });
                offsAtParse.Value = Sent("transmit tune 0");
                parsed.Set();
                Assert.True(release.Wait(TimeSpan.FromSeconds(10)), "the reader was never released");
                transport.Deliver(line);
            }
        });

    private sealed class StrongBoxInt { public volatile int Value = -1; }

    /// <summary>
    /// Codex's replay (stranded recheck 7, the blocker): the automatic unkey
    /// admitted, and at its bytes a reader begins dispatching a line naming our
    /// handle TRANSMITTING with a composite source. Until round 8 FlexLib had
    /// parsed it (its cache still reading TUNE) and the app's reader had not
    /// yet recorded it, so the question at the bytes passed on the old TUNE
    /// and the forced off went out over a key the radio no longer named a
    /// tune. Now the unkey holds the dispatch gate from its decision through
    /// its bytes: no line can be parsed in between, so the reader's line is
    /// parsed after the off, which went once on the TUNE the radio had said.
    /// </summary>
    [Fact]
    public void Review7_CompositeLineAlreadyParsedButBeforeRawSubscriberAtBytes()
    {
        OurTuneUp();
        AnotherClientsRefusedUnkey();
        Assert.Single(_unkeying);                             // control: its source confirmed
        var transport = _c.F.Vendor.Transport;
        using var parsed = new System.Threading.ManualResetEventSlim();
        using var release = new System.Threading.ManualResetEventSlim();
        var offsAtParse = new StrongBoxInt();
        System.Threading.Tasks.Task? reader = null;
        bool parsedBeforeTheBytes = false;
        transport.BeforeTheBytes = command =>
        {
            if (command != "transmit tune 0" || reader != null) return;
            reader = ReaderDispatching(CompositeLine, parsed, release, offsAtParse);
            parsedBeforeTheBytes = parsed.Wait(TimeSpan.FromMilliseconds(400));
        };
        try { Drain(); }
        finally
        {
            transport.BeforeTheBytes = null;
            release.Set();
            if (reader != null) Assert.True(reader.Wait(TimeSpan.FromSeconds(10)), "the reader did not finish");
        }
        Assert.NotNull(reader);                               // reached: the unkey's write was admitted
        Assert.False(parsedBeforeTheBytes, "no line is parsed between the unkey's decision and its bytes");
        Assert.Equal(1, offsAtParse.Value);                   // the reader's line came after the off
        Assert.Equal(1, Sent("transmit tune 0"));            // once, on the TUNE the radio had said
        Assert.Equal(0, Rig.OwedOwnReleases);
    }

    /// <summary>
    /// A reader already part-way through dispatching a line (parsed by
    /// FlexLib, not yet read by the app) when the automatic unkey runs: the
    /// unkey cannot know what the line says, so it fails closed. It waits for
    /// the dispatch gate only for the transport's own bound, then sends
    /// nothing and owes nothing; the strand, its warning and its Stop stay,
    /// and its deadline says it did not take.
    /// </summary>
    [Fact]
    public void An_automatic_unkey_that_cannot_hold_the_reports_still_sends_nothing_and_owes_nothing()
    {
        OurTuneUp();
        AnotherClientsRefusedUnkey();
        long episode = Rig.TuneKeyStrandedEpisode;
        Assert.Single(_unkeying);                             // control: its source confirmed
        using var parsed = new System.Threading.ManualResetEventSlim();
        using var release = new System.Threading.ManualResetEventSlim();
        var reader = ReaderDispatching(CompositeLine, parsed, release, new StrongBoxInt());
        try
        {
            Assert.True(parsed.Wait(TimeSpan.FromSeconds(10)), "control: the reader is part-way through its line");
            Drain();
        }
        finally
        {
            release.Set();
            Assert.True(reader.Wait(TimeSpan.FromSeconds(10)), "the reader did not finish");
        }
        Assert.Equal(0, Sent("transmit tune 0"));
        Assert.Equal(0, Rig.OwedOwnReleases);
        Assert.True(Rig.TuneKeyStranded, "the strand, its warning and its Stop stay");
        Assert.True(Rig.TuneAskedOrUp);
        _unkeyBounds.Single()();
        Assert.Equal(new[] { (episode, false) }, _unkeyed);

        Rig.TxTune = !Rig.TuneAskedOrUp;                      // the operator's Stop is the ordinary release, unchanged
        Drain();
        Assert.Equal(1, Sent("transmit tune 0"));
    }

    /// <summary>
    /// Repair round 9, repair 2 (Codex's stranded recheck 8): the automatic
    /// unkey refused for contention alone (a report part-way through its
    /// dispatch when it was admitted) is asked again within its deadline. The
    /// reader then finishes dispatching an unchanged whole TUNE line and lets
    /// the gate go: the next attempt asks the whole question again and sends
    /// exactly one forced off, and the radio's READY says it took, once.
    /// </summary>
    [Fact]
    public void Review8_ContentionThenAFreeGateSendsExactlyOneAutomaticOff()
    {
        OurTuneUp();
        AnotherClientsRefusedUnkey();
        long episode = Rig.TuneKeyStrandedEpisode;
        Assert.Single(_unkeying);                             // control: its source confirmed
        var transport = _c.F.Vendor.Transport;
        using var holding = new System.Threading.ManualResetEventSlim();
        using var contended = new System.Threading.ManualResetEventSlim();
        var reader = System.Threading.Tasks.Task.Run(() =>
        {
            lock (transport.ConnectionSync)
            {
                holding.Set();
                Assert.True(contended.Wait(TimeSpan.FromSeconds(10)), "the reader was never released");
                Interlock("TRANSMITTING", Ours, "TUNE");      // the same key, unchanged, a whole line
            }
        });
        System.Threading.Tasks.Task? drain = null;
        try
        {
            Assert.True(holding.Wait(TimeSpan.FromSeconds(10)), "control: the reader holds the dispatch gate");
            drain = System.Threading.Tasks.Task.Run(Drain);
            var until = DateTime.UtcNow.AddSeconds(5);
            while (Rig.StrandedUnkeyContentions == 0 && DateTime.UtcNow < until) System.Threading.Thread.Sleep(5);
            Assert.True(Rig.StrandedUnkeyContentions > 0, "reached: the automatic unkey was refused for contention");
            Assert.Equal(0, Sent("transmit tune 0"));
        }
        finally
        {
            contended.Set();
            Assert.True(reader.Wait(TimeSpan.FromSeconds(10)), "the reader did not finish");
            Assert.True(drain?.Wait(TimeSpan.FromSeconds(10)) ?? true, "the queue did not drain");
        }
        Drain();
        Assert.Equal(1, Sent("transmit tune 0"));             // asked again, and once
        Assert.Equal(0, Rig.OwedOwnReleases);
        TheRadioLetsGo();
        Assert.Equal(new[] { (episode, true) }, _unkeyed);
        _unkeyBounds.Single()();                             // its deadline, late: nothing more
        Assert.Equal(new[] { (episode, true) }, _unkeyed);
        Assert.Equal(1, Sent("transmit tune 0"));
    }

    /// <summary>
    /// Codex's replay (stranded recheck 8, the blocker): the automatic unkey is
    /// admitted while an earlier write holds the transport's write gate. Round 8
    /// took the reader's dispatch gate before the write and held it while the
    /// transport waited, unbounded, for that earlier writer, so a complete
    /// newer report (our handle on the microphone, another client's tune, the
    /// radio letting go) could not be dispatched, and when the writer let go the
    /// off went out on the frozen TUNE. Now the dispatch gate is let go before
    /// any wait for the write gate: the reader dispatches the report while the
    /// unkey waits, and the unkey's question at its bytes, under both gates,
    /// refuses it. "TUNE" is the positive control: the same report unchanged,
    /// one forced off, and the unkey took at READY.
    /// </summary>
    [Theory]
    [InlineData("MIC")]
    [InlineData("foreign")]
    [InlineData("READY")]
    [InlineData("TUNE")]
    public void Review8_ReaderCannotDispatchWhileAutomaticOffWaitsForBusyWriteGate(string report)
    {
        OurTuneUp();
        AnotherClientsRefusedUnkey();
        long episode = Rig.TuneKeyStrandedEpisode;
        Assert.Single(_unkeying);                             // control: its source confirmed
        var transport = _c.F.Vendor.Transport;
        var writeGate = (CommandWriteGate)typeof(CommandCommunicationBase).GetField("_writeGate", Any)!.GetValue(transport)!;
        using var admitted = new System.Threading.ManualResetEventSlim();
        transport.BeforeTheBytes = command => { if (command == "transmit tune 0") admitted.Set(); };
        writeGate.Enter(false);                               // an earlier write holds the write gate
        bool gateHeld = true;
        System.Threading.Tasks.Task? drain = null;
        try
        {
            drain = System.Threading.Tasks.Task.Run(Drain);
            Assert.True(admitted.Wait(TimeSpan.FromSeconds(10)), "reached: the automatic unkey was admitted and is at the write gate");
            using var started = new System.Threading.ManualResetEventSlim();
            var reader = System.Threading.Tasks.Task.Run(() =>
            {
                started.Set();
                switch (report)
                {
                    case "MIC": Interlock("TRANSMITTING", Ours, "MIC"); break;
                    case "foreign": Interlock("TRANSMITTING", Theirs, "TUNE"); break;
                    case "READY": TheRadioLetsGo(); break;
                    default: Interlock("TRANSMITTING", Ours, "TUNE"); break;
                }
            });
            Assert.True(started.Wait(TimeSpan.FromSeconds(10)), "control: the reader started");
            Assert.True(reader.Wait(TimeSpan.FromSeconds(2)),
                "the reader dispatches the radio's report while the automatic unkey only waits for the busy writer");
            Assert.False(drain.IsCompleted, "control: the automatic unkey is still waiting for the write gate");
            Assert.Equal(0, Sent("transmit tune 0"));
            writeGate.Exit();
            gateHeld = false;
            Assert.True(drain.Wait(TimeSpan.FromSeconds(10)), "the automatic unkey finished once the write gate was free");
        }
        finally
        {
            transport.BeforeTheBytes = null;
            if (gateHeld) writeGate.Exit();
            drain?.Wait(TimeSpan.FromSeconds(10));
        }
        Assert.Equal(0, Rig.OwedOwnReleases);                 // the automatic off owes nothing
        if (report != "TUNE")
        {
            Assert.Equal(0, Sent("transmit tune 0"));         // never on the frozen TUNE
            Assert.False(Rig.TuneKeyStranded, "control: the report ended the strand");
            return;
        }
        Assert.Equal(1, Sent("transmit tune 0"));             // the unchanged report: one forced off
        TheRadioLetsGo();
        Assert.Equal(new[] { (episode, true) }, _unkeyed);
    }

    /// <summary>The same window with another station's key: their carrier refuses the automatic unkey at its bytes, and it is not owed.</summary>
    [Fact]
    public void Another_stations_key_at_the_unkeys_bytes_refuses_it_and_owes_nothing()
    {
        OurTuneUp();
        AnotherClientsRefusedUnkey();
        int hooked = 0;
        var transport = _c.F.Vendor.Transport;
        transport.BeforeTheBytes = command =>
        {
            if (command != "transmit tune 0" || hooked++ > 0) return;
            Interlock("TRANSMITTING", Theirs, "TUNE");
        };
        try
        {
            Drain();
            Assert.Equal(1, hooked);
            Assert.Equal(0, Sent("transmit tune 0"));
            Assert.Equal(0, Rig.OwedOwnReleases);
            Interlock("READY", Theirs, "");
            Drain();
        }
        finally { transport.BeforeTheBytes = null; }
        Assert.Equal(0, Sent("transmit tune 0"));
    }

    /// <summary>The control: the operator's own Stop refused at its bytes for another station's carrier is still the ordinary release, owed, and sent once the radio reports READY.</summary>
    [Fact]
    public void The_operators_stop_refused_at_its_bytes_for_another_station_is_still_owed()
    {
        OurTuneUp();
        AnotherClientsRefusedUnkey();
        Rig.TxTune = !Rig.TuneAskedOrUp;                      // the Stop, before the unkey runs
        int hooked = 0;
        var transport = _c.F.Vendor.Transport;
        transport.BeforeTheBytes = command =>
        {
            if (command != "transmit tune 0" || hooked++ > 0) return;
            Interlock("TRANSMITTING", Theirs, "TUNE");
        };
        try
        {
            Drain();
            Assert.Equal(1, hooked);
            Assert.Equal(0, Sent("transmit tune 0"));
            Assert.Equal(1, Rig.OwedOwnReleases);
            Interlock("READY", Theirs, "");
            Drain();
        }
        finally { transport.BeforeTheBytes = null; }
        Assert.Equal(1, Sent("transmit tune 0"));
        Assert.Equal(0, Rig.OwedOwnReleases);
    }

    /// <summary>
    /// Codex's replay (unasked recheck 7, B3): the automatic unkey's off was
    /// written ("written") but the radio still reports our key; at its bound
    /// the operator presses Stop. That Stop is the ordinary own release:
    /// refused at its bytes for another station's carrier ("bytes"), or that
    /// carrier reported before the Stop's queued write runs ("between"), it is
    /// owed once and sent once when the radio reports READY. Before round 8 the
    /// automatic off's write receipt had cleared the request, so the Stop owed
    /// nothing. "failed" is Codex's control: the automatic write failed
    /// locally, and the Stop owed once before and after.
    /// </summary>
    [Theory]
    [InlineData("written", "bytes")]
    [InlineData("written", "between")]
    [InlineData("failed", "bytes")]
    public void Review7_ManualStopOwedAfterAutomaticAttempt(string automatic, string when)
    {
        OurTuneUp();
        AnotherClientsRefusedUnkey();
        long episode = Rig.TuneKeyStrandedEpisode;
        var transport = _c.F.Vendor.Transport;
        if (automatic == "failed")
        {
            try { transport.FailEveryWriteOf = "transmit tune 0"; Drain(); }
            finally { transport.FailEveryWriteOf = null; }
        }
        else Drain();
        int automaticSent = automatic == "written" ? 1 : 0;
        Assert.Equal(automaticSent, Sent("transmit tune 0"));   // control: the automatic off, written or not
        _unkeyBounds.Single()();
        Assert.Equal(new[] { (episode, false) }, _unkeyed);     // control: it did not take
        Assert.True(Rig.TuneKeyStranded, "control: still stranded");
        Assert.True(Rig.TuneAskedOrUp, "control: the next press is a Stop");
        Assert.Equal(0, Rig.OwedOwnReleases);                   // control: the automatic off owes nothing

        Rig.TxTune = !Rig.TuneAskedOrUp;                        // the operator's Stop
        int hooked = 0;
        if (when == "between") Interlock("TRANSMITTING", Theirs, "TUNE");
        else transport.BeforeTheBytes = command =>
        {
            if (command != "transmit tune 0" || hooked++ > 0) return;
            Interlock("TRANSMITTING", Theirs, "TUNE");
        };
        try
        {
            Drain();
            if (when == "bytes") Assert.Equal(1, hooked);         // reached: the Stop's write was admitted
            Assert.False(Rig.TuneKeyStranded, "control: another station's carrier ended our strand");
            Assert.Equal(automaticSent, Sent("transmit tune 0"));   // nothing over their carrier
            Assert.Equal(1, Rig.OwedOwnReleases);                // the Stop is owed
            Interlock("READY", Theirs, "");
            Drain();
        }
        finally { transport.BeforeTheBytes = null; }
        Assert.Equal(automaticSent + 1, Sent("transmit tune 0"));   // sent once, at READY
        Assert.Equal(0, Rig.OwedOwnReleases);
        Assert.Equal(1, Sent("transmit tune 1"));               // never a tune ON
    }

    /// <summary>
    /// Codex's note: the automatic unkey's first item has run and its write is
    /// queued, then the operator presses Stop. Both drain before the radio
    /// says anything. One forced off goes, the operator's: the automatic write
    /// stands down for the tune write asked after it.
    /// </summary>
    [Fact]
    public void Review6_AutoOffAlreadyQueuedThenOperatorStop()
    {
        TheUnkeysFirstItemRuns();
        Rig.TxTune = !Rig.TuneAskedOrUp;                      // the operator's Stop, behind the unkey's own write
        Drain();
        Assert.Equal(1, Sent("transmit tune 0"));
        Assert.Equal(1, Sent("transmit tune 1"));
        Interlock("READY", Ours, "");
        Assert.False(Rig.TuneKeyStranded);
        Assert.Empty(_unkeyed);                               // the off that went was the operator's, not told as the unkey's
    }

    // ---- a stale source never strands a different key (repair round 5, Codex's stranded recheck 4) ----

    /// <summary>
    /// Codex's replay with the real parser: after the bound, our handle
    /// PTT_REQUESTED, source TUNE (still on its way), then the same handle
    /// TRANSMITTING, source MIC. FlexLib sets the state before the source, so
    /// the previous line's TUNE is read at the state's change. Round 5
    /// recognised the key there and withdrew it when MIC arrived; from repair
    /// round 6 the decision waits for the line's end, on one report, so the
    /// key is never recognised, even for an instant. Nothing is sent.
    /// </summary>
    [Fact]
    public void A_late_recognition_on_the_previous_lines_tune_source_is_withdrawn_by_a_microphone_source()
    {
        var ended = new List<long>();
        Rig.TuneKeyStrandedEnded += ended.Add;
        OurOnThenAnEarlyZero();
        _bound!();
        Interlock("PTT_REQUESTED", Ours);                     // source TUNE: on its way, waits
        Assert.True(Rig.LateOwnKeyWatched, "control: still waiting");
        Assert.False(Rig.TuneKeyStranded);

        Interlock("TRANSMITTING", Ours, "MIC");

        Assert.Equal(InterlockState.Transmitting, _c.F.Vendor.Radio.InterlockState);
        Assert.Equal(Ours, _c.F.Vendor.Radio.TXClientHandle);
        Assert.Equal(PTTSource.Mic, _c.F.Vendor.Radio.PTTSource);
        Assert.Empty(_stranded);                              // never recognised: decided at the line's end, on MIC
        Assert.False(Rig.TuneKeyStranded, "a key whose own source is the microphone is not our tune stranded");
        Assert.Empty(ended);
        Assert.False(Rig.TuneAskedOrUp);
        Assert.False(Rig.TuneAskedOrUpWithoutWaiting);
        Assert.False(Rig.TuneCarrierUp);
        Assert.False(Rig.LateOwnKeyWatched);
        Assert.Equal(0, Sent("transmit tune 0"));
        Assert.Equal(1, Sent("transmit tune 1"));
    }

    /// <summary>The control: the same history whose key names TUNE stays stranded, and nothing withdraws it.</summary>
    [Fact]
    public void A_late_recognition_whose_key_names_tune_stays_stranded()
    {
        var ended = new List<long>();
        Rig.TuneKeyStrandedEnded += ended.Add;
        OurOnThenAnEarlyZero();
        _bound!();
        Interlock("PTT_REQUESTED", Ours);
        Interlock("TRANSMITTING", Ours, "TUNE");
        Assert.True(Rig.TuneKeyStranded);
        Assert.Single(_stranded);
        Assert.Empty(ended);
        Assert.True(Rig.TuneAskedOrUp);
    }

    // ---- a late key's tone can come back (repair round 5, Codex's stranded recheck 4) ----

    /// <summary>After the bound, the radio's tone comes back and the interlock names our handle TRANSMITTING, source TUNE: the rise is adopted as ours, and the watch is kept.</summary>
    private void TheLateKeysToneComesBack()
    {
        Status("transmit tune=1");
        Assert.True(_c.F.Vendor.Radio.TXTune, "control: the tone is back");
        Interlock("TRANSMITTING", Ours);
        Assert.Equal(PTTSource.TUNE, _c.F.Vendor.Radio.PTTSource);
        Assert.False(Rig.TuneRiseHeldAsNotOurs, "control: the rise is adopted as ours");
        Assert.True(CycleOpen, "control: the adopted rise opened a cycle");
        Assert.True(Rig.TuneAskedOrUp, "control: the Stop is there while the tone is up");
        Assert.False(Rig.TuneKeyStranded);
        Assert.True(Rig.LateOwnKeyWatched, "the adopted rise keeps the watch");
    }

    /// <summary>Another client's refused unkey drops the returned tone with our key still up: our key stranded, judged against the watched ON, and the Stop is one forced tune off.</summary>
    private void TheReturnedTonesFallIsOurKeyStranded(int strandsBefore)
    {
        AnotherClientsRefusedUnkey();

        Assert.Equal(InterlockState.Transmitting, _c.F.Vendor.Radio.InterlockState);
        Assert.Equal(Ours, _c.F.Vendor.Radio.TXClientHandle);
        Assert.Equal(PTTSource.TUNE, _c.F.Vendor.Radio.PTTSource);
        Assert.False(_c.F.Vendor.Radio.TXTune);              // the tone is down again
        Assert.True(Rig.TuneKeyStranded, "a late key whose tone came back and fell again is still our key stranded");
        Assert.Equal(strandsBefore + 1, _stranded.Count);    // the warning's begin, once more
        Assert.Equal(1, _falls);                              // no fall: only the bound's
        Assert.True(CycleOpen);                               // no tuneResult yet
        Assert.True(Rig.TuneAskedOrUp, "own keyed transmitter, tone off, stop must remain available");
        Assert.True(Rig.TuneAskedOrUpWithoutWaiting);
        Assert.True(Rig.TuneCarrierUp);
        Assert.Equal(0, Sent("transmit tune 0"));

        Rig.TxTune = !Rig.TuneAskedOrUp;                      // the Stop
        Drain();
        Assert.Equal(1, Sent("transmit tune 0"));            // our forced tune off, once
        Assert.Equal(1, Sent("transmit tune 1"));            // never a tune ON
        Assert.True(Rig.TuneKeyStranded, "an off of ours written: it stands until the radio lets go");
        TheRadioLetsGo();
        Assert.False(Rig.TuneKeyStranded);
        Assert.Equal(2, _falls);                              // the key's own end is told
        Assert.False(CycleOpen);
        Assert.False(Rig.TuneAskedOrUp);
        Assert.False(Rig.LateOwnKeyWatched);
    }

    /// <summary>Codex's replay: the early zero, its bound, the tone back and adopted as ours, then another client's refused unkey drops it with our key still up.</summary>
    [Fact]
    public void A_late_keys_tone_that_comes_back_and_falls_again_is_still_our_key_stranded()
    {
        OurOnThenAnEarlyZero();
        _bound!();
        Assert.Equal(1, _falls);                              // control: the question ended, as ordinary
        Assert.False(Rig.TuneAskedOrUp, "control: the question ended");
        TheLateKeysToneComesBack();
        TheReturnedTonesFallIsOurKeyStranded(strandsBefore: 0);
    }

    /// <summary>The same class one step on: our late key recognised stranded, its tone back, then dropped again. It is stranded again.</summary>
    [Fact]
    public void A_late_strands_tone_that_comes_back_and_falls_again_strands_it_again()
    {
        OurOnThenAnEarlyZero();
        _bound!();
        Interlock("TRANSMITTING", Ours);
        Assert.True(Rig.TuneKeyStranded, "control: our late key stranded");
        Assert.Single(_stranded);
        Status("transmit tune=1");                            // the tone back
        Assert.False(Rig.TuneKeyStranded);
        Assert.True(Rig.LateOwnKeyWatched, "a late strand whose tone comes back is watched again");
        Assert.True(CycleOpen);
        Assert.True(Rig.TuneAskedOrUp);
        TheReturnedTonesFallIsOurKeyStranded(strandsBefore: 1);
    }

    /// <summary>
    /// A fresh Tune ON run over the returned tone writes nothing (FlexLib's
    /// cache already reads on) and is credited as continuing our tune. It is
    /// not a write, so it replaces no watched ON: the tone's next fall with
    /// our key still up is our key stranded.
    /// </summary>
    [Fact]
    public void A_no_op_tune_over_a_late_keys_returned_tone_does_not_end_the_watch()
    {
        OurOnThenAnEarlyZero();
        _bound!();
        TheLateKeysToneComesBack();
        Rig.TxTune = true;                                    // a fresh Tune ON, not a press (the press reads Stop here)
        Drain();
        Assert.Equal(1, Sent("transmit tune 1"));            // control: FlexLib wrote nothing
        Assert.True(Rig.LateOwnKeyWatched, "a no-op wrote nothing, so the watch stands");
        TheReturnedTonesFallIsOurKeyStranded(strandsBefore: 0);
    }

    /// <summary>The control: the returned tone ended on the radio's side, the interlock first, is an ordinary fall, and nothing is stranded.</summary>
    [Fact]
    public void A_late_keys_returned_tone_the_radio_ends_is_an_ordinary_fall()
    {
        OurOnThenAnEarlyZero();
        _bound!();
        TheLateKeysToneComesBack();
        Interlock("UNKEY_REQUESTED", Ours);
        Interlock("READY", Ours, "");
        Assert.False(Rig.LateOwnKeyWatched);                  // our key has ended
        Status("transmit tune=0");
        Assert.False(Rig.TuneKeyStranded);
        Assert.Empty(_stranded);
        Assert.Equal(2, _falls);
        Assert.False(CycleOpen);
        Assert.False(Rig.TuneAskedOrUp);
        Assert.Equal(0, Sent("transmit tune 0"));
    }

    /// <summary>Its tune's NotKeyed answer decides it: ordinary.</summary>
    [Fact]
    public void An_early_zero_completes_at_its_tunes_notkeyed_answer()
    {
        OurOnThenAnEarlyZero();
        Rig.RevokeTuneOnsThrough(Rig.TuneOnsAsked, "the tune's answer was NotKeyed");
        Assert.Equal(1, _falls);
        Assert.False(Rig.TuneAskedOrUp);
        _bound!();
        Assert.Equal(1, _falls);
    }

    /// <summary>The interlock moving to an idle state with no transmitting client, after the zero, decides it: ordinary.</summary>
    [Fact]
    public void An_early_zero_completes_when_the_interlock_reports_idle_after_it()
    {
        OurOnThenAnEarlyZero();
        Interlock("NOT_READY", 0, "");
        Assert.Equal(1, _falls);
        Assert.False(Rig.TuneKeyStranded);
        Assert.Empty(_stranded);
    }

    /// <summary>Our own Stop during the early zero completes it at its bytes, with our forced tune off.</summary>
    [Fact]
    public void An_early_zero_completes_at_our_tune_off()
    {
        OurOnThenAnEarlyZero();
        Rig.TxTune = !Rig.TuneAskedOrUp;
        Drain();
        Assert.Equal(1, Sent("transmit tune 0"));
        Assert.Equal(1, _falls);
        Interlock("TRANSMITTING", Ours);
        Assert.False(Rig.TuneKeyStranded);
    }

    /// <summary>A held fall the interlock then gives to another client is ordinary, never ours.</summary>
    [Fact]
    public void A_held_fall_the_interlock_gives_to_another_client_is_ordinary()
    {
        Rig.TxTune = true;
        Drain();
        Interlock("TRANSMITTING", 0);
        AnotherClientsRefusedUnkey();
        Interlock("TRANSMITTING", Theirs, "SW");
        Assert.False(Rig.TuneKeyStranded);
        Assert.Empty(_stranded);
        Assert.Equal(1, _falls);
    }

    /// <summary>A held fall, then our own Stop at the bytes: the ordinary fall completes, once.</summary>
    [Fact]
    public void A_held_fall_completes_at_our_tune_off()
    {
        Rig.TxTune = true;
        Drain();
        Interlock("PTT_REQUESTED");
        AnotherClientsRefusedUnkey();
        Assert.Equal(0, _falls);
        Rig.TxTune = !Rig.TuneAskedOrUp;                      // the Stop
        Drain();
        Assert.Equal(1, Sent("transmit tune 0"));
        Assert.Equal(1, _falls);
        Interlock("TRANSMITTING");                            // a late report decides nothing now
        Assert.False(Rig.TuneKeyStranded);
        Assert.Equal(1, _falls);
    }

    /// <summary>The rule, pure: which interlock readings strand, hold, or pass a fall.</summary>
    [Theory]
    [InlineData(InterlockState.Transmitting, Ours, "Stranded")]
    [InlineData(InterlockState.Transmitting, 0u, "Undecided")]
    [InlineData(InterlockState.PTTRequested, Ours, "Undecided")]
    [InlineData(InterlockState.PTTRequested, 0u, "Undecided")]
    [InlineData(InterlockState.PTTRequested, Theirs, "Ordinary")]
    [InlineData(InterlockState.Transmitting, Theirs, "Ordinary")]
    [InlineData(InterlockState.UnkeyRequested, Ours, "Ordinary")]
    [InlineData(InterlockState.Ready, Ours, "Ordinary")]
    [InlineData(InterlockState.NotReady, Ours, "Ordinary")]
    [InlineData(InterlockState.Receive, Ours, "Ordinary")]
    public void The_interlock_decides_a_fall(InterlockState state, uint client, string verdict) =>
        Assert.Equal(verdict, FlexBase.JudgeTuneFall(state, client, Ours).ToString());

    /// <summary>Another client's carrier is never claimed as stranded or ours.</summary>
    [Fact]
    public void Another_clients_carrier_is_never_stranded()
    {
        Rig.TxTune = true;
        Drain();
        Interlock("TRANSMITTING", Theirs, "TUNE");
        AnotherClientsRefusedUnkey();
        Assert.False(Rig.TuneKeyStranded);
        Assert.Equal(1, _falls);
    }

    /// <summary>A tune flag we never asked for (the ATU's own cycle, another client's tune) never strands us, whatever the interlock reads.</summary>
    [Fact]
    public void A_tune_flag_we_never_asked_for_is_never_stranded()
    {
        Status("transmit tune=1");
        Interlock("TRANSMITTING", Ours, "TUNE");
        AnotherClientsRefusedUnkey();
        Assert.False(Rig.TuneKeyStranded);
        Assert.Equal(1, _falls);
    }

    [Fact]
    public void After_an_off_was_asked_a_radio_report_is_an_ordinary_fall()
    {
        OurTuneUp();
        Rig.TxTune = false;                                   // asked, still queued
        AnotherClientsRefusedUnkey();
        Assert.False(Rig.TuneKeyStranded);
        Assert.Equal(1, _falls);
        Drain();
    }

    // ---- it stays visible ----

    [Fact]
    public void A_stranded_key_counts_as_our_tune_up_so_the_next_press_is_a_stop()
    {
        OurTuneUp();
        AnotherClientsRefusedUnkey();
        Assert.False(_c.F.Vendor.Radio.TXTune);               // control: the flag alone reads off
        Assert.True(Rig.TuneAskedOrUp);                       // the press gate's question: a Stop
        Assert.True(Rig.TuneAskedOrUpWithoutWaiting);         // the Tune carrier button stays checked
        Assert.True(Rig.TuneCarrierUp);                       // the #860 reminder keeps reminding

        Interlock("READY");
        Assert.False(Rig.TuneAskedOrUp);
        Assert.False(Rig.TuneAskedOrUpWithoutWaiting);
        Assert.False(Rig.TuneCarrierUp);
    }

    /// <summary>The button's read never waits for a tune write; a stranded key is up whatever that write holds.</summary>
    [Fact]
    public void The_buttons_read_shows_a_stranded_key_while_a_tune_write_holds_its_lock()
    {
        OurTuneUp();
        AnotherClientsRefusedUnkey();
        object gate = typeof(FlexBase).GetField("_tuneWriteGate", Any)!.GetValue(Rig)!;
        using var held = new System.Threading.ManualResetEventSlim();
        using var release = new System.Threading.ManualResetEventSlim();
        var holder = System.Threading.Tasks.Task.Run(() =>
        {
            lock (gate) { held.Set(); release.Wait(10_000); }
        });
        try
        {
            Assert.True(held.Wait(10_000));
            Assert.True(Rig.TuneAskedOrUpWithoutWaiting);     // known, not "unknown"
        }
        finally { release.Set(); holder.Wait(10_000); }
    }

    /// <summary>The menu's Tune Carrier item and the action list read our tune the way the press gate does, so a stranded key shows as on and its item is a Stop that no power reading refuses.</summary>
    [Theory]
    [InlineData("JJFlexWpf/NativeMenuBar.cs", "if (Rig?.TuneAskedOrUp == false && (ZeroPowerDoors.RefuseTuneOverAnotherStationsTune(Rig, \"the tune menu\", afterMenu: true)")]
    [InlineData("JJFlexWpf/NativeMenuBar.cs", "() => Rig?.TuneAskedOrUp == true);")]
    [InlineData("JJFlexWpf/MainWindow.xaml.cs", "bool tuning = RigControl.TuneAskedOrUp;")]
    public void The_menu_and_the_action_list_read_a_stranded_key_as_our_tune(string file, string line)
    {
        string root = RepoRoot();
        string src = System.IO.File.ReadAllText(System.IO.Path.Combine(root, file));
        Assert.Contains(line, src);
    }

    // ---- Stop unkeys it ----

    /// <summary>
    /// M1 (measured four times on the 8600): `transmit tune 0` from our side
    /// ENDS a stranded key, UNKEY_REQUESTED then READY about 80 ms later; `xmit
    /// 0` is accepted and leaves it keyed. FlexLib's cache already reads off,
    /// so the Stop is FORCED, and it is the tune off, not xmit.
    /// </summary>
    [Fact]
    public void The_next_tune_press_on_a_stranded_key_sends_the_forced_tune_off()
    {
        OurTuneUp();
        AnotherClientsRefusedUnkey();
        Assert.True(Rig.TuneKeyStranded, "control: stranded");

        Rig.TxTune = !Rig.TuneAskedOrUp;                      // the window's press: a Stop
        Drain();

        Assert.Equal(1, Sent("transmit tune 0"));
        Assert.Equal(1, Sent("transmit tune 1"));             // only the first ON, no second
        Assert.Equal(0, Sent("xmit 0"));                      // M1: no xmit 0
        // Not ended at the bytes (repair round 7): the radio letting go ends it.
        Assert.True(Rig.TuneKeyStranded);
        Assert.Equal(0, _falls);
        Interlock("UNKEY_REQUESTED");
        Assert.True(Rig.TuneKeyStranded);
        Interlock("READY");
        Assert.False(Rig.TuneKeyStranded);
        Assert.Equal(1, _falls);
        Assert.False(CycleOpen);
        Interlock("READY");
        Assert.Equal(1, _falls);                              // once
    }

    /// <summary>The emergency stops (the kill switch, the PTT controller's hard kill and its DropCarrierNow) all drop the tune carrier through TransmitKillSwitch.DropCarrier, unconditionally: it sends the forced tune off too.</summary>
    [Fact]
    public void An_emergency_stop_on_a_stranded_key_sends_the_forced_tune_off()
    {
        OurTuneUp();
        AnotherClientsRefusedUnkey();
        Assert.True(Rig.TuneKeyStranded, "control: stranded");

        TransmitKillSwitch.DropCarrier(Rig, TransmitKillSwitch.Carrier.Mox);
        TransmitKillSwitch.DropCarrier(Rig, TransmitKillSwitch.Carrier.Tune);
        Drain();

        Assert.Equal(1, Sent("transmit tune 0"));
        Assert.True(Rig.TuneKeyStranded, "an off of ours written: it stands until the radio lets go");
        TheRadioLetsGo();
        Assert.False(Rig.TuneKeyStranded);
        Assert.Equal(1, _falls);
    }

    [Theory]
    [InlineData("TransmitKillSwitch.DropCarrier(rig, TransmitKillSwitch.Carrier.Tune);", 3)]   // the hard kill, DropCarrierNow and, since #1492, every other safety stop (SetTx)
    public void The_ptt_controllers_stops_drop_the_tune_carrier(string line, int times)
    {
        string src = System.IO.File.ReadAllText(System.IO.Path.Combine(RepoRoot(), "JJFlexWpf/PttSafetyController.cs"));
        int count = 0;
        for (int i = src.IndexOf(line, StringComparison.Ordinal); i >= 0; i = src.IndexOf(line, i + 1, StringComparison.Ordinal)) count++;
        Assert.Equal(times, count);
    }

    // ---- it is said once ----

    /// <summary>The window hears the stranded key, says it through its notice, and retires it when the key lets go; the reminder asks whether one holds.</summary>
    [Theory]
    [InlineData("RigControl.TuneKeyStrandedBegan += TuneKeyStrandedHandler;", 1)]
    [InlineData("if (!StrandedTuneNotice.FromTheRigNow(RigControl, episode))", 3)]   // the begin, and the unkey's two handlers
    [InlineData("if (!StrandedTuneNotice.FromTheRigNow(RigControl, episode)) return;", 2)]   // the unkey's two handlers (J1, repair round 6)
    [InlineData("RigControl.TuneKeyStrandedUnkeying += TuneKeyStrandedUnkeyingHandler;", 1)]
    [InlineData("RigControl.TuneKeyStrandedUnkeying -= TuneKeyStrandedUnkeyingHandler;", 2)]
    [InlineData("RigControl.TuneKeyStrandedUnkeyed += TuneKeyStrandedUnkeyedHandler;", 1)]
    [InlineData("RigControl.TuneKeyStrandedUnkeyed -= TuneKeyStrandedUnkeyedHandler;", 2)]
    [InlineData("_strandedTuneNotice?.UnkeyStarted(episode);", 1)]
    [InlineData("StrandedTuneNotice.SayUnkeyOutcome(took);", 1)]   // at its submission, in SayStrandedUnkeyOutcome (repair round 8)
    [InlineData("StrandedTuneNotice.SayUnkeyOutcome(said);", 0)]
    [InlineData("Dispatcher.BeginInvoke(new Action(() => SayStrandedUnkeyOutcome(episode, said)))", 1)]
    [InlineData("if (!took && !(RigControl is FlexBase rig && rig.TuneKeyStranded && rig.TuneKeyStrandedEpisode == episode))", 1)]   // a failure only while that key is still stranded (repair round 8)
    [InlineData("if (e.Status == \"InProgress\") TuneToggleFollowsTheFlag();", 1)]   // an adopted late rise checks the button (repair round 6)
    [InlineData("(rig.TuneKeyStranded || rig.OurTuneToneUp)", 1)]
    [InlineData("Tracing.TraceLine(rig.TuneKeyStranded", 1)]   // the trace says which (repair round 7)
    [InlineData("? \"TuneToggle: our transmitter is still keyed by our tune without its tone (a stranded key); the Tune carrier button is checked\"", 1)]
    [InlineData("TraceLine(\"TuneToggle: our transmitter is still keyed by our tune without its tone", 0)]   // never for both branches
    [InlineData(": \"TuneToggle: our own tune's tone is up; the Tune carrier button is checked\"", 1)]
    [InlineData("RigControl.TuneKeyStrandedBegan -= TuneKeyStrandedHandler;", 2)]
    [InlineData("if (_strandedTuneNotice.SayIfStillStranded(same && rig.TuneKeyStranded, rig.TuneKeyStrandedEpisode, episode))", 1)]
    [InlineData("Interval = TimeSpan.FromMilliseconds(StrandedTuneNotice.SayAfterMs),", 1)]
    [InlineData("_strandedTuneNotice?.End(\"the radio dropping tune\");", 0)]   // its own episode only (repair round 5)
    [InlineData("if (episode != 0 && _strandedTuneNotice != null && !_strandedTuneNotice.End(episode, \"the radio dropping tune\")) return false;", 1)]
    [InlineData("_tuneReminder.Stranded = () => RigControl?.TuneKeyStranded == true;", 1)]
    [InlineData("RigControl.TuneKeyStrandedEnded += TuneKeyStrandedEndedHandler;", 1)]
    [InlineData("RigControl.TuneKeyStrandedEnded -= TuneKeyStrandedEndedHandler;", 2)]
    [InlineData("_tuneReminder.Withdraw(\"the tune tone stopped with our key still up\");", 1)]
    [InlineData("_tuneReminder.Withdraw(\"the stranded tune key ended\");", 1)]
    [InlineData("if (!_strandedTuneNotice.End(episode, \"the stranded tune key ended\")) return;", 1)]   // its own episode only (repair round 4)
    [InlineData("_tuneReminder.Restart(TuneReminderClock());", 2)]   // the warning said, or the unkey that did not take said (J1)
    [InlineData("RigControl is FlexBase rig && _strandedTuneNotice.OwnsTheFirstSentence(rig.TuneKeyStrandedEpisode);", 1)]
    [InlineData("if (!rig.IsConnected) StopStrandedTuneNotice(\"the connection fell\");", 1)]
    [InlineData("StopStrandedTuneNotice(\"the radio's events were unwired\");", 1)]
    [InlineData("StopStrandedTuneNotice(\"the radio powered off\");", 1)]
    [InlineData("StopStrandedTuneNotice(why);", 0)]
    public void The_window_says_a_stranded_key_once_and_retires_it(string line, int times)
    {
        string src = System.IO.File.ReadAllText(System.IO.Path.Combine(RepoRoot(), "JJFlexWpf/MainWindow.xaml.cs"));
        int count = 0;
        for (int i = src.IndexOf(line, StringComparison.Ordinal); i >= 0; i = src.IndexOf(line, i + 1, StringComparison.Ordinal)) count++;
        Assert.Equal(times, count);
    }

    [Fact]
    public void Its_sentence_is_keyed_by_its_own_subject()
    {
        Assert.Equal("tune-key-stranded", Speech.SpeechSubject.TuneKeyStranded);
        string src = System.IO.File.ReadAllText(System.IO.Path.Combine(RepoRoot(), "JJFlexWpf/StrandedTuneNotice.cs"));
        Assert.Contains("Lexicon.Get(\"audio.tune.key_stranded\")", src);
        Assert.Contains("subject: SpeechSubject.TuneKeyStranded", src);
    }

    private static string RepoRoot()
    {
        var dir = new System.IO.DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !System.IO.File.Exists(System.IO.Path.Combine(dir.FullName, "JJFlexRadio.sln"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }
}
