# GREED Desktop MSIX packaging and distribution

## Prepared in this repository

GREED remains the existing WPF application in `src/GREED.Desktop`. The solution includes `packaging/GREED.Package`, a Windows Application Packaging Project that references the app and is configured for a single x64 `.msix` output. Release publishing is self-contained, so a separate .NET Desktop Runtime install is not an intended prerequisite. Trimming and single-file publishing are disabled to avoid breaking WPF or hiding executable components from the signing inventory.

The package has GREED-branded tile/store assets and a matching WPF executable icon, a Windows 10 version 2004 minimum, a full-trust desktop entry point, and Bluetooth device access. Full-trust desktop apps run at the user's normal integrity level and can use the app's socket and process APIs without AppContainer network or broad file-system permissions. No camera, microphone, elevation, startup, or broad filesystem access is requested. The Bluetooth capability should be confirmed against the Windows APIs used by the final Bluetooth implementation during package validation.

Package identity values in `Package.appxmanifest` are deliberately marked as placeholders. `GreedDesktop.IdentityRequired` and `CN=GREED Publisher Identity Required` are **not** a Store identity and cannot be used for public distribution. The app owner must reserve GREED in Microsoft Partner Center and copy the exact Package/Identity Name and Publisher values assigned there into the manifest. PublisherDisplayName is a display label and does not replace the Publisher identity.

The x64 package build was attempted with the installed .NET SDK and failed with `MSB4019`: `C:\Program Files\dotnet\sdk\10.0.404\Microsoft\DesktopBridge\Microsoft.DesktopBridge.props` was not found. No Visual Studio installation, `vswhere`, Desktop Bridge targets, MakeAppx, SignTool, or `artifacts/msix` output are present in this environment. No package, signature, Store upload, or certificate has been produced. The existing Release x64 WPF output is present and self-contained. Its 436 EXE/DLL files include 425 with valid Authenticode signatures and 11 unsigned files (including GREED.exe/GREED.dll and app dependencies). The signature verifier was invoked with the expected x64 package path but stopped at `Package not found`; it could not verify a nonexistent package.

## Local build with Visual Studio

