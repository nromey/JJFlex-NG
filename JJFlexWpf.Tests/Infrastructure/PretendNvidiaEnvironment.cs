using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;

namespace JJFlexWpf.Tests.Infrastructure;

/// <summary>
/// A computer a test describes, for <see cref="NvidiaRuntime"/> (#768): its
/// display adapters, its environment variables, its files and their versions.
/// Nothing here is read from the computer the tests run on.
/// </summary>
internal sealed class PretendNvidiaEnvironment : INvidiaEnvironment
{
    public const string Card = @"PCI\VEN_10DE&DEV_0001&SUBSYS_00000000&REV_A1\4&0&0&0008";
    public const string OtherAdapter = @"PCI\VEN_8086&DEV_0002&SUBSYS_00000000&REV_04\3&0&0&10";
    public const string Folder = @"X:\Pretend\Audio Effects";
    public const string GoodDriver = "32.0.15.7261";

    public List<DisplayAdapter>? Adapters { get; set; } = new();
    public Dictionary<(string Name, EnvironmentVariableTarget Where), string> Variables { get; } = new();
    public string? ProgramFiles { get; set; } = @"X:\Program Files";
    public Dictionary<string, Version?> Files { get; } = new(StringComparer.OrdinalIgnoreCase);
    public int Looks, VariablesAsked;
    /// <summary>Called on the looking thread each time the adapters are asked for, before they are given.</summary>
    public Action? OnLook { get; set; }
    /// <summary>Called on the looking thread each time the library's version is asked for, after the adapters were read.</summary>
    public Action? OnFileVersion { get; set; }
    /// <summary>Every path asked for, to show where nobody looked.</summary>
    public List<string> Asked { get; } = new();

    public IReadOnlyList<DisplayAdapter>? DisplayAdapters() { Interlocked.Increment(ref Looks); OnLook?.Invoke(); return Adapters?.ToList(); }
    public string? Variable(string name, EnvironmentVariableTarget where) { Interlocked.Increment(ref VariablesAsked); return Variables.TryGetValue((name, where), out var v) ? v : null; }
    public bool FileExists(string path) { lock (Asked) Asked.Add(path); return Files.ContainsKey(path); }
    public Version? FileVersion(string path) { OnFileVersion?.Invoke(); return Files.TryGetValue(path, out var v) ? v : null; }
    /// <summary>The pretend runtime an engine is given; with none, it will not load.</summary>
    public NvidiaAfxApi? Runtime { get; set; }
    public NvidiaAfxApi LoadRuntime(string libraryPath) => Runtime ?? throw new DllNotFoundException("no pretend runtime for " + libraryPath);

    /// <summary>What was asked to be told of adapters coming and going.</summary>
    public Action? AdaptersChanged { get; private set; }
    public void WatchAdapters(Action changed) => AdaptersChanged = changed;

    /// <summary>The runtime in a folder: its library, at a version, and its model.</summary>
    public PretendNvidiaEnvironment Install(string folder = Folder, string version = "1.6.1.2", bool model = true)
    {
        Files[Path.Combine(folder, NvidiaRuntime.LibraryFileName)] = new Version(version);
        if (model) Files[NvidiaRuntime.ModelPathIn(folder)] = null;
        return this;
    }

    public PretendNvidiaEnvironment Set(EnvironmentVariableTarget where, string value)
    {
        Variables[(NvidiaRuntime.FolderVariable, where)] = value;
        return this;
    }

    /// <summary>A computer where everything is there: a card, a driver, the runtime and its model.</summary>
    public static PretendNvidiaEnvironment Ready()
    {
        var e = new PretendNvidiaEnvironment { Adapters = new() { new(OtherAdapter, "31.0.101.5590"), new(Card, GoodDriver) } };
        return e.Install().Set(EnvironmentVariableTarget.Process, Folder);
    }

    /// <summary>
    /// Every test starts on a computer with no card and no runtime, whatever the
    /// computer it runs on has. Many tests build the app's real engine list, and
    /// one builds every engine in it: without this a plain test run would load
    /// NVIDIA's runtime onto a real card. A module initializer, as
    /// <see cref="TestSettingsRoot"/> is, because it has to be true before the
    /// first catalog is made.
    /// </summary>
    [ModuleInitializer]
    internal static void NoCardAndNoRuntime()
    {
        NvidiaRuntime.ReplaceDefaultForTests(new NvidiaRuntime(new PretendNvidiaEnvironment()));
        // And no test ever shows the offer's window or opens a browser.
        NvidiaPageOffer.App = (_, _) => NvidiaPageAnswer.Declined;
    }
}
