using System.Numerics;
using BotControllerApi;
using BotStudio;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Utils;
using CounterStrikeSharp.API.Modules.Memory.DynamicFunctions;
using Microsoft.Extensions.Logging;

namespace BotCrosshair;

public sealed partial class BotCrosshair
{
    private StudioSettings studio = new();
    private float freezeStart;
    private const int Peek = 1, Spin = 2, Shoulder = 3;
    private int feints, widePeeks, spinJumps, spinAirborne, warmups, shoulderHolds, repeeks;
    private enum WarmupHabit { Sway, Look, Nod, Crouch, Switch, Inspect, Idle }
    private sealed class FreezeActor(uint pawn, WarmupHabit habit, float start, float end)
    {
        public readonly uint Pawn = pawn;
        public readonly WarmupHabit Habit = habit;
        public readonly float Start = start, End = end;
        public Aim Initial, Friend;
        public float Sweep, NextSwitch;
        public FreezeActor? Next;
        public int Switches;
        public LockTarget GunSlot, AwaitedWeapon;
        public bool SwitchToKnife;
        public bool Began, Finished, Pressed, DuckConfirmed;
    }
    private readonly Dictionary<int,FreezeActor> warmupActors = new();
    private bool pickedWarmupActors, roundOver, freezeOpeningPrepared;
    private int winningTeam, freezeSways, freezeLooks, freezeDucks, freezeNods, freezeFacings;
    private int freezeSwitches, freezeDucksConfirmed;
    private MemoryFunctionVoid<nint,nint>? freezeEyeAngles;
    private QAngle? freezeAngle;
    private bool freezeNetworked;
    private int freezeMeasured, freezeMotion, freezeFallback, freezeConfirmed;
    private readonly Dictionary<int,Aim> previousFreezeView = new(), requestedFreezeView = new();
    private readonly HashSet<int> freezeFailed = new();

    private void ResolveFreezeView()
    {
        freezeEyeAngles = null;
        freezeAngle = null;
        freezeNetworked = false;
        try
        {
            freezeNetworked = CounterStrikeSharp.API.Modules.Memory.Schema.IsSchemaFieldNetworked("CCSPlayerPawn","m_angEyeAngles");
            if (!OperatingSystem.IsWindows()) return;
            // Same CCSPlayerPawn::SetEyeAngles signature as the pinned BotController gamedata.
            var function = new MemoryFunctionVoid<nint,nint>("48 89 7C 24 ? 55 48 8B EC 48 81 EC ? ? ? ? 48 8B F9 48 8D 4D ? E8 ? ? ? ? F2 0F 10 87 ? ? ? ? 48 8B CF 8B 87 ? ? ? ? F2 0F 11 87");
            if (function.Handle == 0) return;
            freezeAngle = new QAngle(0,0,0);
            freezeEyeAngles = function;
        }
        catch (Exception ex) { Logger.LogWarning(ex,"[Studio Freeze] Native view setter unavailable"); }
    }

    private void PublishFreezeView(int slot, State state, CCSPlayerPawn pawn, CCSBot bot)
    {
        Aim actual = ReadView(pawn);
        // Measure the value left by the engine on the following tick, before writing.
        if (requestedFreezeView.TryGetValue(slot,out var expected))
        {
            freezeMeasured++;
            if (previousFreezeView.TryGetValue(slot,out var before) && before.OffsetTo(actual).Length() > 0.2f) freezeMotion++;
            if (actual.OffsetTo(expected).Length() < 2f) freezeConfirmed++;
        }
        previousFreezeView[slot] = actual;
        requestedFreezeView[slot] = state.View;
        SetViewToken(slot,state);
        SetNativeView(bot,state.View);
        // Some frozen pawns receive no simulated movement command. Keep the engine's
        // camera fields and the replicated eye angles aligned even without a view token.
        if (actual.OffsetTo(state.View).Length() > 0.02f ||
            new Aim(pawn.V_angle.X,pawn.V_angle.Y).OffsetTo(state.View).Length() > 0.02f)
        {
            if (freezeEyeAngles != null && freezeAngle != null)
            {
                freezeAngle.X = state.View.Pitch;
                freezeAngle.Y = state.View.Yaw;
                freezeAngle.Z = 0;
                freezeEyeAngles.Invoke(pawn.Handle,freezeAngle.Handle);
            }
            pawn.EyeAngles.X = pawn.V_angle.X = state.View.Pitch;
            pawn.EyeAngles.Y = pawn.V_angle.Y = state.View.Yaw;
            pawn.EyeAngles.Z = pawn.V_angle.Z = 0;
            if (freezeNetworked) Utilities.SetStateChanged(pawn,"CCSPlayerPawn","m_angEyeAngles");
            freezeFallback++;
        }
    }

