using System.Numerics;
using System.Threading.Tasks;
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
    private int routeStarts, routeTicks, routeJumps;
    private sealed class RouteFollow(RecordedRoutes.Entry entry,Vector3 goal,float now)
    {
        public readonly RecordedRoutes.PathRun Run=entry.Run;
        public int Index=entry.Index;
        public readonly float TimeOrigin=now-entry.Run.Frames[entry.Index].Time;
        public Vector3 Goal = goal;
        public bool FromSpawn;
        public int LastWeapon;
        public long Move,Buttons;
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

    private void LeaveRoute(int slot,State s)
    {
        if(s.Follow is not {} f) return;
        if(f.Move>0) controller!.CancelUsercmdMovement(slot,f.Move);
        if(f.Buttons>0) controller!.CancelUsercmdInjection(slot,f.Buttons);
        if(s.ViewToken>0) {controller!.StopViewControl(slot,s.ViewToken);s.ViewToken=0;}
        s.Follow=null;
        s.NextRoute=Server.CurrentTime+0.55f;
    }

    private bool FollowRoute(int slot,State s,CCSPlayerPawn pawn,CCSBot bot,Vector3 pos,Vector3 goal,int gun,float now,float dt,RecordedRoutes.Entry? spawn=null)
    {
        if(s.Follow==null)
        {
            if(now<s.NextRoute) return false;
            s.NextRoute=now+0.24f;
            if((spawn ?? routes.Match(pos,goal,gun,ReadView(pawn))) is not {} entry) return false;
            StopActions(slot,s);
            StopWalking(slot,s);
            s.View=ReadView(pawn);
            s.Velocity=Vector2.Zero;
            s.Follow=new(entry,goal,now) { FromSpawn=spawn.HasValue };
            routeStarts++;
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
        if(f.Index+1==frames.Length || (!f.FromSpawn && k.Gun!=RecordedRoutes.Weapon(gun)) || error.LengthSquared()>62*62 ||
            MathF.Abs(error.Z)>36 || bot.IsStuck || bot.IsOpeningDoor)
        { LeaveRoute(slot,s);return false; }
        if (f.FromSpawn && k.Gun != f.LastWeapon)
        {
            f.LastWeapon = k.Gun;
            if (RecordedRoutes.Weapon(gun) != k.Gun && WeaponAvailable(pawn,k.Gun))
                controller!.SwitchBotWeapon(slot,k.Gun);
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
        // Ease into a clip from the bot's current view. Once aligned, keep the recorded angle.
        var delta=s.View.OffsetTo(view);
        s.View=delta.Length()<Math.Max(4,dt*500) ? view : s.View.Advance(view,dt,false,ref s.Velocity);
        SetNativeView(bot,s.View);
        ApplyView(slot,s);
        if(s.ViewToken<=0) {LeaveRoute(slot,s);return false;}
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
        ulong mask=(k.Buttons | (edge & (ulong)PlayerButtons.Jump)) & (ulong)(PlayerButtons.Jump|PlayerButtons.Duck|PlayerButtons.Speed);
        if ((mask & (ulong)PlayerButtons.Speed) != 0)
        {
            StopOpeningRun(slot,s);
            StopTravelRun(slot,s);
            StopFollowingSteps(slot,s);
        }
        if(mask!=f.Held || (mask!=0 && now>=f.Renew))
        {
            if(f.Buttons>0) controller!.CancelUsercmdInjection(slot,f.Buttons);
            f.Buttons=mask==0 ? 0 : controller!.InjectUsercmd(slot,mask,160);
            if((mask & ~f.Held & (ulong)PlayerButtons.Jump)!=0 && f.Buttons>0) routeJumps++;
            f.Held=mask;f.Renew=now+0.12f;
        }
        if (f.FromSpawn) spawnTicks++;
        routeTicks++;
        return true;
    }
}
