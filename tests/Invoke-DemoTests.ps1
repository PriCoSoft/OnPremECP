param([string]$BaseUrl = 'http://localhost:8098', [switch]$UseWindowsAuthentication)
$ErrorActionPreference = 'Stop'
if (([uri]$BaseUrl).Host -notin @('localhost','127.0.0.1','[::1]')) { throw 'Tests must target localhost.' }
$ecpSession = New-Object Microsoft.PowerShell.Commands.WebRequestSession
function Call-Ecp($Action, $Body, $Token = $script:ecpToken) {
    $ecpArgs = @{ Uri = ($BaseUrl.TrimEnd('/') + '/Api.ashx?action=' + $Action); WebSession = $ecpSession; UseBasicParsing = $true }
    if ($UseWindowsAuthentication) { $ecpArgs.UseDefaultCredentials = $true }
    if ($null -ne $Body) { $ecpArgs.Method = 'POST'; $ecpArgs.ContentType = 'application/json'; $ecpArgs.Headers = @{ 'X-CSRF-Token' = $Token }; $ecpArgs.Body = ($Body | ConvertTo-Json -Depth 8 -Compress) }
    (Invoke-WebRequest @ecpArgs).Content | ConvertFrom-Json
}
function Assert-Ecp($Condition, $Message) { if (!$Condition) { throw ('FAIL: ' + $Message) }; Write-Output ('PASS: ' + $Message) }
function Edit-Ecp($User) {
    @{ Id=$User.Id; Version=$User.Version; Upn=$User.Upn; Alias=$User.Alias; Primary=$User.Primary; Target=$User.Target; Hidden=$User.Hidden; Authenticated=$User.Authenticated; MailboxType=$User.MailboxType; Provision=$false; Proxies=@($User.Proxies | Where-Object { !$_.StartsWith('SMTP:') }); Custom=@($User.Custom | ForEach-Object { if ($null -eq $_) { '' } else { $_ } }) }
}
function Reject-Ecp($Body, $Status, $Label, $Token = $script:ecpToken) {
    try { Call-Ecp 'save' $Body $Token | Out-Null } catch { Assert-Ecp ([int]$_.Exception.Response.StatusCode -eq $Status) $Label; return }
    throw ('FAIL: request was accepted: ' + $Label)
}
$ecpInitial = Call-Ecp 'list' $null
if ($ecpInitial.Mode -ne 'Demo') { throw 'Refusing to test a live AD instance.' }
$script:ecpToken = $ecpInitial.Token
Assert-Ecp ($ecpInitial.Total -ge 10 -and $ecpInitial.Recipients.Count -le $ecpInitial.PageSize -and @($ecpInitial.Recipients | Where-Object { !$_.IsMailbox -or $_.SystemObject }).Count -eq 0) 'Paged demo contains only user/shared mailboxes'
$ecpUser = $ecpInitial.Recipients | Where-Object { $_.MailboxType -eq 'Regular' } | Select-Object -First 1
$ecpEdit = Edit-Ecp $ecpUser
$ecpPreview = Call-Ecp 'preview' $ecpEdit
Assert-Ecp ($ecpPreview.Changes.Count -eq 0) 'Unchanged recipient has no attribute changes'
$ecpEdit.MailboxType = 'Shared'
$ecpPreview = Call-Ecp 'preview' $ecpEdit
Assert-Ecp ($ecpPreview.Changes.Count -eq 2 -and $ecpPreview.CloudCommand -match '-Type Shared') 'Shared conversion preview and cloud follow-up'
$ecpSaved = Call-Ecp 'save' $ecpEdit
Assert-Ecp ($ecpSaved.Recipient.TypeDetails -eq '34359738368' -and $ecpSaved.Recipient.RemoteType -eq '100') 'Migrated user converts to shared with migration flag retained'
Reject-Ecp $ecpEdit 409 'Stale version is rejected'
$ecpReturn = Edit-Ecp $ecpSaved.Recipient; $ecpReturn.MailboxType = 'Regular'
$ecpSaved = Call-Ecp 'save' $ecpReturn
Assert-Ecp ($ecpSaved.Recipient.TypeDetails -eq '2147483648' -and $ecpSaved.Recipient.RemoteType -eq '4') 'Shared converts back to user with migration flag retained'
foreach ($ecpArchiveFlags in @('6','20')) {
    $ecpArchiveUser = $ecpInitial.Recipients | Where-Object { $_.RemoteType -eq $ecpArchiveFlags } | Select-Object -First 1
    $ecpArchiveEdit = Edit-Ecp $ecpArchiveUser; $ecpArchiveEdit.MailboxType = 'Shared'
    $ecpArchiveSaved = Call-Ecp 'save' $ecpArchiveEdit
    Assert-Ecp ([long]$ecpArchiveSaved.Recipient.RemoteType -eq ([long]$ecpArchiveFlags -bor 96)) ('Shared conversion preserves archive state ' + $ecpArchiveFlags)
    $ecpArchiveEdit = Edit-Ecp $ecpArchiveSaved.Recipient; $ecpArchiveEdit.MailboxType = 'Regular'
    $ecpArchiveSaved = Call-Ecp 'save' $ecpArchiveEdit
    Assert-Ecp ($ecpArchiveSaved.Recipient.RemoteType -eq $ecpArchiveFlags) ('User conversion restores archive state ' + $ecpArchiveFlags)
}
$ecpEdit = Edit-Ecp $ecpSaved.Recipient; $ecpEdit.Hidden = $true; $ecpEdit.Authenticated = $true; $ecpEdit.Custom[14] = 'Demo smoke test'; $ecpEdit.Proxies += 'smtp:smoke.test@contoso.com'; $ecpEdit.Upn = 'renamed.smoke.test@contoso.com'
$ecpSaved = Call-Ecp 'save' $ecpEdit
Assert-Ecp ($ecpSaved.Recipient.Hidden -and $ecpSaved.Recipient.Authenticated -and $ecpSaved.Recipient.Custom[14] -eq 'Demo smoke test' -and $ecpSaved.Recipient.Proxies -contains 'smtp:smoke.test@contoso.com' -and $ecpSaved.Recipient.Upn -eq 'renamed.smoke.test@contoso.com') 'UPN, visibility, sender restriction, proxy and custom attribute persist'
$ecpEdit = Edit-Ecp $ecpSaved.Recipient
Reject-Ecp $ecpEdit 403 'Missing or incorrect CSRF token is rejected' 'invalid-token'
$ecpEdit.Upn = 'invalid-upn'; Reject-Ecp $ecpEdit 400 'Invalid UPN is rejected'
$ecpEdit = Edit-Ecp $ecpSaved.Recipient; $ecpEdit.Upn = 'amelia.brooks@contoso.com'; Reject-Ecp $ecpEdit 400 'Duplicate UPN is rejected'
$ecpEdit = Edit-Ecp $ecpSaved.Recipient
$ecpEdit.Primary = 'invalid'; Reject-Ecp $ecpEdit 400 'Invalid primary email is rejected'
$ecpEdit = Edit-Ecp $ecpSaved.Recipient; $ecpEdit.Primary = 'amelia.brooks@contoso.com'; Reject-Ecp $ecpEdit 400 'Duplicate recipient address is rejected'
$ecpEdit = Edit-Ecp $ecpSaved.Recipient; $ecpEdit.Proxies += 'X500:/o=Unverified'; Reject-Ecp $ecpEdit 400 'New non-SMTP proxy address is rejected'
$ecpPlain = (Call-Ecp 'candidates&q=Charlotte' $null).Recipients | Select-Object -First 1
$ecpEdit = Edit-Ecp $ecpPlain; $ecpEdit.Provision = $true; $ecpEdit.MailboxType = 'Shared'; $ecpEdit.Target = $ecpPlain.Alias + '@wrong.example'; Reject-Ecp $ecpEdit 400 'Wrong tenant routing domain is rejected'
$ecpEdit.Target = $ecpPlain.Alias + '@contoso.mail.onmicrosoft.com'; $ecpSaved = Call-Ecp 'save' $ecpEdit
Assert-Ecp ($ecpSaved.Recipient.RemoteType -eq '97' -and $ecpSaved.Recipient.TypeDetails -eq '34359738368' -and $ecpSaved.Recipient.Proxies -contains ('smtp:' + $ecpEdit.Target)) 'Plain AD user enables as remote shared mailbox with routing proxy'
$ecpPlain = (Call-Ecp 'candidates&q=James' $null).Recipients | Select-Object -First 1
$ecpEdit = Edit-Ecp $ecpPlain; $ecpEdit.Provision = $true; $ecpEdit.MailboxType = 'Regular'; $ecpEdit.Target = $ecpPlain.Alias + '@contoso.mail.onmicrosoft.com'
$ecpSaved = Call-Ecp 'save' $ecpEdit
Assert-Ecp ($ecpSaved.Recipient.RemoteType -eq '1' -and $ecpSaved.Recipient.TypeDetails -eq '2147483648') 'Plain AD user enables as remote user mailbox'
$ecpOtherArgs = @{ Uri=($BaseUrl.TrimEnd('/') + '/Api.ashx?action=list'); UseBasicParsing=$true }
if ($UseWindowsAuthentication) { $ecpOtherArgs.UseDefaultCredentials=$true }
$ecpOtherSession = (Invoke-WebRequest @ecpOtherArgs).Content | ConvertFrom-Json
Assert-Ecp ($ecpOtherSession.Total -eq $ecpInitial.Total) 'Demo changes are isolated between sessions'
Write-Output 'All demo smoke tests passed. No Active Directory connection was used.'
