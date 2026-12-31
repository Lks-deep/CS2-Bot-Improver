using System.Numerics;
using BotControllerApi;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Utils;
using Vector = CounterStrikeSharp.API.Modules.Utils.Vector;

namespace BotCrosshair;

public sealed partial class BotCrosshair
{
    private sealed class TeamOrder(nint pawn, Vector3 target, Vector3 focus, float expires, string message, bool hold)
    {
        public readonly nint Pawn = pawn;
        public Vector3 Target = target;
        public Vector3 Focus = focus;
        public float Expires = expires;
        public string Message = message;
        public readonly bool Hold = hold;
        public bool Rotation, Retake, CheckedEntry, Assist, KnownFocus = true;
        public bool PostPlant, Entry, PickupBomb, GuardDropped, Hunt;
        public float LegDeadline, HuntClearAt;
        public bool Called;
        public float NextRequest;
        public Queue<Vector3> Via = new();
    }

    private readonly Dictionary<int, TeamOrder> teamOrders = new();
    private readonly HashSet<byte> jumpTeams = new();
    private readonly Dictionary<int, float> nextAssist = new();
    private int hurtSupports;
    private int liveT, liveCt;
    private float nextTeamUpdate, nextContactChat;
    private bool planted, splitCalled;
    private int timeLeft;
    private int contactChats, trades, siteHolds, shortChecks, jumpChecks;

    private void ResetTeamPlay()
    {
        teamOrders.Clear();
        ResetCommunication();
        breach = null;
        nextAssist.Clear();
        footsteps.Clear();
        heard.Clear();
        nextShotSound.Clear();
        gaitSamples.Clear();
        lastStep.Clear();
        nextGaitSample = 0;
        utility.Clear();
        nextRotation = 0;
        nextDefenseCheck = 0;
        defenseCalls.Clear();
        nextFootstepCall.Clear();
        jumpTeams.Clear();
        liveT = liveCt = 0;
        timeLeft = 0;
        planted = splitCalled = false;
        bombRecoveries = droppedBombGuards = bombPickups = 0;
        nextTeamUpdate = nextContactChat = 0;
    }

    private void SayFor(byte team, int slot, string message)
    {
        var speaker = Utilities.GetPlayerFromSlot(slot);
        if (speaker is not { IsValid: true, IsBot: true } || speaker.TeamNum != team) return;
        lastTeamSpeech[team] = Server.CurrentTime;
        string name = string.Concat(speaker.PlayerName.Where(ch => !char.IsControl(ch)).Take(16));
        foreach (var teammate in BotStudio.GameRoster.Players())
            if (teammate is { IsValid: true, IsBot: false } && teammate.TeamNum == team)
                teammate.PrintToChat($"[队伍] {name}：{message}");
    }

    private bool EligibleBot(CCSPlayerController player) =>
        player is { IsValid: true, IsBot: true, PawnIsAlive: true, TeamNum: 2 or 3 } &&
        !player.HasBeenControlledByPlayerThisRound && !IsTestBot(player) &&
        player.PlayerPawn.Value is { IsValid: true, AbsOrigin: not null };

