# Checks switching with two fake accounts in a temp folder. Your real accounts are not touched.
$ErrorActionPreference = 'Stop'
$dir = Join-Path $env:TEMP ("ghswitch-test-" + [guid]::NewGuid())
New-Item -ItemType Directory $dir | Out-Null
$saved = $env:GH_CONFIG_DIR, $env:GIT_CONFIG_GLOBAL, $env:GHSWITCH_HOME
try {
    $env:GH_CONFIG_DIR = $dir; $env:GIT_CONFIG_GLOBAL = "$dir\gitconfig"; $env:GHSWITCH_HOME = $dir
    @'
github.com:
    git_protocol: https
    users:
        alice-test:
            oauth_token: fake-a
        bob-test:
            oauth_token: fake-b
    user: alice-test
    oauth_token: fake-a
'@ | Set-Content "$dir\hosts.yml"
    & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 "/out:$dir\tests.exe" `
        /r:System.Xml.dll /r:System.Web.Extensions.dll "$PSScriptRoot\src\Core.cs" "$PSScriptRoot\src\Folders.cs" "$PSScriptRoot\src\Updater.cs" "$PSScriptRoot\src\Tests.cs"
    if ($LASTEXITCODE) { throw 'Test build failed' }
    & "$dir\tests.exe"
    $code = $LASTEXITCODE
} finally {
    $env:GH_CONFIG_DIR, $env:GIT_CONFIG_GLOBAL, $env:GHSWITCH_HOME = $saved
    Remove-Item -Recurse -Force $dir
}
exit $code
