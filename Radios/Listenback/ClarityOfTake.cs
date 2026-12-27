using System;
using System.Globalization;
using System.Text.RegularExpressions;
using JJPortaudio;

namespace Radios.Listenback;

/// <summary>
/// What JJ Clarity was adding when a take was made, read from the take's own
/// header (#1539). Every off-air take records it in its <c>pc-chain</c> line
/// (Sprint 49 Track J, J9), written by <c>TxAudioConditioning.DescribePcChain</c>;
/// this is that line's one reader.
/// </summary>
/// <remarks>
/// A suggestion counts up from what the take was made WITH, because that is
/// what the take measured. Counting up from the settings in force now asks for
/// the same shortfall again every time a suggestion is kept and the same take
/// is measured a second time (the 2026-12-25 bench: 23.7 percent, then 47.4).
/// The header rounds to whole hertz and a tenth of a decibel or percent, which
/// is as fine as the suggestion says its figures.
/// </remarks>
public static class ClarityOfTake
{
    // "high band off" or "high band tune 1800 Hz, drive 15 dB, mix 35 percent, even harmonics".
    private const string BandText = @"(?:off|tune (?<{0}tune>[\d.]+) Hz, drive (?<{0}drive>[\d.]+) dB, mix (?<{0}mix>[\d.]+) percent, (?<{0}harmonics>\w+) harmonics)";

    private static readonly Regex Line = new(
        @"clarity=\[(?:(?<off>off)|high band " + BandText.Replace("{0}", "h") + "; low band " + BandText.Replace("{0}", "l") + @")(?:;[^\]]*)?\]",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>
    /// JJ Clarity as the take was made: each band that was on with the take's
    /// own figures, and each band that was adding nothing as
    /// <paramref name="now"/> stores it, read as off. Null when the header
    /// does not say (an older take, or a chain nobody had attached).
    /// </summary>
    public static ClaritySettings Read(string pcChain, ClaritySettings now)
    {
        var m = Line.Match(pcChain ?? "");
        if (!m.Success) return null;
        now ??= ClaritySettings.Default;
        bool off = m.Groups["off"].Success;
        return new ClaritySettings(Band(m, off, "h", now.High), Band(m, off, "l", now.Low));
    }

    private static ClarityBand Band(Match m, bool stageOff, string band, ClarityBand now)
    {
        if (stageOff || !m.Groups[band + "tune"].Success) return now.WithEnabled(false);
        float Figure(string name) => float.Parse(m.Groups[band + name].Value, CultureInfo.InvariantCulture);
        return new ClarityBand(true, Figure("tune"), Figure("drive"), Figure("mix"), TxClarityHarmonics.ToChoice(m.Groups[band + "harmonics"].Value));
    }
}
