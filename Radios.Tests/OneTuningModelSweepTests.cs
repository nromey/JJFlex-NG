#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Radios.KeyOwnership;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// The tuning modes are gone (#1430, ruled by Noel 2026-12-16 12:23 and
    /// 12:24): <i>"I don't see a need to have a toggle to return users to the
    /// old behavior"</i>, and <i>"We can probably remove that saving /
    /// setting"</i>. One tuning model, no compatibility setting, no way back.
    /// These tests hold the sweep of the design's section 13 in place: the two
    /// modes, Ctrl+Shift+M, the stored setting and its upgrade prompt, the
    /// menu items, the speech that named a mode, the two empty key scopes, and
    /// the dormant key arbiter's Classic rule.
    /// </summary>
    /// <remarks>
    /// Logging mode keeps its meaning everywhere: it stays the number 2 the
    /// registry, the key context and the tests rely on, and these tests say
    /// so beside the removals.
    /// </remarks>
    [Collection(RadioConfigStaticsCollection.Name)]
    public sealed class OneTuningModelSweepTests : IDisposable
    {
        private readonly RadioConfigStaticsScope _scope = new(nameof(OneTuningModelSweepTests));

        public OneTuningModelSweepTests() => Lexicon.Load(Lexicon.Partitions);

        public void Dispose() => _scope.Dispose();

        private static string Root => FieldKeyMapScan.RepoRoot();

        private static string Read(string relative) =>
            File.ReadAllText(Path.Combine(Root, relative)).Replace("\r\n", "\n");

        // ── The mode itself ──────────────────────────────────────────────

        [Fact]
        public void The_window_has_two_states_the_radio_keys_and_Logging_and_Logging_keeps_two()
        {
            var tree = CSharpSyntaxTree.ParseText(Read("JJFlexWpf/MainWindow.xaml.cs"));
            var uiMode = tree.GetRoot().DescendantNodes()
                .OfType<Microsoft.CodeAnalysis.CSharp.Syntax.EnumDeclarationSyntax>()
                .Single(e => e.Identifier.ValueText == "UIMode");
            var members = uiMode.Members.ToDictionary(m => m.Identifier.ValueText,
                m => m.EqualsValue?.Value.ToString());
            Assert.Equal(new[] { "Logging", "Radio" }, members.Keys.OrderBy(k => k, StringComparer.Ordinal));
            Assert.Equal("0", members["Radio"]);
            Assert.Equal("2", members["Logging"]);
        }

        [Fact]
        public void The_key_scopes_are_global_radio_and_logging_with_their_old_numbers()
        {
            Assert.Equal(new[] { "Global", "Radio", "Logging" }, Enum.GetNames(typeof(KeyScope)));
            Assert.Equal(0, (int)KeyScope.Global);
            Assert.Equal(1, (int)KeyScope.Radio);
            Assert.Equal(4, (int)KeyScope.Logging);
        }

        [Fact]
        public void The_tuning_mode_command_is_gone_and_its_number_is_not_reused()
        {
            Assert.DoesNotContain("ToggleTuningMode", Enum.GetNames(typeof(CommandValues)));
            Assert.False(Enum.IsDefined(typeof(CommandValues), 116),
                "116 was the tuning-mode switch; a stored key map names commands by number, so it must find nothing");
            // Positive control: its neighbours are still where they were.
            Assert.Equal(117, (int)CommandValues.ToggleLoggingMode);
            Assert.Equal(115, (int)CommandValues.StartAudioCheck);
        }

        [Fact]
        public void The_dormant_arbiter_has_no_tuning_mode_and_no_classic_step()
        {
            Assert.Equal(new[] { "Radio", "Logging" }, Enum.GetNames(typeof(OperatingMode)));
            Assert.Equal(2, (int)OperatingMode.Logging);
            Assert.Null(typeof(TuningContext).GetProperty("ClassicDigitHz"));
            Assert.True(GestureDeclarationSet.ScopeMatchesMode(KeyScope.Radio, OperatingMode.Radio));
            Assert.False(GestureDeclarationSet.ScopeMatchesMode(KeyScope.Radio, OperatingMode.Logging));
            Assert.True(GestureDeclarationSet.ScopeMatchesMode(KeyScope.Logging, OperatingMode.Logging));
        }

        // ── Nothing in the code still names a mode ───────────────────────

        /// <summary>
        /// Every identifier the sweep removes, read as CODE: comments that
        /// record what stood where are allowed, and are how the next reader
        /// learns why. Roslyn for C#, so a name in a comment or a string is
        /// not mistaken for a use.
        /// </summary>
        [Theory]
        [InlineData("ToggleUIMode")]
        [InlineData("ToggleTuningMode")]
        [InlineData("ToggleTuningModeHandler")]
        [InlineData("ToggleUIModePressed")]
        [InlineData("IsModernMode")]
        [InlineData("StepNameOverride")]
        [InlineData("AdjustFreqModern")]
        [InlineData("SetupFreqoutClassic")]
        [InlineData("SetupFreqoutModern")]
        [InlineData("ShowClassicUI")]
        [InlineData("ShowModernUI")]
        [InlineData("LastNonLogMode")]
        [InlineData("SaveUIModeCallback")]
        [InlineData("ClassicDigitHz")]
        public void No_CSharp_code_uses_a_removed_mode_identifier(string identifier)
        {
            var uses = new List<string>();
            foreach (string dir in new[] { "JJFlexWpf", "Radios", "tools" })
            {
                foreach (string file in Directory.EnumerateFiles(Path.Combine(Root, dir), "*.cs", SearchOption.AllDirectories))
                {
                    if (file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)
                        || file.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)) continue;
                    var root = CSharpSyntaxTree.ParseText(File.ReadAllText(file)).GetRoot();
                    if (root.DescendantTokens().Any(t => t.IsKind(SyntaxKind.IdentifierToken) && t.ValueText == identifier))
                        uses.Add(Path.GetRelativePath(Root, file));
                }
            }
            Assert.True(uses.Count == 0, identifier + " is still used in code: " + string.Join(", ", uses));
        }

        [Theory]
        [InlineData("UIModeSetting")]
        [InlineData("UIModeDismissed")]
        [InlineData("CurrentUIMode")]
        [InlineData("CheckUIModUpgradePrompt")]
        [InlineData("UIMode.Classic")]
        [InlineData("UIMode.Modern")]
        public void No_VB_code_uses_the_stored_setting_or_its_prompt(string name)
        {
            var uses = new List<string>();
            foreach (string file in Directory.EnumerateFiles(Root, "*.vb", SearchOption.TopDirectoryOnly))
            {
                foreach (string line in File.ReadLines(file))
                {
                    string code = line.TrimStart();
                    if (code.StartsWith("'", StringComparison.Ordinal)) continue;
                    int comment = code.IndexOf(" '", StringComparison.Ordinal);
                    if (comment >= 0) code = code.Substring(0, comment);
                    if (code.Contains(name, StringComparison.Ordinal))
                        uses.Add(Path.GetFileName(file) + ": " + line.Trim());
                }
            }
            Assert.True(uses.Count == 0, name + " is still used: " + string.Join(" | ", uses));
        }

        [Fact]
        public void The_menus_offer_no_tuning_mode_and_one_way_out_of_Logging()
        {
            string menu = Read("JJFlexWpf/NativeMenuBar.cs");
            Assert.DoesNotContain("\"Classic Tuning Mode", menu, StringComparison.Ordinal);
            Assert.DoesNotContain("\"Exit to Classic Tuning\"", menu, StringComparison.Ordinal);
            Assert.DoesNotContain("\"Exit to Modern Tuning\"", menu, StringComparison.Ordinal);
            Assert.Contains("AddWired(mode, \"Exit Logging Mode\", () => _window.ExitLoggingMode());", menu, StringComparison.Ordinal);
        }

        [Fact]
        public void The_Frequency_field_has_one_key_context()
        {
            string inventory = Read("JJFlexWpf/KeyInventory.cs");
            Assert.DoesNotContain("\"Freq.Classic\"", inventory, StringComparison.Ordinal);
            Assert.DoesNotContain("\"Freq.Modern\"", inventory, StringComparison.Ordinal);
            Assert.DoesNotContain("(Modern tuning)", inventory, StringComparison.Ordinal);
            Assert.Contains("new(\"Freq\", \"Frequency field\", \"Up / Down\"", inventory, StringComparison.Ordinal);
        }

        // ── Speech ───────────────────────────────────────────────────────

        [Theory]
        [InlineData("connect.home.mode_classic")]
        [InlineData("connect.home.mode_modern")]
        [InlineData("connect.home.classic_tuning_mode")]
        [InlineData("connect.home.tuning_hint_classic_chatty")]
        [InlineData("connect.home.tuning_hint_classic_terse")]
        [InlineData("connect.home.tuning_hint_modern_chatty")]
        [InlineData("connect.home.tuning_hint_modern_terse")]
        [InlineData("connect.home.frequency_steps")]
        [InlineData("connect.ui_mode.prompt_title")]
        [InlineData("connect.ui_mode.prompt_body")]
        [InlineData("help.tuning.classic_state_chatty")]
        [InlineData("help.tuning.classic_state_terse")]
        [InlineData("help.tuning.classic_state_bare")]
        [InlineData("help.tuning.modern_state_chatty")]
        [InlineData("help.tuning.modern_state_terse")]
        [InlineData("help.tuning.mode_classic")]
        [InlineData("help.tuning.mode_modern")]
        [InlineData("help.tuning.switch_chatty")]
        [InlineData("help.tuning.switch_terse")]
        [InlineData("help.tuning.switch_unbound")]
        [InlineData("settings.tuning_mode.in_logging_mode")]
        // #1429: the quick-type prompt went with quick-type.
        [InlineData("settings.tuning.quick_type_confirm")]
        [InlineData("settings.tuning.quick_type_invalid_prompt")]
        // #1429 step 5: the step multiplier went with amounts.
        [InlineData("settings.tuning.step_entry")]
        [InlineData("settings.tuning.step_entry_plus_only")]
        [InlineData("settings.tuning.step_multiplier")]
        [InlineData("settings.tuning.step_reset")]
        // #1429 step 8: "Returning to {mode} tuning mode", read by nothing
        // once the modes went (the second Codex recheck found it).
        [InlineData("connect.home.returning_to_mode")]
        public void A_string_that_named_a_tuning_mode_is_retired(string key)
        {
            foreach (string file in Directory.EnumerateFiles(Path.Combine(Root, "Radios", "Lexicon"), "*.json"))
                Assert.DoesNotContain("\"" + key + "\"", File.ReadAllText(file), StringComparison.Ordinal);
        }

        [Theory]
        [InlineData("connect.home.arrival")]
        [InlineData("connect.home.arrival_no_radio")]
        [InlineData("settings.menu.coming_soon")]
        [InlineData("connect.home.leaving_logging")]
        public void What_is_said_on_arrival_and_on_leaving_Logging_names_no_tuning_mode(string key)
        {
            string text = Lexicon.Get(key, ("text", "Next Entry"));
            Assert.False(string.IsNullOrWhiteSpace(text) || text == key, key + " has no text");
            Assert.DoesNotContain("Classic", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Modern", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("tuning mode", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("{modeName}", text, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The stored tuning mode's other half: an old operator file still loads.
    /// Its own class because it loads the built app assembly, which must not
    /// run beside the namespace sweep (<see cref="BuiltAppAssemblyCollection"/>).
    /// </summary>
    [Collection(BuiltAppAssemblyCollection.Name)]
    public sealed class OldOperatorFileTuningModeTests
    {
        private static string Root => FieldKeyMapScan.RepoRoot();

        // ── An old operator file still loads ─────────────────────────────

        /// <summary>
        /// RULED 2026-12-16 12:24: the setting goes. An operator file written
        /// by any earlier build carries <c>UIModeSetting</c> and
        /// <c>UIModeDismissed</c>; it must load cleanly, in the current format
        /// (not by the old-format fallback), with everything else intact.
        /// Calls the app's own reader, <c>PersonalData.ReadOperatorFile</c>,
        /// from the built assembly in a collectible context. Needs
        /// <c>JJFlexRadio.vbproj</c> built first and says so if it is not.
        /// </summary>
        [Fact]
        public void An_operator_file_that_still_carries_the_tuning_mode_loads_cleanly_and_ignores_it()
        {
            string? app = BuiltAppAssembly();
            Assert.True(app != null,
                "Build JJFlexRadio.vbproj (Debug, x64) first: this test calls the operator file reader "
                + "from the built app assembly.");

            string folder = Path.Combine(Path.GetTempPath(), "jjflex-1430-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            string file = Path.Combine(folder, "K5TST.xml");
            File.WriteAllText(file,
                "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n"
                + "<personal_v1 xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\" xmlns:xsd=\"http://www.w3.org/2001/XMLSchema\">\n"
                + "  <callSign>K5TST</callSign>\n"
                + "  <fullName>Test Operator</fullName>\n"
                + "  <UIModeSetting>1</UIModeSetting>\n"
                + "  <UIModeDismissed>true</UIModeDismissed>\n"
                + "  <SuppressClearConfirm>true</SuppressClearConfirm>\n"
                + "</personal_v1>\n");
            try
            {
                var (callSign, converted, failure, hasSetting, suppress) = ReadInIsolatedContext(app!, file);
                Assert.Null(failure);
                Assert.False(converted, "the file fell back to the old operator format instead of loading as current");
                Assert.Equal("K5TST", callSign);
                Assert.True(suppress, "a field after the retired ones was lost");
                Assert.False(hasSetting, "personal_v1 still carries the tuning-mode setting");
                Assert.Contains("<UIModeSetting>1</UIModeSetting>", File.ReadAllText(file), StringComparison.Ordinal);
            }
            finally
            {
                try { Directory.Delete(folder, recursive: true); } catch { }
            }
        }

        private static (string? CallSign, bool Converted, string? Failure, bool HasSetting, bool Suppress)
            ReadInIsolatedContext(string app, string file)
        {
            (string?, bool, string?, bool, bool) result = default;
            WeakReference unloaded = ReadAndUnload(app, file, r => result = r);
            for (int i = 0; unloaded.IsAlive && i < 20; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
            return result;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference ReadAndUnload(string app, string file,
            Action<(string?, bool, string?, bool, bool)> report)
        {
            var context = new AssemblyLoadContext("operator-file-1430", isCollectible: true);
            string folder = Path.GetDirectoryName(app)!;
            context.Resolving += (ctx, name) =>
            {
                string candidate = Path.Combine(folder, name.Name + ".dll");
                return File.Exists(candidate) ? ctx.LoadFromAssemblyPath(candidate) : null;
            };
            try
            {
                Assembly assembly = context.LoadFromAssemblyPath(app);
                Type personal = assembly.GetTypes().Single(t => t.Name == "PersonalData");
                MethodInfo? read = personal.GetMethod("ReadOperatorFile",
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                Assert.True(read != null, "PersonalData.ReadOperatorFile is missing");
                object outcome = read!.Invoke(null, new object[] { file })!;
                Type t = outcome.GetType();
                object? op = t.GetField("Op")!.GetValue(outcome);
                bool converted = (bool)t.GetField("Converted")!.GetValue(outcome)!;
                string? failure = (string?)t.GetField("Failure")!.GetValue(outcome);
                string? callSign = null;
                bool hasSetting = true, suppress = false;
                if (op != null)
                {
                    Type opType = op.GetType();
                    callSign = (string?)opType.GetField("callSign")?.GetValue(op);
                    hasSetting = opType.GetField("UIModeSetting") != null
                                 || opType.GetField("UIModeDismissed") != null
                                 || opType.GetProperty("UIModeSetting") != null;
                    suppress = (bool)(opType.GetField("SuppressClearConfirm")?.GetValue(op) ?? false);
                }
                report((callSign, converted, failure, hasSetting, suppress));
            }
            finally
            {
                context.Unload();
            }
            return new WeakReference(context);
        }

        private static string? BuiltAppAssembly()
        {
            foreach (string config in new[] { "Debug", "Release" })
            {
                string path = Path.Combine(Root, "bin", "x64", config, "net10.0-windows", "win-x64", "jjflexible.dll");
                if (File.Exists(path)) return path;
            }
            return null;
        }
    }
}
