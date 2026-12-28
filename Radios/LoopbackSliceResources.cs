using System;
using System.Collections.Generic;
using System.Linq;
using Flex.Smoothlake.FlexLib;

namespace Radios;

/// <summary>The resources added by one loopback arrangement, never VFO positions (#781).</summary>
internal sealed class LoopbackSliceResources
{
    private readonly HashSet<Slice> _beforeSlices;
    private readonly HashSet<Panadapter> _beforePans;
    internal Slice Slice { get; private set; }
    internal Panadapter Pan { get; private set; }
    internal string SavedRxAnt { get; private set; }
    internal string EarsRxAnt { get; private set; }
    internal int? ArrangedPanGain { get; set; }

    // The check sends a slice command. Some radios only acknowledge it,
    // leaving the old slice cache alone. In that case sending the saved
    // value cannot overwrite a different reported slice choice. The
    // operator's gain control changes the pan, so check that as well.
    internal bool GainStillOurs()
    {
        int gain = Slice.RFGain;
        return Pan.RFGain == ArrangedPanGain && (gain == EarsRFGain || gain == SavedRFGain);
    }
    internal int SavedRFGain { get; private set; }
    internal bool SavedMute { get; private set; }
    /// <summary>The RF gain sent to the ears slice; the restore's expected value.</summary>
    internal int EarsRFGain { get; set; } = 32;
    internal double SavedFrequency { get; private set; }
    internal string SavedMode { get; private set; }
    internal double SavedPanCenter { get; private set; }

    /// <summary>
    /// The listening slice's own receive antenna, as it stood before
    /// <see cref="Configure(IEnumerable{Slice}, IEnumerable{Panadapter}, Slice, string, double)"/>,
    /// put back before the slice is removed (#1529): the radio remembers what a
    /// slice last had and hands it to the next one, so a removal alone left the
    /// operator's next slice on the transverter port. One record for both
    /// endings, the off-air take's and the Loopback Check's.
    /// </summary>
    internal Listenback.SavedRadioSetting AntennaPutBack() => new("ears-antenna", SavedRxAnt,
        $"slice set {Slice.Index} rxant={SavedRxAnt}", $"slice {Slice.Index}",
        "rxant", "slice", (uint)Slice.Index, RequestedValue: EarsRxAnt);

