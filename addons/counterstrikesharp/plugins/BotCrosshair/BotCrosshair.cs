using System.Numerics;
using BotControllerApi;
using BotStudio;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Core.Attributes;
using CounterStrikeSharp.API.Core.Capabilities;
using CounterStrikeSharp.API.Modules.Commands;
using CounterStrikeSharp.API.Modules.Utils;
using Microsoft.Extensions.Logging;
using Vector = CounterStrikeSharp.API.Modules.Utils.Vector;

namespace BotCrosshair;

[MinimumApiVersion(381)]
public sealed partial class BotCrosshair : BasePlugin
{
    public override string ModuleName => "BotCrosshair";
    public override string ModuleVersion => "2.2.0";
    public override string ModuleAuthor => "Lks-deep";
    public override string ModuleDescription => "Route-aware weapon selection and corner checks for CS2 bots";

    private sealed class State
    {
        public nint Pawn;
        public Aim View;
        public Vector2 Velocity;
        public long ViewToken;
        public long KnifeToken;
        public float NextKnife;
        public float NextDraw;
        public float DangerUntil;
        public float LastMoving;
        public long WalkToken;
        public float NextWalk;
        public long OpeningRun;
        public bool OpeningEnded;
        public bool OpeningWaiting;
        public long FireBlock;
        public nint Enemy;
        public float ReactUntil;
        public float NextScan;
        public float CornerUntil;
        public Vector3? Corner;
        public int LastTick;
        public bool Rotating;
        public float InspectAt;
        public float NextAction;
        public float ActionStart;
        public float ActionEnd;
        public float ActionYaw;
        public float ActionPitch;
        public int Action;
        public int WarmupStep;
        public long MoveToken;
        public long ActionButton;
        public long InspectButton;
        public float PeekSide;
        public Aim ActionView;
        public Vector3? LastShortCheck;
        public float JumpReportAt;
        public bool JumpSawEnemy;
        public bool JumpAirborne;
        public float NextSightCheck;
        public float FlashStart;
        public bool FlashThrown;
        public bool SniperScoped;
    }

    private readonly Dictionary<int, State> states = new();
    private readonly Reports reports = new();
    private readonly Dictionary<int, Vector3> smokes = new();
    private bool dust2;
    private IBotControllerApi? controller;
    private bool enabled = true;
    private bool mapReady;
    private bool frozen;
    private float nextApiCheck;
    private int contacts, corners, walks, failures, knives, draws, rotations;
    private static readonly TraceOptions World = new() { InteractsWith = Masks.SolidBrushOnly };

