using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Radios;
using Radios.Speech;
using JJTrace;
using System.Diagnostics;

namespace JJFlexWpf;

/// <summary>
/// The operator's presses that would key a rig reading 0 watts (#859). On such a
/// rig nothing goes out at zero and a recording comes back silent, and without
/// this the operator is told nothing. The rule is
/// <see cref="RadioPowerFloor.RefusesPress"/>; this is what a door does with it.
/// </summary>
/// <remarks>
/// <para>
/// <b>A door answers for an operator's press, and nothing else.</b> A check's
/// own keying (<see cref="PttSafetyController.KeyForCheck"/>), the Fix tool's and
/// a send's own key after its door has passed do not come through here, so Test
/// your microphone stays at zero by ruling. Nothing here belongs in
/// <see cref="FlexBase"/>'s setters.
/// </para>
/// <para>
/// <b>Only ever stops RF from starting.</b> A caller asks this for a press that
/// would start something, never for one that stops, unkeys or turns tune off.
/// This is not the hold after a reflected-power cut and shares none of its
/// state: Tune is not held, by ruling of 2026-10-22, and a tune door here is a
/// different thing, about a power that cannot work.
/// </para>
/// <para>
/// <b>Told the usual way</b> (ruled by Noel 2026-11-01 13:06: "we notify the usual
/// way, verbosity gated for tone and text"). The tone goes through the earcon's
/// own gate, the Transmit family, and the sentence is Terse, so each answers to
/// the operator's own setting and either can be silenced. The trace line is
/// written regardless, so a silenced refusal is still on record.
/// The callsign refusal is the one exception: its sentence is Critical
/// (ruled 2026-11-09, night question J9), see <see cref="RefuseNoCallsign"/>.
/// </para>
/// <para>
/// <b>One press gets one answer.</b> A refusal leaves the state idle, so under a
/// reader that delivers a held key as pairs, or a key handler that sees repeats,
/// every repeat reaches the door again. Each door keeps a
/// <see cref="FreshPressGate"/>; every repeat is still refused, with nothing said.
/// </para>
/// </remarks>
internal static class ZeroPowerDoors
{
    /// <summary>
    /// How long a sentence waits for a menu to close, the wait the menu's own
    /// sentences use: spoken sooner, the menu closing flushes it.
    /// </summary>
    private const int AfterMenuMs = 500;

    private static readonly Dictionary<string, FreshPressGate> Gates = new();

    /// <summary>For tests: stands in for the radio's report. The flag is true for a tune door.</summary>
    internal static Func<FlexBase?, bool, bool>? AtZeroOverride { get; set; }

    /// <summary>For tests: the clock the presses are told apart by.</summary>
    internal static Func<long> Clock { get; set; } = () => Environment.TickCount64;

    /// <summary>
    /// For tests: told each door that answers a press. The speech history
    /// cannot count answers, because it folds a sentence said twice into one.
    /// </summary>
    internal static Action<string>? Answered { get; set; }

    /// <summary>For tests: every door starts with no press in hand.</summary>
    internal static void Forget()
    {
        lock (Gates) Gates.Clear();
    }

    /// <summary>
    /// For tests: stands in for the radio's answer to "has the operator a
    /// callsign?" (#335). True means none.
    /// </summary>
    internal static Func<FlexBase?, bool>? NoCallsignOverride { get; set; }

