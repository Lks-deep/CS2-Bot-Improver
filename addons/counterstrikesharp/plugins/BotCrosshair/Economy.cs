using System.Numerics;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Utils;
using Vector = CounterStrikeSharp.API.Modules.Utils.Vector;
using Microsoft.Extensions.Logging;

namespace BotCrosshair;

public sealed partial class BotCrosshair
{
    private readonly Dictionary<int, long> ecoLocks = new();
    private readonly HashSet<int> donors = new();
    private readonly HashSet<int> recipients = new();
    private readonly HashSet<byte> flashBuyDecided = new();
    private float nextEconomyCheck;
    private bool decidedEconomy;
    private bool economyFailed;
    private int ecoCalls, sharedRifles;

    private void ResetEconomy()
    {
        if (controller != null)
            foreach (var order in ecoLocks)
                controller.ReleaseBuyPlan(order.Key, order.Value);
        ecoLocks.Clear();
        donors.Clear();
        recipients.Clear();
        flashBuyDecided.Clear();
        nextEconomyCheck = 0;
        decidedEconomy = false;
        economyFailed = false;
    }

    private static CCSWeaponBase? Primary(CCSPlayerPawn pawn)
    {
        if (pawn.WeaponServices is not { } weapons) return null;
        foreach (var handle in weapons.MyWeapons)
            if (handle.Value is { IsValid: true } weapon)
            {
                var rifle = new CCSWeaponBase(weapon.Handle);
                if (rifle.VData?.GearSlot == gear_slot_t.GEAR_SLOT_RIFLE) return rifle;
            }
        return null;
    }

    private static (string Label, int Price) ShareableRifle(byte team, CCSWeaponBase rifle)
    {
        string label = (team, rifle.DesignerName) switch
        {
            (2, "weapon_ak47") => "AK",
            (2, "weapon_galilar") => "加利尔",
            (3, "weapon_m4a1") => "M4A4",
            (3, "weapon_m4a1_silencer") => "M4A1-S",
            (3, "weapon_famas") => "法玛斯",
            _ => ""
        };
        return (label, rifle.VData?.Price ?? 0);
    }

    private void RunEconomyCheck(float now)
    {
        if (economyFailed) return;
        try
        {
            TeamEconomy(now);
        }
        catch (Exception ex)
        {
            economyFailed = true;
            Logger.LogWarning(ex, "[Bot Studio] Economy coordination paused for this round");
        }
    }

    private void TeamEconomy(float now)
    {
        if (!dust2 || !frozen || freezeStart <= 0 || now < nextEconomyCheck ||
            Utilities.GetGameRules() is not { WarmupPeriod: false, BuyTimeEnded: false } rules) return;
        nextEconomyCheck = now + 0.55f;
        var players = BotStudio.GameRoster.Players().Where(p => p is { IsValid: true, PawnIsAlive: true, TeamNum: 2 or 3,
            PlayerPawn.Value.InBuyZone: true, InGameMoneyServices: not null }).ToArray();
        if (!decidedEconomy)
        {
            decidedEconomy = true;
            if (rules.TotalRoundsPlayed > 0 && now - freezeStart <= 0.85f)
                foreach (var team in players.GroupBy(p => p.TeamNum))
                    if (studio.Allows("Eco")) TryEco(team.Key, team.ToArray());
        }
        if (now - freezeStart < 1.4f) return;
        foreach (var team in players.GroupBy(p => p.TeamNum))
        {
            if (team.Any(p => ecoLocks.ContainsKey(p.Slot))) continue;
            if (studio.Allows("LongUtility") && studio.Allows("Plans")) TryBuyOpeningFlash(team.Key, team);
            if (!studio.Allows("Rifle") || rules.TotalRoundsPlayed == 0) continue;
            foreach (var buyer in team.Where(p => EligibleBot(p) && !donors.Contains(p.Slot) && CanReceiveOrder(p.Slot)))
            {
                if (buyer.PlayerPawn.Value is not { AbsOrigin: { } origin } pawn || Primary(pawn) is not { } rifle) continue;
                var (label, price) = ShareableRifle(team.Key, rifle);
                var wallet = buyer.InGameMoneyServices!;
                if (label.Length == 0 || price <= 0 || wallet.Account < price + 2000) continue;
                var recipient = team.Where(p => p.Slot != buyer.Slot && !recipients.Contains(p.Slot) &&
                        p.InGameMoneyServices!.Account < price && p.PlayerPawn.Value is { AbsOrigin: { } target } other &&
                        Vector3.DistanceSquared(Position(origin), Position(target)) <= 420f * 420f && Primary(other) == null)
                    .OrderBy(p => p.IsBot).ThenBy(p => p.InGameMoneyServices!.Account).FirstOrDefault();
                if (recipient == null) continue;
                if (recipient.GiveNamedItem<CCSWeaponBase>(rifle.DesignerName) is not { IsValid: true }) continue;
                donors.Add(buyer.Slot);
                recipients.Add(recipient.Slot);
                Charge(buyer, price);
                sharedRifles++;
                string name = string.Concat(recipient.PlayerName.Where(ch => !char.IsControl(ch)).Take(16));
                SayFor(team.Key, buyer.Slot, $"我给 {name} 买了一把 {label}。");
            }
        }
    }