    public override void Load(bool hotReload)
    {
        AddCommand("bot_crosshair", "bot_crosshair [on|off|status]", Command);
        RegisterListener<Listeners.OnTick>(Tick);
        // CounterStrikeSharp loads plugins before the game has a map clock.
        // Never read Server.CurrentTime or entities during plugin initialization.
        RegisterListener<Listeners.OnMapStart>(BeginMap);
        RegisterListener<Listeners.OnMapEnd>(EndMap);
        if (hotReload) BeginMap(Server.MapName);
        RegisterEventHandler<EventSmokegrenadeDetonate>((ev, _) =>
        {
            smokes[ev.Entityid] = new Vector3(ev.X, ev.Y, ev.Z);
            return HookResult.Continue;
        });
        RegisterEventHandler<EventSmokegrenadeExpired>((ev, _) =>
        {
            smokes.Remove(ev.Entityid);
            return HookResult.Continue;
        });
        RegisterEventHandler<EventRoundStart>((_, _) =>
        {
            Clear();
            ResetEconomy();
            ReadSettings();
            warmupActors.Clear();
            pickedWarmupActors = false;
            freezeStart = Server.CurrentTime;
            frozen = true;
            return HookResult.Continue;
        });
        RegisterEventHandler<EventRoundFreezeEnd>((_, _) =>
        {
            Clear();
            frozen = false;
            openingPending = true;
            return HookResult.Continue;
        });
        RegisterEventHandler<EventRoundEnd>((_, _) =>
        {
            Clear();
            ResetEconomy();
            freezeStart = 0;
            frozen = true;
            return HookResult.Continue;
        });
        RegisterEventHandler<EventPlayerDeath>((ev, _) =>
        {
            if (ev.Userid is { IsValid: true } victim)
            {
                ConsiderTrade(victim, ev.Attacker);
                teamOrders.Remove(victim.Slot);
                Release(victim.Slot);
                if (victim.PlayerPawn.Value is { } pawn) reports.Forget(pawn.Handle);
            }
            return HookResult.Continue;
        });
        RegisterEventHandler<EventPlayerDisconnect>((ev, _) =>
        {
            if (ev.Userid is { IsValid: true } player)
            {
                teamOrders.Remove(player.Slot);
                Release(player.Slot);
            }
            return HookResult.Continue;
        });
        RegisterEventHandler<EventFlashbangDetonate>((ev, _) =>
        {
            if (!frozen && dust2 && openingStarted > 0 && Server.CurrentTime - openingStarted < DustOpenings.Duration &&
                ev.Userid is { IsValid: true, IsBot: true } bot && ev.X > 550 && ev.Y is > 670 and < 2080 &&
                openings.TryGetValue(bot.Slot, out var assigned) && assigned.Started &&
                DustOpenings.IsLongFlash(assigned.Route) && bot.PlayerPawn.Value?.Handle == assigned.Pawn)
                SayFor(bot.TeamNum, bot.Slot, "A 大闪爆了。");
            return HookResult.Continue;
        });
        RegisterEventHandler<EventGrenadeThrown>((ev, _) =>
        {
            if (ev.Weapon is "flashbang" or "weapon_flashbang" && ev.Userid is { IsValid: true, IsBot: true } bot &&
                states.TryGetValue(bot.Slot, out var state) && state.FlashStart > 0 &&
                bot.PlayerPawn.Value?.Handle == state.Pawn)
            {
                state.FlashThrown = true;
                openingFlashes++;
            }
            return HookResult.Continue;
        });
    }

    private void BeginMap(string name)
    {
        dust2 = string.Equals(name, "de_dust2", StringComparison.OrdinalIgnoreCase);
        ReadSettings();
        mapReady = true;
        frozen = false;
        nextApiCheck = 0;
        openingRound = 0;
        FindMoveTo();
    }

    private void EndMap()
    {
        mapReady = false;
        Clear();
        ResetEconomy();
        controller = null;
    }

    private void Connect()
    {
        nextApiCheck = Server.CurrentTime + 2f;
        var api = new PluginCapability<IBotControllerApi>("botcontroller:api").Get();
        if (api == null || api.ApiVersion < 3)
        {
            if (api != null) enabled = false;
            return;
        }
        controller = api;
        Logger.LogInformation("[BotCrosshair] v{Version} ready, BotController API {Api}", ModuleVersion, controller.ApiVersion);
    }

    public override void Unload(bool hotReload) => EndMap();

    private void Command(CCSPlayerController? caller, CommandInfo info)
    {
        string mode = info.ArgCount > 1 ? info.GetArg(1).ToLowerInvariant() : "status";
        if (mode is "on" or "off")
        {
            enabled = mode == "on";
            Clear();
            ResetEconomy();
        }
        int active = states.Values.Count(s => s.ViewToken > 0);
        info.ReplyToCommand($"[BotCrosshair] v{ModuleVersion} {(enabled ? "ON" : "OFF")} " +
            $"API={controller?.ApiVersion ?? 0} active={active} contacts={contacts} corners={corners} walks={walks} " +
            $"knives={knives} draws={draws} rotations={rotations} failures={failures} " +
            $"opening_nav={(moveTo != null ? "on" : "native")} opening_routes={openingRoutes} opening_chats={openingChats} " +
            $"warmups={warmups} feints={feints} wide_peeks={widePeeks} spin_jumps={spinJumps} " +
            $"callouts={contactChats} short_checks={shortChecks} trade_orders={trades} site_orders={siteHolds} " +
            $"eco={ecoCalls} rifle_shares={sharedRifles} jump_checks={jumpChecks} opening_flashes={openingFlashes}");
    }

    private void Clear()
    {
        reports.Clear();
        smokes.Clear();
        foreach (int slot in states.Keys.ToArray()) Release(slot);
        ResetOpenings();
        ResetTeamPlay();
    }

