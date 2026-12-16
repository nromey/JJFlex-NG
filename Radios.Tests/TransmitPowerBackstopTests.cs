#nullable enable
using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Radios.Tests;

/// <summary>
/// The key-down backstop of the transmit power caps (ruled by Noel 2026-12-15,
/// Q1): pure judgement and its merge into the rules' verdict, the sentences,
/// and an audit that the one judge every door asks carries it.
/// </summary>
[Collection(RadioConfigStaticsCollection.Name)]
public sealed class TransmitPowerBackstopTests
{
    private static readonly PowerCeiling Segment = new(PowerCeilingReason.SixtyMeterSegment, 9, 9);
    private static readonly PowerCeiling Channel = new(PowerCeilingReason.SixtyMeterChannel, 100, 100);
    private static readonly PowerCeiling Thirty = new(PowerCeilingReason.ThirtyMeter, 200, 40);
    private static readonly PowerCeiling Class = new(PowerCeilingReason.ClassSegment, 200, 40);
    private static readonly PowerCeiling Dummy = new(PowerCeilingReason.DummyLoad, 0, 0);
    private static readonly PowerScale Aurora = PowerScale.For("AU-520", null);

    [Fact]
    public void Power_above_the_segment_cap_is_refused_under_the_60_metre_box()
    {
        var v = TransmitPowerBackstop.Judge(Segment, PowerScale.Standard, false, true, 100);
        Assert.Equal(LockoutReason.None, v.Lockout);
        Assert.Equal(SixtyMeterReason.PowerAboveCap, v.SixtyMeter);
        Assert.Equal(Segment, v.PowerCap);
    }

    [Fact]
    public void Power_at_the_cap_is_admitted()
    {
        Assert.True(TransmitPowerBackstop.Judge(Segment, PowerScale.Standard, false, true, 9).IsAllowed);
        Assert.True(TransmitPowerBackstop.Judge(Channel, PowerScale.Standard, false, true, 100).IsAllowed);
    }

    [Fact]
    public void Thirty_metres_is_under_the_60_metre_box_and_the_class_limit_under_the_lockout()
    {
        Assert.Equal(SixtyMeterReason.PowerAboveThirtyMeterLimit,
            TransmitPowerBackstop.Judge(Thirty, Aurora, false, true, 100).SixtyMeter);
        var c = TransmitPowerBackstop.Judge(Class, Aurora, false, true, 41);
        Assert.Equal(LockoutReason.PowerAboveClassLimit, c.Lockout);
        Assert.Equal(SixtyMeterReason.None, c.SixtyMeter);
    }

    [Fact]
    public void Dummy_load_mode_never_refuses()
    {
        Assert.True(TransmitPowerBackstop.Judge(Dummy, PowerScale.Standard, true, true, 100).IsAllowed);
        Assert.True(TransmitPowerBackstop.Judge(Segment, PowerScale.Standard, true, true, 100).IsAllowed);
    }

    [Fact]
    public void Before_the_radio_reports_its_power_nothing_is_refused()
    {
        Assert.True(TransmitPowerBackstop.Judge(Segment, PowerScale.Standard, false, false, 100).IsAllowed);
        // Positive control.
        Assert.False(TransmitPowerBackstop.Judge(Segment, PowerScale.Standard, false, true, 100).IsAllowed);
    }

    [Fact]
    public void No_ceiling_admits()
    {
        Assert.True(TransmitPowerBackstop.Judge(PowerCeiling.None, PowerScale.Standard, false, true, 100).IsAllowed);
    }

    [Fact]
    public void A_frequency_or_emission_refusal_outranks_power_under_the_same_box()
    {
        var power = TransmitPowerBackstop.Judge(Segment, PowerScale.Standard, false, true, 100);
        var rules = new TransmitVerdict(LockoutReason.None, SixtyMeterReason.Emission);
        Assert.Equal(rules, TransmitPowerBackstop.Merge(rules, power));
        // With nothing else refused, power is the reason.
        Assert.Equal(SixtyMeterReason.PowerAboveCap, TransmitPowerBackstop.Merge(TransmitVerdict.Allowed, power).SixtyMeter);
        // The lockout's own reason and a 60 m power reason both stand.
        var both = TransmitPowerBackstop.Merge(TransmitVerdict.LockoutFrequency, power);
        Assert.Equal(LockoutReason.Frequency, both.Lockout);
        Assert.Equal(SixtyMeterReason.PowerAboveCap, both.SixtyMeter);
    }

