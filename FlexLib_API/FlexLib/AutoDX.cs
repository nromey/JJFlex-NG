// ****************************************************************************
///*!	\file AutoDX.cs
// *	\brief Client bindings for the AutoDX automated CW-QSO controller
// *
// *	\copyright	Copyright 2026 FlexRadio Systems.  All Rights Reserved.
// *				Unauthorized use, duplication or distribution of this software is
// *				strictly prohibited by law.
// */
// ****************************************************************************

using System;
using System.Diagnostics;
using System.Text;
using Flex.UiWpfFramework.Mvvm;


namespace Flex.Smoothlake.FlexLib
{
    /// <summary>
    /// The controller's lifecycle state, streamed on the shared CW status object.
    /// </summary>
    public enum AutoDXState
    {
        Disabled,
        Monitor,
        TxDelay,
        Calling,
        AwaitReply,
        SendExchange,
        Log,
        Unknown
    }

    /// <summary>
    /// Which copied tokens may put the radio on the air, once the DX's call has been
    /// copied at least once. "UP" is the only procedural word AutoDX reads: a DX running
    /// a split pile-up sends its call and UP, or just UP.
    /// </summary>
    public enum AutoDXTrigger
    {
        Either,
        CallUp,
        Up,
        /// <summary>A trigger this build does not know -- rendered as such rather than named.</summary>
        Unknown
    }

    /// <summary>
    /// One AutoDX controller, bound to a single slice. The controller runs on the
    /// radio; this class sends the per-slice <c>autodx</c> configuration/arm commands
    /// and surfaces the state it streams back (on the shared <c>cw</c> status object).
    /// Owned by <see cref="Radio"/> and reachable via <see cref="Radio.FindAutoDXBySliceIndex"/>
    /// or the convenience <see cref="Slice.AutoDX"/> getter.
    /// </summary>
    public class AutoDX : ObservableObject
    {
        private readonly Radio _radio;
        private readonly int _sliceIndex;

        internal AutoDX(Radio radio, int sliceIndex)
        {
            _radio = radio;
            _sliceIndex = sliceIndex;
        }

        /// <summary>The index of the slice this controller is bound to.</summary>
        public int SliceIndex
        {
            get { return _sliceIndex; }
        }

        // -------------------------------------------------------------------
        // Configuration / arm commands (client -> radio)
        //
        // Write-through: the setter updates the local backing field, sends the command,
        // and raises the change for local bindings. The radio also echoes the config
        // back on the status object; StatusUpdate mirrors those into the same backing
        // fields (bypassing the setters) so the panel reflects and restores the radio's
        // actual config after a reconnect/restart.
        //
        // The echo covers a value the radio coerces, but not one it refuses: the config
        // subcommands only stage values and always succeed, while arming is rejected on a
        // slice that is not in CW and publishes no status for the rejection. So Enabled --
        // alone among these -- is sent reply-checked and undone below when it is refused.
        // -------------------------------------------------------------------

        private bool _enabled;
        /// <summary>Arm (true) or stand down (false) the controller on this slice.</summary>
        public bool Enabled
        {
            get { return _enabled; }
            set
            {
                if (_enabled != value)
                {
                    _enabled = value;
                    _radio.SendReplyCommand(new ReplyHandler(EnableReply),
                        "autodx " + _sliceIndex + " enable " + (_enabled ? "1" : "0"));
                    RaisePropertyChanged("Enabled");
                }
            }
        }

        // A refused arm has to be undone here. The radio rejects "enable 1" on a slice that
        // is not in CW without publishing a status, and a non-CW slice has no AutoDX
        // publisher at all, so a status request cannot resync it either -- the field would
        // otherwise stay armed against a controller that never armed. Reachable when the
        // mode changes between the operator's click and the command landing.
        //
        // Standing down is always honored, so any failure resolves to disarmed.
        private void EnableReply(int seq, uint resp_val, string s)
        {
            if (resp_val == 0) return;

            Debug.WriteLine("AutoDX::EnableReply: slice " + _sliceIndex +
                            " enable rejected by the radio (0x" + resp_val.ToString("X") + ")");
            if (_enabled)
            {
                _enabled = false;
                RaisePropertyChanged("Enabled");
            }
        }

