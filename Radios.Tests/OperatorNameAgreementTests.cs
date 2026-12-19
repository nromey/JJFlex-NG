#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// Two names for one operator: the name in the operator's own file
    /// (<c>personal_v1.UserBasename</c>, which <c>OpenParms.GetOperatorName</c>
    /// hands to Settings, PTT, the radio and the WPF stores) and
    /// <c>PersonalData.UniqueOpName</c> (which Home's filter presets, band
    /// memory, licence, auto-connect and accessibility choices go by). These
    /// tests establish WHEN they differ; they change nothing.
    /// </summary>
    /// <remarks>
    /// <para>The name in the file is written once, when the operator is added
    /// or edited (<c>opFileName</c>), and is read back from the file at every
    /// start, never worked out again. <c>UniqueOpName</c> is worked out every
    /// time. Until Sprint 18 (2026-03-02) both were <c>fullName_handle</c>;
    /// Sprint 18 put the callsign first in <c>UniqueOpName</c> and left every
    /// existing operator file's own name as it was.</para>
    /// <para>The app's own members are called from the built app assembly in
    /// a collectible context, as <see cref="OperatorLicenseClassTests"/> does.
    /// <b>Never <c>Add</c> or <c>Update</c></b>: both open a dialog. Every
    /// file lives in this class's own temporary folder, and each path is
    /// checked to be inside it before anything is written.</para>
    /// </remarks>
    [Collection(BuiltAppAssemblyCollection.Name)]
    public sealed class OperatorNameAgreementTests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "jjf-opname-" + Guid.NewGuid().ToString("N"));

        public OperatorNameAgreementTests() => Directory.CreateDirectory(_root);

        public void Dispose()
        {
            try { Directory.Delete(_root, recursive: true); } catch { }
        }

        [Fact]
        public void An_operator_added_or_edited_today_has_one_name_on_both_paths()
        {
            // What Add and Update do: fileName = opFileName(theOp). No file is written.
            var names = Run(app =>
            {
                object op = NewOperator(app, callSign: "K1ABC", fullName: "Test Operator", handle: "Tester");
                Type personal = PersonalDataType(app);
                object store = RuntimeHelpers.GetUninitializedObject(personal);
                string fileName = (string)personal.GetMethod("opFileName", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(store, new[] { op })!;
                op.GetType().GetField("fileName")!.SetValue(op, fileName);
                return new[] { Basename(op), Unique(app, op) };
            });
            Assert.Equal("K1ABC_Test_Operator", names[1]);
            Assert.Equal(names[1], names[0]);
        }

        [Fact]
        public void An_operator_file_from_before_the_callsign_naming_has_two_names_until_it_is_edited()
        {
            // Written before 2026-03-02, with a callsign: the file is named, and
            // names itself, fullName_handle.
            string file = InRoot("Test_Operator_Tester.xml");
            File.WriteAllText(file, OperatorXml("Test_Operator_Tester.xml", "K1ABC", "Test Operator", "Tester"));

            var names = Run(app =>
            {
                object op = Read(app, file);
                return new[] { Basename(op), Unique(app, op), Legacy(app, op) };
            });
            Assert.Equal("Test_Operator_Tester", names[0]);      // Settings, PTT, the radio
            Assert.Equal("K1ABC_Test_Operator", names[1]);       // Home's filter presets, band memory, licence
            Assert.NotEqual(names[0], names[1]);
            // The file's own name is exactly the old naming, which is what
            // MigrateConfigFiles moves FROM at every start.
            Assert.Equal(names[2], names[0]);
        }

        [Fact]
        public void Control_an_operator_file_from_before_with_no_callsign_has_one_name()
        {
            string file = InRoot("Test_Operator_Tester.xml");
            File.WriteAllText(file, OperatorXml("Test_Operator_Tester.xml", "", "Test Operator", "Tester"));

            var names = Run(app =>
            {
                object op = Read(app, file);
                return new[] { Basename(op), Unique(app, op) };
            });
            Assert.Equal("Test_Operator_Tester", names[1]);
            Assert.Equal(names[1], names[0]);
        }

        [Fact]
        public void A_renamed_or_copied_operator_file_goes_by_the_name_inside_it_not_its_own()
        {
            // Copied in by hand, or from another machine, under a different file name.
            string file = InRoot("copied-from-elsewhere.xml");
            File.WriteAllText(file, OperatorXml("K1ABC_Test_Operator.xml", "K1ABC", "Test Operator", "Tester"));

            var names = Run(app =>
            {
                object op = Read(app, file);
                return new[] { Basename(op), Unique(app, op) };
            });
            Assert.Equal("K1ABC_Test_Operator", names[0]);
            Assert.Equal(names[1], names[0]);
            Assert.NotEqual(Path.GetFileNameWithoutExtension(file), names[0]);
        }

        // ---------------- helpers ----------------

        private string InRoot(string name)
        {
            string path = Path.GetFullPath(Path.Combine(_root, name));
            string root = Path.GetFullPath(_root) + Path.DirectorySeparatorChar;
            Assert.StartsWith(root, path, StringComparison.OrdinalIgnoreCase);
            Assert.StartsWith(Path.GetFullPath(Path.GetTempPath()), path, StringComparison.OrdinalIgnoreCase);
            return path;
        }

        private static string OperatorXml(string fileName, string callSign, string fullName, string handle) =>
            "<?xml version=\"1.0\"?>\r\n<personal_v1>\r\n"
            + "  <fileName>" + fileName + "</fileName>\r\n"
            + "  <DefaultFlag>true</DefaultFlag>\r\n"
            + "  <callSign>" + callSign + "</callSign>\r\n"
            + "  <handl>" + handle + "</handl>\r\n"
            + "  <fullName>" + fullName + "</fullName>\r\n"
            + "</personal_v1>\r\n";

        private static Type PersonalDataType(Assembly app) => app.GetTypes().Single(t => t.Name == "PersonalData");

        private static object NewOperator(Assembly app, string callSign, string fullName, string handle)
        {
            Type t = PersonalDataType(app).GetNestedType("personal_v1", BindingFlags.Public | BindingFlags.NonPublic)!;
            object op = Activator.CreateInstance(t)!;
            t.GetField("callSign")!.SetValue(op, callSign);
            t.GetField("fullName")!.SetValue(op, fullName);
            t.GetField("handl")!.SetValue(op, handle);
            return op;
        }

        private static object Read(Assembly app, string file)
        {
            object read = Shared(app, "ReadOperatorFile", file)!;
            object? op = read.GetType().GetField("Op")!.GetValue(read);
            Assert.True(op != null, "the operator file did not read: " + read.GetType().GetField("Failure")!.GetValue(read));
            return op!;
        }

        private static string Basename(object op) => (string)op.GetType().GetProperty("UserBasename")!.GetValue(op)!;
        private static string Unique(Assembly app, object op) => (string)Shared(app, "UniqueOpName", op)!;
        private static string Legacy(Assembly app, object op) => (string)Shared(app, "LegacyOpName", op)!;

        private static object? Shared(Assembly app, string method, params object[] args)
        {
            MethodInfo? m = PersonalDataType(app).GetMethod(method, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.True(m != null, "PersonalData." + method + " is missing");
            try { return m!.Invoke(null, args); }
            catch (TargetInvocationException tie) when (tie.InnerException != null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(tie.InnerException).Throw();
                throw;
            }
        }

        /// <summary>Run <paramref name="body"/> against the built app, and hand back plain strings only.</summary>
        private static string[] Run(Func<Assembly, string[]> body)
        {
            string? app = BuiltAppAssembly();
            Assert.True(app != null,
                "Build JJFlexRadio.vbproj (Debug, x64) first: this test reads the operator names from the built app assembly.");
            string[] result = Array.Empty<string>();
            WeakReference unloaded = RunInIsolatedContext(app!, body, r => result = r);
            for (int i = 0; unloaded.IsAlive && i < 20; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
            return result;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference RunInIsolatedContext(string app, Func<Assembly, string[]> body, Action<string[]> report)
        {
            var context = new AssemblyLoadContext("operator-names", isCollectible: true);
            string folder = Path.GetDirectoryName(app)!;
            context.Resolving += (ctx, name) =>
            {
                string candidate = Path.Combine(folder, name.Name + ".dll");
                return File.Exists(candidate) ? ctx.LoadFromAssemblyPath(candidate) : null;
            };
            try
            {
                report(body(context.LoadFromAssemblyPath(app)).ToArray());
            }
            finally
            {
                context.Unload();
            }
            return new WeakReference(context);
        }

        private static string? BuiltAppAssembly()
        {
            string root = CaptureMeterSetTests.RepoRoot();
            foreach (string config in new[] { "Debug", "Release" })
            {
                string path = Path.Combine(root, "bin", "x64", config, "net10.0-windows", "win-x64", "jjflexible.dll");
                if (File.Exists(path)) return path;
            }
            return null;
        }
    }
}
