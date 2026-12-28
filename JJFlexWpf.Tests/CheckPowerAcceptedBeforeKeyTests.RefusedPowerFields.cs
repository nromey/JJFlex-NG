using System;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using JJFlexWpf.Controls;
using JJFlexWpf.Dialogs;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// #1530: a power field whose change a check refused stays quiet. The field
/// used to say its own value over the reason ("cancelled at word 0 of 9 after
/// 11 ms, by us"), and typed entry said it again two seconds later.
/// </summary>
/// <remarks>
/// The real fields, built unhosted on a private STA thread with no
/// presentation source, against a real check holding a rig that no radio is
/// behind. Speech is recorded and never rendered. What a reader makes of a
/// focused field's name is the bench's.
/// </remarks>
public sealed partial class CheckPowerAcceptedBeforeKeyTests
{
    private static void OnStaThread(Action body)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { body(); }
            catch (TargetInvocationException ex) { failure = ex.InnerException ?? ex; }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(40)), "The STA thread did not finish.");
        if (failure != null) throw new InvalidOperationException(failure.ToString(), failure);
    }

    /// <summary>One of the four fields, wired to the rig by the code that wires it in the app.</summary>
    private static ValueFieldControl PowerField(FlexBase rig, string where)
    {
        if (where.StartsWith("Home", StringComparison.Ordinal))
        {
            var panel = (ScreenFieldsPanel)RuntimeHelpers.GetUninitializedObject(typeof(ScreenFieldsPanel));
            Set(typeof(ScreenFieldsPanel), panel, "TxContent", new StackPanel());
            Set(typeof(ScreenFieldsPanel), panel, "_rig", rig);
            Set(typeof(ScreenFieldsPanel), panel, "TxExpander", new Expander());
            Set(typeof(System.Windows.Threading.DispatcherObject), panel, "_dispatcher",
                System.Windows.Threading.Dispatcher.CurrentDispatcher);
            // The lists its field initializers would have made.
            foreach (var f in typeof(ScreenFieldsPanel).GetFields(Any))
                if (f.FieldType.IsGenericType && f.FieldType.GetGenericTypeDefinition() == typeof(System.Collections.Generic.List<>))
                    f.SetValue(panel, Activator.CreateInstance(f.FieldType));
            typeof(ScreenFieldsPanel).GetMethod("BuildTXControls", Any)!.Invoke(panel, null);
            return (ValueFieldControl)typeof(ScreenFieldsPanel)
                .GetField(where == "Home tune" ? "_tunePowerControl" : "_txPowerControl", Any)!.GetValue(panel)!;
        }
        var dialog = (PowerDialog)RuntimeHelpers.GetUninitializedObject(typeof(PowerDialog));
        ValueFieldControl rf = new(), tune = new();
        rf.Setup("TX Power", 0, 100, 1);
        tune.Setup("Tune Power", 0, 100, 1);
        Set(typeof(PowerDialog), dialog, "RfPowerField", rf);
        Set(typeof(PowerDialog), dialog, "TunePowerField", tune);
        Set(typeof(PowerDialog), dialog, "_rig", rig);
        typeof(PowerDialog).GetMethod("WirePowerFields", Any)!.Invoke(dialog, null);
        return where == "Power dialog tune" ? tune : rf;
    }

    private static void Show(ValueFieldControl field, int value)
    {
        field.SuppressEvents = true;
        field.Value = value;
        field.SuppressEvents = false;
    }

    [Theory]
    [InlineData("Home transmit", false)]
    [InlineData("Home transmit", true)]
    [InlineData("Home tune", false)]
    [InlineData("Home tune", true)]
    [InlineData("Power dialog transmit", false)]
    [InlineData("Power dialog transmit", true)]
    [InlineData("Power dialog tune", false)]
    [InlineData("Power dialog tune", true)]
    public void A_power_field_the_check_refused_gives_the_reason_and_nothing_else(string where, bool typed)
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.Monitor, AudioCheckPowerModes.LowPower, lowPowerWatts: 10);
            Assert.True(b.Start(), "the check did not key: " + string.Join(" / ", b.Commands));
            Assert.True(b.Rig.CheckHoldsTransmitter);
            int from = b.Commands.Length;
            OnStaThread(() =>
            {
                var field = PowerField(b.Rig, where);
                int radios = where.EndsWith("tune", StringComparison.Ordinal) ? b.Rig.TunePower : b.Rig.XmitPower;
                Show(field, radios);
                ForgetTheLastRefusal(b.Rig);
                // A focused field's new name is read out unasked, so the refused
                // number must never be one.
                var names = new System.Collections.Generic.List<string>();
                System.ComponentModel.DependencyPropertyDescriptor
                    .FromProperty(AutomationProperties.NameProperty, typeof(ValueFieldControl))
                    .AddValueChanged(field, (_, _) => names.Add(AutomationProperties.GetName(field)));
                var said = Listen();
                if (typed)
                {
                    foreach (var key in new[] { Key.D3, Key.D0 })
                        if (!field.TypingANumber()) typeof(ValueFieldControl).GetMethod("BeginNumberEntry", Any)!.Invoke(field, new object[] { key });
                        else typeof(ValueFieldControl).GetMethod("HandleNumberEntryKey", Any)!.Invoke(field, new object[] { key });
                    said = Listen();
                    names.Clear();
                    typeof(ValueFieldControl).GetMethod("HandleNumberEntryKey", Any)!.Invoke(field, new object[] { Key.Enter });
                }
                else typeof(ValueFieldControl).GetMethod("AdjustValue", Any)!.Invoke(field, new object[] { 1 });
                // Later too: a swept value waits in the coalescer, a typed one in the queue.
                Thread.Sleep(2500);
                Assert.Equal(new[] { NotDuringCheck }, said());
                Assert.Equal(radios, field.Value);
                Assert.DoesNotContain(names, n => n.Contains(typed ? "30" : (radios + 1).ToString(), StringComparison.Ordinal));
            });
            b.R.RunQueued();
            Assert.DoesNotContain(b.Commands.Skip(from), c => c.StartsWith("transmit set", StringComparison.Ordinal));
        });
    }

    [Theory]
    [InlineData("Home transmit")]
    [InlineData("Power dialog transmit")]
    public void Control_a_change_the_check_allows_is_still_said_by_the_field(string where)
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.Monitor, AudioCheckPowerModes.LowPower, lowPowerWatts: 10);
            Assert.True(b.Start(), "the check did not key: " + string.Join(" / ", b.Commands));
            OnStaThread(() =>
            {
                var field = PowerField(b.Rig, where);
                Show(field, 10);
                var said = Listen();
                typeof(ValueFieldControl).GetMethod("AdjustValue", Any)!.Invoke(field, new object[] { -1 });
                Thread.Sleep(1500);
                Assert.Contains(said(), s => s.Contains("9", StringComparison.Ordinal));
                Assert.DoesNotContain(NotDuringCheck, said());
                Assert.Equal(9, field.Value);
            });
        });
    }

    private static void ForgetTheLastRefusal(FlexBase rig) => Set(typeof(FlexBase), rig, "_lastCheckHoldsSpokenMs", 0L);
}

internal static class ValueFieldEntryState
{
    internal static bool TypingANumber(this ValueFieldControl field) =>
        (bool)typeof(ValueFieldControl).GetField("_numberEntryMode", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(field)!;
}
