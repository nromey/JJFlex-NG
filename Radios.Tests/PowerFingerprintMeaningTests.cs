#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Radios.Fixer;
using Radios.Fixer.Evidence;
using Xunit;

namespace Radios.Tests;

/// <summary>
/// Junk box batch 34 lane B, repair round 9, repair 2: the Fix tool's stored settings
/// fingerprint keeps its meaning. It is persisted, and compared as text
/// (<see cref="FixerStalenessCheck"/>), so round 8 storing the CONVERTED watts made
/// every older Aurora run read as stale with nothing changed ("RF power changed from
/// 20 watts to 100 watts"; Codex's power re-check of round 8). The power is stored as
/// every record stored it, the setting with the unit word, and converted only where
/// it is said, on the band of the frequency recorded beside it.
/// </summary>
public sealed class PowerFingerprintMeaningTests
{
    private const string Hf = "14.200 MHz";
    private const string Six = "50.125 MHz";

    private static FixerSettingProbeSet Probes(string model, int? rf, ulong? hz) =>
        TransmitSettingProbes.Build(new TransmitSettingReaders
        {
            RfPowerWatts = () => rf,
            TxFrequencyHz = () => hz,
            ModeName = () => "USB",
            PowerWordsAt = (at, mode) => PowerWordsScale.For(model, at, mode),
        });

    private static ulong HzOf(string mhz) => mhz == Six ? 50_125_000UL : 14_200_000UL;

    /// <summary>A record as every build before round 8 wrote it: the setting with the
    /// unit word, the frequency beside it, and no words of its own.</summary>
    private static FixerRunRecord PreRoundRecord(int setting, string frequency, string mode = "USB")
    {
        var record = new FixerRunRecord
        {
            RunId = "PRE-ROUND",
            StageSetId = "transmit",
            StageSetName = "Transmit",
            StartedUtc = EvidenceRecords.T0,
            LastRecordedUtc = EvidenceRecords.T0,
            Stages = { new RecordedStageInfo { Id = TransmitStageSet.SpokenTransmit, Number = 4, Title = "Spoken", Transmits = true } },
        };
        record.Results.Add(EvidenceRecords.Ran(TransmitStageSet.SpokenTransmit, 1,
            EvidenceRecords.Setting(TransmitSettingProbes.Frequency, "Frequency", frequency),
            // Every stage that stores a power stores the mode beside it; the words read it
            // (repair round 10: an Aurora in AM is said as a percent).
            EvidenceRecords.Setting(TransmitSettingProbes.Mode, "Mode", mode),
            EvidenceRecords.Setting(TransmitSettingProbes.RfPower, "RF power",
                                    setting == 1 ? "1 watt" : setting + " watts")));
        return record;
    }

    private static FixerStageStaleness Check(FixerRunRecord record, FixerSettingProbeSet probes) =>
        FixerStalenessCheck.Check(record, probes).Stages.Single(s => s.StageId == TransmitStageSet.SpokenTransmit);

    [Theory]
    [InlineData("AU-510", Hf)]
    [InlineData("AU-510", Six)]
    [InlineData("FLEX-8600", Hf)]
    [InlineData("FLEX-8600", Six)]
    public void A_pre_round_record_and_a_fresh_one_compare_equal_when_nothing_changed(string model, string frequency)
    {
        FixerSettingProbeSet probes = Probes(model, 20, HzOf(frequency));

        FixerStageStaleness stage = Check(PreRoundRecord(20, frequency), probes);
        Assert.Equal(FixerStageFreshness.Fresh, stage.State);
        Assert.Empty(stage.Changes);

        // And a fresh capture stores exactly what the pre-round record stored.
        RecordedSetting fresh = probes.CaptureFor(TransmitStageSet.SpokenTransmit)
            .Single(s => s.Key == TransmitSettingProbes.RfPower);
        Assert.Equal("20 watts", fresh.Value);
    }

