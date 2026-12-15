---
tasks: [1161]
settings: [LicenseConfig.EnforceTxRules = true]
spoken: [settings.license.enforce_tx_rules_label, audio.ptt.blocked_sixty_meter_dial, audio.ptt.blocked_sixty_meter_emission, audio.ptt.blocked_sixty_meter_outside]
confirmed: 2026-12-12
---
- JJ Flexible can stop you from transmitting on 60 meters if your signal is too wide or crosses the edge of a channel or segment. On the four channels, it also checks your dial frequency and mode. In the segment, AM and FreeDV can pass if the estimated signal fits within 2.8 kilohertz and stays inside the segment. RTTY passes this check without a dial or width check. You still set the power yourself. The check is on unless you clear the **Enforce 60 meter transmit rules** checkbox on the License tab in Settings. You can change it independently of **TX band lockout**.
