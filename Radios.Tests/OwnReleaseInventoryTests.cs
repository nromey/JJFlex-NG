using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// #1442 and #1419, repair round 8: every way the app can end or clear a
    /// transmission of ours, found from the COMMANDS rather than the callers.
    /// Rounds 6 and 7 each guarded the release routes they were shown, and the
    /// checker found the ordinary push to talk release, the lock's, the Tune
    /// carrier button's, F12's CW clear and both antenna tuner stops one route
    /// further out. So this scans the whole application tree (Radios, JJFlexWpf
    /// and the VB app; not FlexLib, the tools or the tests) for the primitives
    /// that put an off on the wire (xmit 0, transmit tune 0, cwx clear, and the
    /// vendor calls and setters that send them) and refuses any site that is
    /// not on the list below: inside a <c>ReleaseOwnCarrier</c> write, in one
    /// of the deliberately unconditional safety stops, or a cache fall on a
    /// link that is down. A new route fails here instead of at a checker.
    /// </summary>
    public class OwnReleaseInventoryTests
    {
        /// <summary>The primitives scanned for, by name.</summary>
        internal static readonly (string Name, Regex Pattern)[] Primitives =
        {
            ("SendMoxOff", new Regex(@"\bSendMoxOff\(")),
            ("SendTuneOff", new Regex(@"\bSendTuneOff\(")),
            ("ClearBuffer", new Regex(@"\bClearBuffer\(")),
            ("Mox written false", new Regex(@"\.Mox\s*=\s*(?:false|False)\b")),
            ("TXTune written false", new Regex(@"\.TXTune\s*=\s*(?:false|False)\b")),
            ("raw carrier command", new Regex("\"\\s*(?:xmit|transmit\\s+tune|transmit\\s+set\\s+tune|cwx\\s+clear|cw\\s+key|cw\\s+ptt)\\b")),
            ("vendor CW key call", new Regex(@"\b(?:CWKeyImmediate|CWKey|CWPTT)\(")),
            ("DropCarrierUnconditionally", new Regex(@"\bDropCarrierUnconditionally\(")),
            ("DropCarrier", new Regex(@"\bDropCarrier\(")),
            ("unconditional tune write", new Regex(@"\bunconditional:\s*true\b")),
        };

        /// <summary>
        /// Every allowed site: file, primitive, where it sits, how many, and
        /// why. "own" is a write inside a ReleaseOwnCarrier call (asked about
        /// another station's carrier before, at the transport's admission and
        /// at the bytes, and owed while it refuses). "unconditional" sits
        /// under the in-code reason "Unconditional: a safety stop never asks".
        /// "dead link" sits under "The link is down, so these setters reach no
        /// radio". "in X" names the enclosing member.
        /// </summary>
        internal static readonly (string File, string Primitive, string Where, int Count, string Why)[] Allowed =
        {
            // ── Our own releases, all through ReleaseOwnCarrier ──
            ("Radios/FlexBase.OwnRelease.cs", "SendMoxOff", "own", 1,
                "the Transmit setter's off: push to talk and the lock (PttSafetyController.SetTx), the Transmit button, "
                + "the automatic tuner's latch stop, a voice message's own key, the Fix tool's end and its stop"),
            ("Radios/FlexBase.OwnRelease.cs", "SendTuneOff", "own", 1,
                "the TxTune setter's off: Home's Tune carrier button and hotkey, Check Your Audio's tune key, "
                + "the manual tuner's delayed finish, the tune probe's end"),
            ("Radios/FlexBase.OwnRelease.cs", "ClearBuffer", "own", 1, "StopCW's clear: F12, and the hand key taking over a CW message"),
            ("Radios/FlexBase.PinnedWrites.cs", "SendMoxOff", "own", 1, "a send's own release: voice message, slice send, box send"),
            ("Radios/FlexBase.TeardownUnkey.cs", "SendMoxOff", "own", 1,
                "UnkeyOwnCarrier: the teardown, and push to talk released at a dropped connection or the controller closing"),
            ("Radios/FlexBase.TeardownUnkey.cs", "ClearBuffer", "own", 1, "the teardown's clear of our CW queue"),
            ("Radios/FlexBase.TuneAnswer.cs", "SendTuneOff", "own", 2,
                "the tune off behind a refused tune (and its cache clean-up), and the teardown's tune off"),

            // ── Deliberately unconditional: the safety stops ──
            ("Radios/FlexBase.OwnRelease.cs", "SendMoxOff", "unconditional", 1, "DropCarrierUnconditionally, the safety stops' key off"),
            ("Radios/FlexBase.OwnRelease.cs", "Mox written false", "unconditional", 1, "the same, on a link that took nothing"),
            ("Radios/FlexBase.TuneAnswer.cs", "SendTuneOff", "unconditional", 1, "the safety stops' tune off (EnqueueTuneWrite, unconditional)"),
            ("Radios/FlexBase.TuneAnswer.cs", "TXTune written false", "unconditional", 1, "the same, on a link that took nothing"),
            ("Radios/FlexBase.OwnRelease.cs", "DropCarrierUnconditionally", "in DropCarrierUnconditionally", 1, "its definition"),
            ("Radios/FlexBase.OwnRelease.cs", "unconditional tune write", "in DropCarrierUnconditionally", 1, "its tune half"),
            ("Radios/TransmitKillSwitch.cs", "DropCarrierUnconditionally", "in DropCarrier", 1, "the one caller"),
            ("Radios/TransmitKillSwitch.cs", "DropCarrier", "in DropCarrier", 1, "its definition"),
            ("Radios/TransmitKillSwitch.cs", "DropCarrier", "in Request", 2,
                "the emergency kill: Escape during an armed check, the host's kill, the reflected-power watch's cut"),
            ("JJFlexWpf/PttSafetyController.cs", "DropCarrier", "in KillTransmitNow", 2,
                "the hard kill, and the system-wide push to talk watchdogs"),
            ("JJFlexWpf/PttSafetyController.cs", "DropCarrier", "in DropCarrierNow", 2,
                "the keyboard hook's fault drop and process exit, which cannot wait"),
            ("JJFlexWpf/PttSafetyController.cs", "DropCarrier", "in SetTx", 1,
                "the controller's safety stops: its time limits (HARD KILL) and its reflected-power cut"),

            // ── A cache fall on a link that is down: nothing reaches a radio ──
            ("Radios/FlexBase.OwnRelease.cs", "Mox written false", "dead link", 1, "LetTheCacheFallOnADeadLink"),
            ("Radios/FlexBase.OwnRelease.cs", "TXTune written false", "dead link", 1, "LetTheCacheFallOnADeadLink"),
        };

        [Fact]
        public void Every_command_that_ends_or_clears_a_transmission_of_ours_is_on_the_inventory()
        {
            string root = CaptureMeterSetTests.RepoRoot();
            var found = Scan(root);
            var actual = found.GroupBy(h => (h.File, h.Primitive, h.Where)).ToDictionary(g => g.Key, g => g.ToList());
            var expected = Allowed.ToDictionary(a => (a.File, a.Primitive, a.Where), a => a);

            var problems = new List<string>();
            foreach (var (key, hits) in actual)
            {
                if (!expected.TryGetValue(key, out var allow))
                {
                    foreach (var h in hits)
                        problems.Add("NOT ON THE INVENTORY: " + h.File + ":" + h.Line + " (" + h.Primitive + ", " + h.Where + "): " + h.Text
                            + ". Route it through ReleaseOwnCarrier, or add it to the named list with the reason beside it in code.");
                }
                else if (hits.Count != allow.Count)
                    problems.Add("COUNT CHANGED: " + key.File + " " + key.Primitive + " " + key.Where + ": " + hits.Count + " found, "
                        + allow.Count + " allowed (" + allow.Why + "): " + string.Join("; ", hits.Select(h => h.Line + ": " + h.Text)));
            }
            foreach (var (key, allow) in expected)
                if (!actual.ContainsKey(key))
                    problems.Add("MISSING (the list has rotted, or the scan went blind): " + key.File + " " + key.Primitive + " " + key.Where
                        + " (" + allow.Why + ")");
            Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
        }

        [Fact]
        public void Positive_control_the_scan_sees_each_shape_it_claims_to_see()
        {
            // A new route written each way the scan claims to see, outside any
            // allowed context, and a comment and a doc line that must be ignored.
            string source = string.Join("\n", new[]
            {
                "// radio.Mox = false; in a comment is not a write",
                "/// <c>xmit 0</c> in a doc line is not a write",
                "class X {", "    private void Y() {",
                "    radio.SendMoxOff();",
                "    radio.SendTuneOff();",
                "    cwx.ClearBuffer();",
                "    radio.Mox = false;",
                "    radio.TXTune = false;",
                "    radio.SendCommand(\"xmit 0\");",
                "    radio.SendCommand(\"transmit tune 0\");",
                "    radio.SendCommand(\"cwx clear\");",
                "    radio.CWKeyImmediate(false);",
                "    TransmitKillSwitch.DropCarrier(rig, TransmitKillSwitch.Carrier.Mox);",
                "    rig.DropCarrierUnconditionally(tune: false);",
                "} }",
            });
            var hits = ScanText("Radios/New.cs", source, vb: false);
            var seen = hits.Select(h => h.Primitive).ToHashSet();
            foreach (var (name, _) in Primitives)
                if (name != "unconditional tune write")
                    Assert.Contains(name, seen);
            Assert.All(hits, h => Assert.True(h.Where is "other" or "in Y", h.Where));
            Assert.Equal(3, hits.Count(h => h.Primitive == "raw carrier command"));
            Assert.DoesNotContain(hits, h => h.Line <= 2);

            // The same in VB, which writes False.
            var vbHits = ScanText("New.vb", "' RigControl.Mox = False\nPrivate Sub Y()\n    theRadio.Mox = False\nEnd Sub", vb: true);
            Assert.Single(vbHits);

            // And an allowed shape is placed by its context, not by its file.
            var own = ScanText("Radios/New.cs", "string r = ReleaseOwnCarrier(radio, c, \"x\", null,\n    () => off = WriteOwnOff(radio, r => r.SendMoxOff(), out m),", vb: false);
            Assert.Equal("own", Assert.Single(own).Where);
        }

        [Fact]
        public void The_ordinary_setters_and_StopCW_reach_the_guarded_release()
        {
            // The routes that end at the setters (push to talk, the lock, the
            // Tune carrier button, both tuner stops) rely on these three lines.
            string root = CaptureMeterSetTests.RepoRoot();
            string flexBase = File.ReadAllText(Path.Combine(root, "Radios", "FlexBase.cs"));
            int setter = flexBase.IndexOf("public bool Transmit\n", StringComparison.Ordinal);
            if (setter < 0) setter = flexBase.IndexOf("public bool Transmit\r\n", StringComparison.Ordinal);
            Assert.True(setter > 0, "the Transmit property");
            int end = flexBase.IndexOf("private void EnqueueKeyOn(", setter, StringComparison.Ordinal);
            Assert.True(end > setter);
            Assert.Contains("EnqueueOwnKeyRelease();", flexBase.Substring(setter, end - setter));

            string tune = File.ReadAllText(Path.Combine(root, "Radios", "FlexBase.TuneAnswer.cs"));
            Assert.Contains("else OwnTuneOff(radio, radio.CurrentCommandConnection, what, gen, tuneOffFor, askedAtThisWrite);", tune);

            string main = File.ReadAllText(Path.Combine(root, "Radios", "FlexBase.MainThread.cs"));
            int stop = main.IndexOf("private void stopCW()", StringComparison.Ordinal);
            Assert.True(stop > 0);
            Assert.Contains("ClearOwnCwQueue(", main.Substring(stop, 400));
        }

        internal sealed record Hit(string File, int Line, string Primitive, string Where, string Text);

        internal static List<Hit> Scan(string root)
        {
            var hits = new List<Hit>();
            foreach (string path in Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories))
            {
                bool cs = path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase);
                bool vb = path.EndsWith(".vb", StringComparison.OrdinalIgnoreCase);
                if (!cs && !vb) continue;
                string rel = Path.GetRelativePath(root, path).Replace('\\', '/');
                if (Excluded(rel)) continue;
                hits.AddRange(ScanText(rel, File.ReadAllText(path), vb));
            }
            return hits;
        }

        private static bool Excluded(string rel)
        {
            string first = rel.Split('/')[0];
            if (first is "FlexLib_API" or "tools" or "build-native" or "packages" or "bin" or "obj" or ".git" or ".vs") return true;
            if (first.EndsWith(".Tests", StringComparison.Ordinal) || first.StartsWith("flexlib", StringComparison.OrdinalIgnoreCase)) return true;
            return rel.Contains("/bin/", StringComparison.Ordinal) || rel.Contains("/obj/", StringComparison.Ordinal);
        }

        private static readonly Regex Member = new(
            @"^\s*(?:(?:public|private|internal|protected|static|virtual|override|async|sealed|partial|unsafe|new|extern)\s+)+[^=;(]*?\b(\w+)\s*\(");
        private static readonly Regex VbMember = new(@"^\s*(?:(?:Public|Private|Friend|Protected|Shared|Overrides|Overridable)\s+)*(?:Sub|Function)\s+(\w+)");

        internal static List<Hit> ScanText(string rel, string text, bool vb)
        {
            var hits = new List<Hit>();
            string[] lines = text.Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string code = CodeOf(lines[i], vb);
                if (code.Length == 0) continue;
                foreach (var (name, pattern) in Primitives)
                {
                    if (!pattern.IsMatch(code)) continue;
                    hits.Add(new Hit(rel, i + 1, name, WhereFor(name, lines, i, vb), lines[i].Trim()));
                }
            }
            return hits;
        }

        /// <summary>The code on a line, without a comment; empty for a comment line.</summary>
        private static string CodeOf(string line, bool vb)
        {
            string t = line.TrimStart();
            if (vb)
            {
                if (t.StartsWith("'", StringComparison.Ordinal) || t.StartsWith("REM ", StringComparison.OrdinalIgnoreCase)) return "";
                return line;
            }
            if (t.StartsWith("//", StringComparison.Ordinal) || t.StartsWith("*", StringComparison.Ordinal)
                || t.StartsWith("/*", StringComparison.Ordinal)) return "";
            // A trailing comment, when the // is not inside a string.
            int at = line.IndexOf("//", StringComparison.Ordinal);
            while (at >= 0)
            {
                if (line.Substring(0, at).Count(c => c == '"') % 2 == 0) return line.Substring(0, at);
                at = line.IndexOf("//", at + 2, StringComparison.Ordinal);
            }
            return line;
        }

        private static string WhereFor(string primitive, string[] lines, int i, bool vb)
        {
            if (primitive is "DropCarrier" or "DropCarrierUnconditionally" or "unconditional tune write")
                return "in " + EnclosingMember(lines, i, vb);
            if (Above(lines, i, 3, "ReleaseOwnCarrier(")) return "own";
            if (Above(lines, i, 3, "Unconditional: a safety stop never asks")) return "unconditional";
            if (Above(lines, i, 2, "The link is down, so these setters reach no radio")) return "dead link";
            return "other";
        }

        private static bool Above(string[] lines, int i, int span, string marker)
        {
            for (int k = i; k >= 0 && k >= i - span; k--)
                if (lines[k].Contains(marker, StringComparison.Ordinal)) return true;
            return false;
        }

        private static string EnclosingMember(string[] lines, int i, bool vb)
        {
            for (int k = i; k >= 0; k--)
            {
                var m = (vb ? VbMember : Member).Match(lines[k]);
                if (m.Success) return m.Groups[1].Value;
            }
            return "?";
        }
    }
}
