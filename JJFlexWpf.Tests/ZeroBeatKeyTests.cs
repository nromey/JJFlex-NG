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
    private static void Press(bool? licence, ulong found, double? radioGoesTo,
        Action<string[], Waterfall, List<string>, FlexBase> judge) => FrequencyRowRig.OnSta(() =>
    {
        using var s = new TuningDoorTargetTests.Station(split: false);
        // FlexLib's own roster too, which its ActiveSlice reads.
        ((List<Slice>)typeof(Radio).GetField("_slices", Any)!.GetValue(s.R.Radio)!).Add(s.Slices[0]);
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
        typeof(FlexBase).GetField("ZeroBeatDelay", Any)?.SetValue(s.Rig, (Func<int, Task>)(_ =>
        {
            s.RunQueue();
            if (radioGoesTo is double mhz) s.Reports(0, mhz);
            else if (found != 0) s.AnswerLastTune(ok: true);
            return Task.CompletedTask;
        }));
        s.RunQueue();
        lock (s.R.Transport.Written) s.R.Transport.Written.Clear();

        var keys = new KeyCommands(new KeyCommandContext
        {
            GetRigControl = () => s.Rig,
            GetPower = () => true,
            GetMainWindow = () => s.Main,
        }, setDefault: true);
        if (licence == true) Assert.Equal(CapabilityBlock.None, s.Rig.EvaluateCapability(RadioCapability.CwAutotune).Block);
        var said = FrequencyRowRig.Said(() => typeof(KeyCommands).GetMethod("ZerobeatHandler", Any)!.Invoke(keys, null));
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
    public void Licensed_and_the_radio_does_not_move_it_says_so() =>
        Press(licence: true, found: 0, radioGoesTo: null, (sent, _, said, _) =>
        {
            Assert.Contains(AutoTune, sent);
            Assert.Equal(new[] { Text("settings.zerobeat.did_not_move", "14.100.000") }, said);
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
}