Install a supported Visual Studio edition using Visual Studio Installer. Select the **.NET desktop development** workload and add its optional **MSIX Packaging Tools** component (the UWP development workload also supplies Windows Application Packaging Project support). Also install the Windows SDK `10.0.26100.0` (required by this project’s `TargetPlatformVersion`) and ensure the Windows Application Packaging Project / Desktop Bridge targets are included. These targets are required; the standalone .NET SDK does not provide them. Microsoft documents the workload and component options in [Set up a desktop app for MSIX packaging](https://learn.microsoft.com/en-us/windows/msix/desktop/desktop-to-uwp-packaging-dot-net). Then:

1. Replace the provisional manifest identity values with the Partner Center values when available.
2. Open `GREED.sln`, choose `Release | x64`, and build `GREED.Package`.
3. The configured output directory is `artifacts/msix`. The expected output is an x64 `.msix`; its exact filename will be determined by MSBuild after the package identity/version are resolved.
4. For Store submission, use Visual Studio's Store packaging workflow to create the upload package. The Store package must use the reserved identity and satisfy current Store certification policies.
5. For a local test, use a disposable development signing certificate only on test machines. Never distribute that certificate or treat it as a public trust solution.

The project sets `AppxPackageSigningEnabled=false` intentionally. A successful build in this mode would produce an **unsigned test artifact**: it can be unpacked and its layout inspected, but Windows will not treat it as a trusted installable package. A locally trusted development signature can be used only in a controlled test environment; it is not public trust and does not bypass Smart App Control. A distributable sideloaded MSIX must be signed with a publicly trusted production identity before release.

Once an MSIX exists, run the verifier from PowerShell with the actual package path and x64 publish directory, for example: `.\packaging\GREED.Package\Verify-PackageSignatures.ps1 -PackagePath .\artifacts\msix\<actual-package>.msix -PayloadRoot .\src\GREED.Desktop\bin\Release/net10.0-windows10.0.19041.0/win-x64`. The script intentionally fails while any payload EXE/DLL or the package itself lacks a valid signature; it is a production-signature check, not an unsigned-package layout check.

## Signing and release pipeline

Use a controlled CI release job with pinned build tools and dependencies:

1. Build the WPF app and publish the package architecture-specific output (x64 and ARM64) without trimming or single-file bundling.
2. Produce an inventory of every `.exe`, `.dll`, and other executable payload in the publish tree. Verify existing Microsoft/vendor signatures and provenance; review all unsigned third-party and GREED binaries before signing.
3. For direct distribution, Authenticode-sign each unsigned shipped PE payload using the verified GREED publisher identity and SHA-256, with an RFC 3161 timestamp. Keep private signing credentials out of source and build artifacts. Signing code after packaging invalidates the package signature, so PE signing must happen before MSIX creation.
4. Build the MSIX/MSIXBundle from that immutable signed payload and sign the final package. Use Azure Artifact Signing's client tools and dlib integration (not ordinary SignTool alone) for external production distribution, or use a suitable public OV code-signing certificate if Artifact Signing eligibility is unavailable. Microsoft Store distribution is a different path: upload the Store-ready package, and Microsoft signs the accepted package for customers.
5. Run `packaging/GREED.Package/Verify-PackageSignatures.ps1` with the payload folder and the signed `.msix` or `.msixbundle`. It checks each EXE/DLL's Authenticode status and the package signature. Compare the verified package payload to the signed inventory and retain hashes, provenance, build logs, and verification results as release evidence.
6. Install the signed package on clean Windows 10/11 test VMs, verify upgrade/uninstall behavior, network discovery and Windows Firewall prompts, Bluetooth access, ADB discovery, and confirm there are no Smart App Control blocks in Code Integrity logs. A valid signature is necessary, but it does not guarantee immediate SmartScreen reputation.

For Store distribution, the package-upload workflow and certification reports are the acceptance gate. For direct downloads, publish the signed MSIXBundle and any required app-installer/update metadata from a stable HTTPS origin; document supported Windows versions and update behavior. Keep the publisher identity and signing account stable across releases.

## Microsoft Artifact Signing assessment

Azure Artifact Signing (formerly Trusted Signing) is compatible with signing MSIX packages and Windows PE files when the Artifact Signing Client Tools and SignTool dlib integration are used. It is Microsoft's recommended production option for eligible external distribution. It is identity-validated and region-limited; account/profile setup, verified organization/developer eligibility, Azure identity/role configuration, and CI secret management are prerequisites. It does not provide instant SmartScreen reputation.

If GREED is distributed only through Microsoft Store, no paid signing certificate or Artifact Signing account is needed: Microsoft signs the package after certification. For sideloading/direct download, choose Artifact Signing if eligible or acquire an OV code-signing certificate from a reputable CA. Do not use a self-signed certificate for public distribution.

## Remaining owner decisions and requirements

- Create/verify the publisher account and reserve the GREED product identity in Partner Center; replace manifest placeholders with exact assigned strings.
- Confirm desired minimum Windows build. Current source and package minimum is Windows 10 build 19041; the package is configured for x64.
- Install/enable Visual Studio Desktop Bridge packaging tools and Windows SDK, then build and validate the MSIX output. This environment has .NET SDK 10.0.404 only; it lacks Visual Studio, `msbuild`, DesktopBridge targets, MakeAppx, and SignTool.
- Validate the selected package architecture against the SQLite native runtime assets and the final ADB distribution model. ADB's licensing, packaging location, execution behavior, and whether it is installed separately need an explicit product decision; it is not added as a fake or bundled placeholder here.
- Decide Store-only versus direct distribution. If direct distribution, verify Artifact Signing eligibility or procure a public OV certificate; configure the signing account and CI identity securely.
- Run actual clean-machine install, upgrade, uninstall, and Smart App Control/Code Integrity tests with signed output and real Android hardware. Those release tests have not been run here.

## Microsoft references

- [Package a .NET app with MSIX](https://learn.microsoft.com/en-us/windows/apps/desktop/modernize/dotnet/package-app)
- [App capability declarations](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/app-capability-declarations)
- [Sign your MSIX package: end-to-end guide](https://learn.microsoft.com/en-us/windows/msix/package/sign-msix-package-guide)
- [Code signing options for Windows app developers](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/code-signing-options)
- [Bluetooth device capabilities](https://learn.microsoft.com/en-us/uwp/schemas/appxpackage/how-to-specify-device-capabilities-for-bluetooth)
