# ECP Lite

A small Exchange Admin Center-inspired UI for on-premises recipient attributes. Classic ASP.NET Web Forms on .NET Framework, plain JavaScript and CSS. No NuGet packages, third-party assemblies, Exchange installation, PowerShell modules or build pipeline are required by the application. Framework assemblies are referenced from Windows; “no assemblies” means no additional assemblies to deploy, not an absence of .NET framework dependencies.

**Status: initial implementation; demo verified locally, not production-certified.** Live AD operations require validation in your own Exchange-schema test domain before deployment. This is an independent project, not a Microsoft product.

## Features

- List only user/shared mailboxes (local and remote), with All recipients / User mailboxes / Shared mailboxes views. Ordinary AD accounts, Exchange system mailbox types, critical system objects and well-known system account names are excluded.
- Server-side LDAP search and paging: 25/50/100 rows per page, previous/next and direct page navigation. No 500/1000-user directory cap or full-directory browser preload.
- Edit UPN (`userPrincipalName`), alias (`mailNickname`), primary SMTP (`mail` and uppercase `SMTP:`), routing (`targetAddress`) and multivalued `proxyAddresses`.
- Edit 15 identity, organization, contact and address attributes in a Profile tab, including display name, company, job title and department. Configure the allowed/visible profile fields in web.config.
- Hide from the GAL, require authenticated senders, and edit `extensionAttribute1`–`15` in a separate Custom attributes tab. Raw directory attributes appear in Extended properties. Additional mail addresses use horizontal scrolling without word wrap; the primary address stays on General.
- A single-line toolbar with Refresh and right-aligned search stays beneath the page header while the recipient table scrolls. Compact windows show action icons with accessible labels/tooltips.
- Resize columns by dragging header edges or using keyboard arrows, show optional profile/UPN columns, and reorder columns from Columns. Widths/order/visibility are stored as browser preferences; no recipient values are stored there.
- Add an existing AD user through a search dialog (minimum three characters enforced on client and server), selecting remote user/shared type with radio buttons. Creates no AD account, license or mailbox itself; your tenant and sync service handle provisioning.
- Convert remote user mailboxes to remote shared mailboxes and back with toolbar/editor buttons and before/after review. Preserve migration/archive flags and the existing recipient display type, including ACLable state. Show the separate Exchange Online PowerShell follow-up.
- Server validation, a before/after review, CSRF protection, Windows group or Microsoft Entra application-assignment authorization, version checks and production audit intents/results.
- Local-only demo with fictional recipients and session-isolated changes. The explicit connection test can read real domain connection information without loading or changing recipients.
- Configurable AD DNS domain; a blank value discovers the computer's AD domain. Automatic writable DC discovery, session-pinned controller, and configurable LDAPS (default, verified certificates) or signed/sealed LDAP.

## Important support and decommissioning boundary

This application directly writes AD attributes using `System.DirectoryServices`. Microsoft documents Exchange recipient cmdlets as the supported tools for managing these attributes; this application is **not a supported substitute** for those cmdlets and does not reproduce Exchange policies or all validation. It does not uninstall, clean up or configure Exchange.

If on-premises recipient management remains authoritative, Microsoft’s Management Tools-only path says to **shut down, not uninstall**, the last Exchange server. Uninstallation after moving attribute Source of Authority to the cloud is a different path. In a cloud-authoritative environment, manage those attributes in Exchange Online rather than enabling this app’s local writes. Inventory SMTP relay, public folders and hybrid dependencies separately.