    private void ResetFreeze()
    {
        warmupActors.Clear();
        previousFreezeView.Clear();
        requestedFreezeView.Clear();
        freezeFailed.Clear();
        pickedWarmupActors = freezeOpeningPrepared = false;
    }

    private void PickWarmupActors(float now, float available)
    {
        var roster = GameRoster.Players().ToArray();
        var bots = roster.Where(EligibleBot).GroupBy(p => p.TeamNum).ToArray();
        if (bots.Length == 0) return;
        pickedWarmupActors = true;
        var choices = new List<WarmupHabit>();
        if (studio.Allows("Sway")) choices.Add(WarmupHabit.Sway);
        if (studio.Allows("Look")) choices.Add(WarmupHabit.Look);
        if (studio.Allows("Nod")) choices.Add(WarmupHabit.Nod);
        if (studio.Allows("Crouch")) choices.Add(WarmupHabit.Crouch);
        if (studio.Allows("Switch")) choices.Add(WarmupHabit.Switch);
        if (studio.Inspect && studio.Allows("FreezeInspect")) choices.Add(WarmupHabit.Inspect);
        if (choices.Count == 0 && studio.Allows("FreezeKnife")) choices.Add(WarmupHabit.Idle);
        if (choices.Count == 0 || available < 0.35f) return;
        foreach (var team in bots)
        {
            var human = roster.FirstOrDefault(p => !p.IsBot && p.PawnIsAlive && p.TeamNum == team.Key && p.PlayerPawn.Value?.AbsOrigin != null);
            Vector3? near = human?.PlayerPawn.Value?.AbsOrigin is {} at ? Position(at) : null;
            var ordered = team.OrderBy(p => near is {} pos ? Vector3.DistanceSquared(Position(p.PlayerPawn.Value!.AbsOrigin!),pos) + Random.Shared.Next(0,18000) : Random.Shared.Next(0,18000)).ToArray();
            int count = Math.Min(ordered.Length,3);
            var looks = choices.Where(h => h is WarmupHabit.Sway or WarmupHabit.Look or WarmupHabit.Nod).ToList();
            var other = choices.Where(h => !looks.Contains(h)).ToArray();
            float spacing = MathF.Min(1, available/10f);
            FreezeActor? Plan(CCSPlayerController player, WarmupHabit habit, float delay)
            {
                float start = MathF.Min(available*0.78f,(delay + Random.Shared.NextSingle()*0.36f)*spacing);
                float duration = MathF.Min(available-start-0.025f,habit == WarmupHabit.Switch ? 2.2f :
                    habit == WarmupHabit.Crouch ? 1.15f : 1.55f+Random.Shared.NextSingle()*0.60f);
                return duration >= 0.28f ? new(player.PlayerPawn.Value!.EntityHandle.Raw,habit,now+start,now+start+duration) : null;
            }
            for (int i=0;i<count;i++)
            {
                var player = ordered[i];
                WarmupHabit habit;
                if (i < 2 && looks.Count > 0)
                {
                    habit = i == 0 && looks.Contains(WarmupHabit.Sway) ? WarmupHabit.Sway : looks[Random.Shared.Next(looks.Count)];
                    looks.Remove(habit);
                }
                else if (i == count-1 && choices.Contains(WarmupHabit.Switch))
                    habit=WarmupHabit.Switch;
                else if (other.Length > 0) habit=other[i%other.Length];
                else continue;
                var actor = Plan(player,habit,0.8f+i*2.45f);
                if (actor == null) continue;
                // Keep any second gesture apart from both this bot's turn and the switch sequence.
                if (available >= 8f && i == Math.Min(1,count-1) && actor.Habit != WarmupHabit.Crouch &&
                    choices.Contains(WarmupHabit.Crouch))
                    actor.Next = Plan(player,WarmupHabit.Crouch,8.45f);
                warmupActors[player.Slot]=actor;
            }
        }
    }

