using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using Radios;
using Xunit;
using Keys = System.Windows.Forms.Keys;

namespace JJFlexWpf.Tests;

/// <summary>
/// The bridge to a layer window (#749) as the host wires it: which second keys
/// start it, and the hook's own callback with it running. The rules are
/// <c>Radios.Tests</c>' <c>SystemWideKeyBridgeTests</c>.
/// </summary>
/// <remarks>
/// Windowless: an MTA thread, no hook installed, no dispatcher handed to the
/// hook, so nothing it posts runs. The callback is called directly, as in
/// <see cref="HookCallbackTraceTests"/>, with function keys no keyboard here
/// has. The callback does read the real keyboard's Ctrl, Alt and Shift, and
/// whether a key held by the bridge was down already, which some tests ask of
/// Space. So each test waits until the operator at the desk has none of the
/// four down.
/// </remarks>
public sealed class LayerKeyBridgeTests : IDisposable
{
    private const uint VkF21 = 0x84, VkF22 = 0x85, VkF23 = 0x86, VkF24 = 0x87;
    private const int WmKeyDown = 0x0100, WmKeyUp = 0x0101;
    private const BindingFlags Any = BindingFlags.NonPublic | BindingFlags.Static;

    private readonly SystemWideKeySet _keysWere = SystemWideKeys.Current;
    private static readonly SystemWideKeyDecider Decider =
        (SystemWideKeyDecider)typeof(SystemWideKeys).GetField("_decider", Any)!.GetValue(null)!;

    private SystemWideLayerRequest _request = null!;
    private IReadOnlyList<SystemWideHeldKey>? Take() => SystemWideKeys.TakeHeldKeys(_request);

