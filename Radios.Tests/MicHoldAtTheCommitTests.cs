#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// The microphone hold (#1385) follows the current operator's callsign the
    /// moment the operator store commits it, not after the synchronous work that
    /// follows (repair round 1, from Codex's check): a read-only warning raised
    /// later in the same change must find the send already deciding on the new
    /// callsign, in both directions.
    /// </summary>
    /// <remarks>
    /// <para>Drives the built app's real <c>PersonalData</c> in a collectible
    /// load context against a temporary folder, as
    /// <see cref="OperatorUnreadableFileTests"/> does, and the real
    /// <c>sendOpusInput</c> on a real <see cref="FlexBase"/>
    /// (<see cref="MicHoldStation"/>). The app's reference to Radios resolves to
    /// this process's Radios, so the store's notices reach the rig's hold; a
    /// positive control in every test proves it.</para>
    /// <para><b>The warning is the sampling point.</b> The read-only notice
    /// (<c>OperatorFileReadOnlyNotice</c>, the box a real session shows) is
    /// replaced with a recorder that sends five microphone frames and counts
    /// what reaches the radio, so the send is sampled DURING the warning, while
    /// the change is still in progress, and no window is ever built. Every
    /// other notice is replaced with a recorder as well, and every folder holds
    /// operator files, so the constructor never opens the add-operator dialog.
    /// <c>Add</c> and <c>Update</c> are never called (both open the operator
    /// form); the edit runs Update's own steps after the form,
    /// <c>SaveThenReplace</c> then <c>DefaultID</c>, in Update's order.</para>
    /// <para>The callsigns are conventional placeholders.</para>
    /// </remarks>
    // Its collection is the settings statics', not the built app assembly's:
    // it takes the settings statics and the callsign check, and
    // RadioConfigStaticsIsolationTests requires that collection; a class
    // belongs to one. The app-assembly pairing changes no ordering today,
    // because the suite runs sequentially (TestParallelism.cs), and this class
    // forces its load context to unload before it returns, as the others do.
    [Collection(RadioConfigStaticsCollection.Name)]
    public sealed class MicHoldAtTheCommitTests : IDisposable
    {
        private readonly RadioConfigStaticsScope _scope = new(nameof(MicHoldAtTheCommitTests));
        private readonly CallsignCheckScope _check = new(on: true);
        // An error box the store would show (a write failure that is not
        // read-only goes to Tracing.ErrMessageTrace) is recorded, never shown.
        private readonly IDisposable _errorBoxes = JJTrace.Tracing.HoldErrorBoxesForTests();
        private readonly string _base = Path.Combine(Path.GetTempPath(), "jjf-michold-" + Guid.NewGuid().ToString("N"));
        private string OpsDir => Path.Combine(_base, "Operators");

        private const string Call = "N0CALL";
        private static readonly int FiveFrames = 5 * MicHoldStation.Frame.Length;

        public MicHoldAtTheCommitTests() => Directory.CreateDirectory(OpsDir);

        public void Dispose()
        {
            try
            {
                foreach (string f in Directory.GetFiles(_base, "*", SearchOption.AllDirectories))
                    File.SetAttributes(f, FileAttributes.Normal);
                Directory.Delete(_base, recursive: true);
            }
            catch { }
            _check.Dispose();
            _scope.Dispose();
            _errorBoxes.Dispose();
        }

        // ── An edit of the current operator, then the old default's read-only warning ──

        [Theory]
        [InlineData(true)]   // a callsign cleared: admitted, then held
        [InlineData(false)]  // a callsign entered: held, then admitted
        public void During_the_old_defaults_read_only_warning_the_send_already_follows_the_edited_callsign(bool clearing)
        {
            Put("A_First.xml", isDefault: true, callSign: "W1AW", readOnly: true);
            Put("B_Second.xml", isDefault: false, callSign: clearing ? Call : "");

            Run((app, station, warned) =>
            {
                app.CurrentID = 1;
                Assert.Equal(clearing ? FiveFrames : 0, station.SendAndCount());   // before: as the record says

                // Update's steps after the form, in Update's order: the edited
                // copy is saved and swapped in, then the old default is reset,
                // and the old default's file is read-only.
                object edited = app.CopyOf(1);
                app.SetField(edited, "callSign", clearing ? "" : Call);
                app.SetField(edited, "DefaultFlag", true);
                Assert.True(app.SaveThenReplace(1, edited));
                app.DefaultID = 1;

                Assert.Single(warned);                                             // positive control: the warning was raised
                Assert.Equal(clearing ? 0 : FiveFrames, warned[0]);                 // DURING it: the edited callsign already decides
                Assert.Equal(clearing ? 0 : FiveFrames, station.SendAndCount());   // and after it
            });
        }

        // ── A switch of operator, then the CW message migration's read-only warning ──

        [Theory]
        [InlineData(true)]   // to an operator with no callsign: admitted, then held
        [InlineData(false)]  // to one with a callsign: held, then admitted
        public void During_the_message_migrations_read_only_warning_the_send_already_follows_the_new_operator(bool toBlank)
        {
            Put("A_First.xml", isDefault: true, callSign: toBlank ? Call : "");
            Put("B_Second.xml", isDefault: false, callSign: toBlank ? "" : Call, readOnly: true,
                extra: "  <CWText>\r\n    <MessageItem>\r\n      <key>F5</key>\r\n      <message>CQ</message>\r\n"
                     + "      <Label>cq</Label>\r\n    </MessageItem>\r\n  </CWText>\r\n");

            Run((app, station, warned) =>
            {
                app.CurrentID = 0;
                Assert.Empty(warned);                                              // A has no old message keys
                Assert.Equal(toBlank ? FiveFrames : 0, station.SendAndCount());

                // The switch: B's F5 message is migrated to Ctrl+1 and saved,
                // and B's file is read-only.
                app.CurrentID = 1;

                Assert.Single(warned);                                             // positive control: the migration's save warned
                Assert.Equal(toBlank ? 0 : FiveFrames, warned[0]);                  // DURING it: the new operator already decides
                Assert.Equal(toBlank ? 0 : FiveFrames, station.SendAndCount());
            });
        }

        // ── Removing the current operator, then the new default's read-only warning ──

        [Fact]
        public void Removing_the_current_operator_settles_the_new_one_before_the_new_defaults_read_only_warning()
        {
            Put("A_First.xml", isDefault: true, callSign: Call);
            Put("B_Second.xml", isDefault: false, callSign: "", readOnly: true);

            Run((app, station, warned) =>
            {
                app.CurrentID = 0;
                Assert.Equal(FiveFrames, station.SendAndCount());

                // The store's own remove (the list's Delete button refuses the
                // current row; the store allows it). B becomes the default and
                // the current operator, and its flag's save warns.
                Assert.True(app.RemoveAt(0));

                Assert.Single(warned);
                Assert.Equal(0, warned[0]);                                         // DURING it: B, with no callsign, already decides
                Assert.Equal(0, station.SendAndCount());
            });
        }

        // ── plumbing ──

        private string Put(string name, bool isDefault, string callSign, bool readOnly = false, string extra = "")
        {
            string handle = Path.GetFileNameWithoutExtension(name);
            string xml = "<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n"
                + "<personal_v1 xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\" xmlns:xsd=\"http://www.w3.org/2001/XMLSchema\">\r\n"
                + "  <fileName>" + name + "</fileName>\r\n"
                + "  <DefaultFlag>" + (isDefault ? "true" : "false") + "</DefaultFlag>\r\n"
                + "  <callSign>" + callSign + "</callSign>\r\n"
                + "  <handl>" + handle + "</handl>\r\n"
                + "  <fullName>" + handle + " Operator</fullName>\r\n"
                + extra
                + "</personal_v1>\r\n";
            string path = Path.Combine(OpsDir, name);
            File.WriteAllText(path, xml, new UTF8Encoding(false));
            if (readOnly) File.SetAttributes(path, FileAttributes.ReadOnly);
            return path;
        }

        /// <summary>The loaded <c>PersonalData</c>, through reflection.</summary>
        private sealed class App
        {
            private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            private readonly object _pd;
            private readonly Type _type;
            public App(object pd) { _pd = pd; _type = pd.GetType(); }

            private IList Ops => (IList)_type.GetField("ops", Any)!.GetValue(_pd)!;
            private Type OpType => Ops[0]!.GetType();

            public int CurrentID
            {
                get => (int)_type.GetProperty("CurrentID", Any)!.GetValue(_pd)!;
                set => _type.GetProperty("CurrentID", Any)!.SetValue(_pd, value);
            }

            public int DefaultID
            {
                set => _type.GetProperty("DefaultID", Any)!.SetValue(_pd, value);
            }

            /// <summary>What the transmit gate reads: the current operator's callsign.</summary>
            public string CurrentCallsign()
            {
                object? op = _type.GetProperty("CurrentItem", Any)!.GetValue(_pd);
                return op == null ? "" : (string?)OpType.GetField("callSign")!.GetValue(op) ?? "";
            }

            public object CopyOf(int id) => OpType.GetConstructor(Any, new[] { OpType })!.Invoke(new[] { Ops[id] });

            public void SetField(object op, string name, object value) => OpType.GetField(name)!.SetValue(op, value);

            public bool SaveThenReplace(int id, object edited)
            {
                string path = (string)OpType.GetProperty("pathName")!.GetValue(Ops[id])!;
                MethodInfo tryWrite = _type.GetMethod("TryWrite", Any)!;
                Func<bool> save = () => (bool)tryWrite.Invoke(_pd, new[] { edited })!;
                MethodInfo generic = _type.GetMethod("SaveThenReplace", Any)!.MakeGenericMethod(OpType);
                return (bool)generic.Invoke(null, new object[] { Ops, id, edited, path, path, save })!;
            }

            public bool RemoveAt(int id) => (bool)_type.GetMethod("RemoveAt", Any)!.Invoke(_pd, new object[] { id })!;
        }

        /// <summary>
        /// Load the store over the test's folder with every notice replaced by a
        /// recorder, make it the app's operator list (the message migration
        /// saves through it), build a rig whose callsign is the store's current
        /// operator's, and run <paramref name="body"/>. The read-only notice
        /// sends five frames and records the bytes that reached the radio.
        /// </summary>
        private void Run(Action<App, MicHoldStation, List<int>> body)
        {
            WithApp(asm =>
            {
                Type pd = asm.GetTypes().Single(t => t.Name == "PersonalData");
                Type globals = asm.GetTypes().Single(t => t.Name == "globals");
                const BindingFlags statics = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

                var warned = new List<int>();
                MicHoldStation? station = null;
                int notSaved = 0, notLoaded = 0, notDeleted = 0;
                pd.GetField("OperatorFileReadOnlyNotice", statics)!.SetValue(null,
                    new Action<string>(_ => warned.Add(station!.SendAndCount())));
                pd.GetField("OperatorFilesNotLoadedNotice", statics)!.SetValue(null,
                    new Action<IReadOnlyList<string>>(_ => notLoaded++));
                pd.GetField("OperatorFileNotDeletedNotice", statics)!.SetValue(null, new Action<string>(_ => notDeleted++));
                pd.GetField("OperatorNotSavedNotice", statics)!.SetValue(null, new Action(() => notSaved++));

                long noticesBefore = MicHoldStation.ReadingsStarted;
                object instance = pd.GetConstructor(new[] { typeof(string) })!.Invoke(new object[] { _base });
                Assert.True(MicHoldStation.ReadingsStarted > noticesBefore,
                    "positive control: the built store's notice must reach this process's Radios");
                globals.GetProperty("Operators", statics)!.SetValue(null, instance);
                try
                {
                    var app = new App(instance);
                    using (station = new MicHoldStation(app.CurrentCallsign))
                        body(app, station, warned);
                }
                finally
                {
                    globals.GetProperty("Operators", statics)!.SetValue(null, null);
                }
                Assert.Equal(0, notSaved);
                Assert.Equal(0, notLoaded);
                Assert.Equal(0, notDeleted);
            });
        }

        private static void WithApp(Action<Assembly> body)
        {
            string? app = BuiltAppAssembly();
            Assert.True(app != null,
                "Build JJFlexRadio.vbproj (Debug, x64) first: this test drives the operator store "
                + "from the built app assembly.");
            WeakReference unloaded = RunInIsolatedContext(app!, body);
            for (int i = 0; unloaded.IsAlive && i < 20; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference RunInIsolatedContext(string app, Action<Assembly> body)
        {
            var context = new AssemblyLoadContext("mic-hold-at-the-commit", isCollectible: true);
            string folder = Path.GetDirectoryName(app)!;
            context.Resolving += (ctx, name) =>
            {
                string candidate = Path.Combine(folder, name.Name + ".dll");
                return File.Exists(candidate) ? ctx.LoadFromAssemblyPath(candidate) : null;
            };
            try
            {
                Assembly assembly = context.LoadFromAssemblyPath(app);
                try { body(assembly); }
                catch (TargetInvocationException tie) when (tie.InnerException != null)
                {
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(tie.InnerException).Throw();
                }
            }
            finally
            {
                context.Unload();
            }
            return new WeakReference(context);
        }

        private static string? BuiltAppAssembly()
        {
            string root = FieldKeyMapScan.RepoRoot();
            foreach (string config in new[] { "Debug", "Release" })
            {
                string path = Path.Combine(root, "bin", "x64", config, "net10.0-windows", "win-x64", "jjflexible.dll");
                if (File.Exists(path)) return path;
            }
            return null;
        }
    }
}
