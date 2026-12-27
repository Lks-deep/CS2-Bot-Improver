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
    private const int Peek = 1, Spin = 2;
    private int feints, widePeeks, spinJumps, warmups;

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
        if (controller == null || bot.IsAttacking || bot.IsEnemyVisible || pawn.IsDefusing) return;
        float now = Server.CurrentTime;
        if (now - freezeStart > 8f)
        {
            StopView(slot, state, bot);
            StopActions(slot, state);
            return;
        }
        if (state.WarmupStep == 0)
        {
            state.ActionView = ReadView(pawn);
            state.NextAction = now + Random.Shared.NextSingle() * 0.6f;
            state.WarmupStep = 1;
            warmups++;
        }
        float elapsed = now - freezeStart;
        Aim initial = state.ActionView;
        float yaw = initial.Yaw + 26f * MathF.Sin(elapsed * 4f + slot * 0.63f);
        float pitch = initial.Pitch + 5f * MathF.Sin(elapsed * 3f + slot);
        state.View = new(Math.Clamp(pitch, -89f, 89f), Aim.Wrap(yaw));
        ApplyView(slot, state);
        if (now < state.NextAction) return;
        state.NextAction = now + 0.35f + Random.Shared.NextSingle() * 0.55f;
        switch (state.WarmupStep++ % 4)
        {
            case 1:
                EquipKnife(slot, state, pawn, now);
                break;
            case 2:
                if (studio.Inspect && weapon.VData?.GearSlot == gear_slot_t.GEAR_SLOT_KNIFE)
                    state.InspectButton = controller.InjectUsercmd(slot, (ulong)PlayerButtons.Inspect, 80);
                state.ActionButton = controller.InjectUsercmd(slot, (ulong)PlayerButtons.Duck, 240);
                break;
            case 3:
                Draw(slot, state, pawn, weapon, now);
                break;
            case 0:
                EquipKnife(slot, state, pawn, now);
                break;
        }
        if (studio.RunWithKnife && now - freezeStart > 2.5f && state.WarmupStep % 4 == 0)
            state.NextAction += 0.4f;
    }

    private void StartPeek(int slot, State state, Vector3 eye, Vector3 edge, Vector3 movement,
        float now, Func<Vector3, float> trace)
    {
        if (state.Action != 0 || state.MoveToken > 0 || now < state.NextAction ||
            Random.Shared.NextSingle() > 0.33f) return;
        var side = Vector3.Normalize(new Vector3(-movement.Y, movement.X, 0));
        float sign = Vector3.Dot(edge - eye, side) > 0 ? -1f : 1f;
        float clear = trace(eye + side * sign * 96f);
        if (clear < 0.95f) return;
        bool wide = Random.Shared.Next(3) == 0;
        state.MoveToken = controller!.StartUsercmdMovement(slot, 0.18f, sign * (wide ? 0.56f : 0.32f));
        if (state.MoveToken <= 0) return;
        state.Action = Peek;
        state.ActionStart = now;
        state.ActionEnd = now + (wide ? 0.38f : 0.28f);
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
            if (state.ActionEnd - state.ActionStart < 0.3f && elapsed > 0.12f)
                controller!.UpdateUsercmdMovement(slot, state.MoveToken, 0.14f, -state.PeekSide * 0.43f);
            if (elapsed > 0.12f && state.ActionButton == 0)
                state.ActionButton = controller!.InjectUsercmd(slot, (ulong)PlayerButtons.Duck, 100);
            state.View = state.View.Advance(state.ActionView, Server.TickInterval, true, ref state.Velocity);
            SetNativeView(bot, state.View);
            return true;
        }
        if (state.Action == Spin)
        {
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
        if (!studio.SpinJump || danger || route.Draw || route.Hurry || route.Focus.HasValue || !canTravel ||
            state.KnifeToken <= 0 || now < state.NextAction || bot.EyeAnglesUnderPathFinderControl) return false;
        state.NextAction = now + 12f + Random.Shared.NextSingle() * 10f;
        if (Random.Shared.NextSingle() > 0.12f || movement.Length() < 130) return false;
        Aim heading = Aim.Toward(movement);
        if (MathF.Abs(Aim.Wrap(heading.Yaw - ReadView(pawn).Yaw)) > 20f) return false;
        var along = Vector3.Normalize(movement);
        if (trace(eye + along * 220f) < 0.999f) return false;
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
        state.ActionPitch = ReadView(pawn).Pitch;
        state.PeekSide = Random.Shared.Next(2) == 0 ? -1 : 1;
        state.Action = Spin;
        spinJumps++;
        return true;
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
