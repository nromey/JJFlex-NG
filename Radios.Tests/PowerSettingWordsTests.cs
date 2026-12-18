#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Radios.ChainChecks;
using Radios.Fixer;
using Radios.Fixer.Evidence;
using Xunit;

namespace Radios.Tests;

/// <summary>
/// Repair rounds 8 and 9 of junk box batch 34 lane B, repair 1 of each: every
/// sentence and record that says a power SETTING in watts says the watts it gives
/// on THIS radio, on the band it is used on.
/// </summary>
/// <remarks>
/// <para>FlexLib's <c>RFPower</c> and <c>TunePower</c> are a 0 to 100 setting. On a
/// 100 W radio that is watts. On an Aurora it is a percentage of the BAND's
/// maximum: 500 W from 160 to 10 meters and 200 W on 6 meters (ruled by Noel
/// 2026-12-12, question 8, and the research since; recorded on #1161). Round 8
/// said every Aurora setting on the HF scale, so on 6 meters 20 was said as 100
/// watts where it gives about 40 (both Codex re-checks of round 8). These pin the
/// words scale (<see cref="PowerWordsScale"/>, beside the caps' untouched
/// <see cref="PowerScale"/>) at every surface, the 100 W radio as each one's
/// control, and a scan of the authored tree that fails on a new site saying the
/// bare setting in watts.</para>
/// <para><b>Words only.</b> The Fix tool's 10 W ceiling into an antenna still
/// compares the setting as read (#1448 waits for Noel's word);
/// <see cref="The_scale_given_for_the_words_changes_no_decision_the_gate_makes"/>
/// holds that.</para>
/// </remarks>
public sealed class PowerSettingWordsTests
{
    private const ulong Hf = 14_200_000UL;
    private const ulong Six = 50_125_000UL;

    private static readonly PowerWordsScale AuroraHf = PowerWordsScale.For("AU-510", Hf, "USB");
    private static readonly PowerWordsScale AuroraSix = PowerWordsScale.For("AU-510", Six, "USB");

    // ------------------------------------------------------------ the words scale

    [Fact]
    public void An_Aurora_setting_is_a_percentage_of_500_watts_on_HF_and_200_on_6_meters()
    {
        Assert.Equal(500, AuroraHf.MaxWatts);
        Assert.Equal(200, AuroraSix.MaxWatts);
        Assert.Equal(500, PowerWordsScale.For("AU-520M", 1_800_000UL, "USB").MaxWatts);   // 160 m
        Assert.Equal(500, PowerWordsScale.For("AU-510", 29_700_000UL, "USB").MaxWatts);   // 10 m
        Assert.Equal(200, PowerWordsScale.For("AU-510", 54_000_000UL, "USB").MaxWatts);
        Assert.Contains("6 m", AuroraSix.Source, StringComparison.Ordinal);
    }

    [Fact]
    public void On_an_Aurora_with_the_band_not_known_the_watts_are_not_guessed()
    {
        foreach (ulong? hz in new ulong?[] { null, 0UL, 144_200_000UL, 40_000_000UL })
        {
            PowerWordsScale s = PowerWordsScale.For("AU-510", hz, "USB");
            Assert.False(s.Known);
            Assert.Null(s.WattsAt(20));
            Assert.Equal("20 percent", TxPowerPhrasing.Setting(20, s));
        }
    }

    /// <summary>
    /// Repair round 10, repair 1 (ruled by Noel 2026-12-17: the published figures only):
    /// the words come from the model and the band, never from a report, so the scale
    /// has nothing a report could be passed in as, and its source names the published
    /// figure.
    /// </summary>
    [Fact]
    public void The_words_scale_is_the_published_figure_for_the_band_and_takes_no_report()
    {
        Assert.Equal("Aurora 200 W on 6 m", AuroraSix.Source);
        Assert.Equal("Aurora 500 W on HF", AuroraHf.Source);
        Assert.Equal(500, PublishedPowerFigures.MaxWattsAt("AU-510", Hf));
        Assert.Equal(200, PublishedPowerFigures.MaxWattsAt("AU-510", Six));
        Assert.Null(PublishedPowerFigures.MaxWattsAt("AU-510", 144_200_000UL));
        Assert.Equal(100, PublishedPowerFigures.MaxWattsAt("FLEX-8600", 144_200_000UL));
        Assert.DoesNotContain(typeof(PowerWordsScale).GetMethods(), m => m.Name == "For" && m.GetParameters()
            .Any(p => p.ParameterType == typeof(int?)));
    }

