// ****************************************************************************
///*!	\file DAXTXAudioStream.cs
// *	\brief Represents a single TX Audio Stream (narrow, mono)
// *
// *	\copyright	Copyright 2012-2017 FlexRadio Systems.  All Rights Reserved.
// *				Unauthorized use, duplication or distribution of this software is
// *				strictly prohibited by law.
// *
// *	\date 2013-11-18
// *	\author Eric Wachsmann, KE5DTO
// */
// ****************************************************************************

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Diagnostics;
using System.Net;
using Flex.Smoothlake.FlexLib.Interface;
using Flex.UiWpfFramework.Mvvm;
using Flex.Smoothlake.Vita;
using Flex.Util;

namespace Flex.Smoothlake.FlexLib
{
    public class DAXTXAudioStream : ObservableObject, IDaxTxStream
    {
        private const int TX_SAMPLES_PER_PACKET = 128; // Samples can be mono-int or stereo-float
        private Radio _radio;
        private bool _closing = false;

        internal bool Closing
        {
            set { _closing = value; }
        }

        // Tracks slices we've hooked PropertyChanged on so the constructor and
        // Radio_SliceAdded can dedupe (a slice that races in between subscribing
        // SliceAdded and iterating SliceList would otherwise be subscribed
        // twice). Locked on itself; the lock window is just the HashSet op.
        private readonly HashSet<Slice> _subscribedSlices = new HashSet<Slice>();

        public DAXTXAudioStream(Radio radio)
        {
            _radio = radio;

            // Track all slices so we can follow the TX slice as it changes.
            // The TX binding is driven by Slice.IsTransmitSlice (per-client),
            // not by the dax_tx stream's slice= field — which is only sent at
            // stream creation.
            _radio.SliceAdded += Radio_SliceAdded;
            _radio.SliceRemoved += Radio_SliceRemoved;

            // BoundClientID may resolve after this stream is created (and its
            // value drives slice ownership lookup in GUI-bound DAX setups).
            // Re-resolve when it changes so we pick up the right TX slice.
            _radio.PropertyChanged += Radio_PropertyChanged;

            // Lock the underlying list (SliceList.get returns _slices under the
            // same lock Radio.AddSlice/RemoveSlice use) so the enumeration is
            // not racing concurrent slice mutation on network threads.
            lock (_radio.SliceList)
            {
                foreach (Slice existing in _radio.SliceList)
                    SubscribeSlice(existing);
            }
        }

        private void SubscribeSlice(Slice slc)
        {
            if (slc == null) return;
            // Keep the set membership and the +=/-= atomic: do the hook under the
            // same lock so a concurrent SubscribeSlice/UnsubscribeSlice for the
            // same slice can't interleave the -= before the += and leak a live
            // hook (set says absent, event still wired). The lock is a leaf and
            // PropertyChanged is a field-like event accessor, so no reentrancy.
            lock (_subscribedSlices)
                if (_subscribedSlices.Add(slc))
                    slc.PropertyChanged += AnySlice_PropertyChanged;
        }

        private void UnsubscribeSlice(Slice slc)
        {
            if (slc == null) return;
            lock (_subscribedSlices)
                if (_subscribedSlices.Remove(slc))
                    slc.PropertyChanged -= AnySlice_PropertyChanged;
        }

        private void Radio_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (_closing) return;
            if (e.PropertyName == nameof(Radio.BoundClientID))
                RecomputeBoundSlice();
        }

        private void Radio_SliceAdded(Slice slc)
        {
            if (_closing || slc == null) return;
            SubscribeSlice(slc);
            RecomputeBoundSlice();
        }

        private void Radio_SliceRemoved(Slice slc)
        {
            if (_closing || slc == null) return;
            UnsubscribeSlice(slc);
            RecomputeBoundSlice();
        }

        private void AnySlice_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (_closing) return;
            if (sender is not Slice slc) return;