    /// <summary>
    /// No callsign, no transmit (#335): a press that would key, asked BEFORE
    /// anything is prepared. True when it is refused: the caller must not key.
    /// </summary>
    /// <remarks>
    /// <para>Asked first at every door that would key, and the one rule a
    /// check's own keying is NOT exempt from: Noel ruled (2026-11-08, nap
    /// question J1) that the gate covers every keying JJ Flexible starts, the
    /// checks included, where the zero-power rule leaves Test your microphone
    /// alone. So <see cref="PttSafetyController.ToggleLock"/> asks this
    /// directly, ahead of its check exemption, and the doors ask it through
    /// <see cref="RefuseTransmitPress"/> and <see cref="RefuseTunePress"/>.</para>
    /// <para>NOT folded into <see cref="RefuseTransmit"/>: one caller of that,
    /// the slice recorder's door, asks it about a recording started while a
    /// hardware push to talk is down, which keys nothing.</para>
    /// <para>The answer is the radio's (<see cref="FlexBase.OperatorCallsignMissing"/>),
    /// which reads the operator's callsign at this moment, and the sentence
    /// is <see cref="FlexBase.NoCallsignRefusal"/>, the same one the radio's
    /// chokepoints speak if a route ever reaches them without a door.</para>
    /// <para>This class is named for its first rule and now holds two; its
    /// name is reported for the orchestrator rather than changed here.</para>
    /// </remarks>
    /// <param name="rig">The radio. None reads as not refused (nothing can key).</param>
    /// <param name="door">The door, for the trace. One press answers once per door.</param>
    /// <param name="afterMenu">The press came from a menu, which is about to close.</param>
    /// <param name="sentence">A window's own form of the sentence, when it
    /// shows the operator something the shared one cannot name (Check your
    /// audio's button that turns the check off, #1306). Null for the shared
    /// <see cref="FlexBase.NoCallsignRefusal"/>.</param>
    internal static bool RefuseNoCallsign(FlexBase? rig, string door, bool afterMenu = false, string? sentence = null)
    {
        if (!NoCallsign(rig)) return false;
        // Said at Critical, so no verbosity setting silences it (ruled by Noel
        // 2026-11-09 20:29, night question J9): no key works until a callsign
        // is entered, so the operator must always hear why. The zero-power
        // refusal stays at Terse (2026-11-01); this differs on purpose. The
        // tone still answers to its own gate, and the trace is always written.
        Answer("callsign: " + door, sentence ?? FlexBase.NoCallsignRefusal, afterMenu,
            SpeechSubject.TransmitKeyRefused, "refused with no operator callsign: ",
            VerbosityLevel.Critical);
        return true;
    }

    /// <summary>For tests: stands in for <see cref="FlexBase.VoxOnWouldTurnOnSimpleVox"/>.</summary>
    internal static Func<FlexBase?, bool>? SimpleVoxOverride { get; set; }

    /// <summary>For tests: stands in for <see cref="FlexBase.VoxOnWouldTurnOnBreakIn"/>.</summary>
    internal static Func<FlexBase?, bool>? BreakInOverride { get; set; }

    /// <summary>
    /// Turning VOX ON with no callsign (#335, ruled by Noel 2026-11-09 20:28,
    /// night question J8), and in CW turning break-in ON (ruled 2026-11-11
    /// 11:51, night question J4): refused with the same sentence, asked by
    /// each door before it writes, so a menu press speaks after the menu
    /// closes and a checkbox can be put back. True when refused: the caller
    /// must not turn VOX on. Ask it only on the way ON; turning VOX or
    /// break-in off is never refused.
    /// </summary>
    /// <remarks>
    /// <para><b>Both of the control's meanings.</b> In CW the same control
    /// switches break-in. Which of the two a press would switch is the
    /// radio's answer, <see cref="FlexBase.VoxOnWouldTurnOnSimpleVox"/> and
    /// its sibling <see cref="FlexBase.VoxOnWouldTurnOnBreakIn"/>, read from
    /// the TRANSMIT slice, the slice <see cref="FlexBase.Vox"/>'s setter
    /// writes through, and never from the selected slice's mode. With no
    /// transmit slice neither is true, and the door says that no transmit slice
    /// is set (#1472): the setter writes nothing, and until then every door went
    /// on to announce "VOX on". There is no mode to tell VOX from break-in by
    /// there, so it is the one sentence for both.</para>
    /// <para><b>The callsign refusal comes first, at every door.</b> Each
    /// door asks this before its "tone running" refusal, and the setter asks
    /// in the same order, so when both apply the operator hears the callsign
    /// sentence whichever way the press came.</para>
    /// <para>The setter asks the same question again
    /// (<c>RefusedForNoCallsign</c>), so a route with no door of its own is
    /// refused too. The radio's own front-panel VOX and break-in are left
    /// alone.</para>
    /// </remarks>
    internal static bool RefuseVoxOn(FlexBase? rig, string door, bool afterMenu = false)
    {
        if (!WouldTurnOnSimpleVox(rig) && !WouldTurnOnBreakIn(rig)) return RefuseVoxWithNoTransmitSlice(rig, door, afterMenu);
        if (!NoCallsign(rig)) return RefuseVoxOnForTransmitRules(rig, door, afterMenu);
        return RefuseNoCallsign(rig, door, afterMenu);
    }

