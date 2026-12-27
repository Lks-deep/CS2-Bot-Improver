using System.Numerics;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;

namespace BotCrosshair;

public sealed partial class BotCrosshair
{
    private readonly Dictionary<int, (byte Team, Vector3 Position, float Time)> footsteps = new();
    private readonly Dictionary<(byte Team, string Site), (float Last, float Said, int Count, bool Attack)> utility = new();
    private bool reinforcedSite;
    private int stepSync, utilityCalls;

    private void RegisterTeamSignals()
    {
        RegisterEventHandler<EventPlayerFootstep>((ev, _) =>
        {
            if (frozen || studio.Value("FriendlySteps") == 0 ||
                ev.Userid is not { IsValid: true, IsBot: false, PawnIsAlive: true, TeamNum: 2 or 3 } player ||
                player.PlayerPawn.Value is not { AbsOrigin: { } origin } pawn) return HookResult.Continue;
            Vector3 speed = Position(pawn.AbsVelocity);
            if (speed.X * speed.X + speed.Y * speed.Y >= 150f * 150f)
                footsteps[player.Slot] = (player.TeamNum, Position(origin), Server.CurrentTime);
            return HookResult.Continue;
        });
        RegisterEventHandler<EventHegrenadeDetonate>((ev, _) =>
        {
            NoticeUtility(ev.Userid, new Vector3(ev.X, ev.Y, ev.Z), "雷");
            return HookResult.Continue;
        });
    }

    private bool FollowTeammateSteps(int slot, State state, byte team, Vector3 pos, float now, bool canRun)
    {
        bool heard = canRun && studio.Value("FriendlySteps") == 1 && footsteps.Values.Any(step =>
            step.Team == team && now - step.Time < 0.95f && MathF.Abs(step.Position.Z - pos.Z) < 105f &&
            Vector3.DistanceSquared(step.Position, pos) <= 445f * 445f);
        if (heard && state.FollowRun == 0)
        {
            StopWalking(slot, state);
            long token = controller!.StartUsercmdSuppression(slot, (ulong)PlayerButtons.Speed);
            state.FollowRun = token > 0 ? token : -1;
            if (token > 0) stepSync++;
        }
        if (!heard) StopFollowingSteps(slot, state);
        return heard;
    }

    private void StopFollowingSteps(int slot, State state)
    {
        if (state.FollowRun > 0) controller!.CancelUsercmdSuppression(slot, state.FollowRun);
        state.FollowRun = 0;
    }

    private void NoticeUtility(CCSPlayerController? thrower, Vector3 point, string kind)
    {
        if (!mapReady || !enabled || frozen || !dust2 || studio.Value("UtilityCalls") == 0 ||
            thrower is not { IsValid: true, TeamNum: 2 or 3 }) return;
        string? lane = Dust2.Callout(point);
        string? site = lane switch
        {
            "A 大" or "A 大大坑" or "A 大双门" or "A 小" or "A 包点" or "警家沙地" => "A",
            "B 洞" or "B 包点" => "B",
            _ => null
        };
        if (site == null) return;
        byte team = thrower.TeamNum == 2 ? (byte)3 : (byte)2;
        var witness = Utilities.GetPlayers().Where(p => p.TeamNum == team && EligibleBot(p))
            .Select(p => (Player: p, Position: Position(p.PlayerPawn.Value!.AbsOrigin!)))
            .Where(p => MathF.Abs(p.Position.Z - point.Z) < 410f && Vector3.DistanceSquared(p.Position, point) <= 715f * 715f)
            .OrderBy(p => Vector3.DistanceSquared(p.Position, point)).FirstOrDefault().Player;
        if (witness == null) return;

        float now = Server.CurrentTime;
        var key = (team, site);
        var prior = utility.GetValueOrDefault(key);
        bool fresh = prior.Count > 0 && now - prior.Last < 5f;
        int count = fresh ? prior.Count + 1 : 1;
        int observed = reports.CountNear(team, point, now, 1150f, 3f);
        bool attack = count >= 2 && observed > 0 || count >= 3;
        bool say = !fresh || (attack && !prior.Attack && now - prior.Said > 0.5f);
        utility[key] = (now, say ? now : prior.Said, count, (fresh && prior.Attack) || (say && attack));
        if (!say) return;
        string detail = observed > 0 ? $"，已看到{Dust2.CountPeople(observed)}" : "";
        SayFor(team, witness.Slot, attack ? $"{site} 点像在打，连续道具{detail}。" : $"{lane} 有敌方{kind}{detail}。");
        utilityCalls++;
        if (team == 3 && attack && observed >= 2 && !reinforcedSite && !planted && moveTo != null)
            ReinforceSite(site, now);
    }

    private void ReinforceSite(string site, float now)
    {
        var team = Utilities.GetPlayers().Where(player => player is { IsValid: true, TeamNum: 3, PawnIsAlive: true } &&
            player.PlayerPawn.Value?.AbsOrigin != null).ToArray();
        if (team.Length < 3) return;
        bool targetA = site == "A";
        int otherAnchors = team.Count(p => Dust2.NearSite(Position(p.PlayerPawn.Value!.AbsOrigin!), !targetA));
        Vector3 destination = targetA ? new(1070, 2179, 8) : new(-1390, 2290, 6);
        var rotation = team.Where(p => EligibleBot(p) && CanReceiveOrder(p.Slot) && !teamOrders.ContainsKey(p.Slot))
            .Select(p => (Player: p, Position: Position(p.PlayerPawn.Value!.AbsOrigin!)))
            .Where(p => !Dust2.NearSite(p.Position, targetA) &&
                (!Dust2.NearSite(p.Position, !targetA) || otherAnchors >= 2) &&
                Vector3.DistanceSquared(p.Position, destination) < 2600f * 2600f)
            .OrderBy(p => Vector3.DistanceSquared(p.Position, destination)).FirstOrDefault();
        if (rotation.Player == null) return;
        Vector3 focus = targetA ? new(1341, 1956, 62) : new(-1964, 1651, 98);
        teamOrders[rotation.Player.Slot] = new(rotation.Player.PlayerPawn.Value!.Handle, destination, focus,
            now + 9f, $"我回防 {site}，另一边留一个。", true);
        reinforcedSite = true;
    }
}
