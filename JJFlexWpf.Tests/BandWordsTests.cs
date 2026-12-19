using System;
using System.IO;
using System.Linq;
using HamBands;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// #1312, items 1 and 2: the sub-band notice names the operator's own class,
/// not the division's first listed one, and every band in the corrected table
/// has a spoken name, so a notice never says "Entering m2190 band". The Band
/// Plans dialog's lists and result use the same words.
/// </summary>
/// <remarks>Pure decisions and the source only: no window is built, and every
/// test asserts it runs on an MTA thread, where WPF cannot build one.</remarks>
public sealed class BandWordsTests
{
    public BandWordsTests() => Lexicon.Load(Lexicon.Partitions);

    private static void AssertWindowless() => NoiseReductionPerChannelTests.AssertWindowless();

    private static string Label(Bands.Licenses cls, string modeKey) =>
        Lexicon.Get("settings.band.subband_label", ("license", FreqOutHandlers.FormatLicense(cls)), ("mode", Lexicon.Get(modeKey)));

    [Fact]
    public void A_Technician_at_3_525_hears_Technician_not_Novice()
    {
        AssertWindowless();
        Assert.Equal(Label(Bands.Licenses.technition, "settings.band.mode_cw"),
            FreqOutHandlers.SubBandLabel(3_530_000, Bands.BandNames.m80, Bands.Licenses.technition));
        Assert.Equal(Label(Bands.Licenses.novice, "settings.band.mode_cw"),
            FreqOutHandlers.SubBandLabel(3_530_000, Bands.BandNames.m80, Bands.Licenses.novice));
    }

    [Fact]
    public void An_Extra_at_7_200_hears_Extra_not_Advanced()
    {
        AssertWindowless();
        string extra = FreqOutHandlers.SubBandLabel(7_200_000, Bands.BandNames.m40, Bands.Licenses.extra)!;
        Assert.Equal(Label(Bands.Licenses.extra, "settings.band.mode_phone_cw"), extra);
        Assert.DoesNotContain(FreqOutHandlers.FormatLicense(Bands.Licenses.advanced), extra, StringComparison.Ordinal);
        Assert.Null(FreqOutHandlers.SubBandLabel(7_150_000, Bands.BandNames.m40, Bands.Licenses.general));
    }

    [Fact]
    public void Every_band_has_a_spoken_name_and_none_is_its_enum_name()
    {
        AssertWindowless();
        foreach (Bands.BandNames band in Enum.GetValues(typeof(Bands.BandNames)))
        {
            if (band == Bands.BandNames.NumBands) continue;
            string name = FreqOutHandlers.BandDisplayName(band);
            Assert.False(string.IsNullOrWhiteSpace(name), band + " has no spoken name");
            Assert.NotEqual(band.ToString(), name);
        }
        Assert.Equal(Lexicon.Get("settings.band.name_2200m"), FreqOutHandlers.BandDisplayName(Bands.BandNames.m2190));
        Assert.Equal(Lexicon.Get("settings.band.name_630m"), FreqOutHandlers.BandDisplayName(Bands.BandNames.m560));
    }

    [Fact]
    public void Class_names_are_never_the_enum_s_own()
    {
        AssertWindowless();
        Assert.Equal(Lexicon.Get("settings.band.license_technician"), FreqOutHandlers.FormatLicense(Bands.Licenses.technition));
        foreach (Bands.Modes m in Enum.GetValues(typeof(Bands.Modes)))
        {
            if (m == Bands.Modes.none) continue;
            Assert.False(string.IsNullOrEmpty(FreqOutHandlers.FormatMode(m)), m + " has no words");
        }
    }

