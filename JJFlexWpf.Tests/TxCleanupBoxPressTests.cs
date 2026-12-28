using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows.Controls;
using JJFlexWpf.Controls;
using JJFlexWpf.Dialogs;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// The transmit clean-up boxes pressed twice while keyed (#1531). A switch
/// asked for while keyed waits for the unkey, and the box goes on showing what
/// is in force; so a second press ticks the same way again, and a box that
/// asked for what it now shows asked for the same thing twice. Each box asks
/// for the other way from the LAST REQUEST, as the Transmit menu does: two
/// presses end where they began. Home's rows and the editor's boxes alike.
/// </summary>
/// <remarks>
/// Windowless: the panel and the dialog are uninitialized objects, their own
/// row builders run on a private STA thread with no presentation source, and a
/// press is the box flipping, which is all a press is to the handler.
/// </remarks>
[Collection("Transmit conditioning statics")]
public sealed class TxCleanupBoxPressTests
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    public TxCleanupBoxPressTests() => NoiseReductionPerChannelTests.AssertWindowless();

    private sealed class Bridge : IDisposable
    {
        public readonly TxGateOwnerTests.Context X = new();
        public readonly NoiseFixture F = new();
        public Bridge()
        {
            typeof(NoiseFixture).GetField("_transmit", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(F, X.Chain);
            F.Noise.TransmitGate = new AppTransmitGate();
            TxAudioConditioning.ApplySetup(new TxNoiseSetup());
            X.Buffer();
        }
        public void Key() { X.Keyed = true; X.Buffer(); }
        public void Unkey() { X.Keyed = false; X.Chain.ApplyDeferred(); X.Buffer(); }
        public void Dispose() { F.Dispose(); X.Dispose(); }
    }

    private static bool Asked(string which) => Read(which, TxAudioConditioning.AskedShaping() is var s ? (s.Compressor, s.Limiter, s.Clarity) : default);
    private static bool InForce(string which) => Read(which, (TxAudioConditioning.CompressorSetup, TxAudioConditioning.LimiterSetup, TxAudioConditioning.ClaritySetup));
    private static bool Read(string which, (TxCompressorSetup C, TxLimiterSetup L, TxClaritySetup K) s) => which switch
    {
        "compressor" => s.C.Enabled,
        "limiter" => s.L.Enabled,
        "clarity" => s.K.Enabled,
        "brightness" => s.K.HighBand.Enabled,
        _ => s.K.LowBand.Enabled,
    };

    private static void Set(object on, string field, object? value) => on.GetType().GetField(field, Any)!.SetValue(on, value);
    private static object Get(object on, string field) => on.GetType().GetField(field, Any)!.GetValue(on)!;

    public static IEnumerable<object[]> Boxes()
    {
        yield return new object[] { "_txCompressorOn", "compressor" };
        yield return new object[] { "_txLimiterOn", "limiter" };
        yield return new object[] { "_txClarityOn", "clarity" };
        yield return new object[] { "_txClarityHighOn", "brightness" };
        yield return new object[] { "_txClarityLowOn", "fullness" };
    }

    public static IEnumerable<object[]> EditorBoxes()
    {
        yield return new object[] { "_compressorOn", "compressor", TxShapingEditorSections.Dynamics };
        yield return new object[] { "_limiterOn", "limiter", TxShapingEditorSections.Dynamics };
        yield return new object[] { "_clarityOn", "clarity", TxShapingEditorSections.Clarity };
        yield return new object[] { "_clarityHighOn", "brightness", TxShapingEditorSections.Clarity };
        yield return new object[] { "_clarityLowOn", "fullness", TxShapingEditorSections.Clarity };
    }

    [Theory]
    [MemberData(nameof(Boxes))]
    public void Two_presses_of_Homes_box_while_keyed_leave_the_last_request_where_it_began(string box, string which)
    {
        using var b = new Bridge();
        OnSta(() => PressTwiceWhileKeyed(b, (CheckBox)Get(Panel(b), box), which));
    }

    [Theory]
    [MemberData(nameof(EditorBoxes))]
    public void Two_presses_of_the_editors_box_while_keyed_leave_the_last_request_where_it_began(string box, string which, TxShapingEditorSections show)
    {
        using var b = new Bridge();
        OnSta(() => PressTwiceWhileKeyed(b, (CheckBox)Get(Editor(b, show), box), which));
    }

    [Theory]
    [InlineData("_txClarityHighOn", false)]
    [InlineData("_txClarityLowOn", false)]
    [InlineData("_clarityHighOn", true)]
    [InlineData("_clarityLowOn", true)]
    public void Undoing_a_held_band_press_preserves_the_loaded_preset(string name, bool editor)
    {
        using var b = new Bridge();
        b.F.Noise.LoadClarityPreset(JJPortaudio.ClarityPresets.Gentle, "test");
        b.X.Buffer();
        var preset = b.F.Noise.ClarityPresetInPlace;
        Assert.NotNull(preset);
        OnSta(() =>
        {
            object host = editor ? Editor(b, TxShapingEditorSections.Clarity) : Panel(b);
            var box = (CheckBox)Get(host, name);
            void Press() => box.IsChecked = box.IsChecked != true;
            b.Key();
            Press();
            Press();
            b.Unkey();
            Assert.Equal(preset!.Settings, TxAudioConditioning.ClaritySetup.ToSettings());
            Assert.Same(preset, b.F.Noise.ClarityPresetInPlace);
            b.Key();
            Press();
            b.Unkey();
            Assert.Null(b.F.Noise.ClarityPresetInPlace);
            Assert.Empty(TxAudioConditioning.ClaritySetup.PresetId);
        });
    }

    private static void PressTwiceWhileKeyed(Bridge b, CheckBox box, string which)
    {
        void Press() => box.IsChecked = box.IsChecked != true;   // what the operator's Space does, and all of it the handler sees

        // The control: unkeyed, one press changes it and the box shows it.
        bool began = InForce(which);
        Press(); b.X.Buffer();
        Assert.Equal(!began, InForce(which));
        Assert.Equal(!began, box.IsChecked);
        Press(); b.X.Buffer();
        Assert.Equal(began, InForce(which));

        b.Key();
        Press();
        Assert.Equal(!began, Asked(which));      // asked for
        Assert.Equal(began, InForce(which));     // and waiting for the unkey
        Assert.Equal(began, box.IsChecked);      // the box shows what is in force, so the next press ticks the same way
        Press();
        Assert.Equal(began, Asked(which));       // the other way from the last request
        Press();
        Assert.Equal(!began, Asked(which));
        Press();
        b.Unkey();
        Assert.Equal(began, InForce(which));
    }

    private static ScreenFieldsPanel Panel(Bridge b)
    {
        var panel = (ScreenFieldsPanel)RuntimeHelpers.GetUninitializedObject(typeof(ScreenFieldsPanel));
        Set(panel, "TxContent", new StackPanel());
        Set(panel, "_txDynamicsFields", new List<(CycleFieldControl, DynamicsLever, IReadOnlyList<(double, string)>)>());
        panel.TransmitNoiseForTest = b.F.Noise;
        typeof(ScreenFieldsPanel).GetMethod("BuildTransmitDynamicsRows", Any)!.Invoke(panel, null);
        typeof(ScreenFieldsPanel).GetMethod("RefreshTransmitDynamicsValues", Any)!.Invoke(panel, null);
        return panel;
    }

    private static TxDynamicsEditorDialog Editor(Bridge b, TxShapingEditorSections show)
    {
        const string source = "dynamics editor";
        var editor = (TxDynamicsEditorDialog)RuntimeHelpers.GetUninitializedObject(typeof(TxDynamicsEditorDialog));
        Set(editor, "_model", b.F.Noise.DynamicsEditor(source));
        Set(editor, "_noise", b.F.Noise);
        Set(editor, "_source", source);
        Set(editor, "_show", show);
        Set(editor, "_sections", new StackPanel());
        Set(editor, "_status", new TextBlock());
        Set(editor, "_fields", new List<(ValueFieldControl, DynamicsLever)>());
        foreach (var name in new[] { "_compressorOn", "_limiterOn", "_handoff", "_clarityOn", "_clarityHighOn", "_clarityLowOn" }) Set(editor, name, new CheckBox());
        foreach (var name in new[] { "_clarityPreset", "_clarityHighHarmonics", "_clarityLowHarmonics", "_preset", "_mode" }) Set(editor, name, new ComboBox());
        typeof(TxDynamicsEditorDialog).GetMethod(show == TxShapingEditorSections.Clarity ? "BuildClaritySections" : "BuildDynamicsSections", Any)!.Invoke(editor, null);
        typeof(TxDynamicsEditorDialog).GetMethod("Refresh", Any)!.Invoke(editor, null);
        return editor;
    }

    private static void OnSta(Action body)
    {
        Exception? failure = null;
        var thread = new Thread(() => { try { body(); } catch (Exception ex) { failure = ex; } });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(60)), "the test thread did not finish");
        if (failure != null) throw new Xunit.Sdk.XunitException(failure.ToString());
    }
}
