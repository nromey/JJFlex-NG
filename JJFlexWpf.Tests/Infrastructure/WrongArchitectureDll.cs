using System.IO;
using System.Reflection.PortableExecutable;
namespace JJFlexWpf.Tests.Infrastructure;

/// <summary>
/// A 32-bit DLL made on purpose, for the "wrong architecture" tests. Until 4.3
/// those tests loaded the other architecture's shipped copy from
/// <c>runtimes\win-x86</c>; JJ Flexible ships 64-bit only since 4.3 (#1260)
/// and that tree is gone. This copies a shipped 64-bit library into a fresh
/// temporary folder, keeping its file name, and sets its COFF header's
/// Machine field to I386 (0x14C). Windows refuses to load it in a 64-bit
/// process (ERROR_BAD_EXE_FORMAT), as it would a real 32-bit build, and a
/// <see cref="PEReader"/> reads it as I386, so both the load path and the
/// header-only probes see the wrong machine. Dispose deletes the folder.
/// </summary>
public sealed class WrongArchitectureDll : IDisposable
{
    private readonly string _folder;

    /// <summary>The 32-bit copy's full path.</summary>
    public string Path { get; }

    public WrongArchitectureDll(string source64)
    {
        _folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "jjflex-wrong-arch-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_folder);
        Path = System.IO.Path.Combine(_folder, System.IO.Path.GetFileName(source64));
        byte[] image = File.ReadAllBytes(source64);
        // e_lfanew at 0x3C points at "PE\0\0"; the COFF Machine field follows it.
        int pe = BitConverter.ToInt32(image, 0x3C);
        if (image[pe] != (byte)'P' || image[pe + 1] != (byte)'E' || image[pe + 2] != 0 || image[pe + 3] != 0)
            throw new InvalidDataException(source64 + " is not a PE image.");
        if (BitConverter.ToUInt16(image, pe + 4) != (ushort)Machine.Amd64)
            throw new InvalidDataException(source64 + " is not a 64-bit image, so it cannot be turned into the wrong one.");
        BitConverter.GetBytes((ushort)Machine.I386).CopyTo(image, pe + 4);
        File.WriteAllBytes(Path, image);
        using var stream = File.OpenRead(Path);
        using var reader = new PEReader(stream);
        if (reader.PEHeaders.CoffHeader.Machine != Machine.I386)
            throw new InvalidDataException("The copy of " + source64 + " did not read back as I386.");
    }

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
