#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Radios.Tests;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// #1383, the half of the changelog pieces' check that needs JJFlexWpf
/// loaded: every setting a piece names, owned by a Radios or a JJFlexWpf
/// type, still has the default the piece recorded. A changed default fails
/// until the piece is re-read and re-confirmed. The rest of the check (the
/// format, tasks, keys, spoken lines, and Radios-owned defaults) is
/// <c>Radios.Tests/ChangelogPieceFrontMatterTests</c>; both read one parser,
/// <c>Radios.Tests/ChangelogPieces.cs</c>, linked into this project.
/// </summary>
/// <remarks>
/// <b>Desk safety.</b> A default is read by constructing the settings owner
/// (a plain settings class) and reading one property; no window or element is
/// built, and every test asserts it runs on an MTA thread, where WPF cannot
/// build one. An owner whose constructor needed a WPF object would throw here
/// and be reported, never shown.
/// </remarks>
public sealed class ChangelogPieceDefaultsTests
{
    private static void AssertWindowless() => NoiseReductionPerChannelTests.AssertWindowless();

    private static readonly Assembly[] Owners = { typeof(AudioOutputConfig).Assembly, typeof(Radios.FlexBase).Assembly };

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "JJFlexRadio.sln")))
            dir = dir.Parent;
        Assert.True(dir != null, "JJFlexRadio.sln was not found above " + AppContext.BaseDirectory);
        return dir!.FullName;
    }

    private static IEnumerable<string> Problems(ChangelogPiece piece)
    {
        foreach (string item in piece.Settings)
        {
            PieceSetting s = ChangelogPieces.SplitSetting(item)!;
            Type? owner = ChangelogPieces.FindType(s.TypeName, Owners, out string? missing);
            if (owner == null)
            {
                yield return piece.Name + ": setting " + s.TypeName + "." + s.Property + ": " + missing;
                continue;
            }
            string? problem = ChangelogPieces.CheckSetting(piece, s, owner);
            if (problem != null) yield return problem;
        }
    }

    /// <summary>The corpus check itself, for any folder: the real one, or a fixture.</summary>
    private static List<string> CorpusProblems(string folder) =>
        ChangelogPieces.LoadFolder(folder).SelectMany(Problems).ToList();

    [Fact]
    public void Every_setting_a_piece_names_keeps_the_default_it_recorded()
    {
        AssertWindowless();
        // No count floor and no "some piece records a setting": after a fold the
        // corpus may be small, empty or absent, and all of those are valid. That
        // the reader sees every piece git knows is held by Radios.Tests'
        // ChangelogPieceFrontMatterTests; the controls below prove this check
        // still reads a default and refuses a stale one.
        var problems = CorpusProblems(ChangelogPieces.Folder(RepoRoot()));
        Assert.True(problems.Count == 0,
            problems.Count + " changelog piece setting problem(s):\n" + string.Join("\n", problems) + "\n" + ChangelogPieces.WhatAPieceNeeds);
    }

    [Fact]
    public void A_changed_default_on_a_JJFlexWpf_setting_fails_until_the_piece_is_re_confirmed()
    {
        AssertWindowless();
        // AudioOutputConfig.RequireCallsignToTransmit is false in code (#1306:
        // the callsign check is optional and off by default).
        var stale = ChangelogPieces.Parse("control.md",
            "---\ntasks: [1306]\nsettings: [AudioOutputConfig.RequireCallsignToTransmit = true]\nconfirmed: 2026-11-26\n---\n- Text.\n");
        string problem = Assert.Single(Problems(stale));
        Assert.Contains("defaults to false in code", problem, StringComparison.Ordinal);

        var reconfirmed = ChangelogPieces.Parse("control.md",
            "---\ntasks: [1306]\nsettings: [AudioOutputConfig.RequireCallsignToTransmit = false]\nconfirmed: 2026-12-12\n---\n- Text.\n");
        Assert.Empty(Problems(reconfirmed));
    }

    [Fact]
    public void An_absent_or_settings_free_corpus_passes()
    {
        AssertWindowless();
        string absent = Path.Combine(Path.GetTempPath(), "jjf-1383-absent-" + Guid.NewGuid().ToString("N"));
        Assert.Empty(CorpusProblems(absent));

        string dir = Path.Combine(Path.GetTempPath(), "jjf-1383-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "a.md"), "---\ntasks: [1306]\n---\n- Text.\n");
            Assert.Single(ChangelogPieces.LoadFolder(dir));
            Assert.Empty(CorpusProblems(dir));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void The_example_header_in_the_failure_hint_records_a_real_default()
    {
        AssertWindowless();
        var piece = ChangelogPieces.Parse("example.md", ChangelogPieces.ExampleHeader + "- Text.\n");
        Assert.NotEmpty(piece.Settings);
        Assert.Empty(Problems(piece));
    }

    [Fact]
    public void A_setting_with_no_such_owner_fails()
    {
        AssertWindowless();
        var piece = ChangelogPieces.Parse("control.md",
            "---\ntasks: [1]\nsettings: [NoSuchConfig1383.Thing = true]\nconfirmed: 2026-12-12\n---\n- Text.\n");
        Assert.Single(Problems(piece));
    }
}
