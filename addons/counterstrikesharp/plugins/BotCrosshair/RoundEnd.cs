using System.Numerics;
using BotControllerApi;
using BotStudio;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Utils;

namespace BotCrosshair;

internal static class RoundEndRules
{
    internal static bool TauntSelected(int chance, int roll) =>
        chance > 0 && roll >= 0 && roll < Math.Min(100, chance);
}

public sealed partial class BotCrosshair
{
    private enum TauntAction { ShootCorpse, CrouchOnCorpse }

    private sealed class TauntPlan(uint pawn, int slot, int victim, Vector3 corpse, float at, TauntAction action)
    {
        internal readonly uint Pawn = pawn;
        internal readonly int Slot = slot;
        internal readonly int Victim = victim;
        internal readonly Vector3 Corpse = corpse;
        internal readonly float At = at;
        internal readonly TauntAction Action = action;
    }

    private sealed class TauntRun
    {
        internal readonly int Slot;
        internal int Victim;
        internal readonly uint Pawn;
        internal Vector3 Corpse;
        internal readonly TauntAction Action;
        internal readonly float Expires, Started;
        internal Aim View;
        internal Vector2 Velocity;
        internal long ViewToken, ActionToken, EquipToken, MoveBlock, MoveToken, GunLock;
        internal float NextMove, NextAction, NextEquip;
        internal int Actions, GunDefinition;
        internal LockTarget GunSlot;

        internal TauntRun(int slot, uint pawn, Vector3 corpse, TauntAction action, Aim view, float started,
            int gunDefinition, LockTarget gunSlot)
        {
            Slot = slot; Pawn = pawn; Corpse = corpse; Action = action; View = view; Started = started;
            Expires = started + 5.5f; GunDefinition = gunDefinition; GunSlot = gunSlot;
        }
    }

    private TauntPlan? pendingTaunt;
    private readonly Dictionary<int, TauntRun> taunts = new();
    private int tauntPlans, tauntRunsStarted, tauntShotsTaken, tauntCrouchesDone, tauntCancelled;

    private void NoteLastKillTaunt(CCSPlayerController victim, CCSPlayerController? attacker, float now)
    {
        if (!mapReady || !enabled || Utilities.GetGameRules()?.WarmupPeriod != false || !studio.Allows("Taunt") ||
            attacker is not { IsValid: true, IsBot: true, PawnIsAlive: true, TeamNum: 2 or 3 } ||
            attacker.TeamNum == victim.TeamNum || victim.PlayerPawn.Value is not { AbsOrigin: { } at } dead)
            return;
        if (BotStudio.GameRoster.Players().Any(player => player is { IsValid: true, PawnIsAlive: true } &&
                player.TeamNum is 2 or 3 && player.TeamNum == victim.TeamNum && player.Slot != victim.Slot))
            return;
        int chance = studio.Value("TauntChance");
        if (!RoundEndRules.TauntSelected(chance, Random.Shared.Next(100))) return;
        var action = Random.Shared.Next(2) == 0 ? TauntAction.ShootCorpse : TauntAction.CrouchOnCorpse;
        pendingTaunt = new TauntPlan(attacker.PlayerPawn.Value!.EntityHandle.Raw, attacker.Slot, victim.Slot,
            Position(at), now + 0.65f, action);
        tauntPlans++;
    }

    private bool IsTaunting(int slot) =>
        taunts.ContainsKey(slot) || pendingTaunt?.Slot == slot;

    private void ResetTaunts(bool clearPlan)
    {
        if (clearPlan) pendingTaunt = null;
        StopAllTaunts();
    }

    private void StopAllTaunts()
    {
        foreach (var run in taunts.Values.ToArray()) StopTaunt(run, true);
        taunts.Clear();
    }