    [Fact]
    public void Each_power_refusal_names_the_limit_in_watts_and_the_setting()
    {
        string sixty = TransmitPowerBackstop.Judge(Segment, PowerScale.Standard, false, true, 100).RefusalSentence()!;
        Assert.Contains("9 watts", sixty, StringComparison.Ordinal);
        Assert.Contains(Lexicon.Get("settings.license.enforce_tx_rules_label"), sixty, StringComparison.Ordinal);
        string thirty = TransmitPowerBackstop.Judge(Thirty, Aurora, false, true, 100).RefusalSentence()!;
        Assert.Contains("200 watts", thirty, StringComparison.Ordinal);
        Assert.Contains(Lexicon.Get("settings.license.enforce_tx_rules_label"), thirty, StringComparison.Ordinal);
        string cls = TransmitPowerBackstop.Judge(Class, Aurora, false, true, 100).RefusalSentence()!;
        Assert.Contains("200 watts", cls, StringComparison.Ordinal);
        Assert.Contains("TX band lockout", cls, StringComparison.Ordinal);
        foreach (var s in new[] { sixty, thirty, cls })
            Assert.DoesNotContain("{", s, StringComparison.Ordinal);
    }

    /// <summary>
    /// The audit (#1307's doors): every door asks the one judge,
    /// <c>FreqOutHandlers.JudgeTransmitHere</c> (directly, through the PTT
    /// controller's yes-or-no, or through the radio's
    /// <see cref="FlexBase.TransmitRulesVerdict"/>, which the app wires to it), so
    /// the power backstop is merged there and nowhere else. If the judge stops
    /// merging it, or a second judge appears, this fails.
    /// </summary>
    [Fact]
    public void The_one_judge_every_door_asks_merges_the_power_backstop()
    {
        string root = IntegrationPassTree.Root;
        string handlers = File.ReadAllText(Path.Combine(root, "JJFlexWpf", "FreqOutHandlers.cs"));
        int judge = handlers.IndexOf("public TransmitVerdict JudgeTransmitHere(", StringComparison.Ordinal);
        int next = handlers.IndexOf("TransmitReadingForTests { get; set; }", judge, StringComparison.Ordinal);
        Assert.True(judge > 0 && next > judge);
        string body = handlers[judge..next];
        Assert.Contains("rig.TransmitPowerVerdict(", body, StringComparison.Ordinal);
        Assert.Contains("TransmitPowerBackstop.Merge(", body, StringComparison.Ordinal);
        string globals = File.ReadAllText(Path.Combine(root, "globals.vb"));
        Assert.Contains("OpenParms.JudgeTransmitHere = AddressOf judgeTransmitHere", globals, StringComparison.Ordinal);
        Assert.Contains("Return handlers.JudgeTransmitHere(sixtyMeterRule)", globals, StringComparison.Ordinal);
        string ptt = File.ReadAllText(Path.Combine(root, "JJFlexWpf", "PttSafetyController.cs"));
        Assert.Contains("TransmitRulesVerdict(sixtyMeterRule: true)", ptt, StringComparison.Ordinal);
        // No second caller of the backstop: one merge, in the one judge.
        var callers = Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)
                     && !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)
                     && !f.EndsWith("Tests.cs", StringComparison.Ordinal))
            .Where(f => File.ReadAllText(f).Contains("TransmitPowerBackstop.Merge(", StringComparison.Ordinal))
            .Select(Path.GetFileName).ToArray();
        Assert.Equal(new[] { "FreqOutHandlers.cs" }, callers);
    }
}
