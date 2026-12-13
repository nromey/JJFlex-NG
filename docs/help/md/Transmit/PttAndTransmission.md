---
keywords:
  - ATU tune
  - PTT
  - transmission
  - tune carrier
---

# PTT and Transmission

JJ Flexible Radio Access includes safety features designed to help you stay in control of your transmitter.

## PTT (Push to Talk)

**Require a callsign to transmit** is on the **License** tab in **Tools**, **Settings**. The check starts off. When the check is on, enter an operator callsign under **Operators** on the **Radio** menu before starting a transmission through JJ Flexible Radio Access or turning on VOX or CW break-in in the app. The radio's microphone PTT and a footswitch connected to the radio work independently of this check.

Hold `Ctrl+Space` to transmit from JJ Flexible Home, its field groups, or the application's dialogs. Release the key to return to receive. The default push-to-talk key from another program is `Ctrl+Alt+Space`.

NVDA normally passes a held push-to-talk key through as one hold. JAWS may deliver a held key as repeated presses and releases instead. JJ Flexible tries to keep those pairs together as one hold. Use the transmit lock for a long transmission if held push to talk repeatedly keys and unkeys the radio.

Held push to talk has a fifteen-minute limit, counted from the first press. The limit also applies in dialogs and when using the push-to-talk key from another program; repeated press-and-release pairs from a screen reader do not restart the clock. Warnings arrive at these points before the limit:

- 30 seconds: "Push to talk is nearing its fifteen-minute limit."
- 15 seconds: "Push to talk will end soon."
- 5 seconds: "Push to talk is about to end."

JJ Flexible releases its transmit key at the limit and says, "Push to talk reached its fifteen-minute limit. JJ Flexible Radio Access released its transmit key. Let go of the key before pressing it again."

Press `Shift+Space` from Home or its field groups to lock the transmitter on, and press the key again to return to receive. The default transmit-lock key from another program is `Alt+Shift+Space`. The lock's timeout and warning timing are set on the **PTT** tab in Settings. Those settings apply only to the lock. A locked transmission ends after fifteen minutes at the latest.

JJ Flexible refuses push to talk and the transmit lock when the radio reports that another station is transmitting on the same radio. The refusal is announced once while the key is held, rather than on every repeat.

The radio can also transmit through a connected footswitch, the hand microphone's PTT button, or VOX. JJ Flexible Radio Access follows the transmit state reported by the radio. For push to talk and the transmit lock in JJ Flexible, turn on **Play chirp tones on transmit and receive** on the **PTT** tab in Settings. The chirps also need **Transmit sounds** and alert sounds enabled.

## Full duplex

Full duplex has a button in Home's Transmission group, beside transmit power, and a matching item in the Transmit menu. Press the button, or press the JJ key `Ctrl+J` followed by `Ctrl+X`, to toggle it for the whole radio. The displayed state comes from the radio, and the new state is announced after the radio reports it. If no state has been reported, the control says "Full duplex: not reported by the radio" and does not send a request. A refused or unconfirmed request is announced without claiming that the setting changed.

## VOX (Voice-Operated Transmit)

VOX keys the radio when it hears you talk and unkeys it when you stop. Whether it works for you comes down to two numbers, and both live in the Transmission group of Home's fields (`Ctrl+Shift+X`), right after the VOX checkbox:

- **VOX Gain** (0 to 100) is the threshold — how loud your voice has to be before the radio decides it is hearing speech and keys up. Set it too low and the room keys you up: the fan, the dog, your own breathing. Set it too high and it never trips no matter how much audio you have. Start around the middle and walk it down until your normal speaking voice keys the radio reliably and silence does not.
- **VOX Delay** is the hang time — how long the radio stays keyed after you stop talking, in milliseconds, up to two seconds. Too short and it drops out between your words; too long and the other station is left waiting on you. Up and Down move it 100 ms at a time; Shift moves it 20 ms, which is the finest step the radio can make. Somewhere between 300 and 800 ms suits most voices.

Set VOX Gain and VOX Delay before turning on VOX. In CW, the VOX checkbox controls break-in and those two settings are unavailable. The callsign check applies when either is turned on in JJ Flexible Radio Access and **Require a callsign to transmit** is checked. The callsign check allows either one to be turned off.

Connecting to the radio leaves VOX and CW break-in as set on the radio. The radio's microphone profile supplies the VOX setting.

The same two numbers are in the audio layer as well — `Ctrl+J`, `A`, then `X` for gain and `D` for delay — beside mic level, the compander, and the speech processor, so you can trim VOX from anywhere without leaving what you were doing. See the Keyboard Reference for the whole layer.

Your radio remembers these settings, so once they are set they stay set across sessions and across this and any other software on the same radio.

## Sending recordings with VOX on