    private void Release(int slot)
    {
        if (!states.Remove(slot, out State? state) || controller == null) return;
        StopActions(slot, state);
        StopOpeningRun(slot, state);
        if (state.KnifeToken > 0) controller.ReleaseLock(slot, state.KnifeToken);
        if (state.WalkToken > 0) controller.CancelUsercmdInjection(slot, state.WalkToken);
        if (state.FireBlock > 0) controller.CancelUsercmdSuppression(slot, state.FireBlock);
        if (state.ViewToken > 0) controller.StopViewControl(slot, state.ViewToken);
    }

    private void Tick()
    {
        if (!mapReady || !enabled) return;
        if (controller == null && Server.CurrentTime >= nextApiCheck) Connect();
        if (controller == null) return;
        float now = Server.CurrentTime;
        if (frozen)
        {
            RunEconomyCheck(now);
            if (!studio.Warmup || freezeStart <= 0) return;
            if (!pickedWarmupActors) PickWarmupActors();
        }
        if (openingPending) CaptureOpening();
        UpdateTeams(now);
        int max = NativeAPI.GetMaxClients();
        for (int slot = 0; slot < max; slot++)
        {
            var player = Utilities.GetPlayerFromSlot(slot);
            if (frozen && !warmupActors.ContainsKey(slot)) continue;
            if (player is not { IsValid: true, IsBot: true, PawnIsAlive: true } ||
                player.HasBeenControlledByPlayerThisRound ||
                player.PlayerPawn.Value is not { IsValid: true } pawn ||
                pawn.Bot is not { } bot || pawn.AbsOrigin is not { } origin ||
                pawn.IsDefusing || pawn.BlindUntilTime > Server.CurrentTime ||
                pawn.MoveType == MoveType_t.MOVETYPE_LADDER ||
                pawn.WeaponServices?.ActiveWeapon.Value is not { IsValid: true } weapon ||
                !CanUseWeapon(slot, new CCSWeaponBase(weapon.Handle)) ||
                controller.IsReplaying(slot) || controller.IsLocked(slot, LockKind.All))
            {
                Release(slot);
                continue;
            }
            if (states.TryGetValue(slot, out State? state) && state.Pawn != pawn.Handle)
            {
                Release(slot);
                state = null;
            }
            if (state?.ViewToken is null or 0 && controller.IsLocked(slot, LockKind.Aim))
            {
                Release(slot);
                continue;
            }
            if (state == null)
            {
                state = new State { Pawn = pawn.Handle, View = ReadView(pawn), LastTick = Server.TickCount,
                    NextScan = Server.CurrentTime + slot % 8 * Server.TickInterval };
                states.Add(slot, state);
            }
            try
            {
                if (frozen)
                {
                    if (freezeStart > 0) Warmup(slot, state, pawn, bot, new CCSWeaponBase(weapon.Handle));
                }
                else Update(slot, state, pawn, bot, origin, new CCSWeaponBase(weapon.Handle));
            }
            catch (Exception ex)
            {
                Release(slot);
                enabled = false;
                Clear();
                Logger.LogError(ex, "[BotCrosshair] Disabled after a controller or trace error");
                return;
            }
        }
        AnnounceOpening();
        AnnounceContacts(now);
    }

    private static Aim ReadView(CCSPlayerPawn pawn) => new(pawn.EyeAngles.X, pawn.EyeAngles.Y);
    private static Vector3 Position(Vector position) => new(position.X, position.Y, position.Z);

    private bool CanUseWeapon(int slot, CCSWeaponBase weapon) =>
        weapon.VData?.GearSlot is gear_slot_t.GEAR_SLOT_RIFLE or gear_slot_t.GEAR_SLOT_PISTOL or gear_slot_t.GEAR_SLOT_KNIFE ||
        (states.TryGetValue(slot, out var state) && state.FlashStart > 0 && weapon.AttributeManager.Item.ItemDefinitionIndex == 43);

