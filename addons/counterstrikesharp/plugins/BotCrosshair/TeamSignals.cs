using System.Numerics;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Utils;

namespace BotCrosshair;

public sealed partial class BotCrosshair
{
    private readonly Dictionary<int, (byte Team, Vector3 Position, float Time)> footsteps = new();
    private readonly Dictionary<(byte Team, string Site), (float Last, float Said, int Count, bool Attack)> utility = new();
    private readonly Dictionary<byte, float> nextFootstepCall = new();
    private float nextDefenseCheck;
    private readonly Dictionary<string, float> defenseCalls = new();
    private float nextRotation;
    private int rotationsOrdered, retakesOrdered, retakeArrivals;
    private int stepSync, utilityCalls;

    private void RegisterTeamSignals()
    {
        RegisterEventHandler<EventPlayerHurt>((ev, _) =>
        {
            if (ev.DmgHealth > 0 && ev.Health > 0 && ev.Userid is { IsValid: true, TeamNum: 2 or 3 } victim)
                ConsiderTrade(victim, ev.Attacker, hurt: true);
            return HookResult.Continue;
        });
        RegisterEventHandler<EventPlayerFootstep>((ev, _) =>
        {
            if (!enabled || !mapReady || frozen ||
                ev.Userid is not { IsValid: true, PawnIsAlive: true, TeamNum: 2 or 3 } player ||
                player.PlayerPawn.Value is not { AbsOrigin: { } origin } pawn) return HookResult.Continue;
            Vector3 speed = Position(pawn.AbsVelocity);
            Vector3 point = Position(origin);
            float now = Server.CurrentTime;
            if (!player.IsBot && studio.Value("FriendlySteps") == 1 && speed.X * speed.X + speed.Y * speed.Y >= 150f * 150f)
                footsteps[player.Slot] = (player.TeamNum, point, now);
            if (!dust2) return HookResult.Continue;
            byte hearingTeam = player.TeamNum == 2 ? (byte)3 : (byte)2;
            foreach (var listener in BotStudio.GameRoster.Players())
            {
                if (listener.TeamNum != hearingTeam || !EligibleBot(listener)) continue;
                var ear = listener.PlayerPawn.Value!;
                Vector3 here = Position(ear.AbsOrigin!);
                if (MathF.Abs(here.Z - point.Z) > 90 || Vector3.DistanceSquared(here, point) > 570f * 570f) continue;
                var from = new CounterStrikeSharp.API.Modules.Utils.Vector(here.X, here.Y, here.Z + ear.ViewOffset.Z);
                var to = new CounterStrikeSharp.API.Modules.Utils.Vector(point.X, point.Y, point.Z + 32);
                if (Trace.TraceEndShape(from, to, ear, World).Fraction < 0.97f) continue;
                reports.Warn(hearingTeam, point, now, false);
                if (now >= nextFootstepCall.GetValueOrDefault(hearingTeam) && Dust2.Callout(point) is { } lane &&
                    reports.CountNear(hearingTeam, point, now, 430, 1.5f) == 0)
                {
                    SayFor(hearingTeam, listener.Slot, $"{lane}方向有脚步。");
                    nextFootstepCall[hearingTeam] = now + 6f;
                }
                break;
            }
            return HookResult.Continue;
        });
        RegisterEventHandler<EventHegrenadeDetonate>((ev, _) =>
        {
            NoticeUtility(ev.Userid, new Vector3(ev.X, ev.Y, ev.Z), "雷");
            return HookResult.Continue;
        });
    }

    private bool FollowTeammateSteps(int slot, State state, byte team, Vector3 pos, float now, bool canRun, bool rotation = false)
    {
        bool heard = canRun && (rotation || studio.Value("FriendlySteps") == 1 && footsteps.Values.Any(step =>
            step.Team == team && now - step.Time < 0.95f && MathF.Abs(step.Position.Z - pos.Z) < 105f &&
            Vector3.DistanceSquared(step.Position, pos) <= 445f * 445f));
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
        var witness = BotStudio.GameRoster.Players().Where(p => p.TeamNum == team && EligibleBot(p))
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

    }

