// ****************************************************************************
///*!	\file Slice.cs
// *	\brief Represents a single Slice receiver
// *
// *	\copyright	Copyright 2012-2017 FlexRadio Systems.  All Rights Reserved.
// *				Unauthorized use, duplication or distribution of this software is
// *				strictly prohibited by law.
// *
// *	\date 2012-03-05
// *	\author Eric Wachsmann, KE5DTO
// */
// ****************************************************************************

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

using System.Diagnostics;
using Flex.UiWpfFramework.Mvvm;
using System.Globalization;
using Flex.Util;
using Util;


namespace Flex.Smoothlake.FlexLib
{
    public enum AGCMode
    {
        None,
        Off,
        Slow,
        Medium,
        Fast
    }

    /// <summary>
    /// JJFlex patch (MIGRATION.md item 35, repair round eighteen): a slice's
    /// safety fields, as positive evidence that the radio reported each key in
    /// the object's life (<see cref="Slice.Reported"/>).
    /// </summary>
    [Flags]
    public enum SliceReported
    {
        None = 0,
        /// <summary>The transmit designation (<c>tx</c>).</summary>
        Designation = 1,
        /// <summary>The frequency (<c>RF_frequency</c>).</summary>
        Frequency = 2,
        /// <summary>The transmit antenna (<c>txant</c>).</summary>
        TransmitAntenna = 4,
        /// <summary>The owning client (<c>client_handle</c>).</summary>
        Owner = 8,
    }

    public enum AGCThresholdMode
    {
        Manual,
        Auto
    }

    public class Slice : ObservableObject
    {
        private Radio _radio;
        public Radio Radio
        {
            get { return _radio; }
        }

        private List<Meter> _meters;

        internal Slice(Radio radio)
        {
            this._meters = new List<Meter>();
            this._radio = radio;
        }
        
        private int _index = -1;
        /// <summary>
        /// Gets the slice index of the Slice.
        /// </summary>
        public int Index
        {
            get { return _index; }
            internal set { _index = value; }
        }

        private string _letter;
        public string Letter
        {
            get { return _letter; }
            internal set { _letter = value; }
        }

        private uint _clientHandle;
        public uint ClientHandle
        {
            get { return _clientHandle; }
            internal set { _clientHandle = value; }
        }

        private List<string> _mode_list = new List<string>();
        /// <summary>
        /// A list of available modes for this slice
        /// </summary>
        public List<string> ModeList
        {
            get { return new List<string>(_mode_list); }
            set { _mode_list = value; }
        }

        /// <summary>
        /// The AutoDX controller bound to this slice (BigBend CW slices). Never null:
        /// the controller is created on first access and configured write-through, so a
        /// caller can arm it before any status has arrived.
        /// </summary>
        public AutoDX AutoDX
        {
            get { return _radio.FindAutoDXBySliceIndex(_index); }
        }

        // --- CW decoder status ------------------------------------------------
        // Streamed on the shared cw status object and routed here by Radio.ParseStatus.
        // Read-only to consumers; set only in ParseCwDecodeStatus.

        private bool _cwDecodeActive;
        /// <summary>Whether a CW decoder is running on this slice.</summary>
        public bool CwDecodeActive
        {
            get { return _cwDecodeActive; }
        }

        private string _cwDecodeText = "";
        /// <summary>The most recently decoded CW text.</summary>
        public string CwDecodeText
        {
            get { return _cwDecodeText; }
        }

        private double _cwDecodeWpm;
        /// <summary>The decoder's estimated sending speed, in words per minute.</summary>
        public double CwDecodeWpm
        {
            get { return _cwDecodeWpm; }
        }

        private double _cwDecodeSnrDb;
        /// <summary>The decoder's estimated signal-to-noise ratio, in dB.</summary>
        public double CwDecodeSnrDb
        {
            get { return _cwDecodeSnrDb; }
        }

        private bool _cwDecodeLocked;
        /// <summary>Whether the decoder's timing is currently locked to the signal.</summary>
        public bool CwDecodeLocked
        {
            get { return _cwDecodeLocked; }
        }

        private int _cwDecodePitchHz;
        /// <summary>The decoder's effective tone pitch, in Hz.</summary>
        public int CwDecodePitchHz
        {
            get { return _cwDecodePitchHz; }
        }

        private bool _cwDecodeLowerSideband;
        /// <summary>Whether the decoder is copying on the lower sideband (CWL).</summary>
        public bool CwDecodeLowerSideband
        {
            get { return _cwDecodeLowerSideband; }
        }

        /// <summary>
        /// Parse a cw decoder status payload (the leading "cw " already removed). The
        /// decoded text is quoted and may contain spaces, so in-quote spaces are
        /// protected before splitting -- same convention as CWX / AutoDX.
        /// </summary>
        internal void ParseCwDecodeStatus(string s)
        {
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
            foreach (string kv in words)
            {
                if (kv.Length == 0) continue;
                int eq = kv.IndexOf('=');
                if (eq < 0) continue;

                string key = kv.Substring(0, eq);
                string value = kv.Substring(eq + 1);

                switch (key.ToLower())
                {
                    case "slice":
                        break; // routed by index already

                    case "active":
                        {
                            uint temp;
                            if (uint.TryParse(value, out temp))
                            {
                                _cwDecodeActive = temp != 0;
                                RaisePropertyChanged("CwDecodeActive");
                            }
                        }
                        break;

                    case "wpm":
                        {
                            double temp;
                            if (StringHelper.TryParseDouble(value, out temp))
                            {
                                _cwDecodeWpm = temp;
                                RaisePropertyChanged("CwDecodeWpm");
                            }
                        }
                        break;

                    case "snr":
                        {
                            double temp;
                            if (StringHelper.TryParseDouble(value, out temp))
                            {
                                _cwDecodeSnrDb = temp;
                                RaisePropertyChanged("CwDecodeSnrDb");
                            }
                        }
                        break;

                    case "lock":
                        {
                            uint temp;
                            if (uint.TryParse(value, out temp))
                            {
                                _cwDecodeLocked = temp != 0;
                                RaisePropertyChanged("CwDecodeLocked");
                            }
                        }
                        break;

                    case "pitch":
                        {
                            int temp;
                            if (StringHelper.TryParseInteger(value, out temp))
                            {
                                _cwDecodePitchHz = temp;
                                RaisePropertyChanged("CwDecodePitchHz");
                            }
                        }
                        break;

                    case "cwl":
                        {
                            uint temp;
                            if (uint.TryParse(value, out temp))
                            {
                                _cwDecodeLowerSideband = temp != 0;
                                RaisePropertyChanged("CwDecodeLowerSideband");
                            }
                        }
                        break;

                    case "text":
                        // A copied double-quote arrives as its stand-in: it cannot travel
                        // literally through a quoted field whose parser toggles on quotes.
                        _cwDecodeText = value.Replace('\u007f', ' ').Replace(CWX.QUOTE_SUBST, '"');
                        RaisePropertyChanged("CwDecodeText");
                        break;

                    default:
                        Debug.WriteLine("Slice::ParseCwDecodeStatus: Key not parsed (" + kv + ")");
                        break;
                }
            }
        }

        private void UpdateIndex(int seq, uint resp_val, string s)
        {
            if (resp_val != 0) return;

            bool b = int.TryParse(s, out _index);

            if (!b)
            {
                Debug.WriteLine("Slice::UpdateIndex-Error parsing Index (" + s + ")");
                return;
            }
            
            _radio.AddSlice(this);
        }

        private bool _active;
        /// <summary>
        /// Gets or sets the whether the Slice is the Active Slice.
        /// </summary>
        public bool Active
        {
            get { return _active; }
            set
            {
                _UpdateActive(value, update_radio:true);
            }
        }

        private void _UpdateActive(bool new_active_value, bool update_radio)
        {
            if (_active != new_active_value)
            {
                _active = new_active_value;

                if(update_radio)
                    _radio.SendCommand("slice set " + _index + " active=" + Convert.ToByte(_active));
                RaisePropertyChanged("Active");

                _radio.UpdateActiveSlice();
            }
        }

        private Panadapter _panadapter;
        /// <summary>
        /// Gets the Panadapter object that the Slice is associated with.
        /// </summary>
        public Panadapter Panadapter
        {
            get { return _panadapter; }
            internal set { _panadapter = value; }
        }

        private uint _panadapterStreamID = 1;
        /// <summary>
        /// Gets the Stream ID of the Panadapter object that the Slice 
        /// is associated with.
        /// </summary>
        public uint PanadapterStreamID
        {
            get { return _panadapterStreamID; }
            internal set
            {
                _panadapterStreamID = value;
            }
        }

        private string _owner;
        public string Owner
        {
            get { return _owner; }
            set
            {
                _owner = value;
                RaisePropertyChanged("Owner");
            }
        }

        private string[] _rx_ant_list;
        /// <summary>
        /// A list of the available RX Antenna ports on 
        /// the radio, i.e. "ANT1", "ANT2", "RX_A", 
        /// "RX_B", "XVTR"
        /// </summary>
        public string[] RXAntList
        {
            get
            {
                if (_rx_ant_list == null)
                    return null;
                else
                    return (string[])_rx_ant_list.Clone();
            }
        }
        
        //TODO:  The antenna selections should be enums?
        private string _rxant;
        /// <summary>
        /// Gets or sets the receive antenna for the slice as a string:  
        /// "ANT1", "ANT2", "RX_A", "RX_B", "XVTR"
        /// </summary>
        public string RXAnt
        {
            get { return _rxant; }
            set
            {
                if (_rxant != value)
                {
                    _rxant = value;
                   if(_rxant != null)
                        _radio.SendCommand("slice set " + _index + " rxant=" + _rxant);
                    RaisePropertyChanged("RXAnt");
                }
            }
        }

        private int _rfGain;
        /// <summary>
        /// Sets the RF gain for the SCU on which this Slice is on (-10, 0 , 10, 20, 30)
        /// </summary>
        [Obsolete("This property is no longer used. Use the RFGain property in Panadapter.cs instead.")]
        public int RFGain
        {
            get { return _rfGain; }
            set
            {
                if (_rfGain != value)
                {
                    _rfGain = value;
                    _radio.SendCommand("slice set" + _index + " rfgain=" + _rfGain);
                    RaisePropertyChanged("RFGain");
                }
            }
        }

        private string[] _tx_ant_list;
        /// <summary>
        /// A list of the available RX Antenna ports on 
        /// the radio, i.e. "ANT1", "ANT2", "RX_A", 
        /// "RX_B", "XVTR"
        /// </summary>
        public string[] TXAntList
        {
            get
            {
                if (_tx_ant_list == null)
                    return new string[] { "ANT1", "ANT2", "XVTR" };
                else
                    return (string[])_tx_ant_list.Clone();
            }
        }

        private string _txant;
        /// <summary>
        /// Gets or sets the transmit antenna for the slice as a string:
        /// "ANT1", "ANT2", "XVTR"
        /// </summary>
        public string TXAnt
        {
            get { return _txant; }
            set
            {
                _UpdateTXAnt(value, update_radio: true);
            }
        }

        private void _UpdateTXAnt(string tx_ant, bool update_radio)
        {
            if (_txant != tx_ant)
            {
                _txant = tx_ant;
                if (update_radio && _txant != null)
                    _radio.SendCommand("slice set " + _index + " txant=" + _txant);
                RaisePropertyChanged("TXAnt");

                if (_isTransmitSlice)
                    _radio.UpdateActiveAmplifier();

                if (_active || _isTransmitSlice)
                    _radio.UpdateExternalTunerState();
            }
        }

        private bool _wide;
        /// <summary>
        /// Gets the 'wide' state of the radio, if applicable.  When true,
        /// the receive preselector filters in the radio are bypassed.
        /// </summary>
        public bool Wide
        {
            get { return _wide; }
            internal set
            {
                _wide = value;
                RaisePropertyChanged("Wide");
            }
        }

        /// <summary>
        /// Gets or sets the demodulation mode for the slice as a string: 
        /// "USB", "DIGU", "LSB", "DIGL", "CW", "DSB", "AM", "SAM", "FM"
        /// </summary>
        private string _demodMode = "USB";

        private string _chainMode = "";
        /// <summary>
        /// The signal chain the radio is actually running for this slice, read-only.
        /// </summary>
        /// <remarks>
        /// Not the same as <see cref="DemodMode"/> for a waveform slice: a waveform declares an
        /// underlying chain, so its mode is the waveform's name while its chain is (for example)
        /// CW. The radio gates its CW features on the chain rather than the mode, so a client
        /// deciding whether a slice can decode CW has to read this instead of DemodMode.
        ///
        /// Empty until the radio reports it: firmware predating the key never sends it, so treat
        /// empty as "unknown" rather than as "not CW".
        /// </remarks>
        public string ChainMode
        {
            get { return _chainMode; }
        }

        public string DemodMode
        {
            get { return _demodMode; }
            set
            {
                if (_demodMode != value && value != null)
                {
                    _demodMode = value.ToUpper();
                    _radio.SendCommand("slice set " + _index + " mode=" + _demodMode);
                    RaisePropertyChanged("DemodMode");
                }
            }
        }

        /// <summary>
        /// Sets the demodulation mode and reports whether the radio accepted it.
        /// </summary>
        /// <remarks>
        /// Behaves like the <see cref="DemodMode"/> setter -- the new mode is applied locally right
        /// away, so a client may display it immediately -- but the command carries a reply handler.
        /// When the radio refuses the mode, the previous value is restored and PropertyChanged is
        /// raised again, so a client is never left showing a mode the radio never entered.
        /// </remarks>
        /// <param name="mode">
        /// Mode to set, in the same string form as <see cref="DemodMode"/> ("USB", "3ALE", "DALE", ...).
        /// </param>
        /// <param name="onResult">
        /// Optional callback invoked with the radio's verdict -- true when the mode was accepted, false
        /// when it was refused -- along with the radio's response text, when it supplied any. Invoked on
        /// the network reply thread.
        /// </param>
        public void SetDemodMode(string mode, Action<bool, string> onResult = null)
        {
            if (string.IsNullOrEmpty(mode)) return;

            string target = mode.ToUpper();
            string previous = _demodMode;

            if (previous == target)
            {
                onResult?.Invoke(true, null);
                return;
            }

            _demodMode = target;
            RaisePropertyChanged("DemodMode");

            _radio.SendReplyCommand((seq, resp_val, s) =>
            {
                if (resp_val == 0)
                {
                    onResult?.Invoke(true, s);
                    return;
                }

                // Roll back only when nothing has moved the mode since this command went out; a newer
                // write or an inbound status supersedes it, and reverting would discard that.
                if (_demodMode == target)
                {
                    _demodMode = previous;
                    RaisePropertyChanged("DemodMode");
                }

                onResult?.Invoke(false, s);
            }, "slice set " + _index + " mode=" + target);
        }

