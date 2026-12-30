using System;
using System.Numerics;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using BotCrosshair;
using BotStudio;

internal static class RouteChecks
{
    private static void Expect(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException(name);
        Console.WriteLine("PASS " + name);
    }

    // Inspect the shipped reader without loading the server's native runtime. These getters
    // feed the unsupported CEconItemAttribute vector path seen on CounterStrikeSharp 381.
    private static void CheckKnifeReader(string dll)
    {
        using var stream = File.OpenRead(dll);
        using var pe = new PEReader(stream);
        var metadata = pe.GetMetadataReader();
        void RejectCalls(string method, params string[] forbidden)
        {
            var body = metadata.MethodDefinitions.Select(metadata.GetMethodDefinition)
                .Single(m => metadata.GetString(m.Name) == method);
            var il = pe.GetMethodBody(body.RelativeVirtualAddress).GetILBytes()!;
            foreach (var handle in metadata.MemberReferences)
            {
                string name = metadata.GetString(metadata.GetMemberReference(handle).Name);
                if (!forbidden.Contains(name)) continue;
                int token = MetadataTokens.GetToken(handle);
                for (int i = 0; i + 4 < il.Length; i++)
                    if (il[i] is 0x28 or 0x6f && BitConverter.ToInt32(il, i + 1) == token)
                        throw new InvalidOperationException($"{method} calls unsupported runtime API {name}");
            }
            Expect(true, method + " avoids the runtime calls that failed on the local server");
        }
        RejectCalls("DonorAppearance", "get_AttributeList", "get_NetworkedDynamicAttributes");
        RejectCalls("SpawnKnife", "DispatchSpawn");
    }

