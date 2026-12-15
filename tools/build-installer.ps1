param(
    [string]$Compiler = '',
    [string]$Version = ''
)

$ErrorActionPreference = 'Stop'
$workspace = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$Version = & (Join-Path $PSScriptRoot 'get-release-version.ps1') -Version $Version
& (Join-Path $PSScriptRoot 'build-share.ps1') -Version $Version
if (-not (Test-Path -LiteralPath (Join-Path $workspace "dist\PromptPocket-v$Version-Windows-portable.zip"))) {
    throw '分享版构建失败。'
}

if (-not $Compiler) {
    $command = Get-Command ISCC.exe -ErrorAction SilentlyContinue
    if ($command) { $Compiler = $command.Source }
}
if (-not $Compiler) {
    $candidatePaths = @(
        (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe'),
        (Join-Path $env:USERPROFILE 'AppData\Local\Programs\Inno Setup 6\ISCC.exe'),
        'C:\Program Files (x86)\Inno Setup 6\ISCC.exe',
        'C:\Program Files\Inno Setup 6\ISCC.exe'
    )
    $Compiler = $candidatePaths | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
}
if (-not $Compiler -or -not (Test-Path -LiteralPath $Compiler)) {
    throw '未找到 Inno Setup 编译器 ISCC.exe。已生成无个人数据的便携 ZIP；安装 Inno Setup 后重试，或用 -Compiler 指定 ISCC.exe 路径。'
}

$numericVersion = ($Version -split '-', 2)[0]
& $Compiler "/DAppVersion=$Version" "/DAppNumericVersion=$numericVersion" (Join-Path $workspace 'installer\PromptPocket.iss')
if ($LASTEXITCODE -ne 0) { throw '安装包编译失败。' }
$setup = Join-Path $workspace "dist\PromptPocket-v$Version-Setup.exe"
if (-not (Test-Path -LiteralPath $setup)) { throw "编译器没有生成安装包：$setup" }
$hash = (Get-FileHash -LiteralPath $setup -Algorithm SHA256).Hash
[System.IO.File]::WriteAllText("$setup.sha256", "$hash  $([System.IO.Path]::GetFileName($setup))`n",
    [System.Text.UTF8Encoding]::new($false))
Write-Output "安装包：$setup"
Write-Output "SHA256：$hash"
