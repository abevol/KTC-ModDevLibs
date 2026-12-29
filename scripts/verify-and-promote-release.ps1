param(
    [string]$Tag = '',
    [string]$ZipPath = '',
    [string]$GameDir = 'D:\SteamLibrary\steamapps\common\Kingdom Two Crowns',
    [int]$TimeoutSec = 180,
    [switch]$SkipGameLaunch,
    [switch]$KeepDeployed,
    [switch]$Promote
)

$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$repoSlug = 'abevol/KTC-ModDevLibs'
$statePath = Join-Path $repoRoot '.update-state.json'
$verifyAbiProj = Join-Path $repoRoot 'scripts\VerifyCoreAbi\VerifyCoreAbi.csproj'

function Read-SharedTextFile {
    param([string]$FilePath)

    $share = [System.IO.FileShare]::ReadWrite -bor [System.IO.FileShare]::Delete
    $fs = [System.IO.File]::Open($FilePath, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, $share)
    try {
        $sr = New-Object System.IO.StreamReader($fs, [System.Text.Encoding]::UTF8, $true)
        try {
            return $sr.ReadToEnd()
        }
        finally {
            $sr.Dispose()
        }
    }
    finally {
        $fs.Dispose()
    }
}

function Get-LogExcerpt {
    param(
        [string]$Text,
        [string]$Pattern,
        [int]$MaxLines = 15
    )

    $matched = New-Object 'System.Collections.Generic.List[string]'
    foreach ($line in ($Text -split "`r?`n")) {
        if ($line -match $Pattern) {
            [void]$matched.Add($line)
            if ($matched.Count -ge $MaxLines) { break }
        }
    }
    if ($matched.Count -eq 0) {
        $lines = @($Text -split "`r?`n")
        $start = [Math]::Max(0, $lines.Count - $MaxLines)
        return (($lines[$start..($lines.Count - 1)]) -join "`n")
    }
    return ($matched -join "`n")
}

function Copy-DirectoryContents {
    param(
        [string]$SourceDir,
        [string]$DestDir
    )

    if (-not (Test-Path -LiteralPath $DestDir)) {
        New-Item -ItemType Directory -Path $DestDir -Force | Out-Null
    }
    $srcItems = Join-Path $SourceDir '*'
    Copy-Item -Path $srcItems -Destination $DestDir -Recurse -Force
}

function Restore-GameBackup {
    param(
        [string]$BackupDir,
        [string]$TargetGameDir,
        [string[]]$DoorstopFiles
    )

    $bieDir = Join-Path $TargetGameDir 'BepInEx'
    foreach ($sub in @('core', 'interop')) {
        $destSub = Join-Path $bieDir $sub
        if (Test-Path -LiteralPath $destSub) {
            Remove-Item -LiteralPath $destSub -Recurse -Force -ErrorAction SilentlyContinue
        }
        $backupSub = Join-Path $BackupDir "BepInEx\$sub"
        if (Test-Path -LiteralPath $backupSub) {
            Copy-DirectoryContents -SourceDir $backupSub -DestDir $destSub
        }
    }

    foreach ($fileName in $DoorstopFiles) {
        $destFile = Join-Path $TargetGameDir $fileName
        $backupFile = Join-Path $BackupDir $fileName
        if (Test-Path -LiteralPath $backupFile) {
            Copy-Item -LiteralPath $backupFile -Destination $destFile -Force
        }
        elseif (Test-Path -LiteralPath $destFile) {
            Remove-Item -LiteralPath $destFile -Force -ErrorAction SilentlyContinue
        }
    }
}

if ($Promote -and $SkipGameLaunch) {
    Write-Error "[VERIFY-ERROR] -Promote cannot be combined with -SkipGameLaunch. Real-game cold boot verification is required before promoting a release to Latest."
    exit 1
}

if ([string]::IsNullOrWhiteSpace($Tag)) {
    if (-not (Test-Path -LiteralPath $statePath)) {
        Write-Error "[VERIFY-ERROR] -Tag not specified and .update-state.json not found at: $statePath"
        exit 1
    }
    $state = [System.IO.File]::ReadAllText($statePath, [System.Text.Encoding]::UTF8) | ConvertFrom-Json
    $buildId = [string]$state.bepinex.buildId
    $rev = [string]$state.patches.playerReleaseRev
    if ([string]::IsNullOrWhiteSpace($buildId) -or [string]::IsNullOrWhiteSpace($rev)) {
        Write-Error "[VERIFY-ERROR] Could not resolve default release tag from $statePath (buildId='$buildId', playerReleaseRev='$rev')."
        exit 1
    }
    $Tag = "bepinex-be.$buildId-ktc.$rev"
}

if (-not (Test-Path -LiteralPath $verifyAbiProj)) {
    Write-Error "[VERIFY-ERROR] VerifyCoreAbi project not found at: $verifyAbiProj"
    exit 1
}

