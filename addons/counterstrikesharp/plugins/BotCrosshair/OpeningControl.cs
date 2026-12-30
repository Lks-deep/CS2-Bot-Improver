using System.Numerics;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Memory.DynamicFunctions;
using CounterStrikeSharp.API.Modules.Utils;
using Microsoft.Extensions.Logging;
using Vector = CounterStrikeSharp.API.Modules.Utils.Vector;

namespace BotCrosshair;

public sealed partial class BotCrosshair
{
    // Windows CCSBot::MoveTo (position reference, route type), from BotNav v1.2.0.
    private const string MoveToSignature = "F2 0F 10 02 F2 0F 11 81 E8 02 00 00 8B 42 08 48 8D 91 E0 02 00 00 89 81 F0 02 00 00 44 89 81 F4 02 00 00 E9";
    private const int FastestRoute = 1;

    private sealed class OpeningAssignment(OpeningRoute route, nint pawn, byte team, Vector3 spawn)
    {
        public readonly OpeningRoute Route = route;
        public RecordedRoutes.Entry? Sample;
        public readonly nint Pawn = pawn;
        public readonly byte Team = team;
        public readonly Vector3 Spawn = spawn;
        public bool Started;
        public bool Learned;
        public float PeakRunSpeed;
        public int Leg = route.Entry.HasValue ? -1 : 0;
        public float PauseUntil;
        public float HoldUntil;
        public bool Finished;
        public float NextRequest;
        public float CheckProgressAt;
        public Vector3 LastPosition;
        public Vector3? RequestedTarget;
        public int StalledAttempts;
        public bool UtilityAttempted;
    }

    private readonly Dictionary<int, OpeningAssignment> openings = new();
    private readonly Dictionary<byte, string> openingPlans = new();
    private MemoryFunctionVoid<nint, nint, int>? moveTo;
    private Vector? moveToArgument;
    private bool openingPending;
    private float openingStarted;
    private float announceAt;
    private readonly Dictionary<byte, DustPlan> roundPlans = new();
    private readonly Dictionary<byte, DustPlan> priorPlans = new();
    private readonly Dictionary<byte, DustPlan> recentPlans = new();
    private int openingRoutes, openingChats, nativeRetries, spawnExits;
    private bool StudioOpening => dust2 && studio.Value("OpeningSource") == 1 && studio.Allows("Plans");
    private bool RecordedMovement => studio.ApplyHabits &&
        (studio.Value("OpeningSource") == 2 || studio.Value("OpeningSource") == 0 && !studio.LearningRouteMigrated);
    private bool ManagedOpening => StudioOpening || RecordedMovement && studio.Allows("Spawn");
    private bool NativeRollout(float now) => !ManagedOpening && openingStarted > 0 &&
        now-openingStarted < 10f && !planted;

    private void ChoosePlans()
    {
        if (!ManagedOpening || roundPlans.Count != 0 || Utilities.GetGameRules()?.WarmupPeriod == true) return;
        var players = BotStudio.GameRoster.Players().Where(p => p is { IsValid: true, PawnIsAlive: true, TeamNum: 2 or 3 }).ToArray();
        foreach (var team in players.GroupBy(p => p.TeamNum))
        {
            byte side = team.Key;
            int bots = team.Count(EligibleBot);
            if (bots == 0) continue;
            var accounts = team.Where(p => p.InGameMoneyServices != null).ToArray();
            bool low = accounts.Length > 0 &&
                accounts.Count(p => p.InGameMoneyServices!.Account <= 2250 &&
                    p.PlayerPawn.Value is { } pawn && Primary(pawn) == null) * 2 >= accounts.Length + 1;
            DustPlan? previous = priorPlans.TryGetValue(side, out var prior) ? prior : null;
            DustPlan? recent = recentPlans.TryGetValue(side, out var older) ? older : null;
            roundPlans[side] = DustOpenings.Pick(side, team.Count(), low, studio.Value("Aggression"),
                studio.Value("EcoBRush"), previous, recent, Random.Shared);
        }
    }

    private DustPlan PlanFor(byte team) => roundPlans.GetValueOrDefault(team, DustPlan.Default);

    private void ResetOpenings()
    {
        openings.Clear();
        openingPlans.Clear();
        openingPending = false;
        openingStarted = announceAt = 0;
    }

