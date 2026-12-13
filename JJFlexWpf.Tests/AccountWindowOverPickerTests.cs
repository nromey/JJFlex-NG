#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using JJFlexWpf.Controls;
using JJFlexWpf.Dialogs;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// #1233: Connect to Radio's Switch Account opens the accounts in their own
/// modal window, owned by the picker, and coming back lands focus on the
/// radio list, which then says which account it shows. Reported by the
/// operator as "the whole connect to radio box with accounts plopped in the
/// middle": the arrows read radios while Tab found accounts.
/// </summary>
/// <remarks>
/// <para><b>The defect these pin, as read in the code.</b> A remote pass that
/// was already running (the AutoStartRemote pass, which shows no Connecting
/// window) ended while the accounts window was open, and its landing ran
/// inside that window's modal loop: it repainted the list, spoke the pass's
/// result over the accounts window, and activated the picker with focus on a
/// radio row. And a switch made while that pass ran was refused as "already
/// running", so the chosen account's radios were never fetched.</para>
/// <para><b>Desk safety.</b> Every test runs on a private STA thread with the
/// picker built as an uninitialized object (no window, no handle) and its
/// controls unhosted, asserted to have no presentation source; the accounts
/// window is the test's own callback, so no window is ever built. The
/// dispatcher is pumped in place to stand for the accounts window's modal
/// loop.</para>
/// <para><b>What only the bench can confirm:</b> that WPF and Windows really
/// keep an owned modal over the picker, and where NVDA's focus lands when it
/// closes. That is a press for the operator.</para>
/// </remarks>
public sealed partial class AccountWindowOverPickerTests
{
    private const string Bench = "1234-5678-8600-1233";
    private const string OldRow = "1234-5678-6300-1233";
    private const string Shack = "1234-5678-6600-1233";
    private const string SecondsOne = "1234-5678-8400-1233";
    private const string SecondsTwo = "1234-5678-6400-1233";
    private const string AccountA = "first-1233@example.invalid";
    private const string AccountB = "second-1233@example.invalid";
    private const string AccountC = "third-1233@example.invalid";
    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;

    /// <summary>
    /// A pass ends while the accounts window is open: nothing moves the
    /// picker's selection or says the pass's result until the window closes.
    /// The operator cancels: focus lands on the radio list, "No account
    /// change" first, then the held pass lands and says its result. The window
    /// was handed the picker as its owner.
    /// </summary>
    [Fact]
    public void A_pass_that_ends_under_the_accounts_window_waits_for_it_to_close()
    {
        OnStaThread(() =>
        {
            var rig = new Rig();
            var account = rig.Account(AccountA, 2);
            Window? ownerSeen = null;
            int selectedWhileOpen = int.MinValue;
            List<string> saidWhileOpen = new();

            // The AutoStartRemote pass: a standing preference, no window.
            Invoke(rig.Dialog, "StartRemoteFlow", false, false);
            Assert.Single(rig.Passes);
            Assert.Equal(-1, rig.List.SelectedIndex);

            rig.AccountWindow = owner =>
            {
                ownerSeen = owner;
                saidWhileOpen = Said(() =>
                {
                    rig.Passes[0](RemotePassOutcome.Live);
                    Pump();
                });
                selectedWhileOpen = rig.List.SelectedIndex;
                // Cancel: the account is unchanged.
            };

            var said = Said(() => Invoke(rig.Dialog, "SwitchAccountButton_Click", null!, null!));

            Assert.Same(rig.Dialog, ownerSeen);
            Assert.Equal(-1, selectedWhileOpen);
            Assert.Empty(saidWhileOpen);

            Assert.Equal(0, rig.List.SelectedIndex);
            Assert.Equal(
                new[]
                {
                    Lexicon.Get("connect.selector.no_account_change_who", ("email", AccountA)),
                    Lexicon.Get("connect.selector.remote_done_unchanged", ("count", 1)),
                },
                said);
        });
    }

