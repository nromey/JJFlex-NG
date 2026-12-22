// ****************************************************************************
///*!	\file Waveform.cs
// *	\brief Represents a waveform installed on the radio
// *
// *	\copyright	Copyright 2012-2025 FlexRadio Systems.  All Rights Reserved.
// *				Unauthorized use, duplication or distribution of this software is
// *				strictly prohibited by law.
// *
// *	\date 2025-02-18
// */
// ****************************************************************************

using System.Collections.Generic;

namespace Flex.Smoothlake.FlexLib
{
    public class Waveform
    {
        public string Name { get; }
        public string Version { get; }
        public bool IsContainer { get; }

        // Per-waveform user environment, populated from the radio's waveform list
        // broadcast. Replaced wholesale on each broadcast so this is always a fresh
        // snapshot of what's deployed; the UI layer copies into its own editable
        // grid when the waveform is selected.
        public IReadOnlyDictionary<string, string> Env { get; internal set; }
            = new Dictionary<string, string>();

        public string DisplayName => string.IsNullOrEmpty(Version) ? Name : $"{Name} {Version}";

        public Waveform(string Name, string Version, bool IsContainer)
        {
            this.Name = Name;
            this.Version = Version;
            this.IsContainer = IsContainer;
        }
    }
}
