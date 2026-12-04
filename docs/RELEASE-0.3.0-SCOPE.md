# MicroCRM Bridge 0.3.0 — release scope

## Goal

Prepare a Windows x64 release whose initial integration creation/activation is performed by an amoCRM administrator, while each CRM user authorizes the enabled integration with their own amoCRM identity. API requests must run under that user's permissions; administrator OAuth tokens must not be shared with ordinary users.

This release must not bypass amoCRM role permissions or reuse credentials from another account.

## Compatibility requirements

- Preserve the existing MicroSIP `cmdCallAnswer` integration.
- Preserve the current single-instance behavior and cross-process OAuth refresh synchronization from 0.2.1.
- Preserve DPAPI protection for locally stored secrets and tokens.
- Keep existing browser selection, deal selection, logging, tray, and settings backup behavior unless a verified defect requires a focused change.

## 0.3.0 work items

### 1. OAuth onboarding

- Provide a guided administrator setup document.
- Keep OAuth tokens per authorizing CRM user; do not design a shared administrator token for ordinary users.
- Explain that DPAPI credentials are scoped to the current Windows user profile.
- Keep OAuth Authorization Code flow supported.
- Validate exact Redirect URI matching.
- Explain that Client ID and Client Secret belong to the registered integration and must not be shared publicly.
- Add a connection diagnostics step that separately tests account access, contact read access, and lead read access.
- Do not claim that a normal user can create or initially activate an integration where amoCRM requires administrator privileges.
- Do not embed a shared Client Secret in the desktop executable.

### 2. Call lookup

- Primary flow: normalize caller number, search contacts, resolve linked leads, then open/select matching lead(s).
- Fallback flow: search lead phone fields only if the amoCRM API permissions and available lead fields support it.
- Treat missing permission separately from no matching record.
- Handle pagination and API limits; never silently treat the first page as the complete result set.
- Keep matching deterministic and avoid opening unrelated deals.

### 3. Diagnostics and support

- Show actionable states: not configured, authorization expired, insufficient contacts permission, insufficient leads permission, no match, API/network error.
- Provide a redacted diagnostic report that never includes Client Secret, access token, refresh token, or Authorization Code.
- Include administrator handoff instructions and a user-side verification checklist.

### 4. Security

- Continue DPAPI protection for local credentials.
- Validate account host and OAuth redirect URI.
- Serialize refresh-token rotation across processes.
- Do not log OAuth codes, secrets, or bearer tokens.
- If a server-assisted external-integration flow is pursued later, it must be a separate reviewed component with HTTPS, webhook authenticity validation, state/CSRF protection, replay protection, and explicit data-retention policy. It is not assumed to be available in this release without verifying amoCRM's current registration requirements.

## Acceptance criteria

- Existing MicroSIP call-answer workflow remains intact.
- An administrator can create and activate the integration using the documented steps; each CRM user can authorize the enabled integration where amoCRM role policy permits.
- The application distinguishes contact permission failures from lead permission failures.
- Contact lookup and linked-lead resolution are verified against a test amoCRM account before release.
- Lead-phone fallback is enabled only after API behavior and permissions are verified.
- Windows x64 build and installer complete successfully in GitHub Actions.
- Release notes state exactly which tests were run; no live amoCRM/MicroSIP test is claimed unless performed.

## Current blockers

- The source archive for 0.2.1 is stored in the repository as a ZIP. It must be unpacked and reviewed before implementation changes are made.
- A real test account and an administrator willing to perform the initial integration setup are required to verify OAuth scopes and API behavior.
- Opening deals and linked contact cards in the web UI does not prove that the OAuth API token has contacts read permission.
- Each user authorization is scoped to the authorizing amoCRM user and current Windows profile; do not copy admin tokens to other users.
