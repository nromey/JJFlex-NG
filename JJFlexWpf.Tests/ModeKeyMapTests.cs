using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using System.Xml.Serialization;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// #362: a key map saved before 4.3 loads with the mode keys and Logging mode on
/// their new keys where the operator had left them alone, and on the operator's
/// own where they had not, whether or not the file says what its defaults were.
/// The real <see cref="KeyCommands"/> load and save on a temporary file; no
/// window (each test asserts an MTA thread).
/// </summary>
[Collection(KeyDefsPathCollection.Name)]
public sealed class ModeKeyMapTests : IDisposable
{
    private static readonly Dictionary<CommandValues, (Keys Old, Keys New)> Moved = new()
    {
        [CommandValues.ModeUSB] = (Keys.U | Keys.Alt, Keys.U | Keys.Alt | Keys.Shift),
        [CommandValues.ModeLSB] = (Keys.L | Keys.Alt, Keys.L | Keys.Alt | Keys.Shift),
        [CommandValues.ModeCW] = (Keys.C | Keys.Alt, Keys.C | Keys.Alt | Keys.Shift),
        [CommandValues.ModeAM] = (Keys.A | Keys.Alt, Keys.A | Keys.Alt | Keys.Shift),
        [CommandValues.ModeFM] = (Keys.F | Keys.Alt, Keys.F | Keys.Alt | Keys.Shift),
        [CommandValues.ModeDIGU] = (Keys.D | Keys.Alt, Keys.None),
        [CommandValues.ModeDIGL] = (Keys.D | Keys.Alt | Keys.Shift, Keys.None),
        [CommandValues.ToggleLoggingMode] = (Keys.L | Keys.Control | Keys.Shift, Keys.None),
    };

    private readonly string _dir;
    private readonly string _oldPath;

    public ModeKeyMapTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(TestSettingsRoot.Isolated, TestSettingsRoot.Failure);
        _dir = Path.Combine(Path.GetTempPath(), "jjf-modekeymap-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _oldPath = KeyConfigType_V1.PathName;
        KeyConfigType_V1.PathName = Path.Combine(_dir, "KeyDefs.xml");
    }

    public void Dispose()
    {
        KeyConfigType_V1.PathName = _oldPath;
        try { Directory.Delete(_dir, true); } catch { }
    }

    /// <summary>A version 5 file as 4.2 wrote it, every key on its default, then changed by <paramref name="change"/>.</summary>
    private static void SaveOldFile(bool defaultsRecorded, Action<Dictionary<CommandValues, KeyDefType>>? change = null)
    {
        var keys = new KeyCommands(new KeyCommandContext(), setDefault: true);
        var rows = keys.CurrentKeys().Select(e =>
        {
            Keys key = Moved.TryGetValue(e.KeyDef.Id, out var m) ? m.Old : keys.GetDefaultKey(e.KeyDef.Id)?.Key ?? Keys.None;
            return new KeyDefType(key, e.KeyDef.Id, e.KeyDef.Scope) { SavedDefaultKey = key };
        }).ToDictionary(r => r.Id);
        change?.Invoke(rows);
        if (!defaultsRecorded)
            foreach (var r in rows.Values) r.SavedDefaultKey = Keys.None;
        using var f = File.Create(KeyConfigType_V1.PathName);
        new XmlSerializer(typeof(KeyConfigType_V1)).Serialize(f, new KeyConfigType_V1 { Items = rows.Values.ToArray(), Version = 5 });
    }

    private static KeyCommands Load() => new(new KeyCommandContext());

