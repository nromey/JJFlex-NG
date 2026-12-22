using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Flex.Smoothlake.FlexLib;
using Radios.Tests.StationConnect;
using Xunit;

namespace Radios.Tests;

/// <summary>
/// How a firmware send that fails is reported: what is said, what the
/// Settings line ends on, and whether the restart watch goes on (4.3 step 2
/// repairs 1 to 5).
/// </summary>
/// <remarks>
/// <para><b>Repair 1.</b> FlexLib 4.3.19 moved <c>Radio.SendUpdateFile</c>'s
/// body into a new <c>SendUpdateFileOrThrow</c> and made the old name a
/// wrapper that drops everything it throws, so a radio refusing the update was
/// never announced. The app now calls the strict one.</para>
/// <para><b>Repair 2.</b> Codex's recheck of repair 1: the newly visible
/// refusals were then announced as "The radio closed the connection during the
/// upload", which is untrue when the connection is intact and no byte moved,
/// and the restart watch went on to say "Firmware sent. Waiting for the radio
/// to restart." over the refusal and to wait five minutes on a radio sent
/// nothing. Now a failure before any of the image could reach the radio is
/// said in its own words (<c>settings.firmware.not_sent</c>), ends the watch at
/// once with that sentence as its last line, and is not handed to
/// <c>onTransferFault</c>; a failure during the transfer has its own words
/// and keeps the watch, because what the radio did is uncertain.</para>
/// <para><b>Repair 3.</b> Codex's recheck of repair 2: nothing stopped a
/// second send while the first lived, and the two shared one restart
/// exemption, one settle and one progress line, so a second send refused on
/// the spot cleared the first's exemption and said nothing would restart
/// while the first could still install; and a send proven not sent was
/// ignored once the watch had seen the radio leave. Now there is one attempt
/// per radio at a time, each owning its settle, exemption and lines; a proven
/// "not sent" ends the watch in every phase; and the first line says the
/// firmware is being sent until the send's replies are in.</para>
/// <para><b>Repair 4.</b> Codex's recheck of repair 3: a twenty-minute clock
/// freed an attempt whose send was still pending, and its late reply then sent
/// beside a second one; and a refusal landing while the watch reported its
/// first line was thrown away. Now a radio is free only when the send has
/// settled and its watch has ended or never started, letting go is the last
/// thing either does, and one place takes the send's outcome.</para>
/// <para><b>Repair 5.</b> Codex's recheck of repair 4: an image for the other
/// family of radio could be sent, and a send pending or broken off partway was
/// said to have changed nothing. The first is refused before any file command;
/// the second is said as not known.</para>
/// <para>Every case runs the real <c>BeginFirmwareUpdate</c> and the real
/// watcher over the vendored Radio and its fake command transport, answering
/// commands by sequence as a radio does. What is said is read from the
/// project's silent output channel (<see cref="OutputChannelRecorder"/>,
/// render off, the backend asserted silent): nothing sounds. Nothing reaches
/// FlexLib's upload connection, so no socket is created. The one failure that
/// needs the upload connection, the transfer itself failing, is settled
/// through the same settle with a task faulted the way FlexLib faults it.</para>
/// <para>The Settings line is the dialog's: a send refused on the spot shows
/// <see cref="FlexBase.NotSentSentence"/> and starts no watch, and otherwise
/// the line is the last progress message the watch reports (pinned from
/// source below, since the dialog is a window).</para>
/// </remarks>
[Collection(RadioConfigStaticsCollection.Name)]
public sealed class FirmwareSendFailureTests : IDisposable
{
    private readonly RadioConfigStaticsScope _scope = new(nameof(FirmwareSendFailureTests));
    private readonly string _image;
    private readonly string _transcript;

    public FirmwareSendFailureTests()
    {
        _image = Path.Combine(Path.GetTempPath(),
            "jjflex-repair-image-" + Guid.NewGuid().ToString("N") + ".ssdr");
        File.WriteAllBytes(_image, new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 });

