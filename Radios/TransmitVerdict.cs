#nullable enable
namespace Radios
{
    /// <summary>
    /// Why the TX band lockout refused a transmission (#1310), or
    /// <see cref="None"/> when it did not.
    /// </summary>
    public enum LockoutReason
    {
        /// <summary>The lockout admits it, or is off.</summary>
        None,
        /// <summary>Some of the signal is outside every band division the licence class has.</summary>
        Frequency,
        /// <summary>The signal is inside the class's privileges, but the mode is not allowed there
        /// (97.305(c), 97.307(f)(9) and (10)).</summary>
        Mode,
        /// <summary>Transmit power is above the 200 W a Novice or Technician may use in the
        /// segment the signal is in (97.313(c)), and the power hold could not keep it there
        /// (<see cref="TransmitPowerBackstop"/>).</summary>
        PowerAboveClassLimit,
    }

    /// <summary>
    /// Why the 60 m rules ("Enforce transmit rules" on Settings, License) refused
    /// a transmission (#1161), or <see cref="None"/> when they did not. Judged only
    /// for a signal on the 60 m band (<see cref="SixtyMeterChannels.JudgeTransmission"/>).
    /// </summary>
    public enum SixtyMeterReason
    {
        /// <summary>Lawful, not on 60 m, or the rules are off.</summary>
        None,
        /// <summary>On a channel in a kept mode, but not on the exact dial for it: CW on the
        /// centre, USB and Digital USB 1.5 kHz below it (97.303(h)(3)).</summary>
        Dial,
        /// <summary>On a channel in a mode JJ Flexible does not allow there: it allows upper
        /// sideband, Digital USB, RTTY and CW, the designators 97.303(h)(3) names for the
        /// channels. Whether that list is exhaustive is not established, so this is the
        /// conservative reading (the orchestrator's decision, repair round 1 of junk box
        /// batch 31; night question J8), never a claim about the law.</summary>
        ChannelMode,
        /// <summary>A mode far wider than the 2.8 kHz 60 m allows (the FM modes, D-STAR),
        /// whatever its filter (97.307(f)(14)).</summary>
        TooWideMode,
        /// <summary>The radio's reported transmit filter makes the signal wider than 2.8 kHz,
        /// or carries part of it past the channel's or the segment's edge.</summary>
        Emission,
        /// <summary>A CW signal, judged as 150 Hz centred on its carrier (nothing measured),
        /// would reach past the channel's or the segment's edge (repair round 1).</summary>
        EmissionCwEstimated,
        /// <summary>The radio has not reported its transmit filter, so the app's default
        /// (100 to 2,900 Hz) was assumed, and at that width the signal would be too wide or
        /// past an edge (repair round 1; the assumption is night question J4's).</summary>
        EmissionFilterAssumed,
        /// <summary>On the 60 m band, but on no channel and outside the segment.</summary>
        Outside,
        /// <summary>Transmit power is above the radio's 60 m figure for where the signal is (a
        /// channel, the segment, or the lower of the two elsewhere on the band), and the power
        /// hold could not keep it there (<see cref="TransmitPowerBackstop"/>).</summary>
        PowerAboveCap,
        /// <summary>Transmit power is above the 200 W limit on 30 m (97.313(c)(1)), and the power
        /// hold could not keep it there. Under the same box as the 60 m rules (the orchestrator's
        /// reading of Q6).</summary>
        PowerAboveThirtyMeterLimit,
        /// <summary>Tune, on 60 m: wherever its carrier could sit (the dial, or anywhere in the
        /// transmitted signal), it would be outside every channel and the segment
        /// (<see cref="SixtyMeterChannels.TuneCarrierOutside"/>). The one 60 m rule Tune is
        /// asked (ruled by Noel 2026-12-17, night question J1).</summary>
        TuneCarrierOutside,
    }

