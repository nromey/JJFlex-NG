using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Serialization;
using HamBands;

namespace Radios
{
    /// <summary>
    /// Per-operator band memory: the last place on each band, frequency and
    /// mode together (#1543, ruled by Noel 2026-12-27; it was one frequency per
    /// band per mode).
    /// Stored as {OperatorName}_bandMemory.xml in the config directory.
    /// </summary>
    [XmlRoot("BandMemory")]
    public class BandMemory
    {
        public List<BandModeEntry> Entries { get; set; } = new();

        /// <summary>
        /// The remembered place on a band, or null when nothing is remembered.
        /// </summary>
        /// <remarks>
        /// A file written before #1543 can hold several modes for one band and
        /// does not say which is newest. The rule: the first entry that is not
        /// the band's middle, else the first. The middle is where a band change
        /// that missed the memory landed, and such strays were added after the
        /// real one. The next visit leaves one entry.
        /// </remarks>
        public BandModeEntry? Spot(Bands.BandNames band) =>
            Entries.FirstOrDefault(e => e.Band == band && e.Frequency != Middle(band))
            ?? Entries.FirstOrDefault(e => e.Band == band);

        private static ulong Middle(Bands.BandNames band)
        {
            var info = Bands.Query(band);
            return info != null ? (info.Low + info.High) / 2 : 0;
        }

        /// <summary>
        /// Get the remembered frequency for a band, whatever mode it was left in.
        /// Falls back to band center, or Channel 1 for channelized bands (60m).
        /// </summary>
        /// <param name="mode">The mode the slice will be in: on 60 m it decides
        /// the lawful dial. Every other band ignores it.</param>
        /// <remarks>
        /// On 60 m a remembered dial comes back as the lawful dial for the
        /// mode the slice will end in (<see cref="SixtyMeterChannels.SnapToDial"/>),
        /// so the 5332.0 kHz USB every old channel stop saved comes back as
        /// 5330.5; with nothing remembered it is Channel 1's dial for the mode.
        /// The US table, as before: band memory has no country.
        /// </remarks>
        public ulong GetFrequency(Bands.BandNames band, string mode)
        {
            var spot = Spot(band);

            // Channelized bands: a lawful dial, and Channel 1 instead of band center
            if (band == Bands.BandNames.m60)
            {
                return spot != null
                    ? SixtyMeterChannels.SnapToDial("US", spot.Frequency, mode)
                    : SixtyMeterChannels.DefaultDialHz("US", mode);
            }
            return spot?.Frequency ?? Middle(band);
        }

        /// <summary>
        /// Store the place left on a band. It replaces whatever was remembered
        /// there, in any mode.
        /// </summary>
        public void SetFrequency(Bands.BandNames band, string mode, ulong freq)
        {
            Entries.RemoveAll(e => e.Band == band);
            Entries.Add(new BandModeEntry { Band = band, Mode = mode, Frequency = freq });
        }

        public static BandMemory Load(string configDirectory, string operatorName)
        {
            var filePath = GetFilePath(configDirectory, operatorName);

            if (!File.Exists(filePath))
                return new BandMemory();

            try
            {
                using var fs = File.OpenRead(filePath);
                var serializer = new XmlSerializer(typeof(BandMemory));
                var config = (BandMemory?)serializer.Deserialize(fs);
                return config ?? new BandMemory();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.WriteLine($"BandMemory.Load failed: {ex.Message}");
                return new BandMemory();
            }
        }

        public void Save(string configDirectory, string operatorName)
        {
            var filePath = GetFilePath(configDirectory, operatorName);

            try
            {
                var dir = Path.GetDirectoryName(filePath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                var serializer = new XmlSerializer(typeof(BandMemory));
                AtomicFile.Write(filePath, fs => serializer.Serialize(fs, this));
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.WriteLine($"BandMemory.Save failed: {ex.Message}");
            }
        }

        private static string GetFilePath(string configDirectory, string operatorName)
        {
            return Path.Combine(configDirectory, $"{operatorName}_bandMemory.xml");
        }
    }

    public class BandModeEntry
    {
        [XmlAttribute] public Bands.BandNames Band { get; set; }
        [XmlAttribute] public string Mode { get; set; } = "";
        [XmlAttribute] public ulong Frequency { get; set; }
    }
}
