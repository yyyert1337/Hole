$ErrorActionPreference = "Stop"
$dir = Split-Path -Parent $MyInvocation.MyCommand.Path
$tools = Join-Path $dir "tools"
New-Item -ItemType Directory -Force -Path $tools | Out-Null

[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

Write-Host "Downloading yt-dlp.exe..."
Invoke-WebRequest -Uri "https://github.com/yt-dlp/yt-dlp/releases/latest/download/yt-dlp.exe" -OutFile (Join-Path $tools "yt-dlp.exe")

Write-Host "Downloading ffmpeg..."
$zip = Join-Path $tools "ffmpeg.zip"
Invoke-WebRequest -Uri "https://www.gyan.dev/ffmpeg/builds/ffmpeg-release-essentials.zip" -OutFile $zip
Expand-Archive -Path $zip -DestinationPath (Join-Path $tools "fftmp") -Force
Get-ChildItem (Join-Path $tools "fftmp") -Recurse -Include "ffmpeg.exe", "ffprobe.exe" | Move-Item -Destination $tools -Force
Remove-Item (Join-Path $tools "fftmp") -Recurse -Force
Remove-Item $zip -Force

Write-Host "Building Hole.exe..."
& (Join-Path $dir "build.ps1")
Write-Host "Done! Run Hole.exe"
