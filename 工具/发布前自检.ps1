param(
    [string]$ProjectRoot = "",
    [string]$ExpectedVersion = "",
    [switch]$SkipUserData
)

# 发布前只读自检：核对版本号/文档/更新日志与 程序\ 发布目录洁净度。
# 不修改任何文件，不启动 GUI，不写入用户数据目录。
# 用法（项目根目录）：powershell -ExecutionPolicy Bypass -File 工具\发布前自检.ps1
# 版本号升级后如需指定期望版本：... -ExpectedVersion 0.5.0

$ErrorActionPreference = 'Stop'
try { [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false) } catch { }
$script:Failures = 0
$script:Warnings = 0

function Add-Fail([string]$Message) {
    $script:Failures++
    Write-Host "[FAIL] $Message" -ForegroundColor Red
}
function Add-Warn([string]$Message) {
    $script:Warnings++
    Write-Host "[WARN] $Message" -ForegroundColor Yellow
}
function Add-Pass([string]$Message) {
    Write-Host "[PASS] $Message" -ForegroundColor Green
}
function Add-Info([string]$Message) {
    Write-Host "[INFO] $Message"
}
function Get-Sha256Hex([string]$Path) {
    $sha = [System.Security.Cryptography.SHA256]::Create()
    $stream = [System.IO.File]::OpenRead($Path)
    try {
        $bytes = $sha.ComputeHash($stream)
        return ([BitConverter]::ToString($bytes) -replace '-', '').ToLowerInvariant()
    }
    finally {
        $stream.Dispose()
        $sha.Dispose()
    }
}

if ([string]::IsNullOrWhiteSpace($ProjectRoot)) {
    $ProjectRoot = Split-Path -Parent $PSScriptRoot
} else {
    $ProjectRoot = (Resolve-Path -LiteralPath $ProjectRoot).Path
}
$ProgramDir = Join-Path $ProjectRoot '程序'
$SourceProj = Join-Path $ProjectRoot '源码\WinUI\ClassSeating.WinUI.csproj'
$ReadmePath = Join-Path $ProjectRoot '说明.txt'
$TutorialPath = Join-Path $ProgramDir '使用教程.html'
$ChangelogPath = Join-Path $ProgramDir '更新日志.md'

Write-Host "== 发布前只读自检 =="
Add-Info ("项目根：" + $ProjectRoot)

if (-not (Test-Path -LiteralPath $SourceProj)) {
    Add-Fail ("缺少工程文件：" + $SourceProj)
    exit 1
}
if (-not (Test-Path -LiteralPath $ProgramDir)) {
    Add-Fail ("缺少发布目录：" + $ProgramDir)
    exit 1
}

# 1. 版本号一致性
$csprojText = Get-Content -LiteralPath $SourceProj -Raw -Encoding UTF8
function Get-CsprojTag([string]$Name) {
    $m = [regex]::Match($csprojText, '<' + $Name + '>\s*([^<]+?)\s*</' + $Name + '>')
    if ($m.Success) { return $m.Groups[1].Value.Trim() }
    return ""
}
$Version = Get-CsprojTag 'Version'
$AssemblyVersion = Get-CsprojTag 'AssemblyVersion'
$FileVersion = Get-CsprojTag 'FileVersion'
if ([string]::IsNullOrWhiteSpace($Version)) {
    Add-Fail "csproj 缺少 <Version>"
    $Version = "unknown"
}
$ExpectedFileVersion = $Version + ".0"
if ($AssemblyVersion -ne $ExpectedFileVersion -or $FileVersion -ne $ExpectedFileVersion) {
    Add-Fail ("csproj 版本字段不一致：Version={0}，AssemblyVersion={1}，FileVersion={2}（期望 {3}/{3}）" -f $Version, $AssemblyVersion, $FileVersion, $ExpectedFileVersion)
} else {
    Add-Pass ("csproj 版本一致：" + $Version)
}
if (-not [string]::IsNullOrWhiteSpace($ExpectedVersion) -and $ExpectedVersion -ne $Version) {
    Add-Fail ("csproj 版本 {0} 与期望版本 {1} 不一致" -f $Version, $ExpectedVersion)
}