    /// <summary>
    /// Nothing else hands the picker the keyboard while the accounts window is
    /// open: <c>FocusRadioList</c>, which every landing route goes through,
    /// stands down. Control: the same call with the window closed selects the
    /// first row.
    /// </summary>
    [Fact]
    public void The_picker_does_not_take_the_keyboard_from_the_accounts_window()
    {
        OnStaThread(() =>
        {
            var rig = new Rig();
            rig.Account(AccountA, 2);
            int selectedWhileOpen = int.MinValue;
            rig.AccountWindow = _ =>
            {
                Invoke(rig.Dialog, "FocusRadioList");
                selectedWhileOpen = rig.List.SelectedIndex;
            };

            Invoke(rig.Dialog, "SwitchAccountButton_Click", null!, null!);

            Assert.Equal(-1, selectedWhileOpen);
            Assert.Equal(0, rig.List.SelectedIndex);   // control: the return lands it
        });
    }

    /// <summary>
    /// Cancel with no pass running: focus lands on the radio list and the
    /// line says nothing changed. Before #1233 focus stayed on Switch
    /// Account.
    /// </summary>
    [Fact]
    public void Cancelling_lands_focus_on_the_radio_list()
    {
        OnStaThread(() =>
        {
            var rig = new Rig();
            rig.Account(AccountA, 2);
            rig.AccountWindow = _ => { };

            var said = Said(() => Invoke(rig.Dialog, "SwitchAccountButton_Click", null!, null!));

            Assert.Equal(0, rig.List.SelectedIndex);
            Assert.Equal(new[] { Lexicon.Get("connect.selector.no_account_change_who", ("email", AccountA)) }, said);
            Assert.Empty(rig.Passes);
        });
    }

    /// <summary>
    /// Another account chosen: the old account's offline row is gone and
    /// focus is on the list BEFORE anything is fetched or said; then the
    /// fetch starts; when it lands, the list says it now shows the chosen
    /// account, never the plain "Remote loaded", and counts that account's
    /// own SmartLink radios: not the local network's, not another account's
    /// (#1233 repair 1, Codex's B1).
    /// </summary>
    [Fact]
    public void Choosing_another_account_repaints_lands_focus_then_fetches_and_names_it()
    {
        OnStaThread(() =>
        {
            var rig = new Rig();
            var account = rig.Account(AccountA, 2);
            // Two live radios, so the list's own auto-select of a lone live
            // radio cannot stand in for the focus landing this test pins: the
            // local network's Bench, and the first account's own radio.
            rig.AddWanRow(Shack, AccountA);
            rig.AddOfflineRow(OldRow);
            Invoke(rig.Dialog, "RefreshRadiosList", true);
            rig.List.SelectedIndex = -1;
            Assert.Equal(3, rig.List.Items.Count);

            int selectedAtFetch = int.MinValue;
            int rowsAtFetch = -1;
            List<string> saidBeforeFetch = new();
            string marker = Mark();
            rig.OnFetch = () =>
            {
                selectedAtFetch = rig.List.SelectedIndex;
                // This fixture's own rows only: the switch paints the roster,
                // which also holds radios other test classes saved into the
                // same per-process settings tree.
                rowsAtFetch = rig.List.Items.OfType<RadioListItem>()
                    .Count(r => r.Serial is Bench or Shack or OldRow);
                saidBeforeFetch = SinceMark(marker);
            };
            rig.AccountWindow = _ => account.Email = AccountB;

            Invoke(rig.Dialog, "SwitchAccountButton_Click", null!, null!);

            Assert.Single(rig.Passes);
            Assert.Equal(0, selectedAtFetch);
            Assert.Equal(2, rowsAtFetch);
            Assert.Equal(
                new[]
                {
                    Lexicon.Get("connect.selector.switch_no_cache", ("email", AccountB)),
                    Lexicon.Get("connect.selector.refreshing_for_account", ("email", AccountB)),
                },
                saidBeforeFetch);

            // The chosen account's list brings its two radios. Four rows are
            // live then: one local, one the first account's, two the chosen
            // account's; the count is the chosen account's two.
            rig.AddWanRow(SecondsOne, AccountB);
            rig.AddWanRow(SecondsTwo, AccountB);
            var landed = Said(() =>
            {
                rig.Passes[0](RemotePassOutcome.Live);
                Pump();
            });
            Assert.Equal(new[] { Lexicon.Get("connect.selector.switch_landed_many", ("email", AccountB), ("count", 2)) }, landed);
            Assert.Equal(0, rig.List.SelectedIndex);
        });
    }