    private void FindMoveTo()
    {
        moveTo = null;
        moveToArgument = null;
        if (!dust2 || !OperatingSystem.IsWindows()) return;
        try
        {
            var function = new MemoryFunctionVoid<nint, nint, int>(MoveToSignature);
            if (function.Handle == 0) throw new InvalidOperationException("MoveTo signature was not resolved.");
            moveToArgument = new Vector();
            moveTo = function;
        }
        catch (Exception ex)
        {
            Logger.LogWarning(ex, "[Bot Studio] Dust II route control is unavailable on this game build");
        }
    }

    private void CaptureOpening()
    {
        openingPending = false;
        if (Utilities.GetGameRules()?.WarmupPeriod == true) return;
        openingStarted = Server.CurrentTime;
        // Keep the same assignments that the bots faced during the countdown.
        // Only recalculate if a player joined, left, or received another spawn.
        var players = BotStudio.GameRoster.Players().Where(EligibleBot).ToArray();
        if (openings.Count != players.Length || players.Any(p =>
            !openings.TryGetValue(p.Slot, out var job) || job.Pawn != p.PlayerPawn.Value!.Handle ||
            Vector3.DistanceSquared(job.Spawn, Position(p.PlayerPawn.Value!.AbsOrigin!)) > 64 * 64))
            PrepareOpeningAssignments();
        if (ManagedOpening)
        {
            foreach (var team in openingPlans.Keys)
            {
                if (priorPlans.TryGetValue(team, out var last)) recentPlans[team] = last;
                priorPlans[team] = PlanFor(team);
            }
            if (openings.Count > 0) announceAt = openingStarted + 0.55f;
        }
        if (RecordedMovement && studio.Allows("Spawn") && Utilities.GetPlayerFromSlot(0) is { IsBot:false } host &&
            host.TeamNum is 2 or 3 && !openings.Values.Any(a => a.Team == host.TeamNum && a.Sample.HasValue))
            host.PrintToChat($"[Studio] 本回合没有同出生位的可用开局录制（本图 {routes.OpeningCount} 段），按新版站位分路开局。");
    }