    private void StopTaunt(TauntRun run, bool cancelled)
    {
        if (controller != null)
        {
            if (run.ViewToken > 0) controller.StopViewControl(run.Slot, run.ViewToken);
            if (run.ActionToken > 0) controller.CancelUsercmdInjection(run.Slot, run.ActionToken);
            if (run.EquipToken > 0) controller.CancelUsercmdInjection(run.Slot, run.EquipToken);
            if (run.MoveBlock > 0) controller.CancelUsercmdSuppression(run.Slot, run.MoveBlock);
            if (run.MoveToken > 0) controller.CancelUsercmdMovement(run.Slot, run.MoveToken);
            if (run.GunLock > 0) controller.ReleaseLock(run.Slot, run.GunLock);
        }
        run.ViewToken = run.ActionToken = run.EquipToken = run.MoveBlock = run.MoveToken = run.GunLock = 0;
        if (taunts.Remove(run.Slot) && cancelled) tauntCancelled++;
    }

    private void UpdateTaunts(float now)
    {
        if (!roundOver || winningTeam == 0 || controller == null)
        {
            if (pendingTaunt != null || taunts.Count > 0) ResetTaunts(true);
            return;
        }
        if (pendingTaunt is { } plan && now >= plan.At)
        {
            pendingTaunt = null;
            StartTaunt(plan, now);
        }
        foreach (var run in taunts.Values.ToArray()) TickTaunt(run, now);
    }

    private void StartTaunt(TauntPlan plan, float now)
    {
        var player = Utilities.GetPlayerFromSlot(plan.Slot);
        if (controller == null || player is not { IsValid: true, IsBot: true, PawnIsAlive: true } ||
            player.TeamNum != winningTeam || player.PlayerPawn.Value is not { IsValid: true } pawn ||
            pawn.EntityHandle.Raw != plan.Pawn || pawn.Bot is null || pawn.AbsOrigin is null)
            return;
        var gun = FindTauntGun(pawn);
        if (gun.Definition <= 0) return;
        Aim view = ReadView(pawn);
        var planVictim = Utilities.GetPlayerFromSlot(plan.Victim);
        Vector3 corpse = planVictim?.PlayerPawn.Value is { IsValid: true, AbsOrigin: { } moved } &&
            Vector3.DistanceSquared(Position(moved), plan.Corpse) < 150f * 150f ? Position(moved) : plan.Corpse;
        var run = new TauntRun(plan.Slot, plan.Pawn, corpse, plan.Action, view, now, gun.Definition, gun.Slot)
            { Victim = plan.Victim, NextEquip = now };
        run.GunLock = controller.AcquireLock(plan.Slot, gun.Slot);
        EquipTauntGun(run, now);
        run.ViewToken = controller.StartViewControl(plan.Slot, view.Pitch, view.Yaw);
        taunts.Add(plan.Slot, run);
        tauntRunsStarted++;
        SayFor(player.TeamNum, plan.Slot, plan.Action == TauntAction.ShootCorpse
            ? "最后这个是我的，别急着走。"
            : "赢了，来给最后这个做几个蹲起。");
    }

