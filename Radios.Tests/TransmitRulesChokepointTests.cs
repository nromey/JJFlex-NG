#nullable enable
using System;
using System.IO;
using System.Linq;
using Xunit;
using static Radios.Tests.ListenbackRoundTwoTests;

namespace Radios.Tests;

/// <summary>
/// #1307, ruled by Noel 2026-11-26 (question 7 of the 41-question sheet): the
/// transmit rules (the TX band lockout and the 60 m rules) are asked on every
/// route the callsign check asks on, except tune: transmit going on, CW sends
/// and CW typing, the antenna tuner, turning VOX or break-in on, and the Fix
/// tool's transmit stages. An unkey, tune off, tuner off and VOX off are never
/// refused, and a refusal never comes behind a call that already returned true.
/// </summary>
/// <remarks>
/// Walked against the vendor fake radio, as <see cref="CallsignGateTests"/>
/// walks the callsign at the same chokepoints. The application's judge is stood
/// in for by the delegate the app hands the radio,
/// <see cref="FlexBase.OpenParms.JudgeTransmitHere"/>. The callsign check is
/// turned off here, so only the rules decide.
/// </remarks>
[Collection(RadioConfigStaticsCollection.Name)]
public sealed class TransmitRulesChokepointTests : IDisposable
{
    private readonly RadioConfigStaticsScope _scope = new(nameof(TransmitRulesChokepointTests));
    private readonly CallsignCheckScope _checkOff = new(on: false);
    public void Dispose()
    {
        _checkOff.Dispose();
        _scope.Dispose();
    }

    private static readonly TransmitVerdict Refused = TransmitVerdict.LockoutFrequency;
    private TransmitVerdict _verdict = Refused;
    private int _asked;
    private bool? _lastSixty;

    private RadioCase Judged()
    {
        var c = new RadioCase();
        c.F.Rig.Callouts.JudgeTransmitHere = sixty => { _asked++; _lastSixty = sixty; return _verdict; };
        return c;
    }

    private static void RunQueue(RadioCase c)
    {
        while (c.F.Rig.q.Count > 0)
        {
            var item = c.F.Rig.q.Dequeue().Item;
            if (item is FlexBase.FunctionDel a) a();
        }
    }

    private static int Sent(RadioCase c, string fragment) =>
        c.F.Vendor.Transport.Commands.Count(x => x.Contains(fragment, StringComparison.OrdinalIgnoreCase));

    [Fact]
    public void Transmit_on_is_refused_and_transmit_off_is_not()
    {
        using var c = Judged();
        c.F.Rig.Transmit = true;
        RunQueue(c);
        Assert.Equal(0, Sent(c, "xmit 1"));
        Assert.Equal(0, c.F.Rig.q.Count);
        Assert.True(_lastSixty);                   // transmit asks the 60 m rule too
        _asked = 0;
        c.F.Rig.Transmit = false;                  // an unkey is never refused, nor even asked
        Assert.Equal(1, c.F.Rig.q.Count);
        RunQueue(c);
        Assert.Equal(0, _asked);
        _verdict = TransmitVerdict.Allowed;        // positive control: the same press keys
        c.F.Rig.Transmit = true;
        RunQueue(c);
        Assert.Equal(1, Sent(c, "xmit 1"));
    }

    /// <summary>
    /// Tune is never asked the application's judge (the lockout and the 60 m rules for a
    /// key). Repair round 10 (J1, ruled 2026-12-17) gave it one 60 m rule of its own, the
    /// carrier outside every channel and the segment, judged in the radio layer from the
    /// operator's licence settings (<see cref="TuneSixtyMeterRuleTests"/>); with no licence
    /// handed in, as here, that rule admits, so this still pins the exemption.
    /// </summary>
    [Fact]
    public void Tune_is_never_asked_the_judge_a_key_is_asked()
    {
        using var c = Judged();
        int before = Sent(c, "tune");
        c.F.Rig.TxTune = true;
        RunQueue(c);
        Assert.True(Sent(c, "tune") > before);
        Assert.Equal(0, _asked);
        c.F.Rig.TxTune = false;
        RunQueue(c);
        Assert.Equal(0, _asked);
    }

