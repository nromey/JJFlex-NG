using System;
using Radios;

namespace JJFlexWpf.Controls;

/// <summary>
/// Put <see cref="RadioPowerFloor"/> on a field an operator enters power in
/// (#859): the arrows stop at the floor and a typed value under it is refused
/// aloud. The field still shows whatever the radio reports. Asked at each press,
/// so a field built before the radio is known needs nothing further, and every
/// other radio is untouched.
/// </summary>
/// <remarks>
/// <para><b>And the power ceiling beside it</b> (the transmit power caps, #1161):
/// Dummy Load mode, the 60 m figures, the 30 m and licence class limits, from
/// <see cref="FlexBase.CurrentPowerCeiling"/>. The arrows, Page Up and End stop
/// there, and a typed value above it is refused aloud, naming the limit. Both
/// limits go through <see cref="PowerFieldLimits"/>, one typed-value refusal with
/// the floor's asked first: a field has ONE refusal, and a second assigner would
/// silently replace the floor's. Off any capped place the ceiling is none and the
/// field behaves as before.</para>
/// <para>Not in the transverter's dBm personality, where the field is drive in
/// dBm and no cap applies.</para>
/// </remarks>
internal static class PowerFieldFloor
{
    /// <param name="field">The power field.</param>
    /// <param name="rig">The radio attached now.</param>
    /// <param name="inWatts">False while the field holds something other than watts. Null: always watts.</param>
    /// <param name="tune">The field is tune power, not transmit power: its refusal reads tune power's word.</param>
    public static void Apply(ValueFieldControl field, Func<FlexBase?> rig, Func<bool>? inWatts = null, bool tune = false)
    {
        field.OperatorFloor = () => inWatts?.Invoke() == false ? int.MinValue : RadioPowerFloor.Watts(rig()?.RadioModel);
        field.OperatorCeiling = () => inWatts?.Invoke() == false ? int.MaxValue : PowerFieldLimits.Highest(Ceiling(rig()));
        field.OperatorCeilingReason = () => inWatts?.Invoke() == false ? null : PowerFieldLimits.CeilingReason(Ceiling(rig()), Scale(rig()));
        // The radio's own word, never the field's display (repair round 3, item 3):
        // an ordinary write moves the display the moment it is sent.
        field.TypedValueRefusal = typed => inWatts?.Invoke() == false
            ? null : PowerFieldLimits.TypedRefusal(rig()?.RadioModel, Ceiling(rig()), Scale(rig()), typed,
                rig()?.PowerTheRadioConfirmed(tune), rig()?.PowerTheRadioMayBeAt(tune));
    }

    private static PowerCeiling? Ceiling(FlexBase? r) => r?.CurrentPowerCeiling();

    private static PowerScale Scale(FlexBase? r) => r?.CurrentPowerScale() ?? PowerScale.Standard;
}
