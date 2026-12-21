using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using System.Xml;

namespace Radios;

/// <summary>
/// Reads a key map saved before the one tuning model (#1430), when rows could
/// carry the scopes <c>Classic</c> and <c>Modern</c>.
/// </summary>
/// <remarks>
/// <para>
/// <b>What went wrong without this.</b> The two names were removed from
/// <see cref="KeyScope"/>, and KeyDefs.xml stores a scope by its name. One such
/// row made the whole file unreadable, the key map fell back to the defaults
/// for the session, and the next ordinary save (any rebind) wrote those
/// defaults over every key the operator had chosen. Measured by the Codex
/// check of 2026-12-18.
/// </para>
/// <para>
/// <b>What this does.</b> Both names are read as <see cref="KeyScope.Radio"/>,
/// the scope that is live wherever either mode used to be. The modes do not
/// come back; this is the persistence boundary only.
/// </para>
/// <para>
/// <b>Rows the two modes used to keep apart.</b> A Classic row and a Modern row
/// were never live together, so two of them could share a key, and a file could
/// name one command under both. Read as Radio they would now collide. One is
/// kept, deterministically: the row saved under the mode the operator's own
/// settings file last recorded, when that can still be read, and otherwise the
/// Modern row. Both rows are traced; the row that gives way goes back to its
/// built-in key rather than vanishing, unless another row live beside it
/// already holds that key: the operator's own keys come first, so then it is
/// left with no key, and the trace says which row holds it. Rows for commands
/// that no longer exist (the retired tuning-mode toggle, 116) never take part.
/// </para>
/// </remarks>
public static class RetiredKeyScopes
{
    /// <summary>The retired scope name of the old Classic tuning mode.</summary>
    public const string ClassicName = "Classic";

    /// <summary>The retired scope name of the old Modern tuning mode.</summary>
    public const string ModernName = "Modern";

    /// <summary>
    /// Read a serialized scope name. Classic and Modern read as Radio and come
    /// back in <paramref name="retiredName"/>; any current name reads as
    /// itself; anything else throws, exactly as the enum field did.
    /// </summary>
    public static KeyScope Read(string? value, out string? retiredName)
    {
        retiredName = null;
        string text = (value ?? "").Trim();
        if (string.Equals(text, ClassicName, StringComparison.Ordinal)
            || string.Equals(text, ModernName, StringComparison.Ordinal))
        {
            retiredName = text;
            return KeyScope.Radio;
        }

        foreach (KeyScope s in Enum.GetValues(typeof(KeyScope)))
        {
            if (string.Equals(text, s.ToString(), StringComparison.Ordinal))
                return s;
        }

        throw new InvalidOperationException("Instance validation error: '" + text
            + "' is not a valid value for KeyScope.");
    }