    private void TickFreeze(float now,CCSGameRules rules)
    {
        float end = rules.RoundStartTime > freezeStart ? rules.RoundStartTime : freezeStart+rules.FreezeTime;
        float remaining = end-now;
        // RoundStart also runs during the team introduction. The HUD countdown
        // starts at the scheduled end minus the configured freeze duration.
        if (remaining > rules.FreezeTime + Server.TickInterval || remaining <= 0) return;
        bool facing=remaining<=3 && studio.Allows("FreezeFace");
        if (!pickedWarmupActors && now-freezeStart>=0.12f)
            PickWarmupActors(now,MathF.Max(0,remaining-(studio.Allows("FreezeFace") ? 3 : 0)));
        if (facing && !freezeOpeningPrepared)
        {
            PrepareOpeningAssignments();
            freezeOpeningPrepared=true;
        }
        foreach(var player in GameRoster.Players().Where(EligibleBot))
        {
            int slot=player.Slot;
            if ((!facing && !warmupActors.ContainsKey(slot)) || freezeFailed.Contains(slot) ||
                player.PlayerPawn.Value is not { Bot:{} bot } pawn || controller!.IsReplaying(slot) || controller.IsLocked(slot,LockKind.All)) continue;
            if (states.TryGetValue(slot,out var state) && state.Pawn!=pawn.Handle)
            {
                Release(slot);
                state=null;
            }
            if (state?.ViewToken is null or 0 && controller.IsLocked(slot,LockKind.Aim)) continue;
            if (state==null)
            {
                state=new State {Pawn=pawn.Handle,View=ReadView(pawn),LastTick=Server.TickCount};
                states.Add(slot,state);
                TuneProfile(slot);
            }
            try { Warmup(slot,state,pawn,bot,now,remaining); }
            catch(Exception ex)
            {
                Release(slot);
                freezeFailed.Add(slot);
                Logger.LogWarning(ex,"[Studio Freeze] Could not update slot {Slot} in this countdown",slot);
            }
        }
    }

    private static float EaseFreeze(float t)
    {
        t=Math.Clamp(t,0,1);
        return t*t*(3-2*t);
    }

    private static Aim FriendView(int slot, CCSPlayerPawn pawn, Aim initial)
    {
        if (pawn.AbsOrigin is not {} origin) return initial;
        var eye=Position(origin)+Vector3.UnitZ*pawn.ViewOffset.Z;
        var friend=GameRoster.Players().Where(p => p.Slot!=slot && p.TeamNum==pawn.TeamNum && p.PawnIsAlive && p.PlayerPawn.Value?.AbsOrigin!=null)
            .Select(p=>(Player:p,Point:Position(p.PlayerPawn.Value!.AbsOrigin!)+Vector3.UnitZ*p.PlayerPawn.Value!.ViewOffset.Z))
            .Where(p => Vector3.DistanceSquared(eye,p.Point) is > 32*32 and < 650*650)
            .OrderBy(p=>p.Player.IsBot).ThenBy(p=>Vector3.DistanceSquared(eye,p.Point)).FirstOrDefault();
        return friend.Player==null ? new(initial.Pitch,Aim.Wrap(initial.Yaw+35)) : Aim.Toward(friend.Point-eye);
    }

    private void ReadSettings()
    {
        try
        {
            string path = Path.GetFullPath(Path.Combine(ModuleDirectory, "../../data/BotCrosshair/studio.json"));
            studio = StudioSettings.Load(path);
        }
        catch (Exception ex)
        {
            Logger.LogWarning(ex, "[Bot Studio] Settings cannot be read");
        }
    }

    private void FinishFreezeGesture(int slot,State state,CCSPlayerPawn pawn,CCSBot bot,FreezeActor actor,float now)
    {
        if (actor.Finished) return;
        actor.Finished=true;
        ReleaseFreezeWeapon(slot,state);
        StopActions(slot,state);
        StopView(slot,state,bot);
        if (actor.Began && actor.Next == null && studio.Allows("FreezeKnife")) EquipKnife(slot,state,pawn,now);
    }

