# Release checklist — MicroCRM Bridge 1.0.0

## Source/package checks
- [x] Organization profile import is built into the desktop UI.
- [x] Per-manager browser selection is retained locally.
- [x] OAuth authorization uses the manager-selected browser.
- [x] MicroSIP configuration discovery and `cmdCallAnswer` setup are included.
- [x] Manager invitations are one-time and individually revocable.
- [x] Broker binds each manager refresh-token hash to one manager ID and exact tenant host.
- [x] Broker serializes refresh-token rotation per manager and rejects a previously rotated token.
- [x] Profile excludes credentials and tokens.
- [x] Contact-to-lead lookup uses the contact-specific links endpoint.
- [x] Contact search checks multiple result pages (up to five pages).
- [x] Broker container build uses a portable .NET publish output compatible with the Linux ASP.NET runtime image.
- [x] Deployment limitations and test steps are documented.

## Still required before stable 1.0.0
- [ ] Run `dotnet publish` on Windows 11 and compile the installer.
- [ ] Run the broker container behind HTTPS reverse proxy.
- [ ] Test OAuth authorization with a real amoCRM integration.
- [ ] Test inbound calls with current MicroSIP stable release.
- [ ] Test the API search against real CRM records, including multiple leads per contact.
- [ ] Verify token refresh rotation, cross-manager isolation, concurrent refreshes, and manager revocation end to end.
- [ ] Perform security review and sign the installer.

The checked items describe source implementation and package configuration, not successful runtime validation.
