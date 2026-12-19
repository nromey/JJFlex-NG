#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Radios.Tests.StationConnect;
using Xunit;
using static Radios.Tests.ListenbackRoundTwoTests;

namespace Radios.Tests;

/// <summary>
/// Repair round 8 of junk box batch 34 lane B, repair 2 (#1390, Codex's re-check):
/// the Transmit menu's receipt for turning Dummy Load mode on is said right after
/// the setter is asked, before the radio has taken any power change, and where the
/// radio allows no power changes the power stays up (the hold warns later). So the
/// receipt says only that the mode is on; what the power came to is the transmit
/// hold's own sentences. Repair round 9 (#1449): the receipt for turning it off,
/// likewise, says only that the mode is off.
/// </summary>
[Collection(RadioConfigStaticsCollection.Name)]
public sealed class DummyLoadReceiptTests : IDisposable
{
    private readonly RadioConfigStaticsScope _scope = new(nameof(DummyLoadReceiptTests));
    private readonly List<RadioCase> _cases = new();
    private readonly List<string> _said = new();

    public DummyLoadReceiptTests() => Lexicon.Load(Lexicon.Partitions);

    public void Dispose()
    {
        foreach (var c in _cases) c.Dispose();
        _scope.Dispose();
    }

    [Fact]
    public void The_receipt_says_the_mode_is_on_and_claims_nothing_about_the_power()
    {
        string receipt = Lexicon.Get("settings.dummy_load.on");
        Assert.StartsWith("Dummy load mode on", receipt, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotMatch(new Regex(@"(?i)\bpower\b|\bzero\b|\bwatts?\b|\d"), receipt);
    }

    /// <summary>
    /// Every caller of the key: one, the Transmit menu, on the branch where the mode
    /// came out on, right after the setter, with no power argument.
    /// </summary>
    [Fact]
    public void The_receipt_has_one_caller_the_Transmit_menu_right_after_the_setter()
    {
        var callers = new List<string>();
        foreach (string file in IntegrationPassTree.AuthoredSource)
        {
            if (IntegrationPassTree.IsTest(file)) continue;
            string text = IntegrationPassTree.Read(file);
            if (text.Contains("\"settings.dummy_load.on\"", StringComparison.Ordinal))
                callers.Add(IntegrationPassTree.Relative(file).Replace('\\', '/'));
        }
        Assert.Equal(new[] { "JJFlexWpf/NativeMenuBar.cs" }, callers);

        string menu = File.ReadAllText(IntegrationPassTree.At("JJFlexWpf/NativeMenuBar.cs"));
        int setter = menu.IndexOf("Rig.DummyLoadMode = !Rig.DummyLoadMode", StringComparison.Ordinal);   // inside the check's refusal question since the merge of Sprint 49 into main (#1444 repair round eight)
        // Split so the Lexicon key coverage scan does not read this line of code as a key.
        int said = menu.IndexOf("SpeakAfterMenuClose(Radios.Lexicon" + ".Get(\"settings.dummy_load.on\"));", StringComparison.Ordinal);
        Assert.True(setter > 0 && said > setter && said - setter < 700,   // 300 plus the check's refusal branch, which sits between since the merge of Sprint 49 (about 390 characters)
            "the receipt is no longer said right after the setter; re-read what it may claim");
    }

    /// <summary>
    /// The reachability control: the moment the receipt is said, the radio has not
    /// taken the zero. Asked on an 8600 at 100 W, the setter has only queued its
    /// writes when it returns. (Once written, FlexLib's own copy reads the new value
    /// before the radio answers, so the written state proves nothing either way.)
    /// With power changes disallowed nothing is written at all and the power stays
    /// at 100. "Power zero." was untrue at the moment it was said in both.
    /// </summary>
    [Fact]
    public void When_the_receipt_is_said_the_radio_has_not_taken_the_zero()
    {
        var c = Rig("FLEX-8600", "transmit rfpower=100 tunepower=10");
        c.F.Rig.DummyLoadMode = true;
        Assert.True(c.F.Rig.DummyLoadMode);
        Assert.Equal(100, c.F.Rig.XmitPower);           // the setter has returned: the receipt is said now
        Assert.Empty(PowerCommands(c));                 // nothing written yet
        Drain(c);
        Assert.Contains("transmit set rfpower=0", PowerCommands(c));

        var held = Rig("FLEX-8600", "transmit rfpower=100 tunepower=10 tx_rf_power_changes_allowed=0");
        held.F.Rig.DummyLoadMode = true;
        Drain(held);
        Assert.True(held.F.Rig.DummyLoadMode);
        Assert.Empty(PowerCommands(held));
        Assert.Equal(100, held.F.Rig.XmitPower);
    }

    // ------------------------------------------------------------ turning it off (repair round 9, #1449)

    /// <summary>
    /// The receipt for turning Dummy Load mode off says only that the mode is off.
    /// It said "Dummy load mode off. Power restored to {power}." with the power read
    /// before the put-back had run (Codex's words re-check of round 8).
    /// </summary>
    [Fact]
    public void The_off_receipt_says_the_mode_is_off_and_claims_nothing_about_the_power()
    {
        string receipt = Lexicon.Get("settings.dummy_load.off", ("power", "80 watts"));
        Assert.StartsWith("Dummy load mode off", receipt, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotMatch(new Regex(@"(?i)\bpower\b|\brestored\b|\bzero\b|\bwatts?\b|\d"), receipt);
    }

    /// <summary>Every caller of the off key: one, the Transmit menu, on the branch where
    /// the mode came out off, with no power argument.</summary>
    [Fact]
    public void The_off_receipt_has_one_caller_the_Transmit_menu_with_no_power_argument()
    {
        var callers = new List<string>();
        foreach (string file in IntegrationPassTree.AuthoredSource)
        {
            if (IntegrationPassTree.IsTest(file)) continue;
            if (IntegrationPassTree.Read(file).Contains("\"settings.dummy_load.off\"", StringComparison.Ordinal))
                callers.Add(IntegrationPassTree.Relative(file).Replace('\\', '/'));
        }
        Assert.Equal(new[] { "JJFlexWpf/NativeMenuBar.cs" }, callers);

        string menu = File.ReadAllText(IntegrationPassTree.At("JJFlexWpf/NativeMenuBar.cs"));
        int setter = menu.IndexOf("Rig.DummyLoadMode = !Rig.DummyLoadMode", StringComparison.Ordinal);   // inside the check's refusal question since the merge of Sprint 49 into main (#1444 repair round eight)
        // Split so the Lexicon key coverage scan does not read this line of code as a key.
        int said = menu.IndexOf("SpeakAfterMenuClose(Radios.Lexicon" + ".Get(\"settings.dummy_load.off\"));", StringComparison.Ordinal);
        Assert.True(setter > 0 && said > setter && said - setter < 1200,   // 800 plus the check's refusal branch (Sprint 49 merge)
            "the off receipt no longer follows the setter with no power argument; re-read what it may claim");
    }

    /// <summary>
    /// The reachability control: when the off receipt is said, the power the rig reads
    /// is still the one Dummy Load mode held (zero), not the one the radio goes back
    /// to. The put-back has only been queued when the setter returns; it reaches the
    /// radio once the command loop runs. So any power the receipt named there was the
    /// held one, as Codex measured ("0 watts" while the radio went back to 80).
    /// </summary>
    [Fact]
    public void When_the_off_receipt_is_said_the_put_back_has_not_reached_the_radio()
    {
        var c = Rig("FLEX-8600", "transmit rfpower=80 tunepower=10");
        c.F.Rig.DummyLoadMode = true;
        Drain(c);
        c.F.Vendor.Status("transmit rfpower=0 tunepower=0");    // the radio took the zero
        Drain(c);
        c.F.Vendor.Transport.Written.Clear();

        c.F.Rig.DummyLoadMode = false;
        Assert.False(c.F.Rig.DummyLoadMode);
        Assert.Equal(0, c.F.Rig.XmitPower);              // the setter has returned: the receipt is said now
        Assert.Empty(PowerCommands(c));                  // the put-back is not on the wire yet
        Drain(c);
        Assert.Contains("transmit set rfpower=80", PowerCommands(c));
    }

    // ------------------------------------------------------------ helpers (as DummyLoadCeilingTests)

    private RadioCase Rig(string model, string firstStatus)
    {
        var c = new RadioCase("dummy-load-receipt-" + Guid.NewGuid().ToString("N"));
        _cases.Add(c);
        Property(c.F.Vendor.Radio, "Model", model);
        var radio = c.F.Vendor.Radio;
        var binding = new ObservationBindingFor(radio).Binding;
        var handler = typeof(FlexBase).GetMethod("radioPropertyChangedHandler", BindingFlags.Instance | BindingFlags.NonPublic)!;
        radio.PropertyChanged += (s, e) => handler.Invoke(c.F.Rig, new object[] { s!, e, binding });
        c.F.Rig.Callouts.OperatorLicense = () => new LicenseConfig();
        c.F.Rig.TransmitHoldScheduleForTests = _ => { };
        c.F.Rig.TransmitHoldSaid += s => _said.Add(s);
        c.F.Vendor.Status(firstStatus);
        Drain(c);
        c.F.Vendor.Transport.Written.Clear();
        return c;
    }

    private static void Drain(RadioCase c)
    {
        while (c.F.Rig.q.Count > 0) if (c.F.Rig.q.Dequeue().Item is FlexBase.FunctionDel action) action();
    }

    private static List<string> PowerCommands(RadioCase c) => c.F.Vendor.Transport.Commands
        .Where(x => x.StartsWith("transmit set rfpower=", StringComparison.Ordinal)
                 || x.StartsWith("transmit set tunepower=", StringComparison.Ordinal)).ToList();
}
