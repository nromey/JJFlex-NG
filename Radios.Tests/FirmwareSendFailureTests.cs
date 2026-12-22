using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Radios.Tests.StationConnect;
using Xunit;

namespace Radios.Tests;

/// <summary>
/// A firmware send that fails before or during its transfer reaches
/// <c>BeginFirmwareUpdate</c>'s <c>onTransferFault</c>, and so is announced
/// (4.3 step 2 repair 1).
/// </summary>
/// <remarks>
/// <para>In FlexLib 4.2.20 <c>Radio.SendUpdateFile</c> awaited
/// <c>file filename</c> and <c>file upload</c> outside its transfer catch, so a
/// radio refusing either faulted the task and the operator heard the failure.
/// FlexLib 4.3.19 moved the body into a new <c>SendUpdateFileOrThrow</c> and made
/// the old name a wrapper that catches and drops EVERYTHING it throws. The app
/// still called the old name, so a refused update completed "successfully",
/// nothing was said, and the Settings watcher waited out its whole ceiling on
/// a radio that had been sent nothing. Found by Codex's check of the 4.3.19
/// merge.</para>
/// <para>Every test here runs the real <c>BeginFirmwareUpdate</c> over the
/// vendored Radio and its fake command transport, and answers the commands
/// the way a radio does, by sequence number. Nothing here gets as far as an
/// upload: each failure ends the send before FlexLib would open its upload
/// connection, so no socket is created and no radio, window or sound is
/// involved. The failure INSIDE the transfer (the upload connection or copy
/// throwing) is the same fault path, but reaching it needs FlexLib to build a
/// TCP client, so it is not driven here.</para>
/// <para>Positive control, run by hand at the repair: with
/// <c>FlexBase.Firmware.cs</c> calling <c>SendUpdateFile</c> again, every
/// behaviour test here goes red (the callback never fires) and the source pin
/// goes red too.</para>
/// </remarks>
[Collection(RadioConfigStaticsCollection.Name)]
public sealed class FirmwareSendFailureTests : IDisposable
{
    private readonly RadioConfigStaticsScope _scope = new(nameof(FirmwareSendFailureTests));
    private readonly string _image;

