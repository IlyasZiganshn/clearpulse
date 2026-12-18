# Render the WiX banner and welcome panel at double the default bitmap resolution.
param([Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

function New-ClearPulsePanel([string]$Name, [int]$Width, [int]$Height, [int]$X, [int]$Y, [int]$Size) {
    $bitmap = [Drawing.Bitmap]::new($Width, $Height, [Drawing.Imaging.PixelFormat]::Format24bppRgb)
    $graphics = [Drawing.Graphics]::FromImage($bitmap)
    $ink = [Drawing.SolidBrush]::new([Drawing.ColorTranslator]::FromHtml('#0E4448'))
    $accent = [Drawing.SolidBrush]::new([Drawing.ColorTranslator]::FromHtml('#006D61'))
    $line = [Drawing.Pen]::new([Drawing.Color]::White, [single]($Size / 17))
    try {
        $graphics.Clear([Drawing.Color]::White)
        $graphics.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
        if ($Name -eq 'Welcome') {
            $graphics.FillRectangle($ink, 0, 0, 305, $Height)
        }
        $graphics.FillEllipse($accent, $X, $Y, $Size, $Size)
        $line.LineJoin = [Drawing.Drawing2D.LineJoin]::Round
        $line.StartCap = $line.EndCap = [Drawing.Drawing2D.LineCap]::Round
        $points = foreach ($p in @(@(15,52), @(34,52), @(44,25), @(56,75), @(66,48), @(85,48))) {
            [Drawing.PointF]::new(($X + $Size * $p[0] / 100), ($Y + $Size * $p[1] / 100))
        }
        $graphics.DrawLines($line, [Drawing.PointF[]]$points)
        $bitmap.Save((Join-Path $OutputDirectory "$Name.bmp"), [Drawing.Imaging.ImageFormat]::Bmp)
    } finally {
        $line.Dispose()
        $ink.Dispose()
        $accent.Dispose()
        $graphics.Dispose()
        $bitmap.Dispose()
    }
}

New-ClearPulsePanel Banner 986 116 876 15 86
New-ClearPulsePanel Welcome 986 624 66 198 172