    [Fact]
    public void Control_on_a_100_watt_radio_a_setting_is_its_own_watts_on_every_band_known_or_not()
    {
        foreach (ulong? hz in new ulong?[] { null, Hf, Six, 144_200_000UL })
        {
            PowerWordsScale s = PowerWordsScale.For("FLEX-8600", hz, "USB");
            Assert.Equal(100, s.MaxWatts);
            Assert.Equal("20 watts", TxPowerPhrasing.Setting(20, s));
        }
        Assert.Equal(100, PowerWordsScale.For(null, Six, "USB").MaxWatts);
    }

    // ------------------------------------------------------------ the phrasing

    [Fact]
    public void A_setting_is_said_as_the_watts_it_gives_on_the_band_it_is_used_on()
    {
        Assert.Equal("100 watts", TxPowerPhrasing.Setting(20, AuroraHf));
        Assert.Equal("40 watts", TxPowerPhrasing.Setting(20, AuroraSix));
        Assert.Equal("5 watts", TxPowerPhrasing.Setting(1, AuroraHf));
        Assert.Equal("2 watts", TxPowerPhrasing.Setting(1, AuroraSix));
        Assert.Equal("0 watts", TxPowerPhrasing.Setting(0, AuroraSix));
        Assert.Equal("200 watts", TxPowerPhrasing.Setting(100, AuroraSix));
        // A maximum that is not a whole number of watts per step.
        Assert.Equal("5.5 watts", TxPowerPhrasing.Setting(1, new PowerWordsScale(550, "test")));
        Assert.Equal(40.0, TxPowerPhrasing.NominalWatts(20, AuroraSix));
    }

    [Fact]
    public void Control_on_a_100_watt_radio_the_setting_is_its_own_watts_and_one_is_singular()
    {
        Assert.Equal("20 watts", TxPowerPhrasing.Setting(20, PowerWordsScale.Standard));
        Assert.Equal("1 watt", TxPowerPhrasing.Setting(1, PowerWordsScale.Standard));
        Assert.Equal(TxPowerPhrasing.Setting(37), TxPowerPhrasing.Setting(37, PowerWordsScale.For("FLEX-8600", Six, "USB")));
        Assert.Equal("1 watt", TxPowerPhrasing.Watts(1.0));
    }

    [Fact]
    public void A_record_keeps_the_setting_beside_the_watts_only_where_the_two_differ()
    {
        Assert.Equal("100 W (setting 20)", TxPowerPhrasing.ForTheRecord(20, AuroraHf));
        Assert.Equal("40 W (setting 20)", TxPowerPhrasing.ForTheRecord(20, AuroraSix));
        Assert.Equal("20 W", TxPowerPhrasing.ForTheRecord(20, PowerWordsScale.Standard));
        Assert.Equal("0 W", TxPowerPhrasing.ForTheRecord(0, AuroraHf));
        Assert.StartsWith("setting 20 of 100 (watts not known",
            TxPowerPhrasing.ForTheRecord(20, PowerWordsScale.For("AU-510", null, "USB")), StringComparison.Ordinal);
    }

    [Fact]
    public void An_export_puts_the_setting_first_so_a_reader_taking_the_first_number_puts_back_the_setting()
    {
        Assert.Equal("setting 20 of 100, 100 watts", TxPowerPhrasing.ForTheExport(20, AuroraHf));
        Assert.Equal("setting 20 of 100, 40 watts", TxPowerPhrasing.ForTheExport(20, AuroraSix));
        Assert.Equal("setting 20 of 100", TxPowerPhrasing.ForTheExport(20, PowerWordsScale.For("AU-510", null, "USB")));
        Assert.Equal("20 watts", TxPowerPhrasing.ForTheExport(20, PowerWordsScale.Standard));
        Match first = Regex.Match(TxPowerPhrasing.ForTheExport(20, AuroraSix), @"\d+");
        Assert.Equal("20", first.Value);
    }

