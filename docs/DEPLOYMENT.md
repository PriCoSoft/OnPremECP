# Deployment

ECP Lite runs as a classic ASP.NET 4.x IIS application on Windows Server 2019, using installed Windows framework assemblies. No RSAT, Exchange tools, third-party server DLLs, Node.js or build step is needed on the server. The deployment script uses the same built-in LDAP APIs as the application.

## Copy, configure, delegate

1. On an **AD-domain-joined IIS server**, enable IIS ASP.NET 4.x, .NET Extensibility, ISAPI extensions/filters and Windows Authentication if using Windows mode. Create a dedicated site/application and a dedicated pool named `EcpLite`, CLR v4.0, Integrated, 64-bit. Give the pool read/execute access to the copied website. Keep ASP.NET impersonation disabled. Use a trusted HTTPS binding for real administration.
2. Copy the contents of `Code/` into the site. Parent `.ai/` and `.local/` are not deployment files. The optional local appSettings override reference can be removed on the destination; if retained, missing files are ignored. Recycle the pool after changing an external override.
3. Edit `web.config` as below. Prefer a specific recipient OU in `SearchBase`; empty means the entire selected domain. In Entra mode complete the registration/assignments in [ENTRA-SETUP.md](ENTRA-SETUP.md). Enable IIS Anonymous Authentication and disable IIS Windows Authentication for Entra; the business API itself enforces bearer authorization. In Windows mode use the opposite IIS settings and configure `AllowedGroup` or `AllowedUser`.
4. Run `Grant-ADPermissions.ps1` from any Windows administration server with DC connectivity, trusted LDAPS certificates and an identity authorized to create/manage the service group and delegate directory ACLs. No IIS installation/site/configuration is needed on that administration server. Specify the target service/computer account explicitly; the executing computer is never added automatically. Optional ConfigPath is a read-only snapshot, and explicit parameters override it.
5. On the web server, separately create `App_Data/Logs` if needed and grant the selected pool identity write/create access through folder security. The AD-only script never changes website files, audit folders, NTFS ACLs, IIS settings or application pools. Allow replication and refresh the target service/computer account's tickets/logon token; a planned target-server restart is the reliable option after computer-group changes. Test scope/audit/effective rights in a disposable OU, then set EnableWrites=true.

```powershell
# AD-only preview from an administration server; replace example domain/OU/host.
.\Grant-ADPermissions.ps1 -Domain 'ad.example.com' `
  -SearchBase 'OU=Recipients,DC=ad,DC=example,DC=com' `
  -ComputerName 'WEB01' -BackupDirectory 'C:\Admin\ADBackups' -WhatIf

# Optional offline plan: no network or filesystem changes.
.\Grant-ADPermissions.ps1 -Domain 'ad.example.com' -ComputerName 'WEB01' -PlanOnly

# Add/remove explicitly named direct members without changing delegation.
.\Grant-ADPermissions.ps1 -Domain 'ad.example.com' -MembersOnly `
  -ExistingGroupOnly -AddMembers 'WEB02$' -RemoveMembers 'OLDWEB$' -WhatIf

# Configuration snapshot is optional input only; no website access is needed.
.\Grant-ADPermissions.ps1 -ConfigPath 'C:\Admin\settings.config' `
  -ServiceAccount 'EXAMPLE\gmsa-ecp$' -WhatIf
```

Remove WhatIf only when ready to apply the reviewed AD changes. Members accept same-domain SAM account names (computer/gMSA names include `$`), UPNs, or DNs. A DOMAIN\name prefix must match the selected domain's NetBIOS name. Additions are deduplicated; removal deletes only selected direct members and preserves all others. ExistingGroupOnly prevents group creation. MembersOnly skips all recipient ACL/schema work; otherwise missing delegation ACEs are ensured additively. Re-running does not automatically revoke old rights or clear memberships.

`ApplicationPoolIdentity`, `NetworkService` and `LocalSystem` use the AD computer account for outbound Windows authentication. **LocalSystem is unnecessary** and grants substantially more local privileges. Prefer the dedicated `ApplicationPoolIdentity` or NetworkService on a dedicated host. Computer-account delegation applies to processes able to use that host's network identity, not exclusively to this pool. For service-level AD isolation, use a dedicated domain service identity/gMSA and pass `-ServiceAccount 'DOMAIN\service-account$'`; configure the identity in IIS separately.

An Entra-only-joined/workgroup server has no usable AD computer-account trust. A configured AD domain does not create that trust. Domain-join the deployment host or supply an independently configured domain service identity; no passwords are written into web.config or handled by this script.

## web.config parameters

Use the existing `<appSettings>` section. GUIDs/hostnames below are examples, not usable registrations.

