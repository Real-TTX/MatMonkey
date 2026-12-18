#requires -Version 7.2
<#
.SYNOPSIS
    Check or update an unpacked MatMonkey release in %LOCALAPPDATA%\MatMonkey\extension.
    No arguments = read-only. Install explicitly opts into per-user scheduled checks.
#>
param([ValidateSet('Check', 'Run', 'Install', 'Uninstall')][string]$Mode = 'Check')

Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.Net.Http

function Get-MatMonkeyVersionNumber([string]$Tag) {
    if ($Tag -cnotmatch '^([0-9]{1,5}\.[0-9]{1,5}\.[0-9]{1,5})-[0-9]{8}\z') {
        throw 'Only stable MatMonkey releases are supported.'
    }
    return [version]$Matches[1]
}

function Get-MatMonkeyResponse([string]$Url, [switch]$Binary) {
    $http = [Net.Http.HttpClient]::new()
    try {
        $http.Timeout = [TimeSpan]::FromSeconds(30)
        $http.MaxResponseContentBufferSize = 8MB
        $http.DefaultRequestHeaders.UserAgent.ParseAdd('MatMonkey-Brave-Updater/1.0')
        $response = $http.GetAsync($Url).GetAwaiter().GetResult()
        $null = $response.EnsureSuccessStatusCode()
        if ($response.RequestMessage.RequestUri.Scheme -ne 'https') { throw 'HTTPS required.' }
        if ($Binary) { return ,$response.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult() }
        return ($response.Content.ReadAsStringAsync().GetAwaiter().GetResult() | ConvertFrom-Json)
    } finally { $http.Dispose() }
}

function Get-MatMonkeyLiveVersion {
    $info = Get-MatMonkeyResponse 'https://monkey.rltx.de/api/health'
    if ($info.app -cne 'matmonkey' -or $info.status -cne 'ok') { throw 'MatMonkey unavailable.' }
    $null = Get-MatMonkeyVersionNumber $info.version
    return $info.version
}

function Get-MatMonkeyHash([byte[]]$Bytes) {
    $sha = [Security.Cryptography.SHA256]::Create()
    try { return [BitConverter]::ToString($sha.ComputeHash($Bytes)).Replace('-', '').ToLowerInvariant() }
    finally { $sha.Dispose() }
}

function Read-MatMonkeyPackage([byte[]]$Bytes, [string]$Version, [string]$Digest) {
    $number = Get-MatMonkeyVersionNumber $Version
    if ($Digest -cne ('sha256:' + (Get-MatMonkeyHash $Bytes))) { throw 'GitHub digest mismatch.' }
    $stream = [IO.MemoryStream]::new($Bytes, $false)
    $archive = $null
    $files = @{}
    $total = 0
    try {
        $archive = [IO.Compression.ZipArchive]::new($stream, [IO.Compression.ZipArchiveMode]::Read)
        if ($archive.Entries.Count -gt 512) { throw 'Too many ZIP entries.' }
        foreach ($entry in $archive.Entries) {
            # Only relative, ordinary files with portable, non-reserved names.
            $name = $entry.FullName
            $total += $entry.Length
            if ($total -gt 16MB -or $name.Length -gt 150 -or $files.ContainsKey($name) -or
                $name -cnotmatch '^(?:[a-zA-Z0-9_-]+/)*[a-zA-Z0-9_-][a-zA-Z0-9._-]*\.(?:js|json|css|html|png|svg|md)\z' -or
                $name -match '(^|/)(con|prn|aux|nul|com\d|lpt\d)(\.|/)' -or
                (($entry.ExternalAttributes -shr 16) -band 0xf000) -notin 0,0x8000) {
                throw 'Unexpected extension ZIP entry.'
            }
            $file = [byte[]]::new($entry.Length)
            $inputStream = $entry.Open()
            try {
                $offset = 0
                while ($offset -lt $file.Length) {
                    $read = $inputStream.Read($file, $offset, $file.Length - $offset)
                    if ($read -eq 0) { throw 'Truncated ZIP entry.' }
                    $offset += $read
                }
                if ($inputStream.ReadByte() -ne -1) { throw 'Invalid ZIP entry size.' }
            } finally { $inputStream.Dispose() }
            $files[$name] = $file
        }
    } finally {
        if ($archive) { $archive.Dispose() }
        $stream.Dispose()
    }
    $manifest = [Text.Encoding]::UTF8.GetString($files['manifest.json']) | ConvertFrom-Json
    if ($manifest.name -cne 'MatMonkey' -or $manifest.manifest_version -ne 3 -or
        $manifest.version_name -cne $Version -or $manifest.version -cne $number.ToString() -or
        !$files['worker.js'] -or !$files['popup.html']) { throw 'Unexpected extension manifest.' }
    # Fail closed on changes to permissions, host rules or any other functional field.
    $policy = $manifest | Select-Object -Property * -ExcludeProperty version,version_name,description |
        ConvertTo-Json -Compress -Depth 30
    return [pscustomobject]@{ Files = $files; Policy = $policy }
}

