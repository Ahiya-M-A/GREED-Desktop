# GREED Pairing and Session Protocol v1

This is the shared Windows/Android contract for authenticated local sessions. It defines pairing and lightweight session control only; it does not define screen, camera, audio, keyboard, mouse, or file payloads.

## Transport and endpoint

- GREED Desktop listens on TCP `45872` on IPv4 interfaces and wraps each accepted connection in TLS 1.2 or TLS 1.3.
- The Android companion connects to the address and port in the desktop QR invitation. For USB, Windows runs `adb reverse tcp:45872 tcp:45872`; the Android app connects to `127.0.0.1:45872`.
- Discovery and pairing work on a local Wi-Fi router or hotspot without internet. Windows Firewall must allow GREED on the local network.
- The Android app must validate the SHA-256 fingerprint of the desktop TLS certificate against the QR invitation before sending identity data. It must reject a mismatch and never silently accept a new desktop certificate for an already trusted Desktop ID.
- TLS provides encryption and per-session keys. Do not send protocol frames before TLS authentication completes.

## Desktop invitation QR

The desktop generates a QR payload for three minutes. The token is 256 random bits, usable once, and is held only in memory on Windows. A target device ID may be included when pairing from a discovery result.

```json
{
  "protocol": "greed.pairing",
  "version": 1,
  "desktopId": "stable-desktop-installation-id",
  "addresses": ["192.168.1.20"],
  "port": 45872,
  "certificateSha256": "UPPERCASE-HEX-SHA256-OF-DER-CERTIFICATE",
  "pairingToken": "base64-encoded-32-random-bytes",
  "expiresAtUtc": "2026-12-07T12:03:00Z",
  "targetDeviceId": "optional-stable-android-installation-id"
}
```

The invitation token is a short-lived pairing secret. Do not log it, put it in discovery packets, or retain it after use/expiry. Keep the QR visible only while the intended device is being paired.

## Framing and JSON

After TLS starts, each message is UTF-8 JSON prefixed by a four-byte unsigned length in network byte order. Frame lengths must be between 2 and 65,536 bytes. Reject oversized, truncated, malformed, or unknown-version frames. JSON uses camel-case property names. Each frame is one message; no trailing bytes are part of that frame.

All timestamps are ISO-8601 UTC. Unknown message fields should be ignored for forward compatibility. Unknown message types receive an `error` response and must not be interpreted as commands.

## Pairing and identity proof

1. Desktop sends `serverChallenge` with `desktopId`, a random 32-byte base64 `nonce`, and an expiry 30 seconds from issuance.
2. Android creates (or loads) a persistent P-256 ECDSA identity keypair. It sends `pairingRequest` with `deviceId`, `name`, `model`, `deviceType`, `publicKey` (base64 SubjectPublicKeyInfo), and `signature` (base64 ECDSA/SHA-256).
3. The signature input is exactly the UTF-8 bytes of these six lines, with LF (`0x0A`) separators and no final LF:

   ```text
   GREED-PAIR-V1
   <nonce-base64>
   <deviceId>
   <name-or-Android device>
   <model-or-Android device>
   ```

   Names are trimmed and limited to 128 Unicode characters before signing. The same normalized values are sent in the request.
4. Desktop verifies that the signature matches the supplied public key and the fresh challenge. For an already trusted device, the public key must exactly match the stored key. For a new/expired/revoked device, the token must match the live QR invitation and an optional target device ID must match.
5. Desktop displays the device ID and SHA-256 public-key fingerprint to the Windows user. The device remains untrusted until the user explicitly approves it. Decline, timeout, identity mismatch, expired/reused QR, or session conflict closes the connection with an `error` frame where possible.
6. On approval, Windows stores the public key, name/model, transport, address, trusted state, and trust expiry in its local SQLite database. Trust lasts 90 days; re-pairing requires a new QR and user approval.
7. Desktop responds `pairingAccepted` with `desktopId`, selected `connection`, `expiresAtUtc` (12 hours), and `autoConnect`. Android stores the desktop certificate pin and desktop identity only after validating this response.

The desktop TLS certificate is a persistent user-scoped ECDSA certificate in the Windows Current User certificate store. A phone trusts it only after matching the certificate fingerprint from the QR.

## Session messages

The desktop accepts these messages after `pairingAccepted`:

- `heartbeat` → `heartbeatAck` with `sentAtUtc`. Send at least once every 30 seconds; the desktop closes a session after 45 seconds without a valid frame.
- `status` → `statusAck` with `connection` and `sentAtUtc`.
- `disconnect` → `disconnected`, then close TLS cleanly.
- Other message types → `error` with `code` and a safe user-facing `message`.

The desktop also closes the TLS session at the 12-hour session expiry, on explicit local disconnect/revocation, or when a higher-priority authenticated transport replaces a lower-priority one. The transport preference is Wi-Fi, USB, then Bluetooth. Equal/lower-priority duplicate sessions are rejected.

The Android companion reconnects only when the user has enabled auto-connect for the trusted desktop. It must use the same Desktop ID and certificate pin and still prove its identity key on every new TLS session.

## Error codes

`invalid_pairing_request`, `identity_verification_failed`, `identity_key_changed`, `invitation_expired`, `pairing_declined`, `invitation_used`, `session_conflict`, `unsupported_message`.

## Current desktop implementation boundary

Windows implements the TLS listener, invitation QR, identity proof validation, approval UI, trusted-device storage, session expiry, heartbeat/status/disconnect handling, and the ADB reverse setup. GREED Mobile is not in this repository yet, so its advertiser, QR reader, TLS pinning/client, persistent ECDSA key, reconnection policy, and end-to-end phone behavior still need implementation and device validation. Bluetooth discovery and Windows pairing are implemented; a Bluetooth RFCOMM session transport requires a companion advertising the agreed GREED service and remains outside this desktop Phase 2 implementation.
