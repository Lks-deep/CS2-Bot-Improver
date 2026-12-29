using System.Numerics;
using System.Text.Json;
using BotControllerApi;
using BotStudio;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Utils;
using Microsoft.Extensions.Logging;

namespace BotCrosshair;

public sealed partial class BotCrosshair
{
    private readonly List<FreezeRecording.Frame> freezeFrames = new();
    private uint freezeCapturePawn;
    private byte freezeCaptureTeam;
    private Vector3 freezeCapturePosition;
    private bool freezeCaptureFinished;
    private int freezeCaptures, freezeReplayStarts, freezeReplayTicks;
    private string FreezeFolder => Path.Combine(HabitFolder,"freeze");

    private void CaptureFreezeFrame(float now, CCSGameRules rules)
    {
        if (!studio.FreezeHabits || freezeCaptureFinished ||
            Utilities.GetPlayerFromSlot(0) is not { PawnIsAlive:true, TeamNum:2 or 3 } host || !Host(host) ||
            host.PlayerPawn.Value is not { IsValid:true, AbsOrigin:{ } at } pawn) return;
        float remaining=FreezeRemaining(now,rules);
        if (remaining>rules.FreezeTime) return;
        if (remaining<=(studio.Allows("FreezeFace") ? 3 : 0) || freezeFrames.Count>=2048)
        {
            SaveFreezeCapture();
            return;
        }
        if (freezeCapturePawn!=pawn.EntityHandle.Raw)
        {
            freezeFrames.Clear();
            freezeCapturePawn=pawn.EntityHandle.Raw;
            freezeCaptureTeam=host.TeamNum;
            freezeCapturePosition=Position(at);
        }
        Aim view=ReadView(pawn);
        var buttons=host.Buttons;
        freezeFrames.Add(new(MathF.Max(0,rules.FreezeTime-remaining),view.Pitch,view.Yaw,(int)FreezeSlot(pawn.WeaponServices?.ActiveWeapon.Value),
            (buttons & PlayerButtons.Duck)!=0,(buttons & PlayerButtons.Inspect)!=0));
    }

    private void SaveFreezeCapture()
    {
        if (freezeCaptureFinished) return;
        freezeCaptureFinished=true;
        var at=freezeCapturePosition;
        var clip=FreezeRecording.Trim(freezeCaptureTeam,at.X,at.Y,at.Z,freezeFrames);
        freezeFrames.Clear();
        if (clip==null) return;
        try
        {
            string map=SafeMap(Server.MapName);
            string name=$"{map}_{clip.Team}_{DateTime.UtcNow:yyyyMMdd_HHmmss_fffffff}.json";
            StudioSettings.SaveFile(Path.Combine(FreezeFolder,name),JsonSerializer.Serialize(clip));
            freezeCaptures++;
            Utilities.GetPlayerFromSlot(0)?.PrintToChat($"[Studio] 已保存准备动作（{clip.Frames.Length} 帧）。下回合可由同队 BOT 复刻。");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { Logger.LogWarning(ex,"Unable to save prep recording"); }
    }

    private static LockTarget FreezeSlot(CBasePlayerWeapon? active)
    {
        if (active is not {IsValid:true}) return LockTarget.None;
        return new CCSWeaponBase(active.Handle).VData?.GearSlot switch
        {
            gear_slot_t.GEAR_SLOT_RIFLE => LockTarget.Slot1,
            gear_slot_t.GEAR_SLOT_PISTOL => LockTarget.Slot2,
            gear_slot_t.GEAR_SLOT_KNIFE => LockTarget.Slot3,
            _ => LockTarget.None
        };
    }

    private void ReplayFreeze(int slot, State state, CCSPlayerPawn pawn, CCSBot bot, FreezeActor actor, float now)
    {
        var frames=actor.Recording!.Frames;
        float elapsed=now-actor.Start;
        while (actor.RecordIndex<frames.Length-2 && frames[actor.RecordIndex+1].Time<=elapsed) actor.RecordIndex++;
        var current=frames[actor.RecordIndex];
        var next=frames[actor.RecordIndex+1];
        float fraction=Math.Clamp((elapsed-current.Time)/(next.Time-current.Time),0,1);
        Vector2 blend=current.View.OffsetTo(next.View)*fraction;
        Vector2 offset=frames[0].View.OffsetTo(actor.Initial);
        if (actor.AtRecordedSpawn) offset*=1-EaseFreeze(elapsed/0.17f);
        state.View=new(Math.Clamp(current.Pitch+blend.X+offset.X,-89,89),Aim.Wrap(current.Yaw+blend.Y+offset.Y));
        PublishFreezeView(slot,state,pawn,bot);
        freezeReplayTicks++;

        var target=(LockTarget)current.Weapon;
        if (target!=actor.AwaitedWeapon)
        {
            actor.AwaitedWeapon=target;
            ReleaseFreezeWeapon(slot,state);
            if (studio.Allows("Switch") && target!=LockTarget.None && controller!.GetWeaponLock(slot)==LockTarget.None &&
                pawn.WeaponServices?.MyWeapons.Any(handle=>FreezeSlot(handle.Value)==target)==true)
                state.FreezeWeaponToken=controller.AcquireLock(slot,target);
        }
        if (current.Duck && studio.Allows("Crouch"))
        {
            if (state.ActionButton<=0 || now>=actor.NextDuck)
            {
                if (state.ActionButton>0) controller!.CancelUsercmdInjection(slot,state.ActionButton);
                state.ActionButton=controller!.InjectUsercmd(slot,(ulong)PlayerButtons.Duck,200);
                actor.NextDuck=now+0.14f;
            }
        }
        else if (state.ActionButton>0)
        {
            controller!.CancelUsercmdInjection(slot,state.ActionButton);
            state.ActionButton=0;
        }
        if (current.Inspect && !actor.Pressed && studio.Inspect && studio.Allows("FreezeInspect"))
            state.InspectButton=controller!.InjectUsercmd(slot,(ulong)PlayerButtons.Inspect,85);
        actor.Pressed=current.Inspect;
    }
}
