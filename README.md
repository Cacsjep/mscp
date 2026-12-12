<p align="center">
  <img src="website/public/favicon.svg" alt="MSCP" width="96" height="96">
</p>

<h1 align="center">MS Community Plugins for Milestone XProtect™</h1>

<p align="center">Free, open source plugins, device drivers and tools for Milestone XProtect™.</p>

<p align="center">
  <a href="https://github.com/Cacsjep/mscp/releases/latest"><img src="https://img.shields.io/github/v/release/Cacsjep/mscp?label=release" alt="Latest release"></a>
  <a href="https://xmscp.com/"><img src="https://img.shields.io/badge/docs-xmscp.com-1F6FEB" alt="Docs"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-MIT-blue" alt="License: MIT"></a>
  <a href=".github/SECURITY.md"><img src="https://img.shields.io/badge/security-policy-1F6FEB" alt="Security policy"></a>
  <a href="https://github.com/Cacsjep/mscp/actions/workflows/build-release.yml"><img src="https://github.com/Cacsjep/mscp/actions/workflows/build-release.yml/badge.svg" alt="Build and release"></a>
  <a href="https://blickholm.com/"><img src="https://img.shields.io/badge/web-blickholm.com-1F6FEB" alt="Website: blickholm.com"></a>
  <a href="https://www.youtube.com/@blickholm"><img src="https://img.shields.io/badge/YouTube-blickholm-FF0000?logo=youtube&amp;logoColor=white" alt="YouTube"></a>
</p>

**MSCP is an independent open source project. Not affiliated with, endorsed by or supported by Milestone Systems.
XProtect™ is a trademark of Milestone Systems A/S.**

MSCP adds to Milestone XProtect™ what many installations miss: Smart Client plugins (FlexView, View Carousel, Remote
Control, Timelapse, Live Exporter and more), Management Client plugins (PKI, Certificate Watchdog, Auditor, HTTP
Requests, Server Log Viewer and more), RTSP and RTMP device drivers and standalone tools. They are built from one
repository and installed with one installer.

Minimum version: Milestone XProtect™ 2023 R3; Smart Client plugins need 2024 R1. The full plugin list and the user
guide are at [xmscp.com](https://xmscp.com/).

## Install

1. Download `MSCPlugins-<version>-Setup.msi` from the [latest release](https://github.com/Cacsjep/mscp/releases/latest).
2. Run it as **Administrator**.
3. Select the plugins and drivers you want to install.
4. The installer stops and starts the Milestone services it needs by itself.

The release also has one ZIP per plugin or driver for a manual install into `C:\Program Files\Milestone\MIPPlugins\`:
see the plugin's page on [xmscp.com](https://xmscp.com/). Check a download against `checksums.txt` of the release
(signed with cosign: `checksums.txt.sig`, `checksums.txt.pem`).

> [!NOTE]
> Always **unblock** downloaded ZIP files before extracting (right-click, Properties, Unblock). Windows marks downloaded
> files as untrusted and blocks the DLLs from loading if you skip this step.

## For developers

- [DEVELOPMENT.md](DEVELOPMENT.md): build from source, the development workflow, releasing, and how to add a new plugin
  or driver step by step.
- [CONTRIBUTING.md](CONTRIBUTING.md): how to contribute and the rules for pull requests.

## License

MIT, see [LICENSE](LICENSE). Third-party components: [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).

These plugins and drivers work directly with your Milestone installation. Always test in a non-production environment
first.

## Support

MSCP is made with the support of Blickholm GmbH.

- Community Support: [GitHub issues](https://github.com/Cacsjep/mscp/issues) for questions, bugs and ideas.
- Enterprise Support: [support plans with an SLA](https://blickholm.com/products/mscp-sla) from Blickholm GmbH,
  contact@blickholm.com.
- Security problems: report them privately, see [SECURITY.md](.github/SECURITY.md).
- Videos: [YouTube](https://www.youtube.com/@blickholm).