function Get-MatMonkeyPackage([string]$Version, [switch]$Live) {
    $null = Get-MatMonkeyVersionNumber $Version
    $release = Get-MatMonkeyResponse "https://api.github.com/repos/Real-TTX/MatMonkey/releases/tags/$Version"
    $asset = @($release.assets | Where-Object name -CEQ 'MatMonkey.zip')
    if ($release.tag_name -cne $Version -or $release.draft -or $release.prerelease -or
        $asset.Count -ne 1 -or $asset[0].digest -cnotmatch '^sha256:[0-9a-f]{64}$') {
        throw 'Missing stable GitHub release or digest.'
    }
    $url = if ($Live) { 'https://monkey.rltx.de/MatMonkey.zip' }
           else { "https://github.com/Real-TTX/MatMonkey/releases/download/$Version/MatMonkey.zip" }
    $bytes = Get-MatMonkeyResponse $url -Binary
    return Read-MatMonkeyPackage -Bytes $bytes -Version $Version -Digest $asset[0].digest
}

function Assert-MatMonkeyPath([string]$Path) {
    if ([IO.File]::GetAttributes($Path) -band [IO.FileAttributes]::ReparsePoint) {
        throw 'Links in MatMonkey installation are not supported.'
    }
}

function Assert-MatMonkeyFiles([string]$Directory, $Package) {
    Assert-MatMonkeyPath $Directory
    $pending = [Collections.Generic.Stack[string]]::new()
    $pending.Push($Directory)
    $count = 0
    while ($pending.Count) {
        foreach ($item in Get-ChildItem -LiteralPath $pending.Pop() -Force -ErrorAction Stop) {
            Assert-MatMonkeyPath $item.FullName
            if ($item.PSIsContainer) {
                $pending.Push($item.FullName)
                continue
            }
            $key = $item.FullName.Substring($Directory.Length + 1).Replace('\', '/')
            $expected = $Package.Files[$key]
            if ($null -eq $expected -or $item.Length -ne $expected.Length -or
                (Get-FileHash -LiteralPath $item.FullName -Algorithm SHA256).Hash -ne (Get-MatMonkeyHash $expected)) {
                throw "Unexpected or modified file: $key"
            }
            $count++
        }
    }
    if ($count -ne $Package.Files.Count) { throw 'Incomplete installation.' }
}

function Test-MatMonkeyBraveRunning {
    return [Diagnostics.Process]::GetProcessesByName('brave').Length -gt 0
}

function Update-MatMonkeyExtension([string]$Root, [switch]$CheckOnly) {
    $ErrorActionPreference = 'Stop'
    if (!$CheckOnly -and (Test-MatMonkeyBraveRunning)) { return 'busy' }
    $root = (Get-Item -LiteralPath $Root -Force).FullName
    $directory = Join-Path $root 'extension'
    $manifestPath = Join-Path $directory 'manifest.json'
    foreach ($path in $root, $directory, $manifestPath) { Assert-MatMonkeyPath $path }
    $installed = ([IO.File]::ReadAllText($manifestPath) | ConvertFrom-Json).version_name
    $number = Get-MatMonkeyVersionNumber $installed
    $live = Get-MatMonkeyLiveVersion
    $next = Get-MatMonkeyVersionNumber $live
    if ($next -lt $number) { return 'older' }
    if ($next -eq $number) {
        if ($installed -cne $live) { throw 'Ambiguous release tag.' }
        if ($CheckOnly) { Assert-MatMonkeyFiles $directory (Get-MatMonkeyPackage $live -Live) }
        return 'current'
    }
    $original = Get-MatMonkeyPackage $installed
    $release = Get-MatMonkeyPackage $live -Live
    if ($original.Policy -cne $release.Policy) { throw 'Manifest changed. Review manually.' }
    Assert-MatMonkeyFiles $directory $original
    if ($CheckOnly) { return 'available' }
    if (Test-MatMonkeyBraveRunning) { return 'busy' }

    $id = [guid]::NewGuid().ToString('N')
    $stage = Join-Path $root "staging-$id"
    $backup = Join-Path $root "extension-before-$live-$id"
    $null = New-Item -ItemType Directory -Path $stage
    try {
        foreach ($key in $release.Files.Keys) {
            $path = Join-Path $stage $key
            $null = [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path))
            [IO.File]::WriteAllBytes($path, $release.Files[$key])
        }
        Assert-MatMonkeyFiles $stage $release
        if ((Get-MatMonkeyLiveVersion) -cne $live) { throw 'Server version changed during update.' }
        Assert-MatMonkeyFiles $directory $original
        if (Test-MatMonkeyBraveRunning) { return 'busy' }
        # Keep the original in a sibling backup. Never replace the browser profile.
        [IO.Directory]::Move($directory, $backup)
        try { [IO.Directory]::Move($stage, $directory) }
        catch {
            [IO.Directory]::Move($backup, $directory)
            throw
        }
        return 'updated'
    } finally {
        if (Test-Path -LiteralPath $stage) {
            $resolved = (Resolve-Path -LiteralPath $stage).ProviderPath
            Assert-MatMonkeyPath $resolved
            if ($resolved -ceq [IO.Path]::Combine($root, "staging-$id")) {
                Remove-Item -LiteralPath $resolved -Recurse -Force
            }
        }
    }
}

