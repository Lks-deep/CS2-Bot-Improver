using System.IO.Compression;
using System.Numerics;
using System.Text.Json;
using System.Threading.Tasks;
using BotControllerApi;
using BotStudio;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Commands;
using CounterStrikeSharp.API.Modules.Utils;
using Microsoft.Extensions.Logging;
using Vector = CounterStrikeSharp.API.Modules.Utils.Vector;

namespace BotCrosshair;

public sealed partial class BotCrosshair
{
    private const ulong ReplayedButtons = (ulong)(PlayerButtons.Jump | PlayerButtons.Duck | PlayerButtons.Speed |
        PlayerButtons.Attack | PlayerButtons.Attack2 | PlayerButtons.Reload | PlayerButtons.Use);
    private sealed record PlaybackRequest(string Name, string Map, uint Host, int Slot, int Frame, int Count, Task<RecordingClip> Clip);
    private sealed class Playback(string name, RecordingClip clip, int slot, uint pawn, int frame, int end, long ai, uint host)
    {
        public readonly string Name = name;
        public readonly RecordingClip Clip = clip;
        public readonly uint Pawn = pawn, Host = host;
        public readonly int Slot = slot, First = frame, End = end;
        public readonly long Ai = ai;
        public int Index = frame, Observed, LastTick, StartTick, Subtick;
        public bool Positioned;
        public bool Issued;
        public long Movement, View, Buttons;
        public ulong Held;
        public float RenewButtons;
        public int DesiredWeapon, PreviousWeapon;
        public float NextWeaponSwitch;
        public double SumPositionSq, SumAngleSq;
        public float MaxPosition, MaxAngle;
        public int GroundMismatches, Shots, Jumps, Lands, MissingWeaponFrames;
        public bool WasGrounded = (clip.Ticks[frame].Pre.EntityFlags & 1) != 0;
        public readonly List<string> Samples = new();
    }
    private Playback? playback;
    private PlaybackRequest? requestedPlayback;

    private List<string> PlaybackFiles() =>
        Directory.Exists(HabitFolder) ? Directory.EnumerateFiles(HabitFolder, SafeMap(Server.MapName) + "_*.br")
            .OrderDescending().ToList() : [];

    private void PlaybackList(CCSPlayerController? host, CommandInfo command)
    {
        if (!Host(host)) return;
        var files = PlaybackFiles();
        if (files.Count == 0) { command.ReplyToCommand("本地图还没有录制。"); return; }
        for (int i = 0; i < Math.Min(files.Count, 12); i++)
            command.ReplyToCommand($"{i + 1}. {Path.GetFileNameWithoutExtension(files[i])}");
        command.ReplyToCommand("css_habit_replay [序号]，默认 1。正式回合阵亡后或加入观战队使用。");
    }

    private static RecordingClip ReadPlayback(string file)
    {
        using var input = File.OpenRead(file);
        using var compressed = new BrotliStream(input, CompressionMode.Decompress);
        var clip = JsonSerializer.Deserialize<RecordingClip>(compressed, HabitRecording.Json);
        if (clip == null || clip.Ticks.Length is < 2 or > 4096 || clip.Ticks.Length != clip.Commands.Length)
            throw new InvalidDataException("录制没有完整的命令帧。");
        if (clip.Ticks.Sum(frame => (long)frame.NumSubtick) != clip.Subticks.Length)
            throw new InvalidDataException("录制的 tick 内按键数据不完整。");
        return clip;
    }

