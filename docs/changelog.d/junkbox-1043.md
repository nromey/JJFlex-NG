---
tasks: [1043]
settings: [RadioConfig.ChangeNothingOnThisRadio = false]
spoken: [settings.profile_guest.ask_after_protection, settings.tuning.refused_slice_locked, settings.tuning.refused_transmitting]
menus: ["Radio, Profiles on This Radio"]
confirmed: 2026-12-12
---
- The receipt for Ask Me at the Next Connect now explains that the profile question waits while radio setup protection is on.
- When you disconnect, the Check Your Audio tool now clears the radio's method and microphone readings. If a “Heard on the air” take finishes after you disconnect, you still get its result and measurements.
- The Fix tool now reports when radio setup protection blocks a microphone profile change.
- A refused band jump or 60-meter channel change now tells you when the slice is locked or the radio is transmitting.
- A profile choice that could not be saved now reports the failure instead of confirming the choice.
- Exported settings reports now point to Profiles on This Radio in the Radio menu.
