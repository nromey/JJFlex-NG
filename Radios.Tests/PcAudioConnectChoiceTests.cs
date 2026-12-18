using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Radios;
using Xunit;

namespace Radios.Tests;

/// <summary>
/// #694: PC audio's on-connect choice as one of five outcomes, over all twelve
/// stored combinations of the three fields. The guarantee: after any choice the
/// operator can make, <see cref="RadioConfig.DesiredPcAudioOnConnect"/> asks for
/// what the chosen item says, so nothing chosen is ignored at the next connect.
/// </summary>
[Collection(RadioConfigStaticsCollection.Name)]
public sealed class PcAudioConnectChoiceTests : IDisposable
{
    private const string Serial = "1234-5678-8600-0694";
    private const string Other = "1234-5678-6300-0695";
    private readonly RadioConfigStaticsScope _scope = new(nameof(PcAudioConnectChoiceTests));

    public void Dispose() => _scope.Dispose();

    private static readonly PcAudioConnectOutcome[] Actionable =
    {
        PcAudioConnectOutcome.OnThenAsLeft, PcAudioConnectOutcome.OffThenAsLeft,
        PcAudioConnectOutcome.AlwaysOn, PcAudioConnectOutcome.AlwaysOff,
    };

    /// <summary>Every stored combination: three modes, the known flag, the value.</summary>
    public static IEnumerable<object[]> Stored()
    {
        foreach (PcAudioOnConnectModes mode in Enum.GetValues(typeof(PcAudioOnConnectModes)))
            foreach (bool known in new[] { false, true })
                foreach (bool on in new[] { false, true })
                    yield return new object[] { mode, known, on };
    }

    public static IEnumerable<object[]> StoredCrossChoices() =>
        from s in Stored() from c in Actionable select new object[] { s[0], s[1], s[2], c };

    private static RadioConfig Config(PcAudioOnConnectModes mode, bool known, bool on) =>
        new() { RadioId = Serial, PcAudioOnConnect = mode, PcAudioLastStateKnown = known, PcAudioLastOn = on };

    [Fact]
    public void Twelve_stored_combinations_are_enumerated()
    {
        Assert.Equal(12, Stored().Count());
        Assert.Equal(48, StoredCrossChoices().Count());
    }

    [Theory]
    [MemberData(nameof(Stored))]
    public void From_reads_what_connect_does(PcAudioOnConnectModes mode, bool known, bool on)
    {
        var cfg = Config(mode, known, on);
        var outcome = PcAudioConnectChoice.From(cfg);
        var expected = mode switch
        {
            PcAudioOnConnectModes.AlwaysOn => PcAudioConnectOutcome.AlwaysOn,      // history ignored
            PcAudioOnConnectModes.AlwaysOff => PcAudioConnectOutcome.AlwaysOff,
            _ => !known ? PcAudioConnectOutcome.NotChosenYet                       // whatever the value says
                : on ? PcAudioConnectOutcome.OnThenAsLeft : PcAudioConnectOutcome.OffThenAsLeft,
        };
        Assert.Equal(expected, outcome);
        Assert.Equal(cfg.DesiredPcAudioOnConnect, PcAudioConnectChoice.AtConnect(outcome));
    }

    [Theory]
    [MemberData(nameof(StoredCrossChoices))]
    public void Every_choice_on_every_stored_state_is_what_connect_asks_for(
        PcAudioOnConnectModes mode, bool known, bool on, PcAudioConnectOutcome chosen)
    {
        var cfg = Config(mode, known, on);
        PcAudioConnectChoice.ApplyTo(cfg, chosen);

        Assert.Equal(PcAudioConnectChoice.AtConnect(chosen), cfg.DesiredPcAudioOnConnect);
        Assert.Equal(chosen, PcAudioConnectChoice.From(cfg));
        switch (chosen)
        {
            case PcAudioConnectOutcome.OnThenAsLeft:
            case PcAudioConnectOutcome.OffThenAsLeft:
                Assert.Equal(PcAudioOnConnectModes.RememberLast, cfg.PcAudioOnConnect);
                Assert.True(cfg.PcAudioLastStateKnown);
                Assert.Equal(chosen == PcAudioConnectOutcome.OnThenAsLeft, cfg.PcAudioLastOn);
                break;
            default:
                // An Always choice sets the mode only; the remembered history stays.
                Assert.Equal(chosen == PcAudioConnectOutcome.AlwaysOn ? PcAudioOnConnectModes.AlwaysOn : PcAudioOnConnectModes.AlwaysOff,
                    cfg.PcAudioOnConnect);
                Assert.Equal(known, cfg.PcAudioLastStateKnown);
                Assert.Equal(on, cfg.PcAudioLastOn);
                break;
        }
    }

