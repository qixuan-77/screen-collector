param([string]$App = '应用\屏幕图片采集器.exe', [int]$ScreenIndex = 0, [switch]$VideoOnly)
$ErrorActionPreference = 'Stop'
Push-Location -LiteralPath $PSScriptRoot
$oldTmp = $env:TMP
$oldTemp = $env:TEMP
try {
    $exe = (Resolve-Path -LiteralPath $App).Path
    if (-not $exe.StartsWith($PSScriptRoot + '\',[StringComparison]::OrdinalIgnoreCase) -or
        [IO.Path]::GetFileName($exe) -ne '屏幕图片采集器.exe') { throw 'Use the local project build.' }
    $folder = Join-Path $PSScriptRoot ('验证\桌面-' + (Get-Date -Format 'yyyyMMdd-HHmmss-fff'))
    $null = New-Item -ItemType Directory -Path $folder
    $env:TMP = $env:TEMP = $folder
    $runner = Join-Path $folder 'DesktopTests.exe'
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    & $compiler /nologo /codepage:65001 /langversion:5 /platform:x64 /optimize+ /win32manifest:src\app.manifest /r:System.Drawing.dll /r:System.Windows.Forms.dll "/out:$runner" tests\DesktopTests.cs tests\DemoVideo.cs
    if ($LASTEXITCODE -ne 0) { throw 'Test build failed.' }
    Write-Output "TEST $folder"
    & $runner $exe $ScreenIndex $VideoOnly.IsPresent | Tee-Object -FilePath (Join-Path $folder 'desktop.log')
    if ($LASTEXITCODE -ne 0) { throw 'Desktop verification failed. See desktop.log.' }
} finally {
    $env:TMP = $oldTmp
    $env:TEMP = $oldTemp
    Pop-Location
}
