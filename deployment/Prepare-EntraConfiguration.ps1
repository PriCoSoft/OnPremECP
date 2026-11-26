param(
 [Parameter(Mandatory=$true)][Guid]$TenantId,
 [Parameter(Mandatory=$true)][Guid]$ClientId,
 [Parameter(Mandatory=$true)][Uri]$RedirectUri,
 [Parameter(Mandatory=$true)][string]$OutputDirectory
)
$ErrorActionPreference='Stop'
if($TenantId -eq [Guid]::Empty -or $ClientId -eq [Guid]::Empty){throw 'TenantId and ClientId must be non-empty GUIDs.'}
if($RedirectUri.Scheme -ne 'https' -or !$RedirectUri.AbsolutePath.EndsWith('/auth-redirect.html') -or $RedirectUri.Query -or $RedirectUri.Fragment -or $RedirectUri.UserInfo){throw 'Specify the exact HTTPS auth-redirect.html URI to register in Entra.'}
$ecpRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot)).TrimEnd('\')+'\'
$ecpOutput=[IO.Path]::GetFullPath($OutputDirectory).TrimEnd('\')+'\'
if($ecpOutput.StartsWith($ecpRoot,[StringComparison]::OrdinalIgnoreCase)){throw 'Output must stay outside the website/source.'}
if(Test-Path -LiteralPath $ecpOutput){if(@(Get-ChildItem -LiteralPath $ecpOutput).Count){throw 'Choose an empty output directory.'}}
New-Item -ItemType Directory -Path $ecpOutput -Force|Out-Null
$ecpScopeId=[Guid]::NewGuid().ToString()
$ecpApplication=@{signInAudience='AzureADMyOrg';identifierUris=@('api://'+$ClientId);spa=@{redirectUris=@($RedirectUri.AbsoluteUri)};api=@{requestedAccessTokenVersion=2;oauth2PermissionScopes=@(@{id=$ecpScopeId;value='access_as_user';type='Admin';isEnabled=$true;adminConsentDisplayName='Use ECP Lite';adminConsentDescription='Use ECP Lite on behalf of the assigned signed-in user.'})};requiredResourceAccess=@(@{resourceAppId=$ClientId.ToString();resourceAccess=@(@{id=$ecpScopeId;type='Scope'})})}
foreach($ecpDocument in @(@{Name='application.patch.json';Body=$ecpApplication},@{Name='enterprise-application.patch.json';Body=@{appRoleAssignmentRequired=$true}},@{Name='generated-ids.json';Body=@{tenantId=$TenantId.ToString();clientId=$ClientId.ToString();scopeId=$ecpScopeId}})){
 [IO.File]::WriteAllText((Join-Path $ecpOutput $ecpDocument.Name),($ecpDocument.Body|ConvertTo-Json -Depth 12),(New-Object Text.UTF8Encoding($false)))
}
$ecpXml=New-Object xml;$ecpXml.LoadXml('<appSettings/>')
foreach($ecpPair in @(@('Mode','ActiveDirectory'),@('AuthenticationMode','Entra'),@('EntraTenantId',$TenantId.ToString()),@('EntraClientId',$ClientId.ToString()),@('EnableWrites','false'))){$ecpNode=$ecpXml.CreateElement('add');$ecpNode.SetAttribute('key',$ecpPair[0]);$ecpNode.SetAttribute('value',$ecpPair[1]);[void]$ecpXml.DocumentElement.AppendChild($ecpNode)}
$ecpXml.Save((Join-Path $ecpOutput 'entra.settings.config'))
Write-Output "Prepared review-only single-registration payloads in $ecpOutput"
Write-Output 'No cloud changes were made. Enable assignment required, assign users/groups with Default Access and grant administrator consent for the delegated scope. No named roles or second registration are required.'
