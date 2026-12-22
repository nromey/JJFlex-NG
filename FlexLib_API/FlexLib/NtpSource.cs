// ****************************************************************************
///*!	\file NtpSource.cs
// *	\brief Core FlexLib source
// *
// *	\copyright	Copyright 2026 FlexRadio Systems.  All Rights Reserved.
// *				Unauthorized use, duplication or distribution of this software is
// *				strictly prohibited by law.
// *
// *	\date 2026-07-16
// *	\author Seth Konynenbelt
// */
// ****************************************************************************

using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

using Flex.UiWpfFramework.Mvvm;


namespace Flex.Smoothlake.FlexLib
{
    public class NtpSource : ObservableObject
    {
        /// <summary>
        /// The maximum number of NTP sources the radio supports (_MAX_SOURCES in the radio firmware)
        /// </summary>
        public const int MAX_SOURCES = 10;

        /// <summary>
        /// The maximum description length that always survives the radio's quoted-string
        /// command parsing.  The firmware stores 64 characters, but its parse buffer counts
        /// the surrounding quote characters, so only 62 are always safe on the wire.
        /// </summary>
        public const int MAX_DESCRIPTION_LEN = 62;

        // These mirror the firmware's ntp_source::validate() allowlists -- anything
        // outside them is rejected by the radio with a generic error.
        private static readonly Regex _validID = new Regex(@"^[A-Za-z0-9]([A-Za-z0-9-]*[A-Za-z0-9])?$", RegexOptions.Compiled);
        private static readonly Regex _validAddress = new Regex(@"^[A-Za-z0-9._:%-]+$", RegexOptions.Compiled);
        private static readonly Regex _validDescription = new Regex(@"^[A-Za-z0-9._\- ]*$", RegexOptions.Compiled);

        /// <summary>
        /// True if the id is valid per the radio's rules: 1-64 characters of letters,
        /// digits and hyphens, not starting or ending with a hyphen
        /// </summary>
        public static bool IsValidID(string id)
        {
            return id != null && id.Length <= 64 && _validID.IsMatch(id);
        }

        /// <summary>
        /// True if the address is valid per the radio's rules: 1-253 characters of
        /// letters, digits and . : - _ % characters
        /// </summary>
        public static bool IsValidAddress(string address)
        {
            return address != null && address.Length <= 253 && _validAddress.IsMatch(address);
        }

        /// <summary>
        /// True if the description is valid per the radio's rules: up to 62 characters of
        /// letters, digits, spaces and . _ - characters
        /// </summary>
        public static bool IsValidDescription(string description)
        {
            return description != null && description.Length <= MAX_DESCRIPTION_LEN && _validDescription.IsMatch(description);
        }

        /// <summary>
        /// True if the directive is one of the values the radio accepts: server, pool or peer.
        /// </summary>
        public static bool IsValidDirective(string directive)
        {
            return directive == "server" || directive == "pool" || directive == "peer";
        }

        private Radio _radio;

        public NtpSource(Radio radio, string id)
        {
            _radio = radio;
            _id = id;
        }

        /// <summary>
        /// Removes this NTP source from the radio
        /// </summary>
        public void Remove()
        {
            Remove(null);
        }

        /// <summary>
        /// Removes this NTP source from the radio
        /// </summary>
        /// <param name="reply_handler">An optional handler for the radio's command reply</param>
        public void Remove(ReplyHandler reply_handler)
        {
            if (_radio == null) return;

            if (reply_handler != null)
                _radio.SendReplyCommand(reply_handler, "ntp_sources remove id=" + _id);
            else
                _radio.SendCommand("ntp_sources remove id=" + _id);
        }

        private string _id;
        /// <summary>
        /// The unique identifier for this NTP source.  Immutable once created.
        /// </summary>
        public string ID
        {
            get { return _id; }
        }

        private string _address = "";
        /// <summary>
        /// The hostname or IP address of the NTP source
        /// </summary>
        public string Address
        {
            get { return _address; }
        }

        private string _directive = "";
        /// <summary>
        /// The chrony directive for this source: server, pool or peer
        /// </summary>
        public string Directive
        {
            get { return _directive; }
        }

        private string _description = "";
        /// <summary>
        /// An optional free text description of this NTP source
        /// </summary>
        public string Description
        {
            get { return _description; }
        }

