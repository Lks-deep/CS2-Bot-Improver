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
    private enum WarmupHabit { Sway, Crouch, Switch, Inspect, Look, Idle }
    private readonly Dictionary<int, (uint Pawn, WarmupHabit Habit, float Start)> warmupActors = new();
    private bool pickedWarmupActors, roundOver;
    private int winningTeam, freezeSways, freezeLooks, freezeDucks;
    private WarmupHabit? lastWarmupView;
    private MemoryFunctionVoid<nint,nint>? freezeEyeAngles;
    private QAngle? freezeAngle;
    private int freezeMeasured, freezeMotion, freezeFallback;
    private readonly Dictionary<int,Aim> previousFreezeView = new();
    private const float FreezeGestureSeconds = 2.8f;

    private void ResolveFreezeView()
    {
        freezeEyeAngles = null;
        freezeAngle = null;
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            // Same CCSPlayerPawn::SetEyeAngles signature as the pinned BotController gamedata.
            var function = new MemoryFunctionVoid<nint,nint>("48 89 7C 24 ? 55 48 8B EC 48 81 EC ? ? ? ? 48 8B F9 48 8D 4D ? E8 ? ? ? ? F2 0F 10 87 ? ? ? ? 48 8B CF 8B 87 ? ? ? ? F2 0F 11 87");
            if (function.Handle == 0) return;
            freezeAngle = new QAngle(0,0,0);
            freezeEyeAngles = function;
        }
        catch (Exception ex) { Logger.LogWarning(ex,"[Studio Freeze] Native view fallback unavailable"); }
    }

    private void PublishFreezeView(CCSPlayerPawn pawn, Aim view)
    {
        // Freeze ticks can lack a simulated usercmd on a listen server. Publish the
        // same angle directly through the engine setter when available.
        if (freezeEyeAngles == null || freezeAngle == null) return;
        freezeAngle.X = view.Pitch;
        freezeAngle.Y = view.Yaw;
        freezeAngle.Z = 0;
        freezeEyeAngles.Invoke(pawn.Handle,freezeAngle.Handle);
        freezeFallback++;
    }


    private void PickWarmupActors()
    {
        var roster = GameRoster.Players().ToArray();
        var humanTeams = roster.Where(p => !p.IsBot && p.TeamNum is 2 or 3).Select(p => p.TeamNum).ToHashSet();
        var human = roster.FirstOrDefault(p => !p.IsBot && p.PawnIsAlive && p.PlayerPawn.Value?.AbsOrigin != null);
        Vector3? humanPosition = human?.PlayerPawn.Value?.AbsOrigin is {} at ? Position(at) : null;
        var bots = roster.Where(EligibleBot).OrderByDescending(p => humanTeams.Contains(p.TeamNum))
            .ThenBy(p => humanPosition is {} near ? Vector3.DistanceSquared(Position(p.PlayerPawn.Value!.AbsOrigin!),near) + Random.Shared.Next(0,10000) : Random.Shared.Next(0,10000)).ToArray();
        if (bots.Length == 0) return;
        pickedWarmupActors = true;
        previousFreezeView.Clear();
        var choices = new List<WarmupHabit>();
        if (studio.Allows("Sway")) choices.Add(WarmupHabit.Sway);
        if (studio.Allows("Look")) choices.Add(WarmupHabit.Look);
        if (studio.Allows("Crouch")) choices.Add(WarmupHabit.Crouch);
        if (studio.Allows("Switch")) choices.Add(WarmupHabit.Switch);
        if (studio.Inspect && studio.Allows("FreezeInspect")) choices.Add(WarmupHabit.Inspect);

        if (choices.Count == 0 && studio.Allows("FreezeKnife"))
        {
            var actor = bots[0];
            warmupActors[actor.Slot] = (actor.PlayerPawn.Value!.EntityHandle.Raw, WarmupHabit.Idle, Server.CurrentTime);
            return;
        }
        // Give the first available interval to a visible head movement, even in short freezes.
        float start = Server.CurrentTime + 0.03f;
        foreach (var actor in bots)
        {
            var available = choices.Where(h => h != WarmupHabit.Look ||
                roster.Any(p => p.TeamNum == actor.TeamNum && p.PawnIsAlive && p.Slot != actor.Slot &&
                    p.PlayerPawn.Value?.AbsOrigin != null)).ToArray();
            if (available.Length == 0) continue;
            var view = available.Where(h => h is WarmupHabit.Look or WarmupHabit.Sway).ToArray();
            var pool = warmupActors.Count == 0 && view.Length > 0 ? view : available;
            var habit = pool[Random.Shared.Next(pool.Length)];
            if (warmupActors.Count == 0 && view.Length > 0)
            {
                if (habit == lastWarmupView && view.Length > 1 && Random.Shared.Next(4) != 0)
                    habit = view.First(h => h != lastWarmupView);
                lastWarmupView = habit;
            }
            warmupActors[actor.Slot] = (actor.PlayerPawn.Value!.EntityHandle.Raw, habit, start);
            choices.Remove(habit);
            if (warmupActors.Count == 2 || choices.Count == 0) break;
            start += FreezeGestureSeconds + 0.15f;
        }
    }

    private static float EaseFreeze(float t)
    {
        t = Math.Clamp(t,0,1);
        return t*t*(3-2*t);
    }

    private static Aim LookAtFriend(int slot, CCSPlayerPawn pawn, Aim initial, float elapsed)
    {
        if (pawn.AbsOrigin is not {} origin) return initial;
        Vector3 at = Position(origin);
        var angles = GameRoster.Players().Where(p => p.IsValid && p.Slot != slot && p.TeamNum == pawn.TeamNum &&
            p.PawnIsAlive && p.PlayerPawn.Value?.AbsOrigin != null)
            .Select(p => Position(p.PlayerPawn.Value!.AbsOrigin!) - at)
            .Where(v => v.LengthSquared() is > 16*16 and < 650*650)
            .Select(v => Aim.Wrap(Aim.Toward(v).Yaw-initial.Yaw))
            .OrderBy(yaw => Math.Abs(yaw)).ToArray();
        if (angles.Length == 0) return initial;
        float first = angles.FirstOrDefault(yaw => Math.Abs(yaw)>12,angles[0]);
        float second = angles.FirstOrDefault(yaw => Math.Abs(Aim.Wrap(yaw-first))>24,first);
        float offset = first * EaseFreeze(elapsed / 0.36f) +
            Aim.Wrap(second-first)*EaseFreeze((elapsed-0.8f)/0.48f) -
            second*EaseFreeze((elapsed-1.85f)/0.55f);
        return new(2f, Aim.Wrap(initial.Yaw+offset));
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

    private void Warmup(int slot, State state, CCSPlayerPawn pawn, CCSBot bot, CCSWeaponBase weapon)
    {
        if (controller == null || pawn.IsDefusing) return;
        float now = Server.CurrentTime;
        if (roundOver || !frozen) return;
        if (!warmupActors.TryGetValue(slot, out var act) || act.Pawn != pawn.EntityHandle.Raw ||
            act.Habit == WarmupHabit.Idle || now < act.Start || now >= act.Start + FreezeGestureSeconds)
        {
            if (state.WarmupStep == 1)
            {
                StopView(slot, state, bot);
                StopActions(slot, state);
                state.WarmupStep = 2;
            }
            if (now >= act.Start && studio.Allows("FreezeKnife")) EquipKnife(slot, state, pawn, now);
            return;
        }
        float elapsed = now - act.Start;
        if (state.WarmupStep == 0)
        {
            state.ActionView = ReadView(pawn);
            state.ActionYaw = Random.Shared.Next(34, 66) * (Random.Shared.Next(2) == 0 ? -1 : 1);
            state.WarmupStep = 1;
            state.SwitchesLeft = 4;
            warmups++;
            if (act.Habit == WarmupHabit.Sway) freezeSways++;
            if (act.Habit == WarmupHabit.Look) freezeLooks++;
            if (act.Habit == WarmupHabit.Crouch) freezeDucks++;
            Logger.LogInformation("[Studio Freeze] {Bot} selected {Habit}", Utilities.GetPlayerFromSlot(slot)?.PlayerName, act.Habit);

        }
        if (act.Habit == WarmupHabit.Switch)
        {
            if (state.SwitchesLeft > 0 && now >= state.NextFidget)
            {
                if (state.SwitchesLeft % 2 == 0) Draw(slot, state, pawn, weapon, now);
                else { state.NextKnife = now; EquipKnife(slot, state, pawn, now); }
                state.NextFidget = now + 0.16f + Random.Shared.NextSingle() * 0.06f;
                state.SwitchesLeft--;
            }
            return;
        }
        if (act.Habit == WarmupHabit.Inspect) EquipKnife(slot, state, pawn, now);
        if (act.Habit == WarmupHabit.Inspect)
        {
            if (elapsed > 0.25f && state.InspectButton == 0)
                state.InspectButton = controller.InjectUsercmd(slot, (ulong)PlayerButtons.Inspect, 90);
            return;
        }
        if (act.Habit == WarmupHabit.Crouch)
        {
            if (elapsed >= 0.13f && state.ActionButton == 0)
                state.ActionButton = controller.InjectUsercmd(slot, (ulong)PlayerButtons.Duck, 360);
            return;
        }
        float sweep = MathF.Sin(elapsed / 1.4f * MathF.Tau);
        state.View = act.Habit == WarmupHabit.Look ? LookAtFriend(slot,pawn,state.ActionView,elapsed) :
            new(state.ActionView.Pitch + sweep * 2, Aim.Wrap(state.ActionView.Yaw + state.ActionYaw * sweep));
        SetNativeView(bot,state.View);
        ApplyView(slot, state);
        if (state.ViewToken > 0)
        {
            PublishFreezeView(pawn,state.View);
            Aim actual = ReadView(pawn);
            freezeMeasured++;
            if (previousFreezeView.TryGetValue(slot,out var before) && before.OffsetTo(actual).Length() > 0.2f)
                freezeMotion++;
            previousFreezeView[slot] = actual;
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
            SetNativeView(bot, state.View);
            return true;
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
            SetNativeView(bot, state.View);
            return true;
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
            movement.Length()<130 || pawn.ViewOffset.Z < 55 || pawn.Bot?.IsCrouching == true || pawn.GroundEntity?.IsValid!=true || now<state.NextAction ||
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
