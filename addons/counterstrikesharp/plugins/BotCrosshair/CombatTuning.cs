using BotControllerApi;
using CounterStrikeSharp.API;

namespace BotCrosshair;

public sealed partial class BotCrosshair
{
    private int nativeTuned, nativeRejected;
    private bool upstreamModesPending;

    private static readonly string[] AimModes = ["mixed", "head", "body"];
    private static readonly string[] UtilityModes = ["off", "less", "normal", "more", "max"];

    private float Seconds(string key) => studio.Value(key) * 0.001f;
    private float Ratio(string key) => studio.Value(key) * 0.01f;

    private void ApplyUpstreamModes()
    {
        if (!upstreamModesPending) return;
        upstreamModesPending = false;
        Server.ExecuteCommand($"bot_aim {AimModes[studio.Value("AimMode")]}");
        Server.ExecuteCommand($"bot_nades {UtilityModes[studio.Value("UtilityMode")]}");
    }

    private void TuneProfile(int slot)
    {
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
        if (controller!.SetBotProfile(slot, in patch)) nativeTuned++;
        else nativeRejected++;
    }

    private Aim SmoothAim(State state, Aim goal, float dt, bool preAim)
    {
        float speed = studio.Value(preAim ? "PreAimSpeed" : "AimSpeed");
        float acceleration = studio.Value("AimAcceleration") * (preAim ? 0.46f : 1f);
        return state.View.Advance(goal, dt, preAim, ref state.Velocity, speed, acceleration);
    }

    private bool ReadyToFire(State state, float error, float tolerance, bool automatic, float now)
    {
        if (now < state.ReactUntil || error > tolerance)
        {
            state.FireReadyAt = 0;
            if (error > tolerance * 1.8f) state.BurstEnds = 0;
            return false;
        }
        if (state.FireReadyAt == 0) state.FireReadyAt = now + Seconds("AttackDelay");
        if (now < state.FireReadyAt || now < state.NextBurst || now < state.NextShot) return false;
        if (!automatic) return true;
        float strength = Ratio("Firepower");
        if (state.BurstEnds == 0) state.BurstEnds = now + Seconds("BurstLength") * (0.55f + 0.9f * strength);
        if (now < state.BurstEnds) return true;
        state.BurstEnds = 0;
        state.NextBurst = now + Seconds("BurstRest") * (1.45f - 0.9f * strength);
        return now >= state.NextBurst;
    }
}
