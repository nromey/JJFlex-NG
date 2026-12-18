#nullable enable
namespace Radios
{
    /// <summary>
    /// The key-down backstop of the transmit power caps (ruled by Noel 2026-12-15,
    /// Q1: hold the power down, and refuse at the key only as the backstop): a
    /// transmission whose transmit power is above the ceiling that applies where
    /// the transmit slice is, refused with a reason that names the setting.
    /// Pure, so a test walks it with no radio.
    /// </summary>
    /// <remarks>
    /// <para>The hold normally keeps power at the ceiling before any key, so this
    /// refuses only when the hold could not: the radio allows no power changes,
    /// the write-war guard gave up, or a key came before the hold's write landed.</para>
    /// <para><b>Never refuses</b>: on Dummy Load mode's own account (a ceiling of
    /// its own, which never refuses a key, ruled 19:36); before the radio has
    /// reported its transmit power on this connection (fail open, as every rule
    /// here does); and for tune power, which is held at the ceiling and never
    /// refused (Q3). The antenna tuner's cycle runs at tune power, so nothing here
    /// asks it.</para>
    /// <para><b>Dummy Load mode never hides another limit</b> (repair round 6, item
    /// 1): the caller passes <see cref="PowerCeiling.IndependentOfDummyLoad"/>, the
    /// 60 and 30 meter figures and the class limit judged as if Dummy Load mode
    /// were off, so a radio that will not lower under Dummy Load mode is refused
    /// above them exactly as it is with Dummy Load mode off. Until this round a
    /// Dummy Load flag admitted everything here.</para>
    /// <para>The 60 m caps and the 30 m limit are under "Enforce 60 meter transmit
    /// rules" (<see cref="SixtyMeterReason"/>); the Novice and Technician limit is
    /// under the TX band lockout (<see cref="LockoutReason"/>): the placement the
    /// orchestrator read from Q6, which <see cref="PowerCeiling.For"/> applies.</para>
    /// </remarks>
    public static class TransmitPowerBackstop
    {
        /// <summary>
        /// The power reasons for a transmission at <paramref name="rfUnits"/>
        /// under <paramref name="ceiling"/>, with the cap and scale the sentence
        /// names; <see cref="TransmitVerdict.Allowed"/> when power is under it or
        /// nothing may be judged.
        /// </summary>
        public static TransmitVerdict Judge(PowerCeiling ceiling, PowerScale scale,
            bool transmitPowerReported, int rfUnits)
        {
            // Dummy Load mode's own ceiling never refuses (ruled 19:36). Whether it
            // is on says nothing about any other limit: those arrive here as their
            // own reasons (repair round 6, item 1).
            if (ceiling.Reason == PowerCeilingReason.DummyLoad) return TransmitVerdict.Allowed;
            if (!transmitPowerReported) return TransmitVerdict.Allowed;
            if (!ceiling.IsExceededBy(rfUnits)) return TransmitVerdict.Allowed;
            var (lockout, sixty) = ceiling.Reason switch
            {
                PowerCeilingReason.SixtyMeterChannel or PowerCeilingReason.SixtyMeterSegment
                    or PowerCeilingReason.SixtyMeterOutside => (LockoutReason.None, SixtyMeterReason.PowerAboveCap),
                PowerCeilingReason.ThirtyMeter => (LockoutReason.None, SixtyMeterReason.PowerAboveThirtyMeterLimit),
                PowerCeilingReason.ClassSegment => (LockoutReason.PowerAboveClassLimit, SixtyMeterReason.None),
                _ => (LockoutReason.None, SixtyMeterReason.None),
            };
            if (lockout == LockoutReason.None && sixty == SixtyMeterReason.None) return TransmitVerdict.Allowed;
            return new TransmitVerdict(lockout, sixty) { PowerCap = ceiling, PowerScale = scale };
        }

        /// <summary>
        /// The rules' verdict with the power reasons added where each rule has
        /// none of its own: a frequency, mode or emission refusal outranks a power
        /// one under the same setting, because it is what must change first.
        /// </summary>
        /// <remarks>
        /// A power reason outranked is no longer dropped (repair round 10, ruled by Noel
        /// 2026-12-17, night question J4): it rides on the verdict as
        /// <see cref="TransmitVerdict.OutrankedPowerLockout"/> or
        /// <see cref="TransmitVerdict.OutrankedPowerSixtyMeter"/>, with its cap and scale,
        /// so the Fix tool's question can name it beside the reason that outranked it.
        /// What refuses, and what every door says, is unchanged.
        /// </remarks>
        public static TransmitVerdict Merge(TransmitVerdict rules, TransmitVerdict power)
        {
            if (power.IsAllowed) return rules;
            var lockout = rules.Lockout != LockoutReason.None ? rules.Lockout : power.Lockout;
            var sixty = rules.SixtyMeter != SixtyMeterReason.None ? rules.SixtyMeter : power.SixtyMeter;
            bool powerUsed = (lockout == power.Lockout && power.Lockout != LockoutReason.None)
                          || (sixty == power.SixtyMeter && power.SixtyMeter != SixtyMeterReason.None);
            var outrankedLockout = power.Lockout != LockoutReason.None && lockout != power.Lockout ? power.Lockout : LockoutReason.None;
            var outrankedSixty = power.SixtyMeter != SixtyMeterReason.None && sixty != power.SixtyMeter ? power.SixtyMeter : SixtyMeterReason.None;
            var merged = powerUsed ? new TransmitVerdict(lockout, sixty) : rules;
            if (!powerUsed && outrankedLockout == LockoutReason.None && outrankedSixty == SixtyMeterReason.None) return rules;
            return merged with
            {
                PowerCap = power.PowerCap,
                PowerScale = power.PowerScale,
                OutrankedPowerLockout = outrankedLockout,
                OutrankedPowerSixtyMeter = outrankedSixty,
            };
        }
    }
}
