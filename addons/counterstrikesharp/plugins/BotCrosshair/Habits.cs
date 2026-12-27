using System.Threading.Tasks;
using System.IO.Compression;
using System.Text.Json;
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
    private Task<RecordingClip?>? loading;
    private uint requestedHost, requestedPawn;
    private int requestedSlot;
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
        });
        AddCommand("css_habit_replay", "Replay saved practice movement on a teammate", ReplayHabit);
        RegisterEventHandler<EventWeaponFire>((ev, _) =>
        {
            if (captureSlot >= 0 && ev.Userid is { IsValid: true } p && p.Slot == captureSlot &&
                p.PlayerPawn.Value is { WeaponServices.ActiveWeapon.Value: { } gun } pawn && pawn.EntityHandle.Raw == capturePawn)
            {
                var v = pawn.AbsVelocity;
                shots.Add((new CCSWeaponBase(gun.Handle).AttributeManager.Item.ItemDefinitionIndex, MathF.Sqrt(v.X*v.X + v.Y*v.Y)));
            }
            return HookResult.Continue;
        });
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
        if (loading is { IsCompleted: true } job)
        {
            loading = null;
            var host = Utilities.GetPlayerFromSlot(0);
            var buddy = Utilities.GetPlayerFromSlot(requestedSlot);
            if (job.IsFaulted) Logger.LogWarning(job.Exception,"Practice playback failed");
            if (Host(host) && host!.EntityHandle.Raw == requestedHost)
            {
                bool started = false;
                if (job.IsCompletedSuccessfully && job.Result is { } clip && controller != null &&
                    buddy != null && EligibleBot(buddy) && buddy.TeamNum == host.TeamNum &&
                    buddy.PlayerPawn.Value is { } replayPawn && replayPawn.EntityHandle.Raw == requestedPawn &&
                    !controller.IsReplaying(buddy.Slot) && !controller.IsRecording(buddy.Slot) && !controller.IsLocked(buddy.Slot,LockKind.All))
                {
                    Release(buddy.Slot);
                    started = controller.SetReplayPawn(buddy.Slot,replayPawn.Handle) && controller.LoadReplay(buddy.Slot,clip) && controller.StartReplay(buddy.Slot);
                }
                host.PrintToChat(started ? $"[Studio] 正在回放，观战 {buddy!.PlayerName}。" : "[Studio] 回放未能启动，检查片段和队友状态。");
            }
        }
        if (writing is { IsCompleted: true })
        {
            if (writing.IsFaulted) Logger.LogError(writing.Exception, "Unable to save practice recording");
            else ReadHabits();
            writing = null;
        }
        if (!localPractice || controller == null) return;
        if (captureSlot < 0 && (!(captureOverride ?? studio.RecordHabits) || frozen || writing != null || Server.CurrentTime < retryCapture)) return;
        var p = Utilities.GetPlayerFromSlot(0);
        var pawn = p?.PlayerPawn.Value;
        if (!Host(p) || p!.TeamNum is not (2 or 3) || !p.PawnIsAlive || pawn is not { IsValid: true } || frozen || !(captureOverride ?? studio.RecordHabits))
        { FinishCapture(); return; }
        if (captureSlot >= 0)
        {
            if (capturePawn != pawn.EntityHandle.Raw || !controller.IsRecording(0) || controller.RecordedTickCount(0) >= 4096)
                FinishCapture();
            return;
        }
        retryCapture = Server.CurrentTime + 0.5f;
        if (controller.IsRecording(0) || controller.IsReplaying(0) || !controller.SetReplayPawn(0, pawn.Handle) ||
            !controller.StartRecord(0, RecordStart.StopAfter(4096))) return;
        captureSlot = 0;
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
        writing = Task.Run(() => HabitRecording.Save(folder, map, name, interval, clip, samples));
    }

    private static string SafeMap(string name) => string.Concat(name.Select(c => char.IsAsciiLetterOrDigit(c) || c == '_' ? c : '-'));

    private void ReplayHabit(CCSPlayerController? host, CommandInfo info)
    {
        if (!Host(host) || controller == null) return;
        if (!Directory.Exists(HabitFolder)) { info.ReplyToCommand("尚无本机录制。"); return; }
        if (loading != null) { info.ReplyToCommand("正在读取上一段回放。"); return; }
        string prefix = SafeMap(Server.MapName) + "_";
        string name = info.ArgCount >= 2 ? info.GetArg(1) : "";
        if (name == "") name = Path.GetFileNameWithoutExtension(Directory.EnumerateFiles(HabitFolder, prefix + "*.br").OrderDescending().FirstOrDefault()) ?? "";
        if (!name.StartsWith(prefix, StringComparison.Ordinal) || name.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-')))
        { info.ReplyToCommand("请选择本地图已经保存的片段。"); return; }
        var buddy = BotStudio.GameRoster.Players().FirstOrDefault(p => EligibleBot(p) && p.TeamNum == host!.TeamNum &&
            !controller.IsReplaying(p.Slot) && !controller.IsRecording(p.Slot) && !controller.IsLocked(p.Slot,LockKind.All));
        if (buddy == null) { info.ReplyToCommand("需要一名存活且空闲的同队人机。"); return; }
        requestedHost = host!.EntityHandle.Raw;
        requestedPawn = buddy.PlayerPawn.Value!.EntityHandle.Raw;
        requestedSlot = buddy.Slot;
        string path = Path.Combine(HabitFolder, name + ".br");
        loading = Task.Run(() =>
        {
            using var file = File.OpenRead(path);
            using var compressed = new BrotliStream(file, CompressionMode.Decompress);
            var clip = JsonSerializer.Deserialize<RecordingClip>(compressed, HabitRecording.Json);
            if (clip == null || clip.Ticks.Length is < 1 or > 4096 || clip.Commands.Length != clip.Ticks.Length)
                throw new InvalidDataException();
            return (RecordingClip?)clip;
        });
        info.ReplyToCommand($"正在读取 {name}，准备观战 {buddy.PlayerName}。");
    }
}