    /// <summary>
    /// VOX or break-in on with no transmit slice (#1472): nothing would be
    /// written, so the press is answered with that. Decided by the transmit slice
    /// itself: "nothing would turn on" is also the answer for no radio and for a
    /// question that failed, where this sentence would not be known to be true.
    /// Said at Terse, as the Transmit Slice field says it.
    /// </summary>
    private static bool RefuseVoxWithNoTransmitSlice(FlexBase? rig, string door, bool afterMenu)
    {
        bool none;
        try { none = rig != null && !rig.HasTransmitSlice; }
        catch (Exception ex)
        {
            Tracing.TraceLine("ZeroPowerDoors: transmit slice at " + door + ": " + ex.Message, TraceLevel.Warning);
            return false;   // not known, so not said
        }
        if (!none) return false;
        Answer("no transmit slice: " + door, Lexicon.Get("settings.txslice.none_set"), afterMenu,
            SpeechSubject.TransmitKeyRefused, "refused with no transmit slice: ");
        return true;
    }

    /// <summary>For tests: stands in for the radio's transmit rules verdict at a door. The
    /// flag is whether the 60 m rule was asked, so a test can show which question a door
    /// asked (repair round 1). No door passes false since repair round 4: the antenna
    /// tuner, which did, is no longer asked the rules.</summary>
    internal static Func<FlexBase?, bool, TransmitVerdict>? TransmitRulesOverride { get; set; }

    /// <summary>
    /// The transmit rules' verdict for a door: the override in a test, else the
    /// radio's own judge (<see cref="FlexBase.TransmitRulesVerdict"/>). Allowed for no
    /// radio, or a judge that throws (traced): the chokepoint behind the door asks again.
    /// </summary>
    private static TransmitVerdict RulesVerdict(FlexBase? rig, bool sixtyMeterRule, string door)
    {
        try
        {
            return TransmitRulesOverride?.Invoke(rig, sixtyMeterRule)
                ?? rig?.TransmitRulesVerdict(sixtyMeterRule) ?? TransmitVerdict.Allowed;
        }
        catch (Exception ex)
        {
            Tracing.TraceLine("ZeroPowerDoors: transmit rules at " + door + ": " + ex.Message, TraceLevel.Warning);
            return TransmitVerdict.Allowed;
        }
    }

    /// <summary>
    /// The transmit rules' refusal sentence for a door that has the PTT controller
    /// in hand, or null when it may go ahead (repair round 1 of junk box batch 31).
    /// The controller's own answer (<see cref="PttSafetyController.TransmitRulesRefusal"/>)
    /// when there is one; when there is none, the radio's judge itself, the one the
    /// controller would ask, so a door never skips the rules because the controller
    /// is null and then announces a send the radio refuses. Says nothing.
    /// </summary>
    internal static string? TransmitRulesRefusalAt(PttSafetyController? ptt, FlexBase? rig)
        => ptt != null ? ptt.TransmitRulesRefusal() : RulesVerdict(rig, sixtyMeterRule: true, "a door with no controller").RefusalSentence();

