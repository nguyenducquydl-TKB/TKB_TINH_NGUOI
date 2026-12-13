$ErrorActionPreference='Stop'
$state=Join-Path $env:LOCALAPPDATA 'TKB-Tinh-Nguoi-Web'
$config=Import-Clixml -LiteralPath (Join-Path $state 'config.clixml')
$programs=@('web/Tkb.Web.exe','worker/Tkb.Worker.exe','proxy/caddy.exe','Caddyfile')
foreach($item in $programs){if(!(Test-Path -LiteralPath (Join-Path $PSScriptRoot $item))){throw "Thieu $item trong goi web."}}
$mutex=New-Object System.Threading.Mutex($false,'Local\TKB-Tinh-Nguoi-Web-Host')
try{$acquired=$mutex.WaitOne(0)}catch [System.Threading.AbandonedMutexException]{$acquired=$true}
if(!$acquired){throw 'Ban web dang chay trong phien Windows nay.'}
$processes=@()
$signal=Join-Path $state ("stop-"+[Guid]::NewGuid().ToString('N'))
try{
  foreach($directory in 'keys','files','schools','logs'){New-Item -ItemType Directory -Force (Join-Path $state $directory) | Out-Null}
  $env:TKB_PUBLIC_HOST=$config.PublicHost
  $env:AllowedHosts=$config.PublicHost
  $env:Auth__PublicOrigin="https://"+$config.PublicHost
  $env:ASPNETCORE_ENVIRONMENT='Production'
  $env:DOTNET_ENVIRONMENT='Production'
  $env:ASPNETCORE_URLS='http://127.0.0.1:5080'
  $env:Storage__Provider='SQLite'
  $env:ConnectionStrings__Security='Data Source="'+(Join-Path $state 'tkb.db').Replace('"','""')+'"'
  $env:Auth__KeyPath=Join-Path $state 'keys'
  $env:Storage__PrivateRoot=Join-Path $state 'files'
  $env:Engine__SchoolConfigRoot=Join-Path $state 'schools'
  $env:Lifetime__StopFile=$signal
  $env:Engine__EmbeddedWorker='false'
  $env:SimpleAccess__Enabled='true'
  $env:SimpleAccess__OwnerEmail='nguyenducquydl@gmail.com'
  $env:Bootstrap__OwnerEmail=$env:SimpleAccess__OwnerEmail
  $env:Contest__SuggestionsOnly='true'
  $env:Contest__DataIntegrationReviewed='true'
  $env:Workflow__DemoData='false'
  $env:Demo__Enabled='false'
  $env:Ai__Enabled='false'
  $logs=Join-Path $state 'logs'
  $tag=Get-Date -Format 'yyyyMMdd-HHmmss'
  function Start-Part([string]$file,[string]$name,[string[]]$arguments){
    $full=Join-Path $PSScriptRoot $file
    $options=@{FilePath=$full;WorkingDirectory=(Split-Path $full);PassThru=$true;WindowStyle='Hidden';RedirectStandardOutput=(Join-Path $logs "$tag-$name.out.log");RedirectStandardError=(Join-Path $logs "$tag-$name.err.log")}
    if($arguments){$options.ArgumentList=$arguments}
    Start-Process @options
  }
  $web=Join-Path $PSScriptRoot 'web/Tkb.Web.exe'
  Push-Location (Split-Path $web)
  try{& $web --init-db; if($LASTEXITCODE){throw 'Khoi tao du lieu that bai.'}}finally{Pop-Location}
  $processes+=Start-Part 'worker/Tkb.Worker.exe' 'worker' @()
  $env:Auth__Google__ClientId=$config.GoogleClientId
  $env:Auth__Google__ClientSecret=[Net.NetworkCredential]::new('',$config.GoogleSecret).Password
  try{$processes+=Start-Part 'web/Tkb.Web.exe' 'web' @()}finally{Remove-Item Env:Auth__Google__ClientSecret -ErrorAction SilentlyContinue}
  $proxyConfig=Join-Path $PSScriptRoot 'Caddyfile'
  $processes+=Start-Part 'proxy/caddy.exe' 'proxy' @('run','--config',('"'+$proxyConfig+'"'),'--adapter','caddyfile')
  Write-Host "Dia chi: https://$($config.PublicHost) | Nhan Ctrl+C de dung. Nhat ky: $logs"
  while($true){foreach($proc in $processes){if($proc.HasExited){throw "Tien trinh $($proc.ProcessName) da dung. Kiem tra $logs."}};Start-Sleep -Seconds 2}
}finally{
  [IO.File]::WriteAllText($signal,'stop')
  foreach($proc in $processes){if(!$proc.HasExited -and ($proc.ProcessName -eq 'caddy' -or !$proc.WaitForExit(12000))){$proc.Kill()}}
  Remove-Item -LiteralPath $signal -ErrorAction SilentlyContinue
  $mutex.ReleaseMutex();$mutex.Dispose()
}
