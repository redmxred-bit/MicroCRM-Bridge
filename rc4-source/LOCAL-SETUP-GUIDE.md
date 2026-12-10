# Local OAuth setup without a paid Broker

This setup lets one administrator configure the amoCRM integration once and distribute one encrypted organization profile. Each employee imports that profile and authorizes their own amoCRM user account.

## One-time administrator setup

1. Create one OAuth integration in the company's amoCRM account.
2. Set its Redirect URI to the HTTPS URL where the static `oauth-callback.html` page is hosted. The URI entered in MicroCRM Bridge must match the integration setting exactly.
3. Host `oauth-callback.html` on a static HTTPS host. GitHub Pages or an existing company website can be used; no application server or database is required. The callback page only displays the returned URL and does not send the authorization code to a backend.

   **Free GitHub Pages option for this repository:** after this change is merged, open repository Settings → Pages, select **Deploy from a branch**, choose branch `import/1.0.0-rc4-source` and folder `/ (root)`, then save. The callback URL will be `https://redmxred-bit.github.io/MicroCRM-Bridge/rc4-source/oauth-callback.html`. Use that exact URL as the Redirect URI in amoCRM and in the admin profile.
4. Open MicroCRM Bridge on the administrator's PC and enable administrator mode.
5. Enter the organization name, OAuth Client ID, OAuth Client Secret, and exact HTTPS Redirect URI. Leave Broker URL empty for local mode.
6. Export the organization profile. Choose a long passphrase (at least 12 characters).
7. Send the `.mcbprofile` file and passphrase using separate trusted channels.

## Employee setup

1. Install MicroCRM Bridge.
2. Import the encrypted `.mcbprofile` file and enter the passphrase.
3. Enter the employee's amoCRM account domain and choose the browser.
4. Click **Open amoCRM authorization** and sign in as the employee.
5. On the hosted callback page, copy the complete callback URL. Paste it into the app's callback URL field and finish the connection.
6. Test the connection, then connect MicroSIP.

Each employee performs their own OAuth authorization. Access and refresh tokens are not included in the organization profile; they are stored locally and protected with Windows DPAPI.

## Security model and limitations

- The profile uses AES-256-GCM authenticated encryption. A key is derived from the passphrase with PBKDF2-HMAC-SHA256 (600,000 iterations).
- The passphrase is never stored in the profile.
- The Client Secret is encrypted in transit and at rest in the profile, then stored with Windows DPAPI after import.
- OAuth state is generated per authorization attempt and validated when the callback URL is pasted.
- The callback page is static: it does not transmit the authorization code or state to any service.
- A shared Client Secret must be available to the desktop process for token exchange and refresh. A local administrator or determined user with access to the running process can potentially extract it. This design is suitable only when the organization trusts its managed endpoints and employees. If the Client Secret must never be present on employee PCs, use a server-side Broker instead.
- This mode avoids a paid VPS. Hosting the static callback page still requires a public HTTPS static host. GitHub Pages can be used without running an application server.

## Current implementation boundary

The local profile encryption/import/export and direct OAuth authorization flow are implemented in the feature branch. Build and crypto self-tests are run by GitHub Actions. A live authorization against a real amoCRM tenant, a full Windows installer build, and the final public hosting configuration still require separate verification.
