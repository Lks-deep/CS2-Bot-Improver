# BotCrosshair v0.3.0

这个 Windows 扩展依赖原版 CS2-Bot-Improver、CounterStrikeSharp 1.0.381 和 BotController 0.10.3。原项目由 ed0ard 维护，BotController 由 XBribo 维护。扩展源码遵循仓库的 AGPL-3.0 许可。

## 使用

退出 CS2，打开 `outputs/CS2BotUpdater/CS2BotUpdater.exe`，选择游戏的 `game/csgo` 目录并点击更新。保留旁边的 `releases` 和 `backup` 目录。安装器使用本地版本清单，校验包和原版文件后再安装。通过原版 Panel 启动机器人模式。恢复原版前先退出游戏。

在本地人机对局里输入 `bot_crosshair` 查看状态，输入 `bot_crosshair off` 或 `bot_crosshair on` 切换扩展。

- `knives` 统计成功获取的临时刀槽锁，`draws` 统计成功提交的切枪请求。
- `rotations` 统计符合回防条件的次数，`corners` 统计选中的预瞄边缘。
- `contacts` 统计接敌次数，`walks` 统计发出的静步指令，`failures` 统计控制失败。

## 路线判断

Dust II 的交汇点根据本地地图导航网格选取。原版 AI 决定去哪，扩展使用当前移动方向、目标、队友的近期目击和本地危险信号判断持刀或切枪。两名不同敌人在 A 大被同队人机目击后，正在往 A 走的 CT 在回防通道上优先赶路。报告有时效，遇到附近敌情会优先切枪。其他地图采用开局短暂跑刀和引擎提供的接近点。

行进时只在预计交汇方向附近检测墙沿。遇到烟雾遮挡时放弃该预瞄点。只有站定接敌时才使用 BotController 的视角控制，移动时使用原生朝向字段。手动锁定、回放和拆弹会让扩展让出控制。

## 构建

在仓库根目录使用 PowerShell 7。将 BotController v0.10.3 的 Windows Metamod 和 CSS API 两个发行包解压到同一个 `build/controller/unpacked` 目录，保留各自的 `addons` 路径。使用准备好的原版游戏安装构建首个包，后续包会沿用之前的原版文件哈希。

```powershell
./tools/BotUpdater/Build.ps1 -Game 'D:\Steam\steamapps\common\Counter-Strike Global Offensive\game\csgo'
```

发布新版本时同步更新插件的 `ModuleVersion`、项目的 `Version` 和更新说明。使用 `-StageOnly` 可先生成 `release.tmp`，通过检查后将其改名为 `release.json`，运行中的更新器就能发现新包。

`RouteChecks.cs` 是独立的回归检查入口，和插件目录里的 `Route.cs`、`Corners.cs` 一起编译为 .NET 10 控制台程序。检查覆盖跑刀、交汇点、回防、敌情过期和烟雾遮挡。实战效果需要在游戏中检查。