        private bool _prefer;
        /// <summary>
        /// True if the radio's time service should prefer this source when it is reachable.
        ///
        /// Design decision: more than one source may be preferred at a time.
        /// This is intentional -- it matches chrony's own behavior, where the "prefer" option
        /// is valid on any number of sources (chrony then prefers among the reachable ones).
        /// The radio firmware also permits it, so the UI does not restrict prefer to a single
        /// source.
        ///
        /// The radio's ntp_sources API has no subcommand to change prefer on an existing
        /// source, so setting this property routes through Radio.ReplaceNtpSource, which
        /// removes and re-creates the source in place.  The enabled state is preserved and
        /// the change is rolled back if the radio rejects it.
        /// </summary>
        public bool Prefer
        {
            get { return _prefer; }
            set
            {
                if (_prefer == value || _radio == null) return;

                // Changing prefer is an edit like any other -- Radio.ReplaceNtpSource removes
                // and re-creates the source in place (updating this object rather than
                // swapping it out), so the row does not flicker and rolls back on failure.
                // If a replace is already in flight for this source the request is ignored;
                // revert the checkbox to the current value.
                if (!_radio.ReplaceNtpSource(this, _address, _directive, _description, value))
                    RaisePropertyChanged("Prefer");
            }
        }

        // While set, StatusUpdate holds Enabled at this value instead of following the
        // radio's transient enabled reports during an in-place replace (see Radio.ReplaceNtpSource).
        //
        // The pin is set on the UI thread (SetEnabledPin, via Radio.ReplaceNtpSource off the
        // Prefer setter / edit dialog) but read and cleared on the network parse thread
        // (StatusUpdate, the Enabled reply handler, Radio.ParseNtpSourcesStatus).  A bool? is a
        // two-field struct, so an unsynchronized read can tear -- the parse thread could see
        // HasValue with a stale value, or read HasValue and Value inconsistently -- and let a
        // transient enabled=1 through, which is the one-frame On-box blink the pin exists to
        // suppress.  Guard every access with a dedicated leaf lock and have readers take a
        // single consistent snapshot (GetEnabledPin).  The lock is only ever held for a lone
        // field assignment/read and never across a callout, so it cannot deadlock against the
        // radio's _ntpSourcesBeingReplaced lock or any other.
        private readonly object _enabledPinLock = new object();
        private bool? _enabledPin;

        /// <summary>
        /// Pins the Enabled state to <paramref name="enabled"/> so a replace's transient
        /// enabled=1 (a re-created source starts enabled) does not blink the On box.
        /// </summary>
        internal void SetEnabledPin(bool enabled)
        {
            lock (_enabledPinLock)
                _enabledPin = enabled;
        }

        /// <summary>Releases the Enabled pin set by <see cref="SetEnabledPin"/>.</summary>
        internal void ClearEnabledPin()
        {
            lock (_enabledPinLock)
                _enabledPin = null;
        }

        /// <summary>
        /// Returns a consistent snapshot of the enabled pin: the pinned value, or null when no
        /// replace is in flight.  Readers must use this rather than touching _enabledPin
        /// directly so the two-field bool? is never read torn across the UI/parse threads.
        /// </summary>
        private bool? GetEnabledPin()
        {
            lock (_enabledPinLock)
                return _enabledPin;
        }

        /// <summary>
        /// Optimistically applies edited field values to this source and raises change
        /// notifications, so the UI reflects an edit immediately while the radio's
        /// remove/re-create round-trip completes.  Called by Radio.ReplaceNtpSource;
        /// subsequent status updates confirm (or correct) these values.
        /// </summary>
        internal void ApplyLocalEdit(string address, string directive, string description, bool prefer)
        {
            if (_address != address)
            {
                _address = address;
                RaisePropertyChanged("Address");
            }
            if (_directive != directive)
            {
                _directive = directive;
                RaisePropertyChanged("Directive");
            }
            if (_description != description)
            {
                _description = description;
                RaisePropertyChanged("Description");
            }
            if (_prefer != prefer)
            {
                _prefer = prefer;
                RaisePropertyChanged("Prefer");
            }
        }

        private bool _selected;
        /// <summary>
        /// True if this is the source the radio's time service is currently synchronized to
        /// </summary>
        public bool Selected
        {
            get { return _selected; }
        }

        private bool _enabled;
        /// <summary>
        /// Whether this source is enabled.  Setting this property sends the
        /// enable/disable command to the radio; if the radio rejects the command
        /// (e.g. the source was concurrently removed) the value is reverted.
        /// </summary>
        public bool Enabled
        {
            get { return _enabled; }
            set
            {
                // ignore On/Off toggles while a replace (edit / prefer change) is in flight:
                // the source is briefly removed on the radio so the command could be lost, and
                // the enabled state is pinned -- revert the checkbox to the pinned value
                if (GetEnabledPin().HasValue)
                {
                    RaisePropertyChanged("Enabled");
                    return;
                }

                if (_enabled != value)
                {
                    _enabled = value;
                    if (_radio != null)
                    {
                        bool new_value = value;
                        _radio.SendReplyCommand((seq, resp_val, s) =>
                        {
                            if (resp_val == 0 || _enabled != new_value) return;

                            // if a replace started meanwhile the enabled state is pinned --
                            // don't fight it by reverting to a value the pin controls
                            if (GetEnabledPin().HasValue) return;

                            // the radio rejected the change -- revert the optimistic update
                            _enabled = !new_value;
                            RaisePropertyChanged("Enabled");
                            RaisePropertyChanged("Status");
                            RaisePropertyChanged("StateDisplay");
                            RaisePropertyChanged("StratumDisplay");
                            RaisePropertyChanged("ReachabilityDisplay");
                        }, "ntp_sources " + (new_value ? "enable" : "disable") + " id=" + _id);
                    }
                    RaisePropertyChanged("Enabled");
                    RaisePropertyChanged("Status");
                    RaisePropertyChanged("StateDisplay");
                    RaisePropertyChanged("StratumDisplay");
                    RaisePropertyChanged("ReachabilityDisplay");
                }
            }
        }

