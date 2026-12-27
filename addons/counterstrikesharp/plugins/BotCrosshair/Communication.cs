using System.Numerics;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;

namespace BotCrosshair;

public sealed partial class BotCrosshair
{
    private readonly Dictionary<byte,float> lastTeamSpeech = new(), lastIntent = new();
    private readonly Dictionary<byte,(int Slot,string Text)> lastSpeaker = new();
    private readonly Dictionary<byte,float> retryIntent = new();
    private readonly Queue<(byte Team,float At)> roundLines = new();
    private int intentChats, roundChats;

    private void ResetCommunication()
    {
        lastTeamSpeech.Clear();
        lastIntent.Clear();
        lastSpeaker.Clear();
        retryIntent.Clear();
        roundLines.Clear();
    }

    private void ScheduleRoundChat()
    {
        if (!enabled || !mapReady || winningTeam == 0 || Utilities.GetGameRules()?.WarmupPeriod == true) return;
        roundLines.Enqueue(((byte)winningTeam,freezeStart + 0.6f));
        roundLines.Enqueue(((byte)(5-winningTeam),freezeStart + 1.5f));
    }

    private void RoundChat(float now)
    {
        if (!roundLines.TryPeek(out var line) || now < line.At) return;
        roundLines.Dequeue();
        var bot = BotStudio.GameRoster.Players().Where(p => p.IsValid && p.IsBot && !p.IsHLTV && p.TeamNum == line.Team)
            .OrderBy(_ => Random.Shared.Next()).FirstOrDefault();
        if (bot == null) return;
        string[] lines = line.Team == winningTeam ? ["漂亮！","好，这分拿下了。","好配合，下一把继续。"] :
            ["没事，下把一起打。","差一点，下一把来。","别急，还有下一分。"];
        SayFor(line.Team,bot.Slot,lines[Random.Shared.Next(lines.Length)]);
        roundChats++;
    }

    private void UpdateIntentChat(CCSPlayerController[] active, float now)
    {
        if (openingStarted <= 0 || frozen || Utilities.GetGameRules()?.WarmupPeriod == true) return;
        for (byte team = 2; team <= 3; team++)
        {
            int count = team == 2 ? liveT : liveCt;
            float interval = count <= 2 ? 5.5f : count == 3 ? 8f : 12f;
            if (now < retryIntent.GetValueOrDefault(team) || now - lastIntent.GetValueOrDefault(team,openingStarted) < interval ||
                now - lastTeamSpeech.GetValueOrDefault(team) < 3f) continue;
            var last = lastSpeaker.GetValueOrDefault(team);
            foreach (var p in active.Where(p => p.TeamNum == team && EligibleBot(p) && CanReceiveOrder(p.Slot))
                .OrderBy(p => p.Slot == last.Slot).ThenBy(_ => Random.Shared.Next()))
            {
                string? line = CurrentIntent(p,now);
                if (line == null || (last.Slot == p.Slot && last.Text == line)) continue;
                SayFor(team,p.Slot,line);
                lastSpeaker[team] = (p.Slot,line);
                lastIntent[team] = now;
                intentChats++;
                break;
            }
            // Avoid retrying every tick while all bots are busy or have nothing new.
            retryIntent[team] = now + 1.25f;
        }
    }

    private string? CurrentIntent(CCSPlayerController p,float now)
    {
        var pawn = p.PlayerPawn.Value!;
        if (pawn.Bot is not { } bot || pawn.AbsOrigin is not { } at || pawn.IsDefusing ||
            !states.TryGetValue(p.Slot,out var s) || s.FlashStart > 0 || bot.IsAttacking || bot.IsEnemyVisible) return null;
        var pos = Position(at);
        if (teamOrders.TryGetValue(p.Slot,out var order) && order.Called && order.Pawn == pawn.Handle && now < order.Expires)
        {
            if (order.PostPlant && OpeningRoute.Reached(pos,order.Target)) return $"我在{(order.Target.X > 0 ? "A" : "B")}点守包。";
            if (order.Retake) return $"我在回{(order.Target.X > 0 ? "A" : "B")}点的路上。";
            if (!OpeningRoute.Reached(pos,order.Target)) return order.Message;
        }
        if (dust2 && openings.TryGetValue(p.Slot,out var opening) && opening.Pawn == pawn.Handle && opening.Started && !opening.Finished)
            return $"我这边{opening.Route.Name}。";
        var motion = Position(pawn.AbsVelocity);
        var to = Position(bot.GoalPosition) - pos;
        if (motion.Length() > 65 && to.Length() > 160 && Vector3.Dot(Vector3.Normalize(motion),Vector3.Normalize(to)) > 0.55f)
        {
            var target = dust2 ? Dust2.Callout(Position(bot.GoalPosition)) : null;
            return target != null ? $"我往{target}走。" : "我在往前走，留意我这边。";
        }
        string? place = dust2 ? Dust2.Callout(pos) : null;
        if (motion.Length() < 24 && place != null) return $"我在{place}，暂时没看到人。";
        return null;
    }
}
