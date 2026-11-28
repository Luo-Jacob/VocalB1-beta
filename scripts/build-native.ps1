param(
    [ValidateSet('Release', 'Debug')]
    [string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$srcFile = Join-Path $root 'native\vocalb1_native\vocalb1_native.c'
$outDir  = Join-Path $root 'native\bin\win-x64'
$objDir  = Join-Path $root 'native\obj\win-x64'
$outDll  = Join-Path $outDir 'vocalb1_native.dll'

if (-not (Test-Path -LiteralPath $srcFile)) {
    throw "Native C source not found: $srcFile"
}

New-Item -ItemType Directory -Path $outDir -Force | Out-Null
New-Item -ItemType Directory -Path $objDir -Force | Out-Null

function Find-Vcvars64 {
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    if (Test-Path -LiteralPath $vswhere) {
        $installPath = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath 2>$null | Select-Object -First 1
        if ($installPath) {
            $candidate = Join-Path $installPath 'VC\Auxiliary\Build\vcvars64.bat'
            if (Test-Path -LiteralPath $candidate) { return $candidate }
        }
    }

    $roots = @(
        "${env:ProgramFiles}\Microsoft Visual Studio",
        "${env:ProgramFiles(x86)}\Microsoft Visual Studio"
    )
    foreach ($r in $roots) {
        if (-not (Test-Path -LiteralPath $r)) { continue }
        $found = Get-ChildItem -Path $r -Recurse -Filter 'vcvars64.bat' -ErrorAction SilentlyContinue |
            Sort-Object FullName -Descending |
            Select-Object -First 1
        if ($found) { return $found.FullName }
    }
    return $null
}

$vcvars = Find-Vcvars64
if ($vcvars) {
    $optFlag = if ($Configuration -eq 'Debug') { '/Od /Zi' } else { '/O2 /arch:AVX2 /fp:fast /Oi /Ot' }
    $rcFile  = Join-Path $root 'native\vocalb1_native\vocalb1_native.rc'
    $resFile = Join-Path $objDir 'vocalb1_native.res'
    $resLink = if (Test-Path -LiteralPath $rcFile) {
        "rc /nologo /fo `"$resFile`" `"$rcFile`" && "
    } else { "" }
    $resArg = if (Test-Path -LiteralPath $rcFile) { "`"$resFile`"" } else { "" }
    $linkFlags = if ($Configuration -eq 'Release') { ' /link /OPT:REF /OPT:ICF' } else { '' }
    $cmdLine = "`"$vcvars`" >nul && ${resLink}cl /nologo $optFlag /W3 /LD /utf-8 /Fo:`"$objDir\\`" /Fe:`"$outDll`" `"$srcFile`" $resArg$linkFlags"
    cmd.exe /c $cmdLine
    if ($LASTEXITCODE -ne 0) {
        throw "MSVC compilation failed with exit code $LASTEXITCODE"
    }
    Get-ChildItem -Path $outDir -Include '*.exp', '*.lib', '*.ilk', '*.pdb' -File -ErrorAction SilentlyContinue |
        Where-Object { $_.Extension -in @('.exp', '.lib') } |
        Move-Item -Destination $objDir -Force -ErrorAction SilentlyContinue
} else {
    $cc = Get-Command gcc, clang -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $cc) {
        throw 'No C compiler (MSVC vcvars64.bat, gcc, or clang) found on this machine.'
    }
    $optFlag = if ($Configuration -eq 'Debug') { '-O0 -g' } else { '-O3 -mavx2 -ffast-math' }
    & $cc.Source -std=c11 $optFlag -Wall -Wextra -shared -o $outDll $srcFile
    if ($LASTEXITCODE -ne 0) {
        throw "$($cc.Name) compilation failed with exit code $LASTEXITCODE"
    }
}

if (-not (Test-Path -LiteralPath $outDll)) {
    throw "Expected output DLL missing: $outDll"
}

$sizeKB = [math]::Round((Get-Item -LiteralPath $outDll).Length / 1KB, 1)
Write-Host "Built native C11 DLL: $outDll ($sizeKB KB)"
