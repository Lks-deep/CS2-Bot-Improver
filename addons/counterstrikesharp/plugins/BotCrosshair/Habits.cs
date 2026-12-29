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
    private string captureMap = "";
    private float captureInterval, retryCapture;
    private Task? writing;
    private string captureSession = "";
    private int captureRound, captureStart;
    private byte captureTeam;
    private uint observedSpawnPawn;
    private HabitRecording.Point? observedSpawn, captureSpawn;
    private DateTime captureStartedAt;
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
        AddCommand("css_habit", "Practice recording: on, off, status", (p, cmd) =>
        {
            if (!Host(p)) return;
            string mode = cmd.ArgCount > 1 ? cmd.GetArg(1) : "";
            if (mode == "on") captureOverride = true;
            if (mode == "off") { captureOverride = false; FinishCapture(); }
            cmd.ReplyToCommand($"学习录制 {(captureOverride ?? studio.RecordHabits ? "已开启" : "已关闭")}，{(captureSlot >= 0 ? "正在录制" : "等待存活的正式回合")}。");
            cmd.ReplyToCommand($"自动模仿 {(studio.ApplyHabits ? "已开启" : "已关闭")}，本图可用出生片段 {routes.OpeningCount}，实际开始 {spawnStarts} 次，跟随 {spawnTicks} 帧；普通路段 {routeStarts} 次 / {routeTicks} 帧。");
            cmd.ReplyToCommand($"沿途准心学习：匹配 {learnedViewMatches} 次，实际提交 {learnedViewTicks} 帧。");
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
            if (writing.IsFaulted) Logger.LogError(writing.Exception, "Unable to save practice recording");
            else { ReadHabits(); if (studio.ApplyHabits) LoadRoutes(); }
            writing = null;
        }
        if (!localPractice || controller == null) return;
        if (captureSlot < 0 && (!(captureOverride ?? studio.RecordHabits) || frozen || Server.CurrentTime < retryCapture)) return;
        var p = Utilities.GetPlayerFromSlot(0);
        var pawn = p?.PlayerPawn.Value;
        if (!Host(p) || p!.TeamNum is not (2 or 3) || !p.PawnIsAlive || pawn is not { IsValid: true } || frozen || !(captureOverride ?? studio.RecordHabits))
        { FinishCapture(); return; }
        if (captureSlot >= 0)
        {
            if (capturePawn == pawn.EntityHandle.Raw && controller.IsRecording(0) && controller.RecordedTickCount(0) < 4096)
                return;
            FinishCapture();
            retryCapture = 0;
        }
        retryCapture = Server.CurrentTime + 0.5f;
        if (controller.IsRecording(0) || controller.IsReplaying(0) || !controller.SetReplayPawn(0, pawn.Handle) ||
            !controller.StartRecord(0, RecordStart.StopAfter(4096))) return;
        captureSlot = 0;
        int round = Utilities.GetGameRules()?.TotalRoundsPlayed ?? -1;
        if (captureSession.Length == 0 || captureRound != round || capturePawn != pawn.EntityHandle.Raw || captureMap != SafeMap(Server.MapName))
            captureSession = Guid.NewGuid().ToString("N");
        captureRound = round;
        captureStart = Server.TickCount;
        captureStartedAt = DateTime.UtcNow;
        captureSpawn = observedSpawnPawn == pawn.EntityHandle.Raw ? observedSpawn : null;
        captureTeam = p.TeamNum;
        captureEvents.Clear();
        capturePawn = pawn.EntityHandle.Raw;
        captureMap = SafeMap(Server.MapName);
        captureInterval = Server.TickInterval;
        shots.Clear();
    }

    private void FinishCapture()
    {
        if (captureSlot < 0 || controller == null) return;
        int slot = captureSlot;
        captureSlot = -1;
        controller.StopRecord(slot);
        var clip = controller.GetClip(slot);
        if (clip == null || clip.Ticks.Length == 0 || clip.Commands.Length != clip.Ticks.Length) return;
        var samples = shots.ToList();
        string folder = HabitFolder, map = captureMap, name = $"{map}_{DateTime.UtcNow:yyyyMMdd_HHmmss_fffffff}";
        float interval = captureInterval;
        var info = new HabitRecording.ClipInfo(1, map, captureSession, captureRound, captureTeam, captureStartedAt,
            captureStart, interval, captureSpawn, captureEvents.ToArray());
        var previous = writing;
        writing = Task.Run(async () =>
        {
            if (previous != null)
            {
                try { await previous; }
                catch (Exception ex) { Logger.LogWarning(ex, "Previous practice recording could not be saved"); }
            }
            HabitRecording.Save(folder, map, name, interval, clip, samples, info);
        });
    }

    private static string SafeMap(string name) => string.Concat(name.Select(c => char.IsAsciiLetterOrDigit(c) || c == '_' ? c : '-'));

}