    private void Warmup(int slot, State state, CCSPlayerPawn pawn, CCSBot bot, float now, float remaining)
    {
        bool hasActor=warmupActors.TryGetValue(slot,out var actor) && actor.Pawn==pawn.EntityHandle.Raw;
        if (remaining<=3 && studio.Allows("FreezeFace"))
        {
            if (hasActor) FinishFreezeGesture(slot,state,pawn,bot,actor!,now);
            if (!state.FreezeFacing)
            {
                state.FreezeGoal=OpeningLook(slot,pawn,bot);
                if (!state.FreezeGoal.HasValue) return;
                state.FreezeFacing=true;
                state.View=ReadView(pawn);
                state.Velocity=Vector2.Zero;
                freezeFacings++;
            }
            state.View=state.View.Advance(state.FreezeGoal!.Value,Server.TickInterval,true,ref state.Velocity,165,850);
            PublishFreezeView(slot,state,pawn,bot);
            return;
        }
        if (!hasActor || actor!.Finished || now<actor.Start) return;
        if (now>=actor.End)
        {
            FinishFreezeGesture(slot,state,pawn,bot,actor,now);
            if (actor.Next is { } next) warmupActors[slot]=next;
            return;
        }
        if (!actor.Began)
        {
            actor.Began=true;
            actor.Initial=ReadView(pawn);
            actor.Friend=FriendView(slot,pawn,actor.Initial);
            actor.Sweep=(33+Random.Shared.NextSingle()*19)*(Random.Shared.Next(2)==0 ? -1 : 1);
            warmups++;
            if (actor.Habit==WarmupHabit.Sway) freezeSways++;
            if (actor.Habit==WarmupHabit.Look) freezeLooks++;
            if (actor.Habit==WarmupHabit.Nod) freezeNods++;
            if (actor.Habit==WarmupHabit.Crouch) freezeDucks++;
            Logger.LogInformation("[Studio Freeze] {Bot} selected {Habit}",Utilities.GetPlayerFromSlot(slot)?.PlayerName,actor.Habit);
        }
        float t=Math.Clamp((now-actor.Start)/(actor.End-actor.Start),0,1);
        if (actor.Habit==WarmupHabit.Switch)
        {
            SwitchDuringFreeze(slot,state,pawn,actor,now);
            return;
        }
        if (actor.Habit==WarmupHabit.Idle) { if(studio.Allows("FreezeKnife")) EquipKnife(slot,state,pawn,now);return; }
        if (actor.Habit==WarmupHabit.Inspect)
        {
            EquipKnife(slot,state,pawn,now);
            if (t>0.25f && !actor.Pressed)
            { actor.Pressed=true;state.InspectButton=controller!.InjectUsercmd(slot,(ulong)PlayerButtons.Inspect,90); }
            return;
        }
        if (actor.Habit==WarmupHabit.Crouch)
        {
            CrouchDuringFreeze(slot,state,pawn,actor,t);
            return;
        }
        float wave=EaseFreeze(t/0.24f)-1.75f*EaseFreeze((t-0.32f)/0.33f)+0.75f*EaseFreeze((t-0.75f)/0.25f);
        if (actor.Habit==WarmupHabit.Look)
        {
            var offset=actor.Initial.OffsetTo(actor.Friend);
            float look=EaseFreeze(t/0.32f)-EaseFreeze((t-0.72f)/0.28f);
            state.View=new(Math.Clamp(actor.Initial.Pitch+offset.X*look,-25,25),Aim.Wrap(actor.Initial.Yaw+offset.Y*look));
        }
        else if (actor.Habit==WarmupHabit.Nod) state.View=new(Math.Clamp(actor.Initial.Pitch+wave*12,-25,25),actor.Initial.Yaw);
        else state.View=new(Math.Clamp(actor.Initial.Pitch+wave*3,-25,25),Aim.Wrap(actor.Initial.Yaw+actor.Sweep*wave));
        PublishFreezeView(slot,state,pawn,bot);
    }
    private void SwitchDuringFreeze(int slot, State state, CCSPlayerPawn pawn, FreezeActor actor, float now)
    {
        var inventory=pawn.WeaponServices;
        if (inventory?.ActiveWeapon.Value is not { IsValid:true } weapon) return;
        static LockTarget SlotOf(CCSWeaponBase item) => item.VData?.GearSlot switch
        {
            gear_slot_t.GEAR_SLOT_RIFLE => LockTarget.Slot1,
            gear_slot_t.GEAR_SLOT_PISTOL => LockTarget.Slot2,
            gear_slot_t.GEAR_SLOT_KNIFE => LockTarget.Slot3,
            _ => LockTarget.None
        };
        LockTarget active=SlotOf(new(weapon.Handle));
        if (actor.AwaitedWeapon!=LockTarget.None && active==actor.AwaitedWeapon)
        {
            actor.AwaitedWeapon=LockTarget.None;
            actor.SwitchToKnife=active!=LockTarget.Slot3;
            actor.Switches++;
            freezeSwitches++;
            actor.NextSwitch=now+0.17f+Random.Shared.NextSingle()*0.04f;
        }
        if (actor.Switches>=6 || now<actor.NextSwitch) return;
        if (actor.GunSlot==LockTarget.None)
        {
            int gun=FindGun(pawn);
            var item=inventory.MyWeapons.Select(h=>h.Value).Where(w=>w is { IsValid:true })
                .Select(w=>new CCSWeaponBase(w!.Handle))
                .FirstOrDefault(w=>w.AttributeManager.Item.ItemDefinitionIndex==gun);
            if (item==null) return;
            actor.GunSlot=SlotOf(item);
            actor.SwitchToKnife=active!=LockTarget.Slot3;
        }
        UnlockKnife(slot,state);
        ReleaseFreezeWeapon(slot,state);
        if (controller!.GetWeaponLock(slot)!=LockTarget.None) return;
        LockTarget target=actor.SwitchToKnife ? LockTarget.Slot3 : actor.GunSlot;
        state.FreezeWeaponToken=controller.AcquireLock(slot,target);
        actor.AwaitedWeapon=state.FreezeWeaponToken>0 ? target : LockTarget.None;
        actor.NextSwitch=now+0.24f;
    }

