# CS2 Bot Studio 2.0

这是 Lks-deep 对原版 CS2-Bot-Improver 的 Windows 扩展。原项目由 [ed0ard](https://github.com/ed0ard/CS2-Bot-Improver) 维护，BotController 由 [XBribo](https://github.com/XBribo/CS2-Bot-Controller) 维护，BotRandomizer 来自 [ed0ard、Misaka17032、unicbm 和 XBribo](https://github.com/ed0ard/CS2-Bot-Randomizer)。扩展使用独立名称、图标和设置界面。仓库和修改后的代码遵循 AGPL-3.0，原版的所有署名保留。

## 使用

退出 CS2，打开 `outputs/CS2BotUpdater/CS2BotStudio.exe`，选择游戏的 `game/csgo` 目录并点击更新。保留旁边的 `releases` 和 `backup` 目录。安装器使用本地版本清单，校验包和原版文件后再安装。完成设置后使用 Studio 的「启动机器人模式」。也可以用原版 Panel 启动后执行 `exec botstudio`。恢复原版前先退出游戏。

## 自定义

「机器人物品 / 设置」中可以编辑全局档案，或用游戏中人机的名字创建专属档案，例如 donk。选择刀具、手套、武器涂装、音乐盒、两阵营探员。名称和 ID 来自游戏内的物品定义与简体中文名称。武器设置还支持最多五个贴纸 ID 和一个挂件 ID，使用前点击「应用武器设置」。未配置的项目沿用上游随机分配。准星支持 CS2 原生的分享码，观战时显示其他玩家准星的控制台选项随 Studio 启动配置载入。另有跑刀、热身、检视、小身位和旋转跳选项。

启用队友发刀后，可选择或随机分配一个按键。游戏中靠近同阵营的存活机器人，把准星对准其身体（200 游戏单位内）再按键，或者输入 `css_studioknife`。插件创建一份刀具模型和皮肤的地面副本，并保留原机器人持有的刀。

在本地人机对局里输入 `bot_crosshair` 查看状态，输入 `bot_crosshair off` 或 `bot_crosshair on` 切换扩展。

- `knives` 统计成功获取的临时刀槽锁，`draws` 统计成功提交的切枪请求。
- `rotations` 统计符合回防条件的次数，`corners` 统计选中的预瞄边缘。
- `contacts` 统计接敌次数，`walks` 统计发出的静步指令，`failures` 统计控制失败。
- `opening_nav=on` 表示已找到 Dust II 的原生导航函数。`opening_routes` 统计收到首段移动目标的次数，`opening_chats` 统计发给同队玩家的战术消息。
- `warmups`、`feints`、`wide_peeks`、`spin_jumps` 统计开局热身、小身位、大拉和旋转跳的调度。实际动作需要在游戏内观战确认。

## 路线判断

从 v2.1.0 起，Dust II 解冻时按实际出生位置给两队机器人分路。靠 A 大和靠 B 的身位优先负责对应路线，其他机器人填中路、A 小或补 A 大。T 在分路默认与偏 A 大的开局之间轮换。每回合，队伍聊天只向同阵营的玩家发一条消息，列出已收到首段导航目标的机器人及路线。

战术资料包括 Vitality 的 A 大控图教学，以及 Wilson 的 Dust II 开局默认与出生位讲解。[apEX 与 ZywOo 的教学 02:20](https://www.youtube.com/watch?v=zuuy1eQ2ydo&t=140s) · [Wilson 的出生位讲解 09:21](https://www.youtube.com/watch?v=BL8HLNGTbBE&t=561s)

开局解除热身蹲键，安全赶路时优先跑步，并沿用「跑刀赶路」设置。到达首段目标、接触敌人、移动停滞或开局计时结束时交回原版 AI。路线目标根据本地 Dust II 导航网格选取，Windows 原生导航签名和刷新间隔参考 [BotNav v1.2.0](https://github.com/ed0ard/CS2-Bot-Nav/tree/v1.2.0)。其他地图和无法解析该接口的游戏版本使用原版导航。

扩展用行进方向、交汇点和队友的近期目击判断持刀或切枪。两名不同敌人在 A 大被同队人机目击后，正在往 A 走的 CT 在回防通道上优先赶路。报告有时效，遇到附近敌情会优先切枪。

行进时只在预计交汇方向附近检测墙沿。遇到烟雾遮挡时放弃该预瞄点。只有站定接敌时才使用 BotController 的视角控制，移动时使用原生朝向字段。手动锁定、回放和拆弹会让扩展让出控制。

## 验收 v2.1.0

1. 完全退出 CS2，在原来的 Studio 中点击「更新 v2.1.0」，然后点击「启动机器人模式」。
2. 本地开一局 Dust II，加入 T 方打两个完整回合。看解冻后是否收到队伍消息，再观战确认大身位、A 小或中路、B 洞的人机是否按分工出发。
3. 换到 CT 观察靠 A 大的出生位能否直接跑去争 A 大，以及靠 B 的机器人是否去守 B。在交汇口观察跑刀、切枪和接敌后的转向。
4. 控制台输入 `bot_crosshair`。版本应显示 `v2.1.0`，Dust II 上应显示 `opening_nav=on`，完成首段分配后 `opening_routes` 应大于零。若需恢复原版，退出游戏后在 Studio 点击「恢复原版」。

## 构建

在仓库根目录使用 PowerShell 7 和 Node.js。初始化仓库的 BotRandomizer、BotController 子模块，将 BotController v0.10.3 的 Windows Metamod 和 CSS API 两个发行包解压到同一个 `build/controller/unpacked` 目录，保留各自的 `addons` 路径。使用准备好的原版游戏安装构建首个包，后续包会沿用之前的原版文件哈希。BotRandomizer 的扩展代码在本目录中，构建时与固定版本的上游源码一起编译。

```powershell
./tools/BotUpdater/Build.ps1 -Game 'D:\Steam\steamapps\common\Counter-Strike Global Offensive\game\csgo'
```

发布新版本时同步更新插件的 `ModuleVersion`、项目的 `Version` 和更新说明。使用 `-StageOnly` 可先生成 `release.tmp`，通过检查后将其改名为 `release.json`，运行中的更新器就能发现新包。

更新器正在运行且界面代码未改时，构建可加 `-ReuseStudio` 复用现有应用。

`RouteChecks.cs` 是独立的回归检查入口，在 .NET 10 控制台项目中与插件目录里的 `Openings.cs`、`Aim.cs`、`Route.cs` 和 `Corners.cs` 一起编译。检查覆盖出生位分路、跑刀、交汇点、回防、敌情过期、烟雾遮挡与转向。实战效果需要在游戏中检查。
