param([Parameter(Mandatory=$true)][string]$Output,[string]$NugetSource)
$ErrorActionPreference='Stop'
$project=(Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$Output=[IO.Path]::GetFullPath($Output)
if(Test-Path -LiteralPath $Output){throw 'Chon thu muc dau ra moi.'}
New-Item -ItemType Directory $Output | Out-Null
foreach($name in 'Web','Worker'){
    $proj=Join-Path $project "src/Tkb.$name/Tkb.$name.csproj"
    $arguments=@('restore',$proj,'-r','win-x64','-p:SelfContained=true')
    if($NugetSource){$arguments+=@('--source',$NugetSource,'-p:NuGetAudit=false')}
    & dotnet @arguments
    if($LASTEXITCODE){throw "Restore $name that bai."}
    & dotnet publish $proj --no-restore -c Release -r win-x64 --self-contained true -p:DebugType=None -p:DebugSymbols=false -o (Join-Path $Output $name.ToLowerInvariant())
    if($LASTEXITCODE){throw "Publish $name that bai."}
}
$artifact='caddy_2.11.9_windows_amd64.zip'
$temp=Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid().ToString() + '.zip')
try{
    Invoke-WebRequest -UseBasicParsing "https://github.com/caddyserver/caddy/releases/download/v2.11.9/$artifact" -OutFile $temp
    if((Get-FileHash -LiteralPath $temp -Algorithm SHA256).Hash -ne 'ad93112d335ee687100c4c9f11bced16ca590377976b7fe7883882b9e797e472'){throw 'Sai SHA-256 cua Caddy.'}
    Expand-Archive -LiteralPath $temp -DestinationPath (Join-Path $Output 'proxy')
}finally{if(Test-Path -LiteralPath $temp){Remove-Item -LiteralPath $temp}}
foreach($file in 'Configure.ps1','Start-Tkb.ps1','Caddyfile','CAU-HINH.cmd','CHAY-WEB.cmd'){
    Copy-Item (Join-Path $PSScriptRoot $file) $Output
}
Copy-Item (Join-Path $project 'README.md') $Output
Write-Output $Output