        string dir = Path.Combine(Path.GetTempPath(), "jjflex-firmware-send-tests");
        Directory.CreateDirectory(dir);
        _transcript = Path.Combine(dir, Guid.NewGuid().ToString("N") + ".jsonl");
        OutputChannelRecorder.Configure(render: false, record: true, explicitPath: _transcript);
        ScreenReaderOutput.ResetTransientSpeechStateForTest();
        KillSwitchBlockedTraceTests.AssertTheDeskIsSafe();
    }

    public void Dispose()
    {
        ScreenReaderOutput.ResetTransientSpeechStateForTest();
        OutputChannelRecorder.Configure(render: false, record: false);
        try { File.Delete(_transcript); } catch { }
        try { File.Delete(_image); } catch { }
        _scope.Dispose();
    }

    private const uint RadioRefusal = 0x50000015;
    private const string PreviousVersion = "4.2.20.41343";
    private static readonly TimeSpan Ceiling = TimeSpan.FromSeconds(10);
    /// <summary>Well under the watch's five-second poll: "ended at once" means before it ever polled.</summary>
    private static readonly TimeSpan Promptly = TimeSpan.FromSeconds(3);

    private static readonly FieldInfo SentField =
        typeof(FlexBase).GetField("_firmwareUpdateSent", BindingFlags.Instance | BindingFlags.NonPublic)!;

    private static string TransferFaultWords => Lexicon.Get("settings.firmware.transfer_fault");
    private static string SendingWords => Lexicon.Get("settings.firmware.sending");
    private static string BeingSentWords => Lexicon.Get("settings.firmware.being_sent");
    private static string AlreadyInProgressWords => Lexicon.Get("settings.firmware.already_in_progress");
    private static string NeverRestartedWords => Lexicon.Get("settings.firmware.never_restarted", ("previousVersion", PreviousVersion));
    private static string NeverRestartedUnknownWords => Lexicon.Get("settings.firmware.never_restarted_unknown");
    private static string NotSentWords(string detail) => Lexicon.Get("settings.firmware.not_sent", ("detail", detail));

    /// <summary>A rig the send is allowed from: connected, over the LAN, no hold.</summary>
    private static RigOnVendorRadio NewRig()
    {
        var f = new RigOnVendorRadio("fw-" + Guid.NewGuid().ToString("N"));
        f.Rig.SuppressSpeech = true;
        typeof(FlexBase).GetField("_IsConnected", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(f.Rig, true);
        Assert.False(f.Rig.IsWanConnection);
        Assert.True(SentField != null, "FlexBase's exemption field moved; these tests would be vacuous");
        return f;
    }

    /// <summary>What reached the output channel as speech, in order.</summary>
    private string[] Said()
    {
        using var stream = new FileStream(_transcript, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd()
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => JsonDocument.Parse(l).RootElement)
            .Where(e => e.GetProperty("event").GetString() == "speech"
                        && !e.GetProperty("gated").GetBoolean()
                        && !e.GetProperty("suppressed").GetBoolean())
            .Select(e => e.GetProperty("text").GetString() ?? "")
            .ToArray();
    }

    /// <summary>Waits for the first command starting with <paramref name="prefix"/> and returns its sequence.</summary>
    private static int SequenceOfCommand(RigOnVendorRadio f, string prefix)
    {
        var until = DateTime.UtcNow + Ceiling;
        while (DateTime.UtcNow < until)
        {
            var commands = f.Vendor.Transport.Commands;
            int i = commands.FindIndex(c => c.StartsWith(prefix, StringComparison.Ordinal));
            if (i >= 0) return f.Vendor.Transport.SequenceOf(i);
            Thread.Sleep(5);
        }
        Assert.Fail("FlexLib never sent a command starting \"" + prefix + "\"; sent: "
            + string.Join(" | ", f.Vendor.Transport.Commands));
        return -1;
    }

    /// <summary>The watch as the dialog starts it, recording every progress line.</summary>
    /// <remarks>Disposing it cancels a watch still running and waits for it, so none outlives its test.</remarks>
    private sealed class Watch : IDisposable
    {
        public readonly List<FlexBase.FirmwareUpdateProgress> Lines = new();
        public readonly ManualResetEventSlim Sending = new(false);
        public readonly ManualResetEventSlim Restarting = new(false);
        public readonly CancellationTokenSource Stop = new();
        public Task Task = Task.CompletedTask;
        /// <summary>Whether the attempt still held the radio when the terminal line arrived, so nobody else could speak.</summary>
        public bool? HeldAtTerminal;

        /// <param name="onLine">Run inside the watch's progress callback, before it returns.</param>
        public static Watch Start(FlexBase rig, FlexBase.FirmwareAttempt attempt, Action<FlexBase.FirmwareUpdateProgress>? onLine = null)
        {
            var w = new Watch();
            w.Task = rig.WatchFirmwareUpdateAsync(attempt, PreviousVersion,
                onProgress: p =>
                {
                    lock (w.Lines) w.Lines.Add(p);
                    if (p.IsTerminal) w.HeldAtTerminal = rig.FirmwareUpdateInProgress;
                    onLine?.Invoke(p);
                    if (p.Phase == FlexBase.FirmwareUpdatePhase.Sending) w.Sending.Set();
                    if (p.Phase == FlexBase.FirmwareUpdatePhase.RadioRestarting) w.Restarting.Set();
                },
                speakResult: true, cancellationToken: w.Stop.Token);
            return w;
        }

        public void Dispose()
        {
            try { Stop.Cancel(); } catch { }
            try { Task.Wait(Ceiling); } catch { }
        }

        public FlexBase.FirmwareUpdatePhase[] Phases { get { lock (Lines) return Lines.Select(l => l.Phase).ToArray(); } }
        public string LastMessage { get { lock (Lines) return Lines.Last().Message; } }
    }

    private static FlexBase.FirmwareSendOutcome Outcome(FlexBase.FirmwareAttempt attempt)
    {
        Assert.True(attempt.Outcome.Wait(Ceiling), "the send never settled");
        return attempt.Outcome.Result;
    }

    /// <summary>Starts a send that must be admitted, and hands its attempt over.</summary>
    private FlexBase.FirmwareAttempt Begin(RigOnVendorRadio f, Action<string>? onTransferFault = null)
    {
        Assert.Equal(GuardedOutcome.Done, f.Rig.BeginFirmwareUpdate(_image, out var attempt, onTransferFault));
        Assert.NotNull(attempt);
        Assert.Null(f.Rig.LastFirmwareStartRefusal);
        return attempt;
    }

    /// <summary>A second send is refused, said, and puts nothing on the wire.</summary>
    private void AssertHeld(RigOnVendorRadio f)
    {
        Assert.True(f.Rig.FirmwareUpdateInProgress, "the radio is free");
        int before = f.Vendor.Transport.Commands.Count(c => c.StartsWith("file ", StringComparison.Ordinal));
        Assert.Equal(GuardedOutcome.Failed, f.Rig.BeginFirmwareUpdate(_image, out var second));
        Assert.Null(second);
        Assert.Equal(AlreadyInProgressWords, f.Rig.LastFirmwareStartRefusal);
        Assert.Contains(AlreadyInProgressWords, Said());
        Assert.Equal(before, f.Vendor.Transport.Commands.Count(c => c.StartsWith("file ", StringComparison.Ordinal)));
    }

    /// <summary>
    /// A send refused after the dialog has said "sending" and started the
    /// watch: the refusal is said once in its own words, the watch ends at once
    /// with that sentence as the Settings line's last word, and nothing hands
    /// it to the transfer-fault text.
    /// </summary>
    private void AssertALateRefusal(Action<RigOnVendorRadio> refuse, string detailContains)
    {
        using var f = NewRig();
        int faults = 0;

        var attempt = Begin(f, _ => Interlocked.Increment(ref faults));
        // Not refused on the spot, so the dialog says "sending" and starts the watch.
        Assert.Null(FlexBase.NotSentSentence(attempt.Outcome));
        using var watch = Watch.Start(f.Rig, attempt);
        Assert.True(watch.Sending.Wait(Ceiling), "the watch never reported sending");

        refuse(f);

        var outcome = Outcome(attempt);
        Assert.Equal(FlexBase.FirmwareSendResult.NotSent, outcome.Result);
        Assert.Contains(detailContains, outcome.Detail);
        string expected = NotSentWords(outcome.Detail);
        Assert.Equal(expected, outcome.Sentence);
        Assert.Contains(outcome.Detail, expected);

        // The watch ended before it ever polled, on the refusal's sentence.
        Assert.True(watch.Task.Wait(Promptly), "the watch went on after the send was refused before anything moved");
        Assert.Equal(new[] { FlexBase.FirmwareUpdatePhase.Sending, FlexBase.FirmwareUpdatePhase.NotSent }, watch.Phases);
        Assert.Equal(expected, watch.LastMessage);
        // Before the replies, being sent; never "sent" (repair 3).
        Assert.Equal(BeingSentWords, watch.Lines[0].Message);
        Assert.True(watch.Lines[1].IsTerminal);
        Assert.True(watch.HeldAtTerminal, "the radio was let go before the watch had said its last line");
        Assert.False(f.Rig.FirmwareUpdateInProgress, "a send not sent, its watch over, still holds the radio");

        // Said once, in its own words; never the upload-connection sentence.
        string[] said = Said();
        Assert.Equal(1, said.Count(s => s == expected));
        Assert.DoesNotContain(TransferFaultWords, said);
        Assert.Equal(0, Volatile.Read(ref faults));

        Assert.False((bool)SentField.GetValue(f.Rig)!);
        Assert.False(FlexBase.RadioReportsUpdating(f.Vendor.Radio));
    }

    /// <summary>
    /// A send refused before BeginFirmwareUpdate returns: the dialog sees it
    /// at once, shows the sentence and says no "sending"; a watch started anyway
    /// reports only that sentence and ends.
    /// </summary>
    private void AssertARefusalOnTheSpot(RigOnVendorRadio f, string detailContains)
    {
        int faults = 0;
        var attempt = Begin(f, _ => Interlocked.Increment(ref faults));

        string? line = FlexBase.NotSentSentence(attempt.Outcome);
        Assert.NotNull(line);
        var outcome = Outcome(attempt);
        Assert.Equal(FlexBase.FirmwareSendResult.NotSent, outcome.Result);
        Assert.Contains(detailContains, outcome.Detail);
        Assert.Equal(NotSentWords(outcome.Detail), line);

        Assert.False(f.Rig.FirmwareUpdateInProgress, "a send refused on the spot still holds the radio");
        using var watch = Watch.Start(f.Rig, attempt);
        Assert.True(watch.Task.Wait(Promptly), "a watch on a send refused on the spot did not end at once");
        Assert.False(f.Rig.FirmwareUpdateInProgress, "a watch that ended still holds the radio");
        Assert.Equal(new[] { FlexBase.FirmwareUpdatePhase.NotSent }, watch.Phases);
        Assert.Equal(line, watch.LastMessage);

        string[] said = Said();
        Assert.Equal(1, said.Count(s => s == line));
        Assert.DoesNotContain(TransferFaultWords, said);
        Assert.Equal(0, Volatile.Read(ref faults));
        Assert.DoesNotContain(f.Vendor.Transport.Commands, c => c.StartsWith("file ", StringComparison.Ordinal));
        Assert.False((bool)SentField.GetValue(f.Rig)!);
    }

    [Fact]
    public void A_radio_refusing_file_filename_is_said_as_not_sent_and_ends_the_watch()
    {
        AssertALateRefusal(f =>
        {
            int seq = SequenceOfCommand(f, "file filename " + Path.GetFileName(_image));
            f.Vendor.Reply(seq, RadioRefusal, "not now");
        }, "not now");
    }

    [Fact]
    public void A_radio_refusing_file_filename_asks_for_no_upload()
    {
        using var f = NewRig();
        var attempt = Begin(f);
        f.Vendor.Reply(SequenceOfCommand(f, "file filename "), RadioRefusal, "not now");
        Assert.Equal(FlexBase.FirmwareSendResult.NotSent, Outcome(attempt).Result);
        Assert.DoesNotContain(f.Vendor.Transport.Commands, c => c.StartsWith("file upload", StringComparison.Ordinal));
        Assert.True(f.Vendor.Transport.IsConnected, "the refusal left the command connection as it was");
    }

    [Fact]
    public void A_radio_refusing_file_upload_is_said_as_not_sent_and_ends_the_watch()
    {
        AssertALateRefusal(f =>
        {
            f.Vendor.ReplyOk(SequenceOfCommand(f, "file filename "));
            f.Vendor.Reply(SequenceOfCommand(f, "file upload 8 update"), RadioRefusal, "no room");
        }, "no room");
    }

    /// <summary>
    /// The radio accepts both commands but names no usable upload port: FlexLib
    /// throws before it opens any upload connection, so nothing moved.
    /// </summary>
    [Fact]
    public void An_upload_port_that_will_not_parse_is_said_as_not_sent_and_ends_the_watch()
    {
        AssertALateRefusal(f =>
        {
            f.Vendor.ReplyOk(SequenceOfCommand(f, "file filename "));
            f.Vendor.Reply(SequenceOfCommand(f, "file upload "), 0, "not-a-port");
        }, "upload port");
    }

    /// <summary>The file command never leaves this machine (MIGRATION.md item 35's local refusal).</summary>
    [Fact]
    public void A_file_command_never_sent_is_said_as_not_sent_on_the_spot()
    {
        using var f = NewRig();
        f.Vendor.Transport.RefuseBeforeWriterOf = "file filename";
        AssertARefusalOnTheSpot(f, "was not sent");
    }

    /// <summary>The image is gone by the time the send starts.</summary>
    [Fact]
    public void A_missing_image_is_said_as_not_sent_on_the_spot()
    {
        using var f = NewRig();
        File.Delete(_image);
        AssertARefusalOnTheSpot(f, "does not exist");
    }

    /// <summary>
    /// The transfer itself fails once the radio has named its upload port
    /// (FlexLib wraps the cause in an IOException): what the radio did is
    /// uncertain, so it is said as that, the dialog's fault text is fed, and
    /// the watch carries on. Settled through the real settle with the task
    /// faulted as FlexLib faults it, because reaching it for real needs the
    /// upload connection.
    /// </summary>
    [Fact]
    public void A_transfer_that_fails_mid_upload_keeps_its_words_and_the_watch()
    {
        using var f = NewRig();
        var faults = new List<string>();
        var failed = Task.FromException(new IOException("The firmware file transfer to the radio failed",
            new SocketException((int)SocketError.ConnectionReset)));

        Assert.True(FlexBase.TryAdmitFirmwareAttempt(f.Vendor.Radio, out var attempt));
        bool? heldAtFault = null;
        var outcome = f.Rig.settleFirmwareSend(f.Vendor.Radio, attempt, failed, d =>
        {
            heldAtFault = f.Rig.FirmwareUpdateInProgress;
            faults.Add(d);
        });
        attempt.Outcome = Task.FromResult(outcome);

        Assert.Equal(FlexBase.FirmwareSendResult.TransferFailed, outcome.Result);
        Assert.Single(faults);
        Assert.Equal(outcome.Detail, faults[0]);
        Assert.True(heldAtFault, "the radio was let go before the fault had been handed over");
        Assert.False(f.Rig.FirmwareUpdateInProgress, "a settled send nobody watches still holds the radio");
        string[] said = Said();
        Assert.Equal(1, said.Count(s => s == TransferFaultWords));
        Assert.DoesNotContain(said, s => s == NotSentWords(outcome.Detail));
        Assert.False((bool)SentField.GetValue(f.Rig)!);

        // The watch is not ended by it: it holds the radio again and goes on,
        // writing nothing over the fault text, until the test stops it.
        Assert.Null(FlexBase.NotSentSentence(attempt.Outcome));
        using var watch = Watch.Start(f.Rig, attempt);
        Assert.False(watch.Task.Wait(TimeSpan.FromMilliseconds(500)), "an uncertain transfer ended the watch");
        AssertHeld(f);
        watch.Stop.Cancel();
        Assert.True(watch.Task.Wait(Ceiling));
        Assert.Empty(watch.Phases);
        Assert.False(f.Rig.FirmwareUpdateInProgress, "a settled send, its watch over, still holds the radio");
    }

    /// <summary>A transfer that finished says nothing here and is handed on to discovery.</summary>
    [Fact]
    public void A_finished_transfer_says_nothing_and_is_not_a_fault()
    {
        using var f = NewRig();
        int faults = 0;
        Assert.True(FlexBase.TryAdmitFirmwareAttempt(f.Vendor.Radio, out var attempt));
        var outcome = f.Rig.settleFirmwareSend(f.Vendor.Radio, attempt, Task.CompletedTask, _ => Interlocked.Increment(ref faults));
        Assert.Equal(FlexBase.FirmwareSendResult.Transferred, outcome.Result);
        Assert.Equal(0, faults);
        Assert.Equal("", outcome.Sentence);
        // Other classes may speak into the one transcript; the fault words are not there.
        Assert.DoesNotContain(TransferFaultWords, Said());
        Assert.Null(FlexBase.NotSentSentence(Task.FromResult(outcome)));
    }

    /// <summary>
    /// Which failures count as "nothing reached the radio". Anything not
    /// recognised is uncertain, the cautious side.
    /// </summary>
    [Fact]
    public void Only_failures_before_the_upload_count_as_nothing_reaching_the_radio()
    {
        Assert.True(FlexBase.NothingCouldHaveReachedTheRadio(new FileNotFoundException("Update file does not exist", "x.ssdr")));
        Assert.True(FlexBase.NothingCouldHaveReachedTheRadio(new SmartSdrCommandErrorException("refused", RadioRefusal)));
        Assert.True(FlexBase.NothingCouldHaveReachedTheRadio(new CommandNotSentException("file filename x.ssdr", "test")));
        Assert.True(FlexBase.NothingCouldHaveReachedTheRadio(
            new IOException(FlexBase.FlexLibNoUploadPortMessage + " (\"x\")")));

        Assert.False(FlexBase.NothingCouldHaveReachedTheRadio(
            new IOException("The firmware file transfer to the radio failed", new SocketException())));
        Assert.False(FlexBase.NothingCouldHaveReachedTheRadio(
            new IOException(FlexBase.FlexLibNoUploadPortMessage, new SocketException())));
        Assert.False(FlexBase.NothingCouldHaveReachedTheRadio(new IOException("something else")));
        Assert.False(FlexBase.NothingCouldHaveReachedTheRadio(new InvalidOperationException()));
        Assert.False(FlexBase.NothingCouldHaveReachedTheRadio(null!));
    }

    /// <summary>
    /// The classification reads FlexLib's own exceptions. If an upgrade
    /// rewords or reshapes them, the unusable port would quietly fall to
    /// "uncertain" (cautious, but wrong words): this goes red the same day.
    /// </summary>
    [Fact]
    public void FlexLib_still_throws_the_shapes_the_classification_reads()
    {
        string radio = File.ReadAllText(Path.Combine(RepoRoot(), "FlexLib_API", "FlexLib", "Radio.cs"));
        int strict = radio.IndexOf("public async Task SendUpdateFileOrThrow(", StringComparison.Ordinal);
        Assert.True(strict >= 0, "SendUpdateFileOrThrow is gone from the vendored Radio");
        string body = radio.Substring(strict, Math.Min(4000, radio.Length - strict));

        int port = body.IndexOf("throw new IOException($\"" + FlexBase.FlexLibNoUploadPortMessage, StringComparison.Ordinal);
        int updating = body.IndexOf("_updating = true;", StringComparison.Ordinal);
        int transfer = body.IndexOf("throw new IOException(\"The firmware file transfer to the radio failed\", ex);", StringComparison.Ordinal);
        Assert.True(port >= 0, "the unusable-port throw changed");
        Assert.True(updating > port, "the unusable-port throw no longer comes before the transfer starts");
        Assert.True(transfer > updating, "the transfer failure no longer wraps its cause");
        Assert.Contains("throw new FileNotFoundException(", body.Substring(0, port));
        Assert.Contains("await SendCommandAsync($\"file filename", body.Substring(0, port));
    }

    /// <summary>
    /// The send goes through FlexLib's reporting entry point, in every partial
    /// of FlexBase. Its older name swallows every failure from 4.3.19 on.
    /// </summary>
    [Fact]
    public void The_app_sends_firmware_through_the_reporting_entry_point()
    {
        string source = FlexBasePartials.JoinedText();
        Assert.Contains(".SendUpdateFileOrThrow(path)", source);
        Assert.DoesNotContain(".SendUpdateFile(", source);
    }

    /// <summary>
    /// The Settings dialog shows a send refused on the spot and says no
    /// "sending" over it, starting no watch; otherwise its line is the watch's
    /// progress message, which ends on the refusal's sentence.
    /// </summary>
    [Fact]
    public void The_settings_dialog_checks_for_a_refusal_before_it_says_sending()
    {
        string dialog = File.ReadAllText(Path.Combine(RepoRoot(), "JJFlexWpf", "Dialogs", "SettingsDialog.RadioSetup.cs"));
        int begin = dialog.IndexOf("_rig.BeginFirmwareUpdate(_chosenFirmwarePath,", StringComparison.Ordinal);
        Assert.True(begin >= 0);
        string send = dialog.Substring(begin, Math.Min(5000, dialog.Length - begin));

        int check = send.IndexOf("FlexBase.NotSentSentence(mine?.Outcome)", StringComparison.Ordinal);
        int shown = send.IndexOf("SetupFirmwareFileText.Text = refusedAtOnce;", StringComparison.Ordinal);
        int sending = send.IndexOf("\"settings.radio.firmware.sending_spoken\"", StringComparison.Ordinal);
        int watch = send.IndexOf("_rig.WatchFirmwareUpdateAsync(", StringComparison.Ordinal);
        Assert.True(check >= 0, "the dialog no longer asks whether the send was refused on the spot");
        Assert.True(shown > check, "a send refused on the spot is not shown");
        Assert.True(sending > shown && watch > shown, "\"sending\" or the watch is not behind the refusal check");
        Assert.Contains("else if (mine != null)", send.Substring(shown, sending - shown));
        Assert.Contains("SetupFirmwareFileText.Text = p.Message;", send.Substring(watch));
    }

    // ---- Repairs 3 and 4: one attempt holds a radio at a time ----

    /// <summary>
    /// A second send while the first lives (an update that looks stalled, Send
    /// pressed again): refused, said once, no second file command, and the
    /// first keeps its exemption, its settle, its watch and its hold.
    /// </summary>
    [Fact]
    public void A_second_send_while_one_lives_is_refused_and_changes_nothing_of_the_first()
    {
        using var f = NewRig();
        var first = Begin(f);
        using var watch = Watch.Start(f.Rig, first);
        Assert.True(watch.Sending.Wait(Ceiling), "the watch never reported sending");
        SequenceOfCommand(f, "file filename ");
        Assert.True((bool)SentField.GetValue(f.Rig)!);

        AssertHeld(f);

        Assert.Equal(1, Said().Count(s => s == AlreadyInProgressWords));
        // Nothing of the first changed.
        Assert.True((bool)SentField.GetValue(f.Rig)!, "the refused send cleared the first's restart exemption");
        Assert.False(watch.Task.IsCompleted, "the refused send ended the first's watch");
        Assert.Equal(new[] { FlexBase.FirmwareUpdatePhase.Sending }, watch.Phases);
        Assert.False(first.Outcome.IsCompleted, "the refused send settled the first");
    }

    /// <summary>
    /// Codex's first probe at repair 3: an attempt twenty-one minutes old was
    /// freed, a second was admitted, and the first's late reply then sent
    /// <c>file upload</c> beside it and spoke over it. Now a second is refused
    /// for as long as the first's send is pending, and the late reply carries on
    /// alone.
    /// </summary>
    [Fact]
    public void No_clock_frees_a_send_still_pending()
    {
        using var f = NewRig();
        var first = Begin(f);
        int filename = SequenceOfCommand(f, "file filename ");

        // However old it is: put back any time the attempt keeps by a day.
        foreach (var field in typeof(FlexBase.FirmwareAttempt).GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public))
            if (field.FieldType == typeof(DateTime)) field.SetValue(first, DateTime.UtcNow - TimeSpan.FromDays(1));
        AssertHeld(f);

        f.Vendor.ReplyOk(filename);
        int upload = SequenceOfCommand(f, "file upload ");
        AssertHeld(f);
        Assert.Single(f.Vendor.Transport.Commands, c => c.StartsWith("file upload ", StringComparison.Ordinal));

        f.Vendor.Reply(upload, RadioRefusal, "refused late");
        Assert.Equal(FlexBase.FirmwareSendResult.NotSent, Outcome(first).Result);
        Assert.False(f.Rig.FirmwareUpdateInProgress);
        Begin(f);
    }

    /// <summary>
    /// A disconnect clears FlexLib's reply table, so the send may never settle.
    /// It holds the radio all the same, across a reconnect, and the refusal
    /// tells the operator what clears it.
    /// </summary>
    [Fact]
    public void A_send_a_disconnect_left_unanswered_still_holds_the_radio()
    {
        using var f = NewRig();
        var first = Begin(f);
        int filename = SequenceOfCommand(f, "file filename ");

        DisconnectAndReconnect(f);

        f.Vendor.ReplyOk(filename);
        Assert.False(first.Outcome.Wait(TimeSpan.FromMilliseconds(300)), "the cleared reply reached the send after all");
        AssertHeld(f);
        Assert.Contains("restarting", AlreadyInProgressWords);
    }

    /// <summary>
    /// Why the disconnect is no proof that a send is dead: a reply FlexLib has
    /// already taken from its table resumes the send later, on the caller's
    /// thread, and after a disconnect and a reconnect that send still writes
    /// <c>file upload</c>, on the new connection. If an upgrade turns this red
    /// by ending such a send, the hold after a disconnect can be let go.
    /// </summary>
    [Fact]
    public void A_send_resumed_after_a_disconnect_can_still_send()
    {
        using var f = NewRig();
        var ui = new QueuedContext();
        var was = SynchronizationContext.Current;
        FlexBase.FirmwareAttempt first;
        SynchronizationContext.SetSynchronizationContext(ui);
        try { first = Begin(f); }
        finally { SynchronizationContext.SetSynchronizationContext(was); }

        f.Vendor.ReplyOk(SequenceOfCommand(f, "file filename "));
        DisconnectAndReconnect(f);
        Assert.DoesNotContain(f.Vendor.Transport.Commands, c => c.StartsWith("file upload ", StringComparison.Ordinal));
        AssertHeld(f);

        ui.RunQueued();
        int upload = SequenceOfCommand(f, "file upload ");
        AssertHeld(f);

        f.Vendor.Reply(upload, RadioRefusal, "refused late");
        ui.RunQueued();
        Assert.Equal(FlexBase.FirmwareSendResult.NotSent, Outcome(first).Result);
        Assert.False(f.Rig.FirmwareUpdateInProgress);
    }

    /// <summary>FlexLib's own disconnect, which clears its reply table, then the same Radio connected again.</summary>
    private static void DisconnectAndReconnect(RigOnVendorRadio f)
    {
        var table = (System.Collections.Hashtable)typeof(Radio)
            .GetField("_replyTable", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(f.Vendor.Radio)!;
        // FlexLib's RemoveRadio logs the radio's address; a documentation one, never sent to.
        typeof(Radio).GetField("_ip", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(f.Vendor.Radio, System.Net.IPAddress.Parse("192.0.2.1"));
        f.Vendor.Radio.Disconnect();
        Assert.Empty(table);
        f.Vendor.Transport.Reconnect();
        Assert.True(f.Rig.IsConnected, "the rig no longer counts as connected; a refusal would be for that");
    }

    /// <summary>A window's thread as an await sees it: what is posted runs when the test says.</summary>
    private sealed class QueuedContext : SynchronizationContext
    {
        private readonly Queue<(SendOrPostCallback Run, object? State)> _queue = new();
        public override void Post(SendOrPostCallback d, object? state) { lock (_queue) _queue.Enqueue((d, state)); }
        public void RunQueued()
        {
            while (true)
            {
                (SendOrPostCallback Run, object? State) next;
                lock (_queue) { if (!_queue.TryDequeue(out next)) return; }
                next.Run(next.State);
            }
        }
    }

    /// <summary>
    /// Codex's second probe at repair 3: the refusal lands while the watch is
    /// still reporting its first line. It used to be thrown away, and the watch
    /// went on to say the radio was restarting. It ends the watch, and it is
    /// still the verdict when the watch's time is up as that line returns.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_refusal_during_the_first_line_ends_the_watch(bool timeIsUp)
    {
        TimeSpan was = FlexBase.FirmwareWatchMaxWaitToLeave;
        if (timeIsUp) FlexBase.FirmwareWatchMaxWaitToLeave = TimeSpan.Zero;
        try
        {
            using var f = NewRig();
            var attempt = Begin(f);
            int filename = SequenceOfCommand(f, "file filename ");
            using var watch = Watch.Start(f.Rig, attempt, p =>
            {
                if (p.Phase != FlexBase.FirmwareUpdatePhase.Sending) return;
                f.Vendor.Reply(filename, RadioRefusal, "during the first line");
                attempt.Outcome.Wait(Ceiling);
            });

            Assert.True(watch.Task.Wait(Promptly), "a refusal during the first line did not end the watch");
            Assert.Equal(new[] { FlexBase.FirmwareUpdatePhase.Sending, FlexBase.FirmwareUpdatePhase.NotSent }, watch.Phases);
            Assert.Equal(Outcome(attempt).Sentence, watch.LastMessage);
            Assert.False(f.Rig.FirmwareUpdateInProgress);
        }
        finally { FlexBase.FirmwareWatchMaxWaitToLeave = was; }
    }

    /// <summary>
    /// A send still pending when its watch times out goes on holding the radio,
    /// and lets go when it settles: said then, by the send itself, and a retry
    /// is admitted.
    /// </summary>
    [Fact]
    public void A_send_that_settles_after_its_watch_timed_out_frees_the_radio_then()
    {
        TimeSpan was = FlexBase.FirmwareWatchMaxWaitToLeave;
        FlexBase.FirmwareWatchMaxWaitToLeave = TimeSpan.Zero;
        try
        {
            using var f = NewRig();
            var attempt = Begin(f);
            int filename = SequenceOfCommand(f, "file filename ");
            using var watch = Watch.Start(f.Rig, attempt);
            Assert.True(watch.Task.Wait(Promptly), "the watch did not give up");
            Assert.Equal(new[] { FlexBase.FirmwareUpdatePhase.Sending, FlexBase.FirmwareUpdatePhase.TimedOut }, watch.Phases);
            // The send may still go on, so nothing is promised (repair 5).
            Assert.Equal(NeverRestartedUnknownWords, watch.LastMessage);
            Assert.DoesNotContain(NeverRestartedWords, Said());
            AssertHeld(f);

            f.Vendor.Reply(filename, RadioRefusal, "after the watch");

            var outcome = Outcome(attempt);
            Assert.Equal(FlexBase.FirmwareSendResult.NotSent, outcome.Result);
            Assert.Equal(1, Said().Count(s => s == outcome.Sentence));
            Assert.False(f.Rig.FirmwareUpdateInProgress, "a late settle did not free the radio");
            Begin(f);
        }
        finally { FlexBase.FirmwareWatchMaxWaitToLeave = was; }
    }

    /// <summary>
    /// The settle lets go of the radio last, after all it says and changes, so
    /// no newer attempt exists for it to speak over (pinned from source; the
    /// fault callback's own check is in the mid-upload test).
    /// </summary>
    [Fact]
    public void The_settle_lets_go_of_the_radio_last()
    {
        string source = File.ReadAllText(Path.Combine(RepoRoot(), "Radios", "FlexBase.Firmware.cs")).Replace("\r\n", "\n");
        string settle = SourceMember.CSharp(source, "internal FirmwareSendOutcome settleFirmwareSend(");
        int release = settle.IndexOf("EndFirmwareAttemptHalf(attempt, send: true)", StringComparison.Ordinal);
        Assert.True(release > settle.LastIndexOf("ScreenReaderOutput.Speak(", StringComparison.Ordinal)
            && release > settle.LastIndexOf("onTransferFault?.Invoke(", StringComparison.Ordinal)
            && release > settle.LastIndexOf("settleFirmwareExemption(", StringComparison.Ordinal),
            "the settle lets go of the radio before it has finished");
    }

    /// <summary>A watch asked for once another attempt has the radio says nothing and takes nothing.</summary>
    [Fact]
    public void A_watch_started_after_another_attempt_took_the_radio_says_nothing()
    {
        using var f = NewRig();
        Assert.Equal(GuardedOutcome.Done, f.Rig.BeginFirmwareUpdate(_image + ".gone", out var older));
        var newer = Begin(f);
        using var newWatch = Watch.Start(f.Rig, newer);
        Assert.True(newWatch.Sending.Wait(Ceiling), "the newer watch never reported sending");

        using var oldWatch = Watch.Start(f.Rig, older);
        Assert.True(oldWatch.Task.Wait(Promptly), "a watch ran on an attempt that lost its radio");
        Assert.Empty(oldWatch.Phases);
        Assert.False(newWatch.Task.IsCompleted);
        AssertHeld(f);
    }

    /// <summary>
    /// One rig, two radios: the first radio's send settling late does not clear
    /// the restart exemption the send to the second set, nor free the second.
    /// </summary>
    [Fact]
    public void A_settle_for_one_radio_leaves_another_radios_attempt_alone()
    {
        using var f = NewRig();
        using var other = NewRig();
        var first = Begin(f);
        int filename = SequenceOfCommand(f, "file filename ");
        var radioField = typeof(FlexBase).GetField("theRadio", BindingFlags.Instance | BindingFlags.NonPublic)!;
        radioField.SetValue(f.Rig, other.Vendor.Radio);
        try
        {
            Begin(f);
            f.Vendor.Reply(filename, RadioRefusal, "the first radio");
            Assert.Equal(FlexBase.FirmwareSendResult.NotSent, Outcome(first).Result);
            Assert.True((bool)SentField.GetValue(f.Rig)!, "one radio's settle cleared the other's restart exemption");
            Assert.True(f.Rig.FirmwareUpdateInProgress, "one radio's settle freed the other");
        }
        finally { radioField.SetValue(f.Rig, f.Vendor.Radio); }
        Assert.False(f.Rig.FirmwareUpdateInProgress);
    }

    /// <summary>
    /// A send proven not sent after the watch saw the radio leave still ends
    /// the watch, with its sentence (Codex reproduced the old watch ignoring it).
    /// </summary>
    [Fact]
    public void A_send_not_sent_ends_a_watch_already_past_the_restart()
    {
        TimeSpan was = FlexBase.FirmwareWatchPollInterval;
        FlexBase.FirmwareWatchPollInterval = TimeSpan.FromMilliseconds(50);
        try
        {
            using var f = NewRig();
            var attempt = Begin(f);
            // The fake serial is in no discovery list, so the radio "leaves" at the first poll.
            using var watch = Watch.Start(f.Rig, attempt);
            Assert.True(watch.Restarting.Wait(Ceiling), "the watch never reached the restart");

            f.Vendor.Reply(SequenceOfCommand(f, "file filename "), RadioRefusal, "late");

            var outcome = Outcome(attempt);
            Assert.Equal(FlexBase.FirmwareSendResult.NotSent, outcome.Result);
            Assert.True(watch.Task.Wait(Promptly), "a send proven not sent did not end a watch past the restart");
            Assert.Equal(new[] { FlexBase.FirmwareUpdatePhase.Sending, FlexBase.FirmwareUpdatePhase.RadioRestarting,
                FlexBase.FirmwareUpdatePhase.NotSent }, watch.Phases);
            Assert.Equal(outcome.Sentence, watch.LastMessage);
            Assert.False(f.Rig.FirmwareUpdateInProgress);
        }
        finally { FlexBase.FirmwareWatchPollInterval = was; }
    }

    /// <summary>After a send not sent and the end of its watch, a retry is admitted and sends.</summary>
    [Fact]
    public void A_retry_after_a_send_not_sent_is_admitted()
    {
        using var f = NewRig();
        var first = Begin(f);
        using var watch = Watch.Start(f.Rig, first);
        Assert.True(watch.Sending.Wait(Ceiling), "the watch never reported sending");
        f.Vendor.Reply(SequenceOfCommand(f, "file filename "), RadioRefusal, "not now");
        Assert.True(watch.Task.Wait(Promptly), "the watch went on after a send not sent");
        Assert.False(f.Rig.FirmwareUpdateInProgress);

        Assert.NotSame(first, Begin(f));
        var until = DateTime.UtcNow + Ceiling;
        while (f.Vendor.Transport.Commands.Count(c => c.StartsWith("file filename ", StringComparison.Ordinal)) < 2
               && DateTime.UtcNow < until) Thread.Sleep(5);
        Assert.Equal(2, f.Vendor.Transport.Commands.Count(c => c.StartsWith("file filename ", StringComparison.Ordinal)));
        Assert.True(f.Rig.FirmwareUpdateInProgress);
    }

    /// <summary>
    /// A send refused on the spot (no watch ever starts, as in the dialog)
    /// leaves the radio free, and the retry is admitted and sends.
    /// </summary>
    [Fact]
    public void A_retry_after_a_send_refused_on_the_spot_is_admitted()
    {
        using var f = NewRig();
        Assert.Equal(GuardedOutcome.Done, f.Rig.BeginFirmwareUpdate(_image + ".gone", out var first));
        Assert.NotNull(FlexBase.NotSentSentence(first.Outcome));
        Assert.False(f.Rig.FirmwareUpdateInProgress, "a send refused on the spot still holds the radio");

        Assert.Null(FlexBase.NotSentSentence(Begin(f).Outcome));
        SequenceOfCommand(f, "file filename " + Path.GetFileName(_image));
        Assert.True(f.Rig.FirmwareUpdateInProgress);
    }

    /// <summary>
    /// The dialog decides Send in one place, off while an attempt holds the
    /// radio, and asks it again every second, so it comes back when the attempt
    /// really ends; it watches the attempt Begin handed it (pinned from source).
    /// </summary>
    [Fact]
    public void The_settings_dialog_holds_send_until_the_attempt_really_ends()
    {
        string dialog = DialogSource("SettingsDialog.RadioSetup.cs");
        string decides = SourceMember.CSharp(dialog, "private void UpdateSendFirmwareButton()");
        Assert.Contains("&& !_rig.FirmwareUpdateInProgress", decides);
        Assert.Equal(1, dialog.Split("SetupSendFirmwareButton.IsEnabled =").Length - 1);
        Assert.Contains("UpdateSendFirmwareButton();", SourceMember.CSharp(dialog, "private void RefreshFirmwareStatus()"));

        // Every second, before the follow decides nothing changed.
        string follow = SourceMember.CSharp(DialogSource("SettingsDialog.ConnectionFollow.cs"), "private void FollowConnection()");
        int asked = follow.IndexOf("UpdateSendFirmwareButton();", StringComparison.Ordinal);
        Assert.True(asked >= 0 && asked < follow.IndexOf("if (step != ConnectionFollowStep.Refresh) return;", StringComparison.Ordinal),
            "Send no longer comes back when an attempt ends with no connection change");

        string send = SourceMember.CSharp(dialog, "private void SetupSendFirmwareButton_Click(");
        Assert.Contains("_rig.BeginFirmwareUpdate(_chosenFirmwarePath, out mine,", send);
        int watch = send.IndexOf("_rig.WatchFirmwareUpdateAsync(", StringComparison.Ordinal);
        Assert.True(watch >= 0);
        Assert.StartsWith("mine,", send.Substring(watch + "_rig.WatchFirmwareUpdateAsync(".Length).TrimStart());
        Assert.True(send.IndexOf("UpdateSendFirmwareButton();", watch, StringComparison.Ordinal) > watch, "Send is not turned off when an attempt starts");
        Assert.Contains("SetupFirmwareFileText.Text = _rig.LastFirmwareStartRefusal;", send);
    }

    /// <summary>
    /// A line for an attempt or a radio the dialog no longer shows is dropped
    /// (pinned from source).
    /// </summary>
    [Fact]
    public void The_settings_dialog_drops_a_line_for_a_radio_it_no_longer_shows()
    {
        string dialog = DialogSource("SettingsDialog.RadioSetup.cs");
        string shows = SourceMember.CSharp(dialog, "private bool ShowsFirmwareAttempt(");
        Assert.Contains("!ReferenceEquals(_firmwareAttempt, attempt)) return false;", shows);
        Assert.Contains("string shown = RadioIdentity(_rig);", shows);
        Assert.Contains("string.Equals(shown, attempt.RadioSerial, StringComparison.OrdinalIgnoreCase)", shows);

        string send = SourceMember.CSharp(dialog, "private void SetupSendFirmwareButton_Click(");
        const string gate = "if (!ShowsFirmwareAttempt(mine)) return;";
        int watch = send.IndexOf("_rig.WatchFirmwareUpdateAsync(", StringComparison.Ordinal);
        int faultGate = send.IndexOf(gate, StringComparison.Ordinal);
        int fault = send.IndexOf("\"settings.radio.firmware.transfer_fault\"", StringComparison.Ordinal);
        int lineGate = send.IndexOf(gate, watch, StringComparison.Ordinal);
        int line = send.IndexOf("SetupFirmwareFileText.Text = p.Message;", StringComparison.Ordinal);
        Assert.True(faultGate >= 0 && fault > faultGate && fault < watch, "a fault for a radio no longer shown is written");
        Assert.True(lineGate > watch && line > lineGate, "a line for a radio no longer shown is written");
    }

    // ---- Repair 5: the right radio, and nothing promised that is not known ----

    /// <summary>
    /// A radio that never restarts: "nothing has been damaged" only when the
    /// send is known to have finished. One that broke off partway may have
    /// delivered anything. (A send still pending is in
    /// <see cref="A_send_that_settles_after_its_watch_timed_out_frees_the_radio_then"/>.)
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_watch_that_gives_up_says_only_what_the_send_proved(bool finished)
    {
        TimeSpan was = FlexBase.FirmwareWatchMaxWaitToLeave;
        FlexBase.FirmwareWatchMaxWaitToLeave = TimeSpan.Zero;
        try
        {
            using var f = NewRig();
            Assert.True(FlexBase.TryAdmitFirmwareAttempt(f.Vendor.Radio, out var attempt));
            Task transfer = finished ? Task.CompletedTask : Task.FromException(
                new IOException("The firmware file transfer to the radio failed", new SocketException((int)SocketError.ConnectionReset)));
            attempt.Outcome = Task.FromResult(f.Rig.settleFirmwareSend(f.Vendor.Radio, attempt, transfer, null!));

            using var watch = Watch.Start(f.Rig, attempt);
            Assert.True(watch.Task.Wait(Promptly), "the watch did not give up");

            string expected = finished ? NeverRestartedWords : NeverRestartedUnknownWords;
            Assert.Equal(FlexBase.FirmwareUpdatePhase.TimedOut, watch.Phases.Last());
            Assert.Equal(expected, watch.LastMessage);
            Assert.Equal(1, Said().Count(s => s == expected));
            Assert.DoesNotContain(finished ? NeverRestartedUnknownWords : NeverRestartedWords, Said());
        }
        finally { FlexBase.FirmwareWatchMaxWaitToLeave = was; }
    }

    /// <summary>
    /// An image whose name says it is for the other family of radio is refused
    /// by the preflight, and again at the write, said once, with no file command
    /// sent and the radio left free. The right family, and a name that says
    /// none, go ahead.
    /// </summary>
    [Theory]
    [InlineData("FLEX-6300", "FLEX-9600_v4.3.19.1.ssdr", "FLEX-9600", "FLEX-6x00")]
    [InlineData("FLEX-8600", "flex-6X00_v4.3.19.1.ssdr", "FLEX-6x00", "FLEX-9600")]
    [InlineData("FLEX-6300", "FLEX-6x00_v4.3.19.1.ssdr", null, null)]
    [InlineData("FLEX-8600", "FLEX-9600_v4.3.19.1.ssdr", null, null)]
    [InlineData("FLEX-6300", "renamed.ssdr", null, null)]
    [InlineData("FLEX-8600", "renamed.ssdr", null, null)]
    public void An_image_for_another_family_of_radio_is_never_sent(string model, string name, string? imageFamily, string? radioFamily)
    {
        using var f = NewRig();
        typeof(Radio).GetProperty(nameof(Radio.Model))!.GetSetMethod(nonPublic: true)!.Invoke(f.Vendor.Radio, new object[] { model });
        string dir = Path.Combine(Path.GetTempPath(), "jjflex-family-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string image = Path.Combine(dir, name);
            File.WriteAllBytes(image, new byte[] { 1, 2, 3, 4 });
            var check = f.Rig.PreflightFirmwareUpdate(image);
            var started = f.Rig.BeginFirmwareUpdate(image, out var attempt);

            if (imageFamily == null)
            {
                Assert.True(check.CanProceed, check.BlockReason);
                Assert.Equal(GuardedOutcome.Done, started);
                SequenceOfCommand(f, "file filename " + name);
                return;
            }
            string refusal = Lexicon.Get("settings.firmware.wrong_family", ("imageFamily", imageFamily), ("radioFamily", radioFamily!));
            Assert.Contains(imageFamily, refusal);
            Assert.Contains(radioFamily!, refusal);
            Assert.False(check.CanProceed);
            Assert.Equal(refusal, check.BlockReason);
            Assert.Equal(GuardedOutcome.Failed, started);
            Assert.Null(attempt);
            Assert.Equal(refusal, f.Rig.LastFirmwareStartRefusal);
            Assert.Equal(1, Said().Count(s => s == refusal));
            Assert.DoesNotContain(f.Vendor.Transport.Commands, c => c.StartsWith("file ", StringComparison.Ordinal));
            Assert.False(f.Rig.FirmwareUpdateInProgress, "a refused image holds the radio");
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    /// <summary>
    /// The dialog remembers which radio an image was chosen for, and drops it
    /// once another is shown (pinned from source).
    /// </summary>
    [Fact]
    public void The_settings_dialog_drops_an_image_chosen_for_another_radio()
    {
        string dialog = DialogSource("SettingsDialog.RadioSetup.cs");
        string decides = SourceMember.CSharp(dialog, "private void UpdateSendFirmwareButton()");
        int other = decides.IndexOf("!string.Equals(shown, _chosenFirmwareFor, StringComparison.OrdinalIgnoreCase)", StringComparison.Ordinal);
        int dropped = decides.IndexOf("_chosenFirmwarePath = string.Empty;", StringComparison.Ordinal);
        Assert.Contains("string shown = RadioIdentity(_rig);", decides);
        Assert.Contains("shown.Length > 0", decides);
        Assert.True(other >= 0 && dropped > other && decides.IndexOf("SetupSendFirmwareButton.IsEnabled =", StringComparison.Ordinal) > dropped,
            "an image chosen for another radio is not dropped before Send is decided");

        // The radio at the press, not the one shown when a download ends.
        string get = SourceMember.CSharp(dialog, "private async void SetupGetFirmwareButton_Click(");
        int captured = get.IndexOf("string chosenFor = RadioIdentity(_rig);", StringComparison.Ordinal);
        Assert.True(captured >= 0 && captured < get.IndexOf("await ", StringComparison.Ordinal));
        Assert.Contains("_chosenFirmwareFor = chosenFor;", get);
        Assert.Contains("_chosenFirmwareFor = RadioIdentity(_rig);", SourceMember.CSharp(dialog, "private void SetupChooseFirmwareButton_Click("));
    }

    private static string DialogSource(string file) =>
        File.ReadAllText(Path.Combine(RepoRoot(), "JJFlexWpf", "Dialogs", file)).Replace("\r\n", "\n");

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "JJFlexRadio.sln")))
            dir = dir.Parent;
        Assert.True(dir != null, "could not find the repository root from " + AppContext.BaseDirectory);
        return dir!.FullName;
    }
}
