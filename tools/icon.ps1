# Draws look\straznik.ico from look\icon.xaml. Needed only after a change of the drawing.
Add-Type -AssemblyName PresentationCore, PresentationFramework, WindowsBase
$look = Join-Path (Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)) 'look'
$sizes = 16, 20, 24, 32, 48, 64, 256
$images = foreach ($n in $sizes) {
    $drawing = [Windows.Markup.XamlReader]::Parse([IO.File]::ReadAllText((Join-Path $look 'icon.xaml')))
    $drawing.LayoutTransform = New-Object Windows.Media.ScaleTransform ($n / 128), ($n / 128)
    $drawing.Measure((New-Object Windows.Size $n, $n)); $drawing.Arrange((New-Object Windows.Rect 0, 0, $n, $n))
    $bitmap = New-Object Windows.Media.Imaging.RenderTargetBitmap $n, $n, 96, 96, ([Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($drawing)
    $m = New-Object IO.MemoryStream
    if ($n -eq 256) { $png = New-Object Windows.Media.Imaging.PngBitmapEncoder; $png.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap)); $png.Save($m) }
    else {
        # The smaller ones as plain bitmaps, from the bottom row up: Windows Forms does not read PNG here.
        $flat = New-Object Windows.Media.Imaging.FormatConvertedBitmap $bitmap, ([Windows.Media.PixelFormats]::Bgra32), $null, 0
        $pixels = New-Object byte[] ($n * $n * 4); $flat.CopyPixels($pixels, $n * 4, 0)
        $b = New-Object IO.BinaryWriter $m; $b.Write([uint32]40); $b.Write([int]$n); $b.Write([int](2 * $n)); $b.Write([uint16]1); $b.Write([uint16]32); $b.Write((New-Object byte[] 24))
        for ($y = $n - 1; $y -ge 0; $y--) { $b.Write($pixels, $y * $n * 4, $n * 4) }
        $b.Write((New-Object byte[] ([Math]::Ceiling($n / 32) * 4 * $n)))
    }
    , $m.ToArray()
}
$out = New-Object IO.MemoryStream; $w = New-Object IO.BinaryWriter $out
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count); $at = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $w.Write([byte]($sizes[$i] % 256)); $w.Write([byte]($sizes[$i] % 256)); $w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]$images[$i].Length); $w.Write([uint32]$at); $at += $images[$i].Length
}
foreach ($b in $images) { $w.Write($b) }
[IO.File]::WriteAllBytes((Join-Path $look 'straznik.ico'), $out.ToArray())