    [Fact]
    public void A_fresh_record_keeps_the_words_beside_the_value_and_they_survive_the_file()
    {
        RecordedSetting six = Probes("AU-510", 20, 50_125_000UL).CaptureFor(TransmitStageSet.SpokenTransmit)
            .Single(s => s.Key == TransmitSettingProbes.RfPower);
        Assert.Equal("20 watts", six.Value);
        Assert.Equal("40 watts", six.Said);

        RecordedSetting hf = Probes("AU-510", 20, 14_200_000UL).CaptureFor(TransmitStageSet.SpokenTransmit)
            .Single(s => s.Key == TransmitSettingProbes.RfPower);
        Assert.Equal("100 watts", hf.Said);

        // Control: on a 100 W radio the words are the value, so nothing extra is stored.
        RecordedSetting standard = Probes("FLEX-8600", 20, 50_125_000UL).CaptureFor(TransmitStageSet.SpokenTransmit)
            .Single(s => s.Key == TransmitSettingProbes.RfPower);
        Assert.Equal("", standard.Said);

        FixerRunRecord record = PreRoundRecord(20, Six);
        record.Results.Add(EvidenceRecords.Ran(TransmitStageSet.SpokenTransmit, 2, six));
        FixerRunRecord back = FixerRunRecord.FromJson(record.ToJson())!;
        RecordedSetting read = back.Results.Last().Settings.Single(s => s.Key == TransmitSettingProbes.RfPower);
        Assert.Equal("20 watts", read.Value);
        Assert.Equal("40 watts", read.Said);
    }

    [Theory]
    [InlineData("AU-510", Six, "RF power changed from 40 watts to 60 watts.")]
    [InlineData("AU-510", Hf, "RF power changed from 100 watts to 150 watts.")]
    [InlineData("FLEX-8600", Six, "RF power changed from 20 watts to 30 watts.")]
    public void A_real_change_on_a_pre_round_record_is_said_in_the_watts_of_its_own_band(
        string model, string frequency, string expected)
    {
        FixerStageStaleness stage = Check(PreRoundRecord(20, frequency), Probes(model, 30, HzOf(frequency)));
        Assert.Equal(FixerStageFreshness.Stale, stage.State);
        Assert.Equal(expected, Assert.Single(stage.Changes));
    }

    [Fact]
    public void A_change_on_a_fresh_record_is_said_from_its_stored_words()
    {
        FixerRunRecord record = PreRoundRecord(20, Six);
        record.Results.Clear();
        record.Results.Add(EvidenceRecords.Ran(TransmitStageSet.SpokenTransmit, 1,
            Probes("AU-510", 20, 50_125_000UL).CaptureFor(TransmitStageSet.SpokenTransmit).ToArray()));
        FixerStageStaleness stage = Check(record, Probes("AU-510", 30, 50_125_000UL));
        Assert.Contains("RF power changed from 40 watts to 60 watts.", stage.Changes);
    }

    [Fact]
    public void A_setting_that_cannot_be_checked_now_is_said_as_it_was_on_its_band()
    {
        FixerStageStaleness stage = Check(PreRoundRecord(20, Six), Probes("AU-510", null, 50_125_000UL));
        Assert.Equal(FixerStageFreshness.CannotVerify, stage.State);
        Assert.Contains("RF power cannot be checked right now; it was 40 watts when this stage ran.", stage.CannotCompare);
    }

    /// <summary>
    /// Repair round 10, repair 3 (Codex's power re-check of round 9: Past Runs showed an
    /// older Aurora record's raw setting as watts, and this test pinned it). A record
    /// with no words of its own is said in the words of its own time: the model its own
    /// station lines name, and the frequency and mode stored beside the power.
    /// </summary>
    [Theory]
    [InlineData("AU-510", Six, "USB", "RF power: 40 watts.")]
    [InlineData("AU-510", Hf, "USB", "RF power: 100 watts.")]
    [InlineData("AU-510", Hf, "AM", "RF power: 20 percent.")]
    [InlineData("FLEX-8600", Six, "USB", "RF power: 20 watts.")]
    [InlineData("FLEX-8600", Hf, "AM", "RF power: 20 watts.")]
    public void Past_Runs_says_a_pre_round_record_in_the_words_of_its_own_radio_band_and_mode(
        string model, string frequency, string mode, string expected)
    {
        FixerRunRecord record = PreRoundRecord(20, frequency, mode);
        record.Station.Add("Model: " + model);
        List<string> bullets = Bullets(record);
        Assert.Contains(bullets, b => b.Contains(expected, StringComparison.Ordinal));
        Assert.Contains(expected, FixerRunExport.PlainText(record), StringComparison.Ordinal);
        Assert.Contains(expected, FixerRunExport.StandaloneHtml(record), StringComparison.Ordinal);
        if (model.StartsWith("AU-", StringComparison.Ordinal))
            Assert.DoesNotContain(bullets, b => b.Contains("RF power: 20 watts.", StringComparison.Ordinal));
    }

