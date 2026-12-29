using System.Numerics;
using BotControllerApi;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Core.Capabilities;
using CounterStrikeSharp.API.Modules.Utils;
using Vector = CounterStrikeSharp.API.Modules.Utils.Vector;

namespace BotCrosshair;

public sealed partial class BotCrosshair
{
    private static readonly PluginCapability<Func<int,string,Vector3,Vector3,bool>> ThrowRequests = new("botstudio:inventory-lineup");

    private sealed record Lineup(uint Pawn, string Projectile, Vector3 Origin, Vector3 Velocity, float Until);
    private readonly Dictionary<uint,Lineup> pendingLineups = new();
    private int inventoryThrows, lineupThrows;

    private bool QueueInventoryThrow(int slot, string kind, Vector3 origin, Vector3 velocity)
    {
        if (!enabled || frozen || !mapReady || NativeRollout(Server.CurrentTime) || controller == null || !states.TryGetValue(slot, out var s) ||
            s.FlashStart > 0 || s.Follow != null || !CanReceiveOrder(slot) ||
            Utilities.GetPlayerFromSlot(slot) is not { } player || !EligibleBot(player) ||
            player.PlayerPawn.Value is not { IsDefusing: false, WeaponServices: { } inventory, AbsOrigin: { } feet } pawn ||
            pawn.Handle != s.Pawn || pawn.BlindUntilTime > Server.CurrentTime ||
            inventory.ActiveWeapon.Value?.DesignerName == "weapon_c4" ||
            pawn.GroundEntity?.IsValid != true || pawn.Bot is not { IsEnemyVisible:false, IsAttacking:false, IsOpeningDoor:false } bot ||
            (controller.GetWeaponLock(slot) != LockTarget.None && s.KnifeToken <= 0)) return false;
        (int def, string projectile) = kind switch {
            "flash" => (43,"flashbang_projectile"), "he" => (44,"hegrenade_projectile"),
            "smoke" => (45,"smokegrenade_projectile"),
            "molotov" or "incgrenade" => (player.TeamNum == 3 ? 48 : 46,"molotov_projectile"),
            _ => (0,"")
        };
        Vector3 eye = Position(feet) + Vector3.UnitZ * pawn.ViewOffset.Z;
        if (def == 0 || !HasWeapon(pawn,def) || !float.IsFinite(origin.LengthSquared()) || Vector3.DistanceSquared(eye,origin) > 85*85 ||
            !float.IsFinite(velocity.LengthSquared()) || velocity.LengthSquared() < 1 ||
            Trace.TraceEndShape(new(eye.X,eye.Y,eye.Z),new(origin.X,origin.Y,origin.Z),pawn,World).Fraction < 0.98f) return false;
        UnlockKnife(slot,s);
        StopView(slot,s,bot);
        StopActions(slot,s);
        StopBrake(slot,s);
        StopFiring(slot,s);
        SetFireBlock(slot,s,false);
        s.UtilityWeapon = def;
        var direction = Aim.Toward(velocity);
        s.InventoryAim = new(Math.Clamp((direction.Pitch + 10f) / (direction.Pitch < -10f ? 0.889f : 1.111f), -89, 89),
            velocity.X == 0 && velocity.Y == 0 ? pawn.EyeAngles.Y : direction.Yaw);
        s.FlashStart = Server.CurrentTime;
        s.Lineup = new(pawn.EntityHandle.Raw, projectile, origin, velocity, s.FlashStart + 3.4f);
        s.UtilityEquippedAt = s.NextEquipAttempt = 0;
        s.FlashThrown = false;
        HoldThrowButtonsUp(slot,s);
        s.View = ReadView(pawn);
        s.Velocity = Vector2.Zero;
        s.MoveToken = controller.StartUsercmdMovement(slot,0,0);
        return true;
    }

    private bool AdvanceInventoryThrow(int slot, State s, CCSPlayerPawn pawn, CCSBot bot, float now, float dt)
    {
        if (s.InventoryAim is not { } aim) return false;
        int active = controller!.BotActiveWeaponDef(slot);
        if (s.FlashThrown || now - s.FlashStart >= 2.8f || (active != s.UtilityWeapon && s.UtilityEquippedAt > 0) ||
            bot.IsEnemyVisible && s.ActionButton == 0 && !s.ThrowReleased || !HasWeapon(pawn,s.UtilityWeapon))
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

    private void ApplyLineup(CEntityInstance entity)
    {
        if (pendingLineups.Count == 0 ||
            entity.DesignerName is not ("flashbang_projectile" or "hegrenade_projectile" or "smokegrenade_projectile" or "molotov_projectile"))
            return;
        var grenade = new CBaseCSGrenadeProjectile(entity.Handle);
        Server.NextFrame(() =>
        {
            if (!grenade.IsValid || grenade.Thrower.Value is not { IsValid:true } thrower ||
                !pendingLineups.TryGetValue(thrower.EntityHandle.Raw,out var shot) ||
                shot.Projectile != grenade.DesignerName) return;
            pendingLineups.Remove(shot.Pawn);
            if (frozen || Server.CurrentTime > shot.Until || grenade.AbsOrigin is not { } from ||
                Vector3.DistanceSquared(Position(from),shot.Origin) > 95*95) return;
            var destination = new Vector(shot.Origin.X,shot.Origin.Y,shot.Origin.Z);
            if (Trace.TraceEndShape(from,destination,new CCSPlayerPawn(thrower.Handle),World).Fraction < 0.98f) return;
            var launch = new Vector(shot.Velocity.X,shot.Velocity.Y,shot.Velocity.Z);
            grenade.Teleport(destination,null,launch);
            grenade.InitialPosition.X = destination.X;
            grenade.InitialPosition.Y = destination.Y;
            grenade.InitialPosition.Z = destination.Z;
            grenade.InitialVelocity.X = launch.X;
            grenade.InitialVelocity.Y = launch.Y;
            grenade.InitialVelocity.Z = launch.Z;
            lineupThrows++;
        });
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
            if (s.ThrowReleased && s.Lineup is { } lineup) pendingLineups[lineup.Pawn] = lineup;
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
