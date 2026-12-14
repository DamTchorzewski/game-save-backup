# Security policy

## Supported versions

| Version | Supported         |
| ------- | ----------------- |
| 1.x     | yes               |
| < 1.0   | no (pre-releases) |

## Reporting a vulnerability

Please **do not open a public issue**. Report it privately through GitHub:
**Security → Report a vulnerability** on this repository (Private vulnerability reporting).

Include the version, the operating system, the steps to reproduce and what an attacker could do. You will get an
answer within 7 days, and a fix or a plan within 30 days for a confirmed issue. You are credited in the release notes
unless you ask otherwise.

What is in scope: the encryption of the cloud copy (key derivation, AES-GCM, the recovery key), the integrity of the
chunk store (a crafted pack or snapshot that makes SaveVault write outside a save folder or lose a save), the rclone
download and its checksum check, and the local files SaveVault writes.