    private void Update(int slot, State state, CCSPlayerPawn pawn, CCSBot bot, Vector origin, CCSWeaponBase weapon)
    {
        float now = Server.CurrentTime;
        int tick = Server.TickCount;
        float dt = Math.Clamp((tick - state.LastTick) * Server.TickInterval, 0f, 0.032f);
        state.LastTick = tick;
        Vector3 pos = Position(origin);
        Vector3 eye = pos + new Vector3(0, 0, pawn.ViewOffset.Z);
        Vector3 movement = Position(pawn.AbsVelocity);
        movement.Z = 0;
        float speed = movement.Length();
        if (speed > 65) state.LastMoving = now;
        bool running = speed > 65 || (state.LastMoving > 0 && now - state.LastMoving < 0.3f);
        var from = new Vector(eye.X, eye.Y, eye.Z);
        float TraceTo(Vector3 point) => Trace.TraceEndShape(from, new Vector(point.X, point.Y, point.Z), pawn, World).Fraction;

        // Never query enemy positions unless the engine has reported that enemy visible.
        var enemy = bot.IsEnemyVisible && bot.Enemy.IsValid ? bot.Enemy.Value : null;
        if (enemy is { IsValid: true, Health: > 0, AbsOrigin: { } target } && enemy.TeamNum != pawn.TeamNum)
        {
            Vector3 head = Position(target) + new Vector3(0, 0, enemy.ViewOffset.Z);
            bool visible = TraceTo(head) >= 0.999f;
            if (!visible)
            {
                head.Z -= 12f;
                visible = TraceTo(head) >= 0.999f;
            }
            if (visible && !BlockedBySmoke(eye, head))
            {
                state.JumpSawEnemy = true;
                EndOpening(slot, state);
                FinishLongFlash(slot, state, pawn, bot);
                StopActions(slot, state);
                RecordContact(slot, pawn.TeamNum, enemy, Position(target), now);
                if (dust2 && now >= state.NextSightCheck)
                {
                    state.NextSightCheck = now + 0.28f;
                    ScanSpottedContacts(slot, pawn, enemy.Handle, eye, now, TraceTo);
                }
                state.DangerUntil = now + 3f;
                Draw(slot, state, pawn, weapon, now);
                Engage(slot, state, pawn, bot, enemy.Handle, head - eye, now, dt, speed);
                return;
            }
        }

        if (state.Enemy != 0)
        {
            state.Enemy = 0;
            state.NextScan = now + 0.25f;
            state.Velocity = Vector2.Zero;
        }
        SetFireBlock(slot, state, false);
        if (state.Action != Spin && state.FlashStart == 0) StopView(slot, state, bot);
        bool localDanger = bot.IsEnemyVisible || bot.IsAttacking || bot.IsAimingAtEnemy ||
            Recent(bot.AttackedTimestamp, now, 2f) || Recent(bot.LastSawEnemyTimestamp, now, 2f);
        Vector3? noise = null;
        if (Recent(bot.NoiseTimestamp, now, 1.5f) && bot.NoiseTravelDistance is > 0 and < 850 &&
            bot.NoiseSource is { IsValid: true } source && source.TeamNum != pawn.TeamNum)
        {
            noise = Position(bot.NoisePosition);
            localDanger = true;
        }
        if (localDanger) state.DangerUntil = now + 2f;
        bool grounded = pawn.GroundEntity?.IsValid == true;
        Vector3? nearby = reports.Nearby(pawn.TeamNum, pos, now);
        bool danger = localDanger || now < state.DangerUntil || nearby.HasValue;
        Vector3? orderFocus = UpdateTeamOrder(slot, state, pawn, bot, pos, eye, localDanger, now);
        bool sprint = UpdateOpening(slot, state, bot, pos, now, danger, grounded);
        if (UpdateLongFlash(slot, state, pawn, bot, pos, now, dt, speed, grounded, danger, TraceTo)) return;
        Vector3? approach = bot.ApproachPointCount > 0 ? Position(bot.ApproachPointViewPosition) : null;
        var route = Routes.Decide(dust2, pawn.TeamNum, pos, movement, Position(bot.GoalPosition),
            approach, dust2 ? reports.LongCount(pawn.TeamNum, now) : 0, sprint);
        bool rotate = route.Hurry && !route.Draw && !route.Focus.HasValue && !localDanger && !nearby.HasValue;
        if (rotate && !state.Rotating) rotations++;
        state.Rotating = rotate;

        bool canTravel = running && grounded && !bot.IsStuck && !bot.IsOpeningDoor &&
            !weapon.InReload && !pawn.IsScoped && !bot.IsCrouching;
        bool starting = sprint && now - openingStarted < 1f;
        bool lastAlive = dust2 && (pawn.TeamNum == 2 ? liveT : liveCt) == 1;
        Vector3? shortFocus = dust2 && !starting
            ? Dust2.ShortCheck(pos, movement, Position(bot.GoalPosition)) : null;
        bool quietEntry = lastAlive && !sprint && !localDanger && timeLeft > 14 &&
            (canTravel || shortFocus.HasValue || route.Focus.HasValue || nearby.HasValue);
        bool mustDraw = !studio.RunWithKnife || route.Draw || danger || state.OpeningWaiting ||
            shortFocus.HasValue || quietEntry || orderFocus.HasValue ||
            (!running && !starting) || bot.IsStuck;
        if (mustDraw) Draw(slot, state, pawn, weapon, now);
        else if (canTravel || (starting && grounded && !weapon.InReload && !pawn.IsScoped))
            EquipKnife(slot, state, pawn, now);
        else if (state.KnifeToken > 0 && (bot.IsOpeningDoor || weapon.InReload)) UnlockKnife(slot, state);

        // A smoke cloud alone is not evidence of an enemy. Only check a specific
        // opening when it is on the current route or there was a local report.
        TryJumpCheck(slot, state, pawn, pos, movement, grounded, now, localDanger);
        Vector3? sniperFocus = null;
        if (state.OpeningWaiting && openings.TryGetValue(slot, out var sniper) && sniper.Route == DustOpenings.SuicideAwp)
        {
            sniperFocus = new(-470, 2070, -62);
            if (!state.SniperScoped && !pawn.IsScoped && weapon.AttributeManager.Item.ItemDefinitionIndex == 9 &&
                ReadView(pawn).OffsetTo(Aim.Toward(sniperFocus.Value - eye)).Length() < 15f)
            {
                state.ActionButton = controller!.InjectUsercmd(slot, (ulong)PlayerButtons.Attack2, 72);
                state.SniperScoped = state.ActionButton > 0;
            }
        }
        Vector3? focus = noise ?? nearby ?? orderFocus ?? shortFocus ?? sniperFocus ?? route.Focus;
        if (!sprint && !state.OpeningWaiting && UpdateActions(slot, state, pawn, bot, eye, movement, now,
            canTravel && !quietEntry && !shortFocus.HasValue && !orderFocus.HasValue, danger, route, TraceTo))
            return;
        if (quietEntry && grounded) Walk(slot, state, now);

        if ((shortFocus.HasValue || orderFocus.HasValue || sniperFocus.HasValue) && focus is { } intended && !starting &&
            !bot.IsOpeningDoor && !BlockedBySmoke(eye, intended))
        {
            Aim goal = Aim.Toward(intended - eye);
            if (ReadView(pawn).OffsetTo(goal).Length() < 72f)
            {
                if (shortFocus.HasValue && state.LastShortCheck != shortFocus)
                {
                    state.LastShortCheck = shortFocus;
                    shortChecks++;
                    if (!sprint && studio.Peeks && quietEntry && canTravel && speed < 145f && !bot.EyeAnglesUnderPathFinderControl &&
                        TraceTo(intended) >= 0.9f)
                        StartPeek(slot, state, eye, intended, movement, now, TraceTo, deliberate: true);
                }
                state.View = state.View.Advance(goal, dt, true, ref state.Velocity);
                SetNativeView(bot, state.View);
                return;
            }
        }
        bool canCheck = !starting && canTravel && !bot.IsEnemyVisible && !bot.IsAttacking && !rotate &&
            !bot.EyeAnglesUnderPathFinderControl && focus.HasValue &&
            Routes.Ahead(pos, movement, focus.Value, 900) && !BlockedBySmoke(eye, focus.Value);
        if (!canCheck || now >= state.CornerUntil) state.Corner = null;
        if (canCheck && state.Corner == null && now >= state.NextScan)
        {
            state.NextScan = now + 0.22f;
            float heading = Aim.Toward(focus!.Value - pos).Yaw;
            var candidate = Corners.Find(eye, heading, TraceTo);
            if (candidate is { } edge && !BlockedBySmoke(eye, edge) &&
                state.View.OffsetTo(Aim.Toward(edge - eye)).Length() < 38f)
            {
                state.Corner = edge;
                state.CornerUntil = now + 0.8f;
                state.NextScan = state.CornerUntil + 0.18f;
                corners++;
                if (!sprint && studio.Peeks && !route.Hurry && route.Draw && !danger)
                    StartPeek(slot, state, eye, edge, movement, now, TraceTo);
                if (!sprint && !route.Hurry && danger && weapon.VData?.GearSlot != gear_slot_t.GEAR_SLOT_KNIFE)
                {
                    Walk(slot, state, now);
                }
            }
        }
        if (state.Corner is { } corner)
        {
            corner.Z = origin.Z + 62f;
            Aim goal = Aim.Toward(corner - eye);
            if (state.View.OffsetTo(goal).Length() < 43f && Vector3.Dot(corner - eye, movement) > 0 &&
                !BlockedBySmoke(eye, corner))
            {
                state.View = state.View.Advance(goal, dt, true, ref state.Velocity);
                SetNativeView(bot, state.View);
                return;
            }
            state.Corner = null;
        }
        if (!quietEntry) StopWalking(slot, state);
        state.Velocity = Vector2.Zero;
        state.View = ReadView(pawn);
    }

