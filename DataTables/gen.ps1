<#
.SYNOPSIS
    使用仓库内置的 Luban 5.2.0 生成配置表代码（C#）与数据（bin）。

.DESCRIPTION
    编辑器菜单 Tools/Config/* 和 CI 都调用本脚本，保证只有一条生成路径。
    生成物固定写入 Assets/Config/Gen（代码）与 Assets/Config/Data（数据），
    两者必须与 DataTables/Datas 下的 Excel 一起提交。

.PARAMETER Validate
    只校验 schema 与数据，不写任何文件。适合 CI 或改表后的快速自检。

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File DataTables/gen.ps1

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File DataTables/gen.ps1 -Validate
#>
[CmdletBinding()]
param(
    [switch]$Validate
)

$ErrorActionPreference = 'Stop'

# Luban（.NET）在重定向时输出 UTF-8；这里统一用 UTF-8 解码与输出，
# 避免中文错误信息变成乱码。完整日志还会以 UTF-8 写入 Temp/luban_last.log，
# 供 Unity 编辑器菜单稳定读取（避免跨进程编码问题）。
try {
    [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
}
catch {
    # 某些宿主不允许修改编码，忽略即可
}

$repoRoot = Split-Path -Parent $PSScriptRoot
$lubanDll = Join-Path $repoRoot 'Tools\Luban\Luban.dll'
$conf = Join-Path $repoRoot 'DataTables\luban.conf'
$codeDir = Join-Path $repoRoot 'Assets\Config\Gen'
$dataDir = Join-Path $repoRoot 'Assets\Config\Data'
$logPath = Join-Path $repoRoot 'Temp\luban_last.log'
$lines = New-Object System.Collections.Generic.List[string]

function Write-Line([string]$text) {
    $lines.Add($text)
    Write-Host $text
}

function Save-Log {
    try {
        $logDir = Split-Path -Parent $logPath
        if (-not (Test-Path $logDir)) {
            New-Item -ItemType Directory -Force $logDir | Out-Null
        }
        $lines | Out-File -FilePath $logPath -Encoding utf8
    }
    catch {
        # 日志写入失败不影响导表结果
    }
}

if ($null -eq (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    Write-Line '未找到 dotnet，请安装 .NET SDK 8.0 或更高版本：https://dotnet.microsoft.com/download'
    Save-Log
    exit 1
}

if (-not (Test-Path $lubanDll)) {
    Write-Line "未找到 Luban 工具：$lubanDll"
    Save-Log
    exit 1
}

if (-not (Test-Path $conf)) {
    Write-Line "未找到 Luban 配置：$conf"
    Save-Log
    exit 1
}

$lubanArgs = @(
    $lubanDll,
    '-t', 'client',
    '--conf', $conf,
    '--strict',
    '--locale', 'zh'
)

if ($Validate) {
    # 没有 code/data target 时，-f 会强制加载数据并执行完整校验
    $lubanArgs += '-f'
    Write-Line '[Luban] 仅校验模式（不写文件）'
}
else {
    New-Item -ItemType Directory -Force $codeDir | Out-Null
    New-Item -ItemType Directory -Force $dataDir | Out-Null

    $lubanArgs += @(
        '-c', 'cs-bin',
        '-d', 'bin',
        '-x', "outputCodeDir=$codeDir",
        '-x', "outputDataDir=$dataDir"
    )
    Write-Line '[Luban] 生成模式'
}

Push-Location $repoRoot
try {
    $output = & dotnet @lubanArgs 2>&1 | ForEach-Object { $_.ToString() }
    $exitCode = $LASTEXITCODE
}
finally {
    Pop-Location
}

$output | ForEach-Object { Write-Line $_ }

if ($exitCode -ne 0) {
    Write-Line "[Luban] 失败，退出码 $exitCode"
    Save-Log
    exit $exitCode
}

if (-not $Validate) {
    $generated = @(Get-ChildItem $dataDir -Filter '*.bytes' -File -ErrorAction SilentlyContinue)
    if ($generated.Count -eq 0) {
        Write-Line "[Luban] 未生成任何数据文件，请检查 luban.conf 的 groups/targets/dataDir 配置。目录：$dataDir"
        Save-Log
        exit 1
    }

    $codeFiles = @(Get-ChildItem $codeDir -Filter '*.cs' -Recurse -File -ErrorAction SilentlyContinue)
    Write-Line "[Luban] 完成：$($generated.Count) 个数据文件，$($codeFiles.Count) 个代码文件"
}
else {
    Write-Line '[Luban] 校验通过'
}

Save-Log
exit 0
