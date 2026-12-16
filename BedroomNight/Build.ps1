# Build with the Windows .NET Framework compiler. Destination is the current directory.
$ErrorActionPreference='Stop'
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$filename=([string][char]0x5047)+[char]0x7761+[char]0x7720+'.exe'
$exe=Join-Path (Get-Location) $filename
if(Test-Path -LiteralPath $exe){throw 'Build in an empty output directory.'}
& $compiler /nologo /target:winexe /platform:x64 /codepage:65001 /optimize+ /warn:4 /r:System.Web.Extensions.dll /r:Microsoft.CSharp.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll "/win32icon:$PSScriptRoot\Moon.ico" "/out:$exe" "$PSScriptRoot\*.cs"
if($LASTEXITCODE -ne 0){throw 'Compile failed.'}
Get-FileHash -LiteralPath $exe