    private void ReleaseFreezeWeapon(int slot, State state)
    {
        if (state.FreezeWeaponToken>0) controller!.ReleaseLock(slot,state.FreezeWeaponToken);
        state.FreezeWeaponToken=0;
    }

    private void CrouchDuringFreeze(int slot, State state, CCSPlayerPawn pawn, FreezeActor actor, float t)
    {
        if (pawn.MovementServices is not { } service) return;
        var motion=new CCSPlayer_MovementServices(service.Handle);
        if (!actor.Pressed && t>=0.04f)
        {
            actor.Pressed=true;
            state.ActionButton=controller!.InjectUsercmd(slot,(ulong)PlayerButtons.Duck,550);
        }
        if (!actor.DuckConfirmed && motion.DuckAmount>0.35f)
        {
            freezeDucksConfirmed++;
            actor.DuckConfirmed=true;
        }
    }

    private void StartPeek(int slot, State state, CCSPlayerPawn pawn, Vector3 eye, Vector3 edge, Vector3 movement,
        float now, Func<Vector3, float> trace, bool deliberate = false)
    {
        if (state.Action != 0 || state.MoveToken > 0 || now < state.NextAction ||
            (!deliberate && Random.Shared.NextSingle() > 0.33f)) return;
        Aim desired = Aim.Toward(edge - eye);
        if (ReadView(pawn).OffsetTo(desired).Length() > 14f) return;
        float yaw = desired.Yaw * MathF.PI / 180f;
        var side = new Vector3(-MathF.Sin(yaw), MathF.Cos(yaw), 0);
        float sign = Vector3.Dot(movement, side) >= 0 ? 1f : -1f;
        float clear = trace(eye + side * sign * 96f);
        if (clear < 0.95f)
        {
            sign = -sign;
            if (trace(eye + side * sign * 96f) < 0.95f) return;
        }
        bool wide = studio.Allows("Wide") && !deliberate && Random.Shared.Next(3) == 0;
        state.MoveToken = controller!.StartUsercmdMovement(slot, 0.34f, sign * (wide ? 0.92f : 0.65f));
        if (state.MoveToken <= 0) return;
        state.Action = Peek;
        state.ActionStart = now;
        state.Repeek = studio.Allows("Repeat") && !wide && !deliberate && Random.Shared.Next(3) == 0;
        state.RepeekStarted = false;
        state.ActionEnd = now + (state.Repeek ? 0.62f : wide ? 0.38f : 0.28f);
        state.PeekSide = sign;
        state.ActionView = Aim.Toward(edge - eye);
        state.NextAction = now + 6f + Random.Shared.NextSingle() * 2f;
        if (wide) widePeeks++;
        else feints++;
    }