    private void TryBuyOpeningFlash(byte team, IEnumerable<CCSPlayerController> players)
    {
        if (studio.Value("UtilityMode") <= 0 || (PlanFor(team) is not (DustPlan.Long or DustPlan.SplitA) &&
            !(team == 2 && PlanFor(team) == DustPlan.Default)) || flashBuyDecided.Contains(team)) return;
        var bots = players.Where(EligibleBot).ToDictionary(p => p.Slot);
        var roles = DustOpenings.Assign(team, PlanFor(team), bots.Values.Select(bot =>
            new OpeningSpawn(bot.Slot, Position(bot.PlayerPawn.Value!.AbsOrigin!))));
        var candidate = roles.FirstOrDefault(entry => entry.Value.Name is "控中路" or "看中门");
        if (candidate.Value.Name == null) return;
        var helper = bots[candidate.Key];
        var pawn = helper.PlayerPawn.Value!;
        if (HasWeapon(pawn, 43) || pawn.AbsOrigin is not { } feet ||
            pawn.WeaponServices!.MyWeapons.Count(entry => entry.Value is { IsValid: true } item &&
                new CCSWeaponBase(item.Handle).VData?.GearSlot == gear_slot_t.GEAR_SLOT_GRENADES) >= 3)
            return;
        foreach (var entry in roles.Where(r => r.Value.Name is "抢 A 大" or "跟 A 大" or "补 A 大"))
        {
            var donor = bots[entry.Key];
            if (donor.PlayerPawn.Value is not { AbsOrigin: { } origin, WeaponServices: { } inventory } ||
                Vector3.DistanceSquared(Position(origin),Position(feet)) > 380f * 380f ||
                controller!.IsReplaying(donor.Slot) || controller.IsLocked(donor.Slot, BotControllerApi.LockKind.All)) continue;
            var flash = inventory.MyWeapons.Select(h => h.Value).FirstOrDefault(w => w is { IsValid: true, DesignerName: "weapon_flashbang" });
            if (flash == null) continue;
            uint previous = inventory.ActiveWeapon.Raw;
            try
            {
                inventory.ActiveWeapon.Raw = flash.EntityHandle.Raw;
                donor.DropActiveWeapon();
                if (!flash.IsValid || flash.OwnerEntity.IsValid) continue;
                flash.Teleport(new Vector(feet.X, feet.Y, feet.Z + 8), null, new Vector(0,0,0));
                flashBuyDecided.Add(team);
                SayFor(team,donor.Slot,"闪放你脚下了，我先去 A 大。");
                return;
            }
            finally
            {
                if (inventory.MyWeapons.Any(h => h.Raw == previous && h.IsValid)) inventory.ActiveWeapon.Raw = previous;
            }
        }
        if (helper.InGameMoneyServices!.Account < 650) return;
        if (helper.GiveNamedItem<CCSWeaponBase>("weapon_flashbang") is { IsValid: true })
        {
            Charge(helper, 200);
            flashBuyDecided.Add(team);
        }
    }

    private static void Charge(CCSPlayerController buyer, int price)
    {
        buyer.InGameMoneyServices!.Account -= price;
        Utilities.SetStateChanged(buyer, "CCSPlayerController", "m_pInGameMoneyServices");
    }

    private void TryEco(byte team, CCSPlayerController[] players)
    {
        var bots = players.Where(EligibleBot).ToArray();
        if (bots.Length < 2 || bots.Any(p => !CanReceiveOrder(p.Slot)) ||
            players.Any(p => p.InGameMoneyServices!.Account >= 2300 ||
                Primary(p.PlayerPawn.Value!) != null) || players.Max(p => p.InGameMoneyServices!.Account) <= 1000)
            return;
        foreach (var bot in bots)
        {
            long token = controller!.AcquireBuySkip(bot.Slot);
            if (token > 0)
            {
                ecoLocks.Add(bot.Slot, token);
                continue;
            }
            foreach (var ally in bots)
                if (ecoLocks.Remove(ally.Slot, out long owned)) controller.ReleaseBuyPlan(ally.Slot, owned);
            return;
        }
        ecoCalls++;
        SayFor(team, bots[0].Slot, "这把我们先 Eco，存钱下把一起起枪。");
    }
}
