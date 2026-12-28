using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace JJFlexWpf
{
    /// <summary>
    /// The computer as Windows describes it, for <see cref="NvidiaRuntime"/>
    /// (#768). Windows is asked, never NVIDIA's own libraries: nothing of
    /// NVIDIA's is loaded to answer whether there is a card.
    /// </summary>
    internal sealed class WindowsNvidiaEnvironment : INvidiaEnvironment
    {
        public string? ProgramFiles => Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);

        public string? Variable(string name, EnvironmentVariableTarget where) => Environment.GetEnvironmentVariable(name, where);

        public bool FileExists(string path) => File.Exists(path);

        public NvidiaAfxApi LoadRuntime(string libraryPath) => NvidiaAfxApi.From(libraryPath);

        public Version? FileVersion(string path)
        {
            try
            {
                var info = FileVersionInfo.GetVersionInfo(path);
                var version = new Version(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart, info.FilePrivatePart);
                return version == new Version(0, 0, 0, 0) ? null : version;
            }
            catch (Exception ex)
            {
                Trace.WriteLine("WindowsNvidiaEnvironment: the version of " + path + " could not be read: " + ex.Message);
                return null;
            }
        }

        // ── The display adapters, from Windows' device list ──

        private const uint Success = 0;
        private const uint FilterClass = 0x200, FilterPresent = 0x100;
        private const uint HasProblem = 0x400;
        private const uint ProblemDisabled = 22;
        private const uint StringType = 0x12;
        private const string DisplayClass = "{4d36e968-e325-11ce-bfc1-08002be10318}";

        [StructLayout(LayoutKind.Sequential)]
        private struct PropertyKey { public Guid Set; public uint Id; }

        private static readonly PropertyKey DriverVersionKey = new() { Set = new Guid("a8b865dd-2e3d-4094-ad97-e593a70c75d6"), Id = 3 };

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern uint CM_Get_Device_ID_List_SizeW(out uint length, string filter, uint flags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern uint CM_Get_Device_ID_ListW(string filter, [Out] char[] buffer, uint length, uint flags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern uint CM_Locate_DevNodeW(out uint node, string instanceId, uint flags);

        [DllImport("cfgmgr32.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern uint CM_Get_DevNode_Status(out uint status, out uint problem, uint node, uint flags);

        [DllImport("cfgmgr32.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern uint CM_Get_DevNode_PropertyW(uint node, in PropertyKey key, out uint type, [Out] byte[] buffer, ref uint size, uint flags);

        /// <summary>
        /// The adapters present and not switched off in Device Manager. One
        /// Windows reports some other trouble with stays listed: whether it works
        /// is for the engine to find out.
        /// </summary>
        public IReadOnlyList<DisplayAdapter>? DisplayAdapters()
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                if (CM_Get_Device_ID_List_SizeW(out uint length, DisplayClass, FilterClass | FilterPresent) != Success) return null;
                var buffer = new char[Math.Max(1, length)];
                // A device may arrive between the two calls: ask again for the new length.
                if (CM_Get_Device_ID_ListW(DisplayClass, buffer, (uint)buffer.Length, FilterClass | FilterPresent) != Success) continue;
                return new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries)
                    .Where(id => !IsSwitchedOff(id)).Select(id => new DisplayAdapter(id, DriverVersion(id))).ToList();
            }
            return null;
        }

        private static bool IsSwitchedOff(string id) =>
            CM_Locate_DevNodeW(out uint node, id, 0) == Success && CM_Get_DevNode_Status(out uint status, out uint problem, node, 0) == Success
            && (status & HasProblem) != 0 && problem == ProblemDisabled;

        private static string? DriverVersion(string id)
        {
            if (CM_Locate_DevNodeW(out uint node, id, 0) != Success) return null;
            var buffer = new byte[256];
            uint size = (uint)buffer.Length;
            if (CM_Get_DevNode_PropertyW(node, DriverVersionKey, out uint type, buffer, ref size, 0) != Success || type != StringType) return null;
            return System.Text.Encoding.Unicode.GetString(buffer, 0, (int)Math.Min(size, (uint)buffer.Length)).TrimEnd('\0');
        }
    }
}
