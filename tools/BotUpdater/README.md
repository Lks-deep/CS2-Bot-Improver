# CS2 Bot Studio 2.0

这是 Lks-deep 对原版 CS2-Bot-Improver 的 Windows 扩展。原项目由 [ed0ard](https://github.com/ed0ard/CS2-Bot-Improver) 维护，BotController 由 [XBribo](https://github.com/XBribo/CS2-Bot-Controller) 维护，BotRandomizer 来自 [ed0ard、Misaka17032、unicbm 和 XBribo](https://github.com/ed0ard/CS2-Bot-Randomizer)。扩展使用独立名称、图标和设置界面。仓库和修改后的代码遵循 AGPL-3.0，原版的所有署名保留。

## 使用

已在使用 v2.3 的玩家先完全退出 CS2，回到原来的 Studio，等按钮显示「更新 v2.4.0」后点击，再点「启动机器人模式」。本次沿用 `CS2BotStudio-2.3.exe` 界面。便携包中的程序叫 `CS2BotStudio.exe`。另一台电脑需要先按原项目说明装好基础人机模组。如果在已有 Studio 上使用便携包，将包内 `releases/2.4.0` 放入原 Studio 的 `releases` 目录，继续用原程序升级。

在 Studio 选择游戏的 `game/csgo` 目录并点击更新。保留旁边的 `releases` 和 `backup` 目录。安装器使用本地版本清单，校验包和原版文件后再安装。完成设置后使用 Studio 的「启动机器人模式」。也可以用原版 Panel 启动后执行 `exec botstudio`。恢复原版前先退出游戏。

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

从 v2.1.0 起，Dust II 解冻时按实际出生位置给两队机器人分路。靠 A 大和靠 B 的身位优先负责对应路线，其他机器人填中路、A 小或补 A 大。开局向同阵营的玩家汇总已收到首段导航目标的机器人及路线。

战术资料包括 Vitality 的 A 大控图教学，以及 Wilson 的 Dust II 开局默认与出生位讲解。[apEX 与 ZywOo 的教学 02:20](https://www.youtube.com/watch?v=zuuy1eQ2ydo&t=140s) · [Wilson 的出生位讲解 09:21](https://www.youtube.com/watch?v=BL8HLNGTbBE&t=561s)

开局解除热身蹲键，安全赶路时优先跑步，并沿用「跑刀赶路」设置。到达首段目标、接触敌人、移动停滞或开局计时结束时交回原版 AI。路线目标根据本地 Dust II 导航网格选取，Windows 原生导航签名和刷新间隔参考 [BotNav v1.2.0](https://github.com/ed0ard/CS2-Bot-Nav/tree/v1.2.0)。其他地图和无法解析该接口的游戏版本使用原版导航。

扩展用行进方向、交汇点和队友的近期目击判断持刀或切枪。两名不同敌人在 A 大被同队人机目击后，正在往 A 走的 CT 在回防通道上优先赶路。报告有时效，遇到附近敌情会优先切枪。

行进时只在预计交汇方向附近检测墙沿。遇到烟雾遮挡时放弃该预瞄点。移动预瞄使用原生朝向字段，站定接敌或瞄准道具时使用 BotController 的视角控制。手动锁定、回放和拆弹会让扩展让出控制。

## v2.2.0 队伍协作

开局加入第二时间打 A 大和中路夹 B。A 大双人抢位时，如果第三身位有闪，会走闪光支援路线，在投掷位置站定出手。近处有敌情或初段投掷路径受阻时退出该动作。闪爆消息来自游戏事件。默认回合里，控中路的 T 如果已持有 AWP，可以去暗道架过点。沙地和暗道符合行进方向与视角条件时会尝试跳看。

报点统计自己和队友最近确认可见的不同敌人，并按位置短暂合并和限频。暗道看到持狙的敌人会提醒侧别和过沙地风险。附近队友阵亡且有新鲜目击时，可以调一名附近机器人补枪。CT 剩两人且炸弹未下、一人已经占住一侧时，另一名机器人可以去补另一侧。

买枪期会判断经济。能接管全队机器人的购买时，贫穷回合让机器人省钱并商量 Eco。队友买不起主武器时，买区内有枪且有余钱的附近机器人可为他买一把枪，费用从机器人账户扣除。

A 小预瞄按楼梯、上沿、出口和包点过点逐级切换头线。单人残局在时间允许时静步推进，近角可用短横移和蹲拉。每回合抽一到两个人机做一次小动作，可能是转头、单次蹲起或切刀检视。

## 验收 v2.2.0

1. 完全退出 CS2，在原来的 Studio 中点击「更新 v2.2.0」，然后点击「启动机器人模式」。
2. 本地开 Dust II，打一轮至少四个回合。看看抢 A 大、第二时间和中夹 B 的实际分工，顺便听队伍里是否随着目击出现「中路两个」之类的报点。
3. 观战一名往 A 小走的人机，看它是否按楼梯近角、上沿、出口的顺序转移准心。再看回合开头有多少人机做热身动作。
4. 控制台输入 `bot_crosshair`。状态里有 `callouts`、`short_checks`、`opening_flashes`、`jump_checks`、`trade_orders`、`eco` 和 `rifle_shares`。这些计数在对应条件满足时才增加。若需恢复原版，退出游戏后在 Studio 点击「恢复原版」。

## v2.3.0 火力、视角与战术

新界面提供「火力与瞄准」「战术与身法」「原版参数」三页，共 37 项。每项可拖动滑块或输入数值，帮助文字说明单位和用途。可恢复本页默认设置。保存后下一次启动载入；旧饰品、准星和按键从原设置读取。

火力强度会缩短或拉长自动武器的连射窗口，并调整半自动武器开火间隔。瞄准精度、接敌反应、扣扳机等待、转速和预瞄扇区可独立调整。16 个引擎参数调用 BotController 的 BotProfile API，包括 Skill、Aggression、Teamwork、AimFocus 和转头弹簧项。原版瞄点模式和道具频率调用上游插件的 `bot_aim` 和 `bot_nades`。主机防止写入共享档案时可用 `native_tuned` 与 `native_rejected` 检查写入结果。

Dust II 的进攻与防守各自抽取开局。经济和进攻倾向影响权重，出生位决定负责哪条路线。少钱的 T 有机会整队 Rush B，其他回合可以慢排架枪、双人抢 A 大配闪、第二时间进攻或中路夹 B。上轮用过的打法优先排除。近处确认有持续道具与多人接触时，CT 会报点并可调一名队友补防，留人看住另一侧。

预瞄只接管落在合理视野范围里的目标与墙沿。站住有效角度时可有一次短 AD 探身和收回。附近实际听到玩家快跑时，机器人在安全条件下同步跑步。每个有人类玩家的阵营每回合可随机选一名机器人，把现有刀具外观直接发给本队玩家，在本地对局里生效。

验收时可在同一张 Dust II 连续打几个回合，观察开局分路和聊天。进入架点或遇到敌方道具，再对照控制台 `bot_crosshair` 的 `shoulder_holds`、`step_sync` 和 `utility_calls`。可在火力页改两个明显不同的数值，保存重进后对比人机的连射节奏。

## v2.4.0 实战验收

1. 在 Dust II 本地对局加入任意一边，保证有存活的人机队友。开启「准备期热身」与「队友主动发刀」。正式回合准备时观察持刀、快速切枪与不同幅度的转头。偶尔才有人蹲起。
2. 解冻后看队伍聊天的首段分工。CT 的默认分工涵盖 A 大、A 小、中门、B 洞口和 B 门补位，人数少时按人数分配。匪方即使集体 Rush B，也分别承担首进、补枪、清近角、看门和断后。用 `bot_crosshair` 查看 `rollout_over_150`，分子是本回合初段跑位时实际水平速度超过 150 单位/秒的人机数，分母是两队分到路线的人机数。
3. 看一名守 B 的 CT 到位后如何架洞口，再看另一位队友是否帮看 B 门。有敌方脚步且附近有队友能听见时可以报方向。真实目击才进入人数统计。看到 A 大、A 小或 B 洞接触后，附近带对应烟或火的空闲队友可去现有投掷位。实际出手由 NadeSystem 的位置、库存、模式和冷却共同决定。投掷位参考 [NadeSystem 对应版本的决策源码](https://github.com/ed0ard/CS2-Bot-NadeSystem/blob/7605f272d0500a7bad5b6294555485c7721a40da/NadeSystemPlugin.Decision.cs)。
4. 收到同队发刀消息后按 3 看手上刀型与涂装。无需按手动发刀键。控制台输入 `css_studiogifts` 可查本回合真人数、候选中实际选出的发刀队友数、服务端已核对人数及等待刀槽人数。如果模型没有变化，记下该行和自己在 T 还是 CT。恢复时完全退出 CS2，在同一 Studio 里点「恢复原版」。

## 构建

在仓库根目录使用 PowerShell 7 和 Node.js。初始化仓库的 BotRandomizer、BotController 子模块，将 BotController v0.10.3 的 Windows Metamod 和 CSS API 两个发行包解压到同一个 `build/controller/unpacked` 目录，保留各自的 `addons` 路径。使用准备好的原版游戏安装构建首个包，后续包会沿用之前的原版文件哈希。BotRandomizer 的扩展代码在本目录中，构建时与固定版本的上游源码一起编译。

```powershell
./tools/BotUpdater/Build.ps1 -Game 'D:\Steam\steamapps\common\Counter-Strike Global Offensive\game\csgo'
```

发布新版本时同步更新插件的 `ModuleVersion`、项目的 `Version` 和更新说明。使用 `-StageOnly` 可先生成 `release.tmp`，通过检查后将其改名为 `release.json`，运行中的更新器就能发现新包。

更新器正在运行且界面代码未改时，构建可加 `-ReuseStudio` 复用现有应用。

`RouteChecks.cs` 是独立的回归检查入口。在 .NET 10 控制台项目中加入 `Dust2.cs`、`Openings.cs`、`Aim.cs`、`Route.cs`、`Corners.cs`、`StudioSettings.cs` 和 `TuningCatalog.cs`。检查覆盖战术选择、出生位、报点去重、A 小排点、跑刀、回防、烟雾遮挡、转向和可调参数边界。实战效果需要在游戏中检查。
