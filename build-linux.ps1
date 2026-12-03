#Requires -Version 7.4
# SPDX-License-Identifier: Apache-2.0
[CmdletBinding()]
param(
    [ValidateSet('All', 'Standard', 'CentOS7')]
    [string]$Target = 'All',
    [string]$OutputPath = "$PSScriptRoot/release",
    [string]$DotnetPath = 'dotnet',
    [string]$SevenZipPath = '7z',
    [string]$RpmDirectory
)

$ErrorActionPreference = 'Stop'
$linuxPath = Join-Path $PSScriptRoot 'server/linux'
$serverName = 'LaoQin.ProgressManager.Server'
$systemLoader = '/lib64/ld-linux-x86-64.so.2'
$privateLoader = './runtime/ld.so'

function Assert-Sha256($Path, $Expected) {
    $actual = (Get-FileHash -Algorithm SHA256 -LiteralPath $Path).Hash
    if ($actual -ine $Expected) { throw "SHA-256 mismatch: $Path" }
}

function Set-LinuxInterpreter($Path, [switch]$UsePrivateLoader) {
    $file = [IO.File]::Open($Path, 'Open', 'ReadWrite', 'None')
    try {
        $reader = [IO.BinaryReader]::new($file)
        if ($reader.ReadUInt32() -ne 0x464c457f -or $reader.ReadByte() -ne 2 -or $reader.ReadByte() -ne 1) {
            throw 'Expected a little-endian ELF64 application host.'
        }
        $file.Position = 18
        if ($reader.ReadUInt16() -ne 62) { throw 'Expected an x86-64 application host.' }
        $file.Position = 32
        $headerOffset = $reader.ReadUInt64()
        $file.Position = 54
        $headerSize = $reader.ReadUInt16()
        $headerCount = $reader.ReadUInt16()
        if ($headerSize -lt 56 -or $headerOffset + $headerSize * $headerCount -gt $file.Length) {
            throw 'Invalid ELF program header table.'
        }

        $interpreter = $null
        for ($index = 0; $index -lt $headerCount; $index++) {
            $entry = $headerOffset + $headerSize * $index
            $file.Position = $entry
            if ($reader.ReadUInt32() -ne 3) { continue }
            if ($null -ne $interpreter) { throw 'Multiple ELF interpreters.' }
            $file.Position = $entry + 8
            $offset = $reader.ReadUInt64()
            $file.Position = $entry + 32
            $size = $reader.ReadUInt64()
            $interpreter = @{ Offset = $offset; Size = $size }
        }
        if ($null -eq $interpreter -or $interpreter.Size -ne $systemLoader.Length + 1 -or
            $interpreter.Offset + $interpreter.Size -gt $file.Length) {
            throw 'The ELF interpreter field changed. Revalidate the Linux application host.'
        }
        $file.Position = $interpreter.Offset
        $original = $reader.ReadBytes([int]$interpreter.Size)
        $expected = [Text.Encoding]::ASCII.GetBytes($systemLoader + [char]0)
        if (-not [Linq.Enumerable]::SequenceEqual[byte]($original, $expected)) {
            throw 'The ELF interpreter changed. Revalidate the Linux application host.'
        }
        if ($UsePrivateLoader) {
            # 原位修改加载器路径，保留单文件包内的偏移量。
            $field = [byte[]]::new($original.Length)
            [Text.Encoding]::ASCII.GetBytes($privateLoader).CopyTo($field, 0)
            $file.Position = $interpreter.Offset
            $file.Write($field, 0, $field.Length)
        }
    } finally { $file.Dispose() }
}