        private bool _lock = true;
        /// <summary>
        /// Gets or sets whether or not the Slice is locked.  When locked, 
        /// the Slice frequency cannot be changed.
        /// </summary>
        public bool Lock
        {
            get { return _lock; }
            set 
            {
                if (_lock != value)
                {
                    _lock = value;
                    string cmd = "slice lock " + _index;
                    if (!_lock) cmd = "slice unlock " + _index;
                    _radio.SendCommand(cmd);
                    RaisePropertyChanged("Lock");
                }
            }
        }

        private bool _autoPan = true;
        public bool AutoPan
        {
            get { return _autoPan; }
            set
            {
                if (_autoPan != value)
                {
                    _autoPan = value;
                    RaisePropertyChanged("AutoPan");
                }
            }
        }

        private int _daxChannel;
        /// <summary>
        /// Gets or sets the DAX Channel for the Slice, from 0 to 8
        /// </summary>
        public int DAXChannel
        {
            get { return _daxChannel; }
            set
            {
                if (_daxChannel != value)
                {
                    _daxChannel = value;
                    _radio.SendCommand("slice set " + _index + " dax=" + _daxChannel);
                    RaisePropertyChanged("DAXChannel");
                }
            }
        }

        private int _sampleRate;
        /// <summary>
        /// The DSP sample rate of the Slice in Hz, as published by the radio
        /// (e.g. 24000, 48000, 96000). Read-only on the client; the radio owns
        /// this value and DAX TX follows it for outbound packet rate.
        /// </summary>
        public int SampleRate
        {
            get { return _sampleRate; }
            private set
            {
                if (_sampleRate == value)
                    return;

                _sampleRate = value;
                RaisePropertyChanged(nameof(SampleRate));
            }
        }

        // JJFlex patch (MIGRATION.md item 23): raised for EVERY rf_frequency the radio reports for
        // this slice, including one equal to the cached value, which the
        // "Freq" PropertyChanged skips. The app needs to know a report
        // ARRIVED, not only that the number changed (#642). The bool is true
        // when the value changed, so the Freq notification follows.
        public event Action<Slice, double, bool> FrequencyReported;

        // JJFlex patch (MIGRATION.md item 23): each subscriber in isolation, so one that throws can
        // neither stop the others nor, on a change, the Freq notification.
        private void OnFrequencyReported(double mhz, bool changed)
        {
            var handlers = FrequencyReported;
            if (handlers == null) return;
            foreach (Action<Slice, double, bool> handler in handlers.GetInvocationList())
            {
                try { handler(this, mhz, changed); }
                catch (Exception ex) { Debug.WriteLine("Slice::FrequencyReported subscriber threw: " + ex.Message); }
            }
        }

        // JJFlex patch (MIGRATION.md item 26): the radio's SUCCESS reply to this
        // client's own tune is its only receipt. Measured on a FLEX-8600
        // (2026-11-06 bench, over SmartLink and on LAN): the radio sends a
        // slice's new rf_frequency to every OTHER client and none to the client
        // that tuned it, which gets only "R|0|". A tune sent without the Freq
        // setter (whose cache write before sending stood in for that status)
        // would otherwise leave this cache on the OLD frequency until another
        // client connected. The caller passes the value its command asked for,
        // from its reply callback, which runs on the reader in order with the
        // radio's statuses: a status the radio sends AFTER the reply (another
        // client's move) still overwrites it. Raises the Freq notification when
        // the value changes. Returns whether it changed.
        public bool AcceptTuneReply(double mhz)
        {
            // JJFlex patch (MIGRATION.md item 35): the radio's word and its count, together.
            lock (_freqSync)
            {
                _freqReports++;
                if (_freq == mhz) return false;
                _freq = mhz;
            }
            RaisePropertyChanged("Freq");
            return true;
        }

        // JJFlex patch: optimistic setters learn their write's outcome (MIGRATION.md
        // item 35). The radio's word on the frequency (a status, a tune's reply),
        // counted with the cache under one lock, so a refused tune's put-back
        // never overwrites a newer report.
        private readonly object _freqSync = new object();
        private long _freqReports;

        private double _freq; // the frequency in MHz
        /// <summary>
        /// The frequency of the Slice in MHz
        /// </summary>
        public double Freq
        {
            get { return _freq; }
            set
            {
                if (_lock)
                {
                    RaisePropertyChanged("Freq");
                    return;
                }

                //if (value < 0.01 || // check low limit
                //    (value > 122.88 - 0.01 && value < 122.88 + 0.01) || // check middle range
                //    (value > 245.76 - 0.01)) // check high limit
                //{
                //    RaisePropertyChanged("Freq");
                //    return;
                //}

                if (_freq != value)
                {
                    // JJFlex patch: optimistic setters learn their write's outcome
                    // (MIGRATION.md item 35). Cached only AFTER the line was written
                    // (this slice's and its diversity child's), so the admission at
                    // the bytes reads the frequency the radio holds, not this setter's
                    // own unsent value; and not at all when a report of the frequency
                    // arrived meanwhile (the radio's word is newer). A line refused
                    // before any byte went changes nothing and raises nothing.
                    long reports;
                    lock (_freqSync) reports = _freqReports;

                    // Change the diversity child frequency so that does not appear to lag behind
                    Slice partner = null;
                    long partnerReports = 0;
                    if (_diversity_on && !_diversity_child && _diversitySlicePartner != null)
                    {
                        if (_diversitySlicePartner._freq != value)
                        {
                            partner = _diversitySlicePartner;
                            lock (partner._freqSync) partnerReports = partner._freqReports;
                        }
                    }

                    string cmd = "slice tune " + _index + " " + StringHelper.DoubleToString(value, "f6");
                    if(!_autoPan) cmd += " autopan=0";
                    _radio.SendReplyCommand(new ReplyHandler(SetFreqReply), cmd, out string refused);
                    if (refused != null) return;   // JJFlex patch (MIGRATION.md item 35)
                    if (partner != null)
                    {
                        bool moved;
                        lock (partner._freqSync)
                        {
                            moved = partner._freqReports == partnerReports;
                            if (moved) partner._freq = value;
                        }
                        if (moved) partner.RaisePropertyChanged("Freq");
                    }
                    lock (_freqSync)
                        if (_freqReports == reports) _freq = value;   // JJFlex patch (MIGRATION.md item 35)
                    RaisePropertyChanged("Freq");
                }
            }
        }

        private void SetFreqReply(int seq, uint resp_val, string s)
        {
            if (resp_val == 0) return;

            double temp;
            bool b = StringHelper.TryParseDouble(s, out temp);
            if (!b)
            {
                Debug.WriteLine("Slice::SetFreqReply: Invalid reply string (" + s + ")");
                return;
            }

            // JJFlex patch (MIGRATION.md item 35): the radio's word and its count, together.
            lock (_freqSync)
            {
                _freq = temp;
                _freqReports++;
            }
            RaisePropertyChanged("Freq");
        }

        private void _SetFilter(int low, int high)
        {
            if (low >= high) return;

            if (_filterLow != low || _filterHigh != high)
            {
                _filterLow = low;
                _filterHigh = high;
                _radio.SendCommand("filt " + _index + " " + low + " " + high);
            }
        }

        private int _rttyMark;
        /// <summary>
        /// Gets or sets the Slice RTTY Mark offset
        /// </summary>
        public int RTTYMark
        {
            get { return _rttyMark; }
            set
            {
                if (_rttyMark != value)
                {
                    _rttyMark = value;
                    _radio.SendCommand("slice set " + _index + " rtty_mark=" + _rttyMark);
                    RaisePropertyChanged("RTTYMark");
                }
            }
        }

        private int _rttyShift;
        /// <summary>
        /// Gets or sets the Slice RTTY Shift offset
        /// </summary>
        public int RTTYShift
        {
            get { return _rttyShift; }
            set
            {
                if (_rttyShift != value)
                {
                    _rttyShift = value;
                    _radio.SendCommand("slice set " + _index + " rtty_shift=" + _rttyShift);
                    RaisePropertyChanged("RTTYShift");
                }
            }
        }

        private int _diglOffset;
        /// <summary>
        /// Gets or sets the Slice DIGL offset
        /// </summary>
        public int DIGLOffset
        {
            get { return _diglOffset; }
            set
            {
                if (_diglOffset != value)
                {
                    _diglOffset = value;
                    _radio.SendCommand("slice set " + _index + " digl_offset=" + _diglOffset);
                    RaisePropertyChanged("DIGLOffset");
                }
            }
        }

        private int _diguOffset;
        /// <summary>
        /// Gets or sets the Slice DIGU offset
        /// </summary>
        public int DIGUOffset
        {
            get { return _diguOffset; }
            set
            {
                if (_diguOffset != value)
                {
                    _diguOffset = value;
                    _radio.SendCommand("slice set " + _index + " digu_offset=" + _diguOffset);
                    RaisePropertyChanged("DIGUOffset");
                }
            }
        }

        private int _filterLow;
        /// <summary>
        /// Gets or sets the Slice receive filter low cut in Hz
        /// </summary>
        public int FilterLow
        {
            get { return _filterLow; }
            set
            {
                if (_demodMode == "FM" || _demodMode == "NFM" )
                {
                    // don't allow FM filter width to be changed via the API
                    Debug.WriteLine("Cannot change RX filter width when in FM mode.");
                    RaisePropertyChanged("FilterLow");
                    return;
                }

                int new_cut = value; 
                if (new_cut > _filterHigh - 10) new_cut = _filterHigh - 10;
                switch(_demodMode)
                {
                    case "LSB":
                    case "DIGL":
                    case "FDVL":
                        if (new_cut < -12000) new_cut = -12000;
                        break;
                    case "CW":
                        if (new_cut < -12000 - _radio.CWPitch)
                            new_cut = -12000 - _radio.CWPitch;
                        break;
                    case "RTTY":
                        if (new_cut < -12000 + _rttyMark)
                            new_cut = -12000 + _rttyMark;
                        if (new_cut > -(50 + _rttyShift))
                            new_cut = -(50 + _rttyShift);
                        break;
                    case "DSB":
                    case "AM":
                    case "SAM":
                    case "FM":
                    case "NFM":
                    case "DFM":
                    case "DSTR":
                    case "AME":
                        if (new_cut < -12000) new_cut = -12000;
                        if (new_cut > -10) new_cut = -10;
                        break;
                    case "USB":
                    case "DIGU":
                    case "FDVU":
                    default:
                        if (new_cut < 0) new_cut = 0;
                        break;
                }

                if (_filterLow != new_cut)
                {
                    _SetFilter(new_cut, _filterHigh);
                    RaisePropertyChanged("FilterLow");
                }
                else if (new_cut != value)
                {
                    RaisePropertyChanged("FilterLow");
                }
            }
        }

        private int _filterHigh;
        /// <summary>
        /// Gets or sets the Slice receive filter high cut in Hz
        /// </summary>
        public int FilterHigh
        {
            get { return _filterHigh; }
            set
            {
                if (_demodMode == "FM" || _demodMode == "NFM" )
                {
                    // don't allow FM filter width to be changed via the API
                    Debug.WriteLine("Cannot change RX filter width when in FM mode.");
                    RaisePropertyChanged("FilterHigh");
                    return;
                }
                int new_cut = value;
                if (new_cut < _filterLow + 10) new_cut = _filterLow + 10;
                switch (_demodMode)
                {
                    case "LSB":
                    case "DIGL":
                    case "FDVL":
                        if (new_cut > 0) new_cut = 0;
                        break;
                    case "CW":
                        if (new_cut > 12000 - _radio.CWPitch)
                            new_cut = 12000 - _radio.CWPitch;
                        break;
                    case "RTTY":
                        if (new_cut > 0 + _rttyMark)
                            new_cut = 0 + _rttyMark;

                        if (new_cut < 50)
                            new_cut = 50;
                        break;
                    case "DSB":
                    case "AM":
                    case "SAM":
                    case "FM":
                    case "NFM":
                    case "DFM":
                    case "DSTR":
                    case "AME":
                        if (new_cut > 12000) new_cut = 12000;
                        if (new_cut < 10) new_cut = 10;
                        break;
                    case "USB":
                    case "DIGU":
                    case "FDVU":
                    default:
                        if (new_cut > 12000) new_cut = 12000;
                        break;
                }

                if (_filterHigh != new_cut)
                {
                    _SetFilter(_filterLow, new_cut);
                    RaisePropertyChanged("FilterHigh");
                }
                else if (new_cut != value)
                {
                    RaisePropertyChanged("FilterHigh");
                }
            }
        }

        /// <summary>
        /// Updates the Slice receive filter bandwidth
        /// </summary>
        /// <param name="low">The filter low cut frequency in Hz</param>
        /// <param name="high">The filter high cut frequecny in Hz</param>
        public void UpdateFilter(int low, int high)
        {
            if (_demodMode == "FM" || _demodMode == "NFM")
            {
                // don't allow FM filter width to be changed via the API
                Debug.WriteLine("Cannot change RX filter width when in FM mode.");
                RaisePropertyChanged("FilterLow");
                RaisePropertyChanged("FilterHigh");
                return;
            }

            switch (_demodMode)
            {
                case "LSB":
                case "DIGL":
                case "FDVL":
                    if (low < -12000) low = -12000;
                    if (high > 0) high = 0;
                    if (high - low < 50) low = high - 50;
                    break;
                case "RTTY":
                    if (low < -12000 + _rttyMark) low = -12000 + _rttyMark;
                    if (high > 0 + _rttyMark) high = 0 + _rttyMark;
                    if (high - low < 50) high = low + 50;

                    int high_limit_min = 50;
                    int low_limit_max = -(50 + _rttyShift);
                    if (low > low_limit_max)
                        low = low_limit_max;
                    if (high < high_limit_min)
                        high = high_limit_min;
                    break;
                case "CW":
                    if (low < -12000 - _radio.CWPitch) low = -12000 - _radio.CWPitch;
                    if (high > 12000 - _radio.CWPitch) high = 12000 - _radio.CWPitch;
                    if (high - low < 50) high = low + 50;
                    break;
                case "DSB":
                case "SAM":
                case "AM":
                case "FM":
                case "NFM":
                case "DFM":
                case "DSTR":
                case "AME":
                    if (low < -12000) low = -12000;
                    if (high > 12000) high = 12000;
                    if (high - low < 50) high = low + 50;
                    break;
                case "USB":
                case "DIGU":
                case "FDVU":
                default:
                    if (low < 0) low = 0;
                    if (high > 12000) high = 12000;
                    if (high - low < 50) high = low + 50;
                    break;
            }

            _SetFilter(low, high);
            RaisePropertyChanged("FilterLow");
            RaisePropertyChanged("FilterHigh");
        }

        private int _audioPan = 50;
        /// <summary>
        /// Gets or sets the left-right pan for the Slice audio from 0 to 100.  
        /// A value of 50 pans evenly between left and right.
        /// </summary>
        public int AudioPan
        {
            get { return _audioPan; }
            set
            {
                int new_val = value;
                // check the limits
                if (new_val < 0) new_val = 0;
                if (new_val > 100) new_val = 100;

                if (_audioPan != new_val)
                {
                    _audioPan = new_val;
                    _radio.SendCommand("slice set " + _index + " audio_pan=" + _audioPan);
                    RaisePropertyChanged("AudioPan");
                }
                else if (new_val != value)
                {
                    RaisePropertyChanged("AudioPan");
                }
            }
        }

