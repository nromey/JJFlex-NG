using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// #1378: OK in Settings before any radio has connected. The Morse and braille
/// choices take effect at once, so the first connect is announced as the operator
/// just chose. The window is never constructed: its settings method runs on an
/// uninitialized one holding a real notifier and a real braille engine.
/// </summary>
public class SettingsAppliedWithNoRadioTests
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    /// <summary>Counts anything the notifier would have sounded.</summary>
    public class CountingOutput : DispatchProxy
    {
        public int Calls;
        protected override object? Invoke(MethodInfo? method, object?[]? args) { Calls++; return null; }
    }

    private static AudioOutputConfig Chosen(bool on) => new()
    {
        CwNotificationsEnabled = on, CwModeAnnounce = on,
        CwSpeedWpm = on ? 31 : 14, CwSidetoneHz = on ? 810 : 520,
        BrailleEnabled = on, BrailleCellCount = on ? 80 : 20,
        SpeakConnectionProgress = on,
    };

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void With_no_radio_yet_the_choices_just_made_are_in_use_after_OK(bool on)
        => WithWindow((window, morse, braille, output) =>
        {
            // The other choice is in force first, so nothing passes by default.
            window.ApplySettingsChanges(0, 0, Chosen(!on));
            Assert.Equal(!on, ScreenReaderOutput.CwNotificationsEnabled);

            window.ApplySettingsChanges(0, 0, Chosen(on));

            AssertInUse(morse, braille, on);
            Assert.Null(window.CurrentAudioConfig);   // still no radio's config: the copy was used, not adopted
            Assert.Equal(0, output.Calls);            // no Morse at the OK
        });

    /// <summary>With a radio the window's own config decides, whatever is handed in.</summary>
    [Fact]
    public void With_a_radios_config_loaded_that_one_stays_the_one_used()
        => WithWindow((window, morse, braille, output) =>
        {
            window.CurrentAudioConfig = Chosen(true);
            window.ApplySettingsChanges(0, 0, Chosen(false));
            AssertInUse(morse, braille, on: true);
            Assert.Equal(0, output.Calls);
        });

    /// <summary>The one caller hands its settings over. Read from the source: the call is inside the dialog's own road.</summary>
    [Fact]
    public void Settings_hands_over_what_it_committed()
        => Assert.Contains(
            "_window.ApplySettingsChanges(dialog.CoarseTuneStep, dialog.FineTuneStep, audioConfig);",
            File.ReadAllText(Path.Combine(Repo(), "JJFlexWpf", "NativeMenuBar.cs")));

    private static string Repo([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, ".."));

    private static void AssertInUse(MorseNotifier morse, BrailleStatusEngine braille, bool on)
    {
        var chosen = Chosen(on);
        Assert.Equal(on, ScreenReaderOutput.CwNotificationsEnabled);
        Assert.Equal(on, ScreenReaderOutput.CwModeAnnounceEnabled);
        Assert.Equal(on, ScreenReaderOutput.SpeakConnectionProgressEnabled);
        Assert.Equal(chosen.CwSpeedWpm, morse.SpeedWpm);
        Assert.Equal(chosen.CwSidetoneHz, morse.SidetoneHz);
        Assert.Equal(on, braille.Enabled);
        Assert.Equal(chosen.BrailleCellCount, braille.CellCount);
    }

    private static void WithWindow(Action<MainWindow, MorseNotifier, BrailleStatusEngine, CountingOutput> body)
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, QuietRun.Describe());
        var was = (ScreenReaderOutput.CwNotificationsEnabled, ScreenReaderOutput.CwModeAnnounceEnabled,
            ScreenReaderOutput.SpeakConnectionProgressEnabled);
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var window = (MainWindow)RuntimeHelpers.GetUninitializedObject(typeof(MainWindow));
                var output = DispatchProxy.Create<ICwNotificationOutput, CountingOutput>();
                var morse = new MorseNotifier(output);
                var braille = new BrailleStatusEngine();
                Set(window, "_morseNotifier", morse);
                Set(window, "_brailleEngine", braille);
                Set(window, "PanadapterPanel", new Grid { Visibility = Visibility.Collapsed });
                body(window, morse, braille, (CountingOutput)(object)output);
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        bool finished = thread.Join(TimeSpan.FromSeconds(30));
        (ScreenReaderOutput.CwNotificationsEnabled, ScreenReaderOutput.CwModeAnnounceEnabled,
            ScreenReaderOutput.SpeakConnectionProgressEnabled) = was;
        Assert.True(finished, "The STA thread did not finish.");
        if (failure != null) throw new InvalidOperationException(failure.ToString(), failure);
    }

    private static void Set(object target, string field, object? value)
    {
        var found = typeof(MainWindow).GetField(field, Any);
        Assert.NotNull(found);
        found!.SetValue(target, value);
    }
}
