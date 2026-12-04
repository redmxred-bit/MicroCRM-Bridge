# MicroCRM Bridge 0.3.0

Windows desktop bridge between MicroSIP and amoCRM/Kommo. The application receives MicroSIP `cmdCallAnswer`, searches contacts by caller phone, resolves their linked leads, and opens the matching deal(s) in the selected browser.

## 0.3.0 changes

- Added separate API diagnostics for account, contacts, leads, and contact-to-lead expansion.
- Added a redacted diagnostic report for administrator/support handoff.
- Changed linked-lead resolution to the documented contacts `with=leads` expansion.
- Added pagination for contact search; results are not silently limited to the first 250 records.
- Added deterministic ordering for deals with identical creation timestamps.
- Tightened amoCRM account host and HTTPS Redirect URI validation.
- Redacted bearer credentials and OAuth secret fields from application logs and diagnostic errors.
- Updated application and installer version to 0.3.0.

## Existing functionality retained

- MicroSIP `cmdCallAnswer` integration and INI backup.
- Windows Forms settings, system tray and optional Windows startup.
- Browser selection: system default, Yandex, Chrome, Edge, Firefox or custom executable.
- List or newest-deal opening mode.
- DPAPI-protected Client Secret and OAuth tokens.
- Cross-process OAuth refresh-token mutex and synchronized settings persistence.

## Build

Requirements: Windows 10/11 x64, .NET 8 SDK and Inno Setup 6.

```powershell
dotnet restore .\src\MicroCRM.Bridge.csproj -r win-x64
dotnet publish .\src\MicroCRM.Bridge.csproj -c Release -r win-x64 --no-restore --self-contained true /p:PublishSingleFile=true /p:IncludeNativeLibrariesForSelfExtract=true -o .\publish
iscc .\installer\MicroCRM-Bridge.iss
```

GitHub Actions runs the same Windows x64 publish and installer pipeline for the 0.3.0 release branch and on version tags.

## Setup

See [Administrator setup guide](docs/ADMIN-SETUP-0.3.0.md).

Important: amoCRM administrator authorization and Windows administrator privileges are different. DPAPI protects credentials for the current Windows user profile. The profile that authorizes the integration must be the profile that runs MicroSIP and MicroCRM Bridge. Credentials are not portable between Windows profiles.

## Runtime files

- Settings and encrypted credentials: `%LOCALAPPDATA%\MicroCRM Bridge\settings.json`
- Log: `%LOCALAPPDATA%\MicroCRM Bridge\bridge.log`
- MicroSIP backup: `microsip.ini.microcrm.bak`

Do not share `settings.json`, OAuth tokens, Client Secret or Authorization Code.

## Validation status

The source has been prepared for Windows CI. A successful CI build verifies compilation and installer packaging only. Live amoCRM OAuth, contact permissions, linked-lead resolution, and a real MicroSIP call must be verified against a test account and installation before release. Direct lead-phone fallback remains disabled until its API field visibility and permissions are confirmed.
