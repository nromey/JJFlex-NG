using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using Flex.Smoothlake.FlexLib;
using JJFlexWpf.Controls;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Radios.StationConnect;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// #1429, the steps 6 to 8 repair round, repair 1 (the entry check's
/// blockers 1 and 2): every door that tunes moves the slice it shows. The
/// Ctrl+F box, the Logging pane's two chords and Home's Band field show the
/// RECEIVE slice, so with a split on and T showing the transmit frequency they
/// still move the receive slice. Until this round step 6 sent all of them
/// through the shown frequency, which then was the transmit slice's.
/// </summary>
/// <remarks>
/// <para><b>Windowless, proved:</b> an MTA thread
/// (<see cref="NoiseReductionPerChannelTests.AssertWindowless"/>), a
/// <see cref="MainWindow"/> and a <see cref="RadioPaneControl"/> built as
/// uninitialized objects, and the vendored <see cref="Radio"/> on the fake
/// transport of <see cref="ReportingRadio"/>, which writes nowhere. Two of our
/// slices are planted through FlexBase's own <c>sliceAdded</c>, as in
/// Radios.Tests' tuning receipts. The command queue is run by hand, the wait
/// for the radio's answer is parked so nothing is ever answered, and what each
/// door asked for is read from the <c>slice tune</c> lines written.
/// <see cref="QuietRun"/> diverts every earcon and utterance.</para>
/// <para><b>What this cannot see:</b> a radio, and the Ctrl+F box's own dialog.
/// The box's input reaches <see cref="FreqOutHandlers.TuneTypedFrequency"/>
/// through <c>globals.vb</c>'s <c>WriteFreq</c>, whose text is pinned in
/// Radios.Tests' <c>TypedFrequencyTests</c>; here a context stands in for it.</para>
/// </remarks>
public sealed class TuningDoorTargetTests : IDisposable
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private const uint Handle = 0x5A5A0001;

    private readonly VerbosityLevel _verbosityBefore;
    private readonly List<IDisposable> _owned = new();

    public TuningDoorTargetTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Assert.True(TestSettingsRoot.Isolated, "Refusing: " + TestSettingsRoot.Failure);
        Lexicon.Load(Lexicon.Partitions);
        _verbosityBefore = ScreenReaderOutput.CurrentVerbosity;
        ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Chatty;
    }

    public void Dispose()
    {
        ScreenReaderOutput.CurrentVerbosity = _verbosityBefore;
        foreach (var d in _owned) { try { d.Dispose(); } catch { } }
    }

    /// <summary>
    /// A rig with our slice A (index 0) on 14.100 MHz, the receive slice, and,
    /// with a split, slice B (index 1) on 21.200 MHz as the transmit slice,
    /// with T showing the transmit frequency. Without a split, A transmits too
    /// and the receive frequency is shown.
    /// </summary>
    internal sealed class Station : IDisposable
    {
        public readonly ReportingRadio R = new();
        public readonly MainWindow Main;
        public readonly FreqOutHandlers Tuning;
        public FlexBase Rig => R.Rig;

        public Station(bool split)
        {
            typeof(FlexBase).GetField("clientHandle", Any)!.SetValue(Rig, Handle);
            typeof(FlexBase).GetField("_IsConnected", Any)!.SetValue(Rig, true);
            Rig.SuppressSpeech = true;
            R.QueueByHand();
            Add(0, tx: !split, active: true, mhz: 14.100);
            if (split) Add(1, tx: true, active: false, mhz: 21.200);
            typeof(FlexBase).GetField("_RXVFO", Any)!.SetValue(Rig, 0);
            typeof(FlexBase).GetField("_TXVFO", Any)!.SetValue(Rig, split ? 1 : 0);
            Rig.ShowingXmitFrequency = split;
            // The wait for the radio's answer, parked: it runs out only when a
            // test says so (ElapseWaits).
            var delay = typeof(FlexBase).GetField("TuneAnswerDelay", Any);
            Assert.True(delay != null, "a tune that waits for its answer has no bound of its own to park");
            delay!.SetValue(Rig, (Func<int, Task>)(_ =>
            {
                var gate = new TaskCompletionSource<bool>();
                lock (_waits) _waits.Add(gate);
                return gate.Task;
            }));
            RunQueue();
            R.Transport.Written.Clear();

            Main = (MainWindow)RuntimeHelpers.GetUninitializedObject(typeof(MainWindow));
            Main.RigControl = Rig;
            // The window's hooks as globals.vb wires them (FreqHandlers): the
            // shown frequency, VirtualRXFrequency.
            Tuning = new FreqOutHandlers(Main)
            {
                GetRXFrequency = () => Rig.VirtualRXFrequency,
                SetRXFrequency = hz => Rig.VirtualRXFrequency = hz,
                BandMemoryEnabled = false,
            };
            typeof(MainWindow).GetField("_freqOutHandlers", Any)!.SetValue(Main, Tuning);
        }

        private readonly List<TaskCompletionSource<bool>> _waits = new();
        public readonly List<Slice> Slices = new();

        /// <summary>Every parked wait for an answer runs out now.</summary>
        public void ElapseWaits()
        {
            List<TaskCompletionSource<bool>> due;
            lock (_waits) { due = _waits.ToList(); _waits.Clear(); }
            foreach (var gate in due) gate.TrySetResult(true);
        }

        /// <summary>The radio answers the last <c>slice tune</c> written: success, or the error the radio gives a refused tune.</summary>
        public void AnswerLastTune(bool ok)
        {
            RunQueue();
            string[] lines;
            lock (R.Transport.Written) lines = R.Transport.Written.ToArray();
            string wire = lines.Last(l => l.Contains("|slice tune ", StringComparison.Ordinal));
            int seq = int.Parse(wire.Substring(0, wire.IndexOf('|')).TrimStart('C', 'D'), CultureInfo.InvariantCulture);
            typeof(Radio).GetMethod("ParseReply", Any)!.Invoke(R.Radio,
                new object[] { "R" + seq + "|" + (ok ? "0" : "50000015") + "|" });
        }

        /// <summary>The radio reports a slice's frequency, as another client's tune would make it.</summary>
        public void Reports(int index, double mhz)
        {
            try { Slices[index].StatusUpdate("rf_frequency=" + mhz.ToString("F6", CultureInfo.InvariantCulture)); }
            catch (Exception) { /* the fixture has no filter adapter; the caches are written first */ }
        }

        /// <summary>
        /// From now on a removal reaches our own list, as in production: FlexLib
        /// takes the slice out of its roster as the command goes out and says so.
        /// Without this no slice ever goes.
        /// </summary>
        public void RemovalsLand(Func<Slice, bool>? only = null)
        {
            var roster = (List<Slice>)typeof(Radio).GetField("_slices", Any)!.GetValue(R.Radio)!;
            lock (roster) roster.AddRange(Slices.Where(slice => !roster.Contains(slice)));
            var binding = new ObservationBinding(new object(), new ConnectionAttempt("test-serial"));
            R.Radio.SliceRemoved += slice =>
            {
                if (only?.Invoke(slice) != false)
                    typeof(FlexBase).GetMethod("sliceRemoved", Any)!.Invoke(Rig, new object[] { slice, binding });
            };
        }

        /// <summary>Another client locks a slice.</summary>
        public void Lock(int index) => Set(Slices[index], "_lock", true);

        /// <summary>
        /// A new slice object takes slice <paramref name="index"/>'s place in
        /// our list, as roster churn would: same position, another slice.
        /// </summary>
        public void Replace(int index, double mhz)
        {
            var old = Slices[index];
            var slice = NewSlice(index, (bool)old.GetType().GetField("_isTransmitSlice", Any)!.GetValue(old)!, true, mhz);
            var mySlices = (List<Slice>)typeof(FlexBase).GetField("mySlices", Any)!.GetValue(Rig)!;
            lock (mySlices) mySlices[mySlices.IndexOf(old)] = slice;
            Slices[index] = slice;
        }

        private Slice NewSlice(int index, bool tx, bool active, double mhz)
        {
            var slice = (Slice)Activator.CreateInstance(typeof(Slice), BindingFlags.Instance | BindingFlags.NonPublic,
                binder: null, args: new object[] { R.Radio }, culture: null)!;
            typeof(Slice).GetProperty(nameof(Slice.Index))!.GetSetMethod(nonPublic: true)!.Invoke(slice, new object[] { index });
            typeof(Slice).GetProperty(nameof(Slice.ClientHandle))!.GetSetMethod(nonPublic: true)!.Invoke(slice, new object[] { Handle });
            Set(slice, "_freq", mhz);
            Set(slice, "_demodMode", "USB");
            Set(slice, "_lock", false);
            Set(slice, "_letter", ((char)('A' + index)).ToString());
            Set(slice, "_isTransmitSlice", tx);
            Set(slice, "_active", active);
            return slice;
        }

        private void Add(int index, bool tx, bool active, double mhz)
        {
            var slice = NewSlice(index, tx, active, mhz);
            Slices.Add(slice);
            typeof(FlexBase).GetMethod("sliceAdded", Any)!.Invoke(Rig,
                new object[] { slice, new ObservationBinding(new object(), new ConnectionAttempt("test-serial")) });
        }

        private static void Set(object o, string field, object value) => o.GetType().GetField(field, Any)!.SetValue(o, value);

        /// <summary>Run the queued commands, as the main loop runs them.</summary>
        public void RunQueue()
        {
            object q = typeof(FlexBase).GetField("q", Any)!.GetValue(Rig)!;
            var count = q.GetType().GetProperty("Count")!;
            var dequeue = q.GetType().GetMethod("Dequeue")!;
            var run = typeof(FlexBase).GetMethod("RunQueuedItem", Any)!;
            while ((int)count.GetValue(q)! > 0)
            {
                object item = dequeue.Invoke(q, null)!;
                try { run.Invoke(Rig, new[] { item }); }
                catch (TargetInvocationException) { /* the fixture has no filter adapter; the main loop traces and goes on */ }
            }
        }

        /// <summary>Every <c>slice tune</c> written, oldest first.</summary>
        public List<(int Slice, ulong Hz)> Tunes()
        {
            RunQueue();
            var list = new List<(int, ulong)>();
            string[] lines;
            lock (R.Transport.Written) lines = R.Transport.Written.ToArray();
            foreach (string wire in lines)
            {
                int bar = wire.IndexOf('|');
                string[] w = (bar >= 0 ? wire.Substring(bar + 1) : wire).Trim().Split(' ');
                if (w.Length >= 4 && w[0] == "slice" && w[1] == "tune")
                    list.Add((int.Parse(w[2], CultureInfo.InvariantCulture),
                        (ulong)Math.Round(double.Parse(w[3], CultureInfo.InvariantCulture) * 1_000_000d)));
            }
            return list;
        }

        /// <summary>The Logging pane, wired by the window's own wiring.</summary>
        public RadioPaneControl Pane()
        {
            var pane = (RadioPaneControl)RuntimeHelpers.GetUninitializedObject(typeof(RadioPaneControl));
            typeof(MainWindow).GetField("LoggingRadioPane", Any)!.SetValue(Main, pane);
            typeof(MainWindow).GetMethod("WireLoggingRadioPane", Any, Type.EmptyTypes)!.Invoke(Main, null);
            return pane;
        }

        public void Dispose() => R.Dispose();
    }

    private Station NewStation(bool split)
    {
        var s = new Station(split);
        _owned.Add(s);
        Assert.Equal(14_100_000UL, s.Rig.RXFrequency);
        Assert.Equal(split ? 21_200_000UL : 14_100_000UL, s.Rig.VirtualRXFrequency);
        return s;
    }

    private static (int Slice, ulong Hz) OnlyTune(Station s)
    {
        var tunes = s.Tunes();
        Assert.True(tunes.Count == 1, "expected one tune, got " + tunes.Count + ": "
            + string.Join(", ", tunes.Select(t => "slice " + t.Slice + " to " + t.Hz)));
        return tunes[0];
    }

    // ---------------- The Ctrl+F box, from Home and from Logging mode ----------------

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_ctrl_f_box_tunes_the_receive_slice(bool split)
    {
        var s = NewStation(split);
        s.Tuning.TuneTypedFrequency(14_250_000);
        Assert.Equal((0, 14_250_000UL), OnlyTune(s));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_logging_pane_s_ctrl_f_reaches_the_box_that_tunes_the_receive_slice(bool split)
    {
        var s = NewStation(split);
        var pane = s.Pane();
        // globals.vb's WriteFreq: the box's input goes to TuneTypedFrequency
        // (pinned in TypedFrequencyTests). The context stands in for the box.
        s.Main.KeyCommandsRef = new KeyCommands(new KeyCommandContext
        {
            WriteFreq = () => s.Tuning.TuneTypedFrequency(14_250_000),
        }, setDefault: false);
        Assert.True(pane.HandlePaneKey(Key.F, ModifierKeys.Control));
        Assert.Equal((0, 14_250_000UL), OnlyTune(s));
    }

    // ---------------- The Logging pane's two chords ----------------

    [Theory]
    [InlineData(Key.Up, ModifierKeys.Control, true)]
    [InlineData(Key.Down, ModifierKeys.Control, true)]
    [InlineData(Key.Up, ModifierKeys.Shift, true)]
    [InlineData(Key.Down, ModifierKeys.Shift, true)]
    [InlineData(Key.Up, ModifierKeys.Control, false)]
    [InlineData(Key.Down, ModifierKeys.Shift, false)]
    public void The_logging_pane_s_chords_tune_the_receive_slice(Key key, ModifierKeys modifiers, bool split)
    {
        var s = NewStation(split);
        var pane = s.Pane();
        Assert.True(pane.HandlePaneKey(key, modifiers));
        var (slice, hz) = OnlyTune(s);
        Assert.Equal(0, slice);
        Assert.NotEqual(14_100_000UL, hz);
        Assert.InRange(hz, 13_000_000UL, 15_000_000UL);   // a step from the receive slice's 14.100, not the 21.200 shown
        Assert.Equal(key == Key.Up, hz > 14_100_000UL);
    }

    // ---------------- Home's Band field ----------------

    [Theory]
    [InlineData("up", 18_000_000UL, 18_200_000UL)]       // 17 m
    [InlineData("down", 10_100_000UL, 10_150_000UL)]     // 30 m
    [InlineData("home", 1_800_000UL, 2_000_000UL)]       // 160 m
    [InlineData("end", 50_000_000UL, 54_000_000UL)]      // 6 m
    public void The_band_field_moves_the_receive_slice_it_shows(string door, ulong low, ulong high)
    {
        foreach (bool split in new[] { true, false })
        {
            var s = NewStation(split);
            var (step, toEnd) = MainWindow.BandFieldDoors(() => s.Tuning);
            switch (door)
            {
                case "up": step(+1); break;
                case "down": step(-1); break;
                case "home": toEnd(false); break;
                case "end": toEnd(true); break;
            }
            var (slice, hz) = OnlyTune(s);
            Assert.Equal(0, slice);
            Assert.InRange(hz, low, high);
        }
    }

    [Fact]
    public void Home_s_band_field_is_wired_through_its_doors()
    {
        string main = Source("JJFlexWpf", "MainWindow.xaml.cs");
        Assert.Contains("(FieldsPanel.BandStep, FieldsPanel.BandToEnd) = BandFieldDoors(() => _freqOutHandlers);", main, StringComparison.Ordinal);
    }

    // ---------------- Positive control: the shown frequency still moves what is shown ----------------

    /// <summary>
    /// The Frequency field's own typed change, and the window's band keys,
    /// tune what is SHOWN: with T showing the transmit frequency, the
    /// transmit slice. The doors above differ from these on purpose, and this
    /// shows the fixture can see a write to slice B at all.
    /// </summary>
    [Fact]
    public void The_shown_frequency_s_doors_still_move_the_transmit_slice_while_t_shows_it()
    {
        var s = NewStation(split: true);
        s.Tuning.BandNavigate(+1);
        var (slice, hz) = OnlyTune(s);
        Assert.Equal(1, slice);
        Assert.InRange(hz, 24_890_000UL, 24_990_000UL);   // 21.200 is 15 m; one band up is 12 m

        s = NewStation(split: true);
        s.Tuning.TuneByStep(coarse: true, direction: +1);
        (slice, hz) = OnlyTune(s);
        Assert.Equal(1, slice);
        Assert.InRange(hz, 21_000_000UL, 22_000_000UL);
    }

    internal static string Source(params string[] parts)
    {
        string dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "JJFlexRadio.sln")))
            dir = Path.GetDirectoryName(dir)!;
        Assert.NotNull(dir);
        return File.ReadAllText(Path.Combine(new[] { dir! }.Concat(parts).ToArray()));
    }
}
