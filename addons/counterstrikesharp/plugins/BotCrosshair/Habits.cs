using System.Threading.Tasks;
using BotControllerApi;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Commands;
using Microsoft.Extensions.Logging;

namespace BotCrosshair;

public sealed partial class BotCrosshair
{
    private int captureSlot = -1;
    private uint capturePawn;
    private bool? captureOverride;
    private bool captureOnce, captureManual;
    private string captureCountMap = "";
    private int captureCount;
    private string lastCapture = "本图还没有保存新片段";
    private string captureMap = "";
    private float captureInterval, retryCapture;
    private sealed record SavedCapture(string Map, string Name, int Frames, Dictionary<int,WeaponHabit> Weapons,
        List<HabitRecording.Sight> Sights);
    private Task<SavedCapture>? writing;
    private string captureSession = "";
    private int captureRound, captureStart;
    private byte captureTeam;
    private uint observedSpawnPawn;
    private HabitRecording.Point? observedSpawn, captureSpawn;
    private DateTime captureStartedAt;
    private bool captureStartedInFreeze;
    private int captureFreezeFrames;
    private float? captureStartFreezeRemaining;
    private readonly List<HabitRecording.ActionEvent> captureEvents = new();
    private Dictionary<int, WeaponHabit> learned = new();
    private List<HabitRecording.Sight> sights = new();
    private readonly List<(int Gun,float Speed)> shots = new();
    private string HabitFolder => Path.GetFullPath(Path.Combine(ModuleDirectory, "../../data/BotCrosshair/habits"));
    private static readonly bool localPractice = Environment.GetCommandLineArgs().Contains("-insecure", StringComparer.OrdinalIgnoreCase) &&
        !Environment.GetCommandLineArgs().Contains("-dedicated", StringComparer.OrdinalIgnoreCase);
    private static bool Host(CCSPlayerController? p) => localPractice && p is { IsValid: true, IsBot: false, IsHLTV: false, Slot: 0, ControllingBot: false };

    private void RegisterHabits()
    {
        RegisterTestBot();
        AddCommand("css_habit", "Practice recording: on, off, once, status", (p, cmd) =>
        {
            if (!Host(p)) return;
            string mode = cmd.ArgCount > 1 ? cmd.GetArg(1) : "";
            if (mode == "on")
            {
                captureOverride = true;
                captureOnce = false;
                if (writing == null) captureCountMap = "";
            }
            if (mode == "off") { captureOverride = false; captureOnce = false; FinishCapture(); }
            if (mode == "once")
            {
                captureOverride = false;
                captureOnce = captureSlot < 0;
                if (captureSlot >= 0) captureManual = true;
            }
            int count = MapRecordingCount(SafeMap(Server.MapName));
            string captureState = captureSlot >= 0 ? (captureManual ? "正在单段录制" : "正在自动录制") :
                captureOnce ? "已预约单段，等你进入存活的正式回合" :
                !(captureOverride ?? studio.RecordHabits) ? "自动录制已关闭" :
                count >= HabitRecording.AutomaticLimit ? "已达上限，暂停自动录制" : "等待存活的正式回合";
            cmd.ReplyToCommand($"录制：{captureState}。本图已有 {count} 段，自动上限 {HabitRecording.AutomaticLimit}。手动录一段请输入 css_habit once。");
            cmd.ReplyToCommand($"最近录制：{lastCapture}。");
            string source = studio.Value("OpeningSource") switch
            {
                2 => "模仿玩家路线",
                1 => "Studio 自定义分路",
                _ => "原作者路线"
            };
            bool canLearnSpawn = studio.Value("OpeningSource")==2 && studio.ApplyHabits && studio.Allows("Spawn");
            int matching = canLearnSpawn ? openings.Values.Count(o=>o.Team==p!.TeamNum && (o.Sample.HasValue || o.Learned)) : 0;
            string availability = canLearnSpawn ? $"本回合队友匹配 {matching} 名" :
                studio.Value("OpeningSource")!=2 ? "此路线模式不接管出生走位" :
                "出生位模仿需要开启学习和对应规则";
            cmd.ReplyToCommand($"开局：{source}。{availability}。本图可用出生片段 {routes.OpeningCount}，实际执行 {spawnStarts} 次 / {spawnTicks} 帧。");
            cmd.ReplyToCommand($"沿途走位复刻：累计 {routeTicks} 帧（含开局）。");
            cmd.ReplyToCommand($"持枪预瞄：本图 {routes.PreAimCount} 个角度样本，匹配 {learnedViewMatches} 次，实际提交 {learnedViewTicks} 帧。");
            cmd.ReplyToCommand($"接敌步法：本图 {routes.ContactCount} 个样本，实际执行 {learnedContactStarts} 次，横移 {learnedContactStrafeTicks} 帧，蹲姿 {learnedContactDuckTicks} 帧。");
            cmd.ReplyToCommand($"准备动作录制与复刻 {(studio.FreezeHabits?"已开启":"已关闭")}，本次保存 {freezeCaptures} 段，BOT 复刻 {freezeReplayStarts} 次 / {freezeReplayTicks} 帧。");
            foreach (var pair in states.Where(x => x.Value.Follow != null))
            {
                var run = pair.Value.Follow!;
                cmd.ReplyToCommand($"正在模仿：{learningBots.GetValueOrDefault(pair.Key,$"BOT {pair.Key}")}，已跟随 {run.Applied} 帧。");
            }
            foreach (var pair in lastLearnedByBot.OrderBy(pair=>pair.Key))
                cmd.ReplyToCommand("已执行：" + pair.Value);
            cmd.ReplyToCommand("最近开局：" + lastSpawnLearning);
            cmd.ReplyToCommand("最近路段：" + lastLearning);
        });
        AddCommand("css_habit_replay", "Execute a recording on a bot in local practice", ReplayHabit);
        AddCommand("css_habit_list", "List recordings on this map", PlaybackList);
        RegisterEventHandler<EventPlayerSpawn>((ev, _) =>
        {
            if (Host(ev.Userid) && ev.Userid!.PlayerPawn.Value is { AbsOrigin: { } at } pawn)
            {
                observedSpawnPawn = pawn.EntityHandle.Raw;
                observedSpawn = new(at.X, at.Y, at.Z);
            }
            return HookResult.Continue;
        });
        RegisterEventHandler<EventWeaponReload>((ev, _) => NoteCaptureEvent(ev.Userid, "reload", ""));
        RegisterEventHandler<EventGrenadeThrown>((ev, _) => NoteCaptureEvent(ev.Userid, "grenade_thrown", ev.Weapon));
        RegisterEventHandler<EventItemEquip>((ev, _) => NoteCaptureEvent(ev.Userid, "equip", ev.Item));
        RegisterEventHandler<EventWeaponFire>((ev, _) =>
        {
            if (captureSlot >= 0 && ev.Userid is { IsValid: true } p && p.Slot == captureSlot &&
                p.PlayerPawn.Value is { WeaponServices.ActiveWeapon.Value: { } gun } pawn && pawn.EntityHandle.Raw == capturePawn)
            {
                var v = pawn.AbsVelocity;
                shots.Add((new CCSWeaponBase(gun.Handle).AttributeManager.Item.ItemDefinitionIndex, MathF.Sqrt(v.X*v.X + v.Y*v.Y)));
            }
            if (playback is { } run && ev.Userid?.Slot == run.Slot) run.Shots++;
            return NoteCaptureEvent(ev.Userid, "weapon_fire", ev.Weapon);
        });
    }

