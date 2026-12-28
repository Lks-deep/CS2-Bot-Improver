using System.Numerics;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;

namespace BotCrosshair;

public sealed partial class BotCrosshair
{
    private (int Slot, uint Pawn, bool A, float Until)? breach;
    private int postPlantOrders, entryOrders, splitOrders;

    private void NoticeSiteEntry(CCSPlayerController victim, CCSPlayerController? attacker)
    {
        if (!enabled || !mapReady || !dust2 || frozen || planted || victim.TeamNum != 3 ||
            attacker is not { IsValid: true, TeamNum: 2, PlayerPawn.Value: { AbsOrigin: { } from } killer } ||
            victim.PlayerPawn.Value?.AbsOrigin is not { } down || Dust2.Bombsite(Position(down)) is not bool a ||
            Vector3.DistanceSquared(Position(from),Position(down)) > 850*850) return;
        breach = (attacker.Slot,killer.EntityHandle.Raw,a,Server.CurrentTime + 7);
    }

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
            if (!CanReceiveOrder(p.Slot) || teamOrders.GetValueOrDefault(p.Slot) is { Entry: true } current &&
                current.Pawn == pawn.Handle && current.Expires > now || Dust2.Bombsite(pos).HasValue) continue;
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
