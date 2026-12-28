using System.Collections.Generic;
using System.Linq;
using Radios;
using Keys = System.Windows.Forms.Keys;

namespace JJFlexWpf;

/// <summary>
/// The second keys that open a layer, read from the JJ key's own table
/// (<see cref="KeyInventory.FixedKeyEntry.OpensLayer"/>), so a new layer is
/// known here the day its row is written. The keyboard hook's bridge needs
/// them (#749) and cannot see the table itself.
/// </summary>
internal static class LayerDoors
{
    internal static IReadOnlySet<Keys> Chords() => KeyInventory.All()
        .Where(e => e.Context == KeyLayerHelp.LeaderContext && e.OpensLayer.Length > 0)
        .SelectMany(e => LeaderChordParser.ParseDisplay(e.KeyDisplay, e.ExcludedKeys))
        .ToHashSet();
}
