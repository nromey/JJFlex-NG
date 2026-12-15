---
tasks: [1306]
settings: [AudioOutputConfig.RequireCallsignToTransmit = false]
spoken: [settings.license.require_callsign_label, settings.operators.no_callsign_transmit, settings.operators.callsign_check_off_button, connect.startup.no_callsign_reminder_body]
menus: ["Radio, Operators", "Tools, Settings"]
confirmed: 2026-12-12
---
- You can require a callsign before JJ Flexible starts a transmission, enables VOX, or enables CW break-in. The check applies to all operators using the currently active Windows user account. It's off unless you turn it on. From the Tools menu, open Settings, select the License tab and check “Require a callsign to transmit”.
- If the callsign check stops you from transmitting, you'll hear how to enter a callsign under “Operators” on the Radio menu or turn the check off on the License tab in Settings. If it stops a check in the Check Your Audio tool, you can choose “Turn off the callsign check” there.
- The startup reminder in JJ Flexible Radio Access now explains where to enter a missing operator callsign for logging and other callsign features. The reminder has a "Don't show this again" checkbox and does not appear on the launch that creates the first operator.