    private void UpdateTeams(float now)
    {
        if (frozen || now < nextTeamUpdate) return;
        nextTeamUpdate = now + 0.25f;
        var active = BotStudio.GameRoster.Players().Where(p => p is { IsValid: true, PawnIsAlive: true, TeamNum: 2 or 3 }).ToArray();
        liveT = active.Count(p => p.TeamNum == 2);
        liveCt = active.Length - liveT;
        if (Utilities.GetGameRules() is { } rules)
        {
            planted = rules.BombPlanted;
            timeLeft = rules.RoundTime - (int)MathF.Max(0, now - openingStarted);
        }
        Vector3? plantPosition = null;
        if (planted && Utilities.FindAllEntitiesByDesignerName<CPlantedC4>("planted_c4").FirstOrDefault() is { IsValid: true } bomb)
        {
            timeLeft = (int)(bomb.C4Blow - now);
            if (bomb.BombTicking && bomb.AbsOrigin is { } at) plantPosition = Position(at);
        }
        if (dust2)
        {
            ulong terroristObservers = 0, ctObservers = 0;
            foreach (var p in active)
                if (p.Slot is >= 0 and < 64)
                {
                    if (p.TeamNum == 2) terroristObservers |= 1UL << p.Slot;
                    else ctObservers |= 1UL << p.Slot;
                }
            foreach (var p in active)
            {
                if (p.PlayerPawn.Value is not { IsValid:true, AbsOrigin: { } where } enemy) continue;
                var mask = enemy.EntitySpottedState.SpottedByMask;
                ulong opposingObservers = p.TeamNum == 2 ? ctObservers : terroristObservers;
                if (mask.Length < 2 || ((mask[0] | ((ulong)mask[1] << 32)) & opposingObservers) == 0) continue;
                reports.ObserveRadar(p.TeamNum == 2 ? (byte)3 : (byte)2, enemy.Handle, Position(where), now);
                radarContacts++;
            }
        }
        if (studio.Allows("Attack") && dust2 && moveTo != null) CoordinateAttackers(active, now, plantPosition);
        UpdateIntentChat(active,now);
        if (studio.Allows("Rotate") && (!planted || plantPosition.HasValue)) AssignRotations(active, now, plantPosition);
        if (dust2)
        {
            bool carried = false;
            Vector3? dropped = planted ? null : DroppedBombPosition(active, out carried);
            UpdateDroppedBombResponse(active, carried, dropped, now);
        }
        AssignAdvantageHunt(active, now, plantPosition);
        if (!studio.Allows("Split") || !dust2 || splitCalled || planted || moveTo == null || liveCt != 2 ||
            openingStarted == 0 || now - openingStarted < 14f) return;

        var cts = active.Where(p => p.TeamNum == 3).ToArray();
        var bot = cts.FirstOrDefault(EligibleBot);
        if (bot == null) return;
        var teammate = cts.First(p => p.Slot != bot.Slot);
        if (teammate.PlayerPawn.Value?.AbsOrigin is not { } other || bot.PlayerPawn.Value is not { } pawn ||
            teamOrders.ContainsKey(bot.Slot) || !CanReceiveOrder(bot.Slot)) return;
        var otherPosition = Position(other);
        bool otherAtA = Dust2.NearSite(otherPosition, true);
        if (!otherAtA && !Dust2.NearSite(otherPosition, false)) return;
        Vector3 target = otherAtA ? new(-1936, 2208, 3) : new(425, 2222, 99);
        Vector3 focus = otherAtA ? new(-2003, 1788, 96) : new(350, 2010, 163);
        string site = otherAtA ? "B" : "A";
        string otherSite = otherAtA ? "A" : "B";
        teamOrders[bot.Slot] = new(pawn.Handle, target, focus, now + 12f, $"我去守 {site}，你帮我看 {otherSite}。", true);
        splitCalled = true;
    }

    private bool CanReceiveOrder(int slot) => controller != null &&
        !controller.IsReplaying(slot) && !controller.IsLocked(slot, LockKind.All) && (!controller.IsLocked(slot, LockKind.Aim) || states.GetValueOrDefault(slot)?.ViewToken > 0);

    private void ConsiderTrade(CCSPlayerController victim, CCSPlayerController? attacker, bool hurt = false)
    {
        if (!studio.Allows("Trade") || !enabled || !mapReady || !dust2 || frozen || moveTo == null || attacker is not { IsValid: true, TeamNum: 2 or 3 } ||
            attacker.TeamNum == victim.TeamNum || victim.PlayerPawn.Value?.AbsOrigin is not { } origin) return;
        byte team = victim.TeamNum;
        float now = Server.CurrentTime;
        var point = Position(origin);
        if (now < nextAssist.GetValueOrDefault(victim.Slot)) return;
        var enemy = reports.Nearby(team, point, now, 540f, 1.2f);
        if (!hurt && !enemy.HasValue) return;
        var support = BotStudio.GameRoster.Players().Where(p => p.Slot != victim.Slot && p.TeamNum == team && EligibleBot(p) &&
                !teamOrders.ContainsKey(p.Slot) && CanReceiveOrder(p.Slot) &&
                p.PlayerPawn.Value is { IsDefusing: false, Bot: { IsEnemyVisible: false, IsAttacking: false } })
            .Select(p => (Player: p, Pawn: p.PlayerPawn.Value!))
            .Where(entry => Vector3.DistanceSquared(Position(entry.Pawn.AbsOrigin!), point) < 520f * 520f)
            .OrderBy(entry => Vector3.DistanceSquared(Position(entry.Pawn.AbsOrigin!), point)).FirstOrDefault();
        if (support.Player == null) return;
        nextAssist[victim.Slot] = now + 3f;
        teamOrders[support.Player.Slot] = new(support.Pawn.Handle, point, (enemy ?? point) + new Vector3(0, 0, 62),
            now + 3f, hurt ? "我来支援你。" : "我来补枪。", false) { Assist = hurt, KnownFocus = enemy.HasValue };
    }

