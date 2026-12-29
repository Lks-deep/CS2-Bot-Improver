using System.Numerics;
using System.Threading.Tasks;
using BotControllerApi;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using Microsoft.Extensions.Logging;

namespace BotCrosshair;

public sealed partial class BotCrosshair
{
    private RecordedRoutes routes = new();
    private Task<RecordedRoutes>? readingRoutes;
    private bool reloadRoutes;
    private int spawnStarts, spawnTicks;
    private string lastSpawnLearning = "本地图还没有执行出生点模仿";
    private string lastLearning = "本地图还没有实际跟随";
    private readonly Dictionary<int,string> learningBots = new();
    private readonly Dictionary<int,string> lastLearnedByBot = new();

    private void LogLearning(int slot, RouteFollow run)
    {
        string name = Utilities.GetPlayerFromSlot(slot)?.PlayerName ?? $"BOT {slot}";
        learningBots[slot] = name;
        Logger.LogInformation("[Studio Learning] {Bot} began {Mode} with {Count} frames", name,
            run.FromSpawn ? "spawn" : "route", run.Run.Frames.Length-run.Index);
    }

    private int routeStarts, routeTicks, routeJumps, learnedViewMatches, learnedViewTicks, verifiedExitTicks;
    private readonly Dictionary<int,(nint Pawn,float Until)> routeRetry = new();
    private sealed class RouteFollow(RecordedRoutes.Entry entry,Vector3 goal,float now)
    {
        public readonly RecordedRoutes.PathRun Run=entry.Run;
        public int Index=entry.Index;
        public readonly float TimeOrigin=now-entry.Run.Frames[entry.Index].Time;
        public readonly float Began=now;
        public Vector2 ViewOffset;
        public float BlendSeconds;
        public Vector3 Goal = goal;
        public bool FromSpawn;
        public int LastWeapon;
        public long WeaponLock;
        public long Move, Buttons, ReleasedButtons;
        public int Applied;
        public double PositionError, AngleError;
        public ulong Held;
        public float Renew;
    }

    private void LoadRoutes()
    {
        if (readingRoutes != null) {reloadRoutes=true;return;}
        string folder=HabitFolder, map=SafeMap(Server.MapName);
        readingRoutes=Task.Run(()=>RecordedRoutes.Load(folder,map));
    }

    private void PollRoutes()
    {
        if (readingRoutes is not {IsCompleted:true} job) return;
        readingRoutes=null;
        if (job.IsCompletedSuccessfully) routes=job.Result;
        else Logger.LogWarning(job.Exception,"Unable to load recorded routes");
        if(reloadRoutes){reloadRoutes=false; LoadRoutes();}
    }

    private void LeaveRoute(int slot,State s,string reason="接敌、回合变化或路线已改变")
    {
        if(s.Follow is not {} f) return;
        if(f.Move>0) controller!.CancelUsercmdMovement(slot,f.Move);
        if(f.Buttons>0) controller!.CancelUsercmdInjection(slot,f.Buttons);
        if(f.ReleasedButtons>0) controller!.CancelUsercmdSuppression(slot,f.ReleasedButtons);
        if(f.WeaponLock>0) controller!.ReleaseLock(slot,f.WeaponLock);
        if (mapReady && Utilities.GetPlayerFromSlot(slot)?.PlayerPawn.Value is { IsValid:true, Bot:{} bot } pawn && pawn.Handle==s.Pawn)
        {
            s.View=ReadView(pawn);
            StopView(slot,s,bot);
        }
        else if(s.ViewToken>0) {controller!.StopViewControl(slot,s.ViewToken);s.ViewToken=0;}
        if (f.Applied > 0)
        {
            string name = learningBots.GetValueOrDefault(slot, $"BOT {slot}");
            lastLearning = $"{name} · {f.Applied} 帧 · 平均位置偏差 {f.PositionError/f.Applied:F1} · 视角偏差 {f.AngleError/f.Applied:F1}° · {reason}";
            lastLearnedByBot[slot] = lastLearning;
            if (f.FromSpawn) lastSpawnLearning = lastLearning;
            Logger.LogInformation("[Studio Learning] {Result}", lastLearning);
        }
        learningBots.Remove(slot);
        s.Follow=null;
        if (mapReady)
        {
            s.NextRoute=Server.CurrentTime+(reason=="录制结束" ? 0.5f : 1.35f);
            routeRetry[slot]=(s.Pawn,s.NextRoute);
        }
    }