    /// <summary>
    /// The one judgement of a transmission against the rules JJ Flexible adds on
    /// top of the radio's own (ruled by Noel 2026-11-19 for #1161: the check
    /// returns a reason, not yes or no, so one judge serves every rule and the
    /// refusal can say what was wrong and which setting refused it).
    /// </summary>
    /// <remarks>
    /// <para>The default value is <see cref="Allowed"/>: a judge that was never
    /// wired, or could not read the radio, admits, as the lockout always has.</para>
    /// <para>Each door speaks <see cref="RefusalSentence"/>. The approved
    /// <c>audio.ptt.blocked_by_license</c> is said for the lockout's frequency
    /// reason only, word for word; every other reason has its own sentence, which
    /// names the setting that refused it.</para>
    /// </remarks>
    public readonly record struct TransmitVerdict(LockoutReason Lockout, SixtyMeterReason SixtyMeter = SixtyMeterReason.None)
    {
        /// <summary>Nothing refused.</summary>
        public static TransmitVerdict Allowed => default;

        /// <summary>The lockout's frequency refusal: what a bare "no" from an older
        /// yes-or-no check means, so its approved sentence is kept.</summary>
        public static TransmitVerdict LockoutFrequency => new(LockoutReason.Frequency);

        /// <summary>True when nothing refused the transmission.</summary>
        public bool IsAllowed => Lockout == LockoutReason.None && SixtyMeter == SixtyMeterReason.None;

        /// <summary>For a power reason: the ceiling the power was above, which the sentence names.</summary>
        public PowerCeiling PowerCap { get; init; }

        /// <summary>For a power reason: the radio's power scale, so the sentence says watts.</summary>
        public PowerScale PowerScale { get; init; }

        /// <summary>A lockout power reason the rules' own lockout reason outranked when the
        /// two were merged (<see cref="TransmitPowerBackstop.Merge"/>): not part of the
        /// refusal (<see cref="IsAllowed"/> and <see cref="RefusalSentence"/> never read it),
        /// kept so a question can name every reason (<see cref="EveryReasonSentence"/>).</summary>
        public LockoutReason OutrankedPowerLockout { get; init; }

        /// <summary>A 60 m box power reason the rules' own 60 m reason outranked when the two
        /// were merged; as <see cref="OutrankedPowerLockout"/>.</summary>
        public SixtyMeterReason OutrankedPowerSixtyMeter { get; init; }

        /// <summary>
        /// Every reason this transmission would be refused for, for the Fix tool's
        /// "Run this check once?" question (ruled by Noel 2026-12-17, night question J4,
        /// "agreed": when more than one transmit rule would refuse, the question names
        /// every reason, the power reason with its watts). <see cref="RefusalSentence"/>
        /// first, then the sentence of a power reason it outranked. Null when nothing was
        /// refused. The doors still speak <see cref="RefusalSentence"/> alone: what must
        /// change first.
        /// </summary>
        public string? EveryReasonSentence()
        {
            string? first = RefusalSentence();
            if (OutrankedPowerLockout == LockoutReason.None && OutrankedPowerSixtyMeter == SixtyMeterReason.None)
                return first;
            string? power = new TransmitVerdict(OutrankedPowerLockout, OutrankedPowerSixtyMeter)
                { PowerCap = PowerCap, PowerScale = PowerScale }.RefusalSentence();
            if (string.IsNullOrEmpty(first)) return power;
            return string.IsNullOrEmpty(power) ? first : first + " " + power;
        }

        /// <summary>The limit in words, said as a limit (repair round 5, item 4): a zero
        /// limit is "zero", never "zero, so nothing goes out", because the refusal is
        /// said precisely when the power is above it.</summary>
        private string CapWatts() => TransmitHoldSentences.LimitWatts(PowerCap.Units, PowerScale.MaxWatts > 0 ? PowerScale : PowerScale.Standard);

        /// <summary>
        /// The sentence a door speaks for this refusal; null when nothing was
        /// refused. When both the lockout and the 60 m rules refused, both are
        /// named, because turning one off would not let the key through. Each key
        /// is a full literal (LexiconKeyCoverageTests).
        /// </summary>
        public string? RefusalSentence()
        {
            string? lockout = Lockout switch
            {
                LockoutReason.Frequency => Lexicon.Get("audio.ptt.blocked_by_license"),
                LockoutReason.Mode => Lexicon.Get("audio.ptt.blocked_by_license_mode"),
                LockoutReason.PowerAboveClassLimit => Lexicon.Get("audio.ptt.blocked_by_license_power", ("watts", CapWatts())),
                _ => null,
            };
            string? sixty = SixtyMeter switch
            {
                SixtyMeterReason.Dial => Lexicon.Get("audio.ptt.blocked_sixty_meter_dial"),
                SixtyMeterReason.ChannelMode => Lexicon.Get("audio.ptt.blocked_sixty_meter_channel_mode"),
                SixtyMeterReason.TooWideMode => Lexicon.Get("audio.ptt.blocked_sixty_meter_too_wide_mode"),
                SixtyMeterReason.Emission => Lexicon.Get("audio.ptt.blocked_sixty_meter_emission"),
                SixtyMeterReason.EmissionCwEstimated => Lexicon.Get("audio.ptt.blocked_sixty_meter_cw_edge"),
                SixtyMeterReason.EmissionFilterAssumed => Lexicon.Get("audio.ptt.blocked_sixty_meter_filter_assumed"),
                SixtyMeterReason.Outside => Lexicon.Get("audio.ptt.blocked_sixty_meter_outside"),
                SixtyMeterReason.PowerAboveCap => Lexicon.Get("audio.ptt.blocked_sixty_meter_power",
                    ("watts", CapWatts()), ("place", TransmitHoldSentences.PlaceWords(PowerCap))),
                SixtyMeterReason.PowerAboveThirtyMeterLimit => Lexicon.Get("audio.ptt.blocked_thirty_meter_power", ("watts", CapWatts())),
                SixtyMeterReason.TuneCarrierOutside => Lexicon.Get("audio.ptt.blocked_sixty_meter_tune_outside"),
                _ => null,
            };
            if (lockout != null && sixty != null)
                return Lexicon.Get("audio.ptt.blocked_by_both", ("lockout", lockout), ("sixty", sixty));
            return lockout ?? sixty;
        }
    }
}