if ($MyInvocation.InvocationName -eq '.') { return }
$ErrorActionPreference = 'Stop'
if ($env:OS -ne 'Windows_NT') { throw 'Windows is required.' }
$base = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'MatMonkey'
if ($Mode -eq 'Check') {
    Update-MatMonkeyExtension -Root $base -CheckOnly
    return
}
if ($Mode -eq 'Run') {
    Update-MatMonkeyExtension -Root $base
    return
}

$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$taskName = 'MatMonkey-Brave-' + $identity.User.Value
$target = Join-Path $base 'Update-MatMonkeyBrave.ps1'
$shell = Join-Path $PSHOME 'pwsh.exe'
$arguments = '-NoProfile -NonInteractive -WindowStyle Hidden -File "' + $target + '" -Mode Run'
$existing = Get-ScheduledTask -TaskPath '\' | Where-Object TaskName -EQ $taskName
if ($existing -and (@($existing.Actions).Count -ne 1 -or (Split-Path -Leaf $existing.Actions[0].Execute) -ne 'pwsh.exe' -or
    $existing.Actions[0].Arguments -cne $arguments)) { throw 'Unexpected task with this name.' }
if ($Mode -eq 'Uninstall') {
    if ($existing) { Unregister-ScheduledTask -TaskPath '\' -TaskName $taskName -Confirm:$false }
    return
}

if (!(Test-Path -LiteralPath $shell -PathType Leaf) -or $shell -match '\\WindowsApps\\[^\\]+_[^\\]+\\') {
    throw 'Install from a stable PowerShell 7 installation, not an app-specific copy.'
}
if ((Update-MatMonkeyExtension -Root $base -CheckOnly) -notin 'current', 'available') {
    throw 'Check the installed release and server version before enabling updates.'
}
if (Test-Path -LiteralPath $target) {
    Assert-MatMonkeyPath $target
    if ((Get-FileHash -LiteralPath $target).Hash -ne (Get-FileHash -LiteralPath $PSCommandPath).Hash) {
        throw 'A different updater already exists. Review it before replacing it.'
    }
} else { [IO.File]::Copy($PSCommandPath, $target, $false) }
if (!$existing) {
    $principal = New-ScheduledTaskPrincipal -UserId $identity.Name -LogonType Interactive -RunLevel Limited
    $action = New-ScheduledTaskAction -Execute $shell -Argument $arguments
    $trigger = New-ScheduledTaskTrigger -Once -At (Get-Date).AddMinutes(1) -RepetitionInterval (New-TimeSpan -Minutes 15)
    $settings = New-ScheduledTaskSettingsSet -MultipleInstances IgnoreNew -ExecutionTimeLimit (New-TimeSpan -Minutes 5) -StartWhenAvailable
    $description = 'Updates the unpacked MatMonkey extension from verified stable releases when Brave is closed.'
    Register-ScheduledTask -TaskName $taskName -TaskPath '\' -Principal $principal -Action $action -Trigger $trigger -Settings $settings -Description $description
}
