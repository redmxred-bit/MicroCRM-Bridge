# Changelog

## 1.0.0-rc4

- Corrected stale rc2 version metadata in the OAuth broker, diagnostics, deployment guide, and container instructions.
- Added package validation for broker runtime and assembly version consistency.
- Used the portable `IHeaderDictionary` indexer for the Authorization header in broker middleware.
- Confirmed the MicroSIP `cmdCallAnswer` hook passes Caller ID as a command argument; the client handler consumes the appended number.

## 1.0.0-rc3

- Added an in-app Russian instruction center with tabs for quick start, managers, administrators, call troubleshooting, and security.
- Added an **Инструкция** button beside organization-profile import.
- Added the same instruction entry to the system-tray menu.
- Updated desktop version metadata, installer version, CI artifact names, and static package checks to `1.0.0-rc3`.

## Previous release

# Changelog

## 1.0.0-rc4

- Corrected stale rc2 version metadata in the OAuth broker, diagnostics, deployment guide, and container instructions.
- Added package validation for broker runtime and assembly version consistency.
- Used the portable `IHeaderDictionary` indexer for the Authorization header in broker middleware.
- Confirmed the MicroSIP `cmdCallAnswer` hook passes Caller ID as a command argument; the client handler consumes the appended number.

## 1.0.0-rc2

- Bind the current amoCRM refresh-token hash to the individual manager and exact allowed tenant host.
- Reject refresh attempts that present a token not owned by the authenticated manager.
- Serialize refresh-token rotation per manager to avoid concurrent refresh races.
- Re-check manager activation before completing refresh and OAuth token binding.
- Persist only the SHA-256 hash of the current refresh token in the broker manager store.
- Update desktop, broker, installer, CI artifact, and diagnostic version labels to rc2.
- Add static package checks for manager-bound refresh-token handling.

## 1.0.0-rc1

- Use the manager-selected browser for the amoCRM OAuth authorization window, not only for deal-card links.
- Fail clearly when a selected browser or custom executable path is unavailable instead of silently switching to the Windows default browser.
- Correct contact-to-lead lookup to call `GET /api/v4/contacts/{contactId}/links` and read linked lead IDs from `to_entity_id`.
- Search up to five pages of contact results to reduce missed matches in large CRM accounts.
- Mask the phone number in the no-match notification.
- Correct the broker container publishing model: the broker is published as framework-dependent output for the Linux ASP.NET runtime image.
- Run the broker container as the non-root `app` user and persist its manager store volume.
- Add deployment notes and a stable-release checklist, including single-instance broker and revocation limitations.

## 0.9.0

- Added a built-in workplace diagnostics window with checks for CRM host, local manager enrollment, saved OAuth tokens, selected browser, MicroSIP INI file, `cmdCallAnswer` hook, and organization broker health.
- Added export/copy actions for a diagnostics report. The report deliberately excludes OAuth tokens, invitation codes, client secrets, and phone numbers.
- Fixed a compile-time UI reference in the profile import/export button row.
- Improved installer upgrade behavior by asking Windows to close the running application before replacing files.
- Updated the Windows CI workflow to build the desktop client and broker and produce a release bundle.

## 0.8.0

- Organization profile import is a first-run action in the main window.
- Profile validation and confirmation before applying organization settings.
- Preserve manager-local browser and amoCRM account settings during profile import.