            if (e.PropertyName == nameof(Slice.IsTransmitSlice))
            {
                // Cheap path: only recompute when the affected slice could
                // plausibly be ours. When the owner handle isn't yet known,
                // recompute unconditionally — RecomputeBoundSlice() will
                // re-check the owner before binding.
                uint sliceOwner = ResolveSliceOwnerHandle();
                if (sliceOwner == 0 || slc.ClientHandle == sliceOwner)
                    RecomputeBoundSlice();
            }
            else if (e.PropertyName == nameof(Slice.SampleRate) && slc == _slice)
            {
                RaisePropertyChanged(nameof(SampleRate));
            }
        }

        /// <summary>
        /// In a GUI-bound DAX setup (e.g. SmartSDR + this DAX process), slices
        /// are owned by the GUI client's handle, not by DAX's own _clientHandle.
        /// Mirror the DAXRXAudioStream pattern: prefer the bound GUI client's
        /// handle, fall back to our own. Returns 0 when neither is resolved.
        /// </summary>
        private uint ResolveSliceOwnerHandle()
        {
            GUIClient gui_client = _radio.FindGUIClientByClientID(_radio.BoundClientID);
            return gui_client?.ClientHandle ?? _clientHandle;
        }

        private void RecomputeBoundSlice()
        {
            uint sliceOwner = ResolveSliceOwnerHandle();
            if (sliceOwner == 0)
                return;

            Slice newTxSlice = null;
            // Lock the underlying list so AddSlice/RemoveSlice on a network
            // thread can't mutate it mid-enumeration.
            lock (_radio.SliceList)
            {
                foreach (Slice slc in _radio.SliceList)
                {
                    if (slc.ClientHandle == sliceOwner && slc.IsTransmitSlice)
                    {
                        newTxSlice = slc;
                        break;
                    }
                }
            }

            if (_slice != newTxSlice)
            {
                _slice = newTxSlice;
                RaisePropertyChanged(nameof(Slice));
                RaisePropertyChanged(nameof(SampleRate));
            }
        }

        private uint _clientHandle;
        public uint ClientHandle
        {
            get { return _clientHandle; }
            set { _clientHandle = value; }
        }

        private uint _txStreamID;
        public uint TXStreamID
        {
            get { return _txStreamID; }
            internal set
            {
                if (_txStreamID != value)
                {
                    _txStreamID = value;
                    RaisePropertyChanged("TXStreamID");
                }
            }
        }

        private bool _transmit = false;
        public bool Transmit
        {
            get { return _transmit; }
            set
            {
                if (_transmit != value)
                {
                    _transmit = value;
                    RaisePropertyChanged("Transmit");
                }
            }
        }

        /// <summary>
        /// Request or yield DAX TX ownership from the radio. Used in multiFLEX
        /// when another client currently has TX and this client wants to take it
        /// back, or when this client wants to yield TX to another client.
        /// </summary>
        public void RequestTX(bool tx)
        {
            _radio.SendCommand($"stream set 0x{_txStreamID:X} tx={Convert.ToByte(tx)}");
        }

        private bool _radioAck = false;
        public bool RadioAck
        {
            get { return _radioAck; }
            internal set
            {
                if (_radioAck != value)
                {
                    _radioAck = value;
                    RaisePropertyChanged("RadioAck");
                }
            }
        }

        // Written from radio dispatch threads (SliceAdded/SliceRemoved/PropertyChanged),
        // read from the audio thread in AddTXData. Reference assignment is atomic,
        // but volatile prevents the read from observing a stale cached value.
        private volatile Slice _slice;
        /// <summary>
        /// The slice that DAX TX is currently bound to (the active TX slice for
        /// this stream's client). Updated dynamically as IsTransmitSlice changes
        /// on slices owned by our client. Null when no slice is the TX slice yet.
        /// </summary>
        public Slice Slice => _slice;

        /// <summary>
        /// The sample rate of the bound TX slice in Hz, or 0 if no slice is
        /// resolved yet. DAX TX matches this rate when packetizing audio, and
        /// AddTXData() drops all outbound packets while this is &lt;= 0 — at
        /// any unknown rate we'd risk stamping the wrong class code on the
        /// wire (the previous 24 kHz fallback caused exactly that on 48/96 kHz
        /// slices).
        ///
        /// The radio firmware that supports DAX TX at 48/96 kHz also publishes
        /// "sample_rate" in slice status. The firmware update and this client
        /// change ship as a bundle, so there is no in-the-wild scenario where
        /// this client meets a radio that does not publish "sample_rate".
        /// </summary>
        public int SampleRate
        {
            get
            {
                // Snapshot _slice to avoid a TOCTOU between the null check
                // and the SampleRate read — _slice is volatile and gets
                // nulled by Close()/RecomputeBoundSlice() on other threads.
                Slice s = _slice;
                return s != null && s.SampleRate > 0 ? s.SampleRate : 0;
            }
        }

        /// <summary>
        /// Maps a stream sample rate to the full-BW (float) VITA packet class
        /// code the radio firmware expects. Returns 0 for any rate not in
        /// {24, 48, 96} kHz so AddTXData can drop the packet rather than emit
        /// it with the wrong class code — this is the same root cause as the
        /// pre-PR "everything tagged 24 kHz" bug, just one rate forward.
        /// Future rates must be added explicitly here AND on the radio side.
        /// </summary>
        private static ushort GetFullBwClassCode(int sampleRate)
        {
            switch (sampleRate)
            {
                case 24000: return VitaFlex.SL_VITA_IF_NARROW_CLASS;
                case 48000: return VitaFlex.SL_VITA_IF_NARROW_CLASS_48kHz;
                case 96000: return VitaFlex.SL_VITA_IF_NARROW_CLASS_96kHz;
                default:    return 0;
            }
        }

        /// <summary>
        /// Maps a stream sample rate to the reduced-BW (int16 mono) VITA
        /// packet class code the radio firmware expects. Returns 0 for any
        /// rate outside {24, 48, 96} kHz; AddTXData drops the packet on 0.
        /// </summary>
        private static ushort GetReducedBwClassCode(int sampleRate)
        {
            switch (sampleRate)
            {
                case 24000: return VitaFlex.SL_VITA_IF_NARROW_REDUCED_BW_CLASS;
                case 48000: return VitaFlex.SL_VITA_IF_NARROW_REDUCED_BW_CLASS_48kHz;
                case 96000: return VitaFlex.SL_VITA_IF_NARROW_REDUCED_BW_CLASS_96kHz;
                default:    return 0;
            }
        }

        private int _txGain;
        public int TXGain
        {
            get { return _txGain; }
            set
            {
                int new_gain = value;

                // check limits
                if (new_gain > 100) new_gain = 100;
                if (new_gain < 0) new_gain = 0;

                if (_txGain != new_gain)
                {
                    _txGain = new_gain;
                    RaisePropertyChanged("TXGain");
                }
                else if (new_gain != value)
                {
                    RaisePropertyChanged("TXGain");
                }
            }
        }

        public int Gain
        {
            get => TXGain;
            set
            {
                if (_txGain == value)
                    return;

                TXGain = value;
                RaisePropertyChanged("Gain");
            }
        }

        public void Close()
        {
            Debug.WriteLine("TXAudioStream::Close (0x" + _txStreamID.ToString("X") + ")");
            _closing = true;

            // Drop slice subscriptions so the stream isn't kept alive via the
            // slices' PropertyChanged events after Close(). Iterate the set
            // we actually subscribed to (not SliceList) so we tear down each
            // hook exactly once and don't depend on the slice still being in
            // SliceList at close time.
            _radio.SliceAdded -= Radio_SliceAdded;
            _radio.SliceRemoved -= Radio_SliceRemoved;
            _radio.PropertyChanged -= Radio_PropertyChanged;
            Slice[] subscribed;
            lock (_subscribedSlices)
            {
                subscribed = new Slice[_subscribedSlices.Count];
                _subscribedSlices.CopyTo(subscribed);
                _subscribedSlices.Clear();
            }
            foreach (Slice slc in subscribed)
                slc.PropertyChanged -= AnySlice_PropertyChanged;
            _slice = null;

            _radio.SendCommand("stream remove 0x" + _txStreamID.ToString("X"));
            _radio.RemoveDAXTXAudioStream(_txStreamID);
        }
        
        private VitaIFDataPacket _txPacket;

        // Pre-allocated buffers to avoid per-call allocations
        private readonly Int16[] _int16Buffer = new Int16[TX_SAMPLES_PER_PACKET];
        private readonly float[] _stereoPayload = new float[TX_SAMPLES_PER_PACKET * 2];
        private byte[] _sendBufferReduced;
        private byte[] _sendBufferFull;

        private void EnsureTxPacketInitialized()
        {
            if (_txPacket != null) return;

            _txPacket = new VitaIFDataPacket();
            _txPacket.Header.pkt_type = VitaPacketType.IFDataWithStream;
            _txPacket.Header.c = true;
            _txPacket.Header.t = false;
            _txPacket.Header.tsi = VitaTimeStampIntegerType.Other;
            _txPacket.Header.tsf = VitaTimeStampFractionalType.SampleCount;

            _txPacket.StreamId = _txStreamID;
            _txPacket.ClassId.OUI = 0x001C2D;
            _txPacket.ClassId.InformationClassCode = 0x534C;

            // Pre-assign reusable payload arrays
            _txPacket.payload_int16 = _int16Buffer;
            _txPacket.payload = _stereoPayload;

            // Pre-calculate and allocate send buffers for both modes
            _txPacket.ClassId.PacketClassCode = 0x0123;
            _txPacket.Header.packet_size = (ushort)((TX_SAMPLES_PER_PACKET * sizeof(Int16) / 4) + 7);
            _sendBufferReduced = new byte[_txPacket.CalculatePacketSize(use_int16_payload: true)];

            _txPacket.ClassId.PacketClassCode = 0x03E3;
            _txPacket.Header.packet_size = (ushort)(TX_SAMPLES_PER_PACKET * 2 + 7);
            _sendBufferFull = new byte[_txPacket.CalculatePacketSize(use_int16_payload: false)];
        }

        public void AddTXData(float[] tx_data_stereo, bool sendReducedBW = false)
        {
            // skip this if we are not the DAX TX Client
            if (!_transmit) return;

            EnsureTxPacketInitialized();

            // Send entire passed in buffer but warn if not a correct multiple
            if (tx_data_stereo.Length != TX_SAMPLES_PER_PACKET * 2) // * 2 for stereo
            {
                Debug.WriteLine("Invalid number of samples passed in. Expecting {0} samples of left/right float pairs", TX_SAMPLES_PER_PACKET);
                return;
            }

            // Hold off until the bound slice's sample rate is known. The previous 24 kHz
            // fallback stamped wrong-rate class codes on outbound packets which the radio
            // then rejected with "DAX TX source rate ... != slice rate ..." warnings.
            // Snapshot once so the gate and the class-code lookup can't see different
            // values if _slice is rebound mid-packet.
            int currentSampleRate = SampleRate;
            if (currentSampleRate <= 0)
                return;

            if (sendReducedBW)
            {
                // GetReducedBwClassCode returns 0 for any rate outside
                // {24,48,96} kHz so we never put a wrong-rate-tagged packet
                // on the wire if a future firmware publishes a rate this
                // build doesn't know about.
                ushort classCode = GetReducedBwClassCode(currentSampleRate);
                if (classCode == 0)
                    return;
                _txPacket.ClassId.PacketClassCode = classCode;

                // set the length of the packet -- note this is in 4 byte word units
                _txPacket.Header.packet_size = (ushort)((TX_SAMPLES_PER_PACKET * sizeof(Int16) / 4) + 7); // 7*4=28 bytes of Vita overhead

                // De-interleave, clamp, and convert to Int16 in a single pass
                for (int i = 0; i < TX_SAMPLES_PER_PACKET; i++)
                {
                    float sample = tx_data_stereo[i * 2];
                    if (sample > 1.0f)
                        sample = 1.0f;
                    else if (sample < -1.0f)
                        sample = -1.0f;

                    _int16Buffer[i] = (Int16)(sample * 32767);
                }

                // Write directly into pre-allocated send buffer
                _txPacket.WriteBytes(_sendBufferReduced, use_int16_payload: true);
                try
                {
                    _radio.VitaSock.SendUdp(_sendBufferReduced, _sendBufferReduced.Length);
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"Failed to send reduced bandwidth packet: {ex}");
                }
            }
            else
            {
                // Pick the rate-specific class code so the radio firmware
                // doesn't treat 48k/96k packets as 24k. 0 means "this build
                // does not know how to tag this rate" — drop the packet
                // rather than guess.
                ushort classCode = GetFullBwClassCode(currentSampleRate);
                if (classCode == 0)
                    return;
                _txPacket.ClassId.PacketClassCode = classCode;

                // set the length of the packet -- note this is in 4 byte word units
                _txPacket.Header.packet_size = (ushort)(TX_SAMPLES_PER_PACKET * 2 + 7); // 7*4=28 bytes of Vita overhead

                // Copy the incoming data into the pre-allocated payload
                Buffer.BlockCopy(tx_data_stereo, 0, _stereoPayload, 0, TX_SAMPLES_PER_PACKET * 2 * sizeof(float));

                // Write directly into pre-allocated send buffer
                _txPacket.WriteBytes(_sendBufferFull, use_int16_payload: false);
                try
                {
                    _radio.VitaSock.SendUdp(_sendBufferFull, _sendBufferFull.Length);
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"Failed to send full bandwidth packet: {ex}");
                }           
            }

            // bump the packet count
            _txPacket.Header.packet_count = (byte)((_txPacket.Header.packet_count + 1) % 16);
        }
                
        public void StatusUpdate(string s)
        {
            bool set_radio_ack = false;
            bool clientHandleResolved = false;
            string[] words = s.Split(' ');

            foreach (string kv in words)
            {
                string[] tokens = kv.Split('=');
                if (tokens.Length != 2)
                {
                    Debug.WriteLine("DAXTXAudioStream::StatusUpdate: Invalid key/value pair (" + kv + ")");
                    continue;
                }

                string key = tokens[0];
                string value = tokens[1];

                switch (key.ToLower())
                {
                    case "client_handle":
                        {
                            uint temp;
                            bool b = StringHelper.TryParseInteger(value, out temp);

                            if (!b) continue;

                            bool first = _clientHandle == 0;
                            _clientHandle = temp;
                            RaisePropertyChanged("ClientHandle");

                            if (first && _clientHandle != 0)
                                clientHandleResolved = true;

                            if (!_radioAck)
                                set_radio_ack = true;
                        }
                        break;

                    case "tx":
                        {
                            byte temp;
                            bool b = byte.TryParse(value, out temp);

                            if (!b || temp > 1)
                            {
                                Debug.WriteLine($"DAXTXAudioStream::StatusUpdate: Invalid value ({kv})");
                                continue;
                            }

                            bool new_transmit_state = Convert.ToBoolean(temp);
                            if (_transmit == new_transmit_state)
                                continue;

                            _transmit = new_transmit_state;
                            RaisePropertyChanged("Transmit");
                        }
                        break;

                    default:
                        Debug.WriteLine("DAXTXAudioStream::StatusUpdate: Key not parsed (" + kv + ")");
                        break;
                }
            }

            // Once we know which client this stream belongs to, find its
            // current TX slice. Subsequent changes are picked up by the
            // per-slice IsTransmitSlice subscription set up in the constructor.
            if (clientHandleResolved)
                RecomputeBoundSlice();

            if (set_radio_ack)
            {
                RadioAck = true;
                _radio.OnDAXTXAudioStreamAdded(this);
            }
        }
    }
}
