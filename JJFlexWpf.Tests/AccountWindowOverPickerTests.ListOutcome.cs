#nullable enable

using System.Linq;
using JJFlexWpf.Dialogs;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// #1387: Connect to Radio lands a SmartLink pass by what its list operation
/// found, not by whether a session is connected. A list that never came is
/// not live, says so once, and Enter looks again; a confirmed empty list is
/// live and says so once.
/// </summary>
/// <remarks>
/// Same desk safety as the rest of this class: the picker is an uninitialized
/// object with unhosted controls on a private STA thread, and the pass is the
/// test's own callback. No window is built.
/// </remarks>
public sealed partial class AccountWindowOverPickerTests
{
    /// <summary>
    /// The pass asked for the list and it never came (the session cycled and
    /// the fresh one stayed quiet). One sentence says so; the list is not
    /// live; and Enter on a radio starts a new pass instead of treating the
    /// absence as an answer. Until #1387 this pass landed Live: "Remote
    /// loaded. No radios online.", the list marked live, and Enter refused
    /// to look again.
    /// </summary>
    [Fact]
    public void A_list_that_never_came_is_not_live_says_so_once_and_Enter_looks_again()
    {
        OnStaThread(() =>
        {
            var rig = new Rig();
            rig.Account(AccountA, 1);
            Invoke(rig.Dialog, "StartRemoteFlow", false, true);
            Assert.Single(rig.Passes);

            var said = Said(() =>
            {
                rig.Passes[0](RemotePassOutcome.ListNotArrived);
                Pump();
            });

            Assert.Equal(new[] { Lexicon.Get("connect.selector.remote_list_not_arrived") }, said);
            Assert.False(Get<bool>(rig.Dialog, "_remoteListLive"));

            var row = rig.List.Items.OfType<RadioListItem>().First();
            bool looked = (bool)Call(rig.Dialog, "TryStartRemoteLookFor", row, null!, "Bench")!;
            Assert.True(looked, "Enter did not look again after a list that never came.");
            Assert.Equal(2, rig.Passes.Count);
        });
    }

    /// <summary>
    /// Control for the test above: the same pass landing with its list is
    /// live, and Enter treats an absence as the answer, starting no pass.
    /// </summary>
    [Fact]
    public void A_list_that_came_is_live_and_Enter_does_not_look_again()
    {
        OnStaThread(() =>
        {
            var rig = new Rig();
            rig.Account(AccountA, 1);
            Invoke(rig.Dialog, "StartRemoteFlow", false, true);

            Said(() =>
            {
                rig.Passes[0](RemotePassOutcome.Live);
                Pump();
            });

            Assert.True(Get<bool>(rig.Dialog, "_remoteListLive"));
            var row = rig.List.Items.OfType<RadioListItem>().First();
            bool looked = (bool)Call(rig.Dialog, "TryStartRemoteLookFor", row, null!, "Bench")!;
            Assert.False(looked);
            Assert.Single(rig.Passes);
        });
    }

    /// <summary>
    /// The account's list arrived empty: the list is live (an answer, not a
    /// failure), and exactly one sentence says the account has no radios,
    /// the words FlexBase.setupRemote used to say before the landing said
    /// "Remote loaded" over them as well.
    /// </summary>
    [Fact]
    public void A_confirmed_empty_list_is_live_and_said_once()
    {
        OnStaThread(() =>
        {
            var rig = new Rig();
            rig.Account(AccountA, 1);
            Invoke(rig.Dialog, "StartRemoteFlow", false, true);

            var said = Said(() =>
            {
                rig.Passes[0](RemotePassOutcome.LiveEmpty);
                Pump();
            });

            Assert.Equal(new[] { Lexicon.Get("connect.smartlink.no_radios") }, said);
            Assert.True(Get<bool>(rig.Dialog, "_remoteListLive"));
        });
    }

    /// <summary>
    /// A switch whose list arrived empty names the account once, with none of
    /// its radios online: the operation's answer, even while a row the list
    /// still shows was carried by that account's earlier list.
    /// </summary>
    [Fact]
    public void A_switch_whose_list_arrived_empty_names_the_account_once()
    {
        OnStaThread(() =>
        {
            var rig = new Rig();
            rig.Account(AccountB, 1);
            rig.AddWanRow(SecondsOne, AccountB);
            Invoke(rig.Dialog, "RefreshRadiosList", true);
            Invoke(rig.Dialog, "StartRemoteFlow", true, true, AccountB);

            var said = Said(() =>
            {
                rig.Passes[0](RemotePassOutcome.LiveEmpty);
                Pump();
            });

            Assert.Equal(new[] { Lexicon.Get("connect.selector.switch_landed_none", ("email", AccountB)) }, said);
            Assert.True(Get<bool>(rig.Dialog, "_remoteListLive"));
        });
    }
}