        private int _audioGain = 50;
        /// <summary>
        /// Sets the Slice audio level from 0 to 100.
        /// </summary>
        public int AudioGain
        {
            get { return _audioGain; }
            set
            {
                // check the limits
                int new_gain = value;
                if (new_gain < 0) new_gain = 0;
                if (new_gain > 100) new_gain = 100;

                if (_audioGain != new_gain)
                {
                    _audioGain = new_gain;
                    _radio.SendCommand("slice set " + _index + " audio_level=" + _audioGain);

                    RaisePropertyChanged("AudioGain");
                }
                else if (new_gain != value)
                {
                    RaisePropertyChanged("AudioGain");
                }
            }
        }

        private bool _mute;
        /// <summary>
        /// Gets or sets the mute state of the Slice.  When true, the
        /// Slice audio is muted.
        /// </summary>
        public bool Mute
        {
            get { return _mute; }
            set 
            {
                if (_mute != value)
                {
                    _mute = value;
                    _radio.SendCommand("slice set " + _index + " audio_mute=" + Convert.ToByte(value));
                    RaisePropertyChanged("Mute");
                }            
            }
        }

        private bool _anf_on = false;
        /// <summary>
        /// Enables or disables the auto-notch filter (ANF) for the Slice.
        /// </summary>
        public bool ANFOn
        {
            get { return _anf_on; }
            set
            {
                if (_anf_on != value)
                {
                    _anf_on = value;
                    _radio.SendCommand("slice set " + _index + " anf=" + Convert.ToByte(value));
                    RaisePropertyChanged("ANFOn");
                }
            }
        }

        private bool _apf_on = false;
        /// <summary>
        /// Enables or disables the auto-peaking filter (APF) for the Slice.
        /// </summary>
        public bool APFOn
        {
            get { return _apf_on; }
            set
            {
                if (_apf_on != value)
                {
                    _apf_on = value;
                    _radio.SendCommand("slice set " + _index + " apf=" + Convert.ToByte(value));
                    RaisePropertyChanged("APFOn");
                }
            }
        }

        private int _anf_level;
        /// <summary>
        /// Gets or sets the auto-notch filter (ANF) level from 0 to 100.
        /// </summary>
        public int ANFLevel
        {
            get { return _anf_level; }
            set
            {
                // check limits
                int new_value = value;
                if (new_value > 100) new_value = 100;
                if (new_value < 0) new_value = 0;

                if (_anf_level != new_value)
                {
                    _anf_level = new_value;
                    _radio.SendCommand("slice set " + _index + " anf_level=" + _anf_level);
                    RaisePropertyChanged("ANFLevel");
                }
                else if (new_value != value)
                {
                    RaisePropertyChanged("ANFLevel");
                }
            }
        }


        private int _apf_level;
        /// <summary>
        /// Gets or sets the auto-peaking filter (APF) level from 0 to 100.
        /// </summary>
        public int APFLevel
        {
            get { return _apf_level; }
            set
            {
                // check limits
                int new_value = value;
                if (new_value > 100) new_value = 100;
                if (new_value < 0) new_value = 0;

                if (_apf_level != new_value)
                {
                    _apf_level = new_value;
                    _radio.SendCommand("slice set " + _index + " apf_level=" + _apf_level);
                    RaisePropertyChanged("APFLevel");
                }
                else if (new_value != value)
                    RaisePropertyChanged("APFLevel");
            }
        }

        private bool _diversity_on = false;
        /// <summary>
        /// Enables or disables the simple Diversity reception for the Slice.
        /// Only available for the FLEX-6700 and FLEX-6700R.
        /// </summary>
        public bool DiversityOn
        {
            get { return _diversity_on; }
            set
            {
                if (_radio.DiversityIsAllowed)
                {
                    if (_diversity_on != value)
                    {
                        _diversity_on = value;
                        _radio.SendCommand("slice set " + _index + " diversity=" + Convert.ToByte(value));
                        RaisePropertyChanged("DiversityOn");                    
                    }
                }
                else
                {
                    Debug.WriteLine("Cannot enable diversity this radio model (" + _radio.Model + ").  " +
                        "FLEX-6700 or FLEX-6700R required.");
                }
            }
        }

        private bool _diversity_child = false;
        /// <summary>
        /// Represents if this slice is a diversity child. Only available for 2-SCU radios
        /// </summary>
        public bool DiversityChild
        {
            get { return _diversity_child; }
            internal set
            {
                if (_radio.DiversityIsAllowed)
                {
                    if (_diversity_child != value)
                        _diversity_child = value;
                }
                else
                {
                    Debug.WriteLine("Cannot enable diversity on this radio model (" + _radio.Model + ").  " +
                        "FLEX-6600, 6700, 8600, or 6700R required.");
                }
            }
        }

        private int _diversity_index = -1;
        /// <summary>
        /// The slice index of the paired diversity slice.
        /// </summary>
        public int DiversityIndex
        {
            get { return _diversity_index; }
            internal set
            {
                if (_diversity_index != value)
                {
                    _diversity_index = value;

                    if (_diversity_on)
                    {
                        _diversitySlicePartner = _radio.FindSliceByIndex(_diversity_index);
                    }
                    else
                    {
                        _diversitySlicePartner = null;
                    }

                    RaisePropertyChanged("DiversityIndex");
                }
            }
        }

        private Slice _diversitySlicePartner;
        /// <summary>
        /// The diversity Slice is associated with this Slice, if
        /// this Slice is a diversity Slice parent or child.
        /// If this Slice is a diversity parent, DiversitySlicePartner
        /// will be the diversity child Slice and vice versa.
        /// </summary>
        public Slice DiversitySlicePartner
        {
            get { return _diversitySlicePartner; }
            internal set
            {
                if (_diversitySlicePartner != value)
                {
                    _diversitySlicePartner = value;
                }
            }
        }

        public void SendCWAutotuneCommand(bool? isIntermittent)
        {
            if (isIntermittent is null)
            {
                _radio.SendCommand($"slice auto_tune {Index}");
                return;
            }

            _radio.SendCommand($"slice auto_tune {Index} int={Convert.ToByte(isIntermittent)}");
        }

        private bool _wnb_on;
        /// <summary>
        /// Enables or disables the Wideband Noise Blanker (WNB) for the Slice.
        /// </summary>
        public bool WNBOn
        {
            get { return _wnb_on; }
            set
            {
                if (_wnb_on != value)
                {
                    _wnb_on = value;
                    _radio.SendCommand("slice set " + _index + " wnb=" + Convert.ToByte(value));
                    RaisePropertyChanged("WNBOn");
                }
            }
        }

        private bool _nb_on;
        /// <summary>
        /// Enables or disables the Noise Blanker (NB) for the Slice.
        /// </summary>
        public bool NBOn
        {
            get => _nb_on;
            set
            {
                if (_nb_on != value)
                {
                    _nb_on = value;
                    _radio.SendCommand("slice set " + _index + " nb=" + Convert.ToByte(value));
                    RaisePropertyChanged("NBOn");
                }
            }
        }

        private int _wnb_level;
        /// <summary>
        /// Gets or sets the Wideband Noise Blanker (WNB) level from 0 to 100.
        /// </summary>
        public int WNBLevel
        {
            get { return _wnb_level; }
            set
            {
                int new_val = value;
                // check the limits
                if (new_val < 0) new_val = 0;
                if (new_val > 100) new_val = 100;

                if (_wnb_level != new_val)
                {
                    _wnb_level = new_val;
                    _radio.SendCommand("slice set " + _index + " wnb_level=" + _wnb_level);
                    RaisePropertyChanged("WNBLevel");
                }
                else if (new_val != value)
                {
                    RaisePropertyChanged("WNBLevel");
                }
            }
        }

        private int _nb_level;
        /// <summary>
        /// Gets or sets the Noise Blanker (NB) level from 0 to 100.
        /// </summary>
        public int NBLevel
        {
            get => _nb_level;
            set
            {
                int new_val = value;
                // check the limits
                if (new_val < 0) new_val = 0;
                if (new_val > 100) new_val = 100;

                if (_nb_level != new_val)
                {
                    _nb_level = new_val;
                    _radio.SendCommand("slice set " + _index + " nb_level=" + _nb_level);
                    RaisePropertyChanged("NBLevel");
                }
                else if (new_val != value)
                {
                    RaisePropertyChanged("NBLevel");
                }
            }
        }

        private bool _nr_on;
        /// <summary>
        /// Enables or disables the Noise Reduction (NR) for the Slice.
        /// </summary>
        public bool NROn
        {
            get => _nr_on;
            set
            {
                if (_nr_on != value)
                {
                    _nr_on = value;
                    _radio.SendCommand("slice set " + _index + " nr=" + Convert.ToByte(_nr_on));
                    RaisePropertyChanged("NROn");
                }
            }
        }

        private int _nr_level;
        /// <summary>
        /// Gets or sets the Noise Reduction (NR) level from 0 to 100 for the Slice.
        /// </summary>
        public int NRLevel
        {
            get => _nr_level;
            set
            {
                int new_val = value;
                // check the limits
                if (new_val < 0) new_val = 0;
                if (new_val > 100) new_val = 100;

                if (_nr_level != new_val)
                {
                    _nr_level = new_val;
                    _radio.SendCommand("slice set " + _index + " nr_level=" + _nr_level);
                    RaisePropertyChanged("NRLevel");
                }
                else if (new_val != value)
                    RaisePropertyChanged("NRLevel");
            }
        }

        private bool _nrl_on;
        /// <summary>
        /// Enables or disables the lms legacy noise reduction (NRL) for the slice.
        /// </summary>
        public bool NRLOn
        {
            get => _nrl_on;
            set 
            { 
                if (_nrl_on == value) return;

                _nrl_on = value;
                _radio.SendCommand($"slice set {_index} lms_nr={Convert.ToByte(_nrl_on)}");
                RaisePropertyChanged(nameof(NRLOn));
            }
        }

        private int _nrl_level;
        /// <summary>
        /// Gets or sets the lms legacy Noise Reduction (NRL) level from 0 to 100 for the slice.
        /// </summary>
        public int NRL_Level
        {
            get => _nrl_level;
            set
            {
                if (value == _nrl_level) return;

                int new_val = value;
                // check the limits
                if (new_val < 0) new_val = 0;
                if (new_val > 100) new_val = 100;

                if (_nrl_level != new_val)
                {
                    _nrl_level = new_val;
                    _radio.SendCommand($"slice set {_index} lms_nr_level={_nrl_level}");
                    RaisePropertyChanged(nameof(NRL_Level));
                }
                else if (new_val != value)
                    RaisePropertyChanged(nameof(NRL_Level));
            }
        }

        private bool _anfl_on;
        /// <summary>
        /// Enables or disables the lms legacy auto-notch filter (ANFL) for the slice.
        /// </summary>
        public bool ANFLOn
        {
            get => _anfl_on;
            set
            {
                if (_anfl_on == value) return;

                _anfl_on = value;
                _radio.SendCommand($"slice set {_index} lms_anf={Convert.ToByte(_anfl_on)}");
                RaisePropertyChanged(nameof(ANFLOn));
            }
        }

        private int _anfl_level;
        /// <summary>
        /// Gets or sets the lms legacy auto-notch filter (ANFL) level from 0 to 100 for the slice.
        /// </summary>
        public int ANFL_Level
        {
            get => _anfl_level;
            set
            {
                if (value == _anfl_level) return;

                int new_val = value;
                // check the limits
                if (new_val < 0) new_val = 0;
                if (new_val > 100) new_val = 100;

                if (_anfl_level != new_val)
                {
                    _anfl_level = new_val;
                    _radio.SendCommand($"slice set {_index} lms_anf_level={_anfl_level}");
                    RaisePropertyChanged(nameof(ANFL_Level));
                }
                else if (new_val != value)
                    RaisePropertyChanged(nameof(ANFL_Level));
            }
        }

        private bool _nrs_on;
        /// <summary>
        /// Enables or disables spectral subtraction noise reduction (NRS) for the slice.
        /// </summary>
        public bool NRSOn
        {
            get => _nrs_on;
            set
            {
                if (_nrs_on == value) return;

                _nrs_on = value;
                _radio.SendCommand($"slice set {_index} speex_nr={Convert.ToByte(_nrs_on)}");
                RaisePropertyChanged(nameof(NRSOn));
            }
        }

        private int _nrs_level;
        /// <summary>
        /// Gets or sets spectral subtraction noise reduction (NRS) level from 0 to 50 of the slice.
        /// </summary>
        public int NRSLevel
        {
            get => _nrs_level;
            set
            {
                if (value == _nrs_level) return;

                int new_val = value;
                // check the limits
                if (new_val < 0) new_val = 0;
                if (new_val > 50) new_val = 50;

                if (_nrs_level != new_val)
                {
                    _nrs_level = new_val;
                    _radio.SendCommand($"slice set {_index} speex_nr_level={_nrs_level}");
                    RaisePropertyChanged(nameof(NRSLevel));
                }
                else if (new_val != value)
                    RaisePropertyChanged(nameof(NRSLevel));

            }
        }

        private bool _rnn_on;
        /// <summary>
        /// Enables or disables AI noise reduction (RNN) for the slice.
        /// </summary>
        public bool RNNOn
        {
            get => _rnn_on;
            set
            {
                if (_rnn_on == value) return;

                _rnn_on = value;
                _radio.SendCommand($"slice set {_index} rnnoise={Convert.ToByte(_rnn_on)}");
                RaisePropertyChanged(nameof(RNNOn));
            }
        }

        private bool _anft_on;
        /// <summary>
        /// Enables or disables FFT-based automatic notch filter (ANFT) for the slice.
        /// </summary>
        public bool ANFTOn
        {
            get => _anft_on;
            set
            {
                if (_anft_on == value) return;

                _anft_on = value;
                _radio.SendCommand($"slice set {_index} anft={Convert.ToByte(_anft_on)}");
                RaisePropertyChanged(nameof(ANFTOn));
            }
        }

        private bool _nrf_on;
        /// <summary>
        /// Enables or disables Noise Reduction w/ Filter (NRF, better NR) for the slice.
        /// </summary>
        public bool NRFOn
        {
            get => _nrf_on;
            set
            {
                if (_nrf_on == value) return;

                _nrf_on = value;
                _radio.SendCommand($"slice set {_index} nrf={Convert.ToByte(_nrf_on)}");
                RaisePropertyChanged(nameof(NRFOn));
            }
        }

        private int _nrDelay;
        /// <summary>Gets or sets the NR delay.</summary>
        public int NrDelay
        {
            get => _nrDelay;
            set
            {
                if (_nrDelay == value) return;

                int new_val = value;
                if (new_val > 512) new_val = 512;
                if (new_val < 1) new_val = 1;

                if (_nrDelay != new_val)
                {
                    _nrDelay = new_val;
                    _radio.SendCommand($"slice set {_index} nr_delay={_nrDelay}");
                    RaisePropertyChanged(nameof(NrDelay));
                }
                else if (new_val != value)
                {
                    RaisePropertyChanged(nameof(NrDelay));
                }
            }
        }

