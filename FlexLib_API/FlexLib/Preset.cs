// ****************************************************************************
///*!	\file Preset.cs
// *	\brief Contains the Preset interface
// *
// *	\copyright	Copyright 2026 FlexRadio Systems.  All Rights Reserved.
// *				Unauthorized use, duplication or distribution of this software is
// *				strictly prohibited by law.
// */
// ****************************************************************************

using System.Diagnostics;
using Flex.UiWpfFramework.Mvvm;

namespace Flex.Smoothlake.FlexLib;

/// <summary>
/// A radio-side Preset: a named bundle that references sub-configs (slice_config, ale_config,
/// and others FlexLib does not currently track) to apply together. Presets are read-only from
/// FlexLib's perspective today -- only selecting (<see cref="Select"/>) is supported, not
/// creating/editing/removing them.
/// </summary>
public class Preset : ObservableObject
{
    private Radio _radio;

    internal Preset(Radio radio, uint id)
    {
        _radio = radio;
        _id = id;
    }

    /// <summary>
    /// Apply this preset on the radio (sends "preset apply id=&lt;id&gt;"). No-op if this preset
    /// is already the active one, to avoid a redundant round-trip.
    /// </summary>
    public void Select()
    {
        if (_radio == null || _radio.ActivePresetId == _id) return;
        _radio.SendCommand("preset apply id=" + _id);
    }

    /// <summary>
    /// Parses a "preset id=&lt;id&gt; ..." status line from <paramref name="radio"/> (with the
    /// leading "preset " already stripped off by the caller) and updates <paramref name="radio"/>'s
    /// Preset list/ActivePresetId accordingly.
    /// </summary>
    internal static void ParseStatus(Radio radio, string status)
    {
        string[] words = status.Split(' ');

        // handle minimum words -- every real preset status line starts with "id=<n>"
        if (words.Length < 1 || words[0] == "" || !words[0].StartsWith("id="))
        {
            Debug.WriteLine("Preset::ParseStatus: Missing preset id (\"preset " + status + "\")");
            return;
        }

        uint id;
        bool b = uint.TryParse(words[0].Substring("id=".Length), out id);
        if (!b)
        {
            Debug.WriteLine("Preset::ParseStatus: Invalid preset id (\"preset " + status + "\")");
            return;
        }

        Preset preset = radio.FindPresetById(id);

        // "preset id=<n> removed" -- bare notification, no fields
        if (status.Contains("removed"))
        {
            if (preset != null)
                radio.RemovePreset(preset);
            return;
        }

        // "preset id=<n> applied" -- bare notification, no fields
        if (status.Contains("applied"))
        {
            radio.ActivePresetId = id;
            return;
        }

        // "preset id=<n> created" -- bare notification carrying no fields; re-subscribe to pull
        // the full field dump for the new preset rather than tracking a half-populated object.
        if (status.Contains("created"))
        {
            radio.SendCommand("sub preset all");
            return;
        }

        // otherwise this is a full field dump -- create the Preset if needed, then populate it
        bool add_preset = false;
        if (preset == null)
        {
            preset = new Preset(radio, id);
            add_preset = true;
        }

        if (status.Length > words[0].Length)
            preset.StatusUpdate(status.Substring(words[0].Length + 1));

        if (add_preset)
            radio.AddPreset(preset);
    }

    private uint _id;
    public uint Id
    {
        get { return _id; }
    }

    private string _name = "";
    public string Name
    {
        get { return _name; }
        private set
        {
            if (_name != value)
            {
                _name = value;
                RaisePropertyChanged(nameof(Name));
            }
        }
    }

    private string _sliceConfig = "";
    public string SliceConfig
    {
        get { return _sliceConfig; }
        private set
        {
            if (_sliceConfig != value)
            {
                _sliceConfig = value;
                RaisePropertyChanged(nameof(SliceConfig));
            }
        }
    }

    private string _aleConfig = "";
    public string AleConfig
    {
        get { return _aleConfig; }
        private set
        {
            if (_aleConfig != value)
            {
                _aleConfig = value;
                RaisePropertyChanged(nameof(AleConfig));
            }
        }
    }

    /// <summary>
    /// Parses a "preset id=&lt;id&gt; key=value ..." status line (with the leading "id=&lt;id&gt; "
    /// already stripped off by the caller). Keys FlexLib does not track (radio_config, etc.) are
    /// ignored.
    /// </summary>
    internal void StatusUpdate(string s)
    {
        string[] words = s.Split(' ');

        foreach (string kv in words)
        {
            string[] tokens = kv.Split('=');
            if (tokens.Length != 2)
            {
                Debug.WriteLine("Preset::StatusUpdate: Invalid key/value pair (" + kv + ")");
                continue;
            }

            string key = tokens[0];
            string value = tokens[1];

            switch (key.ToLower())
            {
                case "name": Name = value; break;
                case "slice_config": SliceConfig = value; break;
                case "ale_config": AleConfig = value; break;

                default:
                    break;
            }
        }
    }
}
