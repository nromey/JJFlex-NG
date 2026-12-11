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
public sealed class AccountWindowOverPickerTests
{
    private const string Bench = "1234-5678-8600-1233";
    private const string OldRow = "1234-5678-6300-1233";
    private const string Shack = "1234-5678-6600-1233";
    private const string AccountA = "first-1233@example.invalid";
    private const string AccountB = "second-1233@example.invalid";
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
    /// account, never the plain "Remote loaded".
    /// </summary>
    [Fact]
    public void Choosing_another_account_repaints_lands_focus_then_fetches_and_names_it()
    {
        OnStaThread(() =>
        {
            var rig = new Rig();
            var account = rig.Account(AccountA, 2);
            // Two live radios, so the list's own auto-select of a lone live
            // radio cannot stand in for the focus landing this test pins.
            rig.AddLiveRow(Shack);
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
                rowsAtFetch = rig.List.Items.Count;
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
            Put(Dialog, "_sightingsRecorded", new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Bench, OldRow, Shack });
            Put(Dialog, "_arrivalsAnnounced", new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            Put(Dialog, "_autoSelectAnnounced", new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            Put(Dialog, "_learnedPaths", new Dictionary<string, ConnectPathKind?>(StringComparer.OrdinalIgnoreCase) { [Bench] = null, [OldRow] = null, [Shack] = null });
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
                GetRadioAvailability = serial => (_live.Contains(serial ?? ""), false, null),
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

        public void AddLiveRow(string serial)
        {
            _live.Add(serial);
            _rows.Add(new RadioListItem
            {
                Serial = serial, Name = "Shack", ModelName = "FLEX-6600", RigData = null!, LanAvailable = true,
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

    private static void Invoke(object target, string method, params object[] args)
    {
        var m = target.GetType().GetMethods(Private)
            .FirstOrDefault(x => x.Name == method && x.GetParameters().Length == args.Length);
        Assert.True(m != null, target.GetType().Name + "." + method + " is not where this test calls it.");
        m!.Invoke(target, args);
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