    private bool UpdateActions(int slot, State state, CCSBot bot, float now, bool danger, Route route, bool grounded)
    {
        if (studio.Allows("Inspect") && studio.Inspect && state.InspectAt > 0 && now >= state.InspectAt)
        {
            state.InspectAt = 0;
            if (!danger && state.KnifeToken > 0 && controller!.BotActiveWeaponDef(slot) == 9001)
                state.InspectButton = controller.InjectUsercmd(slot, (ulong)PlayerButtons.Inspect, 80);
        }
        if (state.Action == Peek)
        {
            if (!studio.Peeks || !grounded || danger || route.Hurry || now >= state.ActionEnd || bot.EyeAnglesUnderPathFinderControl)
            {
                StopActions(slot, state);
                return false;
            }
            float elapsed = now - state.ActionStart;
            if (state.Repeek && elapsed > 0.38f)
            {
                if (!state.RepeekStarted) { repeeks++; state.RepeekStarted = true; }
                controller!.UpdateUsercmdMovement(slot, state.MoveToken, 0, state.PeekSide * 0.40f);
            }
            else if ((state.Repeek || state.ActionEnd - state.ActionStart < 0.3f) && elapsed > 0.12f)
                controller!.UpdateUsercmdMovement(slot, state.MoveToken, 0, -state.PeekSide * 0.43f);
            if (studio.Allows("DuckPeek") && grounded && state.JumpReportAt == 0 && elapsed > 0.12f && state.ActionButton == 0)
                state.ActionButton = controller!.InjectUsercmd(slot, (ulong)PlayerButtons.Duck, 100);
            state.View = SmoothAim(state, state.ActionView, Server.TickInterval, true);
            if (DriveView(slot,state,bot)) return true;
            StopActions(slot,state);
            return false;
        }
        if (state.Action == Shoulder)
        {
            if (!studio.Peeks || !grounded || danger || now >= state.ActionEnd || bot.EyeAnglesUnderPathFinderControl)
            {
                StopActions(slot, state);
                return false;
            }
            float midpoint = (state.ActionStart + state.ActionEnd) * 0.5f;
            float movementSide = now < midpoint ? state.PeekSide : -state.PeekSide;
            controller!.UpdateUsercmdMovement(slot, state.MoveToken, 0f, movementSide * Ratio("ShoulderSpeed"));
            state.View = SmoothAim(state, state.ActionView, Server.TickInterval, true);
            if (DriveView(slot,state,bot)) return true;
            StopActions(slot,state);
            return false;
        }
        return false;
    }

    private bool ContinueContactSpin(int slot,State state,CCSPlayerPawn pawn,CCSBot bot,float now)
    {
        if (!state.SpinAirborne && pawn.AbsVelocity.Z > 60 && pawn.GroundEntity?.IsValid != true)
        { state.SpinAirborne = true; spinAirborne++; }
        if (!studio.Allows("Spin") || !studio.SpinJump || now >= state.ActionEnd)
        { StopView(slot,state,bot); StopActions(slot,state); return false; }
        float phase=Math.Clamp((now-state.ActionStart)/(state.ActionEnd-state.ActionStart),0,1);
        float angle=phase*MathF.PI*2;
        state.View=new(state.ActionPitch,Aim.Wrap(state.ActionYaw+phase*360*state.PeekSide));
        controller!.UpdateUsercmdMovement(slot,state.MoveToken,MathF.Cos(angle),-MathF.Sin(angle)*state.PeekSide);
        ApplyView(slot,state);
        return true;
    }