    [Fact]
    public void The_chain_fact_says_watts_where_known_and_the_setting_where_not()
    {
        Assert.Equal(40.0, TxPowerPhrasing.FactValue(20, AuroraSix));
        Assert.Equal(TxPowerPhrasing.SettingUnits, TxPowerPhrasing.FactUnits(AuroraSix));
        PowerWordsScale unknown = PowerWordsScale.For("AU-510", null, "USB");
        Assert.Equal(20.0, TxPowerPhrasing.FactValue(20, unknown));
        Assert.Equal(TxPowerPhrasing.PercentUnits, TxPowerPhrasing.FactUnits(unknown));
    }

    // ------------------------------------------------------------ the Fix tool's gate

    [Fact]
    public void The_gates_power_refusal_says_the_setting_in_the_watts_it_gives_on_the_transmit_band()
    {
        FixerTransmitGate.Decision d = Gate(FixerLoadKind.Antenna, remote: false)
            .Request(Run, "s", true, true, false, transmitPowerWatts: 11, powerScaleForWords: AuroraHf);
        Assert.False(d.Allowed);
        Assert.Equal(FixerTransmitGate.Refusal.PowerTooHighForLoad, d.Why);
        Assert.Contains("for this stage is 55 watts, and you declared a real antenna", d.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain("11 watts", d.Explanation, StringComparison.Ordinal);

        FixerTransmitGate.Decision six = Gate(FixerLoadKind.Antenna, remote: false)
            .Request(Run, "s", true, true, false, transmitPowerWatts: 11, powerScaleForWords: AuroraSix);
        Assert.Contains("for this stage is 22 watts, and you declared a real antenna", six.Explanation, StringComparison.Ordinal);

        FixerTransmitGate.Decision remote = Gate(FixerLoadKind.DummyLoad, remote: true)
            .Request(Run, "s", true, true, false, transmitPowerWatts: 20, powerScaleForWords: AuroraSix);
        Assert.Contains("for this stage is 40 watts, and the dummy load was declared over a remote",
                        remote.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public void Control_the_gates_power_refusal_on_a_100_watt_radio_says_the_setting_as_before()
    {
        FixerTransmitGate.Decision d = Gate(FixerLoadKind.Antenna, remote: false)
            .Request(Run, "s", true, true, false, transmitPowerWatts: 100);
        Assert.Contains("for this stage is 100 watts, and you declared a real antenna", d.Explanation, StringComparison.Ordinal);
    }

    /// <summary>
    /// The scale is for the words: with it or without it, on either band or none, for
    /// every setting and every load, the gate decides the same. This does not say the
    /// decision is right on an Aurora (#1448 is the open question); it says rounds 8
    /// and 9 did not move it.
    /// </summary>
    [Fact]
    public void The_scale_given_for_the_words_changes_no_decision_the_gate_makes()
    {
        var loads = new (FixerLoadKind Kind, bool Remote)[]
        {
            (FixerLoadKind.Antenna, false), (FixerLoadKind.Amplifier, false),
            (FixerLoadKind.DummyLoad, true), (FixerLoadKind.DummyLoad, false),
            (FixerLoadKind.NothingOrUnsure, false),
        };
        var scales = new[] { AuroraHf, AuroraSix, PowerWordsScale.For("AU-510", null, "USB") };
        int compared = 0;
        foreach (var (kind, remote) in loads)
            foreach (PowerWordsScale scale in scales)
                for (int setting = -1; setting <= 100; setting++)
                {
                    FixerTransmitGate.Decision plain = Gate(kind, remote).Request(Run, "s", true, true, false, setting);
                    FixerTransmitGate.Decision worded = Gate(kind, remote).Request(Run, "s", true, true, false, setting, scale);
                    Assert.Equal(plain.Allowed, worded.Allowed);
                    Assert.Equal(plain.Why, worded.Why);
                    compared++;
                }
        Assert.Equal(5 * 3 * 102, compared);
    }

    // ------------------------------------------------------------ the stage sentence and the fingerprint

    [Fact]
    public void The_stage_sentence_says_an_Aurora_setting_as_its_watts_on_the_transmit_band()
    {
        string Spoken(PowerWordsScale? words, int rf, int tune, out string tuneLine)
        {
            var set = TransmitStageSet.Build(new TransmitStageSet.Hosts
            {
                ReadStation = () => new TransmitStageSet.StationNow
                {
                    RfPowerWatts = rf, TunePowerWatts = tune, AntennaPort = "ANT1", PowerWords = words,
                },
            });
            tuneLine = set.Find(TransmitStageSet.TransmitterCheck).DescribeRunAction();
            return set.Find(TransmitStageSet.SpokenTransmit).DescribeRunAction();
        }

        string hf = Spoken(AuroraHf, 20, 2, out string hfTune);
        Assert.Contains(" at 100 watts into ANT1", hf, StringComparison.Ordinal);
        Assert.Contains(" at 10 watts into ANT1", hfTune, StringComparison.Ordinal);

        string six = Spoken(AuroraSix, 20, 2, out string sixTune);
        Assert.Contains(" at 40 watts into ANT1", six, StringComparison.Ordinal);
        Assert.Contains(" at 4 watts into ANT1", sixTune, StringComparison.Ordinal);
        Assert.DoesNotContain("100 watts", six, StringComparison.Ordinal);

        string unknown = Spoken(PowerWordsScale.For("AU-510", null, "USB"), 20, 2, out _);
        Assert.Contains(" at 20 percent into ANT1", unknown, StringComparison.Ordinal);
        Assert.DoesNotContain("watts", unknown, StringComparison.Ordinal);
    }

    [Fact]
    public void Control_the_stage_sentence_with_no_scale_says_the_setting_as_watts()
    {
        var set = TransmitStageSet.Build(new TransmitStageSet.Hosts
        {
            ReadStation = () => new TransmitStageSet.StationNow { RfPowerWatts = 20, AntennaPort = "ANT1" },
        });
        Assert.Contains(" at 20 watts into ANT1",
            set.Find(TransmitStageSet.SpokenTransmit).DescribeRunAction(), StringComparison.Ordinal);
    }

    /// <summary>The fingerprint SAYS the setting on the band of the frequency recorded
    /// beside it, and STORES it as every record has (repair round 9, repair 2;
    /// <see cref="PowerFingerprintMeaningTests"/>).</summary>
    [Fact]
    public void The_fingerprint_says_the_setting_on_the_band_of_the_frequency_recorded_beside_it()
    {
        RecordedSetting Rf(ulong? hz, Func<ulong?, string, PowerWordsScale?>? words) =>
            TransmitSettingProbes.Build(new TransmitSettingReaders
            {
                RfPowerWatts = () => 20,
                TxFrequencyHz = () => hz,
                ModeName = () => "USB",
                PowerWordsAt = words,
            }).CaptureFor(TransmitStageSet.SpokenTransmit).Single(p => p.Key == TransmitSettingProbes.RfPower);

        Func<ulong?, string, PowerWordsScale?> aurora = (hz, mode) => PowerWordsScale.For("AU-510", hz, mode);
        Assert.Equal("100 watts", Rf(Hf, aurora).Said);
        Assert.Equal("40 watts", Rf(Six, aurora).Said);
        Assert.Equal("20 percent", Rf(null, aurora).Said);
        Assert.All(new[] { Rf(Hf, aurora), Rf(Six, aurora), Rf(null, aurora) }, r => Assert.Equal("20 watts", r.Value));
        // Controls: no scale reader, and a 100 W radio, say the setting as before.
        Assert.Equal("20 watts", Rf(Six, null).Value);
        Assert.Equal("", Rf(Six, null).Said);
        Assert.Equal("", Rf(Six, (hz, mode) => PowerWordsScale.For("FLEX-8600", hz, mode)).Said);
    }

    // ------------------------------------------------------------ the settings exports

    [Fact]
    public void The_settings_export_says_an_Aurora_setting_with_the_setting_first_on_the_transmit_band()
    {
        var vendor = new Radios.Tests.StationConnect.VendorRadioFixture("1111-2222-6300-4501");
        var t = typeof(Flex.Smoothlake.FlexLib.Radio);
        t.GetField("_rfPower", Private)!.SetValue(vendor.Radio, 20);
        t.GetField("_tunePower", Private)!.SetValue(vendor.Radio, 2);

        var hf = new StringBuilder();
        ProfileReporter.AppendTransmitSettings(hf, vendor.Radio, AuroraHf);
        Assert.Contains("RF power: setting 20 of 100, 100 watts", hf.ToString(), StringComparison.Ordinal);
        Assert.Contains("Tune power: setting 2 of 100, 10 watts", hf.ToString(), StringComparison.Ordinal);

        var six = new StringBuilder();
        ProfileReporter.AppendTransmitSettings(six, vendor.Radio, AuroraSix);
        Assert.Contains("RF power: setting 20 of 100, 40 watts", six.ToString(), StringComparison.Ordinal);

        var standard = new StringBuilder();
        ProfileReporter.AppendTransmitSettings(standard, vendor.Radio, PowerWordsScale.Standard);
        Assert.Contains("RF power: 20 watts", standard.ToString(), StringComparison.Ordinal);
    }

    /// <summary>Each memory is said on its OWN band: a memory on 6 meters beside one
    /// on 20 meters, same setting, on an Aurora; and the 100 W control.</summary>
    [Fact]
    public void Each_memory_is_said_on_its_own_band()
    {
        var vendor = new Radios.Tests.StationConnect.VendorRadioFixture("1111-2222-6300-4502");
        string Line(double mhz, Func<ulong?, string, PowerWordsScale>? wordsAt)
        {
            var memory = new Flex.Smoothlake.FlexLib.Memory(vendor.Radio, 0);
            typeof(Flex.Smoothlake.FlexLib.Memory).GetField("_rfPower", Private)!.SetValue(memory, 20);
            typeof(Flex.Smoothlake.FlexLib.Memory).GetField("_mode", Private)!.SetValue(memory, "USB");
            typeof(Flex.Smoothlake.FlexLib.Memory).GetField("_freq", Private)!.SetValue(memory, mhz);
            var lines = new List<ProfileReporter.SettingLine>();
            ProfileReporter.AddMemoryLines(lines, 1, memory, wordsAt);
            return lines.Single(l => l.Key == "memory 1 rf power").Value;
        }

        Func<ulong?, string, PowerWordsScale> aurora = (hz, mode) => PowerWordsScale.For("AU-510", hz, mode);
        Assert.Equal("setting 20 of 100, 40 watts", Line(50.125, aurora));
        Assert.Equal("setting 20 of 100, 100 watts", Line(14.2, aurora));
        Assert.Equal("setting 20 of 100", Line(0, aurora));
        Assert.Equal("20 watts", Line(50.125, (hz, mode) => PowerWordsScale.For("FLEX-8600", hz, mode)));
        Assert.Equal("20 watts", Line(50.125, null));
    }

    // ------------------------------------------------------------ the hold's sentences

    [Fact]
    public void A_put_back_is_said_on_the_transmit_band_while_a_lowering_stays_on_the_caps_scale()
    {
        PowerScale caps = PowerScale.For("AU-510", null);
        var putBack = new PowerHoldDecision { Say = PowerHoldSay.PutBack, WriteRf = 20 };
        Assert.Contains("put back to 40 watts", TransmitHoldSentences.ForPower(putBack, caps, AuroraSix)!, StringComparison.Ordinal);
        Assert.Contains("put back to 100 watts", TransmitHoldSentences.ForPower(putBack, caps, AuroraHf)!, StringComparison.Ordinal);
        Assert.Contains("put back to 20 percent",
            TransmitHoldSentences.ForPower(putBack, caps, PowerWordsScale.For("AU-510", null, "USB"))!, StringComparison.Ordinal);
        // With no words scale given, the caps' scale, as before round 9.
        Assert.Contains("put back to 100 watts", TransmitHoldSentences.ForPower(putBack, caps)!, StringComparison.Ordinal);
        // Control: a 100 W radio.
        Assert.Contains("put back to 20 watts",
            TransmitHoldSentences.ForPower(putBack, PowerScale.Standard, PowerWordsScale.Standard)!, StringComparison.Ordinal);

        var dummy = new PowerHoldDecision { Say = PowerHoldSay.DummyLoadAt, ActualRf = 20, ActualTune = 2 };
        string at = TransmitHoldSentences.ForPower(dummy, caps, AuroraSix)!;
        Assert.Contains("Transmit power is at 40 watts.", at, StringComparison.Ordinal);
        Assert.Contains("Tune power is at 4 watts.", at, StringComparison.Ordinal);
    }

    // ------------------------------------------------------------ the scan

    /// <summary>
    /// Every authored statement (C# and VB, outside the tests) that reads a power
    /// SETTING (<c>.XmitPower</c>, <c>.TunePower</c>, <c>.RFPower</c>,
    /// <c>ReadTransmitPowerWatts(</c>) and says it with a watts label, a unit word or
    /// a Lexicon sentence, converts it through the radio's scale in the same
    /// statement. A new site that says the bare setting fails here, by file and
    /// statement, before an Aurora owner hears it.
    /// </summary>
    [Fact]
    public void No_authored_statement_says_a_power_setting_in_watts_without_the_radios_scale()
    {
        var findings = new List<string>();
        int scanned = 0;
        foreach (string file in IntegrationPassTree.AuthoredSource)
        {
            if (IntegrationPassTree.IsTest(file)) continue;
            string rel = IntegrationPassTree.Relative(file).Replace('\\', '/');
            if (rel.StartsWith("tools/", StringComparison.OrdinalIgnoreCase)) continue;
            scanned++;
            foreach (string statement in UnconvertedPowerWords(IntegrationPassTree.Read(file), rel.EndsWith(".vb", StringComparison.OrdinalIgnoreCase)))
            {
                if (Allowed.Any(a => rel.Equals(a.File, StringComparison.OrdinalIgnoreCase)
                                     && statement.Contains(a.Fragment, StringComparison.Ordinal)))
                    continue;
                findings.Add(rel + ": " + statement);
            }
        }
        Assert.True(scanned > 500, "the scan read only " + scanned + " files");
        Assert.True(findings.Count == 0,
            "A power SETTING is said in watts without the radio's scale (on an Aurora it is a "
            + "percentage of the band's maximum). Say it through TxPowerPhrasing with the radio's PowerWordsScale:\n"
            + string.Join("\n", findings));
    }

    /// <summary>
    /// Statements the scan reports that are deliberately left: each with its reason,
    /// so the list cannot grow without one.
    /// </summary>
    private static readonly (string File, string Fragment, string Why)[] Allowed =
    {
        // The power FIELDS edit the setting itself, 0 to 100, and the radio takes that
        // number. Showing watts there, or relabelling the field on an Aurora, is a design
        // question for Noel (reported in round 8), not a sentence this round converts.
        ("JJFlexWpf/Dialogs/PowerDialog.xaml.cs", "RfPowerField.Setup(", "the transmit power field edits the setting"),
        ("JJFlexWpf/Dialogs/PowerDialog.xaml.cs", "TunePowerField.Setup(", "the tune power field edits the setting"),
        ("JJFlexWpf/Controls/ScreenFieldsPanel.xaml.cs", "_txPowerControl.Setup(", "the TX Power field edits the setting"),
    };

    /// <summary>Every allowance still names a statement the scan finds, so one whose
    /// site was converted or renamed cannot stay behind as a blanket excuse.</summary>
    [Fact]
    public void Every_allowance_still_names_a_statement_the_scan_finds()
    {
        foreach (var (file, fragment, why) in Allowed)
        {
            string path = IntegrationPassTree.At(file);
            Assert.True(File.Exists(path), file + " is gone; drop its allowance (" + why + ")");
            Assert.True(UnconvertedPowerWords(IntegrationPassTree.Read(path), file.EndsWith(".vb", StringComparison.OrdinalIgnoreCase))
                            .Any(st => st.Contains(fragment, StringComparison.Ordinal)),
                "the allowance for " + file + " (" + fragment + ") names nothing the scan finds; drop it");
        }
    }

    /// <summary>The positive control: the scan's matcher finds each site as it stood
    /// at 4fd0db4a, so a green scan is not a matcher that matches nothing.</summary>
    [Fact]
    public void The_scan_finds_each_site_as_it_stood_before_round_8()
    {
        string[] before =
        {
            "SpeakAfterMenuClose(Radios." + LexGet + "\"settings.dummy_load.off\", (\"power\", Rig.XmitPower)));",
            "sb.AppendLine($\"RF power: {radio.RFPower} watts\");",
            "Key(\"tune power\", () => radio.TunePower + \" watts\");",
            "Mem(p + \"rf power\", () => m.RFPower + \" watts\");",
            "return DiagnosticFact.Measure(\"rf-power-setting\", \"Transmit power setting\",\n rig.XmitPower, TxPowerPhrasing.SettingUnits,\n \"the radio\");",
            "string s = " + LexGet + "\"a.key\", (\"setting\", FixerTransmitBoundary.ReadTransmitPowerWatts(rig, false)));",
            "Dim s As String = rig.XmitPower & \" watts\"",
        };
        foreach (string code in before)
            Assert.True(UnconvertedPowerWords(code, code.StartsWith("Dim", StringComparison.Ordinal)).Any(),
                "the scan misses: " + code);

        string[] after =
        {
            "SpeakAfterMenuClose(Radios." + LexGet + "\"settings.dummy_load.off\",\n (\"power\", Radios.ChainChecks.TxPowerPhrasing.Setting(Rig.XmitPower, Rig.TransmitPowerWordsScale()))));",
            "return DiagnosticFact.Measure(\"rf-power-setting\", \"Transmit power setting\",\n TxPowerPhrasing.FactValue(rig.XmitPower, words), TxPowerPhrasing.FactUnits(words), \"the radio\");",
            "Key(\"rf power\", () => ChainChecks.TxPowerPhrasing.ForTheExport(radio.RFPower, powerScale));",
            "int power = rig.XmitPower;",
        };
        foreach (string code in after)
            Assert.False(UnconvertedPowerWords(code, vb: false).Any(), "the scan flags a converted site: " + code);
    }

    /// <summary>Split so the Lexicon key coverage scan does not read these quoted
    /// lines of code as keys the source names.</summary>
    private const string LexGet = "Lexicon" + ".Get(";

    private static readonly Regex SettingRead =
        new(@"\.(XmitPower|TunePower|RFPower)\b|ReadTransmitPowerWatts\s*\(", RegexOptions.Compiled);

    private static readonly Regex WattsWords =
        new(@"""[^""\r\n]*\bwatts?\b[^""\r\n]*""|""\s*W\s*""|\bSettingUnits\b|Lexicon\.Get\s*\(", RegexOptions.Compiled);

    private static readonly Regex Converted =
        new(@"Power(Words)?Scale|PowerWords\b|NominalWatts|FactValue|ForTheRecord|ForTheExport|TransmitHoldSentences\.|LimitWatts", RegexOptions.Compiled);

    /// <summary>The statements in <paramref name="source"/> that say a power setting in
    /// watts without converting it, comments removed.</summary>
    internal static IEnumerable<string> UnconvertedPowerWords(string source, bool vb)
    {
        string code = vb
            ? Regex.Replace(source, @"(?m)'.*$", "")
            : Regex.Replace(Regex.Replace(source, @"/\*.*?\*/", "", RegexOptions.Singleline), @"(?m)(?<!:)//.*$", "");
        IEnumerable<string> statements = vb ? code.Split('\n') : CSharpStatements(code);
        foreach (string raw in statements)
        {
            if (!SettingRead.IsMatch(raw) || !WattsWords.IsMatch(raw) || Converted.IsMatch(raw)) continue;
            yield return Regex.Replace(raw.Trim(), @"\s+", " ");
        }
    }

    /// <summary>C# cut at <c>;</c>, <c>{</c> and <c>}</c> outside string literals, so an
    /// interpolated <c>$"{radio.RFPower} watts"</c> stays one statement.</summary>
    private static IEnumerable<string> CSharpStatements(string code)
    {
        var current = new StringBuilder();
        bool inString = false;
        for (int i = 0; i < code.Length; i++)
        {
            char c = code[i];
            if (inString)
            {
                current.Append(c);
                if (c == '\\' && i + 1 < code.Length) { current.Append(code[++i]); continue; }
                if (c == '"') inString = false;
                continue;
            }
            if (c == '\'' && i + 2 < code.Length && code[i + 2] == '\'')
            {
                current.Append(code, i, 3);   // a character literal, '{' included
                i += 2;
                continue;
            }
            if (c == '"') { inString = true; current.Append(c); continue; }
            if (c == ';' || c == '{' || c == '}')
            {
                yield return current.ToString();
                current.Clear();
                continue;
            }
            current.Append(c);
        }
        yield return current.ToString();
    }

    // ------------------------------------------------------------ helpers

    private const string Run = "POWER-WORDS";

    private const System.Reflection.BindingFlags Private =
        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;

    private static FixerTransmitGate Gate(FixerLoadKind kind, bool remote)
    {
        var g = new FixerTransmitGate();
        g.BeginRun(Run);
        g.DeclareLoad("the load", kind, remote);
        return g;
    }
}
