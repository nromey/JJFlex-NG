using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Flex.Smoothlake.FlexLib;
using Radios.StationConnect;
using Radios.Tests.StationConnect;
using Xunit;
using static Radios.Tests.ListenbackRoundTwoTests;

namespace Radios.Tests;

/// <summary>
/// Every power notice is classified in the shape actually sent (#1444, repair
/// round four). Until this the transverter drive setter's notice read
/// <c>xvtr set N max_power</c>, with no <c>=</c>, which classifies as no power
/// route at all, so an operator's drive change after a check's admission broke
/// nothing. Each real setter and raw path is driven through the vendor
/// transport here, and the classification of every notice it gave is held to
/// the classification of the command it really wrote.
/// </summary>
[Collection(RadioConfigStaticsCollection.Name)]
public sealed class CheckPowerNoticeShapeTests : IDisposable
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    private readonly RadioConfigStaticsScope _scope = new(nameof(CheckPowerNoticeShapeTests));
    private readonly RigOnVendorRadio F = new("notice-shape-" + Guid.NewGuid().ToString("N"));
    private readonly List<(string Command, CheckPowerClaim.PowerRoute.Change? Change)> _notices = new();
    private readonly Action<Radio, string, CheckPowerClaim.PowerRoute.Change?> _seen;

    public CheckPowerNoticeShapeTests()
    {
        F.Rig.q.MainLoop = true;
        _seen = (radio, command, change) =>
        {
            if (!ReferenceEquals(radio, F.Vendor.Radio)) return;
            lock (_notices) _notices.Add((command, change));
        };
        CheckPowerClaim.NoticeSeen += _seen;
        foreach (var list in new[] { "_profileGlobalList", "_profileTXList", "_profileMICList" })
            typeof(Radio).GetField(list, Any)!.SetValue(F.Vendor.Radio,
                new ObservableCollection<string> { "Contest", "Rag*chew", "Desk mic" });
    }

    public void Dispose()
    {
        CheckPowerClaim.NoticeSeen -= _seen;
        F.Dispose();
        _scope.Dispose();
    }

    private void Drain()
    {
        while (F.Rig.q.Count > 0) F.Rig.RunQueuedItem(F.Rig.q.Dequeue());
    }

    /// <summary>
    /// Run <paramref name="act"/> and hold every power command it wrote to a
    /// notice given before it, classified the same, and every notice to a
    /// power command written.
    /// </summary>
    private void HoldsTheShape(Action act, bool sameText = true)
    {
        F.Vendor.Transport.Written.Clear();
        lock (_notices) _notices.Clear();
        act();
        Drain();
        var written = F.Vendor.Transport.Commands
            .Select(c => (Command: c, Change: CheckPowerClaim.PowerRoute.Classify(c)))
            .Where(w => w.Change != null).ToList();
        List<(string Command, CheckPowerClaim.PowerRoute.Change? Change)> notices;
        lock (_notices) notices = _notices.ToList();
        Assert.True(written.Count > 0, "positive control: the path wrote a power command; written: "
            + string.Join(" / ", F.Vendor.Transport.Commands));
        Assert.True(written.Count == notices.Count, "one notice per power command written; notices: "
            + string.Join(" / ", notices.Select(n => n.Command)) + "; written: " + string.Join(" / ", written.Select(w => w.Command)));
        for (int i = 0; i < written.Count; i++)
        {
            Assert.True(notices[i].Change != null, "the notice '" + notices[i].Command + "' was classified as no power route, but '"
                + written[i].Command + "' was written");
            Assert.Equal(written[i].Change, notices[i].Change);
            if (sameText) Assert.Equal(written[i].Command, notices[i].Command);
        }
    }

    [Fact]
    public void The_transverter_drive_setter_notices_a_drive_change()
    {
        var x = new Xvtr(F.Vendor.Radio);
        typeof(Xvtr).GetField("_index", Any)!.SetValue(x, 0);
        var mine = (List<Xvtr>)typeof(FlexBase).GetField("myXvtrs", Any)!.GetValue(F.Rig)!;
        lock (mine) mine.Add(x);
        // The digits are FlexLib's after its clamp; the route is the same.
        HoldsTheShape(() => F.Rig.XvtrDrivePowerCentiDbm = 500, sameText: false);
        Assert.Contains(F.Vendor.Transport.Commands, c => c.StartsWith("xvtr set 0 max_power=", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(Radios.ProfileTypes.global, "Contest")]
    [InlineData(Radios.ProfileTypes.tx, "Rag*chew")]
    [InlineData(Radios.ProfileTypes.mic, "Desk mic")]
    public void A_profile_selected_by_the_operator_notices_the_load_it_sends(Radios.ProfileTypes type, string name)
    {
        // Global Select now waits for the queue's list check. Run it
        // inline, as before the main loop, so this fixture can observe
        // both the notice and the write before Select returns.
        if (type == Radios.ProfileTypes.global) F.Rig.q.MainLoop = false;
        HoldsTheShape(() => Assert.Equal(GuardedOutcome.Done,
            F.Rig.SelectProfileGuarded(new Profile_t(name, type, false))));
    }

    [Fact]
    public void A_microphone_profile_selected_if_present_notices_the_load_it_sends()
    {
        HoldsTheShape(() => Assert.Equal(GuardedOutcome.Done, F.Rig.SelectMicProfileIfPresent("Desk mic")));
    }

    [Theory]
    [InlineData(Radios.ProfileTypes.global, "Contest")]
    [InlineData(Radios.ProfileTypes.tx, "Rag*chew")]
    [InlineData(Radios.ProfileTypes.mic, "Desk mic")]
    public void A_profile_put_back_by_stewardship_notices_the_load_it_sends(Radios.ProfileTypes type, string name)
    {
        var apply = typeof(FlexBase).GetMethod("ApplyProfileSelection", Any);
        Assert.True(apply != null, "production member FlexBase.ApplyProfileSelection is missing");
        HoldsTheShape(() => apply!.Invoke(F.Rig, new object[] { F.Vendor.Radio, type, name, false }));
    }

    [Fact]
    public void The_transmit_antenna_setter_notices_the_route_it_sends()
    {
        // #1444, repair round five: FlexLib's Slice.TXAnt setter caches and
        // sends with no reply; the app's setter gives the route notice first.
        var s = TransmitSlice();
        HoldsTheShape(() => F.Rig.TXAntennaName = "XVT-A");
        Assert.Contains("slice set " + s.Index + " txant=XVT-A", F.Vendor.Transport.Commands);
    }

    [Fact]
    public void The_active_slices_transmit_antenna_setter_notices_the_route_it_sends()
    {
        var s = TransmitSlice();
        HoldsTheShape(() => F.Rig.TXAntenna = "XVT-B");
        Assert.Contains("slice set " + s.Index + " txant=XVT-B", F.Vendor.Transport.Commands);
    }

    /// <summary>An owned, active transmit slice on ANT1 with the transverter ports listed.</summary>
    private Slice TransmitSlice()
    {
        var s = F.AddOwnSlice(1, 14.2, "USB");
        typeof(Slice).GetField("_tx_ant_list", Any)!.SetValue(s, new[] { "ANT1", "XVT-A", "XVT-B" });
        typeof(Slice).GetField("_txant", Any)!.SetValue(s, "ANT1");
        typeof(Slice).GetField("_active", Any)!.SetValue(s, true);
        typeof(Slice).GetField("_isTransmitSlice", Any)!.SetValue(s, true);
        F.Vendor.Radio.SliceList.Add(s);
        typeof(FlexBase).GetField("_RXVFO", Any)!.SetValue(F.Rig, 0);
        typeof(FlexBase).GetField("_TXVFO", Any)!.SetValue(F.Rig, 0);
        return s;
    }

    // ── The transmit designation and a slice's removal (repair round six) ──

    /// <summary>Two owned slices on ANT1: the transmit slice at position 0 and another at position 1.</summary>
    private (Slice Tx, Slice Other) TwoSlices()
    {
        var tx = TransmitSlice();
        var other = F.AddOwnSlice(2, 7.1, "LSB");
        typeof(Slice).GetField("_tx_ant_list", Any)!.SetValue(other, new[] { "ANT1", "XVT-A", "XVT-B" });
        typeof(Slice).GetField("_txant", Any)!.SetValue(other, "ANT1");
        F.Vendor.Radio.SliceList.Add(other);
        return (tx, other);
    }

    [Fact]
    public void The_app_transmit_slice_setter_notices_the_designation_it_sends()
    {
        var (_, other) = TwoSlices();
        int position = F.Rig.MyNumSlices - 1;
        HoldsTheShape(() => F.Rig.TXVFO = position);
        Assert.Contains("slice set " + other.Index + " tx=1", F.Vendor.Transport.Commands);
    }

    [Fact]
    public void Clearing_the_transmit_slice_notices_the_designation_it_sends()
    {
        var (tx, _) = TwoSlices();
        HoldsTheShape(() => F.Rig.ClearTransmitSlice());
        Assert.Contains("slice set " + tx.Index + " tx=0", F.Vendor.Transport.Commands);
    }

    [Fact]
    public void Removing_a_slice_notices_the_removal_it_sends()
    {
        var (_, other) = TwoSlices();
        var pan = (Panadapter)Activator.CreateInstance(typeof(Panadapter), BindingFlags.Instance | BindingFlags.NonPublic,
            null, new object[] { F.Vendor.Radio }, null)!;
        typeof(Panadapter).GetProperty("StreamID")!.GetSetMethod(true)!.Invoke(pan, new object[] { 0x40000002u });
        typeof(Slice).GetProperty("Panadapter")!.GetSetMethod(true)!.Invoke(other, new object[] { pan });
        HoldsTheShape(() =>
        {
            Assert.True(F.Rig.RemoveSlice(other));
            typeof(FlexBase).GetField("mySliceRemoved", Any)!.SetValue(F.Rig, true);
        });
        Assert.Contains("slice remove " + other.Index, F.Vendor.Transport.Commands);
    }

    /// <summary>
    /// The one designation path and the one close path (repair round six):
    /// every assignment of FlexLib's <c>IsTransmitSlice</c> in the app is the
    /// one inside <see cref="FlexBase.DesignateTransmitSlice"/>, and every
    /// slice close is the one inside <see cref="FlexBase.CloseSliceNoticed"/>,
    /// so a new path cannot move the designation or end a slice unnoticed.
    /// </summary>
    [Fact]
    public void Every_transmit_designation_and_slice_close_in_the_app_goes_through_its_noticed_path()
    {
        string root = RepoRoot();
        var assignments = new List<string>();
        var closes = new List<string>();
        var files = Directory.EnumerateFiles(Path.Combine(root, "Radios"), "*.cs", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(Path.Combine(root, "JJFlexWpf"), "*.cs", SearchOption.AllDirectories))
            .Concat(Directory.EnumerateFiles(root, "*.vb", SearchOption.TopDirectoryOnly));
        foreach (var path in files)
        {
            if (path.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)
                || path.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)) continue;
            string text = File.ReadAllText(path);
            string file = Path.GetRelativePath(root, path).Replace('\\', '/');
            foreach (Match m in Regex.Matches(text, @"\.IsTransmitSlice\s*=(?!=)")) assignments.Add(file);
            // A Slice's close: the variable names the app gives slices.
            foreach (Match m in Regex.Matches(text, @"\b(?:slc|slice|Slice|tx|s|created)\.Close\s*\(\s*\)")) closes.Add(file + " " + m.Value);
        }
        Assert.Equal(new[] { "Radios/FlexBase.CheckPowerClaim.cs" }, assignments);
        Assert.Equal(new[] { "Radios/FlexBase.CheckPowerClaim.cs slice.Close()" }, closes);
    }

    [Theory]
    [InlineData("slice set 1 txant=XVT-A")]
    [InlineData("slice set 2 tx=1")]
    [InlineData("transmit set rfpower=7")]
    [InlineData("transmit set tunepower=3")]
    [InlineData("transmit set max_power_level=40")]
    [InlineData("xvtr set 0 max_power=1.00")]
    [InlineData("profile tx load \"Contest\"")]
    [InlineData("transmit bandset 3 rfpower=20")]
    public void A_raw_command_with_its_reply_notices_the_very_string_it_sends(string command)
    {
        var send = typeof(FlexBase).GetMethod("SendRadioCommandWithReply", Any);
        Assert.True(send != null, "production member FlexBase.SendRadioCommandWithReply is missing");
        HoldsTheShape(() => Assert.Null(send!.Invoke(null, new object[] { F.Vendor.Radio, command, (Action<CommandReply>)(_ => { }) })));
    }

    [Theory]
    [InlineData("transmit set rfpower=20")]
    [InlineData("transmit set tunepower=10")]
    public void A_takes_raw_restore_notices_the_very_string_it_sends(string command)
    {
        // The take's restore sends through this one helper (pinned below).
        HoldsTheShape(() => FlexBase.SendReplyCommandNoticed(F.Vendor.Radio, (_, _, _) => { }, command,
            "a take's raw restore", whateverItWrites: true));
    }

    /// <summary>
    /// Every place a power notice is given, by file, so a new one cannot be
    /// added without being driven above: <c>CommandGoingOut</c> only inside the
    /// claim's own file, and each typed route at the call sites driven here.
    /// </summary>
    [Fact]
    public void Every_power_notice_call_site_is_one_this_class_drives()
    {
        string root = RepoRoot();
        var sites = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var path in Directory.EnumerateFiles(Path.Combine(root, "Radios"), "*.cs", SearchOption.AllDirectories)
                     .Concat(Directory.EnumerateFiles(Path.Combine(root, "JJFlexWpf"), "*.cs", SearchOption.AllDirectories)))
        {
            if (path.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)
                || path.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)) continue;
            string text = File.ReadAllText(path);
            string file = Path.GetRelativePath(root, path).Replace('\\', '/');
            foreach (var name in NoticeNames)
            {
                int n = CallSites(text, name);
                if (n > 0) sites[file + " " + name] = n;
            }
        }
        var expected = new SortedDictionary<string, int>(StringComparer.Ordinal)
        {
            // The definitions' own file: the typed routes and the raw helper call it.
            ["Radios/FlexBase.CheckPowerClaim.cs CommandGoingOut"] = 2,
            // The arrangements' own transmit route write (repair round five),
            // through the raw helper, which notices the very string it sends.
            ["Radios/FlexBase.CheckPowerClaim.cs SendReplyCommandNoticed"] = 1,
            // The transmit antenna's typed route (repair round five), driven above.
            ["Radios/FlexBase.Antennas.cs TransmitAntennaGoingOut"] = 1,
            ["Radios/FlexBase.cs TransmitAntennaGoingOut"] = 1,
            ["Radios/FlexBase.Listenback.cs SendReplyCommandNoticed"] = 1,
            ["Radios/FlexBase.StationConnect.cs SendReplyCommandNoticed"] = 1,
            ["Radios/FlexBase.Profiles.cs LoadProfileOnRadio"] = 7,
            // A memory recall (repair round nine): through the raw helper, so
            // the hold reads the very "memory apply N" it sends. Every "slice
            // tune" goes through StationConnect's one, which reads it against
            // the radio's transmit slice and band.
            ["Radios/FlexBase.RepeaterOffset.cs SendReplyCommandNoticed"] = 1,
            ["Radios/FlexBase.Transverter.cs TransverterDriveGoingOut"] = 1,
            // The designation's and the removal's typed routes (repair round
            // six), each given by its one path, driven above.
            ["Radios/FlexBase.CheckPowerClaim.cs TransmitSliceGoingOut"] = 1,
            ["Radios/FlexBase.CheckPowerClaim.cs SliceRemovalGoingOut"] = 1,
        };
        Assert.Equal(expected, sites);
    }

    /// <summary>Every name the census counts: the notice routes, typed and raw.</summary>
    private static readonly string[] NoticeNames =
        { "CommandGoingOut", "TransverterDriveGoingOut", "TransmitAntennaGoingOut", "SendReplyCommandNoticed", "LoadProfileOnRadio",
          "TransmitSliceGoingOut", "SliceRemovalGoingOut" };

    /// <summary>
    /// Calls of <paramref name="name"/> in <paramref name="text"/>: not its
    /// declarations, not its cref mentions, whatever the spacing before the
    /// parenthesis (repair round five: <c>Name (</c> used to pass uncounted).
    /// </summary>
    internal static int CallSites(string text, string name) =>
        Regex.Matches(text, @"(?<![\w""=/])" + name + @"\s*\(").Count
            - Regex.Matches(text, @"(?:void|int|bool|string\??)\s+" + name + @"\s*\(").Count;   // repair round eight: the notices return the hold's refusal

    [Theory]
    [InlineData("CheckPowerClaim.CommandGoingOut (radio, command, route);", "CommandGoingOut", 1)]
    [InlineData("CheckPowerClaim.CommandGoingOut\t(radio, command, route);", "CommandGoingOut", 1)]
    [InlineData("CheckPowerClaim.TransmitAntennaGoingOut(theRadio, s.Index, value, \"r\");", "TransmitAntennaGoingOut", 1)]
    [InlineData("internal static void CommandGoingOut (Radio? radio) { }", "CommandGoingOut", 0)]
    [InlineData("internal static string? CommandGoingOut(Radio? radio) { }", "CommandGoingOut", 0)]
    [InlineData("private bool LoadProfileOnRadio(Radio radio) { }", "LoadProfileOnRadio", 0)]
    [InlineData("if (CheckPowerClaim.CommandGoingOut(radio, command, route) != null) return 0;", "CommandGoingOut", 1)]
    [InlineData("<see cref=\"CommandGoingOut\"/>", "CommandGoingOut", 0)]
    public void The_census_counts_a_call_whatever_its_spacing(string text, string name, int calls)
    {
        Assert.Equal(calls, CallSites(text.Replace("\\t", "\t"), name));
    }

    [Fact]
    public void The_census_counts_the_transmit_antenna_route()
    {
        Assert.Contains("TransmitAntennaGoingOut", NoticeNames);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "JJFlexRadio.sln"))) return dir.FullName;
            dir = dir.Parent;
        }
        throw new InvalidOperationException("repository root not found");
    }
}
