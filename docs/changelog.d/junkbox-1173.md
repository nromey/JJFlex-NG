---
tasks: [1173]
---
- When you operate split, the TX band lockout checks the transmit slice's frequency. For upper and lower sideband and their digital modes, it uses the transmit filter, or the default transmit filter if the radio hasn't reported one. It uses a fixed estimate of 150 hertz for CW. For other modes, it uses the transmit slice's receive filter.