        private int _nrWlen;
        /// <summary>Gets or sets the NR window length.</summary>
        public int NrWlen
        {
            get => _nrWlen;
            set
            {
                // Window length must be a power of 2
                if (!MathHelper.IsPowerOf2(value) || _nrWlen == value) return;

                int new_val = value;
                if (new_val < 32) new_val = 32;
                if (new_val > 512) new_val = 512;

                if (_nrWlen != new_val)
                {
                    _nrWlen = new_val;
                    _radio.SendCommand($"slice set {_index} nr_wlen={_nrWlen}");
                    RaisePropertyChanged(nameof(NrWlen));
                }
                else if (new_val != value)
                {
                    RaisePropertyChanged(nameof(NrWlen));
                }
            }
        }

        private string _nrIsdft;
        /// <summary>
        /// Gets or sets which time index to use during NR's inverse SDFT. Can be "one", "half", or "zero" (not recommended)
        /// </summary>
        public string NrIsdft
        {
            get => _nrIsdft;
            set
            {
                if (_nrIsdft == value) return;
                if (value != "one" && value != "half" && value != "zero")
                {
                    RaisePropertyChanged(nameof(NrIsdft));
                    return;
                }

                _nrIsdft = value;
                _radio.SendCommand($"slice set {_index} nr_isdft_mode={_nrIsdft}");
                RaisePropertyChanged(nameof(NrIsdft));
            }
        }

        private string _nrAdaptMode;
        /// <summary>Gets or sets the NR adapt mode.</summary>
        public string NrAdaptMode
        {
            get => _nrAdaptMode;
            set
            {
                if (_nrAdaptMode == value) return;
                if (value != "auto" && value != "fast" && value != "slow")
                {
                    RaisePropertyChanged(nameof(NrAdaptMode));
                    return;
                }

                _nrAdaptMode = value;
                _radio.SendCommand($"slice set {_index} nr_adapt_mode={_nrAdaptMode}");
                RaisePropertyChanged(nameof(NrAdaptMode));
            }
        }

        private int _anfDelay;
        /// <summary>Gets or sets the ANF delay.</summary>
        public int AnfDelay
        {
            get => _anfDelay;
            set
            {
                if (_anfDelay == value) return;

                int new_val = value;
                if (new_val > 512) new_val = 512;
                if (new_val < 1) new_val = 1;

                if (_anfDelay != new_val)
                {
                    _anfDelay = new_val;
                    _radio.SendCommand($"slice set {_index} anf_delay={_anfDelay}");
                    RaisePropertyChanged(nameof(AnfDelay));
                }
                else if (new_val != value)
                {
                    RaisePropertyChanged(nameof(AnfDelay));
                }
            }
        }

        private int _anfWlen;
        /// <summary>Gets or sets the ANF window length.</summary>
        public int AnfWlen
        {
            get => _anfWlen;
            set
            {
                // Window length must be a power of 2
                if (!MathHelper.IsPowerOf2(value) || _anfWlen == value) return;

                int new_val = value;
                if (new_val < 32) new_val = 32;
                if (new_val > 512) new_val = 512;

                if (_anfWlen != new_val)
                {
                    _anfWlen = new_val;
                    _radio.SendCommand($"slice set {_index} anf_wlen={_anfWlen}");
                    RaisePropertyChanged(nameof(AnfWlen));
                }
                else if (new_val != value)
                {
                    RaisePropertyChanged(nameof(AnfWlen));
                }
            }
        }

        private string _anfIsdft;
        /// <summary>
        /// Gets or sets which time index to use during ANF's inverse SDFT. Can be "one", "half", or "zero" (not recommended)
        /// </summary>
        public string AnfIsdft
        {
            get => _anfIsdft;
            set
            {
                if (_anfIsdft == value) return;
                if (value != "one" && value != "half" && value != "zero")
                {
                    RaisePropertyChanged(nameof(AnfIsdft));
                    return;
                }

                _anfIsdft = value;
                _radio.SendCommand($"slice set {_index} anf_isdft_mode={_anfIsdft}");
                RaisePropertyChanged(nameof(AnfIsdft));
            }
        }

        private string _anfAdaptMode;
        /// <summary>Gets or sets the ANF adapt mode.</summary>
        public string AnfAdaptMode
        {
            get => _anfAdaptMode;
            set
            {
                if (_anfAdaptMode == value) return;
                if (value != "auto" && value != "fast" && value != "slow")
                {
                    RaisePropertyChanged(nameof(AnfAdaptMode));
                    return;
                }

                _anfAdaptMode = value;
                _radio.SendCommand($"slice set {_index} anf_adapt_mode={_anfAdaptMode}");
                RaisePropertyChanged(nameof(AnfAdaptMode));
            }
        }

        private int _nrlDelay;
        /// <summary>Gets or sets the NRL (LMS NR) delay.</summary>
        public int NrlDelay
        {
            get => _nrlDelay;
            set
            {
                if (_nrlDelay == value) return;

                int new_val = value;
                if (new_val > 512) new_val = 512;
                if (new_val < 1) new_val = 1;

                if (_nrlDelay != new_val)
                {
                    _nrlDelay = new_val;
                    _radio.SendCommand($"slice set {_index} lms_nr_delay={_nrlDelay}");
                    RaisePropertyChanged(nameof(NrlDelay));
                }
                else if (new_val != value)
                {
                    RaisePropertyChanged(nameof(NrlDelay));
                }
            }
        }

        private int _nrlTaps;
        /// <summary>Gets or sets the NRL (LMS NR) tap count.</summary>
        public int NrlTaps
        {
            get => _nrlTaps;
            set
            {
                if (_nrlTaps == value) return;

                int new_val = value;
                if (new_val > 512) new_val = 512;
                if (new_val < 1) new_val = 1;

                if (_nrlTaps != new_val)
                {
                    _nrlTaps = new_val;
                    _radio.SendCommand($"slice set {_index} lms_nr_taps={_nrlTaps}");
                    RaisePropertyChanged(nameof(NrlTaps));
                }
                else if (new_val != value)
                {
                    RaisePropertyChanged(nameof(NrlTaps));
                }
            }
        }

        private uint _nrlLeakageLevel;
        /// <summary>Gets or sets the NRL (LMS NR) leakage level.</summary>
        public uint NrlLeakageLevel
        {
            get => _nrlLeakageLevel;
            set
            {
                if (_nrlLeakageLevel == value) return;

                uint new_val = value;
                if (new_val > 100) new_val = 100;

                if (_nrlLeakageLevel != new_val)
                {
                    _nrlLeakageLevel = new_val;
                    _radio.SendCommand($"slice set {_index} lms_nr_leakage_level={_nrlLeakageLevel}");
                    RaisePropertyChanged(nameof(NrlLeakageLevel));
                }
                else if (new_val != value)
                {
                    RaisePropertyChanged(nameof(NrlLeakageLevel));
                }
            }
        }

        private int _anflDelay;
        /// <summary>Gets or sets the ANFL (LMS ANF) delay.</summary>
        public int AnflDelay
        {
            get => _anflDelay;
            set
            {
                if (_anflDelay == value) return;

                int new_val = value;
                if (new_val > 512) new_val = 512;
                if (new_val < 1) new_val = 1;

                if (_anflDelay != new_val)
                {
                    _anflDelay = new_val;
                    _radio.SendCommand($"slice set {_index} lms_anf_delay={_anflDelay}");
                    RaisePropertyChanged(nameof(AnflDelay));
                }
                else if (new_val != value)
                {
                    RaisePropertyChanged(nameof(AnflDelay));
                }
            }
        }

        private int _anflTaps;
        /// <summary>Gets or sets the ANFL (LMS ANF) tap count.</summary>
        public int AnflTaps
        {
            get => _anflTaps;
            set
            {
                if (_anflTaps == value) return;

                int new_val = value;
                if (new_val > 512) new_val = 512;
                if (new_val < 1) new_val = 1;

                if (_anflTaps != new_val)
                {
                    _anflTaps = new_val;
                    _radio.SendCommand($"slice set {_index} lms_anf_taps={_anflTaps}");
                    RaisePropertyChanged(nameof(AnflTaps));
                }
                else if (new_val != value)
                {
                    RaisePropertyChanged(nameof(AnflTaps));
                }
            }
        }

        private uint _anflLeakageLevel;
        /// <summary>Gets or sets the ANFL (LMS ANF) leakage level.</summary>
        public uint AnflLeakageLevel
        {
            get => _anflLeakageLevel;
            set
            {
                if (_anflLeakageLevel == value) return;

                uint new_val = value;
                if (new_val > 100) new_val = 100;

                if (_anflLeakageLevel != new_val)
                {
                    _anflLeakageLevel = new_val;
                    _radio.SendCommand($"slice set {_index} lms_anf_leakage_level={_anflLeakageLevel}");
                    RaisePropertyChanged(nameof(AnflLeakageLevel));
                }
                else if (new_val != value)
                {
                    RaisePropertyChanged(nameof(AnflLeakageLevel));
                }
            }
        }

        private int _anftMinDb;
        /// <summary>Gets or sets the ANFT minimum dB threshold.</summary>
        public int AnftMinDb
        {
            get => _anftMinDb;
            set
            {
                if (_anftMinDb == value) return;
                _anftMinDb = value;
                _radio.SendCommand($"slice set {_index} anft_min_db={_anftMinDb}");
                RaisePropertyChanged(nameof(AnftMinDb));
            }
        }

        private int _anftToneDbDiff;
        /// <summary>Gets or sets the ANFT tone dB differential.</summary>
        public int AnftToneDbDiff
        {
            get => _anftToneDbDiff;
            set
            {
                if (_anftToneDbDiff == value) return;
                _anftToneDbDiff = value;
                _radio.SendCommand($"slice set {_index} anft_tone_db_diff={_anftToneDbDiff}");
                RaisePropertyChanged(nameof(AnftToneDbDiff));
            }
        }

        private int _nrfWlen;
        /// <summary>Gets or sets the NRF window length.</summary>
        public int NrfWlen
        {
            get => _nrfWlen;
            set
            {
                // Window length must be a power of 2
                if (!MathHelper.IsPowerOf2(value) || _nrfWlen == value) return;

                int new_val = value;
                if (new_val < 512) new_val = 512;
                if (new_val > 8192) new_val = 8192;

                if (_nrfWlen != new_val)
                {
                    _nrfWlen = new_val;
                    _radio.SendCommand($"slice set {_index} nrf_wlen={_nrfWlen}");
                    RaisePropertyChanged(nameof(NrfWlen));
                }
                else if (new_val != value)
                {
                    RaisePropertyChanged(nameof(NrfWlen));
                }
            }
        }

        /// <summary>
        /// Asks the radio to restore this slice's DSP parameters to the firmware defaults.
        /// </summary>
        /// <param name="dsp_algorithm">Which DSP algorithm to reset: (all|nr|anf|lms_nr|lms_anf|nrf|speex_nr|anft).</param>
        public void SendDspControlsResetCommand(string dsp_algorithm)
        {
            if (dsp_algorithm is not null) _radio.SendCommand($"slice reset {_index} dsp_param={dsp_algorithm}");
        }

        private AGCMode StringToAGCMode(string s)
        {
            AGCMode mode = AGCMode.None;
            switch (s.ToLower())
            {
                case "off": mode = AGCMode.Off; break;
                case "med": mode = AGCMode.Medium; break;
                case "slow": mode = AGCMode.Slow; break;
                case "fast": mode = AGCMode.Fast; break;
            }

            return mode;
        }

        private string AGCModeToString(AGCMode mode)
        {
            string s = "";
            switch (mode)
            {
                case AGCMode.Off: s = "off"; break;
                case AGCMode.Slow: s = "slow"; break;
                case AGCMode.Medium: s = "med"; break;
                case AGCMode.Fast: s = "fast"; break;
            }

            return s;
        }

        private AGCMode _agc_mode;
        /// <summary>
        /// Gets or sets the current AGC mode for the Slice.
        /// </summary>
        public AGCMode AGCMode
        {
            get { return _agc_mode; }
            set
            {
                if (_agc_mode != value)
                {
                    _agc_mode = value;
                    _radio.SendCommand("slice set " + _index + " agc_mode=" + AGCModeToString(_agc_mode));
                    RaisePropertyChanged("AGCMode");
                }
            }
        }

        private uint _agc_threshold;
        public uint AGCThreshold
        {
            get => _agc_threshold;
            set
            {
                uint new_value = value > 100 ? 100u : value;

                if (_agc_threshold != new_value)
                {
                    _agc_threshold = new_value;
                    _radio.SendCommand($"slice set {_index} agc_threshold={_agc_threshold}");
                    RaisePropertyChanged(nameof(AGCThreshold));
                }
                else if (new_value != value)
                    RaisePropertyChanged(nameof(AGCThreshold));
            }
        }

        private AGCThresholdMode _agc_threshold_mode = AGCThresholdMode.Manual;
        public AGCThresholdMode AGCThresholdMode
        {
            get => _agc_threshold_mode;
            set
            {
                if (_agc_threshold_mode != value)
                {
                    _agc_threshold_mode = value;
                    _radio.SendCommand($"slice set {_index} agc_threshold_mode={AGCThresholdModeToString(_agc_threshold_mode)}");
                    RaisePropertyChanged(nameof(AGCThresholdMode));
                }
            }
        }

        private static string AGCThresholdModeToString(AGCThresholdMode mode) => mode switch
        {
            AGCThresholdMode.Auto => "auto",
            _ => "manual"
        };

        private static bool TryParseAGCThresholdMode(string s, out AGCThresholdMode mode)
        {
            switch (s)
            {
                case "auto": mode = AGCThresholdMode.Auto; return true;
                case "manual": mode = AGCThresholdMode.Manual; return true;
                default: mode = default; return false;
            }
        }

        private int _agc_off_level;
        public int AGCOffLevel
        {
            get { return _agc_off_level; }
            set
            {
                int new_value = value;
                if (new_value > 100) new_value = 100;
                if (new_value < 0) new_value = 0;

                if (_agc_off_level != new_value)
                {
                    _agc_off_level = new_value;
                    _radio.SendCommand("slice set " + _index + " agc_off_level=" + _agc_off_level);
                    RaisePropertyChanged("AGCOffLevel");
                }
                else if (new_value != value)
                    RaisePropertyChanged("AGCOffLevel");
            }
        }

        private bool _isTransmitSlice = false;
        public bool IsTransmitSlice
        {
            get { return _isTransmitSlice; }
            set
            {
                _UpdateIsTransmitSlice(value, update_radio:true);
            }
        }