    private void PrepareOpeningAssignments()
    {
        openings.Clear();
        openingPlans.Clear();
        if (Utilities.GetGameRules()?.WarmupPeriod == true) return;
        var bots = BotStudio.GameRoster.Players().Where(EligibleBot).ToArray();
        bool learning = RecordedMovement && studio.Allows("Spawn");
        if (learning)
        {
            foreach (var player in bots)
            {
                var pawn = player.PlayerPawn.Value!;
                Vector3 spawn = Position(pawn.AbsOrigin!);
                if (routes.AtSpawn(player.TeamNum, spawn, Random.Shared) is not {} sample) continue;
                var route = new OpeningRoute("模仿玩家路线", sample.Run.Frames[^1].Pos);
                openings.Add(player.Slot, new(route,pawn.Handle,player.TeamNum,spawn) { Sample = sample });
            }
        }
        if (!ManagedOpening || moveTo == null)
        {
            if (learning)
                foreach (var group in openings.Values.GroupBy(job => job.Team))
                    openingPlans[group.Key] = "优先复刻出生位录制，未录到的位置沿用原版";
            return;
        }
        ChoosePlans();

        var teams = bots.GroupBy(p => p.TeamNum);
        foreach (var team in teams)
        {
            DustPlan plan = PlanFor(team.Key);
            var players = team.ToDictionary(p => p.Slot);
            var human = BotStudio.GameRoster.Players().FirstOrDefault(p =>
                p is { IsValid:true, PawnIsAlive:true, IsBot:false } && p.TeamNum == team.Key);
            Vector3? humanSpawn = human?.PlayerPawn.Value?.AbsOrigin is { } point ? Position(point) : null;
            int members = players.Count + (humanSpawn.HasValue ? 1 : 0);
            if (members < 4 && plan is DustPlan.DelayedLong or DustPlan.MidToB) plan = DustPlan.Default;
            if (members < 3 && plan == DustPlan.BRush) plan = DustPlan.Default;
            roundPlans[team.Key] = plan;
            var assigned = DustOpenings.Assign(team.Key, plan, players.Values.Select(p =>
                new OpeningSpawn(p.Slot, Position(p.PlayerPawn.Value!.AbsOrigin!))),
                Seconds("OpeningHold"), Seconds("DelayedAttack"), Random.Shared, humanSpawn: humanSpawn);
            if (team.Key == 2 && plan == DustPlan.Default)
            {
                var sniper = assigned.FirstOrDefault(r => r.Value.Name == "控中路" && DustOpenings.AwpSpawn(Position(players[r.Key].PlayerPawn.Value!.AbsOrigin!)) &&
                    HasWeapon(players[r.Key].PlayerPawn.Value!, 9));
                if (sniper.Value.Name != null) assigned[sniper.Key] = DustOpenings.SuicideAwp;
            }
            foreach (var entry in assigned)
            {
                if (openings.ContainsKey(entry.Key)) continue; // Keep an exact player recording when this spawn has one.
                var pawn = players[entry.Key].PlayerPawn.Value!;
                OpeningRoute role = entry.Value;
                if (DustOpenings.IsLongFlash(role) && !HasWeapon(pawn, 43))
                    role = new OpeningRoute("A 大后点补枪", new(1115,1110,3), Call: "我手里没闪，就跟在后面补枪。", Timeout: 20f);
                openings.Add(entry.Key, new OpeningAssignment(role, pawn.Handle, team.Key, Position(pawn.AbsOrigin!)));
            }
            if (assigned.Count > 0)
                openingPlans[team.Key] = learning ? "已有录制优先复刻，其他位置按新版站位分路" : DustOpenings.Name(team.Key, plan);
        }
    }
    private Aim? OpeningLook(int slot, CCSPlayerPawn pawn, CCSBot bot)
    {
        if (pawn.AbsOrigin is not {} origin) return null;
        Vector3 position = Position(origin);
        if (openings.TryGetValue(slot,out var opening) && opening.Pawn == pawn.Handle)
        {
            if (opening.Sample is { } sample)
                return sample.Run.Frames[sample.Index].View;
            Vector3[] legs = [opening.Route.Entry ?? opening.Route.Via ?? opening.Route.Target,
                opening.Route.Via ?? opening.Route.Target, opening.Route.Second ?? opening.Route.Target, opening.Route.Target];
            foreach (var leg in legs)
                if (!OpeningRoute.Reached(position,leg)) return Aim.Toward(new(leg.X-position.X,leg.Y-position.Y,0));
            return null;
        }
        // On other maps use a genuine native destination, if one exists.
        Vector3 goal = Position(bot.GoalPosition);
        Vector3 delta = goal-position;
        delta.Z=0;
        return goal.LengthSquared()>1 && delta.LengthSquared()>120*120 && delta.LengthSquared()<3500*3500
            ? Aim.Toward(delta) : null;
    }

    private void CheckNativeDeparture(State state, CCSPlayerPawn pawn, CCSBot bot, Vector3 position, float now)
    {
        if (!dust2 || state.DepartureDone || moveTo == null) return;
        float elapsed = now - openingStarted;
        if (state.DepartureOrigin is not {} origin)
        {
            if (elapsed > 0.8f) { state.DepartureDone = true; return; }
            state.DepartureOrigin = position;
            return;
        }
        if (Vector3.DistanceSquared(position,origin) >= 95*95)
        {
            state.DepartureDone = true;
            return;
        }
        if (elapsed < 2.2f || now < state.NextDeparture || bot.IsOpeningDoor || bot.IsEnemyVisible ||
            bot.IsAttacking || bot.IsAimingAtEnemy || Recent(bot.AttackedTimestamp,now,2f) ||
            pawn.GroundEntity?.IsValid != true ||
            pawn.AbsVelocity.X * pawn.AbsVelocity.X + pawn.AbsVelocity.Y * pawn.AbsVelocity.Y > 30*30) return;

        Vector3 goal = Position(bot.GoalPosition);
        bool hasGoal = float.IsFinite(goal.LengthSquared()) && goal.LengthSquared() > 1 &&
            Vector3.DistanceSquared(goal,origin) is > 130*130 and < 4200*4200;
        // Let the engine try its own destination first. If it has no usable
        // goal or the same retry made no progress, just get the bot out of spawn.
        if (hasGoal && !state.RetriedDeparture)
        {
            if (OrderMove(bot,goal)) nativeRetries++;
            state.RetriedDeparture = true;
            state.NextDeparture = now + 2f;
            return;
        }
        if (OrderMove(bot,DustOpenings.SpawnExit(pawn.TeamNum,origin))) spawnExits++;
        state.DepartureDone = true;
    }

