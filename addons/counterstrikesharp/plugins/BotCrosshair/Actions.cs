using System.Numerics;
using BotControllerApi;
using BotStudio;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Utils;
using Microsoft.Extensions.Logging;

namespace BotCrosshair;

public sealed partial class BotCrosshair
{
    private StudioSettings studio = new();
    private float freezeStart;
    private const int Peek = 1, Spin = 2, Shoulder = 3;
    private int feints, widePeeks, spinJumps, spinAirborne, warmups, shoulderHolds, repeeks;
    private enum WarmupHabit { Glance, Turn, Crouch, Inspect }
    private readonly Dictionary<int, WarmupHabit> warmupActors = new();
    private bool pickedWarmupActors;

    private void PickWarmupActors()
    {
        var bots = BotStudio.GameRoster.Players().Where(EligibleBot)
            .OrderBy(_ => Random.Shared.Next()).Take(Random.Shared.Next(1, 3)).ToArray();
        pickedWarmupActors = bots.Length > 0;
        foreach (var bot in bots)
        {
            int habit = Random.Shared.Next(studio.Inspect ? 4 : 3);
            if (habit == (int)WarmupHabit.Crouch && warmupActors.ContainsValue(WarmupHabit.Crouch))
                habit = (int)WarmupHabit.Glance;
            warmupActors[bot.Slot] = (WarmupHabit)habit;
        }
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
        if (state.SwitchesLeft < 0)
        {
            state.SwitchesLeft = Random.Shared.Next(3) == 0 ? Random.Shared.Next(1, 4) * 2 : 0;
            state.NextFidget = now + 0.28f + Random.Shared.NextSingle() * 0.65f;
        }
        if (state.SwitchesLeft > 0 && now >= state.NextFidget)
        {
            bool drawGun = state.SwitchesLeft % 2 == 0;
            if (drawGun) Draw(slot, state, pawn, weapon, now);
            else
            {
                state.NextKnife = now;
                EquipKnife(slot, state, pawn, now);
            }
            state.SwitchesLeft--;
            state.NextFidget = now + 0.21f + Random.Shared.NextSingle() * 0.13f;
        }
        else if (state.SwitchesLeft % 2 == 0) EquipKnife(slot, state, pawn, now);
        if (!warmupActors.TryGetValue(slot, out var habit)) habit = WarmupHabit.Glance;
        if (state.WarmupStep == 4)
        {
            if (now < state.NextAction) return;
            state.WarmupStep = 0;
        }
        if (state.NextAction > 0) habit = WarmupHabit.Glance;
        if (state.WarmupStep == 0)
        {
            state.ActionStart = now + 0.25f + Random.Shared.NextSingle() * 1.5f;
            state.ActionYaw = (Random.Shared.Next(2) == 0 ? -1 : 1) *
                (habit == WarmupHabit.Turn ? Random.Shared.Next(2, 5) * 90f : 5f + Random.Shared.NextSingle() * 22f);
            state.ActionEnd = state.ActionStart + (habit == WarmupHabit.Turn ? 1.6f : 1.15f);
            state.WarmupStep = 1;
        }
        if (now < state.ActionStart) return;
        if (now >= state.ActionEnd)
        {
            StopView(slot, state, bot);
            StopActions(slot, state);
            state.WarmupStep = 4;
            state.NextAction = now + 1.3f + Random.Shared.NextSingle() * 3.5f;
            return;
        }
        if (state.WarmupStep == 1)
        {
            state.ActionView = ReadView(pawn);
            state.WarmupStep = 2;
            warmups++;
            if (habit == WarmupHabit.Crouch)
                state.ActionButton = controller.InjectUsercmd(slot, (ulong)PlayerButtons.Duck, 270);
            if (habit == WarmupHabit.Inspect)
                EquipKnife(slot, state, pawn, now);
        }
        float progress = Math.Clamp((now - state.ActionStart) / (state.ActionEnd - state.ActionStart), 0f, 1f);
        if (habit is WarmupHabit.Glance or WarmupHabit.Turn)
        {
            float phase = habit == WarmupHabit.Turn ? progress * progress * (3f - 2f * progress) : MathF.Pow(MathF.Sin(progress * MathF.PI), 2);
            Aim initial = state.ActionView;
            state.View = new(initial.Pitch + 3f * MathF.Sin(progress * MathF.PI),
                Aim.Wrap(initial.Yaw + phase * state.ActionYaw));
            ApplyView(slot, state);
        }
        if (habit == WarmupHabit.Inspect && state.WarmupStep == 2 && progress >= 0.4f &&
            weapon.VData?.GearSlot == gear_slot_t.GEAR_SLOT_KNIFE)
        {
            state.WarmupStep = 3;
            state.InspectButton = controller.InjectUsercmd(slot, (ulong)PlayerButtons.Inspect, 80);
        }
    }

