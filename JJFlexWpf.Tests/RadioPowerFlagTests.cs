using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// The VB side's radio-power flag is a read-only view of the window's own
/// (#1364, step 3 of its design note; ruled 2026-12-15 15:25). It was a field
/// of its own that nothing had set True since 2026-02-15, so every reader
/// (CW message keys, Start scan, Use a saved scan, the knob's toggle, the
/// full log form's frequency, band and mode fill) did nothing.
/// </summary>
/// <remarks>
/// Windowless: the window is an uninitialized object (no constructor, no
/// presentation source), and the VB side is read as source. What it cannot
/// see: a running app's flag rising at connect, which the trace's
/// "PowerNowOn" line and the log form's filled frequency show at the bench.
/// </remarks>
public sealed class RadioPowerFlagTests
{
    private const BindingFlags Any = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_window_reports_its_own_power_flag(bool on)
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        var main = (MainWindow)RuntimeHelpers.GetUninitializedObject(typeof(MainWindow));
        var field = typeof(MainWindow).GetField("_radioPowerOn", Any);
        Assert.True(field != null, "MainWindow._radioPowerOn is missing");
        field!.SetValue(main, on);
        Assert.Equal(on, main.RadioPowerOn);
    }

    [Fact]
    public void The_VB_flag_reads_the_window_and_has_no_writer()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        string root = RepoRoot();
        string globals = File.ReadAllText(Path.Combine(root, "globals.vb"));
        Assert.Contains("Friend ReadOnly Property Power As Boolean", globals);
        Assert.Contains("Return w IsNot Nothing AndAlso w.RadioPowerOn", globals);
        Assert.DoesNotMatch(new Regex(@"^\s*Friend\s+Power\s+As\s+Boolean", RegexOptions.Multiline | RegexOptions.IgnoreCase), globals);

        // No assignment anywhere in the VB app: a second copy is what broke.
        // The pattern's positive control is the line it is built to find.
        var assignment = new Regex(@"(^|[^A-Za-z0-9_.])power\s*=\s*(true|false)\b", RegexOptions.IgnoreCase | RegexOptions.Multiline);
        Assert.Matches(assignment, "            Power = False");
        var writers = Directory.GetFiles(root, "*.vb", SearchOption.TopDirectoryOnly)
            .Where(f => assignment.IsMatch(File.ReadAllText(f)))
            .Select(Path.GetFileName)
            .ToList();
        Assert.Empty(writers);
    }

    [Fact]
    public void The_VB_send_returns_the_rigs_own_answer()
    {
        // Repair round 1 (the second checker's gap): the VB half of "Sending
        // only when queued" had no watcher; "Return True" there would have
        // passed every test.
        NoiseReductionPerChannelTests.AssertWindowless();
        string globals = File.ReadAllText(Path.Combine(RepoRoot(), "globals.vb")).Replace("\r\n", "\n");
        int at = globals.IndexOf(".SendCW = Function(msg)", StringComparison.Ordinal);
        Assert.True(at > 0, "the VB SendCW delegate moved");
        string body = globals.Substring(at, globals.IndexOf("End Function", at, StringComparison.Ordinal) - at);
        Assert.Contains("Then Return RigControl.SendCW(msg)", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Return True", body, StringComparison.Ordinal);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "JJFlexRadio.sln")))
            dir = dir.Parent;
        Assert.True(dir != null, "JJFlexRadio.sln was not found above " + AppContext.BaseDirectory);
        return dir!.FullName;
    }
}
