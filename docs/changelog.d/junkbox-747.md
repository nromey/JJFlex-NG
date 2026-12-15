---
tasks: [747, 979]
settings: [AudioOutputConfig.FilterWidthUnits = true]
keys: [TXFilterLowDown, TXFilterLowUp, TXFilterHighDown, TXFilterHighUp]
spoken: [settings.filter.width_kilo, settings.filter.width_named_hertz, settings.filter.preset_said, settings.filter.unchanged, settings.filter.suffix_at_limit, settings.filter.not_written, audio.tx_filter.not_written]
menus: [Filter, Radio]
confirmed: 2026-12-12
---
- When you change a filter wider than 1 kilohertz in 50 hertz steps, you now hear the exact width at every step. At Terse, you might hear “Filter 100 to 2850, 2.75 k”. At Chatty, you'd hear “Filter 100 to 2850, width 2750 hertz”. The filter preset list and the Audio Workshop also show the exact width.
- When you choose a preset from the Filter menu, or hold Alt and press [ or ], you'll hear its name once and the filter you got. For Wide, you might hear “Wide, filter 100 to 2800, width 2700 hertz” at Chatty or “Wide, 2.7 k” at Terse. If the mode limits the preset, you hear where the filter stopped and “at limit”. In FM, you can now cycle past the first preset. You'll hear each preset's name and that the filter stayed put. Speak Status names the active preset and the filter on the radio. The Filter menu lists each preset by name once.
- When you change your filter with [ or ], from the filter layer or from the Filter menu, you now hear the result the radio applied. In FM, you'll hear “Filter unchanged” and the current filter. If RTTY or another mode limits a change, you'll hear the actual filter and “at limit”.
- Adjusting the transmit filter now keeps its edges at least 50 hertz apart. You'll hear the edges you actually got when you use the Home fields, the Audio Workshop, the Radio menu, the filter layer or the bracket shortcuts.
- If the radio can't take a filter change, you'll now hear that the filter stayed put. When you hold a key in the filter layer, a slow response no longer drops a step. If a transmit filter field corrects the value, the correction is the last thing you hear.
- At Terse verbosity, you'll hear widths under 1 kilohertz with their units, such as “500 hertz”. If you clear “Say hertz when reading filter widths” on the Tuning tab in Settings, you'll hear “500”. Saved audio presets now say the word "preset" after their name and read their filter the same way as everything else, like "Example preset, mic gain 50, filter 100 to 2850, width 2750 hertz" at Chatty.