    private bool UpdateOpening(int slot, State state, CCSBot bot, Vector3 position, float now, bool danger, bool grounded)
    {
        state.OpeningWaiting = false;
        state.OpeningQuiet = false;
        if (!ManagedOpening || openingStarted == 0 || state.OpeningEnded) return false;
        if (openings.TryGetValue(slot, out var assigned) && assigned.Pawn != state.Pawn)
            assigned = null;
        if (now - openingStarted >= (assigned?.Route.Timeout ?? DustOpenings.Duration) && (assigned == null || now >= assigned.HoldUntil) || assigned?.Finished == true || planted)
        {
            EndOpening(slot, state, assigned);
            return false;
        }

        if (danger)
        {
            StopOpeningRun(slot, state);
            if (assigned != null) assigned.CheckProgressAt = 0;
            return false;
        }
        bool initialRun = now - openingStarted < DustOpenings.InitialRun;
        if (assigned != null && moveTo != null)
        {
            var route = assigned.Route;
            Vector3? stage = assigned.Leg switch { -1 => route.Entry, 0 => route.Via, 1 => route.Second, _ => null };
            Vector3 target = stage ?? route.Target;
            // Once through the doors, close a large gap to the entry before taking the trade angle.
            if (stage == null && assigned.Started && route.Name is ("跟 A 大" or "补 A 大") && now - openingStarted < 12f)
            {
                var leader = openings.FirstOrDefault(p => p.Value.Team == assigned.Team && p.Value.Route.Name == "抢 A 大");
                if (leader.Value is { Started: true, Finished: false } &&
                    Utilities.GetPlayerFromSlot(leader.Key) is { PawnIsAlive: true, PlayerPawn.Value: { } leadPawn } &&
                    leadPawn.Handle == leader.Value.Pawn && leadPawn.AbsOrigin is { } lead)
                {
                    Vector3 at = Position(lead);
                    if (Vector3.DistanceSquared(at, position) > 340f * 340f &&
                        Vector3.DistanceSquared(at, route.Target) < Vector3.DistanceSquared(position, route.Target))
                    {
                        if (now >= assigned.NextRequest)
                        {
                            assigned.NextRequest = now + 0.75f;
                            OrderMove(bot, at);
                            assigned.RequestedTarget = at;
                        }
                        assigned.CheckProgressAt = 0;
                        bot.IsRunning = true;
                        return true;
                    }
                }
            }
            bool reached = route.Grenade != 0
                ? Vector3.DistanceSquared(position, target) < 32f * 32f
                : OpeningRoute.Reached(position, target);
            if (reached && assigned.Leg == 0 && route.Pause > 0 && (stage.HasValue || !route.HoldFocus.HasValue))
            {
                if (assigned.PauseUntil == 0) assigned.PauseUntil = now + route.Pause;
                state.OpeningWaiting = now < assigned.PauseUntil;
                if (state.OpeningWaiting)
                {
                    assigned.CheckProgressAt = now + 1.8f;
                    assigned.LastPosition = position;
                }
            }
            if (reached && !state.OpeningWaiting && stage.HasValue)
            {
                assigned.Leg++;
                stage = assigned.Leg switch { 0 => route.Via, 1 => route.Second, _ => null };
                target = stage ?? route.Target;
                reached = OpeningRoute.Reached(position, target);
            }
            if (reached && !stage.HasValue && route.HoldFocus.HasValue)
            {
                if (assigned.HoldUntil == 0) assigned.HoldUntil = now + MathF.Max(assigned.Team == 3 ? 13f : 2.5f, route.Pause);
                state.OpeningWaiting = now < assigned.HoldUntil;
            }
            if (reached && !state.OpeningWaiting && !stage.HasValue)
            {
                EndOpening(slot, state, assigned);
                return false;
            }
            bool targetChanged = !assigned.RequestedTarget.HasValue ||
                Vector3.DistanceSquared(assigned.RequestedTarget.Value,target)>48*48;
            if (targetChanged)
            {
                assigned.StalledAttempts = 0;
                assigned.CheckProgressAt = now + 2.2f;
                assigned.LastPosition = position;
            }
            bool needsRecovery = false;
            if (now >= assigned.CheckProgressAt)
            {
                bool stalled = !state.OpeningWaiting && assigned.Started && !bot.IsOpeningDoor &&
                    Vector3.DistanceSquared(assigned.LastPosition,position)<36*36;
                assigned.StalledAttempts = stalled ? assigned.StalledAttempts+1 : 0;
                assigned.CheckProgressAt = now + 2.2f;
                assigned.LastPosition = position;
                needsRecovery = stalled;
                if (assigned.StalledAttempts >= 3)
                {
                    EndOpening(slot,state,assigned);
                    return false;
                }
            }
            // GoalPosition can be the next corner on the native path. Let the
            // engine reach that corner before issuing a new destination.
            if (!bot.IsOpeningDoor && now >= assigned.NextRequest && (targetChanged || needsRecovery))
            {
                assigned.NextRequest = now + 0.75f;
                bool moved = OrderMove(bot,target);
                if (moved) assigned.RequestedTarget = target;
                if (moved && !assigned.Started)
                {
                    openingRoutes++;
                    assigned.Started = true;
                    if (studio.Allows("PlanChat") && route.Call is { } message) SayFor(assigned.Team, slot, message);
                }
            }
            if (state.OpeningWaiting)
            {
                StopOpeningRun(slot, state);
                return false;
            }
            if (route.HoldFocus.HasValue && DustOpenings.QuietApproach(now - openingStarted, !stage.HasValue, Vector3.DistanceSquared(position, target)))
            {
                state.OpeningQuiet = true;
                StopOpeningRun(slot, state);
                return false;
            }
        }
        if (!initialRun && (assigned == null || moveTo == null))
        {
            EndOpening(slot, state, assigned);
            return false;
        }
        if (!studio.Allows("OpeningRun")) return false;
        StopWalking(slot, state);
        if (state.OpeningRun == 0)
        {
            long token = controller!.StartUsercmdSuppression(slot, (ulong)PlayerButtons.Speed);
            state.OpeningRun = Math.Max(0, token);
        }
        bot.IsRunning = true;
        if (grounded) bot.IsCrouching = false;
        return true;
    }

