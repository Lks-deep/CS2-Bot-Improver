using System.Numerics;
using BotControllerApi;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Core.Capabilities;

namespace BotCrosshair;

public sealed partial class BotCrosshair
{
    private static readonly PluginCapability<Func<int,string,float,float,float,bool,int>> ThrowRequests = new("botstudio:throw");

    private int inventoryThrows;

    // A purchase is charged by NadeSystem only after the real item is in inventory.
    private int QueueInventoryThrow(int slot, string kind, float x, float y, float z, bool canBuy)
    {
        if (!enabled || frozen || !mapReady || controller == null || !states.TryGetValue(slot, out var s) ||
            s.FlashStart > 0 || s.InventoryAim != null || !CanReceiveOrder(slot) ||
            Utilities.GetPlayerFromSlot(slot) is not { } player || !EligibleBot(player) ||
            player.PlayerPawn.Value is not { IsDefusing: false, WeaponServices: { } inventory } pawn ||
            pawn.Handle != s.Pawn || pawn.BlindUntilTime > Server.CurrentTime ||
            inventory.ActiveWeapon.Value?.DesignerName == "weapon_c4" || pawn.Bot is not { } bot ||
            (controller.GetWeaponLock(slot) != LockTarget.None && s.KnifeToken <= 0)) return 0;
        (int def, string item) = kind switch {
            "flash" => (43,"flashbang"), "he" => (44,"hegrenade"), "smoke" => (45,"smokegrenade"),
            "decoy" => (47,"decoy"), "molotov" or "incgrenade" => player.TeamNum == 3 ? (48,"incgrenade") : (46,"molotov"),
            _ => (0,"")
        };
        if (def == 0) return 0;
        bool owned = HasWeapon(pawn, def);
        if (!owned && (!canBuy || inventory.MyWeapons.Count(h => h.Value is { IsValid: true } w &&
            new CCSWeaponBase(w.Handle).VData?.GearSlot == gear_slot_t.GEAR_SLOT_GRENADES) >= 4 ||
            player.GiveNamedItem<CCSWeaponBase>("weapon_" + item) is not { IsValid: true })) return 0;
        LeaveRoute(slot,s);
        UnlockKnife(slot,s);
        StopView(slot,s,bot);
        StopActions(slot,s);
        StopBrake(slot,s);
        StopFiring(slot,s);
        SetFireBlock(slot,s,false);
        s.UtilityWeapon = def;
        var direction = Aim.Toward(new(x,y,z));
        s.InventoryAim = new(Math.Clamp((direction.Pitch + 10f) / (direction.Pitch < -10f ? 0.889f : 1.111f), -89, 89),
            x == 0 && y == 0 ? pawn.EyeAngles.Y : direction.Yaw);
        s.FlashStart = Server.CurrentTime;
        s.UtilityEquippedAt = s.NextEquipAttempt = 0;
        s.FlashThrown = false;
        HoldThrowButtonsUp(slot,s);
        s.View = ReadView(pawn);
        s.Velocity = Vector2.Zero;
        return owned ? 1 : 2;
    }

    private bool AdvanceInventoryThrow(int slot, State s, CCSPlayerPawn pawn, CCSBot bot, float now, float dt)
    {
        if (s.InventoryAim is not { } aim) return false;
        int active = controller!.BotActiveWeaponDef(slot);
        if (s.FlashThrown || now - s.FlashStart >= 2.8f || (active != s.UtilityWeapon && s.UtilityEquippedAt > 0))
        {
            FinishLongFlash(slot,s,pawn,bot);
            return false;
        }
        if (active != s.UtilityWeapon)
        {
            if (now >= s.NextEquipAttempt)
            {
                controller.SwitchBotWeapon(slot,s.UtilityWeapon);
                s.NextEquipAttempt = now + 0.17f;
            }
            return true;
        }
        if (s.UtilityEquippedAt == 0) s.UtilityEquippedAt = now;
        s.View = s.View.Advance(aim,dt,true,ref s.Velocity);
        ApplyView(slot,s);
        PressThrowWhenReady(slot,s,pawn,aim,now);
        return true;
    }

    private void PressThrowWhenReady(int slot, State s, CCSPlayerPawn pawn, Aim aim, float now)
    {
        if (s.ViewToken <= 0 || s.ThrowReleased || s.UtilityEquippedAt <= 0 ||
            now - s.UtilityEquippedAt < 0.65f || pawn.WeaponServices?.ActiveWeapon.Value is not { IsValid: true } w ||
            new CCSWeaponBase(w.Handle).AttributeManager.Item.ItemDefinitionIndex != s.UtilityWeapon ||
            (s.ActionButton <= 0 && w.NextPrimaryAttackTick > Server.TickCount) || ReadView(pawn).OffsetTo(aim).Length() > 5) return;
        if (s.ActionButton <= 0)
        {
            EndThrowButtons(slot,s);
            s.ActionButton = controller!.InjectUsercmd(slot,(ulong)PlayerButtons.Attack,700);
            return;
        }
        if (!new CBaseCSGrenade(w.Handle).PinPulled) return;
        if (s.PinReadyAt == 0) s.PinReadyAt = now + 0.20f;
        if (now >= s.PinReadyAt)
        {
            controller!.CancelUsercmdInjection(slot,s.ActionButton);
            s.ActionButton = 0;
            // The native bot may hold attack continuously after our own press expires.
            HoldThrowButtonsUp(slot,s);
            s.ThrowReleased = s.ThrowSuppression > 0;
        }
    }

    private void HoldThrowButtonsUp(int slot,State s)
    {
        if (s.ThrowSuppression <= 0)
            s.ThrowSuppression = controller!.StartUsercmdSuppression(slot,(ulong)(PlayerButtons.Attack | PlayerButtons.Attack2));
    }

    private void EndThrowButtons(int slot,State s)
    {
        if (s.ThrowSuppression > 0) controller!.CancelUsercmdSuppression(slot,s.ThrowSuppression);
        s.ThrowSuppression = 0;
    }
}