    private Vector3? UpdateTeamOrder(int slot, State state, CCSPlayerPawn pawn, CCSBot bot, Vector3 pos,
        Vector3 eye, bool localDanger, float now)
    {
        if (!teamOrders.TryGetValue(slot, out var order)) return null;
        if (order.PickupBomb && order.Pawn == state.Pawn && CarriesBomb(pawn))
        {
            teamOrders.Remove(slot);
            bombPickups++;
            return null;
        }
        if (order.Pawn != state.Pawn || now >= order.Expires || (planted && !order.Retake && !order.PostPlant) || (!planted && (order.Retake || order.PostPlant)) || moveTo == null ||
            (!order.PickupBomb && !order.GuardDropped && !order.Hold && !order.Hunt && order.KnownFocus && BlockedBySmoke(eye, order.Focus)))
        {
            teamOrders.Remove(slot);
            return null;
        }
        if (order.Retake && Dust2.AtRetakeEntry(pos, order.Target))
        {
            teamOrders.Remove(slot);
            retakeArrivals++;
            return null;
        }
        if (localDanger && ((!order.Assist && !order.Rotation) || bot.IsEnemyVisible ||
            bot.IsAttacking && Recent(bot.LastSawEnemyTimestamp, now, 1f))) return null;
        if (order.GuardDropped && BlockedBySmoke(eye, order.Focus)) return null;
        Vector3? focus = !order.KnownFocus || (order.Rotation && Vector3.DistanceSquared(pos, order.Target) > 600f * 600f)
            ? null : order.Focus;
        bool bombTask = order.PickupBomb || order.GuardDropped;
        bool arrived = order.PickupBomb ? Vector3.DistanceSquared(pos, order.Target) < 40f * 40f :
            order.GuardDropped ? Vector3.DistanceSquared(pos, order.Target) < 55f * 55f :
            OpeningRoute.Reached(pos, order.Target);
        if (order.Hunt && arrived && order.Called)
        {
            if (order.HuntClearAt <= 0) order.HuntClearAt = now + 0.65f;
            if (now >= order.HuntClearAt) { teamOrders.Remove(slot); return null; }
            return focus ?? order.Focus;
        }
        if (arrived && order.Called && (bombTask || !order.Hold || order.Rotation || order.PostPlant || order.Entry)) return focus;
        if (now < order.NextRequest) return focus;
        if (order.LegDeadline > 0 && (now >= order.LegDeadline || order.Retake && timeLeft < 12)) order.Via.Clear();
        while (order.Via.TryPeek(out var leg) && OpeningRoute.Reached(pos, leg)) order.Via.Dequeue();
        order.NextRequest = now + (order.Rotation ? 0.65f : 0.55f);
        if (!OrderMove(bot, order.Via.TryPeek(out var next) ? next : order.Target)) return null;
        EndOpening(slot, state);
        if (!order.Called)
        {
            order.Called = true;
            if (order.Message.Length > 0 && (!order.Rotation && !order.PostPlant || now - lastTeamSpeech.GetValueOrDefault(pawn.TeamNum) > 1.1f))
                SayFor(pawn.TeamNum, slot, order.Message);
            if (order.Assist) hurtSupports++;
            if (order.Hunt) huntOrders++;
            else if (order.Hold) siteHolds++;
            else if (!bombTask) trades++;
        }
        return focus;
    }

    private void AnnounceContacts(float now)
    {
        if (!dust2 || frozen || now < nextContactChat) return;
        nextContactChat = now + 0.2f;
        foreach (byte team in new byte[] { 2, 3 })
        {
            if (reports.NextCall(team, now) is not { } call) continue;
            if (studio.Allows("Report")) SayFor(team, call.Slot, call.Text);
            contactChats++;
        }
    }

    private void RecordContact(int slot, byte team, CCSPlayerPawn enemy, Vector3 position, float now)
    {
        bool awp = enemy.WeaponServices?.ActiveWeapon.Value is { IsValid: true } active &&
            new CCSWeaponBase(active.Handle).AttributeManager.Item.ItemDefinitionIndex == 9;
        if (dust2 && team == 3) SupportWithUtility(slot, position, now);
        reports.Observe(team, enemy.Handle, position, now, slot, dust2 ? Dust2.Callout(position) : null, awp);
    }

