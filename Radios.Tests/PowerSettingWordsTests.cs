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
/// Repair round 8 of junk box batch 34 lane B, repair 1: every sentence and record
/// that says a power SETTING in watts says the watts it gives on THIS radio.
/// </summary>
/// <remarks>
/// <para>FlexLib's <c>RFPower</c> and <c>TunePower</c> are a 0 to 100 setting. On a
/// 100 W radio that is watts. On an Aurora it is a percentage of the band's
/// maximum, 500 W on HF (ruled by Noel 2026-12-12, question 8, and the research
/// since), so the Fix tool's consent question said "Transmit power is set to 20
/// watts" at about 100 W (Codex's power re-check of round 7). These pin the one
/// conversion (<see cref="PowerScale.WattsAt"/>, the one the power ceilings use)
/// at every surface, the 100 W radio as each one's control, and a scan of the
/// authored tree that fails on a new site saying the bare setting in watts.</para>
/// <para><b>Words only.</b> The Fix tool's 10 W ceiling into an antenna still
/// compares the setting as read (#1448 waits for Noel's word);
/// <see cref="The_scale_given_for_the_words_changes_no_decision_the_gate_makes"/>
/// holds that.</para>
/// </remarks>
public sealed class PowerSettingWordsTests
{
    private static readonly PowerScale Aurora = PowerScale.For("AU-510", null);

    // ------------------------------------------------------------ the phrasing

    [Fact]
    public void A_setting_is_said_as_the_watts_it_gives_on_the_radios_scale()
    {
        Assert.Equal(500, Aurora.MaxWatts);
        Assert.Equal("100 watts", TxPowerPhrasing.Setting(20, Aurora));
        Assert.Equal("5 watts", TxPowerPhrasing.Setting(1, Aurora));
        Assert.Equal("0 watts", TxPowerPhrasing.Setting(0, Aurora));
        Assert.Equal("500 watts", TxPowerPhrasing.Setting(100, Aurora));
        // A reported maximum that is not a whole number of watts per step.
        Assert.Equal("5.5 watts", TxPowerPhrasing.Setting(1, PowerScale.For("AU-510", 550)));
        Assert.Equal(100.0, TxPowerPhrasing.NominalWatts(20, Aurora));
    }

    [Fact]
    public void Control_on_a_100_watt_radio_the_setting_is_its_own_watts_and_one_is_singular()
    {
        Assert.Equal("20 watts", TxPowerPhrasing.Setting(20, PowerScale.Standard));
        Assert.Equal("1 watt", TxPowerPhrasing.Setting(1, PowerScale.Standard));
        Assert.Equal(TxPowerPhrasing.Setting(37), TxPowerPhrasing.Setting(37, PowerScale.For("FLEX-8600", null)));
        Assert.Equal("1 watt", TxPowerPhrasing.Watts(1.0));
    }

    [Fact]
    public void A_record_keeps_the_setting_beside_the_watts_only_where_the_two_differ()
    {
        Assert.Equal("100 W (setting 20)", TxPowerPhrasing.ForTheRecord(20, Aurora));
        Assert.Equal("20 W", TxPowerPhrasing.ForTheRecord(20, PowerScale.Standard));
        Assert.Equal("0 W", TxPowerPhrasing.ForTheRecord(0, Aurora));
    }

    [Fact]
    public void An_export_puts_the_setting_first_so_a_reader_taking_the_first_number_puts_back_the_setting()
    {
        Assert.Equal("setting 20 of 100, 100 watts", TxPowerPhrasing.ForTheExport(20, Aurora));
        Assert.Equal("20 watts", TxPowerPhrasing.ForTheExport(20, PowerScale.Standard));
        Match first = Regex.Match(TxPowerPhrasing.ForTheExport(20, Aurora), @"\d+");
        Assert.Equal("20", first.Value);
    }

    // ------------------------------------------------------------ the Fix tool's gate

