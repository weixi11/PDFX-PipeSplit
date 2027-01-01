$ErrorActionPreference='Stop'
Set-Location (Split-Path $PSScriptRoot -Parent)
$base=(Resolve-Path 'obj/host').Path
$exe=Join-Path $base PXCEditor.exe
if(Get-Process PXCEditor,PDFXEdit -ErrorAction SilentlyContinue){throw 'Close all editors before testing.'}
& .\build.ps1 -HostTests -EditorDirectory $base
python tests/fixture.py
if($LASTEXITCODE){throw 'Fixture failed'}
Copy-Item -Path obj/probe/* -Destination "$base\Plugins.x64" -Recurse -Force
$env:PIPESPLIT_DATA_DIR="$pwd\obj\smoke-$([DateTime]::Now.Ticks)"
$isolated=$env:PIPESPLIT_DATA_DIR
$env:CLICKCIRCLE_DATA_DIR="$isolated\cc"
New-Item -ItemType Directory -Path $env:CLICKCIRCLE_DATA_DIR -Force | Out-Null
'<CircleStampSettings><Style><Enabled>true</Enabled><MeasureOnly>false</MeasureOnly><BorderWidthPt>4</BorderWidthPt></Style></CircleStampSettings>' |
    Set-Content -LiteralPath "$env:CLICKCIRCLE_DATA_DIR\settings.xml" -Encoding UTF8
$env:AIANNOTATION_DATA_DIR="$isolated\ai"
$env:PIPETRACE_DATA_DIR="$isolated\PIPETRACE"
$env:PRECISESELECT_DATA_DIR="$isolated\PRECISESELECT"
$env:PIPESPLIT_FIXTURE="$pwd\obj\pipe-fixture.pdf"
$log="$env:PIPESPLIT_DATA_DIR\logs\plugin.log"
$proc=Start-Process -FilePath $exe -WorkingDirectory $base -ArgumentList ('"'+$env:PIPESPLIT_FIXTURE+'"') -WindowStyle Hidden -PassThru
try{
  $end=(Get-Date).AddSeconds(17)
  do{
    Start-Sleep -Milliseconds 350
    if(Test-Path $log){$lines=Get-Content -LiteralPath $log -Encoding UTF8}
  }while((Get-Date) -lt $end -and !$proc.HasExited -and !($lines -match 'END OK|FAILED'))
  $lines
  if(!($lines -match 'END OK')){throw 'Test failed'}
  python tests/verify.py
  if($LASTEXITCODE){throw "PDF validation failed"}
}finally{
  $proc.Refresh()
  if(!$proc.HasExited -and $proc.Path -eq $exe -and $proc.MainWindowTitle -like 'pipe-fixture*'){
    if(!$proc.CloseMainWindow() -or !$proc.WaitForExit(5000)){throw 'Check isolated editor.'}
  }
}
