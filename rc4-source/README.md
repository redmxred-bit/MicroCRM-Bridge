# MicroCRM Bridge 1.0.0-rc4

Windows desktop client and organization OAuth broker connecting MicroSIP with amoCRM.

## Included in this release candidate

- Built-in Russian help opened from the **Инструкция** button and the system-tray menu, with separate guides for quick start, managers, administrators, call troubleshooting, and security.

- Built-in import of `.mcbprofile` organization files from the desktop UI.
- Per-workstation browser selection: system default, Yandex Browser, Chrome, Edge, Firefox, or custom executable path.
- The selected browser is used both for opening CRM deal cards and for the amoCRM OAuth authorization window.
- Automatic MicroSIP INI discovery, with manual path selection only as a fallback.
- `cmdCallAnswer` integration and backup of the original `microsip.ini` before modification.
- Per-manager one-time invitations, broker-side manager records, and manager revocation.
- Broker stores only a hash of each manager’s current amoCRM refresh token, binds it to that manager and tenant, and serializes token rotation to prevent cross-manager refresh and concurrent-rotation races.
- OAuth Client Secret remains on the organization broker; manager tokens are protected locally with Windows DPAPI.
- Diagnostics report that omits OAuth tokens, invitation codes, client secrets, and full phone numbers.
- Phone search checks up to five pages of contacts and obtains linked deals through `GET /api/v4/contacts/{id}/links`.
- Windows x64 installer and Linux-compatible broker container build workflow.

## In-app instructions

Open the desktop application and click **Инструкция** near the organization-profile import button. The same guide is available from the system-tray menu. It explains manager onboarding, administrator setup, browser selection, MicroSIP discovery, troubleshooting, and security precautions.

## Manager onboarding

1. Install MicroCRM Bridge on Windows 11.
2. Click **Импортировать профиль организации…** and select the administrator's `.mcbprofile`.
3. Enter the manager's own amoCRM account host, such as `company.amocrm.ru`.
4. Select the browser installed on this PC. Use the custom path only if automatic detection fails.
5. Enter the one-time invitation code from the administrator and activate access.
6. Click **Подключить amoCRM** and authorize the manager's own amoCRM account in the selected browser.
7. Click **Подключить MicroSIP**. The app searches for `microsip.ini` automatically.
8. Restart MicroSIP so it loads the new `cmdCallAnswer` setting.
9. Use **Диагностика рабочего места…** if something does not work.

The manager must have their own amoCRM access. A broker invitation does not replace amoCRM authorization.

## Administrator setup

1. Create an amoCRM integration and register the exact redirect URI `https://YOUR-BROKER-HOST/oauth/callback`.
2. Deploy the broker behind HTTPS and configure its server-side environment variables.
3. Set `ALLOWED_AMO_HOSTS` to the exact tenant host(s) the organization permits.
4. Generate a high-entropy `BROKER_ADMIN_API_KEY` and keep it outside the client package.
5. Use `scripts/Admin-Console.ps1` to create one-time manager invitations, list staff, and revoke access.
6. Use `scripts/New-OrganizationProfile.ps1` to create the `.mcbprofile` file and distribute it to managers.

The organization profile contains only organization name, HTTPS broker URL, default match mode, schema version, and creation time. It must not contain OAuth secrets, access/refresh tokens, invitation codes, admin API keys, or passwords.

## Build desktop app (Windows 11)

Install .NET 8 SDK and Inno Setup, then run:

```powershell
.\scripts\Verify-Package.ps1
.\build-local.ps1
iscc .\installer\MicroCRM-Bridge.iss
```

The installer is written to `artifacts/installer/`.

## Build and run broker container

The broker is published as a framework-dependent .NET application for the Linux ASP.NET runtime image:

```bash
cd broker
dotnet publish ./MicroCRM.Broker.csproj -c Release -o ./publish
docker build -t microcrm-broker:1.0.0-rc4 .
```

Set the variables from `broker/appsettings.example.env` as real server-side secrets. Mount a persistent volume at `/var/lib/microcrm`. The container listens on HTTP port 8080 internally; expose it only behind a TLS reverse proxy.

## CI build

The workflow `.github/workflows/build-windows.yml` can be started manually. It builds the Windows desktop client, portable broker output, and Inno Setup installer. Pushing a tag such as `v1.0.0-rc4` also creates a GitHub Release with the build bundle attached.

## Known limitations

- This is a release candidate source package, not a verified production installer. It has not been compiled or tested against a live amoCRM tenant or live MicroSIP workstation in this environment.
- Run a single broker instance. OAuth state and short-lived redemption tickets are held in process memory; multi-replica deployment is not supported.
- The manager database is a JSON file on a persistent volume. Back it up and restrict filesystem access.
- Broker revocation blocks further broker calls, but an amoCRM token already issued may remain valid until amoCRM expires or revokes it. Revoke the integration authorization in amoCRM for immediate invalidation.
- The final end-to-end tests listed in `DEPLOYMENT.md` are required before rolling this out to a sales team.

See `DEPLOYMENT.md` and `RELEASE-CHECKLIST.md` before deployment.
