# Installs and uninstalls a test copy under a separate name, checking what it leaves behind.
$ErrorActionPreference = 'Stop'
& "$PSScriptRoot\build-setup.ps1" -Test
$name = 'GitHub Profile Switch TEST'
$dir = "$env:LOCALAPPDATA\Programs\$name"
$exe = "$dir\GhSwitchSetupTest.exe"
$menu = "$([Environment]::GetFolderPath('Programs'))\$name.lnk"
$desk = "$([Environment]::GetFolderPath('Desktop'))\$name.lnk"
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$apps = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\GhSwitchSetupTest_is1'
$log = "$env:TEMP\ghswitch-uninstall.log"
$script:bad = 0
# A throwaway Git config with a linked folder: uninstalling must unlink it, and must not touch the real one
$data = Join-Path $env:TEMP ("ghswitch-setup-" + [guid]::NewGuid())
New-Item -ItemType Directory $data | Out-Null
$env:GIT_CONFIG_GLOBAL = "$data\gitconfig"; $env:GHSWITCH_HOME = $data
git config --global user.name Keep
git config --global 'includeIf.gitdir/i:**/.path' "$data/folders.gitconfig"
function Check($ok, $what) { "$(if ($ok) { 'ok    ' } else { $script:bad++; 'FAIL  ' })$what" }
function Startup { (Get-ItemProperty $runKey).GhSwitchSetupTest }

$p = Start-Process "$PSScriptRoot\.tools\test\$name Setup.exe" '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /TASKS="startup,desktop"' -Wait -PassThru
Check ($p.ExitCode -eq 0) 'setup finishes'
Check ((Get-FileHash $exe).Hash -eq (Get-FileHash "$PSScriptRoot\GitHubProfileSwitch.exe").Hash) 'app installed'
Check ((Test-Path $menu) -and (Test-Path $desk)) 'start menu and desktop shortcuts'
Check ((Startup) -eq "`"$exe`" --tray") 'opens at startup'
Check ((Get-ItemProperty $apps).DisplayName -eq $name) 'listed in installed apps'

Start-Process "$dir\unins000.exe" "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /LOG=`"$log`"" -Wait
$left = @($dir, $menu, $desk, $apps | Where-Object { Test-Path $_ }) + @(Startup | Where-Object { $_ })
Check (-not $left) "uninstall removes everything $left"
if ($left) { Get-Content $log | Select-Object -Last 25 }
$config = Get-Content "$data\gitconfig" -Raw
Check ($config -match 'Keep' -and $config -notmatch 'includeIf') 'uninstall unlinks folders and keeps other Git settings'
Remove-Item -Recurse -Force $data
exit $script:bad
