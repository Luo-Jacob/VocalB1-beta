param(
    [Parameter(Mandatory = $true)]
    [string]$TargetExe,

    [string]$WorkingDirectory = '',

    [string]$IconPath = '',

    [string]$ShortcutName = 'VocalB1'
)

$ErrorActionPreference = 'Stop'

$desktop = [Environment]::GetFolderPath('Desktop')
if ([string]::IsNullOrWhiteSpace($desktop) -or -not (Test-Path -LiteralPath $desktop)) {
    exit 0
}

if (-not (Test-Path -LiteralPath $TargetExe)) {
    exit 0
}

$fullExe = [IO.Path]::GetFullPath($TargetExe)
$fullWorkDir = if ([string]::IsNullOrWhiteSpace($WorkingDirectory)) {
    Split-Path -Parent $fullExe
} else {
    [IO.Path]::GetFullPath($WorkingDirectory)
}

$resolvedIcon = if (-not [string]::IsNullOrWhiteSpace($IconPath) -and (Test-Path -LiteralPath $IconPath)) {
    "$([IO.Path]::GetFullPath($IconPath)),0"
} else {
    "$fullExe,0"
}

$shortcutPath = Join-Path $desktop "$ShortcutName.lnk"
$shell = New-Object -ComObject WScript.Shell
$shortcut = $shell.CreateShortcut($shortcutPath)
$shortcut.TargetPath = $fullExe
$shortcut.WorkingDirectory = $fullWorkDir
$shortcut.Description = 'VocalB1 Studio'
$shortcut.IconLocation = $resolvedIcon
$shortcut.Save()

Write-Host "Desktop shortcut updated: $shortcutPath -> $fullExe"