function Get-CentosRuntime($WorkPath, $SevenZip) {
    $lockPath = Join-Path $linuxPath 'centos7'
    $sourcesPath = Join-Path $lockPath 'sources.tsv'
    $packages = Import-Csv -LiteralPath $sourcesPath -Delimiter "`t"
    $files = Import-Csv -LiteralPath (Join-Path $lockPath 'files.tsv') -Delimiter "`t"
    $runtimePath = Join-Path $WorkPath 'runtime'
    $results = [ordered]@{}
    $checksums = [Collections.Generic.List[string]]::new()

    foreach ($package in $packages) {
        $rpmName = $package.'Binary RPM'
        if ($RpmDirectory) {
            $rpm = Join-Path $RpmDirectory $rpmName
        } else {
            $rpm = Join-Path $WorkPath $rpmName
            Invoke-WebRequest -Uri $package.'Binary RPM URL' -OutFile $rpm -TimeoutSec 90
        }
        Assert-Sha256 $rpm $package.'Binary RPM SHA256'
        $cpio = Join-Path $WorkPath "$($package.Package).cpio"
        & $SevenZip x -so -- $rpm > $cpio
        if ($LASTEXITCODE -ne 0) { throw "Could not extract RPM payload: $rpmName" }

        foreach ($file in $files.Where({ $_.Package -ceq $package.Package })) {
            $relative = $file.Target
            if ($relative -notmatch '^[a-zA-Z0-9_.+-]+(/[a-zA-Z0-9_.+-]+)*$' -or
                $relative -match '(^|/)\.{1,2}(/|$)' -or $results.Contains("runtime/$relative")) {
                throw "Invalid or duplicate runtime file: $relative"
            }
            $path = Join-Path $runtimePath $relative
            [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path)) | Out-Null
            & $SevenZip x -so -spd -- $cpio $file.Member > $path
            if ($LASTEXITCODE -ne 0) { throw "Could not extract $($file.Member) from $rpmName" }
            Assert-Sha256 $path $file.SHA256
            $results.Add("runtime/$relative", $path)
            $checksums.Add("$($file.SHA256)  $relative")
        }
    }
    if ($results.Count -ne $files.Count -or -not $results.Contains('runtime/ld.so')) {
        throw 'Incomplete CentOS 7 runtime file list.'
    }

    $results.Add('runtime/licenses/sources.tsv', $sourcesPath)
    $results.Add('runtime/licenses/README.txt', (Join-Path $lockPath 'licenses-readme.txt'))
    foreach ($relative in 'licenses/sources.tsv', 'licenses/README.txt') {
        $hash = (Get-FileHash -Algorithm SHA256 -LiteralPath $results["runtime/$relative"]).Hash.ToLowerInvariant()
        $checksums.Add("$hash  $relative")
    }
    $sumPath = Join-Path $runtimePath 'SHA256SUMS'
    [IO.File]::WriteAllText($sumPath, (($checksums | Sort-Object) -join "`n") + "`n")
    $results.Add('runtime/SHA256SUMS', $sumPath)
    return $results
}

function Write-LinuxArchive($Path, [Collections.IDictionary]$Files) {
    $temporary = "$Path.$([Guid]::NewGuid().ToString('N')).tmp"
    $modes = @{}
    try {
        $stream = [IO.File]::Open($temporary, 'CreateNew', 'Write', 'None')
        try {
            $gzip = [IO.Compression.GZipStream]::new($stream, [IO.Compression.CompressionLevel]::Optimal, $true)
            try {
                $writer = [System.Formats.Tar.TarWriter]::new($gzip, [System.Formats.Tar.TarEntryFormat]::Ustar, $true)
                try {
                    foreach ($file in $Files.GetEnumerator()) {
                        $name = $file.Key
                        $mode = switch ($name) {
                            { $_ -in $serverName, 'start.sh', 'stop.sh', 'runtime/ld.so', 'runtime/ld-linux-x86-64.so.2' } { 493; break }
                            'appsettings.json' { 384; break }
                            default { 420 }
                        }
                        $modes[$name] = $mode
                        $entry = [System.Formats.Tar.UstarTarEntry]::new([System.Formats.Tar.TarEntryType]::RegularFile, $name)
                        $entry.Mode = [IO.UnixFileMode]$mode
                        $entry.ModificationTime = [DateTimeOffset]::UnixEpoch
                        $entry.DataStream = [IO.File]::OpenRead($file.Value)
                        try { $writer.WriteEntry($entry) } finally { $entry.DataStream.Dispose() }
                    }
                } finally { $writer.Dispose() }
            } finally { $gzip.Dispose() }
        } finally { $stream.Dispose() }

        # 核对归档内容和权限后，再替换同名发布包。
        $stream = [IO.File]::OpenRead($temporary)
        try {
            $gzip = [IO.Compression.GZipStream]::new($stream, [IO.Compression.CompressionMode]::Decompress, $true)
            try {
                $reader = [System.Formats.Tar.TarReader]::new($gzip, $true)
                try {
                    while ($entry = $reader.GetNextEntry()) {
                        $name = $entry.Name
                        if (-not $modes.ContainsKey($name) -or [int]$entry.Mode -ne $modes[$name]) {
                            throw "Unexpected archive member or mode: $name"
                        }
                        $hash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($entry.DataStream))
                        Assert-Sha256 $Files[$name] $hash
                        $modes.Remove($name)
                    }
                    if ($modes.Count) { throw 'The archive is missing required files.' }
                } finally { $reader.Dispose() }
            } finally { $gzip.Dispose() }
        } finally { $stream.Dispose() }

        [IO.File]::Move($temporary, $Path, $true)
        Get-FileHash -Algorithm SHA256 -LiteralPath $Path
    } finally { [IO.File]::Delete($temporary) }
}

