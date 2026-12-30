using System.Numerics;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;

namespace BotCrosshair;

public sealed partial class BotCrosshair
{
    private int huntsIssued, huntOrders;

    private void AssignAdvantageHunt(CCSPlayerController[] active, float now, Vector3? bomb)
    {
        bool eligible = studio.Allows("Hunt") && dust2 && moveTo != null && !planted && !bomb.HasValue && openingStarted > 0 &&
            now - openingStarted >= 12f && timeLeft > 10;
        byte? team = eligible ? Dust2.AdvantageHuntTeam(liveT, liveCt, timeLeft, planted, now - openingStarted) : null;
        if (team == null)
        {
            if (teamOrders.Values.Any(order => order.Hunt))
                foreach (int slot in teamOrders.Where(pair => pair.Value.Hunt).Select(pair => pair.Key).ToArray())
                    teamOrders.Remove(slot);
            return;
        }

        int own = team.Value == 2 ? liveT : liveCt;
        int enemy = team.Value == 2 ? liveCt : liveT;
        int wanted = Dust2.HuntCount(own, enemy);
        if (wanted <= 0) return;

        foreach (var pair in teamOrders.Where(pair => pair.Value.Hunt).ToArray())
        {
            var holder = Utilities.GetPlayerFromSlot(pair.Key);
            if (pair.Value.Expires <= now || holder is not { IsValid: true, PawnIsAlive: true } ||
                holder.TeamNum != team.Value || holder.PlayerPawn.Value?.Handle != pair.Value.Pawn)
                teamOrders.Remove(pair.Key);
        }
        var existing = teamOrders.Where(pair => pair.Value.Hunt).Select(pair => pair.Value).ToArray();
        int missing = Math.Max(0, wanted - existing.Length);
        if (missing == 0) return;

        var known = reports.RecentPositions((byte)(5 - team.Value), now, 12f);
        var reserved = existing.Select(order => order.Target).ToList();
        var candidates = active.Where(player => player.TeamNum == team && EligibleBot(player) &&
                !teamOrders.ContainsKey(player.Slot) && CanReceiveOrder(player.Slot))
            .Select(player => (Player: player, Pawn: player.PlayerPawn.Value!))
            .Where(entry => !entry.Pawn.IsDefusing && (team.Value != 2 || !CarriesBomb(entry.Pawn)))
            .Select(entry => (entry.Player, entry.Pawn, Position: Position(entry.Pawn.AbsOrigin!)))
            .OrderBy(entry => known.Length == 0 ? 0f : known.Min(point => Vector3.DistanceSquared(entry.Position, point)))
            .ThenBy(entry => entry.Player.Slot)
            .Take(missing)
            .ToArray();

        bool announced = false;
        foreach (var candidate in candidates)
        {
            var area = Dust2.PickHuntArea(candidate.Position, known, reserved);
            string message = "";
            if (!announced && studio.Allows("Intent") && now - lastTeamSpeech.GetValueOrDefault(team.Value) > 2.2f)
            {
                string people = Dust2.CountPeople(enemy);
                message = known.Length > 0 && known.Any(point => Vector3.DistanceSquared(area.Position, point) < 1f)
                    ? $"对面只剩{people}，我在{area.Name}看到人了，我去抓他。"
                    : $"对面只剩{people}，我去{area.Name}找人。";
                announced = true;
            }
            teamOrders[candidate.Player.Slot] = new TeamOrder(candidate.Pawn.Handle, area.Position, area.Focus,
                now + 12f, message, false) { Hunt = true, KnownFocus = true };
            reserved.Add(area.Position);
            huntsIssued++;
        }
    }
}
