using System.Numerics;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;

namespace BotCrosshair;

public sealed partial class BotCrosshair
{
    private (int Slot, uint Pawn, bool A, float Until)? breach;
    private int postPlantOrders, entryOrders, splitOrders, bombRecoveries, droppedBombGuards, bombPickups;

    private void NoticeSiteEntry(CCSPlayerController victim, CCSPlayerController? attacker)
    {
        if (!enabled || !mapReady || !dust2 || frozen || planted || victim.TeamNum != 3 ||
            attacker is not { IsValid: true, TeamNum: 2, PlayerPawn.Value: { AbsOrigin: { } from } killer } ||
            victim.PlayerPawn.Value?.AbsOrigin is not { } down || Dust2.Bombsite(Position(down)) is not bool a ||
            Vector3.DistanceSquared(Position(from),Position(down)) > 850*850) return;
        breach = (attacker.Slot,killer.EntityHandle.Raw,a,Server.CurrentTime + 7);
    }

    private static bool CarriesBomb(CCSPlayerPawn pawn)
    {
        var weapons = pawn.WeaponServices?.MyWeapons;
        if (weapons == null) return false;
        foreach (var handle in weapons)
            if (handle.Value is { IsValid: true } weapon && string.Equals(weapon.DesignerName, "weapon_c4", StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    private static Vector3? DroppedBombPosition(CCSPlayerController[] active, out bool carried)
    {
        carried = false;
        foreach (var player in active)
            if (player.TeamNum == 2 && player.PawnIsAlive && CarriesBomb(player.PlayerPawn.Value!))
            {
                carried = true;
                return null;
            }
        foreach (var c4 in Utilities.FindAllEntitiesByDesignerName<CC4>("weapon_c4"))
        {
            if (!c4.IsValid || c4.BombPlanted || c4.AbsOrigin is not { } raw) continue;
            Vector3 position = Position(raw);
            if (float.IsFinite(position.X) && float.IsFinite(position.Y) && float.IsFinite(position.Z) && position.LengthSquared() > 4)
                return position;
        }
        return null;
    }

    private void RemoveBombOrders(bool pickup, bool guard)
    {
        foreach (int slot in teamOrders.Where(pair => pickup && pair.Value.PickupBomb || guard && pair.Value.GuardDropped)
            .Select(pair => pair.Key).ToArray())
            teamOrders.Remove(slot);
    }

    private void ClearDroppedBombOrders() => RemoveBombOrders(true, true);

    private void StartDroppedBombOrder(int slot, CCSPlayerController player, Vector3 target, Vector3 focus,
        string message, float now, bool pickup, bool guard)
    {
        var pawn = player.PlayerPawn.Value!;
        teamOrders[slot] = new(pawn.Handle, target, focus, now + Math.Max(8f, timeLeft + 1f), message, false)
        {
            PickupBomb = pickup, GuardDropped = guard, KnownFocus = !pickup, Called = true
        };
        SayFor(player.TeamNum, slot, message);
        if (states.TryGetValue(slot, out var state))
        {
            EndOpening(slot, state);
            LeaveRoute(slot, state);
            StopOpeningRun(slot, state);
            StopTravelRun(slot, state);
            StopFollowingSteps(slot, state);
            StopActions(slot, state);
            StopWalking(slot, state);
            state.Corner = null;
        }
        if (pickup) bombRecoveries++;
        if (guard) droppedBombGuards++;
    }

    private void UpdateDroppedBombResponse(CCSPlayerController[] active, bool carried, Vector3? dropped, float now)
    {
        if (!MoveToReady()) return;
        if (planted || liveT <= 0 || dropped is not { } bomb)
        {
            bool hadRecovery = teamOrders.Values.Any(order => order.PickupBomb);
            if (carried && !planted && hadRecovery) bombPickups++;
            ClearDroppedBombOrders();
            return;
        }

        var activeSlots = active.ToDictionary(player => player.Slot);
        foreach (var pair in teamOrders.ToArray())
        {
            var order = pair.Value;
            if (!order.PickupBomb && !order.GuardDropped) continue;
            if (now >= order.Expires || !activeSlots.TryGetValue(pair.Key, out var owner))
            {
                teamOrders.Remove(pair.Key);
                continue;
            }
            var ownerPawn = owner.PlayerPawn.Value;
            if (ownerPawn == null || ownerPawn.Handle != order.Pawn)
            {
                teamOrders.Remove(pair.Key);
                continue;
            }
            Vector3 previousTarget = order.Target;
            if (order.PickupBomb)
            {
                order.Target = bomb;
                order.Focus = bomb + new Vector3(0, 0, 62);
            }
            else if (ownerPawn.AbsOrigin is { } guardOrigin)
            {
                Vector3 approach = Position(guardOrigin) - bomb;
                approach.Z = 0;
                Vector3 point = approach.LengthSquared() > 35f * 35f ? bomb + Vector3.Normalize(approach) * 65f : bomb;
                point.Z = bomb.Z;
                order.Target = point;
                order.Focus = bomb + new Vector3(0, 0, 62);
            }
            order.Expires = now + Math.Max(8f, timeLeft + 1f);
            if (Vector3.DistanceSquared(previousTarget, order.Target) > 36f * 36f) order.NextRequest = 0;
        }
        if (!studio.Allows("RecoverBomb")) RemoveBombOrders(true, false);
        if (!studio.Allows("GuardBomb")) RemoveBombOrders(false, true);

        string spot = Dust2.Callout(bomb) ?? "掉包位置";
        if (studio.Allows("RecoverBomb") && !teamOrders.Values.Any(order => order.PickupBomb))
        {
            var retriever = Dust2.PickBombRetriever(active.Where(player => player.TeamNum == 2 && EligibleBot(player) &&
                CanReceiveOrder(player.Slot) && player.PlayerPawn.Value is { IsDefusing: false } pawn).Select(player =>
            {
                var pawn = player.PlayerPawn.Value!;
                var bot = pawn.Bot;
                bool fighting = bot is { IsEnemyVisible: true } or { IsAttacking: true } ||
                    bot != null && Recent(bot.LastSawEnemyTimestamp, now, 1.5f);
                return new BombResponder(player.Slot, Position(pawn.AbsOrigin!), true, fighting);
            }), bomb);
            if (retriever is { } slot && activeSlots.TryGetValue(slot, out var player))
                StartDroppedBombOrder(slot, player, bomb, bomb + new Vector3(0, 0, 62),
                    $"包掉在{spot}了，我回去捡包，你们帮我架一下。", now, true, false);
        }

        if (studio.Allows("GuardBomb"))
        {
            int existingGuards = teamOrders.Values.Count(order => order.GuardDropped && order.Expires > now);
            var existingSlots = teamOrders.Where(pair => pair.Value.GuardDropped && pair.Value.Expires > now)
                .Select(pair => pair.Key).ToHashSet();
            var guards = Dust2.PickBombGuards(active.Where(player => player.TeamNum == 3 && EligibleBot(player) &&
                !existingSlots.Contains(player.Slot) && CanReceiveOrder(player.Slot) &&
                player.PlayerPawn.Value is { IsDefusing: false } pawn).Select(player =>
            {
                var pawn = player.PlayerPawn.Value!;
                var bot = pawn.Bot;
                bool fighting = bot is { IsEnemyVisible: true } or { IsAttacking: true } ||
                    bot != null && Recent(bot.LastSawEnemyTimestamp, now, 1.5f);
                return new BombResponder(player.Slot, Position(pawn.AbsOrigin!), true, fighting);
            }), bomb, existingGuards);
            foreach (int slot in guards)
            {
                if (!activeSlots.TryGetValue(slot, out var player) || player.PlayerPawn.Value?.AbsOrigin is not { } at) continue;
                Vector3 position = Position(at);
                Vector3 away = position - bomb;
                away.Z = 0;
                Vector3 guardPoint = away.LengthSquared() > 35f * 35f
                    ? bomb + Vector3.Normalize(away) * 65f : bomb;
                guardPoint.Z = bomb.Z;
                bool first = existingGuards == 0;
                StartDroppedBombOrder(slot, player, guardPoint, bomb + new Vector3(0, 0, 62),
                    first ? $"包掉在{spot}了，我去守包，别让匪捡回去。" : "我也过去守包，堵住他们捡包的路线。",
                    now, false, true);
                existingGuards++;
            }
        }
    }

    private bool MoveToReady() => dust2 && moveTo != null;
    private void CoordinateAttackers(CCSPlayerController[] active, float now, Vector3? bomb)
    {
        var ts = active.Where(p => p.TeamNum == 2 && p.PlayerPawn.Value?.AbsOrigin != null).ToArray();
        if (bomb is { } c4)
        {
            bool siteA = c4.X > 0;
            int assigned = teamOrders.Values.Count(o => o.PostPlant);
            foreach (var p in ts.Where(EligibleBot).OrderBy(p => Vector3.DistanceSquared(Position(p.PlayerPawn.Value!.AbsOrigin!),c4)))
            {
                var pawn = p.PlayerPawn.Value!;
                if (!CanReceiveOrder(p.Slot) || teamOrders.GetValueOrDefault(p.Slot) is { PostPlant: true } old && old.Pawn == pawn.Handle) continue;
                var guard = Dust2.Guard(siteA,assigned++);
                teamOrders[p.Slot] = new(pawn.Handle,guard.Position,guard.Focus,now + Math.Max(3,timeLeft + 1),
                    $"我去{(siteA ? "A" : "B")}点守包，帮看{guard.Lane}。",true) { PostPlant = true, Rotation = true };
                if (states.TryGetValue(p.Slot,out var s)) EndOpening(p.Slot,s);
                postPlantOrders++;
            }
            return;
        }
        if (planted) return;
        foreach (var p in ts.Where(EligibleBot))
        {
            var pawn = p.PlayerPawn.Value!;
            var pos = Position(pawn.AbsOrigin!);
            if (!CanReceiveOrder(p.Slot) || teamOrders.GetValueOrDefault(p.Slot) is { PickupBomb: true } ||
                teamOrders.GetValueOrDefault(p.Slot) is { Entry: true } current && current.Pawn == pawn.Handle && current.Expires > now ||
                Dust2.Bombsite(pos).HasValue) continue;
            var leader = ts.Where(q => q.Slot != p.Slot).Select(q => {
                var teammate = q.PlayerPawn.Value!;
                var at = Position(teammate.AbsOrigin!);
                bool? site = Dust2.Bombsite(at);
                if (site == null && breach is { } b && b.Slot == q.Slot && b.Pawn == teammate.EntityHandle.Raw && b.Until > now) site = b.A;
                return (Site: site, Distance: Vector3.DistanceSquared(pos,at), Human: !q.IsBot);
            }).Where(q => q.Site.HasValue && q.Distance < 680*680)
              .OrderByDescending(q => q.Human).ThenBy(q => q.Distance).FirstOrDefault();
            if (leader.Site is not bool a) continue;
            var guard = Dust2.Guard(a,0);
            teamOrders[p.Slot] = new(pawn.Handle,guard.Position,guard.Focus,now + 7,
                $"我跟你进 {(a ? "A" : "B")}，帮看{guard.Lane}。",true) { Entry = true };
            if (states.TryGetValue(p.Slot,out var s)) EndOpening(p.Slot,s);
            entryOrders++;
        }
    }

    private void OrderDefenders(CCSPlayerController[] active, bool a, Vector3? bomb, float now, bool loss)
    {
        var goal = bomb ?? Dust2.Guard(a,0).Position;
        string site = a ? "A" : "B";
        int assigned = teamOrders.Values.Count(o => o.Rotation && !o.PostPlant && (o.Target.X > 0) == a &&
            o.Retake == bomb.HasValue && o.Expires > now);
        var defenders = active.Where(p => p.TeamNum == 3 && EligibleBot(p));
        // When A is under pressure, prefer the idle B anchor over the player already fighting at A.
        foreach (var p in defenders.OrderByDescending(p => !bomb.HasValue &&
                Dust2.NearSite(Position(p.PlayerPawn.Value!.AbsOrigin!), !a))
            .ThenBy(p => Vector3.DistanceSquared(Position(p.PlayerPawn.Value!.AbsOrigin!),goal)))
        {
            var pawn = p.PlayerPawn.Value!;
            var pos = Position(pawn.AbsOrigin!);
            if (pawn.IsDefusing || !CanReceiveOrder(p.Slot)) continue;
            var old = teamOrders.GetValueOrDefault(p.Slot);
            if (old is { GuardDropped: true } && old.Pawn == pawn.Handle && old.Expires > now) continue;
            if (bomb.HasValue ? Dust2.AtRetakeEntry(pos,goal) : Dust2.Bombsite(pos) == a)
            {
                if (old != null && !old.Retake) teamOrders.Remove(p.Slot);
                if (states.TryGetValue(p.Slot,out var arrived) && !arrived.OpeningEnded) EndOpening(p.Slot,arrived);
                continue;
            }
            if (old != null && old.Pawn == pawn.Handle && old.Expires > now && old.Rotation &&
                old.Retake == bomb.HasValue && (old.Target.X > 0) == a) continue;
            if (!bomb.HasValue && (pawn.Bot is { IsEnemyVisible: true } or { IsAttacking: true } ||
                old is { Assist: true } && old.Expires > now ||
                reports.Nearby(3, pos, now, 530, 1.5f).HasValue)) continue;
            if (!bomb.HasValue && Dust2.NearSite(pos, a)) continue;

            var via = Dust2.RetakeLane(a,pos,goal,assigned,bomb.HasValue ? timeLeft : 30);
            string message = bomb.HasValue ? $"包在 {site}，我来回防。" :
                loss ? $"{site} 点队友掉了，我来补。" : $"我去补 {site}。";
            if (via.HasValue) message = $"我从{via.Value.Name}回 {site}。";
            var order = new TeamOrder(pawn.Handle,goal,Dust2.Guard(a,0).Focus,now + (bomb.HasValue ? Math.Max(4,timeLeft + 1) : 16),
                message,true) { Rotation = true, Retake = bomb.HasValue };
            if (via is { } lane)
            {
                order.Via.Enqueue(lane.At);
                order.LegDeadline = now + Math.Clamp(Vector3.Distance(pos,lane.At)/210 + 2, 2, 12);
                splitOrders++;
            }
            teamOrders[p.Slot] = order;
            if (states.TryGetValue(p.Slot,out var s))
            {
                EndOpening(p.Slot,s);
                LeaveRoute(p.Slot,s);
                StopActions(p.Slot,s);
                StopWalking(p.Slot,s);
                s.Corner = null;
            }
            assigned++;
            if (bomb.HasValue) retakesOrdered++;
            else
            {
                if (loss) lossRotations++; else rotationsOrdered++;
                nextRotation = now + 5;
                break;
            }
        }
    }
}