    [Theory]
    [MemberData(nameof(StoredCrossChoices))]
    public void ApplyTo_says_whether_it_changed_anything(
        PcAudioOnConnectModes mode, bool known, bool on, PcAudioConnectOutcome chosen)
    {
        var before = Config(mode, known, on);
        var cfg = Config(mode, known, on);
        bool changed = PcAudioConnectChoice.ApplyTo(cfg, chosen);
        bool differs = before.PcAudioOnConnect != cfg.PcAudioOnConnect
            || before.PcAudioLastStateKnown != cfg.PcAudioLastStateKnown || before.PcAudioLastOn != cfg.PcAudioLastOn;
        Assert.Equal(differs, changed);
    }

    [Theory]
    [MemberData(nameof(Stored))]
    public void Not_chosen_yet_writes_nothing(PcAudioOnConnectModes mode, bool known, bool on)
    {
        var cfg = Config(mode, known, on);
        Assert.False(PcAudioConnectChoice.ApplyTo(cfg, PcAudioConnectOutcome.NotChosenYet));
        Assert.Equal(mode, cfg.PcAudioOnConnect);
        Assert.Equal(known, cfg.PcAudioLastStateKnown);
        Assert.Equal(on, cfg.PcAudioLastOn);
    }

    [Fact]
    public void Not_chosen_yet_is_offered_only_while_it_is_the_loaded_state()
    {
        foreach (PcAudioConnectOutcome loaded in Enum.GetValues(typeof(PcAudioConnectOutcome)))
        {
            var offered = PcAudioConnectChoice.Offered(loaded);
            Assert.Equal(Actionable, offered.Take(4));
            Assert.Equal(loaded == PcAudioConnectOutcome.NotChosenYet, offered.Contains(PcAudioConnectOutcome.NotChosenYet));
            Assert.Contains(loaded, offered);
        }
    }

    [Fact]
    public void The_audio_tabs_mode_for_each_outcome()
    {
        Assert.Equal(PcAudioOnConnectModes.RememberLast, PcAudioConnectChoice.ModeOf(PcAudioConnectOutcome.NotChosenYet));
        Assert.Equal(PcAudioOnConnectModes.RememberLast, PcAudioConnectChoice.ModeOf(PcAudioConnectOutcome.OnThenAsLeft));
        Assert.Equal(PcAudioOnConnectModes.RememberLast, PcAudioConnectChoice.ModeOf(PcAudioConnectOutcome.OffThenAsLeft));
        Assert.Equal(PcAudioOnConnectModes.AlwaysOn, PcAudioConnectChoice.ModeOf(PcAudioConnectOutcome.AlwaysOn));
        Assert.Equal(PcAudioOnConnectModes.AlwaysOff, PcAudioConnectChoice.ModeOf(PcAudioConnectOutcome.AlwaysOff));
    }

    /// <summary>
    /// The batch 14 trap, pinned as the case the new choice avoids: the existing
    /// remembered-choice writer on a radio stored as Always off records "on" and
    /// connect still asks for off. A choice through <see cref="PcAudioConnectChoice"/>
    /// is never ignored that way.
    /// </summary>
    [Fact]
    public void Positive_control_the_remembered_choice_alone_is_ignored_under_always_off()
    {
        Assert.True(RadioConfig.Update(Serial, c => { c.PcAudioOnConnect = PcAudioOnConnectModes.AlwaysOff; }));
        RadioConfig.RecordPcAudioUserChoice(Serial, true);
        var cfg = RadioConfig.LoadForRadio(Serial);
        Assert.True(cfg.PcAudioLastStateKnown);
        Assert.True(cfg.PcAudioLastOn);
        Assert.False(cfg.DesiredPcAudioOnConnect);

        Assert.True(RadioConfig.Update(Serial, c => { PcAudioConnectChoice.ApplyTo(c, PcAudioConnectOutcome.OnThenAsLeft); }));
        Assert.True(RadioConfig.LoadForRadio(Serial).DesiredPcAudioOnConnect);
    }

    private string Dir => _scope.Directory;
    private string FileOf(string id) => _scope.PathTo("radios", id, "config.xml");

    [Fact]
    public void Applied_inside_the_locked_update_only_the_three_fields_change_and_no_other_radio()
    {
        Assert.True(RadioConfig.Update(Dir, Serial, c =>
        {
            c.Nickname = "Shack"; c.FixedHolePunchPort = 4999; c.SmeterInDbm = true;
            c.PcAudioOnConnect = PcAudioOnConnectModes.AlwaysOn; c.PcAudioLastStateKnown = false;
        }));
        Assert.True(RadioConfig.Update(Dir, Other, c => { c.Nickname = "Field"; }));
        string otherBefore = File.ReadAllText(FileOf(Other));
        var before = RadioConfig.Load(Dir, Serial);

        Assert.True(RadioConfig.Update(Dir, Serial, fresh => PcAudioConnectChoice.ApplyTo(fresh, PcAudioConnectOutcome.OffThenAsLeft)));

        var after = RadioConfig.Load(Dir, Serial);
        Assert.Equal(PcAudioOnConnectModes.RememberLast, after.PcAudioOnConnect);
        Assert.True(after.PcAudioLastStateKnown);
        Assert.False(after.PcAudioLastOn);
        Assert.Equal(before.Nickname, after.Nickname);
        Assert.Equal(before.FixedHolePunchPort, after.FixedHolePunchPort);
        Assert.Equal(before.SmeterInDbm, after.SmeterInDbm);
        // Everything else in the file is what it was, field for field: only the
        // three PC audio fields are rewritten.
        string Normal(RadioConfig c) { c.PcAudioOnConnect = 0; c.PcAudioLastStateKnown = false; c.PcAudioLastOn = false; return Serialized(c); }
        Assert.Equal(Normal(RadioConfig.Load(Dir, Serial)), Normal(before));
        Assert.Equal(otherBefore, File.ReadAllText(FileOf(Other)));
    }