    private static bool Recent(float time, float now, float duration) =>
        time > 0 && time <= now && now - time <= duration;

    private bool BlockedBySmoke(Vector3 eye, Vector3 target)
    {
        foreach (var smoke in smokes.Values)
            if (Routes.SmokeBlocks(eye, target, smoke)) return true;
        return false;
    }

    private void Engage(int slot, State state, CCSPlayerPawn pawn, CCSBot bot, nint enemy, Vector3 delta, float now, float dt, float speed)
    {
        Aim goal = Aim.Toward(delta);
        if (state.Enemy != enemy)
        {
            if (state.ViewToken <= 0) state.View = ReadView(pawn);
            state.Enemy = enemy;
            state.ReactUntil = now + Random.Shared.NextSingle() * 0.055f + 0.115f;
            state.Corner = null;
            state.Velocity = Vector2.Zero;
            contacts++;
        }
        StopWalking(slot, state);
        bool reacting = now < state.ReactUntil;
        if (!reacting) state.View = state.View.Advance(goal, dt, false, ref state.Velocity);
        float tolerance = Math.Clamp(240f / MathF.Max(1f, delta.Length()), 0.55f, 3f);
        SetFireBlock(slot, state, reacting || state.View.OffsetTo(goal).Length() > tolerance);
        // A view token pauses native look updates and changes the direction that
        // forward movement is relative to. Only use it during stationary combat.
        // A higher exit speed prevents repeated handoffs during counter-strafes.
        float viewSpeedLimit = state.ViewToken > 0 ? 55f : 18f;
        if (speed < viewSpeedLimit && !bot.EyeAnglesUnderPathFinderControl) ApplyView(slot, state);
        else
        {
            StopView(slot, state, bot);
            if (!bot.EyeAnglesUnderPathFinderControl) SetNativeView(bot, state.View);
            else state.View = ReadView(pawn);
        }
    }

