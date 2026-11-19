# 便携包构建脚本：publish 单文件 + 内置 ffmpeg/ffprobe + 打包 + 内容断言
# 用法：
#   powershell -NoProfile -File build-portable.ps1                    # ffmpeg 从 PATH 找
#   powershell -NoProfile -File build-portable.ps1 -FfmpegDir "D:\Tools\ffmpeg\xxx\bin"
#
# 背景（PROBLEMS-AND-FIXES 6.1）：曾出现过「README 承诺便携包内置 ffmpeg，实际 zip 里没有」
# 的发布事故。本脚本把「内置 ffmpeg」变成流程的一部分，并在打包后逐项断言，缺一个都直接失败。

param(
    # ffmpeg 所在目录（需含 ffmpeg.exe 与 ffprobe.exe）；留空则从 PATH 自动定位
    [string]$FfmpegDir = "",
    # 输出 zip 的目录
    [string]$OutDir = "artifacts/packages"
)

$ErrorActionPreference = "Stop"
Set-Location -LiteralPath $PSScriptRoot

# ---------- 1. 定位 ffmpeg ----------
if ([string]::IsNullOrWhiteSpace($FfmpegDir)) {
    $cmd = Get-Command ffmpeg.exe -ErrorAction SilentlyContinue
    if (-not $cmd) {
        throw "PATH 里找不到 ffmpeg.exe。请安装 ffmpeg，或用 -FfmpegDir 指定其所在目录。"
    }
    $FfmpegDir = Split-Path -Parent $cmd.Source
}
$ffmpeg  = Join-Path $FfmpegDir "ffmpeg.exe"
$ffprobe = Join-Path $FfmpegDir "ffprobe.exe"
if (-not (Test-Path $ffmpeg))  { throw "$FfmpegDir 下没有 ffmpeg.exe" }
if (-not (Test-Path $ffprobe)) { throw "$FfmpegDir 下没有 ffprobe.exe" }
& $ffmpeg -version 2>&1 | Select-Object -First 1 | ForEach-Object { "ffmpeg 自检: $_" }

# ---------- 2. publish 单文件自包含 ----------
$publishDir = Join-Path $PSScriptRoot "publish-portable"
if (Test-Path $publishDir) { Remove-Item $publishDir -Recurse -Force }
dotnet publish src/VideoRename/VideoRename.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o $publishDir
if ($LASTEXITCODE -ne 0) { throw "dotnet publish 失败（exit $LASTEXITCODE）" }
if (-not (Test-Path (Join-Path $publishDir "VideoRename.exe"))) { throw "publish 产物缺少 VideoRename.exe" }

# ---------- 3. 内置 ffmpeg / ffprobe（README 承诺便携包已内置） ----------
Copy-Item $ffmpeg  $publishDir -Force
Copy-Item $ffprobe $publishDir -Force

# ---------- 4. 打包 ----------
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
$zipPath = Join-Path $OutDir ("VideoRename-Portable-win-x64-{0}.zip" -f (Get-Date -Format "yyyyMMdd"))
if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
Compress-Archive -Path (Join-Path $publishDir "*") -DestinationPath $zipPath

# ---------- 5. 断言：包里必须真的有这三样 ----------
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [System.IO.Compression.ZipFile]::OpenRead($zipPath)
try {
    $names = $zip.Entries | ForEach-Object { $_.Name }
    foreach ($required in @("VideoRename.exe", "ffmpeg.exe", "ffprobe.exe")) {
        if ($names -notcontains $required) {
            throw "便携包缺少 $required —— 打包流程有洞，禁止发布（6.1 坑复发的拦截点）"
        }
    }
} finally { $zip.Dispose() }

# ---------- 6. 产物信息 + SHA256 ----------
$sizeMB = [math]::Round((Get-Item $zipPath).Length / 1MB, 1)
$sha = (Get-FileHash $zipPath -Algorithm SHA256).Hash
Set-Content -Path "$zipPath.sha256" -Value $sha -Encoding ascii
Write-Output "OK: $zipPath ($sizeMB MB)"
Write-Output "SHA256: $sha"