    private HookResult NoteCaptureEvent(CCSPlayerController? p, string type, string weapon)
    {
        if (captureSlot >= 0 && p?.Slot == captureSlot && p.PlayerPawn.Value?.EntityHandle.Raw == capturePawn)
            captureEvents.Add(new(Server.TickCount, type, weapon));
        return HookResult.Continue;
    }

    private void ReadHabits()
    {
        try
        {
            learned = HabitRecording.LoadHabits(HabitFolder);
            sights = HabitRecording.LoadSights(HabitFolder, SafeMap(Server.MapName));
        }
        catch (Exception ex) { learned.Clear(); sights.Clear(); Logger.LogWarning(ex, "Unable to read practice habits"); }
    }

    private WeaponHabit? Learned(CCSPlayerPawn pawn) => studio.ApplyHabits &&
        pawn.WeaponServices?.ActiveWeapon.Value is { IsValid: true } w ?
        learned.GetValueOrDefault(new CCSWeaponBase(w.Handle).AttributeManager.Item.ItemDefinitionIndex) : null;

    private void StopBrake(int slot, State state)
    {
        if (state.BrakeToken > 0) controller!.CancelUsercmdMovement(slot, state.BrakeToken);
        state.BrakeToken = 0;
    }

    private void UpdateCapture()
    {
        PollRoutes();
        if (writing is { IsCompleted: true })
        {
            if (writing.IsFaulted)
            {
                Logger.LogError(writing.Exception, "Unable to save practice recording");
                captureCountMap = "";
                lastCapture = "写入失败，详情见插件日志";
            }
            else if (writing.IsCompletedSuccessfully)
            {
                var saved = writing.Result;
                learned = saved.Weapons;
                if (saved.Map == SafeMap(Server.MapName))
                {
                    sights = saved.Sights;
                    lastCapture = $"已保存 {saved.Name}（{saved.Frames} 帧）";
                    if (studio.ApplyHabits) LoadRoutes();
                    if (studio.TestBotEnabled) LoadTestBotCatalog();
                }
            }
            writing = null;
        }
        if (!localPractice || controller == null || roundOver) return;
        var rules = Utilities.GetGameRules();
        if (rules is not { WarmupPeriod: false } || (frozen && rules.FreezePeriod == false)) return;
        bool countdown = frozen && rules.FreezePeriod;
        if (captureSlot < 0 && (!captureOnce && !(captureOverride ?? studio.RecordHabits) ||
            frozen && !countdown || Server.CurrentTime < retryCapture)) return;
        var p = Utilities.GetPlayerFromSlot(0);
        var pawn = p?.PlayerPawn.Value;
        if (!Host(p) || p!.TeamNum is not (2 or 3) || !p.PawnIsAlive || pawn is not { IsValid: true } || frozen && !countdown ||
            !captureManual && !captureOnce && !(captureOverride ?? studio.RecordHabits))
        { FinishCapture(); return; }
        if (captureSlot >= 0)
        {
            if (captureStartedInFreeze && captureFreezeFrames == 0 && !frozen)
                captureFreezeFrames = Math.Min(4096, controller.RecordedTickCount(0));
            if (capturePawn == pawn.EntityHandle.Raw && controller.IsRecording(0) && controller.RecordedTickCount(0) < 4096)
                return;
            bool single = captureManual;
            FinishCapture();
            if (single && !(captureOverride ?? studio.RecordHabits)) return;
            retryCapture = 0;
        }
        retryCapture = Server.CurrentTime + 0.5f;
        string map = SafeMap(Server.MapName);
        if (!captureOnce && MapRecordingCount(map) >= HabitRecording.AutomaticLimit) return;
        if (controller.IsRecording(0) || controller.IsReplaying(0) || !controller.SetReplayPawn(0, pawn.Handle) ||
            !controller.StartRecord(0, RecordStart.StopAfter(4096))) return;
        captureSlot = 0;
        captureManual = captureOnce;
        captureOnce = false;
        int round = Utilities.GetGameRules()?.TotalRoundsPlayed ?? -1;
        if (captureSession.Length == 0 || captureRound != round || capturePawn != pawn.EntityHandle.Raw || captureMap != map)
            captureSession = Guid.NewGuid().ToString("N");
        captureRound = round;
        captureStart = Server.TickCount;
        captureStartedAt = DateTime.UtcNow;
        captureSpawn = observedSpawnPawn == pawn.EntityHandle.Raw ? observedSpawn : null;
        captureTeam = p.TeamNum;
        captureEvents.Clear();
        capturePawn = pawn.EntityHandle.Raw;
        captureMap = map;
        captureInterval = Server.TickInterval;
        captureStartedInFreeze = countdown;
        captureFreezeFrames = 0;
        captureStartFreezeRemaining = countdown ? FreezeRemaining(Server.CurrentTime, rules) : null;
        shots.Clear();
    }

