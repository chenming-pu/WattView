# Offline harness. Compiles the policy, UI drawing and snapshot logic with fake hardware only.
$ErrorActionPreference='Stop'
$dir=Join-Path (Get-Location) ('Offline-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $dir | Out-Null
$utf8=New-Object System.Text.UTF8Encoding($true)
$power=[IO.File]::ReadAllText((Join-Path $PSScriptRoot 'Power.cs'))
$power=$power.Substring(0,$power.IndexOf('internal static class Power {'))+"}"
$power=$power.Replace('Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"BedroomNight")','AppDomain.CurrentDomain.BaseDirectory')
$power=$power.Remove($power.IndexOf('    internal static Process Spawn'),$power.IndexOf('    internal static void Run')-$power.IndexOf('    internal static Process Spawn'))
$policy=[IO.File]::ReadAllText((Join-Path $PSScriptRoot 'Night.cs'))
$policy=$policy.Substring(0,$policy.IndexOf('internal sealed class Engine'))+"}"
$face=[IO.File]::ReadAllText((Join-Path $PSScriptRoot 'Face.cs'))
$test=[IO.File]::ReadAllText((Join-Path $PSScriptRoot 'Offline.txt'))
if (($power+$policy+$face+$test) -match 'DllImport|Process.Start|LocalApplicationData|Application.Run|PowerSetActiveScheme|\.Show\(') {throw 'Check offline test isolation.'}
foreach($entry in @{Policy=$policy;Snapshot=$power;Face=$face;Offline=$test}.GetEnumerator()){
    [IO.File]::WriteAllText((Join-Path $dir ($entry.Key+'.cs')),$entry.Value,$utf8)
}
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
& $compiler /nologo /target:exe /platform:x64 /codepage:65001 /optimize+ /r:System.Web.Extensions.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll "/out:$dir\Offline.exe" "$dir\*.cs"
if($LASTEXITCODE -ne 0){throw 'Compile failed'}
& "$dir\Offline.exe"
if($LASTEXITCODE -ne 0){throw 'Offline tests failed'}
Write-Output $dir