        private void _UpdateIsTransmitSlice(bool is_transmit_slice, bool update_radio)
        {
            if (_isTransmitSlice != is_transmit_slice)
            {
                _isTransmitSlice = is_transmit_slice;
                if(update_radio)
                    _radio.SendCommand("slice set " + _index + " tx=" + Convert.ToByte(_isTransmitSlice));
                RaisePropertyChanged("IsTransmitSlice");

                _radio.UpdateTransmitSlice(); // also calls UpdateExternalTunerState()

                if (_isTransmitSlice)
                    _radio.UpdateActiveAmplifier();

                _radio.UpdateGuiClientListTXSlices();
            }
        }      

        private bool _eqCompBypass = false;
        public bool EqCompBypass
        {
            get { return _eqCompBypass; }
            set
            {
                if (_eqCompBypass != value)
                {
                    _eqCompBypass = value;
                    RaisePropertyChanged("EqCompBypass");
                }
            }
        }

        private bool _loopA;
        public bool LoopA
        {
            get { return _loopA; }
            set
            {
                if (_loopA != value)
                {
                    _loopA = value;
                    _radio.SendCommand("slice set " + _index + " loopa=" + Convert.ToByte(_loopA));
                    RaisePropertyChanged("LoopA");
                }
            }
        }

        private bool _loopB;
        public bool LoopB
        {
            get { return _loopB; }
            set
            {
                if (_loopB != value)
                {
                    _loopB = value;
                    _radio.SendCommand("slice set " + _index + " loopb=" + Convert.ToByte(_loopB));
                    RaisePropertyChanged("LoopB");
                }
            }
        }

        private bool _qsk;
        public bool QSK
        {
            get { return _qsk; }
        }

        private bool _ritOn;
        public bool RITOn
        {
            get { return _ritOn; }
            set
            {
                if (_ritOn != value)
                {
                    _ritOn = value;
                    _radio.SendCommand("slice set " + _index + " rit_on=" + Convert.ToByte(_ritOn));
                    RaisePropertyChanged("RITOn");
                }
            }
        }

        private int _ritFreq; // in Hz
        public int RITFreq
        {
            get { return _ritFreq; }
            set
            {
                // check limits
                if (value > 99999 || value < -99999)
                {
                    RaisePropertyChanged("RITFreq");
                    return;
                }

                if (_ritFreq != value)
                {
                    _ritFreq = value;
                    _radio.SendCommand("slice set " + _index + " rit_freq=" + _ritFreq);
                    RaisePropertyChanged("RITFreq");
                }
            }
        }

        private bool _xitOn;
        public bool XITOn
        {
            get { return _xitOn; }
            set
            {
                if (_xitOn != value)
                {
                    _xitOn = value;
                    _radio.SendCommand("slice set " + _index + " xit_on=" + Convert.ToByte(_xitOn));
                    RaisePropertyChanged("XITOn");
                }
            }
        }

        private int _xitFreq; // in Hz
        public int XITFreq
        {
            get { return _xitFreq; }
            set
            {
                // check limits
                if (value > 99999 || value < -99999)
                {
                    RaisePropertyChanged("XITFreq");
                    return;
                }

                if (_xitFreq != value)
                {
                    _xitFreq = value;
                    _radio.SendCommand("slice set " + _index + " xit_freq=" + _xitFreq);
                    RaisePropertyChanged("XITFreq");
                }
            }
        }

        private int _tuneStep = 10;
        public int TuneStep
        {
            get { return _tuneStep; }
            set
            {
                int new_value = value;
                if (new_value < 1)
                    new_value = 1;

                if (_tuneStep != new_value)
                {
                    _tuneStep = new_value;
                    _radio.SendCommand("slice set " + _index + " step=" + _tuneStep);
                    RaisePropertyChanged("TuneStep");
                }
                else if (new_value != value)
                {
                    RaisePropertyChanged("TuneStep");
                }
            }
        }

        private int[] _tuneStepList = { 1, 10, 50, 100, 500, 1000, 2000, 3000 };
        public int[] TuneStepList
        {
            get { return _tuneStepList; }
            set
            {
                if (value == null) return;

                if (_tuneStepList == null || 
                    (_tuneStepList != value && !_tuneStepList.SequenceEqual(value)))
                {
                    _tuneStepList = value;
                    string cmd = "slice set " + _index + "step_list=";
                    for (int i = 0; i < _tuneStepList.Length; i++)
                    {
                        cmd += _tuneStepList[i];
                        if (i != _tuneStepList.Length - 1) cmd += ",";
                    }
                    _radio.SendCommand(cmd);

                    RaisePropertyChanged("TuneStepList");
                }
            }
        }

        private bool _record_on = false;
        /// <summary>
        /// Enables or disables audio recording for the Slice.
        /// </summary>
        public bool RecordOn
        {
            get { return _record_on; }
            set
            {
                if (_record_on != value)
                {
                    _record_on = value;
                    _radio.SendCommand("slice set " + _index + " record=" + Convert.ToByte(_record_on));
                    RaisePropertyChanged("RecordOn");
                }
            }
        }

        private bool _playOn = false;
        /// <summary>
        /// Enables or disables audio recording playback for the Slice.
        /// </summary>
        public bool PlayOn
        {
            get { return _playOn; }
            set
            {
                if (_playOn != value)
                {
                    _playOn = value;
                    _radio.SendCommand("slice set " + _index + " play=" + Convert.ToByte(_playOn));
                    RaisePropertyChanged("PlayOn");
                }
            }
        }

        private bool _playEnabled = true;
        /// <summary>
        /// Enables or disables the play button for the Slice
        /// </summary>
        public bool PlayEnabled
        {
            get { return _playEnabled; }            
        }

        // JJFlex patch: preserve the radio's per-slice recorder duration from status.
        // Keep the raw value so callers can validate the format and units on a bench radio.
        private string _recordTimeRaw;
        public string RecordTimeRaw => _recordTimeRaw;

        private int _maxInternalPaPowerWatts = 100; // Default to 100W, unless otherwise specified by platform.
        public int MaxInternalPaPowerWatts
        {
            get => _maxInternalPaPowerWatts;
            set
            {
                if (value == _maxInternalPaPowerWatts) return;
                _maxInternalPaPowerWatts = value;
                RaisePropertyChanged(nameof(MaxInternalPaPowerWatts));
            }
        }

        #region FM Properties

        private string FMToneModeToString(FMToneMode mode)
        {
            string ret_val = "";
            switch (mode)
            {
                case FMToneMode.Off: ret_val = "off"; break;
                case FMToneMode.CTCSS_TX: ret_val = "ctcss_tx"; break;
            }
            return ret_val;
        }

        private FMToneMode StringToFMToneMode(string s)
        {
            FMToneMode ret_val = FMToneMode.Off;
            switch (s.ToLower())
            {
                case "off": ret_val = FMToneMode.Off; break;
                case "ctcss_tx": ret_val = FMToneMode.CTCSS_TX; break;
            }
            return ret_val;
        }

        private string FMTXOffsetDirectionToString(FMTXOffsetDirection dir)
        {
            string ret_val = "";
            switch (dir)
            {
                case FMTXOffsetDirection.Down: ret_val = "down"; break;
                case FMTXOffsetDirection.Simplex: ret_val = "simplex"; break;
                case FMTXOffsetDirection.Up: ret_val = "up"; break;
            }
            return ret_val;
        }

        private bool TryParseFMTXOffsetDirection(string s, out FMTXOffsetDirection dir)
        {
            bool ret_val = true;
            dir = FMTXOffsetDirection.Simplex; // default the output param
            switch (s.ToLower())
            {
                case "down": dir = FMTXOffsetDirection.Down; break;
                case "simplex": dir = FMTXOffsetDirection.Simplex; break;
                case "up": dir = FMTXOffsetDirection.Up; break;
                default: ret_val = false; break;
            }
            return ret_val;
        }

        private FMToneMode _toneMode;
        public FMToneMode ToneMode
        {
            get { return _toneMode; }
            set
            {
                if (_toneMode != value)
                {
                    _toneMode = value;
                    _radio.SendCommand("slice set " + _index + " fm_tone_mode=" + FMToneModeToString(_toneMode));
                    RaisePropertyChanged("ToneMode");
                }
            }
        }

        private string _fmToneValue;
        /// <summary>
        /// Used to set the value of the FM Tone. In most cases this is the repeater tone.S
        /// </summary>
        public string FMToneValue
        {
            get { return _fmToneValue; }
            set
            {
                if (_fmToneValue != value)
                {
                    _fmToneValue = value;
                    _radio.SendCommand("slice set " + _index + " fm_tone_value=" + _fmToneValue);
                    RaisePropertyChanged("FMToneValue");
                }
            }
        }

        private int _fmDeviation;
        /// <summary>
        /// Controls the FM deviation for a given slice. If the slice is also the transmitter it updates the transmit FM deviation as well.
        /// </summary>
        public int FMDeviation
        {
            get { return _fmDeviation; }
            set
            {
                if (_fmDeviation != value)
                {
                    _fmDeviation = value;
                    _radio.SendCommand("slice set " + _index + " fm_deviation=" + _fmDeviation);
                    RaisePropertyChanged("FMDeviation");
                }
            }
        }

        private bool _dfmPreDeEmphasis;
        /// <summary>
        /// Gets or sets whether de-emphasis is enabled on RX and if the slice is the transmitter then it also controls pre-emphasis.
        /// </summary>
        public bool DFMPreDeEmphasis
        {
            get { return _dfmPreDeEmphasis; }
            set
            {
                if (_dfmPreDeEmphasis != value)
                {
                    _dfmPreDeEmphasis = value;
                    _radio.SendCommand("slice set " + _index + " dfm_pre_de_emphasis=" + Convert.ToByte(_dfmPreDeEmphasis));
                    RaisePropertyChanged("DFMPreDeEmphasis");
                }
            }
        }

        private bool _squelchOn;
        /// <summary>
        /// Gets or sets whether the squelch algorithm is on for a given slice. 
        /// </summary>
        public bool SquelchOn
        {
            get { return _squelchOn; }
            set
            {
                if (_squelchOn != value)
                {
                    _squelchOn = value;
                    _radio.SendCommand("slice set " + _index + " squelch=" + Convert.ToByte(_squelchOn));
                    RaisePropertyChanged("SquelchOn");
                }
            }
        }

        private int _squelchLevel;
        /// <summary>
        /// Gets or sets the squelch level for modes with squelch. 0 - 100 is valid.
        /// </summary>
        public int SquelchLevel
        {
            get { return _squelchLevel; }
            set
            {
                int new_val = value;
                // check the limits
                if (new_val < 0) new_val = 0;
                if (new_val > 100) new_val = 100;

                if (_squelchLevel != new_val)
                {
                    _squelchLevel = new_val;
                    _radio.SendCommand("slice set " + _index + " squelch_level=" + _squelchLevel);
                    RaisePropertyChanged("SquelchLevel");
                }
                else if (new_val != value)
                {
                    RaisePropertyChanged("SquelchLevel");
                }
            }
        }

        // an offset applied to the transmitter frequency
        private double _txOffsetFreq;
        /// <summary>
        /// Gets or sets the offset frequency of the transmitter. 
        /// </summary>
        public double TXOffsetFreq
        {
            get { return _txOffsetFreq; }
            set
            {
                if (_txOffsetFreq != value)
                {
                    _txOffsetFreq = value;
                    _radio.SendCommand("slice set " + _index + " tx_offset_freq=" + StringHelper.DoubleToString(_txOffsetFreq, "f6"));
                    RaisePropertyChanged("TXOffsetFreq");
                }
            }
        }

        // the absolute value separation of the RX from the TX in FM mode --
        // just stored in the radio and acted upon in the client by setting the TXOffsetFreq
        private double _fmRepeaterOffsetFreq;
        /// <summary>
        /// Gets or sets the OffsetFrequency used for transmitting a wide split in FM.
        /// </summary>
        public double FMRepeaterOffsetFreq
        {
            get { return _fmRepeaterOffsetFreq; }
            set
            {
                if (_fmRepeaterOffsetFreq != value)
                {
                    _fmRepeaterOffsetFreq = value;
                    _radio.SendCommand("slice set " + _index + " fm_repeater_offset_freq=" + StringHelper.DoubleToString(_fmRepeaterOffsetFreq, "f6"));
                    RaisePropertyChanged("FMRepeaterOffsetFreq");
                }
            }
        }

        private FMTXOffsetDirection _repeaterOffsetDirection = FMTXOffsetDirection.Simplex;
        /// <summary>
        /// Gets or sets the direction that the TX Offset will be applied in.
        /// </summary>
        public FMTXOffsetDirection RepeaterOffsetDirection
        {
            get { return _repeaterOffsetDirection; }
            set
            {
                if (_repeaterOffsetDirection != value)
                {
                    _repeaterOffsetDirection = value;
                    _radio.SendCommand("slice set " + _index + " repeater_offset_dir=" + FMTXOffsetDirectionToString(_repeaterOffsetDirection));
                    RaisePropertyChanged("RepeaterOffsetDirection");
                }
            }
        }

        private bool _fmTX1750 = false;
        /// <summary>
        /// Gets or sets whether the FM 1750 Hz PL tone is enabled (EU only)
        /// </summary>
        public bool FMTX1750
        {
            get { return _fmTX1750; }
            set
            {
                if (_fmTX1750 == value)
                    return;

                _fmTX1750 = value;
                _radio.SendCommand("slice set " + _index + " fm_tone_burst=" + Convert.ToByte(_fmTX1750));
                RaisePropertyChanged("FMTX1750");
            }
        }

        #endregion

        [Obsolete] // use Close
        public void Remove()
        {
            Close();
        }

        bool _closing = false;
        public void Close()
        {
            // if we have already called close, don't do this stuff again
            if (_closing) return;

            // set the closing flag
            _closing = true;

            _radio.SendCommand("slice remove " + _index);
            _radio.RemoveSlice(this);
        }

        #region Meter Routines

        internal void AddMeter(Meter m)
        {
            lock (_meters)
            {
                if (_meters.Contains(m)) return;

                _meters.Add(m);

                if (m.Name == "LEVEL")
                {
                    m.DataReady += new Meter.DataReadyEventHandler(meterLEVEL_DataReady);
                }
            }

            OnMeterAdded(m);
        }

        private void meterLEVEL_DataReady(Meter meter, float data)
        {
            OnSMeterDataReady(data);
        }

        internal void RemoveMeter(Meter m)
        {
            lock (_meters)
            {
                if (!_meters.Remove(m)) return;

                if (m.Name == "LEVEL")
                    m.DataReady -= meterLEVEL_DataReady;
            }

            OnMeterRemoved(m);
        }

        public delegate void MeterAddedEventHandler(Slice slc, Meter m);
        public event MeterAddedEventHandler MeterAdded;
        private void OnMeterAdded(Meter m)
        {
            if (MeterAdded != null)
                MeterAdded(this, m);
        }

        public delegate void MeterRemovedEventHandler(Slice slc, Meter m);
        public event MeterRemovedEventHandler MeterRemoved;
        private void OnMeterRemoved(Meter m)
        {
            if (MeterRemoved != null)
                MeterRemoved(this, m);
        }