    private static Keys KeyOf(KeyCommands keys, CommandValues id) => keys.Lookup(id)!.KeyDef.Key;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Keys_left_on_the_old_default_move_and_stay_moved(bool defaultsRecorded)
    {
        SaveOldFile(defaultsRecorded);
        for (int launch = 0; launch < 2; launch++)
        {
            var keys = Load();
            foreach (var (id, (old, now)) in Moved)
            {
                Assert.Equal(now, KeyOf(keys, id));
                Assert.NotEqual(id, keys.Lookup(old)?.KeyDef.Id);
            }
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_key_the_operator_chose_stays(bool defaultsRecorded)
    {
        SaveOldFile(defaultsRecorded, rows =>
        {
            rows[CommandValues.ModeFM].Key = Keys.F11 | Keys.Alt;
            rows[CommandValues.ToggleLoggingMode].Key = Keys.F12 | Keys.Alt;
        });
        var keys = Load();
        Assert.Equal(Keys.F11 | Keys.Alt, KeyOf(keys, CommandValues.ModeFM));
        Assert.Equal(Keys.F12 | Keys.Alt, KeyOf(keys, CommandValues.ToggleLoggingMode));
        Assert.Equal(Keys.U | Keys.Alt | Keys.Shift, KeyOf(keys, CommandValues.ModeUSB));   // positive control
    }

    [Fact]
    public void A_new_mode_key_the_operator_already_uses_stays_theirs()
    {
        SaveOldFile(defaultsRecorded: true, rows => rows[CommandValues.SpeakRXFilter].Key = Keys.F | Keys.Alt | Keys.Shift);
        var keys = Load();
        Assert.Equal(CommandValues.SpeakRXFilter, keys.Lookup(Keys.F | Keys.Alt | Keys.Shift)?.KeyDef.Id);
        Assert.Equal(Keys.None, KeyOf(keys, CommandValues.ModeFM));
    }

    [Fact]
    public void The_old_keys_can_be_given_back_and_survive_a_restart()
    {
        // DIGU on Alt+D and Logging mode on Ctrl+Shift+L, chosen after the move.
        // The log's own Alt+D is another scope and takes nothing from it.
        SaveOldFile(defaultsRecorded: true);
        var keys = Load();
        Assert.True(keys.ApplyBinding(CommandValues.ModeDIGU, Keys.D | Keys.Alt, stealConflicts: false));
        Assert.True(keys.ApplyBinding(CommandValues.ToggleLoggingMode, Keys.L | Keys.Control | Keys.Shift, stealConflicts: false));
        for (int launch = 0; launch < 2; launch++)
        {
            keys = Load();
            Assert.Equal(Keys.D | Keys.Alt, KeyOf(keys, CommandValues.ModeDIGU));
            Assert.Equal(Keys.L | Keys.Control | Keys.Shift, KeyOf(keys, CommandValues.ToggleLoggingMode));
        }
    }

    [Fact]
    public void An_explicitly_unbound_mode_stays_unbound_across_the_move_and_reload()
    {
        SaveOldFile(true, rows => rows[CommandValues.ModeFM].Key = Keys.None);
        for (int launch = 0; launch < 2; launch++)
        {
            var keys = Load();
            Assert.Equal(Keys.None, KeyOf(keys, CommandValues.ModeFM));
            Assert.Null(keys.Lookup(Moved[CommandValues.ModeFM].New));
            Assert.Equal(Moved[CommandValues.ModeUSB].New, KeyOf(keys, CommandValues.ModeUSB));
        }
    }

    [Fact]
    public void Mode_hints_follow_the_current_map_including_unbound_and_reassigned_keys()
    {
        SaveOldFile(true, rows => rows[CommandValues.SpeakRXFilter].Key = Moved[CommandValues.ModeFM].New);
        var keys = Load();
        foreach (string mode in new[] { "USB", "LSB", "CW", "AM", "FM", "DIGU", "DIGL" })
        {
            var id = Enum.Parse<CommandValues>("Mode" + mode);
            Assert.Equal(id, NativeMenuBar.ModeCommand(mode));
            string expected = mode is "FM" or "DIGU" or "DIGL" ? "" : "\tAlt+Shift+" + mode[0];
            Assert.Equal(expected, NativeMenuBar.ModeShortcut(keys, id));
        }
        Assert.Null(NativeMenuBar.ModeCommand("DSB"));
        Assert.Equal("\tAlt+M", NativeMenuBar.ModeShortcut(keys, CommandValues.ModeNext));
        Assert.Equal("\tAlt+Shift+M", NativeMenuBar.ModeShortcut(keys, CommandValues.ModePrev));
        Assert.True(keys.ApplyBinding(CommandValues.ModeFM, Keys.F22 | Keys.Alt, false));
        Assert.Equal("\tAlt+F22", NativeMenuBar.ModeShortcut(keys, CommandValues.ModeFM));
        Assert.True(keys.ApplyBinding(CommandValues.ModeNext, Keys.None, false));
        Assert.Equal("", NativeMenuBar.ModeShortcut(keys, CommandValues.ModeNext));
    }
}
