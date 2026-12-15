# GREED Phase 2 Implementation Report

**Date:** 2026-12-07
**Status:** Desktop implementation builds; end-to-end Phase 2 is not yet verified and must not be treated as complete.

## Implemented in the Windows project

- Extended the existing GREED WPF app without replacing its Phase 1 solution, theme, storage, or navigation.
- Wi-Fi discovery sends IPv4 subnet broadcast and multicast requests, listens for v1-compatible replies, supports a targeted manual IPv4 scan, deduplicates by stable device ID, refreshes after address changes, and performs periodic scans when enabled.
- USB discovery uses real ADB output, includes unauthorized/offline device states, prepares `adb reverse`, and starts the declared `com.greed.remote` package only after the user chooses Connect.
- Bluetooth has an active Windows `DeviceWatcher` scan for unpaired devices, enumeration of paired devices, and Windows pairing through `DeviceInformation.Pairing.PairAsync`.
- Windows opens a TLS 1.2/1.3 listener with a persistent certificate identity, displays a three-minute one-use QR pairing invitation, verifies P-256 ECDSA device identity proofs, prompts for approval, stores trust with a 90-day expiry, and enforces a 12-hour session limit.
- Added authenticated heartbeat, status, disconnect, and error protocol frames, an active connection manager with Wi-Fi → USB → Bluetooth priority, device rename/remove/revoke/auto-connect controls, and SQLite connection history.
- Updated the discovery specification and added the cross-platform pairing/session protocol.

## Build check

`dotnet build GREED.sln -c Release --no-restore` completed with **0 warnings and 0 errors**.

## Runtime and real-device test results

The app could not be launched in this environment: Windows Application Control blocked `GREED.exe`. The computer-use launch was also denied. No bypass was attempted. ADB is not installed/available, there is no GREED Mobile Android project in this repository, and no paired Android test device was available to complete the requested protocol checks. Therefore the app startup, pairing server, device controls, and hardware scenarios below are **not verified**.

| Requested scenario | Result |
| --- | --- |
| Same Wi-Fi | Not run — GREED Mobile advertiser/client unavailable |
| Mobile hotspot | Not run — GREED Mobile advertiser/client unavailable |
| USB, debugging disabled | Not run — ADB/device unavailable |
| USB, debugging enabled | Not run — ADB/device/companion unavailable |
| Bluetooth discovery | Not run — app launch blocked; no companion channel |
| Unknown-device pairing | Not run — no Android identity client |
| Trusted-device reconnection | Not run — no paired device/companion |
| Wi-Fi disconnection | Not run — no paired device/companion |
| Network switching | Not run — app launch blocked; no paired device/companion |

## Remaining before Phase 2 can be called complete

1. Implement GREED Mobile v1 discovery replies, QR decoding, desktop certificate pinning, a persistent P-256 device identity, pairing approval UX, and heartbeat/reconnect behavior according to [`protocol/pairing-v1.md`](protocol/pairing-v1.md).
2. Add and test the Bluetooth RFCOMM channel on Windows and Android; Windows pairing alone is not a GREED data session.
3. Run the listed cases against actual Android devices and a hotspot/router, then verify unauthorized USB behavior, trust revocation/expiry, reconnects, and network changes.
4. Launch GREED Desktop under an allowed Windows Application Control policy and verify its runtime startup, certificate store setup, and firewall behavior.

No Phase 3 streaming, remote desktop, webcam, microphone, or file-transfer work was started.
