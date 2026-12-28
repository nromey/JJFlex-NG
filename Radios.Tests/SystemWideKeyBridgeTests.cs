using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using Radios;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// The bridge to a layer window (#749), replayed through the decider the
    /// keyboard hook uses: JJ key, a layer's letter, then keys typed before
    /// our window has the keyboard. "Held" always means kept from the other
    /// program, so every such assertion sits beside one for a key that must
    /// still reach it.
    /// </summary>
    public class SystemWideKeyBridgeTests
    {
        private const uint VK_SPACE = 0x20, VK_RIGHT = 0x27, VK_7 = 0x37, VK_A = 0x41, VK_J = 0x4A, VK_K = 0x4B, VK_T = 0x54, VK_X = 0x58;
        private const uint VK_LSHIFT = 0xA0, VK_LCONTROL = 0xA2;

        private static readonly SystemWideModifiers Nothing = SystemWideModifiers.None;
        private static readonly SystemWideModifiers CtrlShift = new(true, false, true);
        private static readonly SystemWideModifiers CtrlAlt = new(true, true, false);
        private static readonly SystemWideModifiers AltShift = new(false, true, true);
        private static readonly SystemWideModifiers ShiftOnly = new(false, false, true);
        private static readonly SystemWideModifiers CtrlOnly = new(true, false, false);

        /// <summary>The hook, reduced to a clock and a decider.</summary>
        private sealed class Hook
        {
            public readonly SystemWideKeyDecider D = new() { Set = SystemWideKeySet.Defaults };
            public long Now = 1000;
            public bool Outside = true;
            public SystemWideLayerRequest? Request;

            public Hook(params Keys[] doors) => D.LayerDoors = new HashSet<Keys>(doors);

            public SystemWideDecision Down(uint vk, SystemWideModifiers m = default, ShiftSide side = ShiftSide.None) => Feed(vk, true, m, side);
            public SystemWideDecision Up(uint vk, SystemWideModifiers m = default) => Feed(vk, false, m, ShiftSide.None);
            public SystemWideDecision Feed(uint vk, bool down, SystemWideModifiers m, ShiftSide side,
                bool madeUp = false, bool alreadyDown = false)
            {
                D.NoteMoment(Now, Outside, side, madeUp: madeUp, alreadyDown: alreadyDown);
                var d = D.Decide(vk, down, m);
                Request = d.Request ?? Request;
                return d;
            }

            public IReadOnlyList<SystemWideHeldKey>? Take() => D.TakeHeldKeys(Request!, Now);
            public void Drop() => D.DropHeldKeys(Request!);

            /// <summary>JJ key, then the second key, both let go.</summary>
            public Hook Open(uint door = VK_T)
            {
                Assert.Equal(SystemWideAction.LeaderArmed, Down(VK_J, CtrlShift).Action);
                Up(VK_J, CtrlShift);
                Assert.Equal(SystemWideAction.LeaderKey, Down(door).Action);
                Assert.True(Up(door).Swallow);
                return this;
            }

            public void AssertPasses(uint vk)
            {
                Assert.Equal(SystemWideDecision.Pass, Down(vk));
                Assert.Equal(SystemWideDecision.Pass, Up(vk));
            }
        }

        private static Hook Live() => new Hook(Keys.T);

        [Fact]
        public void Keys_typed_right_after_a_layers_door_are_all_held_and_handed_over_in_order_with_their_modifiers()
        {
            var h = Live().Open();

            Assert.True(h.Down(VK_RIGHT).Swallow);
            Assert.True(h.Up(VK_RIGHT).Swallow);
            Assert.True(h.Down(VK_RIGHT).Swallow);        // the same key pressed again is a second press
            Assert.True(h.Up(VK_RIGHT).Swallow);
            Assert.Equal(SystemWideDecision.Pass, h.Down(VK_LSHIFT, ShiftOnly));   // a modifier is never held
            Assert.True(h.Down(VK_RIGHT, ShiftOnly, ShiftSide.Left).Swallow);
            Assert.Equal(SystemWideDecision.Pass, h.Up(VK_LSHIFT));
            Assert.True(h.Up(VK_RIGHT).Swallow);
            Assert.True(h.Down(VK_RIGHT, ShiftOnly, ShiftSide.Right).Swallow);
            Assert.True(h.Up(VK_RIGHT).Swallow);
            Assert.True(h.Down(VK_7, CtrlOnly).Swallow);
            Assert.True(h.Up(VK_7).Swallow);

            Assert.Equal(new[]
            {
                new SystemWideHeldKey(Keys.Right, ShiftSide.None),
                new SystemWideHeldKey(Keys.Right, ShiftSide.None),
                new SystemWideHeldKey(Keys.Right | Keys.Shift, ShiftSide.Left),
                new SystemWideHeldKey(Keys.Right | Keys.Shift, ShiftSide.Right),
                new SystemWideHeldKey(Keys.D7 | Keys.Control, ShiftSide.None),
            }, h.Take());
        }

        [Fact]
        public void With_no_doors_given_the_same_keys_reach_the_other_program_as_they_did_before()
        {
            // The hook as it ships until the layer window is wired, and the
            // control for the test above.
            var h = new Hook().Open();
            h.AssertPasses(VK_RIGHT);
            h.AssertPasses(VK_X);
        }

        [Fact]
        public void A_second_key_that_opens_no_layer_starts_no_bridge()
        {
            var h = Live().Open(VK_7);
            Assert.False(h.D.HoldingAt(h.Now));
            h.AssertPasses(VK_X);

            // Shift+T is not the door T is.
            h.Down(VK_J, CtrlShift);
            h.Up(VK_J);
            Assert.Equal(SystemWideAction.LeaderKey, h.Down(VK_T, ShiftOnly).Action);
            h.Up(VK_T);
            h.AssertPasses(VK_X);
        }

        [Fact]
        public void With_our_own_window_in_front_no_bridge_starts()
        {
            var h = Live();
            h.Outside = false;
            h.Open();
            h.AssertPasses(VK_X);
        }

        [Fact]
        public void A_door_named_by_a_near_miss_starts_the_bridge_too()
        {
            var h = new Hook(Keys.K | Keys.Alt).Open(VK_7);   // JJ key, then a key nothing is on
            h.D.SetHelpArmed(true, Keys.K | Keys.Alt);
            Assert.Equal(SystemWideAction.LeaderKey, h.Down(VK_K, new(false, true, false)).Action);
            h.Up(VK_K);
            Assert.True(h.Down(VK_X).Swallow);
        }

        // ── every ending: no new key is held after it ────────────────────

        [Fact]
        public void Once_the_window_has_taken_the_keys_the_next_press_goes_through()
        {
            var h = Live().Open();
            h.Down(VK_X);
            h.Up(VK_X);
            Assert.Single(h.Take()!);
            h.AssertPasses(VK_X);
            Assert.Null(h.Take());   // and there is nothing to take twice
        }

        [Fact]
        public void Once_it_has_failed_the_next_press_goes_through_and_the_held_keys_are_gone()
        {
            var h = Live().Open();
            h.Down(VK_X);
            h.Up(VK_X);
            h.Drop();
            h.AssertPasses(VK_X);
            Assert.Null(h.Take());
        }

        [Fact]
        public void It_ends_at_half_a_second_by_the_hooks_own_clock_with_nobody_taking_the_keys()
        {
            var h = Live().Open();
            h.Now += SystemWideKeyBridge.BridgeMs - 1;
            Assert.True(h.Down(VK_X).Swallow);
            Assert.True(h.Up(VK_X).Swallow);
            h.Now += 1;
            h.AssertPasses(VK_X);
            Assert.Null(h.Take());   // too late is a failure, not a short list
            Assert.Equal(500, SystemWideKeyBridge.BridgeMs);
        }

        [Fact]
        public void A_window_that_comes_after_half_a_second_gets_nothing_even_if_no_key_came_since()
        {
            var h = Live().Open();
            h.Down(VK_X);
            h.Now += SystemWideKeyBridge.BridgeMs;
            Assert.Null(h.Take());
        }

        [Fact]
        public void A_hook_that_faults_or_is_unhooked_holds_nothing_more()
        {
            var h = Live().Open();
            h.Down(VK_X);
            h.D.Reset();
            Assert.Null(h.Take());
            h.AssertPasses(VK_X);
        }

        [Fact]
        public void A_second_door_cannot_replace_the_first_or_buy_more_time()
        {
            var h = new Hook(Keys.T, Keys.K).Open();
            h.Now += 400;
            Assert.Equal(SystemWideAction.LeaderArmed, h.Down(VK_J, CtrlShift).Action);
            h.Up(VK_J);
            var second = h.Down(VK_K);
            Assert.True(second.Swallow);
            Assert.True(h.Up(VK_K).Swallow);
            h.Now += 100;
            h.AssertPasses(VK_A);
            Assert.Null(h.Take());
            Assert.NotEqual(SystemWideAction.LeaderKey, second.Action);
        }

        [Fact]
        public void A_key_already_down_in_the_other_program_stays_with_it()
        {
            var h = Live();
            Assert.Equal(SystemWideDecision.Pass, h.Down(VK_A));
            h.Open();
            Assert.Equal(SystemWideDecision.Pass, h.Feed(VK_A, true, Nothing, ShiftSide.None, alreadyDown: true));
            Assert.Equal(SystemWideDecision.Pass, h.Up(VK_A));
            Assert.True(h.Down(VK_A, ShiftOnly).Swallow);          // let go and pressed again, it is the layer's
            Assert.Equal(Keys.Shift | Keys.A, Assert.Single(h.Take()!).Key);
        }

        [Fact]
        public void A_second_door_preserves_the_first_requests_buffer_and_return_window()
        {
            var h = new Hook(Keys.T, Keys.K).Open();
            var first = h.D.PendingRequest!;
            Assert.True(h.Down(VK_X).Swallow);
            h.Up(VK_X);
            h.Now += 400;
            h.Down(VK_J, CtrlShift);
            h.Up(VK_J);
            h.D.NoteMoment(h.Now, true, ShiftSide.None, 123);
            Assert.Equal(SystemWideDecision.Eat, h.D.Decide(VK_K, true, Nothing));
            Assert.True(h.Up(VK_K).Swallow);
            Assert.Same(first, h.D.PendingRequest);
            Assert.Equal((nint)0, first.ReturnWindow);
            Assert.Equal(Keys.X, Assert.Single(h.D.TakeHeldKeys(first, h.Now)!).Key);
        }

        [Fact]
        public void Taking_a_later_door_does_not_release_an_earlier_dropped_press()
        {
            var h = Live().Open();
            Assert.True(h.Down(VK_A).Swallow);
            h.Drop();
            h.Open();
            Assert.Empty(h.Take()!);
            Assert.Equal(SystemWideDecision.Eat, h.Down(VK_A));
            Assert.True(h.Up(VK_A).Swallow);
            h.AssertPasses(VK_A);
        }

        [Fact]
        public void A_key_still_down_when_the_window_goes_is_eaten_until_it_comes_up_and_Windows_sees_that()
        {
            var h = Live().Open();
            h.Take();
            Assert.Equal(SystemWideDecision.Pass, h.Down(VK_X));   // in the window
            Assert.Equal(SystemWideAction.LeaderArmed, h.Down(VK_J, CtrlShift).Action);
            h.D.LayerWindowLostTheKeyboard(h.Request!, new uint[] { VK_X, VK_SPACE, VK_J, VK_LSHIFT }, h.Now);
            Assert.True(h.Down(VK_X).Swallow);
            Assert.Equal(SystemWideDecision.Eat, h.Down(VK_SPACE, CtrlAlt));   // and no push to talk
            Assert.Equal(SystemWideDecision.Pass, h.Down(VK_LSHIFT, ShiftOnly));
            // The JJ key's own edges stay with the JJ key: its up is eaten, as ever.
            Assert.True(h.Up(VK_J).Swallow);
            Assert.Equal(SystemWideDecision.Pass, h.Up(VK_X));
            Assert.Equal(SystemWideDecision.Pass, h.Up(VK_SPACE));
            h.D.ExpireWaiting();
            h.AssertPasses(VK_X);
            Assert.Equal(SystemWideAction.PttDown, h.Down(VK_SPACE, CtrlAlt).Action);
        }

        [Fact]
        public void Escape_is_never_held_it_ends_the_request_there_and_then()
        {
            const uint escape = (uint)Keys.Escape;
            var h = Live().Open();
            h.Down(VK_X);
            h.Up(VK_X);
            var d = h.Down(escape);
            Assert.Equal((true, SystemWideAction.LayerCalledOff), (d.Swallow, d.Action));
            Assert.Same(h.Request, d.Request);
            Assert.True(d.Request!.CalledOff);
            Assert.Null(h.Take());
            h.AssertPasses(VK_X);
            Assert.Equal(SystemWideDecision.Eat, h.Down(escape));   // its repeat: one stop for one press
            Assert.Equal(SystemWideDecision.Eat, h.Up(escape));
            h.AssertPasses(escape);

            // Not ours: down since before the layer was asked for, or pressed
            // when the layer already has its window or its time is over.
            h.Open();
            Assert.Equal(SystemWideDecision.Pass, h.Feed(escape, true, Nothing, ShiftSide.None, alreadyDown: true));
            h.Take();
            h.AssertPasses(escape);
            h.Open();
            h.Now += SystemWideKeyBridge.BridgeMs;
            h.AssertPasses(escape);
            Assert.False(h.Request!.CalledOff);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Cancellation_ends_capture_at_the_hook(bool help)
        {
            var h = Live().Open();
            Assert.True(h.Down(VK_A).Swallow);
            if (help) h.D.SetHelpArmed(true);
            else
            {
                h.Down(VK_J, CtrlShift);
                h.Up(VK_J);
            }
            var request = h.Request!;
            var escape = h.Down((uint)Keys.Escape);
            Assert.Equal(SystemWideAction.LayerCalledOff, escape.Action);   // not just the JJ key: the layer too
            Assert.Same(request, escape.Request);
            Assert.False(h.D.Waiting);
            Assert.False(h.D.HoldingAt(h.Now));
            h.AssertPasses(VK_X);
            Assert.True(h.Up(VK_A).Swallow);
        }

        [Theory]
        [InlineData(true, 0)]
        [InlineData(false, 0)]
        [InlineData(false, 1000)]
        public void Turning_off_the_JJ_key_ends_capture_and_observes_releases(bool keepTransmit, int delay)
        {
            var h = Live().Open();
            Assert.True(h.Down(VK_A).Swallow);
            h.D.Set = SystemWideKeySet.Defaults with { LeaderEnabled = false, TransmitKeysEnabled = keepTransmit };
            h.Up(VK_A);
            h.Now += delay;
            h.D.Set = SystemWideKeySet.Defaults;
            h.AssertPasses(VK_A);
            Assert.False(h.D.HoldingAt(h.Now));
            Assert.Null(h.Take());
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public void A_wait_from_before_the_JJ_key_was_switched_off_opens_no_bridge(bool help, bool onAgain)
        {
            var h = Live();
            h.Down(VK_J, CtrlShift);
            h.Up(VK_J);
            if (help)
            {
                h.Down(VK_7);
                h.Up(VK_7);
                h.D.SetHelpArmed(true, Keys.T);
            }
            h.D.Set = SystemWideKeySet.Defaults with { LeaderEnabled = false };
            if (onAgain) h.D.Set = SystemWideKeySet.Defaults;
            var second = h.Down(VK_T);
            Assert.Equal(SystemWideAction.LeaderKey, second.Action);   // the wait itself ends as it does today
            Assert.Null(second.Request);
            h.Up(VK_T);
            h.AssertPasses(VK_X);

            h.D.Set = SystemWideKeySet.Defaults;
            Assert.True(h.Open().Down(VK_X).Swallow);                  // the JJ key pressed again opens one
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void An_old_callback_cannot_take_or_drop_the_next_doors_keys(bool expire)
        {
            var h = new Hook(Keys.T, Keys.K);
            SystemWideDecision Door(uint key, int window)
            {
                Assert.Equal(SystemWideAction.LeaderArmed, h.Down(VK_J, CtrlShift).Action);
                h.Up(VK_J);
                h.D.NoteMoment(h.Now, true, ShiftSide.None, window);
                var d = h.D.Decide(key, true, Nothing);
                Assert.Equal(SystemWideAction.LeaderKey, d.Action);
                h.Up(key);
                return d;
            }

            var first = Door(VK_T, 101);
            Assert.True(h.Down(VK_X).Swallow);
            h.Up(VK_X);
            if (expire) h.Now += SystemWideKeyBridge.BridgeMs;
            else h.D.DropHeldKeys(first.Request!);
            var next = Door(VK_K, 202);
            Assert.True(h.Down(VK_A).Swallow);
            h.D.NoteMoment(h.Now, false, ShiftSide.None, 303);

            Assert.True(first.FromOutside && next.FromOutside);
            Assert.Equal((nint)101, first.Request!.ReturnWindow);
            Assert.Equal((nint)202, next.Request!.ReturnWindow);
            Assert.Equal(1500, first.Request.DeadlineMs);
            Assert.Equal(h.Now + 500, next.Request.DeadlineMs);
            Assert.Null(h.D.TakeHeldKeys(first.Request, h.Now));
            h.D.DropHeldKeys(first.Request);
            Assert.Equal(Keys.A, Assert.Single(h.D.TakeHeldKeys(next.Request, h.Now)!).Key);
            Assert.Null(h.D.TakeHeldKeys(next.Request, h.Now));
        }

        [Fact]
        public void The_default_decider_has_no_doors_even_over_another_program()
        {
            var d = new SystemWideKeyDecider { Set = SystemWideKeySet.Defaults };
            d.NoteMoment(1000, true, ShiftSide.None);
            Assert.Equal(SystemWideAction.LeaderArmed, d.Decide(VK_J, true, CtrlShift).Action);
            d.Decide(VK_J, false, Nothing);
            Assert.Equal(SystemWideAction.LeaderKey, d.Decide(VK_T, true, Nothing).Action);
            d.Decide(VK_T, false, Nothing);
            Assert.False(d.HoldingAt(1000));
            Assert.Equal(SystemWideDecision.Pass, d.Decide(VK_X, true, Nothing));
        }

        // ── a key still down when it ends ────────────────────────────────

        [Fact]
        public void A_held_arrow_goes_on_into_our_window_after_success_and_is_handed_over_once()
        {
            var h = Live().Open();
            h.Down(VK_RIGHT);
            Assert.True(h.Down(VK_RIGHT).Swallow);    // a repeat during the bridge is eaten, and not counted as a press
            Assert.Single(h.Take()!);
            Assert.Equal(SystemWideDecision.Pass, h.Down(VK_RIGHT));
            Assert.Equal(SystemWideDecision.Pass, h.Up(VK_RIGHT));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void A_held_letter_does_not_run_into_the_other_program_after_failure(bool byTheClock)
        {
            var h = Live().Open();
            h.Down(VK_X);
            if (byTheClock) h.Now += SystemWideKeyBridge.BridgeMs; else h.Drop();
            for (int i = 0; i < 5; i++) Assert.True(h.Down(VK_X).Swallow);
            h.AssertPasses(VK_A);                     // another key is a new press, and goes through
            Assert.True(h.Up(VK_X).Swallow);
            h.AssertPasses(VK_X);                     // and so does the same letter, pressed afresh
        }

        [Fact]
        public void A_door_key_still_down_is_kept_from_our_window_as_from_the_other_program()
        {
            var h = Live();
            h.Down(VK_J, CtrlShift);
            h.Up(VK_J);
            h.Down(VK_T);
            Assert.NotNull(h.Take());
            Assert.True(h.Down(VK_T).Swallow);
            Assert.True(h.Up(VK_T).Swallow);
        }

        [Fact]
        public void A_held_Ctrl_Space_never_reaches_our_window_as_a_new_press_that_would_key_the_radio()
        {
            // Windows never saw the held press, so a repeat let through would
            // look like a first Ctrl+Space, which is push to talk there.
            var h = Live().Open();
            h.Down(VK_SPACE, CtrlOnly);
            Assert.Equal(Keys.Space | Keys.Control, Assert.Single(h.Take()!).Key);
            Assert.True(h.Down(VK_SPACE, CtrlOnly).Swallow);
            Assert.True(h.Up(VK_SPACE).Swallow);
            h.AssertPasses(VK_SPACE);                 // a fresh press is the window's own business
        }

        // ── push to talk, the lock and the JJ key: as with no bridge ─────

        [Fact]
        public void Push_to_talk_the_lock_and_the_JJ_key_and_their_releases_are_what_they_are_with_no_bridge()
        {
            var stream = new List<(uint Vk, bool Down, SystemWideModifiers M)>
            {
                (VK_SPACE, true, CtrlAlt), (VK_SPACE, true, CtrlAlt), (VK_LCONTROL, false, Nothing), (VK_SPACE, false, Nothing),
                (VK_SPACE, true, CtrlAlt), (VK_SPACE, false, CtrlAlt),
                (VK_SPACE, true, AltShift), (VK_SPACE, true, AltShift), (VK_SPACE, false, Nothing),
                (VK_J, true, CtrlShift), (VK_J, true, CtrlShift), (VK_J, false, Nothing),
                (VK_7, true, Nothing), (VK_7, true, Nothing), (VK_7, false, Nothing),
                (VK_J, true, CtrlShift), (VK_J, false, Nothing),
            };
            var with = Live().Open();
            var without = new Hook().Open();
            var seen = new List<SystemWideAction>();
            foreach (var (vk, down, m) in stream)
            {
                Assert.True(with.D.HoldingAt(with.Now), "positive control: the bridge is open throughout");
                var expected = without.Feed(vk, down, m, ShiftSide.None);
                Assert.Equal(expected, with.Feed(vk, down, m, ShiftSide.None));
                Assert.Equal(without.D.PttHeld, with.D.PttHeld);
                Assert.Equal(without.D.Waiting, with.D.Waiting);
                if (expected.Action != SystemWideAction.None) seen.Add(expected.Action);
            }
            Assert.Equal(new[]
            {
                SystemWideAction.PttDown, SystemWideAction.PttUp, SystemWideAction.PttDown, SystemWideAction.PttUp,
                SystemWideAction.LockToggle, SystemWideAction.LeaderArmed, SystemWideAction.LeaderKey,
                SystemWideAction.LeaderArmed,
            }, seen);
        }

        [Fact]
        public void A_push_to_talk_held_since_before_the_layer_is_released_in_every_state_of_the_bridge()
        {
            foreach (string ending in new[] { "still open", "taken", "dropped", "too late" })
            {
                var h = Live();
                Assert.Equal(SystemWideAction.PttDown, h.Down(VK_SPACE, CtrlAlt).Action);
                h.Open();
                h.Down(VK_X);
                if (ending == "taken") h.Take();
                if (ending == "dropped") h.Drop();
                if (ending == "too late") h.Now += SystemWideKeyBridge.BridgeMs;
                var up = h.Up(VK_SPACE);
                Assert.True(up.Action == SystemWideAction.PttUp && up.Swallow && !h.D.PttHeld, ending);
            }
        }

        [Theory]
        [InlineData("open")]
        [InlineData("taken")]
        [InlineData("dropped")]
        [InlineData("expired")]
        public void A_held_plain_Space_cannot_become_a_transmit_chord(string ending)
        {
            var h = Live().Open();
            Assert.True(h.Down(VK_SPACE).Swallow);
            if (ending == "taken") Assert.Single(h.Take()!);
            if (ending == "dropped") h.Drop();
            if (ending == "expired") h.Now += SystemWideKeyBridge.BridgeMs;
            Assert.Equal(SystemWideDecision.Eat, h.Down(VK_SPACE, CtrlAlt));
            Assert.Equal(SystemWideDecision.Eat, h.Down(VK_SPACE, AltShift));
            Assert.False(h.D.PttHeld);
            h.Now += 100;
            Assert.Equal(SystemWideDecision.Eat, h.Up(VK_SPACE));
            Assert.Equal(SystemWideAction.PttDown, h.Down(VK_SPACE, CtrlAlt).Action);
            Assert.Equal(SystemWideAction.PttUp, h.Up(VK_SPACE).Action);
            Assert.Equal(SystemWideAction.LockToggle, h.Down(VK_SPACE, AltShift).Action);
            Assert.True(h.Up(VK_SPACE).Swallow);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void A_captured_letter_cannot_become_a_custom_lock_or_push_to_talk(bool take)
        {
            var h = Live();
            h.D.Set = SystemWideKeySet.Defaults with
            {
                PushToTalk = Keys.X | CtrlAlt.Flags, TransmitLock = Keys.X | AltShift.Flags
            };
            h.Open();
            Assert.True(h.Down(VK_X).Swallow);
            if (take) Assert.Single(h.Take()!);
            Assert.Equal(SystemWideDecision.Eat, h.Down(VK_X, AltShift));
            Assert.Equal(SystemWideDecision.Eat, h.Down(VK_X, CtrlAlt));
            h.Up(VK_X);
            Assert.Equal(SystemWideAction.PttDown, h.Down(VK_X, CtrlAlt).Action);
            Assert.Equal(SystemWideAction.PttUp, h.Up(VK_X).Action);
        }

        // ── a lost up, and a hold under JAWS ─────────────────────────────

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void A_Space_whose_release_was_lost_does_not_cost_the_next_push_to_talk(bool heldByTheBridge)
        {
            // The lock screen or an administrator's window took the up.
            var h = Live();
            if (heldByTheBridge) h.Open();
            Assert.Equal(heldByTheBridge, h.Down(VK_SPACE).Swallow);
            h.Now += PttHoldSpan.ContinuesWithinMs;
            Assert.Equal(SystemWideAction.PttDown, h.Down(VK_SPACE, CtrlAlt).Action);
            Assert.Equal(SystemWideAction.PttUp, h.Up(VK_SPACE).Action);
        }

        [Fact]
        public void A_quick_tap_of_Space_in_the_bridge_does_not_cost_the_next_push_to_talk()
        {
            var h = Live().Open();
            Assert.True(h.Down(VK_SPACE).Swallow);
            h.Now += 20;
            Assert.True(h.Up(VK_SPACE).Swallow);
            h.Now += 20;
            Assert.Equal(SystemWideAction.PttDown, h.Down(VK_SPACE, CtrlAlt).Action);
        }

        [Fact]
        public void A_made_up_up_that_comes_too_late_does_not_start_the_wait_again()
        {
            var h = Live().Open();
            Assert.True(h.Down(VK_SPACE).Swallow);
            h.Now += PttHoldSpan.ContinuesWithinMs;
            Assert.True(h.Feed(VK_SPACE, false, Nothing, ShiftSide.None, madeUp: true).Swallow);   // its down never went out
            Assert.Equal(SystemWideAction.PttDown, h.Down(VK_SPACE, CtrlAlt).Action);
            Assert.Equal(SystemWideAction.PttUp, h.Up(VK_SPACE).Action);
        }

        [Theory]
        [InlineData("taken", true)]
        [InlineData("taken", false)]
        [InlineData("dropped", true)]
        [InlineData("dropped", false)]
        [InlineData("hook lost", true)]
        [InlineData("hook lost", false)]
        public void A_made_up_up_does_not_end_the_hold_of_another_key_that_can_transmit(string ending, bool pushToTalk)
        {
            // An operator's own chord for one of the two, on the Right Arrow.
            var h = Live();
            var chord = pushToTalk ? CtrlAlt : AltShift;
            h.D.Set = SystemWideKeySet.Defaults.With(
                pushToTalk ? SystemWideRole.PushToTalk : SystemWideRole.TransmitLock, Keys.Right | chord.Flags);
            h.Open();
            Assert.True(h.Down(VK_RIGHT).Swallow);
            h.Feed(VK_RIGHT, true, Nothing, ShiftSide.None, madeUp: true);
            h.Feed(VK_RIGHT, false, Nothing, ShiftSide.None, madeUp: true);
            if (ending == "taken") Assert.Single(h.Take()!);
            if (ending == "dropped") h.Drop();
            if (ending == "hook lost") h.D.Reset();
            h.Now += 500;
            Assert.Equal(SystemWideDecision.Eat, h.Down(VK_RIGHT, chord));
            h.Up(VK_RIGHT);
            Assert.Equal(pushToTalk ? SystemWideAction.PttDown : SystemWideAction.LockToggle, h.Down(VK_RIGHT, chord).Action);
        }

        [Fact]
        public void Made_up_taps_of_a_key_that_cannot_transmit_are_separate_presses()
        {
            var h = Live().Open();
            for (int i = 0; i < 3; i++)
            {
                Assert.True(h.Feed(VK_RIGHT, true, Nothing, ShiftSide.None, madeUp: true).Swallow);
                Assert.True(h.Feed(VK_RIGHT, false, Nothing, ShiftSide.None, madeUp: true).Swallow);
            }
            Assert.Equal(3, h.Take()!.Count);
        }

        /// <summary>
        /// A Space held for 1.46 seconds under JAWS, as recorded 2026-12-27: a
        /// real down for every repeat, each followed by a made-up down and up,
        /// then one real up. Offsets in milliseconds from the first down.
        /// </summary>
        private static IEnumerable<(int Ms, bool Down, bool MadeUp)> JawsHold()
        {
            for (int i = 0; i <= 30; i++)
            {
                int at = i == 0 ? 0 : 515 + 31 * (i - 1);
                yield return (at, true, false);
                yield return (at + 4, true, true);
                yield return (at + 5, false, true);
            }
            yield return (1460, false, false);
        }

        [Theory]
        [MemberData(nameof(JawsHoldCases))]
        public void A_Ctrl_Space_held_under_JAWS_is_eaten_whole_and_handed_over_once(string hookSees, string ending, int hookLostAt)
        {
            var stream = JawsHold().Where(e => hookSees switch
            {
                "everything" => true,
                "the keyboard" => !e.MadeUp,      // we are asked first, and eat what JAWS would have answered
                _ => e.MadeUp,                    // JAWS is asked first, and only its own events reach us
            }).ToList();
            var h = Live().Open();
            long start = h.Now;
            int handedOver = 0;
            bool ended = false, lost = false;
            foreach (var (ms, down, madeUp) in stream)
            {
                h.Now = start + ms;
                if (!lost && ms >= hookLostAt) { lost = true; h.D.Reset(); }
                // With the hook gone it is our window that is asked.
                Assert.True(lost ? h.D.RetainedSpaceAfterHookLoss(down, h.Now)
                                 : SystemWideDecision.Eat.Equals(h.Feed(VK_SPACE, down, CtrlOnly, ShiftSide.None, madeUp)),
                    $"{ms} ms {(down ? "down" : "up")} {(madeUp ? "made up" : "real")}");
                if (ended || lost) continue;
                ended = true;
                if (ending == "taken") handedOver = h.Take()!.Count;
                if (ending == "dropped") h.Drop();
            }
            Assert.Equal(ending == "taken" ? 1 : 0, handedOver);

            // And then the next push to talk is a push to talk: at once when
            // the real up was seen, else when the hold can no longer go on.
            if (lost || hookSees == "JAWS only") h.Now += PttHoldSpan.ContinuesWithinMs;
            if (lost) Assert.False(h.D.RetainedSpaceAfterHookLoss(true, h.Now));
            Assert.Equal(SystemWideAction.PttDown, h.Down(VK_SPACE, CtrlAlt).Action);
            Assert.Equal(SystemWideAction.PttUp, h.Up(VK_SPACE).Action);
        }

        public static TheoryData<string, string, int> JawsHoldCases()
        {
            var cases = new TheoryData<string, string, int>();
            foreach (string sees in new[] { "everything", "the keyboard", "JAWS only" })
                foreach (string ending in new[] { "open until it expires", "taken", "dropped" })
                    foreach (int lostAt in new[] { int.MaxValue, 30, 700 })
                        cases.Add(sees, ending, lostAt);
            return cases;
        }
    }
}
