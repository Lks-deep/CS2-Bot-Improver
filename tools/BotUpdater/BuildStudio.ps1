param([string]$App = 'outputs/CS2BotUpdater')

$ErrorActionPreference = 'Stop'
# The Studio has its own name and original icon. The previous updater can
# remain open while this executable is generated next to it.
$compiler = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$output = Join-Path (Resolve-Path $App) 'CS2BotStudio.exe'
$sources = @('Installer.cs','StudioSettings.cs','StudioWindow.cs','ProfilesWindow.cs') |
    ForEach-Object { (Join-Path $PSScriptRoot $_) }
& $compiler /nologo /target:winexe /optimize+ /codepage:65001 /define:NETFRAMEWORK /r:System.Web.Extensions.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll "/win32icon:$PSScriptRoot/Studio.ico" "/out:$output" $sources
if ($LASTEXITCODE) { throw 'Bot Studio 编译失败。' }