A voice message key, or Play on a recording while you are transmitting, sends that recording over the air. If you work VOX, though, you are never transmitting unless you are talking, so Play only ever plays to your speakers; and if VOX keys a recording instead, it can drop out in the recording's pauses and clip its first word.

That is what **Sends key the radio when VOX is on** is for. You will find it in Home's Transmission group right after VOX gain and VOX delay, and in Settings on the PTT tab. It is off until you turn it on, and it stays the way you leave it. With it checked and VOX on, any send keys the radio by itself: a voice message, the active slice's recording, or a computer recording from Play from computer. The whole recording goes out, the radio unkeys, and then VOX comes back on. JJ Flexible holds VOX off until the radio has unkeyed and the last of the recording has left the transmit path, so the tail of the recording cannot key you up again. When VOX comes back on, some radios key for a fraction of a second on their own; that is the radio, it is brief, and nothing is sent.

You hear every send through the radio's transmit monitor, at your own monitor level. If the monitor is off, JJ Flexible turns it on for the send without a word and turns it back off afterwards; if it was already on, it is left alone, and so is any change you make to it while the send is going out. Over SmartLink the monitor arrives a moment late, which does no harm when you are not talking over the recording.

- If you are already transmitting with push to talk or the transmit lock when you send, the recording goes out on your transmission and you keep the key.
- If VOX is still holding the radio up on your last words, the send lets it drop and then keys the radio itself, so the recording does not ride on VOX.
- Press push to talk or the lock while a send is going out and you take over: the recording stops, your microphone comes back, and you are still transmitting until you let go. The transmit monitor stays the way the send left it while you talk, and if the send had turned it on, it goes back off when you let go.
- Escape stops a send. Pressing the same message key again pauses a voice message, and Play pauses a computer recording (see below); Play again on a slice recording stops it.
- With the box unchecked, or VOX off, nothing changes: VOX keys a voice message, and Play plays to your speakers until you key the radio yourself.
- `Ctrl+J` then `Ctrl+K` turns the box on or off from anywhere, and says which way it went.

## Long sends, and pausing one

A recording longer than three minutes asks you first, before anything keys. The question says how long it is and which keys pause and stop it; choose Send to go ahead, or Cancel or Escape and nothing is sent.

Play pauses a computer recording while it is going over the air, the same Play that started it: Play from computer, `Ctrl+Alt+F11` or `Ctrl+J` then `Ctrl+Shift+P`. A voice message pauses the same way on its own message key. If JJ Flexible keyed the radio for the send, it unkeys; if you are holding the transmitter yourself, you keep it and your microphone comes back. Press the same key again and the recording carries on from the same place, keying the radio again the same way it did at the start, without asking again. Escape stops it for good, paused or not.

After ten minutes of sending, a send pauses by itself, so you can identify. Your own pauses do not start the ten minutes again; only this pause does, so pausing for a moment cannot push your identification late. JJ Flexible unkeys the radio if it keyed it, and with VOX on, VOX comes back so you can give your call just by talking; if you are holding the transmitter, you keep it and get your microphone back. Press Play when you are ready and the next ten minutes go out from where it paused. A voice message does the same at ten minutes, and its own message key carries it on.

While a send is paused, nothing keys the radio by itself. Push to talk sends your microphone as usual, and letting go of it does not start the recording again; only Play does. If the radio disconnects, the paused send ends.

A recording of any length goes out whole this way, ten minutes at a time. Nothing is ever cut short to fit.

If you locked the transmitter with `Shift+Space` and send a recording on it, a news bulletin for example, the lock's own time limit (three minutes unless you changed it in Settings) waits while the recording is going out: the ten-minute pause looks after the recording instead. The lock's time counts only the time you hold it yourself, before the recording, while it is paused, and after it ends, and its warnings carry on from where they stood. The fifteen-minute limit on a locked transmission still applies, recording or not.

## TX Status

Press `Alt+Shift+S` to hear the current TX status spoken. This tells you whether you are transmitting, what your power level is, and other TX-related information in a single short announcement.

## CW Transmission

For CW operation:

- Use your message keys — `Ctrl+1` through `Ctrl+9` and `Ctrl+0` by convention — to send a stored message: its CW text in CW, its recording in a voice mode. See Messages in the keyboard reference.
- Press `F12` to immediately stop CW transmission — the "panic button" for CW.
- Press `Alt+Z` to zero-beat the signal you are currently listening to.

## Tune Carrier

Press `Ctrl+Shift+T` to toggle a tune carrier on or off. When you activate the tune carrier, you will hear a chirp earcon followed by a speech announcement: "Tune on." When you turn the carrier off, you will hear "Tune off." The tune carrier puts out a steady signal at reduced power, which is useful for adjusting an antenna tuner or for checking SWR.

Meter tones automatically activate while the tune carrier is running, so you can hear your SWR and power levels in real time.

You can also find the Tune Carrier command in the menu, under **Classic > Operations > Transmission > Tune Carrier**.

