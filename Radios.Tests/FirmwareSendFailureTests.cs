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
/// repairs 1 and 2).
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
/// <c>onTransferFault</c>; a failure during the transfer keeps the old words
/// and the watch, because what the radio did is uncertain.</para>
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
    private static readonly FieldInfo SettledField =
        typeof(FlexBase).GetField("_firmwareTransferSettled", BindingFlags.Instance | BindingFlags.NonPublic)!;
    private static readonly FieldInfo LastSendField =
        typeof(FlexBase).GetField("_lastFirmwareSend", BindingFlags.Instance | BindingFlags.NonPublic)!;

    private static string TransferFaultWords => Lexicon.Get("settings.firmware.transfer_fault");
    private static string SendingWords => Lexicon.Get("settings.firmware.sending");
    private static string NotSentWords(string detail) => Lexicon.Get("settings.firmware.not_sent", ("detail", detail));

    /// <summary>A rig the send is allowed from: connected, over the LAN, no hold.</summary>
    private static RigOnVendorRadio NewRig()
    {
        var f = new RigOnVendorRadio("fw-" + Guid.NewGuid().ToString("N"));
        f.Rig.SuppressSpeech = true;
        typeof(FlexBase).GetField("_IsConnected", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(f.Rig, true);
        Assert.False(f.Rig.IsWanConnection);
        Assert.True(SentField != null && SettledField != null && LastSendField != null,
            "FlexBase's firmware fields moved; these tests would be vacuous");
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
    private sealed class Watch
    {
        public readonly List<FlexBase.FirmwareUpdateProgress> Lines = new();
        public readonly ManualResetEventSlim Sending = new(false);
        public readonly CancellationTokenSource Stop = new();
        public Task Task = Task.CompletedTask;

        public static Watch Start(FlexBase rig, string serial)
        {
            var w = new Watch();
            w.Task = rig.WatchFirmwareUpdateAsync(serial, PreviousVersion,
                onProgress: p =>
                {
                    lock (w.Lines) w.Lines.Add(p);
                    if (p.Phase == FlexBase.FirmwareUpdatePhase.Sending) w.Sending.Set();
                },
                speakResult: true, cancellationToken: w.Stop.Token);
            return w;
        }

        public FlexBase.FirmwareUpdatePhase[] Phases { get { lock (Lines) return Lines.Select(l => l.Phase).ToArray(); } }
        public string LastMessage { get { lock (Lines) return Lines.Last().Message; } }
    }

    private static FlexBase.FirmwareSendOutcome Outcome(RigOnVendorRadio f)
    {
        var send = f.Rig.LastFirmwareSend;
        Assert.NotNull(send);
        Assert.True(send!.Wait(Ceiling), "the send never settled");
        var settled = (Task)SettledField.GetValue(f.Rig)!;
        Assert.True(settled.Wait(Ceiling), "the transfer never settled");
        return send.Result;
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

        Assert.Equal(GuardedOutcome.Done, f.Rig.BeginFirmwareUpdate(_image, _ => Interlocked.Increment(ref faults)));
        // Not refused on the spot, so the dialog says "sending" and starts the watch.
        Assert.Null(FlexBase.NotSentSentence(f.Rig.LastFirmwareSend));
        var watch = Watch.Start(f.Rig, f.Vendor.Radio.Serial);
        Assert.True(watch.Sending.Wait(Ceiling), "the watch never reported sending");

        refuse(f);

        var outcome = Outcome(f);
        Assert.Equal(FlexBase.FirmwareSendResult.NotSent, outcome.Result);
        Assert.Contains(detailContains, outcome.Detail);
        string expected = NotSentWords(outcome.Detail);
        Assert.Equal(expected, outcome.Sentence);
        Assert.Contains(outcome.Detail, expected);

        // The watch ended before it ever polled, on the refusal's sentence.
        Assert.True(watch.Task.Wait(Promptly), "the watch went on after the send was refused before anything moved");
        Assert.Equal(new[] { FlexBase.FirmwareUpdatePhase.Sending, FlexBase.FirmwareUpdatePhase.NotSent }, watch.Phases);
        Assert.Equal(expected, watch.LastMessage);
        Assert.Equal(SendingWords, watch.Lines[0].Message);
        Assert.True(watch.Lines[1].IsTerminal);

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
        Assert.Equal(GuardedOutcome.Done, f.Rig.BeginFirmwareUpdate(_image, _ => Interlocked.Increment(ref faults)));

        string? line = FlexBase.NotSentSentence(f.Rig.LastFirmwareSend);
        Assert.NotNull(line);
        var outcome = Outcome(f);
        Assert.Equal(FlexBase.FirmwareSendResult.NotSent, outcome.Result);
        Assert.Contains(detailContains, outcome.Detail);
        Assert.Equal(NotSentWords(outcome.Detail), line);

        var watch = Watch.Start(f.Rig, f.Vendor.Radio.Serial);
        Assert.True(watch.Task.Wait(Promptly), "a watch on a send refused on the spot did not end at once");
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
        Assert.Equal(GuardedOutcome.Done, f.Rig.BeginFirmwareUpdate(_image));
        f.Vendor.Reply(SequenceOfCommand(f, "file filename "), RadioRefusal, "not now");
        Assert.Equal(FlexBase.FirmwareSendResult.NotSent, Outcome(f).Result);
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
    /// uncertain, so the old words are said, the dialog's fault text is fed, and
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

        var outcome = f.Rig.settleFirmwareSend(f.Vendor.Radio, failed, d => { lock (faults) faults.Add(d); });

        Assert.Equal(FlexBase.FirmwareSendResult.TransferFailed, outcome.Result);
        Assert.Single(faults);
        Assert.Equal(outcome.Detail, faults[0]);
        string[] said = Said();
        Assert.Equal(1, said.Count(s => s == TransferFaultWords));
        Assert.DoesNotContain(said, s => s == NotSentWords(outcome.Detail));
        Assert.False((bool)SentField.GetValue(f.Rig)!);

        // The watch is not ended by it: still waiting for the radio after
        // "sending", until the test stops it.
        LastSendField.SetValue(f.Rig, Task.FromResult(outcome));
        Assert.Null(FlexBase.NotSentSentence(f.Rig.LastFirmwareSend));
        var watch = Watch.Start(f.Rig, f.Vendor.Radio.Serial);
        Assert.True(watch.Sending.Wait(Ceiling), "the watch never reported sending");
        Assert.False(watch.Task.Wait(TimeSpan.FromMilliseconds(500)), "an uncertain transfer ended the watch");
        watch.Stop.Cancel();
        Assert.True(watch.Task.Wait(Ceiling));
        Assert.Equal(new[] { FlexBase.FirmwareUpdatePhase.Sending }, watch.Phases);
    }

    /// <summary>A transfer that finished says nothing here and is handed on to discovery.</summary>
    [Fact]
    public void A_finished_transfer_says_nothing_and_is_not_a_fault()
    {
        using var f = NewRig();
        int faults = 0;
        var outcome = f.Rig.settleFirmwareSend(f.Vendor.Radio, Task.CompletedTask, _ => Interlocked.Increment(ref faults));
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

        int check = send.IndexOf("FlexBase.NotSentSentence(_rig.LastFirmwareSend)", StringComparison.Ordinal);
        int shown = send.IndexOf("SetupFirmwareFileText.Text = refusedAtOnce;", StringComparison.Ordinal);
        int sending = send.IndexOf("\"settings.radio.firmware.sending_spoken\"", StringComparison.Ordinal);
        int watch = send.IndexOf("_rig.WatchFirmwareUpdateAsync(", StringComparison.Ordinal);
        Assert.True(check >= 0, "the dialog no longer asks whether the send was refused on the spot");
        Assert.True(shown > check, "a send refused on the spot is not shown");
        Assert.True(sending > shown && watch > shown, "\"sending\" or the watch is not behind the refusal check");
        Assert.Contains("else if (started == GuardedOutcome.Done)", send.Substring(shown, sending - shown));
        Assert.Contains("SetupFirmwareFileText.Text = p.Message;", send.Substring(watch));
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "JJFlexRadio.sln")))
            dir = dir.Parent;
        Assert.True(dir != null, "could not find the repository root from " + AppContext.BaseDirectory);
        return dir!.FullName;
    }
}
