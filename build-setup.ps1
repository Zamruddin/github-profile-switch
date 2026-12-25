# Packs GitHubProfileSwitch.exe into "dist\GitHub Profile Switch Setup.exe". Run build.ps1 first if you changed the app.
param([switch]$Test)
$ErrorActionPreference = 'Stop'
$iscc = "$PSScriptRoot\.tools\InnoSetup\ISCC.exe"
if (-not (Test-Path $iscc)) { throw 'Inno Setup is missing. Get it from https://jrsoftware.org/isinfo.php and install it to .tools\InnoSetup' }
$options = @('/Qp') + $(if ($Test) { '/DTest' })
& $iscc @options "$PSScriptRoot\setup.iss"
if ($LASTEXITCODE) { throw 'Setup build failed' }