    /// <summary>
    /// An operator's press that would start the ANTENNA TUNER (repair round 1 of
    /// junk box batch 31, the Opus checker's #1307 B1): an Audio Check teardown,
    /// then no callsign, then tune power at 0 watts, as
    /// <see cref="RefuseTunePress"/> asks. The tuner's setter refuses in the same
    /// order and returns nothing, so without this its door said "ATU tuning" over
    /// the setter's refusal. The transmit rules are not asked: the tuner has
    /// tune's treatment (ruled by Noel 2026-12-07, night question J9, repair
    /// round 4: "Have it go back to tunes treatment").
    /// </summary>
    internal static bool RefuseTunerStart(FlexBase? rig, string door, bool afterMenu = false)
        => RefuseCheckHoldsTransmitter(rig, door, afterMenu)
        || RefuseTeardown(rig, door, afterMenu)
        || RefuseTunePress(rig, door, afterMenu);

    /// <summary>
    /// An Audio Check is starting the transmitter or holds it (#1444, repair
    /// round seven): a press that would start a tune carrier or the tuner is
    /// refused at its door, FIRST of every refusal, because the check is the
    /// true reason, with the sentence Check your audio's own window says for the
    /// same press. The rig's setters ask again. Only for a start; stopping is
    /// never refused.
    /// <para>Internal since the merge of #1452 into Sprint 49: Home's Tune carrier
    /// toggle and the Tune Carrier menu item ask it on its own, ahead of
    /// <see cref="RefuseTuneOverAnotherStationsTune"/>, so the press order is
    /// this door, then J4, then no callsign, zero tune power and 60 m.</para>
    /// </summary>
    internal static bool RefuseCheckHoldsTransmitter(FlexBase? rig, string door, bool afterMenu = false)
        => RefuseCheckHoldsTransmitter(rig, door, afterMenu, SpeechSubject.TuneRefused);

    /// <summary>
    /// An operator's press that would KEY the radio while an Audio Check holds
    /// the transmitter (#1444, repair round nine, Codex's twelfth recheck,
    /// blocking 1): refused at its door, first of every refusal, with the same
    /// sentence a tune press hears, keyed as a key refusal. The rig's key path
    /// asks again. Only for a key; an unkey is never refused.
    /// </summary>
    internal static bool RefuseKeyWhileCheckHolds(FlexBase? rig, string door, bool afterMenu = false)
        => RefuseCheckHoldsTransmitter(rig, door, afterMenu, SpeechSubject.TransmitKeyRefused);

    /// <summary>
    /// An operator's request that can move the transmit slice to another band
    /// while an Audio Check holds the transmitter (#1444, repair round nine,
    /// blocking 4): a memory recall. Refused at its door with the check's
    /// sentence; the rig's recall asks again, and so does its send.
    /// </summary>
    internal static bool RefuseBandChangeWhileCheckHolds(FlexBase? rig, string door, bool afterMenu = false)
        => RefuseCheckHoldsTransmitter(rig, door, afterMenu, SpeechSubject.TuneRefused);

    private static bool RefuseCheckHoldsTransmitter(FlexBase? rig, string door, bool afterMenu, string subject)
    {
        bool holds;
        try { holds = CheckHoldsTransmitterOverride?.Invoke(rig) ?? rig?.CheckHoldsTransmitter == true; }
        catch (Exception ex)
        {
            Tracing.TraceLine("ZeroPowerDoors: check holds the transmitter: " + ex.Message, TraceLevel.Warning);
            return false;   // the setter asks again
        }
        if (!holds) return false;
        Answer("check holds the transmitter: " + door, Lexicon.Get("audio.tune.not_during_check"), afterMenu,
            subject, "refused while an Audio Check holds the transmitter: ", VerbosityLevel.Terse);
        return true;
    }

    /// <summary>For tests: stands in for the radio's answer to whether a check holds the transmitter.</summary>
    internal static Func<FlexBase?, bool>? CheckHoldsTransmitterOverride { get; set; }

