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
    private readonly HashSet<int> utilityBuyChecked = new();
    private int inventoryThrows, lineupThrows, lineupRequests, utilityPurchases;

    private void ConfigureInventoryUtility()
    {
        int mode = activeUtilityMode;
        int chance = UtilityPurchaseChance(mode);
        // The original CFG disables grenade buying because its plugin creates projectiles.
        // Restore the engine's normal purchases in Studio, using its own money and ammo limits.
        Server.ExecuteCommand($"bot_allow_grenades {(mode > 0 ? 1 : 0)}; sv_bot_buy_grenade_chance {chance}; " +
            "sv_bot_buy_smoke_weight 4; sv_bot_buy_flash_weight 4; sv_bot_buy_hegrenade_weight 3; " +
            "sv_bot_buy_molotov_weight 3; sv_bot_buy_decoy_weight 0");
    }

    private static int UtilityPurchaseChance(int mode) => mode switch { 1 => 45, 2 => 75, 3 => 90, 4 => 100, _ => 0 };

    private void BuyMissingUtility(float now, CCSGameRules rules)
    {
        if (!studio.Allows("LongUtility") || activeUtilityMode==0 || rules.BuyTimeEnded ||
            FreezeRemaining(now,rules)>rules.FreezeTime-1.25f || FreezeRemaining(now,rules)<=0) return;
        int chance=UtilityPurchaseChance(activeUtilityMode);
        foreach (var bot in BotStudio.GameRoster.Players().Where(EligibleBot))
        {
            if (utilityBuyChecked.Contains(bot.Slot) || ecoLocks.ContainsKey(bot.Slot) ||
                bot.PlayerPawn.Value is not { InBuyZone:true, WeaponServices:{} inventory } pawn ||
                bot.InGameMoneyServices is not {} wallet) continue;
            utilityBuyChecked.Add(bot.Slot);
            int? required = openings.TryGetValue(bot.Slot,out var opening) && opening.Sample is { } sample
                ? sample.Run.FirstThrownUtility() : null;
            bool hasRequired = required.HasValue && AvailableWeaponDef(pawn,required.Value)>0;
            if (required.HasValue && hasRequired) continue;
            bool recordedNeed = required.HasValue && !hasRequired;
            if (!recordedNeed && (Random.Shared.Next(100)>=chance || inventory.MyWeapons.Any(h=>h.Value is {IsValid:true} item &&
                    new CCSWeaponBase(item.Handle).VData?.GearSlot==gear_slot_t.GEAR_SLOT_GRENADES))) continue;

            // Upstream buy presets can leave every bot without utility even
            // with the engine's grenade chance enabled. Recorded throws buy
            // the same grenade type first, still charging the bot's wallet.
            (string Name,int Price) item = required switch
            {
                43 => ("weapon_flashbang",200),
                44 => ("weapon_hegrenade",300),
                45 => ("weapon_smokegrenade",300),
                46 or 48 => (bot.TeamNum==3 ? "weapon_incgrenade" : "weapon_molotov",bot.TeamNum==3 ? 600 : 400),
                47 => ("weapon_decoy",50),
                _ => ((bot.Slot+rules.TotalRoundsPlayed)%4) switch
                {
                    0 => ("weapon_smokegrenade",300),
                    1 => ("weapon_flashbang",200),
                    2 => ("weapon_hegrenade",300),
                    _ => bot.TeamNum==3 ? ("weapon_incgrenade",600) : ("weapon_molotov",400)
                }
            };
            if (!recordedNeed && wallet.Account<item.Price) item=("weapon_flashbang",200);
            if (wallet.Account<item.Price || bot.GiveNamedItem<CCSWeaponBase>(item.Name) is not {IsValid:true}) continue;
            Charge(bot,item.Price);
            utilityPurchases++;
        }
    }

    private bool QueueInventoryThrow(int slot, string kind, Vector3 origin, Vector3 velocity)
    {
        if (!enabled || frozen || !mapReady || !studio.Allows("LongUtility") || activeUtilityMode == 0 ||
            openingStarted <= 0 || Server.CurrentTime-openingStarted < 0.7f ||
            controller == null || !states.TryGetValue(slot, out var s) ||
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
            "molotov" or "incgrenade" => (HasWeapon(pawn,48) ? 48 : 46,"molotov_projectile"),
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
        StopWalking(slot,s);
        StopTravelRun(slot,s);
        StopOpeningRun(slot,s);
        StopFollowingSteps(slot,s);
        StopRecordedContactSteps(slot,s);
        StopFiring(slot,s);
        SetFireBlock(slot,s,false);
        s.MoveToken = controller.StartUsercmdMovement(slot,0,0);
        if (s.MoveToken <= 0) return false;
        s.UtilityWeapon = def;
        var direction = Aim.Toward(velocity);
        s.InventoryAim = new(Math.Clamp((direction.Pitch + 10f) / (direction.Pitch < -10f ? 0.889f : 1.111f), -89, 89),
            velocity.X == 0 && velocity.Y == 0 ? pawn.EyeAngles.Y : direction.Yaw);
        s.FlashStart = Server.CurrentTime;
        s.Lineup = new(pawn.EntityHandle.Raw, projectile, origin, velocity, s.FlashStart + 3.4f);
        s.UtilityEquippedAt = s.NextEquipAttempt = 0;
        s.FlashThrown = false;
        s.ThrowReleased = false;
        s.PinReadyAt = 0;
        HoldThrowButtonsUp(slot,s);
        if (s.ThrowSuppression <= 0)
        {
            FinishLongFlash(slot,s,pawn,bot);
            return false;
        }
        s.View = ReadView(pawn);
        s.Velocity = Vector2.Zero;
        lineupRequests++;
        return true;
    }

    private bool AdvanceInventoryThrow(int slot, State s, CCSPlayerPawn pawn, CCSBot bot, float now, float dt)
    {
        if (s.InventoryAim is not { } aim) return false;
        int active = controller!.BotActiveWeaponDef(slot);
        if (s.FlashThrown || now - s.FlashStart >= 3.4f || (active != s.UtilityWeapon && s.UtilityEquippedAt > 0) ||
            bot.IsEnemyVisible && s.ActionButton == 0 && !s.ThrowReleased || !HasWeapon(pawn,s.UtilityWeapon))
        {
            FinishLongFlash(slot,s,pawn,bot);
            return false;
        }
        if (s.ThrowReleased) return true;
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
        if (!SetViewToken(slot,s))
        {
            FinishLongFlash(slot,s,pawn,bot);
            return false;
        }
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
