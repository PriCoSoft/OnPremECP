$ErrorActionPreference = 'Stop'
if ($PSVersionTable.PSEdition -eq 'Core') {
    & (Join-Path $env:WINDIR 'System32\WindowsPowerShell\v1.0\powershell.exe') -NoProfile -File $PSCommandPath
    if ($LASTEXITCODE -ne 0) { throw 'Connection tests failed.' }
    return
}
$ecpCompiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$ecpOutput = Join-Path ([IO.Path]::GetTempPath()) ('EcpLiteTests-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $ecpOutput | Out-Null
$ecpExecutable = Join-Path $ecpOutput 'DirectoryConnectionTests.dll'
$ecpSource = Join-Path (Split-Path $PSScriptRoot) 'App_Code'
$ecpSources = @(Get-ChildItem -LiteralPath $ecpSource -Filter '*.cs' -File | ForEach-Object { $_.FullName })
$ecpTests=@(Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*Tests.cs' -File | ForEach-Object {$_.FullName})
& $ecpCompiler /nologo /target:library ('/out:' + $ecpExecutable) /r:System.Web.dll /r:System.Web.Extensions.dll /r:System.DirectoryServices.dll /r:System.DirectoryServices.Protocols.dll /r:System.Configuration.dll @ecpSources @ecpTests
if ($LASTEXITCODE -ne 0) { throw 'Connection test compilation failed.' }
$ecpTestAssembly = [Reflection.Assembly]::LoadFrom($ecpExecutable)
[void]$ecpTestAssembly.GetType('DirectoryConnectionTests').GetMethod('Run').Invoke($null, @())
[void]$ecpTestAssembly.GetType('RecipientQueryTests').GetMethod('Run').Invoke($null, @())
[void]$ecpTestAssembly.GetType('ProfileConfigurationTests').GetMethod('Run').Invoke($null, @())
[void]$ecpTestAssembly.GetType('RecipientSortTests').GetMethod('Run').Invoke($null, @())
[void]$ecpTestAssembly.GetType('EntraTokenTests').GetMethod('Run').Invoke($null, @())

[void]$ecpTestAssembly.GetType('DirectoryMutationTests').GetMethod('Run').Invoke($null, @())