    private static void SetNativeView(CCSBot bot, Aim view)
    {
        bot.LookPitch = view.Pitch;
        bot.LookYaw = view.Yaw;
        bot.LookPitchVel = bot.LookYawVel = 0;
    }

    private void StopView(int slot, State state, CCSBot bot)
    {
        if (state.ViewToken <= 0) return;
        SetNativeView(bot, state.View);
        controller!.StopViewControl(slot, state.ViewToken);
        state.ViewToken = 0;
    }

    private void EquipKnife(int slot, State state, CCSPlayerPawn pawn, float now)
    {
        if (state.KnifeToken > 0 || now < state.NextKnife || controller!.GetWeaponLock(slot) != LockTarget.None)
            return;
        state.NextKnife = now + 1f;
        if (FindGun(pawn) == 0) return;
        // The upstream gun re-equip timer runs every second. Use an owned slot
        // token to keep it from repeatedly interrupting a safe knife run.
        state.KnifeToken = controller.AcquireLock(slot, LockTarget.Slot3);
        if (state.KnifeToken > 0)
        {
            knives++;
            if (studio.Inspect && Random.Shared.Next(3) == 0)
                state.InspectAt = now + 0.45f;
        }
        else failures++;
    }

    private void UnlockKnife(int slot, State state)
    {
        if (state.KnifeToken <= 0) return;
        controller!.ReleaseLock(slot, state.KnifeToken);
        state.KnifeToken = 0;
    }