    [Fact]
    public void Band_Plans_maps_a_list_position_to_a_listed_band_and_names_classes_and_modes_in_words()
    {
        AssertWindowless();
        string src = File.ReadAllText(Path.Combine(RepoRoot(), "JJFlexWpf", "NativeMenuBar.cs")).Replace("\r\n", "\n");
        int start = src.IndexOf("private void ShowBandPlansDialog()", StringComparison.Ordinal);
        int end = src.IndexOf("private void ShowFeatureAvailability()", start, StringComparison.Ordinal);
        Assert.True(start > 0 && end > start);
        string body = src.Substring(start, end - start);
        Assert.DoesNotContain("(Bands.BandNames)bandIdx", body, StringComparison.Ordinal);
        Assert.Contains("var band = listedBands[bandIdx];", body, StringComparison.Ordinal);
        Assert.Contains("Where(b => !b.Retired)", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Enum.GetNames(", body, StringComparison.Ordinal);
        Assert.Contains("LicenseConfig.ClassLabel(l)", body, StringComparison.Ordinal);
        Assert.Contains("d.License.Select(FreqOutHandlers.FormatLicense)", body, StringComparison.Ordinal);
        Assert.Contains("d.Mode.Select(FreqOutHandlers.FormatMode)", body, StringComparison.Ordinal);
    }

    // ---- repair round 1: the formatted result itself ----

    private static string Plan(Bands.BandItem band) =>
        (string)typeof(NativeMenuBar).GetMethod("FormatBandPlan",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.Invoke(null, new object[] { band })!;

    [Fact]
    public void Band_Plans_shows_fractional_kilohertz_exactly()
    {
        AssertWindowless();
        string lf = Plan(Bands.Query(Bands.BandNames.m2190)!);
        Assert.Contains("135.7 to 137.8 kilohertz", lf, StringComparison.Ordinal);
        string sixty = Plan(Bands.Query(Bands.BandNames.m60)!);
        Assert.Contains("5330.6 to 5333.4", sixty, StringComparison.Ordinal);
        Assert.Contains("5351.5 to 5366.5", sixty, StringComparison.Ordinal);
        Assert.Contains("5300 to 5500 kilohertz", sixty, StringComparison.Ordinal);   // whole kilohertz stay whole
        Assert.DoesNotContain("5330 to 5333", sixty, StringComparison.Ordinal);
    }

    [Fact]
    public void An_MCW_filtered_Band_Plans_result_says_MCW_and_never_CW()
    {
        AssertWindowless();
        string mcw = Lexicon.Get("settings.band.mode_mcw");
        Assert.NotEqual(Lexicon.Get("settings.band.mode_cw"), mcw);
        string result = Plan(Bands.Query(Bands.BandNames.m6, Bands.Modes.MCW)!);
        string division = result.Split('\n').Single(l => l.StartsWith("50100 to 54000", StringComparison.Ordinal)).TrimEnd('\r');
        Assert.EndsWith(", " + mcw, division, StringComparison.Ordinal);
        Assert.DoesNotContain(", " + Lexicon.Get("settings.band.mode_cw") + ",", division + ",", StringComparison.Ordinal);
        Assert.Equal(mcw, FreqOutHandlers.FormatMode(Bands.Modes.MCW));
    }

    [Theory]
    [InlineData(14_200_000UL, "20m")]
    [InlineData(475_000UL, "630m")]
    [InlineData(136_500UL, "2200m")]
    [InlineData(146_520_000UL, "2m")]
    [InlineData(223_500_000UL, "1.25m")]
    [InlineData(432_100_000UL, "70cm")]
    [InlineData(5_200_000UL, "5.200 MHz")]   // no band: plain megahertz, as before
    [InlineData(0UL, "")]
    public void A_noise_profile_is_stamped_with_the_band_table_s_own_label(ulong hz, string expected)
    {
        AssertWindowless();
        Assert.Equal(expected, NoiseProfileStore.BandLabelForFrequency(hz));
    }

    // ---- the words approved 2026-12-11, items 23 and 24 ----

    [Fact]
    public void The_band_above_275_gigahertz_is_entered_and_jumped_to_with_band_first()
    {
        AssertWindowless();
        string name = FreqOutHandlers.BandDisplayName(Bands.BandNames.mAbove275g);
        string entering = FreqOutHandlers.BandEnteringSentence(Bands.BandNames.mAbove275g);
        Assert.Equal(Lexicon.Get("settings.band.entering_band_first", ("band", name)), entering);
        Assert.DoesNotContain(name + " band", entering, StringComparison.Ordinal);

        string jump = FreqOutHandlers.BandJumpOutcome(name, "300000 megahertz", false, "US", 300_000_000_000, "CW",
            bandWordFirst: FreqOutHandlers.BandWordComesFirst(Bands.BandNames.mAbove275g)).Arrival;
        Assert.Equal(Lexicon.Get("settings.band.jump_band_first", ("band", name), ("freq", "300000 megahertz"), ("advisory", "")), jump);
        Assert.DoesNotContain(name + " band", jump, StringComparison.Ordinal);

        // Every other band keeps the ordinary templates.
        string twenty = FreqOutHandlers.BandDisplayName(Bands.BandNames.m20);
        Assert.Equal(Lexicon.Get("settings.band.entering", ("band", twenty)),
            FreqOutHandlers.BandEnteringSentence(Bands.BandNames.m20));
        Assert.False(FreqOutHandlers.BandWordComesFirst(Bands.BandNames.m20));
    }

    [Fact]
    public void The_band_entry_notice_and_the_band_jump_both_use_the_band_first_choice()
    {
        AssertWindowless();
        string src = File.ReadAllText(Path.Combine(RepoRoot(), "JJFlexWpf", "FreqOutHandlers.cs")).Replace("\r\n", "\n");
        Assert.Contains("Radios.ScreenReaderOutput.Speak(BandEnteringSentence(newBand.Value), VerbosityLevel.Terse);", src, StringComparison.Ordinal);
        Assert.Contains("BandWordComesFirst(targetBand));", src, StringComparison.Ordinal);
        // The old call's tail, which only the plain template ever carried.
        Assert.DoesNotContain("(\"band\", bandName)), VerbosityLevel.Terse", src, StringComparison.Ordinal);
    }

    [Fact]
    public void Band_Plans_results_say_Data_on_60_meters_as_the_picker_does()
    {
        AssertWindowless();
        Assert.Equal(Lexicon.Get("settings.band.mode_60m_data"), FreqOutHandlers.FormatMode(Bands.Modes.M60Data));
        Assert.NotEqual(Lexicon.Get("settings.band.mode_data"), FreqOutHandlers.FormatMode(Bands.Modes.M60Data));
        Assert.Equal(Lexicon.Get("settings.band.mode_data"), FreqOutHandlers.FormatMode(Bands.Modes.Data));
    }

    // ---- #1393: one phone choice in the Band Plans picker ----

    [Fact]
    public void The_picker_offers_one_phone_choice_named_Phone_including_SSB()
    {
        AssertWindowless();
        var choices = NativeMenuBar.BandPlanModeChoices;
        Assert.Equal(Bands.Modes.none, choices[0]);
        Assert.DoesNotContain(Bands.Modes.USB, choices);
        Assert.DoesNotContain(Bands.Modes.SSB, choices);
        Assert.Single(choices, m => m == Bands.Modes.PhoneCW);
        Assert.Equal(choices.Length, choices.Distinct().Count());
        // Every other filter is still offered.
        foreach (Bands.Modes m in Enum.GetValues(typeof(Bands.Modes)))
            if (m is not (Bands.Modes.USB or Bands.Modes.SSB)) Assert.Contains(m, choices);

        var words = choices.Select(NativeMenuBar.BandPlanModeWord).ToArray();
        Assert.Equal("Phone, including SSB", NativeMenuBar.BandPlanModeWord(Bands.Modes.PhoneCW));
        Assert.Equal(words.Length, words.Distinct(StringComparer.Ordinal).Count());
        Assert.DoesNotContain(Lexicon.Get("settings.band.mode_phone_cw"), words);
    }

    private static string? PlanOrNull(Bands.BandItem? band) => band == null ? null : Plan(band);

    [Fact]
    public void The_phone_choice_returns_what_each_of_the_three_old_choices_returned()
    {
        AssertWindowless();
        // The left-out filters are exact duplicates of the phone choice, on
        // every band and every class: that is why they can go.
        foreach (var item in Bands.TheBands.Where(b => !b.Retired))
        {
            string? phone = PlanOrNull(Bands.Query(item.Band, Bands.Modes.PhoneCW));
            Assert.Equal(phone, PlanOrNull(Bands.Query(item.Band, Bands.Modes.USB)));
            Assert.Equal(phone, PlanOrNull(Bands.Query(item.Band, Bands.Modes.SSB)));
            foreach (Bands.Licenses lic in Enum.GetValues(typeof(Bands.Licenses)))
            {
                if (lic == Bands.Licenses.none) continue;
                var p = Bands.Query(item.Band, lic, Bands.Modes.PhoneCW);
                var u = Bands.Query(item.Band, lic, Bands.Modes.USB);
                var s = Bands.Query(item.Band, lic, Bands.Modes.SSB);
                Assert.Equal(PlanOrNull(p), PlanOrNull(u));
                Assert.Equal(PlanOrNull(p), PlanOrNull(s));
            }
        }
        // And it is a phone filter, not "everything": 10 meters' CW-only
        // division is not a match, while the SSB division is.
        string ten = Plan(Bands.Query(Bands.BandNames.m10, Bands.Modes.PhoneCW)!);
        Assert.Contains("28300 to 28500", ten, StringComparison.Ordinal);
        Assert.DoesNotContain("28000 to 28300", ten, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("CW", Bands.Modes.CW)]
    [InlineData("cwl", Bands.Modes.CW)]
    [InlineData("USB", Bands.Modes.PhoneCW)]
    [InlineData("LSB", Bands.Modes.PhoneCW)]
    [InlineData("AM", Bands.Modes.PhoneCW)]
    [InlineData("DIGU", Bands.Modes.PhoneCW)]
    [InlineData("", Bands.Modes.PhoneCW)]
    public void The_preselected_choice_is_found_by_its_place_in_the_list_not_its_enum_number(string sliceMode, Bands.Modes expected)
    {
        AssertWindowless();
        int index = NativeMenuBar.BandPlanInitialModeIndex(sliceMode);
        Assert.True(index > 0);
        Assert.Equal(expected, NativeMenuBar.BandPlanModeChoices[index]);
    }

    [Fact]
    public void The_picker_maps_a_position_through_its_own_list()
    {
        AssertWindowless();
        string src = File.ReadAllText(Path.Combine(RepoRoot(), "JJFlexWpf", "NativeMenuBar.cs")).Replace("\r\n", "\n");
        int start = src.IndexOf("private void ShowBandPlansDialog()", StringComparison.Ordinal);
        int end = src.IndexOf("private static string FormatBandPlan(", start, StringComparison.Ordinal);
        Assert.True(start > 0 && end > start);
        string body = src.Substring(start, end - start);
        Assert.DoesNotContain("(Bands.Modes)modeIdx", body, StringComparison.Ordinal);
        Assert.Contains("return BandPlanResult(band, licenseIdx, modeIdx);", body, StringComparison.Ordinal);
        Assert.Contains("listedModes.Select(BandPlanModeWord)", body, StringComparison.Ordinal);
        Assert.Contains("initialMode = BandPlanInitialModeIndex(mode);", body, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_picker_position_after_the_phone_choice_queries_the_filter_it_names()
    {
        AssertWindowless();
        // Positions past the phone choice moved when USB left the list: the
        // position named Image must query Image, not the USB the enum has there.
        var choices = NativeMenuBar.BandPlanModeChoices;
        int image = Array.IndexOf(choices, Bands.Modes.Image);
        Assert.NotEqual((int)Bands.Modes.Image, image);   // positive control: the cast would be wrong here
        for (int i = 1; i < choices.Length; i++)
        {
            Assert.Equal(PlanOrNull(Bands.Query(Bands.BandNames.m10, choices[i])) ?? "No band plan entry found.",
                NativeMenuBar.BandPlanResult(Bands.BandNames.m10, 0, i));
            Assert.Equal(PlanOrNull(Bands.Query(Bands.BandNames.m10, Bands.Licenses.general, choices[i])) ?? "No band plan entry found.",
                NativeMenuBar.BandPlanResult(Bands.BandNames.m10, (int)Bands.Licenses.general, i));
        }
        Assert.NotEqual(NativeMenuBar.BandPlanResult(Bands.BandNames.m10, 0, Array.IndexOf(choices, Bands.Modes.PhoneCW)),
            NativeMenuBar.BandPlanResult(Bands.BandNames.m10, 0, image));
    }

    [Fact]
    public void The_SSB_only_division_says_SSB_voice_and_CW_in_the_result_and_the_notice()
    {
        AssertWindowless();
        Assert.Equal("SSB voice and CW", FreqOutHandlers.FormatMode(Bands.Modes.SSB));
        string ten = Plan(Bands.Query(Bands.BandNames.m10)!);
        Assert.Contains("28300 to 28500: " + FreqOutHandlers.FormatLicense(Bands.Licenses.novice) + ", "
            + FreqOutHandlers.FormatLicense(Bands.Licenses.technition) + " - SSB voice and CW", ten, StringComparison.Ordinal);
        Assert.Equal(Label(Bands.Licenses.technition, "settings.band.mode_ssb"),
            FreqOutHandlers.SubBandLabel(28_400_000, Bands.BandNames.m10, Bands.Licenses.technition));
        Assert.Contains("SSB voice and CW", Label(Bands.Licenses.technition, "settings.band.mode_ssb"), StringComparison.Ordinal);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "JJFlexRadio.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("repository root not found");
    }
}