    /// <summary>
    /// The old tuning mode an operator file last recorded, or null.
    /// <c>UIModeSetting</c> 0 was Classic and 1 Modern; 2 (Logging), a missing
    /// element, or an unreadable file say nothing.
    /// </summary>
    public static string? ModeRecordedIn(string operatorFileXml)
    {
        try
        {
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
            };
            using var reader = XmlReader.Create(new StringReader(operatorFileXml), settings);
            reader.MoveToContent();
            if (reader.NodeType != XmlNodeType.Element) return null;
            int depth = reader.Depth;
            string? mode = null;
            while (reader.Read())
            {
                if (reader.NodeType == XmlNodeType.Element && reader.Depth == depth + 1
                    && reader.LocalName == "UIModeSetting")
                {
                    string v = reader.ReadElementContentAsString().Trim();
                    mode = v == "0" ? ClassicName : v == "1" ? ModernName : null;
                    break;
                }
            }
            return mode;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Whether an operator file is flagged as the default operator, the one
    /// whose settings load first.
    /// </summary>
    public static bool IsDefaultOperator(string operatorFileXml)
    {
        try
        {
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
            };
            using var reader = XmlReader.Create(new StringReader(operatorFileXml), settings);
            reader.MoveToContent();
            if (reader.NodeType != XmlNodeType.Element) return false;
            int depth = reader.Depth;
            while (reader.Read())
            {
                if (reader.NodeType == XmlNodeType.Element && reader.Depth == depth + 1
                    && reader.LocalName == "DefaultFlag")
                {
                    return string.Equals(reader.ReadElementContentAsString().Trim(), "true",
                        StringComparison.OrdinalIgnoreCase);
                }
            }
            return false;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// The old tuning mode the default operator's file last recorded, read
    /// from the operator folder without loading it, or null when there is no
    /// single default operator file, or it recorded no tuning mode. Read only;
    /// nothing in the folder is touched.
    /// </summary>
    public static string? ModeRecordedByDefaultOperator(string operatorsDirectory)
    {
        try
        {
            if (string.IsNullOrEmpty(operatorsDirectory) || !Directory.Exists(operatorsDirectory))
                return null;
            var modes = new List<string?>();
            foreach (string fn in Directory.GetFiles(operatorsDirectory, "*.xml"))
            {
                string xml;
                try { xml = File.ReadAllText(fn); }
                catch (Exception) { continue; }
                if (IsDefaultOperator(xml))
                    modes.Add(ModeRecordedIn(xml));
            }
            // Two default files that disagree say nothing.
            var distinct = modes.Distinct().ToList();
            return distinct.Count == 1 ? distinct[0] : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Settle the rows the two retired scopes used to keep apart, in place.
    /// </summary>
    /// <param name="items">The rows as read from the file.</param>
    /// <param name="recordedModeOf">
    /// The tuning mode the operator's settings last recorded
    /// (<see cref="ClassicName"/> or <see cref="ModernName"/>), or null. Asked
    /// only when a retired row is present.
    /// </param>
    /// <param name="isCommand">Whether an id is still a command. Rows that are not never take part.</param>
    /// <param name="builtInKey">A command's built-in key, which a row that gives way goes back to.</param>
    /// <param name="liveTogether">
    /// Whether two rows can be live at the same moment, judged on the scopes
    /// the load will actually give them (the key map's own
    /// <c>ScopesCollide</c>: Global is live beside everything). A row that
    /// gives way goes back to its built-in key only when no other row live
    /// beside it already holds that key.
    /// </param>
    /// <param name="settledAny">
    /// True when a choice between two rows was made: a command named under
    /// both old modes, or a key the two modes let two commands share. That
    /// choice rests on the operator file's retired tuning mode, which the next
    /// ordinary operator save drops, so the caller writes the settled map once
    /// to keep the same command on the same key after a restart.
    /// </param>
    /// <returns>
    /// The rows to load: a command named twice keeps one row; a key two
    /// commands shared across the old modes stays with one of them. Each
    /// settlement is described in <paramref name="trace"/>.
    /// </returns>
    public static KeyDefType[] Settle(KeyDefType[] items, Func<string?> recordedModeOf,
        Func<CommandValues, bool> isCommand, Func<CommandValues, Keys> builtInKey,
        Func<KeyDefType, KeyDefType, bool> liveTogether, Action<string> trace, out bool settledAny)
    {
        settledAny = false;
        if (items == null) return Array.Empty<KeyDefType>();
        if (!items.Any(r => r?.RetiredScopeName != null)) return items;

        // Read only when it matters: a map with no retired row never asks.
        string? recordedMode = recordedModeOf();

        string preferred = recordedMode == ClassicName ? ClassicName : ModernName;
        trace("KeyCommands: the key map carries rows saved under the retired tuning modes;"
            + " they are read as Radio. Where two collide, the "
            + preferred + " row is kept ("
            + (recordedMode == null
                ? "no tuning mode could be read from the operator's settings, so Modern"
                : "the tuning mode the operator's settings last recorded")
            + ").");

        int Rank(KeyDefType r) =>
            r.RetiredScopeName == preferred ? 0
            : r.RetiredScopeName == null ? 1
            : 2;

        var keep = new List<KeyDefType>(items.Length);
        var seen = new Dictionary<CommandValues, KeyDefType>();
        foreach (var row in items)
        {
            if (row == null) continue;
            if (!isCommand(row.Id)) { keep.Add(row); continue; }
            if (!seen.TryGetValue(row.Id, out var first))
            {
                seen[row.Id] = row;
                keep.Add(row);
                continue;
            }

            if (first.RetiredScopeName == null && row.RetiredScopeName == null)
            {
                // Two ordinary rows for one command: not this repair's to judge.
                keep.Add(row);
                continue;
            }

            var winner = Rank(row) < Rank(first) ? row : first;
            var loser = ReferenceEquals(winner, row) ? first : row;
            settledAny = true;
            trace("KeyCommands: " + row.Id + " is saved twice, " + Describe(first) + " and "
                + Describe(row) + "; kept " + Describe(winner) + ", set aside " + Describe(loser) + ".");
            if (ReferenceEquals(winner, row))
            {
                keep[keep.IndexOf(first)] = row;
                seen[row.Id] = row;
            }
        }

        // One key on two commands, where the old modes kept them apart. Decide
        // every winner first, then send the losers home, so a loser's new key
        // never joins a comparison it was not part of.
        var live = keep.Where(r => isCommand(r.Id) && r.Key != Keys.None).ToList();
        var losers = new List<(KeyDefType loser, KeyDefType winner, KeyDefType a, KeyDefType b)>();
        for (int a = 0; a < live.Count; a++)
        {
            for (int b = a + 1; b < live.Count; b++)
            {
                var ra = live[a];
                var rb = live[b];
                if (ra.Key == Keys.None || ra.Key != rb.Key || ra.Id == rb.Id) continue;
                bool apartBefore = ra.RetiredScopeName != null && rb.RetiredScopeName != null
                    && ra.RetiredScopeName != rb.RetiredScopeName;
                if (!apartBefore) continue;

                var winner = Rank(ra) <= Rank(rb) ? ra : rb;
                var loser = ReferenceEquals(winner, ra) ? rb : ra;
                if (losers.Any(l => ReferenceEquals(l.loser, loser))) continue;
                losers.Add((loser, winner, ra, rb));
                settledAny = true;
            }
        }

        // The keys the losers give up are no longer theirs while their way
        // home is judged.
        var leaving = new HashSet<KeyDefType>(losers.Select(l => l.loser));
        foreach (var (loser, winner, ra, rb) in losers)
        {
            Keys contested = loser.Key;
            Keys back = builtInKey(loser.Id);
            KeyDefType? holder = null;
            if (back != Keys.None)
            {
                // The operator's own keys come first: a built-in key another
                // live row already holds is not free, whoever holds it.
                holder = keep.FirstOrDefault(r => !ReferenceEquals(r, loser) && !leaving.Contains(r)
                    && isCommand(r.Id) && r.Key == back && liveTogether(loser, r));
            }

            string where;
            if (back == Keys.None)
            {
                where = "it has no built-in key, so it is left with no key";
            }
            else if (holder != null)
            {
                where = "its built-in key " + back + " is already " + Describe(holder)
                    + ", so it is left with no key";
                back = Keys.None;
            }
            else
            {
                where = "it goes back to its built-in key (" + back + ")";
            }

            trace("KeyCommands: " + contested + " was " + Describe(ra) + " and " + Describe(rb)
                + "; it stays with " + Describe(winner) + ", and " + loser.Id + " gives it up: " + where + ".");
            loser.Key = back;
            leaving.Remove(loser);
        }

        return keep.ToArray();
    }

    private static string Describe(KeyDefType r) =>
        r.Id + " on " + r.Key + " (" + (r.RetiredScopeName ?? r.Scope.ToString()) + ")";
}
