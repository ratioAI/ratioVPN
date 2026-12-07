# Code Signing Policy

Free code signing for Ratio VPN is provided by [SignPath.io](https://signpath.io), certificate by the
[SignPath Foundation](https://signpath.org). This applies to releases built after the project has been accepted
into the SignPath Foundation program; until then releases are published unsigned and say so in their release notes.

## What is signed

Only artifacts built from this repository (`ratioAI/ratioVPN`) by the GitHub Actions workflow
[`.github/workflows/release.yml`](.github/workflows/release.yml), triggered by a version tag (`v3.*`):

- `RatioVPN.exe` – the application,
- `RatioVPN-Setup-<version>.exe` – the installer.

Third-party binaries are **not** signed by this project. `WinDivert.dll` and `WinDivert64.sys`
(WinDivert 2.2.2, LGPL v3, © basil00) ship unchanged with their original signatures.

## Team roles

| Role | Who | Responsibility |
|---|---|---|
| Committers and reviewers | [@ratioAI](https://github.com/ratioAI) | Review and merge changes to `main` |
| Approvers | [@ratioAI](https://github.com/ratioAI) | Create release tags and approve signing requests |

All team members use two-factor authentication for GitHub and SignPath.

## Release process

1. Changes reach `main` through reviewed commits or pull requests; CI builds and tests every push.
2. An approver creates a version tag. Only the release workflow can submit signing requests.
3. The workflow builds from the tagged commit on GitHub-hosted runners, runs the test suite, and submits the
   application and the installer to SignPath.
4. The signed installer, `latest.json`, its signature and `SHA256SUMS.txt` are published as a GitHub Release.

Details: [docs/RELEASE.md](docs/RELEASE.md).

## Privacy policy

Ratio VPN does not collect telemetry, has no account system and does not contact any server operated by the project.
It transfers information to other networked systems only in these cases:

- **Update check:** at startup and every 24 hours the app requests the latest release from the GitHub API
  (`api.github.com/repos/ratioAI/ratioVPN`). No identifier is sent. This can be turned off under
  *Settings → Check for updates automatically*. An update is downloaded only after the user clicks.
- **VPN connections:** traffic of the programs the user assigned goes to the WireGuard-compatible servers from the
  configuration files the user imported.
- **Public IP check:** when the user clicks *Check IP* (or for connections in use by the autopilot, and once for
  connections whose country is not yet known), the app asks `www.cloudflare.com/cdn-cgi/trace` for the public IP
  address and country through the respective VPN connection.
- **Name resolution (DNS):** unless turned off under *Settings*, DNS lookups of the Windows system resolver are sent
  through a connected VPN tunnel to the DNS server named in that connection's configuration file (or `1.1.1.1` if the
  file names none). Without a connected tunnel they go out directly as before.
- **Discord notifications:** only if the user enters a Discord webhook URL, event messages are sent to that webhook.

GitHub's handling of the update request is described in the
[GitHub Privacy Statement](https://docs.github.com/site-policy/privacy-policies/github-general-privacy-statement).

## Reporting problems

Report a suspected misuse of a signature or a security problem through
[GitHub Security Advisories](https://github.com/ratioAI/ratioVPN/security/advisories/new) or an
[issue](https://github.com/ratioAI/ratioVPN/issues).