    private bool AimAtExit(int slot,State s,CCSPlayerPawn pawn,CCSBot bot,Vector3 pos,Vector3 movement,
        Vector3 eye,Vector3 focus,CCSWeaponBase weapon,float now,float dt,Func<Vector3,bool> clearExit)
    {
        Aim goal=Aim.Toward(focus-eye);
        bool useRecording=studio.ApplyHabits && studio.Allows("Sight") && s.Action==0 &&
            movement.LengthSquared()>=65*65 && !pawn.IsScoped;
        if (!useRecording)
        {
            if (!AssistView(slot,s,pawn,bot,goal,now,dt)) return false;
            verifiedExitTicks++;
            return true;
        }
        int gun=weapon.AttributeManager.Item.ItemDefinitionIndex;
        float heading=Aim.Toward(movement).Yaw;
        bool Matches(HabitRecording.Sight sample) => sample.Gun==gun &&
            Vector3.DistanceSquared(pos,new(sample.X,sample.Y,sample.Z))<80*80 &&
            MathF.Abs(sample.Z-pos.Z)<18 && MathF.Abs(Aim.Wrap(sample.Heading-heading))<24 &&
            goal.OffsetTo(new(sample.Pitch,sample.Yaw)).Length()<8f;
        if (now>=s.NextHabitSample || s.HabitSight is { } old && !Matches(old))
        {
            s.NextHabitSample=now+0.30f;
            var sample=HabitRecording.Match(sights.Where(Matches),gun,pos,heading,goal);
            if (sample==null && routes.Match(pos,pos+Vector3.Normalize(movement)*450,gun,goal) is { } route)
            {
                var f=route.Run.Frames[route.Index];
                sample=new(gun,f.Pos.X,f.Pos.Y,f.Pos.Z,heading,f.View.Pitch,f.View.Yaw);
            }
            s.HabitSight=sample!=null && Matches(sample) ? sample : null;
            if (s.HabitSight!=null) learnedViewMatches++;
        }
        bool recorded=false;
        if (s.HabitSight is { } target && Matches(target))
        {
            float radians=MathF.PI/180f, pitch=target.Pitch*radians, yaw=target.Yaw*radians;
            var direction=new Vector3(MathF.Cos(pitch)*MathF.Cos(yaw),MathF.Cos(pitch)*MathF.Sin(yaw),-MathF.Sin(pitch));
            if (clearExit(eye+direction*Vector3.Distance(eye,focus)))
            {
                goal=new(target.Pitch,target.Yaw);
                recorded=true;
            }
        }
        if (!AssistView(slot,s,pawn,bot,goal,now,dt)) return false;
        if (recorded) learnedViewTicks++;
        verifiedExitTicks++;
        return true;
    }