    // Stand near a recorded Dust II release so NadeSystem can evaluate its own
    // lineup, inventory and cooldown rules. The witness keeps watching the entry.
    private void SupportWithUtility(int witness, Vector3 contact, float now)
    {
        if (planted || moveTo == null || studio.Value("UtilityMode") == 0 || now < nextDefenseCheck) return;
        nextDefenseCheck = now + 0.4f;
        string? lane = Dust2.Callout(contact);
        (Vector3 stand, int weapon) = lane switch
        {
            "B 洞" => (new(-1281, 2249, 6), 45),
            "A 大" or "A 大大坑" => (new(976, 2320, 13), 45),
            "A 小" => (new(597, 2367, 70), 48),
            _ => (Vector3.Zero, 0)
        };
        if (weapon == 0 || defenseCalls.GetValueOrDefault(lane!) > now) return;
        var helper = BotStudio.GameRoster.Players().Where(p => p.TeamNum == 3 && p.Slot != witness && EligibleBot(p) &&
            !teamOrders.ContainsKey(p.Slot) && CanReceiveOrder(p.Slot) && HasWeapon(p.PlayerPawn.Value!, weapon) &&
            p.PlayerPawn.Value!.Bot is { IsEnemyVisible: false, IsAttacking: false })
            .Select(p => (Player: p, Distance: Vector3.Distance(Position(p.PlayerPawn.Value!.AbsOrigin!), stand)))
            .Where(p => p.Distance < 500).OrderBy(p => p.Distance).FirstOrDefault().Player;
        if (helper == null) return;
        teamOrders[helper.Slot] = new(helper.PlayerPawn.Value!.Handle, stand, contact + new Vector3(0, 0, 62),
            now + 4.5f, $"我去{lane}道具位支援。", true);
        defenseCalls[lane!] = now + 9f;
    }

    private void AssignRotations(CCSPlayerController[] active, float now, Vector3? bomb)
    {
        if (!dust2 || moveTo == null || (!bomb.HasValue && now < nextRotation)) return;
        bool a;
        if (bomb is { } c4) a = c4.X > 0;
        else
        {
            int atA = reports.SiteSightings(true, now, out bool inA);
            int atB = reports.SiteSightings(false, now, out bool inB);
            if (Dust2.PressuredSite(atA, inA, atB, inB) is not bool siteA) return;
            a = siteA;
        }
        var ct = active.Where(p => p.TeamNum == 3 && p.PlayerPawn.Value?.AbsOrigin != null).ToArray();
        var goal = bomb ?? (a ? new Vector3(1070, 2179, 8) : new Vector3(-1712, 2303, 3));
        int other = ct.Count(p => Dust2.NearSite(Position(p.PlayerPawn.Value!.AbsOrigin!), !a));
        foreach (var p in ct.Where(EligibleBot).OrderBy(p => Vector3.DistanceSquared(Position(p.PlayerPawn.Value!.AbsOrigin!), goal)))
        {
            var pawn = p.PlayerPawn.Value!;
            Vector3 pos = Position(pawn.AbsOrigin!);
            if (pawn.IsDefusing || !CanReceiveOrder(p.Slot)) continue;
            if (bomb.HasValue ? Dust2.AtRetakeEntry(pos, goal) : Dust2.NearSite(pos, a)) continue;
            if (teamOrders.TryGetValue(p.Slot, out var existing) && (existing.Retake || !bomb.HasValue)) continue;
            if (!bomb.HasValue && (pawn.Bot is { IsEnemyVisible: true } || (Dust2.NearSite(pos, !a) && other < 2 && ct.Length > 2))) continue;
            string site = a ? "A" : "B";
            teamOrders[p.Slot] = new(pawn.Handle, goal, a ? new(1341, 1956, 64) : new(-2003, 1788, 95),
                now + (bomb.HasValue ? 50f : 15f), bomb.HasValue ? $"包在 {site}，我来回防。" : $"我去补 {site}。", true)
                { Rotation = true, Retake = bomb.HasValue };
            if (bomb.HasValue) { retakesOrdered++; continue; }
            rotationsOrdered++;
            nextRotation = now + 6f;
            break;
        }
    }

}
