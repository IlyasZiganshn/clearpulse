# Security policy

## Supported versions

| Version | Supported |
| --- | --- |
| 1.x | Yes |

## Reporting a vulnerability

Please do not open a public issue for a security problem. Instead use GitHub's private reporting:

**Security → Advisories → [Report a vulnerability](https://github.com/IlyasZiganshn/clearpulse/security/advisories/new)**

Useful details to include: ClearPulse version (Settings shows it, or the file version of
`ClearPulse.exe`), Windows build, what you expected to happen, and the steps that reproduce it.

You can expect an acknowledgement within a few days. Once a fix is ready it ships in a patch release
and the advisory is published with credit unless you prefer otherwise.

## What counts as a security issue here

ClearPulse is a local Windows utility that deletes files, edits the registry, and elevates for some
operations, so the interesting failure modes are about scope and privilege rather than remote
attack surface:

- A path guard that can be bypassed so that a protected or unintended path is deleted.
- A destructive operation that completes without the confirmation or backup it is supposed to
  require.
- A registry change applied without a verified `.reg` backup.
- Elevation that grants more than the requested operation needs, or that can be triggered by an
  unprivileged caller.
- A downloaded release asset whose checksum does not match the published `SHA256SUMS.txt`.

Ordinary bugs — a cleanup category that counts the wrong files, a UI glitch — belong in the normal
issue tracker.

## Verifying a release

Every release publishes `SHA256SUMS.txt` alongside the MSI and the portable ZIP, and
`release-manifest.json` records the SHA-256 of both. Verify before running anything:

```powershell
Get-FileHash .\ClearPulse-<version>-win-x64.msi -Algorithm SHA256
```

Releases are not code-signed yet, which is why the checksums exist. See
[docs/RELEASE_AND_SIGNING.md](docs/RELEASE_AND_SIGNING.md).
