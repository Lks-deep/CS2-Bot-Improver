param([string]$App = 'outputs/CS2BotUpdater', [string]$Executable = 'CS2BotStudio.exe')

$ErrorActionPreference = 'Stop'
# The Studio has its own name and original icon. The previous updater can
# remain open while this executable is generated next to it.
$compiler = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if ([IO.Path]::GetFileName($Executable) -ne $Executable) { throw '可执行文件名不能包含目录。' }
$output = Join-Path (Resolve-Path $App) $Executable
$sources = @('Installer.cs','StudioSettings.cs','TuningCatalog.cs','StudioTheme.cs','StudioComboBox.cs','StudioChoiceListBox.cs','StudioScrubber.cs','StudioNumericUpDown.cs','StudioCheckBox.cs','StudioWindow.cs','HabitWindow.cs','RulesWindow.cs','TuningView.cs','ProfilesWindow.cs',
    'StudioLocale.cs','StudioEnglish.cs','StudioSettingsPage.cs','StudioSetupPage.cs','StudioPanelPages.cs') |
    ForEach-Object { (Join-Path $PSScriptRoot $_) }
$commands = Join-Path $PSScriptRoot '../../Commands.txt'
$english = Join-Path $PSScriptRoot 'StudioEnglish.json'
$geistRegular = Join-Path $PSScriptRoot 'Fonts/Geist-Regular.ttf'
$geistSemiBold = Join-Path $PSScriptRoot 'Fonts/Geist-SemiBold.ttf'
& $compiler /nologo /target:winexe /optimize+ /codepage:65001 /define:NETFRAMEWORK /r:System.Web.Extensions.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll "/resource:$commands,Studio.PanelCommands" "/resource:$english,Studio.English" "/resource:$geistRegular,Studio.Fonts.GeistRegular" "/resource:$geistSemiBold,Studio.Fonts.GeistSemiBold" "/win32icon:$PSScriptRoot/Studio.ico" "/out:$output" $sources
if ($LASTEXITCODE) { throw 'Bot Studio 编译失败。' }