    public LayerKeyBridgeTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.False(SystemWideKeys.Installed, "precondition: no hook is installed in the test process");
        Assert.True(SpinWait.SpinUntil(NoKeyThatMattersIsDown, TimeSpan.FromSeconds(30)),
            "precondition: a Ctrl, Alt, Shift or Space key was held down at the desk for thirty seconds");
        Decider.Reset();
        SystemWideKeys.Apply(new SystemWideKeySet(true, true, Keys.F23, Keys.F24, Keys.None));
        Decider.LayerDoors = new HashSet<Keys> { Keys.F22 };
    }

    public void Dispose()
    {
        Decider.LayerDoors = new HashSet<Keys>();
        Decider.Reset();
        SystemWideKeys.Apply(_keysWere);
    }

    [Fact]
    public void The_keys_that_start_the_bridge_are_exactly_the_rows_that_open_a_layer()
    {
        var rows = KeyInventory.All().Where(e => e.Context == KeyLayerHelp.LeaderContext).ToList();
        SystemWideKeys.HoldKeysForLayerWindow();
        int doors = 0;
        foreach (var row in rows)
            foreach (Keys chord in LeaderChordParser.ParseDisplay(row.KeyDisplay, row.ExcludedKeys))
            {
                if (chord == Keys.Escape) continue;   // cancels the JJ key; never a second key
                var d = new SystemWideKeyDecider { Set = SystemWideKeySet.Defaults, LayerDoors = Decider.LayerDoors };
                d.NoteMoment(0, anotherProgramInFront: true, ShiftSide.None);
                d.Decide((uint)Keys.J, true, new SystemWideModifiers(true, false, true));
                d.Decide((uint)Keys.J, false, default);
                var held = new SystemWideModifiers((chord & Keys.Control) != 0, (chord & Keys.Alt) != 0, (chord & Keys.Shift) != 0);
                Assert.Equal(SystemWideAction.LeaderKey, d.Decide((uint)(chord & Keys.KeyCode), true, held).Action);
                Assert.True(d.HoldingAt(0) == row.OpensLayer.Length > 0, row.KeyDisplay);
                if (d.HoldingAt(0)) doors++;
            }
        Assert.Equal(Decider.LayerDoors.Count, doors);
        // Positive control: the doors known today are among them.
        Assert.Superset(new HashSet<Keys> { Keys.A, Keys.B, Keys.F, Keys.N, Keys.T }, new HashSet<Keys>(Decider.LayerDoors));
    }

    [Fact]
    public void Until_the_layer_window_is_wired_the_hook_holds_nothing()
    {
        // Nobody in the application calls the switch yet, so an operator's
        // keys after a refused layer still reach the program they are in.
        string root = Infrastructure.RepoPaths.RequireRoot();
        var callers = System.IO.Directory.EnumerateFiles(System.IO.Path.Combine(root, "JJFlexWpf"), "*.cs", System.IO.SearchOption.AllDirectories)
            .Where(f => !f.Contains(System.IO.Path.DirectorySeparatorChar + "obj" + System.IO.Path.DirectorySeparatorChar))
            .Where(f => System.IO.File.ReadAllText(f).Contains("HoldKeysForLayerWindow(", StringComparison.Ordinal))
            .Select(System.IO.Path.GetFileName).ToList();
        Assert.Equal(new[] { "SystemWideKeys.cs" }, callers);
    }

    [Fact]
    public void The_hook_holds_the_keys_after_a_door_and_hands_them_over_in_one_step()
    {
        Door();
        Assert.True(Press(VkF21));
        Assert.True(Lift(VkF21));
        var keys = Take();
        Assert.Equal(Keys.F21, Assert.Single(keys!).Key & Keys.KeyCode);
        Assert.False(Press(VkF21));
        Assert.False(Lift(VkF21));
        Assert.Null(Take());
    }

    [Fact]
    public void Dropping_the_keys_lets_the_next_press_through_and_keeps_the_one_still_down()
    {
        Door();
        Assert.True(Press(VkF21));
        SystemWideKeys.DropHeldKeys(_request);
        Assert.True(Press(VkF21));      // its repeat
        Assert.True(Lift(VkF21));
        Assert.False(Press(VkF21));
        Assert.False(Lift(VkF21));
    }

    [Fact]
    public void The_hook_tells_a_made_up_Space_up_from_a_real_one()
    {
        Door();
        Assert.True(Press((uint)Keys.Space));
        SystemWideKeys.DropHeldKeys(_request);
        Assert.True(Callback(WmKeyDown, (uint)Keys.Space, flags: 0x10));
        Assert.True(Callback(WmKeyUp, (uint)Keys.Space, flags: 0x10));
        Assert.True(Press((uint)Keys.Space));     // still the same hold
        Assert.True(Lift((uint)Keys.Space));
        Assert.False(Press((uint)Keys.Space));
        Assert.False(Lift((uint)Keys.Space));
    }

    [Fact]
    public void Push_to_talk_keys_and_unkeys_through_the_hook_while_keys_are_held()
    {
        Door();
        Assert.True(Press(VkF21));
        Assert.True(Press(VkF24));
        Assert.True(Decider.PttHeld);
        Assert.True(Lift(VkF24));
        Assert.False(Decider.PttHeld);
        Assert.True(Lift(VkF21));
        Assert.Equal(Keys.F21, Assert.Single(Take()!).Key & Keys.KeyCode);
    }

    [Fact]
    public void A_fault_in_the_hook_ends_the_holding()
    {
        // What Fault and the unhook both do to the decider, under the lock.
        Door();
        Assert.True(Press(VkF21));
        Decider.Reset();
        Assert.Null(Take());
        Assert.False(Press(VkF21));
        Assert.False(Lift(VkF21));
    }

    [Fact]
    public void The_hook_records_the_window_in_front_as_the_one_to_go_back_to()
    {
        // The real window in front at the desk, which may change under us:
        // only a door with the same one before and after it proves anything.
        Assert.True(SpinWait.SpinUntil(() =>
        {
            Decider.Reset();
            IntPtr front = GetForegroundWindow();
            Door();
            return front != IntPtr.Zero && front == GetForegroundWindow() && _request.ReturnWindow == front;
        }, TimeSpan.FromSeconds(10)), "the request never held the window in front");
    }

    [Fact]
    public void A_stale_queued_door_cannot_dispatch_or_settle_a_newer_request()
    {
        var dispatch = typeof(SystemWideKeys).GetMethod("DispatchLeaderKey", Any)!;
        var saved = SystemWideKeys.LeaderKey;
        var seen = new List<(Keys, bool)>();
        try
        {
            SystemWideKeys.LeaderKey = (key, outside, _) => seen.Add((key, outside));
            SystemWideDecision DoorAt(int window)
            {
                Decider.Decide(VkF23, true, default);
                Decider.Decide(VkF23, false, default);
                Decider.NoteMoment(SystemWideKeys.BridgeClockMs(), true, ShiftSide.None, window);
                var decision = Decider.Decide(VkF22, true, default);
                Decider.Decide(VkF22, false, default);
                Assert.NotNull(decision.Request);
                return decision;
            }
            var old = DoorAt(111);
            SystemWideKeys.DropHeldKeys(old.Request!);
            var current = DoorAt(222);
            Decider.NoteMoment(SystemWideKeys.BridgeClockMs(), false, ShiftSide.None, 333);
            Assert.True(Decider.Decide(VkF21, true, default).Swallow);
            dispatch.Invoke(null, new object[] { old });
            Assert.Empty(seen);
            Assert.Null(SystemWideKeys.TakeHeldKeys(old.Request!));
            SystemWideKeys.DropHeldKeys(old.Request!);
            dispatch.Invoke(null, new object[] { current });
            Assert.Equal((Keys.F22, true), Assert.Single(seen));
            Assert.Equal((nint)222, current.Request!.ReturnWindow);
            Assert.Equal(Keys.F21, Assert.Single(SystemWideKeys.TakeHeldKeys(current.Request)!).Key);
        }
        finally { SystemWideKeys.LeaderKey = saved; }
    }

    [Theory]
    [InlineData("Fault")]
    [InlineData("UnhookOnHookThread")]
    public void The_host_ends_capture_but_keeps_a_Space_that_the_window_must_ignore(string path)
    {
        var fault = typeof(SystemWideKeys).GetField("_faulted", Any)!;
        object? saved = fault.GetValue(null);
        try
        {
            Door();
            HoldSpace();
            Assert.True(Decider.HoldingAt(SystemWideKeys.BridgeClockMs()));
            var args = path == "Fault" ? new object[] { new InvalidOperationException("test") } : null;
            typeof(SystemWideKeys).GetMethod(path, Any)!.Invoke(null, args);
            Assert.False(Decider.HoldingAt(SystemWideKeys.BridgeClockMs()));
            Assert.Null(Take());
            Assert.True(SystemWideKeys.RetainedSpaceAfterHookLoss(down: true));
            Assert.True(SystemWideKeys.RetainedSpaceAfterHookLoss(down: false));
            Assert.True(SystemWideKeys.RetainedSpaceAfterHookLoss(down: true));   // an up alone does not end it here
        }
        finally
        {
            fault.SetValue(null, saved);
            LetSpaceGo();
        }
    }

    [Fact]
    public void A_window_can_ask_about_a_held_Space_even_when_Windows_removed_the_hook_without_a_word()
    {
        // Then the handle still looks good and no fault is on record. (No
        // hook runs here: only its handle is set.)
        const uint space = (uint)Keys.Space;
        var ctrlAlt = new SystemWideModifiers(true, true, false);
        var hook = typeof(SystemWideKeys).GetField("_hookHandle", Any)!;
        SystemWideKeys.Apply(new SystemWideKeySet(true, true, Keys.F23, Keys.Space | Keys.Control | Keys.Alt, Keys.None));
        try
        {
            hook.SetValue(null, (IntPtr)1);
            Door();
            HoldSpace();
            Assert.True(SystemWideKeys.RetainedSpaceAfterHookLoss(down: true));
            Assert.True(SystemWideKeys.RetainedSpaceAfterHookLoss(down: false));

            // Controls: a fresh Space is the window's own, and the release of
            // a push to talk held since before the layer is not taken from it.
            Assert.True(Lift(space));
            Assert.False(SystemWideKeys.RetainedSpaceAfterHookLoss(down: true));
            Assert.False(SystemWideKeys.RetainedSpaceAfterHookLoss(down: false));
            SystemWideKeys.DropHeldKeys(_request);
            Assert.Equal(SystemWideAction.PttDown, Decider.Decide(space, true, ctrlAlt).Action);
            Door();
            Assert.True(Decider.Decide(space, true, ctrlAlt).Swallow);     // its repeat
            Assert.False(SystemWideKeys.RetainedSpaceAfterHookLoss(down: false));
            Assert.Equal(SystemWideAction.PttUp, Decider.Decide(space, false, default).Action);
        }
        finally
        {
            hook.SetValue(null, IntPtr.Zero);
            LetSpaceGo();
        }
    }

    /// <summary>Straight to the decider: the callback would ask about the Space at the desk.</summary>
    private static void HoldSpace()
    {
        Decider.NoteMoment(SystemWideKeys.BridgeClockMs(), true, ShiftSide.None);
        Assert.True(Decider.Decide((uint)Keys.Space, true, default).Swallow);
    }

    private static void LetSpaceGo()
    {
        Decider.NoteMoment(SystemWideKeys.BridgeClockMs(), false, ShiftSide.None);
        Decider.Decide((uint)Keys.Space, false, default);
    }

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    private static bool NoKeyThatMattersIsDown() =>
        ((GetAsyncKeyState(0x10) | GetAsyncKeyState(0x11) | GetAsyncKeyState(0x12) | GetAsyncKeyState(0x20)) & 0x8000) == 0;

    private void Door()
    {
        Assert.True(Press(VkF23));
        Assert.True(Lift(VkF23));
        Assert.True(Press(VkF22));
        _request = Decider.PendingRequest!;
        Assert.True(Lift(VkF22));
    }

    private static bool Press(uint vk) => Callback(WmKeyDown, vk);
    private static bool Lift(uint vk) => Callback(WmKeyUp, vk);

    /// <summary>True when the callback kept the key from the program in front.</summary>
    private static bool Callback(int message, uint vk, int flags = 0)
    {
        IntPtr record = Marshal.AllocHGlobal(32);
        try
        {
            for (int i = 0; i < 32; i += 4) Marshal.WriteInt32(record, i, 0);
            Marshal.WriteInt32(record, 0, (int)vk);
            Marshal.WriteInt32(record, 8, flags);
            Marshal.WriteInt32(record, 12, Environment.TickCount);
            var callback = typeof(SystemWideKeys).GetMethod("HookCallback", Any)!;
            return (IntPtr)callback.Invoke(null, new object[] { 0, (IntPtr)message, record })! == (IntPtr)1;
        }
        finally { Marshal.FreeHGlobal(record); }
    }
}
