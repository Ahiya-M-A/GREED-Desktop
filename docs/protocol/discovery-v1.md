# GREED Local Discovery Protocol v1

This document defines local discovery. It remains backward-compatible with the original GREED v1 advertisement. Discovering a device does not trust or authenticate it and must never grant a session.

## Transport

- IPv4 UDP multicast group: `239.255.45.71`
- UDP destination port: `45871`
- Scope: local link; no internet service is required.
- Desktop scan window: four seconds per scan; a request is sent on each active IPv4 subnet and to the multicast group.
- UTF-8 JSON datagram; maximum recommended payload: 1200 bytes.
- Companion advertisements should repeat at a modest interval (for example, every 1–2 seconds) only while discovery is enabled.

## Windows discovery request

The desktop broadcasts and multicasts this request from UDP source port `45871`. The companion can reply by unicast to the source address/port or advertise to the multicast group.

```json
{
  "protocol": "greed.local",
  "version": 1,
  "messageType": "discover",
  "deviceId": "stable-desktop-installation-id",
  "name": "DESKTOP-NAME",
  "replyPort": 45871
}
```

Do not treat this unauthenticated packet as a command or authorization. Respond only when local discovery is enabled.

## Android response

```json
{
  "protocol": "greed.local",
  "version": 1,
  "messageType": "device",
  "deviceId": "stable-random-installation-id",
  "name": "GREED Mobile",
  "model": "Example Android model",
  "deviceType": "Android phone",
  "servicePort": 45872
}
```

`protocol`, `version`, and a non-empty `deviceId` are required. `messageType` may be omitted by v1 advertisers. Other fields are descriptive and must not be used as identity or authorization. The receiver uses the UDP source address as the observed local address. A device must complete the authenticated pairing protocol before any session starts. `servicePort` is descriptive; pairing uses the Windows address and port encoded in the desktop invitation QR.

## Security and compatibility

Do not include passwords, pairing secrets, public identity keys, personal data, or control commands in discovery packets. Networks may block broadcast or multicast; the desktop supports a manual IPv4 scan to reach a device that responds on UDP `45871`. Mobile hotspots work when the hotspot permits local peer traffic. No internet service is used or required. A network address change triggers another scan; replies refresh the single device entry keyed by stable ID.

Discovery has no confidentiality, integrity, or replay protection. All returned names, models, and IDs are untrusted display data until the device completes TLS pairing.
