# Builds GitHubProfileSwitch.exe with the C# compiler that ships with Windows.
$ErrorActionPreference = 'Stop'
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$src = "$PSScriptRoot\src"
$ico = "$src\app.ico"

if (-not (Test-Path $ico)) {
    Add-Type -AssemblyName System.Drawing
    $bmp = New-Object System.Drawing.Bitmap 256, 256
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $fill = { param($color, $x, $y, $w, $h) $g.FillRectangle((New-Object System.Drawing.SolidBrush ([System.Drawing.ColorTranslator]::FromHtml($color))), $x, $y, $w, $h) }
    & $fill '#0E1113' 40 8 176 240
    & $fill '#2A3036' 52 20 152 216
    foreach ($y in 32, 56, 188, 212) { & $fill '#0E1113' 52 $y 152 10 }
    & $fill '#1F8A4C' 52 88 152 40
    & $fill '#2563C9' 52 128 152 40
    $g.Dispose()
    $png = New-Object System.IO.MemoryStream
    $bmp.Save($png, [System.Drawing.Imaging.ImageFormat]::Png)
    $w = New-Object System.IO.BinaryWriter ([System.IO.File]::Create($ico))
    $w.Write([byte[]](0,0,1,0,1,0, 0,0,0,0,1,0,32,0)); $w.Write([int]$png.Length); $w.Write([int]22); $w.Write($png.ToArray())
    $w.Close()
}

& "$fw\csc.exe" /nologo /target:winexe /platform:anycpu /optimize+ /codepage:65001 `
    "/out:$PSScriptRoot\GitHubProfileSwitch.exe" "/win32icon:$ico" `
    "/resource:$src\main.xaml,main.xaml" "/resource:$src\dialog.xaml,dialog.xaml" "/resource:$src\folders.xaml,folders.xaml" "/resource:$src\theme.xaml,theme.xaml" `
    "/lib:$fw\WPF" /r:PresentationFramework.dll /r:PresentationCore.dll /r:WindowsBase.dll "/r:$fw\System.Xaml.dll" `
    /r:System.Xml.dll /r:System.Web.Extensions.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll `
    "$src\Core.cs" "$src\Folders.cs" "$src\FoldersDialog.cs" "$src\FolderPicker.cs" "$src\Updater.cs" "$src\ProfileDialog.cs" "$src\App.cs"
if ($LASTEXITCODE) { throw 'Build failed' }