    private bool FollowRoute(int slot,State s,CCSPlayerPawn pawn,CCSBot bot,Vector3 pos,Vector3 goal,int gun,float now,float dt,RecordedRoutes.Entry? spawn=null)
    {
        if(s.Follow==null)
        {
            if(!spawn.HasValue && (now<s.NextRoute || routeRetry.TryGetValue(slot,out var retry) && retry.Pawn==pawn.Handle && now<retry.Until)) return false;
            s.NextRoute=now+0.24f;
            if((spawn ?? routes.Match(pos,goal,gun,ReadView(pawn),0.48f)) is not {} entry) return false;
            StopActions(slot,s);
            StopWalking(slot,s);
            StopOpeningRun(slot,s);
            StopTravelRun(slot,s);
            StopFollowingSteps(slot,s);
            if (s.HopBlock > 0)
            {
                controller!.CancelUsercmdSuppression(slot,s.HopBlock);
                s.HopBlock=0;
            }
            UnlockKnife(slot,s);
            s.View=ReadView(pawn);
            s.Velocity=Vector2.Zero;
            s.Follow=new(entry,goal,now) { FromSpawn=spawn.HasValue };
            s.Follow.ViewOffset=entry.Run.Frames[entry.Index].View.OffsetTo(s.View);
            s.Follow.BlendSeconds=Math.Clamp(s.Follow.ViewOffset.Length()/145f,0.12f,0.48f);
            routeStarts++;
            LogLearning(slot,s.Follow);
        }
        var f=s.Follow;
        var frames=f.Run.Frames;
        float t=now-f.TimeOrigin;
        ulong edge=0;
        while(f.Index+1<frames.Length && frames[f.Index+1].Time<=t)
        {
            edge |= frames[f.Index+1].Buttons & ~frames[f.Index].Buttons;
            f.Index++;
        }
        var k=frames[f.Index];
        var error=k.Pos-pos;
        bool missingWeapon=!f.FromSpawn && k.Gun!=RecordedRoutes.Weapon(gun) && !WeaponAvailable(pawn,k.Gun);
        if(f.Index+1==frames.Length || missingWeapon ||
            error.LengthSquared()>75*75 || MathF.Abs(error.Z)>42)
        {
            string reason = f.Index+1==frames.Length ? "录制结束" :
                missingWeapon ? "录制所用武器已不在背包" : $"位置偏差 {error.Length():F1}";
            LeaveRoute(slot,s,reason);
            return false;
        }
        if (k.Gun != f.LastWeapon)
        {
            f.LastWeapon = k.Gun;
            if (f.WeaponLock > 0) controller!.ReleaseLock(slot,f.WeaponLock);
            f.WeaponLock = 0;
            if (k.Gun is not (43 or 44 or 45 or 46 or 47 or 48) && WeaponAvailable(pawn,k.Gun) &&
                controller!.GetWeaponLock(slot)==LockTarget.None)
            {
                if (RecordedRoutes.Weapon(gun)!=k.Gun) controller.SwitchBotWeapon(slot,k.Gun);
                var item=pawn.WeaponServices?.MyWeapons.Select(h=>h.Value)
                    .Where(w=>w is { IsValid:true }).Select(w=>new CCSWeaponBase(w!.Handle))
                    .FirstOrDefault(w=>RecordedRoutes.Weapon(w.AttributeManager.Item.ItemDefinitionIndex)==k.Gun);
                LockTarget target=item?.VData?.GearSlot switch
                {
                    gear_slot_t.GEAR_SLOT_RIFLE=>LockTarget.Slot1,
                    gear_slot_t.GEAR_SLOT_PISTOL=>LockTarget.Slot2,
                    gear_slot_t.GEAR_SLOT_KNIFE=>LockTarget.Slot3,
                    _=>LockTarget.None
                };
                if (target!=LockTarget.None) f.WeaponLock=controller.AcquireLock(slot,target);
            }
        }
        if (!f.FromSpawn && Vector3.DistanceSquared(f.Goal, goal) > 96 * 96)
        {
            var recordedDirection = frames[Math.Min(f.Index + 18, frames.Length - 1)].Pos - k.Pos;
            if (Vector3.Dot(recordedDirection, goal - pos) <= 0)
            {
                LeaveRoute(slot,s);
                return false;
            }
            f.Goal = goal;
        }
        var next=frames[f.Index+1];
        float fraction=Math.Clamp((t-k.Time)/(next.Time-k.Time),0,1);
        var view=new Aim(float.Lerp(k.View.Pitch,next.View.Pitch,fraction),Aim.Wrap(k.View.Yaw + Aim.Wrap(next.View.Yaw-k.View.Yaw)*fraction));
        // Remove the initial angular offset smoothly while preserving the recorded
        // turn itself and its timing, including the original jump or corner check.
        float blend=Math.Clamp((now-f.Began)/f.BlendSeconds,0,1);
        float fade=1-blend*blend*(3-2*blend);
        s.View=new(Math.Clamp(view.Pitch+f.ViewOffset.X*fade,-89,89),Aim.Wrap(view.Yaw+f.ViewOffset.Y*fade));
        if(!DriveView(slot,s,bot)) {LeaveRoute(slot,s);return false;}
        float yaw=k.View.Yaw*MathF.PI/180;
        var ahead=new Vector2(MathF.Cos(yaw),MathF.Sin(yaw));
        var left=new Vector2(-ahead.Y,ahead.X);
        var command=ahead*k.Forward+left*k.Left;
        error = Vector3.Lerp(k.Pos, next.Pos, fraction) - pos;
        command+=Vector2.Clamp(new(error.X/48,error.Y/48),new(-0.55f),new(0.55f));
        float actual=s.View.Yaw*MathF.PI/180;
        ahead=new(MathF.Cos(actual),MathF.Sin(actual));
        left=new(-ahead.Y,ahead.X);
        float forward=Math.Clamp(Vector2.Dot(command,ahead),-1,1), side=Math.Clamp(Vector2.Dot(command,left),-1,1);
        if(f.Move<=0) f.Move=controller!.StartUsercmdMovement(slot,forward,side);
        else if(!controller!.UpdateUsercmdMovement(slot,f.Move,forward,side)){LeaveRoute(slot,s);return false;}
        if(f.Move<=0){LeaveRoute(slot,s);return false;}
        const ulong movementButtons = (ulong)(PlayerButtons.Jump | PlayerButtons.Duck | PlayerButtons.Speed);
        ulong mask=(k.Buttons | (edge & (ulong)PlayerButtons.Jump)) & movementButtons;
        if ((mask & (ulong)PlayerButtons.Speed) != 0)
        {
            StopOpeningRun(slot,s);
            StopTravelRun(slot,s);
            StopFollowingSteps(slot,s);
        }
        if (mask != f.Held || f.ReleasedButtons == 0 && mask != movementButtons)
        {
            if (f.ReleasedButtons > 0) controller!.CancelUsercmdSuppression(slot,f.ReleasedButtons);
            ulong released = movementButtons & ~mask;
            f.ReleasedButtons = released == 0 ? 0 : controller!.StartUsercmdSuppression(slot,released);
        }
        if(mask!=f.Held || (mask!=0 && now>=f.Renew))
        {
            if(f.Buttons>0) controller!.CancelUsercmdInjection(slot,f.Buttons);
            f.Buttons=mask==0 ? 0 : controller!.InjectUsercmd(slot,mask,160);
            if((mask & ~f.Held & (ulong)PlayerButtons.Jump)!=0 && f.Buttons>0) routeJumps++;
            f.Held=mask;f.Renew=now+0.12f;
        }
        f.Applied++;
        f.PositionError += error.Length();
        f.AngleError += ReadView(pawn).OffsetTo(k.View).Length();
        if (f.FromSpawn) spawnTicks++;
        routeTicks++;
        return true;
    }
}
