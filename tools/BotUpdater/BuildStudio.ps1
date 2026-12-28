param([string]$App = 'outputs/CS2BotUpdater', [string]$Executable = 'CS2BotStudio.exe')

$ErrorActionPreference = 'Stop'
# The Studio has its own name and original icon. The previous updater can
# remain open while this executable is generated next to it.
$compiler = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if ([IO.Path]::GetFileName($Executable) -ne $Executable) { throw '可执行文件名不能包含目录。' }
$output = Join-Path (Resolve-Path $App) $Executable
$sources = @('Installer.cs','StudioSettings.cs','TuningCatalog.cs','StudioTheme.cs','StudioWindow.cs','HabitWindow.cs','RulesWindow.cs','TuningView.cs','ProfilesWindow.cs') |
    ForEach-Object { (Join-Path $PSScriptRoot $_) }
& $compiler /nologo /target:winexe /optimize+ /codepage:65001 /define:NETFRAMEWORK /r:System.Web.Extensions.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll "/win32icon:$PSScriptRoot/Studio.ico" "/out:$output" $sources
if ($LASTEXITCODE) { throw 'Bot Studio 编译失败。' }