    private static string Serialized(RadioConfig c)
    {
        var s = new System.Xml.Serialization.XmlSerializer(typeof(RadioConfig));
        using var w = new StringWriter();
        s.Serialize(w, c);
        return w.ToString();
    }

    [Fact]
    public void A_malformed_serial_writes_nothing()
    {
        Assert.False(RadioConfig.Update(Dir, "not a serial", fresh => PcAudioConnectChoice.ApplyTo(fresh, PcAudioConnectOutcome.AlwaysOn)));
        Assert.False(Directory.Exists(Path.Combine(Dir, "radios", "not a serial")));
    }

    /// <summary>The dialog read the radio as Not chosen yet; before its commit another
    /// writer recorded "on". The choice is applied to the fresh copy, so the result is
    /// exactly what the chosen item says and nothing read earlier is copied back.</summary>
    [Theory]
    [InlineData(PcAudioConnectOutcome.OffThenAsLeft, true, false)]
    [InlineData(PcAudioConnectOutcome.AlwaysOff, true, true)]
    public void A_remembered_value_written_between_load_and_commit_is_replaced_only_as_the_choice_says(
        PcAudioConnectOutcome chosen, bool knownAfter, bool onAfter)
    {
        Assert.True(RadioConfig.Update(Dir, Serial, c => { c.Nickname = "Shack"; }));
        var loaded = RadioConfig.Load(Dir, Serial);
        Assert.Equal(PcAudioConnectOutcome.NotChosenYet, PcAudioConnectChoice.From(loaded));

        Assert.True(RadioConfig.Update(Dir, Serial, c => { c.PcAudioLastStateKnown = true; c.PcAudioLastOn = true; }));
        Assert.True(RadioConfig.Update(Dir, Serial, fresh => PcAudioConnectChoice.ApplyTo(fresh, chosen)));

        var after = RadioConfig.Load(Dir, Serial);
        Assert.Equal(chosen, PcAudioConnectChoice.From(after));
        Assert.Equal(knownAfter, after.PcAudioLastStateKnown);
        Assert.Equal(onAfter, after.PcAudioLastOn);
    }

    /// <summary>A mode this build does not know, left untouched, survives; a choice
    /// made replaces it, which is a decision made in this build.</summary>
    [Fact]
    public void An_unknown_stored_mode_survives_until_a_choice_is_made()
    {
        string path = FileOf(Serial);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path,
            "<?xml version=\"1.0\"?>\r\n<RadioConfig xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\" xmlns:xsd=\"http://www.w3.org/2001/XMLSchema\">\r\n"
            + "  <Version>1</Version>\r\n  <RadioId>" + Serial + "</RadioId>\r\n"
            + "  <PcAudioOnConnect>FromANewerBuild</PcAudioOnConnect>\r\n</RadioConfig>\r\n");
        var loaded = RadioConfig.Load(Dir, Serial);
        Assert.Equal("FromANewerBuild", loaded.PcAudioOnConnectXml);
        Assert.Equal(PcAudioConnectOutcome.NotChosenYet, PcAudioConnectChoice.From(loaded));

        // Untouched: Not chosen yet writes nothing, and another field's save keeps the text.
        Assert.True(RadioConfig.Update(Dir, Serial, fresh => PcAudioConnectChoice.ApplyTo(fresh, PcAudioConnectOutcome.NotChosenYet)));
        Assert.True(RadioConfig.Update(Dir, Serial, c => { c.Nickname = "Shack"; }));
        Assert.Equal("FromANewerBuild", RadioConfig.Load(Dir, Serial).PcAudioOnConnectXml);

        // Chosen: replaced, even with the outcome it read as.
        Assert.True(RadioConfig.Update(Dir, Serial, fresh => PcAudioConnectChoice.ApplyTo(fresh, PcAudioConnectOutcome.OnThenAsLeft)));
        var after = RadioConfig.Load(Dir, Serial);
        Assert.Equal(PcAudioOnConnectModes.RememberLast, after.PcAudioOnConnect);
        Assert.Equal("RememberLast", after.PcAudioOnConnectXml);
    }
}