    private void TickTaunt(TauntRun run, float now)
    {
        if (controller == null || now >= run.Expires)
        {
            StopTaunt(run, true);
            return;
        }
        var player = Utilities.GetPlayerFromSlot(run.Slot);
        if (player is not { IsValid: true, IsBot: true, PawnIsAlive: true } ||
            player.PlayerPawn.Value is not { IsValid: true, AbsOrigin: { } origin } pawn || pawn.Bot is not { } bot ||
            pawn.EntityHandle.Raw != run.Pawn || pawn.AbsOrigin is null)
        {
            StopTaunt(run, true);
            return;
        }
        if (FreezeSlot(pawn.WeaponServices?.ActiveWeapon.Value) != run.GunSlot)
        {
            EquipTauntGun(run, now);
            if (now - run.Started < 1.5f) return;
            StopTaunt(run, true);
            return;
        }

        Vector3 pos = Position(pawn.AbsOrigin!);
        float distance = Vector3.Distance(pos, run.Corpse);
        if (distance > 94f)
        {
            if (now >= run.NextMove)
            {
                run.NextMove = now + 0.32f;
                if (!OrderMove(bot, run.Corpse))
                {
                    StopTaunt(run, true);
                    return;
                }
            }
            bot.IsRunning = distance > 420f;
            bot.IsCrouching = false;
        }
        else
        {
            if (run.MoveToken <= 0)
                run.MoveToken = controller.StartUsercmdMovement(run.Slot, 0, 0);
            if (run.MoveBlock <= 0)
                run.MoveBlock = controller.StartUsercmdSuppression(run.Slot,
                    (ulong)(PlayerButtons.Forward | PlayerButtons.Back | PlayerButtons.Left | PlayerButtons.Right |
                        PlayerButtons.Moveleft | PlayerButtons.Moveright | PlayerButtons.Run | PlayerButtons.Walk));
            if (now >= run.NextMove)
            {
                run.NextMove = now + 0.32f;
                OrderMove(bot, pos);
            }
            bot.IsRunning = false;
        }

        Vector3 eye = pos + new Vector3(0, 0, pawn.ViewOffset.Z);
        Vector3 body = run.Corpse + new Vector3(0, 0, 22f);
        Aim wanted = Aim.Toward(body - eye);
        run.View = run.View.Advance(wanted, Server.TickInterval, false, ref run.Velocity, 180f, 780f);
        if (run.ViewToken <= 0 || !controller.UpdateViewControl(run.Slot, run.ViewToken, run.View.Pitch, run.View.Yaw))
            run.ViewToken = controller.StartViewControl(run.Slot, run.View.Pitch, run.View.Yaw);

        if (distance > 104f) return;
        if (run.Action == TauntAction.ShootCorpse)
        {
            bot.IsCrouching = false;
            if (run.Actions < 5 && now >= run.NextAction)
            {
                run.ActionToken = controller.InjectUsercmd(run.Slot, (ulong)PlayerButtons.Attack, 120);
                run.Actions++;
                tauntShotsTaken++;
                run.NextAction = now + 0.36f;
            }
            else if (run.Actions >= 5 && now >= run.NextAction)
                StopTaunt(run, false);
        }
        else
        {
            bot.IsCrouching = false;
            if (run.Actions < 3 && now >= run.NextAction)
            {
                run.ActionToken = controller.InjectUsercmd(run.Slot, (ulong)PlayerButtons.Duck, 330);
                run.Actions++;
                tauntCrouchesDone++;
                run.NextAction = now + 0.92f;
            }
            else if (run.Actions >= 3 && now >= run.NextAction)
                StopTaunt(run, false);
        }
    }
    private static (int Definition, LockTarget Slot) FindTauntGun(CCSPlayerPawn pawn)
    {
        int pistol = 0;
        var weapons = pawn.WeaponServices?.MyWeapons;
        if (weapons == null) return (0, LockTarget.None);
        foreach (var handle in weapons)
        {
            if (handle.Value is not { IsValid: true } item) continue;
            var gun = new CCSWeaponBase(item.Handle);
            var slot = gun.VData?.GearSlot;
            if (slot is not (gear_slot_t.GEAR_SLOT_RIFLE or gear_slot_t.GEAR_SLOT_PISTOL) || gun.Clip1 <= 0) continue;
            int definition = gun.AttributeManager.Item.ItemDefinitionIndex;
            if (slot == gear_slot_t.GEAR_SLOT_RIFLE) return (definition, LockTarget.Slot1);
            if (pistol == 0) pistol = definition;
        }
        return (pistol, pistol > 0 ? LockTarget.Slot2 : LockTarget.None);
    }

    private void EquipTauntGun(TauntRun run, float now)
    {
        if (controller == null || now < run.NextEquip) return;
        run.NextEquip = now + 0.22f;
        controller.SwitchBotWeapon(run.Slot, run.GunDefinition);
        ulong button = (ulong)(run.GunSlot == LockTarget.Slot1 ? PlayerButtons.Weapon1 : PlayerButtons.Weapon2);
        run.EquipToken = controller.InjectUsercmd(run.Slot, button, 90);
    }

}
