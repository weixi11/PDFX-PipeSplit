param([string]$EditorDirectory)
$ErrorActionPreference='Stop'
Set-Location -LiteralPath $PSScriptRoot
& .\build.ps1 -Tests -EditorDirectory $EditorDirectory
$version=(Get-Content version.txt -Raw).Trim()
$release=New-Item -ItemType Directory -Path release -Force
$zip=Join-Path $release.FullName "PipeSplit-v$version-x64.zip"
$files=@('PipeSplit.pvp','PipeSplit.Core.dll','PipeSplit/Interop/PipeSplit.Interop.dll')
Add-Type -AssemblyName System.IO.Compression,System.IO.Compression.FileSystem
$stream=[IO.File]::Open($zip,[IO.FileMode]::Create)
try {
    $archive=New-Object System.IO.Compression.ZipArchive($stream,[IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach($name in $files){
            $file=(Resolve-Path -LiteralPath "dist/$name").Path
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,$file,$name) | Out-Null
        }
    } finally {$archive.Dispose()}
} finally {$stream.Dispose()}
$sha=(Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
"$sha  $(Split-Path $zip -Leaf)" | Set-Content -LiteralPath "$zip.sha256" -Encoding ascii
Write-Output "$zip  $sha"
