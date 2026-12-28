using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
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
    /// not on the list below: inside the write of a <c>ReleaseOwnCarrier</c>
    /// call, in one of the deliberately unconditional safety stops, or a cache
    /// fall on a link that is down. A new route fails here instead of at a
    /// checker.
    /// </summary>
    /// <remarks>
    /// <para><b>What the scan reads (repair round 9).</b> Round 8's scan read
    /// one line at a time and placed a site by the words near it, and Codex's
    /// re-check showed five ordinary shapes passing it: <c>"transmit " +
    /// "tune 0"</c>, a call with a space before its bracket, the key's setter
    /// written <c>false</c> through a local, a VB spelling in another case, and
    /// an off on the line after a COMPLETED <c>ReleaseOwnCarrier</c> call,
    /// which proximity credited to that call. So each file is now lexed: its
    /// comments are dropped; its string literals are read whole, with
    /// adjacent literals joined by <c>+</c> (or <c>&amp;</c> in VB, across line
    /// continuations) folded into one command; names are matched with any
    /// spacing, across lines, and case-insensitively in VB; the key's and the
    /// tune's setters count as an off for anything written to them except
    /// <c>true</c>; a site is "own" only when it lies inside the WRITE argument
    /// of a <c>ReleaseOwnCarrier</c> call, found by matching its brackets; a
    /// safety stop's or a dead link's reason counts only on the site's own line
    /// or in the comment lines directly above it; and a site's member is the
    /// C# method, accessor-bearing property or expression-bodied member,
    /// declared with at least one modifier, whose body contains it (in VB, the
    /// nearest Sub or Function above it). Since repair round 10 the write
    /// argument is bound as the compiler binds it: by name, or by its
    /// position whatever is named before it.</para>
    /// <para><b>What it cannot see, and does not claim to.</b> A command built
    /// from a variable, a format, an interpolation hole or a method
    /// (<c>"transmit " + what</c>, <c>string.Format</c>, <c>$"{verb} 0"</c>,
    /// <c>string.Concat</c>): only literal text is read, so the command's
    /// leading words must be literal. The setters written by reflection, by
    /// an object initialiser, through <c>ref</c> or by tuple assignment. A
    /// primitive reached through a delegate or method of another name declared
    /// outside the scanned tree. A raw string literal's interpolation holes
    /// (read as text). In VB, FlexLib's <c>TXTune</c> and our guarded
    /// <c>TxTune</c> are the same name, and a comparison
    /// <c>If radio.Mox = False</c> reads as a write: both flagged, so a VB site
    /// must be rewritten or listed, never missed. And in C#, a comma inside a
    /// generic type written between a call's brackets with no bracket of its
    /// own can shift which argument is read as the write; that fails loudly
    /// (the site reads "other"), never silently.</para>
    /// <para><b>And three contrived shapes it does not catch (repair round 10,
    /// Codex's re-check of round 9), each pinned by a test below so this list
    /// cannot claim less than the truth.</b> A literal behind its own brackets
    /// (<c>"trans" + ("mit tune 0")</c>): only literals joined directly by
    /// <c>+</c> are folded. A Unicode escape in a C# literal
    /// (<c>"\u0078mit 0"</c>): escapes other than <c>\n</c>, <c>\t</c>,
    /// <c>\r</c> and <c>\0</c> are read as the character after the
    /// backslash. And a lambda nested inside the write argument and stored for
    /// later (<c>() =&gt; later = () =&gt; radio.SendMoxOff()</c>): the site lies
    /// inside the write's text, so it reads "own", although it would run
    /// after the guard had returned. No ordinary code writes these, and none
    /// is in the tree. Member naming is likewise only as good as the
    /// declarations it recognises: a site in a local function declared with
    /// no modifier is named for the method around it, and one in a field
    /// initialiser is named "?".</para>
    /// </remarks>
    public class OwnReleaseInventoryTests
    {
        /// <summary>The leading words of a raw carrier command, matched against folded literal text in any case.</summary>
        private static readonly Regex RawCommand = new(
            @"^\s*(?:xmit|transmit\s+tune|transmit\s+set\s+tune|cwx\s+clear|cw\s+key|cw\s+ptt)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>
        /// The primitives scanned for, by name, matched against a file's code
        /// with its comments and literal text removed. "raw carrier command" is
        /// matched against literal text instead (<see cref="RawCommand"/>).
        /// </summary>
        internal static readonly (string Name, string Pattern)[] Primitives =
        {
            ("SendMoxOff", @"\bSendMoxOff\b"),
            ("SendTuneOff", @"\bSendTuneOff\b"),
            ("ClearBuffer", @"\bClearBuffer\b"),
            // Anything but true written to the setter: false, a local, a call.
            ("Mox written false", @"\.\s*Mox\s*(?:=(?![=>])(?!\s*true\b)|[|&^]=)"),
            ("TXTune written false", @"\.\s*TXTune\s*(?:=(?![=>])(?!\s*true\b)|[|&^]=)"),
            ("raw carrier command", ""),
            ("vendor CW key call", @"\b(?:CWKeyImmediate|CWKey|CWPTT)\b"),
            ("DropCarrierUnconditionally", @"\bDropCarrierUnconditionally\b"),
            ("DropCarrier", @"\bDropCarrier\b"),
            ("unconditional tune write", @"\bunconditional\s*:\s*true\b"),
        };

        private const string UnconditionalReason = "Unconditional: a safety stop never asks";
        private const string DeadLinkReason = "The link is down, so these setters reach no radio";

        /// <summary>
        /// Every allowed site: file, primitive, where it sits, how many, and
        /// why. "own" is a write inside a ReleaseOwnCarrier call's write
        /// argument (asked about another station's carrier before, at the
        /// transport's admission and at the bytes, and owed while it refuses).
        /// "unconditional in X" carries the in-code reason "Unconditional: a
        /// safety stop never asks" on its line or directly above it, in member
        /// X. "dead link in X" carries "The link is down, so these setters
        /// reach no radio" the same way. "in X" names the member whose body
        /// holds the site.
        /// </summary>
        internal static readonly (string File, string Primitive, string Where, int Count, string Why)[] Allowed =
        {
            // ── Our own releases, all through ReleaseOwnCarrier ──
            ("Radios/FlexBase.OwnRelease.cs", "SendMoxOff", "own", 1,
                "the Transmit setter's off: push to talk and the lock (PttSafetyController.SetTx), the Transmit button, "
                + "the automatic tuner's latch stop, a voice message's own key, the Fix tool's end and its stop"),
            ("Radios/FlexBase.OwnRelease.cs", "SendTuneOff", "own", 1,
                "the TxTune setter's off: Home's Tune carrier button and hotkey, Check Your Audio's tune key, "
                + "the manual tuner's delayed finish, the tune probe's end; and a stranded key's automatic unkey (#1452 J1), "
                + "which asks its own question at the write, the admission and the bytes and is never owed"),
            ("Radios/FlexBase.OwnRelease.cs", "ClearBuffer", "own", 1, "StopCW's clear: F12, and the hand key taking over a CW message"),
            ("Radios/FlexBase.PinnedWrites.cs", "SendMoxOff", "own", 2,
                "a send's own release: voice message, slice send, box send; and one that failed as it began letting go of its own key alone (#1567)"),
            ("Radios/FlexBase.TeardownUnkey.cs", "SendMoxOff", "own", 1,
                "UnkeyOwnCarrier: the teardown, and push to talk released at a dropped connection or the controller closing"),
            ("Radios/FlexBase.TeardownUnkey.cs", "ClearBuffer", "own", 1, "the teardown's clear of our CW queue"),
            ("Radios/FlexBase.TuneAnswer.cs", "SendTuneOff", "own", 2,
                "the tune off behind a refused tune (and its cache clean-up), and the teardown's tune off"),

            // ── Deliberately unconditional: the safety stops ──
            ("Radios/FlexBase.OwnRelease.cs", "SendMoxOff", "unconditional in DropCarrierUnconditionally", 1, "the safety stops' key off"),
            ("Radios/FlexBase.OwnRelease.cs", "Mox written false", "unconditional in DropCarrierUnconditionally", 1, "the same, on a link that took nothing"),
            ("Radios/FlexBase.TuneAnswer.cs", "SendTuneOff", "unconditional in EnqueueTuneWrite", 1, "the safety stops' tune off (unconditional: true)"),
            ("Radios/FlexBase.TuneAnswer.cs", "TXTune written false", "unconditional in EnqueueTuneWrite", 1, "the same, on a link that took nothing"),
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
            ("JJFlexWpf/PttSafetyController.cs", "DropCarrier", "in SetTx", 2,
                "the controller's safety stops: its time limits (HARD KILL) and its reflected-power cut, "
                + "each dropping the key and then the tune carrier (#1492)"),

            // ── A key-ON the scan reads because it is a literal "xmit" ──
            ("Radios/FlexBase.cs", "raw carrier command", "other", 1,
                "an Audio Check's own key-ON, xmit 1 under its power claim's authority (#1444, repair round fourteen; "
                + "listed at the merge of Sprint 49 into main): a carrier start, not a release"),

            // ── A cache fall on a link that is down: nothing reaches a radio ──
            ("Radios/FlexBase.OwnRelease.cs", "Mox written false", "dead link in LetTheCacheFallOnADeadLink", 1, "the key's cache"),
            ("Radios/FlexBase.OwnRelease.cs", "TXTune written false", "dead link in LetTheCacheFallOnADeadLink", 1, "the tune's cache"),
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

        /// <summary>
        /// The inventory's one raw carrier command in FlexBase.cs, narrowed by
        /// command and site (Sprint 49 main merge repair 1, Codex's merge check):
        /// its allowance is keyed by file, primitive, "other" and a count of one,
        /// so a release written in its place (an <c>xmit 0</c>) would pass the
        /// inventory alone. Null when <paramref name="source"/> holds exactly the
        /// check's own key-ON, <c>"xmit 1"</c>, sent with the check's reply
        /// directly under its power claim's authority; otherwise what differs.
        /// </summary>
        private static string? ChecksKeyOnSiteProblem(string source)
        {
            var lines = source.Replace("\r\n", "\n").Split('\n');
            var hits = ScanText("Radios/FlexBase.cs", source, vb: false)
                .Where(h => h.Primitive == "raw carrier command" && h.Where == "other").ToList();
            if (hits.Count != 1) return hits.Count + " raw carrier commands outside a guard: "
                + string.Join("; ", hits.Select(h => h.Line + ": " + h.Text));
            var hit = hits[0];
            if (hit.Text != "keyedOn.SendReplyCommand(CheckKeyReply(what, key), \"xmit 1\");")
                return "not the check's own key-ON: " + hit.Line + ": " + hit.Text;
            if (hit.Line < 2 || lines[hit.Line - 2].Trim() != "using (CommandWriteAuthority.Grant(powerClaim))")
                return "not under the check's power claim's authority: " + hit.Line + ": " + hit.Text;
            return null;
        }

        [Fact]
        public void The_one_raw_carrier_command_allowed_in_FlexBase_is_the_checks_own_key_on()
        {
            string source = File.ReadAllText(Path.Combine(CaptureMeterSetTests.RepoRoot(), "Radios", "FlexBase.cs"));
            Assert.Null(ChecksKeyOnSiteProblem(source));
            // Positive controls: a release in its place, and the key-ON moved out
            // from under the claim's authority, are both refused.
            Assert.NotNull(ChecksKeyOnSiteProblem(source.Replace("CheckKeyReply(what, key), \"xmit 1\")", "CheckKeyReply(what, key), \"xmit 0\")")));
            Assert.NotNull(ChecksKeyOnSiteProblem(source.Replace("using (CommandWriteAuthority.Grant(powerClaim))", "using (CommandWriteAuthority.Grant(null))")));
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
            var own = ScanText("Radios/New.cs", "string r = ReleaseOwnCarrier(radio, c, \"x\", null,\n    () => off = WriteOwnOff(radio, r => r.SendMoxOff(), out m));", vb: false);
            Assert.Equal("own", Assert.Single(own).Where);
        }

        // ── Repair round 9: Codex's five shapes, each unguarded and guarded ──

        private static Hit OneHit(string source, bool vb = false) =>
            Assert.Single(ScanText(vb ? "New.vb" : "Radios/New.cs", source, vb));

        private static string Guarded(string write) =>
            "string r = ReleaseOwnCarrier(radio, c, \"x\", null,\n    () => " + write + ");";

        [Theory]
        [InlineData("radio.SendCommand(\"transmit \" + \"tune 0\");")]
        [InlineData("radio.SendCommand(\"transmit\" +\n    \" tune 0\");")]
        [InlineData("radio.SendCommand(@\"cwx \" + \"clear\");")]
        [InlineData("radio.SendCommand($\"xmit {(on ? 1 : 0)}\");")]
        [InlineData("radio.SendCommand(\"Note: \" + \"xmit 0\");")]
        [InlineData("radio.SendCommand(\"XMIT 0\");")]
        public void A_command_folded_from_literals_is_seen_and_placed_by_its_guard(string call)
        {
            var bare = OneHit(call);
            Assert.Equal(("raw carrier command", "other"), (bare.Primitive, bare.Where));
            var guarded = OneHit(Guarded(call.TrimEnd(';')));
            Assert.Equal(("raw carrier command", "own"), (guarded.Primitive, guarded.Where));
        }

        [Fact]
        public void A_vb_command_folded_across_a_line_continuation_is_seen()
        {
            var hit = OneHit("Private Sub Y()\n    theRadio.SendCommand(\"transmit \" & _\n        \"tune 0\")\nEnd Sub", vb: true);
            Assert.Equal(("raw carrier command", "other"), (hit.Primitive, hit.Where));
            // Control: text that is not a command, folded the same way, is not.
            Assert.Empty(ScanText("New.vb", "Private Sub Y()\n    Say(\"transmit \" & _\n        \"power\")\nEnd Sub", vb: true));
        }

        [Fact]
        public void A_command_whose_words_come_from_a_variable_is_not_claimed()
        {
            // The documented limit, pinned so the comment and the scan agree.
            Assert.Empty(ScanText("Radios/New.cs", "radio.SendCommand(\"transmit \" + what + \" 0\");", vb: false));
        }

        [Theory]
        [InlineData("radio.SendMoxOff ();", "SendMoxOff")]
        [InlineData("radio . SendTuneOff();", "SendTuneOff")]
        [InlineData("radio\n    .SendMoxOff\n    ();", "SendMoxOff")]
        [InlineData("cwx?.ClearBuffer ( );", "ClearBuffer")]
        [InlineData("Func<bool> f = radio.SendMoxOff;", "SendMoxOff")]
        [InlineData("radio.CWKey (false, ts);", "vendor CW key call")]
        public void A_spaced_or_unbracketed_call_is_seen_and_placed_by_its_guard(string call, string primitive)
        {
            var bare = OneHit(call);
            Assert.Equal((primitive, "other"), (bare.Primitive, bare.Where));
            var guarded = OneHit(Guarded("{ " + call + " }"));
            Assert.Equal((primitive, "own"), (guarded.Primitive, guarded.Where));
        }

        [Theory]
        [InlineData("bool off = false;\nradio.Mox = off;", "Mox written false")]
        [InlineData("radio.Mox = !on;", "Mox written false")]
        [InlineData("radio.Mox=Stopped();", "Mox written false")]
        [InlineData("radio . TXTune = keep;", "TXTune written false")]
        [InlineData("radio.TXTune &= keep;", "TXTune written false")]
        public void The_setters_written_anything_but_true_are_seen_and_placed_by_their_guard(string write, string primitive)
        {
            var bare = OneHit(write);
            Assert.Equal((primitive, "other"), (bare.Primitive, bare.Where));
            var guarded = OneHit(Guarded("{ " + write + " }"));
            Assert.Equal((primitive, "own"), (guarded.Primitive, guarded.Where));
        }

        [Fact]
        public void Control_the_setters_written_true_or_compared_are_not_an_off()
        {
            Assert.Empty(ScanText("Radios/New.cs", "radio.Mox = true;\nradio.TXTune = true;\nif (radio.Mox == false) x();\nif (radio.TXTune != on) y();\nrig.TxTune = false;", vb: false));
        }

        [Theory]
        [InlineData("theRadio.sendmoxoff()", "SendMoxOff")]
        [InlineData("theRadio.SENDTUNEOFF()", "SendTuneOff")]
        [InlineData("theradio.mox = false", "Mox written false")]
        [InlineData("theRadio.MOX = off", "Mox written false")]
        [InlineData("theRadio.txtune = False", "TXTune written false")]
        [InlineData("cwx.clearbuffer()", "ClearBuffer")]
        [InlineData("theRadio.SendCommand(\"Xmit 0\")", "raw carrier command")]
        [InlineData("TransmitKillSwitch.dropcarrier(rig, c)", "DropCarrier")]
        public void A_vb_spelling_in_any_case_is_seen(string statement, string primitive)
        {
            var hit = OneHit("Private Sub Y()\n    " + statement + "\nEnd Sub", vb: true);
            Assert.Equal(primitive, hit.Primitive);
            Assert.True(hit.Where is "other" or "in Y", hit.Where);
            // Control: the same in a VB comment, or a REM line, is not.
            Assert.Empty(ScanText("New.vb", "Private Sub Y()\n    ' " + statement + "\n    REM " + statement + "\nEnd Sub", vb: true));
        }

        [Fact]
        public void An_off_after_a_completed_release_call_is_not_credited_to_it()
        {
            string source = string.Join("\n", new[]
            {
                "string r = ReleaseOwnCarrier(radio, c, \"x\", null,",
                "    () => off = WriteOwnOff(radio, r => r.SendMoxOff(), out m));",
                "radio.SendMoxOff();",
                "radio.TXTune = false;",
            });
            var hits = ScanText("Radios/New.cs", source, vb: false);
            Assert.Equal(new[] { "own", "other", "other" }, hits.OrderBy(h => h.Line).Select(h => h.Where).ToArray());
        }

        [Fact]
        public void Only_the_write_argument_of_a_release_call_is_own()
        {
            // The question asked before (the fourth argument) and the again
            // and still-owed hooks are not the guarded write.
            string source = string.Join("\n", new[]
            {
                "string r = ReleaseOwnCarrier(radio, c, \"x\", () => { radio.SendMoxOff(); return null; },",
                "    () => off = WriteOwnOff(radio, r => r.SendTuneOff(), out m),",
                "    stillOwed: () => { cwx.ClearBuffer(); return true; },",
                "    again: () => radio.Mox = false);",
                "string s = ReleaseOwnCarrier(radio, c, \"x\", null, write: () => radio.SendCommand(\"cwx clear\"), stillOwed: () => true);",
            });
            var hits = ScanText("Radios/New.cs", source, vb: false).ToDictionary(h => h.Primitive, h => h.Where);
            Assert.Equal("other", hits["SendMoxOff"]);
            Assert.Equal("own", hits["SendTuneOff"]);
            Assert.Equal("other", hits["ClearBuffer"]);
            Assert.Equal("other", hits["Mox written false"]);
            Assert.Equal("own", hits["raw carrier command"]);
        }

        [Fact]
        public void A_safety_stop_reason_counts_only_directly_above_or_beside_its_site()
        {
            string source = string.Join("\n", new[]
            {
                "class X {",
                "    private void Y() {",
                "        // " + UnconditionalReason + " whose carrier it is.",
                "        radio.SendMoxOff();",
                "        radio.Mox = false; // " + UnconditionalReason + ".",
                "        // " + UnconditionalReason + ".",
                "        x = 1;",
                "        radio.SendTuneOff();",
                "        // " + UnconditionalReason + ".",
                "",
                "        radio.TXTune = false;",
                "    }",
                "}",
            });
            var hits = ScanText("Radios/New.cs", source, vb: false).OrderBy(h => h.Line).Select(h => h.Where).ToArray();
            Assert.Equal(new[] { "unconditional in Y", "unconditional in Y", "other", "other" }, hits);
        }

        [Fact]
        public void A_site_belongs_to_the_member_whose_body_holds_it()
        {
            string source = string.Join("\n", new[]
            {
                "class X {",
                "    private void A()",
                "    {",
                "        Nothing();",
                "    }",
                "    public bool P",
                "    {",
                "        set { TransmitKillSwitch.DropCarrier(rig, c); }",
                "    }",
                "    private void B() => TransmitKillSwitch.DropCarrier(rig, c);",
                "}",
            });
            var hits = ScanText("Radios/New.cs", source, vb: false).OrderBy(h => h.Line).Select(h => h.Where).ToArray();
            Assert.Equal(new[] { "in ?", "in B" }, hits);   // round 8 read the first as "in A"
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
            // A Stop on a strand keeps the connection it was asked on (#1452 repair round 9).
            Assert.Contains("else OwnTuneOff(radio, stopOnAStrand ? connection : radio.CurrentCommandConnection, what, gen, tuneOffFor, askedAtThisWrite, stopOnAStrand: stopOnAStrand);", tune);

            string main = File.ReadAllText(Path.Combine(root, "Radios", "FlexBase.MainThread.cs"));
            int stop = main.IndexOf("private void stopCW()", StringComparison.Ordinal);
            Assert.True(stop > 0);
            Assert.Contains("ClearOwnCwQueue(", main.Substring(stop, 400));
        }

        // ── Repair round 10: the write argument by its true position, and the stated limits pinned ──

        [Fact]
        public void A_named_argument_in_its_position_does_not_shift_which_argument_is_the_write()
        {
            // Codex's re-check of round 9: the first argument named in its own
            // position, the write argument left empty, and the off moved into
            // the still-owed callback (the sixth argument), which runs outside
            // the guard. Round 9 counted only the unnamed arguments and read
            // the sixth as the write.
            string moved = string.Join("\n", new[]
            {
                "string r = ReleaseOwnCarrier(radio: radio, c, \"x\", null,",
                "    () => { },",
                "    () => { off = WriteOwnOff(radio, r => r.SendMoxOff(), out m); return true; });",
            });
            Assert.Equal("other", OneHit(moved).Where);

            // Controls: the same call with the off in the fifth position, and
            // with the write named after named arguments, is the guarded write.
            string inPlace = string.Join("\n", new[]
            {
                "string r = ReleaseOwnCarrier(radio: radio, c, \"x\", null,",
                "    () => off = WriteOwnOff(radio, r => r.SendMoxOff(), out m),",
                "    () => true);",
            });
            Assert.Equal("own", OneHit(inPlace).Where);
            string allNamed = "string r = ReleaseOwnCarrier(radio: radio, connection: c, what: \"x\", before: null,"
                + " stillOwed: () => true, write: () => radio.SendMoxOff());";
            Assert.Equal("own", OneHit(allNamed).Where);
            // And a qualified name in the fifth position is not mistaken for a named argument.
            Assert.Equal("own", OneHit("string r = ReleaseOwnCarrier(radio, c, \"x\", null, global::Radios.Off.Send(radio.SendMoxOff));").Where);
        }

        [Fact]
        public void A_vb_named_argument_binds_by_name_and_a_positional_one_by_its_place()
        {
            string named = "Private Sub Y()\n    ReleaseOwnCarrier(radio:=radio, c, \"x\", Nothing, Sub() Nothing(), Function() theRadio.SendMoxOff())\nEnd Sub";
            Assert.Equal("other", OneHit(named, vb: true).Where);
            string write = "Private Sub Y()\n    ReleaseOwnCarrier(radio, c, \"x\", Nothing, stillOwed:=Function() True, write:=Sub() theRadio.SendMoxOff())\nEnd Sub";
            Assert.Equal("own", OneHit(write, vb: true).Where);
        }

        [Fact]
        public void The_stated_limits_are_what_the_scan_does()
        {
            // Pinned so the comment above claims no more than the scan
            // catches: each of these is a real off the scan does not see, or
            // credits wrongly. If one starts failing, the scan has learned the
            // shape: move it out of the limits in the comment.
            Assert.Empty(ScanText("Radios/New.cs", "radio.SendCommand(\"trans\" + (\"mit tune 0\"));", vb: false));
            Assert.Empty(ScanText("Radios/New.cs", "radio.SendCommand(\"\\u0078mit 0\");", vb: false));
            Assert.Equal("own", OneHit(Guarded("{ later = () => radio.SendMoxOff(); }")).Where);

            // Member naming: a modifierless local function is named for its
            // outer method, and a field initialiser for no member.
            string local = "class X {\n    private void Y() {\n        void Local() { TransmitKillSwitch.DropCarrier(rig, c); }\n    }\n}";
            Assert.Equal("in Y", OneHit(local).Where);
            Assert.Equal("in ?", OneHit("class X {\n    private static readonly Action A = () => TransmitKillSwitch.DropCarrier(rig, c);\n}").Where);

            // Controls: the same offs in the spellings the scan does read.
            Assert.Equal("other", OneHit("radio.SendCommand(\"trans\" + \"mit tune 0\");").Where);
            Assert.Equal("other", OneHit("radio.SendCommand(\"xmit 0\");").Where);
            Assert.Equal("other", OneHit("later = () => radio.SendMoxOff();").Where);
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

        // ── The scan ──

        internal static List<Hit> ScanText(string rel, string text, bool vb)
        {
            text = text.Replace("\r\n", "\n");
            var src = vb ? Lexed.Vb(text) : Lexed.CSharp(text);
            var options = RegexOptions.CultureInvariant | (vb ? RegexOptions.IgnoreCase : RegexOptions.None);
            var members = vb ? null : MemberExtents(src.Structure);
            var writes = WriteArguments(src.Structure, vb);
            var found = new List<(int At, string Name)>();
            foreach (var (name, pattern) in Primitives)
            {
                if (name == "raw carrier command") continue;
                foreach (Match m in Regex.Matches(src.Structure, pattern, options))
                    found.Add((m.Index, name));
            }
            foreach (int at in RawCommandSites(src, vb))
                found.Add((at, "raw carrier command"));

            var hits = new List<Hit>();
            foreach (var (at, name) in found.OrderBy(f => f.At))
            {
                int line = src.LineOf(at);
                hits.Add(new Hit(rel, line + 1, name, WhereFor(name, at, line, src, writes, members, vb), src.Lines[line].Trim()));
            }
            return hits;
        }

        private static string WhereFor(string primitive, int at, int line, Lexed src, List<(int From, int To)> writes,
            List<(int From, int To, string Name)>? members, bool vb)
        {
            string member = vb ? VbMemberAbove(src.Lines, line) : Innermost(members!, at);
            if (primitive is "DropCarrier" or "DropCarrierUnconditionally" or "unconditional tune write")
                return "in " + member;
            if (writes.Any(w => at >= w.From && at < w.To)) return "own";
            if (ReasonAt(src, line, UnconditionalReason)) return "unconditional in " + member;
            if (ReasonAt(src, line, DeadLinkReason)) return "dead link in " + member;
            return "other";
        }

        /// <summary>The reason in a comment on the site's own line, or in the unbroken comment lines directly above it.</summary>
        private static bool ReasonAt(Lexed src, int line, string reason)
        {
            if (src.Lines[line].Contains(reason, StringComparison.Ordinal) && !src.CodeLines[line].Contains(reason, StringComparison.Ordinal))
                return true;
            for (int k = line - 1; k >= 0; k--)
            {
                bool commentOnly = src.CodeLines[k].Trim().Length == 0 && src.Lines[k].Trim().Length > 0;
                if (!commentOnly) return false;
                if (src.Lines[k].Contains(reason, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        /// <summary>Where each raw command begins: a literal, or a run of literals joined by + (or &amp; in VB), whose folded text starts with a command's words.</summary>
        private static IEnumerable<int> RawCommandSites(Lexed src, bool vb)
        {
            var join = vb ? new Regex(@"^(?:\s|(?<=\s)_(?=\s))*[&+](?:\s|(?<=\s)_(?=\s))*$") : new Regex(@"^\s*\+\s*$");
            var lits = src.Literals;
            int i = 0;
            while (i < lits.Count)
            {
                int j = i;
                while (j + 1 < lits.Count && lits[j + 1].Start >= lits[j].End && join.IsMatch(src.Structure.Substring(lits[j].End, lits[j + 1].Start - lits[j].End))) j++;
                for (int k = i; k <= j; k++)
                {
                    var folded = new StringBuilder();
                    for (int n = k; n <= j; n++) folded.Append(lits[n].Value);
                    if (RawCommand.IsMatch(folded.ToString())) { yield return lits[k].Start; break; }
                }
                i = j + 1;
            }
        }

        /// <summary>
        /// The extent of the write argument of every ReleaseOwnCarrier call,
        /// bound as the compiler binds it (repair round 10): an argument named
        /// <c>write</c> (C# <c>write:</c>, VB <c>write:=</c>), or the argument
        /// IN THE FIFTH POSITION when it is not named. A positional argument is
        /// bound by its position whatever comes before it, and a named argument
        /// still occupies its position: C# and VB both accept a named argument
        /// in its own position followed by positional ones
        /// (<c>radio: radio, c, ...</c>). Round 9 counted only the unnamed
        /// arguments, so that call shifted the count by one and read the sixth
        /// argument, the still-owed callback, as the write.
        /// </summary>
        private static List<(int From, int To)> WriteArguments(string structure, bool vb)
        {
            var result = new List<(int, int)>();
            var options = RegexOptions.CultureInvariant | (vb ? RegexOptions.IgnoreCase : RegexOptions.None);
            foreach (Match m in Regex.Matches(structure, @"\bReleaseOwnCarrier\s*\(", options))
            {
                int open = m.Index + m.Length - 1;
                int close = Matching(structure, open);
                if (close < 0) continue;
                var args = new List<(int From, int To)>();
                int depth = 0, from = open + 1;
                for (int p = open + 1; p < close; p++)
                {
                    char c = structure[p];
                    if (c is '(' or '[' or '{') depth++;
                    else if (c is ')' or ']' or '}') depth--;
                    else if (c == ',' && depth == 0) { args.Add((from, p)); from = p + 1; }
                }
                args.Add((from, close));
                // C#'s "name:" (not "::" or a "global::" alias); VB's "name:=".
                var named = vb ? new Regex(@"^\s*\[?(\w+)\]?\s*:=", options) : new Regex(@"^\s*@?(\w+)\s*:(?![:=])", options);
                (int, int)? write = null;
                for (int index = 0; index < args.Count; index++)
                {
                    var a = args[index];
                    var n = named.Match(structure.Substring(a.From, a.To - a.From));
                    if (n.Success)
                    {
                        if (string.Equals(n.Groups[1].Value, "write", vb ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)) write = a;
                        continue;
                    }
                    if (index == 4) write ??= a;
                }
                if (write is { } w) result.Add(w);
            }
            return result;
        }

        private static int Matching(string s, int open)
        {
            char o = s[open], c = o == '(' ? ')' : o == '[' ? ']' : '}';
            int depth = 0;
            for (int p = open; p < s.Length; p++)
            {
                if (s[p] == o) depth++;
                else if (s[p] == c && --depth == 0) return p;
            }
            return -1;
        }

        private static readonly Regex Member = new(
            @"^[ \t]*(?:(?:public|private|internal|protected|static|virtual|override|async|sealed|partial|unsafe|extern)\s+)+[^=;(\n]*?\b(\w+)\s*\(",
            RegexOptions.Multiline);
        private static readonly Regex VbMember = new(@"^\s*(?:(?:Public|Private|Friend|Protected|Shared|Overrides|Overridable)\s+)*(?:Sub|Function)\s+(\w+)",
            RegexOptions.IgnoreCase);

        /// <summary>Every C# member with a body, from its declaration to the end of its body (braces, or => to the semicolon).</summary>
        private static List<(int From, int To, string Name)> MemberExtents(string s)
        {
            var result = new List<(int, int, string)>();
            foreach (Match m in Member.Matches(s))
            {
                int close = Matching(s, m.Index + m.Length - 1);
                if (close < 0) continue;
                for (int p = close + 1; p < s.Length; p++)
                {
                    if (s[p] == '{')
                    {
                        int end = Matching(s, p);
                        if (end > 0) result.Add((m.Index, end + 1, m.Groups[1].Value));
                        break;
                    }
                    if (s[p] == '=' && p + 1 < s.Length && s[p + 1] == '>')
                    {
                        int depth = 0, q = p + 2;
                        for (; q < s.Length; q++)
                        {
                            if (s[q] is '(' or '[' or '{') depth++;
                            else if (s[q] is ')' or ']' or '}') depth--;
                            else if (s[q] == ';' && depth == 0) break;
                        }
                        result.Add((m.Index, q + 1, m.Groups[1].Value));
                        break;
                    }
                    if (s[p] == ';') break;
                }
            }
            return result;
        }

        private static string Innermost(List<(int From, int To, string Name)> members, int at)
        {
            string name = "?";
            int best = -1;
            foreach (var (from, to, n) in members)
                if (at >= from && at < to && from > best) { best = from; name = n; }
            return name;
        }

        /// <summary>VB: the nearest Sub or Function declared above. Reporting only; no VB site is allowed by member.</summary>
        private static string VbMemberAbove(string[] lines, int line)
        {
            for (int k = line; k >= 0; k--)
            {
                var m = VbMember.Match(lines[k]);
                if (m.Success) return m.Groups[1].Value;
            }
            return "?";
        }

        /// <summary>
        /// A file lexed: <see cref="Code"/> is the text with comments blanked,
        /// <see cref="Structure"/> also has literal text blanked (quotes kept,
        /// interpolation holes kept as code), and <see cref="Literals"/> holds
        /// every literal's text, a hole read as a NUL. Same length and line
        /// breaks as the text throughout.
        /// </summary>
        internal sealed class Lexed
        {
            public string Code = "", Structure = "";
            public string[] Lines = Array.Empty<string>(), CodeLines = Array.Empty<string>();
            public readonly List<(int Start, int End, string Value)> Literals = new();
            private int[] _lineStarts = Array.Empty<int>();

            private readonly string _t;
            private readonly char[] _code, _st;
            private Lexed(string t) { _t = t; _code = t.ToCharArray(); _st = t.ToCharArray(); }

            public int LineOf(int at)
            {
                int i = Array.BinarySearch(_lineStarts, at);
                return i >= 0 ? i : ~i - 1;
            }

            private void Finish()
            {
                Code = new string(_code);
                Structure = new string(_st);
                Lines = _t.Split('\n');
                CodeLines = Code.Split('\n');
                var starts = new List<int> { 0 };
                for (int i = 0; i < _t.Length; i++) if (_t[i] == '\n') starts.Add(i + 1);
                _lineStarts = starts.ToArray();
                Literals.Sort((a, b) => a.Start.CompareTo(b.Start));
            }

            private void BlankComment(int from, int to)
            {
                for (int k = from; k < to && k < _t.Length; k++)
                    if (_t[k] != '\n') { _code[k] = ' '; _st[k] = ' '; }
            }

            private void BlankText(int k)
            {
                if (k < _t.Length && _t[k] != '\n') _st[k] = ' ';
            }

            // ── C# ──

            public static Lexed CSharp(string t)
            {
                var x = new Lexed(t);
                int i = 0;
                x.CsRun(ref i, hole: false);
                x.Finish();
                return x;
            }

            private void CsRun(ref int i, bool hole)
            {
                int depth = 0;
                while (i < _t.Length)
                {
                    char c = _t[i];
                    char next = i + 1 < _t.Length ? _t[i + 1] : '\0';
                    if (c == '/' && next == '/')
                    {
                        int end = _t.IndexOf('\n', i);
                        if (end < 0) end = _t.Length;
                        BlankComment(i, end);
                        i = end;
                        continue;
                    }
                    if (c == '/' && next == '*')
                    {
                        int end = _t.IndexOf("*/", i + 2, StringComparison.Ordinal);
                        end = end < 0 ? _t.Length : end + 2;
                        BlankComment(i, end);
                        i = end;
                        continue;
                    }
                    if (hole)
                    {
                        if (c == '{') depth++;
                        else if (c == '}') { if (depth == 0) return; depth--; }
                    }
                    if (c == '\'')
                    {
                        int k = i + 1;
                        while (k < _t.Length && _t[k] != '\'' && _t[k] != '\n') { if (_t[k] == '\\') { BlankText(k); k++; } BlankText(k); k++; }
                        i = k + 1;
                        continue;
                    }
                    int q = i;
                    bool verbatim = false, interpolated = false;
                    while (q < _t.Length && (_t[q] == '@' || _t[q] == '$') && q - i < 4)
                    {
                        if (_t[q] == '@') verbatim = true; else interpolated = true;
                        q++;
                    }
                    if (q < _t.Length && _t[q] == '"' && (q == i || !IsIdent(i > 0 ? _t[i - 1] : ' ')))
                    {
                        CsLiteral(i, q, verbatim, interpolated, ref i);
                        continue;
                    }
                    i++;
                }
            }

            private static bool IsIdent(char c) => char.IsLetterOrDigit(c) || c == '_';

            private void CsLiteral(int start, int quote, bool verbatim, bool interpolated, ref int i)
            {
                var value = new StringBuilder();
                // A raw string literal: three or more quotes, read whole as text.
                int n = 0;
                while (quote + n < _t.Length && _t[quote + n] == '"') n++;
                if (n >= 3)
                {
                    string fence = new string('"', n);
                    int end = _t.IndexOf(fence, quote + n, StringComparison.Ordinal);
                    if (end < 0) end = _t.Length;
                    for (int k = quote + n; k < end; k++) { value.Append(_t[k]); BlankText(k); }
                    i = Math.Min(_t.Length, end + n);
                    Literals.Add((start, i, value.ToString()));
                    return;
                }
                int p = quote + 1;
                while (p < _t.Length)
                {
                    char c = _t[p];
                    if (c == '"')
                    {
                        if (verbatim && p + 1 < _t.Length && _t[p + 1] == '"') { value.Append('"'); BlankText(p); BlankText(p + 1); p += 2; continue; }
                        p++;
                        break;
                    }
                    if (!verbatim && c == '\n') break;
                    if (!verbatim && c == '\\' && p + 1 < _t.Length)
                    {
                        char e = _t[p + 1];
                        value.Append(e switch { 'n' => '\n', 't' => '\t', 'r' => '\r', '0' => '\0', _ => e });
                        BlankText(p); BlankText(p + 1);
                        p += 2;
                        continue;
                    }
                    if (interpolated && c == '{')
                    {
                        if (p + 1 < _t.Length && _t[p + 1] == '{') { value.Append('{'); BlankText(p); BlankText(p + 1); p += 2; continue; }
                        value.Append('\0');
                        p++;
                        CsRun(ref p, hole: true);
                        p++;   // the hole's closing brace
                        continue;
                    }
                    if (interpolated && c == '}' && p + 1 < _t.Length && _t[p + 1] == '}') { value.Append('}'); BlankText(p); BlankText(p + 1); p += 2; continue; }
                    value.Append(c);
                    BlankText(p);
                    p++;
                }
                i = p;
                Literals.Add((start, p, value.ToString()));
            }

            // ── VB ──

            public static Lexed Vb(string t)
            {
                var x = new Lexed(t);
                int i = 0;
                x.VbRun(ref i, hole: false);
                x.Finish();
                return x;
            }

            private void VbRun(ref int i, bool hole)
            {
                int depth = 0;
                while (i < _t.Length)
                {
                    char c = _t[i];
                    if (c == '\'' || c == '‘' || c == '’' || IsRem(i))
                    {
                        int end = _t.IndexOf('\n', i);
                        if (end < 0) end = _t.Length;
                        BlankComment(i, end);
                        i = end;
                        continue;
                    }
                    if (hole)
                    {
                        if (c == '{') depth++;
                        else if (c == '}') { if (depth == 0) return; depth--; }
                    }
                    bool interpolated = c == '$' && i + 1 < _t.Length && _t[i + 1] == '"';
                    if (c == '"' || interpolated)
                    {
                        VbLiteral(i, interpolated ? i + 1 : i, interpolated, ref i);
                        continue;
                    }
                    i++;
                }
            }

            /// <summary>REM as the first word of a statement.</summary>
            private bool IsRem(int i)
            {
                if (i + 3 > _t.Length || string.Compare(_t, i, "REM", 0, 3, StringComparison.OrdinalIgnoreCase) != 0) return false;
                if (i + 3 < _t.Length && IsIdent(_t[i + 3])) return false;
                for (int k = i - 1; k >= 0 && _t[k] != '\n'; k--)
                {
                    if (_t[k] == ':') return true;
                    if (!char.IsWhiteSpace(_t[k])) return false;
                }
                return true;
            }

            private void VbLiteral(int start, int quote, bool interpolated, ref int i)
            {
                var value = new StringBuilder();
                int p = quote + 1;
                while (p < _t.Length)
                {
                    char c = _t[p];
                    if (c == '"')
                    {
                        if (p + 1 < _t.Length && _t[p + 1] == '"') { value.Append('"'); BlankText(p); BlankText(p + 1); p += 2; continue; }
                        p++;
                        if (p < _t.Length && (_t[p] == 'c' || _t[p] == 'C')) p++;   // a character literal
                        break;
                    }
                    if (c == '\n') break;
                    if (interpolated && c == '{')
                    {
                        if (p + 1 < _t.Length && _t[p + 1] == '{') { value.Append('{'); BlankText(p); BlankText(p + 1); p += 2; continue; }
                        value.Append('\0');
                        p++;
                        VbRun(ref p, hole: true);
                        p++;
                        continue;
                    }
                    value.Append(c);
                    BlankText(p);
                    p++;
                }
                i = p;
                Literals.Add((start, p, value.ToString()));
            }
        }
    }
}
