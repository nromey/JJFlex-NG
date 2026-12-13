using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using JJTrace;
using Radios;

namespace JJFlexWpf.Dialogs
{
    /// <summary>
    /// Radio display data for the selector list.
    ///
    /// <para>A row is one RADIO, not one sighting. A radio that answers on the
    /// local network and through SmartLink gets a single row with a path
    /// affordance, never two rows: screen-reader users arrow this list, and two
    /// rows carrying the same nickname read as two radios.</para>
    /// </summary>
    public class RadioListItem : Radios.IRosterOrderKey, INotifyPropertyChanged
    {
        /// <summary>
        /// Raised for <see cref="DisplayText"/> by the list's refresh, so the
        /// row's printed text and its accessible name, both bound to it, follow
        /// the row (#1008). <see cref="DisplayText"/> is computed from a dozen
        /// fields that change in many places; the refresh is the one place
        /// every such change reaches the list, so it says so there.
        /// </summary>
        public event PropertyChangedEventHandler? PropertyChanged;

        /// <summary>The row's text may have changed: re-read it.</summary>
        internal void NotifyDisplayTextChanged() =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DisplayText)));

        public string Serial { get; set; } = "";

        /// <summary>The radio's name as OBSERVED — its own broadcast
        /// nickname, refreshed by discovery. Display prefers
        /// <see cref="UserLabel"/> when the operator chose one.</summary>
        public string Name { get; set; } = "";

        /// <summary>The operator's chosen name for this radio (roster fact,
        /// set in per-radio settings). A choice: discovery never overwrites
        /// it, and it wins the row text — the operator typed it deliberately
        /// and recently (task #75).</summary>
        public string UserLabel { get; set; } = "";

        public string ModelName { get; set; } = "";
        public bool AutoConnect { get; set; }
        public bool LowBW { get; set; }
        public object RigData { get; set; } = null!;

        /// <summary>Local discovery can see this radio right now.</summary>
        public bool LanAvailable { get; set; }

        /// <summary>A SmartLink list carries it, so the SmartLink leg is one a
        /// connect may try. Whether that list is still current is
        /// <see cref="WanUnconfirmed"/>'s question.</summary>
        public bool WanAvailable { get; set; }

        /// <summary>
        /// The SmartLink list that carried this radio is no longer the
        /// session's current knowledge, so the row shows the radio as LAST
        /// SEEN on SmartLink rather than online, and keeps it selectable
        /// (#619, Noel's ruling of 2026-09-30). Set and cleared only by the
        /// picker's sighting decision, <see cref="Radios.PickerSighting.Decide"/>:
        /// a sighting from a list that is no longer current sets it, and one
        /// from a current list clears it. The availability reconcile writes it
        /// too, through <see cref="Radios.PickerSighting.Reconcile"/>, from the
        /// list behind the WAN bank's answer: the bank keeps its entries across
        /// a drop, so its SmartLink answer is last seen whenever that list is
        /// no longer current (#619, Sol's review of L11). Until Track L12 the
        /// reconcile left this alone and wrote the bank's answer as a bare
        /// flag, which made a row fed only by the bank read online after a
        /// drop.
        /// </summary>
        public bool WanUnconfirmed { get; set; }

        /// <summary>
        /// The sighting whose SmartLink list this row's SmartLink half was
        /// last taken from, or null when no list has spoken for it in this
        /// picker. Kept apart from <see cref="RigData"/> because a
        /// dual-homed radio's rig data is refreshed by its LAN broadcast
        /// about once a second, and a LAN sighting says nothing about the
        /// SmartLink half. It is what the picker re-asks when a session
        /// signals that its lists may have stopped being current, so a
        /// SmartLink drop while the picker is open turns the rows it had
        /// taken as live into last seen (#619, Noel's ruling of 2026-09-30;
        /// Sol's review of L9). Written only through
        /// <see cref="Radios.PickerSighting.WanHalfSighting"/>.
        /// </summary>
        public object? WanSighting { get; set; }

        /// <summary>The row's availability facts, as the sighting decision
        /// reads them.</summary>
        public Radios.PickerRowPaths Paths =>
            new(LanAvailable, WanAvailable, WanUnconfirmed);

        /// <summary>Reachable by a path something confirms this moment. A row
        /// that is not live is a ROSTER row, or a last-seen one.</summary>
        public bool IsLive => Paths.IsLive;

        /// <summary>A connect has a leg to try: live, or last seen on
        /// SmartLink. Choosing a last-seen row starts a fresh connection
        /// attempt, because connecting is itself the check (Noel, 2026-09-30).</summary>
        public bool HasPathToTry => Paths.HasPathToTry;

        /// <summary>Answers on both paths, so the operator gets to choose.</summary>
        public bool DualHomed => LanAvailable && WanAvailable;

        /// <summary>
        /// Station names of the GUI clients the radio reports connected right
        /// now — "" for a client that has not asserted a name yet. Filled by
        /// live sightings only (both discovery channels carry it); roster and
        /// cached rows leave it empty, so a row that cannot know stays silent
        /// rather than claiming an empty radio (#394).
        /// </summary>
        public IReadOnlyList<string> GuiClientStations { get; set; } = Array.Empty<string>();

        /// <summary>
        /// The account a SmartLink connect to this row would actually route
        /// through, when that is NOT the account in play — empty otherwise,
        /// including for every row of the operator's own radios. Stamped per
        /// refresh from <see cref="Radios.FlexBase.AccountThatWillBroker"/>,
        /// the same resolver the wire and the connect announcement use (#401):
        /// two answers to "whose account is this" is the defect class that
        /// took a tester's radio off the air, so the row asks the one that
        /// already exists. Named only when foreign, per Noel's ruling — his
        /// own radios arrive on his own account, and a row that says so anyway
        /// spends speech answering a question nobody asked.
        /// </summary>
        public string BrokerAccount { get; set; } = "";

        /// <summary>
        /// Whether any source has actually DELIVERED this row's client list —
        /// a sighting event, or the WAN bank consulted at refresh. This flag
        /// is the boundary between two of the occupancy clause's three states:
        /// a delivered list speaks its count, zero included; an undelivered
        /// one says "client count unknown". Field-proven necessary on
        /// 2026-08-30 (trace 17:20, build 4.1.16.1736): presence pushes were
        /// being dropped with no intake, the row rendered live off the WAN
        /// bank's availability answer, and its empty default stations list
        /// meant nothing — with a zero-speaks clause and no flag, it would
        /// have claimed an empty radio while Don sat on it.
        /// </summary>
        public bool OccupancyKnown { get; set; }

        /// <summary>
        /// The row's occupancy clause, in three honest states. A LIVE row
        /// whose client list was delivered ALWAYS speaks a count, zero
        /// included — "online with 0 connected clients" — because silence is
        /// indistinguishable from a feature that is not working, and that
        /// ambiguity peaks at the worst possible moment: standing in front of
        /// a foreign radio deciding whether to key it. Noel, 2026-08-30,
        /// looking at his tester's row: "I'm not seeing that Don's connected
        /// or no one's connected." A live row whose source has NOT delivered
        /// says "client count unknown" — never a zero it cannot know. And a
        /// row that is not live says nothing, for the same honesty the
        /// negative WhereText states keep: no current knowledge, no claim
        /// (#394).
        /// </summary>
        public string OccupancyText =>
            !IsLive ? ""
            : OccupancyKnown ? Radios.OccupancyPhrase.RowSuffix(GuiClientStations)
            : Radios.OccupancyPhrase.UnknownSuffix();

        /// <summary>
        /// The operator's persisted, ordered chain of connection paths for
        /// this radio (<see cref="Radios.RadioConfig.PathChain"/>). Empty
        /// means no preference recorded — <see cref="EffectiveChain"/> then
        /// derives the order from availability, local first. This replaces
        /// the old session-only PreferRemotePath bool, which was erased on
        /// every discovery event and could not survive the selector closing,
        /// let alone the radio moving networks.
        /// </summary>
        public List<Radios.ConnectPathKind> PathChain { get; set; } = new();

        /// <summary>
        /// What this radio's connection history suggests, or null when it
        /// suggests nothing (task #79). Filled in once per row from
        /// <see cref="Radios.ConnectPathPolicy.LearnForRadioUsingSettings"/> — read from
        /// disk when the row is built, never per list refresh.
        ///
        /// <para>A PREFILL and nothing more. <see cref="EffectiveChain"/>
        /// consults it only when <see cref="PathChain"/> is empty, so a stored
        /// explicit choice is never influenced, reordered or overwritten by
        /// it. That precedence is enforced in one place, and tested there:
        /// see ConnectPathPolicy.Resolve.</para>
        /// </summary>
        public Radios.ConnectPathKind? LearnedPath { get; set; }

        /// <summary>True when the chain this row would walk was ordered by the
        /// learned trend rather than by a stored choice or the plain default.
        /// Drives the "learned" wording on the path affordance — a prefill the
        /// operator cannot see is a prefill they cannot disagree with.</summary>
        public bool ChainIsLearned =>
            (PathChain == null || PathChain.Count == 0) && LearnedPath.HasValue;

        /// <summary>
        /// The chain a connect actually walks. The precedence — stored choice,
        /// then learned trend, then derived default — lives in
        /// <see cref="Radios.ConnectPathPolicy.Resolve"/> so it is testable
        /// away from WPF; this property is only the row's view of it.
        /// </summary>
        public List<Radios.ConnectPathKind> EffectiveChain =>
            Radios.ConnectPathPolicy.Resolve(
                PathChain, LearnedPath, LanAvailable, WanAvailable, LastSeenRemote);

        /// <summary>
        /// The path a connect would take right now: the first chain entry
        /// that is currently available, or the chain head when nothing is
        /// (an offline row's answer is the story of what would be tried
        /// first). One source of truth for the connect code, the
        /// announcement, and the row text.
        /// </summary>
        public Radios.ConnectPathKind ChosenPath
        {
            get
            {
                foreach (var p in EffectiveChain)
                {
                    if (p == Radios.ConnectPathKind.Local && LanAvailable) return p;
                    if (p == Radios.ConnectPathKind.SmartLink && WanAvailable) return p;
                }
                return EffectiveChain[0];
            }
        }

        /// <summary>User-marked favorite; favorites sort to the top.</summary>
        public bool IsFavorite { get; set; }

        /// <summary>True for a roster row this install has seen before but
        /// nothing can see now.</summary>
        public bool KnownOffline => !IsLive;

        /// <summary>Last sighting arrived over SmartLink (roster rows only).</summary>
        public bool LastSeenRemote { get; set; }

        /// <summary>Pre-rendered spoken age ("last seen 3 days ago"), computed
        /// once when the roster loads. Recomputing it per read would make the
        /// row text drift minute by minute and force pointless list rebuilds.</summary>
        public string LastSeenText { get; set; } = "";

        /// <summary>SmartLink account that last listed this radio.</summary>
        public string LastSeenViaAccount { get; set; } = "";

        /// <summary>The operator's chosen account for this radio (sticky,
        /// context-menu-set). Empty means automatic.</summary>
        public string PreferredAccount { get; set; } = "";

        /// <summary>
        /// The saved account this radio belongs to by the connect's own plan
        /// (<see cref="Radios.FlexBase.RadioListAccountFor"/>): the account a
        /// connect would use, or, once every saved account's list has answered
        /// without the radio, the saved account the plan would otherwise sign
        /// in as. Stamped at roster paint outside the list lock. Empty when
        /// neither the chosen nor the last-seen account is saved here.
        /// </summary>
        /// <remarks>
        /// #405 repair one (Codex B1): this was the connect's answer alone,
        /// which is empty in both of those last two cases, so a radio every
        /// saved list had ruled out read as "neither account saved" and named
        /// the unsaved chosen account. Telling the two apart lives in Radios,
        /// beside the plan, not here.
        /// </remarks>
        public string ConnectAccount { get; set; } = "";

        /// <summary>
        /// True when <see cref="ConnectAccount"/> was named only because every
        /// saved account's list has answered without this radio
        /// (<see cref="Radios.FlexBase.RadioListAccountFor(string, out bool, System.Collections.Generic.IEnumerable{string})"/>).
        /// Stamped with it, outside the list lock.
        /// </summary>
        public bool EverySavedListRuledItOut { get; set; }

        /// <summary>
        /// True once <see cref="ConnectAccount"/> and
        /// <see cref="EverySavedListRuledItOut"/> have been asked of the
        /// connect's plan (the roster paint, a changed choice). Only these rows
        /// are asked again when the lists move; a row discovery alone made
        /// keeps the empty account it has always had.
        /// </summary>
        /// <remarks>#405 repair three (Codex, 2026-11-10).</remarks>
        public bool AccountAskedOfThePlan { get; set; }

        /// <summary>
        /// The row's account is a remembered one: every saved list has answered
        /// without the radio, and the account named is not the operator's
        /// choice, so it is the account the radio was last seen under. The row
        /// and Enter then say so, and never that the radio is registered to it
        /// or uses it, which no current list establishes.
        /// </summary>
        /// <remarks>
        /// #405 repair two (Codex, 2026-11-10). One answer, read by
        /// <see cref="WhereText"/> and by Enter. A chosen account keeps its own
        /// wording ("preferred account"), which claims only the choice.
        /// </remarks>
        public bool NamedFromHistoryOnly =>
            EverySavedListRuledItOut
            && !string.IsNullOrWhiteSpace(BoundAccount)
            && !string.Equals(BoundAccount, PreferredAccount, StringComparison.OrdinalIgnoreCase);

        /// <summary>Which account reaches this radio: the one a connect would
        /// use when the plan names one (#405, ruled by Noel 2026-11-08 J6 and
        /// 2026-11-09 J10: "the account connecting will actually use"), so a
        /// chosen account not saved on this computer gives way to a saved
        /// last-seen one; otherwise the choice if made, then the observation,
        /// as before. Empty when none exists — the
        /// preferred-account-for-new-connections covers that case at connect
        /// time.</summary>
        public string BoundAccount => AccountInPlay(ConnectAccount, PreferredAccount, LastSeenViaAccount);

        /// <summary>The rule behind <see cref="BoundAccount"/>, pure.</summary>
        internal static string AccountInPlay(string? connectAccount, string? preferred, string? lastSeen)
            => !string.IsNullOrWhiteSpace(connectAccount) ? connectAccount
                : !string.IsNullOrWhiteSpace(preferred) ? preferred
                : lastSeen ?? "";

        /// <summary>Whether a row bound to <paramref name="bound"/> belongs to
        /// another account than the one the selector is working with. Pure.</summary>
        internal static bool BoundElsewhere(string? bound, string? selectorAccount)
            => !string.IsNullOrWhiteSpace(bound)
               && !string.Equals(bound, selectorAccount, StringComparison.OrdinalIgnoreCase);

        /// <summary>True when this row is bound to an account other than
        /// the one the selector is working with (or bound while no account is
        /// chosen). Set at roster paint. The one case where the operator
        /// genuinely needs the owner named — and the case where Enter switches
        /// accounts instead of hunting the radio on one that can never list
        /// it.</summary>
        public bool ForeignAccount { get; set; }

        /// <summary>Row came from the cached per-account radio list — a fast
        /// paint, honest about its provenance, never a connect authority.</summary>
        public bool FromAccountCache { get; set; }

        /// <summary>Set while a SmartLink pass is running, so a cached row can
        /// say "refreshing" instead of pretending to be current.</summary>
        public bool RefreshInFlight { get; set; }

        /// <summary>
        /// Whether the SmartLink account this row is bound to has a live
        /// session right now — that is, whether anything is in a position to
        /// hear from this radio at all.
        ///
        /// <para><b>The third "we have not asked yet" (#340).</b>
        /// <see cref="DiscoverySettled"/> covers local discovery still warming
        /// up and <see cref="RefreshInFlight"/> covers a pass we started
        /// ourselves. Neither covers a radio that is only visible to an account
        /// whose session is not up: there the row was saying "not heard from",
        /// which asserts an absence nothing looked for. Noel heard exactly that
        /// about Don's 6300 on 2026-08-28 — seconds before picking the same row
        /// and connecting to it successfully.</para>
        ///
        /// <para>Stamped by the dialog on every refresh, beside
        /// <see cref="DiscoverySettled"/>, because only the dialog can see the
        /// session table. <b>Defaults to true</b> so a row built by any path
        /// that does not stamp it reads exactly as it did before.</para>
        /// </summary>
        public bool BoundAccountHasLiveSession { get; set; } = true;

        /// <summary>
        /// Whether a session for this row's bound account is on its way up
        /// right now — we have asked, and the answer has not arrived.
        ///
        /// <para><b>The state between the two states (#382).</b> Opening the
        /// picker now engages presence for account-bound rows, which takes a
        /// second or two of TLS and token work. Without a word for that window
        /// the row would render as
        /// <c>connect.row.account_not_signed_in</c> on its way to a verdict —
        /// true of the instant, and a flicker through exactly the sentence
        /// Noel read on 2026-08-29 and called wrong. Same shape as
        /// <see cref="RefreshInFlight"/> one level out: a pass WE started is
        /// not the radio going quiet, and a sign-in WE started is not an
        /// absence of sign-in.</para>
        ///
        /// <para>Stamped by the dialog on every refresh, and bounded — it goes
        /// false when the session comes up, and also when the settle window
        /// expires, so a session that can never connect stops claiming to be
        /// connecting and falls back to the honest "not signed in".
        /// <b>Defaults to false</b> so a row built by any path that does not
        /// stamp it reads exactly as it did before.</para>
        /// </summary>
        public bool BoundAccountSessionComingUp { get; set; }

        /// <summary>
        /// Whether SmartLink has ANSWERED without this radio: the lists that
        /// bear on it arrived on their sessions' live connections and none
        /// names it (<see cref="Radios.NetworkIdentityInfo.SmartLinkAnsweredWithout"/>,
        /// #398, repair three). Stamped by the dialog on every refresh from one
        /// reading of the session table. Only the Network identity card reads
        /// it. <b>Defaults to false</b>, so a row nothing has stamped says
        /// less, never a denial.
        /// </summary>
        /// <remarks>
        /// Replaces repair two's "any session live" stamp, which a connected
        /// session set before its first list had arrived, so the card denied
        /// a listing nothing had answered (Codex's re-check of repair two, B1).
        /// </remarks>
        public bool SmartLinkAnsweredWithoutIt { get; set; }

        /// <summary>
        /// Whether this row's bound account is signed in but SmartLink has not
        /// answered without the radio yet (#1059): the same answered-list fact
        /// the Network identity card reads (<see cref="SmartLinkAnsweredWithoutIt"/>),
        /// stamped by the dialog on every refresh. While it is true the row
        /// says "checking" rather than "not heard from", which would assert an
        /// absence nothing has answered (#340, #382). <b>Defaults to false</b>,
        /// so a row nothing has stamped reads as it did before.
        /// </summary>
        public bool BoundAccountListPending { get; set; }

        /// <summary>
        /// What the Network identity card may say about whether a SmartLink
        /// list carries this radio (#398, repairs two and three): whether that
        /// list is still current, whether the lists that bear on it have
        /// answered without it, and the row's own passes still running, read
        /// by the one rule in
        /// <see cref="Radios.NetworkIdentityInfo.PickerListingFor"/>.
        /// </summary>
        public Radios.PickerListing SmartLinkListing =>
            Radios.NetworkIdentityInfo.PickerListingFor(WanAvailable, WanUnconfirmed, DiscoverySettled, RefreshInFlight,
                SmartLinkAnsweredWithoutIt);

        /// <summary>
        /// Whether connecting to this row travels the SmartLink path.
        /// Derived from <see cref="ChosenPath"/>, never stored — and unlike
        /// the old derivation, the operator's stored chain is consulted for
        /// EVERY row, not only dual-homed ones. That was the heart of
        /// symptom 1: the preference only existed on a branch most radios
        /// never reached.
        /// </summary>
        public bool IsRemote => ChosenPath == Radios.ConnectPathKind.SmartLink;

        /// <summary>
        /// True once the first local discovery pass has settled. Until then a
        /// row that has not answered is UNKNOWN, not offline: UDP discovery
        /// takes a second or two to warm up, so the selector opens with every
        /// roster row looking absent. Stamped from the dialog's _localSettled
        /// on each refresh.
        /// </summary>
        public bool DiscoverySettled { get; set; }

        /// <summary>
        /// True when another row in the list shows the same model, so this row
        /// has to name its owning account to be told apart.
        ///
        /// <para>Noel read a DIFFERENT operator's FLEX-6300 as a stale copy of
        /// Don's on 2026-08-25, because two 6300s from two accounts render
        /// identically and neither carried a nickname he recognised. The row
        /// has always known its owning account; it just never said so unless
        /// <see cref="ForeignAccount"/> was set. Stamped by the list, not by
        /// the row — only the list can see the collision.</para>
        /// </summary>
        public bool ModelIsAmbiguous { get; set; }

        /// <summary>Where this radio is, in words. Row text and the accessible
        /// name are the same string — what a sighted user reads and what a
        /// screen reader says must not diverge.</summary>
        public string WhereText
        {
            get
            {
                // The positive states, to Noel's spec of 2026-08-30 (#391):
                // "on" plus the paths — BOTH paths when both answer — with the
                // brokering account named only when it is not the one in play.
                // The old dual wording added "using local network" here; his
                // spec sentence names both paths and no choice, so the chosen
                // leg now belongs to the path combo beside the list and to the
                // connect announcement ("Trying the local network"), not to a
                // clause paid for on every arrow keypress. The explicit
                // THAT-it-is-reachable word #391 found missing — "online" —
                // arrives in the occupancy clause that every live row now
                // carries ("online with 0 connected clients"), so a positive
                // row states its state rather than implying it by the absence
                // of bad news.
                if (DualHomed && !WanUnconfirmed)
                {
                    return string.IsNullOrWhiteSpace(BrokerAccount)
                        ? Lexicon.Get("connect.row.dual")
                        : Lexicon.Get("connect.row.dual_via", ("account", BrokerAccount));
                }
                if (LanAvailable) return Lexicon.Get("connect.row.local");

                // Last seen on SmartLink: the list that carried it is no
                // longer current, so the row does not say "on SmartLink" and
                // carries no occupancy clause, and Enter still tries it
                // (#619, Noel's ruling of 2026-09-30). At the operator's
                // verbosity, because Noel asked that terse be short.
                if (WanAvailable && WanUnconfirmed)
                {
                    return Radios.PickerSighting.LastSeenWhere(
                        BrokerAccount, Radios.ScreenReaderOutput.CurrentVerbosity);
                }
                if (WanAvailable)
                {
                    return string.IsNullOrWhiteSpace(BrokerAccount)
                        ? Lexicon.Get("connect.row.remote")
                        : Lexicon.Get("connect.row.remote_via", ("account", BrokerAccount));
                }

                // Nothing has answered YET is not the same as nothing is there.
                // Discovery needs a second or two, so until it settles this row
                // says so instead of asserting an absence it cannot know about.
                // Noel, 2026-08-17, landing on his own live radio and hearing it
                // called offline: "which isn't true."
                if (!DiscoverySettled) return Lexicon.Get("connect.row.checking");

                // A refresh WE started is not the radio going quiet. While one
                // is in flight the row says so instead of reporting an absence
                // it caused itself — the same provenance-over-verdict rule the
                // cached rows already follow, applied to the rows a session
                // teardown empties.
                if (RefreshInFlight && !FromAccountCache)
                {
                    return Lexicon.Get("connect.row.rechecking");
                }

                // Roster row. It does NOT say "offline": that asserts something
                // about the RADIO, and all we know is that we have not heard
                // from it. Don's rig was almost certainly powered up and on the
                // air while a row here called it offline; we had simply stopped
                // asking (#254, #259). Same class as the Fixer reporting "not
                // run" when it means "not measured" — the honest subject of
                // these sentences is us, not the equipment.
                var age = string.IsNullOrEmpty(LastSeenText)
                    ? ""
                    : Lexicon.Get("connect.row.age_suffix", ("lastSeenText", LastSeenText));

                // ...and one step further out than the two above (#340). Both
                // sentences below name an account, which is the admission that
                // this row's visibility runs through one. When that account has
                // no live session, nothing has asked and nothing could have
                // heard — so "not heard from" is a verdict on equipment we
                // never listened to. Say what is actually true: we are not
                // signed in there. That also tells the operator what Enter is
                // about to do, since Enter on a foreign row switches accounts.
                //
                // Guarded on the two account-naming branches only. A radio last
                // seen on the LAN and silent now WAS asked — discovery settled
                // and it did not answer — and must keep saying so.
                //
                // And not while a pass is in flight: a session coming up is
                // asking, and the cached branch below already says "refreshing"
                // for it. Claiming we are not signed in DURING the sign-in
                // would be the same error pointed the other way.
                // ...and the state between those two (#382). Presence is now
                // engaged when the picker OPENS onto an account-bound roster,
                // so between the ask and the answer this row is neither signed
                // in nor unasked. Saying "not signed in" here would be the same
                // error #340 removed, arriving one state earlier and lasting a
                // second or two — which is long enough for a screen reader to
                // read the whole row.
                //
                // Ahead of the not-signed-in branch and sharing its guards, so
                // there is exactly one place that decides between them.
                if (BoundAccountSessionComingUp
                    && !BoundAccountHasLiveSession
                    && !RefreshInFlight
                    && !string.IsNullOrWhiteSpace(BoundAccount)
                    && (ForeignAccount || FromAccountCache))
                {
                    // No age here on purpose. The sentence is about what is
                    // happening now and is about to be replaced; a stale
                    // "last seen 3 days ago" hung off the end of it is one
                    // clause the operator has to listen past twice.
                    return Lexicon.Get("connect.row.account_signing_in",
                        ("account", BoundAccount));
                }

                if (!BoundAccountHasLiveSession
                    && !RefreshInFlight
                    && !string.IsNullOrWhiteSpace(BoundAccount)
                    && (ForeignAccount || FromAccountCache))
                {
                    return Lexicon.Get("connect.row.account_not_signed_in",
                        ("account", BoundAccount), ("age", age));
                }

                // ...and one state later (#1059): signed in, but the lists that
                // bear on this radio have not answered yet (before a session's
                // first list, and after every reconnect until the new one
                // lands). The same answered-list fact the identity card reads,
                // so the row and the card cannot disagree. "Not heard from"
                // below would be a verdict nothing has given.
                if (BoundAccountListPending
                    && !string.IsNullOrWhiteSpace(BoundAccount)
                    && (ForeignAccount || FromAccountCache))
                {
                    return Lexicon.Get("connect.row.checking");
                }

                // Another account's radio — the only case where naming the
                // owner is load-bearing. Before this branch, a foreign radio
                // read as an anonymous remote row while the operator's own
                // radios got their account named: inverted relative to need.
                // A set preference is a choice and reads as one; a bare
                // observation reads as what it is.
                // The account named is the one a connect would use (#405 J10):
                // said as the chosen account when it is the chosen one, and as
                // registered to otherwise, which is the saved last-seen account
                // when the chosen one is not saved here.
                // ...except when every saved list has answered without the
                // radio: then the account is only where it was last known,
                // said in the cached rows' own words, never "registered to"
                // (#405 repair two).
                if (ForeignAccount && !string.IsNullOrWhiteSpace(BoundAccount))
                {
                    if (string.Equals(BoundAccount, PreferredAccount, StringComparison.OrdinalIgnoreCase))
                        return Lexicon.Get("connect.row.offline_preferred_account",
                            ("preferredAccount", BoundAccount), ("age", age));
                    if (NamedFromHistoryOnly)
                        return Lexicon.Get("connect.row.offline_last_known_for",
                            ("lastSeenViaAccount", BoundAccount), ("age", age),
                            ("refreshing", RefreshInFlight ? Lexicon.Get("connect.row.refreshing_suffix") : ""));
                    return Lexicon.Get("connect.row.offline_registered_to",
                        ("lastSeenViaAccount", BoundAccount), ("age", age));
                }

                if (FromAccountCache && !string.IsNullOrWhiteSpace(LastSeenViaAccount))
                {
                    var refreshing = RefreshInFlight ? Lexicon.Get("connect.row.refreshing_suffix") : "";
                    return Lexicon.Get("connect.row.offline_last_known_for",
                        ("lastSeenViaAccount", LastSeenViaAccount), ("age", age), ("refreshing", refreshing));
                }

                // 0.5c: LastSeenText carries its own "last seen" prefix, and
                // the old path wording repeated it ("last seen on the local
                // network, last seen 4 hours ago"). Fold path and age into one
                // sentence; an unknown age is omitted rather than spoken.
                // BOTH tokens are the past-tense ones. The local half already
                // had its own wording for this sentence ("on the local
                // network") while the remote half borrowed the LIVE state's
                // ("remote via SmartLink"), which reads perfectly on a live row
                // and produced "last seen remote via SmartLink" here. Read the
                // assembled sentence, not the source line.
                var path = (LastSeenRemote
                    ? Lexicon.Get("connect.row.last_seen_remote")
                    : Lexicon.Get("connect.row.last_seen_local"));
                var bareAge = LastSeenText.StartsWith("last seen ", StringComparison.OrdinalIgnoreCase)
                    ? LastSeenText.Substring("last seen ".Length)
                    : LastSeenText;
                return string.IsNullOrEmpty(bareAge) || bareAge == "unknown"
                    ? Lexicon.Get("connect.row.offline_last_seen", ("path", path))
                    : Lexicon.Get("connect.row.offline_last_seen_age",
                        ("path", path), ("bareAge", bareAge));
            }
        }

        /// <summary>
        /// A name field carries no usable name. Blank and the literal sentinel
        /// "Unknown" mean the same thing — the radio reports "Unknown" when it
        /// has none. Shared so every reader agrees: RowName did NOT know about
        /// the sentinel while DisplayText did, so a connect announced
        /// "Connecting to Unknown" for a radio the operator picked by name.
        /// </summary>
        public static bool NameIsMissing(string s) =>
            string.IsNullOrWhiteSpace(s)
            || string.Equals(s, "Unknown", StringComparison.OrdinalIgnoreCase);

        public string DisplayText
        {
            get
            {
                var fav = IsFavorite ? Lexicon.Get("connect.row.favorite_prefix") : "";
                var autoConn = AutoConnect ? Lexicon.Get("connect.row.autoconnect_marker") : "";
                var lbw = LowBW ? Lexicon.Get("connect.row.lowbw_marker") : "";
                // The operator's chosen label wins over the radio's broadcast
                // name — a choice outranks an observation (task #75).
                var shownName = !string.IsNullOrWhiteSpace(UserLabel) ? UserLabel : Name;
                var namePart = NameIsMissing(shownName) ? Lexicon.Get("connect.row.unnamed") : shownName;
                var modelPart = string.IsNullOrWhiteSpace(ModelName) || ModelName == "Unknown"
                    ? Lexicon.Get("connect.row.unknown_model") : ModelName;

                // Two rows, one model: name the owner. Without this, two
                // FLEX-6300s from two accounts are the same sentence twice, and
                // the operator has no way to tell which is theirs — Noel read a
                // stranger's as a stale copy of Don's on 2026-08-25.
                //
                // Only when the collision actually exists. Naming the account on
                // every row would spend a second of speech per arrow key to
                // answer a question nobody is asking on a one-radio list, which
                // is the friction tax this app exists to refuse.
                //
                // ...and not when the where-clause is already about to name the
                // same account ("on SmartLink via dbreda@example.com"): one
                // account, said once. A live foreign row disambiguates itself.
                bool whereNamesSameAccount =
                    !string.IsNullOrWhiteSpace(BrokerAccount)
                    && string.Equals(BrokerAccount, BoundAccount, StringComparison.OrdinalIgnoreCase);
                if (ModelIsAmbiguous && !string.IsNullOrWhiteSpace(BoundAccount) && !whereNamesSameAccount)
                {
                    modelPart = Lexicon.Get("connect.row.model_with_account",
                        ("modelPart", modelPart), ("account", BoundAccount));
                }

                // Source, not serial. Two radios that differ only by where they
                // are were indistinguishable by ear — an unnamed local rig and a
                // remote one read as near-identical rows of digits. The serial is
                // rarely what the user needs and never what they navigate by.
                return Lexicon.Get("connect.row.display",
                    ("fav", fav), ("autoConn", autoConn), ("lbw", lbw),
                    ("namePart", namePart), ("modelPart", modelPart), ("whereText", WhereText),
                    ("occupancy", OccupancyText));
            }
        }

        public override string ToString() => DisplayText;
    }

    /// <summary>
    /// Which SmartLink account the selector is working with, and how many are
    /// saved. Drives the account button's label, its accessible name, and the
    /// readable account line — one state, one helper, three surfaces.
    /// </summary>
    public sealed class SmartLinkAccountState
    {
        public int Count { get; set; }
        public string Email { get; set; } = "";
        public string FriendlyName { get; set; } = "";
    }

    /// <summary>
    /// Callbacks for the RigSelector dialog.
    /// </summary>
    public class RigSelectorCallbacks
    {
        /// <summary>Start local radio discovery.</summary>
        public required Action StartLocalDiscovery { get; init; }

        /// <summary>
        /// Re-raise RadioFound for radios discovery already found before this
        /// dialog existed. Optional: an older host that starts discovery only
        /// when the dialog opens has no backlog to replay.
        /// </summary>
        public Action? ReplayDiscoveredRadios { get; init; }

        /// <summary>
        /// Start remote (SmartLink) radio discovery. The callback fires when
        /// the pass completes, with how it ended: live, failed, or the
        /// operator cancelled sign-in (#1244; a Boolean could not tell the
        /// last two apart, so a cancel was answered as unreachable).
        /// </summary>
        public required Action<Action<RemotePassOutcome>> StartRemoteDiscovery { get; init; }

        /// <summary>Register for radio-found events. Action receives RadioListItem.</summary>
        public required Action<Action<RadioListItem>> RegisterRadioFound { get; init; }

        /// <summary>Unregister from radio-found events.</summary>
        public required Action UnregisterRadioFound { get; init; }

        /// <summary>Auto-connect serial from saved config (empty if none).</summary>
        public string AutoConnectSerial { get; init; } = "";

        /// <summary>Whether auto-connect is desired for the saved radio.</summary>
        public bool AutoConnectDesired { get; init; }

        /// <summary>Whether low bandwidth is set for the saved auto-connect radio.</summary>
        public bool AutoConnectLowBW { get; init; }

        /// <summary>Whether this is the initial startup (enables auto-connect timer).</summary>
        public bool IsInitialBringup { get; init; }

        /// <summary>Whether global auto-connect on startup is enabled.</summary>
        public bool GlobalAutoConnectEnabled { get; init; }

        /// <summary>Save auto-connect settings. Params: serial, radioName, isRemote, lowBW, enabled.</summary>
        public required Action<string, string, bool, bool, bool> SaveAutoConnectSettings { get; init; }

        /// <summary>Save global auto-connect on startup setting.</summary>
        public required Action<bool> SaveGlobalAutoConnect { get; init; }

        /// <summary>Check if a different radio has auto-connect enabled. Returns (hasOther, otherName).</summary>
        public required Func<string, (bool hasOther, string otherName)> CheckOtherAutoConnect { get; init; }

        /// <summary>Screen reader speak (message, interrupt).</summary>
        public Action<string, bool>? ScreenReaderSpeak { get; init; }

        /// <summary>Current SmartLink email for config saving.</summary>
        public string CurrentSmartLinkEmail { get; init; } = "";

        /// <summary>OpenParms for creating test FlexBase instances.</summary>
        public FlexBase.OpenParms? OpenParms { get; init; }

        /// <summary>
        /// Show a WinForms progress window for a SmartLink account pass, and
        /// return an action that closes it.
        /// </summary>
        /// <remarks>
        /// <para>Both arguments come from HERE because this dialog is the only
        /// thing that knows what the pass is: the finished status line, and the
        /// heartbeat to run while it works.</para>
        /// <para><b>The heartbeat argument is task #294.</b> The window used to
        /// take a message alone and work out its own subject by scraping the
        /// string for a "Connecting to " prefix — which made it believe it was
        /// connecting to a radio called "SmartLink". The progress heartbeat had
        /// to be gated off there rather than announce "Still connecting to
        /// radio." during an account refresh, so these passes ran for seconds in
        /// total silence, which to a blind operator is indistinguishable from a
        /// keypress that did nothing.</para>
        /// </remarks>
        public Func<string, ConnectWaitVoice?, Action>? ShowConnecting { get; init; }

        /// <summary>Open the SmartLink account manager to switch accounts.</summary>
        /// <remarks>
        /// The fallback only: the picker uses
        /// <see cref="ShowSmartLinkAccountManagerOwnedBy"/> when it is wired,
        /// because this one opens the window owned by the shell, beside the
        /// picker rather than over it (#1233).
        /// </remarks>
        public Action? ShowSmartLinkAccountManager { get; init; }

        /// <summary>
        /// Open the SmartLink account manager as a modal window OWNED BY the
        /// window passed in (the picker), and return when it closes (#1233).
        /// </summary>
        /// <remarks>
        /// Owned by the shell, the accounts window was a sibling of the picker:
        /// Windows did not know it belonged to the picker, so nothing kept it
        /// above the picker or tied activation to it, and a pass that ended
        /// while it was open could hand the picker the keyboard underneath it.
        /// </remarks>
        public Action<Window>? ShowSmartLinkAccountManagerOwnedBy { get; init; }

        /// <summary>
        /// Remote-first startup: the SmartLink account that will be used has
        /// asked for Remote discovery to begin the moment the selector opens,
        /// instead of waiting for the Remote button. Per-account, opt-in
        /// (SmartLinkAccount.AutoStartRemote). Local discovery still runs —
        /// this setting adds radios, it never subtracts.
        /// </summary>
        public bool AutoStartRemote { get; init; }

        /// <summary>
        /// Refresh the remote radio list by cycling the SmartLink session
        /// (the server sends the list once per session, so a real refresh
        /// needs a fresh one). When wired, the Remote button morphs into
        /// "Refresh Remote List" after a successful remote pass.
        /// </summary>
        /// <remarks>Its callback answers as <see cref="StartRemoteDiscovery"/>'s does.</remarks>
        public Action<Action<RemotePassOutcome>>? StartRemoteRefresh { get; init; }

        /// <summary>Register for radio-removed events (serial, name) — WAN radios that vanished from a fresh list.</summary>
        public Action<Action<string, string>>? RegisterRadioRemoved { get; init; }

        /// <summary>Unregister from radio-removed events.</summary>
        public Action? UnregisterRadioRemoved { get; init; }

        /// <summary>
        /// Which paths currently reach this radio. Asked after a radio-removed
        /// event, because the event says a radio left without saying WHICH home
        /// it left — a dual-homed radio dropping off the LAN is still perfectly
        /// reachable over SmartLink and must not be announced as gone.
        /// <para><c>wanSighting</c> is the list behind the SmartLink answer
        /// (<see cref="FlexBase.RadioAvailability(string, out FlexBase.RigData)"/>),
        /// so the picker can tell a radio online over SmartLink from one only
        /// last seen there. Every row write from this answer goes through
        /// <see cref="Radios.PickerSighting.Reconcile"/>, which asks it (#619).</para>
        /// </summary>
        public Func<string, (bool lan, bool wan, FlexBase.RigData? wanSighting)>? GetRadioAvailability { get; init; }

        /// <summary>
        /// Live SmartLink account state (saved count plus the account that would
        /// actually be used). Read fresh rather than captured at construction —
        /// the account manager can change it while the selector is open.
        /// </summary>
        public Func<SmartLinkAccountState>? GetSmartLinkAccountState { get; init; }

        /// <summary>
        /// The app's current rig object, for the network identity card in the
        /// detail area (QB Track L). Read fresh on every refresh — the app can
        /// dispose and recreate its rig while the selector is open. Null or a
        /// not-yet-connected rig is the normal pre-connect state; the card says
        /// "No radio connected" rather than going blank.
        /// </summary>
        public Func<FlexBase?>? GetCurrentRig { get; init; }

        /// <summary>
        /// Set the session-only SmartLink account override (the "Use Now"
        /// machinery). Phase 2 row activation uses this to switch to a row's
        /// bound account without touching the saved default — the sticky
        /// per-radio answer is PreferredAccount, never the app default.
        /// </summary>
        public Action<string>? SetSessionAccount { get; init; }

        /// <summary>
        /// Hold a SmartLink presence session open for every saved account that
        /// can sign in silently (#382). Idempotent and cheap to re-call.
        ///
        /// <para><b>The dialog decides WHETHER; this does the deed.</b> The
        /// condition is the roster — at least one row whose visibility runs
        /// through a SmartLink account — and it lives here rather than in the
        /// radio layer because only the picker can see the painted list.</para>
        ///
        /// <para>Optional, so a host that has no presence layer (or a test)
        /// simply never engages and every row reads exactly as it did
        /// before.</para>
        /// </summary>
        public Action? EngageSmartLinkPresence { get; init; }
    }

    public partial class RigSelectorDialog : JJFlexDialog
    {
        // Part of the connect, so no open and close tones (#821, Noel
        // 2026-10-25: "I'd silence the radio list and the searching list").
        protected internal override bool PlaysOpenCloseTones => false;

        // Lexicon-backed, so no longer const: a const must be a compile-time
        // literal and Lexicon.Get is resolved at run time.
        private static string MustSelect => Lexicon.Get("connect.selector.must_select");

        private static string SelectRadioTitle => Lexicon.Get("connect.selector.select_radio_title");

        /// <summary>
        /// How long the empty-list announcement waits for discovery to land.
        /// The old 500ms lost the race constantly: "no radios found yet" would
        /// finish speaking just as the first radio appeared, so the dialog's
        /// last word contradicted its own contents. Announce only if the list
        /// is STILL empty after discovery has had a real chance.
        /// </summary>
        private const int DiscoverySettleMs = 2500;

        private readonly RigSelectorCallbacks _callbacks;
        private readonly List<RadioListItem> _radiosList = new();
        private readonly object _radiosLock = new();
        private readonly DispatcherTimer _autoConnectTimer;

        /// <summary>Serials whose sighting has already been written this session.
        /// A LAN radio re-announces about once a second and the roster stamp is
        /// read once per launch — one write per radio per open is plenty.</summary>
        private readonly HashSet<string> _sightingsRecorded = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// True while the picker has taken a radio as live. Set by a live
        /// sighting; recomputed from the rows when a SmartLink drop turns
        /// rows last seen (<see cref="ReassessWanRows"/>), because its
        /// readers — the opening pass's settle wait and summary line, and the
        /// empty-list line — all ask "is anything live", and a row the
        /// picker has just withdrawn as history is not.
        /// </summary>
        private bool _anyLiveRadioSeen;

        /// <summary>The coordinator this picker subscribed to for list
        /// currency, kept so Closing unsubscribes from the same instance.</summary>
        private readonly Radios.SmartLink.SmartLinkSessionCoordinator _listCurrencySource;

        /// <summary>Guards the Shift+Tab focus redirect against re-entering
        /// itself if the item container cannot be realized.</summary>
        private bool _redirectingFocusToRow;

        /// <summary>
        /// The selected radio data, or null if cancelled.
        /// </summary>
        public object? SelectedRigData { get; private set; }

        /// <summary>
        /// The serial number of the selected radio, or null if cancelled.
        /// </summary>
        public string? SelectedSerial { get; private set; }

        /// <summary>
        /// Whether low bandwidth was selected for the connection.
        /// </summary>
        public bool SelectedLowBW { get; private set; }

        /// <summary>
        /// Whether the selected radio is a remote (SmartLink) radio.
        /// </summary>
        public bool SelectedIsRemote { get; private set; }

        /// <summary>
        /// True when the chosen leg IS the SmartLink leg, so the connect layer
        /// must resolve the WAN identity for it rather than settling for the
        /// LAN object of a dual-homed radio. Leg identity, nothing more.
        ///
        /// <para><b>It used to mean something else, and the difference cost an
        /// evening (task #284).</b> This was
        /// <c>remote &amp;&amp; (forced || radio.LanAvailable)</c> — so the
        /// fact that the radio was ALSO on the local network is what turned a
        /// preference into a compulsion. The trace then carried
        /// <c>forced=False</c> and <c>forceWanPath=True</c> one line apart,
        /// both true, in two different vocabularies. Whether fallback is
        /// allowed is <see cref="SelectedPathForced"/>'s question and only
        /// ever was; this flag answers "which identity does THIS leg
        /// resolve", and the answer does not depend on what else is
        /// reachable.</para>
        /// </summary>
        public bool SelectedPreferRemotePath { get; private set; }

        /// <summary>
        /// The chain entries remaining AFTER the chosen path — what the
        /// connect layer walks when the chosen path fails, announcing each
        /// move. Empty for a forced connect: force-remote is test equipment
        /// and a silent fallback would invalidate a hole-punch test by
        /// succeeding over the wrong path.
        /// </summary>
        public List<ConnectPathKind> SelectedFallbackPaths { get; private set; } = new();

        /// <summary>True when the operator forced this connect's path from
        /// the context menu — this path only, no fallback, prompt-if-needed.</summary>
        public bool SelectedPathForced { get; private set; }

        /// <summary>
        /// The sentence this dialog spoke as it handed the connect on: the
        /// radio named, and the leg about to be tried.
        /// </summary>
        /// <remarks>
        /// Published so the connecting window can carry the same words in its
        /// own opening line. That utterance is made one statement before this
        /// dialog closes, and a screen reader flushes its queue on a window
        /// change, so it cannot be relied on to arrive — see task #93 and
        /// globals.PendingDisconnectLead, which is the same pattern pointing the
        /// other way. It is the literal string rather than the ingredients on
        /// purpose: two places composing "the same" sentence is how they end up
        /// disagreeing.
        /// </remarks>
        public string SelectedConnectingLine { get; private set; } = "";

        public RigSelectorDialog(RigSelectorCallbacks callbacks)
        {
            _callbacks = callbacks ?? throw new ArgumentNullException(nameof(callbacks));

            InitializeComponent();

            // Reflect the saved setting without firing Checked/Unchecked --
            // otherwise opening the selector announces "Auto-connect on
            // startup enabled" as if the user had just toggled it.
            _suppressGlobalAutoConnectEvent = true;
            GlobalAutoConnectCheckbox.IsChecked = callbacks.GlobalAutoConnectEnabled;
            _suppressGlobalAutoConnectEvent = false;

            UpdateAccountAffordances();

            // Network identity card (QB Track L). The card describes the rig
            // this app currently holds — before a connect that reads as
            // "No radio connected", which is the honest answer. A separate
            // event subscription (not a change to the selection handler) keeps
            // it current as the user moves through the list, and re-resolving
            // the rig on each refresh also picks up connects/disconnects that
            // happen while the selector is open.
            RefreshIdentityCard();
            RadiosBox.SelectionChanged += (_, _) => RefreshIdentityCard();

            // Set up auto-connect timer
            _autoConnectTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(1)
            };
            _autoConnectTimer.Tick += AutoConnectTimer_Tick;

            // Paint the known-radios roster BEFORE discovery starts. An install
            // that has met a radio before should never show an empty box while
            // UDP discovery warms up; the rows say "offline" until something
            // proves otherwise, which is honest and immediately speakable.
            PaintRoster(CurrentAccountEmail());

            // Restore the Network Identity panel to however the operator left
            // it. Collapsed by default - see the XAML for why.
            try
            {
                IdentityExpander.IsExpanded = AudioOutputConfig.GetNetworkIdentityExpanded();
                IdentityExpander.Expanded += (_, _) =>
                    AudioOutputConfig.SetNetworkIdentityExpanded(true);
                IdentityExpander.Collapsed += (_, _) =>
                    AudioOutputConfig.SetNetworkIdentityExpanded(false);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.WriteLine(
                    $"RigSelector: identity expander state: {ex.Message}");
            }

            // Register for radio discovery events
            _callbacks.RegisterRadioFound(OnRadioFound);
            _callbacks.RegisterRadioRemoved?.Invoke(OnRadioRemoved);

            // A SmartLink drop raises no sighting, so without this a row taken
            // as live from the last list kept reading online, and stayed an
            // auto-connect candidate, for as long as the picker was open
            // (#619, Sol's review of L9). Subscribed before the replay below,
            // so a drop landing during the opening pass is not missed.
            _listCurrencySource = Radios.SmartLink.SmartLinkServices.Coordinator;
            _listCurrencySource.SessionListCurrencyMayHaveChanged += OnWanListCurrencyMayHaveChanged;
            // ...and a list arriving, so a list that answers without the
            // highlighted radio reaches the identity card even when no row
            // changes (#398, repair three).
            _listCurrencySource.SessionRadioListReceived += OnWanListReceived;

            // Collect the backlog FIRST. Discovery now runs before this dialog
            // is created, so that the operator meets a settled list instead of
            // listening to one assemble itself - which means we subscribed too
            // late to have heard about anything found during that window.
            //
            // Without this the rows would sit at "checking" until the radios
            // happened to re-announce, and the churn we just moved out of the
            // way would walk straight back in.
            _callbacks.ReplayDiscoveredRadios?.Invoke();

            // Keep discovery running while the picker is open - a radio powered
            // on now should still appear.
            _callbacks.StartLocalDiscovery();

            // An EMPTY focused ListBox with TabNavigation="Once" can swallow
            // Tab outright — WPF tries to move into the (nonexistent) items
            // and goes nowhere. Don hit this live on 2026-08-06: selector open
            // at startup, no radios found yet, Tab dead, couldn't reach the
            // Remote button without the mouse. When the list is empty, route
            // Tab out explicitly in the right direction.
            RadiosBox.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == System.Windows.Input.Key.Tab && RadiosBox.Items.Count == 0)
                {
                    var direction =
                        (System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Shift) != 0
                            ? System.Windows.Input.FocusNavigationDirection.Previous
                            : System.Windows.Input.FocusNavigationDirection.Next;
                    e.Handled = true;
                    RadiosBox.MoveFocus(new System.Windows.Input.TraversalRequest(direction));
                }
                // The single-radio auto-select announcement has promised
                // "Press Enter to connect" since it shipped, but no Enter
                // handler ever existed — Enter on the list did nothing, and
                // if focus was actually sitting on a button (where WPF's
                // focus-restore drops it after the connecting window closes),
                // Enter clicked THAT button instead. Noel hit exactly that on
                // 2026-08-06 (trace 164250): his first "connect" press
                // re-fired Remote discovery. Make the spoken promise true.
                else if (e.Key == System.Windows.Input.Key.Enter
                         && GetSelectedRadio() is RadioListItem selected)
                {
                    e.Handled = true;
                    DoConnect(selected);
                }
                // Phase 0.5e (2026-08-10): Shift+F10 must open the row menu.
                // The automatic route never engaged — the keypress fell all
                // the way through to DefWindowProc, which popped the window's
                // SYSTEM menu instead (Noel's "system tree"). Whether WPF's
                // WM_CONTEXTMENU handling or the WinForms-pumped modal loop
                // eats it is moot from up here: PreviewKeyDown tunnels in
                // before either layer, so opening the menu deliberately makes
                // Shift+F10 and the Applications key one door by construction.
                // F10 arrives as Key.System with SystemKey carrying the real
                // key — checking e.Key == F10 alone silently never matches.
                else if (e.Key == System.Windows.Input.Key.Apps
                         || (e.Key == System.Windows.Input.Key.System
                             && e.SystemKey == System.Windows.Input.Key.F10
                             && (System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Shift) != 0))
                {
                    e.Handled = true;
                    OpenRadioContextMenuFromKeyboard();
                }
                // Task #98: Delete removes the selected radio. THE key, not
                // just a menu item — the roster held five entries including two
                // pieces of test junk, and the only way to be rid of any of
                // them was to hand-edit AppData, which is not something a blind
                // operator should ever be asked to do. Delete is where every
                // list in Windows puts this, so it needs no menu hunting.
                //
                // Safe as a bare keypress because it opens a confirmation whose
                // default scope deletes nothing, and because an accidental
                // removal of a real radio is self-healing: a radio that is
                // online gets re-discovered, settings and all.
                else if (e.Key == System.Windows.Input.Key.Delete
                         && GetSelectedRadio() is RadioListItem toRemove)
                {
                    e.Handled = true;
                    RemoveRadio(toRemove);
                }
            };

            // Shift+Tab out of the radio list, handled at the WINDOW.
            //
            // The list is TabNavigation="Once" — a navigation group — so WPF
            // resolves Previous inside it, finds nothing before the list's
            // contents, and stops instead of escaping to the window's Cycle.
            // Focusing an item rather than the container did not help; nor did
            // routing MoveFocus(Last) from the ListBox's own PreviewKeyDown,
            // which is why this lives on the window, where the key cannot be
            // swallowed by the group first.
            //
            // The destination is NAMED rather than navigated to. MoveFocus
            // depends on the same tab-order resolution that is failing, so
            // asking for "Last" is asking the broken thing for an answer.
            // IdentityExpander is the final tab stop by construction — the last
            // element in the Grid.
            //
            // *** THIS WAS DELETED ONCE. DO NOT DELETE IT AGAIN. ***
            // Commit 808127d8 (2026-08-18) removed it, asserting "Shift+Tab
            // from the radio list worked natively" and that Cycle on the window
            // already wraps at both ends. That assertion was WRONG, and it was
            // never tested — it was reasoning from the framework's documented
            // behaviour rather than from a keypress. Noel confirmed at the
            // keyboard on 2026-08-19: with this handler gone, Shift+Tab from
            // the list does nothing and says nothing, while forward Tab works.
            // Cycle does wrap at the window level; it never gets the chance,
            // because the navigation group resolves the key first and stops.
            //
            // Restored 2026-08-19 as attempt five, and the only one grounded in
            // an observation rather than a theory. If you are about to remove
            // this because the framework "should" handle it: press the key
            // first. See task #89.
            PreviewKeyDown += (_, e) =>
            {
                if (e.Key != System.Windows.Input.Key.Tab) return;
                if ((System.Windows.Input.Keyboard.Modifiers
                     & System.Windows.Input.ModifierKeys.Shift) == 0) return;
                if (!RadiosBox.IsKeyboardFocusWithin) return;

                e.Handled = true;
                // Focus the Expander's HEADER, not the Expander itself.
                //
                // Found by Noel at the keyboard 2026-08-19, immediately after
                // the Shift+Tab restore above started working: landing on the
                // expander was SILENT when collapsed, and Space did not toggle
                // it (Enter did). One cause, two symptoms — see ExpanderFocus,
                // which now owns the fix for every expander in the app. This
                // dialog and ScreenFieldsPanel had each derived it separately
                // without knowing about the other (task #105).
                bool got = ExpanderFocus.FocusHeader(IdentityExpander);
                JJTrace.Tracing.TraceLine(
                    $"RigSelector: Shift+Tab from list -> IdentityExpander focus={got}",
                    System.Diagnostics.TraceLevel.Info);
            };

            // Announce an empty list only after discovery has had a real chance.
            // Also force keyboard focus to the ListBox so Tab works even when empty.
            Loaded += async (_, _) =>
            {
                // Ensure the empty ListBox is keyboard-focusable immediately
                RadiosBox.Focus();
                System.Windows.Input.Keyboard.Focus(RadiosBox);

                var deadline = DateTime.UtcNow.AddMilliseconds(DiscoverySettleMs);
                while (DateTime.UtcNow < deadline && !_anyLiveRadioSeen)
                {
                    await System.Threading.Tasks.Task.Delay(200);
                }

                _localSettled = true;

                // Re-render now that "checking" has an answer. Without this the
                // rows keep saying "checking" for as long as the picker is open,
                // because nothing else necessarily triggers a refresh once
                // discovery goes quiet.
                //
                // Reorder here: this is the END OF THE OPENING PASS, which is
                // one of the operator-initiated moments Noel's 2026-08-05
                // ordering rule was actually about. Every later background
                // arrival appends instead (#254).
                RefreshRadiosList(reorder: true);

                // A connect already started (an auto-connect, or an operator
                // faster than the settle window): the pass's progress lines
                // would only talk over it (#775). A line queued BEFORE the
                // connect is retired by its own condition; see
                // PickerOpeningPassSpeech.
                if (_openingPass.ConnectStarted) return;

                // A radio landed inside the window — its own arrival speech and
                // the auto-select line already told the user the interesting
                // part. The loaded-state line queues behind it (interrupt:
                // false), and its wording admits local never really finishes:
                // VITA discovery keeps listening the whole time the picker is
                // open, so "loaded" alone would quietly become a lie.
                if (_anyLiveRadioSeen)
                {
                    AnnounceLoadedState(
                        Lexicon.Get("connect.selector.local_loaded_terse"),
                        Lexicon.Get("connect.selector.local_loaded_chatty"));
                    return;
                }

                // "Press Remote" would be stale advice while remote-first
                // startup is already running Remote for the user.
                if (_remoteDiscoveryInFlight) return;

                AnnounceNothingLive();
            };

            // #382: the roster is on screen and it contains rows whose
            // visibility runs through a SmartLink account. Ask those accounts.
            //
            // Separate from the settle handler above, and deliberately NOT
            // behind its 2.5-second local wait: the sessions take longer to come
            // up than local discovery takes to settle, so anything spent waiting
            // here is added straight onto how long a remote row reads as
            // unknown. Background priority so the window paints and announces
            // itself first — engaging is not worth a frame of the operator's
            // arrival.
            Loaded += (_, _) => Dispatcher.BeginInvoke(new Action(() =>
            {
                EngagePresenceForAccountBoundRoster();
                _ = WatchPresenceSettleAsync();
            }), DispatcherPriority.Background);

            // Phase 1: on-demand loaded-state query. An announcement is a
            // one-shot — if the screen reader was mid-sentence or the operator
            // alt-tabbed, it is gone, and they are back to inferring state
            // from list contents. F2 answers "which halves have loaded?" at
            // the moment the operator actually has the question.
            PreviewKeyDown += (_, e) =>
            {
                if (e.Key == System.Windows.Input.Key.F2)
                {
                    e.Handled = true;
                    SpeakLoadedState();
                }
            };

            // Remote-first startup: the account in use asked, ONCE and in
            // Settings, for the remote list to be fetched whenever this picker
            // opens. That is a standing instruction, not a request made now —
            // so the pass runs as background work and is treated as such.
            //
            // Task #85: this chain is why a purely LOCAL connect narrated
            // SmartLink. It spoke "Starting remote radios for your account",
            // then "Connecting to SmartLink as <email>", then put a window
            // titled "Connecting to SmartLink..." over the radio list the
            // operator had just arrived at. Every word of that is true and
            // none of it was asked for at that moment.
            //
            // The window was the loudest of the three, and for a reason worth
            // recording: an arriving window's title is announced by
            // definition, while the two utterances immediately before it sat
            // in a speech queue that the same window's arrival FLUSHES. So the
            // one part of the chain guaranteed to be heard was the part
            // nobody chose the wording of.
            if (callbacks.AutoStartRemote)
            {
                Loaded += (_, _) => Dispatcher.BeginInvoke(new Action(() =>
                {
                    Tracing.TraceLine(
                        "RigSelector: AutoStartRemote pass beginning — background, not operator-initiated",
                        System.Diagnostics.TraceLevel.Info);
                    Radios.ScreenReaderOutput.Speak(
                        Lexicon.Get("connect.selector.autostart_remote"),
                        Radios.VerbosityLevel.Diagnostic, false);
                    StartRemoteFlow(operatorInitiated: false);
                }), DispatcherPriority.Background);
            }

            // Start auto-connect timer if appropriate
            if (callbacks.IsInitialBringup &&
                callbacks.GlobalAutoConnectEnabled &&
                !string.IsNullOrEmpty(callbacks.AutoConnectSerial) &&
                callbacks.AutoConnectDesired)
            {
                _autoConnectTimer.Start();
            }
        }

        // ------------------------------------------------------------------
        // Known-radios roster
        // ------------------------------------------------------------------

        /// <summary>
        /// Load every radio this install has met and put it in the list as an
        /// offline row. Discovery upgrades rows to live as it finds them; it
        /// never has to invent them.
        /// </summary>
        private void PaintRoster(string accountEmail)
        {
            List<KnownRadioEntry> known;
            try
            {
                known = KnownRadioRoster.Load(accountEmail);
            }
            catch (Exception ex)
            {
                // A roster that cannot be read is a missing convenience, never a
                // reason the picker fails to open.
                System.Diagnostics.Trace.WriteLine($"RigSelector.PaintRoster: {ex.Message}");
                return;
            }

            // Ask the history what it suggests for each known radio BEFORE
            // taking _radiosLock: this reads one JSON file per radio, and
            // file IO under the list lock is what the discovery path is
            // careful to avoid. Memoized, so a re-paint costs nothing.
            var learnedBySerial = new Dictionary<string, ConnectPathKind?>(
                StringComparer.OrdinalIgnoreCase);
            // The account a connect would use, per radio (#405 J10), asked here
            // for the same reason: it reads the radio's record and the held
            // sessions, and its own remarks say to ask it outside any list lock.
            var connectBySerial = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            // And whether that account is only remembered (#405 repair two).
            var ruledOutBySerial = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var k in known)
            {
                if (!string.IsNullOrWhiteSpace(k.Serial))
                {
                    learnedBySerial[k.Serial] = LearnedPathFor(k.Serial);
                    connectBySerial[k.Serial] = Radios.FlexBase.RadioListAccountFor(k.Serial, out bool ruledOut);
                    if (ruledOut) ruledOutBySerial.Add(k.Serial);
                }
            }

            bool changed = false;
            lock (_radiosLock)
            {
                foreach (var k in known)
                {
                    ConnectPathKind? learned = null;
                    if (!string.IsNullOrWhiteSpace(k.Serial))
                        learnedBySerial.TryGetValue(k.Serial, out learned);

                    string connect = !string.IsNullOrWhiteSpace(k.Serial)
                        && connectBySerial.TryGetValue(k.Serial, out var planned) ? planned : "";
                    bool ruledOutEverywhere = !string.IsNullOrWhiteSpace(k.Serial)
                        && ruledOutBySerial.Contains(k.Serial);

                    var existing = _radiosList.FirstOrDefault(
                        r => string.Equals(r.Serial, k.Serial, StringComparison.OrdinalIgnoreCase));
                    // Foreign by the account a connect would use (#405 J10),
                    // the same answer BoundAccount gives, so the row names the
                    // account Enter will switch to.
                    bool foreign = RadioListItem.BoundElsewhere(
                        RadioListItem.AccountInPlay(connect, k.PreferredAccount, k.LastSeenViaAccount), accountEmail);

                    if (existing != null)
                    {
                        // UNION, not exclusion: a row discovery already claimed
                        // still receives the roster's operator-owned facts —
                        // the chosen name, the favorite flag, the account
                        // choice, the path chain. Before this, every roster
                        // fact silently lost to a discovery fact for exactly
                        // the radios that were present (Root B).
                        existing.UserLabel = k.UserNickname;
                        existing.IsFavorite = k.IsFavorite;
                        existing.PreferredAccount = k.PreferredAccount;
                        existing.ConnectAccount = connect;
                        existing.EverySavedListRuledItOut = ruledOutEverywhere;
                        existing.AccountAskedOfThePlan = !string.IsNullOrWhiteSpace(k.Serial);
                        existing.PathChain = k.PathChain ?? new List<ConnectPathKind>();
                        existing.LearnedPath = learned;
                        existing.ForeignAccount = foreign;
                        changed = true;
                        continue;
                    }

                    _radiosList.Add(new RadioListItem
                    {
                        Serial = k.Serial,
                        Name = k.Nickname,
                        UserLabel = k.UserNickname,
                        ModelName = k.Model,
                        IsFavorite = k.IsFavorite,
                        PathChain = k.PathChain ?? new List<ConnectPathKind>(),
                        LearnedPath = learned,
                        LastSeenRemote = k.LastSeenRemote,
                        LastSeenText = KnownRadioRoster.DescribeAge(k.LastSeenUtc),
                        LastSeenViaAccount = k.LastSeenViaAccount,
                        PreferredAccount = k.PreferredAccount,
                        ConnectAccount = connect,
                        EverySavedListRuledItOut = ruledOutEverywhere,
                        AccountAskedOfThePlan = !string.IsNullOrWhiteSpace(k.Serial),
                        FromAccountCache = k.InAccountCache,
                        // Bound to some other account than the one in play (or
                        // bound while no account is chosen) — the row names
                        // its owner, and Enter switches instead of hunting.
                        // The operator's preference outranks the observation.
                        ForeignAccount = foreign,
                        AutoConnect = _callbacks.AutoConnectSerial == k.Serial && _callbacks.AutoConnectDesired,
                        LowBW = _callbacks.AutoConnectSerial == k.Serial && _callbacks.AutoConnectLowBW,
                    });
                    changed = true;
                }
            }

            // Reorder: painting the roster is either the dialog opening or an
            // account switch, and both are moments the operator asked for a
            // fresh list (#254).
            if (changed) RefreshRadiosList(reorder: true);
        }

        /// <summary>
        /// Drop every roster row that no live sighting has claimed, so a fresh
        /// paint for a different account does not stack one account's history on
        /// top of another's.
        /// </summary>
        private void ClearOfflineRows()
        {
            lock (_radiosLock)
            {
                _radiosList.RemoveAll(r => !r.IsLive);
            }
        }

        private int LiveCount()
        {
            lock (_radiosLock) { return _radiosList.Count(r => r.IsLive); }
        }

        /// <summary>True once the initial local-discovery settle window has
        /// elapsed (or a live radio arrived sooner). Local discovery keeps
        /// listening for as long as the picker is open — this marks "the first
        /// wave is in," not "local is done."</summary>
        private bool _localSettled;

        /// <summary>
        /// The opening pass's progress lines, and whether they are still worth
        /// saying (#775). Once a connect has started from this picker they say
        /// nothing: the radio was already found and chosen, and "Local
        /// connection list loaded, still listening" spoken over the connect
        /// tells the operator nothing they can act on. That holds for a line
        /// not yet said AND for one already queued, which the speech arbiter
        /// would otherwise rescue and say after the connect's own sentence.
        /// Marked at the top of <see cref="CompleteConnect"/>, the one place
        /// every connect from the picker passes.
        /// </summary>
        private readonly Radios.PickerOpeningPassSpeech _openingPass = new();

        /// <summary>
        /// Loaded-state announcements, Terse-gated, never interrupting: they
        /// queue behind whatever arrival or delta speech is already going out,
        /// which is the ordering requirement — a state line that clobbers the
        /// delta line would trade one lie for another. Each carries the
        /// opening pass's condition, so a connect retires it (#775).
        /// </summary>
        private void AnnounceLoadedState(string terse, string chatty)
        {
            var text = Radios.ScreenReaderOutput.CurrentVerbosity == Radios.VerbosityLevel.Chatty
                ? chatty : terse;
            _openingPass.Say(text);
        }

        /// <summary>
        /// F2: speak which halves of the roster have loaded, on demand.
        /// User-initiated, so it interrupts and bypasses the verbosity gate —
        /// a deliberate question deserves an answer even with speech turned
        /// down.
        /// </summary>
        private void SpeakLoadedState()
        {
            string local = (_localSettled ? Lexicon.Get("connect.selector.f2_local_loaded") : Lexicon.Get("connect.selector.f2_local_loading"));
            // The presence branch is #382's half of this answer. Without it F2
            // says "Remote not loaded" during the very seconds the app is
            // signing in to load it — a one-shot row reading is easy to miss,
            // and F2 is where an operator goes when they did. Below the
            // in-flight pass, above the settled answers: an explicit pass is
            // the louder fact when both are true.
            string remote = _remoteDiscoveryInFlight
                ? Lexicon.Get("connect.selector.f2_remote_loading")
                : PresenceStillSettling() && !_remoteListLive
                    ? Lexicon.Get("connect.selector.f2_remote_signing_in")
                    : _remoteListLive
                        ? Lexicon.Get("connect.selector.f2_remote_loaded")
                        : Lexicon.Get("connect.selector.f2_remote_not_loaded");
            int live = LiveCount();
            string count = (live == 1 ? Lexicon.Get("connect.selector.f2_count_one",
                ("live", live)) : Lexicon.Get("connect.selector.f2_count_many",
                ("live", live)));
            _callbacks.ScreenReaderSpeak?.Invoke(
                Lexicon.Get("connect.selector.f2_summary",
                    ("local", local), ("remote", remote), ("count", count)), true);
        }

        /// <summary>
        /// Focus belongs on the radio list, always.
        ///
        /// The base implementation walks tab order and takes the first
        /// focusable element, which happens to be the list today and would stop
        /// being so the moment anything focusable is added above it. On
        /// 2026-08-18 the operator arrived on the network identity card at the
        /// very bottom of the dialog instead - a fallback WPF chose because the
        /// window had not been activated when focus was first set. Naming the
        /// target removes both the fragility and the fallback.
        /// </summary>
        protected override void FocusFirstControl()
        {
            if (RadiosBox == null)
            {
                base.FocusFirstControl();
                return;
            }

            // Delegate to FocusRadioList, which lands on the ListBoxITEM rather
            // than the bare container - see its own summary for why that
            // matters to Enter and to focus-restore.
            //
            // The first version of this override focused the container
            // directly and reintroduced two problems that method already
            // solved. One of them was new: with TabNavigation="Once" on the
            // list, Shift+Tab from the CONTAINER resolves inside the group,
            // finds nothing before it, and stops dead - so the operator could
            // not wrap backwards to the end of the dialog, which is where the
            // Network Identity expander now lives. Reported 2026-08-18.
            FocusRadioList();
        }

        private void AnnounceNothingLive()
        {
            int known;
            lock (_radiosLock) { known = _radiosList.Count; }

            // Report the ACTIVITY, not a conclusion.
            //
            // This used to say "No radios online yet ... all offline". It fires
            // when the settle window expires having seen nothing - but that
            // window is a guess about how long discovery usually takes, and a
            // radio arriving a second later made the dialog correct itself out
            // loud: "all offline" followed immediately by "1 radio online".
            //
            // The branch above already knows better. Its comment says local
            // discovery "never really finishes: VITA discovery keeps listening
            // the whole time the picker is open, so 'loaded' alone would
            // quietly become a lie." Same lie, different sentence - there is no
            // instant at which "all offline" is a settled fact, so we must not
            // speak as though there were. Same fix as the per-row "checking"
            // state on 2026-08-17.
            if (known == 0)
            {
                AnnounceLoadedState(
                    Lexicon.Get("connect.selector.discovering_terse"),
                    Lexicon.Get("connect.selector.discovering_none_chatty"));
                return;
            }

            AnnounceLoadedState(
                Lexicon.Get("connect.selector.discovering_terse"),
                (known == 1 ? Lexicon.Get("connect.selector.discovering_known_chatty_one",
                    ("known", known)) : Lexicon.Get("connect.selector.discovering_known_chatty_many",
                    ("known", known))));
        }

        // ------------------------------------------------------------------
        // Learned connection path (task #79)
        // ------------------------------------------------------------------

        /// <summary>
        /// Learned-path answers already worked out this picker session, keyed
        /// by serial. A LAN radio re-announces itself about once a second, so
        /// without a memo the trend lookup would re-read a JSON file per radio
        /// per packet — and read it on the discovery thread at that.
        ///
        /// <para>Caching for the life of the dialog is safe because the input
        /// only changes when a connect is recorded, and a connect closes this
        /// dialog.</para>
        /// </summary>
        private readonly Dictionary<string, ConnectPathKind?> _learnedPaths
            = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>What this radio's connection history suggests, memoized.
        /// Null for an unknown serial, an unreadable store, or no trend.</summary>
        private ConnectPathKind? LearnedPathFor(string serial)
        {
            if (string.IsNullOrWhiteSpace(serial)) return null;
            lock (_learnedPaths)
            {
                if (_learnedPaths.TryGetValue(serial, out var cached)) return cached;
            }
            // ...UsingSettings, so the operator's own threshold applies and the
            // off switch actually switches it off (task #102).
            var learned = ConnectPathPolicy.LearnForRadioUsingSettings(serial);
            lock (_learnedPaths) { _learnedPaths[serial] = learned; }
            return learned;
        }

        // ------------------------------------------------------------------
        // Discovery
        // ------------------------------------------------------------------

        /// <summary>
        /// A SmartLink session says its lists may have stopped being current
        /// (<see cref="Radios.SmartLink.SmartLinkSessionCoordinator.SessionListCurrencyMayHaveChanged"/>).
        /// Raised on the transport's, the monitor's or a caller's thread, so
        /// this only queues the re-ask on the dispatcher and returns: it never
        /// waits on the list lock or the window from a SmartLink thread, the
        /// same reason the owner's gate is never held across the UI.
        /// </summary>
        private void OnWanListCurrencyMayHaveChanged(object? sender, Radios.SmartLink.IWanSessionOwner session)
            => QueueSessionReask(nameof(OnWanListCurrencyMayHaveChanged));

        /// <summary>
        /// A SmartLink session accepted a radio list (#398, repair three). A
        /// list that answers WITHOUT the highlighted radio changes no row, so
        /// no sighting or removal repaints the identity card, which would go
        /// on saying SmartLink had not been checked. Raised on the SmartLink
        /// receive thread; queues the same re-ask as a currency change.
        /// </summary>
        private void OnWanListReceived(object? sender, Radios.SmartLink.SessionRadioListEventArgs e)
            => QueueSessionReask(nameof(OnWanListReceived));

        /// <summary>
        /// Queue one <see cref="ReassessWanRows"/> on the dispatcher. Every
        /// session event that arrives while one is already queued shares it:
        /// the re-ask reads the session table when it RUNS, so one pass
        /// answers them all. Never waits on the list lock or the window from
        /// a SmartLink thread.
        /// </summary>
        private void QueueSessionReask(string from)
        {
            if (System.Threading.Interlocked.Exchange(ref _sessionReaskQueued, 1) == 1) return;
            try { Dispatcher.BeginInvoke(new Action(ReassessWanRows)); }
            catch (Exception ex)
            {
                System.Threading.Interlocked.Exchange(ref _sessionReaskQueued, 0);
                Tracing.TraceLine($"RigSelector.{from}: {ex.Message}",
                    System.Diagnostics.TraceLevel.Warning);
            }
        }

        /// <summary>Set while a <see cref="ReassessWanRows"/> is queued and not yet running.</summary>
        private int _sessionReaskQueued;

        /// <summary>
        /// Re-ask every row's SmartLink half through
        /// <see cref="Radios.PickerSighting.Reassess"/>: a row taken as live
        /// from a list that is no longer current becomes last seen — not
        /// live, so not an auto-connect candidate and no occupancy read as
        /// online — and keeps its SmartLink leg, so Enter still starts a
        /// connect (#619, Noel's ruling of 2026-09-30; Sol's review of L9).
        /// Nothing is spoken: the row's words change, which is what the ruling
        /// asks for. It comes back live only when a sighting from a current
        /// list arrives, through <see cref="OnRadioFound"/>.
        /// </summary>
        /// <remarks>
        /// <para><b>The live flag is recomputed here, not left latched.</b>
        /// Its readers are the opening pass — whose wait ends early and
        /// whose closing line says "loaded" when it is set, and "nothing
        /// online" otherwise — and the empty-list line. All of them ask
        /// whether anything is live. A drop inside the opening pass that
        /// withdraws the only live row must let that pass end on the true
        /// line, not on one from evidence just declared history. It is only
        /// recomputed when something was withdrawn, and the next live
        /// sighting sets it again.</para>
        /// <para>The arrival memo is deliberately NOT cleared: a SmartLink
        /// reconnect would otherwise re-announce every radio on the account
        /// as arriving, and the radio did not go anywhere we know of.</para>
        /// <para><b>It repaints even when nothing was withdrawn</b> (#398,
        /// repair three, Codex's re-check of repair two, B1). Rows also carry
        /// what the session table said at the last refresh (the identity
        /// card's answered-list stamp), and a session that disconnects, goes,
        /// or answers changes that whether or not any row had a live SmartLink
        /// half to withdraw. Until then this returned early on no withdrawals,
        /// so the card went on denying a listing after the last session had
        /// gone, for as long as the picker stayed open. The repaint goes
        /// through <see cref="RefreshRadiosList"/>, and so through the card's
        /// own guard: a reader inside the card is not moved, and the held-back
        /// text is shown when they leave.</para>
        /// </remarks>
        private void ReassessWanRows()
        {
            System.Threading.Interlocked.Exchange(ref _sessionReaskQueued, 0);
            var withdrawn = new List<string>();
            lock (_radiosLock)
            {
                foreach (var row in _radiosList)
                {
                    var outcome = Radios.PickerSighting.Reassess(row.Paths, row.WanSighting);
                    if (outcome.Treatment != Radios.PickerSightingTreatment.LastSeen) continue;
                    row.WanAvailable = outcome.Paths.Wan;
                    row.WanUnconfirmed = outcome.Paths.WanUnconfirmed;
                    withdrawn.Add(row.Serial);
                }
                if (withdrawn.Count > 0)
                    _anyLiveRadioSeen = _radiosList.Any(r => r.IsLive);
            }
            if (withdrawn.Count == 0)
            {
                RefreshRadiosList();
                return;
            }

            Tracing.TraceLine(
                $"RigSelector.ReassessWanRows: {string.Join(", ", withdrawn)} came from a SmartLink list that is no longer current — shown as last seen and still selectable, no longer an auto-connect candidate (Noel 2026-09-30)",
                System.Diagnostics.TraceLevel.Info);
            RefreshRadiosList();
            SyncPathAffordance();
        }

        private void OnRadioFound(RadioListItem radio)
        {
            // Apply saved auto-connect state
            if (_callbacks.AutoConnectSerial == radio.Serial)
            {
                radio.AutoConnect = _callbacks.AutoConnectDesired;
                radio.LowBW = _callbacks.AutoConnectLowBW;
            }

            // Ask the history what it suggests BEFORE taking _radiosLock. This
            // runs on the discovery thread; the memo makes it one file read per
            // radio per session, and the lock stays free of IO either way.
            radio.LearnedPath = LearnedPathFor(radio.Serial);

            // Did this radio just BECOME reachable? That is the event worth a
            // word — task #254's other half. A background arrival no longer
            // rearranges the list under a keyboard user, so if it said nothing
            // either the operator would have no way to learn a radio had turned
            // up. The announcement was always the useful part of the event; the
            // reordering never was.
            bool arrived;

            // ***** IS THIS SIGHTING STILL NEWS ABOUT NOW? (#619) *****
            //
            // The live treatment is: the row rewritten as reachable,
            // _anyLiveRadioSeen set, the connecting window closed because
            // "radios have arrived", the sighting recorded to the roster, and
            // an arrival possibly announced. A SmartLink sighting speaks for
            // the server list it came from, and that list can stop being the
            // session's current knowledge — a redial, the transport dying, the
            // operator disconnecting. Sol's review of Track L7 traced that
            // window to this handler, and his review of L8 found the replay
            // this dialog asks for on opening raising held SmartLink rows with
            // no list at all, so a dropped session's rows opened as online.
            //
            // So the decision asks the sighting itself, at the moment it
            // decides, inside the lock the row write takes — through
            // PickerSighting.Decide, which the suite holds without a window.
            // Noel ruled on 2026-09-30 what a sighting from a list that is no
            // longer current does: the radio is shown as LAST SEEN, not
            // online, and stays selectable, because connecting is itself the
            // check. It gets none of the live treatment. A LAN sighting
            // carries no SmartLink list and is always live.
            //
            // The trace is written after the lock is released: no file IO
            // under _radiosLock, which the UI thread also takes.
            var sighting = radio.RigData as Radios.FlexBase.RigData;
            Radios.PickerSightingOutcome outcome;

            lock (_radiosLock)
            {
                int existing = _radiosList.FindIndex(r => r.Serial == radio.Serial);
                var row = existing >= 0 ? _radiosList[existing] : null;
                // The row's SmartLink half is vouched for by the list it was
                // last taken from, which for a dual-homed row is not the rig
                // data a LAN broadcast keeps refreshing (Track L11).
                outcome = Radios.PickerSighting.Decide(
                    radio.RigData, radio.LanAvailable, radio.WanAvailable,
                    row?.Paths, row?.WanSighting ?? row?.RigData);
                arrived = outcome.Arrived;

                if (outcome.TakenAsLive)
                {
                    _anyLiveRadioSeen = true;

                    // Update IN PLACE, never remove-then-append and never swap
                    // the object out. A LAN radio re-announces itself roughly
                    // once a second; appending moved it to the bottom of the
                    // list on every packet, so the list silently reordered
                    // under the user between the moment a screen reader
                    // announced a row and the moment they pressed Enter on it.
                    // Noel hit exactly that on 2026-08-05: arrowed to Don's
                    // 6300inshack, pressed Enter, connected to his own 8600.
                    //
                    // Keeping the same object also protects state the
                    // discovery event knows nothing about — the favorite flag,
                    // the operator's chosen connection path, the roster's
                    // last-seen wording.
                    if (row != null)
                    {
                        row.Name = radio.Name;
                        row.ModelName = radio.ModelName;
                        row.RigData = radio.RigData;
                        row.LanAvailable = outcome.Paths.Lan;
                        row.WanAvailable = outcome.Paths.Wan;
                        row.WanUnconfirmed = outcome.Paths.WanUnconfirmed;
                        row.WanSighting = Radios.PickerSighting.WanHalfSighting(radio.RigData, row.WanSighting);
                        row.GuiClientStations = radio.GuiClientStations;
                        // A sighting always carries the radio's current client
                        // list (both discovery channels parse gui_client_*), so
                        // arriving here IS delivery — the row may now speak a
                        // count, zero included, instead of "client count unknown".
                        row.OccupancyKnown = true;
                        row.AutoConnect = radio.AutoConnect;
                        row.LowBW = radio.LowBW;
                        row.FromAccountCache = false;
                        row.RefreshInFlight = false;
                        row.LearnedPath = radio.LearnedPath;
                        // Note what is deliberately NOT touched: UserLabel,
                        // IsFavorite, PreferredAccount, PathChain — the
                        // operator-owned facts a discovery event knows nothing
                        // about. The old code cleared the path preference here
                        // whenever the radio was not dual-homed, which erased the
                        // choice for exactly the radios it mattered most for.
                    }
                    else
                    {
                        // A radio with no roster row has never been seen on this
                        // install, so it cannot be a favorite. Reading the
                        // favorite flag from disk here would put file IO under
                        // this lock on the discovery thread for no possible gain.
                        radio.WanUnconfirmed = outcome.Paths.WanUnconfirmed;
                        radio.WanSighting = Radios.PickerSighting.WanHalfSighting(radio.RigData, null);
                        _radiosList.Add(radio);
                    }
                }
                else if (outcome.Treatment == Radios.PickerSightingTreatment.LastSeen)
                {
                    // Last seen, and still selectable. The row keeps the
                    // sighting's rig data so Enter has something to connect
                    // with — unless the row is live some other way, in which
                    // case what it already holds is the better handle. Nothing
                    // here is local evidence, so the local flag stays the row's.
                    if (row != null)
                    {
                        bool rowWasLive = row.IsLive;
                        row.WanAvailable = outcome.Paths.Wan;
                        row.WanUnconfirmed = outcome.Paths.WanUnconfirmed;
                        row.WanSighting = Radios.PickerSighting.WanHalfSighting(radio.RigData, row.WanSighting);
                        if (row.RigData == null || !rowWasLive) row.RigData = radio.RigData;
                    }
                    else
                    {
                        radio.LanAvailable = outcome.Paths.Lan;
                        radio.WanAvailable = outcome.Paths.Wan;
                        radio.WanUnconfirmed = outcome.Paths.WanUnconfirmed;
                        radio.WanSighting = Radios.PickerSighting.WanHalfSighting(radio.RigData, null);
                        // The client list is the last list's, not a delivery
                        // about now; the row is not live, so it speaks none.
                        radio.OccupancyKnown = false;
                        _radiosList.Add(radio);
                    }
                }
            }

            if (!outcome.TakenAsLive)
            {
                Tracing.TraceLine(
                    outcome.Treatment == Radios.PickerSightingTreatment.Ignored
                        ? $"RigSelector.OnRadioFound: {radio.Serial} arrived from {sighting?.Origin}, which is no longer that session's current knowledge, and a current list already vouches for the row — left as it is"
                        : $"RigSelector.OnRadioFound: {radio.Serial} arrived from {sighting?.Origin}, which is no longer that session's current knowledge — shown as last seen and still selectable, not as a live sighting: no arrival, the connecting window left open (Noel 2026-09-30)",
                    System.Diagnostics.TraceLevel.Info);
                if (outcome.Treatment == Radios.PickerSightingTreatment.LastSeen)
                {
                    // Repaint only: the row has to show, and nothing here
                    // closes the connecting window or speaks.
                    Dispatcher.Invoke(() =>
                    {
                        RefreshRadiosList();
                        SyncPathAffordance();
                    });
                }
                return;
            }

            RecordSightingOnce(radio);

            Dispatcher.Invoke(() =>
            {
                // Close the connecting window — radios have arrived
                if (_closeConnecting != null)
                {
                    _closeConnecting();
                    _closeConnecting = null;

                    // Reclaim focus from the closing connecting form. List
                    // first so FocusRadioList has an item container to land on.
                    RefreshRadiosList();
                    FocusRadioList();
                }

                RefreshRadiosList();
                SyncPathAffordance();

                // ***** ASK AGAIN AT THE LAST INSTANT (#619) *****
                //
                // The row decision above asked whether the sighting's list
                // was current, on the discovery thread; this runs a dispatch
                // later, and a redial or a transport death can land in
                // between. Noel ruled on 2026-09-30: ask again here, on the
                // dispatcher, immediately before speaking, and say nothing if
                // the answer is no. The owner's gate is deliberately NOT held
                // across the UI to close the rest — that risks freezing the
                // connection behind a busy window, which an earlier round
                // rejected. The remainder, the distance from this check to
                // the next line, is accepted by that ruling.
                if (!Radios.PickerSighting.MayAnnounceArrival(radio.RigData))
                {
                    Tracing.TraceLine(
                        $"RigSelector.OnRadioFound: {radio.Serial}'s list from {sighting?.Origin} stopped being current before its arrival could be spoken — not announced (Noel 2026-09-30)",
                        System.Diagnostics.TraceLevel.Info);
                    return;
                }
                AnnounceArrival(radio, arrived);
            });
        }

        /// <summary>Serials whose arrival has already been spoken, so a radio
        /// that flaps does not narrate every packet. Cleared for a serial when
        /// it goes quiet again, so a genuine return is announced.</summary>
        private readonly HashSet<string> _arrivalsAnnounced =
            new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Radios whose "selected, press Enter to connect" line has
        /// already been spoken this session.</summary>
        private readonly HashSet<string> _autoSelectAnnounced =
            new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Say that a radio turned up — once, and only when nothing else is
        /// already saying it.
        /// </summary>
        /// <remarks>
        /// Three gates, and each closes a burst this dialog has actually
        /// produced:
        ///
        /// <para>NOT DURING THE OPENING PASS. Every roster row flips to live
        /// inside the first couple of seconds, so this would be one utterance
        /// per radio at the exact moment the operator is trying to hear the
        /// dialog announce itself. The opening has its own single summary line.</para>
        ///
        /// <para>NOT DURING A REMOTE PASS. The pass ends with one line naming
        /// the count; per-row arrivals on top of it is the same fact N+1 times,
        /// and it is half of how one keypress produced six announcements in
        /// under 700 ms from two threads (2026-08-25 capture).</para>
        ///
        /// <para>ONCE PER RADIO. A radio at the edge of range can appear and
        /// vanish repeatedly, and narrating each transition would be worse than
        /// silence.</para>
        ///
        /// <para>Queued, never interrupting: this is background news, and the
        /// operator may be mid-row-read. #85's rule — a pass the operator did
        /// not initiate must not take the foreground.</para>
        /// </remarks>
        private void AnnounceArrival(RadioListItem radio, bool arrived)
        {
            if (!arrived) return;
            if (!_localSettled) return;
            if (_remoteDiscoveryInFlight) return;
            if (string.IsNullOrWhiteSpace(radio.Serial)) return;
            lock (_arrivalsAnnounced)
            {
                if (!_arrivalsAnnounced.Add(radio.Serial)) return;
            }

            RadioListItem? row;
            lock (_radiosLock)
            {
                row = _radiosList.FirstOrDefault(r =>
                    string.Equals(r.Serial, radio.Serial, StringComparison.OrdinalIgnoreCase));
            }
            if (row == null) return;

            // WITH THE NEW COUNT (#555). The list announced itself as
            // "Available radios, 3 listed, 1 online" when it opened, and a
            // SmartLink radio arrived 420 ms later - so the number the operator
            // had just heard was wrong for the rest of the visit, and on a
            // faster network the same launch said "2 online" instead. The
            // list's UIA name is corrected on refresh, but a name change on a
            // control that does not have focus is spoken by nobody; the
            // operator decides whether to keep waiting on the number in their
            // ear, and that number was a snapshot.
            //
            // The correction rides on the sentence that made it necessary, so
            // the count is never revised silently and never restated when
            // nothing changed. When this arrival is the ONLY radio online the
            // count adds nothing the sentence does not already say, so the
            // plain form stands.
            string who = RowName(row);
            int live = LiveCount();
            _callbacks.ScreenReaderSpeak?.Invoke(
                live > 1
                    ? Lexicon.Get("connect.selector.arrived_count", ("who", who), ("live", live))
                    : Lexicon.Get("connect.selector.arrived", ("who", who)),
                false);
        }

        private void RecordSightingOnce(RadioListItem radio)
        {
            if (string.IsNullOrWhiteSpace(radio.Serial)) return;
            lock (_sightingsRecorded)
            {
                if (!_sightingsRecorded.Add(radio.Serial)) return;
            }
            try
            {
                // WHICH ACCOUNT SAW IT, not which account we are working with.
                //
                // Found walking #382's chain, and it is the seam that fix opens.
                // A remote sighting used to reach this dialog only from a pass
                // on the current account, so "current" and "the one that saw it"
                // were the same address and nothing could tell them apart. Held
                // presence sessions break that: Don's radio now arrives from
                // Don's session while Noel's account is the one in play, and
                // recording Noel's address here would REWRITE Don's radio's
                // LastSeenViaAccount on disk, in radios\<serial>\config.xml.
                //
                // Nothing would report that. It reads as a working row for the
                // rest of the session, and the damage lands on the NEXT launch:
                // the row stops looking foreign, stops naming its real owner,
                // and Enter offers to switch to an account that cannot list the
                // radio — the wrong-account failure #342 closed, reintroduced
                // from the other end.
                //
                // Empty means no session has listed it, which is exactly the
                // pure-LAN case, and RecordSighting ignores the account for a
                // LAN sighting anyway. Falling back to the current account
                // there keeps the old behaviour for the path that was never
                // wrong.
                bool isRemote = radio.WanAvailable && !radio.LanAvailable;
                var sawIt = Radios.FlexBase.WanAccountForSerial(radio.Serial);
                if (string.IsNullOrWhiteSpace(sawIt)) sawIt = CurrentAccountEmail();
                if (isRemote)
                {
                    Tracing.TraceLine(
                        $"RigSelector.RecordSighting: {radio.Serial} attributed to {sawIt} "
                        + $"(account in play: {CurrentAccountEmail()})",
                        System.Diagnostics.TraceLevel.Info);
                }

                KnownRadioRoster.RecordSighting(
                    radio.Serial, radio.Name, radio.ModelName,
                    isRemote, sawIt);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.WriteLine($"RigSelector.RecordSighting: {ex.Message}");
            }
        }

        /// <summary>
        /// A radio left one of its homes. The event does not say which, so ask —
        /// a dual-homed radio dropping off the LAN is still perfectly reachable
        /// over SmartLink, and announcing it as gone would be false.
        /// </summary>
        private void OnRadioRemoved(string serial, string name)
        {
            Dispatcher.Invoke(() =>
            {
                RadioListItem? row;
                lock (_radiosLock)
                {
                    row = _radiosList.FirstOrDefault(r => r.Serial == serial);
                }
                if (row == null || !row.IsLive) return;

                bool wasDual = row.DualHomed;
                bool hadLan = row.LanAvailable;
                bool hadWan = row.WanAvailable;
                var avail = _callbacks.GetRadioAvailability?.Invoke(serial)
                    ?? (lan: false, wan: false, wanSighting: null);
                // The same seam the reconcile writes through, so "still
                // reachable the other way" below is asked of a SmartLink half
                // whose list is current. Before Track L12 a dual-homed radio
                // that left the LAN after its SmartLink session had dropped was
                // kept live off the WAN bank and announced as "still available
                // over SmartLink" (#619, Sol's review of L11). Now it is last
                // seen there, so it takes the "no longer answering" path below
                // and its row reads last seen, still selectable.
                lock (_radiosLock)
                {
                    var (paths, wanSighting) = Radios.PickerSighting.Reconcile(
                        row.Paths, row.WanSighting, avail.lan, avail.wan, avail.wanSighting);
                    row.WanSighting = wanSighting;
                    row.LanAvailable = paths.Lan;
                    row.WanAvailable = paths.Wan;
                    row.WanUnconfirmed = paths.WanUnconfirmed;
                }

                var who = string.IsNullOrWhiteSpace(name)
                    ? (string.IsNullOrWhiteSpace(row.Name) ? Lexicon.Get("connect.selector.a_radio") : row.Name)
                    : name;

                // ***** A SESSION WE CLOSED OURSELVES IS NOT A RADIO LEAVING. *****
                //
                // From the 2026-08-25 capture: the SmartLink session was torn
                // down for a refresh, and 670 ms later the app said
                // "6300inshack went offline." It had not. It was sitting in
                // Don's shack, powered up, exactly as reachable as it had been
                // a second earlier — we had simply stopped asking, and then
                // reported our own silence as news about his equipment.
                //
                // A refresh cycles the TLS session on purpose (the server sends
                // its radio list once per session), so EVERY WAN radio drops
                // every time. The removal event is real; the inference drawn
                // from it was not. We know exactly why the list emptied,
                // because we emptied it.
                //
                // Narrow on purpose: only a WAN home lost while a pass of ours
                // is in flight. A LAN radio that genuinely powers down during a
                // refresh still gets announced, because nothing we did caused
                // that.
                bool weCausedThis = _remoteDiscoveryInFlight && hadWan && !avail.wan;

                if (row.IsLive)
                {
                    // Still reachable the other way. Say which door closed —
                    // "went offline" would be a lie the user could act on.
                    RefreshRadiosList();
                    if (wasDual && !weCausedThis)
                    {
                        _callbacks.ScreenReaderSpeak?.Invoke(
                            (row.LanAvailable ? Lexicon.Get("connect.selector.left_smartlink",
                                ("who", who)) : Lexicon.Get("connect.selector.left_local",
                                ("who", who))),
                            false);
                    }
                    return;
                }

                // Fully gone. The row STAYS as a roster row — this install has
                // met the radio, and dropping it would make the list forget
                // something the user still cares about. It reads as not heard
                // from and refuses to connect, which is what the ghost sweep
                // was for. A radio that had a local home is remembered as
                // local, even if SmartLink also listed it: the row's
                // "last seen" sentence names the path it was last seen on,
                // and the connect chain falls back on it (ConnectPathPolicy),
                // so a rig that was sitting on the same LAN must not read as
                // remote.
                row.LastSeenRemote = hadWan && !hadLan;
                row.LastSeenText = Lexicon.Get("connect.selector.last_seen_just_now");
                row.FromAccountCache = false;

                // Our own teardown, so the row says what is actually happening
                // to it rather than reporting an absence we manufactured. The
                // pass clears this on completion and the row settles into
                // whatever the fresh list says.
                if (weCausedThis) row.RefreshInFlight = true;

                bool hadKeyboard = RadiosBox.IsKeyboardFocusWithin;
                RefreshRadiosList();
                if (RadiosBox.SelectedIndex < 0 && RadiosBox.Items.Count > 0)
                {
                    RadiosBox.SelectedIndex = 0;
                    if (hadKeyboard) FocusRadioList();
                }

                // Let a genuine return be announced again.
                lock (_arrivalsAnnounced) { _arrivalsAnnounced.Remove(serial); }

                if (weCausedThis)
                {
                    Tracing.TraceLine(
                        $"RigSelector: {serial} lost its SmartLink home during OUR session "
                        + "cycle — not announcing it as gone.",
                        System.Diagnostics.TraceLevel.Info);
                    return;
                }

                _callbacks.ScreenReaderSpeak?.Invoke(
                    Lexicon.Get("connect.selector.went_offline", ("who", who)), false);
            });
        }

        /// <summary>
        /// Recompute the row order. Call ONLY from an operator-initiated
        /// moment — see <see cref="RefreshRadiosList"/>. Caller holds
        /// <see cref="_radiosLock"/>.
        /// </summary>
        /// <remarks>
        /// Favorites first (that is what a favorites list means), then live
        /// radios above roster rows, then radios on the local network above
        /// SmartLink-only ones; a radio reachable both ways counts as local
        /// (Noel, 2026-10-10, "Local radios should be on top"; #711). Stable
        /// within each group. Until 2026-11-07 the third group put
        /// remote-capable radios first, a rule written for a Remote button's
        /// list that no longer exists; see <see cref="Radios.RosterOrder"/>.
        ///
        /// <para><b>Task #254, and read this before moving the call sites.</b>
        /// The order is recomputed only at the moments the operator causes. It
        /// used to be applied as a continuous re-sort, recomputed
        /// inside every RefreshRadiosList — including the ones a background
        /// discovery callback triggers. So a row could be inserted ABOVE the
        /// selection while a keyboard user was standing in the list reading it.
        /// For an operator navigating by arrow keys that is worse than untidy:
        /// position is memory, and "second from the top" has to mean the same
        /// thing from one press to the next.</para>
        ///
        /// <para>The sharp part is that the author already worried about this
        /// class of bug and solved half of it — the SequenceEqual guard below
        /// exists precisely so a once-a-second LAN announcement does not tear
        /// the ListBox down. The list was stable against RE-ANNOUNCEMENT and
        /// unstable against ARRIVAL, because arrival changes GROUP MEMBERSHIP,
        /// which that guard does not cover. One case was anticipated, the
        /// neighbouring one was not.</para>
        /// </remarks>
        private void ReorderLocked()
        {
            // The rule itself lives in Radios.RosterOrder, where it can be
            // stated once and tested without a window. What is left here is the
            // decision about WHEN to apply it, which is the half this dialog
            // actually owns.
            var ordered = Radios.RosterOrder.Apply(_radiosList);
            if (!_radiosList.SequenceEqual(ordered))
            {
                _radiosList.Clear();
                _radiosList.AddRange(ordered);
            }
        }

        /// <summary>
        /// Mark the rows that cannot be told apart by model alone, so they name
        /// their owning account. Caller holds <see cref="_radiosLock"/>.
        /// </summary>
        private void StampModelAmbiguity()
        {
            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in _radiosList)
            {
                if (string.IsNullOrWhiteSpace(r.ModelName)) continue;
                counts.TryGetValue(r.ModelName, out int n);
                counts[r.ModelName] = n + 1;
            }
            foreach (var r in _radiosList)
            {
                r.ModelIsAmbiguous = !string.IsNullOrWhiteSpace(r.ModelName)
                    && counts.TryGetValue(r.ModelName, out int n) && n > 1;
            }
        }

        /// <summary>
        /// Ask the connection layer which paths reach each radio RIGHT NOW, and
        /// write the answer onto the rows.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>Task #254, the half about a flag that outlives what it described.</b>
        /// <c>WanAvailable</c> was set when a SmartLink list mentioned a radio
        /// and then never revised. A whole-tree grep for an assignment of false
        /// to it returned nothing: the only writes were the discovery merge and
        /// the removal handler, and the removal handler returns early for a row
        /// that is already not live. So once a radio was promoted it stayed
        /// promoted for the rest of the session — reading as reachable over
        /// SmartLink long after the session that vouched for it had been torn
        /// down, and sorting above radios that really were reachable.
        /// </para>
        /// <para>
        /// That is the same defect twice. The ROW TEXT said "remote via
        /// SmartLink" about a radio nothing had confirmed recently, and the ROW
        /// ORDER put it above local radios — so the list order silently recorded
        /// which account had been refreshed last rather than anything the
        /// operator chose. Both stop the moment the flag means "reachable now",
        /// because that is the only thing the third sort clause was ever
        /// supposed to express.
        /// </para>
        /// <para>
        /// <b>Asked outside the lock, applied inside it.</b> The availability
        /// query takes the connection layer's own locks; holding this dialog's
        /// list lock across a call into another component is how lock orders get
        /// invented by accident. Same discipline the roster paint already
        /// follows for its file reads.
        /// </para>
        /// <para>
        /// It cannot invent reachability. The answer comes from the live radio
        /// list and the WAN handle map, so a row only reads reachable while
        /// something is actually vouching for it.
        /// </para>
        /// <para>
        /// <b>And the WAN handle map is asked WHICH LIST vouches (#619, Sol's
        /// review of L11).</b> The map outlives the rig that filled it and
        /// keeps its entries across a SmartLink drop, so "the map has it" is a
        /// leg to try, not news about now. This used to write that answer as a
        /// bare flag: a roster row fed only by the map — a push no rig consumed,
        /// then this picker on a new rig whose replay raises nothing for the
        /// radio — became live with nothing for the drop's re-ask to question,
        /// and after the drop it read online, kept its occupancy clause, and the
        /// auto-connect timer could choose it. Every row now goes through
        /// <see cref="Radios.PickerSighting.Reconcile"/>, which reads the
        /// SmartLink half as last seen whenever its list is no longer current,
        /// and records that list as the row's <see cref="RadioListItem.WanSighting"/>
        /// so the next re-ask questions it too. A row this withdraws is handled
        /// as <see cref="ReassessWanRows"/> handles one: the live flag is
        /// recomputed. A row whose SmartLink half changes between online and
        /// last seen, with no local half, forgets its client list, so the
        /// occupancy read below fetches it again from a list that is current or
        /// leaves the row saying nothing.
        /// </para>
        /// </remarks>
        private void ReconcileAvailability()
        {
            var ask = _callbacks.GetRadioAvailability;
            if (ask == null) return;

            List<string> serials;
            lock (_radiosLock)
            {
                serials = _radiosList
                    .Where(r => !string.IsNullOrWhiteSpace(r.Serial))
                    .Select(r => r.Serial)
                    .ToList();
            }
            if (serials.Count == 0) return;

            var now = new Dictionary<string, (bool lan, bool wan, FlexBase.RigData? wanSighting)>(
                StringComparer.OrdinalIgnoreCase);
            foreach (var serial in serials)
            {
                try { now[serial] = ask(serial); }
                catch (Exception ex)
                {
                    // A bookkeeping question must never take the picker down.
                    System.Diagnostics.Trace.WriteLine(
                        $"RigSelector.ReconcileAvailability({serial}): {ex.Message}");
                }
            }

            // Traced after the lock is released: no file IO under _radiosLock,
            // which the UI thread also takes.
            var changes = new List<string>();
            bool withdrew = false;
            lock (_radiosLock)
            {
                foreach (var r in _radiosList)
                {
                    if (string.IsNullOrWhiteSpace(r.Serial)) continue;
                    if (!now.TryGetValue(r.Serial, out var avail)) continue;

                    // Asked under the lock, at the moment the row is written,
                    // as the sighting decision asks.
                    var before = r.Paths;
                    var (paths, wanSighting) = Radios.PickerSighting.Reconcile(
                        before, r.WanSighting, avail.lan, avail.wan, avail.wanSighting);
                    r.WanSighting = wanSighting;
                    if (paths == before) continue;

                    changes.Add(
                        $"RigSelector: {r.Serial} availability now lan={paths.Lan} wan={paths.Wan} "
                        + $"last-seen={paths.WanUnconfirmed} (was lan={before.Lan} wan={before.Wan} "
                        + $"last-seen={before.WanUnconfirmed}), SmartLink half from "
                        + $"{(wanSighting as FlexBase.RigData)?.Origin ?? "no list"}");
                    r.LanAvailable = paths.Lan;
                    r.WanAvailable = paths.Wan;
                    r.WanUnconfirmed = paths.WanUnconfirmed;
                    if (paths.Wan && paths.WanUnconfirmed != before.WanUnconfirmed && !paths.Lan)
                        r.OccupancyKnown = false;
                    if (before.IsLive && !paths.IsLive) withdrew = true;
                }
                if (withdrew)
                    _anyLiveRadioSeen = _radiosList.Any(r => r.IsLive);
            }

            foreach (var line in changes)
                Tracing.TraceLine(line, System.Diagnostics.TraceLevel.Info);
        }

        /// <summary>
        /// What the lists looked like the last time the painted rows' accounts
        /// were asked again: every held session's account and list snapshot,
        /// then the saved accounts. Null until the first ask. UI thread only.
        /// </summary>
        private List<object>? _rowAccountsAskedAt;

        /// <summary>
        /// The plan's account and history flag for every row whose account came
        /// from the plan (<see cref="RadioListItem.AccountAskedOfThePlan"/>),
        /// asked again only when the lists have moved since the last ask; an
        /// empty map otherwise. Called outside <c>_radiosLock</c>.
        /// </summary>
        /// <remarks>
        /// <para><b>#405 repair three (Codex, 2026-11-10).</b> The resolver is
        /// <see cref="Radios.FlexBase.RadioListAccountFor(string, out bool, IEnumerable{string})"/>,
        /// the one the paint asks; this adds no rule, only WHEN to ask.</para>
        /// <para><b>When the lists have moved.</b> Each session's
        /// <see cref="Radios.SmartLink.SessionRadioListSnapshot"/> is compared
        /// whole, by its own equality: it carries every list fact the plan's
        /// picture reads (connected, arrived, connection, revision, the list
        /// itself), so a change the plan could see always reads as moved. The
        /// saved accounts are compared too, since the plan reads them. The one
        /// input not compared is the radio's own record (its chosen and
        /// last-seen accounts): the operator's choice in this window restamps
        /// its row itself. Comparing first means a LAN radio's once-a-second
        /// repaint does not read every radio's record from disk.</para>
        /// <para>The comparison is taken BEFORE the asks, so a list that lands
        /// while they run reads as moved on the next refresh: asked once too
        /// often, never once too few. If the sessions cannot be read the rows
        /// are asked every time.</para>
        /// </remarks>
        private Dictionary<string, (string Account, bool RuledOut)> ReplanRowAccountsIfTheListsMoved(HeldLists lists)
        {
            var answers = new Dictionary<string, (string Account, bool RuledOut)>(StringComparer.OrdinalIgnoreCase);

            // The change check, on the one reading (#1059). An unread table
            // has no key, which reads as moved: this caller's safe answer.
            List<object>? now = HeldRadioLists.ListsKey(lists);
            if (!HeldRadioLists.ListsMovedSince(now, _rowAccountsAskedAt))
                return answers;

            List<string> serials;
            lock (_radiosLock)
            {
                serials = _radiosList
                    .Where(r => r.AccountAskedOfThePlan && !string.IsNullOrWhiteSpace(r.Serial))
                    .Select(r => r.Serial)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
            foreach (var serial in serials)
            {
                string account = Radios.FlexBase.RadioListAccountFor(serial, out bool ruledOut);
                answers[serial] = (account, ruledOut);
            }

            _rowAccountsAskedAt = now;
            return answers;
        }

        // ------------------------------------------------------------------
        // Presence engagement (#382) — the gate, and the window it opens
        // ------------------------------------------------------------------

        /// <summary>
        /// How long a row may say a session is coming up before it has to stop
        /// claiming that.
        ///
        /// <para>Longer than the local settle window (2.5s) because this is a
        /// TLS handshake and possibly a token refresh, not a UDP packet already
        /// in flight. Shorter than an operator's patience: past this the row
        /// falls back to "not signed in", which is a true statement about a
        /// session that did not come up and, unlike a spinner that never stops,
        /// tells them Enter has something to do.</para>
        /// </summary>
        private const int PresenceSettleMs = 12000;

        /// <summary>When the coming-up window closes. Null until presence is
        /// engaged from here, which is what makes the whole mechanism inert for
        /// a LAN-only roster.</summary>
        private DateTime? _presenceSettleDeadlineUtc;

        private bool PresenceStillSettling() =>
            _presenceSettleDeadlineUtc is { } deadline && DateTime.UtcNow < deadline;

        /// <summary>
        /// The accounts this roster's rows depend on — every distinct account a
        /// painted row's visibility runs through.
        /// </summary>
        private List<string> RosterBoundAccounts()
        {
            lock (_radiosLock)
            {
                return _radiosList
                    .Select(r => r.BoundAccount)
                    .Where(a => !string.IsNullOrWhiteSpace(a))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
        }

        /// <summary>
        /// <b>Task #382 — the whole of it.</b> Opening the radio chooser onto a
        /// list that contains at least one account-bound row IS the operator's
        /// first remote action of the session, so hold presence sessions from
        /// here instead of waiting for a completed remote pass.
        /// </summary>
        /// <remarks>
        /// <para><b>The condition is the ROSTER, never a guess about intent.</b>
        /// That distinction is what keeps the no-silent-phone-home guarantee
        /// intact rather than merely mostly intact: an install that has only
        /// ever met radios on the LAN paints no account-bound row, so this
        /// returns having done nothing and the app never dials out. Nothing
        /// here asks what the operator "probably wants".</para>
        ///
        /// <para><b>Why the picker and not startup.</b> Startup would engage for
        /// an operator who opened the app to use the radio in front of them and
        /// never went near the list. The picker is the moment the roster is the
        /// thing being read, which is the moment its freshness is worth a
        /// connection.</para>
        ///
        /// <para>Silent by construction — the presence layer never raises a
        /// sign-in form (#85) and never reorders (#254). The operator learns
        /// about it from the ROW, when they arrow onto it, and from F2.</para>
        /// </remarks>
        private void EngagePresenceForAccountBoundRoster()
        {
            var engage = _callbacks.EngageSmartLinkPresence;
            if (engage == null)
            {
                Tracing.TraceLine(
                    "RigSelector: presence engagement not wired by host — roster rows stay as painted",
                    System.Diagnostics.TraceLevel.Info);
                return;
            }

            var accounts = RosterBoundAccounts();
            if (accounts.Count == 0)
            {
                // The LAN-only operator's path, and the guarantee in one line.
                Tracing.TraceLine(
                    "RigSelector: no account-bound rows on the roster — presence NOT engaged, nothing dials out",
                    System.Diagnostics.TraceLevel.Info);
                return;
            }

            Tracing.TraceLine(
                $"RigSelector: roster has {accounts.Count} account-bound row account(s) "
                + $"({string.Join(", ", accounts)}) — engaging SmartLink presence on open",
                System.Diagnostics.TraceLevel.Info);

            // Open the window BEFORE engaging. If Connect() were fast enough to
            // land a list synchronously, a deadline set afterwards would open a
            // coming-up window over a session that is already up.
            _presenceSettleDeadlineUtc = DateTime.UtcNow.AddMilliseconds(PresenceSettleMs);
            RefreshRadiosList();

            try
            {
                engage();

                // Repaint immediately: engaging is what makes IsHolding true,
                // so this is the first moment a row can say it is being dialled
                // rather than waiting for the watcher's first tick to say it.
                RefreshRadiosList();
            }
            catch (Exception ex)
            {
                // A presence layer that will not start is a stale roster, never
                // a picker that fails to open. Close the window at once so no
                // row sits saying "signing in" against nothing.
                _presenceSettleDeadlineUtc = null;
                Tracing.TraceLine($"RigSelector.EngagePresence: {ex.Message}",
                    System.Diagnostics.TraceLevel.Error);
                RefreshRadiosList();
            }
        }

        /// <summary>
        /// Re-render while the sessions we just asked for come up.
        /// </summary>
        /// <remarks>
        /// <para><b>Nothing else would repaint these rows.</b> A radio that IS
        /// reachable arrives as a RadioFound and repaints itself; a radio that
        /// is NOT sends no event at all, so without this loop the row for a
        /// switched-off remote radio would sit at "signing in" until something
        /// unrelated happened to refresh the list. The absence is the case that
        /// needs the timer, which is exactly the case that has no event.</para>
        ///
        /// <para>Ends the moment every held account is live, or at the deadline.
        /// It repaints rather than announcing: this pass is background work and
        /// the row is where its state belongs (#85).</para>
        /// </remarks>
        private async System.Threading.Tasks.Task WatchPresenceSettleAsync()
        {
            if (_presenceSettleDeadlineUtc == null) return;

            while (PresenceStillSettling())
            {
                await System.Threading.Tasks.Task.Delay(400);
                if (!IsLoaded) return;

                RefreshRadiosList();

                // Every account this roster depends on has answered — stop
                // early rather than hold a settling flag nobody needs. One
                // snapshot of the session table per tick, not one per account:
                // reading it inside the predicate takes the coordinator's lock
                // once per row for an answer that cannot change mid-loop in any
                // way worth acting on.
                // ANSWERED, not merely signed in (#1059): a session is
                // connected before its first list arrives, and the rows wait
                // for that list, so the loop does too.
                var answered = HeldRadioLists.ReadHeldLists().AnsweredAccounts();
                bool anyPending = RosterBoundAccounts().Any(a =>
                    Radios.SmartLink.SmartLinkPresenceService.IsHolding(a)
                    && !answered.Contains(a));
                if (!anyPending) break;
            }

            _presenceSettleDeadlineUtc = null;

            // One final repaint AFTER the window closes, so a row whose session
            // never came up stops saying "signing in" and says the true thing
            // instead. Without this the last state the operator hears is the
            // transitional one.
            RefreshRadiosList();

            Tracing.TraceLine(
                "RigSelector: presence settle window closed; rows now report the session state they found",
                System.Diagnostics.TraceLevel.Info);
        }

        /// <summary>
        /// Re-render the list from <see cref="_radiosList"/>.
        /// </summary>
        /// <param name="reorder">
        /// Whether to RECOMPUTE the order. False by default, and that default
        /// is the whole of task #254 — see the ordering block for why.
        /// </param>
        private void RefreshRadiosList(bool reorder = false)
        {
            ReconcileAvailability();

            // Resolved BEFORE _radiosLock: it takes the session coordinator's
            // own lock, and nothing that holds that lock ever wants the list
            // lock. Cheap enough to redo per refresh — a saved-account-sized
            // set built from a snapshot of at most a handful of sessions.
            // The held lists, read ONCE per refresh (#1059): the rows' live
            // accounts, the identity card's answered lists (#398, repair
            // three) and the replan below all come from this one reading.
            var heldLists = HeldRadioLists.ReadHeldLists();
            var liveAccounts = heldLists.LiveAccounts();
            var sessionLists = heldLists.NamedLists();

            // Read the settle window ONCE per refresh, so every row in a single
            // repaint agrees about whether we are still waiting. Reading it per
            // row could straddle the deadline and render two rows of the same
            // account in two different states.
            bool presenceSettling = PresenceStillSettling();

            // The account each WAN row's connect would route through, when that
            // is not the one in play — resolved OUTSIDE _radiosLock for the same
            // reason liveAccounts is: the resolver takes the session
            // coordinator's lock, and this method keeps coordinator-lock
            // acquisition out of list-lock scope on principle. One resolver
            // (#401): the same FlexBase.AccountThatWillBroker the connect
            // announcement speaks, so the row can never name an account the
            // wire would not use. A row that flips WanAvailable between this
            // snapshot and the stamp below renders one refresh without the
            // account and picks it up on the next — benign, and refreshes
            // follow every availability change.
            var currentAccount = CurrentAccountEmail();
            List<string> wanSerials;
            List<string> occupancyWanted;
            lock (_radiosLock)
            {
                wanSerials = _radiosList
                    .Where(r => r.WanAvailable && !string.IsNullOrWhiteSpace(r.Serial))
                    .Select(r => r.Serial)
                    .Distinct()
                    .ToList();
                // Only a row whose SmartLink half is online asks: a last-seen
                // row speaks no occupancy, and the bank refuses a list that is
                // no longer current anyway (#619). Asking for a last-seen row
                // would only be refused, and traced, on every repaint.
                occupancyWanted = _radiosList
                    .Where(r => r.WanAvailable && !r.WanUnconfirmed && !r.OccupancyKnown
                        && !string.IsNullOrWhiteSpace(r.Serial))
                    .Select(r => r.Serial)
                    .Distinct()
                    .ToList();
            }
            var brokerBySerial = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var serial in wanSerials)
            {
                var broker = FlexBase.AccountThatWillBroker(serial, currentAccount);
                brokerBySerial[serial] =
                    !string.IsNullOrWhiteSpace(broker)
                    && !string.Equals(broker, currentAccount, StringComparison.OrdinalIgnoreCase)
                    ? broker : "";
            }

            // The account each painted row names, and whether it is only
            // remembered, asked of the plan again whenever the lists have moved
            // (#405 repair three, Codex 2026-11-10). The paint asks once; a
            // picker opened before the saved accounts' first lists arrive
            // painted "a list is still to come", and nothing asked again when
            // every list then answered without the radio, so the row kept
            // "registered to" and Enter kept "uses account". Same resolver as
            // the paint, asked here OUTSIDE _radiosLock for the same reason:
            // it reads the radio's record and the held sessions.
            var replanned = ReplanRowAccountsIfTheListsMoved(heldLists);

            // Occupancy for WAN rows no sighting has fed, from the same bank
            // that made them live. Field-proven gap (2026-08-30, trace 17:20):
            // presence pushes are consumed by exactly one rig, a teardown can
            // leave NO intake, and every push is then dropped — while still
            // refreshing FlexBase's static WAN bank, stations included. The
            // row's WanAvailable came from that bank via ReconcileAvailability;
            // its client list waited on an event that was being discarded, so
            // Don's occupied radio rendered with no occupancy clause. Live-ness
            // and occupancy now come from the same entries, or the row says
            // "client count unknown" — never a zero its source did not state.
            // And the same list: FlexBase.TryGetWanGuiClientStations delivers
            // a banked client list only while the list that wrote it is still
            // current, the question the reconcile asked before marking the row
            // online (#619, Sol's review of L11).
            var bankStationsBySerial =
                new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var serial in occupancyWanted)
            {
                if (FlexBase.TryGetWanGuiClientStations(serial, out var banked))
                    bankStationsBySerial[serial] = banked;
            }

            // A LAN radio re-announces about once a second, and every
            // announcement used to tear the ListBox down and rebuild it —
            // destroying focused containers, firing spurious SelectionChanged
            // events with a null selection, and generally moving the floor
            // under a keyboard user for no visible gain. Rebuild only when the
            // rendered list actually differs.
            lock (_radiosLock)
            {
                // Stamp every row with whether discovery has settled, so a row
                // that has not answered yet says "checking" rather than
                // asserting "offline". DisplayText changes as a result, which
                // is what makes the comparison below rebuild the list when the
                // pass completes.
                // ...and, for the same reason one level out, whether the
                // account a row is bound to is even reachable right now (#340).
                // An account with no live session has not been asked, so a row
                // that depends on it must not report an absence.
                foreach (var r in _radiosList)
                {
                    r.DiscoverySettled = _localSettled;
                    // The plan's account and its history flag, together, from
                    // the one answer asked above, and the foreign flag from
                    // the same rule the paint uses, so the row and Enter name
                    // the account the lists now support. First, because
                    // everything below reads BoundAccount.
                    if (r.AccountAskedOfThePlan
                        && r.Serial != null
                        && replanned.TryGetValue(r.Serial, out var plan))
                    {
                        r.ConnectAccount = plan.Account;
                        r.EverySavedListRuledItOut = plan.RuledOut;
                        r.ForeignAccount = RadioListItem.BoundElsewhere(r.BoundAccount, currentAccount);
                    }
                    r.BoundAccountHasLiveSession =
                        string.IsNullOrWhiteSpace(r.BoundAccount)
                        || liveAccounts.Contains(r.BoundAccount);
                    // ...and, one state earlier again (#382): a session we
                    // asked for and are still waiting on.
                    r.BoundAccountSessionComingUp =
                        !r.BoundAccountHasLiveSession
                        && presenceSettling
                        && Radios.SmartLink.SmartLinkPresenceService.IsHolding(r.BoundAccount);
                    // ...and whether SmartLink has answered without this
                    // radio, which only the identity card reads (#398, repair
                    // three): a connected session whose list has not arrived
                    // has answered nothing.
                    r.SmartLinkAnsweredWithoutIt =
                        Radios.NetworkIdentityInfo.SmartLinkAnsweredWithout(r.Serial, r.BoundAccount, sessionLists);
                    // ...and the row reads that same fact (#1059): a bound
                    // account that is signed in, where SmartLink has not yet
                    // answered without the radio, has not answered, so the row
                    // says it is checking, not that it has not heard.
                    r.BoundAccountListPending =
                        !string.IsNullOrWhiteSpace(r.BoundAccount)
                        && liveAccounts.Contains(r.BoundAccount)
                        && !r.SmartLinkAnsweredWithoutIt;
                    // ...and which account a SmartLink connect would broker
                    // through, when that is not the one in play — resolved
                    // above, outside this lock. Cleared for every row it does
                    // not apply to, so a radio that leaves SmartLink stops
                    // naming an account it can no longer be reached on.
                    r.BrokerAccount =
                        r.WanAvailable
                        && r.Serial != null
                        && brokerBySerial.TryGetValue(r.Serial, out var rowBroker)
                        ? rowBroker : "";
                    // ...and the client list, for a WAN row nothing has fed
                    // yet — resolved above from the bank that made it live.
                    // Delivery, not a default: the flag flips so the row may
                    // speak a real count instead of "client count unknown".
                    if (!r.OccupancyKnown && r.WanAvailable && !r.WanUnconfirmed
                        && r.Serial != null
                        && bankStationsBySerial.TryGetValue(r.Serial, out var bankedStations))
                    {
                        r.GuiClientStations = bankedStations;
                        r.OccupancyKnown = true;
                    }
                }

                StampModelAmbiguity();

                if (reorder) ReorderLocked();
            }

            // Every row's text is re-read where it is shown and named (#1008).
            // The comparison below cannot see a row whose text changed in
            // place (it compares each row with itself), so without this the
            // printed text kept whatever it said when its container was made.
            List<RadioListItem> rows;
            lock (_radiosLock) rows = _radiosList.ToList();
            foreach (var row in rows) row.NotifyDisplayTextChanged();

            bool unchanged = false;
            lock (_radiosLock)
            {
                if (RadiosBox.Items.Count == _radiosList.Count)
                {
                    bool identical = true;
                    for (int i = 0; i < _radiosList.Count; i++)
                    {
                        if (RadiosBox.Items[i] is not RadioListItem shown
                            || !ReferenceEquals(shown, _radiosList[i])
                            || shown.DisplayText != _radiosList[i].DisplayText)
                        {
                            identical = false;
                            break;
                        }
                    }
                    unchanged = identical;
                }
            }
            if (unchanged)
            {
                // The rows are the same rows in the same order, but one may
                // have gone offline or come back: the list's "{count} listed,
                // {live} online" name is recomputed whatever (#1008). It used
                // to return here and keep the old count until a rebuild.
                //
                // ...and the identity card, for the same reason (#398, repair
                // one, Codex B2): this branch keeps the same rows and the same
                // selection and raises no SelectionChanged, so a sighting that
                // changed the HIGHLIGHTED row in place reached the card only
                // when the highlight next moved. Every in-place change lands
                // here: the comparison above sets each row against itself, so
                // only a row added, removed or reordered rebuilds the list, and
                // a rebuild re-raises SelectionChanged itself (Items.Clear drops
                // the selection and the restore sets it again), which refreshes
                // the card through its own handler.
                RefreshIdentityCard();
                UpdateListAutomationName();
                return;
            }

            var selectedSerial = (RadiosBox.SelectedItem as RadioListItem)?.Serial;
            RadiosBox.Items.Clear();
            lock (_radiosLock)
            {
                foreach (var radio in _radiosList)
                    RadiosBox.Items.Add(radio);
            }

            // Restore selection
            if (selectedSerial != null)
            {
                for (int i = 0; i < RadiosBox.Items.Count; i++)
                {
                    if (((RadioListItem)RadiosBox.Items[i]).Serial == selectedSerial)
                    {
                        RadiosBox.SelectedIndex = i;

                        // Restoring SelectedIndex does NOT restore keyboard focus:
                        // Items.Clear() destroyed the focused container, so the
                        // ListBox's arrow-key anchor falls back to the top of the
                        // list. The next Down arrow would then move from item 0
                        // rather than from where the user actually was — landing
                        // them on a different radio than the one just announced.
                        if (RadiosBox.IsKeyboardFocusWithin)
                        {
                            RadiosBox.UpdateLayout();
                            if (RadiosBox.ItemContainerGenerator.ContainerFromIndex(i)
                                    is System.Windows.Controls.ListBoxItem container)
                            {
                                container.Focus();
                            }
                        }
                        break;
                    }
                }
            }

            // Auto-select when exactly one radio is actually reachable. Counting
            // ROWS would fire on a roster full of offline radios and promise
            // "press Enter to connect" about something that isn't there.
            if (RadiosBox.SelectedIndex < 0)
            {
                RadioListItem? onlyLive = null;
                lock (_radiosLock)
                {
                    var live = _radiosList.Where(r => r.IsLive).ToList();
                    if (live.Count == 1) onlyLive = live[0];
                }
                if (onlyLive != null)
                {
                    RadiosBox.SelectedIndex = RadiosBox.Items.IndexOf(onlyLive);

                    // Once per radio. RefreshRadiosList runs on many paths and
                    // any rebuild that loses the selection lands back here, so
                    // without a guard the same "press Enter to connect" line can
                    // be said several times for one radio — part of the same
                    // burst as the pass-completion pair.
                    bool first;
                    lock (_autoSelectAnnounced) { first = _autoSelectAnnounced.Add(onlyLive.Serial ?? ""); }
                    if (first)
                    {
                        var name = string.IsNullOrWhiteSpace(onlyLive.Name)
                            ? Lexicon.Get("connect.selector.default_radio_word")
                            : onlyLive.Name;
                        _callbacks.ScreenReaderSpeak?.Invoke(
                            Lexicon.Get("connect.selector.only_live_selected", ("name", name)), false);
                    }
                }
            }

            UpdateListAutomationName();
        }

        /// <summary>
        /// The radio list's accessible name - what a screen reader reads when
        /// focus lands on the list itself.
        ///
        /// **This is a second announcement channel and it has to tell the same
        /// story as the rows.** It used to read "Known radios, 2 listed, none
        /// online" while discovery was still running, which is the same
        /// premature verdict the per-row state carried until 2026-08-17 and the
        /// spoken summary carried until 2026-08-18. Both of those were fixed
        /// and this one was missed, because it is UIA rather than a Speak call
        /// and so does not turn up when you audit speech call sites.
        ///
        /// While discovery is unsettled the wording describes the ACTIVITY.
        /// "None online" is only said once it is actually known.
        /// </summary>
        private void UpdateListAutomationName()
        {
            // The rule every counted list follows (ListNaming): renamed at
            // once unless the list ITSELF holds focus with rows in it, where a
            // rename would be spoken over the app's own refresh (#555); then
            // owed, and paid when that focus moves on.
            if (!ListNaming.RenameNow(RadiosBox.IsKeyboardFocused, _listNamingOnFocus, RadiosBox.Items.Count))
            {
                _listNameOwed = true;
                return;
            }
            _listNameOwed = false;
            System.Windows.Automation.AutomationProperties.SetName(RadiosBox, ListAutomationName());
        }

        private bool _listNamingOnFocus;
        private bool _listNameOwed;

        /// <summary>The list's accessible name for the rows it holds now.</summary>
        private string ListAutomationName()
        {
            int count = RadiosBox.Items.Count;
            int live = LiveCount();

            string name;
            if (count == 0)
            {
                name = (_localSettled ? Lexicon.Get("connect.selector.list_empty_settled") : Lexicon.Get("connect.selector.list_empty_discovering"));
            }
            else if (live == 0)
            {
                name = (_localSettled ? Lexicon.Get("connect.selector.list_none_online",
                    ("count", count)) : Lexicon.Get("connect.selector.list_discovering",
                    ("count", count)));
            }
            else
            {
                name = Lexicon.Get("connect.selector.list_available",
                    ("count", count), ("live", live));
            }

            return name;
        }

        private RadioListItem? GetSelectedRadio()
        {
            return RadiosBox.SelectedItem as RadioListItem;
        }

        /// <summary>
        /// Point the identity card at the HIGHLIGHTED row (#398): a SmartLink
        /// radio's advertised ports, port forwarding and hole punch, as its
        /// SmartLink list sighting carries them, read without a connect. With
        /// no row highlighted, or the connected radio highlighted, the app's
        /// current radio, as before. The card guards against stealing focus
        /// mid-read, and catches up when the reader leaves it.
        /// </summary>
        /// <remarks>
        /// Called when the highlight moves, and by every
        /// <see cref="RefreshRadiosList"/> that keeps the rows as they were
        /// (repair one, Codex B2): every sighting, reconcile and removal that
        /// changes a row in place reaches the list through that refresh, and
        /// none of them moves the highlight.
        /// Whether a SmartLink list carries the radio is the row's own flag,
        /// never the presence of numbers (Codex B1); and a flag that is off
        /// is a denial only once a list has answered without the radio
        /// (repairs two and three).
        /// </remarks>
        private void RefreshIdentityCard()
        {
            try
            {
                var current = _callbacks.GetCurrentRig?.Invoke();
                var row = GetSelectedRadio();
                if (row == null) { IdentityCard.Rig = current; return; }
                IdentityCard.ShowLines(Radios.NetworkIdentityInfo.BuildPickerLines(current, row.Serial, row.Name,
                    row.ModelName, row.SmartLinkListing, (row.WanSighting as FlexBase.RigData)?.Advertised));
            }
            catch (Exception ex)
            {
                // A detail card must never break the picker.
                System.Diagnostics.Trace.WriteLine($"RigSelector.RefreshIdentityCard: {ex.Message}");
            }
        }

        // ------------------------------------------------------------------
        // Connect
        // ------------------------------------------------------------------

        private void ConnectButton_Click(object sender, RoutedEventArgs e)
        {
            var radio = GetSelectedRadio();
            if (radio == null)
            {
                if (RadiosBox.Items.Count == 0)
                    ShowNoRadiosGuidance();
                else
                {
                    new MessageDialog { Title = SelectRadioTitle, Message = MustSelect, Owner = this }.ShowDialog();
                    RadiosBox.Focus();
                }
                return;
            }

            DoConnect(radio);
        }

        /// <summary>Serial of the radio a connect intention is pending for
        /// while a SmartLink pass runs. The double-Enter fix: Enter on a
        /// radio that needs a SmartLink look no longer drops the connect on
        /// the floor after authenticating — the intention is carried and the
        /// walk resumes when the pass lands.</summary>
        private string? _pendingConnectSerial;

        /// <summary>The forced path of the pending intention, or null for a
        /// normal chain walk.</summary>
        private ConnectPathKind? _pendingConnectForced;

        /// <summary>Radios this dialog has already switched accounts for. One
        /// switch per radio per open — see the foreign-account branch of
        /// <see cref="DoConnect(RadioListItem, ConnectPathKind?)"/>.</summary>
        private readonly HashSet<string> _accountSwitchTried =
            new(StringComparer.OrdinalIgnoreCase);

        // Per selector session, like the account-switch guard. Mark before
        // opening a modal window: its dispatcher can run connect callbacks.
        private readonly HashSet<string> _ownershipAsked =
            new(StringComparer.OrdinalIgnoreCase);
        private bool _ownershipQuestionOpen;

        private void DoConnect(RadioListItem radio) => DoConnect(radio, null);

        /// <summary>
        /// Connect to a radio by walking its path chain — or, when
        /// <paramref name="forcedPath"/> is set, by that path ONLY, with no
        /// fallback: force-remote is test equipment (the hole-punch test
        /// instrument and the rescue path), and a silent substitution would
        /// invalidate a punch test by succeeding over the wrong path.
        /// Never a dead end and never a connect from cache: when the chain
        /// wants SmartLink and this session has not looked yet, the walk
        /// opens a real SmartLink pass, carries the connect intention, and
        /// resumes when the list lands — one Enter, speaking at each stage.
        /// </summary>
        private void DoConnect(RadioListItem radio, ConnectPathKind? forcedPath)
        {
            // A nested timer/discovery callback must not connect before the
            // operator has finished answering the currently open question.
            if (_ownershipQuestionOpen) return;
            var radioName = RowName(radio);

            var ownershipConfig = RadioConfig.LoadForRadio(radio.Serial);
            if (!string.IsNullOrEmpty(radio.Serial)
                && Radios.StationConnect.StationCoordinator.OwnershipQuestionWouldHelp(
                    ownershipConfig.Ownership, ownershipConfig.ProfileIntent,
                    ownershipConfig.ChangeNothingOnThisRadio)
                && _ownershipAsked.Add(radio.Serial))
            {
                _autoConnectTimer.Stop();
                _ownershipQuestionOpen = true;
                try
                {
                    // The reason text is REVIEWED now (Noel, 2026-10-18), so
                    // this is no longer a draft awaiting his wording. What he
                    // changed is the dismissal clause, and the reason is worth
                    // keeping here because it is easy to "tidy" back: the old
                    // sentence said dismissing "gives no new permission; you
                    // may connect with no slices or receive audio", which is
                    // true and also rewards answering MINE about a radio that
                    // is not yours - the single harm this whole question
                    // exists to prevent. It now states the consequence without
                    // the pull, and leads with the condition rather than
                    // stacking "not" and "no" in one spoken breath.
                    //
                    // Its sibling connect.ownership.silencing is STILL an
                    // unreviewed draft. Do not infer from this one that the
                    // pair was cleared.
                    //
                    // Ownership is a per-radio declaration, so the existing
                    // Workshop question also applies before station
                    // restoration.
                    if (!RadioOwnershipDialog.AskForConnect(radio.Serial, radioName,
                        Lexicon.Get("connect.ownership.reason"), ownershipConfig))
                    {
                        // The store reports the failure centrally. Do not start
                        // a connection against an answer that never reached it;
                        // a deliberate retry must be able to ask again.
                        _ownershipAsked.Remove(radio.Serial);
                        return;
                    }
                    // SomeoneElse's declaration changes ownership only. Escape
                    // or suppression answers nothing; never store LeaveAlone.
                }
                finally { _ownershipQuestionOpen = false; }
            }

            // A row bound to another account never hunts on the current one —
            // that pass is a thirty-second authentication grind toward a
            // guaranteed empty answer (the 2026-08-09 wrong-account hunt).
            // The account is a property of the radio, so activation SWITCHES
            // to the row's account, announced before any session opens, and
            // runs the standard forced refresh under it. Session-only switch:
            // the saved default is untouched.
            //
            // HasPathToTry, not IsLive: a row last seen on SmartLink is not
            // live but still has its SmartLink leg, and choosing it starts a
            // fresh connection attempt on that leg, exactly as it did before
            // the row learned to say "last seen" (#619, Noel 2026-09-30).
            if (!radio.HasPathToTry && radio.ForeignAccount && !string.IsNullOrWhiteSpace(radio.BoundAccount)
                && !_accountSwitchTried.Contains(radio.Serial))
            {
                var target = Radios.FlexBase.SharedAccountManager.GetAccountByEmail(radio.BoundAccount);
                if (target == null)
                {
                    _callbacks.ScreenReaderSpeak?.Invoke(
                        Lexicon.Get("connect.selector.foreign_account_not_saved",
                            ("radioName", radioName), ("boundAccount", radio.BoundAccount)), true);
                    return;
                }

                // A remembered account is said as one (#405 repair two): the
                // radio was last seen under it, not "uses" it.
                _callbacks.ScreenReaderSpeak?.Invoke(
                    radio.NamedFromHistoryOnly
                        ? Lexicon.Get("connect.selector.switching_to_last_seen_account",
                            ("radioName", radioName), ("email", target.Email))
                        : Lexicon.Get("connect.selector.switching_account",
                            ("radioName", radioName), ("email", target.Email)), true);

                // ***** TASK #203: ONE ENTER DOES THE WHOLE JOB. *****
                //
                // This branch used to switch accounts and stop. The pass that
                // the switch kicks off would land, the list would repopulate,
                // and the connect the operator asked for was simply gone — so
                // Enter refreshed, and a SECOND Enter connected. A sighted
                // operator sees the list fill in and understands what the first
                // press did; a blind operator hears nothing conclusive and
                // cannot tell a refresh from a failed connect from a hang.
                //
                // The intention travels. StartRemoteFlow's completion already
                // resumes a pending connect — that machinery exists for exactly
                // this shape of problem on the SmartLink path and was never
                // wired to the account-switch path beside it.
                _pendingConnectSerial = radio.Serial;
                _pendingConnectForced = forcedPath;

                // ONE switch per radio per dialog. Without this, a radio bound
                // to a third account could switch, resume, read as foreign
                // again, and switch back — a ping-pong the operator cannot
                // interrupt because each leg looks like progress.
                _accountSwitchTried.Add(radio.Serial);

                _callbacks.SetSessionAccount?.Invoke(target.Email);
                UpdateAccountAffordances();
                SwitchToAccount(CurrentAccountState());
                return;
            }

            if (forcedPath == ConnectPathKind.Local)
            {
                if (radio.LanAvailable)
                {
                    CompleteConnect(radio, ConnectPathKind.Local, forced: true,
                        fallbacks: new List<ConnectPathKind>());
                }
                else
                {
                    _callbacks.ScreenReaderSpeak?.Invoke(
                        Lexicon.Get("connect.selector.force_local_unavailable",
                            ("radioName", radioName)), true);
                }
                return;
            }

            if (forcedPath == ConnectPathKind.SmartLink)
            {
                if (radio.WanAvailable)
                {
                    CompleteConnect(radio, ConnectPathKind.SmartLink, forced: true,
                        fallbacks: new List<ConnectPathKind>());
                    return;
                }
                if (TryStartRemoteLookFor(radio, forced: ConnectPathKind.SmartLink, radioName)) return;

                var acct = string.IsNullOrWhiteSpace(radio.LastSeenViaAccount)
                    ? Lexicon.Get("connect.selector.this_account") : radio.LastSeenViaAccount;
                _callbacks.ScreenReaderSpeak?.Invoke(
                    Lexicon.Get("connect.selector.force_remote_unavailable",
                        ("radioName", radioName), ("acct", acct)), true);
                return;
            }

            // The ordinary case: walk the radio's chain, first entry first.
            //
            // The skipped rungs are collected but NOT spoken on success. The
            // connect announcement names the path it took — "Connecting to X
            // over SmartLink" already says local did not happen — so narrating
            // the itinerary as well is a tax on the common case. For a radio
            // that normally lives remote, "not on the local network" announces
            // the EXPECTED state as news, on every single connect.
            //
            // The itinerary is only interesting when you arrive nowhere. There
            // the reasons are the whole content, so the exhaustion message below
            // spends them.
            var chain = radio.EffectiveChain;
            var notes = new List<string>();
            for (int i = 0; i < chain.Count; i++)
            {
                var path = chain[i];
                if (path == ConnectPathKind.Local)
                {
                    if (radio.LanAvailable)
                    {
                        CompleteConnect(radio, path, forced: false,
                            fallbacks: chain.Skip(i + 1).ToList());
                        return;
                    }
                    notes.Add(Lexicon.Get("connect.selector.note_not_local"));
                    continue;
                }

                // SmartLink rung.
                if (radio.WanAvailable)
                {
                    CompleteConnect(radio, path, forced: false,
                        fallbacks: chain.Skip(i + 1).ToList());
                    return;
                }
                if (TryStartRemoteLookFor(radio, forced: null, radioName)) return;
                var acctName = string.IsNullOrWhiteSpace(radio.LastSeenViaAccount)
                    ? CurrentAccountEmail() : radio.LastSeenViaAccount;
                notes.Add(string.IsNullOrWhiteSpace(acctName)
                    ? Lexicon.Get("connect.selector.note_not_in_smartlink_list")
                    : Lexicon.Get("connect.selector.note_not_in_account_list", ("acctName", acctName)));
            }

            // Chain exhausted with nothing reachable. Notes are subject-less
            // predicates so the radio is named once at the front rather than
            // once per rung.
            _callbacks.ScreenReaderSpeak?.Invoke(
                notes.Count > 0
                    ? Lexicon.Get("connect.selector.chain_exhausted",
                        ("radioName", radioName),
                        ("notes", string.Join(Lexicon.Get("connect.selector.notes_join"), notes)))
                    : Lexicon.Get("connect.selector.not_reachable", ("radioName", radioName)),
                true);
        }

        /// <summary>
        /// Put a real SmartLink pass in flight for this radio (or note that
        /// one already is), carrying the connect intention so the walk
        /// resumes when the list lands. Returns false when a pass has
        /// already completed this session — the caller then knows the
        /// absence is an answer, not an unasked question.
        /// </summary>
        private bool TryStartRemoteLookFor(RadioListItem radio, ConnectPathKind? forced, string radioName)
        {
            if (_remoteDiscoveryInFlight)
            {
                _pendingConnectSerial = radio.Serial;
                _pendingConnectForced = forced;
                _callbacks.ScreenReaderSpeak?.Invoke(
                    Lexicon.Get("connect.selector.still_looking", ("radioName", radioName)), true);
                return true;
            }
            if (!_remoteListLive)
            {
                _pendingConnectSerial = radio.Serial;
                _pendingConnectForced = forced;
                _callbacks.ScreenReaderSpeak?.Invoke(
                    Lexicon.Get("connect.selector.signing_in_to_look", ("radioName", radioName)), true);
                StartRemoteFlow();
                return true;
            }
            return false;
        }

        /// <summary>
        /// The chain (or the operator's force) has picked the path — announce
        /// it, stamp the dialog's outputs, and close. Spoken before the
        /// dialog closes and the session work starts, never after it
        /// succeeds. The account is named on EVERY SmartLink connect, not
        /// only cross-account ones — symmetry teaches the pattern (TX-safety:
        /// a unified list puts Don's production 6300 one arrow key from
        /// Noel's 8600).
        /// </summary>
        private void CompleteConnect(RadioListItem radio, ConnectPathKind path, bool forced,
            List<ConnectPathKind> fallbacks)
        {
            _openingPass.ConnectStarting();   // #775: the opening pass's lines stop here, queued ones included
            var radioName = RowName(radio);
            bool remote = path == ConnectPathKind.SmartLink;
            // #401: name the account the connect will actually ROUTE THROUGH,
            // not the one that happens to be in play. sendRemoteConnect was
            // already routing through the owning account's held session while
            // this sentence named _currentAccount — so an operator connecting
            // to a foreign radio was told something false at the exact moment
            // a connect might be failing. One resolver answers both.
            var acctEmail = remote
                ? FlexBase.AccountThatWillBroker(radio.Serial, CurrentAccountEmail())
                : CurrentAccountEmail();

            // ***** SAY WHAT IS BEING TRIED, NOT WHAT IS HAPPENING. *****
            //
            // This fires BEFORE the dialog closes and before a single byte has
            // travelled, so it is a prediction. It used to be worded as a
            // report — "Connecting to K5NER over SmartLink as
            // noel@example.com" — which states the path as settled at the one
            // moment nothing has been attempted. When the walk then falls back,
            // the operator has been told something that turned out to be false,
            // and the sentence that corrects it arrives seconds later if at all.
            //
            // "Trying" costs one word and cannot be falsified by a fallback. It
            // also puts this line into the same vocabulary as the rest of the
            // walk, which already says "Trying the local network" when it moves
            // on — so a connect that changes its mind now reads as one
            // continuous itinerary rather than two contradicting claims.
            //
            // THE ACCOUNT IS NAMED ONLY WHEN IT IS NOT THE ONE IN PLAY.
            // Ruled by Noel 2026-08-30.
            //
            // Track A shipped it on every SmartLink connect, reasoning that the
            // brokering account decides whose radio you may key and that a
            // unified list puts Don's production 6300 one arrow key from Noel's
            // own 8600. True, but it spends words on the fifty connects a week
            // to your own radio to cover the rare one that is not.
            //
            // The case AGAINST this, recorded because it is real and was
            // knowingly accepted: naming it only when it differs means the
            // normal case teaches you nothing, so the odd case has to be caught
            // as an ADDITION to a sentence you have stopped listening to
            // closely. An absence is the hardest thing for a listener to
            // register -- but this is not an absence, it is an extra clause on
            // the connect you were already being told about.
            bool foreignAccount =
                !string.IsNullOrWhiteSpace(acctEmail) &&
                !string.Equals(acctEmail, CurrentAccountEmail(),
                               StringComparison.OrdinalIgnoreCase);

            var legName = remote
                ? foreignAccount
                    ? Lexicon.Get("connect.walk.leg_smartlink_as", ("acctEmail", acctEmail))
                    : Lexicon.Get("connect.walk.leg_smartlink")
                : Lexicon.Get("connect.walk.leg_local");
            var connectingLine = Lexicon.Get("connect.selector.connecting",
                ("radioName", radioName), ("legName", legName));
            _callbacks.ScreenReaderSpeak?.Invoke(connectingLine, true);

            // ***** AND HAND THE SAME SENTENCE TO THE WINDOW THAT ARRIVES. *****
            //
            // Task #93: the line above is spoken one statement before this
            // dialog closes, and a screen reader flushes its queue on a window
            // change — so the operator may hear none of it. The connecting
            // window has carried a bare "Connecting to FLEX-8600..." of its own,
            // which meant the WHICH PATH half was the part that reliably went
            // missing, and that is the half worth having: it is what tells you
            // whether the wait you are about to sit through is a LAN connect
            // that should take three seconds or a SmartLink one that can take
            // thirty.
            //
            // Deliberately not deleted above. Naming the RADIO before a session
            // opens is TX-safety wording, not decoration — a unified list puts
            // Don's production 6300 one arrow key from Noel's own 8600. If both
            // land the operator hears the identification twice, which is the
            // right way round for a safety line to fail. The ACCOUNT half now
            // appears only when it is not the one in play (ruled 2026-08-30),
            // so the doubling costs less than it used to.
            SelectedConnectingLine = connectingLine;

            // AS prosign (wait / standing by) alongside the "Connecting to X" speech.
            // Pair with BT which fires at connect-ready in MainWindow.PowerOn.
            if (ScreenReaderOutput.CwNotificationsEnabled) _ = ScreenReaderOutput.PlayCwAS?.Invoke();

            SelectedRigData = radio.RigData;
            SelectedSerial = radio.Serial;
            SelectedLowBW = radio.LowBW;
            SelectedIsRemote = remote;
            SelectedPreferRemotePath = remote;
            SelectedPathForced = forced;
            SelectedFallbackPaths = forced ? new List<ConnectPathKind>() : fallbacks;
            DialogResult = true;
            Close();
        }

        /// <summary>
        /// A SmartLink pass finished while a connect intention was pending.
        /// Resume the walk: connect if the radio turned up, report honestly
        /// if it did not. Never re-queues a pass on failure — that would
        /// loop.
        /// </summary>
        /// <remarks>
        /// <b>A sign-in the operator cancelled ends the intention quietly
        /// (#1244).</b> "Login cancelled" has been said, and it is the only
        /// sentence: the operator said stop, so nothing resumes and nothing
        /// claims SmartLink could not be reached. Only the operator's own close
        /// of a sign-in window is a cancel; every other failure still reports.
        /// </remarks>
        /// <summary>
        /// Whether the landing says the pass's result itself. Not when a
        /// pending connect will resume and say its own sentence about the
        /// radio, except on a list that came with radios, where the loaded
        /// line comes before the connect's "Trying..." as it always has
        /// (#1387 repair round 1). Pure.
        /// </summary>
        internal static bool LandingSaysResult(RemotePassOutcome outcome, bool pendingConnectWillResume)
            => !pendingConnectWillResume || outcome == RemotePassOutcome.Live;

        /// <summary>
        /// Whether <see cref="ResumePendingConnect"/> would get as far as
        /// speaking for <paramref name="outcome"/>: the same guards, read
        /// before it runs. A cancelled sign-in, a closed window, or a row the
        /// list no longer holds end it quietly.
        /// </summary>
        private bool PendingConnectWillResume(RemotePassOutcome outcome)
        {
            var serial = _pendingConnectSerial;
            if (string.IsNullOrEmpty(serial)) return false;
            if (outcome == RemotePassOutcome.SignInCancelled) return false;
            if (!IsLoaded) return false;
            lock (_radiosLock)
            {
                return _radiosList.Any(r =>
                    string.Equals(r.Serial, serial, StringComparison.OrdinalIgnoreCase));
            }
        }

        private void ResumePendingConnect(RemotePassOutcome outcome)
        {
            var serial = _pendingConnectSerial;
            var forced = _pendingConnectForced;
            _pendingConnectSerial = null;
            _pendingConnectForced = null;
            if (string.IsNullOrEmpty(serial)) return;
            if (outcome == RemotePassOutcome.SignInCancelled)
            {
                Tracing.TraceLine(
                    "RigSelector.ResumePendingConnect: the operator cancelled the SmartLink sign-in; the pending connect is dropped, nothing failed",
                    System.Diagnostics.TraceLevel.Info);
                return;
            }

            // The pass can land after the operator cancelled the dialog;
            // setting DialogResult on a closed window throws.
            if (!IsLoaded) return;

            RadioListItem? row;
            lock (_radiosLock)
            {
                row = _radiosList.FirstOrDefault(r =>
                    string.Equals(r.Serial, serial, StringComparison.OrdinalIgnoreCase));
            }
            if (row == null) return;

            if (!RemotePassOutcomes.ListIsLive(outcome))
            {
                _callbacks.ScreenReaderSpeak?.Invoke(
                    Lexicon.Get("connect.selector.smartlink_unreachable", ("radioName", RowName(row))), true);
                return;
            }

            // Re-enter the walk. With the list now live, every rung answers
            // immediately: found means connect, absent means the walk moves
            // on or reports — no second Enter required.
            DoConnect(row, forced);
        }

        /// <summary>
        /// When true, suppresses the LowBWCheckBox's Checked / Unchecked handler
        /// so we can programmatically sync the checkbox state from the newly
        /// selected radio without that programmatic IsChecked write being
        /// interpreted as a user toggle. WPF raises Checked / Unchecked on every
        /// IsChecked change, so without this flag SelectionChanged → set
        /// IsChecked → handler → re-write radio.LowBW would either no-op or
        /// silently clobber state we just read.
        /// </summary>
        private bool _suppressLowBWCheckboxEvent;
        private bool _suppressGlobalAutoConnectEvent;
        private bool _suppressPathComboEvent;

        private void LowBWCheckBox_Changed(object sender, RoutedEventArgs e)
        {
            if (_suppressLowBWCheckboxEvent) return;
            var radio = GetSelectedRadio();
            if (radio == null)
            {
                // Defensive: checkbox should be disabled when nothing is selected,
                // but in case some focus/keyboard race fires the event anyway,
                // resync the visual to "off" without complaining at the user.
                _suppressLowBWCheckboxEvent = true;
                LowBWCheckBox.IsChecked = false;
                _suppressLowBWCheckboxEvent = false;
                return;
            }
            radio.LowBW = LowBWCheckBox.IsChecked == true;
            // #128: an operator-facing boolean answers back. The defensive
            // resync path above returns before this line, so a checkbox the
            // code snapped back to off never claims a toggle happened.
            EarconPlayer.ToggleTone(radio.LowBW);
            RefreshRadiosList();
            // RefreshRadiosList clears + re-adds; restore selection by serial so
            // arrow-key context isn't lost. SelectionChanged will re-sync the
            // checkbox from the (now updated) radio.LowBW — no churn because the
            // bit we just wrote is the same bit it'll read back.
            for (int i = 0; i < RadiosBox.Items.Count; i++)
            {
                if (RadiosBox.Items[i] is RadioListItem r && r.Serial == radio.Serial)
                {
                    RadiosBox.SelectedIndex = i;
                    break;
                }
            }
        }

        // ------------------------------------------------------------------
        // Connection path preference (persisted per radio)
        // ------------------------------------------------------------------

        // The option labels ARE the explanation (task #107).
        //
        // Each of these used to be a short identifier ("Local network first")
        // followed, on every arrow press, by a spoken sentence saying what it
        // meant ("This radio will connect over the local network first, falling
        // back to SmartLink."). NVDA reads the item itself, so that was the
        // same fact twice, and the second copy took four times as long to say.
        //
        // Fold the meaning into the label and the arrow announcement IS the
        // answer — one utterance, chosen by us, spoken by the screen reader the
        // operator already tuned to their own rate. Same precedent as commit
        // d09f0e50: names are identifiers, and where the identifier can carry
        // the meaning honestly, nothing else needs to say it.
        //
        // Keep these in step with the context menu's Default Connection Path
        // submenu, which writes the same store — ONE vocabulary, so a setting
        // changed by one door reads identically at the other.
        // Lexicon-backed, so no longer const — a const must be a compile-time
        // literal. Still one vocabulary shared by the combo, the menu and speech.
        private static string PathAutomatic => Lexicon.Get("connect.selector.path_automatic");
        private static string PathLocalFirst => Lexicon.Get("connect.selector.path_local_first");
        private static string PathSmartLinkFirst => Lexicon.Get("connect.selector.path_smartlink_first");

        /// <summary>
        /// What the path control should currently be showing. Compared before
        /// every rebuild because a LAN radio re-announces about once a second,
        /// and tearing the combo's items down that often would fight a user who
        /// is arrowing through it.
        /// </summary>
        private string PathKey()
        {
            var r = GetSelectedRadio();
            // The learned value is part of the key because it changes the
            // automatic option's WORDING. Leaving it out meant a row whose
            // trend arrived after the combo was first built kept saying plain
            // "Automatic" while walking the learned order.
            return r == null
                ? "<none>"
                : $"{r.Serial}|{string.Join(",", r.PathChain)}|{r.LearnedPath}";
        }

        private string _pathAffordanceKey = "";

        /// <summary>
        /// Rebuild the path control for the current selection. It edits the
        /// PERSISTED per-radio preference now — the ordered chain a connect
        /// walks — and it is enabled for every known radio, not only
        /// dual-homed ones: the preference matters most for exactly the
        /// radios the app believes have one home (symptom 1: Don's radio,
        /// believed local, with no way to say "SmartLink first"). One store,
        /// two doors: this combo and the context menu's Default Connection
        /// Path submenu write the same chain.
        /// </summary>
        private void SyncPathAffordance()
        {
            var key = PathKey();
            if (key == _pathAffordanceKey) return;
            _pathAffordanceKey = key;

            var radio = GetSelectedRadio();
            _suppressPathComboEvent = true;
            try
            {
                PathCombo.Items.Clear();
                if (radio == null)
                {
                    PathCombo.IsEnabled = false;
                    System.Windows.Automation.AutomationProperties.SetName(
                        PathCombo, Lexicon.Get("connect.selector.path_combo_name_none"));
                    JJFlexHelp.SetText(PathCombo, PathComboHelp + " " + DescribeLearningState());
                    return;
                }

                // Task #79: when the trend has prefilled the order, the
                // automatic option SAYS SO. A prefill the operator cannot
                // perceive is a prefill they cannot disagree with, which is
                // how a learned value quietly becomes a decision nobody made.
                // To reject it, pick one of the explicit orders below — those
                // are stored choices and a stored choice always wins.
                PathCombo.Items.Add(
                    radio.ChainIsLearned
                        ? (radio.LearnedPath == ConnectPathKind.SmartLink ? Lexicon.Get("connect.selector.path_learned_smartlink") : Lexicon.Get("connect.selector.path_learned_local"))
                        : PathAutomatic);
                PathCombo.Items.Add(PathLocalFirst);
                PathCombo.Items.Add(PathSmartLinkFirst);
                PathCombo.SelectedIndex =
                    radio.PathChain.Count == 0 ? 0
                    : radio.PathChain[0] == ConnectPathKind.SmartLink ? 2
                    : 1;
                PathCombo.IsEnabled = true;
                // Name is a LABEL, not documentation. This used to carry a
                // 29-word paragraph, which a screen reader reads in full on
                // every single focus — before it ever says "combo box". The
                // explanation it held is already in KeyboardReference.md under
                // Alt+P, nearly word for word, and that reaches the operator
                // through F1 when they ask for it rather than every time they
                // arrow past. Cost of a Name is paid on every visit; value is
                // paid once.
                System.Windows.Automation.AutomationProperties.SetName(
                    PathCombo, Lexicon.Get("connect.selector.path_combo_name"));

                // The Ctrl+F1 explanation, composed here rather than in XAML
                // because its last sentence has to report the CURRENT learning
                // setting — including the off state, which is the one most
                // easily left unsaid (task #102). On-demand, so a sentence
                // about a setting most operators never touch costs nothing on
                // focus.
                JJFlexHelp.SetText(PathCombo, PathComboHelp + " " + DescribeLearningState());
            }
            finally
            {
                _suppressPathComboEvent = false;
            }
        }

        private static string PathComboHelp => Lexicon.Get("connect.selector.path_combo_help");

        /// <summary>
        /// Where path learning currently stands, in one sentence, honest about
        /// the OFF state. Says where to change it, because the setting lives in
        /// Settings and the question gets asked here.
        /// </summary>
        private static string DescribeLearningState()
        {
            var cfg = ConnectPathLearningConfig.Current;
            return cfg.LearnFromHistory
                ? Lexicon.Get("connect.selector.learning_on",
                    ("trendThreshold", cfg.TrendThreshold))
                : Lexicon.Get("connect.selector.learning_off");
        }

        private void PathCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressPathComboEvent) return;
            var radio = GetSelectedRadio();
            if (radio == null) return;

            var chain = PathCombo.SelectedIndex switch
            {
                1 => new List<ConnectPathKind> { ConnectPathKind.Local, ConnectPathKind.SmartLink },
                2 => new List<ConnectPathKind> { ConnectPathKind.SmartLink, ConnectPathKind.Local },
                _ => new List<ConnectPathKind>(),
            };
            // No confirmation from this door. The screen reader has just read
            // the combo item, whose label now carries the whole meaning — see
            // the label constants. Task #107.
            SetPathChainForRow(radio, chain, confirm: false);
        }

        /// <summary>
        /// Persist a path-chain choice for one row and announce honestly —
        /// a spoken success over a declined save is a promise the next
        /// launch breaks. Shared by the combo and the context menu.
        /// </summary>
        /// <param name="confirm">
        /// Whether to speak a confirmation on SUCCESS. False for the combo,
        /// where the screen reader has just read the chosen item and a spoken
        /// restatement is the same fact twice (#107). True for the context
        /// menu, where the menu closes on click and the operator lands back on
        /// the radio list with nothing on screen to say what happened.
        /// <para>A FAILED save always speaks, whatever this says: silence over
        /// a setting that did not stick is the lying-receipt bug.</para>
        /// </param>
        private void SetPathChainForRow(
            RadioListItem radio, List<ConnectPathKind> chain, bool confirm)
        {
            bool same = radio.PathChain.SequenceEqual(chain);
            if (same) return;

            // The operator's choice is taken whether or not the disk agrees.
            // Refusing an intent because a file was locked hands our problem to
            // them, and "nothing was changed" reads as an error they caused and
            // could fix — which they cannot. So: apply it, then be honest about
            // how long it will last.
            bool persisted = KnownRadioRoster.SetPathChain(radio.Serial, chain);
            radio.PathChain = chain;
            // The combo already shows the new choice; re-syncing it from the
            // list refresh below would rip its items out from under the user's
            // focus for no change they can perceive.
            _pathAffordanceKey = PathKey();

            // The chosen order, in the SAME words the combo item and the menu
            // item use. Dropped from this: the "This radio will..." prefix the
            // sentences used to carry — the operator is looking at that radio's
            // row and just acted on that radio's menu, so naming it again is
            // the third time in one gesture.
            string order = DescribePathChain(chain);

            // Only mention persistence when it failed. Saying "and it is saved"
            // on every success is noise; saying nothing when it did NOT save is
            // the lying-receipt bug. The reason lives in the trace file, which
            // is where a support conversation can actually use it.
            if (!persisted)
            {
                _callbacks.ScreenReaderSpeak?.Invoke(
                    Lexicon.Get("connect.selector.path_not_persisted", ("order", order)),
                    true);
            }
            else if (confirm)
            {
                _callbacks.ScreenReaderSpeak?.Invoke(
                    Lexicon.Get("connect.selector.path_confirmed", ("order", order)), true);
            }

            RefreshRadiosList();
            ReselectBySerial(radio.Serial);
        }

        /// <summary>
        /// One chain, in words — the single vocabulary shared by the combo
        /// items, the context-menu items and the spoken confirmation. Three
        /// surfaces described this in three slightly different ways before
        /// #107, which is how "falling back to" and "then" ended up meaning the
        /// same thing in one dialog.
        /// </summary>
        private static string DescribePathChain(IReadOnlyList<ConnectPathKind> chain)
        {
            if (chain.Count == 0) return PathAutomatic;

            // A one-entry chain means "this path only, never fall back" — the
            // thing that makes force-remote a valid hole-punch test instrument.
            // No door in this dialog stores one today, but describing it as
            // "first, then the other" would be a flat lie if one ever did.
            if (chain.Count == 1)
            {
                return (chain[0] == ConnectPathKind.SmartLink ? Lexicon.Get("connect.selector.path_smartlink_only") : Lexicon.Get("connect.selector.path_local_only"));
            }

            return chain[0] == ConnectPathKind.SmartLink ? PathSmartLinkFirst : PathLocalFirst;
        }

        /// <summary>
        /// The radio's name for SPEECH. Blank and the literal sentinel
        /// "Unknown" both mean "no name" — the radio reports "Unknown" when it
        /// has none, and this used to pass it straight through, so a connect
        /// announced "Connecting to Unknown on the local network" and then
        /// "Connected to Unknown. Waiting for slice..." for a radio the
        /// operator had just picked by name (found 2026-08-17 in a verbose
        /// speech trace, which then said "Connected to FLEX-8600" three lines
        /// later once the real name resolved).
        ///
        /// DisplayText already guarded against the same sentinel and this did
        /// not — two readers of one field, one of them informed. Kept in sync
        /// via NameIsMissing so the next reader cannot drift again.
        /// </summary>
        private static string RowName(RadioListItem r) =>
            !RadioListItem.NameIsMissing(r.UserLabel) ? r.UserLabel
            : !RadioListItem.NameIsMissing(r.Name) ? r.Name
            : Lexicon.Get("connect.selector.this_radio");

        private void ReselectBySerial(string serial)
        {
            for (int i = 0; i < RadiosBox.Items.Count; i++)
            {
                if (RadiosBox.Items[i] is RadioListItem r && r.Serial == serial)
                {
                    RadiosBox.SelectedIndex = i;
                    return;
                }
            }
        }

        // ------------------------------------------------------------------
        // Favorites
        // ------------------------------------------------------------------

        private void RadiosBox_ContextMenuOpening(object sender, ContextMenuEventArgs e)
        {
            PrepareRadioContextMenu();
        }

        /// <summary>
        /// Per-open menu prep (favorite item retitle/enable). Shared between
        /// the automatic route (ContextMenuOpening, mouse right-click) and the
        /// keyboard route — a manual IsOpen = true does NOT raise
        /// ContextMenuOpening, so prep that lives only in that handler
        /// silently goes stale for keyboard users.
        /// </summary>
        private void PrepareRadioContextMenu()
        {
            var radio = GetSelectedRadio();
            bool fav = radio?.IsFavorite == true;
            FavoriteMenuItem.Header = (fav ? Lexicon.Get("connect.selector.menu_remove_favorite") : Lexicon.Get("connect.selector.menu_add_favorite"));
            System.Windows.Automation.AutomationProperties.SetName(FavoriteMenuItem,
                (fav ? Lexicon.Get("connect.selector.menu_remove_favorite_name") : Lexicon.Get("connect.selector.menu_add_favorite_name")));
            FavoriteMenuItem.IsEnabled = radio != null;
            ConnectLocalMenuItem.IsEnabled = radio != null;
            ConnectRemoteMenuItem.IsEnabled = radio != null;
            // The list item wears its state: before a successful pass it
            // shows the radios, after one it refreshes them (the server
            // sends its list once per TLS session, so a repeat is a
            // session-cycling refresh).
            RemoteListMenuItem.Header = (_remoteListLive ? Lexicon.Get("connect.selector.menu_refresh_remote") : Lexicon.Get("connect.selector.menu_show_remote"));
            System.Windows.Automation.AutomationProperties.SetName(RemoteListMenuItem,
                (_remoteListLive ? Lexicon.Get("connect.selector.menu_refresh_remote_name") : Lexicon.Get("connect.selector.menu_show_remote_name")));
            // Task #102: only offer to forget something there is something to
            // forget. An always-enabled item that answers "there was nothing
            // learned for this radio" is an item that teaches the operator to
            // stop trusting it.
            RemoveRadioMenuItem.IsEnabled = radio != null;

            bool hasLearned = radio?.LearnedPath.HasValue == true;
            ForgetLearnedPathMenuItem.IsEnabled = hasLearned;
            System.Windows.Automation.AutomationProperties.SetName(ForgetLearnedPathMenuItem,
                (hasLearned ? Lexicon.Get("connect.selector.menu_forget_learned_name") : Lexicon.Get("connect.selector.menu_forget_learned_name_none")));

            BuildPreferredAccountSubmenu(radio);
            BuildDefaultPathSubmenu(radio);
        }

        /// <summary>
        /// Forget what this radio's history taught (task #102), door one of
        /// two — Settings does every radio at once.
        ///
        /// <para><b>What it clears, and why there is no smaller option:</b> the
        /// radio's connection history ring. A learned path is not stored
        /// anywhere; <see cref="ConnectPathPolicy"/> derives it from that ring
        /// each time it is asked. "Forget the conclusion but keep the evidence"
        /// would leave the conclusion to be re-derived within milliseconds, so
        /// offering it would be offering a lie. The confirmation says so, and
        /// names the diagnostic value that goes with it.</para>
        /// </summary>
        private void ForgetLearnedPathMenuItem_Click(object sender, RoutedEventArgs e)
        {
            var radio = GetSelectedRadio();
            if (radio == null)
            {
                new MessageDialog { Title = SelectRadioTitle, Message = MustSelect, Owner = this }.ShowDialog();
                RadiosBox.Focus();
                return;
            }

            var rowName = RowName(radio);
            var confirm = new ConfirmActionDialog(
                Lexicon.Get("connect.selector.forget_title"),
                Lexicon.Get("connect.selector.forget_body", ("rowName", rowName)),
                new[]
                {
                    Lexicon.Get("connect.selector.forget_warning_history"),
                    Lexicon.Get("connect.selector.forget_warning_choice"),
                    Lexicon.Get("connect.selector.forget_warning_restart"),
                },
                question: Lexicon.Get("connect.selector.forget_question", ("rowName", rowName)),
                yesLabel: Lexicon.Get("connect.selector.forget_yes"),
                noLabel: Lexicon.Get("connect.selector.forget_no"))
            {
                Owner = this,
            };

            if (confirm.ShowDialog() != true)
            {
                _callbacks.ScreenReaderSpeak?.Invoke(Lexicon.Get("connect.selector.forget_declined"), true);
                FocusRadioList();
                return;
            }

            if (!ConnectionHistory.Clear(radio.Serial))
            {
                _callbacks.ScreenReaderSpeak?.Invoke(
                    Lexicon.Get("connect.selector.forget_failed"), true);
                FocusRadioList();
                return;
            }

            // Drop the memo as well as the file. It is cached for the life of
            // this dialog precisely so a LAN radio's once-a-second announcement
            // does not re-read a JSON file — which also means a stale entry
            // here would keep the row saying "learned" over a store that no
            // longer says anything.
            lock (_learnedPaths) { _learnedPaths.Remove(radio.Serial); }
            radio.LearnedPath = null;
            _pathAffordanceKey = "";
            SyncPathAffordance();

            _callbacks.ScreenReaderSpeak?.Invoke(
                Lexicon.Get("connect.selector.forget_done", ("rowName", rowName)),
                true);
            RefreshRadiosList();
            ReselectBySerial(radio.Serial);
            FocusRadioList();
        }

        /// <summary>
        /// The per-row Default Connection Path submenu — door two to the same
        /// per-radio chain the path combo edits. Checkable so the current
        /// choice announces itself.
        /// </summary>
        private void BuildDefaultPathSubmenu(RadioListItem? radio)
        {
            DefaultPathMenuItem.Items.Clear();
            DefaultPathMenuItem.IsEnabled = radio != null;
            if (radio == null) return;

            // ONE label, used as the header AND as the accessible name. They
            // were different strings until #107 — "Local Network First" on
            // screen, "Local network first, falling back to SmartLink." by
            // ear — and the row text elsewhere in this file already carries the
            // rule those two broke: what a sighted user reads and what a screen
            // reader says must not diverge. Same constants as the combo, so a
            // path set at one door reads identically at the other.
            void AddChoice(string label, List<ConnectPathKind> chain, bool isChecked)
            {
                var item = new MenuItem { Header = label, IsCheckable = true, IsChecked = isChecked };
                System.Windows.Automation.AutomationProperties.SetName(item, label);
                // Confirm here: clicking closes the menu and drops the operator
                // back on the radio list, so nothing on screen would otherwise
                // say what the click did.
                item.Click += (_, _) => SetPathChainForRow(radio, chain, confirm: true);
                DefaultPathMenuItem.Items.Add(item);
            }

            AddChoice(PathAutomatic,
                new List<ConnectPathKind>(),
                radio.PathChain.Count == 0);
            AddChoice(PathLocalFirst,
                new List<ConnectPathKind> { ConnectPathKind.Local, ConnectPathKind.SmartLink },
                radio.PathChain.Count > 0 && radio.PathChain[0] == ConnectPathKind.Local);
            AddChoice(PathSmartLinkFirst,
                new List<ConnectPathKind> { ConnectPathKind.SmartLink, ConnectPathKind.Local },
                radio.PathChain.Count > 0 && radio.PathChain[0] == ConnectPathKind.SmartLink);
        }

        private void ConnectLocalMenuItem_Click(object sender, RoutedEventArgs e)
        {
            var radio = GetSelectedRadio();
            if (radio == null)
            {
                new MessageDialog { Title = SelectRadioTitle, Message = MustSelect, Owner = this }.ShowDialog();
                RadiosBox.Focus();
                return;
            }
            DoConnect(radio, ConnectPathKind.Local);
        }

        private void ConnectRemoteMenuItem_Click(object sender, RoutedEventArgs e)
        {
            var radio = GetSelectedRadio();
            if (radio == null)
            {
                new MessageDialog { Title = SelectRadioTitle, Message = MustSelect, Owner = this }.ShowDialog();
                RadiosBox.Focus();
                return;
            }
            DoConnect(radio, ConnectPathKind.SmartLink);
        }

        private void RemoteListMenuItem_Click(object sender, RoutedEventArgs e)
        {
            StartRemoteFlow();
        }

        /// <summary>
        /// Phase 2, door one: the per-row Preferred Account submenu. Rebuilt
        /// on every open because the saved-account roster can change while the
        /// selector is up. Checkable items so the current binding announces
        /// itself; "Automatic" clears the preference and resolution falls back
        /// to the observation, then the default.
        /// </summary>
        private void BuildPreferredAccountSubmenu(RadioListItem? radio)
        {
            PreferredAccountMenuItem.Items.Clear();
            PreferredAccountMenuItem.IsEnabled = radio != null;
            if (radio == null) return;

            var auto = new MenuItem
            {
                Header = Lexicon.Get("connect.selector.menu_account_automatic"),
                IsCheckable = true,
                IsChecked = string.IsNullOrWhiteSpace(radio.PreferredAccount),
            };
            System.Windows.Automation.AutomationProperties.SetName(auto,
                Lexicon.Get("connect.selector.menu_account_automatic_name"));
            auto.Click += (_, _) => SetPreferredAccountForRow(radio, "");
            PreferredAccountMenuItem.Items.Add(auto);

            foreach (var acct in Radios.FlexBase.SharedAccountManager.Accounts)
            {
                var email = acct.Email;
                if (string.IsNullOrWhiteSpace(email)) continue;
                var label = string.IsNullOrWhiteSpace(acct.FriendlyName)
                            || string.Equals(acct.FriendlyName, email, StringComparison.OrdinalIgnoreCase)
                    ? email
                    : Lexicon.Get("connect.selector.account_label",
                        ("friendlyName", acct.FriendlyName), ("email", email));
                var item = new MenuItem
                {
                    // "_" in a header is an access-key marker; emails keep theirs.
                    Header = label.Replace("_", "__"),
                    IsCheckable = true,
                    IsChecked = string.Equals(radio.PreferredAccount, email, StringComparison.OrdinalIgnoreCase),
                };
                System.Windows.Automation.AutomationProperties.SetName(item, label);
                item.Click += (_, _) => SetPreferredAccountForRow(radio, email);
                PreferredAccountMenuItem.Items.Add(item);
            }
        }

        /// <summary>
        /// Persist a preferred-account choice for one row. A choice, not an
        /// observation: sightings write LastSeenViaAccount and never touch
        /// this. Announces failure honestly — a spoken success over a
        /// declined save is a promise the next launch breaks.
        /// </summary>
        private void SetPreferredAccountForRow(RadioListItem radio, string email)
        {
            if (!KnownRadioRoster.SetPreferredAccount(radio.Serial, email))
            {
                _callbacks.ScreenReaderSpeak?.Invoke(
                    Lexicon.Get("connect.selector.preferred_account_save_failed"),
                    true);
                return;
            }

            radio.PreferredAccount = email;
            // The connect's answer changes with the choice (#405 J10): asked
            // again now the choice is saved, outside the list lock.
            radio.ConnectAccount = Radios.FlexBase.RadioListAccountFor(radio.Serial, out bool ruledOut);
            radio.EverySavedListRuledItOut = ruledOut;
            radio.AccountAskedOfThePlan = !string.IsNullOrWhiteSpace(radio.Serial);
            var current = CurrentAccountEmail();
            radio.ForeignAccount = RadioListItem.BoundElsewhere(radio.BoundAccount, current);

            var rowName = RowName(radio);
            _callbacks.ScreenReaderSpeak?.Invoke(
                string.IsNullOrWhiteSpace(email)
                    ? Lexicon.Get("connect.selector.preferred_account_cleared", ("rowName", rowName))
                    : Lexicon.Get("connect.selector.preferred_account_set",
                        ("rowName", rowName), ("email", email)),
                true);
            RefreshRadiosList();
            ReselectBySerial(radio.Serial);
            if (RadiosBox.IsKeyboardFocusWithin) FocusRadioList();
        }

        /// <summary>
        /// Phase 0.5e: open the row context menu from Shift+F10 or the
        /// Applications key, anchored to the selected row so it appears where
        /// a sighted operator expects and where a magnifier user is looking.
        /// Escape closes it natively; WPF announces it as a menu.
        /// </summary>
        private void OpenRadioContextMenuFromKeyboard()
        {
            var menu = RadiosBox.ContextMenu;
            if (menu == null) return;

            PrepareRadioContextMenu();

            var anchor = RadiosBox.SelectedIndex >= 0
                ? RadiosBox.ItemContainerGenerator.ContainerFromIndex(RadiosBox.SelectedIndex) as System.Windows.UIElement
                : null;
            menu.PlacementTarget = anchor ?? RadiosBox;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.IsOpen = true;
        }

        private void FavoriteMenuItem_Click(object sender, RoutedEventArgs e)
        {
            var radio = GetSelectedRadio();
            if (radio == null)
            {
                new MessageDialog { Title = SelectRadioTitle, Message = MustSelect, Owner = this }.ShowDialog();
                RadiosBox.Focus();
                return;
            }

            bool wanted = !radio.IsFavorite;
            if (!KnownRadioRoster.SetFavorite(radio.Serial, wanted))
            {
                // The store declined. Saying "added to favorites" here would be a
                // promise the next launch breaks.
                _callbacks.ScreenReaderSpeak?.Invoke(
                    Lexicon.Get("connect.selector.favorite_save_failed"),
                    true);
                return;
            }

            radio.IsFavorite = wanted;
            _callbacks.ScreenReaderSpeak?.Invoke(
                (wanted ? Lexicon.Get("connect.selector.favorite_added",
                    ("rowName", RowName(radio))) : Lexicon.Get("connect.selector.favorite_removed",
                    ("rowName", RowName(radio)))),
                true);
            // Reorder: favourites sort to the top, so marking one IS a request
            // to move it. The row the operator was standing on is the row that
            // moves, and ReselectBySerial below carries the selection with it.
            RefreshRadiosList(reorder: true);
            ReselectBySerial(radio.Serial);
            if (RadiosBox.IsKeyboardFocusWithin) FocusRadioList();
        }

        // ------------------------------------------------------------------
        // Removing a radio (task #98)
        // ------------------------------------------------------------------

        private void RemoveRadioMenuItem_Click(object sender, RoutedEventArgs e)
        {
            var radio = GetSelectedRadio();
            if (radio == null)
            {
                new MessageDialog { Title = SelectRadioTitle, Message = MustSelect, Owner = this }.ShowDialog();
                RadiosBox.Focus();
                return;
            }
            RemoveRadio(radio);
        }

        /// <summary>
        /// Take a radio off the list, at a scope the operator chooses inside
        /// the confirmation. Shared by the Delete key and the context menu —
        /// two doors, one behaviour, by construction rather than by discipline.
        /// </summary>
        private void RemoveRadio(RadioListItem radio)
        {
            var rowName = RowName(radio);

            // The radio you are USING is not removable. Deleting its settings
            // out from under a live session would have the app writing per-radio
            // state back to a directory it just deleted, and hiding a radio that
            // is plainly on screen and connected is incoherent. Refuse and say
            // what to do instead — a refusal with a route is help; a refusal
            // without one is a wall.
            var rig = _callbacks.GetCurrentRig?.Invoke();
            bool connectedToThis = rig != null && rig.IsConnected
                && (string.Equals(rig.ConnectedSerial, radio.Serial, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(rig.SelectedRadioSerial, radio.Serial, StringComparison.OrdinalIgnoreCase));
            if (connectedToThis)
            {
                new MessageDialog
                {
                    Title = Lexicon.Get("connect.selector.in_use_title"),
                    Message = Lexicon.Get("connect.selector.in_use_body", ("rowName", rowName)),
                    Owner = this,
                }.ShowDialog();
                FocusRadioList();
                return;
            }

            var dialog = new RemoveRadioDialog(rowName, radio.IsLive, radio.AutoConnect)
            {
                Owner = this,
            };
            if (dialog.ShowDialog() != true)
            {
                _callbacks.ScreenReaderSpeak?.Invoke(
                    Lexicon.Get("connect.selector.remove_declined", ("rowName", rowName)), true);
                FocusRadioList();
                return;
            }

            bool deleteSettings = dialog.DeleteSettings;

            // Auto-connect first, and whatever else happens. A startup that
            // hunts for a radio the operator just removed is the app arguing
            // with them once a day, and the roster row carrying the
            // "[AutoConnect]" marker is about to disappear along with the only
            // place that setting was visible.
            if (radio.AutoConnect)
            {
                try
                {
                    _callbacks.SaveAutoConnectSettings(
                        radio.Serial, radio.Name, radio.IsRemote, radio.LowBW, false);
                    radio.AutoConnect = false;
                }
                catch (Exception ex)
                {
                    Tracing.TraceLine(
                        $"RigSelector.RemoveRadio({radio.Serial}): clearing auto-connect: {ex.Message}",
                        System.Diagnostics.TraceLevel.Warning);
                }
            }

            bool ok = KnownRadioRoster.Remove(radio.Serial, deleteSettings);

            // Drop the row whether or not the store cooperated: the operator
            // asked, and refusing an intent because a file was locked hands our
            // problem to them. What we owe is the truth about how long it will
            // last, which the speech below tells them.
            lock (_radiosLock)
            {
                _radiosList.RemoveAll(r =>
                    string.Equals(r.Serial, radio.Serial, StringComparison.OrdinalIgnoreCase));
            }
            lock (_learnedPaths) { _learnedPaths.Remove(radio.Serial); }
            // Let a fresh sighting re-record. That is what clears the hidden
            // flag for a radio that turns out to still be there — without
            // this, the once-per-session guard would suppress the very write
            // that brings a live radio back.
            lock (_sightingsRecorded) { _sightingsRecorded.Remove(radio.Serial); }
            _pathAffordanceKey = "";
            RefreshRadiosList();
            SyncPathAffordance();

            string speech;
            if (!ok)
            {
                speech = Lexicon.Get("connect.selector.remove_not_persisted", ("rowName", rowName));
            }
            else if (deleteSettings)
            {
                speech = Lexicon.Get("connect.selector.remove_with_settings", ("rowName", rowName));
            }
            else if (radio.IsLive)
            {
                // Say it BEFORE it happens rather than letting the operator
                // discover it. The dialog warned; this is the receipt matching
                // the warning.
                speech = Lexicon.Get("connect.selector.remove_live", ("rowName", rowName));
            }
            else
            {
                speech = Lexicon.Get("connect.selector.remove_offline", ("rowName", rowName));
            }

            _callbacks.ScreenReaderSpeak?.Invoke(speech, true);

            // Land somewhere real. The row that had focus no longer exists, and
            // WPF's fallback after a modal closes is the top of the tab order,
            // which is not where the operator was.
            if (RadiosBox.Items.Count > 0) FocusRadioList();
            else RadiosBox.Focus();
        }

        private Action? _closeConnecting;

        /// <summary>True while a Remote discovery pass is running.</summary>
        private bool _remoteDiscoveryInFlight;

        /// <summary>
        /// True once a remote pass has succeeded (SmartLink session live).
        /// From then on the context menu's remote-list item is "Refresh
        /// Remote List": with a live session, re-running discovery can never
        /// yield anything new — the server sends the radio list once per TLS
        /// session — so the only meaningful repeat action is a
        /// session-cycling refresh. No timer: "listed" is a state, not a
        /// five-second window (Noel, 2026-08-06).
        /// </summary>
        private bool _remoteListLive;

        /// <summary>
        /// True while Switch Account's accounts window is open over the picker
        /// (#1233). The picker is Win32-disabled then, and anything that
        /// activates it or moves its focus hands the keyboard to a window the
        /// operator cannot see is in front: WPF routes the accounts window's
        /// keys to the picker's focused row, so the arrows read radios while
        /// Tab finds accounts, which is exactly what was reported.
        /// </summary>
        private bool _accountWindowOpen;

        /// <summary>
        /// A remote pass that ended while the accounts window was open: its
        /// landing (repaint, result sentence, focus) waits here, and runs when
        /// the window closes on the same account, or is dropped when the
        /// operator chose another, whose own pass then lands instead (#1233).
        /// </summary>
        private Action? _passLandingHeld;

        /// <summary>
        /// The account an account switch chose while a remote pass for the
        /// previous account was still running, or null when none waits. That
        /// pass's landing starts this account's pass instead of showing the
        /// old account's list; before #1233 the new pass was refused as
        /// "already running" and the chosen account's radios were never
        /// fetched.
        /// </summary>
        private string? _switchWaitingAccount;

        /// <summary>
        /// The identity of the newest remote pass: each start takes the next
        /// number, and the pass carries it to its landing (#1233 repair 1).
        /// Only the landing of the newest pass may mark the list live, speak,
        /// resume a pending connect or take focus.
        /// </summary>
        /// <remarks>
        /// The SmartLink thread clears <see cref="_remoteDiscoveryInFlight"/>
        /// before the landing it posts has run, so a switch can start the
        /// chosen account's pass in between. Without this, the old pass's
        /// landing then ran as if it were the new one: it named the chosen
        /// account over the old account's list, took the new pass's
        /// announcement, resumed a pending connect with the old outcome, and
        /// left the list marked live after the chosen account's pass failed
        /// (Codex's check of #1233, B2). UI thread only.
        /// </remarks>
        private long _passGeneration;

        /// <summary>
        /// Which account's SmartLink list carried a serial, when a test sets
        /// it; null, as in the app, reads FlexBase's WAN bank (#1233 repair 1).
        /// See <see cref="WanListedBy"/>.
        /// </summary>
        private Func<string, string>? _wanListedBy;

        /// <summary>
        /// The account whose SmartLink list carried this serial, "" when no
        /// list has: the same answer the roster records a sighting under
        /// (<see cref="Radios.FlexBase.WanAccountForSerial"/>).
        /// </summary>
        private string WanListedBy(string serial)
            => (_wanListedBy ?? Radios.FlexBase.WanAccountForSerial)(serial) ?? "";

        /// <param name="forceSessionCycle">
        /// Take the session-cycling refresh path even if no remote pass has
        /// succeeded yet. An account switch needs this: the server sends its
        /// radio list once per TLS session, so reusing the previous account's
        /// live session would hand back the previous account's radios.
        /// </param>
        /// <param name="operatorInitiated">
        /// True when the operator asked for this pass right now - the context
        /// menu, the Remote key, a connect that needs SmartLink. False for the
        /// AutoStartRemote pass, which runs because of a standing preference
        /// rather than a decision made at this moment (task #85).
        ///
        /// <para>It changes two things and nothing else. A background pass does
        /// not put a window over the radio list the operator is reading, and it
        /// narrates itself at Diagnostic rather than unconditionally. The work,
        /// the fallbacks, the list delta and the failure reporting are
        /// identical - a background pass that fails still says so.</para>
        /// </param>
        /// <param name="switchedTo">
        /// The account an account switch started this pass for, so its landing
        /// says the list now shows that account (#1233); empty for every other
        /// pass. Carried by the pass itself, never left in a field a later pass
        /// could find (#1233 repair 1).
        /// </param>
        private void StartRemoteFlow(bool forceSessionCycle = false, bool operatorInitiated = true,
            string switchedTo = "")
        {
            if (_remoteDiscoveryInFlight)
            {
                _callbacks.ScreenReaderSpeak?.Invoke(
                    Lexicon.Get("connect.selector.remote_already_running"), false);
                return;
            }

            bool refreshing = (_remoteListLive || forceSessionCycle) && _callbacks.StartRemoteRefresh != null;
            _remoteDiscoveryInFlight = true;
            MarkCachedRowsRefreshing(true);
            RefreshRadiosList();

            Tracing.TraceLine(
                $"RigSelector.StartRemoteFlow: operatorInitiated={operatorInitiated} "
                + $"refreshing={refreshing} - attribution trace",
                System.Diagnostics.TraceLevel.Info);

            // Say WHICH account is about to be used. Anyone with more than one
            // SmartLink login was previously left to infer it from whichever
            // radios turned up (C2 item 15).
            //
            // Task #85: this went through the legacy ungated overload, so it
            // was spoken at every verbosity, Off included. On a pass the
            // operator did not start it is precisely what ScreenReaderOutput's
            // own enum calls Diagnostic - "which account a session used, what a
            // background task is doing". Gated, not deleted: a tester chasing
            // an account problem still hears it.
            var state = CurrentAccountState();
            bool named = !string.IsNullOrWhiteSpace(state.Email);
            if (named)
            {
                string accountLine = (refreshing ? Lexicon.Get("connect.selector.refreshing_for_account",
                    ("email", state.Email)) : Lexicon.Get("connect.selector.connecting_as_account",
                    ("email", state.Email)));
                if (operatorInitiated)
                    _callbacks.ScreenReaderSpeak?.Invoke(accountLine, false);
                else
                    Radios.ScreenReaderOutput.Speak(accountLine, Radios.VerbosityLevel.Diagnostic, false);
            }

            // Show WinForms connecting window to hold focus while SmartLink
            // auth runs - but ONLY for a pass the operator started.
            //
            // On the AutoStartRemote pass this window was the loudest part of
            // task #85. It arrives over the radio list a fraction of a second
            // after the operator gets there, takes the foreground, flushes
            // whatever the screen reader was saying, and announces "Connecting
            // to SmartLink..." to somebody who came here to pick the radio in
            // the next room. Background work does not get the foreground. If
            // the pass needs interactive sign-in, that flow brings its own
            // window and owns its own announcement.
            //
            // AND IT SAYS WHAT IT IS DOING WHILE IT DOES IT (task #294).
            //
            // This pass used to run in total silence: the window borrowed a
            // constructor that scraped its subject out of the status string, so
            // the #212 heartbeat had to be gated off there rather than announce
            // "Still connecting to radio." about an account refresh. The
            // operator pressed something, seconds went by, and nothing said it
            // was happening — #212's own defect in a smaller box, and the reason
            // Enter-then-Enter feels like the first press was ignored.
            //
            // The words are composed HERE, where what is happening is known.
            // A refresh is an operation on an ACCOUNT, not a radio, so the
            // account is what the operator hears. The window's opening line is
            // the same finished sentence the pass just spoke — the #93 pattern:
            // an utterance made across a window change may be flushed, and this
            // window is the surface that ends up with focus.
            //
            // Progress, not commentary. The heartbeat's first line arrives one
            // repeat interval in, so a pass that finishes quickly — most of them
            // — still says nothing beyond its opening and its result.
            _closeConnecting = operatorInitiated
                ? _callbacks.ShowConnecting?.Invoke(
                    AccountPassLine(refreshing, named ? state.Email : null),
                    AccountPassVoice(refreshing, named ? state.Email : null))
                : null;

            var liveBefore = LiveSerialSet();
            long pass = ++_passGeneration;

            var start = refreshing ? _callbacks.StartRemoteRefresh! : _callbacks.StartRemoteDiscovery;
            start((outcome) =>
            {
                // Called from SmartLink thread when discovery completes. The
                // list's live state is NOT written here: a switch can start
                // another account's pass before this landing runs, so only
                // the landing, and only of the newest pass, writes it
                // (#1233 repair 1).
                _remoteDiscoveryInFlight = false;
                // Close ConnectingForm first.
                if (_closeConnecting != null)
                {
                    _closeConnecting();
                    _closeConnecting = null;
                }
                // Activate the selector and put focus on the radio list. On a
                // zero-radio result the landing speaks "No SmartLink radios
                // available — the remote radio may be turned off" at
                // VerbosityLevel.Critical + interrupt:true; until #1387 the
                // protocol layer (FlexBase.setupRemote) said it. The RadiosBox
                // additionally carries AutomationProperties.Name "Radio list,
                // empty, no radios found" so focus-landing alone re-confirms
                // the empty state. We deliberately do NOT pop a modal
                // "No Radios Found" MessageDialog here — that used to add a
                // ~9 second extra dismissal step (find OK via screen reader,
                // click) on top of the protocol-layer speech, which was
                // redundant and friction-tax-hostile for screen-reader users.
                // The dialog's empty state is now self-announcing.
                Dispatcher.BeginInvoke(() => LandRemotePass(pass, switchedTo, liveBefore, outcome, operatorInitiated));
            });
        }

        /// <summary>
        /// A remote pass has ended: repaint, say the result, resume a connect
        /// the pass was started for, and put focus on the radio list. Runs on
        /// the UI thread, after the Connecting window has been closed.
        /// </summary>
        /// <remarks>
        /// <para><b>Held while the accounts window is open (#1233).</b> The
        /// accounts window pumps this dispatcher while it is up, so this used
        /// to run underneath it: the list was repainted, the result was spoken
        /// over the accounts window, and <see cref="FocusRadioList"/> activated
        /// the picker and moved its keyboard focus to a row. Now the landing
        /// waits and the window's return decides: the same account, and it
        /// runs then; another account, and that account's own pass lands
        /// instead.</para>
        /// <para><b>A switch that arrived during this pass (#1233).</b> This
        /// pass was for the account before it, so its list is not the one the
        /// operator chose: the chosen account's pass starts here instead, and
        /// lands, speaks and takes focus in its turn.</para>
        /// <para><b>Only the newest pass lands (#1233 repair 1).</b> A landing
        /// whose pass has been superseded (<see cref="_passGeneration"/>) does
        /// nothing at all: the newer pass owns the list's live state, its
        /// sentence, any pending connect and the focus.</para>
        /// </remarks>
        private void LandRemotePass(long pass, string switchedTo, HashSet<string> liveBefore,
            RemotePassOutcome outcome, bool operatorInitiated)
        {
            if (pass != _passGeneration)
            {
                Tracing.TraceLine(
                    $"RigSelector.LandRemotePass: pass {pass} outcome={outcome} was superseded by pass {_passGeneration} - not landed",
                    System.Diagnostics.TraceLevel.Info);
                return;
            }

            if (_accountWindowOpen)
            {
                _passLandingHeld = () => LandRemotePass(pass, switchedTo, liveBefore, outcome, operatorInitiated);
                Tracing.TraceLine(
                    $"RigSelector.LandRemotePass: outcome={outcome} ended while the accounts window is open - landing held until it closes",
                    System.Diagnostics.TraceLevel.Info);
                return;
            }

            // The list's own state, from the operation that fetched it, never
            // the transport's (#1387): a confirmed empty list is live; a list
            // that never came is not, so Enter on a radio looks again.
            bool success = RemotePassOutcomes.ListIsLive(outcome);

            if (_switchWaitingAccount != null)
            {
                // The previous account's pass: its list is not the chosen
                // account's, so it neither marks the list live, nor speaks,
                // nor resumes a connect.
                string chosen = _switchWaitingAccount;
                _switchWaitingAccount = null;
                Tracing.TraceLine(
                    $"RigSelector.LandRemotePass: outcome={outcome} was the previous account's pass - starting the switched account's pass instead of showing it",
                    System.Diagnostics.TraceLevel.Info);
                MarkCachedRowsRefreshing(false);
                StartRemoteFlow(forceSessionCycle: true, switchedTo: chosen);
                UpdateAccountAffordances();
                return;
            }

            // The remote list is a state, not an event: the context menu's
            // list item reads this to retitle itself. EVERY landing sets it
            // from its own outcome (#1387 repair round 1, Codex's blocker): a
            // refresh whose list never came after an earlier good one must
            // not leave the old answer standing, or Enter on a retained
            // SmartLink row trusts a list that is no longer there.
            _remoteListLive = success;
            MarkCachedRowsRefreshing(false);
            UpdateAccountAffordances();

            // Reorder only if the OPERATOR asked for this pass. Press
            // Remote and the remote radios come to the top, which is
            // the 2026-08-05 rule doing its job. The AutoStartRemote
            // pass runs from a standing preference and lands whenever
            // it lands — possibly while somebody is arrowing the list —
            // so it appends and says so instead (#254, #85).
            RefreshRadiosList(reorder: operatorInitiated);
            UpdateListAutomationName();
            SyncPathAffordance();
            // ONE utterance for the completion, not two.
            //
            // This used to speak the loaded-state line and then the
            // delta line — "Remote loaded", then "Radio list updated. 2
            // radios online." Both true, both queued, and together part
            // of how one keypress produced six announcements in under
            // 700 ms from two threads (2026-08-25 capture). The state
            // and the count are one fact from the operator's chair, so
            // they are now one sentence.
            //
            // A pass an account switch started names the account instead
            // (#1233): the list the operator is reading changed owner.
            //
            // ONE sentence for the pass's result, and this is the layer that
            // owns it (#1387): FlexBase.setupRemote no longer speaks an empty
            // list, so a confirmed empty list is said here once, and a list
            // that never came is said here too unless a pending connect is
            // about to say so in its own words.
            //
            // A pending connect that WILL resume ends the pass with its own
            // sentence about the radio (the walk's verdict, or "Could not
            // reach SmartLink to look for..."), so an empty or missing list
            // is not said over it as well (#1387 repair round 1). One that
            // will not resume (its row is gone, or the window closed) says
            // nothing, so the landing still does.
            bool hadPending = _pendingConnectSerial != null;
            if (LandingSaysResult(outcome, hadPending && PendingConnectWillResume(outcome)))
            {
                if (outcome == RemotePassOutcome.ListNotArrived)
                    AnnounceListNotArrived();
                else if (switchedTo.Length > 0)
                    AnnounceAccountSwitchLanded(switchedTo, outcome);
                else if (outcome == RemotePassOutcome.LiveEmpty)
                    AnnounceConfirmedEmptyList();
                else
                    AnnounceRemotePassResult(liveBefore, success);
            }

            // A connect intention that started this pass resumes
            // here — the double-Enter fix: the walk continues into
            // the connect the first Enter asked for. It may close
            // the dialog, so focus only when it did not. It gets the
            // whole outcome, not success: a sign-in the operator
            // cancelled ends the intention quietly (#1244).
            if (hadPending) ResumePendingConnect(outcome);
            if (DialogResult != true) FocusRadioList();
        }

        /// <summary>
        /// The pass an account switch started has landed: say which account
        /// the list now shows, and how many of its radios are online (#1233).
        /// A failure says nothing here, as in
        /// <see cref="AnnounceRemotePassResult"/>: the protocol layer owns the
        /// failure wording.
        /// </summary>
        /// <remarks>
        /// The count is the chosen account's own: radios its SmartLink list
        /// carries and that list still vouches for (#1233 repair 1, Codex's
        /// B1). The unified list also holds the local network's radios and
        /// other accounts', and counting those named the chosen account with
        /// radios it does not have. The list itself is unchanged; every row
        /// stays there to connect to.
        /// </remarks>
        private void AnnounceAccountSwitchLanded(string email, RemotePassOutcome outcome)
        {
            if (!RemotePassOutcomes.ListIsLive(outcome)) return;
            // A confirmed empty list is the account's own answer (#1387): its
            // count is none, whatever rows the list still shows.
            int live = outcome == RemotePassOutcome.LiveEmpty ? 0 : AccountLiveRadioCount(email);
            string text = live == 0
                ? Lexicon.Get("connect.selector.switch_landed_none", ("email", email))
                : live == 1
                    ? Lexicon.Get("connect.selector.switch_landed_one", ("email", email))
                    : Lexicon.Get("connect.selector.switch_landed_many", ("email", email), ("count", live));
            Radios.ScreenReaderOutput.Speak(text, Radios.VerbosityLevel.Terse, false,
                subject: Radios.Speech.SpeechSubject.AccountSwitch);
        }

        /// <summary>
        /// What the account-pass window says when it appears: which operation,
        /// and which account it is for.
        /// </summary>
        /// <remarks>
        /// A refresh and a first connect are different operations and get
        /// different sentences. When no account is named — no SmartLink login
        /// yet — the wording drops the account rather than inventing one; a
        /// window that guesses its subject is exactly what task #294 removed.
        /// </remarks>
        internal static string AccountPassLine(bool refreshing, string? email)
        {
            if (string.IsNullOrWhiteSpace(email))
            {
                return refreshing
                    ? Lexicon.Get("connect.selector.connecting_window_refresh")
                    : Lexicon.Get("connect.selector.connecting_window");
            }
            return refreshing
                ? Lexicon.Get("connect.selector.refreshing_for_account", ("email", email))
                : Lexicon.Get("connect.selector.connecting_as_account", ("email", email));
        }

        /// <summary>
        /// The heartbeat that runs while an account pass does — the answer to
        /// "is this still happening", which is the only question an operator
        /// with no spinner can be asking.
        /// </summary>
        /// <remarks>
        /// Terse says the operation; Chatty adds the account, because an
        /// operator who asked for detail is the one who wants to know WHICH
        /// login is being waited on. Never a radio name: no radio is being
        /// connected to here.
        /// </remarks>
        internal static ConnectWaitVoice AccountPassVoice(bool refreshing, string? email)
        {
            bool named = !string.IsNullOrWhiteSpace(email);
            if (refreshing)
            {
                return new ConnectWaitVoice
                {
                    What = "smartlink: refreshing the account's radio list",
                    StillTerse = Lexicon.Get("connect.selector.still_refreshing_terse"),
                    StillChatty = named
                        ? Lexicon.Get("connect.selector.still_refreshing_chatty", ("email", email))
                        : Lexicon.Get("connect.selector.still_refreshing_terse"),
                };
            }
            return new ConnectWaitVoice
            {
                What = "smartlink: reaching the account",
                StillTerse = Lexicon.Get("connect.selector.still_connecting_smartlink_terse"),
                StillChatty = named
                    ? Lexicon.Get("connect.selector.still_connecting_smartlink_chatty", ("email", email))
                    : Lexicon.Get("connect.selector.still_connecting_smartlink_terse"),
            };
        }

        /// <summary>
        /// How many radios <paramref name="email"/>'s SmartLink list carries
        /// that are online now: the SmartLink half is up and current, and that
        /// account's list is the one that listed it (#1233 repair 1).
        /// </summary>
        private int AccountLiveRadioCount(string email)
        {
            if (string.IsNullOrWhiteSpace(email)) return 0;
            List<string> serials;
            lock (_radiosLock)
            {
                serials = _radiosList
                    .Where(r => r.WanAvailable && !r.WanUnconfirmed && !string.IsNullOrWhiteSpace(r.Serial))
                    .Select(r => r.Serial)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
            // Asked outside _radiosLock: the WAN bank takes its own lock.
            return serials.Count(serial =>
                string.Equals(WanListedBy(serial), email, StringComparison.OrdinalIgnoreCase));
        }

        private HashSet<string> LiveSerialSet()
        {
            lock (_radiosLock)
            {
                return new HashSet<string>(
                    _radiosList.Where(r => r.IsLive).Select(r => r.Serial),
                    StringComparer.OrdinalIgnoreCase);
            }
        }

        /// <summary>
        /// The cached rows say "refreshing" only while a fetch is genuinely in
        /// flight. Provenance beats a TTL: the row states what it is and what is
        /// happening to it, rather than expiring on a timer nobody can hear.
        /// </summary>
        private void MarkCachedRowsRefreshing(bool refreshing)
        {
            lock (_radiosLock)
            {
                foreach (var r in _radiosList)
                {
                    // Setting is narrow, clearing is total. A row that lost its
                    // SmartLink home to our own session cycle is marked
                    // refreshing by OnRadioRemoved and is NOT a cached row, so a
                    // clear that only touched cached rows would leave it saying
                    // "rechecking" for the rest of the dialog's life.
                    if (!refreshing) r.RefreshInFlight = false;
                    else if (r.FromAccountCache) r.RefreshInFlight = true;
                }
            }
        }

        /// <summary>
        /// The account's SmartLink list arrived and is empty (#1387): said once,
        /// here. It was said by FlexBase.setupRemote at Critical, interrupting,
        /// and then this landing said "Remote loaded" over it as well; the
        /// words and their level are the ones setupRemote used, so the operator
        /// hears what they heard first, and only that.
        /// </summary>
        private void AnnounceConfirmedEmptyList()
            => Radios.ScreenReaderOutput.Speak(Lexicon.Get("connect.smartlink.no_radios"),
                Radios.VerbosityLevel.Critical, true, subject: Radios.Speech.SpeechSubject.RemoteListResult);

        /// <summary>
        /// The list was asked for and never came, a fresh session included
        /// (#1387). The list is not live, so Enter on a SmartLink radio looks
        /// again, and this sentence says so. Not said when a pending connect
        /// is about to report the same failure in its own words.
        /// </summary>
        private void AnnounceListNotArrived()
            => Radios.ScreenReaderOutput.Speak(Lexicon.Get("connect.selector.remote_list_not_arrived"),
                Radios.VerbosityLevel.Critical, true, subject: Radios.Speech.SpeechSubject.RemoteListResult);

        /// <summary>
        /// The single line a finished SmartLink pass gets: that remote is
        /// loaded, and how many radios are reachable.
        /// </summary>
        /// <remarks>
        /// Queued at Terse — the same gate the loaded-state line used, so an
        /// operator who has turned speech down still hears the answer to the
        /// question they just asked. A failure says nothing here; a list that never came, and a
        /// confirmed empty one, have their own lines in the landing (#1387).
        /// </remarks>
        private void AnnounceRemotePassResult(HashSet<string> liveBefore, bool success)
        {
            if (!success) return;

            var liveNow = LiveSerialSet();
            string text;
            if (liveNow.Count == 0)
            {
                text = Lexicon.Get("connect.selector.remote_done_none");
            }
            else if (liveNow.SetEquals(liveBefore))
            {
                text = Lexicon.Get("connect.selector.remote_done_unchanged",
                    ("count", liveNow.Count));
            }
            else
            {
                text = liveNow.Count == 1
                    ? Lexicon.Get("connect.selector.remote_done_one")
                    : Lexicon.Get("connect.selector.remote_done_many", ("count", liveNow.Count));
            }

            Radios.ScreenReaderOutput.Speak(text, Radios.VerbosityLevel.Terse, false);
        }

        /// <summary>
        /// Land keyboard focus on the radio list — on an ITEM, not the bare
        /// ListBox, whenever items exist. Focusing the container alone left
        /// Enter with no target and, worse, WPF's focus-restore after the
        /// connecting window closed could quietly put focus back on the
        /// Remote button while speech said the list was ready (2026-08-06
        /// first-keypress race). Selecting the first radio and focusing its
        /// ListBoxItem makes what the screen reader announces and what Enter
        /// acts on the same thing.
        /// </summary>
        private void FocusRadioList()
        {
            // Never while the accounts window is open over the picker (#1233):
            // activating the picker then, or moving its focus, gives the
            // picker's list the keys the operator is pressing in the accounts
            // window. The window's return lands focus here itself.
            if (_accountWindowOpen)
            {
                Tracing.TraceLine(
                    "RigSelector.FocusRadioList: the accounts window is open - not taking the keyboard from it",
                    System.Diagnostics.TraceLevel.Info);
                return;
            }
            Activate();
            if (RadiosBox.Items.Count == 0)
            {
                RadiosBox.Focus();
                System.Windows.Input.Keyboard.Focus(RadiosBox);
                return;
            }
            if (RadiosBox.SelectedIndex < 0)
                RadiosBox.SelectedIndex = 0;
            RadiosBox.UpdateLayout();
            if (RadiosBox.ItemContainerGenerator.ContainerFromIndex(RadiosBox.SelectedIndex)
                    is System.Windows.Controls.ListBoxItem container)
            {
                container.Focus();
            }
            else
            {
                RadiosBox.Focus();
            }
        }

        // ------------------------------------------------------------------
        // SmartLink account affordances
        // ------------------------------------------------------------------

        private SmartLinkAccountState CurrentAccountState()
        {
            try
            {
                return _callbacks.GetSmartLinkAccountState?.Invoke()
                       ?? new SmartLinkAccountState { Email = _callbacks.CurrentSmartLinkEmail };
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.WriteLine($"RigSelector.CurrentAccountState: {ex.Message}");
                return new SmartLinkAccountState { Email = _callbacks.CurrentSmartLinkEmail };
            }
        }

        private string CurrentAccountEmail() => CurrentAccountState().Email ?? "";

        /// <summary>
        /// One helper drives the account button's label, its accessible name,
        /// and the readable account line. The label is state-driven because
        /// "Switch Account" is nonsense with zero saved accounts and misleading
        /// with one — and because the button that signs you in for the first
        /// time should say so.
        /// </summary>
        private void UpdateAccountAffordances()
        {
            var state = CurrentAccountState();
            string who = !string.IsNullOrWhiteSpace(state.FriendlyName) ? state.FriendlyName : state.Email;

            // The account line is COLLAPSED unless SmartLink is actually in
            // play for this session.
            //
            // A screen reader reads a dialog's static content when the dialog
            // opens, so this line was announced on every launch, in the middle
            // of the startup sequence, whether or not the operator was going
            // anywhere near SmartLink. Reported 2026-08-18: heard as part of
            // the connect narration, before discovery had even settled.
            //
            // Gating on "an account is saved" would not have helped - the
            // operator who is bothered by this HAS an account. What matters is
            // whether THIS connect involves SmartLink at all. Collapsed rather
            // than merely non-tab-stop, because collapsed leaves the UIA tree
            // entirely and so is not read as dialog content either.
            bool smartLinkEngaged = _remoteListLive || _remoteDiscoveryInFlight;
            AccountStatusText.Visibility = smartLinkEngaged
                ? System.Windows.Visibility.Visible
                : System.Windows.Visibility.Collapsed;

            if (state.Count <= 0)
            {
                AccountButton.Content = Lexicon.Get("connect.selector.account_button_signin");
                System.Windows.Automation.AutomationProperties.SetName(AccountButton,
                    Lexicon.Get("connect.selector.account_button_signin_name"));
                AccountStatusText.Text = Lexicon.Get("connect.selector.account_status_none");
            }
            else if (state.Count == 1)
            {
                AccountButton.Content = Lexicon.Get("connect.selector.account_button_one");
                System.Windows.Automation.AutomationProperties.SetName(AccountButton,
                    string.IsNullOrWhiteSpace(who)
                        ? Lexicon.Get("connect.selector.account_button_one_name")
                        : Lexicon.Get("connect.selector.account_button_one_name_who", ("who", who)));
                AccountStatusText.Text = string.IsNullOrWhiteSpace(who)
                    ? Lexicon.Get("connect.selector.account_status_one")
                    : Lexicon.Get("connect.selector.account_status_one_who", ("who", who));
            }
            else
            {
                AccountButton.Content = Lexicon.Get("connect.selector.account_button_switch");
                System.Windows.Automation.AutomationProperties.SetName(AccountButton,
                    string.IsNullOrWhiteSpace(who)
                        ? Lexicon.Get("connect.selector.account_button_switch_name", ("count", state.Count))
                        : Lexicon.Get("connect.selector.account_button_switch_name_who",
                            ("who", who), ("count", state.Count)));
                AccountStatusText.Text = string.IsNullOrWhiteSpace(who)
                    ? Lexicon.Get("connect.selector.account_status_many", ("count", state.Count))
                    : Lexicon.Get("connect.selector.account_status_many_who",
                        ("who", who), ("count", state.Count));
            }

            // The full address is deliberately NOT appended here. When a
            // friendly name exists it already identifies the account, and
            // reading "Contest Station, noel@example.com" spends a second of
            // speech to add nothing the operator did not already know. The
            // address is still on the Account button's own name, one Tab away,
            // for the moment it is actually the question.
            //
            // When no friendly name is set, `who` IS the address, so the
            // account remains identifiable either way.
        }

        private void SwitchAccountButton_Click(object sender, RoutedEventArgs e)
        {
            var before = CurrentAccountState();
            ShowAccountWindow();
            ReturnFromAccountWindow(before, CurrentAccountState());
        }

        /// <summary>
        /// Open the accounts (Manage SmartLink Accounts) as a modal window
        /// owned by this picker, and return when it closes (#1233). While it
        /// is open the picker neither takes focus nor lands a pass; see
        /// <see cref="_accountWindowOpen"/>.
        /// </summary>
        private void ShowAccountWindow()
        {
            _accountWindowOpen = true;
            try
            {
                if (_callbacks.ShowSmartLinkAccountManagerOwnedBy != null)
                    _callbacks.ShowSmartLinkAccountManagerOwnedBy(this);
                else
                    _callbacks.ShowSmartLinkAccountManager?.Invoke();
            }
            finally
            {
                _accountWindowOpen = false;
            }
        }

        /// <summary>
        /// Back from the accounts window: focus on the radio list, and the list
        /// says which account it shows (#1233).
        /// </summary>
        /// <remarks>
        /// <para>Another account was chosen: the list is repainted for it
        /// FIRST, focus lands on it SECOND, and only then is it spoken and
        /// fetched, so the list never changes under the operator's focus. A
        /// pass that ended while the window was open was the old account's,
        /// and is dropped.</para>
        /// <para>The same account (Cancel, Escape, or an edit that kept it):
        /// focus on the list, the sentence that says nothing changed, then
        /// the held pass, if one ended meanwhile, lands as it would have.</para>
        /// </remarks>
        private void ReturnFromAccountWindow(SmartLinkAccountState before, SmartLinkAccountState after)
        {
            UpdateAccountAffordances();

            var held = _passLandingHeld;
            _passLandingHeld = null;

            bool accountChanged = !string.Equals(before.Email ?? "", after.Email ?? "",
                StringComparison.OrdinalIgnoreCase);
            bool rosterChanged = before.Count != after.Count;

            if (accountChanged)
            {
                if (held != null)
                {
                    Tracing.TraceLine(
                        "RigSelector.ReturnFromAccountWindow: the pass that ended while the accounts window was open was the previous account's - dropped",
                        System.Diagnostics.TraceLevel.Info);
                }
                // An Enter that was waiting on the previous account's pass
                // was made against that account's list. The operator has
                // since chosen another account, so it does not resume on the
                // chosen account's result (#1233 repair 1). A connect to a
                // radio on another account carries its Enter through
                // SwitchToAccount directly, never through here, and keeps it.
                if (_pendingConnectSerial != null)
                {
                    Tracing.TraceLine(
                        $"RigSelector.ReturnFromAccountWindow: another account was chosen - the connect waiting on the previous account's pass ({_pendingConnectSerial}) is dropped",
                        System.Diagnostics.TraceLevel.Info);
                    _pendingConnectSerial = null;
                    _pendingConnectForced = null;
                }
                // Fast paint: this account's last known radios, immediately
                // speakable, clearly labelled as last-known — then a live fetch
                // replaces them. Never connect from what is painted here.
                SwitchToAccount(after, landFocusOnList: true);
                return;
            }

            FocusRadioList();

            if (rosterChanged)
            {
                _callbacks.ScreenReaderSpeak?.Invoke(
                    Lexicon.Get("connect.selector.accounts_updated", ("count", after.Count)), false);
            }
            else
            {
                // Nothing changed. Silence after a button press reads as a dead
                // control, so say what is still true.
                _callbacks.ScreenReaderSpeak?.Invoke(
                    string.IsNullOrWhiteSpace(after.Email)
                        ? Lexicon.Get("connect.selector.no_account_change")
                        : Lexicon.Get("connect.selector.no_account_change_who", ("email", after.Email)),
                    false);
            }

            held?.Invoke();
        }

        private void SwitchToAccount(SmartLinkAccountState state) =>
            SwitchToAccount(state, landFocusOnList: false);

        /// <param name="landFocusOnList">
        /// True from the accounts window's return (#1233): focus lands on the
        /// repainted list before anything is said or fetched. False from a
        /// connect to a radio on another account, where focus is already on
        /// the row the operator pressed Enter on.
        /// </param>
        private void SwitchToAccount(SmartLinkAccountState state, bool landFocusOnList)
        {
            ClearOfflineRows();
            PaintRoster(state.Email ?? "");
            // Reorder: the operator switched accounts, so this is a new list
            // rather than a change to the one they were reading (#254).
            RefreshRadiosList(reorder: true);
            SyncPathAffordance();

            // After the repaint, never before it: the operator lands on the
            // new account's list, not on the old one about to be replaced.
            // Before the pass, too: its Connecting window takes the foreground,
            // and focusing the list after it would take it back (#1233).
            if (landFocusOnList) FocusRadioList();

            int cached;
            lock (_radiosLock) { cached = _radiosList.Count(r => r.FromAccountCache); }

            if (cached > 0)
            {
                _callbacks.ScreenReaderSpeak?.Invoke(
                    Lexicon.Get("connect.selector.switch_cached",
                        ("email", state.Email), ("cached", cached)), false);
            }
            else
            {
                _callbacks.ScreenReaderSpeak?.Invoke(
                    Lexicon.Get("connect.selector.switch_no_cache", ("email", state.Email)), false);
            }

            // A live fetch, always. The cached rows are a fast paint and nothing
            // more; the rule is that nothing connects from cache without a
            // refresh in flight, so the switch itself starts one. Force the
            // session cycle — the old account's session would answer with the
            // old account's radios.
            _remoteListLive = false;

            // A pass for the previous account is still running (#1233): it
            // cannot be joined, and refusing this one as "already running"
            // left the chosen account's radios unfetched. Its landing starts
            // this account's pass instead.
            if (_remoteDiscoveryInFlight)
            {
                _switchWaitingAccount = state.Email ?? "";
                Tracing.TraceLine(
                    "RigSelector.SwitchToAccount: a pass for the previous account is still running - this account's pass starts when it ends",
                    System.Diagnostics.TraceLevel.Info);
                return;
            }
            // Started here, so nothing is left waiting for an earlier pass:
            // a waiting switch whose pass was dropped would otherwise turn
            // this pass's landing into a restart.
            _switchWaitingAccount = null;
            StartRemoteFlow(forceSessionCycle: true, switchedTo: state.Email ?? "");
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private void AutoConnectTimer_Tick(object? sender, EventArgs e)
        {
            RadioListItem? radio = null;
            lock (_radiosLock)
            {
                // Only a row something confirms now: a last-seen row stays
                // the operator's to choose, never the timer's (#619).
                radio = _radiosList.Find(r =>
                    r.Serial == _callbacks.AutoConnectSerial
                    && Radios.PickerSighting.AutoConnectMayChoose(r.Paths));
            }

            if (radio != null)
            {
                _autoConnectTimer.Stop();
                DoConnect(radio);
            }
        }

        private void AutoConnectMenuItem_Click(object sender, RoutedEventArgs e)
        {
            var radio = GetSelectedRadio();
            if (radio == null)
            {
                new MessageDialog { Title = SelectRadioTitle, Message = MustSelect, Owner = this }.ShowDialog();
                RadiosBox.Focus();
                return;
            }

            // Check if another radio has auto-connect
            var (hasOther, otherName) = _callbacks.CheckOtherAutoConnect(radio.Serial);
            if (hasOther && !radio.AutoConnect)
            {
                var displayOther = string.IsNullOrEmpty(otherName)
                    ? Lexicon.Get("connect.selector.autoconnect_other")
                    : otherName;
                var result = MessageBox.Show(
                    Lexicon.Get("connect.selector.autoconnect_switch_body",
                        ("displayOther", displayOther), ("radioName", radio.Name)),
                    Lexicon.Get("connect.selector.autoconnect_switch_title"),
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);

                if (result != MessageBoxResult.Yes)
                    return;
            }

            // Show settings dialog. Track C: the commit runs on every OK or
            // Apply via the callback — Apply-and-stay saves for real, instead
            // of the old read-the-refs-after-close pattern that only OK could
            // satisfy.
            AutoConnectSettingsDialog.ShowSettingsDialog(this, radio.Name,
                radio.AutoConnect, radio.LowBW,
                (newAutoConnect, newLowBW) =>
                {
                    // Clear auto-connect from other radios
                    if (newAutoConnect)
                    {
                        lock (_radiosLock)
                        {
                            foreach (var r in _radiosList)
                            {
                                if (r.Serial != radio.Serial)
                                    r.AutoConnect = false;
                            }
                        }
                    }

                    radio.AutoConnect = newAutoConnect;
                    radio.LowBW = newLowBW;

                    // Save settings
                    _callbacks.SaveAutoConnectSettings(
                        radio.Serial, radio.Name, radio.IsRemote,
                        newLowBW, newAutoConnect);

                    RefreshRadiosList();

                    _callbacks.ScreenReaderSpeak?.Invoke(
                        (newAutoConnect ? Lexicon.Get("connect.selector.autoconnect_set",
                            ("radioName", radio.Name)) : Lexicon.Get("connect.selector.autoconnect_cleared",
                            ("radioName", radio.Name))), true);
                });
        }

        private void ConnectMenuItem_Click(object sender, RoutedEventArgs e)
        {
            ConnectButton_Click(sender, e);
        }


        private void RadiosBox_GotFocus(object sender, RoutedEventArgs e)
        {
            ConnectButton.IsDefault = true;

            // Shift+Tab back into the list must land on the row the user left,
            // not on the bare ListBox where arrows have no anchor and Enter has
            // no target. Only redirect when focus stopped on the ListBox itself.
            if (ReferenceEquals(e.OriginalSource, RadiosBox)
                && RadiosBox.Items.Count > 0
                && !_redirectingFocusToRow)
            {
                _redirectingFocusToRow = true;
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        if (ReferenceEquals(System.Windows.Input.Keyboard.FocusedElement, RadiosBox))
                            FocusRadioList();
                    }
                    finally { _redirectingFocusToRow = false; }
                }), DispatcherPriority.Input);
            }

            // Named on the way in, where a rename is part of the arrival and
            // not a second announcement (ListNaming).
            _listNamingOnFocus = true;
            try { UpdateRadioListAccessibility(); }
            finally { _listNamingOnFocus = false; }
        }

        private void UpdateRadioListAccessibility()
        {
            int count = RadiosBox.Items.Count;
            int live = LiveCount();
            UpdateListAutomationName();

            if (count == 0)
            {
                // Do NOT speak during the settle window — discovery lands within
                // it more often than not, and the announcement would be
                // contradicted a half-second later (C2 item 6).
                //
                // ***** THE SETTLE WINDOW WAS NEVER ACTUALLY TESTED FOR. *****
                // The comment above has said this since it was written and the
                // condition did not check it: !_anyLiveRadioSeen is TRUE for the
                // whole settle window, which is precisely when this must stay
                // quiet. So focus landing on the list at Loaded — which the
                // Loaded handler does deliberately — spoke this immediately, at
                // Critical with interrupt, flushing whatever was being said.
                //
                // It is the first and loudest of the four separate voices an
                // operator heard while one discovery ran (#212): ProgressVoice's
                // "Looking for radios on your network", its "Still looking for
                // radios" four seconds later, this, and then the dialog's own
                // settled line. Four mouths, one fact. Gating on _localSettled
                // makes the code do what its comment always claimed, and leaves
                // this as what it is useful as — the answer when an operator
                // Tabs back into a list that is still empty AFTER the pass.
                if (_localSettled && !_anyLiveRadioSeen && !_remoteDiscoveryInFlight)
                    ScreenReaderOutput.Speak(Lexicon.Get("connect.selector.no_radios_yet"), VerbosityLevel.Critical, true);
                return;
            }

            var selected = RadiosBox.SelectedItem as RadioListItem;
            if (selected == null)
            {
                // Focus landed on the bare ListBox with nothing selected. The
                // redirect above is about to put focus on a real row and that
                // row will announce itself; "none selected, 0 of 3" here would
                // just be a wrong answer arriving first.
                return;
            }

            // Deliberately SILENT. Each ListBoxItem's accessible name is bound
            // to the row's DisplayText (the ItemContainerStyle in the XAML,
            // the same source as the printed text since #1008), so it is
            // already that exact string — the screen reader announces the row on every arrow, and
            // announces "N of M" for list items by itself. Speaking it again
            // here meant hearing each row twice, which is what Noel reported on
            // 2026-08-17 ("still seeing double speaking as I arrow").
            //
            // This is the same defect already fixed in the device picker
            // (task #63, "delete the redundant utterance"); the radio selector
            // was never given the same treatment.
            //
            // "none online" is not lost: it is a property of the LIST, not of
            // the row, and repeating it on every arrow was noise. It is spoken
            // by AnnounceNothingLive when discovery settles, and F2 reports the
            // loaded state on demand.
        }

        private void RadiosBox_LostFocus(object sender, RoutedEventArgs e)
        {
            ConnectButton.IsDefault = false;
            // A name owed while the list itself held focus is paid as that
            // focus moves on, to a row or away (ListNaming, #1008).
            if (ReferenceEquals(e.OriginalSource, RadiosBox) && _listNameOwed)
            {
                _listNameOwed = false;
                System.Windows.Automation.AutomationProperties.SetName(RadiosBox, ListAutomationName());
            }
        }

        private void GlobalAutoConnectCheckbox_Changed(object sender, RoutedEventArgs e)
        {
            if (_suppressGlobalAutoConnectEvent) return;

            var enabled = GlobalAutoConnectCheckbox.IsChecked == true;
            _callbacks.SaveGlobalAutoConnect(enabled);

            // #128 sweep audit (2026-08-21): this checkbox is the THIRD road
            // into the same auto-connect flag the two menu items flip through
            // MainWindow.ToggleAutoConnect, which has toned since Sprint 32
            // Track E — and this road was silent. It cannot share that choke
            // (the state lives in AutoConnectConfig in Radios.dll, which
            // cannot reach EarconPlayer, and this dialog sets an explicit
            // value rather than toggling), so the tone rides the handler.
            EarconPlayer.ToggleTone(enabled);

            // No SPEECH, deliberately. This is a real CheckBox with the
            // accessible name "Enable auto-connect on startup", and the screen
            // reader announces its checked state on every toggle. The
            // suppression flag above means this handler only runs on a USER
            // toggle — exactly the moment the reader is already speaking — so
            // saying it again was a guaranteed double. A tone duplicates
            // nothing: it confirms the SAVE happened, which the checkbox
            // cannot show.
        }

        private void RadiosBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            // TestButton stays enabled for tab-order accessibility.
            // Click handler validates selection. Only disable during active test.

            var selected = RadiosBox.SelectedItem as RadioListItem;

            // Auto-connect button requires a selected radio
            AutoConnectButton.IsEnabled = selected != null;

            // Low BW checkbox tracks the selected radio's LowBW. Disabled when
            // nothing is selected so the screen reader announces "not available"
            // rather than offering a control with no target. Suppress the change
            // event so syncing IsChecked from the radio doesn't re-trigger
            // LowBWCheckBox_Changed (which would write back the same bit).
            _suppressLowBWCheckboxEvent = true;
            LowBWCheckBox.IsEnabled = selected != null;
            LowBWCheckBox.IsChecked = selected?.LowBW == true;
            _suppressLowBWCheckboxEvent = false;

            SyncPathAffordance();

            // Deliberately SILENT on arrow keys. The item's accessible name is
            // bound to the row's DisplayText (the ItemContainerStyle in the
            // XAML; the ItemTemplate prints the same binding), so the
            // item's accessible name IS that string — the screen reader
            // announces it, and announces "N of M" position, by itself. This
            // spoke the identical sentence on top of that, which is the double
            // speech Noel reported on 2026-08-17.
            //
            // HISTORY, because this line has been wrong in BOTH directions and
            // the next person deserves the whole story: it was added after
            // 2026-08-05, when arrow announcements went missing entirely
            // ("it's not actually in the list"). The real defect then was that
            // this handler tested IsFocused, which is false once WPF realises
            // item containers and moves keyboard focus onto the ListBoxItem —
            // so the app said nothing AND the screen reader was, at that
            // moment, the only thing that should have been speaking anyway.
            // The IsKeyboardFocusWithin fix made the app speak again, which
            // restored the announcement and reintroduced the duplicate.
            //
            // If arrow keys ever go quiet again, the answer is NOT to restore
            // this Speak. It is that the item's accessible name broke — check
            // the ItemContainerStyle's AutomationProperties.Name binding to
            // DisplayText, and that the row still raises its DisplayText change.
        }

        private void AutoConnectButton_Click(object sender, RoutedEventArgs e)
        {
            AutoConnectMenuItem_Click(sender, e);
        }

        private void TestButton_Click(object sender, RoutedEventArgs e)
        {
            var radio = GetSelectedRadio();
            if (radio == null)
            {
                new MessageDialog { Title = SelectRadioTitle, Message = MustSelect, Owner = this }.ShowDialog();
                RadiosBox.Focus();
                return;
            }

            // A row last seen on SmartLink is testable, as it was before it
            // learned to say "last seen": a test is a connection attempt, and
            // connecting is itself the check (#619, Noel 2026-09-30).
            if (!radio.HasPathToTry)
            {
                _callbacks.ScreenReaderSpeak?.Invoke(
                    Lexicon.Get("connect.selector.test_offline", ("rowName", RowName(radio))), true);
                return;
            }

            if (_callbacks.OpenParms == null)
            {
                _callbacks.ScreenReaderSpeak?.Invoke(Lexicon.Get("connect.selector.test_unavailable"), true);
                return;
            }

            // Launch standalone ConnectionTesterDialog
            var dialog = new ConnectionTesterDialog(
                radio.Name,
                radio.Serial,
                radio.IsRemote,
                radio.LowBW,
                _callbacks.OpenParms!,
                _callbacks.CurrentSmartLinkEmail)
            {
                Owner = this
            };
            dialog.ShowDialog();
        }

        private void ShowNoRadiosGuidance()
        {
            // Name the control that actually exists. "Click SmartLink" sent
            // people hunting for a control this dialog has never had — and
            // the Remote button is gone (Connect opens SmartLink itself when
            // a radio's path chain asks for it).
            new MessageDialog
            {
                Title = Lexicon.Get("connect.selector.no_radios_title"),
                Message = Lexicon.Get("connect.selector.no_radios_body"),
                Owner = this
            }.ShowDialog();
        }

        private void RigSelectorDialog_Closing(object? sender, CancelEventArgs e)
        {
            _autoConnectTimer.Stop();
            _pendingConnectSerial = null;
            _pendingConnectForced = null;
            _callbacks.UnregisterRadioFound();
            _callbacks.UnregisterRadioRemoved?.Invoke();
            _listCurrencySource.SessionListCurrencyMayHaveChanged -= OnWanListCurrencyMayHaveChanged;
            _listCurrencySource.SessionRadioListReceived -= OnWanListReceived;
        }
    }
}
