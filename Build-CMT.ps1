param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',
    [string]$OutputDir = 'publish',
    [switch]$SkipClean
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$script:Author = 'kcissicknasty'

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw 'dotnet is missing from PATH.'
}

Push-Location -LiteralPath $PSScriptRoot
try {
    $repoPath = (Get-Location).Path
    $previewers = Get-CimInstance Win32_Process -Filter "Name='dotnet.exe'" | Where-Object {
        $_.CommandLine -like '*Avalonia.Designer.HostApp*' -and $_.CommandLine -like "*$repoPath*"
    }
    foreach ($proc in $previewers) {
        Stop-Process -Id $proc.ProcessId -Force
    }

    $target = if ([IO.Path]::IsPathRooted($OutputDir)) {
        $OutputDir
    } else {
        Join-Path $repoPath $OutputDir
    }

    if (-not $SkipClean) {
        foreach ($dir in @($target, (Join-Path $repoPath 'CollectiveModdingToolkit\bin'), (Join-Path $repoPath 'CollectiveModdingToolkit\obj'))) {
            if (Test-Path -LiteralPath $dir) {
                Remove-Item -LiteralPath $dir -Recurse -Force
            }
        }
    }

    & dotnet publish 'CollectiveModdingToolkit\CollectiveModdingToolkit.csproj' -c $Configuration -o $target
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish failed with exit code $LASTEXITCODE."
    }

    $artifacts = Get-ChildItem -LiteralPath $target -File -ErrorAction SilentlyContinue | Where-Object {
        $_.Extension -in @('.pdb', '.config')
    }
    foreach ($item in $artifacts) {
        Remove-Item -LiteralPath $item.FullName -Force
    }

    Write-Output "Published to $target"
} finally {
    Pop-Location
}
