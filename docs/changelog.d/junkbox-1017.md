---
tasks: [1017]
settings: [RadioConfig.ChangeNothingOnThisRadio = false]
spoken: [audio.full_duplex.blocked, settings.mode.not_on_radio]
menus: [Slice]
confirmed: 2026-12-12
---
- On the Per-radio settings tab in Settings, the “Protect this radio's setup” checkbox now also covers changes to port forwarding, the front panel display, the network address and private connections. JJ Flexible checks the setting just before sending each change to the radio.
- The full duplex refusal now says that full duplex did not change.
- The Slice menu now refuses a mode your radio does not support, even if the radio's mode list arrived after the menu was built.
