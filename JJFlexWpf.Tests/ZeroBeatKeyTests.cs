using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Flex.Smoothlake.FlexLib;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// Alt+Z in CW (#890, step one): the radio's own auto tune where it is
/// licensed, our zero beat where it is not, and what is said comes from the
/// frequency read back. Until 2026-12-27 it always used ours and always said
/// "Zerobeat", also when nothing was found.
/// </summary>
/// <remarks>
/// Windowless: <see cref="TuningDoorTargetTests.Station"/>'s vendored radio on
/// a transport that writes nowhere. The radio's answer is played by hand, as a
/// slice status, during the wait.
/// </remarks>
public sealed class ZeroBeatKeyTests : IDisposable
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    private const string AutoTune = "slice auto_tune 0";

    private readonly VerbosityLevel _verbosityWas = ScreenReaderOutput.CurrentVerbosity;

    public ZeroBeatKeyTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Assert.True(TestSettingsRoot.Isolated, "Refusing: " + TestSettingsRoot.Failure);
        Lexicon.Load(Lexicon.Partitions);
        ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Terse;
    }

    public void Dispose() => ScreenReaderOutput.CurrentVerbosity = _verbosityWas;

    /// <summary>The waterfall's answer: a frequency, or 0 for none in the filter.</summary>
    private sealed class Waterfall : IFilterControl
    {
        public ulong Found;
        public int Asked;
        public void RXFreqChange(object o) { }
        public void PanSetup() { }
        public ulong ZeroBeatFreq() { Asked++; return Found; }
        public void OperatorChangeHandler() { }
        public void Close() { }
    }

    /// <param name="licence">The auto tune licence: on, off, or not reported.</param>
    /// <param name="radioGoesTo">Where the radio's slice is once the wait begins, or null when it stays.</param>
    /// <param name="before">Set the station up before the key.</param>
    /// <param name="during">What happens at the first read of the wait, in place of the radio's answer; it is handed the key too.</param>
    private static void Press(bool? licence, ulong found, double? radioGoesTo,
        Action<string[], Waterfall, List<string>, FlexBase> judge,
        Action<TuningDoorTargetTests.Station>? before = null,
        Action<TuningDoorTargetTests.Station, Action>? during = null,
        Action<TuningDoorTargetTests.Station>? beforeDrain = null) => FrequencyRowRig.OnSta(() =>
    {
        using var s = new TuningDoorTargetTests.Station(split: true);
        s.Rig.ShowingXmitFrequency = false;
        // FlexLib's own roster too, which its ActiveSlice reads.
        ((List<Slice>)typeof(Radio).GetField("_slices", Any)!.GetValue(s.R.Radio)!).AddRange(s.Slices);
        var waterfall = new Waterfall { Found = found };
        typeof(FlexBase).GetField("FilterObj", Any)!.SetValue(s.Rig, waterfall);
        typeof(FlexBase).GetField(nameof(FlexBase.MyCaps), Any)!.SetValue(s.Rig, Activator.CreateInstance(typeof(RigCaps), Any, null,
            new[] { typeof(RigCaps).GetField("DefaultCapsList", Any)!.GetValue(null) }, null));
        try { s.Slices[0].StatusUpdate("mode=CW"); }
        catch (Exception) { /* the caches are written first */ }
        Assert.Equal("CW", s.Rig.Mode);
        if (licence is bool on)
            typeof(FeatureLicense).GetProperty(nameof(FeatureLicense.LicenseFeatAutotune))!
                .SetValue(s.R.Radio.FeatureLicense, new Feature("auto_tune", on, FeatureStatusReason.Plus));
        KeyCommands? pressed = null;
        void Key() => typeof(KeyCommands).GetMethod("ZerobeatHandler", Any)!.Invoke(pressed, null);
        bool first = true;
        typeof(FlexBase).GetField("ZeroBeatDelay", Any)?.SetValue(s.Rig, (Func<int, Task>)(_ =>
        {
            s.RunQueue();
            if (during != null)
            {
                if (first) { first = false; during(s, Key); s.RunQueue(); }
            }
            else if (radioGoesTo is double mhz) s.Reports(0, mhz);
            else if (found != 0) s.AnswerLastTune(ok: true);
            return Task.CompletedTask;
        }));
        before?.Invoke(s);
        s.RunQueue();
        lock (s.R.Transport.Written) s.R.Transport.Written.Clear();

        var keys = new KeyCommands(new KeyCommandContext
        {
            GetRigControl = () => s.Rig,
            GetPower = () => true,
            GetMainWindow = () => s.Main,
        }, setDefault: true);
        pressed = keys;
        if (licence == true) Assert.Equal(CapabilityBlock.None, s.Rig.EvaluateCapability(RadioCapability.CwAutotune).Block);
        var said = FrequencyRowRig.Said(Key);
        beforeDrain?.Invoke(s);
        s.RunQueue();
        string[] sent;
        lock (s.R.Transport.Written) sent = s.R.Transport.Written.Select(w => w.Substring(w.IndexOf('|') + 1).Trim()).ToArray();
        judge(sent, waterfall, said, s.Rig);
    });

    private static string Text(string key, string frequency = "") => Lexicon.Get(key, ("frequency", frequency));

    [Fact]
    public void Licensed_it_asks_the_radios_auto_tune_and_says_where_it_went() =>
        Press(licence: true, found: 14_100_700, radioGoesTo: 14.100312, (sent, waterfall, said, _) =>
        {
            Assert.Equal(1, sent.Count(c => c == AutoTune));
            Assert.Equal(0, waterfall.Asked);
            Assert.Equal(new[] { Text("settings.zerobeat.moved", "14.100.312") }, said);
        });

    [Fact]
    public void Licensed_and_no_new_frequency_reported_it_claims_only_that() =>
        Press(licence: true, found: 0, radioGoesTo: null, (sent, _, said, _) =>
        {
            Assert.Contains(AutoTune, sent);
            Assert.Equal(new[] { Text("settings.zerobeat.no_change_reported") }, said);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(null)]
    public void Without_the_licence_our_zero_beat_finding_nothing_says_nothing_was_found(bool? licence) =>
        Press(licence, found: 0, radioGoesTo: null, (sent, waterfall, said, rig) =>
        {
            Assert.Equal(1, waterfall.Asked);
            Assert.DoesNotContain(sent, c => c.StartsWith("slice auto_tune", StringComparison.Ordinal));
            Assert.Equal(14_100_000UL, rig.RXFrequency);
            Assert.Equal(new[] { Text("settings.zerobeat.nothing_found") }, said);
        });

    [Fact]
    public void Without_the_licence_our_zero_beat_moves_and_says_where() =>
        Press(licence: false, found: 14_100_375, radioGoesTo: null, (sent, _, said, _) =>
        {
            Assert.Contains(sent, c => c.StartsWith("slice tune 0 14.100375", StringComparison.Ordinal));
            Assert.Equal(new[] { Text("settings.zerobeat.moved", "14.100.375") }, said);
        });

    // ── repair round 1: the slice, the reply, and what overtakes the answer ──

    /// <summary>The radio's active slice is not the one the operator is on.</summary>
    [Fact]
    public void Licensed_it_asks_for_the_slice_the_key_was_pressed_on() =>
        Press(licence: true, found: 0, radioGoesTo: null, (sent, _, _, _) =>
        {
            Assert.Contains(AutoTune, sent);
            Assert.DoesNotContain("slice auto_tune 1", sent);
        }, before: s =>
        {
            typeof(Slice).GetField("_active", Any)!.SetValue(s.Slices[0], false);
            typeof(Slice).GetField("_active", Any)!.SetValue(s.Slices[1], true);
        });

    [Fact]
    public void The_radio_refusing_the_auto_tune_is_said_as_that() =>
        Press(licence: true, found: 0, radioGoesTo: null, (_, _, said, _) =>
            Assert.Equal(new[] { Text("settings.zerobeat.refused") }, said),
            during: (s, _) => Refuse(s, "slice auto_tune"));

    [Fact]
    public void The_radio_refusing_our_own_zero_beat_is_said_as_that() =>
        Press(licence: false, found: 14_100_375, radioGoesTo: null, (_, _, said, _) =>
            Assert.Equal(Text("settings.zerobeat.refused"), said.Last()),
            during: (s, _) => s.AnswerLastTune(ok: false));

    /// <summary>With RIT on our own zero beat moves the offset, which the radio never confirms.</summary>
    [Fact]
    public void Our_own_zero_beat_by_RIT_claims_no_move() =>
        Press(licence: false, found: 14_100_375, radioGoesTo: null, (_, _, said, _) =>
            Assert.Equal(new[] { Text("settings.zerobeat.no_change_reported") }, said),
            before: s =>
            {
                typeof(FlexBase).GetField("_RIT", Any)!.SetValue(s.Rig, new FlexBase.RITData { Active = true });
                typeof(Slice).GetField("_ritOn", Any)!.SetValue(s.Slices[0], true);
            });

    [Theory]
    [InlineData("still selected")]
    [InlineData("replaced")]
    [InlineData("another slice")]
    [InlineData("another slice and back")]
    public void Zero_beat_writes_RIT_only_on_the_original_receive_slice_while_still_selected(string choice) =>
        Press(licence: false, found: 14_100_375, radioGoesTo: null, (sent, waterfall, _, _) =>
        {
            Assert.Equal(1, waterfall.Asked);
            var writes = sent.Where(c => c.Contains(" rit_", StringComparison.Ordinal));
            Assert.Equal(choice == "still selected" ? new[] { "slice set 0 rit_freq=375" } : Array.Empty<string>(), writes);
        }, before: s =>
        {
            typeof(FlexBase).GetField("_RIT", Any)!.SetValue(s.Rig, new FlexBase.RITData { Active = true });
            typeof(Slice).GetField("_ritOn", Any)!.SetValue(s.Slices[0], true);
            typeof(Slice).GetField("_active", Any)!.SetValue(s.Slices[0], false);
            typeof(Slice).GetField("_active", Any)!.SetValue(s.Slices[1], true);
        }, beforeDrain: s =>
        {
            switch (choice)
            {
                case "replaced": s.Replace(0, 14.200); break;
                case "another slice": s.Rig.RXVFO = 1; break;
                case "another slice and back": s.Rig.RXVFO = 1; s.Rig.RXVFO = 0; break;
            }
        });

    [Theory]
    [InlineData("another slice")]
    [InlineData("another slice and back")]
    [InlineData("the slice closed")]
    [InlineData("tuned")]
    [InlineData("RIT moved")]
    [InlineData("the connection fell")]
    public void The_operator_or_the_radio_moving_on_leaves_nothing_to_say(string what) =>
        Press(licence: true, found: 0, radioGoesTo: null, (_, _, said, _) => Assert.Empty(said), during: (s, _) =>
        {
            switch (what)
            {
                case "another slice": s.Rig.RXVFO = 1; break;
                case "another slice and back": s.Rig.RXVFO = 1; s.Rig.RXVFO = 0; break;
                case "the slice closed": s.Replace(0, 14.200); break;
                case "tuned": s.Rig.RXFrequency = 14_150_000; s.AnswerLastTune(ok: true); break;
                case "RIT moved": typeof(Slice).GetField("_ritFreq", Any)!.SetValue(s.Slices[0], 100);
                    typeof(Slice).GetField("_ritOn", Any)!.SetValue(s.Slices[0], true); break;
                case "the connection fell":
                    typeof(FlexBase).GetField("_connectionFalls", Any)!.SetValue(s.Rig, 99L); break;
            }
        });

    [Fact]
    public void A_second_press_retires_the_first_ones_answer() =>
        Press(licence: true, found: 0, radioGoesTo: null, (sent, _, said, _) =>
        {
            Assert.Equal(2, sent.Count(c => c == AutoTune));
            Assert.Equal(new[] { Text("settings.zerobeat.no_change_reported") }, said);
        }, during: (_, key) => key());

    /// <summary>The radio answers the last command of ours starting with <paramref name="command"/> with an error.</summary>
    private static void Refuse(TuningDoorTargetTests.Station s, string command)
    {
        string wire;
        lock (s.R.Transport.Written) wire = s.R.Transport.Written.Last(l => l.Contains("|" + command, StringComparison.Ordinal));
        typeof(Radio).GetMethod("ParseReply", Any)!.Invoke(s.R.Radio,
            new object[] { "R" + wire.Substring(1, wire.IndexOf('|') - 1).TrimStart('D') + "|50000015|" });
    }
}
