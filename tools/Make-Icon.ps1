# Rebuild the launcher icon from the same compass outline used in App.xaml.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$sizes = @(16,24,32,48,64,128,256)
$chunks = [System.Collections.Generic.List[byte[]]]::new()
$ink = [Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(98,228,203))
$sky = [Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(15,35,49))
try {
    foreach ($size in $sizes) {
        $bmp=[Drawing.Bitmap]::new($size,$size)
        $canvas=[Drawing.Graphics]::FromImage($bmp)
        $data=[IO.MemoryStream]::new()
        try {
            $canvas.SmoothingMode=[Drawing.Drawing2D.SmoothingMode]::AntiAlias
            $canvas.ScaleTransform($size/64.0,$size/64.0)
            $canvas.FillEllipse($sky,0,0,64,64)
            $canvas.FillPolygon($ink,[Drawing.Point[]]@([Drawing.Point]::new(32,9),[Drawing.Point]::new(54,50),
                [Drawing.Point]::new(32,38),[Drawing.Point]::new(10,50)))
            $canvas.FillPolygon($sky,[Drawing.Point[]]@([Drawing.Point]::new(32,23),[Drawing.Point]::new(38,34),
                [Drawing.Point]::new(32,31),[Drawing.Point]::new(26,34)))
            $bmp.Save($data,[Drawing.Imaging.ImageFormat]::Png)
            $chunks.Add($data.ToArray())
        } finally { $canvas.Dispose(); $bmp.Dispose(); $data.Dispose() }
    }
    $writer=[IO.BinaryWriter]::new([IO.File]::Create((Join-Path $PSScriptRoot '../src/Desktop/Compass.ico')))
    try {
        $writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$sizes.Count)
        $offset=6+16*$sizes.Count
        for ($i=0; $i -lt $sizes.Count; $i++) {
            $writer.Write([byte]($sizes[$i]%256)); $writer.Write([byte]($sizes[$i]%256))
            $writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]32)
            $writer.Write([uint32]$chunks[$i].Length); $writer.Write([uint32]$offset)
            $offset+=$chunks[$i].Length
        }
        foreach ($chunk in $chunks) { $writer.Write($chunk) }
    } finally { $writer.Dispose() }
} finally { $ink.Dispose(); $sky.Dispose() }
