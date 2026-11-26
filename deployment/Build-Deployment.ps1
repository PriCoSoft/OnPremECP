#Requires -Version 5.1
[CmdletBinding()]
param([string]$OutputDirectory)
$ErrorActionPreference='Stop'
$ecpSource=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot)).TrimEnd('\')
if(!$OutputDirectory){$OutputDirectory=Join-Path (Split-Path $ecpSource) 'Deploy\0.6.6'}
$ecpOutput=[IO.Path]::GetFullPath($OutputDirectory).TrimEnd('\')
if(($ecpOutput+'\').StartsWith($ecpSource+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'Deployment output must be outside Code.'}
$ecpSite=Join-Path $ecpOutput 'EcpLite'
$ecpArchive=Join-Path $ecpOutput 'EcpLite-0.6.6.zip'
$ecpUpdateArchive=Join-Path $ecpOutput 'EcpLite-0.6.6-update.zip'
if((Test-Path -LiteralPath $ecpSite) -or (Test-Path -LiteralPath $ecpArchive) -or (Test-Path -LiteralPath $ecpUpdateArchive)){throw 'Output already exists. Choose a new output directory; existing packages are never overwritten.'}
# Explicit allowlist: never enumerate/copy VCS metadata, local settings, memory or tests.
$ecpFiles=@(
 'Default.aspx','Api.ashx','web.config','app.webmanifest','service-worker.js','auth-redirect.html','offline.html','Grant-ADPermissions.ps1',
 'App_Code/DirectoryConnection.cs','App_Code/DirectoryMutation.cs','App_Code/EcpApi.cs','App_Code/EcpAssetHandler.cs','App_Code/EntraApi.cs','App_Code/EntraAuthentication.cs','App_Code/RecipientProfile.cs','App_Code/RecipientQueries.cs','App_Code/RecipientSort.cs',
 'assets/app.css','assets/app.js','assets/auth.js','assets/icon.svg','assets/redirect-bridge.js','assets/vendor/msal-browser.min.js','assets/vendor/msal-redirect-bridge.min.js',
 'docs/DEPLOYMENT.md','docs/ENTRA-SETUP.md','docs/MSAL-LICENSE.txt'
)
foreach($ecpFile in $ecpFiles){if(!(Test-Path -LiteralPath (Join-Path $ecpSource $ecpFile) -PathType Leaf)){throw "Missing required file: $ecpFile"}}
foreach($ecpFile in $ecpFiles){$ecpDestination=Join-Path $ecpSite $ecpFile;New-Item -ItemType Directory -Path (Split-Path $ecpDestination) -Force|Out-Null;Copy-Item -LiteralPath (Join-Path $ecpSource $ecpFile) -Destination $ecpDestination}
$ecpConfigPath=Join-Path $ecpSite 'web.config'
[xml]$ecpConfig=Get-Content -LiteralPath $ecpConfigPath -Raw
$ecpConfig.configuration.appSettings.RemoveAttribute('file')
foreach($ecpPair in @(@('Mode','ActiveDirectory'),@('AuthenticationMode','Entra'),@('Domain',''),@('EnableWrites','false'),@('AllowLocalHttpReadOnly','false'))){$ecpConfig.configuration.appSettings.SelectSingleNode("add[@key='$($ecpPair[0])']").SetAttribute('value',$ecpPair[1])}
$ecpConfig.configuration.'system.web'.httpCookies.SetAttribute('requireSSL','true')
$ecpConfig.Save($ecpConfigPath)
New-Item -ItemType Directory -Path (Join-Path $ecpSite 'App_Data\Logs') -Force|Out-Null
$ecpReadme=@'
ECP Lite 0.6.6 - deployment files

This folder is the IIS application root. Copy its contents to your dedicated IIS site.
App_Code source files are REQUIRED: classic ASP.NET compiles them on the server.
No tests, developer launcher, local overrides, .ai memory or VCS metadata are included.

1. Configure a dedicated IIS CLR v4.0 Integrated pool and trusted HTTPS site on an AD-domain-joined server.
2. Enable IIS Anonymous Authentication and disable IIS Windows Authentication for Entra mode.
3. Configure web.config: Entra tenant/application IDs, routing domain, optional AD Domain/LdapServer/SearchBase.
4. Configure the single Entra enterprise application with assignment required, Default Access assignments and scope consent (docs/ENTRA-SETUP.md).
5. On any Windows administration server, use an identity with AD delegation installation rights:
   .\Grant-ADPermissions.ps1 -Domain ad.example.com -ComputerName WEB01 -WhatIf
   .\Grant-ADPermissions.ps1 -Domain ad.example.com -ComputerName WEB01
   Replace the example domain/host. The script changes only AD, not website files/IIS/NTFS.
6. Refresh the machine/service authentication token after replication, verify scope/audit/effective rights in a test OU, then set EnableWrites=true.

Default package settings: ActiveDirectory + Entra, HTTPS-only cookies, writes disabled,
no local HTTP exception, no developer override. The redirect URI is inferred from the requested HTTPS application address; register that URI in Entra. Incomplete Entra configuration blocks API access.
There is NO automatic Entra-to-Windows/Demo fallback. The static sign-in shell may be public;
recipient data and operations always require backend authentication/authorization.

Audit logs default to ~/App_Data/Logs (protected by IIS). Grant the pool folder write access separately on the web server; the AD-only script does not change folders or NTFS.

Complete setup and parameter reference: docs/DEPLOYMENT.md.
Real Entra login and effective AD write permissions require target-environment validation.
'@
[IO.File]::WriteAllText((Join-Path $ecpSite 'START-HERE.txt'),$ecpReadme,(New-Object Text.UTF8Encoding($false)))
Add-Type -AssemblyName System.IO.Compression,System.IO.Compression.FileSystem
$ecpZip=[IO.Compression.ZipFile]::Open($ecpArchive,[IO.Compression.ZipArchiveMode]::Create)
try{[void]$ecpZip.CreateEntry('App_Data/Logs/');foreach($ecpFile in @($ecpFiles)+@('START-HERE.txt')){[void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($ecpZip,(Join-Path $ecpSite $ecpFile),$ecpFile,[IO.Compression.CompressionLevel]::Optimal)}}finally{$ecpZip.Dispose()}
$ecpHash=(Get-FileHash -LiteralPath $ecpArchive -Algorithm SHA256).Hash
[IO.File]::WriteAllText(($ecpArchive+'.sha256'),($ecpHash+'  '+[IO.Path]::GetFileName($ecpArchive)+[Environment]::NewLine),(New-Object Text.UTF8Encoding($false)))
Write-Output "Deployment folder: $ecpSite"
Write-Output "Deployment ZIP: $ecpArchive"
Write-Output ('Files: '+($ecpFiles.Count+1)+'; SHA256: '+$ecpHash)

# In-place frontend fix: never ship configuration or logs in the update archive.
$ecpUpdateFiles=@('Grant-ADPermissions.ps1','docs/DEPLOYMENT.md','Default.aspx','assets/auth.js','assets/app.js','service-worker.js','docs/ENTRA-SETUP.md')
$ecpZip=[IO.Compression.ZipFile]::Open($ecpUpdateArchive,[IO.Compression.ZipArchiveMode]::Create)
try{foreach($ecpFile in $ecpUpdateFiles){[void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($ecpZip,(Join-Path $ecpSite $ecpFile),$ecpFile,[IO.Compression.CompressionLevel]::Optimal)}}finally{$ecpZip.Dispose()}
$ecpUpdateHash=(Get-FileHash -LiteralPath $ecpUpdateArchive -Algorithm SHA256).Hash
[IO.File]::WriteAllText(($ecpUpdateArchive+'.sha256'),($ecpUpdateHash+'  '+[IO.Path]::GetFileName($ecpUpdateArchive)+[Environment]::NewLine),(New-Object Text.UTF8Encoding($false)))
Write-Output "Existing-site update ZIP (preserves config/logs): $ecpUpdateArchive"