        private string _detect = "";
        /// <summary>
        /// The DX call to chase. Nothing transmits until this call has been copied at
        /// least once, so an armed controller on a quiet frequency stays silent.
        /// </summary>
        public string Detect
        {
            get { return _detect; }
            set
            {
                // Take the first token rather than deleting the spaces. The operator may
                // type the call and UP together -- that is how the DX sends it, and how the
                // ticket writes it -- and welding those into KH7XY/KH1UP gives a call no
                // decoded token can ever match, leaving an armed controller that silently
                // never transmits. UP is the Trigger setting's job, not part of the call.
                string[] tokens = (value ?? "").Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                string new_detect = tokens.Length == 0 ? "" : tokens[0];
                if (_detect != new_detect)
                {
                    _detect = new_detect;
                    // Unquoted: the value is a single token by construction, and quoting
                    // does not make an empty one well-formed anyway -- the radio's tokenizer
                    // starts a token only on a non-space, non-quote character, so "" is not
                    // an empty argument, it is no argument. Clearing the field therefore
                    // sends three tokens, which the radio accepts as the clear.
                    _radio.SendCommand("autodx " + _sliceIndex + " detect " + _detect);
                    RaisePropertyChanged("Detect");
                }
                else if (new_detect != value)
                {
                    // The entry normalized to what we already hold, so nothing was sent.
                    // Notify anyway: the binding is LostFocus/TwoWay and WPF reverts the box
                    // only on a PropertyChanged, so without this it keeps showing text --
                    // "KH7XY UP" over a held "KH7XY" -- the radio never received.
                    RaisePropertyChanged("Detect");
                }
            }
        }

        private AutoDXTrigger _trigger = AutoDXTrigger.Either;
        /// <summary>Which copied tokens may trigger a call.</summary>
        public AutoDXTrigger Trigger
        {
            get { return _trigger; }
            set
            {
                // Unknown is what the radio reported, not something to send back.
                if (value == AutoDXTrigger.Unknown) { return; }
                if (_trigger != value)
                {
                    _trigger = value;
                    _radio.SendCommand("autodx " + _sliceIndex + " trigger " + TriggerName(_trigger));
                    RaisePropertyChanged("Trigger");
                }
            }
        }

        private string _exchange = "";
        /// <summary>The exchange sent during the QSO (may contain spaces).</summary>
        public string Exchange
        {
            get { return _exchange; }
            set
            {
                string new_exchange = value ?? "";
                if (_exchange != new_exchange)
                {
                    _exchange = new_exchange;
                    // The radio rejoins the argument tokens, so a quoted literal round-trips
                    // spaces correctly (no \u007f encoding: the autodx command does not decode it).
                    _radio.SendCommand("autodx " + _sliceIndex + " exchange \"" + _exchange + "\"");
                    RaisePropertyChanged("Exchange");
                }
            }
        }

        /// <summary>Shortest wait for a reply after calling, in milliseconds.</summary>
        public const int AWAIT_REPLY_MIN_MS = 2000;
        /// <summary>Longest wait for a reply after calling, in milliseconds.</summary>
        public const int AWAIT_REPLY_MAX_MS = 60000;

