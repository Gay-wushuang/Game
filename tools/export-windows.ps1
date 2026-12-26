#requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $Godot,

    [string] $OutputDirectory = '',

    [switch] $VerifyPlayerFlow
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$godotCommand = (Get-Command $Godot -CommandType Application).Source
$engine = & $godotCommand --version
if ($LASTEXITCODE -ne 0 -or $engine -notmatch '^4\.7\.stable\.mono\.') {
    throw "请指定 Godot 4.7 stable .NET 的 console.exe。当前版本：$engine"
}

$templateDirectory = Join-Path $env:APPDATA 'Godot/export_templates/4.7.stable.mono'
if (!(Test-Path -LiteralPath (Join-Path $templateDirectory 'windows_release_x86_64.exe'))) {
    throw '请在 Godot 4.7 stable .NET 的导出模板管理器中安装匹配的 .NET 导出模板。'
}

if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
    $OutputDirectory = Join-Path $repo 'outputs/releases'
}
$outputRoot = [IO.Path]::GetFullPath($OutputDirectory)
$mode = if ($VerifyPlayerFlow) { 'QA' } else { 'Windows-x64' }
$buildName = "RuleEvolution-$mode-" + [DateTime]::Now.ToString('yyyyMMdd-HHmmss') + '-' + [Guid]::NewGuid().ToString('N').Substring(0, 6)
$workspace = Join-Path $repo ".tmp/export-$buildName"
$stage = Join-Path $workspace 'source'
$game = Join-Path $outputRoot $buildName
New-Item -ItemType Directory -Path $stage, $game | Out-Null

function Assert-ExitCode([string] $Step) {
    if ($LASTEXITCODE -ne 0) { throw "$Step 失败（退出码 $LASTEXITCODE）。" }
}

function Assert-GodotLog([string] $Log) {
    if (Select-String -LiteralPath $Log -Pattern '^(SCRIPT )?ERROR:' -Quiet) {
        throw "Godot 日志包含错误：$Log"
    }
}

# Isolate the release imports from the editor's cache and from local debugging files.
foreach ($directory in @('assets', 'cards', 'data', 'scenes', 'scripts')) {
    Copy-Item -LiteralPath (Join-Path $repo $directory) -Destination $stage -Recurse -Exclude '*.import'
}
$luaExtension = Join-Path $stage 'addons/lua-gdextension/build'
New-Item -ItemType Directory -Path $luaExtension | Out-Null
$luaLibraryName = 'libluagdextension.windows.template_release.x86_64.dll'
Copy-Item -LiteralPath (Join-Path $repo "addons/lua-gdextension/build/$luaLibraryName") -Destination $luaExtension
$luaDebug = 'libluagdextension.windows.template_debug.x86_64.dll'
Copy-Item -LiteralPath (Join-Path $repo "addons/lua-gdextension/build/$luaDebug") -Destination $luaExtension
Copy-Item -LiteralPath (Join-Path $repo 'addons/lua-gdextension/luagdextension.gdextension') -Destination (Split-Path -Parent $luaExtension)

foreach ($file in @('project.godot', 'export_presets.cfg', 'default_bus_layout.tres', 'icon.svg')) {
    Copy-Item -LiteralPath (Join-Path $repo $file) -Destination $stage
}
$project = Join-Path $stage 'project.godot'
$projectText = [IO.File]::ReadAllText($project)
$projectText = $projectText -replace '(?m)^enabled=PackedStringArray\("res://addons/godot_mcp/plugin\.cfg"\)\r?$', 'enabled=PackedStringArray()'
if ($VerifyPlayerFlow) {
    $qaTests = Join-Path $stage 'tests'
    New-Item -ItemType Directory -Path $qaTests | Out-Null
    foreach ($file in @('PlayerFlowSmoke.cs', 'player_flow_smoke.tscn')) {
        Copy-Item -LiteralPath (Join-Path $repo "tests/$file") -Destination $qaTests
    }
    $projectText = $projectText.Replace('run/main_scene="res://scenes/main_menu.tscn"', 'run/main_scene="res://tests/player_flow_smoke.tscn"')
    $presetFile = Join-Path $stage 'export_presets.cfg'
    [IO.File]::WriteAllText($presetFile, [IO.File]::ReadAllText($presetFile).Replace('exclude_filter="tests/*,', 'exclude_filter="'))
}
# Load the global theme once its fonts have been imported in the isolated source tree.
$importProjectText = $projectText -replace '(?m)^theme/custom="[^"\r\n]+"\r?\n', ''
[IO.File]::WriteAllText($project, $importProjectText)