    /// <summary>
    /// The chosen account's list carries none of its radios: the landing says
    /// none are online, although a local radio and the first account's radio
    /// are live in the same list (#1233 repair 1, Codex's B1 probe: zero
    /// SmartLink rows and one live local row was announced as one radio).
    /// </summary>
    [Fact]
    public void The_switch_landing_counts_none_when_only_other_radios_are_live()
    {
        OnStaThread(() =>
        {
            var rig = new Rig();
            var account = rig.Account(AccountA, 2);
            rig.AddWanRow(Shack, AccountA);
            Invoke(rig.Dialog, "RefreshRadiosList", true);
            rig.AccountWindow = _ => account.Email = AccountB;

            Invoke(rig.Dialog, "SwitchAccountButton_Click", null!, null!);
            Assert.Single(rig.Passes);

            var landed = Said(() =>
            {
                rig.Passes[0](RemotePassOutcome.Live);
                Pump();
            });
            Assert.Equal(new[] { Lexicon.Get("connect.selector.switch_landed_none", ("email", AccountB)) }, landed);
        });
    }

    /// <summary>
    /// Ordering one of Codex's B2: the old account's pass had FINISHED but its
    /// landing had not yet run when the operator chose another account. The
    /// chosen account's pass starts at once; the old landing, when it runs,
    /// says nothing, marks nothing live and resumes nothing; the chosen
    /// account's own landing then names it.
    /// </summary>
    [Fact]
    public void An_old_pass_that_finished_but_had_not_landed_leaves_the_new_pass_its_own_landing()
    {
        OnStaThread(() =>
        {
            var rig = new Rig();
            var account = rig.Account(AccountA, 2);
            rig.AddWanRow(Shack, AccountA);
            Invoke(rig.Dialog, "RefreshRadiosList", true);
            Invoke(rig.Dialog, "StartRemoteFlow", false, false);
            Assert.Single(rig.Passes);

            rig.AccountWindow = _ =>
            {
                // The old pass finishes; its landing is queued, not yet run.
                rig.Passes[0](RemotePassOutcome.Live);
                account.Email = AccountB;
            };
            Invoke(rig.Dialog, "SwitchAccountButton_Click", null!, null!);
            Assert.Equal(2, rig.Passes.Count);   // the chosen account's pass, at once

            var oldLanded = Said(Pump);
            Assert.Empty(oldLanded);
            Assert.False(Get<bool>(rig.Dialog, "_remoteListLive"));

            rig.AddWanRow(SecondsOne, AccountB);
            var newLanded = Said(() =>
            {
                rig.Passes[1](RemotePassOutcome.Live);
                Pump();
            });
            Assert.Equal(new[] { Lexicon.Get("connect.selector.switch_landed_one", ("email", AccountB)) }, newLanded);
            Assert.True(Get<bool>(rig.Dialog, "_remoteListLive"));
        });
    }

    /// <summary>
    /// The same ordering, and the chosen account's pass fails: nothing says
    /// the chosen account's list arrived, and the list is not left marked
    /// live, so the next Enter asks SmartLink again rather than reading an
    /// absence from a list that never came.
    /// </summary>
    [Fact]
    public void An_old_pass_that_finished_before_the_switch_cannot_make_a_failed_new_pass_read_live()
    {
        OnStaThread(() =>
        {
            var rig = new Rig();
            var account = rig.Account(AccountA, 2);
            Invoke(rig.Dialog, "StartRemoteFlow", false, false);
            rig.AccountWindow = _ =>
            {
                rig.Passes[0](RemotePassOutcome.Live);
                account.Email = AccountB;
            };
            Invoke(rig.Dialog, "SwitchAccountButton_Click", null!, null!);
            Assert.Equal(2, rig.Passes.Count);

            var said = Said(() =>
            {
                Pump();
                rig.Passes[1](RemotePassOutcome.NotLive);
                Pump();
            });
            Assert.Empty(said);
            Assert.False(Get<bool>(rig.Dialog, "_remoteListLive"));
        });
    }