    private void ReplayHabit(CCSPlayerController? host, CommandInfo command)
    {
        if (!Host(host)) return;
        if (command.ArgCount > 1 && command.GetArg(1) == "stop")
        {
            StopPlayback("手动停止");
            command.ReplyToCommand("已停止复刻。");
            return;
        }
        if (controller == null || !mapReady || frozen || Utilities.GetGameRules()?.WarmupPeriod != false)
        {
            command.ReplyToCommand("请等本机房的正式回合开始。");
            return;
        }
        if (host!.PawnIsAlive && host.TeamNum is 2 or 3)
        {
            command.ReplyToCommand("你还活着。请等阵亡后再输入，或按 M 加入观战队。自动学习无需指令。");
            return;
        }
        if (playback != null || requestedPlayback != null)
        {
            command.ReplyToCommand("已有复刻在运行。可用 css_habit_replay stop。");
            return;
        }
        if (GameRoster.Players().Any(p => !p.IsBot && p.Slot != host.Slot))
        {
            command.ReplyToCommand("请在只有你一名真人的本机房测试。");
            return;
        }
        var files = PlaybackFiles();
        string arg = command.ArgCount > 1 ? command.GetArg(1) : "";
        int slot = -1, frame = 0, count = 0;
        string? file = string.IsNullOrWhiteSpace(arg) ? files.FirstOrDefault() :
            int.TryParse(arg, out int index) && index >= 1 && index <= files.Count ? files[index-1] :
            files.FirstOrDefault(path => Path.GetFileNameWithoutExtension(path) == arg);
        if (file == null || (command.ArgCount > 2 && !int.TryParse(command.GetArg(2), out slot)) ||
            (command.ArgCount > 3 && (!int.TryParse(command.GetArg(3), out frame) || frame < 0)) ||
            (command.ArgCount > 4 && (!int.TryParse(command.GetArg(4), out count) || count <= 0)))
        {
            command.ReplyToCommand("先用 css_habit_list 查看录像。用法 css_habit_replay [序号或文件名] [BOT槽位] [起始帧] [帧数]");
            return;
        }
        requestedPlayback = new(Path.GetFileNameWithoutExtension(file), Server.MapName, host.EntityHandle.Raw,
            slot, frame, count, Task.Run(() => ReadPlayback(file)));
        command.ReplyToCommand("正在读取原始录制。");
    }

