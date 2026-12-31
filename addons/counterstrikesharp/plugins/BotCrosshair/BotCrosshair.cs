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
    public override string ModuleVersion => "2.31.0";
    public override string ModuleAuthor => "Lks-deep";
    public override string ModuleDescription => "Route-aware weapon selection and corner checks for CS2 bots";

    private sealed class State
    {
        public nint Pawn;
        public Aim View;
        public Vector2 Velocity;
        public long ViewToken;
        public Aim? PreAimGoal;
        public float NextViewControl;
        public Vector3? SoundTarget;
        public float NextSoundFocus;
        public int SoundPriority;
        public long KnifeToken;
        public float NextKnife;
        public float NextDraw;
        public float DangerUntil;
        public float LastMoving;
        public long WalkToken;
        public float NextWalk;
        public long OpeningRun, TravelRun;
        public bool OpeningEnded;
        public bool OpeningWaiting;
        public bool OpeningQuiet;
        public Vector3? DepartureOrigin;
        public float NextDeparture;
        public bool RetriedDeparture, DepartureDone;
        public long FollowRun;
        public long FireBlock, BrakeToken;
        public float MoveShotUntil, NextMoveShot;
        public nint Enemy;
        public float ReactUntil;
        public float FireReadyAt;
        public float NextShot;
        public nint Firearm;
        public long FirePress;
        public bool AutomaticFirearm, Spray;
        public int SprayShots;
        public float LastShot, RenewFirePress;
        public Vector2 AimBias;
        public bool PreferHead;
        public nint LastAimTarget;
        public float LastVisibleAt;
        public float TargetLockedUntil;
        public CCSPlayerPawn? VisibleTarget;
        public bool WasGrounded;
        public long HopBlock;
        public Vector2 HopOrigin;
        public float HopBlockedUntil;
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
        public RouteFollow? Follow;
        public ContactSteps? Contact;
        public float NextContactSteps;
        public float NextRoute;
        public bool SpinAirborne;
        public float ActionPitch;
        public int Action;
        public bool FreezeFacing;
        public Aim? FreezeGoal;
        public long FreezeWeaponToken;
        public long MoveToken;
        public long ActionButton;
        public long InspectButton;
        public float PeekSide;
        public Vector3 ActionFocus;
        public Vector3? LastShortCheck;
        public float JumpReportAt;
        public bool JumpSawEnemy;
        public bool JumpAirborne;
        public float NextSightCheck;
        public int UtilityWeapon;
        public float NextWatch;
        public float NextHabitSample;
        public HabitRecording.Sight? HabitSight;
        public bool WatchLong;
        public Vector3? GuardFocus;
        public bool GuardView;
        public float GuardInvalidSince;
        public bool Repeek, RepeekStarted;
        public Aim? InventoryAim;
        public Lineup? Lineup;
        public float UtilityEquippedAt, NextEquipAttempt;
        public float FlashStart;
        public bool FlashThrown;
        public bool ThrowReleased;
        public long ThrowSuppression;
        public float PinReadyAt;
        public bool SniperScoped;
    }

    private readonly Dictionary<int, State> states = new();
    private readonly Reports reports = new();
    private readonly Dictionary<int, Vector3> smokes = new();
    private bool dust2;
    private IBotControllerApi? controller;
    private bool enabled = true;
    private bool mapReady;
    private bool matchRulesPending;
    private bool frozen;
    private float nextApiCheck;
    private int contacts, corners, walks, failures, knives, draws, rotations;
    private static readonly TraceOptions World = new() { InteractsWith = Masks.SolidBrushOnly };

    public override void Load(bool hotReload)
    {
        AddCommand("bot_crosshair", "bot_crosshair [on|off|status]", Command);
        AddCommandListener("bot_nades", OnUtilityCommand, HookMode.Post);
        RegisterListener<Listeners.OnTick>(Tick);
        RegisterListener<Listeners.OnEntitySpawned>(ApplyLineup);
        // CounterStrikeSharp loads plugins before the game has a map clock.
        // Never read Server.CurrentTime or entities during plugin initialization.
        RegisterListener<Listeners.OnMapStart>(BeginMap);
        RegisterListener<Listeners.OnMapEnd>(EndMap);
        Capabilities.RegisterPluginCapability(ThrowRequests, () => QueueInventoryThrow);
        RegisterHabits();
        RegisterTeamSignals();
        if (hotReload) BeginMap(Server.MapName);
        RegisterEventHandler<EventSmokegrenadeDetonate>((ev, _) =>
        {
            var position = new Vector3(ev.X, ev.Y, ev.Z);
            smokes[ev.Entityid] = position;
            NoticeUtility(ev.Userid, position, "烟");
            return HookResult.Continue;
        });
        RegisterEventHandler<EventSmokegrenadeExpired>((ev, _) =>
        {
            smokes.Remove(ev.Entityid);
            return HookResult.Continue;
        });
        RegisterEventHandler<EventRoundStart>((_, _) =>
        {
            pendingTaunt = null;
            Clear();
            keepGunAfterKill.Clear();
            utilityBuyChecked.Clear();
            roundKnifeAt=0;
            ResetEconomy();
            bool hadLearning = studio.ApplyHabits;
            int oldAim = studio.Value("AimMode");
            int oldUtility = SavedUtilityMode;
            ReadSettings();
            if (!hadLearning && studio.ApplyHabits) LoadRoutes();
            aimModePending |= oldAim != studio.Value("AimMode");
            utilityModePending |= oldUtility != SavedUtilityMode;
            winningTeam = 0;
            roundOver = false;
            roundPlans.Clear();
            ResetFreeze();
            freezeStart = Server.CurrentTime;
            frozen = true;
            return HookResult.Continue;
        });
        RegisterEventHandler<EventRoundFreezeEnd>((_, _) =>
        {
            SaveFreezeCapture();
            // Release countdown input without discarding the route assignments
            // used for the last-three-seconds facing decision.
            foreach (var pair in states)
                if (Utilities.GetPlayerFromSlot(pair.Key)?.PlayerPawn.Value?.Bot is { } bot)
                    StopView(pair.Key,pair.Value,bot);
            Clear(preserveOpenings: true);
            frozen = false;
            openingPending = true;
            return HookResult.Continue;
        });
        RegisterEventHandler<EventRoundEnd>((ev, _) =>
        {
            Clear();
            ResetEconomy();
            FinishCapture();
            roundOver = true;
            winningTeam = ev.Winner is 2 or 3 ? ev.Winner : 0;
            ResetFreeze();
            freezeStart = winningTeam == 0 ? 0 : Server.CurrentTime;
            roundKnifeAt = freezeStart>0 ? freezeStart+KnifeDelayAfterKill : 0;
            ScheduleRoundChat();
            frozen = true;
            return HookResult.Continue;
        });
        RegisterEventHandler<EventPlayerDeath>((ev, _) =>
        {
            if (ev.Userid is { IsValid: true } victim)
            {
                keepGunAfterKill.Remove(victim.Slot);
                if (mapReady && enabled && Utilities.GetGameRules()?.WarmupPeriod==false)
                {
                    NoteBotKill(victim,ev.Attacker,Server.CurrentTime);
                    NoteLastKillTaunt(victim,ev.Attacker,Server.CurrentTime);
                }
                if (mapReady && enabled && dust2 && !frozen && victim.PlayerPawn.Value?.AbsOrigin is { } death)
                    reports.Warn(victim.TeamNum, Position(death), Server.CurrentTime, true);
                if (victim.Slot == captureSlot) FinishCapture();
                ConsiderTrade(victim, ev.Attacker);
                RespondToSiteLoss(victim, ev.Attacker);
                NoticeSiteEntry(victim, ev.Attacker);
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
                keepGunAfterKill.Remove(player.Slot);
                if (player.Slot == captureSlot) FinishCapture();
                teamOrders.Remove(player.Slot);
                Release(player.Slot);
            }
            return HookResult.Continue;
        });
        RegisterEventHandler<EventFlashbangDetonate>((ev, _) =>
        {
            NoticeUtility(ev.Userid, new Vector3(ev.X, ev.Y, ev.Z), "闪");
            if (!frozen && dust2 && openingStarted > 0 && Server.CurrentTime - openingStarted < DustOpenings.Duration &&
                ev.Userid is { IsValid: true, IsBot: true } bot && ev.X > 550 && ev.Y is > 670 and < 2080 &&
                openings.TryGetValue(bot.Slot, out var assigned) && assigned.Started &&
                DustOpenings.IsLongFlash(assigned.Route) && bot.PlayerPawn.Value?.Handle == assigned.Pawn)
                SayFor(bot.TeamNum, bot.Slot, "A 大闪爆了。");
            return HookResult.Continue;
        });
        RegisterEventHandler<EventGrenadeThrown>((ev, _) =>
        {
            if (ev.Userid is { IsValid: true, IsBot: true } replayBot &&
                testBotRuns.TryGetValue(replayBot.Slot, out var replayRun) && replayRun.Phase == TestBotPhase.Replaying)
            {
                testBotThrows++;
                Logger.LogInformation("[Studio TestBot] {Bot} threw recorded {Weapon}", replayBot.PlayerName, ev.Weapon);
            }            if (ev.Userid is { IsValid: true, IsBot: true } learnedBot &&
                states.TryGetValue(learnedBot.Slot, out var learnedState) &&
                learnedState.Follow is { ReleasedUtility: > 0 } learnedFollow && Server.CurrentTime <= learnedFollow.UtilityReleaseUntil)
            {
                learnedUtilityThrows++;
                Logger.LogInformation("[Studio Learning] {Bot} threw recorded utility {Utility}",
                    learnedBot.PlayerName, ev.Weapon);
            }
            if (ev.Userid is { IsValid: true, IsBot: true } bot &&
                states.TryGetValue(bot.Slot, out var state) && state.FlashStart > 0 &&
                bot.PlayerPawn.Value?.Handle == state.Pawn &&
                ev.Weapon.Replace("weapon_", "") == (state.UtilityWeapon switch {
                    43 => "flashbang", 44 => "hegrenade", 45 => "smokegrenade", 47 => "decoy", 46 => "molotov", 48 => "incgrenade", _ => "" }))
            {
                state.FlashThrown = true;
                if (state.InventoryAim.HasValue) { inventoryThrows++; return HookResult.Continue; }
                if (state.UtilityWeapon == 43) openingFlashes++;
                else openingDoorGrenades++;
            }
            return HookResult.Continue;
        });
        RegisterEventHandler<EventWeaponFire>((ev, _) =>
        {
            if (enabled && mapReady && !frozen && ev.Userid is { IsValid: true, TeamNum: 2 or 3 } shooter &&
                shooter.PlayerPawn.Value is { AbsOrigin: { } at, WeaponServices.ActiveWeapon.Value: { IsValid: true } active } &&
                new CCSWeaponBase(active.Handle).VData?.GearSlot is gear_slot_t.GEAR_SLOT_RIFLE or gear_slot_t.GEAR_SLOT_PISTOL &&
                Server.CurrentTime >= nextShotSound.GetValueOrDefault(shooter.Slot))
            {
                nextShotSound[shooter.Slot] = Server.CurrentTime + 0.16f;
                HearSound(shooter, Position(at), Server.CurrentTime, true, ev.Silenced);
            }
            if (ev.Userid is { IsValid: true, IsBot: true } bot && states.TryGetValue(bot.Slot, out var state) &&
                state.Enemy != 0 && bot.PlayerPawn.Value?.WeaponServices?.ActiveWeapon.Value?.Handle == state.Firearm)
                OnCombatShot(bot.Slot, state, Server.CurrentTime, ev.Weapon is "ssg08" or "weapon_ssg08");
            return HookResult.Continue;
        });
    }

    private void BeginMap(string name)
    {
        lastLearnedByBot.Clear();
        dust2 = string.Equals(name, "de_dust2", StringComparison.OrdinalIgnoreCase);
        ReadSettings();
        ReadHabits();
        StopAllTestBotRuns();
        testBotCatalog = new();
        testBotCatalogReady = false;
        testBotCatalogMap = "";
        readingTestBots = null;
        reloadTestBots = false;
        rejectedTestBotClips.Clear();
        if (studio.ApplyHabits) LoadRoutes();
        if (studio.TestBotEnabled) LoadTestBotCatalog();
        captureOverride = null;
        captureOnce = false;
        retryCapture = 0;
        winningTeam = 0;
        pendingTaunt = null;
        StopAllTaunts();
        keepGunAfterKill.Clear();
        utilityBuyChecked.Clear();
        roundKnifeAt=0;
        roundOver = false;
        ResetFreeze();
        aimModePending = utilityModePending = true;
        matchRulesPending = true;
        mapReady = true;
        frozen = false;
        nextApiCheck = 0;
        roundPlans.Clear();
        priorPlans.Clear();
        recentPlans.Clear();
        FindMoveTo();
        ResolveFreezeView();
    }

    private void EndMap()
    {
        FinishCapture();
        readingRoutes = null; reloadRoutes = false; routes = new();
        mapReady = false;
        pendingTaunt = null;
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
            if (mode == "off") FinishCapture();
            enabled = mode == "on";
            pendingTaunt = null;
            Clear();
            ResetEconomy();
        }
        int active = states.Values.Count(s => s.ViewToken > 0);
        info.ReplyToCommand($"[BotCrosshair] v{ModuleVersion} {(enabled ? "ON" : "OFF")} " +
            $"API={controller?.ApiVersion ?? 0} active={active} contacts={contacts} corners={corners} walks={walks} " +
            $"knives={knives} draws={draws} rotations={rotations} failures={failures} " +
            $"opening_nav={(moveTo != null ? "on" : "native")} opening_routes={openingRoutes} opening_chats={openingChats} " +
            $"warmups={warmups} freeze_actual={freezeMotion}/{freezeMeasured} freeze_confirmed={freezeConfirmed}/{freezeMeasured} freeze_direct={freezeFallback} freeze_facing={freezeFacings} sways={freezeSways} looks={freezeLooks} nods={freezeNods} ducks={freezeDucks} freeze_switches={freezeSwitches} freeze_duck_native={freezeDucksConfirmed} feints={feints} wide_peeks={widePeeks} spin_jumps={spinJumps} spin_airborne={spinAirborne} " +
            $"callouts={contactChats} short_checks={shortChecks} trade_orders={trades} site_orders={siteHolds} " +
            $"eco={ecoCalls} rifle_shares={sharedRifles} jump_checks={jumpChecks} opening_flashes={openingFlashes} " +
            $"native_tuned={nativeTuned} native_rejected={nativeRejected} shoulder_holds={shoulderHolds} " +
            $"spray_shots={sprayShots} tap_shots={tapShots} scout_shots={scoutShots} heard_steps={heardSteps} heard_shots={heardShots} heard_friendly={heardFriendlyShots} radar_contacts={radarContacts} loss_rotations={lossRotations} hop_cooldowns={repeatedHopsBlocked} lineup_throws={lineupThrows} repeeks={repeeks} " +
            $"utility_calls={utilityCalls} learned_utility_throws={learnedUtilityThrows} door_grenades={openingDoorGrenades} hurt_support={hurtSupports} step_sync={stepSync} " +
            $"rotate_orders={rotationsOrdered} retake_orders={retakesOrdered} retake_arrivals={retakeArrivals} bomb_recoveries={bombRecoveries} dropped_bomb_guards={droppedBombGuards} bomb_pickups={bombPickups} " +
            $"spawn_clips={routes.OpeningCount} spawn_starts={spawnStarts} spawn_ticks={spawnTicks} learned_runs={routes.Count} route_starts={routeStarts} route_ticks={routeTicks} route_jumps={routeJumps} learned_view_matches={learnedViewMatches} learned_view_ticks={learnedViewTicks} " +
            $"utility_purchases={utilityPurchases} lineup_requests={lineupRequests} inventory_throws={inventoryThrows} intent_chats={intentChats} round_chats={roundChats} site_entries={entryOrders} postplant_orders={postPlantOrders} split_orders={splitOrders} " +
            $"rollout_over_150={openings.Values.Count(a => a.PeakRunSpeed > 150)}/{openings.Count} spawn_repaths={nativeRetries} spawn_exits={spawnExits} " +
            $"combat_source={(CustomCombat ? "studio" : "native")} exit_aim_ticks={verifiedExitTicks} delayed_round_knives={delayedRoundKnives} " +
            $"learned_preaim_samples={routes.PreAimCount} learned_contact_samples={routes.ContactCount} " +
            $"learned_contact_steps={learnedContactStarts}/{learnedContactTicks} learned_contact_strafe={learnedContactStrafeTicks} learned_contact_duck={learnedContactDuckTicks} " +
            $"hunts_issued={huntsIssued} hunt_orders={huntOrders} taunt_plans={tauntPlans} taunts_started={tauntRunsStarted} taunt_shots={tauntShotsTaken} taunt_crouches={tauntCrouchesDone} taunts_cancelled={tauntCancelled}");
    }

    private void Clear(bool preserveOpenings = false)
    {
        pendingLineups.Clear();
        StopAllTaunts();
        StopPlayback("回合或地图已切换");
        if (!preserveOpenings) StopAllTestBotRuns();
        reports.Clear();
        smokes.Clear();
        foreach (int slot in states.Keys.ToArray()) Release(slot);
        routeRetry.Clear();
        if (!preserveOpenings) ResetOpenings();
        ResetTeamPlay();
    }

    private void Release(int slot)
    {
        if (!states.Remove(slot, out State? state) || controller == null) return;
        ReleaseFreezeWeapon(slot,state);
        StopRecordedContactSteps(slot,state);
        LeaveRoute(slot,state);
        StopTravelRun(slot, state);
        StopBrake(slot, state);
        StopActions(slot, state);
        StopOpeningRun(slot, state);
        StopFollowingSteps(slot, state);
        if (state.KnifeToken > 0) controller.ReleaseLock(slot, state.KnifeToken);
        if (state.WalkToken > 0) controller.CancelUsercmdInjection(slot, state.WalkToken);
        StopFiring(slot, state);
        if (state.FireBlock > 0) controller.CancelUsercmdSuppression(slot, state.FireBlock);
        if (state.HopBlock > 0) controller.CancelUsercmdSuppression(slot, state.HopBlock);
        EndThrowButtons(slot,state);
        if (state.ViewToken > 0) controller.StopViewControl(slot, state.ViewToken);
    }

    private void Tick()
    {
        if (!mapReady) return;
        if (matchRulesPending)
        {
            matchRulesPending = false;
            if (File.Exists(Path.Combine(Server.GameDirectory, "cfg", "botstudio_rules.cfg")) ||
                File.Exists(Path.Combine(Server.GameDirectory, "csgo", "cfg", "botstudio_rules.cfg")))
                Server.ExecuteCommand("exec botstudio_rules.cfg");
        }
        if (!enabled) return;
        if (controller == null && Server.CurrentTime >= nextApiCheck) Connect();
        if (controller == null) return;
        ApplyUpstreamModes();
        float now = Server.CurrentTime;
        if (pendingLineups.Count > 0)
            foreach (var pair in pendingLineups)
                if (now > pair.Value.Until) pendingLineups.Remove(pair.Key);
        UpdateCapture();
        UpdatePlayback();
        UpdateTestBots(now, Utilities.GetGameRules());
        if (frozen)
        {
            if (roundOver) { RoundChat(now); UpdateTaunts(now); UpdateRoundKnives(now); return; }
            if (freezeStart <= 0) return;
            ChoosePlans();
            RunEconomyCheck(now);
            if (Utilities.GetGameRules() is { FreezePeriod:true, WarmupPeriod:false } rules)
            {
                // Choose recorded spawn routes before the buy window closes so
                // a recorded flash/smoke/molotov can be stocked without giving
                // the bot infinite utility later in the round.
                if (!freezeOpeningPrepared && RecordedMovement && studio.Allows("Spawn") && routes.OpeningCount>0 &&
                    FreezeRemaining(now,rules)<=rules.FreezeTime-0.35f && FreezeRemaining(now,rules)>3f)
                {
                    PrepareOpeningAssignments();
                    freezeOpeningPrepared=true;
                }
                BuyMissingUtility(now,rules);
                CaptureFreezeFrame(now,rules);
                if (studio.Warmup) TickFreeze(now,rules);
            }
            return;
        }
        if (openingPending) CaptureOpening();
        if (!frozen) SampleRunningSteps(now);
        UpdateTeams(now);
        int max = NativeAPI.GetMaxClients();
        for (int slot = 0; slot < max; slot++)
        {
            var player = Utilities.GetPlayerFromSlot(slot);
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
                TuneProfile(slot);
            }
            try
            {
                Update(slot, state, pawn, bot, origin, new CCSWeaponBase(weapon.Handle));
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
        (states.TryGetValue(slot, out var state) && state.FlashStart > 0 && weapon.AttributeManager.Item.ItemDefinitionIndex == state.UtilityWeapon);

    private void Update(int slot, State state, CCSPlayerPawn pawn, CCSBot bot, Vector origin, CCSWeaponBase weapon)
    {
        float now = Server.CurrentTime;
        int tick = Server.TickCount;
        float dt = Math.Clamp((tick - state.LastTick) * Server.TickInterval, 0f, 0.032f);
        state.LastTick = tick;
        if (AdvanceInventoryThrow(slot,state,pawn,bot,now,dt)) return;
        Vector3 pos = Position(origin);
        bool nativeOpening = NativeRollout(now);
        if (nativeOpening && !bot.IsEnemyVisible && state.Contact==null && state.Follow is not { FromSpawn: true } &&
            (!openings.TryGetValue(slot,out var learnedOpening) || learnedOpening.Pawn != state.Pawn || !learnedOpening.Sample.HasValue))
        {
            CheckNativeDeparture(state,pawn,bot,pos,now);
            return;
        }
        if (state.Action == Spin && ContinueContactSpin(slot,state,pawn,bot,now)) return;
        Vector3 eye = pos + new Vector3(0, 0, pawn.ViewOffset.Z);
        Vector3 movement = Position(pawn.AbsVelocity);
        movement.Z = 0;
        float speed = movement.Length();
        bool grounded = pawn.GroundEntity?.IsValid == true;
        TrackNativeHop(slot, state, pawn, grounded, now);
        if (speed > 65) state.LastMoving = now;
        bool running = speed > 65 || (state.LastMoving > 0 && now - state.LastMoving < 0.3f);
        var from = new Vector(eye.X, eye.Y, eye.Z);
        float TraceTo(Vector3 point) => Trace.TraceEndShape(from, new Vector(point.X, point.Y, point.Z), pawn, World).Fraction;
        bool VisibleHead(Vector3 head) => Dust2.ClearExit(eye,head,p =>
            !BlockedBySmoke(eye,p) && TraceTo(p)>=0.99f);

        // Never query enemy positions unless the engine has reported that enemy visible.
        var enemy = bot.IsEnemyVisible && bot.Enemy.IsValid ? bot.Enemy.Value : null;
        if (enemy != null && state.VisibleTarget is { IsValid: true, Health: > 0, AbsOrigin: { } lastTargetPosition } held &&
            held.Handle != enemy.Handle && now < state.TargetLockedUntil && now - state.LastVisibleAt < 0.13f)
        {
            Vector3 head = Position(lastTargetPosition) + new Vector3(0,0,held.ViewOffset.Z - 8f);
            if (TraceTo(head) >= 0.999f && !BlockedBySmoke(eye, head)) enemy = held;
        }
        if (enemy is { IsValid: true, Health: > 0, AbsOrigin: { } target } && enemy.TeamNum != pawn.TeamNum)
        {
            if (state.LastAimTarget != enemy.Handle)
            {
                state.LastAimTarget = enemy.Handle;
                state.PreferHead = Random.Shared.Next(100) < studio.Value("HeadAim");
                state.VisibleTarget = enemy;
                state.TargetLockedUntil = now + 0.30f;
            }
            Vector3 head = Position(target) + new Vector3(0, 0, enemy.ViewOffset.Z);
            Vector3 aimPoint = state.PreferHead ? head : head - new Vector3(0, 0, enemy.ViewOffset.Z * 0.22f);
            bool visible = TraceTo(aimPoint) >= 0.999f && !BlockedBySmoke(eye, aimPoint);
            if (!visible)
            {
                aimPoint = state.PreferHead ? head - new Vector3(0, 0, 12f) : head;
                visible = TraceTo(aimPoint) >= 0.999f && !BlockedBySmoke(eye, aimPoint);
            }
            if (visible)
            {
                LeaveRoute(slot,state);
                state.GuardView=false;
                bool firstContact = state.LastVisibleAt == 0 || now-state.LastVisibleAt > 1.5f;
                state.JumpSawEnemy = true;
                state.LastVisibleAt = now;
                StopTravelRun(slot, state);
                StopOpeningRun(slot, state);
                if (openings.TryGetValue(slot, out var interrupted)) interrupted.CheckProgressAt = 0;
                StopFollowingSteps(slot, state);
                FinishLongFlash(slot, state, pawn, bot);
                StopActions(slot, state);
                RecordContact(slot, pawn.TeamNum, enemy, Position(target), now);
                if (dust2 && now >= state.NextSightCheck)
                {
                    state.NextSightCheck = now + 0.28f;
                    ScanSpottedContacts(slot, pawn, enemy.Handle, eye, now, TraceTo);
                }
                state.DangerUntil = now + 3f;
                bool recordedSteps=TryRecordedContactSteps(slot,state,pawn,bot,pos,eye,aimPoint,weapon,now,TraceTo);
                if (firstContact && !recordedSteps && TryContactSpin(slot,state,pawn,eye,movement,aimPoint-eye,weapon,now,TraceTo))
                {
                    state.NextDraw = 0;
                    if (Draw(slot,state,pawn,weapon,now)) return;
                    StopActions(slot,state);
                }
                Draw(slot, state, pawn, weapon, now);
                if (CustomCombat && studio.Allows("Engage"))
                    Engage(slot, state, pawn, bot, enemy.Handle, aimPoint - eye, now, dt, speed, weapon);
                else
                {
                    StopView(slot, state, bot);
                    SetFireBlock(slot, state, false);
                    StopFiring(slot, state);
                    StopBrake(slot, state);
                }
                return;
            }
        }

        StopRecordedContactSteps(slot,state);
        if (!CustomCombat && (bot.IsEnemyVisible || bot.IsAttacking || bot.IsAimingAtEnemy))
        {
            LeaveRoute(slot,state);
            StopActions(slot,state);
            StopView(slot,state,bot);
            StopWalking(slot,state);
            return;
        }

        StopFiring(slot, state);
        if (state.Enemy != 0 && state.ViewToken > 0 && speed < 45f && !bot.EyeAnglesUnderPathFinderControl &&
            now - state.LastVisibleAt < 0.14f)
        {
            SetFireBlock(slot, state, true);
            ApplyView(slot, state);
            return;
        }
        if (state.Enemy != 0)
        {
            state.Enemy = 0;
            state.LastAimTarget = 0;
            state.VisibleTarget = null;
            state.NextScan = now + 0.25f;
            state.Velocity = Vector2.Zero;
        }
        StopBrake(slot, state);
        SetFireBlock(slot, state, false);
        bool localDanger = bot.IsEnemyVisible || bot.IsAttacking || bot.IsAimingAtEnemy ||
            Recent(bot.AttackedTimestamp, now, 2f) || Recent(bot.LastSawEnemyTimestamp, now, 2f);
        Vector3? noise = null;
        if (studio.Allows("Sound") && Recent(bot.NoiseTimestamp, now, 1.5f) && bot.NoiseTravelDistance is > 0 and < 850 &&
            bot.NoiseSource is { IsValid: true } source && source.TeamNum is 2 or 3 && source.TeamNum != pawn.TeamNum)
        {
            noise = Position(bot.NoisePosition);
            reports.Warn(pawn.TeamNum, noise.Value, bot.NoiseTimestamp, false);
            localDanger = true;
        }
        bool audible = heard.TryGetValue(slot, out var sound) && sound.Pawn == pawn.EntityHandle.Raw && sound.Until > now;
        audible &= studio.Allows("Sound");
        if (audible) localDanger = true;
        if (localDanger) state.DangerUntil = now + (audible ? 0.6f : 2f);
        Vector3? nearby = reports.Nearby(pawn.TeamNum, pos, now);
        bool faceSound = audible && !bot.IsOpeningDoor && (sound.Priority > 0 || !nearby.HasValue);
        bool danger = localDanger || now < state.DangerUntil || nearby.HasValue;
        Vector3? caution = reports.Caution(pawn.TeamNum, pos, now);
        bool rotationTravel = teamOrders.TryGetValue(slot, out var assignment) && assignment.Rotation &&
            assignment.Pawn == state.Pawn && now < assignment.Expires && (!planted || assignment.Retake || assignment.PostPlant) &&
            Vector3.DistanceSquared(pos, assignment.Target) > 600f * 600f;
        bool followingSteps = FollowTeammateSteps(slot, state, pawn.TeamNum, pos, now,
            grounded && !localDanger && !pawn.IsScoped && !bot.IsOpeningDoor && (assignment?.Rotation != true || rotationTravel), rotationTravel);
        if (followingSteps) bot.IsRunning = true;
        Vector3? orderFocus = UpdateTeamOrder(slot, state, pawn, bot, pos, eye, localDanger, now);
        bool huntTravel = assignment is { Hunt: true } hunt && hunt.Pawn == state.Pawn && now < hunt.Expires && orderFocus.HasValue;
        bool guidedOrder = !huntTravel && (orderFocus.HasValue || teamOrders.TryGetValue(slot, out var guided) &&
            guided.Pawn == state.Pawn && now < guided.Expires && (guided.PickupBomb || guided.GuardDropped));
        bool freshSpawn = openingStarted > 0 && now - openingStarted < DustOpenings.InitialRun;
        bool openingThreat = freshSpawn ? faceSound || noise.HasValue || nearby.HasValue || state.LastVisibleAt > 0 ||
            Recent(bot.AttackedTimestamp, now, 1f) : danger;
        if (openings.TryGetValue(slot,out var opening) && opening.Pawn == state.Pawn &&
            (opening.Sample.HasValue || state.Follow is { FromSpawn:true }))
        {
            var sample = opening.Sample;
            bool safe = studio.Allows("Spawn") && studio.ApplyHabits && !openingThreat && !planted && !rotationTravel &&
                !guidedOrder && !opening.Finished && !state.OpeningEnded && state.Action==0 && state.FlashStart==0 &&
                (sample == null || !bot.IsEnemyVisible &&
                    Vector3.DistanceSquared(pos, sample.Value.Run.Frames[0].Pos) <= 44*44);
            if (safe && FollowRoute(slot,state,pawn,bot,pos,opening.Route.Target,
                weapon.AttributeManager.Item.ItemDefinitionIndex,now,dt,sample))
            {
                if (sample.HasValue)
                {
                    opening.Sample = null;
                    opening.Started = true;
                    opening.Learned = true;
                    spawnStarts++;

                    if (Utilities.GetPlayerFromSlot(0) is { } owner && owner.TeamNum == pawn.TeamNum)
                        owner.PrintToChat($"[Studio] {Utilities.GetPlayerFromSlot(slot)?.PlayerName} 正在复刻你的出生点路线，阵亡后观战此队友。");
                }

                return;
            }
            LeaveRoute(slot,state, safe ? "录制结束或偏离" : "发现危险或战术任务改变");
            if (opening.Learned) EndOpening(slot,state,opening);
            if (nativeOpening && !danger)
            {
                CheckNativeDeparture(state,pawn,bot,pos,now);
                return;
            }
        }
        bool sprint = UpdateOpening(slot, state, bot, pos, now, openingThreat, grounded);
        if (sprint && freshSpawn && openings.TryGetValue(slot, out var rollout))
            rollout.PeakRunSpeed = MathF.Max(rollout.PeakRunSpeed, speed);
        if (rotationTravel && state.Action != 0)
        {
            StopActions(slot, state);
            StopView(slot, state, bot);
        }
        if (state.Follow != null && (danger || rotationTravel || state.OpeningWaiting || planted || guidedOrder)) LeaveRoute(slot,state);
        if (UpdateLongFlash(slot, state, pawn, bot, pos, now, dt, speed, grounded, danger, TraceTo)) return;
        if (studio.Allows("Route") && RecordedMovement && !danger && !rotationTravel && !sprint && !state.OpeningQuiet && !state.OpeningWaiting && !planted &&
            !guidedOrder && (!bot.IsOpeningDoor || state.Follow!=null) && state.Action==0 && state.FlashStart==0 &&
            FollowRoute(slot,state,pawn,bot,pos,Position(bot.GoalPosition),weapon.AttributeManager.Item.ItemDefinitionIndex,now,dt)) return;
        if (state.Follow!=null) LeaveRoute(slot,state);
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
        Vector3? shortFocus = studio.Allows("Short") && dust2 && !rotationTravel && !starting
            ? Dust2.ShortCheck(pos, movement, Position(bot.GoalPosition)) : null;
        bool quietEntry = studio.Allows("Clutch") && studio.Value("QuietClutch") == 1 && lastAlive && !huntTravel && !sprint && !localDanger && !followingSteps && timeLeft > 14 &&
            (canTravel || shortFocus.HasValue || route.Focus.HasValue || nearby.HasValue);
        bool openTravel = ((studio.Allows("Run") && !route.Draw) || huntTravel) && !danger && !caution.HasValue && !shortFocus.HasValue &&
            !quietEntry && !state.OpeningQuiet && !state.OpeningWaiting && !guidedOrder &&
            !pawn.IsScoped && !bot.IsOpeningDoor && !bot.IsStuck && grounded && speed > 40 &&
            Vector3.DistanceSquared(pos, Position(bot.GoalPosition)) > 420f * 420f;
        if (openTravel && !followingSteps)
        {
            StopWalking(slot, state);
            bot.IsRunning = true;
            bot.IsCrouching = false;
        }
        bool safeRotation = rotationTravel && !danger && !caution.HasValue;
        bool approachingSite = assignment is { Rotation: true } && assignment.Pawn == state.Pawn && now < assignment.Expires && !rotationTravel;
        bool mustDraw = !studio.Allows("Knife") || !studio.RunWithKnife || (!safeRotation && route.Draw) || approachingSite || danger || (caution.HasValue && !sprint) || state.OpeningWaiting ||
            shortFocus.HasValue || quietEntry || state.OpeningQuiet || guidedOrder || (huntTravel && Vector3.DistanceSquared(pos, orderFocus.GetValueOrDefault()) < 360f * 360f) ||
            (!running && !starting && !safeRotation) || bot.IsStuck;
        if (openTravel && !sprint && state.TravelRun <= 0) state.TravelRun = controller!.StartUsercmdSuppression(slot, (ulong)PlayerButtons.Speed);
        if (!openTravel || sprint) StopTravelRun(slot, state);
        if (mustDraw) Draw(slot, state, pawn, weapon, now);
        else if (canTravel || ((starting || safeRotation) && grounded && !weapon.InReload && !pawn.IsScoped))
            EquipKnife(slot, state, pawn, now);
        else if (state.KnifeToken > 0 && (bot.IsOpeningDoor || weapon.InReload)) UnlockKnife(slot, state);

        if (faceSound && !bot.EyeAnglesUnderPathFinderControl)
        {
            StopActions(slot, state);
            StopWalking(slot, state);
            state.Corner = null;
            if (state.ViewToken <= 0) state.View = ReadView(pawn);
            if (now>=state.NextSoundFocus || sound.Priority > state.SoundPriority)
            {
                state.NextSoundFocus=now+0.40f;
                state.SoundPriority=sound.Priority;
                Vector3 towardSound = eye+sound.Direction*Math.Clamp(sound.Distance,128f,400f);
                state.SoundTarget = VisibleHead(towardSound) ? towardSound :
                    Corners.Find(eye,Aim.Toward(sound.Direction).Yaw,TraceTo);
            }
            if (state.SoundTarget is {} targetDirection && VisibleHead(targetDirection) &&
                AssistView(slot,state,pawn,bot,Aim.Toward(targetDirection-eye),now,dt))
            {
                return;
            }
            StopView(slot,state,bot);
        }
        else
        {
            state.SoundTarget=null;
            state.NextSoundFocus=0;
            state.SoundPriority=0;
        }

        // A smoke cloud alone is not evidence of an enemy. Only check a specific
        // opening when it is on the current route or there was a local report.
        TryJumpCheck(slot, state, pawn, pos, movement, grounded, now, localDanger);
        if (state.JumpReportAt > now && !localDanger)
        {
            StopView(slot,state,bot);
            return;
        }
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
        Vector3? holdFocus = (state.OpeningQuiet || state.OpeningWaiting) && openings.TryGetValue(slot, out var guard)
            ? guard.Route.HoldFocus : null;
        bool? site = dust2 ? Dust2.Bombsite(pos) : null;
        bool siteWatch = !huntTravel && studio.Allows("Watch") && site.HasValue && pawn.TeamNum == 3 && !planted && !danger && !caution.HasValue &&
            !sprint && speed < (state.GuardView || state.Action == Shoulder ? 85 : 40) && grounded && !rotationTravel &&
            !bot.IsOpeningDoor && !bot.EyeAnglesUnderPathFinderControl && assignment?.Assist != true &&
            assignment?.GuardDropped != true && assignment?.PickupBomb != true &&
            (state.Action == Shoulder || now-state.LastMoving>=0.35f);
        if (state.GuardView && !siteWatch)
        {
            StopView(slot,state,bot);
            state.GuardFocus=null;
            state.View=ReadView(pawn);
            state.Velocity=Vector2.Zero;
        }
        if (siteWatch)
        {
            bool obscured = state.GuardFocus.HasValue && !VisibleHead(state.GuardFocus.Value);
            if (obscured && state.GuardInvalidSince == 0) state.GuardInvalidSince=now;
            if (!obscured) state.GuardInvalidSince=0;
            if (state.NextWatch <= now || state.GuardInvalidSince>0 && now-state.GuardInvalidSince>=0.24f)
            {
                state.WatchLong = state.NextWatch == 0 ? slot % 2 == 0 : !state.WatchLong;
                state.NextWatch = now + 2.8f + Random.Shared.NextSingle() * 1.9f;
                state.GuardFocus = Dust2.GuardWatch(site!.Value,state.WatchLong,VisibleHead);
                state.GuardInvalidSince=0;
                if (!state.GuardFocus.HasValue) state.NextWatch=now+0.65f;
            }
            holdFocus = state.GuardFocus;
            if (!holdFocus.HasValue)
            {
                StopView(slot,state,bot);
                state.GuardView=false;
            }
            siteWatch = holdFocus.HasValue;
        }
        if (!holdFocus.HasValue && !danger && !sprint && speed < 28 && grounded && !pawn.IsScoped &&
            !bot.EyeAnglesUnderPathFinderControl && approach is { } watchPoint &&
            Vector3.DistanceSquared(eye, watchPoint) is > 100f * 100f and < 1300f * 1300f &&
            PlausiblePreAim(pawn, Aim.Toward(watchPoint - eye)) && VisibleHead(watchPoint))
            holdFocus = watchPoint;
        // Let navigation keep its heading on a safe run. A stationary, clear
        // entrance hold has priority only after arrival at the assigned point.
        if ((sprint || rotationTravel || openTravel) && !danger && !caution.HasValue &&
            (!route.Draw || speed < 45) && !state.OpeningWaiting && !state.OpeningQuiet)
        {
            StopView(slot,state,bot);
            StopActions(slot,state);
            state.Corner=null;
            state.View=ReadView(pawn);
            state.Velocity=Vector2.Zero;
            return;
        }
        if (state.ViewToken <= 0)
        {
            Aim actual = ReadView(pawn);
            if (state.View.OffsetTo(actual).Length()>12f) state.Velocity=Vector2.Zero;
            state.View=actual;
        }
        Vector3 headLine = new(0, 0, 62);
        Vector3? focus = (nearby ?? noise ?? caution) + headLine ?? (siteWatch ? holdFocus : orderFocus)
            ?? sniperFocus ?? holdFocus ?? shortFocus ?? route.Focus;
        if (!starting && (!state.OpeningWaiting || state.Action == Shoulder) && UpdateActions(slot, state, bot, eye, VisibleHead, now,
            danger || (followingSteps && state.Action == Shoulder), route, grounded))
            return;
        bool walking = studio.Allows("Walk") && (quietEntry || state.OpeningQuiet || approachingSite) && grounded && !followingSteps && !danger;
        if (walking) Walk(slot, state, now);
        else if (followingSteps) StopWalking(slot, state);

        if ((shortFocus.HasValue || huntTravel || guidedOrder || sniperFocus.HasValue || holdFocus.HasValue || caution.HasValue || nearby.HasValue) &&
            focus is { } intended && !starting &&
            !bot.IsOpeningDoor && !BlockedBySmoke(eye, intended))
        {
            if (TraceTo(intended) < 0.98f)
            {
                var edge = Corners.Find(eye, Aim.Toward(intended - eye).Yaw, TraceTo);
                if (edge.HasValue) intended = edge.Value;
                else intended = eye;
            }
            Aim goal = Aim.Toward(intended - eye);
            if (intended != eye && VisibleHead(intended) && (danger || speed < 90 || Routes.Ahead(pos,movement,intended,1800)) &&
                (PlausiblePreAim(pawn, goal) || siteWatch && ReadView(pawn).OffsetTo(goal).Length() < 105f))
            {
                if (shortFocus.HasValue && state.LastShortCheck != shortFocus)
                {
                    state.LastShortCheck = shortFocus;
                    shortChecks++;
                    if (!sprint && studio.Peeks && studio.Allows("Peek") && state.JumpReportAt == 0 && quietEntry && canTravel && speed < 145f && !bot.EyeAnglesUnderPathFinderControl &&
                        TraceTo(intended) >= 0.9f)
                        StartPeek(slot, state, pawn, eye, intended, movement, now, TraceTo, deliberate: true);
                }
                if (assignment is { Rotation: true, CheckedEntry: false } && orderFocus.HasValue &&
                    studio.Peeks && studio.Allows("Peek") && state.JumpReportAt == 0 && !rotationTravel && !danger && grounded && canTravel && !pawn.IsScoped &&
                    (!assignment.Retake || timeLeft > 12) && TraceTo(intended) >= 0.98f &&
                    !bot.EyeAnglesUnderPathFinderControl)
                {
                    StartPeek(slot, state, pawn, eye, intended, movement, now, TraceTo, deliberate: true);
                    assignment.CheckedEntry = state.Action == Peek;
                }
                if (studio.Peeks && studio.Allows("Shoulder") && state.JumpReportAt == 0 && grounded && speed < 28f && !danger && !followingSteps && !bot.EyeAnglesUnderPathFinderControl &&
                    (holdFocus.HasValue || shortFocus.HasValue || orderFocus.HasValue) &&
                    ReadView(pawn).OffsetTo(goal).Length() <= 14f)
                    StartShoulder(slot, state, eye, intended, now, TraceTo, Learned(pawn));
                if (AimAtExit(slot,state,pawn,bot,pos,movement,eye,intended,weapon,now,dt,VisibleHead))
                {
                    state.GuardView = siteWatch;
                    return;
                }
            }
        }
        bool canCheck = studio.Allows("Corner") && !starting && !rotationTravel && canTravel && !bot.IsEnemyVisible && !bot.IsAttacking && !rotate &&
            !bot.EyeAnglesUnderPathFinderControl && focus.HasValue &&
            Routes.Ahead(pos, movement, focus.Value, 900) && !BlockedBySmoke(eye, focus.Value);
        if (!canCheck || now >= state.CornerUntil) state.Corner = null;
        if (canCheck && state.Corner == null && now >= state.NextScan)
        {
            state.NextScan = now + 0.22f;
            float heading = Aim.Toward(focus!.Value - pos).Yaw;
            var candidate = Corners.Find(eye, heading, TraceTo);
            if (candidate is { } edge && VisibleHead(edge) &&
                PlausiblePreAim(pawn, Aim.Toward(edge - eye)))
            {
                state.Corner = edge;
                state.CornerUntil = now + 0.8f;
                state.NextScan = state.CornerUntil + 0.18f;
                corners++;
                if (!sprint && studio.Peeks && studio.Allows("Peek") && state.JumpReportAt == 0 && !route.Hurry && route.Draw && !danger)
                    StartPeek(slot, state, pawn, eye, edge, movement, now, TraceTo);
                if (studio.Allows("Walk") && !sprint && !followingSteps && !route.Hurry && danger && weapon.VData?.GearSlot != gear_slot_t.GEAR_SLOT_KNIFE)
                {
                    Walk(slot, state, now);
                }
            }
        }
        if (state.Corner is { } corner)
        {
            corner.Z = origin.Z + 62f;
            Aim goal = Aim.Toward(corner - eye);
            if (PlausiblePreAim(pawn, goal) && Vector3.Dot(corner - eye, movement) > 0 &&
                VisibleHead(corner))
            {
                if (AimAtExit(slot,state,pawn,bot,pos,movement,eye,corner,weapon,now,dt,VisibleHead)) return;
            }
            state.Corner = null;
        }
        if (!walking) StopWalking(slot, state);
        if (state.ViewToken>0) state.NextViewControl=now+0.22f;
        StopView(slot,state,bot);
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

    private void Engage(int slot, State state, CCSPlayerPawn pawn, CCSBot bot, nint enemy, Vector3 delta,
        float now, float dt, float speed, CCSWeaponBase weapon)
    {
        Aim goal = Aim.Toward(delta);
        if (state.Enemy != enemy || state.Firearm != weapon.Handle)
        {
            StopFiring(slot, state);
            state.Firearm = weapon.Handle;
            state.AutomaticFirearm = weapon.VData?.IsFullAuto == true;
            state.Spray = state.AutomaticFirearm && Random.Shared.Next(100) < studio.Value("SprayChance");
            if (state.ViewToken <= 0) state.View = ReadView(pawn);
            state.Enemy = enemy;
            state.ReactUntil = now + Seconds("ReactionTime") * (0.9f + Random.Shared.NextSingle() * 0.22f);
            state.FireReadyAt = state.NextShot = 0;
            float error = (1f - Ratio("AimPrecision")) * 1.8f;
            state.AimBias = new Vector2(Random.Shared.NextSingle() * 2f - 1f,
                Random.Shared.NextSingle() * 2f - 1f) * error;
            state.Corner = null;
            state.Velocity = Vector2.Zero;
            contacts++;
        }
        goal = new Aim(Math.Clamp(goal.Pitch + state.AimBias.X, -89f, 89f), Aim.Wrap(goal.Yaw + state.AimBias.Y));
        StopWalking(slot, state);
        bool reacting = now < state.ReactUntil;
        var habit = studio.Allows("GunHabit") ? Learned(pawn) : null;
        if (!reacting) state.View = habit is { Turns: >= 32 }
            ? state.View.Advance(goal, dt, false, ref state.Velocity, habit.TurnSpeed, studio.Value("AimAcceleration"))
            : SmoothAim(state, goal, dt, false);
        float tolerance = Math.Clamp(240f / MathF.Max(1f, delta.Length()), 0.55f, 3f);
        bool braking = habit is { Shots: >= 4 } && speed > habit.ShotSpeed + 35 && now < state.ReactUntil + 0.42f;
        if (braking && habit!.ShotSpeed < 70 && state.BrakeToken <= 0)
            state.BrakeToken = controller!.StartUsercmdMovement(slot, 0, 0);
        if (!braking && now >= state.MoveShotUntil) StopBrake(slot, state);
        if (habit is { Shots: >= 4, ShotSpeed: > 105 } && !reacting && now >= state.NextMoveShot &&
            speed < 65 && state.BrakeToken <= 0 && !pawn.IsScoped && !bot.IsOpeningDoor &&
            pawn.GroundEntity?.IsValid == true && pawn.AbsOrigin is { } origin && ReadView(pawn).OffsetTo(goal).Length() < 12)
        {
            state.NextMoveShot = now + 1.2f;
            float yaw = goal.Yaw * MathF.PI / 180;
            var eye = new Vector(origin.X,origin.Y,origin.Z + pawn.ViewOffset.Z);
            float sign = Random.Shared.Next(2) == 0 ? -1 : 1;
            var end = new Vector(eye.X - sign * 80 * MathF.Sin(yaw), eye.Y + sign * 80 * MathF.Cos(yaw), eye.Z);
            if (Trace.TraceEndShape(eye,end,pawn,World).Fraction >= 0.98f)
            {
                state.BrakeToken = controller!.StartUsercmdMovement(slot,0,sign * Math.Clamp(habit.ShotSpeed / 250, 0.35f, 1));
                state.MoveShotUntil = now + 0.22f;
            }
        }
        // Keep the uncorrected aim for tracking. Apply the weapon's current kick only to the outgoing view.
        Aim tracking = state.View;
        if (studio.Allows("Recoil") && state.SprayShots > 0 && pawn.AimPunchServices is { } punch)
            state.View = Compensate(tracking, punch.PredictableBaseAngle, weapon.FlRecoilIndex);
        if (!bot.IsOpeningDoor && !bot.EyeAnglesUnderPathFinderControl && now >= state.NextViewControl &&
            DriveView(slot,state,bot))
        {
            state.View = tracking;
            bool ready = !braking && ReadyToFire(state, ReadView(pawn).OffsetTo(goal).Length(), tolerance, now);
            ControlFire(slot,state,weapon,ready,now);
        }
        else
        {
            StopFiring(slot,state);
            SetFireBlock(slot,state,false);
            StopBrake(slot,state);
            StopView(slot, state, bot);
            if (bot.EyeAnglesUnderPathFinderControl || bot.IsOpeningDoor) state.NextViewControl=now+0.18f;
            state.View=ReadView(pawn);
            state.Velocity=Vector2.Zero;
        }
    }

    private bool PlausiblePreAim(CCSPlayerPawn pawn, Aim goal) =>
        goal.Pitch is > -32f and < 30f && ReadView(pawn).OffsetTo(goal).Length() < studio.Value("PreAimCone");

    private static void SetNativeView(CCSBot bot, Aim view)
    {
        bot.LookPitch = view.Pitch;
        bot.LookYaw = view.Yaw;
        bot.LookPitchVel = bot.LookYawVel = 0;
    }

    private bool DriveView(int slot,State state,CCSBot bot)
    {
        if (!SetViewToken(slot,state))
        {
            state.NextViewControl=Server.CurrentTime+0.18f;
            if (++failures==1) Logger.LogWarning("[BotCrosshair] BotController could not maintain a view token.");
            return false;
        }
        // The view token already suppresses the engine's own view updates.
        // Synchronize its heading without repeatedly clearing its velocities.
        bot.LookPitch=state.View.Pitch;
        bot.LookYaw=state.View.Yaw;
        return true;
    }

    private bool AssistView(int slot,State state,CCSPlayerPawn pawn,CCSBot bot,Aim goal,float now,float dt)
    {
        if (bot.EyeAnglesUnderPathFinderControl || bot.IsOpeningDoor)
        {
            StopView(slot,state,bot);
            state.NextViewControl=now+0.18f;
            return false;
        }
        if (now<state.NextViewControl) return false;
        if (state.ViewToken<=0)
        {
            state.View=ReadView(pawn);
            state.Velocity=Vector2.Zero;
        }
        state.View=SmoothAim(state,goal,dt,true);
        return DriveView(slot,state,bot);
    }

    private void StopView(int slot, State state, CCSBot bot)
    {
        state.GuardView = false;
        state.PreAimGoal=null;
        if (state.ViewToken <= 0) return;
        if (!bot.EyeAnglesUnderPathFinderControl && !bot.IsOpeningDoor && !bot.IsEnemyVisible &&
            !bot.IsAttacking && !bot.IsAimingAtEnemy) SetNativeView(bot,state.View);
        controller!.StopViewControl(slot, state.ViewToken);
        state.ViewToken = 0;
    }

    private void EquipKnife(int slot, State state, CCSPlayerPawn pawn, float now)
    {
        if (state.KnifeToken > 0 || now < state.NextKnife || KeepGunAfterKill(slot,pawn,now) ||
            controller!.GetWeaponLock(slot) != LockTarget.None)
            return;
        state.NextKnife = now + 1f;
        if (FindGun(pawn) == 0) return;
        // The upstream gun re-equip timer runs every second. Use an owned slot
        // token to keep it from repeatedly interrupting a safe knife run.
        state.KnifeToken = controller.AcquireLock(slot, LockTarget.Slot3);
        if (state.KnifeToken > 0)
        {
            knives++;
            if (!frozen && studio.Allows("Inspect") && studio.Inspect && Random.Shared.Next(3) == 0)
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

    private bool Draw(int slot, State state, CCSPlayerPawn pawn, CCSWeaponBase weapon, float now)
    {
        state.InspectAt = 0;
        if (state.KnifeToken > 0)
        {
            UnlockKnife(slot, state);
            state.NextKnife = now + 1.5f;
            state.NextDraw = 0;
        }
        if (weapon.VData?.GearSlot != gear_slot_t.GEAR_SLOT_KNIFE || now < state.NextDraw ||
            controller!.GetWeaponLock(slot) != LockTarget.None) return false;
        state.NextDraw = now + 0.25f;
        int def = FindGun(pawn);
        if (def <= 0 || !controller.SwitchBotWeapon(slot, def)) return false;
        draws++;
        return true;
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

    private void StopTravelRun(int slot, State state)
    {
        if (state.TravelRun > 0) controller!.CancelUsercmdSuppression(slot, state.TravelRun);
        state.TravelRun = 0;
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

    private bool SetViewToken(int slot,State state)
    {
        if (state.ViewToken > 0 && controller!.UpdateViewControl(slot, state.ViewToken, state.View.Pitch, state.View.Yaw))
            return true;
        if (state.ViewToken > 0) controller!.StopViewControl(slot,state.ViewToken);
        state.ViewToken = controller!.StartViewControl(slot, state.View.Pitch, state.View.Yaw);
        if (state.ViewToken <= 0) state.ViewToken=0;
        return state.ViewToken>0;
    }

    private void ApplyView(int slot, State state)
    {
        if (SetViewToken(slot,state)) return;
        Release(slot);
        if (++failures == 1) Logger.LogWarning("[BotCrosshair] BotController could not start view control. Check bc_status.");
    }
}