    /// <summary>
    /// Ordering two of Codex's B2: the old account's pass was still RUNNING
    /// when the operator chose another account; it succeeds, the chosen
    /// account's pass starts, and fails. The list is not left marked live by
    /// the old pass's success.
    /// </summary>
    [Fact]
    public void A_running_old_pass_that_succeeds_cannot_make_a_failed_new_pass_read_live()
    {
        OnStaThread(() =>
        {
            var rig = new Rig();
            var account = rig.Account(AccountA, 2);
            Invoke(rig.Dialog, "StartRemoteFlow", false, false);
            rig.AccountWindow = _ => account.Email = AccountB;
            Invoke(rig.Dialog, "SwitchAccountButton_Click", null!, null!);
            Assert.Single(rig.Passes);   // waits for the old pass

            var said = Said(() =>
            {
                rig.Passes[0](RemotePassOutcome.Live);
                Pump();
                Assert.Equal(2, rig.Passes.Count);
                rig.Passes[1](RemotePassOutcome.NotLive);
                Pump();
            });
            // Only the chosen account's pass saying what it is doing; the old
            // pass's list is neither shown nor announced, and the failure is
            // the protocol layer's to say.
            Assert.Equal(new[] { Lexicon.Get("connect.selector.refreshing_for_account", ("email", AccountB)) }, said);
            Assert.False(Get<bool>(rig.Dialog, "_remoteListLive"));
        });
    }

    /// <summary>
    /// A connect to a radio on another account carries its Enter across the
    /// switch (the other caller of the switch). An old pass that finished but
    /// had not landed must not resume it with the old account's outcome; the
    /// chosen account's landing resumes it.
    /// </summary>
    [Fact]
    public void A_connect_carried_across_a_switch_resumes_on_the_chosen_accounts_landing_only()
    {
        OnStaThread(() =>
        {
            var rig = new Rig();
            var account = rig.Account(AccountA, 2);
            Invoke(rig.Dialog, "StartRemoteFlow", false, false);
            rig.Passes[0](RemotePassOutcome.Live);   // finished, landing queued

            Put(rig.Dialog, "_pendingConnectSerial", SecondsOne);
            account.Email = AccountB;
            Invoke(rig.Dialog, "SwitchToAccount", Call(rig.Dialog, "CurrentAccountState")!);
            Assert.Equal(2, rig.Passes.Count);

            Pump();   // the old landing
            Assert.Equal(SecondsOne, Get<string?>(rig.Dialog, "_pendingConnectSerial"));

            rig.Passes[1](RemotePassOutcome.Live);
            Pump();
            Assert.Null(Get<string?>(rig.Dialog, "_pendingConnectSerial"));
        });
    }

    /// <summary>
    /// An Enter waiting on the old account's pass is not resumed on another
    /// account's result after the operator explicitly switched in the
    /// accounts window. Control: Cancel keeps it, and the pass resumes it.
    /// </summary>
    [Fact]
    public void An_explicit_switch_drops_a_connect_waiting_on_the_old_account()
    {
        OnStaThread(() =>
        {
            var rig = new Rig();
            var account = rig.Account(AccountA, 2);
            Invoke(rig.Dialog, "StartRemoteFlow", false, false);
            Put(rig.Dialog, "_pendingConnectSerial", Shack);
            rig.AccountWindow = _ => account.Email = AccountB;

            Invoke(rig.Dialog, "SwitchAccountButton_Click", null!, null!);
            Assert.Null(Get<string?>(rig.Dialog, "_pendingConnectSerial"));

            var control = new Rig();
            control.Account(AccountA, 2);
            Invoke(control.Dialog, "StartRemoteFlow", false, false);
            Put(control.Dialog, "_pendingConnectSerial", Shack);
            control.AccountWindow = _ => { };
            Invoke(control.Dialog, "SwitchAccountButton_Click", null!, null!);
            Assert.Equal(Shack, Get<string?>(control.Dialog, "_pendingConnectSerial"));
            control.Passes[0](RemotePassOutcome.Live);
            Pump();
            Assert.Null(Get<string?>(control.Dialog, "_pendingConnectSerial"));
        });
    }