# Godot 4.7's exporter locates the csproj and solution by the assembly name.
$stagedCsproj = Join-Path $stage 'RuleEvolution.csproj'
Copy-Item -LiteralPath (Join-Path $repo '法则演进.csproj') -Destination $stagedCsproj
& dotnet new sln --name RuleEvolution --output $stage
Assert-ExitCode '创建导出解决方案'
$solution = Get-ChildItem -LiteralPath $stage -File | Where-Object Extension -In '.sln', '.slnx' | Select-Object -First 1
if ($null -eq $solution) { throw '导出解决方案文件缺失。' }
& dotnet sln $solution.FullName add $stagedCsproj
Assert-ExitCode '配置导出解决方案'
& dotnet build $stagedCsproj -warnaserror
Assert-ExitCode '编译游戏代码'

$importLog = Join-Path $workspace 'import.log'
& $godotCommand --headless --path $stage --import --log-file $importLog
Assert-ExitCode '导入游戏素材'
Assert-GodotLog $importLog
[IO.File]::WriteAllText($project, $projectText)

$executable = Join-Path $game 'RuleEvolution.exe'
$exportLog = Join-Path $workspace 'export.log'
& $godotCommand --headless --path $stage --export-release 'Windows x64' $executable --log-file $exportLog
Assert-ExitCode '导出 Windows 发行版'
Assert-GodotLog $exportLog

$requiredFiles = @(
    $executable,
    (Join-Path $game 'RuleEvolution.pck'),
    (Join-Path $game $luaLibraryName)
)
foreach ($file in $requiredFiles) {
    if (!(Test-Path -LiteralPath $file -PathType Leaf)) { throw "发行文件缺失：$file" }
}
$assembly = Get-ChildItem -LiteralPath $game -Filter 'RuleEvolution.dll' -Recurse -File | Select-Object -First 1
$runtime = Get-ChildItem -LiteralPath $game -Filter 'coreclr.dll' -Recurse -File | Select-Object -First 1
if (!$assembly -or !$runtime) { throw '发行版缺少游戏程序集或自包含 .NET 运行时。' }

if ($VerifyPlayerFlow) {
    $gameLog = Join-Path $workspace 'player-flow.log'
    $arguments = @('--headless', '--log-file', ('"' + $gameLog + '"'))
    $run = Start-Process -FilePath $executable -WorkingDirectory $game -ArgumentList $arguments -WindowStyle Hidden -PassThru
    if (!$run.WaitForExit(90000)) {
        $run.Kill()
        throw "Windows 玩家流程测试超时。日志：$gameLog"
    }
    if ($run.ExitCode -ne 0 -or !(Select-String -LiteralPath $gameLog -Pattern '^PLAYER_FLOW_SMOKE_OK$' -Quiet)) {
        Get-Content -LiteralPath $gameLog
        throw 'Windows 玩家流程测试失败。'
    }
    Assert-GodotLog $gameLog
    Get-Content -LiteralPath $gameLog
    Write-Output "Windows 玩家流程测试日志：$gameLog"
    return
}

Copy-Item -LiteralPath (Join-Path $repo 'tools/licenses') -Destination $game -Recurse
Copy-Item -LiteralPath (Join-Path $repo 'addons/lua-gdextension/LICENSE') -Destination (Join-Path $game 'licenses/LICENSE-lua-gdextension.txt')
Copy-Item -LiteralPath (Join-Path $repo 'tools/windows-release-readme.txt') -Destination (Join-Path $game '游玩说明.txt')
$archivePath = Join-Path $outputRoot "$buildName.zip"
Compress-Archive -LiteralPath $game -DestinationPath $archivePath -CompressionLevel Optimal
Write-Output "游戏目录：$game"
Write-Output "Windows 绿色版 ZIP：$archivePath"