    private bool TryContactSpin(int slot,State state,CCSPlayerPawn pawn,Vector3 eye,Vector3 movement,Vector3 target,
        CCSWeaponBase weapon,float now,Func<Vector3,float> trace)
    {
        if (!studio.Allows("Spin") || !studio.SpinJump || (controller!.GetWeaponLock(slot) != LockTarget.None && state.KnifeToken <= 0) ||
            weapon.VData?.GearSlot != gear_slot_t.GEAR_SLOT_KNIFE || FindGun(pawn)<=0 ||
            movement.Length()<130 || pawn.ViewOffset.Z < 55 || pawn.Bot?.IsCrouching == true || pawn.GroundEntity?.IsValid!=true || now<state.NextAction || state.HopBlock>0 ||
            target.Length()>720 || Math.Abs(ReadView(pawn).OffsetTo(Aim.Toward(target)).Y)>55 ||
            Random.Shared.Next(100)>=studio.Value("SpinChance")) return false;
        var along=Vector3.Normalize(movement);
        Aim heading=ReadView(pawn);
        if (Math.Abs(Aim.Wrap(heading.Yaw-Aim.Toward(along).Yaw))>30 || trace(eye+along*120)<0.99f ||
            trace(eye+along*76+Vector3.UnitZ*50)<0.99f) return false;
        state.MoveToken = controller!.StartUsercmdMovement(slot, 1f, 0f);
        if (state.MoveToken <= 0) return false;
        state.ActionButton = controller.InjectUsercmd(slot, (ulong)PlayerButtons.Jump, 80);
        if (state.ActionButton <= 0)
        {
            StopActions(slot, state);
            return false;
        }
        state.ActionStart = now;
        state.ActionEnd = now + 0.66f;
        state.ActionYaw = heading.Yaw;
        state.SpinAirborne = false;
        state.ActionPitch = ReadView(pawn).Pitch;
        state.PeekSide = Random.Shared.Next(2) == 0 ? -1 : 1;
        state.Action = Spin;
        state.NextAction = now + 12f + Random.Shared.NextSingle() * 8f;
        spinJumps++;
        return true;
    }

    private int repeatedHopsBlocked;

    private void TrackNativeHop(int slot, State state, CCSPlayerPawn pawn, bool grounded, float now)
    {
        bool takeoff = state.WasGrounded && !grounded && pawn.AbsVelocity.Z > 130;
        state.WasGrounded = grounded;
        Vector3 position = Position(pawn.AbsOrigin!);
        var travel = new Vector2(position.X,position.Y) - state.HopOrigin;
        if (state.HopBlock > 0 && (now >= state.HopBlockedUntil && travel.LengthSquared() > 95*95 || state.Follow != null))
        {
            controller!.CancelUsercmdSuppression(slot,state.HopBlock);
            state.HopBlock = 0;
        }
        if (!takeoff || state.HopBlock > 0 || state.Follow != null || state.Action == Spin || state.JumpReportAt > now)
            return;
        // Let the engine clear one obstacle. Give it another attempt after it has moved away.
        state.HopBlock = controller!.StartUsercmdSuppression(slot,(ulong)PlayerButtons.Jump);
        state.HopOrigin = new(position.X,position.Y);
        state.HopBlockedUntil = now + 1.45f;
        if (state.HopBlock > 0) repeatedHopsBlocked++;
    }

    private void StartShoulder(int slot, State state, Vector3 eye, Aim aim, float now, Func<Vector3, float> trace, WeaponHabit? habit)
    {
        if (!studio.Peeks || state.Action != 0 || state.MoveToken > 0 || now < state.NextAction) return;
        state.NextAction = now + 0.9f + Random.Shared.NextSingle() * 1.5f;
        if (Random.Shared.Next(100) >= studio.Value("ShoulderChance")) return;
        float yaw = aim.Yaw * MathF.PI / 180f;
        var left = new Vector3(-MathF.Sin(yaw), MathF.Cos(yaw), 0);
        float leftClear = trace(eye + left * 66f);
        float rightClear = trace(eye - left * 66f);
        if (MathF.Max(leftClear, rightClear) < 0.95f) return;
        state.PeekSide = leftClear >= rightClear ? 1f : -1f;
        state.MoveToken = controller!.StartUsercmdMovement(slot, 0f, state.PeekSide * Ratio("ShoulderSpeed"));
        if (state.MoveToken <= 0) return;
        state.Action = Shoulder;
        state.ActionStart = now;
        float leg = habit is { Strafes: >= 4 } ? Math.Clamp(habit.StrafeSeconds, 0.1f, 0.26f) : 0.17f;
        state.ActionEnd = now + leg * 2;
        state.ActionView = aim;
        shoulderHolds++;
    }

    private void StopActions(int slot, State state)
    {
        if (controller == null) return;
        if (state.MoveToken > 0) controller.CancelUsercmdMovement(slot, state.MoveToken);
        if (state.ActionButton > 0) controller.CancelUsercmdInjection(slot, state.ActionButton);
        if (state.InspectButton > 0) controller.CancelUsercmdInjection(slot, state.InspectButton);
        state.MoveToken = state.ActionButton = state.InspectButton = 0;
        state.Action = 0;
    }
}
