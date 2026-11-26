param([string]$BaseUrl = 'http://localhost:8098', [switch]$UseWindowsAuthentication, [int]$MinimumRecipients = 1, [int]$PageSize = 100)
$ErrorActionPreference = 'Stop'
$ecpSession = New-Object Microsoft.PowerShell.Commands.WebRequestSession
function Get-Recipients($Query) {
    $ecpArgs = @{ Uri=($BaseUrl.TrimEnd('/') + '/Api.ashx?' + $Query); WebSession=$ecpSession; UseBasicParsing=$true }
    if ($UseWindowsAuthentication) { $ecpArgs.UseDefaultCredentials=$true }
    (Invoke-WebRequest @ecpArgs).Content | ConvertFrom-Json
}
function Assert-List($Condition, $Message) { if (!$Condition) { throw ('FAIL: ' + $Message) }; Write-Output ('PASS: ' + $Message) }
$ecpFirst = Get-Recipients ('action=list&pageSize=' + $PageSize)
Assert-List ($ecpFirst.Total -ge $MinimumRecipients) 'Expected directory size is available'
$ecpSeen = New-Object 'System.Collections.Generic.HashSet[string]'
for ($ecpPage=1; $ecpPage -le $ecpFirst.TotalPages; $ecpPage++) {
    $ecpData = Get-Recipients ('action=list&pageSize=' + $PageSize + '&page=' + $ecpPage)
    if ($ecpData.Page -ne $ecpPage -or $ecpData.Recipients.Count -gt $PageSize) { throw 'Incorrect page boundary.' }
    foreach ($ecpRow in $ecpData.Recipients) {
        if (!$ecpRow.IsMailbox -or $ecpRow.SystemObject -or $ecpRow.MailboxType -notin @('Regular','Shared')) { throw 'Non-recipient or system object leaked into the list.' }
        if (!$ecpSeen.Add([string]$ecpRow.Id)) { throw 'Duplicate object between pages.' }
    }
}
Assert-List ($ecpSeen.Count -eq $ecpFirst.Total) ('Every recipient is reachable exactly once across ' + $ecpFirst.TotalPages + ' pages')
foreach ($ecpType in @('users','shared')) {
    $ecpData = Get-Recipients ('action=list&type=' + $ecpType)
    $ecpExpected = if ($ecpType -eq 'users') { 'Regular' } else { 'Shared' }
    Assert-List (@($ecpData.Recipients | Where-Object { $_.MailboxType -ne $ecpExpected }).Count -eq 0) ($ecpType + ' view has only its requested type')
}
$ecpRejected = $false
try { Get-Recipients 'action=candidates&q=ab' | Out-Null } catch { $ecpRejected = [int]$_.Exception.Response.StatusCode -eq 400 }
Assert-List $ecpRejected 'Server refuses candidate searches below three characters'
$ecpInjected = Get-Recipients ('action=list&q=' + [uri]::EscapeDataString('*)(objectClass=*)'))
Assert-List ($ecpInjected.Total -eq 0) 'LDAP search metacharacters are treated literally'
if ($ecpFirst.Mode -eq 'Demo') {
    $ecpCandidates = Get-Recipients 'action=candidates&q=Charlotte'
    Assert-List ($ecpCandidates.Total -eq 1 -and $ecpCandidates.Recipients[0].CanEnable) 'Existing eligible AD user is found outside the recipient list'
    if ($ecpFirst.Total -ge 1205) {
        $ecpLate = Get-Recipients 'action=list&q=test.recipient01204'
        Assert-List ($ecpLate.Total -eq 1) 'Search finds recipients beyond the first 1000 objects'
    }
}
Write-Output 'Recipient list checks passed. These checks do not modify directory data.'
