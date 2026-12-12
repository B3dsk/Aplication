param([Parameter(Mandatory=$true)][string]$Output)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing
[xml]$svg=Get-Content -LiteralPath (Join-Path $PSScriptRoot 'vck-metrology.svg') -Raw
$sizes=@(16,24,32,48,64,128,256)
$images=New-Object 'System.Collections.Generic.List[byte[]]'
foreach($n in $sizes){
    $bmp=New-Object Drawing.Bitmap($n,$n,[Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g=[Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode=[Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.Clear([Drawing.ColorTranslator]::FromHtml('#04143D'))
    $g.ScaleTransform($n/1024.0,$n/1024.0)
    foreach($shape in $svg.DocumentElement.ChildNodes | Where-Object {$_.LocalName -eq 'path'}){
        $path=New-Object Drawing.Drawing2D.GraphicsPath
        $path.FillMode=[Drawing.Drawing2D.FillMode]::Alternate
        foreach($part in ($shape.d -split 'Z' | Where-Object {$_})){
            $points=New-Object 'System.Collections.Generic.List[System.Drawing.PointF]'
            foreach($pair in ($part.Substring(1) -split ' ')){
                $xy=$pair.Split(',');$points.Add([Drawing.PointF]::new([float]$xy[0],[float]$xy[1]))
            }
            $path.AddPolygon($points.ToArray())
        }
        $brush=New-Object Drawing.SolidBrush([Drawing.ColorTranslator]::FromHtml($shape.fill))
        $g.FillPath($brush,$path);$brush.Dispose();$path.Dispose()
    }
    $g.Dispose()
    $ms=New-Object IO.MemoryStream
    $bmp.Save($ms,[Drawing.Imaging.ImageFormat]::Png)
    $images.Add($ms.ToArray());$ms.Dispose();$bmp.Dispose()
}
$parent=Split-Path -Parent $Output
if($parent){New-Item -ItemType Directory -Force $parent | Out-Null}
$fs=[IO.File]::Create($Output);$bw=New-Object IO.BinaryWriter($fs)
try{
    $bw.Write([uint16]0);$bw.Write([uint16]1);$bw.Write([uint16]$sizes.Count)
    $offset=6+16*$sizes.Count
    for($i=0;$i -lt $sizes.Count;$i++){
        $dim=[byte]($sizes[$i]%256)
        $bw.Write($dim);$bw.Write($dim);$bw.Write([byte]0);$bw.Write([byte]0)
        $bw.Write([uint16]1);$bw.Write([uint16]32);$bw.Write([uint32]$images[$i].Length);$bw.Write([uint32]$offset)
        $offset+=$images[$i].Length
    }
    foreach($bytes in $images){$bw.Write([byte[]]$bytes)}
}finally{$bw.Dispose();$fs.Dispose()}
