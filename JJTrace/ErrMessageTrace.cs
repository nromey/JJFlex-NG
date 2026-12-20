using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace JJTrace
{
    public static partial class Tracing
    {
        /// <summary>
        /// (Overloaded) Trace and report an error.
        /// The trace includes the stack trace.
        /// </summary>
        /// <param name="ex">The exception</param>
        public static void ErrMessageTrace(Exception ex)
        {
            ErrMessageTrace(ex, false, true);
        }
        /// <summary>
        /// (Overloaded) Trace and report an error.
        /// The trace includes the stack trace.
        /// </summary>
        /// <param name="ex">The exception</param>
        /// <param name="inner">true to include the inner exception</param>
        public static void ErrMessageTrace(Exception ex, bool inner)
        {
            ErrMessageTrace(ex, inner, true);
        }
        /// <summary>
        /// (Overloaded) Trace and optionally report an error.
        /// The trace includes the stack trace.
        /// </summary>
        /// <param name="ex">the exception</param>
        /// <param name="inner">true to report inner exception</param>
        /// <param name="msg">true to produce an error message dialogue</param>
        public static void ErrMessageTrace(Exception ex, bool inner, bool msg)
        {
            string str = ex.Message + "\r\n";
            if (inner & (ex.InnerException != null)) str += ex.InnerException.Message + "\r\n";
            string str2 = str += ex.StackTrace;
            TraceLine("Exception:" + str2, TraceLevel.Error);
            if (!msg) return;
            // A test that drives app code holds the box (#1408): recorded, never shown.
            if (Volatile.Read(ref _errorBoxesHeld) > 0)
            {
                _heldErrorBoxes.Enqueue(str);
                return;
            }
            MessageBox.Show(str, "Exception", MessageBoxButtons.OK);
        }

        private static int _errorBoxesHeld;
        private static readonly ConcurrentQueue<string> _heldErrorBoxes = new ConcurrentQueue<string>();

        /// <summary>
        /// Tests only: until the returned scope is disposed, the error box
        /// <see cref="ErrMessageTrace(Exception, bool, bool)"/> would show is
        /// recorded in <see cref="HeldErrorBoxesForTests"/> instead, so a test
        /// that drives app code (the operator store, built from the app
        /// assembly) can never put a modal box on the desk mid-run. The trace
        /// line is written as always. Holds nest; the app never opens one, so
        /// its behaviour is unchanged.
        /// </summary>
        internal static IDisposable HoldErrorBoxesForTests()
        {
            Interlocked.Increment(ref _errorBoxesHeld);
            return new ErrorBoxHold();
        }

        /// <summary>Tests only: every box held so far, oldest first.</summary>
        internal static string[] HeldErrorBoxesForTests => _heldErrorBoxes.ToArray();

        /// <summary>Tests only: how many holds are open now.</summary>
        internal static int ErrorBoxHoldsOpen => Volatile.Read(ref _errorBoxesHeld);

        private sealed class ErrorBoxHold : IDisposable
        {
            private int _done;

            public void Dispose()
            {
                if (Interlocked.Exchange(ref _done, 1) == 0) Interlocked.Decrement(ref _errorBoxesHeld);
            }
        }
    }
}