    private void ScanSpottedContacts(int slot, CCSPlayerPawn pawn, nint primary, Vector3 eye, float now,
        Func<Vector3, float> trace)
    {
        if (slot is < 0 or >= 64) return;
        Aim view = ReadView(pawn);
        float fov = pawn.IsScoped ? 12f : 38f;
        foreach (var player in BotStudio.GameRoster.Players())
        {
            if (player is not { IsValid: true, PawnIsAlive: true, TeamNum: 2 or 3 } || player.TeamNum == pawn.TeamNum ||
                player.PlayerPawn.Value is not { IsValid: true, AbsOrigin: { } origin } enemy || enemy.Handle == primary)
                continue;
            var mask = enemy.EntitySpottedState.SpottedByMask;
            if (mask.Length <= slot / 32 || (mask[slot / 32] & (1U << (slot % 32))) == 0) continue;
            Vector3 pos = Position(origin);
            Vector3 head = pos + new Vector3(0, 0, enemy.ViewOffset.Z);
            if (view.OffsetTo(Aim.Toward(head - eye)).Length() > fov || BlockedBySmoke(eye, head) || trace(head) < 0.999f)
                continue;
            RecordContact(slot, pawn.TeamNum, enemy, pos, now);
        }
    }

    private void TryJumpCheck(int slot, State state, CCSPlayerPawn pawn, Vector3 position, Vector3 motion,
        bool grounded, float now, bool danger)
    {
        if (!dust2 || openingStarted == 0) return;
        bool ct = pawn.TeamNum == 3;
        if (!studio.Allows("Jump")) return;
        if (state.JumpReportAt > 0 && !grounded) state.JumpAirborne = true;
        if (state.JumpReportAt > 0 && now >= state.JumpReportAt)
        {
            if (state.ActionButton > 0) controller!.CancelUsercmdInjection(slot,state.ActionButton);
            state.ActionButton = 0;
            state.JumpReportAt = 0;
            if (studio.Allows("Report") && state.JumpAirborne && !state.JumpSawEnemy && !danger)
                SayFor(pawn.TeamNum, slot, ct ? "刚跳看暗道，暂时没看到人。" : "刚跳看中路，暂时没看到人。");
            return;
        }
        if (now - openingStarted > 9f || state.JumpReportAt > 0 || state.HopBlock > 0 || danger || !grounded || pawn.IsScoped || pawn.ViewOffset.Z < 55 ||
            pawn.Bot is not { IsCrouching:false } || state.ActionButton > 0 ||
            state.Action != 0 || state.OpeningWaiting ||
            jumpTeams.Contains(pawn.TeamNum)) return;
        bool lane = ct
            ? position.X is > -545 and < -185 && position.Y is > 2075 and < 2270 &&
                position.Z is > -144 and < -65 && MathF.Abs(motion.X) > 100
            : position.X is > -525 and < -295 && position.Y is > -430 and < 180 &&
                position.Z > 5 && motion.Y > 80;
        if (!lane || (!ct && (!openings.TryGetValue(slot, out var opener) ||
            opener.Finished || opener.Route != DustOpenings.SuicideAwp))) return;
        // A jump from an unrelated path doesn't count as information gathering.
        Vector3 viewPoint = ct ? new(-435, 510, 60) : new(-465, 1180, -23);
        Aim angle = Aim.Toward(viewPoint - position);
        if (MathF.Abs(ReadView(pawn).OffsetTo(angle).Y) > 38f) return;
        // A jump-look must reveal a sightline that standing cannot see.
        Vector3 eye = position + Vector3.UnitZ * pawn.ViewOffset.Z;
        var destination = new Vector(viewPoint.X,viewPoint.Y,viewPoint.Z);
        float groundView = Trace.TraceEndShape(new Vector(eye.X,eye.Y,eye.Z),destination,pawn,World).Fraction;
        float jumpView = Trace.TraceEndShape(new Vector(eye.X,eye.Y,eye.Z+56),destination,pawn,World).Fraction;
        if (groundView >= 0.96f || jumpView < 0.96f) return;
        state.ActionButton = controller!.InjectUsercmd(slot, (ulong)PlayerButtons.Jump, 75);
        if (state.ActionButton <= 0) return;
        jumpTeams.Add(pawn.TeamNum);
        state.JumpReportAt = now + 0.72f;
        state.JumpSawEnemy = false;
        state.JumpAirborne = false;
        jumpChecks++;
    }
}
