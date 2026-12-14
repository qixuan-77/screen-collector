param([switch]$Test, [switch]$Package)
$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) { throw 'Requires the Windows x64 .NET Framework C# compiler.' }
$build = Join-Path $PSScriptRoot ('build\run-' + (Get-Date -Format 'yyyyMMdd-HHmmss-fff'))
$null = New-Item -ItemType Directory -Path $build
$oldTmp = $env:TMP
$oldTemp = $env:TEMP
Push-Location -LiteralPath $PSScriptRoot
try {
    $env:TMP = $env:TEMP = $build
    $flags = @('/nologo','/noconfig','/codepage:65001','/langversion:5','/platform:x64','/optimize+','/unsafe','/warn:4','/r:System.dll','/r:System.Core.dll','/r:System.Drawing.dll','/r:System.Windows.Forms.dll')
    function Invoke-FrameworkBuild([string]$Name, [string[]]$Files) {
        $dest = Join-Path $build $Name
        & $compiler @flags "/out:$dest" @Files
        if ($LASTEXITCODE -ne 0) { throw "Compilation failed for $Name" }
    }
    Invoke-FrameworkBuild 'IconBuilder.exe' @('tools\IconBuilder.cs')
    $icon = Join-Path $build 'app.ico'
    & (Join-Path $build 'IconBuilder.exe') $icon
    if ($LASTEXITCODE -ne 0) { throw 'Icon build failed' }
    $name = '屏幕图片采集器.exe'
    $app = Join-Path $build $name
    Invoke-FrameworkBuild $name @('/target:winexe','/win32manifest:src\app.manifest',"/win32icon:$icon",'src\*.cs')
    Write-Output "APP $app"
    if ($Test) {
        foreach ($module in 'Detection','PngSequence') {
            $testName = $module + 'Tests.exe'
            Invoke-FrameworkBuild $testName @("src\$module.cs", "tests\$($module)Tests.cs")
            & (Join-Path $build $testName) | Tee-Object -FilePath (Join-Path $build "$module.log")
            if ($LASTEXITCODE -ne 0) { throw "Test failed for $module" }
        }
        Invoke-FrameworkBuild 'SelectionTests.exe' @('/main:SelectionGeometryTests','src\*.cs','tests\SelectionGeometryTests.cs')
        & (Join-Path $build 'SelectionTests.exe') | Tee-Object -FilePath (Join-Path $build 'Selection.log')
        if ($LASTEXITCODE -ne 0) { throw 'Selection tests failed.' }
    }
    if ($Package) {
        $packageFolder = Join-Path $PSScriptRoot '应用'
        $null = [IO.Directory]::CreateDirectory($packageFolder)
        $dest = Join-Path $packageFolder $name
        [IO.File]::Copy($app, $dest, $false)
        Write-Output "PACKAGE $dest"
    }
} finally {
    $env:TMP = $oldTmp
    $env:TEMP = $oldTemp
    Pop-Location
}