        public Meter FindMeterByIndex(int index)
        {
            lock (_meters)
            {
                foreach (Meter m in _meters)
                {
                    if (m.Index == index)
                        return m;
                }
            }

            return null;
        }

        /// <summary>
        /// Gets one of this Slice's Meters by its name.  When more than one Meter
        /// carries that name, the most recently created one is returned.
        /// </summary>
        /// <param name="s">The meter name</param>
        /// <returns>The found Meter object, or null when no Meter carries that name</returns>
        public Meter FindMeterByName(string s)
        {
            lock (_meters)
                return Meter.FindNewestByName(_meters, s);
        }

        #endregion

        bool _fullStatusReceived = false;

        // JJFlex patch (MIGRATION.md item 35, repair round seventeen): what the
        // app's admission at the bytes reads of this slice's life and status,
        // lock-free. A status is applied key by key, raising notifications as it
        // goes, so a reader in the middle of one (a subscriber, or a sender on
        // another thread) can see the new designation with the old frequency, or
        // a brand-new slice's defaults (receive, 0 MHz) before its first status:
        // a partly applied status counts as unknown, never as a receive slice.
        //  - _statusSequence is odd while any StatusUpdate runs (a seqlock: a
        //    reader takes it before and after reading, and trusts only an even,
        //    equal pair); _statusDepth counts the StatusUpdates running, so a
        //    status applied from inside another (a subscriber's) or on another
        //    thread keeps it odd until the last one finishes;
        //  - _firstStatusPending is set by Radio.ParseStatus for a slice it is
        //    creating, before the slice enters the list, and cleared once its
        //    first status has been applied (a waveform_status line, which the
        //    vendor applies to no field, does not count);
        //  - _lifeEnded is set by Radio.RemoveSlice and RemoveAllSlices before the
        //    slice leaves the list, so no observer of the list without it, and no
        //    SliceRemoved subscriber, sees it alive.
        private int _statusSequence;
        private int _statusDepth;
        private volatile bool _firstStatusPending;
        private volatile bool _lifeEnded;
        /// <summary>JJFlex patch (MIGRATION.md item 35): odd while a status is being applied; changes with every status.</summary>
        public int StatusSequence => System.Threading.Volatile.Read(ref _statusSequence);
        /// <summary>JJFlex patch (MIGRATION.md item 35): true while any status is being applied to this slice.</summary>
        public bool StatusBeingApplied => System.Threading.Volatile.Read(ref _statusDepth) != 0;
        /// <summary>JJFlex patch (MIGRATION.md item 35): true from FlexLib's creation of this slice until its first status has been applied.</summary>
        public bool FirstStatusPending => _firstStatusPending;
        /// <summary>JJFlex patch (MIGRATION.md item 35): true once FlexLib has begun removing this slice from its list. Never cleared.</summary>
        public bool LifeEnded => _lifeEnded;
        internal void AwaitFirstStatus() => _firstStatusPending = true;   // JJFlex patch (MIGRATION.md item 35)
        internal void EndLife() => _lifeEnded = true;                     // JJFlex patch (MIGRATION.md item 35)

        // JJFlex patch (MIGRATION.md item 35, repair round eighteen): which of
        // the safety fields the radio has positively reported in THIS object's
        // life. A field holds FlexLib's default (receive, 0 MHz, no antenna,
        // owner 0) until the radio reports its key, and the radio's first line
        // for a slice is often partial (the 8600's first slice 0 line carried
        // mode, filter and AGC only; the full line came 19 ms later), so neither
        // "a first status was applied" nor "the parse returned" says a field is
        // known. A bit is set only from the keys parsed out of a line FlexLib's
        // parser delivered (StatusUpdateFromRadio) and fully applied; a line a
        // subscriber interrupted clears the bits of every field it carried,
        // whatever its source, because the object may hold any mix of its old
        // and new values for them. Optimistic setters (TXAnt, IsTransmitSlice,
        // Freq's after-write cache), AcceptTuneReply and a status applied by a
        // caller outside the parser (StatusUpdate) never set a bit. Changed only
        // inside the sequence's odd span, so a settled reading sees the bits
        // and the fields of one status. A new object starts with none.
        private int _reported;
        /// <summary>JJFlex patch (MIGRATION.md item 35): the safety fields the radio has positively reported in this object's life.</summary>
        public SliceReported Reported => (SliceReported)System.Threading.Volatile.Read(ref _reported);

        /// <summary>
        /// JJFlex patch (MIGRATION.md item 35): the safety fields a status line
        /// carries, read exactly as <see cref="StatusUpdateCore"/> reads them (the
        /// same split, the same key match, the same validity tests, and nothing
        /// after a <c>waveform_status</c> word, where the vendor stops).
        /// </summary>
        internal static SliceReported ReportedBy(string s)
        {
            var carried = SliceReported.None;
            if (string.IsNullOrEmpty(s)) return carried;
            foreach (string kv in s.Split(' '))
            {
                if (kv.StartsWith("waveform_status")) break;
                string[] tokens = kv.Split('=');
                if (tokens.Length != 2) continue;
                string value = tokens[1];
                switch (tokens[0].ToLower())
                {
                    case "tx":
                        if (uint.TryParse(value, out uint tx) && tx <= 1) carried |= SliceReported.Designation;
                        break;
                    case "rf_frequency":
                        if (StringHelper.TryParseDouble(value, out _)) carried |= SliceReported.Frequency;
                        break;
                    case "txant":
                        carried |= SliceReported.TransmitAntenna;
                        break;
                    case "client_handle":
                        if (StringHelper.TryParseInteger(value, out uint _)) carried |= SliceReported.Owner;
                        break;
                }
            }
            return carried;
        }

        /// <summary>JJFlex patch (MIGRATION.md item 35): a status line FlexLib's parser received from the radio (Radio.ParseStatus).</summary>
        internal void StatusUpdateFromRadio(string s) => ApplyStatus(s, fromRadio: true);

        public void StatusUpdate(string s) => ApplyStatus(s, fromRadio: false);   // JJFlex patch (MIGRATION.md item 35)

        private void ApplyStatus(string s, bool fromRadio)
        {
            // JJFlex patch (MIGRATION.md item 35, repair rounds seventeen and
            // eighteen): the status is applied inside the sequence's odd span;
            // the readiness check runs after it, as it always ran last. The
            // positive evidence changes inside the span too: the fields the line
            // carries become known only once the whole line has been applied
            // (and only for a line from the radio), and become unknown if it was
            // interrupted part-way.
            var carried = ReportedBy(s);
            if (System.Threading.Interlocked.Increment(ref _statusDepth) == 1)
                System.Threading.Interlocked.Increment(ref _statusSequence);
            bool checkReady = false, applied = false;
            try { checkReady = StatusUpdateCore(s); applied = true; }
            finally
            {
                if (carried != SliceReported.None)
                {
                    if (!applied) System.Threading.Interlocked.And(ref _reported, ~(int)carried);
                    else if (fromRadio) System.Threading.Interlocked.Or(ref _reported, (int)carried);
                }
                if (checkReady) _firstStatusPending = false;
                if (System.Threading.Interlocked.Decrement(ref _statusDepth) == 0)
                    System.Threading.Interlocked.Increment(ref _statusSequence);
            }
            if (checkReady && _fullStatusReceived && !_ready)
                CheckReady();
        }

        // JJFlex patch (MIGRATION.md item 35): the vendor's StatusUpdate body. False
        // where the vendor returned before its readiness check (waveform_status).
        private bool StatusUpdateCore(string s)
        {
            string[] words = s.Split(' ');

            foreach (string kv in words)
            {
                if (kv.StartsWith("waveform_status"))
                {
                    // figure out the whole command string (may include spaces)
                    string status = s.Substring(s.IndexOf(kv)+"waveform_status ".Length);
                    OnWaveformStatusReceived(status);

                    // ensure that we don't process pieces of the command as other status key/value pairs
                    return false;
                }
                else
                {
                    string[] tokens = kv.Split('=');
                    if (tokens.Length != 2)
                    {
                        if (!string.IsNullOrEmpty(kv)) Debug.WriteLine($"Slice::StatusUpdate: Invalid key/value pair ({kv})");
                        continue;
                    }

                    string key = tokens[0];
                    string value = tokens[1];

                    switch (key.ToLower())
                    {
                        case "active":
                            {
                                uint temp;
                                bool b = uint.TryParse(value, out temp);
                                if (!b || temp > 1)
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }

                                _UpdateActive(Convert.ToBoolean(temp), update_radio:false);
                            }
                            break;

                        case "agc_mode":
                            {
                                AGCMode mode = StringToAGCMode(value);
                                if (mode == AGCMode.None)
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid AGCMode (" + kv + ")");
                                    continue;
                                }

                                if (_agc_mode == mode)
                                    continue;

                                _agc_mode = mode;
                                RaisePropertyChanged("AGCMode");
                            }
                            break;

                        case "agc_off_level":
                            {
                                uint temp;
                                bool b = uint.TryParse(value, out temp);
                                if (!b || temp > 100)
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }

                                if (_agc_off_level == (int)temp)
                                    continue;

                                _agc_off_level = (int)temp;
                                RaisePropertyChanged("AGCOffLevel");
                            }
                            break;

                        case "agc_threshold":
                            {
                                if (!uint.TryParse(value, out uint temp) || temp > 100)
                                {
                                    Debug.WriteLine($"Slice::StatusUpdate: Invalid value ({kv})");
                                    continue;
                                }

                                if (_agc_threshold == temp)
                                    continue;

                                _agc_threshold = temp;
                                RaisePropertyChanged(nameof(AGCThreshold));
                            }
                            break;

                        case "agc_threshold_mode":
                            {
                                if (!TryParseAGCThresholdMode(value, out AGCThresholdMode mode))
                                {
                                    Debug.WriteLine($"Slice::StatusUpdate: Invalid value ({kv})");
                                    continue;
                                }

                                if (_agc_threshold_mode == mode)
                                    continue;

                                _agc_threshold_mode = mode;
                                RaisePropertyChanged(nameof(AGCThresholdMode));
                            }
                            break;

                        case "anf":
                            {
                                uint temp;
                                bool b = uint.TryParse(value, out temp);
                                if (!b || temp > 1)
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }

                                if (_anf_on == Convert.ToBoolean(temp))
                                    continue;

                                _anf_on = Convert.ToBoolean(temp);
                                RaisePropertyChanged("ANFOn");
                            }
                            break;

                        case "anf_level":
                            {
                                uint temp;
                                bool b = uint.TryParse(value, out temp);
                                if (!b || temp > 100)
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }

                                if (_anf_level == (int)temp)
                                    continue;

                                _anf_level = (int)temp;
                                RaisePropertyChanged("ANFLevel");
                            }
                            break;

