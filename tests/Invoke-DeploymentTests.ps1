#Requires -Version 5.1
$ErrorActionPreference='Stop'
$ecpRoot=Split-Path $PSScriptRoot
$ecpScript=Join-Path $ecpRoot 'Grant-ADPermissions.ps1'
$ecpPlan=& $ecpScript -PlanOnly -Domain ad.example.com
if($ecpPlan.AddMembers.Count -ne 0 -or $ecpPlan.RemoveMembers.Count -ne 0 -or $ecpPlan.WriteAttributes.Count -ne 40 -or $ecpPlan.ConfigPath){throw 'Standalone plan must not select the executing computer or auto-load config'}
Write-Output 'PASS: Standalone plan needs no website/config and never adds the executing server implicitly'
$ecpPlan=& $ecpScript -PlanOnly -Domain ad.example.com -ComputerName WEB01 -ServiceAccount 'EXAMPLE\gmsa-ecp$' -AddMembers 'WEB02$','WEB02$' -RemoveMembers 'OLDWEB$'
if($ecpPlan.AddMembers.Count -ne 3 -or 'WEB01$' -notin $ecpPlan.AddMembers -or 'WEB02$' -notin $ecpPlan.AddMembers -or $ecpPlan.RemoveMembers[0] -ne 'OLDWEB$'){throw 'Explicit membership plan incorrect'}
Write-Output 'PASS: Computer/service/add/remove inputs target explicit accounts and deduplicate additions'
$ecpPlan=& $ecpScript -PlanOnly -MembersOnly -ExistingGroupOnly -AddMembers 'WEB01$'
if($ecpPlan.GrantDelegation -or $ecpPlan.WriteAttributes.Count -or $ecpPlan.ReadAttributes.Count -or $ecpPlan.CreateGroupIfMissing){throw 'MembersOnly/ExistingGroupOnly plan incorrect'}
Write-Output 'PASS: MembersOnly skips all delegation and ExistingGroupOnly disables group creation'
$ecpBad=$false;try{& $ecpScript -PlanOnly -AddMembers 'WEB01$' -RemoveMembers 'web01$'|Out-Null}catch{$ecpBad=$true};if(!$ecpBad){throw 'Conflicting membership actions accepted'}
Write-Output 'PASS: Same member cannot be added and removed in one run'
$ecpTemp=Join-Path ([IO.Path]::GetTempPath()) ('ecp-ad-only-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $ecpTemp|Out-Null
$ecpConfig=Join-Path $ecpTemp 'settings.config'
[IO.File]::WriteAllText($ecpConfig,'<configuration><appSettings><add key="Domain" value="ad.example.com"/><add key="VisibleProfileAttributes" value="company,title"/><add key="LdapTransport" value="LDAP"/><add key="LdapVerifyCertificate" value="false"/><add key="AuditPath" value="Z:\does-not-exist\Logs"/></appSettings></configuration>')
$ecpConfigHash=(Get-FileHash -LiteralPath $ecpConfig).Hash
$ecpPlan=& $ecpScript -PlanOnly -ConfigPath $ecpConfig
if($ecpPlan.Domain -ne 'ad.example.com' -or $ecpPlan.WriteAttributes.Count -ne 27 -or $ecpPlan.Port -ne 389 -or $ecpPlan.CertificateVerification){throw 'Snapshot input mapping incorrect'}
if((Get-FileHash -LiteralPath $ecpConfig).Hash -ne $ecpConfigHash){throw 'Configuration input was modified'}
Write-Output 'PASS: Optional snapshot is read-only; profile/transport/bool values parsed and website AuditPath ignored'
$ecpPlan=& $ecpScript -PlanOnly -ConfigPath $ecpConfig -Domain other.example.com -VisibleProfileAttributes '*' -LdapTransport LDAPS -LdapVerifyCertificate $true
if($ecpPlan.Domain -ne 'other.example.com' -or $ecpPlan.Port -ne 636 -or !$ecpPlan.CertificateVerification -or $ecpPlan.WriteAttributes.Count -ne 40){throw 'Explicit parameters did not override snapshot'}
Write-Output 'PASS: Explicit directory/profile/transport parameters override the snapshot'
$ecpStandalone=Join-Path $ecpTemp 'Grant-ADPermissions.ps1'
Copy-Item -LiteralPath $ecpScript -Destination $ecpStandalone
$ecpBackup=Join-Path $ecpTemp 'not-created-backups'
$ecpPlan=& $ecpStandalone -PlanOnly -Domain ad.example.com -ComputerName TARGET01 -BackupDirectory $ecpBackup
if(Test-Path -LiteralPath $ecpBackup){throw 'Offline plan created backup folder'}
Write-Output 'PASS: Copied script works from an unrelated administration folder without creating backup/website files'
$ecpSource=Get-Content -LiteralPath $ecpScript -Raw
if($ecpSource -match 'Set-Acl|Get-Acl|FileSystemAccessRule|IIS AppPool|\$WebsitePath|\$AuditPath|\$AppPoolIdentity'){throw 'Website/NTFS management code remains in AD-only script'}
Write-Output 'PASS: No website/app-pool/audit/NTFS ACL management remains'
# Load only pure ACL helpers from the AST: no script body, network or mutations.
$ecpTokens=$null;$ecpErrors=$null;$ecpAst=[Management.Automation.Language.Parser]::ParseFile($ecpScript,[ref]$ecpTokens,[ref]$ecpErrors)
if($ecpErrors.Count){throw 'Script parse error'}
Add-Type -AssemblyName System.DirectoryServices,System.DirectoryServices.Protocols
foreach($ecpName in @('New-AttributeRule','Get-RuleKey','Escape-Rdn','New-MembershipRequest','Update-Membership','Resolve-Member','Test-MembershipChange','Test-DirectMembership','Escape-Filter')){$ecpFunction=$ecpAst.Find({param($node)$node -is [Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq $ecpName},$true);. ([ScriptBlock]::Create($ecpFunction.Extent.Text))}
$ecpSid=New-Object Security.Principal.SecurityIdentifier('S-1-5-21-1-2-3-1234')
$ecpAttributeGuid=[Guid]::NewGuid();$ecpUserGuid=[Guid]::NewGuid()
$ecpRule=New-AttributeRule $ecpSid WriteProperty $ecpAttributeGuid Descendents $ecpUserGuid
if($ecpRule.ActiveDirectoryRights -ne [DirectoryServices.ActiveDirectoryRights]::WriteProperty -or $ecpRule.InheritedObjectType -ne $ecpUserGuid -or $ecpRule.ObjectType -ne $ecpAttributeGuid -or $ecpRule.InheritanceType -ne [DirectoryServices.ActiveDirectorySecurityInheritance]::Descendents){throw 'Attribute-specific inherited user ACE is incorrect'}
$ecpAcl=New-Object DirectoryServices.ActiveDirectorySecurity
[void]$ecpAcl.AddAccessRule($ecpRule)
$ecpClone=New-Object DirectoryServices.ActiveDirectorySecurity
$ecpClone.SetSecurityDescriptorBinaryForm($ecpAcl.GetSecurityDescriptorBinaryForm(),[Security.AccessControl.AccessControlSections]::Access)
$ecpRules=@($ecpClone.GetAccessRules($true,$false,[Security.Principal.SecurityIdentifier]))
if($ecpRules.Count -ne 1 -or (Get-RuleKey $ecpRules[0]) -ne (Get-RuleKey $ecpRule)){throw 'DACL serialization failed'}
Write-Output 'PASS: DACL serialization preserves attribute GUID, descendant-user restriction and exact WriteProperty right'
if((Escape-Rdn 'Services, Test') -ne 'Services\, Test'){throw 'RDN escaping failed'}
Write-Output 'PASS: Group RDN escaping prevents comma interpretation'
# Exercise .NET request constructors without sending any request.
$ecpAdd=New-Object DirectoryServices.Protocols.AddRequest
[void]$ecpAdd.Attributes.Add((New-Object DirectoryServices.Protocols.DirectoryAttribute('objectClass','group')))
$ecpModification=New-Object DirectoryServices.Protocols.DirectoryAttributeModification
$ecpModification.Name='nTSecurityDescriptor';$ecpModification.Operation=[DirectoryServices.Protocols.DirectoryAttributeOperation]::Replace
[void]$ecpModification.Add($ecpAcl.GetSecurityDescriptorBinaryForm())
$ecpModify=New-Object DirectoryServices.Protocols.ModifyRequest('OU=Test,DC=example,DC=com',$ecpModification)
if($ecpModify.Modifications.Count -ne 1){throw 'DACL modify construction failed'}
Write-Output 'PASS: Group-add and binary DACL-modify request constructors work without network operations'
$ecpMemberDn='CN=WEB01,OU=Servers,DC=ad,DC=example,DC=com'
$ecpAddRequest=New-MembershipRequest 'CN=Services,DC=ad,DC=example,DC=com' $ecpMemberDn $false
$ecpRemoveRequest=New-MembershipRequest 'CN=Services,DC=ad,DC=example,DC=com' $ecpMemberDn $true
if($ecpAddRequest.Modifications[0].Operation -ne [DirectoryServices.Protocols.DirectoryAttributeOperation]::Add -or $ecpRemoveRequest.Modifications[0].Operation -ne [DirectoryServices.Protocols.DirectoryAttributeOperation]::Delete -or $ecpRemoveRequest.Modifications[0].Count -ne 1 -or $ecpRemoveRequest.Modifications[0][0] -ne $ecpMemberDn){throw 'Membership modifications must affect only the explicit member'}
Write-Output 'PASS: Add/remove LDAP requests operate on one explicit direct member and preserve all others'
if(!(Test-MembershipChange $false $false) -or (Test-MembershipChange $true $false) -or !(Test-MembershipChange $true $true) -or (Test-MembershipChange $false $true)){throw 'Membership idempotence failed'}
Write-Output 'PASS: Membership logic is idempotent for all present/absent add/remove combinations'
# Exercise the actual membership check, including a new group with no member attribute.
$script:ecpMemberPresent=$false;$script:ecpSearchFails=$false;$script:ecpSeenFilter=''
function Read-Entry([string]$Dn,[string]$Filter,[string[]]$Attributes){
 $script:ecpSeenFilter=$Filter
 if($script:ecpSearchFails){throw 'Simulated directory access failure'}
 if($script:ecpMemberPresent){[pscustomobject]@{DistinguishedName=$Dn}}
}
$ecpGroupDn='CN=Services,DC=ad,DC=example,DC=com'
if(Test-DirectMembership $ecpGroupDn $ecpMemberDn){throw 'Empty group was treated as containing the member'}
Write-Output 'PASS: Empty/new group without member attribute is treated as not containing the account'
$script:ecpMemberPresent=$true
if(!(Test-DirectMembership $ecpGroupDn $ecpMemberDn)){throw 'Existing direct membership was not detected'}
Write-Output 'PASS: Existing direct membership is detected by base-scope equality search'
[void](Test-DirectMembership $ecpGroupDn 'CN=WEB(01)*,DC=example,DC=com')
if(!$script:ecpSeenFilter.Contains('\28') -or !$script:ecpSeenFilter.Contains('\29') -or !$script:ecpSeenFilter.Contains('\2a')){throw 'Membership filter was not escaped'}
Write-Output 'PASS: Member DNs are escaped before use in the membership search filter'
$script:ecpSearchFails=$true;$ecpFailed=$false
try{[void](Test-DirectMembership $ecpGroupDn $ecpMemberDn)}catch{$ecpFailed=$true}
if(!$ecpFailed){throw 'Directory failure was swallowed as an absent member'}
Write-Output 'PASS: Real directory errors propagate rather than being mistaken for an empty group'
Write-Output 'Deployment checks passed. No AD connection was opened or permissions changed.'