    /// <summary>
    /// An Audio Check teardown is putting things back (#835): a press that would
    /// start the tuner is refused at its door, with the sentence its setter would
    /// say (repair round 1: <c>FlexTunerOn</c>'s teardown refusal was said and then
    /// followed by "ATU tuning"). Only for a start; stopping is never refused.
    /// </summary>
    private static bool RefuseTeardown(FlexBase? rig, string door, bool afterMenu)
    {
        bool tearingDown;
        try { tearingDown = TeardownOverride?.Invoke(rig) ?? rig?.TeardownInProgress == true; }
        catch (Exception ex)
        {
            Tracing.TraceLine("ZeroPowerDoors: teardown: " + ex.Message, TraceLevel.Warning);
            return false;   // the setter asks again
        }
        if (!tearingDown) return false;
        Answer("teardown: " + door, Lexicon.Get("audio.check.teardown_refuses"), afterMenu,
            SpeechSubject.TransmitKeyRefused, "refused during an Audio Check teardown: ", VerbosityLevel.Critical);
        return true;
    }

    /// <summary>For tests: stands in for the radio's teardown flag at the tuner's door.</summary>
    internal static Func<FlexBase?, bool>? TeardownOverride { get; set; }

    /// <summary>
    /// Turning VOX or break-in ON where the transmit rules (the TX band lockout
    /// and the 60 m rules) refuse (#1307): asked by every VOX door after the
    /// callsign, so the field does not announce "VOX on" for a setter that then
    /// refuses. Says that VOX (or break-in) stays off, then the reason's
    /// sentence. The setter asks again, so a route with no door is refused too.
    /// </summary>
    private static bool RefuseVoxOnForTransmitRules(FlexBase? rig, string door, bool afterMenu)
    {
        bool breakIn = WouldTurnOnBreakIn(rig);
        if (!breakIn && !WouldTurnOnSimpleVox(rig)) return false;
        var verdict = RulesVerdict(rig, sixtyMeterRule: true, door);   // the setter asks again on a failure
        if (verdict.IsAllowed) return false;
        string stays = breakIn ? Lexicon.Get("audio.ptt.break_in_stays_off") : Lexicon.Get("audio.ptt.vox_stays_off");
        Answer("transmit rules: " + door, stays + " " + verdict.RefusalSentence(), afterMenu,
            SpeechSubject.TransmitKeyRefused, "refused by the transmit rules: ", VerbosityLevel.Critical);
        return true;
    }

    private static bool WouldTurnOnSimpleVox(FlexBase? rig)
    {
        if (SimpleVoxOverride != null) return SimpleVoxOverride(rig);
        if (rig == null) return false;
        try { return rig.VoxOnWouldTurnOnSimpleVox; }
        catch (Exception ex)
        {
            Tracing.TraceLine("ZeroPowerDoors: VOX: " + ex.Message, TraceLevel.Warning);
            return false;   // the setter asks again, from the radio's own answer
        }
    }

    private static bool WouldTurnOnBreakIn(FlexBase? rig)
    {
        if (BreakInOverride != null) return BreakInOverride(rig);
        if (rig == null) return false;
        try { return rig.VoxOnWouldTurnOnBreakIn; }
        catch (Exception ex)
        {
            Tracing.TraceLine("ZeroPowerDoors: break-in: " + ex.Message, TraceLevel.Warning);
            return false;   // the setter asks again, from the radio's own answer
        }
    }

    /// <summary>
    /// Whether the operator's callsign is missing, asked without saying
    /// anything. For a door that must know whether the refusal was already
    /// said elsewhere (Check your audio's keyed refusal, #1023 item 2).
    /// </summary>
    /// <remarks>
    /// The operator's switch is asked FIRST (#1306): with the callsign check
    /// off, nothing is refused and the override below is never consulted, so a
    /// test cannot pass through the override without the switch having been
    /// seen. The radio's own answer asks the same switch.
    /// </remarks>
    internal static bool NoCallsign(FlexBase? rig)
    {
        if (!FlexBase.CallsignCheckOn) return false;
        if (NoCallsignOverride != null) return NoCallsignOverride(rig);
        if (rig == null) return false;
        try { return rig.OperatorCallsignMissing; }
        catch (Exception ex)
        {
            Tracing.TraceLine("ZeroPowerDoors: callsign: " + ex.Message, TraceLevel.Warning);
            return true;   // refusing a key is the safe failure
        }
    }

