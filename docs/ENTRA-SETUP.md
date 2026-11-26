# Microsoft Entra setup: one application registration

Applies to ECP Lite deployment **0.6.6**. Reviewed: 2026-10-28.

This is the current single-registration setup. The unversioned `Deploy/EcpLite/` folder belongs to the obsolete 0.5 package. Use the versioned deployment linked by `Deploy/START-HERE.txt`.

ECP Lite is one tightly coupled SPA and same-origin ASP.NET API. Use **one single-tenant registration** and its enterprise application. No named application roles, second API registration, client secret or Graph runtime permissions are required. Users/groups assigned through Default Access receive full ECP Lite functionality when writes are enabled.

## web.config

Use these settings in the IIS deployment:

```xml
<add key="Mode" value="ActiveDirectory" />
<add key="AuthenticationMode" value="Entra" />
<add key="EntraTenantId" value="11111111-1111-1111-1111-111111111111" />
<add key="EntraClientId" value="22222222-2222-2222-2222-222222222222" />
```

TenantId selects the organization's tenant. ClientId identifies the single application and is also the expected API token audience/client. These are the only two Entra identifiers in web.config. The OAuth scope name is fixed in the application; the redirect address is derived automatically.

## Register and expose the application

1. Create one **single-tenant** app registration. Copy its Directory (tenant) ID and Application (client) ID into the settings above.
2. Under Authentication, add the **Single-page application** platform. Register the exact HTTPS redirect address: the public IIS application URL followed by `/auth-redirect.html`. Example: `https://ecp.example.com/auth-redirect.html`, or `https://admin.example.com/ecp/auth-redirect.html` when deployed beneath `/ecp`. Do not enable implicit grants or create a client secret.
3. Under Expose an API, use the default Application ID URI `api://<client ID>` and add a delegated scope named **access_as_user**, enabled, with admin consent only. Set the API access token version to **2** (`api.requestedAccessTokenVersion=2` in the manifest). This is a technical OAuth permission, not an application role/user category. The same registration represents the browser client and its API.
4. Add this application's own delegated access_as_user permission under API permissions and grant administrator consent. The frontend requests `<client-ID-GUID>/access_as_user`, using the GUID resource form for a token requested by the application for itself. Do not replace this with an api:// request prefix or a Graph scope. No Graph token is used for directory operations.
5. Under **Enterprise applications → this application → Properties**, set **Assignment required? = Yes**. Assign the authorized users/groups under Users and groups with **Default Access**. No named role needs to be defined. Use direct group membership; nested groups are not a substitute for assignment. Group assignment licensing is tenant-dependent.

The API validates the token's signature, issuer/tenant, audience, calling client, lifetime, user identity and exact delegated scope. It rejects ID tokens and application-only tokens. A roles claim is not required: Default Access normally has none. Entra controls token issuance according to the enterprise application's assignment setting. The backend does not query Graph for assignments or the Assignment required property; keeping that cloud setting enabled is part of deployment. Disabling it broadens token eligibility. Global Administrators are exempt from Entra's assignment requirement, so verify denial with a normal unassigned test account. Existing issued access tokens may remain valid until expiry after assignment removal.

## Automatic redirect address

The backend computes the redirect address from the actual **HTTPS origin, port and IIS application path**, ending in auth-redirect.html. Page names, query strings and fragments are not retained. There is no duplicate URI setting in web.config.

This does not register URLs automatically in Entra: every public address used for sign-in must be registered there first. A hostname/path mismatch is rejected by Entra. Restrict the IIS HTTPS bindings to the intended hostnames. Untrusted X-Forwarded-* headers are not used; a reverse proxy must preserve the intended host and provide HTTPS to IIS. A request arriving at IIS as HTTP is refused in Entra mode.

The dedicated redirect page runs Microsoft's MSAL v5 redirect bridge only. Do not add routing, API calls or Cross-Origin-Opener-Policy headers to it. MSAL stores its authentication cache in tab-scoped sessionStorage, which supports redirect flows and survives the round trip. The session cache is not shared between tabs; use Sign out to end the application session. Silent renewal uses cached access/refresh tokens and requests interaction when needed.

## IIS and AD identities

Use a dedicated trusted HTTPS site/pool with IIS **Anonymous Authentication enabled** and **Windows Authentication disabled** in Entra mode. The static sign-in shell is reachable anonymously; every recipient API operation requires a valid Entra access token. Missing configuration/tokens never fall back to Windows or Demo. Set HTTPS-only cookies.