    /// <summary>The record's own radio, not the one connected now: the document is built
    /// from the record alone, and a record that names no model says the setting as a
    /// percent rather than presenting it as watts it may not have been.</summary>
    [Fact]
    public void A_pre_round_record_that_names_no_model_says_its_power_as_a_percent()
    {
        foreach (string? line in new[] { null, "Model: not reported", "Model: could not be read (gone)" })
        {
            FixerRunRecord record = PreRoundRecord(20, Hf);
            if (line != null) record.Station.Add(line);
            Assert.Contains(Bullets(record), b => b.Contains("RF power: 20 percent.", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void The_run_document_says_a_fresh_records_stored_words_and_a_pre_round_record_in_its_own()
    {
        FixerRunRecord record = PreRoundRecord(30, Six);
        record.Station.Add("Model: AU-510");
        record.Results.Add(EvidenceRecords.Ran(TransmitStageSet.SpokenTransmit, 2,
            Probes("AU-510", 20, 50_125_000UL).CaptureFor(TransmitStageSet.SpokenTransmit).ToArray()));
        List<string> bullets = Bullets(record);
        Assert.Contains(bullets, b => b.Contains("RF power: 40 watts.", StringComparison.Ordinal));   // stored words
        Assert.Contains(bullets, b => b.Contains("RF power: 60 watts.", StringComparison.Ordinal));   // worked out
    }

    /// <summary>
    /// Repair round 11, repair 1: a fresh capture says the power at the placement the
    /// host reports for the words (the transmit slice's, XIT applied), not at the dial it
    /// stores; where the host says there is no band, a percent; where the host gives no
    /// placement reader, the stored frequency's band as before. The placement is never
    /// stored, so records compare as they did, and a stored record is said from its own
    /// frequency.
    /// </summary>
    [Fact]
    public void A_fresh_capture_says_the_power_at_the_hosts_placement_for_the_words_and_never_stores_it()
    {
        FixerSettingProbeSet Placed(Func<ulong?>? placement) => TransmitSettingProbes.Build(new TransmitSettingReaders
        {
            RfPowerWatts = () => 20,
            TxFrequencyHz = () => 14_200_000UL,
            ModeName = () => "USB",
            TxPlacementHzForWords = placement,
            PowerWordsAt = (at, mode) => PowerWordsScale.For("AU-510", at, mode),
        });
        RecordedSetting Power(FixerSettingProbeSet probes) =>
            probes.CaptureFor(TransmitStageSet.SpokenTransmit).Single(s => s.Key == TransmitSettingProbes.RfPower);

        Assert.Equal("40 watts", Power(Placed(() => 50_125_000UL)).Said);    // the placement's band, not the dial's
        Assert.Equal("20 percent", Power(Placed(() => null)).Said);           // no band to say it on
        Assert.Equal("20 percent", Power(Placed(() => throw new InvalidOperationException())).Said);
        Assert.Equal("100 watts", Power(Placed(null)).Said);                  // no reader: the dial, as before

        IReadOnlyList<RecordedSetting> captured = Placed(() => 50_125_000UL).CaptureFor(TransmitStageSet.SpokenTransmit);
        Assert.DoesNotContain(captured, s => s.Key == TransmitSettingProbes.PlacementForWords);
        Assert.Equal(Hf, captured.Single(s => s.Key == TransmitSettingProbes.Frequency).Value);

        // A stored record holds no placement: it is said from its own stored frequency,
        // whatever the placement reads now.
        FixerStageStaleness stage = Check(PreRoundRecord(20, Hf), Placed(() => 50_125_000UL));
        Assert.Equal(FixerStageFreshness.Fresh, stage.State);
        Assert.Equal("100 watts", Placed(() => 50_125_000UL).SayStored(TransmitSettingProbes.RfPower, "20 watts",
            key => key == TransmitSettingProbes.Frequency ? Hf : key == TransmitSettingProbes.Mode ? "USB" : ""));
    }

    private static List<string> Bullets(FixerRunRecord record) =>
        FixerRunDocument.Before(record).Concat(FixerRunDocument.After(record))
            .SelectMany(s => s.Items).Select(i => i.Text).ToList();

    [Theory]
    [InlineData("20 watts", 20)]
    [InlineData("1 watt", 1)]
    [InlineData("0 watts", 0)]
    public void A_stored_power_is_read_back_only_in_the_form_the_probe_writes(string stored, int setting)
    {
        Assert.True(TransmitSettingProbes.TryReadSetting(stored, out int read));
        Assert.Equal(setting, read);
        foreach (string other in new[] { "", "100 W (setting 20)", "20", "20 percent", "1 watts", "x watts" })
            Assert.False(TransmitSettingProbes.TryReadSetting(other, out _), other);
        Assert.Equal(50_125_000UL, TransmitSettingProbes.ParseMHz(Six));
        Assert.Null(TransmitSettingProbes.ParseMHz(""));
    }
}