    /// <summary>
    /// Repair round 4 (ruled by Noel 2026-12-07, night question J9: "Have it go
    /// back to tunes treatment"): the antenna tuner, like tune, is not asked the
    /// transmit rules at all, neither the lockout nor the 60 m rule. This pinned
    /// "refused by the lockout alone" until then, and changes on purpose. Off is
    /// never asked either.
    /// </summary>
    [Theory]
    [InlineData("manual", "transmit tune 1")]
    [InlineData("auto", "atu start")]
    public void The_antenna_tuner_is_never_asked_the_transmit_rules_on_or_off(string type, string command)
    {
        using var c = Judged();   // the rules refuse everything here
        typeof(FlexBase).GetField("_FlexTunerType", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(c.F.Rig, type == "manual" ? FlexBase.FlexTunerTypes.manual : FlexBase.FlexTunerTypes.auto);
        int before = Sent(c, command);
        c.F.Rig.FlexTunerOn = true;
        RunQueue(c);
        Assert.True(Sent(c, command) > before);   // admitted, and started
        Assert.True(c.F.Rig.FlexTunerOn);
        Assert.Equal(0, _asked);                    // its door, its setter and its own key: never asked
        c.F.Rig.FlexTunerOn = false;
        RunQueue(c);
        Assert.False(c.F.Rig.FlexTunerOn);
        Assert.Equal(0, _asked);
        _verdict = TransmitVerdict.Allowed;         // positive control: the same rules ask an ordinary key
        c.F.Rig.Transmit = true;
        RunQueue(c);
        Assert.Equal(1, _asked);
    }

    /// <summary>
    /// The automatic tuner's own queued key, <c>Transmit = true</c>, judged by the
    /// real pure judge (<see cref="TransmitRules.Judge"/>) with the lockout and the
    /// 60 m box both on and the transmit slice outside a Technician's privileges
    /// (20 m phone): never asked, so its key and its <c>atu start</c> both go out
    /// (repair round 4, J9: the tuner has tune's treatment). Until repair 4 this
    /// pinned "asks the lockout alone", and changes on purpose. Every other key is
    /// still asked, and refused.
    /// </summary>
    [Fact]
    public void The_automatic_tuner_s_own_key_is_never_asked_the_rules_so_its_key_and_its_start_both_go_out()
    {
        using var c = new RadioCase();
        var license = new LicenseConfig { LicenseClass = HamBands.Bands.Licenses.technition, Country = "US", TxLockout = true };
        Assert.True(license.EnforceTxRules);
        var outside = new TransmitSliceReading(14_200_000, "USB", 100, 2800) { TxFilterLow = 100, TxFilterHigh = 2900 };
        var asked = new System.Collections.Generic.List<bool>();
        c.F.Rig.Callouts.JudgeTransmitHere = sixty =>
        {
            asked.Add(sixty);
            return TransmitRules.Judge(license, outside, 0, 0, 0, sixty, out _, out _, out _);
        };
        Assert.False(c.F.Rig.TransmitRulesVerdict(sixtyMeterRule: true).IsAllowed);   // positive control: the rules refuse here
        asked.Clear();

        typeof(FlexBase).GetField("_FlexTunerType", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(c.F.Rig, FlexBase.FlexTunerTypes.auto);
        c.F.Rig.FlexTunerOn = true;
        RunQueue(c);

        Assert.Empty(asked);                                 // the setter, and the queued key: never asked
        Assert.Equal(1, Sent(c, "xmit 1"));
        Assert.Equal(1, Sent(c, "atu start"));
        Assert.True(c.F.Rig.FlexTunerOn);
        Assert.False(FlexBase.TunerKeyMarkerSet);

        // Any other key is still asked, and refused here.
        c.F.Rig.FlexTunerOn = false;
        RunQueue(c);
        c.F.Rig.Transmit = true;
        RunQueue(c);
        Assert.Equal(new[] { true }, asked);
        Assert.Equal(1, Sent(c, "xmit 1"));
    }

    /// <summary>
    /// The tuner's exemption is its own key's and nobody else's: while the tuner is
    /// tuning (its latch set, its key and start queued or sent), a key made on the
    /// test thread is still asked the rules once, and refused. Keying the
    /// exemption off <c>FlexTunerOn</c> or <c>_atuKeyQueuedFor</c>, which stay set
    /// for the whole cycle, would let it through.
    /// </summary>
    [Fact]
    public void While_the_tuner_is_tuning_any_other_key_is_still_asked_the_rules()
    {
        using var c = Judged();   // the rules refuse
        typeof(FlexBase).GetField("_FlexTunerType", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(c.F.Rig, FlexBase.FlexTunerTypes.auto);

        // The tuner started, its key and start still queued: a key from here is asked.
        c.F.Rig.FlexTunerOn = true;
        Assert.True(c.F.Rig.FlexTunerOn);
        c.F.Rig.Transmit = true;
        Assert.Equal(1, _asked);

        // The cycle's own key and start go out, never asked; the latch stays set.
        RunQueue(c);
        Assert.Equal(1, _asked);
        Assert.Equal(1, Sent(c, "atu start"));
        Assert.True(c.F.Rig.FlexTunerOn);

        // Mid-cycle, after an unkey, a fresh key on this thread is asked once and refused.
        c.F.Rig.Transmit = false;
        RunQueue(c);
        int keyed = Sent(c, "xmit 1");
        Assert.True(c.F.Rig.FlexTunerOn);
        _asked = 0;
        c.F.Rig.Transmit = true;
        RunQueue(c);
        Assert.Equal(1, _asked);
        Assert.Equal(keyed, Sent(c, "xmit 1"));
        Assert.False(FlexBase.TunerKeyMarkerSet);
    }

    [Fact]
    public void The_tuner_s_marker_is_cleared_even_when_its_key_throws()
    {
        // A radio object with nothing initialised: its Transmit setter throws.
        var rig = (FlexBase)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(FlexBase));
        var key = typeof(FlexBase).GetMethod("KeyForTheTuner", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        Assert.Throws<System.Reflection.TargetInvocationException>(() => key.Invoke(rig, null));
        Assert.False(FlexBase.TunerKeyMarkerSet);
    }

    [Fact]
    public void CW_messages_and_CW_typing_are_refused()
    {
        using var c = Judged();
        Assert.False(c.F.Rig.SendCW("TEST"));
        Assert.False(c.F.Rig.SendCW('E'));
        _verdict = TransmitVerdict.Allowed;
        Assert.True(c.F.Rig.SendCW("TEST"));
        Assert.True(c.F.Rig.SendCW('E'));
    }

    [Fact]
    public void Simple_VOX_on_is_refused_and_VOX_off_is_not()
    {
        using var c = Judged();
        Assert.True(c.F.Rig.VoxOnWouldTurnOnSimpleVox);
        c.F.Rig.Vox = FlexBase.OffOnValues.on;
        Assert.Equal(0, c.F.Rig.q.Count);
        Assert.False(c.F.Vendor.Radio.SimpleVOXEnable);

        c.F.Vendor.Radio.SimpleVOXEnable = true;
        _asked = 0;
        c.F.Rig.Vox = FlexBase.OffOnValues.off;    // never refused, nor asked
        RunQueue(c);
        Assert.False(c.F.Vendor.Radio.SimpleVOXEnable);
        Assert.Equal(0, _asked);

        _verdict = TransmitVerdict.Allowed;
        c.F.Rig.Vox = FlexBase.OffOnValues.on;
        RunQueue(c);
        Assert.True(c.F.Vendor.Radio.SimpleVOXEnable);
    }

    [Fact]
    public void Break_in_on_a_CW_transmit_slice_is_refused()
    {
        using var c = Judged();
        typeof(Flex.Smoothlake.FlexLib.Slice).GetField("_demodMode",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(c.Tx, "CW");
        Assert.True(c.F.Rig.VoxOnWouldTurnOnBreakIn);
        c.F.Rig.Vox = FlexBase.OffOnValues.on;
        Assert.Equal(0, c.F.Rig.q.Count);
        Assert.False(c.F.Vendor.Radio.CWBreakIn);
        _verdict = TransmitVerdict.Allowed;
        c.F.Rig.Vox = FlexBase.OffOnValues.on;
        RunQueue(c);
        Assert.True(c.F.Vendor.Radio.CWBreakIn);
        // Repair round 1 (the Opus checker's N5): off, really. Break-in off is
        // never refused, nor asked, with the rules refusing.
        _verdict = Refused;
        _asked = 0;
        c.F.Rig.Vox = FlexBase.OffOnValues.off;
        RunQueue(c);
        Assert.False(c.F.Vendor.Radio.CWBreakIn);
        Assert.Equal(0, _asked);
    }

    [Fact]
    public void Nothing_handed_in_refuses_nothing_and_a_judge_that_throws_admits()
    {
        using var c = new RadioCase();
        Assert.Null(c.F.Rig.Callouts.JudgeTransmitHere);
        c.F.Rig.Transmit = true;
        RunQueue(c);
        Assert.Equal(1, Sent(c, "xmit 1"));
        c.F.Rig.Transmit = false;
        RunQueue(c);

        c.F.Rig.Callouts.JudgeTransmitHere = _ => throw new InvalidOperationException("boom");
        Assert.True(c.F.Rig.TransmitRulesVerdict(true).IsAllowed);
        Assert.True(c.F.Rig.SendCW("TEST"));
    }

    [Fact]
    public void A_MOX_raise_is_refused_before_it_is_recorded_and_a_tune_raise_is_never_asked()
    {
        int asked = 0;
        var verdict = Refused;
        var rig = new FlexBase(new FlexBase.OpenParms { ProgramName = "JJFlexTests", JudgeTransmitHere = _ => { asked++; return verdict; } });
        var raised = typeof(TransmitKillSwitch).GetField("_carrierRaised",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
        try
        {
            using (TransmitKillSwitch.Arm(rig, "the transmitter check"))
            {
                Assert.False(TransmitKillSwitch.RaiseCarrier(rig, TransmitKillSwitch.Carrier.Mox));
                Assert.Equal(verdict.RefusalSentence(), TransmitKillSwitch.LastRaiseRefusal);
                Assert.False((bool)raised.GetValue(null)!);
                Assert.Equal(1, asked);

                asked = 0;
                Assert.True(TransmitKillSwitch.RaiseCarrier(rig, TransmitKillSwitch.Carrier.Tune));
                Assert.Equal(0, asked);
                Assert.True(TransmitKillSwitch.HoldsTuneCarrier(rig));
                TransmitKillSwitch.DropCarrier(rig, TransmitKillSwitch.Carrier.Tune);

                verdict = TransmitVerdict.Allowed;   // positive control, same arm
                Assert.True(TransmitKillSwitch.RaiseCarrier(rig, TransmitKillSwitch.Carrier.Mox));
                Assert.Null(TransmitKillSwitch.LastRaiseRefusal);
            }
        }
        finally { try { rig.Dispose(); } catch { } }
    }

    [Fact]
    public void Every_chokepoint_asks_and_the_tune_routes_do_not()
    {
        string flex = Src("Radios/FlexBase.cs");
        // Repair round 4 (J9): the tuner's own queued key is not asked the rules at all; every
        // other key asks them, right after the callsign. The tuner's setter asks nothing.
        // Repair round 5 (J3), changed on purpose: the one Fix tool key the operator said Yes
        // to is asked silently (AskedSilentlyForAdmittedKey) and not refused; every other key
        // is still asked and refused here.
        int callsign = flex.IndexOf("if (RefusedForNoCallsign(\"transmit\")) return;   // #335\n", StringComparison.Ordinal);
        int rules = flex.IndexOf("if (!t_tunerKeySkipsTransmitRules && !AskedSilentlyForAdmittedKey(this) && RefusedByTransmitRules(\"transmit\")) return;",
            Math.Max(callsign, 0), StringComparison.Ordinal);
        Assert.True(callsign > 0 && rules > callsign && rules - callsign < 400, "EnqueueKeyOn asks the rules right after the callsign");
        Assert.Contains("_atuKeyQueuedFor = atuGen; KeyForTheTuner();", flex, StringComparison.Ordinal);
        Assert.DoesNotContain("RefusedByTransmitRules(\"antenna tuner\"", flex, StringComparison.Ordinal);
        Assert.Contains("if (RefusedByTransmitRules(\"a CW message\")) return false;", flex, StringComparison.Ordinal);
        Assert.Contains("if (RefusedByTransmitRules(\"CW typing\")) return false;", flex, StringComparison.Ordinal);
        Assert.Contains("&& RefusedByTransmitRules(\"VOX\", spokenPrefix:", flex, StringComparison.Ordinal);
        Assert.Contains("&& RefusedByTransmitRules(\"CW break-in\", spokenPrefix:", flex, StringComparison.Ordinal);
        Assert.DoesNotContain("RefusedByTransmitRules(\"tune\")", flex, StringComparison.Ordinal);
        // Repair round 10 (J1), on purpose: the tune setter asks Tune's own 60 m rule, right
        // after the callsign, and the antenna tuner still asks nothing.
        int tuneCallsign = flex.IndexOf("if (value && RefusedForNoCallsign(\"tune\")) return;   // #335\n", StringComparison.Ordinal);
        int tuneRule = flex.IndexOf("if (value && TuneRulesRefusal(\"tune\") != null) return;", StringComparison.Ordinal);
        Assert.True(tuneCallsign > 0 && tuneRule > tuneCallsign && tuneRule - tuneCallsign < 200, "the tune setter asks its 60 m rule after the callsign");
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(flex, "TuneRulesRefusal\\("));
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(Src("Radios/TransmitKillSwitch.cs"), "TuneRulesRefusal\\("));
        Assert.DoesNotContain("RefusedByTransmitRules", Src("Radios/FlexBase.RemoteAudio.cs"), StringComparison.Ordinal);

        // Repair round 5 (J3), changed on purpose: both audio stages ask the rules through
        // the one walk they share with the transmit rules question, last, speaking;
        // with the operator's Yes the walk consults the judge silently instead.
        string fixAudio = Src("Radios/ChainChecks/FixerTransmitAudioBoundary.cs");
        Assert.Contains("private const string InjectedWhat = \"the injected transmit check\";", fixAudio, StringComparison.Ordinal);
        Assert.Contains("private const string SpokenWhat = \"the spoken transmit check\";", fixAudio, StringComparison.Ordinal);
        // Repair round 6, changed on purpose: the walk carries the operator's answer,
        // Yes or No (a No refuses before the first step, with the question's verdict,
        // through FlexBase.TransmitRulesRefusalFor, in the same words), so the
        // variable is named for it.
        Assert.Contains("Walked w = Walk(rig, stageId, spoken: false, InjectedWhat, speak: true, answer);", fixAudio, StringComparison.Ordinal);
        Assert.Contains("Walked w = Walk(rig, stageId, spoken: true, SpokenWhat, speak: true, answer);", fixAudio, StringComparison.Ordinal);
        Assert.Contains("string rules = TransmitKillSwitch.RefusedByTransmitRules(rig, what);", fixAudio, StringComparison.Ordinal);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(fixAudio, "RefusedByTransmitRules\\("));
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(fixAudio, "TransmitRulesRefusalFor\\("));
        Assert.Contains("said = rig?.TransmitRulesRefusalFor(q.Verdict, what);", fixAudio, StringComparison.Ordinal);

        // Repair round 6 (Opus's re-check, noted 1): BOTH stages hand the Yes to their
        // own raise. A mutation dropping it from the injected stage stayed green until
        // FixerTransmitRulesQuestionTests drove the injected check to its key; this
        // pin holds each stage's raise to the argument as well.
        const string raiseWithTheYes = "RaiseCarrier(rig, TransmitKillSwitch.Carrier.Mox,\n";
        int injected = fixAudio.IndexOf("private InjectedTransmitFacts RunInjected(", StringComparison.Ordinal);
        int spoken = fixAudio.IndexOf("private SpokenTransmitFacts RunSpoken(", StringComparison.Ordinal);
        Assert.True(injected > 0 && spoken > injected, "the two stage bodies were not found in order");
        int injectedRaise = fixAudio.IndexOf(raiseWithTheYes, injected, StringComparison.Ordinal);
        int spokenRaise = fixAudio.IndexOf(raiseWithTheYes, spoken, StringComparison.Ordinal);
        Assert.True(injectedRaise > injected && injectedRaise < spoken, "the injected stage's raise was not found in its body");
        Assert.True(spokenRaise > spoken, "the spoken stage's raise was not found in its body");
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(fixAudio, "RaiseCarrier\\(").Count);
        foreach (int at in new[] { injectedRaise, spokenRaise })
        {
            int close = fixAudio.IndexOf("))", at, StringComparison.Ordinal);
            string call = System.Text.RegularExpressions.Regex.Replace(fixAudio.Substring(at, close - at), "\\s+", " ");
            Assert.Equal("RaiseCarrier(rig, TransmitKillSwitch.Carrier.Mox, null, answer?.Admission", call);
        }
        Assert.DoesNotContain("RefusedByTransmitRules", Src("Radios/ChainChecks/FixerTransmitBoundary.cs"), StringComparison.Ordinal);

        // RaiseCarrier: for MOX only, and before the lock block records the carrier. Repair
        // round 5 (J3), changed on purpose: the public raise delegates to the one that carries
        // the operator's Yes, which asks silently with it and refuses without it; and its key
        // is still rig.Transmit = true, inside a marker set and cleared around that one write.
        // Junk box batch 32 (#1376), changed on purpose: the silent ask also reads the power
        // setting with its verdict, for the audit line's "at the raise". Junk box batch 34
        // lane B repair round 8, changed on purpose: and the radio's power scale beside it,
        // so the audit says that setting in the watts it gave (words only).
        const string silentAsk = "if (carrier == Carrier.Mox && rulesYes != null)\n"
            + "                rulesYes.NoteAtTheRaise(rig.TransmitRulesVerdict(sixtyMeterRule: true),\n"
            + "                                        ChainChecks.FixerTransmitBoundary.ReadTransmitPowerWatts(rig, tuneCarrier: false),\n"
            + "                                        ChainChecks.FixerTransmitBoundary.ReadPowerScale(rig));";
        string kill = Src("Radios/TransmitKillSwitch.cs");
        Assert.Contains("public static bool RaiseCarrier(FlexBase rig, Carrier carrier, object admission)\n            => RaiseCarrier(rig, carrier, admission, rulesYes: null);", kill, StringComparison.Ordinal);
        int raise = kill.IndexOf("internal static bool RaiseCarrier(FlexBase rig, Carrier carrier, object admission,\n                                          TransmitRulesAdmission rulesYes)", StringComparison.Ordinal);
        int silent = kill.IndexOf(silentAsk, raise, StringComparison.Ordinal);
        int ask = kill.IndexOf("else if (carrier == Carrier.Mox)\n            {\n                string rules = RefusedByTransmitRules(rig,", raise, StringComparison.Ordinal);
        int gate = kill.IndexOf("lock (Gate)", raise, StringComparison.Ordinal);
        Assert.True(raise > 0 && silent > raise && ask == silent + (silentAsk + "\n            ").Length
                    && gate > ask, "RaiseCarrier asks the rules for MOX, silently only with a Yes, before its lock block");
        Assert.Contains("FlexBase.KeyAdmittedPastTransmitRules = rulesYes;\n                    try { rig.Transmit = true; }\n                    finally { FlexBase.KeyAdmittedPastTransmitRules = null; }", kill, StringComparison.Ordinal);
        string helper = kill.Substring(kill.IndexOf("public static string RefusedForNoCallsign(FlexBase rig, string what)", StringComparison.Ordinal));
        helper = helper.Substring(0, helper.IndexOf("}", StringComparison.Ordinal));
        Assert.DoesNotContain("RefusedByTransmitRules", helper, StringComparison.Ordinal);
    }

    private static string Src(string path) =>
        File.ReadAllText(Path.Combine(FieldKeyMapScan.RepoRoot(), path.Replace('/', Path.DirectorySeparatorChar))).Replace("\r\n", "\n");
}