```xml
<add key="Mode" value="ActiveDirectory" />
<add key="AuthenticationMode" value="Entra" />
<add key="Domain" value="ad.example.com" />
<add key="LdapServer" value="" />
<add key="SearchBase" value="OU=Recipients,DC=ad,DC=example,DC=com" />
<add key="LdapTransport" value="LDAPS" />
<add key="LdapPort" value="" />
<add key="LdapVerifyCertificate" value="true" />
<add key="LdapTimeoutSeconds" value="30" />
<add key="EntraTenantId" value="11111111-1111-1111-1111-111111111111" />
<add key="EntraClientId" value="22222222-2222-2222-2222-222222222222" />
<add key="RoutingDomain" value="example.mail.onmicrosoft.com" />
<add key="VisibleProfileAttributes" value="*" />
<add key="AuditPath" value="~/App_Data/Logs" />
<add key="EnableWrites" value="false" />
<add key="AllowLocalHttpReadOnly" value="false" />
```

| Parameter | Meaning / default |
| --- | --- |
| Mode | `Demo` (public default, localhost only) or `ActiveDirectory`. |
| AuthenticationMode | `Windows` (public default) or `Entra`; invalid/missing Entra deployment settings fail closed. |
| Domain | Optional AD DNS domain. Empty resolves the computer's **AD domain**, never an Entra tenant or user UPN suffix. |
| LdapServer | Optional writable DC **DNS hostname**; empty discovers and pins a controller per web session. No URL/IP/port/path. |
| SearchBase | Optional domain/OU/container DN; empty uses defaultNamingContext. The scope must belong to the selected domain. The legacy `BaseDn` key is a fallback only when SearchBase is empty. |
| LdapTransport | `LDAPS` default or `LDAP`. LDAP always uses integrated Windows signing **and sealing**; there is no anonymous/simple cleartext bind or downgrade fallback. |
| LdapPort | Empty means 636 (LDAPS) or 389 (LDAP). Explicit integers 1–65535 are supported. No automatic fallback. |
| LdapVerifyCertificate | `true` default uses normal Windows LDAPS certificate trust, name and expiry validation. `false` installs a bypass **only on this application's LDAP connections**, including the deployment script; intended for an explicit exception/test. Use true in production. Has no effect on signed/sealed LDAP or HTTPS/Entra validation. |
| LdapTimeoutSeconds | Connection/request timeout, 5–120; default 30. |
| EntraTenantId | Single tenant GUID; not the AD domain. |
| EntraClientId | Single application (client) GUID, used by both SPA and API. The technical access_as_user scope is fixed; no named roles. Redirect is inferred from the requested HTTPS origin/application path and must be registered in Entra. |
| AllowedGroup / AllowedUser | Optional legacy Windows-mode operator settings only; absent from the Entra configuration/package. **Not** the AD service-delegation group. Ignored for Entra authorization. |
| RoutingDomain | Tenant remote routing suffix, e.g. `example.mail.onmicrosoft.com`. Required when enabling new remote recipients. |
| VisibleProfileAttributes | `*`, selected supported AD names, or empty; controls profile fields and new profile delegation. |
| AuditPath | Audit directory: app-relative paths are resolved beneath the IIS application root; environment variables in absolute paths are expanded. Inside the website only App_Data is permitted. Default `~/App_Data/Logs`. Provision the folder and its NTFS write permissions separately on the web server. |
| EnableWrites | Explicit operational switch, false until deployment checks pass. Assigned Entra users have full functionality; no app roles or separate reader mode. |
| AllowLocalHttpReadOnly | Optional Windows-authenticated local HTTP test only; always rejects preview/save. False for deployment. The startup banner has been removed. |
| DemoMailboxCount | Optional fictional load-test count, 10–5000; ignored in ActiveDirectory mode. |

Also set `<httpCookies httpOnlyCookies="true" requireSSL="true" />` for an HTTPS deployment. The shipped HTTP demo defaults leave requireSSL unset. Keep `<identity impersonate="false" />`; LDAP always uses the pool identity. The framework's Windows authentication setting can remain unchanged in Entra mode: anonymous IIS requests reach the shell and the API replaces the principal only after validating its bearer token.

## Resume after a failed first group membership check

Version 0.6.5 used LDAP Compare to check membership. A newly created/empty group can have no member attribute, causing NoSuchAttribute after delegation ACEs were already written. Version 0.6.6 uses a base-scope member equality search: an absent attribute/value returns no match, while permission/object/connection failures still propagate.

If the previous run already printed successful delegation grants, finish just the intended membership operation (use the same GroupName/SAM parameters if you customized them):

```powershell
.\Grant-ADPermissions.ps1 -ComputerName 'WEB01' -MembersOnly -ExistingGroupOnly -WhatIf
.\Grant-ADPermissions.ps1 -ComputerName 'WEB01' -MembersOnly -ExistingGroupOnly
```

