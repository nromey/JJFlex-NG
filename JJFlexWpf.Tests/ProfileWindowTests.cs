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
    private readonly string? _baseWas = RadioConfig.BaseDirectory;
    private readonly string _base = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "jjflex-profilewindow-" + Guid.NewGuid().ToString("N"));
    private readonly VerbosityLevel _verbosityWas = ScreenReaderOutput.CurrentVerbosity;

    public ProfileWindowTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, QuietRun.Describe());
        ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Chatty;
        _r.QueueByHand();
        System.IO.Directory.CreateDirectory(_base);
        RadioConfig.BaseDirectory = _base;
    }

    public void Dispose()
    {
        RadioConfig.BaseDirectory = _baseWas;
        try { System.IO.Directory.Delete(_base, true); } catch { }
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

    // ── Delete (#1557): ask by name, then delete, then say so ──────────

    /// <summary>Delete "Contest" with the question answered this way; what was asked comes back too.</summary>
    private (string? Error, List<string> Said, List<string> Asked) Delete(bool answer, Radios.ProfileTypes type = Radios.ProfileTypes.global)
    {
        var asked = new List<string>();
        var was = NativeMenuBar.ConfirmProfileDelete;
        NativeMenuBar.ConfirmProfileDelete = (name, kind) => { asked.Add($"{kind} {name}"); return answer; };
        try
        {
            var (error, said) = Press(c => c.OnDelete(new Profile_t("Contest", type, false)));
            return (error, said, asked);
        }
        finally { NativeMenuBar.ConfirmProfileDelete = was; }
    }

    /// <summary>The radio is ours, with these global profiles; it drops one when told to, unless it is one that will not.</summary>
    private void OurRadio(bool dropsIt = true)
    {
        Declare(RadioOwnership.Mine);
        RadioHas("_profileGlobalList", "Default", "Contest");
        _r.Rig.Callouts.Profiles = new List<Profile_t>();
        _r.Transport.AfterWrite = c =>
        {
            if (dropsIt && c.Contains("profile global delete", StringComparison.Ordinal)) RadioHas("_profileGlobalList", "Default");
        };
    }

    private void Declare(RadioOwnership ownership)
    {
        typeof(Radio).GetField("_serial", Any)!.SetValue(_r.Radio, Serial);
        Assert.True(RadioConfig.RecordOwnership(Serial, ownership));
    }

    [Theory]
    [InlineData("current")]
    [InlineData("gone")]
    [InlineData("link")]
    [InlineData("row")]
    public void Delete_consent_does_not_follow_a_changed_target(string change)
    {
        OurRadio();
        var row = new Profile_t("Contest", Radios.ProfileTypes.global, false);
        var was = NativeMenuBar.ConfirmProfileDelete;
        NativeMenuBar.ConfirmProfileDelete = (_, _) =>
        {
            if (change == "current") typeof(Radio).GetField("_profileGlobalSelection", Any)!.SetValue(_r.Radio, "Contest");
            if (change == "gone") RadioHas("_profileGlobalList", "Default");
            if (change == "link") _r.Transport.Fall();
            if (change == "row") { row.Name = "Default"; row.ProfileType = Radios.ProfileTypes.mic; }
            return true;
        };
        try
        {
            var (error, said) = Press(c => c.OnDelete(row));
            Assert.Empty(Sent("profile"));
            Assert.Empty(said);
            Assert.False(string.IsNullOrEmpty(error));
        }
        finally { NativeMenuBar.ConfirmProfileDelete = was; }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_radio_no_longer_marked_mine_keeps_its_profile(bool atWriter)
    {
        OurRadio();
        var was = NativeMenuBar.ConfirmProfileDelete;
        if (atWriter) _r.Transport.AtTheGate = _ => Declare(RadioOwnership.SomeoneElses);
        NativeMenuBar.ConfirmProfileDelete = (_, _) =>
        {
            if (!atWriter) Declare(RadioOwnership.SomeoneElses);
            return true;
        };
        try
        {
            var (error, said) = Press(c => c.OnDelete(new Profile_t("Contest", Radios.ProfileTypes.global, false)));
            Assert.Null(error);
            Assert.Contains("profile", Assert.Single(said));
            Assert.Empty(Sent("profile"));
        }
        finally { NativeMenuBar.ConfirmProfileDelete = was; }
    }

    [Fact]
    public void Deleting_a_local_only_name_removes_the_record_once_without_a_radio_delete()
    {
        OurRadio();
        RadioHas("_profileGlobalList", "Default");
        _r.Rig.Callouts.Profiles.Add(new Profile_t("Contest", Radios.ProfileTypes.global, false));
        var (error, said, _) = Delete(true);
        Assert.Null(error);
        Assert.Single(said);
        Assert.Empty(_r.Rig.Callouts.Profiles);
        Assert.Empty(Sent("profile"));
        var again = Delete(true);
        Assert.Empty(again.Said);
        Assert.Empty(Sent("profile"));
    }

    [Theory]
    [InlineData("global", "_profileGlobalSelection", Radios.ProfileTypes.global)]
    [InlineData("transmit", "_profileTXSelection", Radios.ProfileTypes.tx)]
    [InlineData("mic", "_profileMICSelection", Radios.ProfileTypes.mic)]
    public void A_profile_loaded_while_delete_waits_at_the_writer_is_kept(string kind, string selection, Radios.ProfileTypes type)
    {
        OurRadio();
        RadioHas("_profileTXList", "Contest");
        RadioHas("_profileMICList", "Contest");
        bool reached = false;
        _r.Transport.AtTheGate = line =>
        {
            if (!line.Contains($"profile {kind} delete")) return;
            reached = true;
            typeof(Radio).GetField(selection, Any)!.SetValue(_r.Radio, "Contest");
        };
        var (error, said, _) = Delete(true, type);
        Assert.True(reached);
        Assert.Empty(Sent("profile"));
        Assert.Equal(Lexicon.Get("settings.profile.cannot_delete_current"), error);
        Assert.Empty(said);
    }

    [Fact]
    public void A_global_name_lost_at_the_writer_is_never_loaded_or_announced_as_selected()
    {
        OurRadio();
        bool reached = false;
        _r.Transport.AtTheGate = _ => { reached = true; RadioHas("_profileGlobalList", "Default"); };
        var (error, said) = Press(c => c.OnSelect(new Profile_t("Contest", Radios.ProfileTypes.global, false)));
        Assert.True(reached);
        Assert.Empty(Sent("profile"));
        Assert.Equal(Lexicon.Get("settings.profile.must_select_global_on_radio"), error);
        Assert.Empty(said);
    }

    private const string Serial = "1557-1557-1557-1557";

    /// <summary>#1557: one name in two kinds must not sound the same in the question.</summary>
    [Theory]
    [InlineData(Radios.ProfileTypes.global, "settings.restore_export.not_put_back.kind_global")]
    [InlineData(Radios.ProfileTypes.tx, "settings.restore_export.not_put_back.kind_tx")]
    [InlineData(Radios.ProfileTypes.mic, "settings.restore_export.not_put_back.kind_mic")]
    public void The_delete_question_names_the_kind_of_the_profile_that_was_picked(Radios.ProfileTypes type, string kindKey)
    {
        OurRadio();
        RadioHas("_profileTXList", "Contest");
        RadioHas("_profileMICList", "Contest");
        var (_, _, asked) = Delete(answer: false, type);
        Assert.Equal(new[] { $"{type} Contest" }, asked);

        string body = NativeMenuBar.ProfileDeleteBody("Contest", type);
        Assert.Equal(Lexicon.Get("settings.profile.delete_body_with_kind", ("kind", Lexicon.Get(kindKey)), ("profile", "Contest")), body);
        Assert.Contains(Lexicon.Get(kindKey) + " profile named Contest", body);
        Assert.DoesNotContain("{", body);
    }

    [Fact]
    public void Deleting_a_profile_answered_no_sends_nothing_and_says_nothing()
    {
        OurRadio();
        var (error, said, asked) = Delete(answer: false);
        Assert.Equal(new[] { "global Contest" }, asked);
        Assert.Null(error);
        Assert.Empty(said);
        Assert.Empty(Sent("profile global"));
    }

    [Fact]
    public void Deleting_a_profile_answered_yes_sends_one_delete_and_says_it_is_gone()
    {
        OurRadio();
        var (error, said, asked) = Delete(answer: true);
        Assert.Equal(new[] { "global Contest" }, asked);
        Assert.Null(error);
        Assert.Equal(new[] { Lexicon.Get("settings.profile.deleted", ("profile", "Contest")) }, said);
        Assert.Equal(new[] { "profile global delete \"Contest\"" }, Sent("profile global"));
    }

    [Fact]
    public void A_delete_the_radio_does_not_carry_out_is_a_failure_and_never_said_as_deleted()
    {
        OurRadio(dropsIt: false);
        var (error, said, asked) = Delete(answer: true);
        Assert.Equal(new[] { "global Contest" }, asked);
        Assert.Equal(Lexicon.Get("settings.profile.delete_failed", ("profile", "Contest")), error);
        Assert.Empty(said);
    }

    /// <summary>A radio not marked yours, and one held by change nothing: the reason, with no question before it.</summary>
    [Theory]
    [InlineData(RadioOwnership.Unset, false)]
    [InlineData(RadioOwnership.SomeoneElses, false)]
    [InlineData(RadioOwnership.Mine, true)]
    public void A_delete_that_will_be_refused_is_refused_without_asking_first(RadioOwnership ownership, bool changeNothing)
    {
        OurRadio();
        Declare(ownership);
        _r.Rig.SetChangeNothingActive(changeNothing);
        var (error, said, asked) = Delete(answer: true);
        Assert.Empty(asked);
        Assert.Null(error);
        Assert.Contains("profile", Assert.Single(said));
        Assert.Empty(Sent("profile global"));
    }

    /// <summary>The older window refused the profile that is loaded now, of every kind; this one had lost it.</summary>
    [Theory]
    [InlineData(Radios.ProfileTypes.global, "_profileGlobalSelection")]
    [InlineData(Radios.ProfileTypes.tx, "_profileTXSelection")]
    [InlineData(Radios.ProfileTypes.mic, "_profileMICSelection")]
    public void The_profile_loaded_now_is_not_deleted_and_not_asked_about(Radios.ProfileTypes type, string selection)
    {
        OurRadio();
        RadioHas("_profileTXList", "Contest");
        RadioHas("_profileMICList", "Contest");
        typeof(Radio).GetField(selection, Any)!.SetValue(_r.Radio, "Contest");
        var (error, said, asked) = Delete(answer: true, type);
        Assert.Empty(asked);
        Assert.Equal(Lexicon.Get("settings.profile.cannot_delete_current"), error);
        Assert.Empty(said);
        Assert.Empty(Sent("profile"));
    }
}
