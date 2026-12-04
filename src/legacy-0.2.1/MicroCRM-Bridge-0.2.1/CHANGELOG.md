# Changelog

## 0.2.1

### Fixed
- Prevented recursive process spawning when a second settings-window instance is launched.
- Serialized OAuth refresh-token rotation across independent Windows processes with abandoned-owner recovery.
- Reused credentials rotated by another process after an HTTP 401 response.
- Prevented an older settings-window snapshot from overwriting newer persisted OAuth tokens.
- Used unique temporary settings files to avoid collisions between concurrent processes.

### Changed
- Updated application, assembly, installer, and CI artifact versions to 0.2.1.