    public static void Main(string[] args)
    {
        var tSpawns = new OpeningSpawn[]
        {
            new(1, new(-1141, -808, 117)),
            new(2, new(-696, -807, 117)),
            new(3, new(-761, -836, 117)),
            new(4, new(-858, -738, 117)),
            new(5, new(-657, -756, 120))
        };
        var defaultPlan = DustOpenings.Assign(2, DustPlan.Default, tSpawns);
        Expect(defaultPlan.Count == 5 &&
            defaultPlan.Values.Count(r => r.Name.Contains("A 大")) == 2 &&
            defaultPlan.Values.Count(r => r.Name.Contains("B 洞")) == 2 &&
            defaultPlan.Values.Count(r => r.Name.Contains("中")) == 1,
            "Dust II T default: two Long, two B tunnel and one Mid role");
        Expect(defaultPlan[5].Name == "抢 A 大" && defaultPlan[2].Name == "跟 A 大" &&
            defaultPlan[1].Name == "摸 B 洞" && defaultPlan[4].Name == "B 洞跟进" && defaultPlan[3].Name == "控中路",
            "Dust II T roles follow each spawn's side instead of selecting the same player for every role");
        var longPlan = DustOpenings.Assign(2, DustPlan.Long, tSpawns);
        Expect(longPlan.Values.Count(r => r.Name.Contains("A 大")) == 4 && longPlan[3].Name == "控中路",
            "Dust II T Long pressure sends four to A Long and leaves the middle spawn on Mid");
        var ctSpawns = new OpeningSpawn[]
        {
            new(1, new(351, 2353, -120)), new(2, new(334, 2434, -120)),
            new(3, new(258, 2481, -121)), new(4, new(182, 2439, -121)),
            new(5, new(160, 2370, -120))
        };
        var defense = DustOpenings.Assign(3, DustPlan.Default, ctSpawns);
        Expect(defense.Count == 5 && defense.Values.Count(r => r.Name.Contains("A 大")) == 2 &&
            defense.Values.Count(r => r.Name.Contains("B")) == 2 && defense.Values.Count(r => r.Name.Contains("中")) == 1,
            "Dust II CT default: two A Long, two B and one Mid");
        Expect(defense[1].Name == "抢 A 大" && defense[2].Name == "补 A 大" && defense[3].Name == "看中门" &&
            defense[4].Name == "守 B 门补防" && defense[5].Name == "守 B",
            "Dust II CT maps each of the five actual spawn positions to its own station");
        var sixSpawns = ctSpawns.Append(new OpeningSpawn(6, new(421, 2288, -119))).ToArray();
        var sixDefense = DustOpenings.Assign(3, DustPlan.Default, sixSpawns.Take(5), humanSpawn: new(421,2288,-119));
        Expect(sixDefense.Count == 5 &&
            sixDefense.Values.Count(r => r.Name.Contains("A 大")) == 2 &&
            sixDefense.Values.Count(r => r.Name.Contains("B")) == 2 && sixDefense.Values.Count(r => r.Name.Contains("中")) == 1,
            "With a sixth A-side human, five CT bots still cover the remaining 3-Long/2-B/1-Mid slots");
        var tHumanLong = DustOpenings.Assign(2, DustPlan.Long, tSpawns.Where(spawn => spawn.Slot != 1),
            humanSpawn: tSpawns[0].Position);
        Expect(tHumanLong.Count == 4 && tHumanLong.Values.All(role => role.Name.Contains("A 大")),
            "A human on the B side still lets four bots take the four-part A Long attack");
        var longDefense = DustOpenings.Assign(3, DustPlan.Long, ctSpawns);
        Expect(longDefense.Values.Count(r => r.Name.Contains("A 大")) == 3 && longDefense.Values.Count(r => r.Name.Contains("B")) == 1 &&
            longDefense.Values.Count(r => r.Name.Contains("中")) == 1,
            "Dust II CT Long shifts one B-side bot onto A Long while keeping a middle watcher");
        Expect(DustOpenings.Assign(3, DustPlan.Default, new[] { ctSpawns[4] })[5].Name == "守 B",
            "A lone CT near B gets the B opening");
        var delayed = DustOpenings.Assign(2, DustPlan.DelayedLong, tSpawns);
        Expect(delayed.Values.Any(role => role.Name.Contains("第二时间") && role.Pause > 2f && role.Second.HasValue),
            "Delayed Long reserves a covered wait before taking doors");
        var split = DustOpenings.Assign(2, DustPlan.MidToB, tSpawns);
        Expect(split.Count == 5 && split.Values.Select(role => role.Target).Distinct().Count() == 5 &&
            split.Values.Any(role => role.Name == "B 洞跟进") &&
            split.Values.Count(role => role.Name.Contains("中")) == 2,
            "Mid-to-B sends two from Mid and two from B tunnel, all to separate destinations");
        var rush = DustOpenings.Assign(2, DustPlan.BRush, tSpawns);
        Expect(rush.Count == 5 && rush.Values.All(role => role.Name.StartsWith("冲 B 洞")) && rush.Values.Any(role => role.Call != null),
            "Low-economy B rush sends the entire lineup, led by the closest spawn");
        var holdPlan = DustOpenings.Assign(2, DustPlan.Conservative, tSpawns, hold: 4.5f);
        Expect(holdPlan.Count == 5 && holdPlan.Values.All(role => role.Pause == 4.5f) &&
            holdPlan.Values.Count(role => role.HoldFocus.HasValue) >= 3,
            "Conservative openers hold separate known angles for the configured time");
        var random = new Random(53);
        var selected = new HashSet<DustPlan>();
        for (int i = 0; i < 150; i++)
            selected.Add(DustOpenings.Pick(2, 5, true, 50, 70, DustPlan.Long, DustPlan.Default, random));
        Expect(!selected.Contains(DustPlan.Long) && selected.Contains(DustPlan.BRush) &&
            selected.Contains(DustPlan.Conservative), "Tactics avoid the previous plan and use the eco and conservative options");
        for (int i = 0; i < 150; i++)
            selected.Add(DustOpenings.Pick(3, 5, true, 50, 70, DustPlan.Long, DustPlan.Default, random));
        Expect(Enumerable.Range(0, 80).All(_ => DustOpenings.Pick(3, 5, true, 100, 100, null, null, random) != DustPlan.BRush) &&
            Enumerable.Range(0, 80).All(_ => DustOpenings.Pick(2, 5, false, 100, 100, null, null, random) != DustPlan.BRush),
            "B rush weighting requires both the T side and low team economy");
        foreach (var plan in Enum.GetValues<DustPlan>())
        {
            var roles = DustOpenings.Assign(2, plan, tSpawns).Values;
            Expect(roles.Select(r => r.Target).Distinct().Count() == 5, $"T {plan} five distinct destinations");
            roles = DustOpenings.Assign(3, plan, ctSpawns).Values;
            Expect(roles.Select(r => r.Target).Distinct().Count() == 5, $"CT {plan} five distinct destinations");
        }        Vector3 droppedBomb = new(-450, 900, -60);
        var bombCandidates = new[]
        {
            new BombResponder(1, new(-400, 860, -60), true, true),
            new BombResponder(2, new(-500, 980, -60), true, false),
            new BombResponder(3, new(-450, 910, -60), false, false)
        };
        Expect(Dust2.PickBombRetriever(bombCandidates, droppedBomb) == 2,
            "Dropped C4: nearest calm available T retrieves while busy or unavailable bots do not take priority");
        Expect(Dust2.PickBombRetriever(bombCandidates.Where(c => c.Slot != 2), droppedBomb) == 1,
            "Dropped C4: if every possible retriever is fighting, the closest one is still assigned");
        var guardCandidates = new[]
        {
            new BombResponder(4, droppedBomb + new Vector3(120, 0, 0), true, false),
            new BombResponder(5, droppedBomb + new Vector3(-180, 80, 0), true, false),
            new BombResponder(6, droppedBomb + new Vector3(0, 1500, 0), true, false)
        };
        Expect(Dust2.PickBombGuards(guardCandidates, droppedBomb).SequenceEqual(new[] { 4, 5 }),
            "Dropped C4: two nearby CTs respond while a distant site anchor stays on their post");
        Expect(Dust2.PickBombGuards(guardCandidates, droppedBomb, alreadyAssigned: 1).SequenceEqual(new[] { 4 }) &&
            Dust2.PickBombGuards(guardCandidates, droppedBomb, alreadyAssigned: 2).Length == 0,
            "Dropped C4: only one helper is called beyond the first guard and no more than two respond");
        Vector3 farBomb = new(1600, -400, 0);
        Expect(Dust2.PickBombRetriever(bombCandidates, farBomb) == 1 &&
            Dust2.PickBombGuards(guardCandidates, farBomb).Length == 0,
            "Dropped C4: remote or unreachable drops remain for native AI when nobody is close enough for a guard task");        Expect(!DustOpenings.QuietApproach(0.4f, true, 100) && !DustOpenings.QuietApproach(6, false, 100) &&
            DustOpenings.QuietApproach(6, true, 100), "Quiet entry only on the final approach after rollout");
        var warnings = new Reports();
        warnings.Warn(3, new(320, 320, 0), 5, false);
        Expect(warnings.Caution(3, new(260, 260, 0), 6).HasValue && warnings.Caution(2, new(260, 260, 0), 6) == null &&
            warnings.Caution(3, new(260, 260, 0), 8) == null && warnings.NextCall(3, 6) == null, "Approximate sound stays local and expires without a sighting");
        Vector3 deathLocation = new(-490, 1000, -60);
        warnings.Warn(2, deathLocation, 11, true);
        Expect(warnings.Caution(2, deathLocation, 14).HasValue && warnings.Caution(2, deathLocation, 16) == null &&
            warnings.LongCount(2, 12) == 0, "Friendly death memory cannot identify an enemy");
        Expect(defaultPlan.Values.Where(r => r.Name.Contains("B 洞")).All(r => r.Entry == DustOpenings.UpperTunnelEntry) &&
            rush.Values.All(r => r.Entry == DustOpenings.UpperTunnelEntry),
            "Default B and eco B have an upper-tunnel entry before the site");
        Expect(defaultPlan.Values.Single(r => r.Name == "控中路").Entry == DustOpenings.OutsideMid &&
            !DustOpenings.AwpSpawn(tSpawns[0].Position), "Mid approaches from outside; the far rear spawn cannot take the suicide AWP route");
        Expect(defense.Values.Where(r => r.Name.Contains("B")).All(r => r.Entry == DustOpenings.CtRamp), "Both B defenders enter from CT ramp");
        Expect(Enumerable.Range(0, 500).All(_ => DustOpenings.Pick(2, 5, true, 90, 100, DustPlan.BRush, null, random)
            is not (DustPlan.BRush or DustPlan.MidToB)), "Rush B cannot be followed by another B execute");
        var sightings = new Reports();
        sightings.Observe(3, 8, new(-1730, 1500, 36), 16);
        sightings.Observe(3, 9, new(-1800, 1510, 36), 17);
        Expect(Dust2.PressuredSite(0, false, sightings.SiteSightings(false, 18, out var inside), inside) == false,
            "Two B tunnel contacts trigger support without grenades");
        Expect(Dust2.PressuredSite(0, false, sightings.SiteSightings(false, 21, out inside), inside) == null &&
            Dust2.PressuredSite(2, false, 2, false) == null, "Expired and conflicting contacts do not rotate defenders");
        Expect(Dust2.PressuredSite(0, false, 1, true) == false && Dust2.PressuredSite(0, false, 1, false) == null,
            "One on-site contact distinguishes a breach from one enemy outside");
        Expect(!Dust2.AtRetakeEntry(new(425,2222,99), new(-2010,2120,4)) &&
            Dust2.AtRetakeEntry(new(-1920,2208,4), new(-2010,2120,4)), "Distant CT rotates to B and yields at the site");
        var aFire = new Reports();
        aFire.HeardAttack(21, new(1504, 576, -75), 4.9f);
        aFire.HeardAttack(21, new(1510, 580, -75), 5f);
        aFire.ObserveRadar(3, 21, new(1510, 580, -75), 5f);
        Expect(aFire.SitePressure(5) == null, "One A Long Pit shooter is counted once across gunshots and sightings");
        aFire.HeardAttack(22, new(811, 977, 3), 5f);
        Expect(aFire.SitePressure(5) == true && aFire.SitePressure(8.1f) == null,
            "A Doors and Pit reports support A and expire");
        aFire.HeardAttack(23, new(-2003, 1788, 33), 5f);
        aFire.HeardAttack(24, new(-1964, 1651, 36), 5f);
        Expect(aFire.SitePressure(5.5f) == null, "Opposite site pressure keeps defenders in place");
        var radar = new Reports();
        radar.ObserveRadar(3, 1, new(-1936, 2208, 3), 5);
        radar.ObserveRadar(3, 2, new(-1936, 2208, 3), 5);
        Expect(radar.SiteSightings(false, 5, out inside) == 2 && inside && radar.NextCall(3, 5.4f) == null,
            "Two human-spotted opponents inform CT rotations without fabricating a bot call");
        foreach (byte side in new byte[] { 2, 3 })
            foreach (var plan in Enum.GetValues<DustPlan>())
                for (int count = 1; count <= 10; count++)
                {
                    var spawns = Enumerable.Range(0, count).Select(i => new OpeningSpawn(i, new(i * 90, 0, 4)));
                    if (DustOpenings.Assign(side, plan, spawns, variation: random).Count != count)
                        throw new InvalidOperationException($"Unassigned bot: {side} {plan} {count}");
                }
        Expect(true, "Both teams assign every slot across six plans and one to ten bots");
        var execute = DustOpenings.Assign(2, DustPlan.SplitA, tSpawns);
        int rearFlash = execute.Single(pair => pair.Value.Name == "A 小").Key;
        int rearFire = execute.Single(pair => pair.Value.Name == "跟 A 小").Key;
        DustOpenings.AssignLongUtility(execute, 2, (slot, def) => (slot, def) is var (s, d) &&
            (s == rearFlash && d == 43 || s == rearFire && d == 44));
        Expect(execute[rearFlash].Grenade == 43 && execute[rearFire].Grenade == 44 &&
            execute.Values.Any(role => role.Name == "抢 A 大") && execute.Values.Count(role => role.Name.Contains("A 小")) == 0,
            "Rear players can take a flash or fire support while both Long entries advance");
        var trio = DustOpenings.Assign(3, DustPlan.Long, ctSpawns.Take(3));
        DustOpenings.AssignLongUtility(trio, 3, (_, def) => def == 43);
        Expect(trio.Values.Count(r => r.Grenade == 43) == 1 && trio.Values.Any(r => r.Name == "补 A 大"),
            "Three bots can run the entry, trade and flash without a fourth spawn");
        Expect(Enumerable.Range(0, 32).Select(_ => DustOpenings.Assign(3, DustPlan.Long, ctSpawns,
            variation: random)[1].Target).Distinct().Count() == 2, "CT Long alternates corner and pit setups");
        Expect(Dust2.SiteWatch(true, _ => false) == null && Dust2.SiteWatch(true, p => p.Y > 2000)?.X == 1070 &&
            Dust2.SiteWatch(false, _ => true)?.Z == 161, "A guard only selects visible entrance head lines");
        if (args.Length > 0) CheckKnifeReader(args[0]);
        var drops = new RoundKnifeDrops();
        int spawned = 0;
        bool Spawn() { spawned++; return true; }
        for (uint donor = 1; donor <= 4; donor++)
            for (int attempt = 0; attempt < 5; attempt++)
                for (uint friend = 1; friend <= 5; friend++)
                    drops.Place(donor, friend, Spawn);
        Expect(spawned == 16 && drops.Count == 16 && !drops.Has(1, 1) && drops.Has(2, 1),
            "All four bots deliver once to each other teammate across five timer retries");
        Expect(Enumerable.Range(1, 4).All(i => drops.Has((uint)i, 5)), "The fifth player receives every donor's knife");
        var rear = Dust2.SoundDirection(Vector3.Zero, new(-300, 12, 7));
        Expect(rear.X < -0.99f && Math.Abs(rear.Y) < 0.001f && rear.Z == 0, "Audible footsteps behind a listener resolve to a broad rear bearing");
        Expect(Dust2.SoundRange(false, false, true) < Dust2.SoundRange(false, false, false)
            && Dust2.SoundRange(true, true, false) < Dust2.SoundRange(true, false, false), "Walls attenuate steps and a suppressor shortens gunshot range");
        Expect(Dust2.Bombsite(new(-1712,2303,3)) == false &&
            Dust2.Bombsite(new(750,2400,100)) == true &&
            Dust2.Bombsite(new(-440,1000,-62)) == null, "Site-loss rotations use the death site independently of enemy count");
        drops.Clear();
        var fromA = new Vector3(430,2220,99);
        var bBomb = new Vector3(-1712,2303,3);
        Expect(Dust2.RetakeLane(false,fromA,bBomb,0,34) == null, "First defender takes fastest native route");
        Expect(Dust2.RetakeLane(false,fromA,bBomb,1,34)?.Name == "B 窗", "Second defender can split at B window");
        Expect(Dust2.RetakeLane(false,fromA,bBomb,1,10) == null &&
            Dust2.RetakeLane(false,new(-1700,2200,4),bBomb,1,30) == null, "Late or nearby defender avoids a detour");
        Expect(Dust2.Guard(false,0).Lane != Dust2.Guard(false,1).Lane &&
            Dust2.Bombsite(Dust2.Guard(false,1).Position) == false, "B site attackers hold different entrances after the plant");
        Expect(!drops.Place(1, 2, () => false) && drops.Count == 0 && drops.Place(1, 2, Spawn),
            "Failed creation can retry, and delivery resets the next round");
        var oldSettings = new StudioSettings();
        string settingsPath = Path.GetTempFileName();
        try
        {
            File.WriteAllText(settingsPath, "{}");
            var migrated = StudioSettings.Load(settingsPath);
            Expect(!migrated.LocalPlayerSkins && migrated.LocalPlayer.Knife == 0, "Older profiles keep host skins off");
            migrated.LocalPlayerSkins = true;
            migrated.LocalPlayer.Knife = 515;
            StudioSettings.SaveFile(settingsPath, StudioSettings.Serialize(migrated));
            var saved = StudioSettings.Load(settingsPath);
            Expect(saved.LocalPlayerSkins && saved.LocalPlayer.Knife == 515 && saved.LocalPlayer.KnifePaint == 0 &&
                saved.Defaults.Knife == 0, "Host knife and random finish persist independently of bot settings");
            saved.LocalPlayer.AgentCT = Loadout.None;
            saved.LocalPlayer.Weapons["7"] = Loadout.None;
            saved.Defaults.DefaultWeapons = true;
            saved.Defaults.Weapons["7"] = 0;
            StudioSettings.SaveFile(settingsPath, StudioSettings.Serialize(saved));
            var reloaded = StudioSettings.Load(settingsPath);
            Expect(reloaded.LocalPlayer.AgentCT == Loadout.None && reloaded.LocalPlayer.AgentT == 0 &&
                reloaded.LocalPlayer.Weapons["7"] == Loadout.None && reloaded.Defaults.DefaultWeapons &&
                reloaded.Defaults.Weapons["7"] == 0, "Game defaults and random choices persist independently");
        }
        finally { File.Delete(settingsPath); }
        Expect(oldSettings.Value("ReactionTime") == 250 && oldSettings.Value("BurstRest") == 230, "Old settings acquire gentler defaults");
        oldSettings.Tuning["ReactionTime"] = 7000;
        Expect(oldSettings.Value("ReactionTime") == 650 && TuningCatalog.Display(TuningCatalog.Parameters.First(p =>
            p.Key == "AimFocusInitial"), 165) == "1.65°", "Parameter bounds and displayed aim units match runtime values");
        var callouts = new Reports();
        Vector3 mid = new(-440, 1000, -62);
        string? midName = Dust2.Callout(mid);
        callouts.Observe(2, 1, mid, 20, 1, midName);
        callouts.Observe(2, 1, mid, 20.1f, 2, midName);
        Expect(callouts.NextCall(2, 20.15f) == null, "Sightings collect briefly before chat");
        callouts.Observe(2, 2, mid, 20.2f, 2, midName);
        Expect(callouts.NextCall(2, 20.4f)?.Text == "中路两个。", "Two visible enemies, one duplicated sighting");
        Expect(callouts.NextCall(3, 20.4f) == null && callouts.NextCall(2, 21.3f) == null,
            "Contacts stay with the observing team and expire quickly");
        Vector3 sniper = new(-374, -105, 62);
        callouts.Observe(3, 3, sniper, 22, 4, Dust2.Callout(sniper), true);
        Expect(callouts.NextCall(3, 22.4f)?.Text == "暗道一个，左边有狙，过沙地小心。", "Known AWP uses a CT-side lane call");
        callouts.Observe(2, 4, new(1490, 540, -75), 23, 1, "A 大大坑");
        callouts.Forget(4);
        Expect(callouts.NextCall(2, 23.4f) == null, "Dead contacts cannot be called");
        Expect(Dust2.Callout(new(1490, 540, -75)) == "A 大大坑" &&
            Dust2.Callout(new(-430, 450, 4)) == "匪口", "Dust II pit and top middle calls");
        Vector3 shortLeft = new(300, 1480, 4);
        Vector3 northbound = new(0, 140, 0);
        Vector3 aSite = new(600, 2300, 100);
        var stairs = Dust2.ShortCheck(shortLeft, northbound, aSite);
        var upper = Dust2.ShortCheck(new(330, 1780, 86), northbound, aSite);
        Expect(stairs.HasValue && upper.HasValue && upper.Value.Z > stairs.Value.Z, "Short check uses the height of each exposure");
        Expect(Dust2.ShortCheck(new(350, 2140, -110), northbound, aSite) == null &&
            Dust2.ShortCheck(new(340, 1780, 85), -northbound, aSite) == null,
            "Short checks ignore the lower floor and reverse routes");
        Expect(!OpeningRoute.Reached(new(425, 2222, -98), new(425, 2222, 99)),
            "Moving under Short does not count as reaching its upper level");
        var aim = new Aim(0, 179);
        Vector2 turn = Vector2.Zero;
        var acrossWrap = new Aim(0, -179);
        aim = aim.Advance(acrossWrap, 1f / 64f, false, ref turn);
        Expect(turn.Y > 0 && Math.Abs(aim.OffsetTo(acrossWrap).Y) is > 0 and < 2,
            "Aim starts with a partial turn across the yaw boundary");
        var beforeFlick = new Aim(0, 0);
        turn = Vector2.Zero;
        var afterOneTick = beforeFlick.Advance(new Aim(0, 110), 1f / 64f, false, ref turn);
        var heldAngle = new Aim(2, 45);
        var microVelocity = Vector2.Zero;
        for (int tick = 0; tick < 64; tick++)
            heldAngle = heldAngle.Advance(new Aim(2,45+(tick%2==0?0.15f:-0.15f)),1f/64,true,ref microVelocity);
        Expect(heldAngle == new Aim(2,45), "A held preaim ignores sub-degree alternating target noise");
        Expect(afterOneTick.Yaw is > 0 and < 2, "A new enemy across the screen does not produce a one-tick snap");

        Vector3 east = new(220, 0, 0);
        Vector3 north = new(0, 220, 0);
        Vector3 longGoal = new(1300, 1150, 4);
        var opening = Routes.Decide(true, 2, new(0, -650, 106), east, longGoal, null, 0);
        Expect(!opening.Draw && opening.Focus == null, "T spawn travel");
        var preview = Routes.Decide(true, 2, new(450, 185, 2), north, longGoal, null, 0);
        Expect(!preview.Draw && preview.Focus.HasValue, "Knife pre-aim on the way to Long");
        var doors = Routes.Decide(true, 2, new(630, 460, 4), north, longGoal, null, 0);
        Expect(doors.Draw && doors.Focus.HasValue, "Draw before reaching Long doors");
        var ct = Routes.Decide(true, 3, new(1060, 2160, 0), east, longGoal, null, 0);
        Expect(ct.Draw && ct.Focus.HasValue, "CT ready on the A cross");
        var intel = new Reports();
        intel.Observe(3, 1, new(1250, 1030, 0), 10);
        intel.Observe(3, 1, new(1300, 1100, 0), 11);
        Expect(intel.LongCount(3, 11) == 1, "Repeated reports do not multiply enemies");
        intel.Observe(3, 2, new(1100, 910, 0), 11);
        Expect(intel.LongCount(2, 11) == 0, "No reports shared across teams");
        var rotate = Routes.Decide(true, 3, new(-950, 2220, 5), east, longGoal, null, intel.LongCount(3, 11));
        Expect(rotate.Hurry && !rotate.Draw && rotate.Focus == null, "B to A rotation bypasses irrelevant corners");
        Expect(intel.Nearby(3, new(-950, 2220, 5), 11) == null, "Remote sightings do not force local draw");
        var hold = Routes.Decide(true, 3, new(-950, 2220, 5), -east, new(-1650, 2300, 0), null, 2);
        Expect(hold.Draw && !hold.Hurry, "B defender is not reassigned to A");
        intel.Observe(3, 3, new(-600, 2100, -85), 12);
        Expect(intel.Nearby(3, new(-950, 2220, 5), 12).HasValue, "Nearby contact during rotation");
        intel.Forget(3);
        Expect(intel.Nearby(3, new(-950, 2220, 5), 12) == null, "Dead enemy removed");
        Expect(intel.LongCount(3, 18) == 0, "Old reports expire");
        Expect(Routes.SmokeBlocks(new(0, 0, 62), new(500, 0, 62), new(220, 0, 0)), "Smoke in sightline");
        Expect(!Routes.SmokeBlocks(new(0, 0, 62), new(500, 0, 62), new(220, 260, 0)), "Unrelated smoke");
        Expect(!Routes.Ahead(Vector3.Zero, east, new(-200, 0, 0), 500), "Ignore doors behind the bot");
        Expect(!Routes.Ahead(Vector3.Zero, east, new(200, 0, 220), 500), "Ignore unrelated floors");
        Expect(!Routes.Decide(false, 2, new(10, 20, 0), east, new(1500, 20, 0), null, 0).Draw,
            "Other maps: sustained travel toward a distant native goal");
        Expect(Routes.Decide(false, 2, new(10, 20, 0), east, new(250, 20, 0), null, 0).Draw,
            "Other maps: draw as the destination approaches");
        var edge = Corners.Find(new(0, 0, 62), 0, p => p.Y / p.X < 0.2f ? 160f / p.X : 1f);
        Expect(edge.HasValue && edge.Value.Y/edge.Value.X >= 0.2f && edge.Value.Y/edge.Value.X < 0.26f,
            "Keep the refined crosshair on the open side of the wall edge");
        Expect(Dust2.ClearHeadLine(new(0,0,64),new(500,0,64),_=>true) &&
            !Dust2.ClearHeadLine(new(0,0,64),new(500,0,64),_=>false) &&
            !Dust2.ClearHeadLine(new(0,0,64),new(30,0,64),_=>true) &&
            !Dust2.ClearHeadLine(new(0,0,64),new(100,0,350),_=>true),"Guard rejects walls, nearby objects and sky angles");
        Expect(Dust2.ClearExit(new(0,0,64),new(500,0,64),_=>true) &&
            !Dust2.ClearExit(new(0,0,64),new(500,0,64),p=>p.X<=500) &&
            !Dust2.ClearExit(new(0,0,64),new(500,0,64),p=>MathF.Abs(p.Y)<4),
            "Exit assistance rejects a wall immediately after the target and a sliver too narrow to peek through");
        Expect(DustOpenings.SpawnExit(2,new(-1050,-800,115)).X<-1500 &&
            DustOpenings.SpawnExit(2,new(-700,-800,115)).X>-600 &&
            DustOpenings.SpawnExit(3,new(160,2360,-120)).X<0 &&
            DustOpenings.SpawnExit(3,new(350,2350,-120)).X>900,
            "Spawn recovery uses both sides of the starting area for both teams");
        Expect(Dust2.AdvantageHuntTeam(5, 2, 60, false, 20) == 2 &&
            Dust2.AdvantageHuntTeam(2, 5, 60, false, 20) == 3 &&
            Dust2.AdvantageHuntTeam(3, 3, 60, false, 20) == null &&
            Dust2.AdvantageHuntTeam(5, 2, 60, true, 20) == null &&
            Dust2.AdvantageHuntTeam(5, 2, 9, false, 20) == null &&
            Dust2.AdvantageHuntTeam(5, 2, 60, false, 8) == null,
            "Player advantage selects the stronger side for a hunt only while the round is active and unplanted");
        Expect(Dust2.HuntCount(5, 2) == 3 && Dust2.HuntCount(4, 2) == 3 && Dust2.HuntCount(3, 2) == 2 &&
            Dust2.HuntCount(2, 1) == 1 && Dust2.HuntCount(5, 3) == 3 &&
            Dust2.HuntCount(3, 3) == 0 && Dust2.HuntCount(2, 4) == 0,
            "Advantage hunts assign one to three hunters without sending a lone player or overriding even fights");
        var huntKnown = new Vector3[] { new(1300, 1000, 20) };
        var huntArea = Dust2.PickHuntArea(new(600, 700, 0), huntKnown, Array.Empty<Vector3>());
        Expect(huntArea.Name == "A 大" && Vector3.DistanceSquared(huntArea.Position, huntKnown[0]) < 0.01f,
            "A recent enemy sighting becomes the first hunt destination");
        var huntNext = Dust2.PickHuntArea(new(600, 700, 0), huntKnown, new Vector3[] { huntArea.Position });
        Expect(Vector3.DistanceSquared(huntNext.Position, huntArea.Position) > 180f * 180f,
            "A second hunter chooses another map area instead of stacking on the first sighting");
        var huntIntel = new Reports();
        huntIntel.Observe(3, 41, new(1300, 1000, 20), 20);
        huntIntel.Observe(3, 42, new(-1900, 2200, 5), 7);
        var recentHunt = huntIntel.RecentPositions(3, 20, 12);
        Expect(recentHunt.Length == 1 && Vector3.DistanceSquared(recentHunt[0], new(1300, 1000, 20)) < 0.01f,
            "Hunt intelligence keeps only fresh opposing sightings");
        var newStudio = new StudioSettings();
        Expect(newStudio.Value("TauntChance") == 20 && newStudio.Allows("Hunt") && newStudio.Allows("Taunt"),
            "Existing settings migrate with a 20 percent taunt default and both new rules enabled");
        Expect(RoundEndRules.TauntSelected(20, 0) && RoundEndRules.TauntSelected(20, 19) &&
            !RoundEndRules.TauntSelected(20, 20) && !RoundEndRules.TauntSelected(0, 0) &&
            RoundEndRules.TauntSelected(100, 99),
            "Default taunt probability selects exactly twenty percent and respects disabled or full probability");
        var unrelated = Corners.Find(new(0, 0, 62), 0, p => p.Y / p.X < 0.85f ? 160f / p.X : 1f);
        Expect(!unrelated.HasValue, "Ignore unrelated side opening");
    }
}