- [Recipient management with Management Tools](https://learn.microsoft.com/en-us/exchange/manage-hybrid-exchange-recipients-with-management-tools)
- [Decommissioning after transfer of Source of Authority](https://learn.microsoft.com/en-us/exchange/hybrid-deployment/decommission-last-exchange-server)
- [Convert an Exchange Online mailbox](https://learn.microsoft.com/en-us/exchange/recipients-in-exchange-online/manage-user-mailboxes/convert-a-mailbox)
- [Set-RemoteMailbox and its Type parameter](https://learn.microsoft.com/en-us/powershell/module/exchangepowershell/set-remotemailbox)
- [Recipient attribute and flag mappings](https://learn.microsoft.com/en-us/powershell/exchange/recipientfilter-properties)

## Run the demo

Install/use an existing IIS Express with ASP.NET 4.x. From Windows PowerShell in this folder:

```powershell
.\Start-Demo.ps1 -Port 8098
```

Open `http://localhost:8098/`. The script uses a private temporary IIS configuration and binds only the `localhost` hostname. Keep its terminal open; press Q to stop IIS Express. Demo mode additionally refuses nonlocal API requests. All sample changes disappear after session expiry, an application recycle or a configuration edit. Different browsers/sessions get separate samples. It intentionally does not persist customer data.

To run the API smoke tests against a demo instance:

```powershell
.\tests\Invoke-DemoTests.ps1 -BaseUrl http://localhost:8098
.\tests\Invoke-DirectoryTests.ps1
.\tests\Invoke-AssetTests.ps1 -BaseUrl http://localhost:8098
.\tests\Invoke-RecipientListTests.ps1 -BaseUrl http://localhost:8098
.\tests\Invoke-ProfileTests.ps1 -BaseUrl http://localhost:8098
```

## Microsoft Entra SPA / PWA preparation

Use the [Entra deployment guide](docs/ENTRA-SETUP.md) for the target authentication architecture: one single-tenant registration for the tightly coupled SPA/API, Assignment required on its enterprise application and Default Access assignments. The API validates every bearer token independently; there are no named Entra app roles. Only EntraTenantId and EntraClientId are configured; the redirect URI is derived from the requested HTTPS application URL. Windows authentication remains available for the existing local HTTP preview. Entra mode requires HTTPS and never falls back to Windows or Demo authorization.

The locally bundled Microsoft MSAL Browser 5.26.0 JavaScript is the only third-party runtime library; its [MIT license](docs/MSAL-LICENSE.txt) is included. No extra server assemblies are required. The installable PWA caches only allowlisted static assets and a generic offline page, never recipient/API/authentication responses. Administrative operations require an online connection.

`deployment/Prepare-EntraConfiguration.ps1` generates review-only application payloads and external configuration; it does not register applications or change tenant access. Tenant/application IDs, assignments, HTTPS, delegated LDAPS identity and audit deployment still need environment-specific setup. EnableWrites remains a deployment switch; a fully configured assigned administrator has full recipient administration.

## Deploy to Windows Server 2019 / IIS

Start with the [copy/configure/delegate deployment guide](docs/DEPLOYMENT.md) and root `Grant-ADPermissions.ps1`. It covers computer-account delegation, configuration parameters, scoped schema-derived ACLs, AD group membership management and offline/WhatIf review.

1. Enable IIS, ASP.NET 4.x, .NET Extensibility 4.x, ISAPI Extensions, ISAPI Filters and Windows Authentication through Windows Server roles/features. Windows Server includes .NET Framework 4.7.2; this application targets the .NET 4 framework API surface and also runs on 4.8. ASP.NET is an optional Windows feature, not enabled automatically by copying files.
2. Copy this folder as a dedicated IIS website/application; use an application pool with CLR **v4.0**, Integrated pipeline and 64-bit mode. No `bin` folder or precompiled DLL is needed. Grant the pool read access to the site and normal ASP.NET temporary compilation access, not permission to edit source/configuration.
3. Configure a valid HTTPS certificate and an internal HTTPS binding for production. For Windows authentication, disable Anonymous Authentication and enable Windows Authentication; for Entra use the separate guide and enable Anonymous Authentication at IIS, and restrict site access to your administrative network. API live mode requires HTTPS except for the explicitly enabled local read-only preview described below. Authorization is checked again by the API. No password is stored in configuration.
4. Run the application pool as a dedicated domain service identity (preferably a managed service account), with only delegated read/write permissions to the listed attributes in the chosen OU. The **pool identity**, not the signed-in user's AD token, performs LDAP work; built-in pool identities authenticate to AD as the server computer account, which can be delegated through Grant-ADPermissions.ps1; ASP.NET impersonation must remain off. The optional Windows group check or Entra application assignment decides who can operate that shared identity. Do not run the pool as Domain Admin.
5. Set `Domain` to the AD DNS domain, or leave it blank to use the computer's joined AD domain (not the signed-in user's domain, workgroup, primary DNS suffix or Entra tenant). On an Entra-only joined computer, explicitly configure the AD domain and run with an authorized AD network identity. An empty `LdapServer` discovers a writable controller; an empty `SearchBase` uses its default domain naming context. An explicit server must serve the selected domain, and an explicit scope must be inside it. The selected controller is pinned per browser session for reads/version checks/writes. All directory operations share configurable transport settings: **LDAPS on TCP 636 with certificate verification by default**, or explicitly selected LDAP with mandatory Windows signing/sealing. Optional custom port and explicit certificate-verification override are documented in the deployment guide; there is no automatic fallback. The DC certificate must be trusted, unexpired and valid for that DC's DNS name.
6. Use the default audit directory `~/App_Data/Logs` (protected from HTTP access), or configure an absolute path outside the website. Grant the pool append/create rights and administrators read/retention access; prevent website users from modifying audit records. Logs contain before/after recipient attributes: treat them as administrative personal data and set your own retention policy.
7. Edit the values below, starting with `EnableWrites=false`. Verify directory scope and permissions, test against a disposable OU, then enable writes. Keep deployment-specific configuration out of public source uploads.

```xml
<add key="Mode" value="ActiveDirectory" />
<add key="Domain" value="local.example.com" />
<add key="LdapServer" value="" />
<add key="SearchBase" value="OU=Users,DC=local,DC=example,DC=com" />
<add key="AllowedGroup" value="EXAMPLE\EcpLiteAdmins" />
<add key="AllowedUser" value="" />
<add key="RoutingDomain" value="example.mail.onmicrosoft.com" />
<add key="EnableWrites" value="false" />
<add key="AllowLocalHttpReadOnly" value="false" />
<add key="AuditPath" value="~/App_Data/Logs" />
<add key="VisibleProfileAttributes" value="*" />
```

Use HTTPS-only cookies in production by setting `<httpCookies httpOnlyCookies="true" requireSSL="true" />`. Demo defaults permit HTTP localhost. Keep Windows/.NET patched. Do not expose this administration surface to the public Internet.

`AllowedUser` optionally authorizes one exact Windows login in addition to `AllowedGroup`; it never grants AD permissions. Both require an authenticated Windows identity. Keep it empty in a group-managed deployment. The pool/process identity still performs LDAPS operations.

`web.config` optionally reads `../.local/local.settings.config` for local setting overrides. This external file is ignored if missing. It belongs outside the publishable source folder and contains an `<appSettings>` element with `<add>` entries, never passwords or tokens. Remove or adapt that optional file reference if the production layout differs. Public Domain defaults are empty; the current workspace selects its test domain only in the private external override. Start-Demo refuses a live-mode override rather than presenting real data as a demo.

**Connection & setup → Test directory connection** displays domain source, selected DC, LDAPS port and the result of an authenticated read of the configured naming context. In local/demo diagnostics it also shows web and process identities, which may differ. The explicit test is available in Demo only to local requests; it does not turn sample recipients into real ones. Live recipient reads still require HTTPS, Windows Authentication and the configured authorization.

With Windows Authentication enabled on a demo IIS site, run smoke tests with `-UseWindowsAuthentication` against its trusted HTTPS URL (or from Windows PowerShell 5.1 for HTTP localhost). HTTPS needs a trusted localhost certificate separately from the domain controller's LDAPS certificate. Do not disable validation to work around either certificate chain.

### Local HTTP read-only preview

For an explicitly requested localhost test without a browser HTTPS certificate, set `AllowLocalHttpReadOnly=true` in your external local settings, keep `EnableWrites=false`, bind the site to localhost and keep Windows Authentication enabled. The API still requires the configured authorized Windows identity and checks `Request.IsLocal`. It reads real recipients over **LDAPS 636**, while the browser uses HTTP on loopback. Both `preview` and `save` POST operations are refused with 403 over local HTTP even if someone later enables writes in configuration. Remote HTTP requests remain refused. Production and any real attribute edits require HTTPS; this flag never weakens LDAPS.

## Mailbox type changes

Select a row and click **Convert to shared mailbox** or **Convert to user mailbox** in the toolbar, then review and apply. The recipient editor also provides the corresponding button; there is no mailbox-type dropdown. This edits only the on-premises remote recipient representation:

| Operation | msExchRecipientTypeDetails | msExchRemoteRecipientType |
| --- | --- | --- |
| New remote user | 2147483648 | 1 (ProvisionMailbox) |
| New remote shared | 34359738368 | 97 (ProvisionMailbox + SharedMailbox) |
| Existing remote user → shared | 34359738368 | Existing flags OR 96 |
| Existing remote shared → user | 2147483648 | Existing flags AND NOT 96 |

For example, a migrated user has remote flags 4, changes to 100 as shared, and returns to 4 as user. Existing archive flags are retained. Only known regular/shared remote recipient states may be converted. Local mailboxes, room/equipment recipients, deprovisioning and unknown flag combinations are refused for conversion; use Exchange tools. Existing recipient display type is preserved; a new remote mailbox uses -2147483642. ACLable provisioning and archive creation are not exposed.

**Migrated mailboxes must also be converted in Exchange Online** using an authenticated Exchange Online PowerShell session. The app displays a command such as:

```powershell
Set-Mailbox -Identity 'alex.morgan@contoso.com' -Type Shared
# To convert back:
Set-Mailbox -Identity 'alex.morgan@contoso.com' -Type Regular
```

The application does not run these commands, connect to Microsoft 365, manage permissions or change licensing/account sign-in. Verify the actual cloud recipient type and license requirements before removing or assigning licenses. This command guidance is a separate operator task, not an automated end-to-end cloud conversion.

## Profile fields and column preferences

The Profile tab supports the following ordinary single-valued AD attributes. Relevant attributes are included in Microsoft's [Entra Connect synchronization reference](https://learn.microsoft.com/en-us/entra/identity/hybrid/connect/reference-connect-sync-attributes-synchronized); actual cloud updates still depend on your tenant's synchronization configuration and source of authority.

| Group | Profile fields / AD names |
| --- | --- |
| Identity | Display name (`displayName`), first name (`givenName`), last name (`sn`) |
| Organization | Company (`company`), job title / position (`title`), department (`department`), office (`physicalDeliveryOfficeName`) |
| Contact | Business phone (`telephoneNumber`), mobile (`mobile`), fax (`facsimileTelephoneNumber`), web page (`wWWHomePage`) |
| Address | Street (`streetAddress`), city (`l`), state/province (`st`), postal code (`postalCode`) |

Show all supported fields with `*`, select a comma-separated subset, or use an empty value to hide the Profile tab completely:

```xml
<add key="VisibleProfileAttributes" value="displayName,company,title,department" />
```

Names are case-insensitive. Unknown names are configuration errors; this is an explicit allowlist, not arbitrary AD attribute access. Hidden profile values are omitted from the Profile dictionary and optional columns, and attempted updates to hidden fields are refused server-side. Core identity fields used by the main list (notably DisplayName) remain available there even when their Profile input is hidden. AD delegation and the application's administrator authorization still apply.

Profile edits participate in normal before/after review, optimistic version checks and audit logging. Omitted fields preserve their values; an explicitly empty field clears it. Updating DisplayName does not rename the AD CN or automatically rewrite first/last name or UPN. Profile inputs enforce supported lengths and control-character rules, permit multiline street addresses, and validate changed web page URLs as HTTP(S) without embedded credentials. Delegate write access to the configured attributes before enabling production writes.

The Columns icon to the right of search offers optional UPN and enabled profile fields, visibility checkboxes, left/right order buttons, and Reset columns. DisplayName remains visible so every row retains its selection/detail control. Initial/reset widths fill the available table width automatically. Manual resizing preserves the adjacent column where possible; very narrow windows or many enabled columns scroll horizontally. Drag a header edge to resize; focused resize handles accept Left/Right (10 px), Shift+Left/Right (50 px), and Home (default width). Browser preferences store column keys, widths and visibility only, scoped to the browser origin. Preferences survive paging/reloads. Use Reset columns to restore the four default columns. Click a column header to sort ascending/descending across all matching pages; changing sort returns to page one. Type and GAL use their displayed logical values.

The toolbar is sticky while its recipient table is in view. Narrow viewports keep one row by showing icon buttons and preserve horizontal table scrolling for user-selected column widths. Search stays on the right. The Additional mail addresses tab intentionally excludes the uppercase primary `SMTP:` entry.

## Behavior and limits

- Recipient lists recognize `msExchRecipientTypeDetails` values 1, 4, 2147483648 and 34359738368. Other types (including arbitration, discovery and monitoring mailboxes) are not shown. Critical system objects and known system-account prefixes are also excluded; ordinary service accounts without mailbox state never appear as recipients. A legitimate service account with a normal user/shared mailbox is still a mailbox, not automatically an Exchange system object.
- Directory search/filtering runs on the selected DC under SearchBase. LDAP page-result controls and allowlisted server-side column sorting retrieve one displayed page. There is no 500/1000-object cutoff. Each request keeps opaque page cookies on the same LDAPS connection and traverses preceding pages before returning the requested page; deep random-page navigation therefore costs more than the first page. Only the requested page is returned/materialized for the browser. Counts read only recipient type values using paged requests and are cached for 60 seconds; own writes invalidate them. External changes during paging can move entries/counts, so refresh when reconciling changes.
- Add recipient searches eligible existing person/user objects outside the mailbox list but within SearchBase. At least three characters are required, results are paged, and system objects/existing Exchange recipient state are excluded. This is remote recipient enablement, not AD account creation.
- UPN is independently editable and may be explicitly cleared. An omitted UPN field is rejected to prevent stale clients from silently clearing it. A change can affect AD sign-in and synchronization to Microsoft 365. Duplicate checks cover this DC's domain, not all forest domains/cloud identities; AD may additionally enforce forest uniqueness. Delegate `userPrincipalName` write access if enabling this field in production.
- Primary SMTP uses exactly one uppercase `SMTP:` entry; additional SMTP entries are normalized to lowercase `smtp:`. When changing primary SMTP, add the previous primary as an alias if you want to retain it. Non-SMTP entries (including X500/SIP) can be preserved or removed; this UI refuses creating new ones.
- Duplicate SMTP/proxy/UPN detection searches **all object classes in the selected controller’s domain**, including objects outside SearchBase. It does not query other forest domains or Exchange Online and is not an atomic uniqueness guarantee. Validate those separately in multi-domain environments.
- Values are explicit, not generated by Exchange email address policies. Existing policy metadata is not modified. Do not mix policy-managed writes and manual writes without an agreed process.
- Versions use `uSNChanged` on the pinned controller and are rechecked before the LDAP Modify request. This catches stale editors but is **not a transactional compare-and-swap**; an external writer in the check/write interval can race. Use a single administrative writer during edits. Audit records support investigation, not automatic rollback.
- Auditing writes and flushes an `intent` before AD commit, then writes `committed` afterward. If a commit or final audit write fails, refresh/read AD before retrying: the outcome can be unknown. Intents without completion need operator reconciliation. Session Activity is not the durable audit trail.
- No arbitrary attribute editor, AD user creation/deletion, mailbox deletion, mailbox database changes, Exchange GUID changes, address policies, archive provisioning, bulk modifications, Exchange Online mailbox operations or sync triggering.
- Provisioning is a narrow attribute preset, not an implementation of `Enable-RemoteMailbox`. Verify tenant routing, accepted domains, schema, organizational requirements and licensing in a lab.
- API failures show a reference and generic message. Server tracing records exception type/reference only. Check IIS/Windows diagnostics and permissions for operational troubleshooting.

## Public source layout

```text
App_Code/EcpApi.cs       API, validation and AD/demo providers
App_Code/RecipientQueries.cs  Recipient/system filters, counts and LDAPS paging
App_Code/RecipientProfile.cs  Profile allowlist, visibility and validation
App_Code/DirectoryConnection.cs  Domain/DC discovery and shared LDAP/LDAPS transport
App_Code/EcpAssetHandler.cs  Allowlisted CSS/JS delivery through ASP.NET
assets/app.css          Responsive EAC-inspired layout
assets/app.js           Recipient editor and change review
Api.ashx                JSON endpoint
Default.aspx            Web Forms entry point
web.config              Safe demo defaults / deployment settings
Grant-ADPermissions.ps1  Scoped AD service delegation and AD group membership management
Start-Demo.ps1          IIS Express launcher
tests/                  Connection/filter/profile rules, demo writes, read-only paging and asset checks
README.md               Deployment and limitations
```

Publish **only this folder's contents** as the repository root. Parent `.ai/` memory and `.local/` runtime/test artifacts are not part of this source distribution. No version-control commands or metadata are required.

## License

Copyright (c) 2026 PriCoSoft GmbH. Licensed under the [MIT License](LICENSE). The vendored Microsoft MSAL Browser library keeps its own [MIT license](docs/MSAL-LICENSE.txt).

CSS and JavaScript retain their `/assets/app.css` and `/assets/app.js` URLs but are served by the managed `EcpLiteAssets` handler. This uses ordinary file reads under the application process instead of native static-file/sendfile delivery, which can fail separately from ASPX requests in cloud-backed folders with Windows Authentication. The handler only allows the explicitly listed application assets, PWA files and authentication redirect bridge, sets their MIME types explicitly, supports GET/HEAD and requires cache revalidation. Keep the handler registration when deploying. If a MIME error appears with a 500 response, inspect the server error first: a MIME warning may describe an HTML error response rather than a wrong MIME mapping.

For large demo tests, optionally add `<add key="DemoMailboxCount" value="1205" />` to demo appSettings. The default is 10 fictional mailboxes plus two eligible AD users and excluded system fixtures; this setting is limited to 10–5000 and is never used in ActiveDirectory mode. Tests cover all 1205 records across 13 pages; live LDAPS paging was additionally verified using two-record pages. Production queries use only Windows framework `System.DirectoryServices` / `System.DirectoryServices.Protocols` assemblies, not an external LDAP package.

## Build the deployment-only package

Run `deployment/Build-Deployment.ps1` from the source tree. It creates `../Deploy/0.6.6/EcpLite/`, `../Deploy/0.6.6/EcpLite-0.6.6.zip` and a SHA-256 file using an explicit file allowlist. Existing output is never overwritten; choose another `-OutputDirectory` for later builds. The runtime package excludes tests, developer launchers, internal memory/local overrides and VCS metadata. App_Code files remain required for ASP.NET runtime compilation.

The packaged web.config deliberately differs from development defaults: ActiveDirectory + Entra, HTTPS-only cookies, writes disabled, no HTTP-preview exception and no external local configuration reference. Configure tenant/application IDs and HTTPS before use; incomplete Entra setup blocks recipient access. `START-HERE.txt` provides the deployment sequence.