    private void UpdatePlayback()
    {
        if (requestedPlayback is { Clip.IsCompleted: true } request)
        {
            requestedPlayback = null;
            var host = Utilities.GetPlayerFromSlot(0);
            if (Host(host) && host!.EntityHandle.Raw == request.Host && !(host.PawnIsAlive && host.TeamNum is 2 or 3) &&
                !frozen && request.Map == Server.MapName)
            {
                if (!request.Clip.IsCompletedSuccessfully)
                {
                    Logger.LogWarning(request.Clip.Exception, "Unable to load rehearsal recording");
                    host.PrintToChat("[Studio] 录制读取失败。");
                }
                else
                {
                    var player = GameRoster.Players().Where(EligibleBot)
                        .Where(p => host.TeamNum is not (2 or 3) || p.TeamNum == host.TeamNum)
                        .Where(p => request.Slot < 0 || p.Slot == request.Slot)
                        .OrderByDescending(p => WeaponAvailable(p.PlayerPawn.Value!,
                            request.Clip.Result.Ticks[Math.Min(request.Frame, request.Clip.Result.Ticks.Length-1)].WeaponDefIndex))
                        .FirstOrDefault(p => CanReceiveOrder(p.Slot) && !controller!.IsRecording(p.Slot));
                    if (player == null) host.PrintToChat("[Studio] 找不到可接管的存活 BOT。");
                    else host.PrintToChat("[Studio] " + BeginPlayback(player, request.Clip.Result, request.Name, request.Frame, request.Count, request.Host));
                }
            }
        }
        if (playback is not { } run) return;
        var bot = Utilities.GetPlayerFromSlot(run.Slot);
        if (frozen || bot == null || !EligibleBot(bot) || bot.PlayerPawn.Value is not { } pawn || pawn.EntityHandle.Raw != run.Pawn)
        {
            StopPlayback("BOT 已阵亡、脱离或回合结束");
            return;
        }
        if (run.Host != 0 && (Utilities.GetPlayerFromSlot(0) is not { } hostPlayer || !Host(hostPlayer) ||
            hostPlayer.EntityHandle.Raw != run.Host || (hostPlayer.PawnIsAlive && hostPlayer.TeamNum is 2 or 3) ||
            GameRoster.Players().Any(p => !p.IsBot && p.Slot != 0)))
        {
            StopPlayback("房主已退出观战");
            return;
        }
        if (!run.Positioned)
        {
            if (Server.TickCount < run.StartTick) return;
            var start = run.Clip.Ticks[run.First].Pre;
            var origin = new Vector3(start.OriginX, start.OriginY, start.OriginZ);
            if (GameRoster.Players().FirstOrDefault(p => p.Slot != run.Slot && p.PawnIsAlive &&
                p.PlayerPawn.Value?.AbsOrigin is { } at && Vector3.DistanceSquared(Position(at), origin) < 52 * 52) is { } blocker)
            {
                StopPlayback($"起点被 {blocker.PlayerName} 占用。等他走开后重新输入复刻指令。");
                return;
            }
            pawn.Teleport(new Vector(origin.X, origin.Y, origin.Z), new QAngle(start.Pitch, start.Yaw, 0),
                new Vector(start.VelX, start.VelY, start.VelZ));
            run.Positioned = true;
            run.StartTick = Server.TickCount;
            return;
        }
        if (run.Issued && !MeasurePlayback(run, pawn)) return;
        if (run.Index == run.End) { StopPlayback("录制播放完毕"); return; }
        if (Server.TickCount == run.StartTick) return;
        int tick = Server.TickCount;
        if (run.Issued && tick != run.LastTick + 1) { StopPlayback("服务器 tick 不连续"); return; }
        run.LastTick = tick;
        var frame = run.Clip.Ticks[run.Index];
        var cmd = run.Clip.Commands[run.Index];
        float pitch = (cmd.Fields & 8) != 0 ? cmd.Pitch : frame.Post.Pitch;
        float yaw = (cmd.Fields & 8) != 0 ? cmd.Yaw : frame.Post.Yaw;
        if (!controller!.UpdateUsercmdMovement(run.Slot, run.Movement, cmd.ForwardMove, cmd.LeftMove) ||
            !controller.UpdateViewControl(run.Slot, run.View, pitch, yaw))
        {
            StopPlayback("BOT 移动或视角控制已失效");
            return;
        }
        if (pawn.Bot is { } native) SetNativeView(native, new(pitch, yaw));
        int recordedWeapon = frame.WeaponDefIndex;
        if (cmd.WeaponSelect > 0) run.DesiredWeapon = cmd.WeaponSelect;
        else if (recordedWeapon != run.PreviousWeapon) run.DesiredWeapon = recordedWeapon;
        run.PreviousWeapon = recordedWeapon;
        int desiredWeapon = run.DesiredWeapon > 0 ? run.DesiredWeapon : recordedWeapon;
        int availableDef = AvailableWeaponDef(pawn, desiredWeapon);
        bool weaponReady = desiredWeapon <= 0 || RecordedRoutes.SameHeldWeapon(controller.BotActiveWeaponDef(run.Slot), desiredWeapon);
        if (desiredWeapon > 0 && !weaponReady && availableDef > 0 && Server.CurrentTime >= run.NextWeaponSwitch)
        {
            controller.SwitchBotWeapon(run.Slot, RecordedRoutes.Weapon(availableDef));
            run.NextWeaponSwitch = Server.CurrentTime + 0.24f;
        }
        // Post.Buttons is the exact held state after this command. Treating
        // every subtick entry as a press made Attack sticky and prevented the
        // recorded release from ever throwing a grenade.
        ulong held = frame.Post.Buttons & ReplayedButtons;
        run.Subtick += (int)frame.NumSubtick;
        if (!weaponReady && desiredWeapon > 0) run.MissingWeaponFrames++;
        if (!weaponReady) held &= ~(ulong)(PlayerButtons.Attack | PlayerButtons.Attack2 | PlayerButtons.Reload);
        if (held != run.Held || (held != 0 && Server.CurrentTime >= run.RenewButtons))
        {
            if (run.Buttons > 0) controller.CancelUsercmdInjection(run.Slot, run.Buttons);
            run.Buttons = held == 0 ? 0 : controller.InjectUsercmd(run.Slot, held, 180);
            if (held != 0 && run.Buttons <= 0) { StopPlayback("按键注入失败"); return; }
            run.Held = held;
            run.RenewButtons = Server.CurrentTime + 0.12f;
        }
        run.Issued = true;
        run.Index++;
    }

