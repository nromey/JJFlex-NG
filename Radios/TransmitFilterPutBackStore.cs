#nullable enable
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using JJTrace;

namespace Radios
{
    /// <summary>
    /// The operator's own transmit filter, owed back to a radio across connections
    /// (ruled by Noel 2026-12-16, the second half of the disconnect ruling): the 60 m
    /// filter hold narrowed it, and the radio keeps whatever filter is current when a
    /// connection ends in its global profile, so a narrowed filter outlives a crash or
    /// a dropped link. <see cref="Own"/> is what goes back; <see cref="Narrowed"/> is
    /// what the hold wrote, and the put-back is made only while the radio still
    /// reports exactly that.
    /// </summary>
    internal readonly record struct OwedTransmitFilter((int Low, int High) Own, (int Low, int High) Narrowed);

    /// <summary>
    /// Where <see cref="OwedTransmitFilter"/> lives: one small file in the radio's own
    /// folder under the settings root (<see cref="RadioConfig.RadioDirectory"/>), so it
    /// survives what an ordinary close and reopen does and follows
    /// <c>JJFLEX_CONFIG_DIR</c>. A read or write failure is traced and reads as
    /// "nothing owed": this is a courtesy put-back and must never stop a connect.
    /// </summary>
    internal sealed class TransmitFilterPutBackStore
    {
        internal const string FileName = "transmit-filter-put-back.txt";
        private static readonly object Gate = new();
        private readonly Func<string, string?> _directoryOf;

        /// <param name="directoryOf">The radio's folder for a serial; production passes
        /// <see cref="RadioConfig.RadioDirectory"/>. Null: nowhere to keep it.</param>
        public TransmitFilterPutBackStore(Func<string, string?> directoryOf)
        {
            _directoryOf = directoryOf ?? throw new ArgumentNullException(nameof(directoryOf));
        }

        private string? PathOf(string serial)
        {
            if (string.IsNullOrWhiteSpace(serial)) return null;
            string? dir = _directoryOf(serial.Trim());
            return string.IsNullOrEmpty(dir) ? null : Path.Combine(dir, FileName);
        }

        /// <summary>What is owed to this radio, or null.</summary>
        public OwedTransmitFilter? Read(string serial)
        {
            string? path = PathOf(serial);
            if (path == null) return null;
            lock (Gate)
            {
                try
                {
                    if (!File.Exists(path)) return null;
                    var parts = File.ReadAllText(path).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length != 4) throw new FormatException("expected four numbers");
                    int N(int i) => int.Parse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture);
                    return new OwedTransmitFilter((N(0), N(1)), (N(2), N(3)));
                }
                catch (Exception ex)
                {
                    Tracing.TraceLine("TransmitFilterPutBackStore: could not read " + path + ": " + ex.Message, TraceLevel.Warning);
                    return null;
                }
            }
        }

        /// <summary>Record what is owed to this radio, or forget it with null.</summary>
        public void Write(string serial, OwedTransmitFilter? owed)
        {
            string? path = PathOf(serial);
            if (path == null) return;
            lock (Gate)
            {
                try
                {
                    if (owed is not OwedTransmitFilter o)
                    {
                        if (File.Exists(path)) File.Delete(path);
                        return;
                    }
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    string temp = path + ".tmp";
                    File.WriteAllText(temp, string.Format(CultureInfo.InvariantCulture, "{0} {1} {2} {3}",
                        o.Own.Low, o.Own.High, o.Narrowed.Low, o.Narrowed.High));
                    File.Move(temp, path, overwrite: true);
                }
                catch (Exception ex)
                {
                    Tracing.TraceLine("TransmitFilterPutBackStore: could not write " + path + ": " + ex.Message, TraceLevel.Warning);
                }
            }
        }
    }
}
