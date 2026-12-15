---
tasks: [1207]
settings: [LicenseConfig.TxLockout = false]
confirmed: 2026-12-12
---
- When you transmit in FM, the TX band lockout now checks the transmit frequency with XIT and any transmit offset already set on the radio. If the offset moves the signal outside your license privileges, JJ Flexible blocks the transmission.
