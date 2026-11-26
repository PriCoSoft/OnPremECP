param([ValidateRange(1024,65535)][int]$Port = 8098)
$ErrorActionPreference = 'Stop'
$ecpRoot = $PSScriptRoot
[xml]$ecpWeb = Get-Content -LiteralPath (Join-Path $ecpRoot 'web.config')
$ecpMode = ($ecpWeb.configuration.appSettings.add | Where-Object { $_.key -eq 'Mode' }).value
if ($ecpWeb.configuration.appSettings.file) {
    $ecpOverridesPath = Join-Path $ecpRoot ([string]$ecpWeb.configuration.appSettings.file)
    if (Test-Path -LiteralPath $ecpOverridesPath) {
        [xml]$ecpOverrides = Get-Content -LiteralPath $ecpOverridesPath
        $ecpOverrideMode = $ecpOverrides.appSettings.add | Where-Object { $_.key -eq 'Mode' }
        if ($ecpOverrideMode) { $ecpMode = $ecpOverrideMode.value }
    }
}
if ($ecpMode -ne 'Demo') { throw 'This launcher only runs Demo mode. An external local settings file may override web.config.' }
$ecpIis = Join-Path $env:ProgramFiles 'IIS Express\iisexpress.exe'
if (!(Test-Path -LiteralPath $ecpIis)) { throw 'IIS Express is not installed in Program Files.' }
$ecpRuntime = Join-Path ([IO.Path]::GetTempPath()) ('EcpLite-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $ecpRuntime | Out-Null
[xml]$ecpHost = Get-Content -LiteralPath (Join-Path (Split-Path $ecpIis) 'config\templates\PersonalWebServer\applicationhost.config')
$ecpSite = $ecpHost.configuration.'system.applicationHost'.sites.site
$ecpSite.name = 'EcpLite'
$ecpSite.application.virtualDirectory.physicalPath = $ecpRoot
$ecpSite.bindings.binding.bindingInformation = '*:' + $Port + ':localhost'
$ecpConfigPath = Join-Path $ecpRuntime 'applicationhost.config'
$ecpHost.Save($ecpConfigPath)
Write-Host ('Demo: http://localhost:' + $Port + '/')
Write-Host ('Temporary IIS configuration: ' + $ecpConfigPath)
Write-Host 'Press Q in this terminal to stop IIS Express. No AD connection is made.'
& $ecpIis ('/config:' + $ecpConfigPath) /site:EcpLite /systray:false