                        case "anf_adapt_mode":
                            {
                                if (value != "auto" && value != "fast" && value != "slow")
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }
                                if (_anfAdaptMode == value) continue;
                                _anfAdaptMode = value;
                                RaisePropertyChanged(nameof(AnfAdaptMode));
                            }
                            break;

                        case "anf_delay":
                            {
                                if (!int.TryParse(value, out int temp))
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }
                                if (_anfDelay == temp) continue;
                                _anfDelay = temp;
                                RaisePropertyChanged(nameof(AnfDelay));
                            }
                            break;

                        case "anf_isdft_mode":
                            {
                                if (value != "one" && value != "half" && value != "zero")
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }
                                if (_anfIsdft == value) continue;
                                _anfIsdft = value;
                                RaisePropertyChanged(nameof(AnfIsdft));
                            }
                            break;

                        case "anf_wlen":
                            {
                                if (!int.TryParse(value, out int temp))
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }
                                if (_anfWlen == temp) continue;
                                _anfWlen = temp;
                                RaisePropertyChanged(nameof(AnfWlen));
                            }
                            break;

                        case "anfl":
                            {
                                if (!uint.TryParse(value, out uint temp) || temp > 1)
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }

                                if (_anfl_on == Convert.ToBoolean(temp))
                                    continue;

                                _anfl_on = Convert.ToBoolean(temp);
                                RaisePropertyChanged(nameof(ANFLOn));
                            }
                            break;

                        case "anfl_level":
                            {
                                if (!int.TryParse(value, out int temp))
                                {
                                    Debug.WriteLine($"Slice::StatusUpdate: Invalid value ({kv})");
                                    continue;
                                }
                                if (_anfl_level == temp) continue;
                                _anfl_level = temp;
                                RaisePropertyChanged(nameof(ANFL_Level));
                            }
                            break;

                        case "anfl_delay":
                            {
                                if (!int.TryParse(value, out int temp))
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }
                                if (_anflDelay == temp) continue;
                                _anflDelay = temp;
                                RaisePropertyChanged(nameof(AnflDelay));
                            }
                            break;

                        case "anfl_leakage_level":
                            {
                                if (!uint.TryParse(value, out uint temp))
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }
                                if (_anflLeakageLevel == temp) continue;
                                _anflLeakageLevel = temp;
                                RaisePropertyChanged(nameof(AnflLeakageLevel));
                            }
                            break;

                        case "anfl_filter_size":
                            {
                                if (!int.TryParse(value, out int temp))
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }
                                if (_anflTaps == temp) continue;
                                _anflTaps = temp;
                                RaisePropertyChanged(nameof(AnflTaps));
                            }
                            break;

                        case "anft":
                            {
                                if (!uint.TryParse(value, out uint temp) || temp > 1)
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }

                                if (_anft_on == Convert.ToBoolean(temp))
                                    continue;

                                _anft_on = Convert.ToBoolean(temp);
                                RaisePropertyChanged(nameof(ANFTOn));
                            }
                            break;

                        case "anft_min_db":
                            {
                                if (!int.TryParse(value, out int temp))
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }
                                if (_anftMinDb == temp) continue;
                                _anftMinDb = temp;
                                RaisePropertyChanged(nameof(AnftMinDb));
                            }
                            break;

                        case "anft_tone_db_diff":
                            {
                                if (!int.TryParse(value, out int temp))
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }
                                if (_anftToneDbDiff == temp) continue;
                                _anftToneDbDiff = temp;
                                RaisePropertyChanged(nameof(AnftToneDbDiff));
                            }
                            break;

                        case "ant_list":
                            {
                                if (_rx_ant_list != null && _rx_ant_list.SequenceEqual(value.Split(',')))
                                    continue;

                                _rx_ant_list = value.Split(',');
                                RaisePropertyChanged("RXAntList");
                            }
                            break;

                        case "tx_ant_list":
                            {
                                if (_tx_ant_list != null && _tx_ant_list.SequenceEqual(value.Split(',')))
                                    continue;

                                _tx_ant_list = value.Split(',');
                                RaisePropertyChanged("TXAntList");
                            }
                            break;
                        case "apf":
                            {
                                uint temp;
                                bool b = uint.TryParse(value, out temp);
                                if (!b || temp > 1)
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }

                                if (_apf_on == Convert.ToBoolean(temp))
                                    continue;

                                _apf_on = Convert.ToBoolean(temp);
                                RaisePropertyChanged("APFOn");
                            }
                            break;

                        case "apf_level":
                            {
                                uint temp;
                                bool b = uint.TryParse(value, out temp);
                                if (!b || temp > 100)
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }

                                if (_apf_level == (int)temp)
                                    continue;

                                _apf_level = (int)temp;
                                RaisePropertyChanged("APFLevel");
                            }
                            break;

                        case "audio_level":
                            {
                                uint temp;
                                bool b = uint.TryParse(value, out temp);
                                if (!b || temp > 100)
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }

                                if (_audioGain == (int)temp)
                                    continue;

                                _audioGain = (int)temp;
                                RaisePropertyChanged("AudioGain");
                            }
                            break;

                        case "audio_mute":
                            {
                                uint temp;
                                bool b = uint.TryParse(value, out temp);
                                if (!b || temp > 1)
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }

                                if (_mute == Convert.ToBoolean(temp))
                                    continue;

                                _mute = Convert.ToBoolean(temp);
                                RaisePropertyChanged("Mute");
                            }
                            break;

                        case "audio_pan":
                            {
                                uint temp;
                                bool b = uint.TryParse(value, out temp);
                                if (!b || temp > 100)
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }

                                if (_audioPan == (int)temp)
                                    continue;

                                _audioPan = (int)temp;
                                RaisePropertyChanged("AudioPan");
                            }
                            break;

                        case "client_handle":
                            {
                                uint temp;
                                bool b = StringHelper.TryParseInteger(value, out temp);

                                if (!b) continue;

                                if (_clientHandle != temp)
                                {
                                    _clientHandle = temp;
                                    RaisePropertyChanged("ClientHandle");

                                    _radio.UpdateGuiClientListTXSlices();
                                }
                            }
                            break;

                        case "dax":
                            {
                                uint temp;
                                bool b = uint.TryParse(value, out temp);

                                if (!b)
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }

                                if (_daxChannel != (int)temp)
                                {
                                    _daxChannel = (int)temp;
                                    RaisePropertyChanged("DAXChannel");
                                }
                            }
                            break;

                        case "dfm_pre_de_emphasis":
                            {
                                byte temp;
                                bool b = byte.TryParse(value, out temp);

                                if (!b)
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }

                                if (_dfmPreDeEmphasis == Convert.ToBoolean(temp))
                                    continue;

                                _dfmPreDeEmphasis = Convert.ToBoolean(temp);
                                RaisePropertyChanged("DFMPreDeEmphasis");
                            }
                            break;

                        case "diversity":
                            {
                                byte temp;
                                bool b = byte.TryParse(value, out temp);

                                if (!b)
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }

                                if (_diversity_on == Convert.ToBoolean(temp))
                                    continue;

                                _diversity_on = Convert.ToBoolean(temp);
                                RaisePropertyChanged("DiversityOn");
                            }
                            break;

                        case "diversity_child":
                            {
                                byte temp;
                                bool b = byte.TryParse(value, out temp);

                                if (!b)
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }

                                if (_diversity_child == Convert.ToBoolean(temp))
                                    continue;

                                _diversity_child = Convert.ToBoolean(temp);

                                if (!DiversityChild && DiversitySlicePartner is not null) DiversitySlicePartner.ESCEnabled = _escEnabled;
                                RaisePropertyChanged(nameof(DiversityChild));
                            }
                            break;

                        case "diversity_index":
                            {
                                int temp;
                                bool b = int.TryParse(value, out temp);
                                if (!b)
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }

                                DiversityIndex = temp;
                            }
                            break;

                        case "esc":
                            {
                                bool? temp = value?.ToLowerInvariant() switch
                                {
                                    "1" => true,
                                    "on" => true,
                                    "0" => false,
                                    "off" => false,
                                    _ => null
                                };
                                if (temp is null)
                                {
                                    Debug.WriteLine($"Slice::StatusUpdate: Invalid value ({kv})");
                                }
                                _escEnabled = temp ?? false;
                                RaisePropertyChanged(nameof(ESCEnabled));
                                break;
                            }

                        case "esc_gain":
                            {
                                if (!double.TryParse(value, out double temp))
                                {
                                    Debug.WriteLine($"Slice::StatusUpdate: Invalid value ({kv})");
                                    continue;
                                }
                                if (!_escGain.HasValue || _escGain.Value != temp)
                                {
                                    _escGain = temp;
                                    RaisePropertyChanged(nameof(ESCGain));
                                }
                                break;
                            }

                        case "esc_phase_shift":
                            {
                                if (!double.TryParse(value, out double temp))
                                {
                                    Debug.WriteLine($"Slice::StatusUpdate: Invalid value ({kv})");
                                    continue;
                                }
                                if (!_escPhaseShift.HasValue || _escPhaseShift.Value != temp)
                                {
                                    _escPhaseShift = temp;
                                    RaisePropertyChanged(nameof(ESCPhaseShift));
                                }
                                break;
                            }

                        case "filter_lo":
                            {
                                int temp; // in Hz
                                bool b = int.TryParse(value, out temp);
                                if (!b)
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }

                                if (_filterLow == temp)
                                    continue;

                                _filterLow = temp;
                                RaisePropertyChanged("FilterLow");
                            }
                            break;

                        case "filter_hi":
                            {
                                int temp;
                                bool b = int.TryParse(value, out temp);
                                if (!b)
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }

                                if (_filterHigh == temp)
                                    continue;

                                _filterHigh = temp;
                                RaisePropertyChanged("FilterHigh");
                            }
                            break;

                        case "digl_offset":
                            {
                                int temp;
                                bool b = int.TryParse(value, out temp);
                                if (!b)
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value(" + kv + ")");
                                    continue;
                                }

                                if (_diglOffset == temp)
                                    continue;

                                _diglOffset = temp;
                                RaisePropertyChanged("DIGLOffset");
                            }
                            break;

                        case "digu_offset":
                            {
                                int temp;
                                bool b = int.TryParse(value, out temp);
                                if (!b)
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value(" + kv + ")");
                                    continue;
                                }

                                if (_diguOffset == temp)
                                    continue;

                                _diguOffset = temp;
                                RaisePropertyChanged("DIGUOffset");
                            }
                            break;    

                        case "fm_repeater_offset_freq":
                            {
                                double temp;
                                bool b = StringHelper.TryParseDouble(value, out temp);
                                if (!b)
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid frequency (" + kv + ")");
                                    continue;
                                }

                                if (_fmRepeaterOffsetFreq == temp)
                                    continue;

                                _fmRepeaterOffsetFreq = temp;
                                RaisePropertyChanged("FMRepeaterOffsetFreq");
                            }
                            break;

                        case "fm_tone_burst":
                            {
                                uint temp;
                                bool b = uint.TryParse(value, out temp);
                                if (!b || temp > 1)
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }

                                if (_fmTX1750 == Convert.ToBoolean(temp))
                                    continue;

                                _fmTX1750 = Convert.ToBoolean(temp);
                                RaisePropertyChanged("FMTX1750");
                            }
                            break;

                        case "fm_tone_mode":
                            {
                                FMToneMode mode = StringToFMToneMode(value);
                                //if (mode == FMToneMode.None)
                                //{
                                //    Debug.WriteLine("Slice::StatusUpdate: Invalid FMToneMode (" + kv + ")");
                                //    continue;
                                //}

                                if (_toneMode == mode)
                                    continue;

                                _toneMode = mode;
                                RaisePropertyChanged("ToneMode");
                            }
                            break;

                        case "fm_tone_value":
                            {
                                // TODO: this should just handle the string -- hacking double handling to prevent trailing zeros until this is addressed in the firmware
                                double temp;
                                bool b = StringHelper.TryParseDouble(value, out temp);

                                if (!b)
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }

                                if (_fmToneValue == temp.ToString("f1"))
                                    continue;

                                _fmToneValue = temp.ToString("f1");
                                RaisePropertyChanged("FMToneValue");
                            }
                            break;

                        case "fm_deviation":
                            {
                                int temp;
                                bool b = int.TryParse(value, out temp);
                                if (!b)
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }

                                if (_fmDeviation == temp)
                                    continue;

                                _fmDeviation = temp;
                                RaisePropertyChanged("FMDeviation");
                            }
                            break;

                        case "in_use":
                            {
                                byte temp;
                                bool b = byte.TryParse(value, out temp);

                                if (!b)
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }

                                bool slice_in_use = Convert.ToBoolean(temp);
                                if (slice_in_use)
                                    _fullStatusReceived = true;
                            }
                            break;

                        case "index_letter":
                            {
                                _letter = value;
                                RaisePropertyChanged("Letter");
                            }
                            break;

                        case "lock":
                            {
                                byte temp;
                                bool b = byte.TryParse(value, out temp);

                                if (!b)
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }

                                if (_lock == Convert.ToBoolean(temp))
                                    continue;

                                _lock = Convert.ToBoolean(temp);
                                RaisePropertyChanged("Lock");
                            }
                            break;

                        case "loopa":
                            {
                                byte temp;
                                bool b = byte.TryParse(value, out temp);
                                if (!b || temp > 1)
                                {
                                    Debug.WriteLine("Slice::StatusUpdate -- loopa: Invalid value (" + kv + ")");
                                    continue;
                                }

                                if (_loopA == Convert.ToBoolean(temp))
                                    continue;

                                _loopA = Convert.ToBoolean(temp);
                                RaisePropertyChanged("LoopA");
                            }
                            break;

                        case "loopb":
                            {
                                byte temp;
                                bool b = byte.TryParse(value, out temp);
                                if (!b || temp > 1)
                                {
                                    Debug.WriteLine("Slice::StatusUpdate -- loopb: Invalid value (" + kv + ")");
                                    continue;
                                }

                                if (_loopB == Convert.ToBoolean(temp))
                                    continue;

                                _loopB = Convert.ToBoolean(temp);
                                RaisePropertyChanged("LoopB");
                            }
                            break;

                        case "mode":
                            {
                                if (_demodMode == value)
                                    continue;

                                _demodMode = value;
                                RaisePropertyChanged("DemodMode");
                            }
                            break;

                        case "chain_mode":
                            {
                                if (_chainMode == value)
                                    continue;

                                _chainMode = value;
                                RaisePropertyChanged("ChainMode");
                            }
                            break;

                        case "mode_list":
                            {
                                // Uncommenting this causes the slice mode list to become blank.
                                //if (_mode_list != null && _mode_list.SequenceEqual(new List<string>(value.Split(','))))
                                //    continue;

                                _mode_list = new List<string>(value.Split(','));
                                RaisePropertyChanged("ModeList");
                            }
                            break;

                        case "nb":
                            {
                                uint temp;
                                bool b = uint.TryParse(value, out temp);
                                if (!b || temp > 1)
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }

                                if (_nb_on == Convert.ToBoolean(temp))
                                    continue;

                                _nb_on = Convert.ToBoolean(temp);
                                RaisePropertyChanged("NBOn");
                            }
                            break;

                        case "nb_level":
                            {
                                uint temp;
                                bool b = uint.TryParse(value, out temp);
                                if (!b || temp > 100)
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }

                                if (_nb_level == (int)temp)
                                    continue;

                                _nb_level = (int)temp;
                                RaisePropertyChanged("NBLevel");
                            }
                            break;

                        case "nr":
                            {
                                uint temp;
                                bool b = uint.TryParse(value, out temp);
                                if (!b || temp > 1)
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }

                                if (_nr_on == Convert.ToBoolean(temp))
                                    continue;

                                _nr_on = Convert.ToBoolean(temp);
                                RaisePropertyChanged("NROn");
                            }
                            break;

                        case "nr_level":
                            {
                                uint temp;
                                bool b = uint.TryParse(value, out temp);
                                if (!b || temp > 100)
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }

                                if (_nr_level == (int)temp)
                                    continue;

                                _nr_level = (int)temp;
                                RaisePropertyChanged("NRLevel");
                            }
                            break;

                        case "nr_adapt_mode":
                            {
                                if (value != "auto" && value != "fast" && value != "slow")
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }
                                if (_nrAdaptMode == value) continue;
                                _nrAdaptMode = value;
                                RaisePropertyChanged(nameof(NrAdaptMode));
                            }
                            break;

                        case "nr_delay":
                            {
                                if (!int.TryParse(value, out int temp))
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }
                                if (_nrDelay == temp) continue;
                                _nrDelay = temp;
                                RaisePropertyChanged(nameof(NrDelay));
                            }
                            break;

                        case "nr_isdft_mode":
                            {
                                if (value != "one" && value != "half" && value != "zero")
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }
                                if (_nrIsdft == value) continue;
                                _nrIsdft = value;
                                RaisePropertyChanged(nameof(NrIsdft));
                            }
                            break;

                        case "nr_wlen":
                            {
                                if (!int.TryParse(value, out int temp))
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }
                                if (_nrWlen == temp) continue;
                                _nrWlen = temp;
                                RaisePropertyChanged(nameof(NrWlen));
                            }
                            break;

                        case "nrl":
                            {
                                if (!uint.TryParse(value, out uint temp) || temp > 1)
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }

                                if (_nrl_on == Convert.ToBoolean(temp))
                                    continue;

                                _nrl_on = Convert.ToBoolean(temp);
                                RaisePropertyChanged(nameof(NRLOn));
                            }
                            break;

                        case "nrl_level":
                            {
                                if (!int.TryParse(value, out int temp))
                                {
                                    Debug.WriteLine($"Slice::StatusUpdate: Invalid value ({kv})");
                                    continue;
                                }
                                if (_nrl_level == temp) continue;
                                _nrl_level = temp;
                                RaisePropertyChanged(nameof(NRL_Level));
                            }
                            break;

                        case "nrl_delay":
                            {
                                if (!int.TryParse(value, out int temp))
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }
                                if (_nrlDelay == temp) continue;
                                _nrlDelay = temp;
                                RaisePropertyChanged(nameof(NrlDelay));
                            }
                            break;

                        case "nrl_leakage_level":
                            {
                                if (!uint.TryParse(value, out uint temp))
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }
                                if (_nrlLeakageLevel == temp) continue;
                                _nrlLeakageLevel = temp;
                                RaisePropertyChanged(nameof(NrlLeakageLevel));
                            }
                            break;

                        case "nrl_filter_size":
                            {
                                if (!int.TryParse(value, out int temp))
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }
                                if (_nrlTaps == temp) continue;
                                _nrlTaps = temp;
                                RaisePropertyChanged(nameof(NrlTaps));
                            }
                            break;

                        case "nrf":
                            {
                                if (!uint.TryParse(value, out uint temp) || temp > 1)
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }

                                if (_nrf_on == Convert.ToBoolean(temp))
                                    continue;

                                _nrf_on = Convert.ToBoolean(temp);
                                RaisePropertyChanged(nameof(NRFOn));
                            }
                            break;

                        case "nrf_wlen":
                            {
                                if (!int.TryParse(value, out int temp))
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }
                                if (_nrfWlen == temp) continue;
                                _nrfWlen = temp;
                                RaisePropertyChanged(nameof(NrfWlen));
                            }
                            break;

                        case "rnn":
                            {
                                if (!uint.TryParse(value, out uint temp) || temp > 1)
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }

                                if (_rnn_on == Convert.ToBoolean(temp))
                                    continue;

                                _rnn_on = Convert.ToBoolean(temp);
                                RaisePropertyChanged(nameof(RNNOn));
                            }
                            break;

                        case "nrs":
                            {
                                if (!uint.TryParse(value, out uint temp) || temp > 1)
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }

                                if (_nrs_on == Convert.ToBoolean(temp))
                                    continue;

                                _nrs_on = Convert.ToBoolean(temp);
                                RaisePropertyChanged(nameof(NRSOn));
                            }
                            break;

                        case "nrs_level":
                            { 
                                if (!int.TryParse(value, out int temp))
                                {
                                    Debug.WriteLine($"Slice::StatusUpdate: Invalid value ({kv})");
                                    continue;
                                }
                                if (_nrs_level == temp) continue;
                                _nrs_level = temp;
                                RaisePropertyChanged(nameof(NRSLevel));
                            }
                            break;
                        case "owner":
                            {
                                if (_owner == value)
                                    continue;

                                _owner = value;
                                RaisePropertyChanged("Owner");
                            }
                            break;

                        case "pan":
                            {
                                uint temp;
                                bool b = StringHelper.TryParseInteger(value, out temp);

                                if (!b)
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }

                                if (_panadapterStreamID != temp)
                                {
                                    _panadapterStreamID = temp;

                                    Panadapter pan = _radio.FindPanadapterByStreamID(_panadapterStreamID);
                                    if (pan != null)
                                    {
                                        this.Panadapter = pan;
                                        _radio.OnSlicePanReferenceChange(this);
                                    }
                                    RaisePropertyChanged("Panadapter");
                                }
                            }
                            break;

                        case "play":
                            {
                                uint temp;
                                if (value == "disabled")
                                {
                                    _playEnabled = false;
                                    RaisePropertyChanged("PlayEnabled");
                                }
                                else
                                {
                                    _playEnabled = true;
                                    RaisePropertyChanged("PlayEnabled");

                                    bool b = uint.TryParse(value, out temp);
                                    if (!b || temp > 1)
                                    {

                                        // check if the string is "disabled"
                                        Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                        continue;
                                    }

                                    if (_playOn == Convert.ToBoolean(temp))
                                        continue;

                                    _playOn = Convert.ToBoolean(temp);
                                    RaisePropertyChanged("PlayOn");
                                }
                            }
                            break;

                        case "qsk":
                            {
                                byte temp;
                                bool b = byte.TryParse(value, out temp);

                                if (!b)
                                {
                                    Debug.WriteLine("Radio::ParseTransmitStatus - qsk: Invalid value (" + kv + ")");
                                    continue;
                                }

                                if (_qsk == Convert.ToBoolean(temp))
                                    continue;

                                _qsk = Convert.ToBoolean(temp);
                                RaisePropertyChanged("QSK");
                            }
                            break;

                        case "record":
                            {
                                uint temp;
                                bool b = uint.TryParse(value, out temp);
                                if (!b || temp > 1)
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }

                                if (_record_on == Convert.ToBoolean(temp))
                                    continue;

                                _record_on = Convert.ToBoolean(temp);
                                RaisePropertyChanged("RecordOn");
                            }
                            break;

                        case "repeater_offset_dir":
                            {
                                FMTXOffsetDirection dir;
                                bool b = TryParseFMTXOffsetDirection(value, out dir);

                                if (!b)
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }

                                if (_repeaterOffsetDirection == dir)
                                    continue;

                                _repeaterOffsetDirection = dir;
                                RaisePropertyChanged("RepeaterOffsetDirection");
                            }
                            break;

                        case "rfgain":
                            {
                                int temp;
                                bool b = int.TryParse(value, out temp);
                                if (!b)
                                {
                                    Debug.WriteLine("Panadapter::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }

                                _rfGain = temp;
                                RaisePropertyChanged("RFGain");
                            }
                            break;

                        case "rf_frequency":
                            {
                                double temp;
                                bool b = StringHelper.TryParseDouble(value, out temp);
                                if (!b)
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid frequency (" + kv + ")");
                                    continue;
                                }

                                // JJFlex patch (MIGRATION.md item 35): the report and its count as one step.
                                bool equal;
                                lock (_freqSync)
                                {
                                    _freqReports++;
                                    equal = _freq == temp;
                                    if (!equal) _freq = temp;
                                }
                                if (equal)
                                {
                                    // JJFlex patch (MIGRATION.md item 23): an equal report still arrived.
                                    OnFrequencyReported(temp, false);
                                    continue;
                                }

                                // JJFlex patch (MIGRATION.md item 23): report every arrival, before the Freq notification, so a throwing Freq subscriber cannot hide it.
                                OnFrequencyReported(temp, true);
                                RaisePropertyChanged("Freq");
                            }
                            break;

                        case "rit_on":
                            {
                                byte temp;
                                bool b = byte.TryParse(value, out temp);

                                if (!b)
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }

                                if (_ritOn == Convert.ToBoolean(temp))
                                    continue;

                                _ritOn = Convert.ToBoolean(temp);
                                RaisePropertyChanged("RITOn");
                            }
                            break;

                        case "rit_freq":
                            {
                                int temp;
                                bool b = int.TryParse(value, out temp);

                                if (!b)
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }

                                if (_ritFreq == temp)
                                    continue;

                                _ritFreq = temp;
                                RaisePropertyChanged("RITFreq");
                            }
                            break;

                        case "rtty_mark":
                            {
                                int temp;
                                bool b = int.TryParse(value, out temp);
                                if (!b)
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value(" + kv + ")");
                                    continue;
                                }

                                if (_rttyMark == temp)
                                    continue;

                                _rttyMark = temp;
                                RaisePropertyChanged("RTTYMark");
                            }
                            break;

                        case "rtty_shift":
                            {
                                int temp;
                                bool b = int.TryParse(value, out temp);
                                if (!b)
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value(" + kv + ")");
                                    continue;
                                }

                                if (_rttyShift == temp)
                                    continue;

                                _rttyShift = temp;
                                RaisePropertyChanged("RTTYShift");
                            }
                            break;

                        case "rxant":
                            {
                                if (_rxant == value)
                                    continue;

                                _rxant = value;
                                RaisePropertyChanged("RXAnt");
                            }
                            break;

                        case "sample_rate":
                            {
                                if (!int.TryParse(value, out int temp) || temp <= 0)
                                {
                                    Debug.WriteLine($"Slice::StatusUpdate: Invalid value ({kv})");
                                    continue;
                                }

                                SampleRate = temp;
                            }
                            break;

                        case "squelch":
                            {
                                uint temp;
                                bool b = uint.TryParse(value, out temp);
                                if (!b || temp > 1)
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }

                                if (_squelchOn == Convert.ToBoolean(temp))
                                    continue;

                                _squelchOn = Convert.ToBoolean(temp);
                                RaisePropertyChanged("SquelchOn");
                            }
                            break;

                        case "squelch_level":
                            {
                                int temp;
                                bool b = int.TryParse(value, out temp);

                                if (!b)
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }

                                if (_squelchLevel == temp)
                                    continue;

                                _squelchLevel = temp;
                                RaisePropertyChanged("SquelchLevel");
                            }
                            break;

                        case "step":
                            {
                                uint temp;
                                bool b = uint.TryParse(value, out temp);

                                if (!b)
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }

                                if (_tuneStep == (int)temp)
                                    continue;

                                _tuneStep = (int)temp;
                                RaisePropertyChanged("TuneStep");
                            }
                            break;

                        case "step_list":
                            {
                                string[] vals = value.Split(',');
                                int[] list = new int[vals.Length];
                                bool bad_value = false;
                                for (int i = 0; i < vals.Length; i++)
                                {
                                    uint temp;
                                    bool b = uint.TryParse(vals[i], out temp);

                                    if (!b)
                                    {
                                        Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                        bad_value = true;
                                        break;
                                    }

                                    list[i] = (int)temp;
                                }

                                if (bad_value)
                                    continue;

                                if (_tuneStepList == null || !_tuneStepList.SequenceEqual(list))
                                {
                                    _tuneStepList = list;
                                    RaisePropertyChanged("TuneStepList");
                                }
                            }
                            break;

                        case "tx":
                            {
                                uint temp;
                                bool b = uint.TryParse(value, out temp);
                                if (!b || temp > 1)
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }

                                _UpdateIsTransmitSlice(Convert.ToBoolean(temp), update_radio: false);
                            }
                            break;

                        case "tx_offset_freq":
                            {
                                double temp;
                                bool b = StringHelper.TryParseDouble(value, out temp);
                                if (!b)
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid frequency (" + kv + ")");
                                    continue;
                                }

                                if (_txOffsetFreq == temp)
                                    continue;

                                _txOffsetFreq = temp;
                                RaisePropertyChanged("TXOffsetFreq");
                            }
                            break;

                        case "txant":
                            {
                                if (_txant == value)
                                    continue;

                                _UpdateTXAnt(value, update_radio:false);
                            }
                            break;

                        case "wide":
                            {
                                uint temp;
                                bool b = uint.TryParse(value, out temp);
                                if (!b || temp > 1)
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    break;
                                }

                                if (_wide == Convert.ToBoolean(temp))
                                    continue;

                                _wide = Convert.ToBoolean(temp);
                                RaisePropertyChanged("Wide");
                            }
                            break;

                        case "wnb":
                            {
                                uint temp;
                                bool b = uint.TryParse(value, out temp);
                                if (!b || temp > 1)
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }

                                if (_wnb_on == Convert.ToBoolean(temp))
                                    continue;

                                _wnb_on = Convert.ToBoolean(temp);
                                RaisePropertyChanged("WNBOn");
                            }
                            break;

                        case "wnb_level":
                            {
                                uint temp;
                                bool b = uint.TryParse(value, out temp);
                                if (!b || temp > 100)
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }

                                if (_wnb_level == (int)temp)
                                    continue;

                                _wnb_level = (int)temp;
                                RaisePropertyChanged("WNBLevel");
                            }
                            break;

                        case "xit_on":
                            {
                                byte temp;
                                bool b = byte.TryParse(value, out temp);

                                if (!b)
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }

                                if (_xitOn == Convert.ToBoolean(temp))
                                    continue;

                                _xitOn = Convert.ToBoolean(temp);
                                RaisePropertyChanged("XITOn");
                            }
                            break;

                        case "xit_freq":
                            {
                                int temp;
                                bool b = int.TryParse(value, out temp);

                                if (!b)
                                {
                                    Debug.WriteLine("Slice::StatusUpdate: Invalid value (" + kv + ")");
                                    continue;
                                }

                                if (_xitFreq == temp)
                                    continue;

                                _xitFreq = temp;
                                RaisePropertyChanged("XITFreq");
                            }
                            break;

                        case "dax_clients":
                            // JJFlex patch: discarded, as stock FlexLib does. This label sat directly
                            // above record_time's patched body and fell into it, so a DAX client count
                            // was stored as the recorder's record time. Keep this break (MIGRATION.md item 20).
                            break;
                        case "record_time":
                            // JJFlex patch: FlexLib previously discarded this radio-reported field.
                            if (!string.Equals(_recordTimeRaw, value, StringComparison.Ordinal))
                            {
                                _recordTimeRaw = value;
                                RaisePropertyChanged(nameof(RecordTimeRaw));
                            }
                            break;
                        case "diversity_parent":
                            // keep these from showing up in the debug output
                            break;


                        case "max_internal_pa_power":
                            {
                                if (!int.TryParse(value, out var temp))
                                {
                                    Trace.WriteLine($"Slice::StatusUpdate: invalid key-value ({kv})");
                                    continue;
                                }
                                MaxInternalPaPowerWatts = temp;
                                break;
                            }

                        default:
                            Debug.WriteLine("Slice::StatusUpdate: Key not parsed (" + kv + ")");
                            break;
                    }
                }
            }

            return true;   // JJFlex patch (MIGRATION.md item 35): the readiness check now runs in StatusUpdate, after the status
        }

        private bool _ready = false;

        public void CheckReady()
        {
            if (_ready) return;
                 
            if (_panadapter == null)
                _panadapter = _radio.FindPanadapterByStreamID(_panadapterStreamID);

            if ((!_ready && _panadapter != null && _panadapter.Ready) || 
                _panadapterStreamID == 0) // headless Slice
            {
                _ready = true;
                _radio.OnSliceAdded(this);
            }
        }

        public delegate void SMeterDataReadyEventHandler(float data);
        public event SMeterDataReadyEventHandler SMeterDataReady;
        private void OnSMeterDataReady(float data)
        {
            if (SMeterDataReady != null)
                SMeterDataReady(data);
        }

        public delegate void WaveformStatusReceivedEventHandler(Slice slc, string status);
        public event WaveformStatusReceivedEventHandler WaveformStatusReceived;
        private void OnWaveformStatusReceived(string status)
        {
            if (WaveformStatusReceived != null)
                WaveformStatusReceived(this, status);
        }

        public void SendWaveformCommand(string s)
        {
            // should there be some kind of guard here to prevent sending a waveform command if we aren't in a waveform mode?
            _radio.SendCommand("slice waveform_cmd " + _index + " " + s);
        }

        public override string ToString()
        {
            return _index + ": " + StringHelper.DoubleToString(_freq, "f6") + " " + _demodMode + " [" + _filterLow + "," + _filterHigh + "]";
        }

        private bool _escEnabled;
        public bool ESCEnabled
        {
            get => _escEnabled;
            set
            {
                // We stil want to raise this property changed even if it is the same
                // due to relying on this property from our child slice
                _escEnabled = value;

                // If this is the diversity parent, update the radio.
                if (!DiversityChild)
                {
                    _radio.SendCommand($"slice set {_index} esc={(_escEnabled ? "on" : "off")}");
                }
                RaisePropertyChanged(nameof(ESCEnabled));
            }
        }

        private const double DEFAULT_ESC_PHASE_SHIFT = 0.0;
        private double? _escPhaseShift;
        public double ESCPhaseShift
        {
            get => _escPhaseShift ?? DEFAULT_ESC_PHASE_SHIFT;
            set
            {
                if (value == _escPhaseShift) return;
                _escPhaseShift = value;
                _radio.SendCommand($"slice set {_index} esc_phase_shift={_escPhaseShift}");
                RaisePropertyChanged(nameof(ESCPhaseShift));
            }
        }

        private const double DEFAULT_ESC_GAIN = 1.0;
        private double? _escGain;
        public double ESCGain
        {
            get => _escGain ?? DEFAULT_ESC_GAIN;
            set
            {
                if (value == _escGain) return;
                _escGain = value;
                _radio.SendCommand($"slice set {_index} esc_gain={_escGain}");
                RaisePropertyChanged(nameof(ESCGain));
            }
        }
    }
}