    private bool OrderMove(CCSBot bot, Vector3 target)
    {
        if (moveTo == null || moveToArgument is not { } goal) return false;
        try
        {
            goal.X = target.X;
            goal.Y = target.Y;
            goal.Z = target.Z;
            moveTo.Invoke(bot.Handle, goal.Handle, FastestRoute);
            return true;
        }
        catch (Exception ex)
        {
            moveTo = null;
            Logger.LogWarning(ex, "[Bot Studio] Native route request failed. Using engine openings.");
            return false;
        }
    }

    private void EndOpening(int slot, State state, OpeningAssignment? assignment = null)
    {
        if (assignment == null && openings.TryGetValue(slot, out var route) && route.Pawn == state.Pawn)
            assignment = route;
        if (assignment != null) assignment.Finished = true;
        state.OpeningEnded = true;
        state.OpeningWaiting = false;
        StopOpeningRun(slot, state);
    }

    private void StopOpeningRun(int slot, State state)
    {
        if (state.OpeningRun > 0) controller!.CancelUsercmdSuppression(slot, state.OpeningRun);
        state.OpeningRun = 0;
    }

    private void AnnounceOpening()
    {
        if (!studio.Allows("PlanChat") || announceAt == 0 || Server.CurrentTime < announceAt) return;
        announceAt = 0;
        if (moveTo == null) return;
        var players = BotStudio.GameRoster.Players().Where(p => p.IsValid).ToArray();
        foreach (var team in openingPlans)
        {
            var roles = players.Where(p =>
                p.IsBot && openings.TryGetValue(p.Slot, out var route) && route.Team == team.Key &&
                route is { Started: true, Finished: false } && p.PlayerPawn.Value?.Handle == route.Pawn)
                .Select(p =>
                {
                    string name = string.Concat(p.PlayerName.Where(ch => !char.IsControl(ch)).Take(16));
                    return $"{name} {(openings[p.Slot].Learned ? "模仿真人开局" : openings[p.Slot].Route.Name)}";
                }).ToArray();
            if (roles.Length == 0) continue;
            foreach (var player in players)
            {
                if (player.IsBot || player.TeamNum != team.Key) continue;
                string plan = roles.Length == openings.Values.Count(route => route.Team == team.Key)
                    ? team.Value : "首段分路";
                player.PrintToChat($"[人机·队伍] {plan}。{string.Join(" / ", roles)}");
                openingChats++;
            }
        }
    }
}
