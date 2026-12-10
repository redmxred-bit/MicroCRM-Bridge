# Local organization profile — implementation plan

## Goal

Allow an organization administrator to prepare one reusable MicroCRM Bridge profile without requiring the organization to operate a paid OAuth Broker. Each employee imports the profile and independently authorizes their own amoCRM account. Employee access and refresh tokens remain local and are protected with Windows DPAPI.

## OAuth constraints

amoCRM requires the redirect URI to match the registered integration value exactly and documents the redirect as an HTTPS endpoint. A desktop-only client therefore cannot assume that an arbitrary localhost callback is accepted. The no-paid-server MVP will use a static HTTPS callback page (for example, GitHub Pages) that displays the short-lived authorization code for the employee to paste into the desktop app. Token exchange and refresh happen locally.

## Organization profile format

- Versioned .mcbprofile envelope.
- Organization name, default call matching mode, OAuth Client ID, Client Secret, and exact Redirect URI are included only inside authenticated encryption.
- AES-256-GCM with a random salt and nonce; PBKDF2-HMAC-SHA256 derives the encryption key from an administrator-chosen passphrase.
- The passphrase is entered separately during import and is never written to disk or logs.
- On import, Client Secret is immediately persisted using Windows DPAPI on that workstation.
- Employee OAuth access/refresh tokens are never exported in the organization profile.

## Security boundary

This protects the profile while it is transferred and stored. Because a shared confidential OAuth client secret must be used by the desktop app for token exchange and refresh, a determined local user with access to the running process can potentially extract it. DPAPI protects secrets at rest for the current Windows user; it does not turn a distributed desktop app into a confidential OAuth client. The profile must therefore be distributed only to trusted employees, and the integration secret must be rotated if exposed.

## Rollout slices

1. Restore a clean Windows x64 compile baseline.
2. Add profile encryption/decryption and focused tests.
3. Add administrator export and employee import UI with password prompts.
4. Ensure imported local profiles bypass Broker enrollment and use direct per-user OAuth.
5. Update help, package validation, and CI; verify the Windows installer.
6. Keep Broker support as an optional future mode; do not remove its existing code.

## Out of scope

- Deploying or paying for an OAuth Broker.
- Distributing access/refresh tokens.
- Claiming that encryption prevents extraction from a compromised endpoint.
- Live amoCRM tenant testing without credentials and a test account.
