using System;
using System.IO;
using System.Linq;
using JJTrace;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// The test seam for <c>Tracing.ErrMessageTrace</c>'s error box: while a
    /// test holds it, the box is recorded instead of shown, so the operator-store
    /// tests, which drive the built app's store, can never put a modal box on
    /// the desk mid-run. The app never opens a hold, so it shows the box as it
    /// always did.
    /// </summary>
    /// <remarks>
    /// <b>Desk safety in this class itself.</b> Every test that calls the real
    /// <c>ErrMessageTrace</c> with its box asked for first proves, from source,
    /// that the hold is checked before <c>MessageBox.Show</c>, and then that a
    /// hold is open; either failing refuses the test before the call, so a
    /// broken seam fails here rather than showing a box.
    /// </remarks>
    public sealed class ErrorBoxHoldTests
    {
        private static string Source()
        {
            string path = Path.Combine(IntegrationPassTree.Root, "JJTrace", "ErrMessageTrace.cs");
            Assert.True(File.Exists(path), path + " has moved; this rule is scanning nothing.");
            return File.ReadAllText(path);
        }

        private static void RefuseUnlessTheBoxIsHeld()
        {
            string src = Source();
            int check = src.IndexOf("if (Volatile.Read(ref _errorBoxesHeld) > 0)", StringComparison.Ordinal);
            int show = src.IndexOf("MessageBox.Show(", StringComparison.Ordinal);
            Assert.True(check > 0 && show > check, "Refusing: the hold is not checked before the box is shown");
            Assert.Equal(1, src.Split("MessageBox.Show(").Length - 1);
            Assert.True(Tracing.ErrorBoxHoldsOpen > 0, "Refusing: no hold is open, so the box would be shown");
        }

        [Fact]
        public void With_a_hold_open_the_box_is_recorded_not_shown()
        {
            using (Tracing.HoldErrorBoxesForTests())
            {
                RefuseUnlessTheBoxIsHeld();
                string marker = "ErrorBoxHoldTests " + Guid.NewGuid().ToString("N");
                int before = Tracing.HeldErrorBoxesForTests.Length;
                Tracing.ErrMessageTrace(new InvalidOperationException(marker));
                Assert.True(Tracing.HeldErrorBoxesForTests.Length > before, "the box was not recorded");
                Assert.Contains(Tracing.HeldErrorBoxesForTests, b => b.Contains(marker, StringComparison.Ordinal));
            }
        }

        [Fact]
        public void A_call_that_asks_for_no_box_records_nothing()
        {
            using (Tracing.HoldErrorBoxesForTests())
            {
                RefuseUnlessTheBoxIsHeld();
                string marker = "ErrorBoxHoldTests quiet " + Guid.NewGuid().ToString("N");
                Tracing.ErrMessageTrace(new InvalidOperationException(marker), false, false);
                Assert.DoesNotContain(Tracing.HeldErrorBoxesForTests, b => b.Contains(marker, StringComparison.Ordinal));
            }
        }

        [Fact]
        public void Holds_nest_and_a_scope_released_twice_releases_once()
        {
            int open = Tracing.ErrorBoxHoldsOpen;
            var outer = Tracing.HoldErrorBoxesForTests();
            var inner = Tracing.HoldErrorBoxesForTests();
            Assert.Equal(open + 2, Tracing.ErrorBoxHoldsOpen);
            inner.Dispose();
            inner.Dispose();
            Assert.Equal(open + 1, Tracing.ErrorBoxHoldsOpen);   // the outer hold still stands
            outer.Dispose();
            Assert.Equal(open, Tracing.ErrorBoxHoldsOpen);
        }

        [Theory]
        [InlineData("MicHoldAtTheCommitTests.cs")]
        [InlineData("OperatorUnreadableFileTests.cs")]
        [InlineData("OperatorSaveKeepsOldFileTests.cs")]
        public void Each_test_that_builds_the_operator_store_holds_the_box(string file)
        {
            string src = File.ReadAllText(Path.Combine(IntegrationPassTree.Root, "Radios.Tests", file));
            Assert.Contains("private readonly IDisposable _errorBoxes = JJTrace.Tracing.HoldErrorBoxesForTests();", src, StringComparison.Ordinal);
            Assert.Contains("_errorBoxes.Dispose();", src, StringComparison.Ordinal);
        }
    }
}