    /// <summary>
    /// A switch that waits for the old pass, then a second switch made after
    /// that pass ended under the accounts window: the second account's pass
    /// starts at once, and the first switch no longer waits, so the second
    /// pass lands as itself instead of restarting for the first account.
    /// </summary>
    [Fact]
    public void A_switch_that_starts_at_once_clears_an_earlier_waiting_switch()
    {
        OnStaThread(() =>
        {
            var rig = new Rig();
            var account = rig.Account(AccountA, 3);
            Invoke(rig.Dialog, "StartRemoteFlow", false, false);

            rig.AccountWindow = _ => account.Email = AccountB;
            Invoke(rig.Dialog, "SwitchAccountButton_Click", null!, null!);
            Assert.Single(rig.Passes);   // B waits for the old pass

            rig.AccountWindow = _ =>
            {
                rig.Passes[0](RemotePassOutcome.Live);
                Pump();   // held under the window, then dropped
                account.Email = AccountC;
            };
            Invoke(rig.Dialog, "SwitchAccountButton_Click", null!, null!);
            Assert.Equal(2, rig.Passes.Count);   // C's pass, at once

            rig.AddWanRow(SecondsOne, AccountC);
            var landed = Said(() =>
            {
                rig.Passes[1](RemotePassOutcome.Live);
                Pump();
            });
            Assert.Equal(2, rig.Passes.Count);   // no restart for B
            Assert.Equal(new[] { Lexicon.Get("connect.selector.switch_landed_one", ("email", AccountC)) }, landed);
        });
    }

    /// <summary>
    /// The old account's pass ends while the accounts window is open and the
    /// operator then chooses another account (the Opus check's probe P1):
    /// nothing from the old pass is said, exactly one new pass starts, and its
    /// landing names the chosen account.
    /// </summary>
    [Fact]
    public void A_pass_held_under_the_window_is_dropped_when_another_account_is_chosen()
    {
        OnStaThread(() =>
        {
            var rig = new Rig();
            var account = rig.Account(AccountA, 2);
            rig.AddWanRow(Shack, AccountA);
            Invoke(rig.Dialog, "RefreshRadiosList", true);
            Invoke(rig.Dialog, "StartRemoteFlow", false, false);
            rig.AccountWindow = _ =>
            {
                rig.Passes[0](RemotePassOutcome.Live);
                Pump();   // held under the window
                account.Email = AccountB;
            };

            var said = Said(() =>
            {
                Invoke(rig.Dialog, "SwitchAccountButton_Click", null!, null!);
                Pump();
            });
            Assert.Equal(2, rig.Passes.Count);
            Assert.Equal(
                new[]
                {
                    Lexicon.Get("connect.selector.switch_no_cache", ("email", AccountB)),
                    Lexicon.Get("connect.selector.refreshing_for_account", ("email", AccountB)),
                },
                said);

            rig.AddWanRow(SecondsOne, AccountB);
            var landed = Said(() =>
            {
                rig.Passes[1](RemotePassOutcome.Live);
                Pump();
            });
            Assert.Equal(new[] { Lexicon.Get("connect.selector.switch_landed_one", ("email", AccountB)) }, landed);
        });
    }

