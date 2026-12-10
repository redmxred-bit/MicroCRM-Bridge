# MicroCRM Bridge 1.0.0-rc4 — deployment notes

This package is a release candidate source bundle. It is not a signed production installer and has not yet passed a live end-to-end test against a customer amoCRM account or MicroSIP workstation.

## Organization broker requirements

- One Linux host or container runtime with Docker/Compose.
- A public HTTPS hostname for the broker, for example `https://bridge.example.com`.
- TLS termination at a reverse proxy (Caddy, nginx, Traefik, or managed ingress).
- A persistent writable volume mounted at `/var/lib/microcrm`.
- One amoCRM integration registered with the exact redirect URI `https://bridge.example.com/oauth/callback`.
- `AMO_CLIENT_ID`, `AMO_CLIENT_SECRET`, `AMO_REDIRECT_URI`, `ALLOWED_AMO_HOSTS`, and a separate random `BROKER_ADMIN_API_KEY` set as server-side environment variables.

`ALLOWED_AMO_HOSTS` is an exact comma-separated allowlist of tenant hosts, such as `company.amocrm.ru`. It is not a wildcard. Every account host that managers may authorize must be listed by the organization administrator.

## Important deployment limits in this release candidate

- Run a single broker instance. OAuth state and short-lived token redemption tickets are held in process memory; multiple replicas without shared state are not supported.
- The manager store is a JSON file on the persistent volume. Back it up regularly and restrict access to the volume.
- The broker container listens on HTTP port 8080 internally. Do not expose that port directly to the public internet; publish it only behind an HTTPS reverse proxy.
- Keep the admin API key and amoCRM Client Secret in server-side secret storage. Never put them in the `.mcbprofile`, desktop client, Git repository, or manager workstation.
- Use a separate admin API key per organization deployment. Rotate it if it may have been exposed.
- The broker stores only a SHA-256 hash of each manager’s current rotating refresh token and checks the manager ID and exact tenant host before refreshing.
- Revoke a manager in the broker when their access should end. To invalidate already-issued amoCRM tokens immediately, also revoke the corresponding integration authorization in amoCRM; broker revocation prevents further broker operations but cannot retroactively invalidate a token already issued by amoCRM.

## Build and package

On Windows 11, install .NET 8 SDK and Inno Setup, then run:

```powershell
.\scripts\Verify-Package.ps1
.\build-local.ps1
iscc .\installer\MicroCRM-Bridge.iss
```

The desktop client is published self-contained for Windows x64. The broker is published as a framework-dependent .NET application for the Linux ASP.NET runtime image used by `broker/Dockerfile`.

## Pre-release test checklist

1. Build the Windows client and installer on a clean Windows 11 machine.
2. Install MicroSIP and confirm automatic `microsip.ini` discovery.
3. Confirm the installer backs up the INI before writing `cmdCallAnswer`.
4. Answer a real inbound call and verify that the phone number is passed to the client process.
5. Test each supported browser, including a missing-browser case and custom EXE path.
6. Import a profile, activate a one-time invitation, and authorize a manager's own amoCRM user.
7. Verify contact lookup and contact-to-lead links for one, multiple, and no matching leads.
8. Verify refresh-token rotation is persisted after each refresh.
9. Revoke a manager and confirm broker requests fail immediately.
10. Restore the broker volume from backup in a staging environment.

Do not roll out this release candidate to a sales team until these checks pass.