    private void FinishCapture()
    {
        if (captureSlot < 0 || controller == null) return;
        int slot = captureSlot;
        captureSlot = -1;
        captureManual = false;
        if (captureStartedInFreeze && captureFreezeFrames == 0 && !frozen)
            captureFreezeFrames = Math.Min(4096, controller.RecordedTickCount(slot));
        controller.StopRecord(slot);
        var clip = controller.GetClip(slot);
        if (clip == null || !HabitRecording.HasUsefulInput(clip, captureInterval, captureEvents))
        {
            lastCapture = "片段过短或缺少明显操作，未保存";
            return;
        }
        var samples = shots.ToList();
        string folder = HabitFolder, map = captureMap, name = $"{map}_{DateTime.UtcNow:yyyyMMdd_HHmmss_fffffff}";
        if (captureCountMap == map) captureCount++;
        lastCapture = $"正在写入 {name}（{clip.Ticks.Length} 帧）";
        float interval = captureInterval;
        var info = new HabitRecording.ClipInfo(1, map, captureSession, captureRound, captureTeam, captureStartedAt,
            captureStart, interval, captureSpawn, captureEvents.ToArray(), captureStartFreezeRemaining, captureFreezeFrames);
        var previous = writing;
        writing = Task.Run(async () =>
        {
            if (previous != null)
            {
                try { await previous; }
                catch (Exception ex) { Logger.LogWarning(ex, "Previous practice recording could not be saved"); }
            }
            var (weapons, recent) = HabitRecording.Save(folder, map, name, interval, clip, samples, info);
            return new SavedCapture(map,name,clip.Ticks.Length,weapons,recent);
        });
    }

    private int MapRecordingCount(string map)
    {
        if (captureCountMap == map) return captureCount;
        captureCountMap = map;
        try { return captureCount = HabitRecording.CountRecordings(HabitFolder, map); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Logger.LogWarning(ex, "Unable to count practice recordings");
            return captureCount = HabitRecording.AutomaticLimit;
        }
    }

    private static string SafeMap(string name) => string.Concat(name.Select(c => char.IsAsciiLetterOrDigit(c) || c == '_' ? c : '-'));

}
