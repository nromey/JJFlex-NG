using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Radios;
using Radios.Speech;
using Xunit;
using Xunit.Abstractions;
using Xunit.Sdk;

[assembly: TestFramework("JJFlexWpf.Tests.SpeechClearedAfterEveryClass", "JJFlexWpf.Tests")]

namespace JJFlexWpf.Tests;

/// <summary>
/// Speech a test class leaves waiting is dropped when the class ends, for every
/// class, here and nowhere else (#1561).
/// </summary>
/// <remarks>
/// <para>
/// The speech arbiter is process-wide. It holds a value back for up to a second or
/// so, and brings back a sentence that was cut off, so what one class said could be
/// heard by the next: "Bands" in <c>LayerEscapeTests</c>, "No radio connected" twice in
/// <c>ReplayedArrivalLandingTests</c>. Each was once cured in the class that spoke, and
/// the next class to press a key had it again.
/// </para>
/// <para>
/// This is xUnit's own runner with one step added after each class, once the class's
/// tests, teardown and fixtures are done. It does not clear between two tests of one
/// class, and it cannot reach a thread a test left running that speaks later; a test that
/// needs either still calls <see cref="SpeechStateReset"/> itself.
/// </para>
/// </remarks>
public sealed class SpeechClearedAfterEveryClass : XunitTestFramework
{
    public SpeechClearedAfterEveryClass(IMessageSink sink) : base(sink) { }

    protected override ITestFrameworkExecutor CreateExecutor(AssemblyName assembly) =>
        new Executor(assembly, SourceInformationProvider, DiagnosticMessageSink);

    private sealed class Executor : XunitTestFrameworkExecutor
    {
        public Executor(AssemblyName assembly, ISourceInformationProvider source, IMessageSink sink) : base(assembly, source, sink) { }

        protected override async void RunTestCases(IEnumerable<IXunitTestCase> cases, IMessageSink sink, ITestFrameworkExecutionOptions options)
        {
            using var runner = new AssemblyRunner(TestAssembly, cases, DiagnosticMessageSink, sink, options);
            await runner.RunAsync();
        }
    }

    private sealed class AssemblyRunner : XunitTestAssemblyRunner
    {
        public AssemblyRunner(ITestAssembly assembly, IEnumerable<IXunitTestCase> cases, IMessageSink diagnostics, IMessageSink sink, ITestFrameworkExecutionOptions options)
            : base(assembly, cases, diagnostics, sink, options) { }

        protected override Task<RunSummary> RunTestCollectionAsync(IMessageBus bus, ITestCollection collection, IEnumerable<IXunitTestCase> cases, CancellationTokenSource cancel) =>
            new CollectionRunner(collection, cases, DiagnosticMessageSink, bus, TestCaseOrderer, new ExceptionAggregator(Aggregator), cancel).RunAsync();
    }

    private sealed class CollectionRunner : XunitTestCollectionRunner
    {
        public CollectionRunner(ITestCollection collection, IEnumerable<IXunitTestCase> cases, IMessageSink diagnostics, IMessageBus bus, ITestCaseOrderer orderer, ExceptionAggregator aggregator, CancellationTokenSource cancel)
            : base(collection, cases, diagnostics, bus, orderer, aggregator, cancel) { }

        protected override async Task<RunSummary> RunTestClassAsync(ITestClass testClass, IReflectionTypeInfo type, IEnumerable<IXunitTestCase> cases)
        {
            var summary = await base.RunTestClassAsync(testClass, type, cases);
            SpeechStateReset.Now();
            return summary;
        }
    }
}

/// <summary>
/// The two classes below are the check that it happens. Each leaves a sentence waiting;
/// whichever runs second listens for the other's. xUnit runs the classes of one collection
/// one straight after the other, in an order it does not promise, so both do both.
/// </summary>
public abstract class LeavesSpeechWaiting
{
    private static string? s_left;   // the sentence the class before left waiting

    protected void ListenThenLeaveASentence()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(Infrastructure.QuietRun.Silenced, "Refusing: " + Infrastructure.QuietRun.Describe());
        var verbosity = ScreenReaderOutput.CurrentVerbosity;
        ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Chatty;
        try
        {
            if (s_left != null)
            {
                Thread.Sleep(WaitsLessThanMs);
                Assert.DoesNotContain(s_left, ScreenReaderOutput.RecentMessages);
            }

            // The control: left alone, a second value on one key does wait, and is then said.
            string held = Leave();
            Assert.DoesNotContain(held, ScreenReaderOutput.RecentMessages);
            Thread.Sleep(WaitsLessThanMs);
            Assert.Contains(held, ScreenReaderOutput.RecentMessages);

            s_left = Leave();
            Assert.DoesNotContain(s_left, ScreenReaderOutput.RecentMessages);
        }
        finally { ScreenReaderOutput.CurrentVerbosity = verbosity; }
    }

    /// <summary>Longer than a held value waits: the 300 ms settle plus the 1,200 ms ceiling of the gap.</summary>
    private const int WaitsLessThanMs = 1700;

    private string Leave()
    {
        string key = GetType().Name + System.Guid.NewGuid().ToString("N");
        ScreenReaderOutput.Speak("first " + key, SpeechIntent.Latest, VerbosityLevel.Critical, coalesceKey: key);
        ScreenReaderOutput.Speak("second " + key, SpeechIntent.Latest, VerbosityLevel.Critical, coalesceKey: key);
        return "second " + key;
    }
}

[Collection("Speech left waiting")]
public sealed class SpeechLeftWaitingOneTests : LeavesSpeechWaiting
{
    [Fact]
    public void Nothing_the_class_before_left_waiting_is_said_in_this_one() => ListenThenLeaveASentence();
}

[Collection("Speech left waiting")]
public sealed class SpeechLeftWaitingTwoTests : LeavesSpeechWaiting
{
    [Fact]
    public void Nothing_the_class_before_left_waiting_is_said_in_this_one() => ListenThenLeaveASentence();
}
