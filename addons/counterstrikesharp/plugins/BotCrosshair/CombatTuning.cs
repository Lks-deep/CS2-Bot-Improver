using BotControllerApi;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Utils;
using CounterStrikeSharp.API.Modules.Commands;
using CounterStrikeSharp.API;

namespace BotCrosshair;

public sealed partial class BotCrosshair
{
    private int nativeTuned, nativeRejected;
    private bool aimModePending, utilityModePending;
    private int activeUtilityMode;
    private bool CustomCombat => studio.Value("CombatSource") == 1;

    private static readonly string[] AimModes = ["mixed", "head", "body"];
    private static readonly string[] UtilityModes = ["off", "less", "normal", "more", "max"];

    private float Seconds(string key) => studio.Value(key) * 0.001f;
    private float Ratio(string key) => studio.Value(key) * 0.01f;

    private void ApplyUpstreamModes()
    {
        if (aimModePending)
        {
            aimModePending = false;
            Server.ExecuteCommand($"bot_aim {AimModes[studio.Value("AimMode")]}");
        }
        if (utilityModePending)
        {
            utilityModePending = false;
            activeUtilityMode = SavedUtilityMode;
            Server.ExecuteCommand($"bot_nades {UtilityModes[activeUtilityMode]}");
            ConfigureInventoryUtility();
        }
    }

    private int SavedUtilityMode => studio.Allows("LongUtility") ? studio.Value("UtilityMode") : 0;

    private HookResult OnUtilityCommand(CCSPlayerController? caller, CommandInfo info)
    {
        if (!mapReady || info.ArgCount < 2 || !studio.Allows("LongUtility")) return HookResult.Continue;
        int mode = Array.IndexOf(UtilityModes, info.GetArg(1).ToLowerInvariant());
        if (mode < 0 || mode == activeUtilityMode) return HookResult.Continue;
        activeUtilityMode = mode;
        ConfigureInventoryUtility();
        return HookResult.Continue;
    }

    private void TuneProfile(int slot)
    {
        if (!CustomCombat) return;
        var patch = new BotProfilePatch
        {
            Fields = BotProfileFields.Skill | BotProfileFields.ReactionTime | BotProfileFields.AttackDelay |
                     BotProfileFields.LookAccelNormal | BotProfileFields.LookStiffNormal | BotProfileFields.LookDampNormal |
                     BotProfileFields.LookAccelAtk | BotProfileFields.LookStiffAtk | BotProfileFields.LookDampAtk |
                     BotProfileFields.Aggression | BotProfileFields.Teamwork | BotProfileFields.AimFocusInitial |
                     BotProfileFields.AimFocusDecay | BotProfileFields.AimFocusOffsetScale | BotProfileFields.AimFocusInterval |
                     BotProfileFields.VoicePitch,
            Skill = Ratio("Skill"),
            Aggression = Ratio("Aggression"),
            Teamwork = Ratio("Teamwork"),
            ReactionTime = Seconds("ReactionTime"),
            AttackDelay = Seconds("AttackDelay"),
            LookAccelNormal = studio.Value("LookAccelNormal"),
            LookStiffNormal = studio.Value("LookStiffNormal"),
            LookDampNormal = studio.Value("LookDampNormal"),
            LookAccelAtk = studio.Value("LookAccelAtk"),
            LookStiffAtk = studio.Value("LookStiffAtk"),
            LookDampAtk = studio.Value("LookDampAtk"),
            AimFocusInitial = Ratio("AimFocusInitial"),
            AimFocusDecay = Ratio("AimFocusDecay"),
            AimFocusOffsetScale = Ratio("AimFocusOffsetScale"),
            AimFocusInterval = Seconds("AimFocusInterval"),
            VoicePitch = studio.Value("VoicePitch")
        };
        if (!StudioOpening) patch.Fields &= ~(BotProfileFields.Aggression | BotProfileFields.Teamwork);
        if (controller!.SetBotProfile(slot, in patch)) nativeTuned++;
        else nativeRejected++;
    }

    private Aim SmoothAim(State state, Aim goal, float dt, bool preAim)
    {
        if (preAim)
        {
            if (state.PreAimGoal is { } previous && previous.OffsetTo(goal).Length() < 0.45f)
                goal=previous;
            state.PreAimGoal=goal;
        }
        else state.PreAimGoal=null;
        float speed = studio.Value(preAim ? "PreAimSpeed" : "AimSpeed");
        float acceleration = studio.Value("AimAcceleration") * (preAim ? 0.46f : 1f);
        return state.View.Advance(goal, dt, preAim, ref state.Velocity, speed, acceleration);
    }

    private int sprayShots, tapShots, scoutShots;

    private bool ReadyToFire(State state, float error, float tolerance, float now)
    {
        if (state.Spray && state.SprayShots > 0 && now - state.LastShot < 0.28f) return true;
        if (now < state.ReactUntil || error > tolerance)
        {
            state.FireReadyAt = 0;
            return false;
        }
        if (state.FireReadyAt == 0) state.FireReadyAt = now + Seconds("AttackDelay");
        return now >= state.FireReadyAt && now >= state.NextShot;
    }

    private void ControlFire(int slot, State state, CCSWeaponBase weapon, bool ready, float now)
    {
        if (weapon.VData?.GearSlot is not (gear_slot_t.GEAR_SLOT_RIFLE or gear_slot_t.GEAR_SLOT_PISTOL) ||
            weapon.InReload || weapon.Clip1 <= 0 || !ready)
        {
            StopFiring(slot, state);
            SetFireBlock(slot, state, true);
            return;
        }
        SetFireBlock(slot, state, false);
        if (now < state.RenewFirePress ||
            state.FirePress <= 0 && weapon.NextPrimaryAttackTick > Server.TickCount) return;
        long press = controller!.InjectUsercmd(slot, (ulong)PlayerButtons.Attack, state.AutomaticFirearm ? 550 : 96);
        if (press <= 0) return;
        if (state.FirePress > 0) controller.CancelUsercmdInjection(slot, state.FirePress);
        state.FirePress = press;
        state.RenewFirePress = now + (state.AutomaticFirearm ? 0.35f : 0.16f);
    }

    private void OnCombatShot(int slot, State state, float now, bool scout)
    {
        if (scout) scoutShots++;
        state.LastShot = now;
        if (state.Spray)
        {
            state.SprayShots++;
            sprayShots++;
            return;
        }
        tapShots++;
        StopFiring(slot, state);
        SetFireBlock(slot, state, true);
        state.NextShot = now + (state.AutomaticFirearm
            ? Seconds("BurstLength") + Seconds("BurstRest") * (1.45f - 0.9f * Ratio("Firepower"))
            : 0.055f + 0.15f * (1f - Ratio("Firepower")));
    }

    private void StopFiring(int slot, State state)
    {
        if (state.FirePress > 0) controller!.CancelUsercmdInjection(slot, state.FirePress);
        state.FirePress = 0;
        state.RenewFirePress = 0;
        state.SprayShots = 0;
    }

    private static Aim Compensate(Aim target, QAngle punch, float recoil)
    {
        // The engine computes a different pitch and yaw for each shot and weapon.
        float scale = Math.Clamp(recoil / 3f, 0f, 1f) * 0.88f;
        return new(Math.Clamp(target.Pitch - punch.X * scale, -89, 89), Aim.Wrap(target.Yaw - punch.Y * scale));
    }
}
