#Requires -Version 5.1
<#
.SYNOPSIS
Manages ECP Lite AD delegation and service-group membership from any Windows administration server.
.DESCRIPTION
Uses Windows .NET LDAP APIs and the executing identity's AD permissions. No IIS/RSAT/Exchange module is required.
Only AD objects/ACLs/memberships are changed. Local writes are limited to DACL backups in BackupDirectory.
No website, IIS configuration, application pool, certificate store, audit folder or NTFS ACL is modified.
ConfigPath is an OPTIONAL read-only web.config snapshot; it is never discovered or modified automatically.
Explicit command-line parameters override snapshot values. No computer/service account is implicitly added.
Use -ComputerName to target an IIS host, -AddMembers/-RemoveMembers for explicit membership changes,
and -MembersOnly to skip recipient delegation. -ExistingGroupOnly forbids group creation.
-PlanOnly is offline; -WhatIf performs read-only discovery and reports proposed changes.
#>
[CmdletBinding(SupportsShouldProcess=$true,ConfirmImpact='Medium')]
param(
 [string]$ConfigPath,
 [string]$Domain,
 [string]$Server,
 [string]$SearchBase,
 [string]$GroupName='On-Premise Exchange Management Services',
 [string]$GroupSamAccountName,
 [string]$GroupPath,
 [string]$ComputerName,
 [string]$ServiceAccount,
 [string[]]$AddMembers=@(),
 [string[]]$RemoveMembers=@(),
 [switch]$MembersOnly,
 [switch]$ExistingGroupOnly,
 [string]$VisibleProfileAttributes='*',
 [ValidateSet('LDAP','LDAPS')][string]$LdapTransport='LDAPS',
 [ValidateRange(0,65535)][int]$LdapPort=0,
 [bool]$LdapVerifyCertificate=$true,
 [ValidateRange(5,120)][int]$LdapTimeoutSeconds=30,
 [string]$BackupDirectory=(Join-Path $env:ProgramData 'EcpLite\ADBackups'),
 [switch]$PlanOnly
)
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.DirectoryServices,System.DirectoryServices.Protocols
$ecpSettings=@{};$ecpConfigPath=''
if($ConfigPath){
 $ecpConfigPath=[IO.Path]::GetFullPath([Environment]::ExpandEnvironmentVariables($ConfigPath))
 if(!(Test-Path -LiteralPath $ecpConfigPath -PathType Leaf)){throw "Optional configuration snapshot not found: $ecpConfigPath"}
 [xml]$ecpConfig=Get-Content -LiteralPath $ecpConfigPath -Raw
 if(!$ecpConfig.configuration.appSettings){throw 'The configuration snapshot must contain appSettings.'}
 foreach($ecpNode in @($ecpConfig.configuration.appSettings.SelectNodes('add'))){$ecpSettings[[string]$ecpNode.key]=[string]$ecpNode.value}
 # Match explicitly supplied appSettings file overrides as read-only input.
 $ecpExternal=$ecpConfig.configuration.appSettings.GetAttribute('file')
 if($ecpExternal){$ecpExternal=[IO.Path]::GetFullPath((Join-Path (Split-Path $ecpConfigPath) $ecpExternal));if(Test-Path -LiteralPath $ecpExternal){[xml]$ecpExtra=Get-Content -LiteralPath $ecpExternal -Raw;foreach($ecpNode in @($ecpExtra.appSettings.SelectNodes('add'))){$ecpSettings[[string]$ecpNode.key]=[string]$ecpNode.value}}}
}
foreach($ecpPair in @(@('Domain','Domain'),@('Server','LdapServer'),@('SearchBase','SearchBase'),@('VisibleProfileAttributes','VisibleProfileAttributes'),@('LdapTransport','LdapTransport'),@('LdapPort','LdapPort'),@('LdapTimeoutSeconds','LdapTimeoutSeconds'))){
 if(!$PSBoundParameters.ContainsKey($ecpPair[0]) -and $ecpSettings.ContainsKey($ecpPair[1])){Set-Variable -Name $ecpPair[0] -Value $ecpSettings[$ecpPair[1]]}
}
if(!$PSBoundParameters.ContainsKey('LdapVerifyCertificate') -and $ecpSettings.ContainsKey('LdapVerifyCertificate')){
 $ecpParsedVerify=$true
 if(![bool]::TryParse([string]$ecpSettings['LdapVerifyCertificate'],[ref]$ecpParsedVerify)){throw 'LdapVerifyCertificate must be true or false.'}
 $LdapVerifyCertificate=$ecpParsedVerify
}
if(!$PSBoundParameters.ContainsKey('SearchBase') -and !$SearchBase){$SearchBase=[string]$ecpSettings['BaseDn']}
$ecpProfileAttributes=@('displayName','givenName','sn','company','title','department','physicalDeliveryOfficeName','telephoneNumber','mobile','facsimileTelephoneNumber','wWWHomePage','streetAddress','l','st','postalCode')
$ecpEnabledProfile=@();$ecpProfile=$VisibleProfileAttributes.Trim()
if($ecpProfile -eq '*'){$ecpEnabledProfile=$ecpProfileAttributes}
elseif($ecpProfile){foreach($ecpName in $ecpProfile.Split(',')){$ecpName=$ecpName.Trim();if(!$ecpName){continue};if($ecpName -notin $ecpProfileAttributes){throw "Unknown VisibleProfileAttributes entry: $ecpName"};$ecpEnabledProfile+=($ecpProfileAttributes|Where-Object{$_ -eq $ecpName})}}
$ecpWriteAttributes=@(@('userPrincipalName','mailNickname','mail','targetAddress','proxyAddresses','msExchHideFromAddressLists','msExchRequireAuthToSendTo','msExchRemoteRecipientType','msExchRecipientTypeDetails','msExchRecipientDisplayType')+@(1..15|ForEach-Object{'extensionAttribute'+$_})+@($ecpEnabledProfile)|Sort-Object -Unique)
$ecpReadAttributes=@($ecpWriteAttributes+@('objectGUID','objectClass','objectCategory','displayName','sAMAccountName','distinguishedName','uSNChanged','isCriticalSystemObject','homeMDB','homeMTA','msExchHomeServerName')|Sort-Object -Unique)
if(!$GroupName.Trim() -or $GroupName.Length -gt 64 -or $GroupName -match '[\x00-\x1f]'){throw 'GroupName must contain 1-64 printable characters.'}
if(!$GroupSamAccountName){if($GroupName -eq 'On-Premise Exchange Management Services'){$GroupSamAccountName='OnPremExchangeMgmt'}else{$ecpSha=[Security.Cryptography.SHA256]::Create();try{$ecpHash=[BitConverter]::ToString($ecpSha.ComputeHash([Text.Encoding]::UTF8.GetBytes($GroupName))).Replace('-','').Substring(0,8)}finally{$ecpSha.Dispose()};$GroupSamAccountName=($GroupName -replace '[^A-Za-z0-9_-]','');if($GroupSamAccountName.Length -gt 11){$GroupSamAccountName=$GroupSamAccountName.Substring(0,11)};$GroupSamAccountName+='-'+$ecpHash}}
if($GroupSamAccountName.Length -gt 20 -or $GroupSamAccountName -notmatch '^[A-Za-z0-9_-]+$'){throw 'GroupSamAccountName must contain 1-20 letters/digits/underscore/hyphen.'}
$ecpRequestedAdd=@($AddMembers);if($ComputerName){$ecpRequestedAdd+=($ComputerName.TrimEnd('$')+'$')};if($ServiceAccount){$ecpRequestedAdd+=$ServiceAccount}
$ecpRequestedAdd=@($ecpRequestedAdd|ForEach-Object{$_.Trim()}|Where-Object{$_}|Sort-Object -Unique)
$ecpRequestedRemove=@($RemoveMembers|ForEach-Object{$_.Trim()}|Where-Object{$_}|Sort-Object -Unique)
if(@($ecpRequestedAdd|Where-Object{$_ -in $ecpRequestedRemove}).Count){throw 'The same account cannot be added and removed in one run.'}
$ecpTransport=$LdapTransport.ToUpperInvariant();if($ecpTransport -notin @('LDAP','LDAPS')){throw 'LdapTransport must be LDAP or LDAPS.'}
$ecpPort=$LdapPort;if(!$ecpPort){$ecpPort=if($ecpTransport -eq 'LDAPS'){636}else{389}}
if($ecpPort -lt 1 -or $ecpPort -gt 65535){throw 'Invalid LdapPort.'}
$ecpVerify=$LdapVerifyCertificate;$ecpTimeout=$LdapTimeoutSeconds
if($ecpTimeout -lt 5 -or $ecpTimeout -gt 120){throw 'LdapTimeoutSeconds must be between 5 and 120.'}
$BackupDirectory=[Environment]::ExpandEnvironmentVariables($BackupDirectory)
if(![IO.Path]::IsPathRooted($BackupDirectory)){throw 'BackupDirectory must be absolute.'}
$BackupDirectory=[IO.Path]::GetFullPath($BackupDirectory)
if($MembersOnly){$ecpReadAttributes=@();$ecpWriteAttributes=@()}
$ecpPlan=[pscustomobject]@{ConfigPath=$ecpConfigPath;Domain=if($Domain){$Domain}else{'(executing computer AD domain)'};Server=if($Server){$Server}else{'(writable DC discovery)'};SearchBase=if($SearchBase){$SearchBase}else{'(domain root)'};GroupName=$GroupName;GroupSamAccountName=$GroupSamAccountName;CreateGroupIfMissing=(!$ExistingGroupOnly);AddMembers=$ecpRequestedAdd;RemoveMembers=$ecpRequestedRemove;GrantDelegation=(!$MembersOnly);Transport=$ecpTransport;Port=$ecpPort;CertificateVerification=$ecpVerify;WriteAttributes=$ecpWriteAttributes;ReadAttributes=$ecpReadAttributes;BackupDirectory=$BackupDirectory}
if($PlanOnly){return $ecpPlan}
function Escape-Filter([string]$Value){$Value.Replace('\','\5c').Replace('*','\2a').Replace('(','\28').Replace(')','\29').Replace([string][char]0,'\00')}
function Escape-Rdn([string]$Value){$ecpRdn=[regex]::Replace($Value,'[\\,"+<>;=]',{param($ecpMatch)'\'+$ecpMatch.Value});if($ecpRdn.StartsWith(' ') -or $ecpRdn.StartsWith('#')){$ecpRdn='\'+$ecpRdn};if($ecpRdn.EndsWith(' ')){$ecpRdn=$ecpRdn.Substring(0,$ecpRdn.Length-1)+'\ '};$ecpRdn}
function Read-Entry([string]$Dn,[string]$Filter,[string[]]$Attributes,[System.DirectoryServices.Protocols.SearchScope]$Scope=[System.DirectoryServices.Protocols.SearchScope]::Base){$ecpRequest=New-Object System.DirectoryServices.Protocols.SearchRequest($Dn,$Filter,$Scope,$Attributes);$ecpResponse=[System.DirectoryServices.Protocols.SearchResponse]$ecpLdap.SendRequest($ecpRequest);return $ecpResponse.Entries}
function Read-Value($Entry,[string]$Attribute){if($null -eq $Entry.Attributes[$Attribute] -or !$Entry.Attributes[$Attribute].Count){return ''};[string]$Entry.Attributes[$Attribute][0]}
function Get-SchemaGuid([string]$Name){$ecpEntries=@(Read-Entry $ecpSchema ('(lDAPDisplayName='+(Escape-Filter $Name)+')') @('schemaIDGUID') Subtree);if($ecpEntries.Count -ne 1){throw "Required Exchange/AD schema attribute or class is missing: $Name"};return New-Object Guid(,$ecpEntries[0].Attributes['schemaIDGUID'][0])}
function New-AttributeRule($Sid,$Right,$AttributeGuid,$Inheritance,$ClassGuid){New-Object System.DirectoryServices.ActiveDirectoryAccessRule($Sid,[System.DirectoryServices.ActiveDirectoryRights]$Right,[Security.AccessControl.AccessControlType]::Allow,[Guid]$AttributeGuid,[System.DirectoryServices.ActiveDirectorySecurityInheritance]$Inheritance,[Guid]$ClassGuid)}
function Get-RuleKey($Rule){'{0}|{1}|{2}|{3}|{4}|{5}' -f $Rule.IdentityReference.Value,[int]$Rule.ActiveDirectoryRights,[int]$Rule.AccessControlType,$Rule.ObjectType,[int]$Rule.InheritanceType,$Rule.InheritedObjectType}
function Grant-Rules([string]$Dn,[object[]]$Rules,[string]$Label){
 $ecpRequest=New-Object System.DirectoryServices.Protocols.SearchRequest($Dn,'(objectClass=*)',[System.DirectoryServices.Protocols.SearchScope]::Base,@('nTSecurityDescriptor'))
 [void]$ecpRequest.Controls.Add((New-Object System.DirectoryServices.Protocols.SecurityDescriptorFlagControl([System.DirectoryServices.Protocols.SecurityMasks]::Dacl)))
 $ecpResponse=[System.DirectoryServices.Protocols.SearchResponse]$ecpLdap.SendRequest($ecpRequest)
 if($ecpResponse.Entries.Count -ne 1 -or $null -eq $ecpResponse.Entries[0].Attributes['nTSecurityDescriptor']){throw "Cannot read DACL on $Dn"}
 $ecpSecurity=New-Object System.DirectoryServices.ActiveDirectorySecurity
 $ecpSecurity.SetSecurityDescriptorBinaryForm([byte[]]$ecpResponse.Entries[0].Attributes['nTSecurityDescriptor'][0],[Security.AccessControl.AccessControlSections]::Access)
 $ecpOriginal=$ecpSecurity.GetSecurityDescriptorSddlForm([Security.AccessControl.AccessControlSections]::Access)
 if(!$ecpSecurity.AreAccessRulesCanonical){throw "Noncanonical DACL on $Dn; resolve separately before granting access."}
 $ecpKeys=@{};foreach($ecpRule in $ecpSecurity.GetAccessRules($true,$false,[Security.Principal.SecurityIdentifier])){$ecpKeys[(Get-RuleKey $ecpRule)]=$true}
 $ecpMissing=@($Rules|Where-Object{!$ecpKeys.ContainsKey((Get-RuleKey $_))})
 if(!$ecpMissing.Count){Write-Verbose "$Label ACL already present.";return}
 if($PSCmdlet.ShouldProcess($Dn,"Grant $Label ($($ecpMissing.Count) scoped ACEs)")){
  New-Item -ItemType Directory -Path $BackupDirectory -Force|Out-Null
  $ecpBackup=Join-Path $BackupDirectory ('acl-'+[DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfff')+'-'+[Guid]::NewGuid().ToString('N')+'.json')
  [IO.File]::WriteAllText($ecpBackup,(@{DistinguishedName=$Dn;Domain=$Domain;Server=$Server;Utc=[DateTime]::UtcNow.ToString('o');DaclSddl=$ecpOriginal;ServiceGroup=$GroupName}|ConvertTo-Json),(New-Object Text.UTF8Encoding($false)))
  foreach($ecpRule in $ecpMissing){[void]$ecpSecurity.AddAccessRule($ecpRule)}
  $ecpModification=New-Object System.DirectoryServices.Protocols.DirectoryAttributeModification
  $ecpModification.Name='nTSecurityDescriptor';$ecpModification.Operation=[System.DirectoryServices.Protocols.DirectoryAttributeOperation]::Replace
  [void]$ecpModification.Add($ecpSecurity.GetSecurityDescriptorBinaryForm())
  $ecpModify=New-Object System.DirectoryServices.Protocols.ModifyRequest($Dn,$ecpModification)
  [void]$ecpModify.Controls.Add((New-Object System.DirectoryServices.Protocols.SecurityDescriptorFlagControl([System.DirectoryServices.Protocols.SecurityMasks]::Dacl)))
  [void]$ecpLdap.SendRequest($ecpModify)
  Write-Output "Granted $Label on $Dn; original DACL: $ecpBackup"
 }
}
function Resolve-Member([string]$Identity){
 if($Identity -match '\\'){if(!$ecpNetbios -or $Identity.Split('\')[0] -ine $ecpNetbios){throw 'DOMAIN\account prefix must match the selected AD domain. Use an unqualified SAM name for this domain.'};$Identity=$Identity.Substring($Identity.LastIndexOf('\')+1)}
 if($Identity -match '^(?i)(CN|OU|DC)='){
  if(!$Identity.EndsWith(','+$ecpDomainDn,[StringComparison]::OrdinalIgnoreCase)){throw 'Member DN must be within the selected domain.'}
  $ecpFound=@(Read-Entry $Identity '(objectSid=*)' @('objectSid'))
 }else{
  $ecpFilter=if($Identity.Contains('@')){'(userPrincipalName='+(Escape-Filter $Identity)+')'}else{'(sAMAccountName='+(Escape-Filter $Identity)+')'}
  $ecpFound=@(Read-Entry $ecpDomainDn ('(&(objectSid=*)'+$ecpFilter+')') @('objectSid') Subtree)
 }
 if($ecpFound.Count -ne 1){throw "Member could not be resolved uniquely in the selected domain: $Identity"}
 return $ecpFound[0].DistinguishedName
}
function New-MembershipRequest([string]$GroupDn,[string]$MemberDn,[bool]$Remove){
 $ecpAttribute=New-Object System.DirectoryServices.Protocols.DirectoryAttributeModification
 $ecpAttribute.Name='member';$ecpAttribute.Operation=if($Remove){[System.DirectoryServices.Protocols.DirectoryAttributeOperation]::Delete}else{[System.DirectoryServices.Protocols.DirectoryAttributeOperation]::Add}
 [void]$ecpAttribute.Add($MemberDn)
 return New-Object System.DirectoryServices.Protocols.ModifyRequest($GroupDn,$ecpAttribute)
}
function Test-DirectMembership([string]$GroupDn,[string]$MemberDn){
 # A new/empty AD group has no member attribute. LDAP Compare can return NoSuchAttribute.
 # A base-scope equality search instead returns zero matches for an absent value/attribute.
 $ecpMemberFilter='(&(objectClass=group)(member='+(Escape-Filter $MemberDn)+'))'
 $ecpMatchingGroups=@(Read-Entry $GroupDn $ecpMemberFilter @('distinguishedName'))
 return $ecpMatchingGroups.Count -gt 0
}
function Test-MembershipChange([bool]$Present,[bool]$Remove){return $Present -eq $Remove}
function Update-Membership([string]$GroupDn,[string]$MemberDn,[bool]$Remove){
 $ecpPresent=Test-DirectMembership $GroupDn $MemberDn
 if(!(Test-MembershipChange $ecpPresent $Remove)){Write-Verbose 'Membership already matches the requested state.';return}
 $ecpAction=if($Remove){'Remove direct group member'}else{'Add direct group member'}
 if($PSCmdlet.ShouldProcess($GroupDn,($ecpAction+': '+$MemberDn))){[void]$ecpLdap.SendRequest((New-MembershipRequest $GroupDn $MemberDn $Remove));Write-Output ($ecpAction+': '+$MemberDn)}
}
if(!$Domain){$ecpComputerDomain=[DirectoryServices.ActiveDirectory.Domain]::GetComputerDomain();try{$Domain=$ecpComputerDomain.Name}finally{$ecpComputerDomain.Dispose()}}
if($Domain -notmatch '^[A-Za-z0-9][A-Za-z0-9.-]*\.[A-Za-z0-9.-]+$' -or $Domain.Contains('..')){throw 'Domain must be an AD DNS domain.'}
if(!$Server){$ecpDomainContext=New-Object DirectoryServices.ActiveDirectory.DirectoryContext('Domain',$Domain);$ecpDomainObject=[DirectoryServices.ActiveDirectory.Domain]::GetDomain($ecpDomainContext);try{$ecpDc=$ecpDomainObject.FindDomainController([DirectoryServices.ActiveDirectory.LocatorOptions]::WriteableRequired);try{$Server=$ecpDc.Name}finally{$ecpDc.Dispose()}}finally{$ecpDomainObject.Dispose()}}
if($Server -notmatch '^[a-zA-Z0-9.-]+$' -or $Server.Contains('..')){throw 'Server must be a DNS hostname.'}
$ecpLdap=New-Object System.DirectoryServices.Protocols.LdapConnection((New-Object System.DirectoryServices.Protocols.LdapDirectoryIdentifier($Server,$ecpPort)))
try{
 $ecpLdap.AuthType=[System.DirectoryServices.Protocols.AuthType]::Negotiate;$ecpLdap.Timeout=[TimeSpan]::FromSeconds($ecpTimeout)
 $ecpLdap.SessionOptions.ProtocolVersion=3;$ecpLdap.SessionOptions.ReferralChasing=[System.DirectoryServices.Protocols.ReferralChasingOptions]::None
 $ecpLdap.SessionOptions.SecureSocketLayer=$ecpTransport -eq 'LDAPS'
 if($ecpTransport -eq 'LDAP'){$ecpLdap.SessionOptions.Signing=$true;$ecpLdap.SessionOptions.Sealing=$true}elseif(!$ecpVerify){$ecpLdap.SessionOptions.VerifyServerCertificate={param($Connection,$Certificate)$true};Write-Warning 'LDAPS certificate verification is explicitly disabled.'}
 $ecpLdap.Bind()
 $ecpDse=@(Read-Entry '' '(objectClass=*)' @('defaultNamingContext','schemaNamingContext','configurationNamingContext'))[0]
 $ecpDomainDn=Read-Value $ecpDse 'defaultNamingContext';$ecpSchema=Read-Value $ecpDse 'schemaNamingContext';$ecpNetbios=''
 if($ecpDomainDn -ine ('DC='+$Domain.Replace('.',',DC='))){throw 'Selected DC does not serve the configured domain.'}
 if(@($ecpRequestedAdd+$ecpRequestedRemove|Where-Object{$_ -match '\\'}).Count){
  $ecpConfigDn=Read-Value $ecpDse 'configurationNamingContext'
  $ecpCross=@(Read-Entry ('CN=Partitions,'+$ecpConfigDn) ('(&(objectClass=crossRef)(nCName='+(Escape-Filter $ecpDomainDn)+'))') @('nETBIOSName') Subtree)
  if($ecpCross.Count -eq 1){$ecpNetbios=Read-Value $ecpCross[0] 'nETBIOSName'}
 }
 if(!$SearchBase){$SearchBase=$ecpDomainDn}
 if(!$MembersOnly){
  if($SearchBase -ine $ecpDomainDn -and !$SearchBase.EndsWith(','+$ecpDomainDn,[StringComparison]::OrdinalIgnoreCase)){throw 'SearchBase must be within the configured domain.'}
  $ecpScope=@(Read-Entry $SearchBase '(objectClass=*)' @('objectClass'))
  if($ecpScope.Count -ne 1 -or (@($ecpScope[0].Attributes['objectClass'].GetValues([string])) -notcontains 'organizationalUnit' -and $SearchBase -ine $ecpDomainDn -and @($ecpScope[0].Attributes['objectClass'].GetValues([string])) -notcontains 'container')){throw 'SearchBase must be the domain, an OU or a container.'}
 }
 if(!$GroupPath){$GroupPath='CN=Users,'+$ecpDomainDn}
 if($GroupPath -ine $ecpDomainDn -and !$GroupPath.EndsWith(','+$ecpDomainDn,[StringComparison]::OrdinalIgnoreCase)){throw 'GroupPath must be within the selected domain.'}
 $ecpAdds=@($ecpRequestedAdd|ForEach-Object{Resolve-Member $_}|Sort-Object -Unique)
 $ecpRemoves=@($ecpRequestedRemove|ForEach-Object{Resolve-Member $_}|Sort-Object -Unique)
 if(@($ecpAdds|Where-Object{$_ -in $ecpRemoves}).Count){throw 'Different member names resolved to the same account for both add and remove.'}
 $ecpGroup=@(Read-Entry $ecpDomainDn ('(&(objectClass=group)(|(sAMAccountName='+(Escape-Filter $GroupSamAccountName)+')(cn='+(Escape-Filter $GroupName)+')))') @('objectSid','groupType','sAMAccountName','cn') Subtree)
 if($ecpGroup.Count -gt 1){throw 'Conflicting group name/SAM objects exist.'}
 $ecpGroupDn='CN='+(Escape-Rdn $GroupName)+','+$GroupPath
 if($ecpGroup.Count){$ecpGroupEntry=$ecpGroup[0];if((Read-Value $ecpGroupEntry 'cn') -cne $GroupName -or (Read-Value $ecpGroupEntry 'sAMAccountName') -ine $GroupSamAccountName -or [int64](Read-Value $ecpGroupEntry 'groupType') -ne -2147483644){throw 'Existing group must match Name/SAM and be a domain-local security group.'};$ecpGroupDn=$ecpGroupEntry.DistinguishedName}
 elseif($ExistingGroupOnly){throw 'Service group does not exist; ExistingGroupOnly prevents its creation.'}
 if($ecpGroupDn -in $ecpAdds){throw 'The service group cannot be added as a member of itself.'}
 # Resolve all schema GUIDs before the first mutation. MembersOnly needs no Exchange schema.
 if(!$MembersOnly){$ecpUserGuid=Get-SchemaGuid 'user';$ecpSchemaGuids=@{};foreach($ecpAttribute in $ecpReadAttributes){$ecpSchemaGuids[$ecpAttribute]=Get-SchemaGuid $ecpAttribute}}
 $ecpPlan.Domain=$Domain;$ecpPlan.Server=$Server;$ecpPlan.SearchBase=$SearchBase
 if($WhatIfPreference){
  if(!$ecpGroup.Count){[void]$PSCmdlet.ShouldProcess($ecpGroupDn,'Create domain-local security group')}
  if(!$MembersOnly){[void]$PSCmdlet.ShouldProcess($ecpDomainDn,'Ensure domain-wide attribute read/list delegation');[void]$PSCmdlet.ShouldProcess($SearchBase,'Ensure scoped descendant-user attribute writes')}
  foreach($ecpDn in $ecpAdds){[void]$PSCmdlet.ShouldProcess($ecpGroupDn,('Ensure direct member: '+$ecpDn))}
  foreach($ecpDn in $ecpRemoves){[void]$PSCmdlet.ShouldProcess($ecpGroupDn,('Remove direct member if present: '+$ecpDn))}
  $ecpPlan;return
 }
 if(!$ecpGroup.Count){
  if(!$PSCmdlet.ShouldProcess($ecpGroupDn,'Create domain-local security group')){return}
  $ecpAdd=New-Object System.DirectoryServices.Protocols.AddRequest;$ecpAdd.DistinguishedName=$ecpGroupDn
  foreach($ecpPair in @(@('objectClass','group'),@('cn',$GroupName),@('sAMAccountName',$GroupSamAccountName),@('groupType','-2147483644'),@('description','Delegated ECP Lite recipient attribute management service identities.'))){[void]$ecpAdd.Attributes.Add((New-Object System.DirectoryServices.Protocols.DirectoryAttribute($ecpPair[0],$ecpPair[1])))}
  [void]$ecpLdap.SendRequest($ecpAdd);$ecpGroupEntry=@(Read-Entry $ecpGroupDn '(objectClass=group)' @('objectSid'))[0]
 }
 if(!$MembersOnly){
  $ecpSid=New-Object Security.Principal.SecurityIdentifier($ecpGroupEntry.Attributes['objectSid'][0],0)
  $ecpReadRules=@((New-AttributeRule $ecpSid ListChildren ([Guid]::Empty) All ([Guid]::Empty)))
  foreach($ecpAttribute in $ecpReadAttributes){$ecpReadRules+=New-AttributeRule $ecpSid ReadProperty $ecpSchemaGuids[$ecpAttribute] All ([Guid]::Empty)}
  Grant-Rules $ecpDomainDn $ecpReadRules 'domain-wide attribute reads for listing and uniqueness checks'
  $ecpWriteRules=@();foreach($ecpAttribute in $ecpWriteAttributes){$ecpWriteRules+=New-AttributeRule $ecpSid WriteProperty $ecpSchemaGuids[$ecpAttribute] Descendents $ecpUserGuid}
  Grant-Rules $SearchBase $ecpWriteRules 'recipient attribute writes on descendant users only'
 }
 foreach($ecpDn in $ecpAdds){Update-Membership $ecpGroupDn $ecpDn $false}
 foreach($ecpDn in $ecpRemoves){Update-Membership $ecpGroupDn $ecpDn $true}
 Write-Output "AD delegation/membership processing completed for '$GroupName'. Website/IIS/NTFS were not changed."
 Write-Output 'Allow AD replication and refresh authentication tickets/logon tokens of the affected service identity before testing. Existing deny ACEs, protected objects and blocked inheritance remain authoritative.'
 Write-Output 'Delegation is additive: reruns ensure missing ACEs; reducing attributes/changing scope does not revoke previous grants. Membership removals affect only explicitly selected direct members. DACL backups support reviewed manual recovery.'
}finally{$ecpLdap.Dispose()}