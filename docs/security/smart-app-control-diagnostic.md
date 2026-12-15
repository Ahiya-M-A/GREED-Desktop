# GREED Desktop Smart App Control Diagnostic

**Checked:** 2026-12-07
**Result:** The block is confirmed as Smart App Control enforcement. GREED is unsigned, and its Release output includes additional unsigned GREED and third-party DLLs.

## Build and publishing configuration

The inspected project is `src/GREED.Desktop/GREED.Desktop.csproj`:

- WPF `WinExe`, target `net10.0-windows10.0.19041.0`, assembly name `GREED`.
- No Authenticode signing, `SignTool`, publish profile, MSIX packaging project, installer project, or `dotnet publish` profile is present.
- Release output is a framework-dependent .NET 10 application; the runtime config requests `Microsoft.NETCore.App` and `Microsoft.WindowsDesktop.App` 10.0.
- The blocked `A:\GREED-Desktop\GREED.exe` and the project Release `GREED.exe` have identical SHA-256 hashes: `A1CB900B272836A451B33D451AD3579E65D3044780E47C0E9A07C3C1F9FEE373`.

## Signature and publisher

`Get-AuthenticodeSignature` reports **NotSigned** for both `GREED.exe` and `GREED.dll`. There is no signer certificate, subject, thumbprint, or timestamp. The correlated Code Integrity signature event reports `TotalSignatureCount=0` and `PublisherName=Unknown`.

The PE version resource contains `CompanyName=GREED`, `ProductName=GREED`, and version `1.0.0.0`. This is editable metadata, not a cryptographically verified publisher identity.

The recursive Release output inventory contains 479 `.exe`/`.dll` files: 455 are signed (Microsoft .NET/runtime files) and 24 are unsigned. Unsigned files include:

- `GREED.exe`, `GREED.dll`
- `QRCoder.dll`, `Serilog*.dll`
- `SQLitePCLRaw*.dll`
- SQLite native `e_sqlite3.dll` copies for win-x86, win-x64, and win-arm64
- the `win-x64` copies of the GREED and third-party assemblies

For a shipped product, the release/package pipeline must sign every GREED-produced executable and every unsigned code module it distributes or loads, along with installer, updater, temporary installer, script, and uninstaller binaries. Microsoft’s Smart App Control guidance says to sign all application code (including EXEs, DLLs, temporary installer files, scripts, and uninstallers), not only the main EXE. [Smart App Control guidance](https://learn.microsoft.com/en-us/windows/security/application-security/application-control/smart-app-control), [SmartScreen reputation guidance](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/smartscreen-reputation)

## Windows policy and exact block reason

Read-only checks found:

- `HKLM\SYSTEM\CurrentControlSet\Control\CI\Policy\VerifiedAndReputablePolicyState = 1` (Smart App Control **On**; Microsoft’s documented state values are 0=off, 1=on, 2=evaluation). [Microsoft SAC test guidance](https://learn.microsoft.com/en-us/windows/apps/develop/smart-app-control/test-your-app-with-smart-app-control)
- `Win32_DeviceGuard.UsermodeCodeIntegrityPolicyEnforcementStatus = 2` (enforced).
- Active policy: **VerifiedAndReputableDesktop**, GUID `{0283ac0f-fff1-49ae-ada1-8a933130cad6}`. Microsoft identifies that GUID as the base policy used when Smart App Control is turned on. [Microsoft’s inbox policy list](https://learn.microsoft.com/en-us/windows/security/application-security/application-control/app-control-for-business/operations/inbox-appcontrol-policies)
- Code Integrity Event 3099 confirms that policy was loaded successfully.

The relevant log is `Microsoft-Windows-CodeIntegrity/Operational`:

| Time (local) | Event | Detail |
| --- | ---: | --- |
| 2026-12-07 15:25:00 | 3077 + 3033 | Explorer’s attempt to run `A:\GREED-Desktop\GREED.exe` was blocked. |
| 2026-12-07 15:25:17 | 3077 + 3033 | A second Explorer attempt was blocked. |
| 2026-12-07 15:25:40 | 3077 + 3033 | A Windows service attempt to load the same file was blocked. |

The 3077 event’s exact message says Code Integrity determined that the executable “did not meet the Enterprise signing level requirements or violated code integrity policy,” under policy `{0283ac0f-fff1-49ae-ada1-8a933130cad6}`. Its event data shows `Requested Signing Level=2`, `Validated Signing Level=1`, `Status=0xc0e90002`, and `PolicyName=VerifiedAndReputableDesktop`. The correlated 3089 signature event has `TotalSignatureCount=0` and publisher `Unknown`. Event 3077 is Microsoft’s main enforced App Control block event; 3089 carries the associated signature details. [Microsoft event ID explanations](https://learn.microsoft.com/en-us/windows/security/application-security/application-control/app-control-for-business/operations/event-id-explanations)

The phrase “Enterprise signing level requirements” is generic Code Integrity wording here: the policy GUID and policy name identify this specific block as Smart App Control. The SmartScreen debug channel was disabled, and there were no matching AppLocker EXE/DLL events; the Code Integrity events provide the direct block evidence. No security setting or policy was changed.

## Signing requirements and recommended distribution

Smart App Control accepts a valid code-signing signature from a trusted provider; it supports RSA and ECC certificates. It only considers certificates from trusted providers. Microsoft calls Artifact Signing the preferred signing service for Smart App Control. [Microsoft SAC signing guidance](https://learn.microsoft.com/en-us/windows/apps/develop/smart-app-control/code-signing-for-smart-app-control)

Recommended route for a public consumer release:

1. **Prefer Microsoft Store MSIX distribution** if the GREED packaging and update model can use MSIX. Microsoft certifies and re-signs Store MSIX packages, so GREED does not need to manage a public signing certificate for that package. If submitting an MSI/EXE installer instead, the publisher still has to Authenticode-sign it. [Microsoft signing options](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/code-signing-options)
2. **For direct downloads**, use Microsoft Artifact Signing if the publisher is eligible, or an Organization Validated code-signing certificate from a CA in the Microsoft Trusted Root Program. Keep one stable publisher identity across releases. Sign with SHA-256 and an RFC 3161 timestamp; protect the signing key in the service/HSM or CI secret store. Artifact Signing is Microsoft’s recommended non-Store route, while its publisher reputation still builds over time. [Microsoft distribution guidance](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/code-signing-options), [SmartScreen reputation guidance](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/smartscreen-reputation)
3. **Sign the complete release**, including `GREED.exe`, `GREED.dll`, all unsigned dependencies/native modules that ship or load, and any installer, updater, scripts, or uninstaller. Verify each signature and timestamp after packaging, then test the exact signed package on a Windows 11 device with Smart App Control enabled.

Avoid self-signed certificates for public distribution and do not rely on changing `CompanyName` metadata. Do not alter Smart App Control, trust settings, or application-control policy to make this build run.

## Recommended next steps

1. Choose Store MSIX or direct-download Authenticode distribution.
2. Establish the GREED publisher’s legal identity and enroll in the corresponding Microsoft Store, Artifact Signing, or trusted CA process.
3. Add a protected signing stage after Release/publish and before packaging. Sign every unsigned app binary and installer artifact; do not embed a private key in the repository.
4. Re-run signature inventory and `signtool verify /pa /all /v` over the packaged files. Check signer subject, chain, SHA-256 digest, and timestamp.
5. Test the signed release on a clean Windows 11 Smart App Control enforcement device and inspect new Code Integrity events. Preserve the current security policy during that test.
