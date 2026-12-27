using System.Numerics;
using BotControllerApi;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Utils;

namespace BotCrosshair;

public sealed partial class BotCrosshair
{
    private readonly Dictionary<int, (byte Team, Vector3 Position, float Time)> footsteps = new();
    private readonly Dictionary<(byte Team, string Site), (float Last, float Said, int Count, bool Attack)> utility = new();
    private readonly Dictionary<byte, float> nextFootstepCall = new();
    private readonly Dictionary<int, (uint Pawn, Vector3 Direction, float Until, bool Shot)> heard = new();
    private readonly Dictionary<int, float> nextShotSound = new();
    private readonly Dictionary<int, (uint Pawn, Vector3 Pos)> gaitSamples = new();
    private readonly Dictionary<uint, float> lastStep = new();
    private float nextGaitSample;
    private int heardSteps, heardShots, lossRotations;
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
            Vector3 point = Position(origin);
            RecordStep(player, pawn, point, Server.CurrentTime);
            return HookResult.Continue;
        });
        RegisterEventHandler<EventHegrenadeDetonate>((ev, _) =>
        {
            NoticeUtility(ev.Userid, new Vector3(ev.X, ev.Y, ev.Z), "雷");
            return HookResult.Continue;
        });
    }

    private void RecordStep(CCSPlayerController player, CCSPlayerPawn pawn, Vector3 point, float now)
    {
        uint handle = pawn.EntityHandle.Raw;
        if (lastStep.TryGetValue(handle, out float last) && now - last < 0.22f) return;
        lastStep[handle] = now;
        if (!player.IsBot && studio.Value("FriendlySteps") == 1)
            footsteps[player.Slot] = (player.TeamNum, point, now);
        HearSound(player, point, now, false, false);
    }

    // Some server modes omit player_footstep. Require actual ground travel between
    // samples and exclude walking, crouching, ladders, teleports and airborne motion.
    private void SampleRunningSteps(float now)
    {
        if (now < nextGaitSample) return;
        nextGaitSample = now + 0.27f;
        foreach (var player in BotStudio.GameRoster.Players())
        {
            if (player.TeamNum is not (2 or 3) || player.PlayerPawn.Value is not { IsValid: true, Health: > 0, AbsOrigin: { } at } pawn)
                continue;
            var pos = Position(at);
            gaitSamples.TryGetValue(player.Slot, out var prior);
            gaitSamples[player.Slot] = (pawn.EntityHandle.Raw, pos);
            if (prior.Pawn != pawn.EntityHandle.Raw || pawn.GroundEntity?.IsValid != true ||
                pawn.MoveType == MoveType_t.MOVETYPE_LADDER || (player.Buttons & (PlayerButtons.Speed | PlayerButtons.Duck)) != 0 ||
                pawn.MovementServices is not { } service || new CCSPlayer_MovementServices(service.Handle).DuckAmount > 0.1f) continue;
            float dx = pos.X - prior.Pos.X, dy = pos.Y - prior.Pos.Y;
            float travel = dx * dx + dy * dy;
            var v = pawn.AbsVelocity;
            if (travel is > 37f * 37f and < 88f * 88f && Math.Abs(pos.Z - prior.Pos.Z) < 25 && v.X * v.X + v.Y * v.Y > 150f * 150f)
                RecordStep(player, pawn, pos, now);
        }
    }

    private void HearSound(CCSPlayerController source, Vector3 point, float now, bool shot, bool silenced)
    {
        foreach (var listener in BotStudio.GameRoster.Players())
        {
            if (listener.TeamNum == source.TeamNum || !EligibleBot(listener)) continue;
            var ear = listener.PlayerPawn.Value!;
            Vector3 pos = Position(ear.AbsOrigin!);
            float distance = Vector3.Distance(pos, point);
            if (distance < 1f || distance > Dust2.SoundRange(shot, silenced, false)) continue;
            var from = new CounterStrikeSharp.API.Modules.Utils.Vector(pos.X, pos.Y, pos.Z + ear.ViewOffset.Z);
            var to = new CounterStrikeSharp.API.Modules.Utils.Vector(point.X, point.Y, point.Z + 40);
            bool blocked = Trace.TraceEndShape(from, to, ear, World).Fraction < 0.96f;
            if (distance > Dust2.SoundRange(shot, silenced, blocked) || (!shot && MathF.Abs(pos.Z - point.Z) > 130)) continue;
            if (heard.TryGetValue(listener.Slot, out var prior) && prior.Pawn == ear.EntityHandle.Raw &&
                prior.Until > now && prior.Shot && !shot) continue;
            heard[listener.Slot] = (ear.EntityHandle.Raw, Dust2.SoundDirection(pos, point), now + (shot ? 1.45f : 1.15f), shot);
            if (shot) heardShots++; else heardSteps++;
            byte team = listener.TeamNum;
            if (dust2 && now >= nextFootstepCall.GetValueOrDefault(team) && Dust2.Callout(point) is { } lane &&
                reports.CountNear(team, point, now, 430, 1.5f) == 0)
            {
                SayFor(team, listener.Slot, $"{lane}方向有{(shot ? "枪声" : "脚步")}。");
                nextFootstepCall[team] = now + 5f;
            }
        }
    }

    private void RespondToSiteLoss(CCSPlayerController victim, CCSPlayerController? attacker)
    {
        if (!enabled || !mapReady || !dust2 || frozen || moveTo == null || planted || victim.TeamNum != 3 ||
            attacker is not { IsValid: true, TeamNum: 2 } || victim.PlayerPawn.Value?.AbsOrigin is not { } at) return;
        var active = BotStudio.GameRoster.Players().Where(p => p.PawnIsAlive && p.Slot != victim.Slot).ToArray();
        bool? site = Dust2.LastEnemySiteLoss(Position(at), active.Count(p => p.TeamNum == 2));
        if (!site.HasValue) return;
        Vector3 target = site.Value ? new(1070,2179,8) : new(-1712,2303,3);
        Vector3 focus = site.Value ? new(1341,1956,64) : new(-2003,1788,95);
        foreach (var helper in active.Where(p => p.TeamNum == 3 && EligibleBot(p)))
        {
            var pawn = helper.PlayerPawn.Value!;
            if (controller == null || controller.IsReplaying(helper.Slot) || controller.IsLocked(helper.Slot, LockKind.All) ||
                (controller.IsLocked(helper.Slot, LockKind.Aim) && states.GetValueOrDefault(helper.Slot)?.ViewToken is null or <= 0) ||
                pawn.IsDefusing || pawn.Bot is not { IsEnemyVisible: false, IsAttacking: false } ||
                Dust2.AtRetakeEntry(Position(pawn.AbsOrigin!), target)) continue;
            var order = new TeamOrder(pawn.Handle, target, focus, Server.CurrentTime + 28f,
                site.Value ? "A 点队友掉了，我去补 A。" : "B 点队友掉了，我去补 B。", true) { Rotation = true };
            var from = Position(pawn.AbsOrigin!);
            if (!site.Value && Dust2.Callout(from) == "A 大" && from.Y < 1970)
                order.Via.Enqueue(new(1267, 2042, 5));
            if (!site.Value && from.X > 0)
                order.Via.Enqueue(DustOpenings.CtRamp);
            teamOrders[helper.Slot] = order;
            if (states.TryGetValue(helper.Slot, out var s)) EndOpening(helper.Slot, s);
            lossRotations++;
        }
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
