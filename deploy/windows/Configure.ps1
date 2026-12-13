param([string]$PublicHost,[string]$GoogleClientId)
$ErrorActionPreference='Stop'
if(!$PublicHost){$PublicHost=Read-Host 'Ten mien cong khai da dang ky'}
if(!$GoogleClientId){$GoogleClientId=Read-Host 'Google OAuth Web client ID'}
$PublicHost=$PublicHost.Trim().ToLowerInvariant()
$GoogleClientId=$GoogleClientId.Trim()
if($PublicHost -notmatch '^(?=.{1,253}$)([a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z]{2,63}$'){throw 'Can ten mien DNS, khong kem https, cong hoac duong dan.'}
if($GoogleClientId -notmatch '^[a-zA-Z0-9-]+\.apps\.googleusercontent\.com$'){throw 'Google Web client ID khong hop le.'}
Write-Host "Authorized redirect URI: https://$PublicHost/signin-google"
$secret=Read-Host 'Google OAuth client secret (luu rieng tren may)' -AsSecureString
if($secret.Length -eq 0){throw 'Chua nhap Google client secret.'}
$state=Join-Path $env:LOCALAPPDATA 'TKB-Tinh-Nguoi-Web'
New-Item -ItemType Directory -Force $state | Out-Null
$config=[pscustomobject]@{PublicHost=$PublicHost;GoogleClientId=$GoogleClientId;GoogleSecret=$secret}
$pending=Join-Path $state ("config-"+[Guid]::NewGuid().ToString('N')+".clixml")
$config | Export-Clixml -LiteralPath $pending
Move-Item -LiteralPath $pending -Destination (Join-Path $state 'config.clixml') -Force
Write-Host "Da luu cau hinh cho tai khoan Windows hien tai. Dia chi: https://$PublicHost"
