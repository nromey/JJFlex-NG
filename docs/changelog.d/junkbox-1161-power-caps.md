---
tasks: [1161, 1390, 1418]
settings: [LicenseConfig.EnforceTxRules = true, LicenseConfig.SayTransmitHoldChanges = true, RadioConfig.SixtyMeterChannelCapWatts = 100, RadioConfig.SixtyMeterSegmentCapWatts = 9]
spoken: [settings.license.enforce_tx_rules_label, settings.license.say_transmit_hold_label, settings.profile.sixty_power_group, settings.profile.sixty_power_part97_button, audio.transmit_hold.amplifier_note, audio.tune.refused_sixty_dial]
menus: ["Settings, License", "Settings, Per-radio settings"]
confirmed: 2026-12-16
---
- JJ Flexible now keeps your transmit and tune power within a limit for where you transmit. On 60 meters each radio has two limits, one for the channels and one for the segment. They start at 100 watts and 9 watts, Part 97's figures for a dipole with no amplifier, and you set them for your own station under 60 meter power limits on the Per-radio settings tab in Settings. The Use the Part 97 figures button puts those two back, and an empty box means no limit there. On 30 meters the limit is 200 watts, and a Novice or Technician license holds 200 watts on its HF segments. When your power is lowered to fit, you hear it once, and when you move somewhere the limit no longer applies, your own power comes back. The limits work while the **Enforce 60 and 30 meter transmit rules** checkbox on the License tab is checked, which it is unless you clear it; that is the old **Enforce 60 meter transmit rules** checkbox with a new name, because it now covers 30 meters too.
- If you would rather not hear when power or a filter is held, clear **Say when power or a filter is held to a limit** on the License tab in Settings. The limits still hold; only those sentences go quiet.
- The transmit power and tune power fields stop at the limit for where you are, and a number typed above it is turned away with the limit and the reason.
- On 60 meters your transmit filter is narrowed to fit the channel or the segment, and put back when you leave.
- With an external amplifier in operate, the first time you reach one of these limits on each connection, JJ Flexible reminds you that the limit holds the power your radio puts out to drive the amplifier, not the amplifier's own output.
- Dummy Load mode holds the lowest power your radio allows, 1 watt on a 6300, instead of refusing to turn on there. It keeps the power down through quick band changes, keeps at it while something else raises the power, and tells you plainly what power the radio is really at when it cannot hold it.
- When the radio will not tune on 60 meters, the answer now says why: the frequency is not on the channel's dial, the mode or the filter does not fit, or the frequency is on no channel and outside the segment.
