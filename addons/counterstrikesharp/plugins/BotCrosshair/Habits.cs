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
        AddCommand("css_habit_replay", "Show how to enable recorded route learning", ReplayHabit);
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
        PollRoutes();
        if (writing is { IsCompleted: true })
        {
            if (writing.IsFaulted) Logger.LogError(writing.Exception, "Unable to save practice recording");
            else { ReadHabits(); if (studio.ApplyHabits) LoadRoutes(); }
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
        if (Host(host)) info.ReplyToCommand("学习已改为自动跟随实录路线。请在 Studio 勾选「人机学习我的路线和准心」并保存，下一回合生效。");
    }
}
