---
tasks: [1307]
settings: [LicenseConfig.TxLockout = false]
confirmed: 2026-12-12
---
- When you send CW messages or run **Injected transmit** or **Spoken transmit** in the Fix tool, JJ Flexible now checks **TX band lockout** and **Enforce 60 meter transmit rules**. It also checks when you turn on VOX or CW break-in. Once either is on, the radio handles keying itself. Tune, the antenna tuner and the Fix tool's **Transmitter test** skip those two checks.
- If the transmit rules are the only thing stopping an audio check into a dummy load you've declared at the station, the Fix tool can now ask whether to run that check once. It gives the reason, names the load and reads the transmit power setting if available. A refusal still stands if you're checking into an antenna, an amplifier or a dummy load declared remotely.