    private void Draw(int slot, State state, CCSPlayerPawn pawn, CCSWeaponBase weapon, float now)
    {
        state.InspectAt = 0;
        if (state.KnifeToken > 0)
        {
            UnlockKnife(slot, state);
            state.NextKnife = now + 1.5f;
            state.NextDraw = 0;
        }
        if (weapon.VData?.GearSlot != gear_slot_t.GEAR_SLOT_KNIFE || now < state.NextDraw ||
            controller!.GetWeaponLock(slot) != LockTarget.None) return;
        state.NextDraw = now + 0.25f;
        int def = FindGun(pawn);
        if (def > 0 && controller.SwitchBotWeapon(slot, def)) draws++;
    }

    private static int FindGun(CCSPlayerPawn pawn)
    {
        int pistol = 0;
        var weapons = pawn.WeaponServices?.MyWeapons;
        if (weapons == null) return 0;
        foreach (var handle in weapons)
        {
            if (handle.Value is not { IsValid: true } item) continue;
            var gun = new CCSWeaponBase(item.Handle);
            var slot = gun.VData?.GearSlot;
            if (slot is not (gear_slot_t.GEAR_SLOT_RIFLE or gear_slot_t.GEAR_SLOT_PISTOL) || gun.Clip1 <= 0) continue;
            int def = gun.AttributeManager.Item.ItemDefinitionIndex;
            if (slot == gear_slot_t.GEAR_SLOT_RIFLE) return def;
            pistol = def;
        }
        return pistol;
    }

    private static bool HasWeapon(CCSPlayerPawn pawn, int definition)
    {
        var weapons = pawn.WeaponServices;
        return weapons != null && weapons.MyWeapons.Any(item =>
            item.Value is { IsValid: true } weapon &&
            new CCSWeaponBase(weapon.Handle).AttributeManager.Item.ItemDefinitionIndex == definition);
    }

    private void Walk(int slot, State state, float now)
    {
        if (now < state.NextWalk) return;
        bool starting = state.WalkToken <= 0;
        StopWalking(slot, state);
        state.WalkToken = controller!.InjectUsercmd(slot, (ulong)PlayerButtons.Speed, 280);
        state.NextWalk = now + 0.2f;
        if (starting && state.WalkToken > 0) walks++;
    }

    private void StopWalking(int slot, State state)
    {
        if (state.WalkToken > 0) controller!.CancelUsercmdInjection(slot, state.WalkToken);
        state.WalkToken = 0;
        state.NextWalk = 0;
    }

    private void SetFireBlock(int slot, State state, bool blocked)
    {
        if (blocked && state.FireBlock <= 0)
            state.FireBlock = controller!.StartUsercmdSuppression(slot, (ulong)PlayerButtons.Attack);
        if (!blocked && state.FireBlock > 0)
        {
            controller!.CancelUsercmdSuppression(slot, state.FireBlock);
            state.FireBlock = 0;
        }
    }

    private void ApplyView(int slot, State state)
    {
        if (state.ViewToken > 0 && controller!.UpdateViewControl(slot, state.ViewToken, state.View.Pitch, state.View.Yaw))
            return;
        state.ViewToken = controller!.StartViewControl(slot, state.View.Pitch, state.View.Yaw);
        if (state.ViewToken > 0) return;
        Release(slot);
        if (++failures == 1) Logger.LogWarning("[BotCrosshair] BotController could not start view control. Check bc_status.");
    }
}
