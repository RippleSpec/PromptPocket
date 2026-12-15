param([string]$Version = '')

$ErrorActionPreference = 'Stop'
if (-not $Version) {
    $projectPath = Join-Path $PSScriptRoot '..\src\PromptPocket.App\PromptPocket.csproj'
    [xml]$project = Get-Content -LiteralPath $projectPath -Raw
    $Version = $project.SelectSingleNode('/Project/PropertyGroup/Version').InnerText.Trim()
}

if ($Version -cnotmatch '\A[0-9]+\.[0-9]+(?:\.[0-9]+)?(?:-[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?\z') {
    throw "无效的发布版本：$Version。请使用类似 0.1.1 或 0.1.1-preview.2 的版本号。"
}
$Version
