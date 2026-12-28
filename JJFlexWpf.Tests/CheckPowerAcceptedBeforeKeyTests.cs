using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Flex.Smoothlake.FlexLib;
using JJFlexWpf.Dialogs;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// Check your audio keys only after the radio has ACCEPTED the power the check
/// wrote (#1444). Test your microphone promises nothing goes on the air, and
/// until this it wrote zero and keyed in the same step, so a zero the radio
/// refused keyed at the power the radio still had.
/// </summary>
/// <remarks>
/// <para>
/// <b>What runs.</b> The real <c>AudioCheckSession.StartAsync</c>, from the
/// count's end to the key, against a vendored FlexLib <see cref="Radio"/>
/// planted in an unconnected <see cref="FlexBase"/> (<see cref="ReportingRadio"/>):
/// the radio's command queue is run by hand, every command is written to a
/// fake transport, and the radio's replies are parsed by FlexLib's own reply
/// parser. The radio here answers each power write as the test says.
/// </para>
/// <para>
/// <b>Desk safety.</b> No window. Every test body runs on its own MTA thread
/// (asserted), the dialog is an uninitialized object whose constructor never
/// runs, and the session is built by its own constructor, whose only WPF part
/// is a <c>DispatcherTimer</c> that is never pumped. Speech is recorded, never
/// rendered (<see cref="QuietRun"/>), and settings are the isolated test root.
/// Nothing reaches a radio: the transport writes into a list.
/// </para>
/// </remarks>
public sealed partial class CheckPowerAcceptedBeforeKeyTests
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private const string ZeroRf = "transmit set rfpower=0";
    private const string ZeroTune = "transmit set tunepower=0";
    private const uint Refused = 0x50000016;

    private static readonly Type SessionType =
        typeof(CheckYourAudioDialog).GetNestedType("AudioCheckSession", BindingFlags.NonPublic)
        ?? throw new InvalidOperationException("production type CheckYourAudioDialog.AudioCheckSession is missing");

    /// <summary>
    /// How the radio answers. <see cref="AlreadySet"/> is the radio's 0x50000043,
    /// as an 8600 answered a repeated, unchanged rfpower=0 (repair round three);
    /// <see cref="AlreadySetAfterReport"/> sends the status of the value written
    /// first, as that radio did, 3 ms ahead of the answer.
    /// </summary>
    private enum Answer { Accept, Refuse, Silent, Hold, AlreadySet, AlreadySetAfterReport }

    private const uint AlreadySetCode = 0x50000043;

    /// <summary>One check start against one fake radio.</summary>
    private sealed class Bench : IDisposable
    {
        public readonly ReportingRadio R = new();
        public readonly PttSafetyController Ptt;
        public readonly CheckYourAudioDialog Dialog;
        public readonly AudioCheckStartGate Gate = new();
        public readonly object Session;
        private readonly VerbosityLevel _verbosityWas = ScreenReaderOutput.CurrentVerbosity;

        /// <summary>How the radio answers a command starting with each key; anything else is accepted.</summary>
        public readonly Dictionary<string, Answer> Answers = new();

        public FlexBase Rig => R.Rig;

        /// <summary>The fields of the radio's TRANSMITTING line for this client's own software key.</summary>
        public string OurSoftwareKey => "source=SW tx_client_handle=0x"
            + ((uint)typeof(FlexBase).GetField("clientHandle", Any)!.GetValue(Rig)!).ToString("X8");

        /// <summary>The rig the controller keys, when a test moves it to another (repair round five); else this bench's.</summary>
        public Func<FlexBase?>? ControllerRig;

        /// <summary>Asked by the controller as the check's key is admitted (its power-on question), before the key is queued.</summary>
        public Func<bool>? AtAdmission;

        /// <summary>
        /// What the radio reports once it has accepted the check's <c>xmit 1</c>
        /// (repair round five): by default that it is transmitting, as a radio
        /// that keys does. A test of a radio that does not report it replaces this.
        /// </summary>
        public Action? RadioKeys;

        /// <summary>Commands whose answer is held, with their sequence numbers, for <see cref="Reply"/>.</summary>
        public readonly List<(string Command, int Seq)> Held = new();

        public Bench(AudioCheckListenMethods method, AudioCheckPowerModes mode, int lowPowerWatts = 10, bool loopback = false)
        {
            Lexicon.Load(Lexicon.Partitions);
            ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Chatty;
            R.QueueByHand();
            Set(typeof(FlexBase), Rig, "_IsConnected", true);
            // The radio has reported both powers on this connection (#859), at 50 and 10.
            Set(typeof(FlexBase), Rig, "_XmitPower", 50);
            Set(typeof(FlexBase), Rig, "_TunePower", 10);
            foreach (var f in new[] { "_rfPowerHeard", "_rfPowerSeenNonZero", "_tunePowerHeard", "_tunePowerSeenNonZero" })
                Set(typeof(FlexBase), Rig, f, true);
            Set(typeof(Radio), R.Radio, "_rfPower", 50);
            Set(typeof(Radio), R.Radio, "_tunePower", 10);
            typeof(FlexBase).GetProperty("RestoreWriteWait", Any)!.SetValue(Rig, TimeSpan.FromMilliseconds(400));
            Assert.True(Rig.CheckPowersReported, "the bench's power reports did not take, so the start would refuse for that instead");

            R.Transport.AfterWrite = Respond;
            // The radio's own report of OUR software key (repair round seven):
            // source=SW, naming this client, as the 8600 sends it.
            RadioKeys = () => R.Interlock(InterlockState.Transmitting, OurSoftwareKey);

            Ptt = new PttSafetyController(() => ControllerRig != null ? ControllerRig() : Rig, () => AtAdmission?.Invoke() ?? true,
                new PttConfig { ChirpEnabled = false, SpeechEnabled = true });
            Ptt.AnotherStationTransmitting = _ => false;

            Dialog = (CheckYourAudioDialog)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(CheckYourAudioDialog));
            Set(typeof(CheckYourAudioDialog), Dialog, "_rig", Rig);
            Set(typeof(CheckYourAudioDialog), Dialog, "_checkStarts", Gate);

            var ctor = SessionType.GetConstructors(Any).Single();
            Session = ctor.Invoke(new object?[] { Dialog, Rig, Ptt, method, mode, lowPowerWatts, loopback });
        }

        private void Respond(string written)
        {
            int bar = written.IndexOf('|');
            if (bar < 0) return;
            int seq = int.Parse(written.Substring(0, bar).TrimStart('C', 'D'), System.Globalization.CultureInfo.InvariantCulture);
            string command = written.Substring(bar + 1).TrimEnd('\n', '\r');
            var answer = Answers.FirstOrDefault(a => command.StartsWith(a.Key, StringComparison.Ordinal)).Value;
            if (answer == Answer.Silent) return;
            if (answer == Answer.Hold) { lock (Held) Held.Add((command, seq)); return; }
            if (answer is Answer.AlreadySet or Answer.AlreadySetAfterReport)
            {
                if (answer == Answer.AlreadySetAfterReport)
                    RadioReports(command.Substring("transmit set ".Length));
                SendCode(seq, AlreadySetCode);
                return;
            }
            Send(seq, answer == Answer.Refuse);
            if (answer != Answer.Refuse && command == "xmit 1") RadioKeys?.Invoke();
        }

        private void SendCode(int seq, uint code) =>
            typeof(Radio).GetMethod("ParseReply", Any)!.Invoke(R.Radio,
                new object[] { "R" + seq + "|" + code.ToString("X") + "|" });

        private void Send(int seq, bool refuse)
        {
            uint code = refuse ? Refused : 0;
            typeof(Radio).GetMethod("ParseReply", Any)!.Invoke(R.Radio,
                new object[] { "R" + seq + "|" + code.ToString("X") + "|" + (code == 0 ? "" : "refused") });
        }

        /// <summary>The radio now answers the held command <paramref name="command"/>.</summary>
        public void Reply(string command, bool accept)
        {
            (string Command, int Seq) held;
            lock (Held) held = Held.Single(h => h.Command == command);
            Send(held.Seq, !accept);
        }

        /// <summary>
        /// The radio reports a transmit status line, as another client's change
        /// arrives: through FlexLib's own parser first, then on the transport,
        /// where the app reads the radio's own word (repair round four), in the
        /// order a real connection delivers it.
        /// </summary>
        public void RadioReports(string status)
        {
            typeof(Radio).GetMethod("ParseTransmitStatus", Any)!.Invoke(R.Radio, new object[] { status });
            R.Transport.Deliver("S0|transmit " + status);
        }

        /// <summary>The radio answers the <paramref name="index"/>th held command with <paramref name="code"/>, and no status.</summary>
        public void AnswerHeld(int index, uint code)
        {
            (string Command, int Seq) held;
            lock (Held) held = Held[index];
            SendCode(held.Seq, code);
        }

        /// <summary>The command connection is replaced by a new one, on the same radio object, as a reconnect does.</summary>
        public void ReplaceConnection()
        {
            R.Transport.Fall();
            var begin = typeof(CommandCommunicationBase).GetMethod("BeginConnection", Any)!;
            var publish = typeof(CommandCommunicationBase).GetMethod("PublishConnected", Any)!;
            var fresh = begin.Invoke(R.Transport, null)!;
            Assert.True((bool)publish.Invoke(R.Transport, new[] { fresh })!, "the fake transport did not take the new connection");
        }

        public int Count(string command) => Commands.Count(c => c == command);

        public bool KeyWritten => Commands.Any(c => c.StartsWith("xmit 1", StringComparison.Ordinal));

        public string[] Commands
        {
            get
            {
                lock (R.Transport.Written)
                    return R.Transport.Written.Select(w => w.Substring(w.IndexOf('|') + 1).TrimEnd('\n', '\r')).ToArray();
            }
        }

        public bool Wrote(string command) => Commands.Contains(command);

        /// <summary>
        /// StartAsync, with the radio's queue run by hand until it finishes:
        /// the writes go out, the radio answers them as <see cref="Answers"/>
        /// says, and <paramref name="whileWaiting"/> runs once the writes are out.
        /// </summary>
        /// <param name="whileWaiting">Run on the test thread once the check's
        /// first power write has gone out, between passes of the queue.</param>
        /// <param name="atFirstPowerWrite">Run at the transport's write gate as
        /// the check's first power write goes out, before the radio can answer
        /// it (repair round three): what must be in place before the check
        /// reaches its admission is armed here, never in whileWaiting, which
        /// races the start's own continuation on the pool.</param>
        /// <param name="afterKey">Run on the test thread once, as soon as the
        /// check's <c>xmit 1</c> has been written (repair round eleven), while
        /// the start may still be waiting for the radio's report of it.</param>
        public bool Start(Action? whileWaiting = null, Action? atFirstPowerWrite = null, Action? afterKey = null)
        {
            if (atFirstPowerWrite != null)
            {
                var prior = R.Transport.AtTheGate;
                bool fired = false;
                R.Transport.AtTheGate = msg =>
                {
                    prior?.Invoke(msg);
                    if (!fired && msg.Contains("|transmit set rfpower", StringComparison.Ordinal))
                    {
                        fired = true;
                        atFirstPowerWrite();
                    }
                };
            }
            var lease = Gate.TryBegin()!;
            var start = (Task<bool>)SessionType.GetMethod("StartAsync", Any)!.Invoke(Session, new object[] { lease })!;
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(15);
            bool waited = false, keyedSeen = false;
            while (!start.IsCompleted && DateTime.UtcNow < deadline)
            {
                R.RunQueued();
                if (!waited && Commands.Any(c => c.StartsWith("transmit set rfpower", StringComparison.Ordinal)))
                {
                    waited = true;
                    whileWaiting?.Invoke();
                }
                if (!keyedSeen && afterKey != null && Commands.Contains("xmit 1"))
                {
                    keyedSeen = true;
                    afterKey();
                }
                Thread.Sleep(10);
            }
            Assert.True(start.IsCompleted, "StartAsync did not finish");
            if (!keyedSeen && afterKey != null && Commands.Contains("xmit 1")) afterKey();
            // A start that never waited finished before the queue ran at all:
            // what it queued goes out now, in the order it was queued.
            R.RunQueued();
            return start.GetAwaiter().GetResult();
        }

        /// <summary>Run the radio's queue until <paramref name="done"/> holds, for the restore owner's work on the pool.</summary>
        public bool RunUntil(Func<bool> done)
        {
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
            while (!done() && DateTime.UtcNow < deadline)
            {
                R.RunQueued();
                Thread.Sleep(10);
            }
            return done();
        }

        /// <summary>
        /// Run the radio's queue until every change the check registered has been
        /// put back, whatever that turned out to be, for a test that then looks at
        /// what was NOT put back. It waited a flat ten seconds until #1561; the
        /// owner says when it is done.
        /// </summary>
        public void RunUntilNothingIsOwed()
        {
            var settled = Rig.CheckRestorations.CompletionAsync();
            Assert.True(RunUntil(() => settled.IsCompleted), "the check's put-backs did not finish");
            R.RunQueued();
        }

        public void Dispose()
        {
            try { ((System.Windows.Threading.DispatcherTimer)Get(SessionType, Session, "_watcher")!).Stop(); } catch { }
            if (Ptt.IsTransmitting) Ptt.EscapeUnlock();
            Ptt.Dispose();
            R.Dispose();
            ScreenReaderOutput.CurrentVerbosity = _verbosityWas;
            SpeechStateReset.Now();
        }
    }

    private static void Set(Type type, object target, string name, object value)
    {
        var f = type.GetField(name, Any);
        Assert.True(f != null, "production field " + type.Name + "." + name + " is missing");
        f!.SetValue(target, value);
    }

    private static object? Get(Type type, object target, string name)
    {
        var f = type.GetField(name, Any);
        Assert.True(f != null, "production field " + type.Name + "." + name + " is missing");
        return f!.GetValue(target);
    }

    /// <summary>The body on its own MTA thread, so the session's timer's dispatcher dies with it.</summary>
    private static void OnItsOwnThread(Action body)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                NoiseReductionPerChannelTests.AssertWindowless();
                Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
                Assert.True(TestSettingsRoot.Isolated, "Refusing: " + TestSettingsRoot.Failure);
                body();
            }
            catch (TargetInvocationException ex) { failure = ex.InnerException ?? ex; }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(60)), "The test thread did not finish.");
        if (failure != null) throw failure;
    }

    private static string CouldNotStart => Lexicon.Get("audio.check.could_not_start");

    /// <summary>What was said from here on, oldest first.</summary>
    private static Func<List<string>> Listen()
    {
        string marker = "marker " + Guid.NewGuid().ToString("N");
        ScreenReaderOutput.Speak(marker, VerbosityLevel.Critical, true);
        return () => ScreenReaderOutput.RecentMessages.TakeWhile(m => m != marker).Reverse().ToList();
    }

    private static void NeverKeyed(Bench b)
    {
        Assert.False(b.Ptt.IsTransmitting, "the check keyed");
        Assert.False(b.Rig.Transmit, "the radio was asked to transmit");
        b.R.RunQueued();
        Assert.DoesNotContain(b.Commands, c => c.StartsWith("xmit", StringComparison.Ordinal));
    }

    // ── Test your microphone: the zero the radio did not take ─────────────

    [Fact]
    public void A_zero_the_radio_refuses_keys_nothing_is_put_back_and_is_said()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.MicTest, AudioCheckPowerModes.DummyLoad);
            b.Answers[ZeroRf] = Answer.Refuse;
            var said = Listen();

            Assert.False(b.Start());

            Assert.True(b.Wrote(ZeroRf), "the zero must have gone out for its refusal to mean anything");
            NeverKeyed(b);
            // Put back as a refused key puts it back: the dummy load released, its powers written again.
            Assert.True(b.RunUntil(() => !b.Rig.DummyLoadMode && b.Wrote("transmit set rfpower=50")),
                "the check's dummy load was not put back");
            Assert.Contains(CouldNotStart, said());
        });
    }

    [Fact]
    public void A_zero_the_radio_never_answers_keys_nothing_is_put_back_and_is_said()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.MicTest, AudioCheckPowerModes.DummyLoad);
            b.Answers[ZeroRf] = Answer.Silent;
            var said = Listen();

            Assert.False(b.Start());

            Assert.True(b.Wrote(ZeroRf));
            NeverKeyed(b);
            Assert.True(b.RunUntil(() => !b.Rig.DummyLoadMode && b.Wrote("transmit set rfpower=50")),
                "the check's dummy load was not put back");
            Assert.Contains(CouldNotStart, said());
        });
    }

    [Fact]
    public void A_connection_that_falls_while_the_radio_answers_keys_nothing_is_put_back_and_is_said()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.MicTest, AudioCheckPowerModes.DummyLoad);
            b.Answers[ZeroRf] = Answer.Silent;
            b.Answers[ZeroTune] = Answer.Silent;
            var said = Listen();

            Assert.False(b.Start(whileWaiting: () =>
            {
                // The link falls with the zero out and unanswered.
                b.R.Transport.Fall();
                typeof(Radio).GetProperty(nameof(Radio.Connected))!.GetSetMethod(nonPublic: true)!.Invoke(b.R.Radio, new object[] { false });
                Set(typeof(FlexBase), b.Rig, "_IsConnected", false);
            }));

            NeverKeyed(b);
            // The put-back was released: its writes ran (the dummy load is off),
            // and with the link down it is owed to the next connect, as ever.
            Assert.True(b.RunUntil(() => !b.Rig.DummyLoadMode), "the check's dummy load was not released");
            Assert.Contains(CouldNotStart, said());
        });
    }

    [Fact]
    public void Control_a_zero_the_radio_accepts_keys_as_before()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.MicTest, AudioCheckPowerModes.DummyLoad);
            var said = Listen();

            Assert.True(b.Start());

            Assert.True(b.Wrote(ZeroRf));
            Assert.True(b.Wrote(ZeroTune));
            Assert.True(b.Rig.DummyLoadMode);
            Assert.True(b.Ptt.IsTransmitting, "an accepted zero must key");
            Assert.DoesNotContain(CouldNotStart, said());
            // The zero went out before the key, and the key only after the radio's answer.
            b.R.RunQueued();
            var commands = b.Commands.ToList();
            int zero = commands.IndexOf(ZeroRf);
            int key = commands.FindIndex(c => c.StartsWith("xmit 1", StringComparison.Ordinal));
            Assert.True(key > zero, "the key did not follow the zero: " + string.Join(" / ", commands));
        });
    }

    // ── The other methods' power writes ───────────────────────────────────

    [Fact]
    public void A_low_power_cap_the_radio_refuses_keys_nothing_and_is_put_back()
    {
        OnItsOwnThread(() =>
        {
            // Monitor at a 10 watt cap, from 50: the check writes 10.
            using var b = new Bench(AudioCheckListenMethods.Monitor, AudioCheckPowerModes.LowPower, lowPowerWatts: 10);
            b.Answers["transmit set rfpower=10"] = Answer.Refuse;
            var said = Listen();

            Assert.False(b.Start());

            Assert.True(b.Wrote("transmit set rfpower=10"));
            NeverKeyed(b);
            Assert.DoesNotContain(b.Commands, c => c.StartsWith("transmit set mon=1", StringComparison.Ordinal));
            Assert.True(b.RunUntil(() => b.Wrote("transmit set rfpower=50")), "the check's power was not put back");
            Assert.Contains(CouldNotStart, said());
        });
    }

    [Fact]
    public void A_dummy_load_the_radio_refuses_at_a_monitor_check_keys_nothing()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.Monitor, AudioCheckPowerModes.DummyLoad);
            b.Answers[ZeroRf] = Answer.Refuse;
            var said = Listen();

            Assert.False(b.Start());

            NeverKeyed(b);
            Assert.True(b.RunUntil(() => !b.Rig.DummyLoadMode && b.Wrote("transmit set rfpower=50")),
                "the check's dummy load was not put back");
            Assert.Contains(CouldNotStart, said());
        });
    }

    [Fact]
    public void Control_a_low_power_cap_the_radio_accepts_keys_as_before()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.Monitor, AudioCheckPowerModes.LowPower, lowPowerWatts: 10);

            Assert.True(b.Start());

            Assert.True(b.Wrote("transmit set rfpower=10"));
            Assert.True(b.Ptt.IsTransmitting, "an accepted cap must key");
        });
    }

    // ── Repair round two (#1444): the accepted power is bound to the key ──

    /// <summary>The Transmit menu's Dummy Load, its zero refused by the radio: the flag is on and the app reads zero.</summary>
    private static void OperatorDummyLoadWhoseZeroWasRefused(Bench b)
    {
        b.Answers[ZeroRf] = Answer.Refuse;
        using (b.Rig.OperatorChoseThisChange())
            b.Rig.DummyLoadMode = true;
        b.R.RunQueued();
        Assert.True(b.Rig.DummyLoadMode, "the operator's Dummy Load did not engage");
        Assert.Equal(1, b.Count(ZeroRf));
        // What the app then reads: FlexLib cached the zero before the radio
        // answered, and the app's reading follows FlexLib's (the bench's rig has
        // no FlexLib subscription, so the reading is planted as it would arrive).
        // Since Sprint 49's merge into main, the Dummy Load engage writes its
        // powers confirmed (main's DummyLoadMode setter: "until then FlexLib's
        // cache keeps the power the radio reported"), so this refused zero no
        // longer leaves FlexLib's cache at zero by itself. A setter that caches
        // before the radio answers still can, and that stale zero is what this
        // guards against, so it is planted in FlexLib's own fields too.
        Set(typeof(Radio), b.R.Radio, "_rfPower", 0);
        Set(typeof(Radio), b.R.Radio, "_tunePower", 0);
        Set(typeof(FlexBase), b.Rig, "_XmitPower", 0);
        Set(typeof(FlexBase), b.Rig, "_TunePower", 0);
        Assert.Equal(0, b.R.Radio.RFPower);
    }

    [Fact]
    public void The_operators_dummy_load_whose_zero_was_refused_is_not_taken_as_zero()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.MicTest, AudioCheckPowerModes.DummyLoad);
            OperatorDummyLoadWhoseZeroWasRefused(b);
            var said = Listen();

            Assert.False(b.Start());

            // Its own zero, asked for again and refused again, then asked once
            // more and refused (repair round six, S4): nothing keyed.
            Assert.Equal(3, b.Count(ZeroRf));
            NeverKeyed(b);
            Assert.Contains(CouldNotStart, said());
            // The operator's Dummy Load is still theirs, and nothing was put
            // back: by the app's reading the check changed nothing.
            b.RunUntilNothingIsOwed();
            Assert.True(b.Rig.DummyLoadMode, "the check released the operator's own Dummy Load");
            Assert.DoesNotContain(b.Commands, c => c.StartsWith("transmit set rfpower=5", StringComparison.Ordinal));
        });
    }

    /// <summary>
    /// The same refused engage with NOTHING planted (Sprint 49 main merge repair 1,
    /// Codex's merge check): the state main's confirmed Dummy Load setter really
    /// leaves, FlexLib's cache and the app's reading still at the power the radio
    /// reported. The planted helper above defends the stronger stale-zero state;
    /// this one holds the refusal for the precondition the merge changed.
    /// </summary>
    private static void OperatorDummyLoadWhoseZeroWasRefusedAsItLeavesIt(Bench b)
    {
        b.Answers[ZeroRf] = Answer.Refuse;
        using (b.Rig.OperatorChoseThisChange())
            b.Rig.DummyLoadMode = true;
        b.R.RunQueued();
        Assert.True(b.Rig.DummyLoadMode, "the operator's Dummy Load did not engage");
        Assert.Equal(1, b.Count(ZeroRf));
        Assert.NotEqual(0, b.R.Radio.RFPower);
        Assert.NotEqual(0, b.Rig.XmitPower);
    }

    [Fact]
    public void Control_the_operators_dummy_load_whose_zero_was_refused_with_nothing_planted_is_refused_too()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.MicTest, AudioCheckPowerModes.DummyLoad);
            OperatorDummyLoadWhoseZeroWasRefusedAsItLeavesIt(b);
            var said = Listen();

            Assert.False(b.Start());

            // Its own zero asked and refused, then asked once more and refused
            // (S4): nothing keyed, and the operator's Dummy Load is still theirs.
            Assert.Equal(3, b.Count(ZeroRf));
            NeverKeyed(b);
            Assert.Contains(CouldNotStart, said());
            b.RunUntilNothingIsOwed();
            Assert.True(b.Rig.DummyLoadMode, "the check released the operator's own Dummy Load");
        });
    }

    [Fact]
    public void Control_the_operators_dummy_load_keys_only_after_the_checks_own_zero_is_accepted()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.MicTest, AudioCheckPowerModes.DummyLoad);
            OperatorDummyLoadWhoseZeroWasRefused(b);
            b.Answers.Remove(ZeroRf);

            Assert.True(b.Start());

            Assert.Equal(2, b.Count(ZeroRf));
            Assert.True(b.Ptt.IsTransmitting);
            var commands = b.Commands.ToList();
            Assert.True(commands.FindIndex(c => c.StartsWith("xmit 1", StringComparison.Ordinal)) > commands.LastIndexOf(ZeroRf),
                "the key did not follow the check's own zero: " + string.Join(" / ", commands));
            Assert.True(b.Rig.DummyLoadMode, "the operator's own Dummy Load must stay on");
        });
    }

    [Fact]
    public void Control_a_power_under_the_cap_is_asserted_once_and_keys()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.Monitor, AudioCheckPowerModes.LowPower, lowPowerWatts: 10);
            Set(typeof(FlexBase), b.Rig, "_XmitPower", 5);
            Set(typeof(Radio), b.R.Radio, "_rfPower", 5);

            Assert.True(b.Start());

            Assert.Equal(1, b.Count("transmit set rfpower=5"));
            Assert.True(b.Ptt.IsTransmitting, "an accepted power under the cap must key");
        });
    }

    [Fact]
    public void A_power_under_the_cap_the_radio_does_not_confirm_keys_nothing()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.Monitor, AudioCheckPowerModes.LowPower, lowPowerWatts: 10);
            Set(typeof(FlexBase), b.Rig, "_XmitPower", 5);
            Set(typeof(Radio), b.R.Radio, "_rfPower", 5);
            b.Answers["transmit set rfpower=5"] = Answer.Refuse;
            var said = Listen();

            Assert.False(b.Start());

            NeverKeyed(b);
            Assert.DoesNotContain(b.Commands, c => c.StartsWith("transmit set mon=1", StringComparison.Ordinal));
            Assert.Contains(CouldNotStart, said());
        });
    }

    [Fact]
    public void Control_a_dummy_load_the_radio_accepts_at_a_monitor_check_keys_as_before()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.Monitor, AudioCheckPowerModes.DummyLoad);

            Assert.True(b.Start());

            Assert.True(b.Wrote(ZeroRf));
            Assert.True(b.Ptt.IsTransmitting, "an accepted dummy load must key");
        });
    }

    [Fact]
    public void The_operator_turning_dummy_load_off_after_the_zero_was_accepted_is_refused_and_the_check_keys_at_zero()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.MicTest, AudioCheckPowerModes.DummyLoad);
            b.Answers[ZeroTune] = Answer.Hold;
            var said = Listen();
            bool refused = false;

            Assert.True(b.Start(whileWaiting: () =>
            {
                // The zero is accepted and the tune reply is still out: the
                // operator turns Dummy Load off from the Transmit menu, which
                // would write 50 again, and only then does the tune reply arrive.
            // Repair round eight (#1444): the check holds the transmitter from its
            // claim's opening, so this write is REFUSED and nothing that raises the
            // power goes out; the check then keys on the power it holds. Until round
            // eight it went out and broke the claim, and the check refused.
                Assert.True(b.RunUntil(() => b.Held.Any(h => h.Command == ZeroTune)), "the tune write never went out");
                using (b.Rig.OperatorChoseThisChange())
                    refused = b.Rig.OperatorWriteRefusedByCheck(() => b.Rig.DummyLoadMode = false);
                b.R.RunQueued();
                b.Reply(ZeroTune, accept: true);
            }), "the check did not key: " + string.Join(" / ", b.Commands));

            Assert.True(refused, "the release was not refused");
            Assert.False(b.Wrote("transmit set rfpower=50"), "the release wrote the power back under the check");
            Assert.True(b.Rig.DummyLoadMode, "the refused release turned the mode off anyway");
            Assert.True(b.KeyWritten);
            Assert.Contains(NotDuringCheck, said());
        });
    }

    [Fact]
    public void Another_power_the_radio_reports_after_the_zero_was_accepted_keys_nothing()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.MicTest, AudioCheckPowerModes.DummyLoad);
            b.Answers[ZeroTune] = Answer.Hold;
            var said = Listen();

            Assert.False(b.Start(whileWaiting: () =>
            {
                Assert.True(b.RunUntil(() => b.Held.Any(h => h.Command == ZeroTune)), "the tune write never went out");
                // Another client puts the power back to 50, and the radio says so.
                b.RadioReports("rfpower=50");
                b.Reply(ZeroTune, accept: true);
            }));

            NeverKeyed(b);
            Assert.True(b.RunUntil(() => !b.Rig.DummyLoadMode), "the check's dummy load was not put back");
            Assert.Contains(CouldNotStart, said());
        });
    }

    [Fact]
    public void A_power_write_asked_as_the_key_is_admitted_is_refused_and_the_key_goes_out_at_the_checks_power()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.MicTest, AudioCheckPowerModes.DummyLoad);
            bool armed = false;
            b.AtAdmission = () =>
            {
                // Past the window's own look at the claim, before the key is
                // queued: a power write lands in the queue ahead of it.
                if (armed)
                {
                    armed = false;
                    using (b.Rig.AppInitiatedSettingChanges()) b.Rig.XmitPower = 50;
                }
                return true;
            };

            // Repair round eight (#1444): the check holds the transmitter from its
            // claim's opening, so this write is REFUSED and nothing that raises the
            // power goes out; the check then keys on the power it holds. Until round
            // eight it went out and broke the claim, and the check refused.
            Assert.True(b.Start(atFirstPowerWrite: () => armed = true), "the check did not key: " + string.Join(" / ", b.Commands));

            b.R.RunQueued();
            Assert.False(b.Wrote("transmit set rfpower=50"), "the app's power write went out under the check");
            Assert.True(b.KeyWritten);
        });
    }

    [Fact]
    public void A_power_restored_with_its_reply_as_the_key_is_admitted_is_refused_and_the_key_goes_out_at_the_checks_power()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.MicTest, AudioCheckPowerModes.DummyLoad);
            b.Answers["transmit set rfpower=50"] = Answer.Hold;
            bool armed = false;
            b.AtAdmission = () =>
            {
                // Attempt a reply-bearing restore at admission. The check's
                // hold must reject it before the key is allowed to proceed.
                if (armed)
                {
                    armed = false;
                    var restore = b.Rig.CheckPowerWriteAcceptedAsync("a restore", () =>
                    {
                        using (b.Rig.AppInitiatedSettingChanges()) b.Rig.XmitPower = 50;
                    });
                    // Its refusal is finished before the key goes on: this stand-in
                    // opens a claim of its own, and a key written while that claim is
                    // still open is withheld for it, which is not what is asked here.
                    Assert.True(restore.Wait(TimeSpan.FromSeconds(10)), "the restore's refusal did not finish");
                    Assert.False(restore.Result.Accepted, "the restore's power was accepted under the check");
                }
                return true;
            };

            // Repair round eight (#1444): the check holds the transmitter from its
            // claim's opening, so this write is REFUSED and nothing that raises the
            // power goes out; the check then keys on the power it holds. Until round
            // eight it went out and broke the claim, and the check refused.
            Assert.True(b.Start(atFirstPowerWrite: () => armed = true), "the check did not key: " + string.Join(" / ", b.Commands));

            b.R.RunQueued();
            Assert.False(b.Wrote("transmit set rfpower=50"), "the restore's power went out under the check");
            Assert.Equal(0, b.R.Radio.RFPower);
            Assert.True(b.KeyWritten);
        });
    }

    [Fact]
    public void A_connection_replaced_as_the_key_is_admitted_keys_nothing()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.MicTest, AudioCheckPowerModes.DummyLoad);
            bool armed = false;
            b.AtAdmission = () =>
            {
                if (armed) { armed = false; b.ReplaceConnection(); }
                return true;
            };

            b.Start(atFirstPowerWrite: () => armed = true);

            b.R.RunQueued();
            Assert.False(b.KeyWritten, "the key went out on a connection that never accepted the check's power");
        });
    }

    [Fact]
    public void A_claim_stops_holding_when_the_connection_is_replaced()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.MicTest, AudioCheckPowerModes.DummyLoad);
            var pending = b.Rig.CheckPowerWriteAcceptedAsync("a claim", () =>
            {
                using (b.Rig.AppInitiatedSettingChanges()) b.Rig.XmitPower = 0;
            });
            Assert.True(b.RunUntil(() => pending.IsCompleted));
            var answer = pending.Result;
            Assert.True(answer.Accepted);
            object? claim = Member(answer, "Claim");
            Assert.NotNull(claim);
            Assert.Null(ClaimRefusal(b, claim));

            b.ReplaceConnection();

            Assert.Contains("connection", ClaimRefusal(b, claim));
            typeof(FlexBase).GetMethod("ReleaseCheckPowerClaim", Any)!.Invoke(b.Rig, new[] { claim });
        });
    }

    // Reached by name, so this class also builds against the code before
    // repair round two, where these members do not exist (its red run).
    private static object? Member(object target, string name)
    {
        var property = target.GetType().GetProperty(name, Any);
        Assert.True(property != null, "production member " + target.GetType().Name + "." + name + " is missing");
        return property!.GetValue(target);
    }

    private static object? LoopbackClaim(Bench b) => Member(b.Rig, "LoopbackPowerClaim");

    private static string? ClaimRefusal(Bench b, object? claim)
    {
        var method = typeof(FlexBase).GetMethod("CheckPowerClaimRefusal", Any);
        Assert.True(method != null, "production member FlexBase.CheckPowerClaimRefusal is missing");
        return (string?)method!.Invoke(b.Rig, new[] { claim });
    }

    // ── Loopback's 1 W (#1444, repair round two, step 3) ──────────────────

    private static bool RunArrangement(Bench b, string method, params object?[] args)
    {
        var task = (Task<bool>)typeof(FlexBase).GetMethod(method, Any)!.Invoke(b.Rig, args)!;
        Assert.True(b.RunUntil(() => task.IsCompleted), method + " did not finish");
        return task.Result;
    }

    [Fact]
    public void A_loopback_1_watt_the_radio_refuses_fails_the_arrangement_and_its_session_keys_nothing()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.OffAir, AudioCheckPowerModes.LowPower, lowPowerWatts: 1, loopback: true);
            b.Answers["transmit set rfpower=1"] = Answer.Refuse;
            var said = Listen();

            Assert.False(RunArrangement(b, "ArrangeLoopbackPowerAsync", "loopback arrangement: 1 W"));
            Assert.True(b.Wrote("transmit set rfpower=1"));
            Assert.Null(LoopbackClaim(b));

            // And a session on that arrangement has no power to key on.
            Assert.False(b.Start());
            NeverKeyed(b);
            Assert.Contains(CouldNotStart, said());
        });
    }

    [Fact]
    public void Control_a_loopback_1_watt_the_radio_accepts_keys_its_session()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.OffAir, AudioCheckPowerModes.LowPower, lowPowerWatts: 1, loopback: true);

            Assert.True(RunArrangement(b, "ArrangeLoopbackPowerAsync", "loopback arrangement: 1 W"));
            Assert.NotNull(LoopbackClaim(b));

            Assert.True(b.Start());
            b.R.RunQueued();
            Assert.True(b.KeyWritten, "an accepted 1 W must key: " + string.Join(" / ", b.Commands));
        });
    }

    private static void AlreadyArranged(Bench b, bool ending)
    {
        Set(typeof(FlexBase), b.Rig, "_loopbackArranged", true);
        Set(typeof(FlexBase), b.Rig, "_lbArrangementRadio", b.R.Radio);
        Set(typeof(FlexBase), b.Rig, "_lbArrangementConnection", b.R.Radio.CurrentCommandConnection!);
        Set(typeof(FlexBase), b.Rig, "_lbArrangementEnding", ending ? 1 : 0);
    }

    private static void NotArranged(Bench b)
    {
        Set(typeof(FlexBase), b.Rig, "_loopbackArranged", false);
        Set(typeof(FlexBase), b.Rig, "_lbArrangementEnding", 0);
    }

    [Fact]
    public void An_arrangement_already_up_asks_for_its_1_watt_again_and_a_refusal_fails_it()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.OffAir, AudioCheckPowerModes.LowPower, lowPowerWatts: 1, loopback: true);
            AlreadyArranged(b, ending: false);
            b.Answers["transmit set rfpower=1"] = Answer.Refuse;
            try
            {
                Assert.False(RunArrangement(b, "ArrangeLoopbackAsync", null, true));
                Assert.True(b.Wrote("transmit set rfpower=1"), "the 1 W was not asked for again");
                Assert.Null(LoopbackClaim(b));

                b.Answers.Remove("transmit set rfpower=1");
                Assert.True(RunArrangement(b, "ArrangeLoopbackAsync", null, true));
                Assert.Equal(2, b.Count("transmit set rfpower=1"));
                Assert.NotNull(LoopbackClaim(b));
            }
            finally { NotArranged(b); }
        });
    }

    [Fact]
    public void An_arrangement_being_taken_down_is_not_one_to_start_on()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.OffAir, AudioCheckPowerModes.LowPower, lowPowerWatts: 1, loopback: true);
            AlreadyArranged(b, ending: true);
            try
            {
                Assert.False(RunArrangement(b, "ArrangeLoopbackAsync", null, true));
                Assert.DoesNotContain(b.Commands, c => c.StartsWith("transmit set rfpower", StringComparison.Ordinal));
            }
            finally { NotArranged(b); }
        });
    }

    // ── Repair round three (#1444), step 1: the promise, never the reading ──

    /// <summary>The operator's own Dummy Load whose zero the radio refused, and then the radio's report of 50, which the app reads.</summary>
    private static void OperatorDummyLoadReportedBackAt50(Bench b)
    {
        OperatorDummyLoadWhoseZeroWasRefused(b);
        b.RadioReports("rfpower=50");
        Set(typeof(FlexBase), b.Rig, "_XmitPower", 50);
        Assert.Equal(50, b.R.Radio.RFPower);
    }

    [Fact]
    public void Test_your_microphone_under_the_operators_dummy_load_reported_back_at_50_never_keys()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.MicTest, AudioCheckPowerModes.DummyLoad);
            OperatorDummyLoadReportedBackAt50(b);
            var said = Listen();

            Assert.False(b.Start());

            // The check asked for its promised zero, not the 50 the app read,
            // and the radio refused it again, and once more (S4): nothing keyed.
            Assert.Equal(3, b.Count(ZeroRf));
            Assert.DoesNotContain("transmit set rfpower=50", b.Commands);
            NeverKeyed(b);
            Assert.Contains(CouldNotStart, said());
            b.RunUntilNothingIsOwed();
            Assert.True(b.Rig.DummyLoadMode, "the check released the operator's own Dummy Load");
        });
    }

    [Fact]
    public void A_low_power_check_under_the_operators_dummy_load_reported_back_at_50_never_keys_above_the_cap()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.Monitor, AudioCheckPowerModes.LowPower, lowPowerWatts: 10);
            OperatorDummyLoadReportedBackAt50(b);
            var said = Listen();

            Assert.False(b.Start());

            Assert.Equal(3, b.Count(ZeroRf));   // its zero, and once more (S4)
            Assert.DoesNotContain("transmit set rfpower=50", b.Commands);
            NeverKeyed(b);
            Assert.Contains(CouldNotStart, said());
        });
    }

    [Fact]
    public void Control_under_the_operators_dummy_load_reported_back_at_50_a_zero_the_radio_accepts_keys()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.MicTest, AudioCheckPowerModes.DummyLoad);
            OperatorDummyLoadReportedBackAt50(b);
            b.Answers.Remove(ZeroRf);

            Assert.True(b.Start());

            Assert.Equal(2, b.Count(ZeroRf));
            Assert.True(b.Ptt.IsTransmitting);
            b.R.RunQueued();
            var commands = b.Commands.ToList();
            Assert.True(commands.FindIndex(c => c.StartsWith("xmit 1", StringComparison.Ordinal)) > commands.LastIndexOf(ZeroRf),
                "the key did not follow the check's own zero: " + string.Join(" / ", commands));
            Assert.Equal(0, b.R.Radio.RFPower);
            Assert.True(b.Rig.DummyLoadMode, "the operator's own Dummy Load must stay on");
        });
    }

    private static object Promise(int min, int max)
    {
        var type = typeof(FlexBase).Assembly.GetType("Radios.AudioCheckPowerPromise");
        Assert.True(type != null, "production type Radios.AudioCheckPowerPromise is missing");
        return Activator.CreateInstance(type!, min, max)!;
    }

    private static string? KeepsPromise(Bench b, object? claim, object promise)
    {
        var method = typeof(FlexBase).GetMethod("CheckPowerKeepsPromise", Any);
        Assert.True(method != null, "production member FlexBase.CheckPowerKeepsPromise is missing");
        return (string?)method!.Invoke(b.Rig, new[] { claim, promise });
    }

    [Theory]
    [InlineData(0, 10, false)]
    [InlineData(0, 0, false)]
    [InlineData(1, 1, false)]
    [InlineData(10, 50, true)]
    [InlineData(50, 50, true)]
    public void An_accepted_power_outside_the_checks_promise_holds_no_key(int min, int max, bool keeps)
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.Monitor, AudioCheckPowerModes.LowPower, lowPowerWatts: 10);
            var pending = b.Rig.CheckPowerWriteAcceptedAsync("a claim at 50", () =>
            {
                using (b.Rig.AppInitiatedSettingChanges()) b.Rig.XmitPower = 50;
            });
            Assert.True(b.RunUntil(() => pending.IsCompleted));
            Assert.True(pending.Result.Accepted);
            object? claim = Member(pending.Result, "Claim");

            string? refusal = KeepsPromise(b, claim, Promise(min, max));

            if (keeps) Assert.Null(refusal);
            else
            {
                Assert.Contains("promise", refusal);
                // Broken for good: the window's last look refuses it too.
                Assert.Contains("promise", ClaimRefusal(b, claim));
            }
            typeof(FlexBase).GetMethod("ReleaseCheckPowerClaim", Any)!.Invoke(b.Rig, new[] { claim });
        });
    }

    // ── Repair round three, step 2: every power route breaks the claim when SENT ──

    /// <summary>Wait, bounded, for <paramref name="done"/>: the queue is run by the test thread meanwhile.</summary>
    private static void WaitFor(Func<bool> done, string what)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (!done() && DateTime.UtcNow < deadline) Thread.Sleep(5);
        Assert.True(done(), what);
    }

    [Fact]
    public void A_takes_raw_restore_asked_after_admission_is_not_sent_and_the_key_goes_out_at_the_checks_power()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.MicTest, AudioCheckPowerModes.DummyLoad);
            const string restore = "transmit set rfpower=50";
            b.Answers[restore] = Answer.Hold;
            typeof(Radio).GetProperty(nameof(Radio.Serial))!.GetSetMethod(nonPublic: true)!.Invoke(b.R.Radio, new object[] { "TEST-SERIAL" });
            // The take's record, as a take writes it before changing the radio,
            // in the isolated test settings tree.
            string take = System.IO.Path.Combine(RadioConfig.AppDataRoot, "power-claim-take-" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(take);
            var snapshot = new Radios.Listenback.RadioRecoverySnapshot
            {
                Serial = "TEST-SERIAL",
                TakeDirectory = take,
                ConnectionId = b.R.Radio.CurrentCommandConnection!.Id,
                ClientHandle = b.R.Radio.ClientHandle,
            };
            snapshot.Settings.Add(new Radios.Listenback.SavedRadioSetting("rf-power", "50", restore, "transmit", "rfpower"));
            new Radios.Listenback.RadioRecoveryStore(System.IO.Path.Combine(RadioConfig.AppDataRoot, "listenback-recovery")).Save(snapshot);
            bool armed = false;
            Task<bool>? restoring = null;
            b.AtAdmission = () =>
            {
                // Past the window's last look at the claim, before the key is
                // queued: a take's raw restore of the power goes out, and the
                // radio has neither answered it nor reported the new power.
                if (armed)
                {
                    armed = false;
                    restoring = b.Rig.RestoreListenbackSnapshotAsync(snapshot, operatorApproved: true);
                    WaitFor(() => restoring.IsCompleted, "the take's restore never finished");
                }
                return true;
            };

            // Repair round eight (#1444): the check holds the transmitter from its
            // claim's opening, so this write is REFUSED and nothing that raises the
            // power goes out; the check then keys on the power it holds. Until round
            // eight it went out and broke the claim, and the check refused.
            Assert.True(b.Start(atFirstPowerWrite: () => armed = true), "the check did not key: " + string.Join(" / ", b.Commands));

            b.R.RunQueued();
            Assert.NotNull(restoring);
            Assert.False(b.Wrote(restore), "the take's raw restore went out under the check");
            Assert.Equal(0, b.R.Radio.RFPower);
            Assert.True(b.KeyWritten);
        });
    }

    [Fact]
    public void A_profile_load_asked_after_admission_is_refused_and_said_and_the_key_goes_out_at_the_checks_power()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.MicTest, AudioCheckPowerModes.DummyLoad);
            bool armed = false;
            GuardedOutcome? outcome = null;
            b.AtAdmission = () =>
            {
                // The operator loads a global profile as the key is admitted:
                // whatever it holds, it may set the power.
                if (armed)
                {
                    armed = false;
                    outcome = b.Rig.SelectProfileGuarded(new Profile_t("Contest", ProfileTypes.global, false));
                }
                return true;
            };
            var said = Listen();

            // Repair round eight (#1444): the check holds the transmitter from its
            // claim's opening, so this write is REFUSED and nothing that raises the
            // power goes out; the check then keys on the power it holds. Until round
            // eight it went out and broke the claim, and the check refused.
            Assert.True(b.Start(atFirstPowerWrite: () => armed = true), "the check did not key: " + string.Join(" / ", b.Commands));

            b.R.RunQueued();
            Assert.Equal(GuardedOutcome.Refused, outcome);
            Assert.False(b.Wrote("profile global load \"Contest\""), "the profile load went out under the check");
            Assert.True(b.KeyWritten);
            Assert.Contains(NotDuringCheck, said());
        });
    }

    [Fact]
    public void A_raw_tune_power_put_back_asked_after_admission_is_not_sent_and_the_key_goes_out_at_the_checks_power()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.MicTest, AudioCheckPowerModes.DummyLoad);
            bool armed = false;
            string? refusal = null;
            b.AtAdmission = () =>
            {
                // A raw tune power write with its reply (the check restore
                // reminder's way), sent as the key is admitted.
                if (armed)
                {
                    armed = false;
                    var send = typeof(FlexBase).GetMethod("SendRadioCommandWithReply", BindingFlags.Static | BindingFlags.NonPublic)!;
                    refusal = (string?)send.Invoke(null, new object?[] { b.R.Radio, "transmit set tunepower=10", null });
                }
                return true;
            };

            // Repair round eight (#1444): the check holds the transmitter from its
            // claim's opening, so this write is REFUSED and nothing that raises the
            // power goes out; the check then keys on the power it holds. Until round
            // eight it went out and broke the claim, and the check refused.
            Assert.True(b.Start(atFirstPowerWrite: () => armed = true), "the check did not key: " + string.Join(" / ", b.Commands));

            b.R.RunQueued();
            Assert.NotNull(refusal);
            Assert.StartsWith("an Audio Check holds the transmitter", refusal);
            Assert.False(b.Wrote("transmit set tunepower=10"), "the raw tune power went out under the check");
            Assert.True(b.KeyWritten);
        });
    }

    [Fact]
    public void Control_a_raw_command_of_another_kind_sent_after_admission_keys_as_before()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.MicTest, AudioCheckPowerModes.DummyLoad);
            bool armed = false;
            b.AtAdmission = () =>
            {
                if (armed)
                {
                    armed = false;
                    var send = typeof(FlexBase).GetMethod("SendRadioCommandWithReply", BindingFlags.Static | BindingFlags.NonPublic)!;
                    Assert.Null(send.Invoke(null, new object?[] { b.R.Radio, "transmit set mon=0", null }));
                    // And the check's own zero again: the same value it holds.
                    Assert.Null(send.Invoke(null, new object?[] { b.R.Radio, ZeroRf, null }));
                }
                return true;
            };

            Assert.True(b.Start(atFirstPowerWrite: () => armed = true));

            b.R.RunQueued();
            Assert.True(b.KeyWritten, "a command that changes no power must not stop the key: " + string.Join(" / ", b.Commands));
        });
    }

    // ── Repair round three, step 3: the claim asked again at the bytes ─────

    [Fact]
    public void A_different_power_reported_while_the_key_waits_at_the_write_gate_withholds_it_and_ends_the_check_as_a_refusal()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.MicTest, AudioCheckPowerModes.DummyLoad);
            bool reported = false;
            b.R.Transport.AtTheGate = msg =>
            {
                // The key is past every earlier look and waits at the adapter's
                // write gate: the radio reports 50 from another client then.
                if (!reported && msg.Contains("|xmit 1", StringComparison.Ordinal))
                {
                    reported = true;
                    b.RadioReports("rfpower=50");
                }
            };
            var said = Listen();

            Assert.False(b.Start());

            b.R.RunQueued();
            Assert.True(reported, "the key never reached the write gate");
            Assert.False(b.KeyWritten, "the key went out after the radio reported another power: " + string.Join(" / ", b.Commands));
            lock (b.R.Transport.Refused)
                Assert.Contains(b.R.Transport.Refused, w => w.Contains("|xmit 1", StringComparison.Ordinal));
            // Withheld, never confirmed: the check's lock let go, ended as a refusal.
            Assert.False(b.Ptt.IsTransmitting, "the check's lock was left on");
            Assert.False(b.Rig.Transmit, "the app still reads a key");
            Assert.False(b.R.Radio.Mox, "FlexLib's cache was left reading a key that never went out");
            var words = said();
            Assert.DoesNotContain("Transmitting", words);
            Assert.Contains(CouldNotStart, words);
            Assert.True(b.RunUntil(() => !b.Rig.DummyLoadMode), "the check's dummy load was not put back");
        });
    }

    [Theory]
    [InlineData(AudioCheckListenMethods.MicTest, AudioCheckPowerModes.DummyLoad)]
    [InlineData(AudioCheckListenMethods.Monitor, AudioCheckPowerModes.DummyLoad)]
    [InlineData(AudioCheckListenMethods.Monitor, AudioCheckPowerModes.LowPower)]
    public void Control_an_accepted_untouched_start_keys_and_is_confirmed_as_today(AudioCheckListenMethods method, AudioCheckPowerModes mode)
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(method, mode, lowPowerWatts: 10);
            int gates = 0;
            b.R.Transport.AtTheGate = msg => { if (msg.Contains("|xmit 1", StringComparison.Ordinal)) gates++; };
            var said = Listen();

            Assert.True(b.Start());

            Assert.True(b.KeyWritten, "an accepted start must key: " + string.Join(" / ", b.Commands));
            Assert.Equal(1, gates);
            Assert.True(b.Ptt.IsTransmitting);
            Assert.Contains("Transmitting", said());
        });
    }

    // ── Repair round seven, step 2: no tune carrier while a check holds the transmitter ──

    private static string NotDuringCheck => Lexicon.Get("audio.tune.not_during_check");

    [Fact]
    public void During_a_low_power_check_holding_MOX_Homes_tune_the_Fix_tools_tune_and_the_ATU_start_nothing_and_are_refused()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.Monitor, AudioCheckPowerModes.LowPower, lowPowerWatts: 10);
            Assert.True(b.Start(), "the low power check did not key: " + string.Join(" / ", b.Commands));
            Assert.True(b.Ptt.IsTransmitting);                                    // positive control: the check holds MOX
            Assert.True(b.Rig.CheckHoldsTransmitter);
            typeof(FlexBase).GetField("_FlexTunerType", Any)!.SetValue(b.Rig, FlexBase.FlexTunerTypes.auto);
            int from = b.Commands.Length;
            var said = Listen();

            // Home's Tune button, the menu and Ctrl+Shift+T all meet this door first.
            Assert.True(ZeroPowerDoors.RefuseTunePress(b.Rig, "the tune carrier"));
            b.Rig.TxTune = true;                                                  // and the setter refuses too
            // The ATU tune: its door, then its setter.
            ZeroPowerDoors.Forget();
            Assert.True(ZeroPowerDoors.RefuseTunerStart(b.Rig, "the antenna tuner"));
            b.Rig.FlexTunerOn = true;
            // The Fix tool's tune check.
            bool raised;
            using (TransmitKillSwitch.Arm(b.Rig, "the transmitter check"))
                raised = TransmitKillSwitch.RaiseCarrier(b.Rig, TransmitKillSwitch.Carrier.Tune);
            b.R.RunQueued();

            Assert.False(raised);
            Assert.Equal(NotDuringCheck, TransmitKillSwitch.LastRaiseRefusal);
            var after = b.Commands.Skip(from).ToArray();
            Assert.DoesNotContain("transmit tune 1", after);
            Assert.DoesNotContain("atu start", after);
            Assert.DoesNotContain(after, c => c.StartsWith("xmit 1", StringComparison.Ordinal));
            Assert.Contains(NotDuringCheck, said());
            Assert.True(b.Ptt.IsTransmitting, "the check's own key was disturbed");
        });
    }

    [Fact]
    public void Control_with_no_check_the_tune_door_lets_the_press_through_and_tune_starts()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.Monitor, AudioCheckPowerModes.LowPower, lowPowerWatts: 10);
            Assert.False(b.Rig.CheckHoldsTransmitter);
            Assert.False(ZeroPowerDoors.RefuseTunePress(b.Rig, "the tune carrier"));
            b.Rig.TxTune = true;
            b.R.RunQueued();
            Assert.Contains("transmit tune 1", b.Commands);
        });
    }

    // ── Repair round three, step 4: the radio's 0x50000043 ────────────────

    [Fact]
    public void An_already_set_answer_with_the_radios_own_report_of_the_value_counts_as_accepted()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.MicTest, AudioCheckPowerModes.DummyLoad);
            b.Answers[ZeroRf] = Answer.AlreadySetAfterReport;
            b.Answers[ZeroTune] = Answer.AlreadySetAfterReport;

            Assert.True(b.Start());

            Assert.True(b.KeyWritten, "a zero the radio reported and answered as already set must key: " + string.Join(" / ", b.Commands));
            Assert.Equal(0, b.R.Radio.RFPower);
        });
    }

    [Fact]
    public void An_already_set_answer_with_no_report_of_the_value_is_a_refusal()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.MicTest, AudioCheckPowerModes.DummyLoad);
            b.Answers[ZeroRf] = Answer.AlreadySet;
            var said = Listen();

            Assert.False(b.Start());

            NeverKeyed(b);
            Assert.Contains(CouldNotStart, said());
        });
    }

    [Fact]
    public void An_already_set_answer_with_a_report_of_another_value_is_a_refusal()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.Monitor, AudioCheckPowerModes.LowPower, lowPowerWatts: 10);
            b.Answers["transmit set rfpower=10"] = Answer.AlreadySet;
            b.R.Transport.AtTheGate = msg =>
            {
                // The radio reports its 50 again just before it answers the 10.
                if (msg.Contains("|transmit set rfpower=10", StringComparison.Ordinal)) b.RadioReports("rfpower=50");
            };
            var said = Listen();

            Assert.False(b.Start());

            NeverKeyed(b);
            Assert.Contains(CouldNotStart, said());
        });
    }

    [Fact]
    public void An_already_set_answer_is_not_accepted_on_a_reading_FlexLib_cached_before_the_radio_answered()
    {
        OnItsOwnThread(() =>
        {
            // The operator's Dummy Load whose zero the radio refused: FlexLib's
            // reading says zero, the radio never did. The check's zero is then
            // answered 0x50000043, with no report: the code and a cached reading
            // are not the radio's word.
            using var b = new Bench(AudioCheckListenMethods.MicTest, AudioCheckPowerModes.DummyLoad);
            OperatorDummyLoadWhoseZeroWasRefused(b);
            b.Answers[ZeroRf] = Answer.AlreadySet;
            var said = Listen();

            Assert.False(b.Start());

            NeverKeyed(b);
            Assert.Contains(CouldNotStart, said());
        });
    }

    // ── Repair round four (#1444): the promise is in watts ────────────────

    private static void Model(Bench b, string model) => Set(typeof(Radio), b.R.Radio, "_model", model);

    [Fact]
    public void An_Aurora_low_power_start_at_a_10_watt_cap_keys_at_setting_2_never_10()
    {
        OnItsOwnThread(() =>
        {
            // An AU-510's setting is a percentage of 500 W: setting 10 is 50 W.
            using var b = new Bench(AudioCheckListenMethods.Monitor, AudioCheckPowerModes.LowPower, lowPowerWatts: 10);
            Model(b, "AU-510");
            Assert.Equal("AU-510", b.Rig.RadioModel);

            Assert.True(b.Start());

            Assert.True(b.Wrote("transmit set rfpower=2"), "the 10 W cap must be setting 2: " + string.Join(" / ", b.Commands));
            Assert.DoesNotContain(b.Commands, c => c.StartsWith("transmit set rfpower=", StringComparison.Ordinal)
                && int.Parse(c.Substring("transmit set rfpower=".Length), System.Globalization.CultureInfo.InvariantCulture) is > 2 and < 50);
            Assert.True(b.Ptt.IsTransmitting, "an accepted cap must key");
        });
    }

    [Fact]
    public void An_Aurora_low_power_cap_under_its_5_watt_step_writes_nothing_and_keys_nothing()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.Monitor, AudioCheckPowerModes.LowPower, lowPowerWatts: 4);
            Model(b, "AU-510");
            var said = Listen();

            Assert.False(b.Start());

            NeverKeyed(b);
            Assert.DoesNotContain(b.Commands, c => c.StartsWith("transmit set rfpower", StringComparison.Ordinal));
            Assert.Contains(CouldNotStart, said());
        });
    }

    [Fact]
    public void An_Aurora_power_the_radio_accepted_at_10_does_not_keep_a_10_watt_cap()
    {
        OnItsOwnThread(() =>
        {
            // The promise is held in settings on the radio's scale: an accepted
            // 10 on an Aurora is 50 W, outside a 10 W cap (settings 0 to 2).
            using var b = new Bench(AudioCheckListenMethods.Monitor, AudioCheckPowerModes.LowPower, lowPowerWatts: 10);
            Model(b, "AU-510");
            var claim = b.Rig.CheckPowerWriteAcceptedAsync("a claim at 10", () =>
            {
                using (b.Rig.AppInitiatedSettingChanges()) b.Rig.XmitPower = 10;
            });
            Assert.True(b.RunUntil(() => claim.IsCompleted));
            var answer = claim.GetAwaiter().GetResult();
            Assert.True(answer.Accepted);
            Assert.NotNull(b.Rig.CheckPowerKeepsPromise(answer.Claim, new AudioCheckPowerPromise(0, 10)));
            b.Rig.ReleaseCheckPowerClaim(answer.Claim);
        });
    }

    [Fact]
    public void Control_a_FLEX_8600_low_power_start_at_a_10_watt_cap_keys_at_10_as_today()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.Monitor, AudioCheckPowerModes.LowPower, lowPowerWatts: 10);
            Model(b, "FLEX-8600");

            Assert.True(b.Start());

            Assert.True(b.Wrote("transmit set rfpower=10"));
            Assert.True(b.Ptt.IsTransmitting, "an accepted cap must key");
        });
    }

    [Fact]
    public void A_transverter_drive_the_operator_changes_after_admission_is_refused_and_the_key_goes_out_at_the_checks_power()
    {
        OnItsOwnThread(() =>
        {
            // A drive change is a power change (repair round four): until this,
            // the drive setter's notice had no "=", read as no power route, and
            // the key went out on a claim nothing had broken.
            using var b = new Bench(AudioCheckListenMethods.Monitor, AudioCheckPowerModes.LowPower, lowPowerWatts: 10);
            var x = new Xvtr(b.R.Radio);
            Set(typeof(Xvtr), x, "_index", 0);
            var mine = (List<Xvtr>)Get(typeof(FlexBase), b.Rig, "myXvtrs")!;
            lock (mine) mine.Add(x);
            bool armed = false;
            b.AtAdmission = () =>
            {
                // The operator's drive field, through its real setter, queued ahead of the key.
                if (armed) { armed = false; b.Rig.XvtrDrivePowerCentiDbm = 500; }
                return true;
            };

            // Repair round eight (#1444): the check holds the transmitter from its
            // claim's opening, so this write is REFUSED and nothing that raises the
            // power goes out; the check then keys on the power it holds. Until round
            // eight it went out and broke the claim, and the check refused.
            Assert.True(b.Start(atFirstPowerWrite: () => armed = true), "the check did not key: " + string.Join(" / ", b.Commands));

            b.R.RunQueued();
            Assert.DoesNotContain(b.Commands, c => c.StartsWith("xvtr set 0 max_power=", StringComparison.Ordinal));
            Assert.True(b.KeyWritten);
        });
    }

    // ── Repair round four (#1444): the radio's own word, never a cache notification ──

    [Fact]
    public void An_already_set_answer_is_not_accepted_on_a_cache_notification_from_the_apps_own_setter()
    {
        OnItsOwnThread(() =>
        {
            // Codex's seventh recheck: the check's zero is held; the same zero
            // goes out through the ordinary setter, whose FlexLib setter caches
            // zero and raises RFPower; then the check's zero is answered
            // 0x50000043 with no status from the radio for either write.
            using var b = new Bench(AudioCheckListenMethods.MicTest, AudioCheckPowerModes.DummyLoad);
            b.Answers[ZeroRf] = Answer.Hold;
            b.Answers[ZeroTune] = Answer.Hold;
            var said = Listen();

            Assert.False(b.Start(whileWaiting: () =>
            {
                b.R.RunQueued();
                using (b.Rig.AppInitiatedSettingChanges()) b.Rig.XmitPower = 0;
                b.R.RunQueued();
                b.R.Radio.RFPower = 0;   // FlexLib's optimistic setter: caches and notifies, no radio involved
                Assert.Equal(0, b.R.Radio.RFPower);
                int rf, tune;
                lock (b.Held)
                {
                    rf = b.Held.FindIndex(h => h.Command == ZeroRf);
                    tune = b.Held.FindIndex(h => h.Command == ZeroTune);
                }
                Assert.True(rf >= 0 && tune >= 0, "the check's own zeros were not both held");
                // The check's own first zero: "already set", with no status; its tune zero accepted.
                b.AnswerHeld(rf, AlreadySetCode);
                b.AnswerHeld(tune, 0);
            }));

            NeverKeyed(b);
            Assert.Contains(CouldNotStart, said());
        });
    }

    [Fact]
    public void Control_an_already_set_answer_after_the_radios_own_report_on_the_transport_keys()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.MicTest, AudioCheckPowerModes.DummyLoad);
            b.Answers[ZeroRf] = Answer.AlreadySetAfterReport;

            Assert.True(b.Start());

            Assert.True(b.Ptt.IsTransmitting, "the radio's own report of the zero, then 0x50000043, must key as round three keyed");
        });
    }

    [Fact]
    public void A_report_on_the_transport_alone_breaks_an_accepted_raw_claim()
    {
        OnItsOwnThread(() =>
        {
            // The radio's word is the status line on the transport (repair round
            // four). Delivered there alone, with FlexLib's parser left out, so the
            // claim's own reading of the radio is what is shown: FlexLib raises
            // RFPower on every rfpower status, so in production its notification
            // arrives too, just before, and can only break the claim as well.
            using var b = new Bench(AudioCheckListenMethods.Monitor, AudioCheckPowerModes.LowPower);
            var claim = AcceptedRawClaim(b);
            Assert.Null(b.Rig.CheckPowerClaimRefusal(claim));

            b.R.Transport.Deliver("S0|transmit rfpower=50");

            Assert.NotNull(b.Rig.CheckPowerClaimRefusal(claim));
            b.Rig.ReleaseCheckPowerClaim(claim);
        });
    }

    [Fact]
    public void Control_a_report_of_the_held_value_or_of_a_bands_memory_leaves_the_claim_standing()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.Monitor, AudioCheckPowerModes.LowPower);
            var claim = AcceptedRawClaim(b);

            b.R.Transport.Deliver("S0|transmit rfpower=1");
            b.R.Transport.Deliver("S0|transmit band 3 rfpower=50");

            Assert.Null(b.Rig.CheckPowerClaimRefusal(claim));
            b.Rig.ReleaseCheckPowerClaim(claim);
        });
    }

    // ── Repair round five (#1444, #1419): "Transmitting" on the radio's word ──

    /// <summary>
    /// The confirmation bound, short for a test (the production bound is
    /// 3 s), and what the check said, wrote and left keyed once its start ended.
    /// </summary>
    private static void ShortConfirmation(Bench b, int ms = 400)
    {
        var wait = typeof(FlexBase).GetProperty("CheckKeyConfirmWait", Any);
        Assert.True(wait != null, "production member FlexBase.CheckKeyConfirmWait is missing");
        wait!.SetValue(b.Rig, TimeSpan.FromMilliseconds(ms));
    }

    /// <summary>The key went out, the radio did not take it, and the check refused: no "Transmitting", its OFF written after its ON, nothing left keyed.</summary>
    private static void RefusedAfterTheKey(Bench b, List<string> said)
    {
        b.R.RunQueued();
        Assert.True(b.KeyWritten, "positive control: the check's key was not written");
        Assert.DoesNotContain("Transmitting", said);
        Assert.Contains(CouldNotStart, said);
        var commands = b.Commands.ToList();
        int on = commands.FindIndex(c => c == "xmit 1");
        int off = commands.FindLastIndex(c => c == "xmit 0");
        Assert.True(off > on, "the check's OFF was not forced after its key: " + string.Join(" / ", commands));
        Assert.False(b.Ptt.IsTransmitting, "the check's lock was left on");
    }

    [Theory]
    [InlineData(AudioCheckListenMethods.Monitor, AudioCheckPowerModes.LowPower)]
    [InlineData(AudioCheckListenMethods.MicTest, AudioCheckPowerModes.DummyLoad)]
    public void A_key_the_radio_answers_with_a_refusal_is_never_confirmed_and_its_off_is_forced(
        AudioCheckListenMethods method, AudioCheckPowerModes mode)
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(method, mode);
            b.Answers["xmit 1"] = Answer.Refuse;
            var said = Listen();
            var clock = System.Diagnostics.Stopwatch.StartNew();

            Assert.False(b.Start());

            // On the answer itself, not at the 3 s bound.
            Assert.True(clock.ElapsedMilliseconds < 2000, "the refusal waited for the bound: " + clock.ElapsedMilliseconds + " ms");
            RefusedAfterTheKey(b, said());
        });
    }

    [Fact]
    public void A_refused_key_stays_refused_whatever_the_radio_reports_after_it()
    {
        OnItsOwnThread(() =>
        {
            // The ruling: a non-zero answer to the check's xmit 1 is a refusal.
            // A TRANSMITTING report after it (another key's, in flight) does not
            // turn it into a confirmation.
            using var b = new Bench(AudioCheckListenMethods.Monitor, AudioCheckPowerModes.LowPower);
            b.Answers["xmit 1"] = Answer.Refuse;
            var respond = b.R.Transport.AfterWrite;
            b.R.Transport.AfterWrite = msg =>
            {
                respond?.Invoke(msg);
                if (msg.Contains("|xmit 1", StringComparison.Ordinal)) b.R.Transport.Deliver("S0|interlock state=TRANSMITTING " + b.OurSoftwareKey);
            };
            var said = Listen();

            Assert.False(b.Start());

            RefusedAfterTheKey(b, said());
        });
    }

    [Fact]
    public void A_key_the_radio_never_reports_transmitting_is_refused_at_the_bound()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.Monitor, AudioCheckPowerModes.LowPower);
            ShortConfirmation(b);
            b.RadioKeys = null;   // answered 0, and no report at all
            var said = Listen();

            Assert.False(b.Start());

            RefusedAfterTheKey(b, said());
        });
    }

    [Fact]
    public void PTT_REQUESTED_alone_does_not_confirm_the_key()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.Monitor, AudioCheckPowerModes.LowPower);
            ShortConfirmation(b);
            bool moxRose = false;
            b.RadioKeys = () => { b.R.Interlock(InterlockState.PTTRequested); moxRose = b.R.Radio.Mox; };
            var said = Listen();

            Assert.False(b.Start());

            Assert.True(moxRose, "positive control: FlexLib's Mox rose on the request");
            RefusedAfterTheKey(b, said());
        });
    }

    [Fact]
    public void Another_clients_TRANSMITTING_does_not_confirm_the_checks_key()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.Monitor, AudioCheckPowerModes.LowPower);
            ShortConfirmation(b);
            b.RadioKeys = () => b.R.Transport.Deliver("S0|interlock state=TRANSMITTING source=SW tx_client_handle=0x7E57C11E");
            var said = Listen();

            Assert.False(b.Start());

            RefusedAfterTheKey(b, said());
        });
    }

    /// <summary>
    /// Repair round seven, step 3: only the software key's own report confirms
    /// the check's key. A hardware PTT (the rear RCA, the microphone) or a tune
    /// carrier transmitting after our xmit 1 is not our key on the air, whatever
    /// handle it names, and a TRANSMITTING line with no source says nothing
    /// about what keyed. Each is refused at the bound, its OFF forced.
    /// </summary>
    [Theory]
    [InlineData("source=RCA tx_client_handle=0x00000000")]
    [InlineData("source=RCA")]
    [InlineData("source=MIC tx_client_handle=OURS")]
    [InlineData("source=TUNE tx_client_handle=OURS")]
    [InlineData("source=ACC tx_client_handle=OURS")]
    [InlineData("source=RCA,SW tx_client_handle=OURS")]
    [InlineData("tx_client_handle=OURS")]
    [InlineData("")]
    public void A_TRANSMITTING_not_keyed_by_the_software_key_does_not_confirm_the_checks_key(string fields)
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.Monitor, AudioCheckPowerModes.LowPower);
            ShortConfirmation(b);
            string ours = ((uint)typeof(FlexBase).GetField("clientHandle", Any)!.GetValue(b.Rig)!).ToString("X8");
            b.RadioKeys = () => b.R.Interlock(InterlockState.Transmitting, fields.Replace("OURS", "0x" + ours));
            var said = Listen();

            Assert.False(b.Start(), "the check's key was confirmed on a report that was not its own: " + fields);

            RefusedAfterTheKey(b, said());
        });
    }

    [Fact]
    public void Control_a_TRANSMITTING_keyed_by_the_software_key_naming_this_client_confirms_it()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.Monitor, AudioCheckPowerModes.LowPower);
            ShortConfirmation(b);
            b.RadioKeys = () => b.R.Interlock(InterlockState.Transmitting, b.OurSoftwareKey);
            var said = Listen();

            Assert.True(b.Start(), "our own software key's report did not confirm it: " + string.Join(" / ", b.Commands));
            Assert.Contains("Transmitting", said());
        });
    }

    [Fact]
    public void A_TRANSMITTING_reported_before_the_key_went_out_does_not_confirm_it()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.Monitor, AudioCheckPowerModes.LowPower);
            ShortConfirmation(b);
            b.RadioKeys = null;
            // A transmission reported before this start (another key, long over).
            b.R.Transport.Deliver("S0|interlock state=TRANSMITTING " + b.OurSoftwareKey);
            b.R.Transport.Deliver("S0|interlock state=READY");
            var said = Listen();

            Assert.False(b.Start());

            RefusedAfterTheKey(b, said());
        });
    }

    [Theory]
    [InlineData(AudioCheckListenMethods.Monitor, AudioCheckPowerModes.LowPower)]
    [InlineData(AudioCheckListenMethods.MicTest, AudioCheckPowerModes.DummyLoad)]
    [InlineData(AudioCheckListenMethods.Monitor, AudioCheckPowerModes.DummyLoad)]
    public void Control_an_accepted_untouched_8600_start_says_Transmitting_only_after_the_radio_reports_it(
        AudioCheckListenMethods method, AudioCheckPowerModes mode)
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(method, mode);
            var said = Listen();
            bool saidBeforeReport = true;
            b.RadioKeys = () =>
            {
                saidBeforeReport = said().Contains("Transmitting");
                b.R.Transport.Deliver("S0|interlock state=TRANSMITTING source=SW tx_client_handle=0x"
                    + ((uint)typeof(FlexBase).GetField("clientHandle", Any)!.GetValue(b.Rig)!).ToString("X8"));
            };

            Assert.True(b.Start(), "an accepted, untouched start did not key: " + string.Join(" / ", b.Commands));

            Assert.False(saidBeforeReport, "\"Transmitting\" was said before the radio reported transmitting");
            Assert.Contains("Transmitting", said());
        });
    }

    // ── Repair round five: round four's rollback guards, each pinned ──────

    private static void KeyingChangedDuringTheWait(Bench b)
    {
        var keyings = typeof(PttSafetyController).GetProperty("Keyings", Any)!;
        keyings.SetValue(b.Ptt, b.Ptt.Keyings + 1);
    }

    [Fact]
    public void A_refusal_after_a_lock_made_during_the_wait_leaves_the_controllers_settings_to_that_lock()
    {
        OnItsOwnThread(() =>
        {
            // Codex's eighth recheck: the rollback cleared the controller's
            // shared settings while its start was still the window's, although
            // the keying was no longer the check's. A lock made during the wait
            // owns them now.
            using var b = new Bench(AudioCheckListenMethods.Monitor, AudioCheckPowerModes.LowPower);
            ShortConfirmation(b);
            b.RadioKeys = () =>
            {
                KeyingChangedDuringTheWait(b);
                b.Ptt.SessionTimeoutOverrideSeconds = 777;
                b.Ptt.PlannedStopSeconds = 99;
            };

            Assert.False(b.Start());

            Assert.Equal(777, b.Ptt.SessionTimeoutOverrideSeconds);
            Assert.Equal(99, b.Ptt.PlannedStopSeconds);
            Assert.True(b.Ptt.IsTransmitting, "the check let go of a keying that was no longer its own");
        });
    }

    [Fact]
    public void Control_a_refusal_whose_keying_is_still_the_checks_clears_the_checks_own_settings()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.Monitor, AudioCheckPowerModes.LowPower);
            ShortConfirmation(b);
            b.RadioKeys = null;

            Assert.False(b.Start());

            Assert.Null(b.Ptt.SessionTimeoutOverrideSeconds);
            Assert.Null(b.Ptt.PlannedStopSeconds);
            Assert.False(b.Ptt.AudioCheckNarration);
            Assert.False(b.Ptt.IsTransmitting);
        });
    }

    [Fact]
    public void A_refusal_after_the_controller_moved_to_another_rig_does_not_unkey_it()
    {
        OnItsOwnThread(() =>
        {
            // Round four's KeysRadio guard: a controller that keys another radio
            // now is not this check's to unkey.
            using var b = new Bench(AudioCheckListenMethods.Monitor, AudioCheckPowerModes.LowPower);
            ShortConfirmation(b);
            b.RadioKeys = () => b.ControllerRig = () => null;

            Assert.False(b.Start());

            Assert.True(b.Ptt.IsTransmitting, "the check unkeyed a controller that no longer keys its radio");
        });
    }

    [Fact]
    public void A_refusal_after_the_window_closed_during_the_wait_says_nothing()
    {
        OnItsOwnThread(() =>
        {
            // Round four's start check: nobody is there to tell.
            using var b = new Bench(AudioCheckListenMethods.Monitor, AudioCheckPowerModes.LowPower);
            ShortConfirmation(b);
            b.RadioKeys = () => Set(typeof(CheckYourAudioDialog), b.Dialog, "_iqClosing", true);
            var said = Listen();

            Assert.False(b.Start());

            Assert.True(b.KeyWritten, "positive control: the key went out");
            Assert.DoesNotContain(CouldNotStart, said());
            Assert.DoesNotContain("Transmitting", said());
        });
    }

    [Fact]
    public void A_refused_key_leaves_the_split_notice_owed_and_a_confirmed_one_commits_it()
    {
        foreach (bool confirmed in new[] { false, true })
        {
            OnItsOwnThread(() =>
            {
                // Round four's notice guard: the transmit slice notice is committed
                // as keyed only once the key is confirmed, so a key the radio did not
                // take leaves the split's sentence owed and the next key still says it.
                using var b = new Bench(AudioCheckListenMethods.Monitor, AudioCheckPowerModes.LowPower);
                ShortConfirmation(b);
                if (!confirmed) b.RadioKeys = null;
                var noticeType = typeof(FlexBase).Assembly.GetType("Radios.TransmitSliceNotice+Notice", throwOnError: true)!;
                object notice = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(noticeType);
                Set(typeof(CheckYourAudioDialog), b.Dialog, "_transmitSliceNotice", notice);

                Assert.Equal(confirmed, b.Start());

                object? owed = Get(typeof(CheckYourAudioDialog), b.Dialog, "_transmitSliceNotice");
                if (confirmed) Assert.Null(owed);
                else Assert.Same(notice, owed);
            });
        }
    }

    /// <summary>
    /// The off-air take's claim as its arrangement leaves it once the radio has
    /// accepted the raw 1 W: opened before the write, marked at its send, then
    /// armed (repair round five folded round four's <c>OpenAcceptedRawPowerClaim</c>
    /// into the arrangement, so its steps are taken here in the same order).
    /// </summary>
    private static CheckPowerClaim AcceptedRawClaim(Bench b)
    {
        var ctor = typeof(CheckPowerClaim).GetConstructor(Any, new[] { typeof(FlexBase), typeof(Radio), typeof(object), typeof(string) });
        var sent = typeof(CheckPowerClaim).GetMethod("OwnPowerSent", Any);
        var arm = typeof(CheckPowerClaim).GetMethod("Arm", Any);
        Assert.True(ctor != null && sent != null && arm != null, "production members of CheckPowerClaim are missing");
        var claim = (CheckPowerClaim)ctor!.Invoke(new object?[] { b.Rig, b.R.Radio, b.R.Radio.CurrentCommandConnection, "off-air take: 1 W" });
        sent!.Invoke(claim, new object[] { 1 });
        arm!.Invoke(claim, new object[] { false });
        return claim;
    }

    // ── Repair round four (#1444): a withheld key leaves no trace ─────────

    /// <summary>
    /// FlexLib's Mox notification through the PRODUCTION handler, as a
    /// connected rig is wired (<c>radioPropertyChangedHandler</c>, case "Mox",
    /// which calls <c>noteRadioMox</c>), and every TransmitChange the rig
    /// raises, in order. Only the Mox notification is passed on, so the bench's
    /// other planted readings are left as they were.
    /// </summary>
    private static List<bool> WireTheMoxBridge(Bench b)
    {
        var bindingFor = typeof(FlexBase).GetMethod("BindingFor", Any);
        var handler = typeof(FlexBase).GetMethod("radioPropertyChangedHandler", Any);
        Assert.True(bindingFor != null && handler != null, "production members FlexBase.BindingFor and radioPropertyChangedHandler are missing");
        object binding = bindingFor!.Invoke(b.Rig, new object[] { b.R.Radio })!;
        b.R.Radio.PropertyChanged += (sender, e) =>
        {
            if (e.PropertyName == "Mox") handler!.Invoke(b.Rig, new object[] { sender!, e, binding });
        };
        var edges = new List<bool>();
        b.Rig.TransmitChange += (_, on) => { lock (edges) edges.Add(on); };
        return edges;
    }

    [Fact]
    public void A_key_withheld_at_the_bytes_raises_no_transmit_edge_through_the_real_Mox_bridge()
    {
        OnItsOwnThread(() =>
        {
            // Codex's seventh recheck: withheld inside FlexLib's Mox setter, the
            // key still cached Mox and announced it, so the rig raised a rising
            // TransmitChange for a key that never went out.
            using var b = new Bench(AudioCheckListenMethods.MicTest, AudioCheckPowerModes.DummyLoad);
            var edges = WireTheMoxBridge(b);
            bool reported = false;
            b.R.Transport.AtTheGate = msg =>
            {
                if (!reported && msg.Contains("|xmit 1", StringComparison.Ordinal))
                {
                    reported = true;
                    b.RadioReports("rfpower=50");
                }
            };

            Assert.False(b.Start());
            b.R.RunQueued();

            Assert.True(reported, "the key never reached the write gate");
            Assert.False(b.KeyWritten);
            lock (edges) Assert.DoesNotContain(true, edges);
            Assert.False(b.Rig.Transmit);
            Assert.False(b.R.Radio.Mox);
        });
    }

    [Fact]
    public void A_written_check_key_rises_only_on_the_radios_own_interlock_report()
    {
        OnItsOwnThread(() =>
        {
            // The raw key raises nothing by itself; the radio's report that it
            // transmits raises FlexLib's Mox, and with it the rig's edge.
            using var b = new Bench(AudioCheckListenMethods.MicTest, AudioCheckPowerModes.DummyLoad);
            var edges = WireTheMoxBridge(b);
            // The radio answers the key, and only then reports it transmitting
            // (repair round five: the check's start now waits for that report).
            int edgesBeforeReport = -1;
            b.RadioKeys = () =>
            {
                lock (edges) edgesBeforeReport = edges.Count;
                b.R.Interlock(InterlockState.Transmitting, b.OurSoftwareKey);
            };

            Assert.True(b.Start());
            b.R.RunQueued();

            Assert.True(b.KeyWritten, "the check's key was not written");
            Assert.Equal(0, edgesBeforeReport);
            Assert.True(b.R.Radio.Mox, "the radio's report did not raise FlexLib's Mox");
            lock (edges) Assert.Equal(new[] { true }, edges);
            Assert.True(b.Rig.Transmit);
        });
    }

    [Fact]
    public void A_key_the_check_stopped_waiting_for_is_never_written_after_its_refusal()
    {
        OnItsOwnThread(() =>
        {
            // Codex's seventh recheck: the operator's Dummy Load already engaged,
            // so no put-back of the check's breaks its claim, and the write gate
            // held past the wait. The key went out after the refusal was said.
            using var b = new Bench(AudioCheckListenMethods.MicTest, AudioCheckPowerModes.DummyLoad);
            using (b.Rig.OperatorChoseThisChange()) b.Rig.DummyLoadMode = true;
            b.R.RunQueued();
            Assert.True(b.Rig.DummyLoadMode, "the operator's Dummy Load did not engage");
            Set(typeof(FlexBase), b.Rig, "_XmitPower", 0);
            Set(typeof(FlexBase), b.Rig, "_TunePower", 0);
            var wait = typeof(FlexBase).GetProperty("CheckKeySettleWait", Any);
            Assert.True(wait != null, "production member FlexBase.CheckKeySettleWait is missing");
            wait!.SetValue(b.Rig, TimeSpan.FromMilliseconds(300));
            bool held = false;
            b.R.Transport.AtTheGate = msg =>
            {
                // Past every earlier look, held at the adapter's write gate well past the wait.
                if (!held && msg.Contains("|xmit 1", StringComparison.Ordinal)) { held = true; Thread.Sleep(1500); }
            };
            var said = Listen();

            Assert.False(b.Start());
            b.R.RunQueued();

            Assert.True(held, "the key never reached the write gate");
            Assert.False(b.KeyWritten, "the key went out after the check refused: " + string.Join(" / ", b.Commands));
            lock (b.R.Transport.Refused)
                Assert.Contains(b.R.Transport.Refused, w => w.Contains("|xmit 1", StringComparison.Ordinal));
            Assert.False(b.Ptt.IsTransmitting, "the check's lock was left on");
            Assert.Contains(CouldNotStart, said());
        });
    }

    // ── Repair round six (#1444), S4: the zero asked once more ─────────────

    /// <summary>
    /// The radio answers the check's first zero as <see cref="Bench.Answers"/>
    /// says (refused), and every zero after it as accepted.
    /// </summary>
    private static void AcceptFromTheChecksSecondZero(Bench b)
    {
        var prior = b.R.Transport.AfterWrite;
        int before = b.Count(ZeroRf);
        b.R.Transport.AfterWrite = written =>
        {
            prior?.Invoke(written);
            if (written.Contains("|" + ZeroRf, StringComparison.Ordinal) && b.Count(ZeroRf) == before + 1)
                b.Answers.Remove(ZeroRf);
        };
    }

    [Fact]
    public void Under_the_operators_dummy_load_a_zero_refused_once_and_accepted_when_asked_again_keys()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.MicTest, AudioCheckPowerModes.DummyLoad);
            OperatorDummyLoadWhoseZeroWasRefused(b);
            AcceptFromTheChecksSecondZero(b);

            Assert.True(b.Start());

            // The operator's own zero, the check's refused one, and the one more,
            // written although the app's reading was already zero.
            Assert.Equal(3, b.Count(ZeroRf));
            Assert.True(b.Ptt.IsTransmitting, "the zero accepted on the second asking must key");
            var commands = b.Commands.ToList();
            Assert.True(commands.FindIndex(c => c.StartsWith("xmit 1", StringComparison.Ordinal)) > commands.LastIndexOf(ZeroRf),
                "the key did not follow the accepted zero: " + string.Join(" / ", commands));
            Assert.True(b.Rig.DummyLoadMode, "the operator's own Dummy Load must stay on");
        });
    }

    [Fact]
    public void Under_the_operators_dummy_load_a_zero_refused_twice_keys_nothing_puts_nothing_back_and_traces_the_reason()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.MicTest, AudioCheckPowerModes.DummyLoad);
            OperatorDummyLoadReportedBackAt50(b);
            // And says so again during this start, as it refuses each zero
            // (repair round seven: only a report under this start is the reason).
            int startedAt = b.Count(ZeroRf);
            var prior = b.R.Transport.AfterWrite;
            b.R.Transport.AfterWrite = written =>
            {
                prior?.Invoke(written);
                if (written.Contains("|" + ZeroRf, StringComparison.Ordinal) && b.Count(ZeroRf) > startedAt)
                    b.RadioReports("rfpower=50");
            };
            var said = Listen();
            var trace = new CapturingTrace();
            int before = b.Commands.Length;

            bool started;
            using (trace.Listening()) started = b.Start();

            Assert.False(started);
            // Asked exactly once more, and never a third time.
            Assert.Equal(3, b.Count(ZeroRf));
            NeverKeyed(b);
            Assert.Contains(CouldNotStart, said());
            // The reason rests on the radio's report of 50, not on the cache.
            Assert.Contains(trace.Lines, l => l.Contains("reason dummy-load-on-radio-reports-power", StringComparison.Ordinal)
                && l.Contains("transmit power 50", StringComparison.Ordinal));
            b.RunUntilNothingIsOwed();
            Assert.True(b.Rig.DummyLoadMode, "the check released the operator's own Dummy Load");
            // Nothing put back: after the start, no power but the check's own zero went out.
            Assert.DoesNotContain(b.Commands.Skip(before), c => c.StartsWith("transmit set", StringComparison.Ordinal) && c != ZeroRf);
        });
    }

    [Fact]
    public void Refused_twice_with_no_report_of_power_from_the_radio_traces_no_reason()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.MicTest, AudioCheckPowerModes.DummyLoad);
            OperatorDummyLoadWhoseZeroWasRefused(b);
            // FlexLib's cache reads 50, but the radio has reported nothing on the
            // transport: the cache is not the radio's word.
            Set(typeof(Radio), b.R.Radio, "_rfPower", 50);
            Assert.Equal(50, b.R.Radio.RFPower);
            var trace = new CapturingTrace();

            bool started;
            using (trace.Listening()) started = b.Start();

            Assert.False(started);
            Assert.Equal(3, b.Count(ZeroRf));
            NeverKeyed(b);
            // Only the cache says anything about the power here, and it is not the radio's word.
            Assert.DoesNotContain(trace.Lines, l => l.Contains("reason dummy-load-on-radio-reports-power", StringComparison.Ordinal));
        });
    }

    /// <remarks>
    /// Repair round eight (#1444): only a change the RADIO reports can still
    /// come between the tries. Every change this app would make there (the
    /// operator's power or tune power, a Dummy Load release, a noticed raw
    /// restore or route command) is refused by the hold from the first zero's
    /// claim on, so nothing changed and the second zero is asked, accepted and
    /// keyed: <see cref="A_change_this_app_would_make_around_the_first_refusal_is_refused_and_the_second_zero_keys"/>.
    /// </remarks>
    [Theory]
    [InlineData("radio report")]
    [InlineData("radio tune report")]       // repair round seven
    public void A_power_change_or_a_release_around_the_first_refusal_is_never_followed_by_a_second_zero(string change)
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.MicTest, AudioCheckPowerModes.DummyLoad);
            OperatorDummyLoadWhoseZeroWasRefused(b);
            AcceptFromTheChecksSecondZero(b);   // a second zero, if one were asked, would be accepted and key
            var said = Listen();

            bool started = b.Start(atFirstPowerWrite: () =>
            {
                switch (change)
                {
                    case "operator power":
                        using (b.Rig.OperatorChoseThisChange()) b.Rig.XmitPower = 30;
                        break;
                    case "operator tune power":
                        using (b.Rig.OperatorChoseThisChange()) b.Rig.TunePower = 5;
                        break;
                    case "radio report":
                        b.RadioReports("rfpower=40");
                        b.RadioReports("rfpower=30");
                        break;
                    case "release and engage":
                        using (b.Rig.OperatorChoseThisChange()) b.Rig.DummyLoadMode = false;
                        using (b.Rig.OperatorChoseThisChange()) b.Rig.DummyLoadMode = true;
                        break;
                    case "release":
                        using (b.Rig.OperatorChoseThisChange()) b.Rig.DummyLoadMode = false;
                        break;
                    case "radio tune report":
                        b.RadioReports("tunepower=10");
                        b.RadioReports("tunepower=5");
                        break;
                    case "noticed raw restore":
                        NoticedRawSend(b, "transmit set tunepower=10");
                        break;
                    case "noticed route command":
                        NoticedRawSend(b, "slice set 0 txant=ANT2");
                        break;
                }
            });

            Assert.False(started);
            Assert.False(b.Ptt.IsTransmitting, "the check keyed");
            Assert.DoesNotContain(b.Commands, c => c.StartsWith("xmit 1", StringComparison.Ordinal));
            // The operator's own zero and the check's first; no second asking of the check's.
            int engageZero = change == "release and engage" ? 1 : 0;
            Assert.Equal(2 + engageZero, b.Count(ZeroRf));
            Assert.Contains(CouldNotStart, said());
        });
    }

    [Theory]
    [InlineData("operator power", "transmit set rfpower=30")]
    [InlineData("operator tune power", "transmit set tunepower=5")]
    [InlineData("release and engage", "transmit set rfpower=50")]
    [InlineData("release", "transmit set rfpower=50")]
    [InlineData("noticed raw restore", "transmit set tunepower=10")]
    [InlineData("noticed route command", "slice set 0 txant=ANT2")]
    public void A_change_this_app_would_make_around_the_first_refusal_is_refused_and_the_second_zero_keys(string change, string command)
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.MicTest, AudioCheckPowerModes.DummyLoad);
            OperatorDummyLoadWhoseZeroWasRefused(b);
            AcceptFromTheChecksSecondZero(b);
            bool made = false;

            bool started = b.Start(atFirstPowerWrite: () =>
            {
                made = true;
                switch (change)
                {
                    case "operator power":
                        using (b.Rig.OperatorChoseThisChange()) b.Rig.XmitPower = 30;
                        break;
                    case "operator tune power":
                        using (b.Rig.OperatorChoseThisChange()) b.Rig.TunePower = 5;
                        break;
                    case "release and engage":
                        using (b.Rig.OperatorChoseThisChange()) b.Rig.DummyLoadMode = false;
                        using (b.Rig.OperatorChoseThisChange()) b.Rig.DummyLoadMode = true;
                        break;
                    case "release":
                        using (b.Rig.OperatorChoseThisChange()) b.Rig.DummyLoadMode = false;
                        break;
                    case "noticed raw restore":
                        NoticedRawSend(b, "transmit set tunepower=10");
                        break;
                    case "noticed route command":
                        NoticedRawSend(b, "slice set 0 txant=ANT2");
                        break;
                }
            });

            Assert.True(made, "positive control: the change was asked");
            Assert.DoesNotContain(command, b.Commands);
            Assert.True(b.Rig.DummyLoadMode, "the operator's Dummy Load was released under the check");
            Assert.True(started, "the check did not key on its second zero: " + string.Join(" / ", b.Commands));
            Assert.Equal(3, b.Count(ZeroRf));   // the operator's, the check's first, and its second
            Assert.True(b.KeyWritten);
        });
    }

    /// <summary>A raw command sent on the noticed, reply-bearing path, as a take's raw restore sends it.</summary>
    private static void NoticedRawSend(Bench b, string command)
    {
        var send = typeof(FlexBase).GetMethod("SendReplyCommandNoticed", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.True(send != null, "production member FlexBase.SendReplyCommandNoticed is missing");
        send!.Invoke(null, new object?[] { b.R.Radio, (ReplyHandler)((_, _, _) => { }), command, "a take's raw restore", true });
    }

    /// <summary>The rig's S4 zero, called as the check calls it, with the radio's queue run by hand.</summary>
    private static CheckPowerWriteAnswer RunZero(Bench b, Func<bool> stillThisStart)
    {
        var task = b.Rig.CheckZeroUnderOperatorsDummyLoadAsync("audio check: dummy load", stillThisStart);
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(15);
        while (!task.IsCompleted && DateTime.UtcNow < deadline) { b.R.RunQueued(); Thread.Sleep(10); }
        Assert.True(task.IsCompleted, "the zero did not finish");
        return task.GetAwaiter().GetResult();
    }

    [Fact]
    public void The_second_zeros_claim_is_open_before_the_last_look_so_nothing_falls_between_them()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.MicTest, AudioCheckPowerModes.DummyLoad);
            OperatorDummyLoadWhoseZeroWasRefused(b);
            AcceptFromTheChecksSecondZero(b);
            bool claimOpenAtTheLook = false;
            int looks = 0;
            var answer = RunZero(b, () =>
            {
                looks++;
                claimOpenAtTheLook = b.Rig.CheckHoldsTransmitter;
                return true;
            });
            Assert.Equal(1, looks);                                  // positive control: the look was made
            Assert.True(claimOpenAtTheLook, "the second try's claim was not open at the last look, so a change could fall between them");
            Assert.True(answer.Accepted, "positive control: the second zero was accepted");
            b.Rig.ReleaseCheckPowerClaim(answer.Claim);
        });
    }

    [Fact]
    public void Refused_twice_the_reason_is_never_read_from_a_power_the_radio_reported_before_this_start()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.MicTest, AudioCheckPowerModes.DummyLoad);
            OperatorDummyLoadReportedBackAt50(b);                     // reported before the start, never during it
            var trace = new CapturingTrace();

            bool started;
            using (trace.Listening()) started = b.Start();

            Assert.False(started);
            Assert.Equal(3, b.Count(ZeroRf));                          // positive control: refused twice
            NeverKeyed(b);
            Assert.DoesNotContain(trace.Lines, l => l.Contains("reason dummy-load-on-radio-reports-power", StringComparison.Ordinal));
        });
    }

    /// <summary>
    /// The trace lines written while listening, at Info and above: the direct
    /// ones, and the deferred ones, which every line of the command worker is
    /// (#1486) and which never reach a listener.
    /// </summary>
    private sealed class CapturingTrace : System.Diagnostics.TraceListener
    {
        private readonly List<string> _lines = new();
        public List<string> Lines { get { lock (_lines) return _lines.ToList(); } }
        public override void Write(string? message) { lock (_lines) _lines.Add(message ?? ""); }
        public override void WriteLine(string? message) { lock (_lines) _lines.Add(message ?? ""); }

        public IDisposable Listening()
        {
            bool on = JJTrace.Tracing.On;
            var level = JJTrace.Tracing.TheSwitch.Level;
            System.Diagnostics.Trace.Listeners.Add(this);
            var probe = typeof(JJTrace.Tracing).GetField("DeferredLineProbeForTests", BindingFlags.Static | BindingFlags.NonPublic)!;
            object? probeWas = probe.GetValue(null);
            probe.SetValue(null, (Action<string>)(s => WriteLine(s)));
            JJTrace.Tracing.On = true;
            JJTrace.Tracing.TheSwitch.Level = System.Diagnostics.TraceLevel.Info;
            return new Undo(() =>
            {
                System.Diagnostics.Trace.Listeners.Remove(this);
                probe.SetValue(null, probeWas);
                JJTrace.Tracing.TheSwitch.Level = level;
                JJTrace.Tracing.On = on;
            });
        }

        private sealed class Undo : IDisposable
        {
            private readonly Action _undo;
            public Undo(Action undo) => _undo = undo;
            public void Dispose() => _undo();
        }
    }
}
