---
keywords:
  - 60 meters
  - channelization
---

# 60 Meter Operation

JJ Flexible Radio Access models four US channels and one segment on 60 meters. The channel shortcuts step through the four channels and one stop inside the segment.

## The channels and segment

These are the channel center frequencies. The app uses the center for CW and puts the upper sideband and digital upper sideband dial 1.5 kHz below it.

- **Channel 1** centers on 5.3320 MHz.
- **Channel 2** centers on 5.3480 MHz.
- **Channel 3** centers on 5.3730 MHz.
- **Channel 4** centers on 5.4050 MHz.

The segment runs from 5.3515 to 5.3665 MHz. The app uses 5.3570 MHz as its navigation stop, with room for the signal on either side of the dial.

## Navigating the Channels

Press `Alt+Shift+Up` or `Alt+Shift+Down` to move through the 60 meter stops. JJ Flexible tells you the channel and dial frequency. If you were already in upper sideband on the way to Channel 1, you will hear “Channel 1, 5.3305 megahertz, upper sideband.”

After Channel 4 you will hear “60 meter segment, 5.3570 megahertz.” The next press takes you back to Channel 1. The band menu also has **60m Channel Up** and **60m Channel Down**.

## Transmit Rule Enforcement

Open **Tools > Settings > License** for **Enforce 60 meter transmit rules**. It starts checked for each operator and works independently of **TX band lockout**. The switch applies when JJ Flexible checks a transmission. Channel navigation and its mode changes use the same arrivals either way.

On a channel the app checks the exact dial for upper sideband, digital upper sideband and CW. In the segment it checks whether an estimated signal fits within the edges and is at most 2.8 kHz wide. That can include AM and FreeDV in the segment. On a channel, FreeDV receives the mode refusal. The app uses the radio’s transmit filter where applicable, with a 100 to 2,900 Hz estimate if it can’t read the filter. It estimates CW at 150 Hz and lets RTTY through this check without judging its dial or width.

You set the power yourself. Tune and the antenna tuner run outside the 60 meter check.

## How the app chooses a mode on arrival

- At a channel stop, the app keeps USB, Digital USB or CW. It asks for Digital USB if you arrive in Digital LSB or RTTY, and for USB if you arrive in another mode.
- At the segment stop, the app keeps USB, LSB, CW, Digital USB, Digital LSB or RTTY. It asks for USB if you arrive in another mode.
- If a change is needed, the announcement names the requested mode, for example, “Channel 1, 5.3305 megahertz, switching to upper sideband.” If JJ Flexible can’t send the mode change, you will hear why.

## Tips

- The 60 meter channels are popular for near-vertical-incidence-skywave (NVIS) propagation, which is excellent for regional contacts during the day.
- **Country** on the **License** tab currently offers United States. If you operate under a different plan, you can clear **Enforce 60 meter transmit rules** to turn off the app’s US 60 meter check. The channel shortcuts still use the US stops.
