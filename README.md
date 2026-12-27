# NovaVPN Client

[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)

Windows desktop VPN client prototype built with Avalonia and .NET.

The application focuses on importing proxy/VPN links, managing local profiles, starting an Xray-based local connection runtime, and keeping runtime data outside the installation directory.

Portfolio: [portfolio.lu3x.space](https://portfolio.lu3x.space/)

## Features

* Avalonia desktop UI
* Import of VLESS, VMess, Trojan, Shadowsocks, WireGuard, OpenVPN, and JSON profiles
* Sensitive profile fields protected on disk with Windows DPAPI
* Secrets redacted in logs and config previews
* Warnings for runtime tools loaded from untrusted sources
* Restores the previous Windows proxy settings after disconnect or restart
* Multiple local profiles
* Local profile and settings storage
* Xray configuration generation
* Local proxy/system proxy integration
* Runtime tool status checks
* Tray behavior
* Application logs and startup diagnostics
* Self-contained Windows release build scripts
* Inno Setup installer script

## Stack

* .NET 9
* C#
* Avalonia UI
* Xray-core integration
* PowerShell build scripts
* Inno Setup

## Repository Structure

```text
src/
  MyVpn.App/          Avalonia desktop application
  MyVpn.Core/         Domain models and abstractions
  MyVpn.Transport/    Xray config, process, profile, proxy, and runtime services
  MyVpn.Diagnostics/  Console self-test runner
tests/
  MyVpn.Tests/        Unit tests
assets/               Installer icon assets
build-release.ps1     Self-contained publish script
build-installer.ps1   Inno Setup wrapper
download-xray.ps1     Runtime download helper
download-embedded-xray.ps1
MyVpnClient.iss       Installer definition
```

## Runtime Files

The app stores runtime data under:

```text
%LocalAppData%\MyVpnClient\
```

Typical subdirectories:

```text
vendor\xray\
data\logs\
data\profiles\
data\state\
```

Runtime binaries are not committed to this repository. They should be downloaded for local builds or attached to GitHub Releases as build artifacts.

## Build

Install the .NET 9 SDK first.

Restore and build:

```powershell
dotnet restore .\MyVpnClient.sln
dotnet build .\MyVpnClient.sln -c Release
dotnet test .\MyVpnClient.sln -c Release
```

Download the official Xray runtime for embedding:

```powershell
.\download-embedded-xray.ps1
```

Publish a self-contained Windows build:

```powershell
.\build-release.ps1
```

Build installer:

```powershell
.\build-installer.ps1
```

The installer requires Inno Setup 6.

## Security Notes

Do not commit:

* user VPN links
* imported profiles
* generated Xray configs
* runtime logs
* downloaded runtime binaries
* installer output
* publish artifacts

## Status

Portfolio project. The source is public, but release binaries should be distributed through GitHub Releases rather than committed to git.

## License

MIT. See [LICENSE](LICENSE).