    private static int AvailableWeaponDef(CCSPlayerPawn pawn, int definition)
    {
        if (definition <= 0) return 0;
        var weapons = pawn.WeaponServices?.MyWeapons;
        if (weapons == null) return 0;
        foreach (var handle in weapons)
        {
            if (handle.Value is not { IsValid: true } weapon) continue;
            int actual = weapon.AttributeManager.Item.ItemDefinitionIndex;
            if (RecordedRoutes.SameHeldWeapon(actual, definition)) return actual;
        }
        return 0;
    }

    private static bool WeaponAvailable(CCSPlayerPawn pawn, int definition) =>
        definition <= 0 || AvailableWeaponDef(pawn, definition) > 0;

    private string BeginPlayback(CCSPlayerController player, RecordingClip clip, string name, int start, int count, uint host)
    {
        if (!mapReady || frozen || controller == null || playback != null || start < 0 || start >= clip.Ticks.Length - 1 ||
            !EligibleBot(player) || !CanReceiveOrder(player.Slot))
            return "不能开始复刻，请检查回合、BOT 和起始帧。";
        var pawn = player.PlayerPawn.Value!;
        var initial = clip.Ticks[start].Pre;
        if ((initial.EntityFlags & 1) == 0) return "这段从空中开始。请选择从地面开始的录制或更早的一帧。";
        int end = count > 0 ? start + Math.Min(count, clip.Ticks.Length - start) : clip.Ticks.Length;
        var ticks = clip.Metadata?.ServerTicks;
        if (ticks != null && ticks.Length == clip.Ticks.Length &&
            Enumerable.Range(start + 1, end - start - 1).Any(i => ticks[i] >= 0 && ticks[i-1] >= 0 && ticks[i] - ticks[i-1] != 1))
            return "原录制的服务器 tick 有缺失或重复，请换一段连续录制。";
        int gun = clip.Ticks[start].WeaponDefIndex;
        if (!WeaponAvailable(pawn, gun))
            return $"BOT 缺少起始武器（编号 {gun}）。请换一名同武器 BOT，或录制一段持刀路线。";
        Release(player.Slot);
        teamOrders.Remove(player.Slot);
        openings.Remove(player.Slot);
        long ai = controller.AcquireLock(player.Slot, LockKind.All);
        if (ai <= 0) return "无法暂停该 BOT 的原生 AI。";
        var run = new Playback(name, clip, player.Slot, pawn.EntityHandle.Raw, start, end, ai, host)
        {
            DesiredWeapon = clip.Ticks[start].WeaponDefIndex,
            PreviousWeapon = clip.Ticks[start].WeaponDefIndex
        };
        playback = run;
        run.StartTick = Server.TickCount + (host == 0 ? 0 : (int)MathF.Ceiling(6f / Server.TickInterval));
        for (int i = 0; i < start; i++) run.Subtick += (int)clip.Ticks[i].NumSubtick;
        run.Movement = controller.StartUsercmdMovement(player.Slot, 0, 0);
        run.View = controller.StartViewControl(player.Slot, initial.Pitch, initial.Yaw);
        if (run.Movement <= 0 || run.View <= 0)
        {
            StopPlayback("无法建立移动和视角控制");
            return "无法建立移动和视角控制。";
        }
        // Weapon selection is driven from each recorded command frame below.
        string message = $"复刻 {player.PlayerName}（槽位 {player.Slot}），从第 {start} 帧开始。";
        return host == 0 ? message : message + $"6 秒后开始，请切到 {player.PlayerName} 的第一人称。";
    }

