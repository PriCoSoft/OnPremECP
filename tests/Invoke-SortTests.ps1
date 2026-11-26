param([string]$BaseUrl='http://localhost:8099',[switch]$UseWindowsAuthentication)
$ErrorActionPreference='Stop'
$ecpSession=New-Object Microsoft.PowerShell.Commands.WebRequestSession
function Read-Api($query){$ecpArgs=@{Uri=($BaseUrl+'/Api.ashx?'+$query);WebSession=$ecpSession;UseBasicParsing=$true};if($UseWindowsAuthentication){$ecpArgs.UseDefaultCredentials=$true};(Invoke-WebRequest @ecpArgs).Content|ConvertFrom-Json}
foreach($ecpKey in @('name','email','type','gal','upn','profile-company')){foreach($ecpDirection in @('asc','desc')){
 $ecpRows=@();$ecpPage=1
 do{$ecpData=Read-Api ('action=list&pageSize=100&page='+$ecpPage+'&sort='+$ecpKey+'&direction='+$ecpDirection);$ecpRows+=@($ecpData.Recipients);$ecpPage++}while($ecpPage -le $ecpData.TotalPages)
 $ecpValues=@($ecpRows|ForEach-Object{switch($ecpKey){'name'{$_.Name};'email'{$_.Primary};'type'{if($_.MailboxType -eq 'Shared'){'Shared mailbox'}else{'User mailbox'}};'gal'{if($_.Hidden){'No'}else{'Yes'}};'upn'{$_.Upn};'profile-company'{$_.Profile.company}}})
 for($ecpIndex=1;$ecpIndex -lt $ecpValues.Count;$ecpIndex++){$ecpCompare=[StringComparer]::OrdinalIgnoreCase.Compare([string]$ecpValues[$ecpIndex-1],[string]$ecpValues[$ecpIndex]);if(($ecpDirection -eq 'asc' -and $ecpCompare -gt 0)-or($ecpDirection -eq 'desc' -and $ecpCompare -lt 0)){throw "Global sort failed: $ecpKey $ecpDirection"}}
 if(@($ecpRows.Id|Sort-Object -Unique).Count -ne $ecpData.Total){throw 'Missing/duplicate rows'}
 Write-Output "PASS: $ecpKey $ecpDirection globally sorted across $($ecpData.TotalPages) pages"
}}