Windows AllowedGroup/AllowedUser settings belong only to the optional Windows-authenticated local preview; they are not included in Entra configuration and do not manage Entra access. The separate AD service-delegation group created by Grant-ADPermissions.ps1 authorizes the server's LDAP identity, not people signing in. Entra sign-in does not provide AD network credentials. Use [DEPLOYMENT.md](DEPLOYMENT.md) for pool/computer-account delegation and LDAP/audit settings.

## Optional review-only preparation script (source tree only)

```powershell
.\deployment\Prepare-EntraConfiguration.ps1 `
  -TenantId '<tenant GUID>' -ClientId '<application GUID>' `
  -RedirectUri 'https://ecp.example.com/auth-redirect.html' `
  -OutputDirectory 'D:\EcpLite-Deployment\Prepared'
```

This helper is located in `Code/deployment/` in the source distribution and is intentionally omitted from the runtime ZIP. The manual portal steps above are sufficient. It creates one application PATCH body, the enterprise application's assignment-required PATCH, generated scope ID and minimal appSettings. It makes **no cloud changes**. The URI parameter is used to prepare the Entra registration; it is not written into web.config. Use the application **object ID** when applying the application PATCH, and the service principal **object ID** for the enterprise PATCH. Collection PATCHes can replace existing scopes/permissions; review and use a dedicated registration. Apply consent and assignments separately.

## Audit location

The current default is `<add key="AuditPath" value="~/App_Data/Logs" />`, relative to the IIS application root. Create the folder on the web server and grant the selected pool identity write access separately. `Grant-ADPermissions.ps1` manages only AD and does not alter folders or NTFS permissions. IIS request filtering blocks HTTP access to App_Data. An explicit external audit path remains optional. Actual log files are never included in the deployment ZIP.

## Updating a deployed 0.6.x site

The 0.6.6 update ZIP contains Grant-ADPermissions.ps1, the deployment guide, Default.aspx, assets/auth.js, assets/app.js, service-worker.js and this guide. Extract it over the existing application, preserving web.config and App_Data/Logs. Reload with Ctrl+F5 afterward. No Entra registration or AD delegation changes are needed for this fix.

This fixes a pre-navigation MSAL configuration error: loginRedirect cannot use memoryStorage (in_mem_redirect_unavailable). The application now uses sessionStorage and prevents concurrent/early sign-in clicks. Authentication errors show sanitized error codes and correlation references; raw exceptions, tokens and personal information are not logged. If the application still shows the old message, check that the browser loaded the updated assets/auth.js; the service worker uses a new static-cache version and removes old app caches on activation.

## Target validation

Test an assigned normal user, an unassigned normal user, wrong-tenant/audience/client/expired/ID tokens, sign-out/renewal, Conditional Access, signing-key rollover and real delegated AD writes/audit in a disposable OU. Local tests use ephemeral keys and verify strict scope checks with no role claim, automatic redirect roots/subpaths/ports and HTTP rejection. A real tenant sign-in has not been tested because deployment IDs/HTTPS registration are not supplied in this workspace.

The PWA caches allowlisted static assets and generic offline content only. API/configuration/recipient pages and auth redirects are not cached; administration requires a network connection.

## References and vendored library

- [App registration guidance: tightly coupled apps are an exception to separate registrations](https://learn.microsoft.com/en-us/security/zero-trust/develop/app-registration)
- [Default Access satisfies assignment without a roles claim](https://learn.microsoft.com/en-us/troubleshoot/entra/entra-id/app-integration/error-code-AADSTS50105-user-not-assigned-role)
- [Microsoft identity errors, including GUID-resource requirement for AADSTS90009](https://learn.microsoft.com/en-us/entra/identity-platform/reference-error-codes)
- [MSAL initialization](https://learn.microsoft.com/en-us/entra/msal/javascript/browser/initialization)
- [MSAL redirect bridge](https://learn.microsoft.com/en-us/entra/msal/javascript/browser/redirect-bridge)

MSAL Browser 5.26.0 was obtained from the official `@azure/msal-browser` npm package and its published SHA-512 tarball integrity was verified: `GYKRquzDZmZggCdStWy2bNJKnPui1upssSuznJgP+/h6Mb0ldkUkaGvaY6uSGGmZOm0CGiBQ3b5BiGy43BpXSg==`. Its MIT license is preserved in `docs/MSAL-LICENSE.txt`. No npm installation, build pipeline or server assembly is needed at deployment. Maintain the vendored SDK and API validation with security updates.