$workDir = Join-Path ([System.IO.Path]::GetTempPath()) ("ktc-verify-" + [Guid]::NewGuid().ToString('N'))
$downloadDir = Join-Path $workDir 'download'
$extractDir = Join-Path $workDir 'extract'
$backupDir = Join-Path $workDir 'backup'
$doorstopFiles = @('winhttp.dll', 'doorstop_config.ini', '.doorstop_version')
$fatalPattern = '(?i)(\[Fatal\b|MissingMethodException|TypeLoadException|MissingFieldException|Unhandled Exception)'
$runtimeInitErrorPattern = '(?i)(\[Fatal\b|\[Error\s*:[^\]]*(Il2CppInterop|Cpp2IL|InteropManager)|\[Error\s*:[^\]]*\].*(Il2CppInterop|Cpp2IL|InteropManager)|MissingMethodException|TypeLoadException|MissingFieldException|Unhandled Exception|Exception.*(Il2CppInterop|Cpp2IL)|(Il2CppInterop|Cpp2IL).*Exception)'

New-Item -ItemType Directory -Path $downloadDir, $extractDir, $backupDir -Force | Out-Null

try {
    # Step 1: Resolve ZIP archive
    $resolvedZip = ''
    if (-not [string]::IsNullOrWhiteSpace($ZipPath)) {
        if (-not (Test-Path -LiteralPath $ZipPath)) {
            throw "Provided -ZipPath does not exist: $ZipPath"
        }
        $resolvedZip = (Resolve-Path -LiteralPath $ZipPath).Path
        Write-Output "[VERIFY-ZIP] Using local archive: $resolvedZip (tag=$Tag)"
    }
    else {
        Write-Output "[VERIFY-ZIP] Downloading asset '*.zip' for release '$Tag' from $repoSlug..."
        & gh release download $Tag -R $repoSlug -p '*.zip' -D $downloadDir --clobber
        if ($LASTEXITCODE -ne 0) {
            throw "gh release download failed for tag '$Tag' on $repoSlug (exit $LASTEXITCODE)."
        }
        $zips = @(Get-ChildItem -Path $downloadDir -Filter '*.zip' -File)
        if ($zips.Count -ne 1) {
            throw "Expected exactly 1 .zip asset for tag '$Tag', found $($zips.Count)."
        }
        $resolvedZip = $zips[0].FullName
        Write-Output "[VERIFY-ZIP] Downloaded: $($zips[0].Name) ($($zips[0].Length) bytes)"
    }

    # Step 2: Extract & run static VerifyCoreAbi
    Write-Output "[VERIFY-ABI] Extracting archive and running VerifyCoreAbi..."
    Expand-Archive -Path $resolvedZip -DestinationPath $extractDir -Force

    $extractedCoreDir = Join-Path $extractDir 'BepInEx\core'
    if (-not (Test-Path -LiteralPath $extractedCoreDir)) {
        throw "Extracted archive is missing 'BepInEx\core': $extractedCoreDir"
    }

    & dotnet run --project $verifyAbiProj -c Release -- $extractedCoreDir
    if ($LASTEXITCODE -ne 0) {
        throw "VerifyCoreAbi failed for '$extractedCoreDir' (exit $LASTEXITCODE)."
    }

    # Step 3: Static-only exit
    if ($SkipGameLaunch) {
        Write-Output "PASS [StaticOnly]: $Tag passed extraction and VerifyCoreAbi."
        exit 0
    }

    # Step 4: Game preflight checks
    $GameDir = $GameDir.Trim().TrimEnd('\', '/')
    $gameExe = Join-Path $GameDir 'KingdomTwoCrowns.exe'
    if (-not (Test-Path -LiteralPath $gameExe)) {
        throw "Game executable not found: $gameExe"
    }
    $running = @(Get-Process -Name 'KingdomTwoCrowns' -ErrorAction SilentlyContinue)
    if ($running.Count -gt 0) {
        throw "KingdomTwoCrowns is currently running (PID: $($running[0].Id)). Close the game before running verification."
    }

    # Step 5: Backup current game BepInEx/core, BepInEx/interop, and root doorstop files
    Write-Output "[VERIFY-BACKUP] Backing up existing BepInEx core/interop and doorstop files..."
    $bieDir = Join-Path $GameDir 'BepInEx'
    foreach ($sub in @('core', 'interop')) {
        $srcSub = Join-Path $bieDir $sub
        if (Test-Path -LiteralPath $srcSub) {
            Copy-DirectoryContents -SourceDir $srcSub -DestDir (Join-Path $backupDir "BepInEx\$sub")
        }
    }
    foreach ($fileName in $doorstopFiles) {
        $srcFile = Join-Path $GameDir $fileName
        if (Test-Path -LiteralPath $srcFile) {
            Copy-Item -LiteralPath $srcFile -Destination (Join-Path $backupDir $fileName) -Force
        }
    }

    # Step 6: Deploy candidate, launch via Steam, verify cold boot, restore unless -KeepDeployed
    $verifySucceeded = $false
    $logPath = Join-Path $bieDir 'LogOutput.log'
    $errLogPath = Join-Path $bieDir 'ErrorLog.log'
    try {
        Write-Output "[VERIFY-DEPLOY] Deploying $Tag into $GameDir (preserving plugins and config)..."
        foreach ($sub in @('core', 'interop')) {
            $targetSub = Join-Path $bieDir $sub
            if (Test-Path -LiteralPath $targetSub) {
                Remove-Item -LiteralPath $targetSub -Recurse -Force
            }
        }
        foreach ($logFile in @($logPath, $errLogPath)) {
            if (Test-Path -LiteralPath $logFile) {
                Remove-Item -LiteralPath $logFile -Force
            }
        }
        Get-ChildItem -Path $GameDir -Filter 'preloader_*.log' -File -ErrorAction SilentlyContinue | ForEach-Object {
            Remove-Item -LiteralPath $_.FullName -Force
        }

        Copy-DirectoryContents -SourceDir $extractDir -DestDir $GameDir

        Write-Output "[VERIFY-BOOT] Launching game via steam://rungameid/701160 (timeout=${TimeoutSec}s)..."
        Start-Process 'steam://rungameid/701160' | Out-Null

        $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSec)
        $startupComplete = $false

        while ([DateTime]::UtcNow -lt $deadline) {
            Start-Sleep -Seconds 2

            $preloaderLogs = @(Get-ChildItem -Path $GameDir -Filter 'preloader_*.log' -File -ErrorAction SilentlyContinue)
            foreach ($pl in $preloaderLogs) {
                $plText = ''
                try { $plText = Read-SharedTextFile -FilePath $pl.FullName } catch { continue }
                if ($plText -match $fatalPattern) {
                    $excerpt = Get-LogExcerpt -Text $plText -Pattern $fatalPattern
                    throw "Preloader fatal error detected in $($pl.Name):`n$excerpt"
                }
            }

            if (Test-Path -LiteralPath $errLogPath) {
                $errText = ''
                try { $errText = Read-SharedTextFile -FilePath $errLogPath } catch { }
                if (-not [string]::IsNullOrWhiteSpace($errText)) {
                    throw "Non-empty ErrorLog.log detected:`n$(Get-LogExcerpt -Text $errText -Pattern '.')"
                }
            }

            if (Test-Path -LiteralPath $logPath) {
                $logText = ''
                try { $logText = Read-SharedTextFile -FilePath $logPath } catch { continue }
                if ($logText -match 'Chainloader startup complete') {
                    $startupComplete = $true
                    break
                }
            }
        }

        if (-not $startupComplete) {
            throw "Timed out after ${TimeoutSec}s waiting for 'Chainloader startup complete' in $logPath."
        }

        foreach ($reqInterop in @('Assembly-CSharp.dll', 'Haglet-Assembly-CSharp-02.dll')) {
            $reqPath = Join-Path $bieDir "interop\$reqInterop"
            if (-not (Test-Path -LiteralPath $reqPath) -or ((Get-Item -LiteralPath $reqPath).Length -le 0)) {
                throw "Expected generated interop assembly is missing or empty: $reqPath"
            }
        }

        $finalLog = Read-SharedTextFile -FilePath $logPath
        if ($finalLog -match $runtimeInitErrorPattern) {
            $excerpt = Get-LogExcerpt -Text $finalLog -Pattern $runtimeInitErrorPattern
            throw "Runtime initialization errors detected in LogOutput.log:`n$excerpt"
        }

        $verifySucceeded = $true
        Write-Output "[VERIFY-BOOT] Cold boot succeeded: Chainloader startup complete, interop generated, zero fatal/init errors."
    }
    finally {
        $procs = @(Get-Process -Name 'KingdomTwoCrowns' -ErrorAction SilentlyContinue)
        foreach ($p in $procs) {
            try {
                if (-not $p.CloseMainWindow()) {
                    $p.Kill()
                }
                if (-not $p.WaitForExit(10000)) {
                    $p.Kill()
                    [void]$p.WaitForExit(5000)
                }
            }
            catch { }
        }

        if (-not $verifySucceeded -or -not $KeepDeployed) {
            Write-Output "[VERIFY-RESTORE] Restoring backed-up BepInEx core/interop and doorstop files..."
            Restore-GameBackup -BackupDir $backupDir -TargetGameDir $GameDir -DoorstopFiles $doorstopFiles
        }
        else {
            Write-Output "[VERIFY-KEEP] Keeping newly verified $Tag deployed in $GameDir (-KeepDeployed)."
        }
    }

    # Step 7: Promote release if requested
    if ($Promote) {
        Write-Output "[VERIFY-PROMOTE] Promoting $Tag to Latest on $repoSlug..."
        & gh release edit $Tag -R $repoSlug --prerelease=false --latest
        if ($LASTEXITCODE -ne 0) {
            throw "gh release edit failed while promoting '$Tag' (exit $LASTEXITCODE)."
        }
        Write-Output "PASS [Promoted]: $Tag verified on real game cold boot and promoted to Latest."
    }
    else {
        Write-Output "PASS [Verified]: $Tag passed VerifyCoreAbi and real game cold boot verification (not promoted; re-run with -Promote to set Latest)."
    }
    exit 0
}
finally {
    if (Test-Path -LiteralPath $workDir) {
        Remove-Item -LiteralPath $workDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}