    /// <summary>
    /// An operator's press that would KEY the radio: an Audio Check holding the
    /// transmitter first (#1444, repair round nine), then no callsign (#335),
    /// then 0 watts (#859). True when refused: the caller must not key.
    /// </summary>
    internal static bool RefuseTransmitPress(FlexBase? rig, string door, bool afterMenu = false)
        => RefuseKeyWhileCheckHolds(rig, door, afterMenu)
        || RefuseNoCallsign(rig, door, afterMenu) || RefuseTransmit(rig, door, afterMenu);

    /// <summary>
    /// An operator's press that would start a tune carrier or the tuner: an
    /// Audio Check holding the transmitter first (#1444, repair round seven),
    /// then no callsign (#335), then tune power at 0 watts (#859).
    /// </summary>
    internal static bool RefuseTunePress(FlexBase? rig, string door, bool afterMenu = false)
        => RefuseCheckHoldsTransmitter(rig, door, afterMenu)
        || RefuseNoCallsign(rig, door, afterMenu) || RefuseTune(rig, door, afterMenu);

    /// <summary>
    /// An operator's press that would start the TUNE CARRIER (not the tuner): as
    /// <see cref="RefuseTunePress"/>, then Tune's one 60 meter rule (ruled by Noel
    /// 2026-12-17, night question J1): refused when its carrier would fall outside
    /// every channel and the segment (<see cref="FlexBase.TuneRulesVerdict"/>). Asked
    /// before anything is prepared, as the other doors are, so a refused press does
    /// not sound the tune tone or wait for an answer behind the tune setter's own
    /// refusal, which stays as the backstop. The antenna tuner does not ask it
    /// (<see cref="RefuseTunerStart"/>).
    /// </summary>
    internal static bool RefuseTuneCarrierPress(FlexBase? rig, string door, bool afterMenu = false)
        => RefuseTunePress(rig, door, afterMenu) || RefuseTuneOnSixtyMeters(rig, door, afterMenu);

    /// <summary>For tests: stands in for <see cref="FlexBase.TuneRulesVerdict"/>.</summary>
    internal static Func<FlexBase?, TransmitVerdict>? TuneRuleOverride { get; set; }

    /// <summary>Tune's 60 meter rule at a door: true when refused, said at Critical in
    /// the rule's own sentence, as the callsign refusal is. None or unreadable admits.</summary>
    internal static bool RefuseTuneOnSixtyMeters(FlexBase? rig, string door, bool afterMenu = false)
    {
        if (TuneRuleOverride == null && rig == null) return false;
        TransmitVerdict verdict;
        try { verdict = TuneRuleOverride?.Invoke(rig) ?? rig!.TuneRulesVerdict(); }
        catch (Exception ex)
        {
            Tracing.TraceLine("ZeroPowerDoors: the 60 meter Tune rule: " + ex.Message, TraceLevel.Warning);
            return false;
        }
        if (verdict.IsAllowed) return false;
        Answer("60 meter tune rule: " + door, verdict.RefusalSentence() ?? "", afterMenu,
            SpeechSubject.TransmitKeyRefused, "refused by the 60 meter Tune rule: ", VerbosityLevel.Critical);
        return true;
    }

