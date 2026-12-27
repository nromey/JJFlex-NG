using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows.Threading;
using Flex.Smoothlake.FlexLib;
using JJFlexWpf.Dialogs;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// What the buttons of Radio, Profiles do and say (#578's Select half, #1557):
/// the window's own callbacks, over a rig no radio is behind.
/// </summary>
/// <remarks>
/// Windowless: the menu bar and the main window are uninitialized objects, the
/// Profiles window is never built, and the question before a delete is answered
/// by the test. Speech is recorded, never rendered.
/// </remarks>

public sealed class ProfileWindowTests : IDisposable
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    private readonly ReportingRadio _r = new();
    private readonly VerbosityLevel _verbosityWas = ScreenReaderOutput.CurrentVerbosity;

    public ProfileWindowTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, QuietRun.Describe());
        ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Chatty;
        _r.QueueByHand();
    }

    public void Dispose()
    {
        ScreenReaderOutput.CurrentVerbosity = _verbosityWas;
        _r.Dispose();
    }

    private void RadioHas(string list, params string[] names) =>
        typeof(Radio).GetField(list, Any)!.SetValue(_r.Radio, new ObservableCollection<string>(names));

    private string[] Sent(string starting) =>
        _r.Transport.Written.Select(c => c[(c.IndexOf('|') + 1)..].Trim()).Where(c => c.StartsWith(starting, StringComparison.Ordinal)).ToArray();

    /// <summary>
    /// Press a button: run the window's callback on a thread with a dispatcher,
    /// then pump it past the half second the menu waits before it speaks. The
    /// rig's queue runs meanwhile on this thread, as its main loop would.
    /// Returns the message box's words, if any, and what was spoken.
    /// </summary>
    private (string? Error, List<string> Said) Press(Func<ProfileDialogCallbacks, string?> button)
    {
        string? error = null;
        Exception? failure = null;
        string marker = "marker " + Guid.NewGuid();
        ScreenReaderOutput.Speak(marker, VerbosityLevel.Critical);
        var thread = new Thread(() =>
        {
            try
            {
                var window = (MainWindow)RuntimeHelpers.GetUninitializedObject(typeof(MainWindow));
                typeof(DispatcherObject).GetField("_dispatcher", Any)!.SetValue(window, Dispatcher.CurrentDispatcher);
                window.RigControl = _r.Rig;
                var menu = RuntimeHelpers.GetUninitializedObject(typeof(NativeMenuBar));
                typeof(NativeMenuBar).GetField("_window", Any)!.SetValue(menu, window);
                var callbacks = (ProfileDialogCallbacks)typeof(NativeMenuBar).GetMethod("ProfileCallbacks", Any)!.Invoke(menu, null)!;
                error = button(callbacks);
                var frame = new DispatcherFrame();
                var done = new DispatcherTimer(TimeSpan.FromMilliseconds(900), DispatcherPriority.Background,
                    (_, _) => frame.Continue = false, Dispatcher.CurrentDispatcher);
                Dispatcher.PushFrame(frame);
                done.Stop();
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.Start();
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (!thread.Join(10) && DateTime.UtcNow < deadline) _r.RunQueued();
        Assert.False(thread.IsAlive, "The thread did not finish.");
        if (failure != null) throw new InvalidOperationException(failure.ToString(), failure);
        return (error, ScreenReaderOutput.RecentMessages.TakeWhile(m => m != marker).Reverse().ToList());
    }

    [Fact]
    public void Selecting_a_global_profile_the_radio_does_not_have_says_so_and_not_selected()
    {
        RadioHas("_profileGlobalList", "Default");
        var (error, said) = Press(c => c.OnSelect(new Profile_t("Contest", Radios.ProfileTypes.global, false)));
        Assert.Equal(Lexicon.Get("settings.profile.must_select_global_on_radio"), error);
        Assert.Empty(said);
        Assert.Empty(Sent("profile global"));
    }

    [Fact]
    public void Control_a_global_profile_the_radio_has_is_loaded_and_said()
    {
        RadioHas("_profileGlobalList", "Default", "Contest");
        var (error, said) = Press(c => c.OnSelect(new Profile_t("Contest", Radios.ProfileTypes.global, false)));
        Assert.Null(error);
        Assert.Equal(new[] { Lexicon.Get("settings.profile.selected", ("profile", "Contest")) }, said);
        Assert.Equal(new[] { "profile global load \"Contest\"" }, Sent("profile global"));
    }
}
