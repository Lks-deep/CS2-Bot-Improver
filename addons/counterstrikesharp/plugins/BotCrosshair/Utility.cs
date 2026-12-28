using System.Numerics;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;

namespace BotCrosshair;

public sealed partial class BotCrosshair
{
    private int openingFlashes, openingDoorGrenades;

    private bool ReadyForLongThrow(byte team, int grenade, Vector3 landing)
    {
        if (grenade != 43)
            return !BotStudio.GameRoster.Players().Any(p => p.TeamNum == team && p.PawnIsAlive &&
                p.PlayerPawn.Value?.AbsOrigin is { } at && Vector3.DistanceSquared(Position(at), landing) < 370f * 370f);
        return openings.Any(p => p.Value.Team == team && p.Value.Route.Name == "抢 A 大" &&
            Utilities.GetPlayerFromSlot(p.Key) is { PawnIsAlive: true, PlayerPawn.Value.AbsOrigin: { } origin } &&
            (team == 2 ? origin.Y > 180 && origin.Y < 990 : origin.X > 680 && origin.Y > 1200));
    }

    private bool UpdateLongFlash(int slot, State state, CCSPlayerPawn pawn, CCSBot bot, Vector3 pos, float now,
        float dt, float speed, bool grounded, bool danger, Func<Vector3, float> trace)
    {
        if (!openings.TryGetValue(slot, out var assigned) || assigned.Pawn != state.Pawn ||
            assigned.Route.Grenade == 0) return false;
        int grenade = assigned.Route.Grenade;
        if (state.FlashStart > 0 && (danger || !state.OpeningWaiting || state.FlashThrown ||
            now - state.FlashStart >= 3.1f || !grounded || speed > 65f))
        {
            FinishLongFlash(slot, state, pawn, bot);
            return false;
        }

        // Match the side and release to the recorded Dust II NadeSystem trajectories.
        bool ct = assigned.Team == 3;
        Vector3 launch = grenade == 43 ? (ct ? new(44,-449,502) : new(76,633,223)) :
            ct ? new(-635,-19,229) : grenade == 44 ? new(-5,675,-8) : new(-256,906,249);
        Aim direction = Aim.Toward(launch);
        Aim aim = direction with { Pitch = (direction.Pitch + 10f) / (direction.Pitch < -10f ? 0.889f : 1.111f) };
        Vector3 arc = new Vector3(0, 0, pawn.ViewOffset.Z) + Vector3.Normalize(launch) * 90f;
        Vector3 landing = ct ? new(675,1167,30) : new(628,888,4);
        if (state.FlashStart == 0)
        {
            if (danger || !state.OpeningWaiting || assigned.UtilityAttempted || !grounded || speed >= 28f ||
                !HasWeapon(pawn, grenade) || trace(pos + arc) < 0.98f ||
                !ReadyForLongThrow(assigned.Team, grenade, landing)) return false;
            UnlockKnife(slot, state);
            StopActions(slot, state);
            if (controller!.GetWeaponLock(slot) != BotControllerApi.LockTarget.None ||
                !controller.SwitchBotWeapon(slot, grenade)) return false;
            assigned.UtilityAttempted = true;
            state.UtilityEquippedAt = 0;
            state.UtilityWeapon = grenade;
            state.FlashStart = now;
            state.FlashThrown = false;
            HoldThrowButtonsUp(slot,state);
            state.View = ReadView(pawn);
            state.Velocity = Vector2.Zero;
        }
        if (controller!.BotActiveWeaponDef(slot) != grenade)
        {
            if (state.UtilityEquippedAt > 0) FinishLongFlash(slot, state, pawn, bot);
            return true;
        }
        if (state.UtilityEquippedAt == 0) state.UtilityEquippedAt = now;
        state.View = state.View.Advance(aim, dt, true, ref state.Velocity);
        ApplyView(slot, state);
        if (ReadyForLongThrow(assigned.Team, grenade, landing))
            PressThrowWhenReady(slot, state, pawn, aim, now);
        return true;
    }

    private void FinishLongFlash(int slot, State state, CCSPlayerPawn pawn, CCSBot bot)
    {
        if (state.FlashStart == 0) return;
        StopView(slot, state, bot);
        StopActions(slot, state);
        state.FlashStart = state.UtilityEquippedAt = 0;
        state.InventoryAim = null;
        state.Lineup = null;
        state.ThrowReleased = false;
        state.PinReadyAt = 0;
        EndThrowButtons(slot,state);
        if (controller!.BotActiveWeaponDef(slot) != state.UtilityWeapon) return;
        int gun = FindGun(pawn);
        if (gun > 0) controller.SwitchBotWeapon(slot, gun);
    }
}