    /// <summary>
    /// A switch made while the previous account's pass is still running: it
    /// is not refused as "already running"; when that pass ends, its list is
    /// not shown or announced, and the chosen account's pass starts instead
    /// and lands naming it.
    /// </summary>
    [Fact]
    public void A_switch_during_the_previous_accounts_pass_fetches_the_chosen_account_when_it_ends()
    {
        OnStaThread(() =>
        {
            var rig = new Rig();
            var account = rig.Account(AccountA, 2);
            rig.AddWanRow(Shack, AccountA);
            Invoke(rig.Dialog, "RefreshRadiosList", true);
            Invoke(rig.Dialog, "StartRemoteFlow", false, false);
            Assert.Single(rig.Passes);

            rig.AccountWindow = _ => account.Email = AccountB;
            var saidOnReturn = Said(() => Invoke(rig.Dialog, "SwitchAccountButton_Click", null!, null!));

            Assert.DoesNotContain(Lexicon.Get("connect.selector.remote_already_running"), saidOnReturn);
            Assert.Single(rig.Passes);   // the old pass is still running

            var oldLanded = Said(() =>
            {
                rig.Passes[0](RemotePassOutcome.Live);
                Pump();
            });
            Assert.Equal(2, rig.Passes.Count);   // the chosen account's pass
            Assert.DoesNotContain(oldLanded, s => s.StartsWith("Remote loaded", StringComparison.Ordinal));

            // Live then: the local Bench, the first account's radio, and the
            // chosen account's one; the count is the chosen account's one.
            rig.AddWanRow(SecondsOne, AccountB);
            var newLanded = Said(() =>
            {
                rig.Passes[1](RemotePassOutcome.Live);
                Pump();
            });
            Assert.Equal(new[] { Lexicon.Get("connect.selector.switch_landed_one", ("email", AccountB)) }, newLanded);
        });
    }

    /// <summary>
    /// When only the shell-owned callback is wired, the picker still opens the
    /// accounts through it (the fallback), and the return still lands focus.
    /// </summary>
    [Fact]
    public void The_unowned_callback_is_only_a_fallback()
    {
        OnStaThread(() =>
        {
            var rig = new Rig(ownedCallback: false);
            rig.Account(AccountA, 2);
            int opened = 0;
            rig.UnownedAccountWindow = () => opened++;

            Invoke(rig.Dialog, "SwitchAccountButton_Click", null!, null!);

            Assert.Equal(1, opened);
            Assert.Equal(0, rig.List.SelectedIndex);
        });
    }

    /// <summary>
    /// The accounts window opened from Connect to Radio names Cancel as the
    /// way back there, keeping the word Cancel; opened from the menu it stays
    /// plain Cancel.
    /// </summary>
    [Fact]
    public void Cancel_says_it_goes_back_to_Connect_only_when_Connect_opened_the_window()
    {
        OnStaThread(() =>
        {
            Lexicon.Load(Lexicon.Partitions);

            var fromConnect = NewAccountWindow(out var cancel);
            fromConnect.ReturnsToConnect = true;
            string name = AutomationProperties.GetName(cancel);
            Assert.Equal(Lexicon.Get("connect.smartlink.account.cancel_back_to_connect_name"), name);
            Assert.Contains("Cancel", name);

            var fromMenu = NewAccountWindow(out var plain);
            fromMenu.ReturnsToConnect = false;
            Assert.Equal("Cancel", AutomationProperties.GetName(plain));
        });
    }

    // ------------------------------------------------------------------

    private static SmartLinkAccountDialog NewAccountWindow(out Button cancel)
    {
        var dialog = (SmartLinkAccountDialog)RuntimeHelpers.GetUninitializedObject(typeof(SmartLinkAccountDialog));
        cancel = new Button { Content = "_Cancel" };
        AutomationProperties.SetName(cancel, "Cancel");
        Assert.Null(PresentationSource.FromVisual(cancel));
        Put(dialog, "CancelButton", cancel);
        return dialog;
    }

    /// <summary>The picker, uninitialized, with unhosted controls and recording callbacks.</summary>
    private sealed class Rig
    {
        public RigSelectorDialog Dialog { get; }
        public ListBox List { get; } = new();
        public List<Action<RemotePassOutcome>> Passes { get; } = new();
        public Action<Window>? AccountWindow { get; set; }
        public Action? UnownedAccountWindow { get; set; }
        public Action? OnFetch { get; set; }
        private readonly List<RadioListItem> _rows = new();
        private readonly HashSet<string> _live = new(StringComparer.OrdinalIgnoreCase) { Bench };
        private readonly HashSet<string> _wanLive = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _listedBy = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>A SmartLink sighting whose list is current: no list
        /// recorded, so <c>StillCurrent</c> answers yes, as for any sighting
        /// nothing has superseded.</summary>
        private static readonly FlexBase.RigData CurrentSighting =
            (FlexBase.RigData)RuntimeHelpers.GetUninitializedObject(typeof(FlexBase.RigData));
        private AccountState? _account;

