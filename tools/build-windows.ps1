param([string]$Version="1.0.0",[switch]$VerifyInstaller)
$ErrorActionPreference="Stop"
$PSNativeCommandUseErrorActionPreference=$true
Set-Location (Split-Path $PSScriptRoot -Parent)
New-Item -ItemType Directory -Force artifacts,assets | Out-Null
& powershell.exe -NoProfile -File tools\create-icon.ps1
if($LASTEXITCODE -ne 0){throw "Icon generation failed"}
& dotnet run --project tests\F1ower.Tests\F1ower.Tests.csproj -c Release 2>&1 | Tee-Object artifacts\core-tests.log
if($LASTEXITCODE -ne 0){throw "Core tests failed"}
& dotnet publish src\F1ower.Desktop\F1ower.Desktop.csproj -c Release -r win-x64 --self-contained true "-p:Version=$Version" "-p:AssemblyVersion=$Version.0" -p:DebugType=None -o publish 2>&1 | Tee-Object artifacts\publish.log
if($LASTEXITCODE -ne 0){throw "Desktop compilation failed"}
function Test-Desktop([string]$Exe,[string]$Label){
    $root=if($env:RUNNER_TEMP){$env:RUNNER_TEMP}else{[IO.Path]::GetTempPath()}
    $data=Join-Path $root ("F1ower-Smoke-"+[guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Force $data | Out-Null
    $arguments='--smoke-test --data-dir "'+$data+'"'
    $process=Start-Process -FilePath $Exe -ArgumentList $arguments -PassThru
    if(-not $process.WaitForExit(45000)){Stop-Process -Id $process.Id -Force;throw "Desktop startup timed out: $Label"}
    Get-ChildItem $data | Copy-Item -Destination artifacts -Force
    if($process.ExitCode -ne 0 -or -not(Test-Path (Join-Path $data "smoke-pass.txt"))){throw "Desktop smoke failed: $Label"}
}
Test-Desktop (Resolve-Path publish\F1ower.exe).Path "published"
$iscc=Join-Path ([Environment]::GetEnvironmentVariable('ProgramFiles(x86)')) "Inno Setup 6\ISCC.exe"
if(-not(Test-Path $iscc)){$command=Get-Command ISCC.exe -ErrorAction SilentlyContinue;if($command){$iscc=$command.Source}else{throw "Inno Setup 6 compiler not installed"}}
& $iscc "/DAppVersion=$Version" installer\F1ower.iss 2>&1 | Tee-Object artifacts\installer-build.log
if($LASTEXITCODE -ne 0){throw "Installer compilation failed"}
$setup=(Resolve-Path "artifacts\F1ower-Setup-$Version.exe").Path
if($VerifyInstaller){
    if($env:GITHUB_ACTIONS -ne "true"){throw "Installer installation/uninstallation verification is restricted to a disposable GitHub runner"}
    $install=Join-Path $env:RUNNER_TEMP "F1ower-Installed"
    $data=Join-Path $env:LOCALAPPDATA "F1ower"
    New-Item -ItemType Directory -Force $data | Out-Null
    $sentinel=Join-Path $data ("installer-preservation-"+[guid]::NewGuid().ToString("N")+".txt")
    "preserve user data" | Set-Content $sentinel
    $log=Join-Path (Get-Location) 'artifacts\install-test.log'
    $arguments='/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /DIR="'+$install+'" /LOG="'+$log+'"'
    $p=Start-Process $setup -ArgumentList $arguments -PassThru
    if(-not $p.WaitForExit(120000)){Stop-Process -Id $p.Id -Force;throw "Installer timed out"}
    if($p.ExitCode -ne 0 -or -not(Test-Path "$install\F1ower.exe")){throw "Installer did not install executable"}
    $shortcut=Join-Path $env:APPDATA "Microsoft\Windows\Start Menu\Programs\F1ower\F1ower.lnk"
    if(-not(Test-Path $shortcut)){throw "Start menu shortcut missing"}
    Test-Desktop "$install\F1ower.exe" "installed"
    $uninstall=Start-Process "$install\unins000.exe" -ArgumentList "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART" -PassThru
    if(-not $uninstall.WaitForExit(120000)){Stop-Process -Id $uninstall.Id -Force;throw "Uninstall timed out"}
    if($uninstall.ExitCode -ne 0 -or (Test-Path "$install\F1ower.exe")){throw "Uninstall verification failed"}
    if(-not(Test-Path $sentinel)){throw "Uninstaller deleted user data"}
    Remove-Item $sentinel
    "PASS: installation, start menu, installed app startup, uninstall and user-data preservation" | Set-Content artifacts\installer-tests.txt
}
$hash=(Get-FileHash $setup -Algorithm SHA256).Hash.ToLowerInvariant()
"$hash  F1ower-Setup-$Version.exe" | Set-Content artifacts\SHA256SUMS.txt -Encoding utf8NoBOM
@{version=$Version;commit=$env:GITHUB_SHA;platform="Windows x64";built_utc=[DateTime]::UtcNow.ToString("o");checks=@("core logic","download/cache integrity","WPF startup/render","installer compilation","install/uninstall");limitations=@("Live Bilibili playback and audible sound require user verification");installer_signed=$false} | ConvertTo-Json -Depth 5 | Set-Content artifacts\BUILD-INFO.json -Encoding utf8NoBOM
& git archive --format=zip --output=artifacts/F1ower-PC-Source.zip HEAD
if($LASTEXITCODE -ne 0){throw "Source archive failed"}
