using System.Numerics;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;

namespace BotCrosshair;

public sealed partial class BotCrosshair
{
    private int openingFlashes;

    private bool UpdateLongFlash(int slot, State state, CCSPlayerPawn pawn, CCSBot bot, Vector3 pos, float now,
        float dt, float speed, bool grounded, bool danger, Func<Vector3, float> trace)
    {
        if (!openings.TryGetValue(slot, out var assigned) || assigned.Pawn != state.Pawn ||
            !DustOpenings.IsLongFlash(assigned.Route)) return false;
        if (state.FlashStart > 0 && (danger || !state.OpeningWaiting || state.FlashThrown ||
            now - state.FlashStart >= 2.05f || !grounded || speed > 65f))
        {
            FinishLongFlash(slot, state, pawn, bot);
            return false;
        }

        // This release angle approximates a recorded standing flash from outside Long Doors.
        // Check the initial arc before committing to the throw.
        bool ct = assigned.Team == 3;
        Aim aim = ct ? new(-42f, -84f) : new(-10f, 83f);
        Vector3 arc = ct ? new(17, -152, 165) : new(22, 175, 105);
        if (state.FlashStart == 0)
        {
            if (danger || !state.OpeningWaiting || assigned.UtilityAttempted || !grounded || speed >= 28f ||
                !HasWeapon(pawn, 43) || trace(pos + arc) < 0.98f) return false;
            assigned.UtilityAttempted = true;
            UnlockKnife(slot, state);
            StopActions(slot, state);
            if (controller!.GetWeaponLock(slot) != BotControllerApi.LockTarget.None ||
                !controller.SwitchBotWeapon(slot, 43)) return false;
            state.FlashStart = now;
            state.FlashThrown = false;
            state.View = ReadView(pawn);
            state.Velocity = Vector2.Zero;
        }
        if (controller!.BotActiveWeaponDef(slot) != 43) return true;
        state.View = state.View.Advance(aim, dt, true, ref state.Velocity);
        ApplyView(slot, state);
        if (state.ViewToken > 0 && state.ActionButton <= 0 && now - state.FlashStart > 0.58f &&
            state.View.OffsetTo(aim).Length() < 2.5f)
            state.ActionButton = controller.InjectUsercmd(slot, (ulong)PlayerButtons.Attack, 160);
        return true;
    }

    private void FinishLongFlash(int slot, State state, CCSPlayerPawn pawn, CCSBot bot)
    {
        if (state.FlashStart == 0) return;
        StopView(slot, state, bot);
        StopActions(slot, state);
        state.FlashStart = 0;
        if (controller!.BotActiveWeaponDef(slot) != 43) return;
        int gun = FindGun(pawn);
        if (gun > 0) controller.SwitchBotWeapon(slot, gun);
    }
}
