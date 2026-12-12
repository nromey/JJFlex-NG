#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Flex.Smoothlake.FlexLib;
using Radios.Tests.StationConnect;
using Xunit;
using static Radios.Tests.ListenbackRoundTwoTests;

namespace Radios.Tests;

/// <summary>A case on 2 m FM whose radio answers without echoing, and
/// whose slice reports reach the production handler as they would.</summary>
internal sealed class RepeaterOffsetRadio : IDisposable
{
    internal const string Up600 = "fm_repeater_offset_freq=0.600000 repeater_offset_dir=UP";
    internal const string Simplex = "fm_repeater_offset_freq=0.000000 repeater_offset_dir=SIMPLEX";

    internal readonly RadioCase C = new();
    /// <summary>What "memory apply N" makes the radio report for the slice
    /// it lands on: the memory's direction and size.</summary>
    internal readonly Dictionary<int, string> Memories = new();
    internal int LandsOn = 1;
    /// <summary>A command the radio refuses (an error reply, no status).</summary>
    internal Func<string, bool>? Refuse;

    internal RepeaterOffsetRadio(double mhz = 147.9, string status = "")
    {
        VendorRadioFixture.SetFrequencyCache(C.Tx, mhz);
        C.F.Vendor.Status(("slice 1 mode=FM " + status).Trim());
        C.F.Vendor.Transport.CommandWritten = Answer;
        C.Tx.PropertyChanged += C.F.Rig.OnRepeaterOffsetReported;
        Drain();
        C.F.Vendor.Transport.Written.Clear();
    }

    private void Answer(string command)
    {
        if (Refuse?.Invoke(command) == true)
        {
            C.F.Vendor.Reply(C.F.Vendor.LastSequence, 0x50000016, "refused");
            return;
        }
        var m = System.Text.RegularExpressions.Regex.Match(command, @"^memory apply (\d+)$");
        if (m.Success && Memories.TryGetValue(int.Parse(m.Groups[1].Value), out string? fields))
        {
            // As the 8600 sent it (reading 1): a reset line, then the
            // memory's fields with the slice's tx_offset_freq as it stood.
            string old = "tx_offset_freq=" + Slice(LandsOn).TXOffsetFreq.ToString("F6", System.Globalization.CultureInfo.InvariantCulture);
            C.F.Vendor.Status($"slice {LandsOn} {Simplex} {old}");
            C.F.Vendor.Status($"slice {LandsOn} {fields} {old}");
        }
        C.F.Vendor.ReplyOk(C.F.Vendor.LastSequence);
    }

    internal Slice Slice(int index) => C.F.Vendor.Radio.SliceList.First(s => s.Index == index);

    internal void Drain()
    {
        while (C.F.Rig.q.Count > 0) C.F.Rig.RunQueuedItem(C.F.Rig.q.Dequeue());
    }

    internal Memory Memory(int index, string fields)
    {
        Memories[index] = fields;
        return new Memory(C.F.Vendor.Radio, index);
    }

    /// <summary>Recall through the memory keys' own route: the manager, the radio queue.</summary>
    internal List<string> RecallByKeys(Memory memory)
    {
        var manager = new WpfMemoryManager(C.F.Rig);
        manager.SortedMemories.Add(new WpfMemoryManager.MemoryElement(memory));
        manager.CurrentMemoryChannel = 0;
        int before = C.F.Vendor.Transport.Commands.Count;
        Assert.True(manager.SelectMemory());
        Drain();
        return C.F.Vendor.Transport.Commands.Skip(before).ToList();
    }

    internal List<string> OffsetsSent(int slice = 1) =>
        C.F.Vendor.Transport.Commands.Where(x => x.StartsWith($"slice set {slice} tx_offset_freq=")).ToList();

    public void Dispose() => C.Dispose();
}
