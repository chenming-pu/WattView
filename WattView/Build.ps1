param([switch]$Test,[switch]$Stage)
$ErrorActionPreference = 'Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
    $fx = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319'
    $compiler = Join-Path $fx 'csc.exe'
    New-Item -ItemType Directory -Path 'out' -Force | Out-Null
    # The tray and executable share the same embedded, multi-size bolt.
    Add-Type -AssemblyName System.Drawing
    $images = @()
    foreach ($size in 16,24,32,48,64,128,256) {
        $bitmap = [Drawing.Bitmap]::new($size,$size)
        $g = [Drawing.Graphics]::FromImage($bitmap)
        $g.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $g.ScaleTransform($size/64.0,$size/64.0)
        $bg = [Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(88,229,187))
        $fg = [Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(13,39,48))
        $path = [Drawing.Drawing2D.GraphicsPath]::new()
        $path.AddArc(1,1,28,28,180,90)
        $path.AddArc(35,1,28,28,270,90)
        $path.AddArc(35,35,28,28,0,90)
        $path.AddArc(1,35,28,28,90,90)
        $path.CloseFigure()
        $g.FillPath($bg,$path)
        $g.FillPolygon($fg,[Drawing.Point[]]@('39,7','14,36','28,36','23,57','50,26','35,26'))
        $stream = [IO.MemoryStream]::new()
        $bitmap.Save($stream,[Drawing.Imaging.ImageFormat]::Png)
        $images += [pscustomobject]@{Size=$size;Data=$stream.ToArray()}
        $stream.Dispose(); $path.Dispose(); $fg.Dispose(); $bg.Dispose(); $g.Dispose(); $bitmap.Dispose()
    }
    $writer = [IO.BinaryWriter]::new([IO.File]::Create((Join-Path $PSScriptRoot 'out\WattView.ico')))
    try {
        $writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$images.Count)
        $offset = 6+16*$images.Count
        foreach ($item in $images) {
            $writer.Write([byte]($item.Size%256)); $writer.Write([byte]($item.Size%256))
            $writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]32)
            $writer.Write([int]$item.Data.Length); $writer.Write([int]$offset)
            $offset += $item.Data.Length
        }
        foreach ($item in $images) { $writer.Write([byte[]]$item.Data) }
    } finally { $writer.Dispose() }
    $common = @('/nologo','/codepage:65001','/optimize+','/platform:x64','/warn:4','/r:System.Web.Extensions.dll',
        '/r:System.Drawing.dll','/r:System.Windows.Forms.dll','/r:System.Xaml.dll',"/r:$fx\WPF\WindowsBase.dll",
        "/r:$fx\WPF\PresentationCore.dll","/r:$fx\WPF\PresentationFramework.dll",'/resource:Window.xaml,Window.xaml',
        '/win32icon:out\WattView.ico','/r:System.Management.dll','Sensors.cs','DiskMeter.cs','Usage.cs','Panel.cs')
    $output = if ($Stage) { 'out\WattView.exe' } else { 'WattView.exe' }
    & $compiler /target:winexe "/out:$output" @common App.cs
    if ($LASTEXITCODE) { throw 'WattView build failed' }
    if ($Test) {
        & $compiler /target:exe /out:out\Tests.exe @common Tests.cs
        if ($LASTEXITCODE) { throw 'Test build failed' }
        & .\out\Tests.exe
        if ($LASTEXITCODE) { throw 'Tests failed' }
        & $compiler /nologo /target:exe /platform:x64 /optimize+ /codepage:65001 /out:out\Probe.exe /r:System.Web.Extensions.dll /r:System.Management.dll Sensors.cs DiskMeter.cs Probe.cs
        if ($LASTEXITCODE) { throw 'Probe build failed' }
    }
} finally { Pop-Location }
