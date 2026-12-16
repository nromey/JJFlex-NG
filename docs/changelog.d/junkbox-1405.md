---
tasks: [1405, 1436]
---
- When JJ Flexible connects to your radio over SmartLink as it starts, and a SmartLink session that was already open sends no radio list, it now waits only a couple of seconds and then opens a fresh session, as the Connect to Radio window already does. Before, startup waited the full ten seconds and then gave up. If you press Escape while it is connecting, it now stops there and says nothing more: you no longer hear that it failed to connect, and the window saying auto-connect failed does not open.
