# GREED Desktop Privacy Notice

**Last updated: December 15, 2026**

GREED Desktop is an early-stage Windows application. The current desktop source does not implement analytics or telemetry to GREED servers. Network activity is used for local Android device discovery and pairing.

## Information stored on your PC

The app can store device names and models, device identifiers, IP addresses, trusted-device public keys, connection methods and status, connection history, settings, and diagnostic logs. These are stored in the current Windows user's `%LOCALAPPDATA%\GREED` folder. Diagnostic logs may contain device or network endpoint details needed to troubleshoot a connection.

## Network connections

Wi-Fi discovery sends UDP discovery messages on the local network. Pairing and sessions connect to GREED-compatible Android devices over the local network using the documented GREED protocol. The app can also query local ADB for USB-connected devices and Windows for Bluetooth devices. The current source does not send the stored device list, logs, or connection history to GREED developers.

## Your choices

You can remove trusted devices and connection history within the app. To remove remaining local GREED data manually, close GREED Desktop and delete `%LOCALAPPDATA%\GREED`. Doing so removes local settings, logs, trusted-device records, and history.

## Scope and changes

This notice describes the current GREED Desktop source only. Future companion apps or features may have different data practices and must publish their own notice before release.