    private bool MeasurePlayback(Playback run, CCSPlayerPawn pawn)
    {
        if (pawn.AbsOrigin is not { } at) { StopPlayback("BOT 位置读取失败"); return false; }
        var expected = run.Clip.Ticks[run.Index - 1].Post;
        float position = Vector3.Distance(Position(at), new(expected.OriginX, expected.OriginY, expected.OriginZ));
        float angle = ReadView(pawn).OffsetTo(new(expected.Pitch, expected.Yaw)).Length();
        bool ground = pawn.GroundEntity?.IsValid == true;
        if (ground != ((expected.EntityFlags & 1) != 0)) run.GroundMismatches++;
        if (ground && !run.WasGrounded) run.Lands++;
        if (!ground && run.WasGrounded && pawn.AbsVelocity.Z > 40) run.Jumps++;
        run.WasGrounded = ground;
        run.Observed++;
        run.SumPositionSq += position * position;
        run.SumAngleSq += angle * angle;
        run.MaxPosition = Math.Max(run.MaxPosition, position);
        run.MaxAngle = Math.Max(run.MaxAngle, angle);
        var velocity = pawn.AbsVelocity;
        var view = ReadView(pawn);
        var recordedTick = run.Clip.Metadata?.ServerTicks.ElementAtOrDefault(run.Index - 1) ?? -1;
        run.Samples.Add(FormattableString.Invariant($"{run.Index-1},{recordedTick},{Server.TickCount},{at.X:F3},{at.Y:F3},{at.Z:F3},{expected.OriginX:F3},{expected.OriginY:F3},{expected.OriginZ:F3},{velocity.X:F3},{velocity.Y:F3},{velocity.Z:F3},{expected.VelX:F3},{expected.VelY:F3},{expected.VelZ:F3},{view.Pitch:F3},{view.Yaw:F3},{expected.Pitch:F3},{expected.Yaw:F3},{position:F3},{angle:F3},{(ground?1:0)},{(expected.EntityFlags & 1)}"));
        if (position <= 110f) return true;
        StopPlayback($"第 {run.Index-1} 帧偏离原路线 {position:F0} 单位");
        return false;
    }

    private void StopPlayback(string reason)
    {
        requestedPlayback = null;
        if (playback is not { } run) return;
        playback = null;
        if (controller != null)
        {
            if (run.Buttons > 0) controller.CancelUsercmdInjection(run.Slot, run.Buttons);
            if (run.Movement > 0) controller.CancelUsercmdMovement(run.Slot, run.Movement);
            if (run.View > 0) controller.StopViewControl(run.Slot, run.View);
            controller.ReleaseLock(run.Slot, run.Ai);
        }
        if (run.Observed == 0)
        {
            if (mapReady && run.Host != 0 && Utilities.GetPlayerFromSlot(0) is { } owner && owner.EntityHandle.Raw == run.Host)
                owner.PrintToChat("[Studio] " + reason);
            return;
        }
        string summary = $"{reason}，{run.Observed}/{run.End-run.First} 帧，" +
            $"位置均方根误差 {Math.Sqrt(run.SumPositionSq/run.Observed):F1}，视角均方根误差 {Math.Sqrt(run.SumAngleSq/run.Observed):F1}°。";
        summary += $" 起跳 {run.Jumps} 次，落地 {run.Lands} 次，开火 {run.Shots} 发，地面状态偏差 {run.GroundMismatches} 帧，武器未就绪 {run.MissingWeaponFrames} 帧，最大位置偏差 {run.MaxPosition:F1}，最大视角偏差 {run.MaxAngle:F1}°。";
        Logger.LogInformation("[Studio] {Playback} {Summary}", run.Name, summary);
        if (mapReady && run.Host != 0 && Utilities.GetPlayerFromSlot(0) is { } host && host.EntityHandle.Raw == run.Host)
            host.PrintToChat("[Studio] " + summary);
        string file = Path.Combine(HabitFolder, "reports", $"{run.Name}_{DateTime.UtcNow:yyyyMMdd_HHmmss_fffffff}.csv");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllLines(file, new[] { $"result,{summary.Replace(',', ' ')}",
                "frame,recorded_tick,replay_tick,x,y,z,expected_x,expected_y,expected_z,vx,vy,vz,expected_vx,expected_vy,expected_vz,pitch,yaw,expected_pitch,expected_yaw,position_error,angle_error,ground,expected_ground" }.Concat(run.Samples));
        }
        catch (IOException ex) { Logger.LogWarning(ex, "Unable to save playback comparison"); }
    }
}
