# GREED Desktop MSIX packaging and distribution

## Prepared in this repository

GREED remains the existing WPF application in `src/GREED.Desktop`. The solution includes `packaging/GREED.Package`, a Windows Application Packaging Project that references the app and is configured for a single x64 `.msix` output. Release publishing is self-contained, so a separate .NET Desktop Runtime install is not an intended prerequisite. Trimming and single-file publishing are disabled to avoid breaking WPF or hiding executable components from the signing inventory.

The package has GREED-branded tile/store assets and a matching WPF executable icon, a Windows 10 version 2004 minimum, a full-trust desktop entry point, and Bluetooth device access. Full-trust desktop apps run at the user's normal integrity level and can use the app's socket and process APIs without AppContainer network or broad file-system permissions. No camera, microphone, elevation, startup, or broad filesystem access is requested. The Bluetooth capability should be confirmed against the Windows APIs used by the final Bluetooth implementation during package validation.

The current manifest uses the provisional package name `GreedDesktop.IdentityRequired` and publisher `CN=Ahiya`. The earlier local test package used a self-signed `CN=Ahiya` certificate, so those values do not establish public trust. For Store distribution, reserve the app identity in Partner Center. For direct distribution, keep a stable package name and set the Publisher field to the exact subject of the trusted signing certificate. `PublisherDisplayName` is only a display label.

The current workstation has Visual Studio Community 2026 (18.12.1), Desktop Bridge targets, Windows SDK 10.0.26100, MakeAppx, and SignTool installed. An x64 Release MSIX build completed after NuGet restore. Its output is `artifacts/msix/GREED.Package_1.0.1.0_x64_Test/GREED.Package_1.0.1.0_x64.msix`.

This output is an **unsigned test artifact**, not a trusted installer. Signature verification found 13 unsigned EXE/DLL payload files (including `GREED.exe`, `GREED.dll`, and app dependencies); the MSIX itself is also unsigned. The existing verifier therefore correctly fails with 14 items. Do not distribute this package as an installable release. A previous local package signed with a self-signed `CN=Ahiya` certificate is also not suitable for public trust.

## Local build with Visual Studio

On this workstation, the MSIX build prerequisites are installed. On another PC, install a supported Visual Studio edition with the **.NET desktop development** workload and **MSIX Packaging Tools**, plus Windows SDK `10.0.26100.0` and the Windows Application Packaging Project / Desktop Bridge targets. The standalone .NET SDK does not provide these targets. Microsoft documents the workload and component options in [Set up a desktop app for MSIX packaging](https://learn.microsoft.com/en-us/windows/msix/desktop/desktop-to-uwp-packaging-dot-net). Then:

1. Replace the provisional manifest identity values with the Partner Center values when available.
2. Open `GREED.sln`, choose `Release | x64`, and build `GREED.Package`.
3. The configured output directory is `artifacts/msix`. For the current source version, the x64 test output is `artifacts/msix/GREED.Package_1.0.1.0_x64_Test/GREED.Package_1.0.1.0_x64.msix`.
4. For Store submission, use Visual Studio's Store packaging workflow to create the upload package. The Store package must use the reserved identity and satisfy current Store certification policies.
5. For a local test, use a disposable development signing certificate only on test machines. Never distribute that certificate or treat it as a public trust solution.

The project sets `AppxPackageSigningEnabled=false` intentionally and has no certificate or private signing key in source control. A successful build in this mode produces an **unsigned test artifact**: its layout can be inspected, but Windows will not treat it as a trusted installable package. A distributable sideloaded MSIX must be signed with a publicly trusted production identity before release. The manifest's current `Publisher="CN=Ahiya"` and `GreedDesktop.IdentityRequired` package name are provisional. Resolve the stable package name and exact certificate subject before a signed release; for MSIX the manifest publisher must exactly match the signing certificate subject.

After a signed build, run the verifier from PowerShell with the package path and publish directory: `.\packaging\GREED.Package\Verify-PackageSignatures.ps1 -PackagePath .\artifacts\msix\<actual-package>.msix -PayloadRoot .\src\GREED.Desktop\bin\Release\net10.0-windows10.0.19041.0\publish`. The script intentionally fails while any payload EXE/DLL or the package itself lacks a valid signature; it is a production-signature check, not an unsigned-package layout check. This was run against the current unsigned build and failed as expected on 13 payload binaries plus the MSIX.

## Signing and release pipeline

The repository now includes `.github/workflows/build-msix.yml`, which builds an x64 unsigned test MSIX on GitHub Actions and retains it as a CI artifact. This is a build check, not a signing or public-release workflow. Once a trusted signing service approves GREED, extend the release workflow with its protected signing request and publish only after signature verification.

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

For an open-source, no-cost signing attempt, GREED's public GitHub repository and MIT license make it a candidate for [SignPath Foundation](https://signpath.org/terms), subject to their review. Their conditions also require an actively maintained project that has already been released in the form to be signed, a documented download/release page, and a code-signing policy. Approval and signing are not guaranteed. If accepted, use SignPath's GitHub Actions integration and set the manifest Publisher to the exact subject of the certificate they issue before producing signed MSIX output. Their certificate identifies SignPath Foundation as publisher. Their policy allows upstream unsigned OSS binaries in a package, but Microsoft's Smart App Control guidance recommends signing every shipped executable; GREED must resolve the 13 unsigned payload binaries before claiming SAC-ready output. The project's policy is documented in [`code-signing-policy.md`](code-signing-policy.md).

If GREED is distributed only through Microsoft Store, no paid signing certificate or Artifact Signing account is needed: Microsoft signs the package after certification. For sideloading/direct download, choose Artifact Signing if eligible or acquire an OV code-signing certificate from a reputable CA. Do not use a self-signed certificate for public distribution.

## Remaining owner decisions and requirements

- Choose Store distribution (with a Partner Center identity) or direct distribution (with a trusted certificate subject) and replace the provisional package identity values accordingly.
- Confirm desired minimum Windows build. Current source and package minimum is Windows 10 build 19041; the package is configured for x64.
- Apply for and receive approval from SignPath Foundation (if pursuing the no-cost OSS route), confirm its exact certificate subject and allowed artifacts, and configure its trusted GitHub Actions signing workflow.
- Replace provisional package identity values with a stable identity and a Publisher string exactly matching the eventual signing certificate.
- Produce signed EXE/DLL payloads and signed MSIX in CI, then rerun the verifier. The current unsigned package is only for build/layout validation.
- Validate the selected package architecture against the SQLite native runtime assets and the final ADB distribution model. ADB's licensing, packaging location, execution behavior, and whether it is installed separately need an explicit product decision; it is not added as a fake or bundled placeholder here.
- Decide Store-only versus direct distribution. If direct distribution, verify Artifact Signing eligibility or procure a public OV certificate; configure the signing account and CI identity securely.
- Run actual clean-machine install, upgrade, uninstall, and Smart App Control/Code Integrity tests with signed output and real Android hardware. Those release tests have not been run here.

## Microsoft references

- [Package a .NET app with MSIX](https://learn.microsoft.com/en-us/windows/apps/desktop/modernize/dotnet/package-app)
- [App capability declarations](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/app-capability-declarations)
- [Sign your MSIX package: end-to-end guide](https://learn.microsoft.com/en-us/windows/msix/package/sign-msix-package-guide)
- [Code signing options for Windows app developers](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/code-signing-options)
- [Bluetooth device capabilities](https://learn.microsoft.com/en-us/uwp/schemas/appxpackage/how-to-specify-device-capabilities-for-bluetooth)