if (-not (Test-Path -LiteralPath $ReadmePath)) {
    Add-Fail "缺少 说明.txt"
} else {
    $readme = Get-Content -LiteralPath $ReadmePath -Raw -Encoding UTF8
    if ($readme -notmatch ('v' + [regex]::Escape($Version))) {
        Add-Fail ("说明.txt 未标注当前版本 v" + $Version)
    } else { Add-Pass "说明.txt 版本号与 csproj 一致" }
    if ($readme -notmatch '打包时间：\s*\d{4}-\d{2}-\d{2}') {
        Add-Warn "说明.txt 未找到「打包时间：YYYY-MM-DD」"
    }
}

if (-not (Test-Path -LiteralPath $TutorialPath)) {
    Add-Fail "缺少 程序\使用教程.html"
} else {
    $tutorial = Get-Content -LiteralPath $TutorialPath -Raw -Encoding UTF8
    if ($tutorial -notmatch ('班级排座系统 v' + [regex]::Escape($Version)) -or $tutorial -notmatch ('WinUI 3 版 v' + [regex]::Escape($Version))) {
        Add-Fail ("程序\使用教程.html 页脚版本未同步到 v" + $Version)
    } else { Add-Pass "程序\使用教程.html 页脚版本与 csproj 一致" }
}

if (-not (Test-Path -LiteralPath $ChangelogPath)) {
    Add-Fail "缺少 程序\更新日志.md"
} else {
    $changelog = Get-Content -LiteralPath $ChangelogPath -Raw -Encoding UTF8
    $firstHeading = [regex]::Match($changelog, '(?m)^##\s+(.+?)\s*$')
    if (-not $firstHeading.Success) {
        Add-Fail "程序\更新日志.md 缺少二级标题"
    } else {
        $heading = $firstHeading.Groups[1].Value.Trim()
        if ($heading -eq '未发布' -or $heading -match ('^v?' + [regex]::Escape($Version) + '(\s|（|\()')) {
            Add-Pass ("更新日志首段：" + $heading)
        } else {
            Add-Fail ("更新日志首段「{0}」既非「未发布」也未匹配版本 v{1}" -f $heading, $Version)
        }
    }
}

# 2. 发布目录必需文件与二进制版本
$required = @(
    'ClassSeating.WinUI.exe',
    'ClassSeating.WinUI.dll',
    'ClassSeating.WinUI.deps.json',
    'ClassSeating.WinUI.runtimeconfig.json',
    'ClassSeating.WinUI.pri',
    '更新日志.md',
    '使用教程.html',
    '示例班级.seat',
    'Assets\app.ico',
    'Assets\author.jpg'
)
foreach ($rel in $required) {
    $full = Join-Path $ProgramDir $rel
    if (-not (Test-Path -LiteralPath $full -PathType Leaf)) {
        Add-Fail ("发布目录缺少必需文件：" + $rel)
    }
}
$exePath = Join-Path $ProgramDir 'ClassSeating.WinUI.exe'
$dllPath = Join-Path $ProgramDir 'ClassSeating.WinUI.dll'
foreach ($bin in @($exePath, $dllPath)) {
    if (Test-Path -LiteralPath $bin -PathType Leaf) {
        $vi = (Get-Item -LiteralPath $bin).VersionInfo
        $fv = [string]$vi.FileVersion
        if ($null -ne $fv) { $fv = $fv.Trim() }
        $pv = [string]$vi.ProductVersion
        if ($null -ne $pv) { $pv = $pv.Trim() }
        if ($fv -ne $ExpectedFileVersion) {
            Add-Fail ("{0} FileVersion={1}，期望 {2}" -f (Split-Path -Leaf $bin), $fv, $ExpectedFileVersion)
        } elseif (-not $pv.StartsWith($Version)) {
            Add-Fail ("{0} ProductVersion={1}，与版本 {2} 不一致" -f (Split-Path -Leaf $bin), $pv, $Version)
        } else {
            Add-Pass ("{0} 版本={1} / {2}" -f (Split-Path -Leaf $bin), $fv, $pv)
        }
    }
}

