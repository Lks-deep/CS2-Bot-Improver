# CS2 Bot Studio 2.31.0 安装与分享教程

## 发给朋友的下载清单

| 要准备什么 | 去哪里找 |
| --- | --- |
| Windows 电脑、Steam 和已安装的《Counter-Strike 2》 | 先从 Steam 安装并正常打开一次 [《Counter-Strike 2》](https://store.steampowered.com/app/730/CounterStrike_2/?l=schinese)。 |
| Studio 完整便携包 `CS2BotStudio-2.31.0-Windows.zip` | 到 Studio 发布页的 **Assets** 下载这个文件。[下载 Studio](https://github.com/Lks-deep/CS2-Bot-Improver/releases/tag/studio-v2.31.0) |
| 原版人机基础包 `CS2BotImprover.zip` | 从 ed0ard 的 **v1.4.10** 发布页下载 Windows 标准包。保留 ZIP，下一步由 Studio 读取。[下载原版基础包](https://github.com/ed0ard/CS2-Bot-Improver/releases/tag/v1.4.10) |

Studio 会复制一份 CS2 来跑本机人机房。请在打算解压 Studio 的盘符上预留空间，至少留出和 Steam 游戏 `game` 文件夹一样多的空间。右键该文件夹并打开「属性」可以查看大小。Studio 读取 Steam 文件建立独立副本，所有插件更新和本机房设置都写到 Studio 自己的目录。

## 第一次安装

1. 退出 CS2。在资源管理器中右键 `CS2BotStudio-2.31.0-Windows.zip`，选择「全部解压缩」。解压到 Steam 游戏库以外的普通文件夹，例如 `D:\CS2BotStudio`。
2. 打开解压出来的 `CS2BotStudio.exe`，进入「安装与教程」，点「创建 Studio 独立副本」。先选择 Steam 安装的 CS2 `game` 文件夹，再选择原版 `CS2BotImprover.zip`。要找游戏目录，在 Steam 库右键《Counter-Strike 2》，选择「管理」→「浏览本地文件」，再找到里面的 `game`。要选的文件夹里有 `bin` 和 `csgo`。
3. 等待独立副本复制完成，回到「对局控制」点「更新 v2.31.0」。看到版本显示 `v2.31.0` 后，点「启动机器人模式」。Steam 可以保持登录。
4. 在游戏主菜单进入「开始游戏」→「练习」，选一张图，例如炙热沙城 II，再开始本机人机对局。

需要从命令行创建独立副本时，在解压目录打开 PowerShell，把下面两个示例路径换成自己的路径。正常完成后会显示新副本的位置。

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Initialize-StudioGame.ps1 -SourceGame "D:\SteamLibrary\steamapps\common\Counter-Strike Global Offensive\game" -BasePackage "D:\Downloads\CS2BotImprover.zip"
```

如果 Steam 里的游戏已经装了 v1.4.10 的原版插件，在 Studio 问是否使用 ZIP 时选「否」，就会沿用现有基础文件。用命令行时可以省略 `-BasePackage` 和紧跟它的下载路径。如果 Steam 游戏目录有旧 Studio，先通过旧软件的「恢复原版」移除旧 Studio 的插件改动，再创建独立副本，可一起复制保留下来的录制。

## 第一次进游戏怎么检查

1. 从 Studio 启动进入一张练习地图。游戏内到「设置」→「游戏」开启「启用开发者控制台」，按 `~` 打开，输入 `bot_aim` 或 `bot_nades` 可查看这一局的瞄准或投掷物模式。在 Studio「指令」搜索并复制相应的切换命令，可临时调整这一局。
2. 要调整 BOT 瞄哪儿或多频繁用投掷物，先退出游戏，到 Studio「预设」选择并点「保存预设」，再从 Studio 重新启动。要改准备时间或炸弹倒计时，在「设置」找「对局规则」。要删掉准备阶段点头之类的 Studio 行为，到「人机行为规则」。
3. 想试一把刀，在「预设」的「按键发刀」里选一种刀和闲置按键，保存预设。重新进入本机房并出生后按键，选中的刀会出现在准星指向的前方。要停用发刀，退出游戏后在同一页点「清空」并保存。
4. 要看掉包处理，可以在未下包的回合观察掉在地面的 C4。匪方会派离掉包点最近的人机返回捡包并在队聊说明；包匪被击倒后，附近的警察会赶去守包并叫一名队友。新规则可在「人机行为规则」里单独停用。

5. 想看 BOT 的第一人称，进入本机对局后切到观战，选一名 BOT 查看。要学习你的路线，退出游戏，在「操作学习与键位回放」打开「允许人机学习录制内容」并保存；2.26 会自动把开局路线切到「模仿玩家路线」，旧设置也会在首次启动时迁移一次。进入有相同出生位录制的正式回合，BOT 开局会先复刻你的路线、步伐和准心转动；录制没覆盖到的出生位会按站位分路继续走。游戏控制台输入 `css_habit` 可以查看匹配人数、实际执行的出生走位和接敌步法帧数。
6. 想只观察自己录制的专属测试人机，在「操作学习与键位回放 → 专属测试人机」勾选启用，确认游戏内人机名字是 donk 并保存。正式回合出生在同地图、同阵营、同出生位且存在完整原始录制时，它会从准备阶段或正式回合原帧开始 1:1 回放你的视角、走位、切枪和道具，并按录制补齐同款装备。没有匹配录制时它会原地等待。控制台输入 css_testbot status 可核对候选录制、启动次数、累计帧数和完成次数。

## 已经装过 Studio 怎么更新

1. 退出 CS2 和旧 Studio。下载新的 Windows ZIP，把里面的文件解压到已有 Studio 的目录。可覆盖同名程序和说明文件，保留 `StudioGame` 和 `releases`。`StudioGame` 里有现有设置和学习录制。
2. 打开新的 `CS2BotStudio.exe`，点击显示目标版本的更新按钮，再用「启动机器人模式」进入游戏。更新按钮读取同目录 `releases` 里的版本，分享时带上整个 Windows ZIP。

## 常见问题

| 看到什么 | 怎么处理 |
| --- | --- |
| 下载页有 `Source code (zip)` 和多个包 | 在 **Assets** 里找清单中的两个文件名。Studio 便携包的程序旁应有 `releases`、`catalog-labels.json` 和 `Initialize-StudioGame.ps1`。 |
| 提示找不到独立副本 | 按「第一次安装」选择 `game` 文件夹和基础 ZIP，等复制完成。已经创建过的副本应在当前程序旁边的 `StudioGame` 下。 |
| 提示文件与预期版本不一致 | 检查原版包是否来自上表的 **v1.4.10**，以及是否混用了其他插件。如果是旧 Studio 升级，保留完整的 `StudioGame` 并记下提示里具体的文件路径。 |
| 提示 CS2 正在运行 | 正常退出游戏，等几秒让进程关闭，再点击更新或保存。Steam 可以继续运行。 |
| 想玩 Steam 匹配、或想体验原作者的 Panel | 打开原来的 Steam 或原作者 Panel。Studio 的启动按钮使用自己的副本进入本机练习。 |

## 项目来源

CS2 Bot Studio 是 Lks-deep 在 ed0ard 的 CS2-Bot-Improver 基础上维护的独立 Windows 工具。BotController 来自 XBribo，BotRandomizer 和投掷物插件来自上游项目。源码和许可证见仓库，便携包也附带许可证及所带插件的署名。[Studio 源码](https://github.com/Lks-deep/CS2-Bot-Improver) · [原作者项目](https://github.com/ed0ard/CS2-Bot-Improver)
