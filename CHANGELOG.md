# Changelog

## 0.3.0

### Added
- Separate account, contacts, leads and linked-lead API diagnostics.
- Redacted diagnostics report suitable for administrator/support handoff.
- Contact pagination for caller lookup.

### Changed
- Resolve linked deals using the documented contacts `with=leads` expansion.
- Deterministic deal ordering.
- Strict validation for account host and HTTPS Redirect URI.
- Redact OAuth credentials from logs and diagnostic errors.
- Updated application and installer version to 0.3.0.

### Preserved
- MicroSIP `cmdCallAnswer`, DPAPI storage, cross-process refresh synchronization, tray, startup, browser selection and MicroSIP INI backup.