    [Fact]
    public void The_gates_power_refusal_says_the_setting_in_the_watts_it_gives_on_an_Aurora()
    {
        FixerTransmitGate.Decision d = Gate(FixerLoadKind.Antenna, remote: false)
            .Request(Run, "s", true, true, false, transmitPowerWatts: 11, powerScaleForWords: Aurora);
        Assert.False(d.Allowed);
        Assert.Equal(FixerTransmitGate.Refusal.PowerTooHighForLoad, d.Why);
        Assert.Contains("for this stage is 55 watts, and you declared a real antenna", d.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain("11 watts", d.Explanation, StringComparison.Ordinal);

        FixerTransmitGate.Decision remote = Gate(FixerLoadKind.DummyLoad, remote: true)
            .Request(Run, "s", true, true, false, transmitPowerWatts: 20, powerScaleForWords: Aurora);
        Assert.Contains("for this stage is 100 watts, and the dummy load was declared over a remote",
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
    /// The scale is for the words: with it or without it, for every setting and every
    /// load, the gate decides the same. This does not say the decision is right on an
    /// Aurora (#1448 is the open question); it says round 8 did not move it.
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
        int compared = 0;
        foreach (var (kind, remote) in loads)
            for (int setting = -1; setting <= 100; setting++)
            {
                FixerTransmitGate.Decision plain = Gate(kind, remote).Request(Run, "s", true, true, false, setting);
                FixerTransmitGate.Decision worded = Gate(kind, remote).Request(Run, "s", true, true, false, setting, Aurora);
                Assert.Equal(plain.Allowed, worded.Allowed);
                Assert.Equal(plain.Why, worded.Why);
                compared++;
            }
        Assert.Equal(5 * 102, compared);
    }

    // ------------------------------------------------------------ the stage sentence and the fingerprint

    [Fact]
    public void The_stage_sentence_and_the_fingerprint_say_an_Aurora_setting_as_its_watts()
    {
        var set = TransmitStageSet.Build(new TransmitStageSet.Hosts
        {
            ReadStation = () => new TransmitStageSet.StationNow
            {
                RfPowerWatts = 20, TunePowerWatts = 2, AntennaPort = "ANT1", PowerScale = Aurora,
            },
        });
        string spoken = set.Find(TransmitStageSet.SpokenTransmit).DescribeRunAction();
        string tune = set.Find(TransmitStageSet.TransmitterCheck).DescribeRunAction();
        Assert.Contains(" at 100 watts into ANT1", spoken, StringComparison.Ordinal);
        Assert.Contains(" at 10 watts into ANT1", tune, StringComparison.Ordinal);
        Assert.DoesNotContain("20 watts", spoken, StringComparison.Ordinal);

        FixerSettingProbeSet probes = TransmitSettingProbes.Build(new TransmitSettingReaders
        {
            RfPowerWatts = () => 20,
            TunePowerWatts = () => 2,
            PowerScale = () => Aurora,
        });
        Assert.Equal("100 watts", probes.CaptureFor(TransmitStageSet.SpokenTransmit)
            .Single(p => p.Key == TransmitSettingProbes.RfPower).Value);
        Assert.Equal("10 watts", probes.CaptureFor(TransmitStageSet.TransmitterCheck)
            .Single(p => p.Key == TransmitSettingProbes.TunePower).Value);
    }

    [Fact]
    public void Control_the_stage_sentence_and_the_fingerprint_with_no_scale_say_the_setting_as_watts()
    {
        var set = TransmitStageSet.Build(new TransmitStageSet.Hosts
        {
            ReadStation = () => new TransmitStageSet.StationNow { RfPowerWatts = 20, AntennaPort = "ANT1" },
        });
        Assert.Contains(" at 20 watts into ANT1",
            set.Find(TransmitStageSet.SpokenTransmit).DescribeRunAction(), StringComparison.Ordinal);
        FixerSettingProbeSet probes = TransmitSettingProbes.Build(new TransmitSettingReaders
        {
            RfPowerWatts = () => 20,
            PowerScale = () => throw new InvalidOperationException("a scale that cannot be read"),
        });
        Assert.Equal("20 watts", probes.CaptureFor(TransmitStageSet.SpokenTransmit)
            .Single(p => p.Key == TransmitSettingProbes.RfPower).Value);
    }

    // ------------------------------------------------------------ the settings exports

    [Fact]
    public void The_settings_export_says_an_Aurora_setting_with_the_setting_first()
    {
        var vendor = new Radios.Tests.StationConnect.VendorRadioFixture("1111-2222-6300-4501");
        var t = typeof(Flex.Smoothlake.FlexLib.Radio);
        const System.Reflection.BindingFlags Private =
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        t.GetField("_rfPower", Private)!.SetValue(vendor.Radio, 20);
        t.GetField("_tunePower", Private)!.SetValue(vendor.Radio, 2);

        var aurora = new StringBuilder();
        ProfileReporter.AppendTransmitSettings(aurora, vendor.Radio, Aurora);
        Assert.Contains("RF power: setting 20 of 100, 100 watts", aurora.ToString(), StringComparison.Ordinal);
        Assert.Contains("Tune power: setting 2 of 100, 10 watts", aurora.ToString(), StringComparison.Ordinal);

        var standard = new StringBuilder();
        ProfileReporter.AppendTransmitSettings(standard, vendor.Radio, PowerScale.Standard);
        Assert.Contains("RF power: 20 watts", standard.ToString(), StringComparison.Ordinal);

        var memory = new Flex.Smoothlake.FlexLib.Memory(vendor.Radio, 0);
        typeof(Flex.Smoothlake.FlexLib.Memory).GetField("_rfPower", Private)!.SetValue(memory, 20);
        var lines = new List<ProfileReporter.SettingLine>();
        ProfileReporter.AddMemoryLines(lines, 1, memory, Aurora);
        Assert.Equal("setting 20 of 100, 100 watts", lines.Single(l => l.Key == "memory 1 rf power").Value);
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
            + "percentage of 500 W). Say it through TxPowerPhrasing with the radio's PowerScale:\n"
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
            "SpeakAfterMenuClose(Radios." + LexGet + "\"settings.dummy_load.off\",\n (\"power\", Radios.ChainChecks.TxPowerPhrasing.Setting(Rig.XmitPower, Rig.CurrentPowerScale()))));",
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
        new(@"PowerScale|NominalWatts|ForTheRecord|ForTheExport|TransmitHoldSentences\.|LimitWatts", RegexOptions.Compiled);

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

    private static FixerTransmitGate Gate(FixerLoadKind kind, bool remote)
    {
        var g = new FixerTransmitGate();
        g.BeginRun(Run);
        g.DeclareLoad("the load", kind, remote);
        return g;
    }
}
