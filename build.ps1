param([string]$EditorDirectory, [switch]$HostTests, [switch]$Tests)
$ErrorActionPreference='Stop'
Set-Location -LiteralPath $PSScriptRoot
if (!$EditorDirectory) { $EditorDirectory='../App/PDF-XChange/PDF Editor' }
$framework="$env:windir\Microsoft.NET\Framework64\v4.0.30319"
$core=(Resolve-Path -LiteralPath "$EditorDirectory/PXCEditorCore.x64.dll").Path
if($HostTests){$out="$PSScriptRoot\obj\probe"}else{$out="$PSScriptRoot\dist"}
$interop="$out\PipeSplit\Interop"
New-Item -Type Directory -Path obj,$interop -Force | Out-Null
function Invoke-Compiler {
    & "$framework\csc.exe" /utf8output /nologo /codepage:65001 /platform:x64 /optimize+ @args
    if($LASTEXITCODE){ throw 'Compilation failed' }
}
Invoke-Compiler /out:obj\Extract.exe tools\Interop.cs
& .\obj\Extract.exe $core $interop
if($LASTEXITCODE){throw 'SDK import failed'}
Invoke-Compiler /target:winexe /out:obj\UpdateWorker.exe /r:System.IO.Compression.dll /r:System.Windows.Forms.dll tools\UpdateWorker.cs src\UpdatePackage.cs
$sources=@(Get-ChildItem src -Filter *.cs | ForEach-Object FullName)
if($HostTests){$sources+=@('/define:HOSTTEST','tests\HostTests.cs')}
$refs=@('/resource:obj\UpdateWorker.exe,UpdateWorker.exe','/r:System.IO.Compression.dll','/r:System.Web.Extensions.dll',"/r:$interop\PipeSplit.Interop.dll",'/r:System.Windows.Forms.dll','/r:System.Drawing.dll' )

Invoke-Compiler /target:library "/out:$out\PipeSplit.Core.dll" @refs @sources
& "$framework\ilasm.exe" /nologo /quiet /dll /x64 /PE64 "/output:$out\PipeSplit.pvp" tools\Bootstrap.il
if($LASTEXITCODE){throw 'Bootstrap failed'}

if($Tests){
    Copy-Item -LiteralPath "$interop\PipeSplit.Interop.dll" -Destination obj -Force
    Invoke-Compiler /target:exe /out:obj\NativeTests.exe @refs @sources tests\Native.cs
    & .\obj\NativeTests.exe
    if($LASTEXITCODE){throw 'Native tests failed'}
    Invoke-Compiler /target:exe /out:obj\UpdateTests.exe @refs @sources tests\UpdateTests.cs
    & .\obj\UpdateTests.exe
    if($LASTEXITCODE){throw 'Update tests failed'}

}