    public FirmwareSendFailureTests()
    {
        _image = Path.Combine(Path.GetTempPath(),
            "jjflex-repair1-image-" + Guid.NewGuid().ToString("N") + ".ssdr");
        File.WriteAllBytes(_image, new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 });
    }

    public void Dispose()
    {
        try { File.Delete(_image); } catch { }
        _scope.Dispose();
    }

    private const uint RadioRefusal = 0x50000015;
    private static readonly TimeSpan Ceiling = TimeSpan.FromSeconds(10);

    private static readonly FieldInfo SentField =
        typeof(FlexBase).GetField("_firmwareUpdateSent", BindingFlags.Instance | BindingFlags.NonPublic)!;
    private static readonly FieldInfo SettledField =
        typeof(FlexBase).GetField("_firmwareTransferSettled", BindingFlags.Instance | BindingFlags.NonPublic)!;

    /// <summary>A rig the send is allowed from: connected, over the LAN, no hold.</summary>
    private static RigOnVendorRadio NewRig()
    {
        var f = new RigOnVendorRadio("repair1-" + Guid.NewGuid().ToString("N"));
        f.Rig.SuppressSpeech = true;
        typeof(FlexBase).GetField("_IsConnected", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(f.Rig, true);
        Assert.False(f.Rig.IsWanConnection);
        Assert.True(SentField != null && SettledField != null,
            "FlexBase's firmware fields moved; these tests would be vacuous");
        return f;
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

    /// <summary>
    /// The fault reached the callback, the transfer settled, and nothing is left
    /// claiming an update: our flag is clear and FlexLib is not updating.
    /// </summary>
    private static string AssertTheFaultWasReported(RigOnVendorRadio f, Task<string> fault)
    {
        Assert.True(fault.Wait(Ceiling),
            "onTransferFault never fired: the send failed and the operator would hear nothing");
        var settled = (Task)SettledField.GetValue(f.Rig)!;
        Assert.True(settled.Wait(Ceiling), "the transfer never settled");
        Assert.False((bool)SentField.GetValue(f.Rig)!);
        Assert.False(FlexBase.RadioReportsUpdating(f.Vendor.Radio));
        return fault.Result;
    }

    private GuardedOutcome Begin(RigOnVendorRadio f, TaskCompletionSource<string> fault) =>
        f.Rig.BeginFirmwareUpdate(_image, detail => fault.TrySetResult(detail));

    [Fact]
    public void A_radio_refusing_file_filename_reaches_the_fault_callback()
    {
        using var f = NewRig();
        var fault = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

        Assert.Equal(GuardedOutcome.Done, Begin(f, fault));
        int seq = SequenceOfCommand(f, "file filename " + Path.GetFileName(_image));
        f.Vendor.Reply(seq, RadioRefusal, "not now");

        string detail = AssertTheFaultWasReported(f, fault.Task);
        Assert.Contains("not now", detail);
        // The refusal ended the send: no upload was asked for.
        Assert.DoesNotContain(f.Vendor.Transport.Commands, c => c.StartsWith("file upload", StringComparison.Ordinal));
    }

    [Fact]
    public void A_radio_refusing_file_upload_reaches_the_fault_callback()
    {
        using var f = NewRig();
        var fault = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

        Assert.Equal(GuardedOutcome.Done, Begin(f, fault));
        f.Vendor.ReplyOk(SequenceOfCommand(f, "file filename "));
        int upload = SequenceOfCommand(f, "file upload 8 update");
        f.Vendor.Reply(upload, RadioRefusal, "no room");

        Assert.Contains("no room", AssertTheFaultWasReported(f, fault.Task));
    }

    /// <summary>
    /// The radio accepts both commands but names no usable upload port, so the
    /// image cannot go anywhere: a failed transfer, ended before FlexLib opens
    /// a connection.
    /// </summary>
    [Fact]
    public void An_upload_port_that_will_not_parse_reaches_the_fault_callback()
    {
        using var f = NewRig();
        var fault = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

        Assert.Equal(GuardedOutcome.Done, Begin(f, fault));
        f.Vendor.ReplyOk(SequenceOfCommand(f, "file filename "));
        f.Vendor.Reply(SequenceOfCommand(f, "file upload "), 0, "not-a-port");

        Assert.Contains("upload port", AssertTheFaultWasReported(f, fault.Task));
    }

    /// <summary>
    /// The file command never leaves this machine (MIGRATION.md item 35's local
    /// refusal): the radio was sent nothing, and that is a failure too.
    /// </summary>
    [Fact]
    public void A_file_command_that_was_never_sent_reaches_the_fault_callback()
    {
        using var f = NewRig();
        f.Vendor.Transport.RefuseBeforeWriterOf = "file filename";
        var fault = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

        Assert.Equal(GuardedOutcome.Done, Begin(f, fault));

        Assert.Contains("was not sent", AssertTheFaultWasReported(f, fault.Task));
        Assert.DoesNotContain(f.Vendor.Transport.Commands, c => c.StartsWith("file ", StringComparison.Ordinal));
    }

    /// <summary>The image is gone by the time the send starts: nothing is sent, and it is said.</summary>
    [Fact]
    public void A_missing_image_reaches_the_fault_callback()
    {
        using var f = NewRig();
        File.Delete(_image);
        var fault = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

        Assert.Equal(GuardedOutcome.Done, Begin(f, fault));

        AssertTheFaultWasReported(f, fault.Task);
        Assert.DoesNotContain(f.Vendor.Transport.Commands, c => c.StartsWith("file ", StringComparison.Ordinal));
    }

    /// <summary>
    /// The send goes through FlexLib's reporting entry point, in every partial
    /// of FlexBase. Its older name swallows every failure from 4.3.19 on, so
    /// going back to it silences all of the above.
    /// </summary>
    [Fact]
    public void The_app_sends_firmware_through_the_reporting_entry_point()
    {
        string source = FlexBasePartials.JoinedText();
        Assert.Contains(".SendUpdateFileOrThrow(path)", source);
        Assert.DoesNotContain(".SendUpdateFile(", source);
    }
}
