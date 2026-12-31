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

    private int routeStarts, routeTicks, routeJumps, learnedViewMatches, learnedViewTicks, verifiedExitTicks, learnedUtilityThrows;
    private int learnedContactStarts, learnedContactTicks, learnedContactDuckTicks, learnedContactStrafeTicks;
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
        public int UtilityWeapon, ReleasedUtility;
        public long UtilityAttack;
        public float UtilityNextSwitch, UtilityEquippedAt, UtilityReleaseUntil;
        public long Move, Buttons, ReleasedButtons;
        public int Applied;
        public double PositionError, AngleError;
        public ulong Held;
        public float Renew;
    }

    private sealed class ContactSteps(RecordedRoutes.ContactSample sample,Vector3 position,float yawOffset,float now)
    {
        public readonly RecordedRoutes.ContactSample Sample=sample;
        public readonly Vector3 Origin=position;
        public readonly float YawOffset=yawOffset;
        public readonly float Started=now;
        public int Frame;
        public long Move, Duck;
        public float RenewDuck;
        public bool Counted;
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
        if(f.UtilityAttack>0) controller!.CancelUsercmdInjection(slot,f.UtilityAttack);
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
        bool recorded=false;
        if (studio.ApplyHabits && studio.Allows("Sight") && s.Action==0 &&
            !pawn.IsScoped && !bot.EyeAnglesUnderPathFinderControl && !bot.IsOpeningDoor)
        {
            int gun=weapon.AttributeManager.Item.ItemDefinitionIndex;
            float? heading=movement.LengthSquared()>=38*38 ? Aim.Toward(movement).Yaw : null;
            bool crouched=pawn.ViewOffset.Z<55;
            Vector3? Accept(RecordedRoutes.PreAim sample)
            {
                Vector3 offset=sample.Position-pos;
                if (!RecordedRoutes.SimilarGun(sample.Gun,gun) || MathF.Abs(offset.Z)>14 ||
                    offset.LengthSquared()>78*78 || heading.HasValue && sample.Heading.HasValue &&
                    MathF.Abs(Aim.Wrap(sample.Heading.Value-heading.Value))>102) return null;
                return RecordedRoutes.ProjectPreAim(sample,eye,focus);
            }
            static RecordedRoutes.PreAim FromSight(HabitRecording.Sight s) => new(new(s.X,s.Y,s.Z),
                new(s.Pitch,s.Yaw),s.Gun,float.IsFinite(s.Heading) ? s.Heading : null,s.Duck);

            var point=s.HabitSight is { } current ? Accept(FromSight(current)) : null;
            if (point.HasValue && !clearExit(point.Value)) point=null;
            if (now>=s.NextHabitSample)
            {
                s.NextHabitSample=now+(point.HasValue ? 0.35f : 0.22f);
                var candidates=routes.PreAimNear(pos,gun,heading)
                    .Concat(sights.Select(FromSight))
                    .Select(sample=>(Sample:sample,Point:Accept(sample)))
                    .Where(pair=>pair.Point.HasValue)
                    .Select(pair=>(pair.Sample,Point:pair.Point!.Value,
                        Score:Vector3.DistanceSquared(pos,pair.Sample.Position) +
                        Vector3.DistanceSquared(focus,pair.Point.Value)*0.28f +
                        (pair.Sample.Gun==gun ? 0 : 160) + (pair.Sample.Duck==crouched ? 0 : 140)))
                    .OrderBy(pair=>pair.Score).Take(8);
                foreach (var candidate in candidates)
                {
                    if (!clearExit(candidate.Point)) continue;
                    var selected=candidate.Sample;
                    // Keep a valid sample as the bot crosses adjacent recording cells.
                    if (point.HasValue && Vector3.DistanceSquared(point.Value,candidate.Point)<12*12) break;
                    s.HabitSight=new(selected.Gun,selected.Position.X,selected.Position.Y,selected.Position.Z,
                        selected.Heading ?? float.NaN,selected.View.Pitch,selected.View.Yaw,selected.Duck);
                    point=candidate.Point;
                    learnedViewMatches++;
                    break;
                }
            }
            if (point.HasValue)
            {
                goal=Aim.Toward(point.Value-eye);
                recorded=true;
            }
            else
            {
                s.HabitSight=null;
            }
        }
        if (!AssistView(slot,s,pawn,bot,goal,now,dt)) return false;
        if (recorded) learnedViewTicks++;
        verifiedExitTicks++;
        return true;
    }

    private bool TryRecordedContactSteps(int slot,State state,CCSPlayerPawn pawn,CCSBot bot,Vector3 position,Vector3 eye,
        Vector3 aimPoint,CCSWeaponBase weapon,float now,Func<Vector3,float> trace)
    {
        if (CustomCombat || !studio.ApplyHabits || !studio.Allows("GunHabit") || bot.IsOpeningDoor || bot.IsStuck ||
            bot.EyeAnglesUnderPathFinderControl || pawn.IsScoped || weapon.InReload || state.BrakeToken>0 ||
            pawn.GroundEntity?.IsValid!=true || Position(pawn.AbsVelocity).LengthSquared()>155*155 ||
            (weapon.VData?.GearSlot is not (gear_slot_t.GEAR_SLOT_RIFLE or gear_slot_t.GEAR_SLOT_PISTOL)))
        {
            StopRecordedContactSteps(slot,state);
            return false;
        }

        Aim actual=ReadView(pawn), target=Aim.Toward(aimPoint-eye);
        int gun=weapon.AttributeManager.Item.ItemDefinitionIndex;
        if (actual.OffsetTo(target).LengthSquared()>34*34)
        {
            StopRecordedContactSteps(slot,state);
            return false;
        }
        if (state.Contact is not {} move)
        {
            if (now<state.NextContactSteps) return false;
            state.NextContactSteps=now+0.45f;
            if (routes.MatchContact(position,gun,target) is not {} sample) return false;
            move=new(sample,position,Aim.Wrap(target.Yaw-sample.Anchor.View.Yaw),now);
            state.Contact=move;
            state.NextContactSteps=now+2.6f;
        }
        var frames=move.Sample.Frames;
        float time=frames[0].Time+now-move.Started;
        if (time>=frames[^1].Time || Vector3.DistanceSquared(move.Origin,position)>64*64 ||
            MathF.Abs(move.Origin.Z-position.Z)>16f || !RecordedRoutes.SimilarGun(move.Sample.Anchor.Gun,gun) ||
            MathF.Abs(Aim.Wrap(target.Yaw-move.Sample.Anchor.View.Yaw-move.YawOffset))>28f)
        {
            StopRecordedContactSteps(slot,state);
            return false;
        }
        while (move.Frame+1<frames.Length && frames[move.Frame+1].Time<=time) move.Frame++;
        var frame=frames[move.Frame];
        float angle=Aim.Wrap(frame.View.Yaw+move.YawOffset-actual.Yaw)*MathF.PI/180f;
        float forward=Math.Clamp(frame.Forward*MathF.Cos(angle)-frame.Left*MathF.Sin(angle),-0.30f,0.30f);
        float side=Math.Clamp(frame.Forward*MathF.Sin(angle)+frame.Left*MathF.Cos(angle),-0.72f,0.72f);
        if (MathF.Abs(frame.Left)<0.17f) side=0;
        bool strafing=MathF.Abs(side)>=0.17f;
        bool crouching=(frame.Buttons & (ulong)PlayerButtons.Duck)!=0;
        if (strafing)
        {
            float yaw=actual.Yaw*MathF.PI/180f;
            var ahead=new Vector3(MathF.Cos(yaw),MathF.Sin(yaw),0);
            var left=new Vector3(-ahead.Y,ahead.X,0);
            var travel=Vector3.Normalize(ahead*forward+left*side)*50f;
            // Check beyond the current position before submitting recorded A/D.
            if (trace(eye+travel)<0.98f || trace(eye+travel-Vector3.UnitZ*(pawn.ViewOffset.Z+28f))>=0.99f)
            {
                StopRecordedContactSteps(slot,state);
                return false;
            }
            if (move.Move<=0) move.Move=controller!.StartUsercmdMovement(slot,forward,side);
            else if (!controller!.UpdateUsercmdMovement(slot,move.Move,forward,side))
            {
                StopRecordedContactSteps(slot,state);
                return false;
            }
            if (move.Move<=0)
            {
                StopRecordedContactSteps(slot,state);
                return false;
            }
            learnedContactStrafeTicks++;
        }
        else if (move.Move>0)
        {
            controller!.CancelUsercmdMovement(slot,move.Move);
            move.Move=0;
        }
        if (crouching && (move.Duck<=0 || now>=move.RenewDuck))
        {
            if (move.Duck>0) controller!.CancelUsercmdInjection(slot,move.Duck);
            move.Duck=controller!.InjectUsercmd(slot,(ulong)PlayerButtons.Duck,120);
            move.RenewDuck=now+0.085f;
        }
        else if (!crouching && move.Duck>0)
        {
            controller!.CancelUsercmdInjection(slot,move.Duck);
            move.Duck=0;
        }
        if (move.Duck>0) learnedContactDuckTicks++;
        if (move.Move<=0 && move.Duck<=0) return false;
        if (!move.Counted) { move.Counted=true; learnedContactStarts++; }
        learnedContactTicks++;
        return true;
    }

    private void StopRecordedContactSteps(int slot,State state)
    {
        if (state.Contact is not {} move) return;
        if (move.Move>0) controller!.CancelUsercmdMovement(slot,move.Move);
        if (move.Duck>0) controller!.CancelUsercmdInjection(slot,move.Duck);
        state.Contact=null;
    }

    private void DriveRecordedUtility(int slot,RouteFollow f,CCSPlayerPawn pawn,RecordedRoutes.Frame frame,float now)
    {
        bool utility=RecordedRoutes.IsUtility(frame.Gun);
        if(!utility)
        {
            if(f.UtilityAttack>0) controller!.CancelUsercmdInjection(slot,f.UtilityAttack);
            f.UtilityAttack=0;
            f.UtilityWeapon=0;
            f.UtilityEquippedAt=0;
            return;
        }
        if(f.UtilityWeapon!=frame.Gun)
        {
            if(f.UtilityAttack>0) controller!.CancelUsercmdInjection(slot,f.UtilityAttack);
            f.UtilityAttack=0;
            f.UtilityWeapon=frame.Gun;
            f.UtilityNextSwitch=0;
            f.UtilityEquippedAt=0;
        }
        bool ready=RecordedRoutes.SameHeldWeapon(controller!.BotActiveWeaponDef(slot),frame.Gun);
        if(!ready && WeaponAvailable(pawn,frame.Gun) && now>=f.UtilityNextSwitch)
        {
            controller.SwitchBotWeapon(slot,frame.Gun);
            f.UtilityNextSwitch=now+0.24f;
        }
        if(ready)
        {
            if(f.UtilityEquippedAt==0) f.UtilityEquippedAt=now;
        }
        else f.UtilityEquippedAt=0;
        bool held=(frame.Buttons & (ulong)PlayerButtons.Attack)!=0;
        if(held && ready && f.UtilityAttack<=0)
            f.UtilityAttack=controller.InjectUsercmd(slot,(ulong)PlayerButtons.Attack,8000);
        else if(!held && f.UtilityAttack>0)
        {
            f.ReleasedUtility=frame.Gun;
            f.UtilityReleaseUntil=now+0.85f;
            controller.CancelUsercmdInjection(slot,f.UtilityAttack);
            f.UtilityAttack=0;
        }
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
            var recordedView=entry.Run.Frames[entry.Index].View;
            // A matched spawn recording starts on the exact recorded frame.
            // Other route fragments blend from the current heading so a corner
            // pickup never snaps. The controller writes the heading directly.
            s.Follow.ViewOffset=spawn.HasValue ? Vector2.Zero : recordedView.OffsetTo(s.View);
            s.Follow.BlendSeconds=s.Follow.ViewOffset==Vector2.Zero ? 0.03f :
                Math.Clamp(s.Follow.ViewOffset.Length()/255f,0.10f,0.48f);
            s.View=recordedView;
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
        bool missingWeapon=!f.FromSpawn && !RecordedRoutes.SameHeldWeapon(k.Gun,gun) && !WeaponAvailable(pawn,k.Gun);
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
            if (!RecordedRoutes.IsUtility(k.Gun) && WeaponAvailable(pawn,k.Gun) &&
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
        DriveRecordedUtility(slot,f,pawn,k,now);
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
        // Several bots replaying nearby paths must not run through each other's
        // backs. Only add a short sideways clearance when a teammate is
        // directly ahead and close; the recorded path resumes immediately.
        Vector3 currentVelocity=Position(pawn.AbsVelocity);
        currentVelocity.Z=0;
        if (currentVelocity.Length() < 170f)
        {
            foreach (var teammate in Utilities.GetPlayers())
            {
                if (teammate.Slot == slot || teammate.TeamNum != pawn.TeamNum || !teammate.IsBot ||
                    !teammate.IsValid || !teammate.PawnIsAlive || teammate.PlayerPawn.Value is not { IsValid:true } other ||
                    other.AbsOrigin is not { } origin) continue;
                Vector2 delta=new(origin.X-pos.X,origin.Y-pos.Y);
                float aheadDistance=Vector2.Dot(delta,ahead);
                float sideDistance=Vector2.Dot(delta,left);
                if (aheadDistance is > 8 and < 76 && MathF.Abs(sideDistance) < 23f)
                {
                    float slide=(slot & 1) == 0 ? 1f : -1f;
                    command+=left*(slide*0.72f)-ahead*0.12f;
                    break;
                }
            }
        }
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