        private int _awaitReplyMs;
        /// <summary>
        /// How long to wait for a reply after calling, in milliseconds (0 = controller
        /// default). Held to <see cref="AWAIT_REPLY_MIN_MS"/>..<see cref="AWAIT_REPLY_MAX_MS"/>,
        /// the range the controller enforces, for the reason given on <see cref="TxDelayMs"/>:
        /// it clamps what it is given but echoes the value as stored.
        /// </summary>
        public int AwaitReplyMs
        {
            get { return _awaitReplyMs; }
            set
            {
                // Zero keeps its meaning of "let the controller choose".
                int new_ms = value <= 0 ? 0
                           : value < AWAIT_REPLY_MIN_MS ? AWAIT_REPLY_MIN_MS
                           : value > AWAIT_REPLY_MAX_MS ? AWAIT_REPLY_MAX_MS
                           : value;
                if (_awaitReplyMs != new_ms)
                {
                    _awaitReplyMs = new_ms;
                    _radio.SendCommand("autodx " + _sliceIndex + " await_reply_ms " + _awaitReplyMs);
                    RaisePropertyChanged("AwaitReplyMs");
                }
                else if (new_ms != value)
                {
                    RaisePropertyChanged("AwaitReplyMs");
                }
            }
        }

        /// <summary>Shortest delay from the trigger to keying the transmitter, in milliseconds.</summary>
        public const int TX_DELAY_MIN_MS = 100;
        /// <summary>Longest delay from the trigger to keying the transmitter, in milliseconds.</summary>
        public const int TX_DELAY_MAX_MS = 2000;

        private int _txDelayMs;
        /// <summary>
        /// Delay from the trigger to keying, in milliseconds (0 = controller default).
        /// Held to <see cref="TX_DELAY_MIN_MS"/>..<see cref="TX_DELAY_MAX_MS"/>, the range
        /// the controller enforces: it clamps what it is given but echoes the value as
        /// stored, so a value sent from outside that range would read back unchanged while
        /// the controller ran a different one. Coercing here is what keeps a bound control
        /// showing the delay the radio is actually keeping.
        /// </summary>
        public int TxDelayMs
        {
            get { return _txDelayMs; }
            set
            {
                // Zero keeps its meaning of "let the controller choose", so it is not a
                // small value to be raised to the minimum.
                int new_ms = value <= 0 ? 0
                           : value < TX_DELAY_MIN_MS ? TX_DELAY_MIN_MS
                           : value > TX_DELAY_MAX_MS ? TX_DELAY_MAX_MS
                           : value;
                if (_txDelayMs != new_ms)
                {
                    _txDelayMs = new_ms;
                    _radio.SendCommand("autodx " + _sliceIndex + " tx_delay_ms " + _txDelayMs);
                    RaisePropertyChanged("TxDelayMs");
                }
                else if (new_ms != value)
                {
                    RaisePropertyChanged("TxDelayMs");
                }
            }
        }

        /// <summary>Shortest hunt before AutoDX gives up, in milliseconds.</summary>
        public const int TIMEOUT_MIN_MS = 60000;
        /// <summary>Longest hunt before AutoDX gives up, in milliseconds.</summary>
        public const int TIMEOUT_MAX_MS = 600000;

        private int _timeoutMs;
        /// <summary>
        /// How long the DX's call may go uncopied before AutoDX gives up, in milliseconds
        /// (0 = controller default). Held to <see cref="TIMEOUT_MIN_MS"/>..<see cref="TIMEOUT_MAX_MS"/>,
        /// the range the controller enforces, for the reason given on <see cref="TxDelayMs"/>:
        /// it clamps what it is given but echoes the value as stored.
        /// </summary>
        public int TimeoutMs
        {
            get { return _timeoutMs; }
            set
            {
                // Zero keeps its meaning of "let the controller choose".
                int new_ms = value <= 0 ? 0
                           : value < TIMEOUT_MIN_MS ? TIMEOUT_MIN_MS
                           : value > TIMEOUT_MAX_MS ? TIMEOUT_MAX_MS
                           : value;
                if (_timeoutMs != new_ms)
                {
                    _timeoutMs = new_ms;
                    _radio.SendCommand("autodx " + _sliceIndex + " timeout_ms " + _timeoutMs);
                    RaisePropertyChanged("TimeoutMs");
                }
                else if (new_ms != value)
                {
                    RaisePropertyChanged("TimeoutMs");
                }
            }
        }