        public sealed class AccountState
        {
            public string Email { get; set; } = "";
            public int Count { get; set; }
        }

        public Rig(bool ownedCallback = true)
        {
            Lexicon.Load(Lexicon.Partitions);
            Assert.True(TestSettingsRoot.Isolated, "Refusing: " + TestSettingsRoot.Failure);

            Dialog = (RigSelectorDialog)RuntimeHelpers.GetUninitializedObject(typeof(RigSelectorDialog));
            var card = new NetworkIdentityCard();
            var button = new Button();
            var status = new TextBox();
            var path = new ComboBox();
            foreach (var c in new FrameworkElement[] { List, card, button, status, path })
                Assert.Null(PresentationSource.FromVisual(c));

            var dispatcherField = typeof(DispatcherObject).GetField("_dispatcher", Private);
            Assert.True(dispatcherField != null, "DispatcherObject._dispatcher is not where this test sets it.");
            dispatcherField!.SetValue(Dialog, Dispatcher.CurrentDispatcher);

            Put(Dialog, "RadiosBox", List);
            Put(Dialog, "IdentityCard", card);
            Put(Dialog, "PathCombo", path);
            Put(Dialog, "AccountButton", button);
            Put(Dialog, "AccountStatusText", status);
            Put(Dialog, "_radiosLock", new object());
            Put(Dialog, "_radiosList", _rows);
            Put(Dialog, "_sightingsRecorded", new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Bench, OldRow, Shack, SecondsOne, SecondsTwo });
            Put(Dialog, "_arrivalsAnnounced", new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            Put(Dialog, "_autoSelectAnnounced", new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            Put(Dialog, "_learnedPaths", new Dictionary<string, ConnectPathKind?>(StringComparer.OrdinalIgnoreCase) { [Bench] = null, [OldRow] = null, [Shack] = null, [SecondsOne] = null, [SecondsTwo] = null });
            // Which account's SmartLink list carried each radio, as FlexBase's
            // WAN bank would answer it; a local radio is carried by none.
            Put(Dialog, "_wanListedBy", new Func<string, string>(serial =>
                _listedBy.TryGetValue(serial ?? "", out var by) ? by : ""));
            Put(Dialog, "_pathAffordanceKey", "");
            Put(Dialog, "_localSettled", true);

            Action<Action<RemotePassOutcome>> start = done => { OnFetch?.Invoke(); Passes.Add(done); };
            Put(Dialog, "_callbacks", new RigSelectorCallbacks
            {
                StartLocalDiscovery = () => { },
                StartRemoteDiscovery = start,
                StartRemoteRefresh = start,
                RegisterRadioFound = _ => { },
                UnregisterRadioFound = () => { },
                SaveAutoConnectSettings = (_, _, _, _, _) => { },
                SaveGlobalAutoConnect = _ => { },
                CheckOtherAutoConnect = _ => (false, ""),
                // Into the same history the picker's own sentences reach, so
                // their order can be read in one place.
                ScreenReaderSpeak = (m, _) => ScreenReaderOutput.Speak(m, VerbosityLevel.Critical, false),
                GetRadioAvailability = serial => _wanLive.Contains(serial ?? "")
                    ? (false, true, CurrentSighting)
                    : (_live.Contains(serial ?? ""), false, null),
                GetSmartLinkAccountState = () => new SmartLinkAccountState
                {
                    Email = _account?.Email ?? "",
                    Count = _account?.Count ?? 0,
                },
                ShowSmartLinkAccountManagerOwnedBy = ownedCallback ? owner => AccountWindow?.Invoke(owner) : null,
                ShowSmartLinkAccountManager = () => UnownedAccountWindow?.Invoke(),
            });

            _rows.Add(new RadioListItem
            {
                Serial = Bench, Name = "Bench", ModelName = "FLEX-8600",
                RigData = null!, LanAvailable = true,
            });
            Invoke(Dialog, "RefreshRadiosList", true);
            List.SelectedIndex = -1;
            Assert.Single(List.Items.Cast<object>());
        }

        public AccountState Account(string email, int count) => _account = new AccountState { Email = email, Count = count };

        /// <summary>A radio reachable only over SmartLink, carried by
        /// <paramref name="listedBy"/>'s list.</summary>
        public void AddWanRow(string serial, string listedBy)
        {
            _wanLive.Add(serial);
            _listedBy[serial] = listedBy;
            _rows.Add(new RadioListItem
            {
                Serial = serial, Name = "Remote " + serial[^9..], ModelName = "FLEX-6400", RigData = null!,
                WanAvailable = true,
            });
        }

        public void AddOfflineRow(string serial) => _rows.Add(new RadioListItem
        {
            Serial = serial, Name = "Old", ModelName = "FLEX-6300", RigData = null!,
        });
    }