    private void StartPeek(int slot, State state, Vector3 eye, Vector3 edge, Vector3 movement,
        float now, Func<Vector3, float> trace, bool deliberate = false)
    {
        if (state.Action != 0 || state.MoveToken > 0 || now < state.NextAction ||
            (!deliberate && Random.Shared.NextSingle() > 0.33f)) return;
        var side = Vector3.Normalize(new Vector3(-movement.Y, movement.X, 0));
        float sign = Vector3.Dot(edge - eye, side) > 0 ? -1f : 1f;
        float clear = trace(eye + side * sign * 96f);
        if (clear < 0.95f) return;
        bool wide = !deliberate && Random.Shared.Next(3) == 0;
        state.MoveToken = controller!.StartUsercmdMovement(slot, 0.18f, sign * (wide ? 0.56f : 0.32f));
        if (state.MoveToken <= 0) return;
        state.Action = Peek;
        state.ActionStart = now;
        state.Repeek = !wide && !deliberate && Random.Shared.Next(3) == 0;
        state.RepeekStarted = false;
        state.ActionEnd = now + (state.Repeek ? 0.62f : wide ? 0.38f : 0.28f);
        state.PeekSide = sign;
        state.ActionView = Aim.Toward(edge - eye);
        state.NextAction = now + 6f + Random.Shared.NextSingle() * 2f;
        if (wide) widePeeks++;
        else feints++;
    }

    private bool UpdateActions(int slot, State state, CCSPlayerPawn pawn, CCSBot bot, Vector3 eye, Vector3 movement,
        float now, bool canTravel, bool danger, Route route, Func<Vector3, float> trace)
    {
        if (studio.Inspect && state.InspectAt > 0 && now >= state.InspectAt)
        {
            state.InspectAt = 0;
            if (!danger && state.KnifeToken > 0 && controller!.BotActiveWeaponDef(slot) == 9001)
                state.InspectButton = controller.InjectUsercmd(slot, (ulong)PlayerButtons.Inspect, 80);
        }
        if (state.Action == Peek)
        {
            if (!studio.Peeks || danger || route.Hurry || now >= state.ActionEnd || bot.EyeAnglesUnderPathFinderControl)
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
            if (elapsed > 0.12f && state.ActionButton == 0)
                state.ActionButton = controller!.InjectUsercmd(slot, (ulong)PlayerButtons.Duck, 100);
            state.View = SmoothAim(state, state.ActionView, Server.TickInterval, true);
            SetNativeView(bot, state.View);
            return true;
        }
        if (state.Action == Shoulder)
        {
            if (!studio.Peeks || danger || now >= state.ActionEnd || bot.EyeAnglesUnderPathFinderControl)
            {
                StopActions(slot, state);
                return false;
            }
            float movementSide = now - state.ActionStart < 0.17f ? state.PeekSide : -state.PeekSide;
            controller!.UpdateUsercmdMovement(slot, state.MoveToken, 0f, movementSide * Ratio("ShoulderSpeed"));
            state.View = SmoothAim(state, state.ActionView, Server.TickInterval, true);
            SetNativeView(bot, state.View);
            return true;
        }
        if (state.Action == Spin)
        {
            if (!state.SpinAirborne && pawn.AbsVelocity.Z > 60 && pawn.GroundEntity?.IsValid != true)
            {
                state.SpinAirborne = true;
                spinAirborne++;
            }
            if (!studio.SpinJump || danger || route.Draw || now >= state.ActionEnd)
            {
                StopView(slot, state, bot);
                StopActions(slot, state);
                return false;
            }
            float phase = Math.Clamp((now - state.ActionStart) / (state.ActionEnd - state.ActionStart), 0f, 1f);
            float angle = phase * MathF.PI * 2;
            float sign = state.PeekSide;
            state.View = new(state.ActionPitch, Aim.Wrap(state.ActionYaw + phase * 360f * sign));
            // Keep the world-space movement aligned with the original route while turning.
            controller!.UpdateUsercmdMovement(slot, state.MoveToken, MathF.Cos(angle), -MathF.Sin(angle) * sign);
            ApplyView(slot, state);
            return true;
        }
        if (!studio.SpinJump || danger || route.Draw || route.Hurry || !canTravel ||
            state.KnifeToken <= 0 || now < state.NextAction || pawn.MoveType == MoveType_t.MOVETYPE_LADDER) return false;
        if (movement.Length() < 130) return false;
        Aim heading = Aim.Toward(movement);
        if (MathF.Abs(Aim.Wrap(heading.Yaw - ReadView(pawn).Yaw)) > 20f) return false;
        var along = Vector3.Normalize(movement);
        if (trace(eye + along * 220f) < 0.999f || trace(eye + along * 96f + Vector3.UnitZ * 50f) < 0.999f) return false;
        state.NextAction = now + 1.8f + Random.Shared.NextSingle();
        if (Random.Shared.Next(100) >= studio.Value("SpinChance")) return false;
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

    private void StartShoulder(int slot, State state, Vector3 eye, Aim aim, float now, Func<Vector3, float> trace)
    {
        if (!studio.Peeks || state.Action != 0 || state.MoveToken > 0 || now < state.NextAction) return;
        state.NextAction = now + 3.5f + Random.Shared.NextSingle() * 3f;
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
        state.ActionEnd = now + 0.34f;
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
