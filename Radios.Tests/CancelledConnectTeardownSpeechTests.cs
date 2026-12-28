#nullable enable

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using Flex.Smoothlake.FlexLib;
using Radios.Tests.StationConnect;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// #1576: letting go of the half-open radio of a connect the operator
    /// cancelled announces no disconnect, in words or in Morse. The cancel has
    /// its own sentence, and #1550's ruling is that nothing at all is said while
    /// the operator is in another program. Every other disconnect still says it.
    /// </summary>
    /// <remarks>
    /// The real <see cref="FlexBase.Disconnect"/> on the vendored Radio and its
    /// fake transport. The speech recorder runs with rendering OFF, so nothing
    /// reaches a screen reader, and the Morse player is a counter.
    /// </remarks>
    [Collection(SpeechOutputStaticsCollection.Name)]
    public sealed class CancelledConnectTeardownSpeechTests : IDisposable
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

        private readonly string _path;
        private readonly VerbosityLevel _verbosityBefore = ScreenReaderOutput.CurrentVerbosity;
        private readonly bool _cwBefore = ScreenReaderOutput.CwNotificationsEnabled;
        private readonly bool _skPlayedBefore = ScreenReaderOutput.SkAlreadyPlayedThisSession;
        private readonly Func<Task>? _skBefore = ScreenReaderOutput.PlayCwSK;
        private readonly RigOnVendorRadio _f = new("1576-0001-0001-0001");
        private int _morse;

        public CancelledConnectTeardownSpeechTests()
        {
            string dir = Path.Combine(Path.GetTempPath(), "jjflex-recorder-tests");
            Directory.CreateDirectory(dir);
            _path = Path.Combine(dir, Guid.NewGuid().ToString("N") + ".jsonl");
            ScreenReaderOutput.ResetTransientSpeechStateForTest();
            OutputChannelRecorder.Configure(render: false, record: true, explicitPath: _path);
            ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Chatty;
            ScreenReaderOutput.CwNotificationsEnabled = true;
            ScreenReaderOutput.SkAlreadyPlayedThisSession = false;
            ScreenReaderOutput.PlayCwSK = () => { _morse++; return Task.CompletedTask; };
            _f.Rig.SuppressSpeech = false;
            HasAnAddress(_f.Vendor.Radio);
        }

        /// <summary>FlexLib writes the radio's address into its own log as it lets go.</summary>
        private static Radio HasAnAddress(Radio radio)
        {
            typeof(Radio).GetField("_ip", Private)!.SetValue(radio, System.Net.IPAddress.Loopback);
            return radio;
        }

        public void Dispose()
        {
            _f.Rig.SuppressSpeech = true;
            _f.Dispose();
            OutputChannelRecorder.Configure(render: false, record: false);
            ScreenReaderOutput.CurrentVerbosity = _verbosityBefore;
            ScreenReaderOutput.CwNotificationsEnabled = _cwBefore;
            ScreenReaderOutput.SkAlreadyPlayedThisSession = _skPlayedBefore;
            ScreenReaderOutput.PlayCwSK = _skBefore;
            try { File.Delete(_path); } catch { }
        }

        // connect.disconnect.announcement, chatty. Spelled out because reading it through
        // the lexicon resolves the settings root, which another collection owns. If the
        // words change, the tests that expect the sentence fail and say so.
        private const string Sentence = "JJ Flexible disconnected from radio";

        private int TimesAnnounced()
        {
            if (!File.Exists(_path)) return 0;
            using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(l => JsonDocument.Parse(l).RootElement)
                .Count(e => e.GetProperty("event").GetString() == "speech" && e.GetProperty("text").GetString() == Sentence);
        }

        private bool Commit() =>
            (bool)typeof(FlexBase).GetMethod("DecideOpenCommit", Private)!.Invoke(_f.Rig, new object[] { "a test" })!;

        /// <summary>The radio of the next connect on the same rig, in hand and not yet open.</summary>
        private void AnotherRadioInHand(string serial) =>
            typeof(FlexBase).GetField("theRadio", Private)!.SetValue(_f.Rig, HasAnAddress(new VendorRadioFixture(serial).Radio));

        private void AssertAnnounced(int times)
        {
            Assert.Equal(times, TimesAnnounced());
            Assert.Equal(times, _morse);
        }

        [Fact]
        public void A_connect_cancelled_on_the_rig_is_let_go_without_a_word_or_Morse()
        {
            Assert.True(_f.Rig.TryCancelOpen());
            _f.Rig.Disconnect();
            AssertAnnounced(0);
            // The app's own exit still owes its sign-off: none was played here.
            Assert.False(ScreenReaderOutput.SkAlreadyPlayedThisSession);
        }

        [Fact]
        public void A_connect_whose_attempt_was_cancelled_is_let_go_the_same_way()
        {
            // The Connecting window cancels the attempt first; the rig may not have heard yet.
            _f.Rig.AttemptCancelledByOperator = () => true;
            _f.Rig.Disconnect();
            AssertAnnounced(0);
        }

        [Fact]
        public void An_attempts_cancel_met_at_the_commit_is_remembered_after_the_attempt_is_forgotten()
        {
            bool cancelled = true;
            _f.Rig.AttemptCancelledByOperator = () => cancelled;
            Assert.False(Commit());
            cancelled = false;                                            // the app drops the attempt with its window
            _f.Rig.Disconnect();
            AssertAnnounced(0);
        }

        [Fact]
        public void An_open_radio_disconnected_still_says_it()
        {
            Assert.True(Commit());
            _f.Rig.Disconnect();
            AssertAnnounced(1);
        }

        [Fact]
        public void A_connect_that_failed_by_itself_still_says_it()
        {
            _f.Rig.Disconnect();
            AssertAnnounced(1);
        }

        [Fact]
        public void An_Escape_too_late_to_cancel_leaves_the_later_disconnect_said()
        {
            bool cancelled = false;
            _f.Rig.AttemptCancelledByOperator = () => cancelled;
            Assert.True(Commit());
            cancelled = true;
            Assert.False(_f.Rig.TryCancelOpen());
            _f.Rig.Disconnect();
            AssertAnnounced(1);
        }

        /// <summary>
        /// Every Disconnect raises the rig's own cancel flag, and only Start
        /// lowers it. A second connect on the same rig that then fails before
        /// Start was not cancelled by anybody, and its disconnect is said.
        /// </summary>
        [Fact]
        public void A_cancel_flag_left_by_the_last_disconnect_does_not_silence_the_next_connects()
        {
            Assert.True(Commit());
            _f.Rig.Disconnect();
            AssertAnnounced(1);
            Assert.True(_f.Rig.CancelRequested, "control: the flag is up, and nobody pressed Escape");

            AnotherRadioInHand("1576-0002-0002-0002");
            _f.Rig.Disconnect();
            AssertAnnounced(2);
        }

        [Fact]
        public void An_operators_cancel_of_the_last_connect_does_not_silence_the_next_ones()
        {
            Assert.True(_f.Rig.TryCancelOpen());
            _f.Rig.Disconnect();
            AssertAnnounced(0);

            Assert.False(_f.Rig.Connect("1576-0003-0003-0003", false));  // begins afresh; no such radio is in the list
            AnotherRadioInHand("1576-0003-0003-0003");
            _f.Rig.Disconnect();
            AssertAnnounced(1);
        }
    }
}