# 3. 发布目录洁净度
$allFiles = @(Get-ChildItem -LiteralPath $ProgramDir -Recurse -File)
$forbiddenExt = @('.pdb', '.meta', '.tmp', '.temp', '.log', '.lock', '.bak', '.ps1', '.cache', '.mdb')
$forbiddenHits = New-Object System.Collections.ArrayList
$allowedSeat = [System.IO.Path]::GetFullPath((Join-Path $ProgramDir '示例班级.seat'))
foreach ($file in $allFiles) {
    $ext = $file.Extension.ToLowerInvariant()
    $rel = $file.FullName.Substring($ProgramDir.Length).TrimStart('\')
    if ($forbiddenExt -contains $ext) {
        [void]$forbiddenHits.Add($rel + "（禁止扩展名 " + $ext + "）")
    } elseif ($file.Name -like '自动保存*') {
        [void]$forbiddenHits.Add($rel + "（运行期自动保存）")
    } elseif ($ext -eq '.seat' -and [System.IO.Path]::GetFullPath($file.FullName) -ne $allowedSeat) {
        [void]$forbiddenHits.Add($rel + "（除 示例班级.seat 外的 .seat）")
    }
}
$forbiddenDirs = @(Get-ChildItem -LiteralPath $ProgramDir -Recurse -Directory | Where-Object { $_.Name -eq '自动备份' })
foreach ($dir in $forbiddenDirs) {
    [void]$forbiddenHits.Add($dir.FullName.Substring($ProgramDir.Length).TrimStart('\') + "（不应存在于发布目录的自动备份）")
}
if ($forbiddenHits.Count -gt 0) {
    foreach ($hit in $forbiddenHits) { Add-Fail ("发布目录不洁：" + $hit) }
} else {
    Add-Pass "发布目录无用户数据/开发脚本/调试符号/临时文件"
}

$assetsDir = Join-Path $ProgramDir 'Assets'
if (Test-Path -LiteralPath $assetsDir) {
    $assetFiles = @(Get-ChildItem -LiteralPath $assetsDir -File | ForEach-Object { $_.Name } | Sort-Object)
    $expectedAssets = @('app.ico', 'author.jpg') | Sort-Object
    if (($assetFiles -join '|') -ne ($expectedAssets -join '|')) {
        Add-Warn ("Assets 目录文件为：" + ($assetFiles -join ', '))
    } else {
        Add-Pass "Assets 仅包含 app.ico、author.jpg"
    }
}

$emptyDirs = @(Get-ChildItem -LiteralPath $ProgramDir -Recurse -Directory | Where-Object { @(Get-ChildItem -LiteralPath $_.FullName -Force).Count -eq 0 })
if ($emptyDirs.Count -gt 0) {
    Add-Warn ("发布目录存在空目录：" + (($emptyDirs | ForEach-Object { $_.FullName.Substring($ProgramDir.Length).TrimStart('\') }) -join ', '))
}

$totalBytes = 0
foreach ($f in $allFiles) { $totalBytes += $f.Length }
$mib = [Math]::Round($totalBytes / 1MB, 2)
Add-Info ("发布目录文件数：{0}；总大小：{1:N0} 字节（约 {2} MiB）" -f $allFiles.Count, $totalBytes, $mib)

# 4. 用户数据只读哈希信息（不修改、不作为发布目录洁净失败条件）
if ($SkipUserData) {
    Add-Info "已跳过用户数据目录哈希（-SkipUserData）"
} else {
    $dataDir = Join-Path $env:LOCALAPPDATA 'ClassSeating\Data'
    if (Test-Path -LiteralPath $dataDir) {
        Add-Info ("用户数据目录（只读）：" + $dataDir)
        $dataFiles = @(Get-ChildItem -LiteralPath $dataDir -Recurse -File | Sort-Object FullName)
        foreach ($df in $dataFiles) {
            $rel = $df.FullName.Substring($dataDir.Length).TrimStart('\')
            Add-Info ("  {0}  {1}B  {2}" -f (Get-Sha256Hex $df.FullName), $df.Length, $rel)
        }
    } else {
        Add-Info ("用户数据目录不存在（首次运行/未迁移，跳过哈希）：" + $dataDir)
    }
}
$samplePath = Join-Path $ProgramDir '示例班级.seat'
if (Test-Path -LiteralPath $samplePath -PathType Leaf) {
    Add-Info ("程序\示例班级.seat SHA-256：" + (Get-Sha256Hex $samplePath))
}

Write-Host "== 自检结果 =="
Add-Info ("失败：{0}；警告：{1}" -f $script:Failures, $script:Warnings)
if ($script:Failures -gt 0) {
    Write-Host "发布前自检未通过，请先处理 [FAIL] 项。" -ForegroundColor Red
    exit 1
}
Write-Host "发布前自检通过（仅代表版本号/文档/发布目录洁净等自动检查项；真机 GUI 冒烟仍需人工完成）。" -ForegroundColor Green
exit 0
