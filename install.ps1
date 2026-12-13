param([Parameter(Mandatory=$true)][string]$EditorDirectory,[string]$Source="$PSScriptRoot\dist")
$ErrorActionPreference='Stop'
$editor=(Resolve-Path -LiteralPath $EditorDirectory).Path
if(!(Test-Path -LiteralPath "$editor\PXCEditor.exe") -and !(Test-Path -LiteralPath "$editor\PDFXEdit.exe")){
    throw 'Select the x64 editor directory.'
}
function Assert-EditorClosed {
    foreach($p in (Get-Process PXCEditor,PDFXEdit -ErrorAction SilentlyContinue)){
        if(!$p.Path -or (Split-Path $p.Path -Parent) -eq $editor){throw 'Please save and close the editor first.'}
    }
}
Assert-EditorClosed
$target=(Resolve-Path -LiteralPath "$editor\Plugins.x64").Path
$source=(Resolve-Path -LiteralPath $Source).Path
if($target -eq $source){throw 'Use a separate installation source.'}
$files=@('PipeSplit\Interop\PipeSplit.Interop.dll','PipeSplit.Core.dll','PipeSplit.pvp')
$hashes=@{}
foreach($name in $files){$hashes[$name]=(Get-FileHash -LiteralPath "$source\$name" -Algorithm SHA256).Hash}
$stamp=(Get-Date -Format 'yyyyMMdd-HHmmss')+'-'+[guid]::NewGuid().ToString('N').Substring(0,8)
$backup=Join-Path $editor "PipeSplit-backups\$stamp"
$old=@()
foreach($name in $files){
    if(Test-Path -LiteralPath "$target\$name"){
        [IO.Directory]::CreateDirectory((Split-Path "$backup\$name" -Parent))|Out-Null
        Copy-Item -LiteralPath "$target\$name" -Destination "$backup\$name"
        $old+=$name
    }
}
if($old.Count){Write-Output "Backup $backup"}
[IO.Directory]::CreateDirectory("$target\PipeSplit\Interop")|Out-Null
Assert-EditorClosed
$changed=@()
try {
    foreach($name in $files){
        $changed+=$name
        Copy-Item -LiteralPath "$source\$name" -Destination "$target\$name" -Force
        if((Get-FileHash -LiteralPath "$target\$name" -Algorithm SHA256).Hash -ne $hashes[$name]){
            throw "SHA256 mismatch $name"
        }
        Write-Output "Verified $name"
    }
} catch {
    foreach($name in $changed){
        if($name -in $old){Copy-Item -LiteralPath "$backup\$name" -Destination "$target\$name" -Force}
        elseif(Test-Path -LiteralPath "$target\$name"){Remove-Item -LiteralPath "$target\$name"}
    }
    throw
}
