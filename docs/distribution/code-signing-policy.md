# GREED Desktop Code Signing Policy

GREED Desktop release downloads are published from the official [GREED Desktop GitHub repository](https://github.com/Ahiya-M-A/GREED-Desktop). This policy applies to release executables, DLLs, and MSIX packages published there.

## Release signing

- Release artifacts must be produced from a reviewed commit in the official repository by the documented CI build.
- GREED-owned PE files (`.exe` and `.dll`) and the final MSIX must have a valid signature from the release signing provider before a build is described as signed or ready for distribution.
- Existing vendor signatures on third-party dependencies must be verified and preserved. Unsigned upstream components must be reviewed, minimized, and disclosed in release verification results; they must not be represented as GREED-authored code.
- Sign the final MSIX only after the payload is finalized. Any payload modification after signing invalidates the package signature.
- Release verification must record the artifact hash, signer subject, timestamp status, and results from `packaging/GREED.Package/Verify-PackageSignatures.ps1`.
- Signing credentials and API tokens must be stored in the trusted signing service or protected CI secrets. They must never be committed, packaged, or printed in build logs.
- A signed artifact must be distributed unchanged. Publish its SHA-256 hash and signing status with the download.

## Current status

No public-trust signing provider has approved GREED yet. The current x64 MSIX is an unsigned test artifact and must not be presented as a trusted installer. The prior self-signed test package is also not a public release. A release is not ready until the publisher identity is resolved, all executable payloads meet the signing requirements, the MSIX verifies, and a clean Windows test confirms installation and launch with Smart App Control enabled.