        private bool _timeoutRestart;
        /// <summary>On timeout, keep hunting (true) or stand down (false).</summary>
        public bool TimeoutRestart
        {
            get { return _timeoutRestart; }
            set
            {
                if (_timeoutRestart != value)
                {
                    _timeoutRestart = value;
                    _radio.SendCommand("autodx " + _sliceIndex + " timeout_restart " + (_timeoutRestart ? "1" : "0"));
                    RaisePropertyChanged("TimeoutRestart");
                }
            }
        }

        private int _callRetries;
        /// <summary>How many times to re-call before giving up on a station (0 = controller default).</summary>
        public int CallRetries
        {
            get { return _callRetries; }
            set
            {
                int new_retries = value < 0 ? 0 : value;
                if (_callRetries != new_retries)
                {
                    _callRetries = new_retries;
                    _radio.SendCommand("autodx " + _sliceIndex + " call_retries " + _callRetries);
                    RaisePropertyChanged("CallRetries");
                }
                else if (new_retries != value)
                {
                    RaisePropertyChanged("CallRetries");
                }
            }
        }

        /// <summary>Ask the controller to re-emit its current status immediately.</summary>
        public void RequestStatus()
        {
            _radio.SendCommand("autodx " + _sliceIndex + " status");
        }

        // -------------------------------------------------------------------
        // Observed state (radio -> client), set only in StatusUpdate
        // -------------------------------------------------------------------

        private AutoDXState _state = AutoDXState.Disabled;
        /// <summary>The controller's current lifecycle state.</summary>
        public AutoDXState State
        {
            get { return _state; }
        }

        private string _dxCall = "";
        /// <summary>The call sign of the station most recently worked / being worked.</summary>
        public string DxCall
        {
            get { return _dxCall; }
        }

        private string _rxRst = "";
        /// <summary>The RST report copied from the station being worked (cut numbers
        /// normalised, e.g. 5NN -> 599). Empty until an exchange has been copied.</summary>
        public string RxRst
        {
            get { return _rxRst; }
        }

        private string _rxExchange = "";
        /// <summary>The raw exchange tokens copied from the station being worked
        /// (may contain spaces, e.g. "5NN 042"). Empty until an exchange has been copied.</summary>
        public string RxExchange
        {
            get { return _rxExchange; }
        }

        private uint _qsoCount;
        /// <summary>The number of QSOs the controller has logged this session.</summary>
        public uint QsoCount
        {
            get { return _qsoCount; }
        }

        // Text the controller transmitted, echoed on the status object with a sequence
        // number so repeated sends of the same text are distinguishable. Raised as an
        // event (not a bound property) so consumers can render each transmission.
        private uint _sentSeq;
        // Whether a sent_seq has been observed at all. The first one is a baseline, not a
        // transmission -- see the sent_seq case in StatusUpdate.
        private bool _sentSeqSeen;
        private string _lastSentText = "";

        /// <summary>Raised once per transmission with the text the controller sent.</summary>
        public delegate void SentTextEventHandler(string text);
        public event SentTextEventHandler SentTextTransmitted;

        /// <summary>The wire name the radio's <c>trigger</c> subcommand expects.</summary>
        private static string TriggerName(AutoDXTrigger trigger)
        {
            switch (trigger)
            {
                case AutoDXTrigger.CallUp: return "call_up";
                case AutoDXTrigger.Up: return "up";
                default: return "either";
            }
        }

        /// <summary>
        /// The trigger the radio reports, in the same spellings <see cref="TriggerName"/>
        /// sends. A name this build does not know reads as Unknown rather than as Either:
        /// Either is the broadest of the three, and arming is the authorization to transmit,
        /// so guessing it would answer the operator's question about what puts them on the
        /// air with the most permissive setting available.
        /// </summary>
        private static AutoDXTrigger ParseTrigger(string name)
        {
            switch (name)
            {
                case "either": return AutoDXTrigger.Either;
                case "call_up": return AutoDXTrigger.CallUp;
                case "up": return AutoDXTrigger.Up;
                default: return AutoDXTrigger.Unknown;
            }
        }

