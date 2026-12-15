# GREED Desktop

Windows MSIX packaging and signing guidance is in [docs/distribution/msix-packaging.md](docs/distribution/msix-packaging.md). The project's [code-signing policy](docs/distribution/code-signing-policy.md) explains release requirements, and [PRIVACY.md](PRIVACY.md) describes current local data handling. The packaging project is `packaging/GREED.Package` and retains the existing WPF application as its referenced app.

GREED is a Windows 10/11 remote connectivity platform. This repository keeps the Phase 1 WPF foundation and adds the desktop side of Phase 2 discovery and authenticated pairing.

## Phase 1 status

- Existing GREED dark WPF shell, Dashboard, Settings, Device Manager, and Connection History remain in place.
- Local settings and trusted device/session records are stored under `%LOCALAPPDATA%\GREED`; device identity and connection history use SQLite.
- Structured rolling logs are written under `%LOCALAPPDATA%\GREED\logs`.
- Wi-Fi discovery sends subnet broadcast and multicast requests, listens for v1-compatible device replies, accepts manual IPv4 scans, and refreshes after network changes.
- USB discovery invokes real Android Debug Bridge (`adb devices -l`), shows unauthorized devices, prepares `adb reverse`, and starts `com.greed.remote` when installed.
- Bluetooth discovery watches Windows for available unpaired devices and lists paired devices; the desktop can invoke Windows pairing.
- Pairing invitations are one-use QR codes that pin the desktop certificate and expire after three minutes. Unknown phone identities must prove an ECDSA key and receive explicit approval. TLS protects the session; trust expires after 90 days and each session expires after 12 hours.
- The authenticated protocol currently supports pairing, session status, heartbeat, and disconnect. Remote desktop, screen mirroring, webcam, microphone, and file transfer are not part of Phase 2.

## Build and run

Requirements: Windows 10 version 2004 or later, Windows 11, and the .NET 10 SDK. Open `GREED.sln` in Visual Studio 2026 or build with:

```powershell
dotnet restore GREED.sln
dotnet build GREED.sln -c Release
dotnet run --project src/GREED.Desktop/GREED.Desktop.csproj
```

For USB discovery, install Android SDK Platform Tools and put `adb.exe` on `PATH` (or set `ANDROID_SDK_ROOT`). Enable Android Developer options and USB debugging, connect and unlock the device, then accept the Android authorization prompt. Unauthorized devices are shown as requiring authorization. USB pairing uses `adb reverse` and the Android package `com.greed.remote`.

## Local network and pairing protocols

The desktop sends discovery requests on UDP port `45871` by IPv4 subnet broadcast and to multicast group `239.255.45.71`; see [`docs/protocol/discovery-v1.md`](docs/protocol/discovery-v1.md). The desktop TLS pairing listener uses TCP port `45872`; see [`docs/protocol/pairing-v1.md`](docs/protocol/pairing-v1.md). Discovery never grants trust. Allow GREED through Windows Firewall on the local network for other devices to reach the listener.

**Companion dependency:** no GREED Mobile Android project is present in this repository. The Android implementation must follow the protocol document before end-to-end pairing can work. The desktop Release build has been verified; hardware scenarios are listed in [`docs/phase2-report.md`](docs/phase2-report.md) and remain unverified until a companion and real phone are available.

## Structure

`src/GREED.Desktop` contains the existing Windows application, discovery services, pairing protocol, settings, and local storage. The shared protocol documentation is under `docs/protocol`. The architecture is intentionally kept in the existing project for this milestone; future streaming modules remain out of scope.