## ATU Tune (Antenna Tuner)

If your radio has a built-in Antenna Tuning Unit (ATU), press `Ctrl+T` to start an ATU tune cycle. While the tuner is working, you will hear a pulsing tone. When the tune cycle finishes, you will hear either a rising arpeggio (the tuner found a good match) or a falling arpeggio (the tuner failed to find a match), followed by a speech announcement of the resulting SWR value.

To start from the menu, open **Antenna** on the active **Slice** menu and choose **Start tune**. The antenna tuner follows the app’s tune checks. **TX band lockout** and **Enforce 60 meter transmit rules** apply to ordinary sending and leave both ATU tuning and the tune carrier exempt.

**Tip:** If the ATU cannot find a match, your antenna may be too far off resonance for that band. Try a manual tuner, or check your antenna system for other problems.

## Transmit Safety Features

JJ Flexible Radio Access includes several built-in transmit-safety features, each with clear audio feedback so you always know what state the radio is in:

- The PTT state is always announced, so you know the moment you go on the air.
- The `F12` key is a global emergency stop for CW transmission — it works from anywhere in the application.
- The TX status is always a single keystroke away, via `Alt+Shift+S`.
- The Tune Carrier toggle (`Ctrl+Shift+T`) has clear audio feedback — an earcon plus speech — so you always know whether the radio is radiating a carrier.
- Your forward and reflected power are watched the whole time you transmit — see Reflected-Power Protection below.

## Reflected-Power Protection

While you are transmitting, JJ Flexible Radio Access watches your forward and reflected power. If most of your power is reflected instead of being transmitted — a disconnected antenna, a failed feed line, transmitting on the wrong antenna port — you will hear a warning sound and a spoken message naming the fault and the antenna port where it is being detected. For example, you may hear: "76 percent of your power is coming back on the ANT1 port. Check the antenna, its feed line, and that you are transmitting on the right port." The warning is calculated from the actual forward and reflected power values on the radio's meters, rather than from the SWR meter, to make sure a fault really exists — an SWR meter can read perfectly normal while most of your power is arriving back at the radio.

The transmission is stopped automatically in either of two cases. The first is the one above: you have heard the warning and you are still transmitting above 10 watts of forward power, so JJ Flexible Radio Access ends the transmission to protect your radio. The second does not wait for the warning at all: if 10 watts or more of your power is coming back into the radio on two readings in a row, the transmission is ended whatever share of your power that is. Reflected watts are what heat your radio's output stage, and a mediocre match at full power can send a lot of watts back without ever reaching the share the warning listens for. When the second case ends a transmission you hear it in watts, for example "13 watts of your power were coming back on ANT1", so you always know which measurement acted. Your radio already protects itself by folding its power back, so you should not expect any irreversible damage, but this alarm helps you know when to take note of a mismatch you did not plan for.

When the cutoff stops a transmission, its short announcement names the reflected reading and antenna. If VOX was on, it also says that VOX is paused for five seconds. During that hold the radio will not key again unless you change your antenna, power, frequency, or tuner; the hold then ends and VOX is restored unless you changed it yourself.

This setting is on by default, and the checkbox is labelled **Cut transmit if the reflected-power alarm fires above 10 watts, or if 10 watts or more comes back**, on the PTT tab of the application's Settings dialog. If you deliberately operate into a mismatched or reactive load — an experimental antenna, or an outboard tuner that must be adjusted while you are transmitting — disabling this setting may be beneficial to you. Otherwise, we recommend that you leave it enabled. Keep in mind that while this setting is disabled you will still hear the reflected-power warning, which is designed to remind you, each time it fires, that transmit will not be stopped automatically. Please note: a protection you disable is never a protection you still think you have. Again, turning this protection off and continuing to transmit may cause damage to your rig.

The reflected-power automatic shutoff and its alarm do not fire while your radio's antenna tuner is running a tune cycle, and they stand down while you have the tune carrier up (Ctrl+Shift+T) during a transmission you started, for as long as the carrier is up. When using an outboard tuner or an amplifier, form a proper match as quickly as you can, and use the least amount of power required to tune the antenna.

The alarm also knows the difference between a fault and a search. A bad antenna returns a steady share of your power; an outboard tuner hunting for a match returns a share that jumps around and falls as it gets closer. If your reflected power is high but still moving, the alarm holds off for up to twenty seconds to let the tuner finish. If the reading settles back to a good match, nothing is said. If it settles while still high, or is still moving after twenty seconds, the warning fires — holding off is not switching off, and a tuner that never finds a match is exactly the case you need to hear about.

**Warning:** Always verify that you are on the correct frequency and in the correct mode before you transmit. Press `F2` at any time to hear the current frequency spoken.

## Related Topics

- [Settings and Profiles](Settings.md)
- [Keyboard Reference](KeyboardReference.md)
