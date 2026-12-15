param(
    [string]$Version = ''
)

$ErrorActionPreference = 'Stop'
$workspace = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$Version = & (Join-Path $PSScriptRoot 'get-release-version.ps1') -Version $Version
$dist = Join-Path $workspace 'dist'
$publish = Join-Path $dist "PromptPocket-v$Version-share"
$archive = Join-Path $dist "PromptPocket-v$Version-Windows-portable.zip"
$project = Join-Path $workspace 'src\PromptPocket.App\PromptPocket.csproj'

# Delete only the known staging directory inside this repository's dist folder.
$dist = [System.IO.Path]::GetFullPath($dist)
$publish = [System.IO.Path]::GetFullPath($publish)
if (-not $publish.StartsWith($dist + [System.IO.Path]::DirectorySeparatorChar,
    [System.StringComparison]::OrdinalIgnoreCase)) {
    throw '发布暂存目录必须位于本项目的 dist 文件夹内。'
}
if (Test-Path -LiteralPath $publish) {
    Remove-Item -LiteralPath $publish -Recurse -Force
}
New-Item -ItemType Directory -Path $publish -Force | Out-Null

$env:DOTNET_CLI_HOME = Join-Path $workspace '.dotnet-home'
$env:NUGET_PACKAGES = Join-Path $workspace '.nuget\packages'
$env:APPDATA = Join-Path $workspace '.appdata'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'

dotnet restore $project -p:NuGetAudit=false -m:1 --verbosity minimal
if ($LASTEXITCODE -ne 0) { throw '还原发布依赖失败。' }
dotnet publish $project -c Release --self-contained false --no-restore `
    -m:1 -p:UseSharedCompilation=false -p:DebugType=none -p:DebugSymbols=false `
    "-p:PathMap=$workspace=/_/PromptPocket" "-p:Version=$Version" `
    -o $publish --verbosity minimal
if ($LASTEXITCODE -ne 0) { throw '发布 PP 失败。' }

# Never include a machine-specific data pointer or private database in a public build.
$localFilePattern = '(?i)^(data-path\.txt|settings\.json|recognition-settings\.json|diagnostics\.json(?:\.tmp)?)$|\.db(?:-wal|-shm)?$|\.pdb$'
Get-ChildItem -LiteralPath $publish -File -Recurse | Where-Object {
    $_.Name -match $localFilePattern
} | Remove-Item -Force

$leakedPaths = @(rg -a -l -F $workspace $publish 2>$null)
if ($LASTEXITCODE -notin @(0, 1)) { throw '无法检查分享包内的工作区路径。' }
if ($leakedPaths.Count -gt 0) {
    throw "分享包仍包含本机工作区路径：$($leakedPaths -join ', ')"
}

$guide = @"
PromptPocket V$Version Windows 便携版

解压整个 ZIP 到任意文件夹，双击 PromptPocket.exe 启动。需要先安装 .NET 10 Windows Desktop Runtime（x64）：https://dotnet.microsoft.com/download/dotnet/10.0
关闭管理窗口会收起到托盘；右键托盘图标选择“退出 PP”才会真正退出。实际快捷键以管理窗口底部显示的组合为准。

你的提示词、设置和导入备份保存在当前 Windows 用户的 %LOCALAPPDATA%\PromptPocket；卸载或删除程序文件不会自动删除这些个人数据。此压缩包不包含别人的提示词或设置。
剪贴板监听默认关闭；开启后只在本机判断，候选内容不会自动保存。
如需迁移自己的数据，请先从托盘退出 PP，再通过设置中的“数据 → 导出提示词”在旧电脑导出，在新电脑导入。

可以在“设置 → 关于与诊断”手动检查更新。
"@
[System.IO.File]::WriteAllText((Join-Path $publish '使用说明.txt'), $guide,
    [System.Text.UTF8Encoding]::new($true))

if (Test-Path -LiteralPath $archive) { Remove-Item -LiteralPath $archive -Force }
Compress-Archive -Path (Join-Path $publish '*') -DestinationPath $archive -CompressionLevel Optimal

Add-Type -AssemblyName System.IO.Compression
$zip = [System.IO.Compression.ZipFile]::OpenRead($archive)
try {
    $names = @($zip.Entries | ForEach-Object FullName)
    if ('PromptPocket.exe' -notin $names -or
        @($names | Where-Object { (Split-Path -Leaf $_) -match $localFilePattern }).Count -gt 0) {
        throw '分享包文件检查失败：缺少程序或包含本机数据。'
    }
} finally {
    $zip.Dispose()
}

$hash = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash
[System.IO.File]::WriteAllText("$archive.sha256", "$hash  $([System.IO.Path]::GetFileName($archive))`n",
    [System.Text.UTF8Encoding]::new($false))
Write-Output "分享包：$archive"
Write-Output "SHA256：$hash"
Write-Output '分享包不含 data-path.txt、数据库、个人设置和调试符号。'