    private const string MarkerPrefix = "marker-1233 ";

    private static string Mark()
    {
        string marker = MarkerPrefix + Guid.NewGuid().ToString("N");
        ScreenReaderOutput.Speak(marker, VerbosityLevel.Critical, true);
        return marker;
    }

    /// <summary>What was said since <paramref name="marker"/>, oldest first, without any nested marker.</summary>
    private static List<string> SinceMark(string marker)
        => ScreenReaderOutput.RecentMessages.TakeWhile(m => m != marker).Reverse()
            .Where(m => !m.StartsWith(MarkerPrefix, StringComparison.Ordinal)).ToList();

    private static List<string> Said(Action press)
    {
        string marker = Mark();
        press();
        return SinceMark(marker);
    }

    /// <summary>Run what the picker queued on its dispatcher, as the accounts window's modal loop would.</summary>
    private static void Pump()
        => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);

    private static void Invoke(object target, string method, params object[] args) => Call(target, method, args);

    /// <summary>
    /// Call a private method: the overload with exactly as many parameters as
    /// arguments, else one whose remaining parameters are all optional, which
    /// get their defaults.
    /// </summary>
    private static object? Call(object target, string method, params object[] args)
    {
        var methods = target.GetType().GetMethods(Private).Where(x => x.Name == method).ToList();
        var m = methods.FirstOrDefault(x => x.GetParameters().Length == args.Length)
            ?? methods.FirstOrDefault(x => x.GetParameters().Length > args.Length
                && x.GetParameters().Skip(args.Length).All(p => p.IsOptional));
        Assert.True(m != null, target.GetType().Name + "." + method + " is not where this test calls it.");
        var full = args.Concat(m!.GetParameters().Skip(args.Length).Select(p => p.DefaultValue)).ToArray();
        return m.Invoke(target, full);
    }

    private static T Get<T>(object target, string field)
    {
        var f = target.GetType().GetField(field, Private);
        Assert.True(f != null, target.GetType().Name + "." + field + " is not where this test reads it.");
        return (T)f!.GetValue(target)!;
    }

    private static void Put(object target, string field, object value)
    {
        var f = target.GetType().GetField(field, Private);
        Assert.True(f != null, target.GetType().Name + "." + field + " is not where this test sets it.");
        f!.SetValue(target, value);
    }

    private static void OnStaThread(Action body)
    {
        Exception? failure = null;
        var verbosityWas = ScreenReaderOutput.CurrentVerbosity;
        var thread = new Thread(() =>
        {
            try
            {
                ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Terse;
                body();
            }
            catch (TargetInvocationException ex) { failure = ex.InnerException ?? ex; }
            catch (Exception ex) { failure = ex; }
            finally { ScreenReaderOutput.CurrentVerbosity = verbosityWas; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(20)), "The test thread did not finish.");
        if (failure != null) throw failure;
    }
}