        private string _state = "";
        /// <summary>
        /// The raw chrony source state reported by the radio: selected, candidate, outlier,
        /// falseticker, jittery or non-selectable.  Empty if the radio has no data for this
        /// source (e.g. disabled) or is running firmware that predates this field.
        /// </summary>
        public string State
        {
            get { return _state; }
        }

        private int _stratum = -1;
        /// <summary>
        /// The source's stratum as reported by chrony, or -1 if unknown.
        /// </summary>
        public int Stratum
        {
            get { return _stratum; }
        }

        private int _reachability = -1;
        /// <summary>
        /// The source's 8-bit chrony reachability register (0-255), or -1 if unknown.
        /// Each bit records whether one of the last 8 polls got a response.
        /// </summary>
        public int Reachability
        {
            get { return _reachability; }
        }

        /// <summary>
        /// A short human readable status for this source suitable for the grid's Status column.
        /// </summary>
        public string Status
        {
            get
            {
                if (!_enabled) return "Disabled";
                // treat the chrony "selected" state as in-use even if the selected=1 token
                // has not been applied yet, so this never disagrees with StateDisplay
                if (_selected || _state == "selected") return "In Use";
                if (_reachability >= 0 && (_reachability & 0xFF) == 0) return "Unreachable";
                switch (_state)
                {
                    case "candidate": return "Candidate";
                    case "falseticker": return "Falseticker";
                    case "jittery": return "Jittery";
                    case "outlier": return "Outlier";
                    case "non-selectable": return "Not usable";
                    default: return "";
                }
            }
        }

        /// <summary>The state spelled out for the details box (friendly wording).</summary>
        public string StateDisplay
        {
            get
            {
                if (!_enabled) return "Disabled";
                if (_selected || _state == "selected") return "In Use";
                switch (_state)
                {
                    case "candidate": return "Candidate";
                    case "falseticker": return "Falseticker (rejected)";
                    case "jittery": return "Jittery";
                    case "outlier": return "Outlier";
                    case "non-selectable": return "Not usable";
                    case "":
                    case "unknown": return "\u2014";
                    default: return _state;
                }
            }
        }

        /// <summary>The stratum for the details box, or an em dash if unknown/disabled.</summary>
        public string StratumDisplay
        {
            get { return (_enabled && _stratum >= 0) ? _stratum.ToString() : "\u2014"; }
        }

        /// <summary>
        /// The reachability for the details box, e.g. "8/8 (reachable)".  The count is how
        /// many of the last 8 polls got a response (set bits in the reachability register).
        /// Shows an em dash for a disabled source or when reachability is unknown.
        /// </summary>
        public string ReachabilityDisplay
        {
            get
            {
                if (!_enabled || _reachability < 0) return "\u2014";

                int reg = _reachability & 0xFF;
                int bits = 0;
                for (int r = reg; r != 0; r >>= 1)
                    bits += r & 1;

                return bits + "/8 (" + (reg == 0 ? "unreachable" : "reachable") + ")";
            }
        }

        /// <summary>
        /// Splits a status string into key=value tokens on spaces, treating
        /// double-quoted values (e.g. description="two words") as single tokens.
        /// The quotes are stripped from the returned tokens.
        /// </summary>
        private static List<string> SplitStatusTokens(string s)
        {
            List<string> tokens = new List<string>();
            StringBuilder sb = new StringBuilder();
            bool in_quotes = false;

            foreach (char c in s)
            {
                if (c == '"')
                {
                    in_quotes = !in_quotes;
                }
                else if (c == ' ' && !in_quotes)
                {
                    if (sb.Length > 0)
                    {
                        tokens.Add(sb.ToString());
                        sb.Clear();
                    }
                }
                else
                {
                    sb.Append(c);
                }
            }

            if (sb.Length > 0)
                tokens.Add(sb.ToString());

            return tokens;
        }

