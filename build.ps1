$ErrorActionPreference = "Stop"
$dir = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$wpf = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF"
$resDir = Join-Path $dir "src\res"
New-Item -ItemType Directory -Force -Path $resDir | Out-Null

function Compress-ToGz($srcPath, $destPath) {
    $in = [System.IO.File]::OpenRead($srcPath)
    $out = [System.IO.File]::Create($destPath)
    $gz = New-Object System.IO.Compression.GZipStream($out, [System.IO.Compression.CompressionLevel]::Optimal)
    $in.CopyTo($gz)
    $gz.Dispose()
    $out.Dispose()
    $in.Dispose()
}

$resArgs = @()
$embedList = @(
    @{ Src = "$dir\tools\yt-dlp.exe"; Name = "yt-dlp.exe.gz" },
    @{ Src = "$dir\tools\ffmpeg.exe"; Name = "ffmpeg.exe.gz" },
    @{ Src = "$dir\tools\ffprobe.exe"; Name = "ffprobe.exe.gz" },
    @{ Src = "$dir\fonts\Montserrat-Regular.ttf"; Name = "Montserrat-Regular.ttf.gz" },
    @{ Src = "$dir\fonts\Montserrat-Medium.ttf"; Name = "Montserrat-Medium.ttf.gz" },
    @{ Src = "$dir\fonts\Montserrat-SemiBold.ttf"; Name = "Montserrat-SemiBold.ttf.gz" }
)

foreach ($item in $embedList) {
    if (Test-Path $item.Src) {
        $gzPath = Join-Path $resDir $item.Name
        Write-Host "Packing $($item.Name)..."
        Compress-ToGz $item.Src $gzPath
        $resArgs += "/resource:`"$gzPath`",$($item.Name)"
    }
}

$argsList = @(
    "/nologo",
    "/target:winexe",
    "/optimize+",
    "/win32icon:`"$dir\Hole.ico`"",
    "/out:`"$dir\Hole.exe`"",
    "/r:`"$wpf\PresentationFramework.dll`"",
    "/r:`"$wpf\PresentationCore.dll`"",
    "/r:`"$wpf\WindowsBase.dll`"",
    "/r:`"C:\Windows\Microsoft.NET\Framework64\v4.0.30319\System.Xaml.dll`"",
    "/r:`"System.Windows.Forms.dll`"",
    "/r:`"System.Drawing.dll`""
) + $resArgs + @("`"$dir\src\Program.cs`"")

& $csc @argsList
$code = $LASTEXITCODE
Remove-Item $resDir -Recurse -Force -ErrorAction SilentlyContinue
if ($code -ne 0) { exit $code }
Write-Host "Built standalone Hole.exe successfully."
