using System;
using System.IO;
using JJPortaudio;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// Sprint 49 Track H, item D, and repair round 1 R7: the transmit capture
    /// runs faster than the shipped ten callbacks a second only when this
    /// machine has earned it by BOTH measurements (the helper's own frame cost,
    /// and a dropout-free run of THIS capture, by name, host API and format, at
    /// that rate, within the last 30 days); the bench can force a rate for one
    /// launch; a faster run is judged from PortAudio's own dropout flags.
    /// </summary>
    [Collection(RadioConfigStaticsCollection.Name)]
    public class TxCallbackRateTests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "jjflex-txcb-" + Guid.NewGuid().ToString("N"));
        public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

        private static readonly DateTime Now = new(2026, 11, 18, 12, 0, 0, DateTimeKind.Utc);
        private static readonly TxCaptureIdentity Mic = new("Mic", 13, 48000, 1);

        private static TxCallbackVerdict Verdict(bool passed, DateTime? measured = null) => new()
        {
            Device = Mic.Device, HostApi = Mic.HostApi, SampleRate = Mic.SampleRate, Channels = Mic.Channels,
            CallbacksPerSecond = TxCallbackRate.Fast, Passed = passed, MeasuredUtc = measured ?? Now.AddDays(-1),
        };

        [Fact]
        public void Both_measurements_are_needed_for_the_faster_rate()
        {
            long cheap = TxCallbackRate.CostBudgetNanos - 1, dear = TxCallbackRate.CostBudgetNanos;
            Assert.Equal(TxCallbackRate.Fast, TxCallbackRate.Decide(null, cheap, Verdict(true), Now).CallbacksPerSecond);
            Assert.Equal(TxCallbackRate.Shipped, TxCallbackRate.Decide(null, null, Verdict(true), Now).CallbacksPerSecond);   // no benchmark
            Assert.Equal(TxCallbackRate.Shipped, TxCallbackRate.Decide(null, dear, Verdict(true), Now).CallbacksPerSecond);   // too slow
            Assert.Equal(TxCallbackRate.Shipped, TxCallbackRate.Decide(null, cheap, null, Now).CallbacksPerSecond);            // never measured
            Assert.Equal(TxCallbackRate.Shipped, TxCallbackRate.Decide(null, cheap, Verdict(false), Now).CallbacksPerSecond);  // dropped audio
            Assert.Equal(10, TxCallbackRate.Shipped);
        }

        [Fact]
        public void A_pass_older_than_thirty_days_is_not_trusted()
        {
            long cheap = TxCallbackRate.CostBudgetNanos - 1;
            Assert.Equal(TxCallbackRate.Fast, TxCallbackRate.Decide(null, cheap, Verdict(true, Now.AddDays(-29)), Now).CallbacksPerSecond);
            var stale = TxCallbackRate.Decide(null, cheap, Verdict(true, Now.AddDays(-31)), Now);
            Assert.Equal(TxCallbackRate.Shipped, stale.CallbacksPerSecond);
            Assert.Contains("measuring again", stale.Reason);
        }

        [Fact]
        public void The_bench_override_wins_and_says_so()
        {
            var d = TxCallbackRate.Decide(20, null, null, Now);
            Assert.Equal(20, d.CallbacksPerSecond);
            Assert.Contains(AudioBuffering.TxCallbackRateEnvironmentVariable, d.Reason);
            Assert.Equal(50, AudioBuffering.ParseTxCallbackRate(" 50 "));
            Assert.Null(AudioBuffering.ParseTxCallbackRate(""));
            Assert.Null(AudioBuffering.ParseTxCallbackRate("0"));
            Assert.Null(AudioBuffering.ParseTxCallbackRate("101"));
            Assert.Null(AudioBuffering.ParseTxCallbackRate("fast"));
        }

        [Fact]
        public void A_faster_run_is_judged_from_its_dropout_flags_and_a_short_or_shipped_run_proves_nothing()
        {
            long enough = (long)TxCallbackRate.Fast * TxCallbackRate.MinimumSecondsForVerdict;
            var pass = TxCallbackRate.Judge(Mic, 50, enough, 0, 0, Now)!;
            Assert.True(pass.Passed);
            Assert.True(pass.Describes(Mic));
            Assert.False(TxCallbackRate.Judge(Mic, 50, enough, 1, 0, Now)!.Passed);
            Assert.False(TxCallbackRate.Judge(Mic, 50, enough, 0, 3, Now)!.Passed);
            Assert.Null(TxCallbackRate.Judge(Mic, 50, enough - 1, 0, 0, Now));
            Assert.Null(TxCallbackRate.Judge(Mic, TxCallbackRate.Shipped, 100000, 0, 0, Now));
        }

        [Fact]
        public void A_verdict_belongs_to_one_device_host_API_and_format()
        {
            var store = new TxCallbackVerdictStore(_root);
            Assert.True(store.Record(Verdict(true)));
            var back = new TxCallbackVerdictStore(_root);
            Assert.True(back.Find(Mic with { Device = "MIC" }, 50)!.Passed);       // names compare without case
            Assert.Null(back.Find(Mic with { HostApi = 2 }, 50));                  // another host API
            Assert.Null(back.Find(Mic with { SampleRate = 24000 }, 50));           // another rate
            Assert.Null(back.Find(Mic with { Channels = 2 }, 50));                 // stereo, not mono
            Assert.Null(back.Find(Mic with { Device = "Headset" }, 50));
            Assert.Null(back.Find(Mic, 20));

            Assert.True(store.Record(Verdict(false)));                            // a newer one replaces it
            Assert.False(new TxCallbackVerdictStore(_root).Find(Mic, 50)!.Passed);

            File.WriteAllText(Path.Combine(_root, TxCallbackVerdictStore.FileName), "not xml");
            Assert.Null(new TxCallbackVerdictStore(_root).Find(Mic, 50)); // unreadable reads as never measured: the shipped rate
        }

        /// <summary>
        /// An engine of this process that needs the faster rate too, and whose
        /// cost may not be shared (NVIDIA noise reduction, #768): the dearest one
        /// decides, and no reason, which goes to the log, says what it cost or
        /// on which side of the budget it fell. For the helper alone it does.
        /// </summary>
        [Fact]
        public void The_dearest_engine_decides_and_a_cost_that_is_not_to_be_shared_is_in_no_reason()
        {
            var costBefore = TxCallbackRate.HelperFrameCostP99Nanos;
            const long over = 7_654_321, under = 1_234_567;
            const string note = "(what the note says)";
            TxTryDecision Try(TxCallbackVerdict held) => TxCallbackRate.ShouldTry(null, TxCallbackRate.FrameCost, held, Now, TxCallbackRate.Shipped, false, false, false, true);
            TxCallbackRate.Decision Next(TxCallbackVerdict held) => TxCallbackRate.Decide(null, TxCallbackRate.FrameCost, held, Now);
            try
            {
                TxCallbackRate.HelperFrameCostP99Nanos = over;
                Assert.Contains("7654", Next(null).Reason, StringComparison.Ordinal);
                Assert.Contains("7654", Try(null).Reason, StringComparison.Ordinal);

                TxCallbackRate.HelperFrameCostP99Nanos = null;
                TxCallbackRate.SetUnsharedFrameCost(over, note);
                Assert.Equal(over, TxCallbackRate.FrameCost!.Nanos);
                Assert.Null(TxCallbackRate.HelperFrameCostP99Nanos);
                Assert.Equal(TxCallbackRate.Shipped, Next(Verdict(true)).CallbacksPerSecond);
                Assert.Equal(TxTryAnswer.NotNow, Try(null).Answer);
                string dear = Next(Verdict(true)).Reason, tryDear = Try(null).Reason;

                TxCallbackRate.SetUnsharedFrameCost(under, note);
                Assert.Equal(TxCallbackRate.Fast, Next(Verdict(true)).CallbacksPerSecond);
                Assert.Equal(TxTryAnswer.Try, Try(null).Answer);
                Assert.True(Try(Verdict(true)).PassHeld);
                Assert.Equal(dear, Next(Verdict(true)).Reason);
                Assert.Contains(note, dear, StringComparison.Ordinal);
                foreach (string reason in new[] { dear, tryDear, Next(null).Reason, Try(null).Reason, Try(Verdict(true)).Reason, Try(Verdict(true, Now.AddDays(-31))).Reason })
                    foreach (string giveaway in new[] { "7654", "1234", "microseconds", "budget", "qualify", "fit" })
                        Assert.DoesNotContain(giveaway, reason, StringComparison.Ordinal);

                // The dearest of the two, whichever it is.
                TxCallbackRate.HelperFrameCostP99Nanos = over;
                Assert.Equal(over, TxCallbackRate.FrameCost!.Nanos);
                Assert.Contains(note, TxCallbackRate.FrameCost.InItsPlace, StringComparison.Ordinal);
                TxCallbackRate.HelperFrameCostP99Nanos = under - 1;
                Assert.Equal(under, TxCallbackRate.FrameCost!.Nanos);
                TxCallbackRate.SetUnsharedFrameCost(null, "");
                Assert.Equal(new TxFrameCost(under - 1), TxCallbackRate.FrameCost);
                Assert.Contains("fit", Next(Verdict(true)).Reason, StringComparison.Ordinal);
            }
            finally
            {
                TxCallbackRate.SetUnsharedFrameCost(null, "");
                TxCallbackRate.HelperFrameCostP99Nanos = costBefore;
            }
        }

        /// <summary>
        /// The cost is read, then its engine stops being transmit's, then the rate is
        /// decided and the reason worded from what was read: still without the cost.
        /// </summary>
        [Fact]
        public void A_cost_taken_back_between_reading_it_and_deciding_is_still_in_no_reason()
        {
            const string note = "(what the note says)";
            foreach (long cost in new long[] { 7_654_321, 1_234_567 })
            {
                TxFrameCost read;
                try
                {
                    TxCallbackRate.SetUnsharedFrameCost(cost, note);
                    read = TxCallbackRate.FrameCost;
                }
                finally { TxCallbackRate.SetUnsharedFrameCost(null, ""); }
                foreach (string reason in new[]
                {
                    TxCallbackRate.Decide(null, read, Verdict(true), Now).Reason,
                    TxCallbackRate.ShouldTry(null, read, cost > TxCallbackRate.CostBudgetNanos ? null : Verdict(true), Now, TxCallbackRate.Shipped, false, false, false, true).Reason,
                })
                    foreach (string giveaway in new[] { "7654", "1234", "microseconds", "budget", "qualify", "fit" })
                        Assert.DoesNotContain(giveaway, reason, StringComparison.Ordinal);
                Assert.Contains(note, TxCallbackRate.Decide(null, read, Verdict(true), Now).Reason, StringComparison.Ordinal);
            }
        }

        /// <summary>
        /// The rate the next open would run at, and that a hand-over follows, are on
        /// which side of the budget a cost fell. For one that may not be shared the
        /// whole line is the same on both sides, whatever is held about the microphone.
        /// </summary>
        [Fact]
        public void The_line_about_the_next_open_is_the_same_on_both_sides_of_the_budget_for_a_cost_that_is_not_to_be_shared()
        {
            var storeBefore = TxCallbackRate.StoreForTest;
            var captureBefore = TxCallbackRate.CurrentCapture;
            var costBefore = TxCallbackRate.HelperFrameCostP99Nanos;
            int rateBefore = TxCallbackRate.CurrentRate;
            var (on, level) = (JJTrace.Tracing.On, JJTrace.Tracing.TheSwitch.Level);
            var lines = new System.Collections.Generic.List<string>();
            var listener = new CaptureMeterSetTests.CapturingListener(lines);
            const long over = 7_654_321, under = 1_234_567;
            const string note = "(what the note says)";
            string Line()
            {
                TxCallbackRate.Reconsider(); // the last to speak: it waits for any that was queued before it
                lock (lines) return lines.FindLast(l => l.Contains("TxCallbackRate: an engine's cost changed", StringComparison.Ordinal))!;
            }
            string After(string l) => l.Substring(l.IndexOf("TxCallbackRate:", StringComparison.Ordinal));
            try
            {
                System.Diagnostics.Trace.Listeners.Add(listener);
                JJTrace.Tracing.On = true;
                JJTrace.Tracing.TheSwitch.Level = System.Diagnostics.TraceLevel.Verbose;
                TxCallbackRate.CurrentCapture = Mic;
                TxCallbackRate.CurrentRate = TxCallbackRate.Shipped;
                TxCallbackRate.HelperFrameCostP99Nanos = null;
                foreach (var held in new[] { Verdict(true, DateTime.UtcNow.AddDays(-1)), Verdict(false, DateTime.UtcNow.AddDays(-1)), null })
                {
                    var store = new TxCallbackVerdictStore(Path.Combine(_root, Guid.NewGuid().ToString("N")));
                    if (held != null) Assert.True(store.Record(held));
                    TxCallbackRate.StoreForTest = store;
                    TxCallbackRate.SetUnsharedFrameCost(over, note);
                    string dear = After(Line());
                    Assert.Equal(TxCallbackRate.Shipped, TxCallbackRate.NextOpen!.CallbacksPerSecond);
                    TxCallbackRate.SetUnsharedFrameCost(under, note);
                    string cheap = After(Line());
                    Assert.Equal(held?.Passed == true ? TxCallbackRate.Fast : TxCallbackRate.Shipped, TxCallbackRate.NextOpen!.CallbacksPerSecond);
                    Assert.Equal(dear, cheap);
                    Assert.Contains(note, dear, StringComparison.Ordinal);
                    Assert.Contains("this one runs at 10", dear, StringComparison.Ordinal);
                    TxCallbackRate.SetUnsharedFrameCost(null, "");
                    if (held?.Passed != true) continue;
                    // Positive control: the helper's cost says both.
                    TxCallbackRate.HelperFrameCostP99Nanos = under;
                    Assert.Contains("would run at 50 a second", Line(), StringComparison.Ordinal);
                    Assert.Contains("the hand-over is asked for", Line(), StringComparison.Ordinal);
                    TxCallbackRate.HelperFrameCostP99Nanos = null;
                }
            }
            finally
            {
                System.Diagnostics.Trace.Listeners.Remove(listener);
                JJTrace.Tracing.On = on;
                JJTrace.Tracing.TheSwitch.Level = level;
                TxCallbackRate.SetUnsharedFrameCost(null, "");
                TxCallbackRate.StoreForTest = storeBefore;
                TxCallbackRate.CurrentCapture = captureBefore;
                TxCallbackRate.CurrentRate = rateBefore;
                TxCallbackRate.HelperFrameCostP99Nanos = costBefore;
            }
        }

        [Fact]
        public void The_rate_is_worked_out_again_when_the_helpers_benchmark_arrives()
        {
            var storeBefore = TxCallbackRate.StoreForTest;
            var captureBefore = TxCallbackRate.CurrentCapture;
            var costBefore = TxCallbackRate.HelperFrameCostP99Nanos;
            try
            {
                var store = new TxCallbackVerdictStore(_root);
                Assert.True(store.Record(Verdict(true, DateTime.UtcNow.AddDays(-1))));
                TxCallbackRate.StoreForTest = store;
                TxCallbackRate.CurrentCapture = Mic;
                TxCallbackRate.CurrentRate = TxCallbackRate.Shipped;
                TxCallbackRate.HelperFrameCostP99Nanos = null;
                TxCallbackRate.Reconsider();
                Assert.Equal(TxCallbackRate.Shipped, TxCallbackRate.NextOpen!.CallbacksPerSecond);

                TxCallbackRate.HelperFrameCostP99Nanos = 1_000_000; // the handshake: reconsidered off this thread
                var deadline = DateTime.UtcNow.AddSeconds(5);
                while (TxCallbackRate.NextOpen!.CallbacksPerSecond != TxCallbackRate.Fast && DateTime.UtcNow < deadline)
                    System.Threading.Thread.Sleep(5);
                Assert.Equal(TxCallbackRate.Fast, TxCallbackRate.NextOpen!.CallbacksPerSecond);
            }
            finally
            {
                TxCallbackRate.StoreForTest = storeBefore;
                TxCallbackRate.CurrentCapture = captureBefore;
                TxCallbackRate.HelperFrameCostP99Nanos = costBefore;
            }
        }

        [Fact]
        public void The_default_store_lives_under_the_settings_root()
        {
            Assert.NotNull(TxCallbackVerdictStore.Default());
            Assert.False(string.IsNullOrEmpty(RadioConfig.AppDataRoot));
        }
    }
}
