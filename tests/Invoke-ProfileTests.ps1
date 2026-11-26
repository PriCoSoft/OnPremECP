param([string]$BaseUrl = 'http://localhost:8099', [switch]$UseWindowsAuthentication, [switch]$ExpectHiddenCompany)
$ErrorActionPreference = 'Stop'
if (([uri]$BaseUrl).Host -ne 'localhost') { throw 'Profile write tests require a localhost demo.' }
$ecpSession = New-Object Microsoft.PowerShell.Commands.WebRequestSession
function Profile-Request($Action, $Body) {
    $ecpArgs = @{ Uri=($BaseUrl.TrimEnd('/') + '/Api.ashx?action=' + $Action); WebSession=$ecpSession; UseBasicParsing=$true }
    if ($UseWindowsAuthentication) { $ecpArgs.UseDefaultCredentials=$true }
    if ($null -ne $Body) { $ecpArgs.Method='POST'; $ecpArgs.ContentType='application/json'; $ecpArgs.Headers=@{ 'X-CSRF-Token'=$script:ecpToken }; $ecpArgs.Body=($Body | ConvertTo-Json -Depth 8 -Compress) }
    (Invoke-WebRequest @ecpArgs).Content | ConvertFrom-Json
}
function Profile-Assert($Condition, $Text) { if (!$Condition) { throw ('FAIL: '+$Text) }; Write-Output ('PASS: '+$Text) }
function Profile-Edit($User) {
    @{ Id=$User.Id;Version=$User.Version;Upn=$User.Upn;Alias=$User.Alias;Primary=$User.Primary;Target=$User.Target;Hidden=$User.Hidden;Authenticated=$User.Authenticated;MailboxType=$User.MailboxType;Provision=$false;Proxies=@($User.Proxies | Where-Object {!$_.StartsWith('SMTP:')});Custom=@($User.Custom | ForEach-Object {if($null -eq $_){''}else{$_}});Profile=@{} }
}
function Profile-Reject($Edit, $Text) {
    $ecpRejected=$false
    try { Profile-Request 'save' $Edit | Out-Null } catch { $ecpRejected=[int]$_.Exception.Response.StatusCode -eq 400 }
    Profile-Assert $ecpRejected $Text
}
$ecpInitial=Profile-Request 'list' $null
if ($ecpInitial.Mode -ne 'Demo') { throw 'Refusing profile write tests against Active Directory.' }
$script:ecpToken=$ecpInitial.Token
$ecpUser=(Profile-Request ('get&id='+$ecpInitial.Recipients[0].Id) $null).Recipient
if ($ExpectHiddenCompany) {
    Profile-Assert (@($ecpInitial.ProfileFields | Where-Object {$_.Attribute -eq 'company'}).Count -eq 0) 'Hidden company field is absent from editor metadata'
    Profile-Assert ($null -eq $ecpUser.Profile.PSObject.Properties['company']) 'Hidden company value is not returned in profile data'
    $ecpEdit=Profile-Edit $ecpUser;$ecpEdit.Profile=@{company='Blocked update'}
    Profile-Reject $ecpEdit 'Server rejects attempts to modify a hidden profile field'
    return
}
$ecpEdit=Profile-Edit $ecpUser
$ecpEdit.Profile=@{displayName='Profile Test Recipient';company='Example Labs';title='Engineer';department='Research';physicalDeliveryOfficeName='HQ';telephoneNumber='+49 30 12345';streetAddress="First line`r`nSecond line"}
$ecpPreview=Profile-Request 'preview' $ecpEdit
Profile-Assert (@($ecpPreview.Changes | Where-Object {$_.Attribute -eq 'displayName'}).Count -eq 1) 'Display name changes appear in the before/after review'
$ecpSaved=Profile-Request 'save' $ecpEdit
Profile-Assert ($ecpSaved.Recipient.Name -eq 'Profile Test Recipient' -and $ecpSaved.Recipient.Profile.company -eq 'Example Labs' -and $ecpSaved.Recipient.Profile.title -eq 'Engineer' -and $ecpSaved.Recipient.Profile.streetAddress -eq "First line`nSecond line") 'Profile fields persist and multiline address is normalized'
$ecpSearch=Profile-Request 'list&q=Profile%20Test%20Recipient' $null
Profile-Assert ($ecpSearch.Total -eq 1) 'Renamed mailbox is searchable under its new display name'
$ecpSearch=Profile-Request 'list&q=Example%20Labs' $null
Profile-Assert ($ecpSearch.Total -eq 1) 'Server search includes visible organization profile attributes'
$ecpEdit=Profile-Edit $ecpSaved.Recipient;$ecpEdit.Profile=@{company=''}
$ecpSaved=Profile-Request 'save' $ecpEdit
Profile-Assert ($ecpSaved.Recipient.Profile.company -eq '' -and $ecpSaved.Recipient.Profile.title -eq 'Engineer') 'Explicit clearing preserves profile fields omitted from a partial update'
$ecpEdit=Profile-Edit $ecpSaved.Recipient
foreach ($ecpProperty in $ecpSaved.Recipient.Profile.PSObject.Properties) { $ecpEdit.Profile[$ecpProperty.Name]=$ecpProperty.Value }
$ecpPreview=Profile-Request 'preview' $ecpEdit
Profile-Assert ($ecpPreview.Changes.Count -eq 0) 'Resubmitting an unchanged complete profile does not create changes'
$ecpEdit=Profile-Edit $ecpSaved.Recipient;$ecpEdit.Profile=@{company=('x'*65)};Profile-Reject $ecpEdit 'Overlong company values are rejected'
$ecpEdit=Profile-Edit $ecpSaved.Recipient;$ecpEdit.Profile=@{userAccountControl='512'};Profile-Reject $ecpEdit 'Unknown profile attributes are rejected'
$ecpEdit=Profile-Edit $ecpSaved.Recipient;$ecpEdit.Profile=@{wWWHomePage='javascript:alert(1)'};Profile-Reject $ecpEdit 'Non-HTTP web page URLs are rejected'
$ecpEdit=Profile-Edit $ecpSaved.Recipient;$ecpEdit.Profile=@{title="bad`0value"};Profile-Reject $ecpEdit 'Control characters are rejected'
Write-Output 'Profile tests passed. Only fictional demo data was changed.'
