param([string]$BaseUrl = 'http://localhost:8098', [switch]$UseWindowsAuthentication)
$ErrorActionPreference = 'Stop'
function Request-Asset($Name, $Method = 'GET') {
    $ecpArgs = @{ Uri=($BaseUrl.TrimEnd('/') + '/assets/' + $Name); UseBasicParsing=$true; Method=$Method }
    if ($UseWindowsAuthentication) { $ecpArgs.UseDefaultCredentials=$true }
    Invoke-WebRequest @ecpArgs
}
foreach ($ecpAsset in @(@{Name='app.css';Type='text/css'},@{Name='app.js';Type='application/javascript'})) {
    $ecpResponse = Request-Asset $ecpAsset.Name
    if ($ecpResponse.StatusCode -ne 200 -or !([string]$ecpResponse.Headers['Content-Type']).StartsWith($ecpAsset.Type)) { throw ('Invalid response for ' + $ecpAsset.Name) }
    if ([string]$ecpResponse.Headers['Cache-Control'] -notmatch 'must-revalidate') { throw ('Managed asset handler was not selected for ' + $ecpAsset.Name) }
    $ecpBytes = [IO.File]::ReadAllBytes((Join-Path (Split-Path $PSScriptRoot) ('assets\' + $ecpAsset.Name)))
    if ($ecpResponse.RawContentStream.Length -ne $ecpBytes.Length) { throw ('Incomplete response for ' + $ecpAsset.Name) }
    $ecpResponseBytes = $ecpResponse.RawContentStream.ToArray()
    if ([Convert]::ToBase64String($ecpResponseBytes) -ne [Convert]::ToBase64String($ecpBytes)) { throw ('Unexpected response body for ' + $ecpAsset.Name) }
    Write-Output ('PASS: ' + $ecpAsset.Name + ' returns 200, correct MIME and exact file content')
    $ecpHead = Request-Asset $ecpAsset.Name 'HEAD'
    if ($ecpHead.StatusCode -ne 200 -or [int]$ecpHead.Headers['Content-Length'] -ne $ecpBytes.Length) { throw ('Invalid HEAD response for ' + $ecpAsset.Name) }
    Write-Output ('PASS: ' + $ecpAsset.Name + ' HEAD returns the correct content length')
}
$ecpRejected = $false
try { Request-Asset 'not-an-asset.txt' | Out-Null } catch { $ecpRejected = [int]$_.Exception.Response.StatusCode -eq 404 }
if (!$ecpRejected) { throw 'Unknown asset paths must be rejected.' }
Write-Output 'PASS: Unknown asset paths are not served'
