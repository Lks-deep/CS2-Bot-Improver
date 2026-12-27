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

    private sealed class OpeningAssignment(OpeningRoute route, nint pawn, byte team)
    {
        public readonly OpeningRoute Route = route;
        public readonly nint Pawn = pawn;
        public readonly byte Team = team;
        public bool Started;
        public bool PastWaypoint;
        public bool Finished;
        public float NextRequest;
        public float CheckProgressAt;
        public Vector3 LastPosition;
    }

    private readonly Dictionary<int, OpeningAssignment> openings = new();
    private readonly Dictionary<byte, string> openingPlans = new();
    private MemoryFunctionVoid<nint, nint, int>? moveTo;
    private Vector? moveToArgument;
    private bool openingPending;
    private float openingStarted;
    private float announceAt;
    private bool preferLong;
    private int openingRoutes, openingChats;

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
        if (moveTo == null) return;

        var teams = Utilities.GetPlayers().Where(p =>
            p is { IsValid: true, IsBot: true, PawnIsAlive: true, TeamNum: 2 or 3 } &&
            !p.HasBeenControlledByPlayerThisRound &&
            p.PlayerPawn.Value is { IsValid: true, AbsOrigin: not null })
            .GroupBy(p => p.TeamNum);
        foreach (var team in teams)
        {
            var players = team.ToDictionary(p => p.Slot);
            var assigned = DustOpenings.Assign(team.Key, preferLong, players.Values.Select(p =>
                new OpeningSpawn(p.Slot, Position(p.PlayerPawn.Value!.AbsOrigin!))));
            foreach (var entry in assigned)
                openings.Add(entry.Key, new(entry.Value, players[entry.Key].PlayerPawn.Value!.Handle, team.Key));
            if (assigned.Count > 0)
                openingPlans.Add(team.Key, assigned.Count < 4 ? "首段分路" : DustOpenings.Name(team.Key, preferLong));
        }
        preferLong = !preferLong;
        if (openings.Count > 0) announceAt = openingStarted + 0.55f;
    }

    private bool UpdateOpening(int slot, State state, CCSBot bot, Vector3 position, float now, bool danger, bool grounded)
    {
        if (openingStarted == 0 || state.OpeningEnded) return false;
        if (openings.TryGetValue(slot, out var assigned) && assigned.Pawn != state.Pawn)
            assigned = null;
        if (danger || now - openingStarted >= DustOpenings.Duration || assigned?.Finished == true)
        {
            EndOpening(slot, state, assigned);
            return false;
        }

        bool initialRun = now - openingStarted < DustOpenings.InitialRun;
        if (assigned != null && moveTo != null && moveToArgument is { } goal)
        {
            var route = assigned.Route;
            if (route.Via is { } via && OpeningRoute.Reached(position, via))
                assigned.PastWaypoint = true;
            if (OpeningRoute.Reached(position, route.Target) ||
                (assigned.Started && now >= assigned.CheckProgressAt &&
                 Vector3.DistanceSquared(assigned.LastPosition, position) < 80f * 80f))
            {
                EndOpening(slot, state, assigned);
                return false;
            }
            if (now >= assigned.CheckProgressAt)
            {
                assigned.CheckProgressAt = now + 1.8f;
                assigned.LastPosition = position;
            }
            Vector3 target = assigned.PastWaypoint ? route.Target : route.Via ?? route.Target;
            if (!bot.IsOpeningDoor && now >= assigned.NextRequest)
            {
                // Native behavior can replace its destination while the opener is active.
                assigned.NextRequest = now + 0.1f;
                try
                {
                    goal.X = target.X;
                    goal.Y = target.Y;
                    goal.Z = target.Z;
                    moveTo.Invoke(bot.Handle, goal.Handle, FastestRoute);
                    if (!assigned.Started) openingRoutes++;
                    assigned.Started = true;
                }
                catch (Exception ex)
                {
                    moveTo = null;
                    Logger.LogWarning(ex, "[Bot Studio] Native route request failed. Using engine openings.");
                }
            }
        }
        if (!initialRun && (assigned == null || moveTo == null))
        {
            EndOpening(slot, state, assigned);
            return false;
        }
        StopWalking(slot, state);
        if (state.OpeningRun == 0)
        {
            long token = controller!.StartUsercmdSuppression(slot, (ulong)PlayerButtons.Speed);
            state.OpeningRun = token > 0 ? token : -1;
        }
        bot.IsRunning = true;
        if (grounded) bot.IsCrouching = false;
        return true;
    }

    private void EndOpening(int slot, State state, OpeningAssignment? assignment = null)
    {
        if (assignment == null && openings.TryGetValue(slot, out var route) && route.Pawn == state.Pawn)
            assignment = route;
        if (assignment != null) assignment.Finished = true;
        state.OpeningEnded = true;
        StopOpeningRun(slot, state);
    }

    private void StopOpeningRun(int slot, State state)
    {
        if (state.OpeningRun > 0) controller!.CancelUsercmdSuppression(slot, state.OpeningRun);
        state.OpeningRun = 0;
    }

    private void AnnounceOpening()
    {
        if (announceAt == 0 || Server.CurrentTime < announceAt) return;
        announceAt = 0;
        if (moveTo == null) return;
        var players = Utilities.GetPlayers().Where(p => p.IsValid).ToArray();
        foreach (var team in openingPlans)
        {
            var roles = players.Where(p =>
                p.IsBot && openings.TryGetValue(p.Slot, out var route) && route.Team == team.Key &&
                route is { Started: true, Finished: false } && p.PlayerPawn.Value?.Handle == route.Pawn)
                .Select(p =>
                {
                    string name = string.Concat(p.PlayerName.Where(ch => !char.IsControl(ch)).Take(16));
                    return $"{name} {openings[p.Slot].Route.Name}";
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
