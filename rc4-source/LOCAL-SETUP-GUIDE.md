# Local OAuth setup without a paid Broker

This setup lets one administrator configure the amoCRM OAuth integration once and distribute one encrypted organization profile. Each employee imports that profile and authorizes their own amoCRM user account.

## One-time GitHub Pages configuration

The repository publishes the static OAuth callback page with GitHub Actions. No VPS, application server, or database is required.

1. Open **Repository → Settings → Pages**:
   https://github.com/redmxred-bit/MicroCRM-Bridge/settings/pages
2. Under **Build and deployment**, set **Source** to **GitHub Actions**.
3. Open **Repository → Settings → Environments**:
   https://github.com/redmxred-bit/MicroCRM-Bridge/settings/environments
4. Open the `github-pages` environment.
5. Under **Deployment branches and tags**, allow the branch:
   `import/1.0.0-rc4-source`
   Keep the rule restricted to this branch; do not select all branches unless you intentionally want to allow deployments from every branch.
6. Save the environment protection rule.

The deployment workflow is `.github/workflows/deploy-oauth-callback-pages.yml`. It runs when `rc4-source/oauth-callback.html` or the workflow file changes on `import/1.0.0-rc4-source`, and it can also be started manually from **Actions → Deploy OAuth callback to GitHub Pages → Run workflow**.

**Published callback URL:**

`https://redmxred-bit.github.io/MicroCRM-Bridge/rc4-source/oauth-callback.html`

After a workflow run, open its summary and confirm that the `deploy` job and the **Deploy callback page** step completed successfully. The workflow uploads a `github-pages` artifact and deploys it to the `github-pages` environment. If the run is rejected, check the environment's deployment-branch rule before changing the workflow.

Current deployment record: run [#48567261164](https://github.com/redmxred-bit/MicroCRM-Bridge/actions/runs/48567261164) completed successfully on 2026-12-10. Its deploy job and all deployment steps succeeded, and the `github-pages` artifact was created. This confirms that GitHub Actions completed the deployment; it is not a substitute for opening the public callback URL in a browser and checking it manually.

## One-time administrator setup

1. Create one OAuth integration in the company's amoCRM account.
2. Set its Redirect URI to the published HTTPS callback URL above (or to the exact URL of another static HTTPS host you control).
3. Open MicroCRM Bridge on the administrator's PC and enable administrator mode.
4. Enter the organization name, OAuth Client ID, OAuth Client Secret, and exact HTTPS Redirect URI. The Redirect URI must match the value registered in amoCRM character for character.
5. Leave Broker URL empty to use local OAuth mode.
6. Export the organization profile. Choose a strong passphrase; use at least 12 characters, preferably a longer unique passphrase.
7. Send the `.mcbprofile` file and passphrase through separate trusted channels.

## Employee setup

1. Install MicroCRM Bridge on the employee's Windows account.
2. Import the encrypted `.mcbprofile` file and enter the passphrase.
3. Enter the employee's amoCRM account domain and choose the browser.
4. Click **Open amoCRM authorization** and sign in as the employee.
5. amoCRM redirects the browser to the callback page. Check that the page says the authorization code was received, then copy the complete URL from the page.
6. Paste the complete callback URL into MicroCRM Bridge's callback URL field and finish the connection.
7. Test the amoCRM connection, then connect MicroSIP.

Each employee performs a separate OAuth authorization. Access and refresh tokens are not included in the organization profile; they are stored locally and protected with Windows DPAPI.

## Security model and limitations

- The organization profile uses AES-256-GCM authenticated encryption. A key is derived from the passphrase with PBKDF2-HMAC-SHA256 (600,000 iterations).
- The passphrase is never stored in the profile.
- The Client Secret is encrypted in the exported profile and stored with Windows DPAPI after import.
- OAuth state is generated separately for each authorization attempt and validated when the callback URL is pasted into the app.
- The callback page is static. Its script displays the current callback URL and offers a copy action; it does not send the authorization code or state to a backend. The full callback URL contains a temporary authorization code: do not share it or include it in support screenshots/logs.
- The shared Client Secret must be available to the desktop process for authorization-code exchange and token refresh. A user with sufficient access to the running process may potentially extract it. This design is suitable only for trusted, managed endpoints. If the Client Secret must never be present on employee PCs, use a server-side Broker.
- This mode avoids a paid VPS. GitHub Pages provides static HTTPS hosting without running an application server.

## Current implementation and verification boundary

The local profile encryption/import/export and direct OAuth authorization flow are present in `import/1.0.0-rc4-source`. The Windows x64 CI build has successfully compiled the desktop application, run static package validation and encrypted-profile self-tests, published the desktop executable and OAuth Broker, built the Inno Setup installer, and assembled the release bundle.

The GitHub Pages deployment workflow completed successfully in run [#48567261164](https://github.com/redmxred-bit/MicroCRM-Bridge/actions/runs/48567261164), including the deploy job and Pages artifact creation. Open the callback URL in a browser to confirm public availability before registering it in a production amoCRM integration.

A live OAuth authorization against a real amoCRM tenant and an end-to-end incoming MicroSIP call have not yet been verified. A successful CI build or Pages deployment does not by itself prove those runtime flows.
