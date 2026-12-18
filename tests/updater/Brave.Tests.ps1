# Run with PowerShell 7.2+. No browser, profile or network required.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
. (Join-Path $PSScriptRoot '../../tools/Update-MatMonkeyBrave.ps1')

function New-BraveTestRelease {
    param([string]$Tag, [switch]$NewPermission, [switch]$Traversal)

    $manifestPath = Join-Path $PSScriptRoot '../../extension/manifest.json'
    $manifest = [IO.File]::ReadAllText($manifestPath) | ConvertFrom-Json
    $manifest.version = $Tag.Split('-')[0]
    $manifest | Add-Member -NotePropertyName version_name -NotePropertyValue $Tag -Force
    if ($NewPermission) { $manifest.permissions += 'history' }
    $files = @{
        'manifest.json' = ($manifest | ConvertTo-Json -Depth 20 -Compress)
        'worker.js' = "// worker $Tag"
        'popup.html' = "<title>$Tag</title>"
        "icons/$Tag.png" = "asset $Tag"
    }
    if ($Traversal) { $files['../escaped.js'] = '// outside' }

    $stream = [IO.MemoryStream]::new()
    try {
        $archive = [IO.Compression.ZipArchive]::new($stream, [IO.Compression.ZipArchiveMode]::Create, $true)
        try {
            foreach ($path in $files.Keys) {
                $entry = $archive.CreateEntry($path).Open()
                try {
                    $data = [Text.Encoding]::UTF8.GetBytes($files[$path])
                    $entry.Write($data, 0, $data.Length)
                } finally { $entry.Dispose() }
            }
        } finally { $archive.Dispose() }
        $bytes = $stream.ToArray()
    } finally { $stream.Dispose() }

    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        $hex = [BitConverter]::ToString($sha.ComputeHash($bytes)).Replace('-', '').ToLowerInvariant()
    } finally { $sha.Dispose() }
    [pscustomobject]@{ Tag = $Tag; Bytes = $bytes; Digest = "sha256:$hex"; Files = $files }
}

# Replace only browser state and the two network boundaries. Use the actual ZIP
# checks for both the published version and the pristine installed version.
function Test-MatMonkeyBraveRunning { return $script:braveTestRunning }
function Get-MatMonkeyLiveVersion { return $script:braveTestRelease.Tag }
function Get-MatMonkeyPackage {
    param([string]$Version, [switch]$Live)
    if ($Version -eq $script:braveTestInstalled.Tag) {
        $release = $script:braveTestInstalled
    } elseif ($Version -eq $script:braveTestRelease.Tag) {
        $release = $script:braveTestRelease
        if ($script:braveTestStartDuringDownload) { $script:braveTestRunning = $true }
    } else { throw "Unexpected package request for $Version" }
    Read-MatMonkeyPackage -Bytes $release.Bytes -Version $Version -Digest $release.Digest
}

function Assert-BraveTestRejected {
    param([string]$Name, [scriptblock]$Action)
    try { $null = & $Action } catch { return }
    throw "$Name was accepted"
}

function Test-BraveUpdate {
    param(
        [string]$Name, $Release, [string]$Expected,
        [switch]$Dirty, [switch]$Running, [switch]$StartDuringDownload
    )
    $script:braveTestRelease = $Release
    $script:braveTestRunning = [bool]$Running
    $script:braveTestStartDuringDownload = [bool]$StartDuringDownload
    $temp = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
    $namePart = 'matmonkey-test-' + [guid]::NewGuid().ToString('N')
    $root = Join-Path $temp $namePart
    $extension = Join-Path $root 'extension'
    $original = $script:braveTestInstalled.Files.Clone()
    if ($Dirty) { $original['worker.js'] = '// unpublished local changes' }
    $null = New-Item -ItemType Directory -Path $root
    try {
        foreach ($path in $original.Keys) {
            $file = Join-Path $extension $path
            $null = [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($file))
            [IO.File]::WriteAllText($file, $original[$path], [Text.UTF8Encoding]::new($false))
        }
        if ($Expected -eq 'reject') {
            Assert-BraveTestRejected $Name { Update-MatMonkeyExtension -Root $root }
        } else {
            $result = Update-MatMonkeyExtension -Root $root
            if (@($result).Count -ne 1 -or $result -cne $Expected) {
                throw "$Name expected '$Expected', got '$result'"
            }
        }
        if ($StartDuringDownload -and !$script:braveTestRunning) { throw 'Download was never attempted' }
        $expectedFiles = if ($Expected -eq 'updated') { $Release.Files } else { $original }
        if (@(Get-ChildItem -LiteralPath $extension -File -Recurse -Force).Count -ne $expectedFiles.Count) {
            throw "$Name left extra or missing extension files"
        }
        foreach ($path in $expectedFiles.Keys) {
            $file = Join-Path $extension $path
            if ([IO.File]::ReadAllText($file) -cne $expectedFiles[$path]) { throw "$Name failed for $path" }
        }
        Write-Output "PASS $Name"
    } finally {
        $resolved = (Resolve-Path -LiteralPath $root).ProviderPath
        if ($resolved -ne [IO.Path]::Combine($temp, $namePart) -or
            ((Get-Item -LiteralPath $root -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Unexpected fixture directory $resolved"
        }
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}

$script:braveTestInstalled = New-BraveTestRelease '0.1.22-20261218'
$next = New-BraveTestRelease '0.1.24-20261218'
Test-BraveUpdate 'Replaces old and obsolete files' $next 'updated'
Test-BraveUpdate 'Already current' $script:braveTestInstalled 'current'
Test-BraveUpdate 'Refuses a numeric downgrade' (New-BraveTestRelease '0.1.9-20261217') 'older'
Test-BraveUpdate 'Brave already running' $next 'busy' -Running
Test-BraveUpdate 'Brave starts during download' $next 'busy' -StartDuringDownload
Test-BraveUpdate 'Preserves local changes' $next 'reject' -Dirty
Test-BraveUpdate 'Rejects added permissions' (New-BraveTestRelease $next.Tag -NewPermission) 'reject'
Test-BraveUpdate 'Rejects ZIP traversal' (New-BraveTestRelease $next.Tag -Traversal) 'reject'
$tampered = New-BraveTestRelease $next.Tag
$tampered.Digest = 'sha256:' + ('0' * 64)
Test-BraveUpdate 'Rejects a mismatched release digest' $tampered 'reject'
Assert-BraveTestRejected 'Mismatched manifest version' {
    Read-MatMonkeyPackage -Bytes $next.Bytes -Version '0.1.25-20261218' -Digest $next.Digest
}
Write-Output 'PASS Rejects mismatched manifest version'