$destination = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputPath)
if ($Target -ne 'Standard') {
    $sevenZip = Get-Command -Name $SevenZipPath -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $sevenZip -and $IsWindows -and -not $PSBoundParameters.ContainsKey('SevenZipPath')) {
        $sevenZip = Get-Command -Name (Join-Path $env:ProgramFiles '7-Zip/7z.exe') -CommandType Application -ErrorAction SilentlyContinue
    }
    if (-not $sevenZip) { throw 'CentOS 7 packaging requires 7-Zip. Supply -SevenZipPath if 7z is outside PATH.' }
}
$work = [IO.Directory]::CreateTempSubdirectory('laoqin-linux-package-')
try {
    if ($Target -ne 'Standard') { $runtime = Get-CentosRuntime $work.FullName $sevenZip.Source }
    $publishPath = Join-Path $work.FullName 'publish'
    $artifactsPath = Join-Path $work.FullName 'artifacts'
    $project = Join-Path $PSScriptRoot "server/$serverName.csproj"
    & $DotnetPath publish $project -c Release -r linux-x64 --self-contained true `
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:EnableDefaultContentItems=false `
        --artifacts-path $artifactsPath -o $publishPath
    if ($LASTEXITCODE -ne 0) { throw 'Linux server publish failed.' }

    $binary = Join-Path $publishPath $serverName
    Set-LinuxInterpreter $binary
    $files = [ordered]@{
        $serverName = $binary
        'appsettings.json' = Join-Path $PSScriptRoot 'server/appsettings.example.json'
        'start.sh' = Join-Path $linuxPath 'start.sh'
        'stop.sh' = Join-Path $linuxPath 'stop.sh'
    }
    foreach ($script in 'start.sh', 'stop.sh') {
        $bytes = [IO.File]::ReadAllBytes($files[$script])
        if ($bytes[0] -ne 35 -or $bytes[1] -ne 33 -or $bytes -contains [byte]13) {
            throw "$script must begin with a shebang and use LF line endings."
        }
    }
    [IO.Directory]::CreateDirectory($destination) | Out-Null
    if ($Target -ne 'CentOS7') {
        Write-LinuxArchive (Join-Path $destination 'LaoQinTeamServer-linux-x64-scripts.tar.gz') $files
    }
    if ($Target -ne 'Standard') {
        Set-LinuxInterpreter $binary -UsePrivateLoader
        foreach ($entry in $runtime.GetEnumerator()) { $files.Add($entry.Key, $entry.Value) }
        Write-LinuxArchive (Join-Path $destination 'LaoQinTeamServer-centos7-x64.tar.gz') $files
    }
} finally {
    $resolved = (Resolve-Path -LiteralPath $work.FullName).ProviderPath
    $item = Get-Item -LiteralPath $resolved -Force
    if ($resolved -ne $work.FullName -or -not $work.Name.StartsWith('laoqin-linux-package-') -or
        ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "Unexpected temporary build directory: $resolved"
    }
    Remove-Item -LiteralPath $resolved -Recurse -Force
}
