# MicroCRM Bridge 0.2.1

Windows desktop bridge between MicroSIP and amoCRM. The app listens for the MicroSIP `cmdCallAnswer` hook, receives the caller ID as a command-line argument, searches the matching amoCRM contact and its linked leads, then opens the selected lead(s) in the chosen browser.

## 0.2.1 changes

- Fixed the single-instance startup path: a second settings-window launch now exits instead of recursively starting another process.
- Added a named Windows mutex around OAuth refresh-token rotation so independent MicroSIP call-answer processes cannot refresh the same one-time token concurrently.
- Reloaded persisted OAuth credentials after acquiring the cross-process lock; a request receiving 401 for an old access token reuses a token already refreshed by another process.
- Made settings writes use unique temporary files and preserve a newer token pair when an older settings-window snapshot is saved.
- Updated assembly, installer, and GitHub Actions artifact versions to 0.2.1.

## Included features

- Windows Forms settings app for Windows 11 / .NET 8.
- User-editable amoCRM account host (`company.amocrm.ru`, `company.amocrm.com`, or `company.kommo.com`).
- OAuth authorization-code exchange and automatic refresh-token renewal.
- OAuth client secret and access/refresh tokens protected with Windows DPAPI for the current Windows user.
- Search contacts by phone, verify the phone field, load linked leads, sort newest first.
- Two modes: show a multi-select list (open selected or all) or open the newest lead automatically.
- Browser selection: system default, Yandex, Chrome, Edge, Firefox, or custom executable path.
- MicroSIP `cmdCallAnswer` integration with a backup of the INI file.
- Optional Windows startup, tray mode, and local event log.

## Build

Requirements: Windows 10/11 x64 and .NET 8 SDK.

```powershell
cd src
dotnet restore
dotnet publish .\MicroCRM.Bridge.csproj -c Release -r win-x64 --self-contained true /p:PublishSingleFile=true /p:IncludeNativeLibrariesForSelfExtract=true -o ..\publish
```

The published executable is `publish\MicroCRM.Bridge.exe`.

## amoCRM setup (first-time setup for an account)

This desktop-only build uses amoCRM's authorization code from the integration settings. It does not require a local HTTP callback server. A later public multi-account distribution could replace this manual code step with a hosted HTTPS OAuth callback.

1. Sign in to the target amoCRM account as an administrator and create an integration in the account's amoMarket/integrations area.
2. In the integration settings, set Redirect URI to `https://example.com/` (or another HTTPS URL you control). The exact URL must also be entered in MicroCRM Bridge; the values must match character-for-character. amoCRM requires HTTPS for Redirect URI.
3. Grant read access to contacts and leads (and account read access if offered).
4. Copy the integration's Client ID and Client Secret into MicroCRM Bridge.
5. Enable/install the integration and copy the Authorization code shown by amoCRM. Paste it into the Authorization code field and click **Подключить amoCRM**. The code is short-lived (about 20 minutes), so exchange it promptly.
6. Click **Проверить подключение**.

The Client ID/Secret belong to the integration created in that account. The account creator must have administrator permissions. Do not send credentials or tokens to anyone. Tokens are encrypted with Windows DPAPI and can only be decrypted by the same Windows user profile on that PC.

## MicroSIP setup

1. In MicroCRM Bridge, select the exact `microsip.ini` used by the running MicroSIP instance. Portable and installed copies can use different INI files.
2. Click **Подключить MicroSIP**.
3. The app writes `cmdCallAnswer` under `[Settings]` using the Windows Unicode INI API and creates `microsip.ini.microcrm.bak` before the first change.
4. Restart MicroSIP.

MicroSIP documents that `cmdCallAnswer` runs when the user answers an incoming call and passes the Caller ID as a command-line parameter. The bridge does not modify MicroSIP binaries or depend on a particular MicroSIP version.

## Runtime files

- Settings and encrypted tokens: `%LOCALAPPDATA%\MicroCRM Bridge\settings.json`
- Log: `%LOCALAPPDATA%\MicroCRM Bridge\bridge.log`

The log masks all but the last four digits of the phone number.

## Build with GitHub Actions

Push the project to a GitHub repository, open **Actions**, select **Build MicroCRM Bridge**, and run the workflow manually. The workflow publishes a self-contained Windows x64 executable, builds the Inno Setup installer, and uploads both under the artifact name `MicroCRM-Bridge-0.2.1-Windows-x64`. The workflow also runs when a `v*` tag is pushed.

## Limitations to validate on the target account

- The amoCRM integration must have permission to read contacts, links, and leads. API visibility also follows the authorizing user's account permissions.
- This source revision has not been compiled in this environment because the .NET SDK is unavailable here. The Windows GitHub Actions workflow must complete successfully before distributing an installer.
- It has not been tested against a live amoCRM account or a real MicroSIP installation. Test with a non-production CRM account first.
- The current contact search uses `/api/v4/contacts?query=...` and does not yet paginate beyond the first 250 returned contacts.

## Restore MicroSIP configuration

Close MicroSIP, then replace the current INI with `microsip.ini.microcrm.bak`, or remove only the `cmdCallAnswer` key from the `[Settings]` section.
