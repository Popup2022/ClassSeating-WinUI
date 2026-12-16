$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$outDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$icoPath = Join-Path $outDir 'app.ico'

function New-IconBitmap([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap($size, $size)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([System.Drawing.Color]::Transparent)

    $s = [double]$size
    $bg = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 11, 95, 165))
    $white = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::White)
    $seat = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(235, 255, 255, 255))

    $pad = $s * 0.04
    $radius = [Math]::Max(2, [int]($s * 0.18))
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $radius * 2
    $path.AddArc($pad, $pad, $d, $d, 180, 90)
    $path.AddArc($s - $pad - $d, $pad, $d, $d, 270, 90)
    $path.AddArc($s - $pad - $d, $s - $pad - $d, $d, $d, 0, 90)
    $path.AddArc($pad, $s - $pad - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    $g.FillPath($bg, $path)

    # 讲台
    $podiumW = $s * 0.56
    $podiumH = [Math]::Max(1.5, $s * 0.075)
    $px = ($s - $podiumW) / 2
    $py = $s * 0.17
    $g.FillRectangle($white, [single]$px, [single]$py, [single]$podiumW, [single]$podiumH)

    # 3 x 3 座位
    $gap = $s * 0.045
    $cell = ($s * 0.66 - $gap * 2) / 3
    $startX = ($s - ($cell * 3 + $gap * 2)) / 2
    $startY = $s * 0.335
    $cr = [Math]::Max(1, [int]($cell * 0.22))
    for ($r = 0; $r -lt 3; $r++) {
        for ($c = 0; $c -lt 3; $c++) {
            $x = $startX + $c * ($cell + $gap)
            $y = $startY + $r * ($cell + $gap)
            $rp = New-Object System.Drawing.Drawing2D.GraphicsPath
            $dd = $cr * 2
            $rp.AddArc([single]$x, [single]$y, [single]$dd, [single]$dd, 180, 90)
            $rp.AddArc([single]($x + $cell - $dd), [single]$y, [single]$dd, [single]$dd, 270, 90)
            $rp.AddArc([single]($x + $cell - $dd), [single]($y + $cell - $dd), [single]$dd, [single]$dd, 0, 90)
            $rp.AddArc([single]$x, [single]($y + $cell - $dd), [single]$dd, [single]$dd, 90, 90)
            $rp.CloseFigure()
            $g.FillPath($seat, $rp)
            $rp.Dispose()
        }
    }

    $g.Dispose()
    $bg.Dispose(); $white.Dispose(); $seat.Dispose(); $path.Dispose()
    return $bmp
}

$sizes = @(16, 24, 32, 48, 64, 128, 256)
$images = @()
foreach ($sz in $sizes) {
    $bmp = New-IconBitmap $sz
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $images += ,@($sz, $ms.ToArray())
    $bmp.Dispose()
    $ms.Dispose()
}

$fs = [System.IO.File]::Create($icoPath)
$bw = New-Object System.IO.BinaryWriter($fs)
$bw.Write([UInt16]0)          # reserved
$bw.Write([UInt16]1)          # type icon
$bw.Write([UInt16]$images.Count)
$offset = 6 + 16 * $images.Count
foreach ($img in $images) {
    $sz = [int]$img[0]
    $data = [byte[]]$img[1]
    $bw.Write([byte]($(if ($sz -ge 256) { 0 } else { $sz })))
    $bw.Write([byte]($(if ($sz -ge 256) { 0 } else { $sz })))
    $bw.Write([byte]0)        # palette
    $bw.Write([byte]0)        # reserved
    $bw.Write([UInt16]1)      # planes
    $bw.Write([UInt16]32)     # bpp
    $bw.Write([UInt32]$data.Length)
    $bw.Write([UInt32]$offset)
    $offset += $data.Length
}
foreach ($img in $images) {
    $bw.Write([byte[]]$img[1])
}
$bw.Flush()
$bw.Close()
$fs.Close()
Write-Host ("icon written: " + $icoPath + " (" + (Get-Item $icoPath).Length + " bytes)")
