using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using Radios;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// #403: the per-radio "Change nothing on this radio" hold. Three things
    /// are pinned here, and the third is the one that earns the file.
    /// </summary>
    /// <remarks>
    /// <para>
    /// First, the store: the flag round-trips by serial, and — the upgrade
    /// guarantee — a config.xml written before it existed loads as OFF, so
    /// shipping this changes nothing for anyone until they arm it. That is
    /// the setting's whole contract: opt-in, per radio, no new default.
    /// </para>
    /// <para>
    /// Second, the words: every guard key the code names exists in the store,
    /// so a refusal can never be spoken as its own key.
    /// </para>
    /// <para>
    /// Third, the WIRING, as a source scan in the CountdownKeyUpRuleTests
    /// shape. The hold is only as good as the set of writers that consult it
    /// — a guard that stops three of five writers is worse than none, because
    /// it will be trusted — and nothing else can fail when a writer stops
    /// consulting it: the build stays green, the merge stays clean, and the
    /// radio just quietly gets written to again. So each gated writer is
    /// pinned to the guard by name, with a positive control proving the
    /// reader discriminates (it finds what is there, and does NOT find guard
    /// tokens in a method that deliberately has none).
    /// </para>
    /// </remarks>
    // LEXICON_SCANNER_EXEMPT — the Lexicon.Get texts below are assertion
    // SUBJECTS quoted from FlexBase, not call sites of their own; the real
    // call sites live in FlexBase's files and the sweep verifies them there. The
    // store-side halves of the same keys are pinned by this file's own
    // TheGuardSentencesExistInTheStore.
    [Collection(RadioConfigStaticsCollection.Name)]
    public sealed class ChangeNothingGuardTests : IDisposable
    {
        private readonly RadioConfigStaticsScope _scope = new(nameof(ChangeNothingGuardTests));

        public void Dispose() => _scope.Dispose();

        /// <summary>The FlexBase class. <see cref="Read"/> answers this name with
        /// EVERY FlexBase partial (<see cref="FlexBasePartials"/>), so a sweep
        /// keeps seeing its call sites when they move between files.</summary>
        private const string FlexBase = "Radios/FlexBase.cs";
        /// <summary>The station-first connect half of FlexBase (Sprint 45
        /// Track G). The connect-time profile writers moved here on
        /// 2026-09-21; the hold is consulted in the same shapes.</summary>
        private const string FlexBaseStation = "Radios/FlexBase.StationConnect.cs";
        private const string Coordinator = "Radios/StationConnect/StationCoordinator.cs";
        private const string Policies = "Radios/StationConnect/StationPolicies.cs";
        private const string Reporter = "Radios/ProfileReporter.cs";
        private const string MainWindow = "JJFlexWpf/MainWindow.xaml.cs";
        private const string SettingsJson = "Radios/Lexicon/settings.json";

        // ------------------------------------------------------------------
        // The store: default off, round trip, upgrade guarantee
        // ------------------------------------------------------------------

        [Fact]
        public void NewConfig_HasTheHoldOff()
        {
            Assert.False(new RadioConfig().ChangeNothingOnThisRadio);
        }

        [Fact]
        public void ConfigWrittenBeforeTheHoldExisted_LoadsAsOff()
        {
            // The shape an existing install has on disk: no element at all.
            // It must deserialise to OFF — an upgrade that silently armed a
            // hold would flip behaviour for every existing operator, which is
            // exactly what this setting is not.
            var dir = Path.Combine(_scope.Directory, "radios", "1234-5678-9012-3456");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "config.xml"),
                "<?xml version=\"1.0\"?>\n" +
                "<RadioConfig xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\">\n" +
                "  <Version>1</Version>\n" +
                "  <RadioId>1234-5678-9012-3456</RadioId>\n" +
                "  <Nickname>shack rig</Nickname>\n" +
                "</RadioConfig>\n");

            var cfg = RadioConfig.LoadForRadio("1234-5678-9012-3456");
            Assert.Equal("shack rig", cfg.Nickname);
            Assert.False(cfg.ChangeNothingOnThisRadio);
        }

        [Fact]
        public void TheHold_RoundTripsThroughDisk()
        {
            var cfg = new RadioConfig { ChangeNothingOnThisRadio = true };
            Assert.True(cfg.SaveForRadio("0000-1111-2222-3333"));

            var back = RadioConfig.LoadForRadio("0000-1111-2222-3333");
            Assert.True(back.ChangeNothingOnThisRadio);

            back.ChangeNothingOnThisRadio = false;
            Assert.True(back.SaveForRadio("0000-1111-2222-3333"));
            Assert.False(RadioConfig.LoadForRadio("0000-1111-2222-3333").ChangeNothingOnThisRadio);
        }

        [Fact]
        public void ChangeNothingOf_ReadsFalseForUnknownAndEmptyIds()
        {
            Assert.False(RadioConfig.ChangeNothingOf(""));
            Assert.False(RadioConfig.ChangeNothingOf(null));
            Assert.False(RadioConfig.ChangeNothingOf("9999-8888-6300-7777"));
        }

        [Fact]
        public void TheHold_DoesNotDisturbOwnership()
        {
            // The hold outranks ownership at the writers but does not rewrite
            // it in the store: lifting the hold must give back exactly the
            // radio the operator declared.
            var cfg = new RadioConfig
            {
                Ownership = RadioOwnership.Mine,
                ChangeNothingOnThisRadio = true,
            };
            Assert.True(cfg.SaveForRadio("0000-1111-2222-4444"));

            var back = RadioConfig.LoadForRadio("0000-1111-2222-4444");
            Assert.Equal(RadioOwnership.Mine, back.Ownership);
            Assert.True(back.ChangeNothingOnThisRadio);
        }

        // ------------------------------------------------------------------
        // The words: every key the guard names exists in the store
        // ------------------------------------------------------------------

        [Fact]
        public void EveryGuardActionKeyNamedInSourceExistsInTheStore()
        {
            // GuardRefuses takes its key as a plain argument, which the
            // lexicon coverage sweep cannot see (it reads only Lexicon.Get
            // literals). So this test is that sweep for the guard's own call
            // shape: harvest every GuardRefuses("...") literal and look each
            // one up.
            var storeKeys = StoreKeys();
            var named = new List<string>();
            foreach (Match m in Regex.Matches(Read(FlexBase), "(?:GuardRefuses|OperatorWriteUnlessHeld|OperatorWriteOutcome)\\(\"([^\"]+)\""))
            {
                named.Add(m.Groups[1].Value);
            }

            Assert.True(named.Count >= 10,
                "expected at least ten GuardRefuses call sites in FlexBase and found "
                + named.Count + " — writers have stopped consulting the guard, or the "
                + "call shape changed and this harvest needs to follow it");

            foreach (var key in named.Distinct())
            {
                Assert.True(storeKeys.Contains(key),
                    "GuardRefuses names the key '" + key + "' and the store does not "
                    + "have it, so that refusal would be spoken as its own key");
            }
        }

        [Theory]
        [InlineData("settings.guard.connected")]
        [InlineData("settings.guard.refused")]
        [InlineData("settings.guard.mic_stays")]
        [InlineData("settings.guard.firmware_blocked")]
        [InlineData("settings.guard.layout_save_blocked")]
        [InlineData("settings.profile.change_nothing_on_warning")]
        [InlineData("settings.profile.change_nothing_off")]
        [InlineData("settings.profile.saved_change_nothing_on")]
        [InlineData("settings.profile.saved_change_nothing_off")]
        [InlineData("settings.profile.describe_change_nothing")]
        public void TheGuardSentencesExistInTheStore(string key)
        {
            Assert.True(StoreKeys().Contains(key),
                "the store has no '" + key + "'");
        }

        [Fact]
        public void TheProfileDescriptionTemplateCarriesTheHold()
        {
            // The Radios-tab description is composed from a template with
            // named slots. A clause whose slot is missing from the template
            // silently never renders — the argument is simply unused — so the
            // slot itself has to be pinned.
            // Read through the parser rather than off the raw JSON value: an
            // entry that becomes a verbosity ladder or a delivery envelope has
            // no single raw string, and GetString would throw on the shape
            // rather than tell anyone the slot went missing.
            var entries = LexiconBaseline.Parse(Read(SettingsJson));
            string template = entries["settings.profile.describe"].Resolve(VerbosityLevel.Chatty) ?? "";
            Assert.Contains("{changeNothing}", template, StringComparison.Ordinal);
        }

        // ------------------------------------------------------------------
        // The wiring: each gated writer consults the guard
        // ------------------------------------------------------------------

        /// <summary>
        /// Operator-initiated writers refuse OUT LOUD: the guard call, within
        /// the opening of the method that owns the write.
        /// </summary>
        [Theory]
        // #976 (2026-11-07): rename, remote power, the oscillator and the
        // callsign are one step with the hold now: OperatorWriteUnlessHeld
        // rather than GuardRefuses and then the write.
        [InlineData("public bool RenameRadio(", "OperatorWriteUnlessHeld(\"settings.guard.action.rename\"", 700)]
        // #486 (2026-11-09): the port, network, firmware, registration and
        // mic profile writers return a GuardedOutcome, so a caller can stay
        // silent after the hold's refusal.
        [InlineData("public GuardedOutcome SetSmartLinkPortForwarding(", "OperatorWriteOutcome(\"settings.guard.action.ports\"", 1300)]
        [InlineData("public bool SetRemoteOnEnabled(", "OperatorWriteUnlessHeld(\"settings.guard.action.rem_on\"", 900)]
        [InlineData("public bool EnforcePrivateIPConnections", "OperatorWriteUnlessHeld(\"settings.guard.action.private_ip\"", 900)]
        [InlineData("public GuardedOutcome ApplyStaticIp(", "OperatorWriteOutcome(\"settings.guard.action.network\"", 2400)]
        [InlineData("public GuardedOutcome RevertToDhcp(", "OperatorWriteOutcome(\"settings.guard.action.network\"", 2000)]
        [InlineData("private GuardedOutcome SendRegistrationCommand(", "GuardRefuses(\"settings.guard.action.registration\")", 900)]
        [InlineData("public bool SetSelectedOscillator(", "OperatorWriteUnlessHeld(\"settings.guard.action.oscillator\"", 900)]
        [InlineData("public GuardedOutcome BeginFirmwareUpdate(", "GuardRefuses(\"settings.guard.action.firmware\")", 900)]
        [InlineData("public string RadioCallsign", "OperatorWriteUnlessHeld(\"settings.guard.action.callsign\"", 1000)]
        [InlineData("public string FrontPanelDisplayMode", "OperatorWriteUnlessHeld(\"settings.guard.action.front_panel\"", 1400)]
        [InlineData("public GuardedOutcome SelectProfileGuarded(", "GuardRefuses(\"settings.guard.action.profile_load\")", 1000)]
        [InlineData("public GuardedOutcome SelectMicProfileIfPresent(", "GuardRefuses(\"settings.guard.action.profile_load\")", 900)]
        [InlineData("public GuardedOutcome SaveProfileGuarded(", "GuardRefuses(\"settings.guard.action.profile_save\")", 800)]
        // The gap the #397 write-path audit found in this very list: under the
        // hold you could still DELETE a profile off the radio while loading and
        // saving one both refused. Delete is the most destructive of the three
        // — a load is reversible and a save overwrites one profile, while a
        // delete removes the only copy of somebody's station settings.
        [InlineData("public GuardedOutcome DeleteProfileGuarded(", "GuardRefuses(\"settings.guard.action.profile_delete\")", 800)]
        public void TheOperatorFacingWriterRefusesAndSpeaks(string signature, string guard, int window)
        {
            AssertGuardInside(FlexBase, signature, guard, window);
        }

        /// <summary>
        /// Automatic connect- and audio-path writers skip with a trace; the
        /// one connect-time announcement covers them.
        /// </summary>
        [Theory]
        [InlineData("private bool saveNewGlobalProfile(", "GuardSkips(\"saveNewGlobalProfile", 1200)]
        [InlineData("private bool startOpusOutputChannel(", "GuardSkips(\"MicInput=PC", 900)]
        // The CW keyer restore is written INSIDE RunOwnerInitialization since
        // Track G3 (see TheKeyerRestoreIsBehindTheOwnerInitialisationsRecheck);
        // issue7620 only reads the file now. The scratch setup's row was
        // deleted with the method itself (#59): it had no caller, so there is
        // no writer left for the hold to guard.
        // The account UPnP hook's row went the same way (the tiers work,
        // 2026-11-19): the hook is deleted, so no router writer is left on
        // the connect path for the hold to guard.
        public void TheAutomaticWriterSkipsUnderTheHold(string signature, string guard, int window)
        {
            AssertGuardInside(FlexBase, signature, guard, window);
        }

        /// <summary>
        /// The keyer restore (and TNF) are written inside the owner
        /// initialisation's dispatched delegate, after the orchestrator's
        /// recheck at the write — whose stewardship refusal consults the hold
        /// first — and issue7620 no longer writes anything (Track G3).
        /// </summary>
        [Fact]
        public void TheKeyerRestoreIsBehindTheOwnerInitialisationsRecheck()
        {
            var station = Read(FlexBaseStation);
            int init = station.IndexOf("private ProfileActionOutcome RunOwnerInitialization(StationOperation operation, Func<string> refusalAtWrite)", StringComparison.Ordinal);
            Assert.True(init >= 0, "RunOwnerInitialization is gone");
            // The whole method, not a fixed window (#604): the #1375 comment
            // pushed the keyer line past the old 2,500 characters.
            string body = SourceMember.CSharpAt(station, init);
            int recheck = body.IndexOf("refusal = refusalAtWrite?.Invoke();", StringComparison.Ordinal);
            int tnf = body.IndexOf("r.TNFEnabled = true;", StringComparison.Ordinal);
            int keyer = body.IndexOf("ApplyKeyerRestoreToRadio(r);", StringComparison.Ordinal);
            Assert.True(recheck > 0 && tnf > recheck && keyer > tnf, "the recheck must precede TNF and the keyer restore inside the delegate");

            var flex = Read(FlexBase);
            Assert.DoesNotContain("i_BreakinDelay = cfgData.BreakinDelay;", flex, StringComparison.Ordinal);
            Assert.DoesNotContain("OwnerKeyerRestorePermitted(", flex, StringComparison.Ordinal);

            // The recheck's stewardship refusal puts the hold first.
            AssertGuardInside(Coordinator, "internal static string AutomaticStewardshipRefusal(StationPolicyFacts f)",
                "if (f.HoldArmed) return \"the change-nothing hold is armed\";", 200);
            var orchestrator = Read("Radios/StationConnect/PostStationOrchestrator.cs");
            int refusal = orchestrator.IndexOf("private string OwnerInitRefusalAtWrite(", StringComparison.Ordinal);
            Assert.True(refusal >= 0);
            Assert.Contains("StationCoordinator.AutomaticStewardshipRefusal(now)", orchestrator.Substring(refusal, 1000), StringComparison.Ordinal);
        }

        /// <summary>
        /// The connect-time profile selection moved to
        /// EstablishStationOnConnect on 2026-09-21 (Sprint 45 Track G). The
        /// hold is still the first thing it consults, and GetProfileInfo is a
        /// wrapper that reaches it.
        /// </summary>
        [Fact]
        public void TheConnectTimeProfileSelectionStillConsultsTheHoldFirst()
        {
            AssertGuardInside(FlexBaseStation, "internal StationResult EstablishStationOnConnect(",
                "GuardSkips(\"default profile selection", 1200);
            AssertGuardInside(FlexBase, "internal bool GetProfileInfo(",
                "EstablishStationOnConnect(postImport)", 2400);
        }

        /// <summary>
        /// OwnerOnlyWriteSkips is the hold PLUS the ownership ruling (#590): a
        /// radio-persistent connect-time write is the owner's to make. Its
        /// first line must be the hold, or the writers routed through it have
        /// lost the hold while appearing to keep it.
        /// </summary>
        [Fact]
        public void TheOwnerOnlyWriterConsultsTheHoldFirst()
        {
            AssertGuardInside(FlexBaseStation, "private bool OwnerOnlyWriteSkips(string what)",
                "if (GuardSkips(what)) return true;", 300);
            // Track G3's OwnerSharedWriteSkips is gone with the ruling of
            // 2026-09-22 21:33: its only callers were the shack-speaker mute,
            // which is not a shared write and takes the plain hold guard.
            Assert.DoesNotContain("OwnerSharedWriteSkips", Read(FlexBaseStation), StringComparison.Ordinal);
            Assert.DoesNotContain("OwnerSharedWriteGate", Read(Policies), StringComparison.Ordinal);
        }

        /// <summary>
        /// The owner's generic connect-time writes (MicInput, TX1, TNF, the
        /// keyer) moved on 2026-09-22 (Track G2) from mainThreadProc into
        /// RunOwnerInitialization, which the post-station orchestrator calls
        /// only under MayWriteSharedStateAutomatically — whose first clause
        /// after Connected is the hold. The hold on these is a BEHAVIOURAL
        /// test now (PostStationOrchestratorTests, the "hold" case of
        /// OwnerInitialisation_RunsOnlyUnderTheFullGate); this pins that the
        /// writes live there and nowhere else.
        /// <para>
        /// VOX off and CW break-in off were in this set until #1375 (RULED by
        /// Noel 2026-12-11 13:56, shape A1): an owner connect no longer
        /// writes either, so the radio's microphone profile keeps what the
        /// operator set. They are pinned ABSENT, in any form, from the whole
        /// method; the wire-level proof is LiveAudioPathTests'
        /// OwnerInitialisation_LeavesVoxAndBreakInAsTheRadioHasThem.
        /// </para>
        /// </summary>
        [Fact]
        public void TheOwnerInitialisationWritesLiveBehindTheOrchestratorsGate()
        {
            var station = Read(FlexBaseStation);
            int method = station.IndexOf("private ProfileActionOutcome RunOwnerInitialization(StationOperation operation, Func<string> refusalAtWrite)", StringComparison.Ordinal);
            Assert.True(method >= 0, "RunOwnerInitialization is gone");
            string body = SourceMember.CSharpAt(station, method);
            // Round six: the mic default goes through SetMicInputTracked, so its echo is tied to this write.
            foreach (var write in new[] { "SetMicInputTracked(r, \"mic\");", "r.TX1Enabled = true;", "r.TNFEnabled = true;", "ApplyKeyerRestoreToRadio(r);" })
            {
                Assert.Contains(write, body, StringComparison.Ordinal);
            }
            // #1375: no write of VOX or break-in, in either direction and by
            // any road: the vendor property, our own Vox wrapper, a raw
            // command, the VOX owner's writer or one of its leases.
            AssertNoVoxWrite("RunOwnerInitialization", body);
            var flex = Read(FlexBase);
            int main = flex.IndexOf("private void mainThreadProc()", StringComparison.Ordinal);
            int end = flex.IndexOf("public class cfg7620", main, StringComparison.Ordinal);
            string mainBody = flex.Substring(main, end - main);
            foreach (var gone in new[] { "theRadio.MicInput = \"mic\";", "theRadio.SimpleVOXEnable = false;", "theRadio.CWBreakIn = false;", "theRadio.TX1Enabled = true;" })
            {
                Assert.DoesNotContain(gone, mainBody, StringComparison.Ordinal);
            }

            var orchestrator = Read("Radios/StationConnect/PostStationOrchestrator.cs");
            int gate = orchestrator.IndexOf("bool mayWriteShared = ProfileStewardship.MayWriteSharedStateAutomatically(baseSituation)", StringComparison.Ordinal);
            int call = orchestrator.IndexOf("_port.RunOwnerInitialization(() => OwnerInitRefusalAtWrite(operation, phase, factsAtPlan));", StringComparison.Ordinal);
            Assert.True(gate >= 0 && call > gate, "owner initialisation must be behind the shared-write gate");
        }

        // ── #1375 repair 1: NO connect path writes VOX or CW break-in ──

        /// <summary>
        /// Every road by which our code writes VOX or CW break-in, as source
        /// patterns over code with its comments removed. An assignment is an
        /// <c>=</c> not followed by <c>=</c> or <c>&gt;</c>, so a comparison
        /// (<c>Vox == OffOnValues.off</c>) or a lambda is not a write.
        /// <see cref="TheVoxWritePatternsSeeEveryRoadTheyClaim"/> pins each
        /// one against a real writer in the tree, so the list cannot go blind.
        /// </summary>
        internal static readonly (string Road, string Pattern)[] VoxWritePatterns =
        {
            ("the vendor VOX property", @"\.SimpleVOXEnable\s*=(?![=>])"),
            ("the vendor break-in property", @"\.CWBreakIn\s*=(?![=>])"),
            ("our Vox wrapper", @"\bVox\s*=(?![=>])"),
            ("a raw VOX command", @"vox_enable"),
            ("a raw break-in command", @"break_in\b"),
            ("the VOX owner's writer", @"\bWriteVoxSetting(To)?\s*\("),
            ("a VOX pause lease", @"\bAcquire\s*\(\s*(FlexBase\.)?VoxSetting\b|\bVoxPauses\s*\??\.\s*Acquire\b|_voxPauses\s*\??\.\s*Acquire\b"),
        };

        /// <summary>The code of <paramref name="source"/> without its comments: whole-line
        /// comments, and trailing ones after whitespace (a "://" inside a string stays).</summary>
        internal static string CodeOnly(string source) =>
            Regex.Replace(Regex.Replace(source, @"(?m)^\s*//[^\n]*", ""), @"[ \t]+//[^\n]*", "");

        private static void AssertNoVoxWrite(string what, string source)
        {
            string code = CodeOnly(source);
            foreach (var (road, pattern) in VoxWritePatterns)
            {
                var m = Regex.Match(code, pattern);
                Assert.False(m.Success, what + " writes VOX or CW break-in through " + road + " (\""
                    + (m.Success ? code.Substring(Math.Max(0, m.Index - 40), Math.Min(100, code.Length - Math.Max(0, m.Index - 40))).Trim() : "")
                    + "\"). #1375 (RULED 2026-12-11 13:56, shape A1): no connect leaves the radio's VOX or break-in other than as its microphone profile has them.");
            }
        }

        /// <summary>
        /// The connect path, file by file and member by member. A whole file
        /// is pinned where every member of it is connect-path work; a member
        /// is pinned where its file also holds the operator's own VOX doors
        /// or the VOX owner. Opus's M6 (a VOX-off write in
        /// RunNonOwnerTnfEnable) survived the whole project before this test;
        /// LiveAudioPathTests also runs that member on the vendor rig.
        /// <para>
        /// What this cannot see: a connect member that CALLS an innocently
        /// named helper which writes VOX. The roads the helpers use are
        /// themselves on the list (the VOX owner's writer and its leases), and
        /// every caller of those today is an operator door, a send, a
        /// playback, the tone or the reference (read for #1375, 2026-12-11).
        /// </para>
        /// </summary>
        [Fact]
        public void NoConnectPathWritesVoxOrBreakIn()
        {
            foreach (var file in new[]
            {
                FlexBaseStation,                              // EstablishStationOnConnect, the post-station phase and its port, owner init, non-owner TNF
                "Radios/FlexBase.MainThread.cs",              // mainThreadProc, the open
                "Radios/FlexBase.ConnectTiers.cs",
                "Radios/FlexBase.ClientIdentity.cs",          // the connect fence
                "Radios/FlexBase.SmartLinkAttempts.cs",       // the SmartLink open
                "Radios/FlexBase.Wan.cs",                     // ConnectToSmartLink, sendRemoteConnect
                "Radios/FlexBase.Profiles.cs",                // the connect's profile question and stewardship
                "Radios/FlexBase.CheckRestoreReminder.cs",    // PutBackAtConnectAsync
                "Radios/ConnectQuietScope.cs",
            })
            {
                AssertNoVoxWrite(file, Read(file));
            }
            foreach (var path in Directory.GetFiles(Path.Combine(RepoRoot(), "Radios", "StationConnect"), "*.cs"))
            {
                AssertNoVoxWrite("Radios/StationConnect/" + Path.GetFileName(path), File.ReadAllText(path));
            }

            var flex = Read(FlexBase);
            foreach (var signature in new[]
            {
                "public bool Connect(string serial, bool lowBW, bool preferWanPath = false)",
                "public bool TryAutoConnect(AutoConnectConfig config, int timeoutMs = 10000)",
                "public bool ReconnectRemote(",
                "private bool retryConnectCore(",
                "private bool TryAutoConnectRemote(",
                "private bool startOpenPhase(",
                "private void onRadioConnectedChanged(",
                "private void onCommandConnectionChanged(",
                "private void resetClientEvidenceForNewConnection()",
                "private void raiseConnectedEvent(bool connected)",
                "private void NoteSpeakerFoundAtConnect(Radio radio)",
                "private void PutBackSpeakerFoundAtConnect(string why)",
                "internal void ApplyChoicesWaitingForAConnect(string serial)",
                "private void RevokeWorkBeforeNewConnection()",
                "private void AnnounceVoxPauseAfterReconnect(Radio radio)",
            })
            {
                AssertNoVoxWrite(signature, SourceMember.CSharp(flex, signature));
            }
            AssertNoVoxWrite("AllRadios.raisePowerOn", SourceMember.CSharp(Read("Radios/AllRadios.cs"), "internal void raisePowerOn()"));
            AssertNoVoxWrite("MainWindow.PowerStatusHandler",
                SourceMember.CSharp(Read(MainWindow), "private void PowerStatusHandler(object sender, bool powerOn)"));
        }

        /// <summary>
        /// The positive control for the pattern list: each road matches a real
        /// writer in the tree (so a pattern that stopped matching anything
        /// would fail here, not pass every absence check), and a comparison
        /// and a comment are not counted as writes.
        /// </summary>
        [Fact]
        public void TheVoxWritePatternsSeeEveryRoadTheyClaim()
        {
            var flex = Read(FlexBase);
            string Code(string signature) => CodeOnly(SourceMember.CSharp(flex, signature));
            string writer = Code("private bool WriteVoxSettingTo(Radio? radio, VoxSetting which, bool on, bool immediate)");
            var seen = new Dictionary<string, string>
            {
                ["the vendor VOX property"] = writer,
                ["the vendor break-in property"] = writer,
                ["our Vox wrapper"] = CodeOnly(Read("JJFlexWpf/FreqOutHandlers.cs")),
                ["a raw VOX command"] = writer,
                ["a raw break-in command"] = writer,
                ["the VOX owner's writer"] = Code("public bool WriteVoxSetting(VoxSetting which, bool on, bool immediate)"),
                ["a VOX pause lease"] = CodeOnly(Read("Radios/FlexBase.LocalPlaybackVox.cs")),
            };
            foreach (var (road, pattern) in VoxWritePatterns)
            {
                Assert.True(seen.ContainsKey(road), "no positive control for " + road);
                Assert.True(Regex.IsMatch(seen[road], pattern), road + " (" + pattern + ") no longer matches its known writer; the absence checks would be blind to it");
            }
            // A comparison, a lambda and a comment are not writes.
            foreach (var notAWrite in new[]
            {
                "if (!Transmit & (Vox == OffOnValues.off)) return;",
                "var on = Vox => true;",
                "// r.SimpleVOXEnable = false;",
                "x = 1; // r.CWBreakIn = false; WriteVoxSetting(a, b, c)",
            })
            {
                string code = CodeOnly(notAWrite);
                Assert.DoesNotContain(VoxWritePatterns, p => Regex.IsMatch(code, p.Pattern));
            }
        }

        /// <summary>
        /// The writers that are LINES rather than methods — pinned by their
        /// guarded form, which cannot exist without the guard around it. The
        /// three shack-speaker mute writes take the plain hold guard and
        /// nothing else (ruled 2026-09-22 21:33); TNF moved into
        /// RunOwnerInitialization (see TheKeyerRestoreIsBehindTheOwnerInitialisationsRecheck).
        /// </summary>
        [Theory]
        [InlineData("if (!GuardSkips(\"IsMuteLocalAudioWhenRemoteOn=false on local connect\"))")]
        [InlineData("if (!GuardSkips(\"IsMuteLocalAudioWhenRemoteOn=true on remote audio start\"))")]
        // Round five: the stop's write is GiveShackSpeakerBack's, whose guard returns early.
        [InlineData("if (GuardSkips(\"IsMuteLocalAudioWhenRemoteOn=false on remote audio stop\")) return;")]
        // MicInput and TX1 are RunOwnerInitialization since 2026-09-22
        // (Track G2); VOX/CWBreakIn were too, until #1375 removed them; see
        // TheOwnerInitialisationWritesLiveBehindTheOrchestratorsGate.
        public void TheConnectPathLiteralIsGuarded(string guardedForm)
        {
            Assert.Contains(guardedForm, Read(FlexBase), StringComparison.Ordinal);
            Assert.DoesNotContain("theRadio.TNFEnabled = true", Read(FlexBase), StringComparison.Ordinal);
        }

        [Fact]
        public void TheGuardIsArmedBeforeTheFirstConnectPathWrite()
        {
            // The flag is read from the per-radio config inside Connect, and
            // it has to be read BEFORE the first write it governs — a guard
            // loaded after the writes is scenery. File order stands in for
            // execution order here because both live in one straight-line
            // stretch of the same method.
            string source = Read(FlexBase);
            int armed = source.IndexOf(
                "SetChangeNothingActive(knownRadioProfile.ChangeNothingOnThisRadio)",
                StringComparison.Ordinal);
            // The first connect-path write is the local-connect mute since
            // Track G3 moved TNF into the gated owner initialisation.
            int firstWrite = source.IndexOf(
                "GuardSkips(\"IsMuteLocalAudioWhenRemoteOn=false on local connect\")", StringComparison.Ordinal);

            Assert.True(armed > 0, "the connect path no longer arms the hold from the per-radio config");
            Assert.True(firstWrite > 0, "the local-connect mute write lost its guard");
            Assert.True(armed < firstWrite,
                "the hold is armed AFTER the first connect-path write it exists to stop");
        }

        [Fact]
        public void TheConnectAnnouncementIsWiredIntoFlexOpen()
        {
            // THE OPERATOR MUST KNOW IT IS ON. A protection that is silently
            // active is how someone concludes the app is broken when a
            // setting will not stick — so flex open says it, once, before the
            // writes it suppresses would have run.
            AssertGuardInside(FlexBase, "private void mainThreadProc(",
                "Lexicon.Get(\"settings.guard.connected\")", 3200);
        }

        [Fact]
        public void ThePreflightAndTheBlockerNameTheHold()
        {
            AssertGuardInside(FlexBase, "public FirmwareUpdateCheck PreflightFirmwareUpdate(",
                "Lexicon.Get(\"settings.guard.firmware_blocked\")", 1600);
            AssertGuardInside(FlexBase, "public string StationLayoutSaveBlocker(",
                "Lexicon.Get(\"settings.guard.layout_save_blocked\")", 1200);
        }

        [Fact]
        public void TheSilentTxRepairYieldsToTheHoldButTheWarningDoesNot()
        {
            // Ownership says Mine, the hold says not today — the repair must
            // wait and the WARNING must still fire, because saying a failure
            // out loud needs no permission from anyone.
            AssertGuardInside(FlexBase, "private void CheckMicProfileForSilentTx(",
                "ownership == RadioOwnership.Mine && !ChangeNothingActive", 6500);
        }

        [Fact]
        public void ThePcMicReassertYieldsToTheHold()
        {
            AssertGuardInside(FlexBase, "private void checkPcMicSelection(",
                "ChangeNothingActive) return;", 900);
        }

        [Fact]
        public void ThePcAudioPathSaysTheMicIsStaying()
        {
            // Refusing the mic swap without saying so is the silent-transmit
            // shape: the operator keys up and puts out nothing. The refusal
            // has to carry its own Critical sentence.
            AssertGuardInside(FlexBase, "private bool startOpusOutputChannel(",
                "Lexicon.Get(\"settings.guard.mic_stays\")", 1600);
        }

        [Fact]
        public void TheOnConnectRemOnApplyYieldsToTheHold()
        {
            AssertGuardInside(MainWindow, "private void ApplyRemOnOnConnect(",
                "cfg.ChangeNothingOnThisRadio", 1600);
        }

        [Fact]
        public void TheProfileReportSkipsItsLoadEveryProfilePassAndSaysSo()
        {
            string source = Read(Reporter);
            int gate = source.IndexOf("rig.ChangeNothingActive", StringComparison.Ordinal);
            int pass = source.IndexOf("CaptureAllProfiles(rig", StringComparison.Ordinal);

            Assert.True(gate > 0,
                "the profile report no longer consults the hold before its comparison "
                + "pass, which loads every stored profile on the radio in turn (#414)");
            Assert.True(pass > 0, "the comparison pass itself is gone — re-inspect this test");
            Assert.True(gate < pass,
                "the hold is consulted only after the comparison pass has already run");
            Assert.Contains("PROFILE COMPARISON SKIPPED", source, StringComparison.Ordinal);
        }

        // ------------------------------------------------------------------
        // The positive control
        // ------------------------------------------------------------------

        [Fact]
        public void TheSourceReaderFindsWhatIsThereAndDiscriminates()
        {
            // Every assertion above is a source scan, and a scan that reads
            // the wrong file — or slices at the wrong place — passes for the
            // wrong reason. Prove the reader finds something known present,
            // rejects something known absent, and that the SLICER genuinely
            // bounds its window: RefreshLicenseState is a deliberate
            // non-writer with no guard in it, and its opening must not
            // contain one.
            string flexBase = Read(FlexBase);
            Assert.Contains("GuardRefuses", flexBase, StringComparison.Ordinal);
            Assert.Contains("GuardSkips", flexBase, StringComparison.Ordinal);
            Assert.DoesNotContain("NoSuchGuardSymbol", flexBase, StringComparison.Ordinal);

            string slice = Slice(flexBase, "public void RefreshLicenseState(", 400);
            Assert.DoesNotContain("GuardRefuses", slice, StringComparison.Ordinal);
            Assert.DoesNotContain("GuardSkips", slice, StringComparison.Ordinal);

            // And the store reader reads a real store.
            var keys = StoreKeys();
            Assert.Contains("settings.profile.press_apply_or_ok", keys);
            Assert.DoesNotContain("settings.guard.no_such_key", keys);
        }

        // ------------------------------------------------------------------
        // Plumbing
        // ------------------------------------------------------------------

        private static void AssertGuardInside(string file, string signature, string guard, int window)
        {
            string slice = Slice(Read(file), signature, window);
            Assert.True(slice.Contains(guard, StringComparison.Ordinal),
                file + ": expected '" + guard + "' within " + window + " characters of '"
                + signature + "'. Either the writer stopped consulting the change-nothing "
                + "hold — which quietly re-opens a write to a radio the operator asked us "
                + "to leave alone — or the method moved and this window needs to follow it.");
        }

        private static string Slice(string source, string signature, int window)
        {
            int at = source.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(at >= 0,
                "could not find '" + signature + "' — the method was renamed or removed, "
                + "and whatever replaced it needs to consult the change-nothing hold too");
            return source.Substring(at, Math.Min(window, source.Length - at));
        }

        private static HashSet<string> StoreKeys()
        {
            // Key enumeration stays valid with envelopes, and going through the
            // parser drops the partition's leading _comment note, which was
            // never an entry and used to be counted as one.
            return new HashSet<string>(LexiconBaseline.Parse(Read(SettingsJson)).Keys, StringComparer.Ordinal);
        }

        private static string Read(string relative)
        {
            // The FlexBase class, read whole: FlexBase.cs and every partial.
            // FlexBaseStation still reads its one file.
            if (relative == FlexBase) return FlexBasePartials.JoinedText();

            string path = Path.Combine(RepoRoot(), relative.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path),
                "Could not find " + relative + " (looked at " + path + "). A test that "
                + "cannot find its subject proves nothing about it.");
            return File.ReadAllText(path);
        }

        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "JJFlexRadio.sln"))) return dir.FullName;
                dir = dir.Parent;
            }
            return AppContext.BaseDirectory;
        }
    }
}
