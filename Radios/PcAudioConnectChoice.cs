using System.Collections.Generic;

namespace Radios
{
    /// <summary>
    /// What PC audio does when a radio connects, as one choice the operator can
    /// make (#694). The radio's file keeps it as three fields
    /// (<see cref="RadioConfig.PcAudioOnConnect"/>,
    /// <see cref="RadioConfig.PcAudioLastStateKnown"/> and
    /// <see cref="RadioConfig.PcAudioLastOn"/>), twelve stored combinations that
    /// connect reads as five behaviours. Each outcome here is one of those five.
    /// </summary>
    /// <remarks>
    /// <para><b>Why one choice and not the three fields.</b> Under Always on or
    /// Always off the remembered fields are history and connect ignores them, so
    /// an editor that set only the remembered choice could be ignored at connect
    /// (the batch 14 trap). Every outcome but <see cref="PcAudioConnectOutcome.NotChosenYet"/>
    /// sets the whole state connect reads, so what the operator chooses is what
    /// the next connect asks for.</para>
    /// <para>"As I leave it" is the operator's last DELIBERATE choice, which is
    /// what <see cref="RadioConfig.RecordPcAudioUserChoice"/> records even when a
    /// start fails; it is not whatever state the radio ended in.</para>
    /// </remarks>
    public enum PcAudioConnectOutcome
    {
        /// <summary>Remember the last choice, and none is remembered: remote comes
        /// on, local stays off. Shown only while it is the loaded state, and choosing
        /// it writes nothing.</summary>
        NotChosenYet,
        /// <summary>On at the next connect, then as the operator leaves it.</summary>
        OnThenAsLeft,
        /// <summary>Off at the next connect, then as the operator leaves it.</summary>
        OffThenAsLeft,
        /// <summary>On at every connect.</summary>
        AlwaysOn,
        /// <summary>Off at every connect.</summary>
        AlwaysOff,
    }

    /// <summary>
    /// The pure rules of <see cref="PcAudioConnectOutcome"/> (#694): no UI, no
    /// disk. Settings applies a choice inside <see cref="RadioConfig.Update(string, System.Action{RadioConfig})"/>'s
    /// locked callback, on the freshly read config, because the mode and the
    /// remembered fields go together and must not be copied one by one from an
    /// earlier read.
    /// </summary>
    public static class PcAudioConnectChoice
    {
        /// <summary>The outcome a stored config gives at connect.</summary>
        public static PcAudioConnectOutcome From(RadioConfig cfg) => cfg.PcAudioOnConnect switch
        {
            PcAudioOnConnectModes.AlwaysOn => PcAudioConnectOutcome.AlwaysOn,
            PcAudioOnConnectModes.AlwaysOff => PcAudioConnectOutcome.AlwaysOff,
            _ => !cfg.PcAudioLastStateKnown ? PcAudioConnectOutcome.NotChosenYet
                : cfg.PcAudioLastOn ? PcAudioConnectOutcome.OnThenAsLeft
                : PcAudioConnectOutcome.OffThenAsLeft,
        };

        /// <summary>
        /// Set <paramref name="cfg"/> to <paramref name="chosen"/>. The two "then as I
        /// leave it" choices set the mode, the known flag and the value; the two Always
        /// choices set the mode only and leave the remembered history alone;
        /// <see cref="PcAudioConnectOutcome.NotChosenYet"/> writes nothing.
        /// </summary>
        /// <returns>True when anything that is saved changed.</returns>
        /// <remarks>Setting the mode is a decision made in this build, so a mode text
        /// this build does not know is replaced, as <see cref="TolerantXmlEnum{TEnum}"/>
        /// promises; a choice not made writes nothing and keeps it.</remarks>
        public static bool ApplyTo(RadioConfig cfg, PcAudioConnectOutcome chosen)
        {
            string modeText = cfg.PcAudioOnConnectXml;
            bool known = cfg.PcAudioLastStateKnown, on = cfg.PcAudioLastOn;
            switch (chosen)
            {
                case PcAudioConnectOutcome.OnThenAsLeft:
                case PcAudioConnectOutcome.OffThenAsLeft:
                    cfg.PcAudioOnConnect = PcAudioOnConnectModes.RememberLast;
                    cfg.PcAudioLastStateKnown = true;
                    cfg.PcAudioLastOn = chosen == PcAudioConnectOutcome.OnThenAsLeft;
                    break;
                case PcAudioConnectOutcome.AlwaysOn:
                    cfg.PcAudioOnConnect = PcAudioOnConnectModes.AlwaysOn;
                    break;
                case PcAudioConnectOutcome.AlwaysOff:
                    cfg.PcAudioOnConnect = PcAudioOnConnectModes.AlwaysOff;
                    break;
                default:
                    return false;
            }
            return modeText != cfg.PcAudioOnConnectXml || known != cfg.PcAudioLastStateKnown || on != cfg.PcAudioLastOn;
        }

        /// <summary>The choices offered for a radio loaded as <paramref name="loaded"/>:
        /// the four the operator can make, and <see cref="PcAudioConnectOutcome.NotChosenYet"/>
        /// last, only while it is the loaded state.</summary>
        public static IReadOnlyList<PcAudioConnectOutcome> Offered(PcAudioConnectOutcome loaded)
        {
            var list = new List<PcAudioConnectOutcome>
            {
                PcAudioConnectOutcome.OnThenAsLeft, PcAudioConnectOutcome.OffThenAsLeft,
                PcAudioConnectOutcome.AlwaysOn, PcAudioConnectOutcome.AlwaysOff,
            };
            if (loaded == PcAudioConnectOutcome.NotChosenYet) list.Add(PcAudioConnectOutcome.NotChosenYet);
            return list;
        }

        /// <summary>What connect asks for under <paramref name="outcome"/>, as
        /// <see cref="RadioConfig.DesiredPcAudioOnConnect"/> says it: null for no
        /// opinion (remote comes on, local stays off).</summary>
        public static bool? AtConnect(PcAudioConnectOutcome outcome) => outcome switch
        {
            PcAudioConnectOutcome.OnThenAsLeft or PcAudioConnectOutcome.AlwaysOn => true,
            PcAudioConnectOutcome.OffThenAsLeft or PcAudioConnectOutcome.AlwaysOff => false,
            _ => null,
        };

        /// <summary>The on-connect mode an outcome stores, for the Audio tab's
        /// three-item combo: both "then as I leave it" outcomes are Remember last.</summary>
        public static PcAudioOnConnectModes ModeOf(PcAudioConnectOutcome outcome) => outcome switch
        {
            PcAudioConnectOutcome.AlwaysOn => PcAudioOnConnectModes.AlwaysOn,
            PcAudioConnectOutcome.AlwaysOff => PcAudioOnConnectModes.AlwaysOff,
            _ => PcAudioOnConnectModes.RememberLast,
        };
    }
}