    /// <summary>
    /// A Tune press while ANOTHER STATION's tune is up on this radio (#1455
    /// repair round 2, Codex's unasked check B1). True when refused: the
    /// caller must not start a tune. Says the another-station refusal, once
    /// per press, the way push to talk and the lock do (#911).
    /// </summary>
    /// <remarks>
    /// <para><b>THE J4 DECISION LIVES HERE, AND ONLY HERE.</b> What a Tune
    /// press does while another station's tune holds the radio is night
    /// question J4, open for Noel. Until he rules it is a refusal: nothing is
    /// sent and nothing is claimed. Every Tune press reaches this one method:
    /// the Tune Carrier button, Ctrl+Shift+T, the tune key (Ctrl+T) outside
    /// automatic tuner type and Check Your Audio's tune key (all through
    /// <c>MainWindow.ToggleTuneCarrier</c>), and the Tune Carrier menu item.
    /// So the ruling changes this method's body.</para>
    /// <para>If the ruling is START: returning false is not enough. FlexLib's
    /// tune setter sends nothing when its cache already reads on, which
    /// another station's tune makes it read, so a start would need a forced
    /// tune ON (the way our forced OFF is written). If it is STOP: their
    /// carrier is never ours to unkey (#1442); our own off is refused and
    /// owed while it is up.</para>
    /// </remarks>
    internal static bool RefuseTuneOverAnotherStationsTune(FlexBase? rig, string door, bool afterMenu = false)
    {
        bool theirs;
        try { theirs = rig?.TuneUpIsAnotherStations == true; }
        catch (Exception ex)
        {
            Tracing.TraceLine("ZeroPowerDoors: another station's tune: " + ex.Message, TraceLevel.Warning);
            return false;
        }
        if (!theirs) return false;
        Answer("another station's tune: " + door, Lexicon.Get("audio.ptt.another_station_transmitting"), afterMenu,
            SpeechSubject.TransmitKeyRefused, "refused, another station's tune holds the radio: ", VerbosityLevel.Critical);
        return true;
    }

    /// <summary>A press that would transmit. True when it is refused: the caller must not key.</summary>
    /// <param name="rig">The radio. None or unreadable reads as not refused.</param>
    /// <param name="door">The door, for the trace. One press answers once per door.</param>
    /// <param name="afterMenu">The press came from a menu, which is about to close.</param>
    internal static bool RefuseTransmit(FlexBase? rig, string door, bool afterMenu = false)
    {
        if (!AtZero(rig, tune: false)) return false;
        Answer(door, RadioPowerFloor.TransmitRefusal, afterMenu);
        return true;
    }

    /// <summary>A press that would start a tune, which reads tune power. True when it is refused.</summary>
    /// <param name="rig">The radio. None or unreadable reads as not refused.</param>
    /// <param name="door">The door, for the trace. One press answers once per door.</param>
    /// <param name="afterMenu">The press came from a menu, which is about to close.</param>
    internal static bool RefuseTune(FlexBase? rig, string door, bool afterMenu = false)
    {
        if (!AtZero(rig, tune: true)) return false;
        Answer(door, RadioPowerFloor.TuneRefusal, afterMenu);
        return true;
    }

    private static bool AtZero(FlexBase? rig, bool tune)
    {
        if (AtZeroOverride != null) return AtZeroOverride(rig, tune);
        if (rig == null) return false;
        try { return tune ? rig.TunePressRefused : rig.TransmitPressRefused; }
        catch (Exception ex)
        {
            Tracing.TraceLine("ZeroPowerDoors: " + ex.Message, TraceLevel.Warning);
            return false;
        }
    }

    private static bool NewPress(string door)
    {
        lock (Gates)
        {
            if (!Gates.TryGetValue(door, out FreshPressGate? gate))
                Gates[door] = gate = new FreshPressGate();
            return gate.NewRefusal(Clock());
        }
    }

    /// <param name="level">The sentence's verbosity: Terse, the usual way, for
    /// the zero-power refusals; Critical for the callsign refusal (J9).</param>
    private static void Answer(string door, string sentence, bool afterMenu,
        string subject = SpeechSubject.ZeroPowerRefused, string traceWhy = "refused at 0 watts: ",
        VerbosityLevel level = VerbosityLevel.Terse)
    {
        if (!NewPress(door)) return;
        Answered?.Invoke(door);
        Tracing.TraceLine("ZeroPowerDoors: " + traceWhy + door, TraceLevel.Info);
        EarconPlayer.ATUFailTone();   // the refusal tone, through its own gate, with no admission
        if (afterMenu) _ = SayAfterMenuAsync(sentence, subject, level);
        else Say(sentence, subject, level);
    }

    private static async Task SayAfterMenuAsync(string sentence, string subject, VerbosityLevel level)
    {
        await Task.Delay(AfterMenuMs);
        Say(sentence, subject, level);
    }

    private static void Say(string sentence, string subject, VerbosityLevel level) =>
        ScreenReaderOutput.Speak(sentence, SpeechIntent.Interrupt, level,
            subject: subject);
}