        private static AutoDXState ParseState(string name)
        {
            switch (name)
            {
                case "disabled": return AutoDXState.Disabled;
                case "monitor": return AutoDXState.Monitor;
                case "calling": return AutoDXState.Calling;
                case "tx_delay": return AutoDXState.TxDelay;
                case "await_reply": return AutoDXState.AwaitReply;
                case "send_exchange": return AutoDXState.SendExchange;
                case "log": return AutoDXState.Log;
                default: return AutoDXState.Unknown;
            }
        }

        /// <summary>
        /// Parse an <c>autodx</c> status payload (the <c>slice=</c> token already
        /// consumed by the dispatcher). Handles the quoted <c>dx_call="..."</c> field,
        /// which may contain spaces, the same way <see cref="CWX.StatusUpdate"/> does.
        /// </summary>
        internal void StatusUpdate(string s)
        {
            // Protect spaces inside quoted values before splitting on space.
            StringBuilder sb = new StringBuilder();
            bool quotes = false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '"')
                    quotes = !quotes;
                else if (c == ' ' && quotes)
                    sb.Append('\u007f');
                else
                    sb.Append(c);
            }

            string[] words = sb.ToString().Split(' ');
            bool sentChanged = false;
            foreach (string kv in words)
            {
                if (kv.Length == 0) continue;

                int eq = kv.IndexOf('=');
                if (eq < 0)
                {
                    Debug.WriteLine("AutoDX::StatusUpdate: Invalid key/value pair (" + kv + ")");
                    continue;
                }

                string key = kv.Substring(0, eq);
                string value = kv.Substring(eq + 1);

                switch (key.ToLower())
                {
                    case "slice":
                        // Already routed by index; nothing to store.
                        break;

                    case "state":
                        _state = ParseState(value);
                        RaisePropertyChanged("State");
                        break;

                    // Operator config echoed back by the radio so the panel can
                    // display/restore it. Set the backing fields directly -- NOT the
                    // properties, whose setters would send the config command back.
                    case "enabled":
                        {
                            bool new_enabled = (value == "1");
                            if (_enabled != new_enabled)
                            {
                                _enabled = new_enabled;
                                RaisePropertyChanged("Enabled");
                            }
                        }
                        break;

                    case "detect":
                        {
                            string new_detect = value.Replace('\u007f', ' ');
                            if (_detect != new_detect)
                            {
                                _detect = new_detect;
                                RaisePropertyChanged("Detect");
                            }
                        }
                        break;

                    case "exchange":
                        {
                            string new_exchange = value.Replace('\u007f', ' ');
                            if (_exchange != new_exchange)
                            {
                                _exchange = new_exchange;
                                RaisePropertyChanged("Exchange");
                            }
                        }
                        break;

                    case "trigger":
                        {
                            AutoDXTrigger new_trigger = ParseTrigger(value);
                            if (_trigger != new_trigger)
                            {
                                _trigger = new_trigger;
                                RaisePropertyChanged("Trigger");
                            }
                        }
                        break;

                    case "await_reply_ms":
                        {
                            int temp;
                            if (!int.TryParse(value, out temp))
                            {
                                Debug.WriteLine("AutoDX::StatusUpdate: Invalid value (" + kv + ")");
                                continue;
                            }
                            if (_awaitReplyMs != temp)
                            {
                                _awaitReplyMs = temp;
                                RaisePropertyChanged("AwaitReplyMs");
                            }
                        }
                        break;

                    case "tx_delay_ms":
                        {
                            int temp;
                            if (!int.TryParse(value, out temp))
                            {
                                Debug.WriteLine("AutoDX::StatusUpdate: Invalid value (" + kv + ")");
                                continue;
                            }
                            if (_txDelayMs != temp)
                            {
                                _txDelayMs = temp;
                                RaisePropertyChanged("TxDelayMs");
                            }
                        }
                        break;

                    case "timeout_ms":
                        {
                            int temp;
                            if (!int.TryParse(value, out temp))
                            {
                                Debug.WriteLine("AutoDX::StatusUpdate: Invalid value (" + kv + ")");
                                continue;
                            }
                            if (_timeoutMs != temp)
                            {
                                _timeoutMs = temp;
                                RaisePropertyChanged("TimeoutMs");
                            }
                        }
                        break;

                    case "timeout_restart":
                        {
                            bool new_restart = (value == "1");
                            if (_timeoutRestart != new_restart)
                            {
                                _timeoutRestart = new_restart;
                                RaisePropertyChanged("TimeoutRestart");
                            }
                        }
                        break;

                    case "call_retries":
                        {
                            int temp;
                            if (!int.TryParse(value, out temp))
                            {
                                Debug.WriteLine("AutoDX::StatusUpdate: Invalid value (" + kv + ")");
                                continue;
                            }
                            if (_callRetries != temp)
                            {
                                _callRetries = temp;
                                RaisePropertyChanged("CallRetries");
                            }
                        }
                        break;

                    case "dx_call":
                        _dxCall = value.Replace('\u007f', ' ');
                        RaisePropertyChanged("DxCall");
                        break;

                    case "rx_rst":
                        _rxRst = value.Replace('\u007f', ' ');
                        RaisePropertyChanged("RxRst");
                        break;

                    case "rx_exchange":
                        // Captured verbatim from copy, so it can carry a quote's stand-in.
                        _rxExchange = value.Replace('\u007f', ' ').Replace(CWX.QUOTE_SUBST, '"');
                        RaisePropertyChanged("RxExchange");
                        break;

                    case "qso_count":
                        {
                            uint temp;
                            if (!uint.TryParse(value, out temp))
                            {
                                Debug.WriteLine("AutoDX::StatusUpdate: Invalid value (" + kv + ")");
                                continue;
                            }
                            _qsoCount = temp;
                            RaisePropertyChanged("QsoCount");
                        }
                        break;

                    case "sent_seq":
                        {
                            uint temp;
                            if (!uint.TryParse(value, out temp))
                            {
                                Debug.WriteLine("AutoDX::StatusUpdate: Invalid value (" + kv + ")");
                                continue;
                            }
                            // A changed sequence means a fresh transmission (even if the
                            // text repeats). sent_text is parsed in the same status line;
                            // the event fires after the loop, once both are in hand.
                            //
                            // The first sequence we ever see only establishes a baseline.
                            // _sentSeq starts at 0 while the radio reports whatever the
                            // controller has already sent, so a client connecting
                            // mid-session would otherwise render a transmission that
                            // happened before it arrived as if it had just gone out -- and
                            // after a slice teardown resets the sequence, the next 1 would
                            // replay the same way.
                            if (!_sentSeqSeen)
                            {
                                _sentSeqSeen = true;
                                _sentSeq = temp;
                            }
                            else if (temp != _sentSeq)
                            {
                                _sentSeq = temp;
                                sentChanged = true;
                            }
                        }
                        break;

                    case "sent_text":
                        _lastSentText = value.Replace('\u007f', ' ');
                        break;

                    default:
                        Debug.WriteLine("AutoDX::StatusUpdate: Key not parsed (" + kv + ")");
                        break;
                }
            }

            // Fire once per new transmission, after both sent_seq and sent_text are parsed.
            if (sentChanged && _lastSentText.Length > 0)
            {
                SentTextEventHandler handler = SentTextTransmitted;
                if (handler != null)
                    handler(_lastSentText);
            }
        }
    }
}