The existing group and delegation ACEs are retained. Alternatively re-run the full command with the corrected script; delegation is additive and membership updates are idempotent. Neither route modifies the website or NTFS permissions.

## AD-only script parameters

The script can run independently from any directory on an administration server. It never auto-discovers/edits a website or reads the script's adjacent web.config. `ConfigPath` is optional and read-only. Supported inputs include Domain, Server, SearchBase, GroupName, GroupSamAccountName, GroupPath, ComputerName, ServiceAccount, AddMembers, RemoveMembers, MembersOnly, ExistingGroupOnly, VisibleProfileAttributes, LdapTransport, LdapPort, LdapVerifyCertificate, LdapTimeoutSeconds, BackupDirectory, PlanOnly and the standard WhatIf/Confirm switches.

ComputerName is the target host whose AD computer account should join the group, not the computer executing the script. It is optional: omit all member parameters to only create/reuse the group and ensure delegation. Local writes are limited to DACL backups under BackupDirectory (default `%ProgramData%\EcpLite\ADBackups`) when an ACL actually changes. Choose an administrator-controlled folder; the script has no website path and cannot assess whether a chosen backup path is publicly exposed. PlanOnly/WhatIf do not create backup folders/files. Old WebsitePath, AuditPath, AppPoolIdentity, AppPoolName and SkipAuditPermissions script parameters have been removed.

## What Grant-ADPermissions.ps1 changes

- Creates/reuses a **domain-local security group**, default display/CN `On-Premise Exchange Management Services`, SAM `OnPremExchangeMgmt`. GroupPath defaults to `CN=Users,<domain DN>`; use `-GroupPath` if that container is unsuitable or relocated. Existing conflicting names/types are rejected.
- Resolves all attribute and user-class schema GUIDs before the first AD change. Missing Exchange schema fails; nothing is guessed or installed.
- Adds inheritable `ListChildren` and read access to the application's selected attribute set at the domain root. These reads cover all object classes for domain-wide proxy/UPN duplicate checks; writes remain limited to the selected SearchBase.
- Adds only attribute-specific `WriteProperty` ACEs for **descendant user objects** beneath SearchBase: UPN, Exchange addressing/type/GAL/sender settings, extensionAttribute1–15, and enabled profile fields (40 attributes with all profiles enabled). It grants no GenericAll, password reset, user creation/deletion, group administration or schema changes. Plain user objects need these attribute rights for remote-recipient enablement.
- Adds explicitly selected computer/service/principal accounts as direct group members and removes only explicitly named members. Reruns reuse matching entries, preserving other memberships/ACLs. Removing profile fields or changing scope does **not** revoke older delegation: review/remove obsolete ACEs separately.
- Saves each original DACL with its DN, server and timestamp under `%ProgramData%\EcpLite\ADBackups` before changing it (`-BackupDirectory` overrides). Other ACEs, denies, owner and SACL are preserved. A sequence of group/ACL/membership changes is not transactional; rerun after resolving a failure. Backups support reviewed manual recovery, not an automatic overwrite of later administrators' changes.
- Does not change the website, IIS, application pools, audit directories or NTFS permissions. Provision local website/audit permissions separately on the target web server.

The script does not install IIS, create/bind the site, edit configuration, change the pool identity, join the domain, change Entra applications, trust certificates, or modify recipient values.

Protected objects/AdminSDHolder, blocked ACL inheritance, explicit deny ACEs and hardened domain policies can prevent effective access; the script does not override those boundaries. Keep privileged administrator accounts outside the recipient management OU. Reads outside the selected domain/forest and cloud uniqueness are not provided. Group changes need replication and a refreshed machine/service token.

## Verification

```powershell
.\tests\Invoke-DirectoryTests.ps1
.\tests\Invoke-DeploymentTests.ps1
```

These checks compile framework code and test transport validation, LDAP modification construction, token validation, delegation plans and scoped DACL construction without changing AD. Live tests here validated LDAPS reads and a read-only deployment `-WhatIf` with the installed schema. Actual delegation/effective permissions, Entra sign-in and a real recipient write must be validated in the target deployment/test OU; they have not been executed against this project's live directory.

References: [IIS application pool identities and network computer credentials](https://learn.microsoft.com/en-us/iis/manage/configuring-security/ensure-security-isolation-for-web-sites), [property-specific inherited AD permissions](https://learn.microsoft.com/en-us/windows/win32/ad/setting-rights-to-specific-properties-of-specific-types-of-objects), [LDAP signing](https://learn.microsoft.com/en-us/dotnet/api/system.directoryservices.protocols.ldapsessionoptions.signing), [LDAP sealing](https://learn.microsoft.com/en-us/dotnet/api/system.directoryservices.protocols.ldapsessionoptions.sealing).
