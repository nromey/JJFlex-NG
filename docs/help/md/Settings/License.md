---
keywords:
  - license class
  - TX band lockout
  - 60 meter transmit rules
---

# License and transmit rules

Open **Tools > Settings > License** to choose the FCC license class JJ Flexible uses. Extra, General and Technician are listed along with Advanced and Novice, which are marked as held but no longer issued. **Country** currently offers United States.

## TX band lockout

**TX band lockout**, which your screen reader calls **Prevent transmitting outside licensed bands**, starts off. When you turn it on, JJ Flexible checks your mode and where your signal would fall against the US band plan for your class. It names the reason if it refuses. For sideband it uses the transmit filter when available. For CW it estimates a signal 150 Hz wide around the carrier.

The check applies to push to talk, transmit lock, voice sends, CW messages and the Fix tool’s two audio transmit checks. It also runs when you turn on VOX or CW break-in. Once either is on, the radio handles keying on its own. **Band boundary notifications** is a separate choice for tuning announcements.

## Enforce 60 meter transmit rules

**Enforce 60 meter transmit rules** starts checked and works independently of **TX band lockout**. It checks frequency, mode and the signal’s fit on 60 meters. Power is yours to set. Tune, the antenna tuner and the Fix tool’s **Transmitter test** follow their own checks. See [60 Meter Operation](../JJFlexibleHome/SixtyMeters.md) for the channel stops and what the app checks.

If an enabled rule stops the Fix tool’s **Injected transmit** or **Spoken transmit** check, a dummy load declared at the station lets the tool ask whether you want to transmit for that run. See [The Fix tool](../AudioWorkshop/AudioWorkshop.md#the-fix-tool) for the choices.