    /// <summary>The listening slice's own RF gain, put back with <see cref="AntennaPutBack"/>.</summary>
    internal Listenback.SavedRadioSetting RFGainPutBack()
    {
        string gain = SavedRFGain.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return new("ears-rf-gain", gain, $"slice set {Slice.Index} rfgain={gain}", $"slice {Slice.Index}",
            "rfgain", "slice", (uint)Slice.Index,
            RequestedValue: EarsRFGain.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }
    private uint? _replyPan;
    private bool _requireReply;
    internal void ExpectCreationReply() => _requireReply = true;

    internal void CreatedPanReply(uint code, string text)
    {
        string id = text?.Split(',')[0].Trim();
        if (code == 0 && id != null && uint.TryParse(id.Replace("0x", "", StringComparison.OrdinalIgnoreCase),
            System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out uint pan))
            _replyPan = pan;
    }

    internal LoopbackSliceResources(IEnumerable<Slice> slices, IEnumerable<Panadapter> pans)
    {
        _beforeSlices = new(slices);
        _beforePans = new(pans);
    }

    internal bool Capture(IEnumerable<Slice> slices, IEnumerable<Panadapter> pans)
    {
        if (Slice != null) return IsPresent(slices, pans);
        if (_requireReply && _replyPan == null) return false;
        if (_replyPan is { } id)
        {
            Pan ??= pans.SingleOrDefault(p => p.StreamID == id && !_beforePans.Contains(p));
            var matches = slices.Where(s => !_beforeSlices.Contains(s) && Pan != null && ReferenceEquals(s.Panadapter, Pan)).ToArray();
            if (matches.Length != 1) return false;
            Slice = matches[0];
            return true;
        }
        var added = slices.Where(s => !_beforeSlices.Contains(s)).ToArray();
        // Refuse an ambiguous or incomplete creation rather than configuring
        // an operator slice. Both resources must be new objects in this roster.
        if (added.Length != 1 || added[0].Panadapter == null ||
            _beforePans.Contains(added[0].Panadapter) || !pans.Contains(added[0].Panadapter)) return false;
        Slice = added[0];
        Pan = Slice.Panadapter;
        return true;
    }

    internal bool IsPresent(IEnumerable<Slice> slices, IEnumerable<Panadapter> pans) =>
        Slice != null && slices.Contains(Slice) && pans.Contains(Pan) && ReferenceEquals(Slice.Panadapter, Pan);

    internal bool Configure(IEnumerable<Slice> slices, IEnumerable<Panadapter> pans, Slice transmit, string antenna)
        => Configure(slices, pans, transmit, antenna, transmit?.Freq ?? 0.0);

    /// <summary>
    /// As above, with the frequency the ears go to given by the caller: the
    /// transmit slice's ONE value, a tune still on its way included (#642,
    /// repair round 6). FlexLib's own number for the transmit slice is only
    /// what the radio last reported, so after a band change is sent it still
    /// names the old band.
    /// </summary>
    internal bool Configure(IEnumerable<Slice> slices, IEnumerable<Panadapter> pans, Slice transmit, string antenna,
        double transmitMhz)
    {
        if (!IsPresent(slices, pans) || transmit == null || ReferenceEquals(Slice, transmit)) return false;
        SavedRxAnt = Slice.RXAnt;
        SavedRFGain = Slice.RFGain;
        SavedMute = Slice.Mute;
        SavedFrequency = Slice.Freq;
        SavedMode = Slice.DemodMode;
        SavedPanCenter = Pan.CenterFreq;
        double before = Slice.Freq;
        // A typed tune of ours is evidence of where the slice may be (#1444,
        // repair round eleven); FlexLib's setter sends only when its cache moves.
        // Bound to the attempt it is written on (repair round fourteen): a pin of
        // identity only holds the write to the connection read here, so the
        // evidence is never recorded on a connection the bytes did not go to,
        // and a tune refused before any byte went records nothing.
        var connection = Slice.Radio?.CurrentCommandConnection;
        CommandLineOutcome outcome;
        using (var watch = CommandCommunicationBase.WatchFirstLine())   // its own (repair round fifteen)
        using (connection != null ? CommandWritePin.Pin(connection) : null)
        {
            Slice.Freq = transmitMhz;
            outcome = watch.Outcome(out _);
        }
        if (Slice.Freq != before && outcome != CommandLineOutcome.NotWritten)
            SliceTuneEvidence.TypedWritten(connection, Slice.Index, Slice.Freq, "the Loopback ears' tune");
        Slice.DemodMode = transmit.DemodMode;
        EarsRxAnt = antenna;
        Slice.RXAnt = antenna;
        return true;
    }

    internal bool Release(IEnumerable<Slice> slices, IEnumerable<Panadapter> pans, Slice active, Slice transmit)
    {
        // Object membership protects a resource whose numeric ID was reused.
        var roster = slices.ToArray();
        bool hasSlice = Slice != null && roster.Contains(Slice);
        bool hasPan = Pan != null && pans.Contains(Pan);
        if (hasSlice && (!ReferenceEquals(Slice.Panadapter, Pan) || ReferenceEquals(Slice, active) || ReferenceEquals(Slice, transmit))) return false;
        // A surviving pan can outlive our slice; never close it if another
        // slice has since adopted it.
        if (hasPan && roster.Any(s => !ReferenceEquals(s, Slice) && ReferenceEquals(s.Panadapter, Pan))) return false;
        // Refused while an Audio Check's route is on it (#1444, repair round
        // eight): then neither it nor its panadapter is closed.
        if (hasSlice && !FlexBase.CloseSliceNoticed(Slice, "the Loopback check's own slice released")) return false;
        if (hasPan) Pan.Close();
        return true;
    }
}