        internal void StatusUpdate(string s)
        {
            foreach (string kv in SplitStatusTokens(s))
            {
                string[] tokens = kv.Split(new char[] { '=' }, 2);
                if (tokens.Length != 2)
                {
                    Debug.WriteLine("NtpSource::StatusUpdate: Invalid key/value pair (" + kv + ")");
                    continue;
                }

                string key = tokens[0];
                string value = tokens[1];

                switch (key.ToLower())
                {
                    case "address":
                        {
                            if (_address == value) continue;

                            _address = value;
                            RaisePropertyChanged("Address");
                        }
                        break;

                    case "directive":
                        {
                            if (_directive == value) continue;

                            _directive = value;
                            RaisePropertyChanged("Directive");
                        }
                        break;

                    case "description":
                        {
                            if (_description == value) continue;

                            _description = value;
                            RaisePropertyChanged("Description");
                        }
                        break;

                    case "enabled":
                        {
                            byte temp;
                            bool b = byte.TryParse(value, out temp);
                            if (!b)
                            {
                                Debug.WriteLine("NtpSource::StatusUpdate: Invalid enabled value (" + kv + ")");
                                continue;
                            }

                            bool incoming = (temp == 1);

                            // While pinned (during an in-place replace) ignore transient enabled
                            // changes: a re-created source momentarily reports enabled=1 before we
                            // re-disable it, and holding the pinned value keeps the On box steady.
                            // Snapshot the pin once so HasValue and Value stay consistent.
                            bool? pin = GetEnabledPin();
                            if (pin.HasValue)
                                incoming = pin.Value;

                            if (_enabled == incoming) continue;

                            _enabled = incoming;
                            RaisePropertyChanged("Enabled");
                            RaisePropertyChanged("Status");
                            RaisePropertyChanged("StateDisplay");
                            // StratumDisplay/ReachabilityDisplay show a dash when disabled
                            RaisePropertyChanged("StratumDisplay");
                            RaisePropertyChanged("ReachabilityDisplay");
                        }
                        break;

                    case "selected":
                        {
                            byte temp;
                            bool b = byte.TryParse(value, out temp);
                            if (!b)
                            {
                                Debug.WriteLine("NtpSource::StatusUpdate: Invalid selected value (" + kv + ")");
                                continue;
                            }

                            if (_selected == (temp == 1)) continue;

                            _selected = (temp == 1);
                            RaisePropertyChanged("Selected");
                            RaisePropertyChanged("Status");
                            RaisePropertyChanged("StateDisplay");
                        }
                        break;

                    case "prefer":
                        {
                            byte temp;
                            bool b = byte.TryParse(value, out temp);
                            if (!b)
                            {
                                Debug.WriteLine("NtpSource::StatusUpdate: Invalid prefer value (" + kv + ")");
                                continue;
                            }

                            if (_prefer == (temp == 1)) continue;

                            _prefer = (temp == 1);
                            RaisePropertyChanged("Prefer");
                        }
                        break;

                    case "state":
                        {
                            if (_state == value) continue;

                            _state = value;

                            // "unknown" means the radio has no chrony data for this (enabled)
                            // source -- clear any stale stratum/reachability so the details box
                            // does not keep showing values from when it was last matched
                            if (value == "unknown")
                            {
                                _stratum = -1;
                                _reachability = -1;
                                RaisePropertyChanged("Stratum");
                                RaisePropertyChanged("StratumDisplay");
                                RaisePropertyChanged("Reachability");
                                RaisePropertyChanged("ReachabilityDisplay");
                            }

                            RaisePropertyChanged("State");
                            RaisePropertyChanged("StateDisplay");
                            RaisePropertyChanged("Status");
                        }
                        break;

                    case "stratum":
                        {
                            int temp;
                            if (!int.TryParse(value, out temp))
                            {
                                Debug.WriteLine("NtpSource::StatusUpdate: Invalid stratum value (" + kv + ")");
                                continue;
                            }

                            if (_stratum == temp) continue;

                            _stratum = temp;
                            RaisePropertyChanged("Stratum");
                            RaisePropertyChanged("StratumDisplay");
                        }
                        break;

                    case "reach":
                        {
                            int temp;
                            if (!int.TryParse(value, out temp))
                            {
                                Debug.WriteLine("NtpSource::StatusUpdate: Invalid reach value (" + kv + ")");
                                continue;
                            }

                            if (_reachability == temp) continue;

                            _reachability = temp;
                            RaisePropertyChanged("Reachability");
                            RaisePropertyChanged("ReachabilityDisplay");
                            RaisePropertyChanged("Status");
                        }
                        break;

                    default:
                        Debug.WriteLine("NtpSource::StatusUpdate: Unparsed key/value pair (" + kv + ")");
                        break;
                }
            }
        }
    }
}
