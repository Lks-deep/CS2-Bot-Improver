using System.Numerics;
using BotStudio;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Commands;
using CounterStrikeSharp.API.Modules.Utils;
using Microsoft.Extensions.Logging;
using Vector = CounterStrikeSharp.API.Modules.Utils.Vector;

namespace BotRandomizer;

// Built together with the pinned BotRandomizer sources. Reuse its catalog,
// lifetime management, item-view writer and per-slot state.
public sealed partial class BotRandomizerPlugin
{
    private StudioSettings studio = new();
    private DateTime settingsChanged;
    private readonly Dictionary<int, float> lastDrop = new();
    private readonly List<CHandle<CBaseEntity>> copies = new();
    private string SettingsFile => Path.GetFullPath(Path.Combine(ModuleDirectory, "../../data/BotCrosshair/studio.json"));

    private int giftRound;
    private readonly RoundKnifeDrops gifts = new();

    private bool giftWindow;
    private string giftStatus = "等待回合开始";

    private void RegisterStudio()
    {
        AddCommand("css_studioknife", "Request a knife from the teammate under your crosshair", RequestKnife);
        AddCommand("css_d", "Drop your knife appearance at each living teammate's feet", ShareMyKnife);
        AddCommandListener("say", ChatKnife);
        AddCommandListener("say_team", ChatKnife);
        RegisterListener<Listeners.OnMapEnd>(ResetDrops);
        RegisterListener<Listeners.OnMapStart>(_ => ReloadStudio());
        AddCommand("css_studioskins", "Show local player cosmetic status", (p,info) =>
        {
            if (p is not { IsValid:true, IsBot:false, Slot:0 } || !localPractice) return;
            if (!studio.LocalPlayerSkins) { info.ReplyToCommand("玩家饰品尚未启用。打开玩家饰品页，点击保存并启用饰品。"); return; }
            if (p.PlayerPawn.Value is not { IsValid:true } pawn || !p.PawnIsAlive)
            { info.ReplyToCommand("玩家饰品已启用，等待存活出生。"); return; }
            if (!_states.TryGet(p.Slot,out var state))
            { info.ReplyToCommand("玩家饰品已启用，但当前未创建档案。请观察下次出生。"); return; }
            var knife = PlayerKnife(pawn);
            info.ReplyToCommand($"玩家饰品已启用。刀具：计划 {state.Loadout.Knife.DefIndex}，实际 {knife?.AttributeManager.Item.ItemDefinitionIndex ?? 0}；手套：计划 {state.Loadout.Glove.DefIndex}，实际 {pawn.EconGloves.ItemDefinitionIndex}。");
        });
        AddCommand("css_studiogifts", "Show local round knife delivery status", (_, info) => info.ReplyToCommand(giftStatus));
        RegisterEventHandler<EventRoundStart>((_, _) =>
        {
            giftWindow = true;
            ScheduleGifts();
            return HookResult.Continue;
        });
        RegisterEventHandler<EventRoundEnd>((_, _) =>
        {
            giftWindow = false;
            giftRound++;
            return HookResult.Continue;
        });
        RegisterEventHandler<EventRoundFreezeEnd>((_, _) =>
        {
            giftWindow = true;
            ScheduleGifts();
            return HookResult.Continue;
        });
        RegisterEventHandler<EventPlayerSpawn>((ev, _) =>
        {
            if (ev.Userid is { IsValid: true, IsBot: true } player)
            {
                var code = studio.Resolve(player.PlayerName).Crosshair;
                if (!string.IsNullOrEmpty(code) && player.CrosshairCodes != code)
                {
                    try
                    {
                        player.CrosshairCodes = code;
                        Utilities.SetStateChanged(player, "CCSPlayerController", "m_szCrosshairCodes");
                    }
                    catch (Exception ex)
                    {
                        Logger.LogWarning(ex, "[Bot Studio] Crosshair update failed");
                    }
                }
            }
            return HookResult.Continue;
        });
        ReloadStudio();
    }

    private void ReloadStudio()
    {
        try
        {
            var stamp = File.GetLastWriteTimeUtc(SettingsFile);
            if (stamp == settingsChanged) return;
            studio = StudioSettings.Load(SettingsFile);
            settingsChanged = stamp;
            foreach (var state in _states.States) _pendingRerolls.Add(state.Slot);
            Logger.LogInformation("[Bot Studio] Loaded {Profiles} custom profiles; local player cosmetics {Enabled}", studio.Profiles.Count, studio.LocalPlayerSkins);
        }
        catch (Exception ex)
        {
            Logger.LogWarning(ex, "[Bot Studio] Unable to load settings, retaining the last valid profiles");
        }
    }

    private static readonly string[] launchArgs = Environment.GetCommandLineArgs();
    private static readonly bool localPractice = launchArgs.Contains("-insecure", StringComparer.OrdinalIgnoreCase)
        && !launchArgs.Contains("-dedicated", StringComparer.OrdinalIgnoreCase);

    private bool CanStyle([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] CCSPlayerController? player) =>
        player is { IsValid: true, IsHLTV: false } && (player.IsBot ||
            (studio.LocalPlayerSkins && localPractice && player.Slot == 0 && !player.ControllingBot));

    private bool IsHostKnife(CBasePlayerWeapon weapon) =>
        (weapon.DesignerName is "weapon_knife" or "weapon_knife_t" ||
            RandomizerAssets.KnifeDefIndexByName.ContainsKey(weapon.DesignerName)) &&
        !copies.Any(copy => copy.Raw == weapon.EntityHandle.Raw);

    private BotCosmeticLoadout StudioLoadout(CCSPlayerController player, byte team, int? music)
    {
        var rolled = _roller!.RollLoadout(team, music is > 0 ? music : null);
        var catalog = _catalog!;
        var profile = player.IsBot ? studio.Resolve(player.PlayerName) : studio.LocalPlayer;
        var knife = rolled.Knife;
        if (profile.Knife > 0 && catalog.TryGetKnifePaints((ushort)profile.Knife, out var paints))
        {
            var paint = profile.KnifePaint == 0 && paints.Count > 0 ?
                paints[Random.Shared.Next(paints.Count)] : paints.FirstOrDefault(p => p.PaintKit == profile.KnifePaint);
            if (paint != null)
                knife = new((ushort)profile.Knife, paint.PaintKit, Math.Clamp(0.01f, paint.WearMin, paint.WearMax));
            else if (profile.KnifePaint == Loadout.None)
                knife = new((ushort)profile.Knife, 0, 0);
        }
        if (profile.Knife == Loadout.None) knife = new(0, 0, 0);
        else if (profile.KnifePaint == Loadout.None) knife = new(knife.DefIndex, 0, 0);
        var glove = rolled.Glove;
        var variants = catalog.Gloves.Where(g => g.DefIndex == profile.Glove).ToArray();
        var variant = profile.GlovePaint == 0 && variants.Length > 0 ?
            variants[Random.Shared.Next(variants.Length)] : variants.FirstOrDefault(g => g.PaintKit == profile.GlovePaint);
        if (variant != null)
            glove = new(variant.DefIndex, variant.PaintKit, Math.Clamp(0.01f, variant.WearMin, variant.WearMax));

        if (profile.Glove == Loadout.None || profile.GlovePaint == Loadout.None) glove = new(0, 0, 0);

        bool ct = team == RandomizerAssets.CounterTerroristTeam;
        var agents = ct ? RandomizerAssets.CounterTerroristAgents : RandomizerAssets.TerroristAgents;
        int agentId = ct ? profile.AgentCT : profile.AgentT;
        var agent = agents.FirstOrDefault(a => a.DefIndex == agentId && agentId > 0);
        var loadout = new BotCosmeticLoadout
        {
            Team = team,
            AgentModel = agentId == Loadout.None ? "" : agent.ModelPath ?? rolled.AgentModel,
            AgentDefIndex = agentId == Loadout.None ? (ushort)0 : agent.ModelPath == null ? rolled.AgentDefIndex : agent.DefIndex,
            MusicKit = profile.Music == Loadout.None ? 0 : catalog.MusicKits.Contains(profile.Music) ? profile.Music : rolled.MusicKit,
            Knife = knife, Glove = glove
        };
        foreach (var key in profile.Weapons.Keys.Concat(profile.Stickers.Keys).Concat(profile.Charms.Keys).Distinct())
        {
            if (!ushort.TryParse(key, out ushort id) || !catalog.TryGetWeapon(id, out var weapon)) continue;
            if (!profile.Weapons.TryGetValue(key, out int paintId) && profile.DefaultWeapons ||
                paintId == Loadout.None) continue;
            var selection = _roller.GetOrCreateWeapon(loadout, id, paintId);
            if (selection == null) continue;
            if (profile.Stickers.TryGetValue(key, out var stickers) && stickers != null)
            {
                int slots = selection.Legacy ? weapon.LegacyStickerSchemaCount : weapon.StickerSchemaCount;
                selection = selection with { Stickers = stickers.Where(sticker =>
                    sticker > 0 && catalog.StickerKits.Any(k => k.DefIndex == sticker))
                    .Take(slots).Select((sticker, slot) => new StickerSelection((uint)sticker, slot, (uint)slot)).ToArray() };
            }
            if (profile.Charms.TryGetValue(key, out int charm))
                selection = selection with { Keychain = charm > 0 && catalog.KeychainDefinitions.Contains((uint)charm)
                    ? new KeychainSelection((uint)charm, 1) : null };
            loadout.Weapons[id] = selection;
        }
        return loadout;
    }

    private WeaponCosmeticSelection? StudioWeapon(CCSPlayerController player, BotCosmeticLoadout loadout, ushort id)
    {
        if (loadout.Weapons.TryGetValue(id, out var selected)) return selected;
        var profile = player.IsBot ? studio.Resolve(player.PlayerName) : studio.LocalPlayer;
        if (profile.Weapons.TryGetValue(id.ToString(), out var choice) ? choice == Loadout.None : profile.DefaultWeapons)
            return null;
        return _roller!.GetOrCreateWeapon(loadout, id);
    }

    private void ResetDrops()
    {
        lastDrop.Clear();
        copies.Clear();
        giftRound++;
        gifts.Clear();

        giftWindow = false;
        giftStatus = "等待本回合发刀";
    }

    private static CCSWeaponBase? PlayerKnife(CCSPlayerPawn pawn)
    {
        if (pawn.WeaponServices is not { } inventory) return null;
        foreach (var handle in inventory.MyWeapons)
        {
            if (handle.Value is not { IsValid: true } item) continue;
            var knife = new CCSWeaponBase(item.Handle);
            if (knife.DesignerName is "weapon_knife" or "weapon_knife_t" ||
                RandomizerAssets.KnifeDefIndexByName.ContainsKey(knife.DesignerName) ||
                (knife.VData?.GearSlot == gear_slot_t.GEAR_SLOT_KNIFE && knife.AttributeManager.Item.ItemDefinitionIndex is not (0 or 31)))
                return knife;
        }
        return null;
    }

    private static CCSPlayerController[] GiftPlayers() =>
        GameRoster.Players()
            .Where(p => p.TeamNum is 2 or 3 && !p.ControllingBot &&
                p.PlayerPawn.Value is { IsValid: true, Health: > 0, AbsOrigin: not null }).ToArray();

    private KnifeSelection? DonorAppearance(CCSPlayerController player, out int seed)
    {
        seed = 0;
        var knife = PlayerKnife(player.PlayerPawn.Value!);
        var configured = GetOrCreateState(player)?.Loadout.Knife;
        if (knife != null)
        {
            var definition = knife.AttributeManager.Item.ItemDefinitionIndex;
            if (definition >= 500 || (configured == null || configured.DefIndex == 0) && definition is 42 or 59)
            {
                int paint = knife.FallbackPaintKit;
                seed = knife.FallbackSeed;
                float wear = knife.FallbackWear;
                // CounterStrikeSharp only supports element access for networked handle vectors.
                // The upstream applicator already keeps bot paint and wear in its loadout.
                if (configured?.DefIndex == definition && paint <= 0) return configured;
                return new(definition, paint, wear);
            }
        }
        return configured is { DefIndex: > 0 } ? configured : null;
    }

    private int DropForTeam(CCSPlayerController donor, CCSPlayerController[] team, KnifeSelection knife, int seed)
    {
        int dropped = 0;
        foreach (var friend in team)
        {
            if (friend.Slot == donor.Slot || friend.TeamNum != donor.TeamNum ||
                friend.PlayerPawn.Value?.AbsOrigin is not { } feet) continue;
            bool placed = gifts.Place(donor.EntityHandle.Raw, friend.EntityHandle.Raw, () =>
            {
                var drop = CounterStrikeSharp.API.Modules.Cvars.ConVar<bool>.Find("mp_drop_knife_enable");
                if (drop != null && !drop.Value) drop.Value = true;
                var copy = _applicator!.SpawnKnife(donor, knife, seed, new Vector(feet.X, feet.Y, feet.Z + 14));
                if (copy == null) return false;
                copies.Add(new CHandle<CBaseEntity>(copy.EntityHandle.Raw));
                return true;
            });
            if (!placed) continue;
            dropped++;
            if (!friend.IsBot) friend.PrintToChat($"[队伍] {donor.PlayerName}：我的刀放你脚边了。");
        }
        return dropped;
    }

    private HookResult ChatKnife(CCSPlayerController? caller, CommandInfo command)
    {
        if (caller == null || command.ArgCount < 2 || !command.GetArg(1).Trim().Equals(".d", StringComparison.OrdinalIgnoreCase))
            return HookResult.Continue;
        ShareMyKnife(caller, command);
        return HookResult.Handled;
    }

    private void ShareMyKnife(CCSPlayerController? caller, CommandInfo info)
    {
        if (!giftWindow || caller is not { IsValid: true, PawnIsAlive: true } || _applicator == null)
        {
            info.ReplyToCommand("进入本地对局并存活时可用 .d 发刀。");
            return;
        }
        var team = GiftPlayers().Where(p => p.TeamNum == caller.TeamNum).ToArray();
        if (!team.Any(p => p.Slot == caller.Slot) || DonorAppearance(caller, out int seed) is not { } knife)
        {
            info.ReplyToCommand("当前没有可复制的刀。");
            return;
        }
        int count = DropForTeam(caller, team, knife, seed);
        info.ReplyToCommand($"本次在队友脚边放了 {count} 把刀，每回合每位队友限领你的一把。");
    }

    private void ScheduleGifts()
    {
        int round = giftRound;
        foreach (float delay in new[] { 0.35f, 0.85f, 1.65f, 3f, 4f })
            AddTimer(delay, () =>
            {
                if (round == giftRound) GiveTeamKnives(delay == 4f);
            }, CounterStrikeSharp.API.Modules.Timers.TimerFlags.STOP_ON_MAPCHANGE);
    }

    private void GiveTeamKnives(bool log)
    {
        if (!studio.Allows("ShareKnife") || studio.Value("AutoKnife") == 0 || _applicator == null)
        {
            giftStatus = "自动发刀已关闭或饰品组件未就绪";
            return;
        }
        try
        {
            var players = GiftPlayers();
            int bots = 0, donors = 0, ready = 0, humans = 0, pending = 0;
            foreach (var group in players.GroupBy(p => p.TeamNum))
            {
                var team = group.ToArray();
                if (!team.Any(p => !p.IsBot)) continue;
                humans += team.Count(p => !p.IsBot);
                var candidates = team.Where(p => p.IsBot).ToArray();
                bots += candidates.Length;
                foreach (var donor in candidates)
                {
                    donors++;
                    if (team.All(p => p.Slot == donor.Slot || gifts.Has(donor.EntityHandle.Raw, p.EntityHandle.Raw)))
                    {
                        ready++;
                        continue;
                    }
                    if (DonorAppearance(donor, out int seed) is { } knife)
                    {
                        ready++;
                        DropForTeam(donor, team, knife, seed);
                    }
                    pending += team.Count(p => p.Slot != donor.Slot && !gifts.Has(donor.EntityHandle.Raw, p.EntityHandle.Raw));
                }
            }
            giftStatus = $"真人 {humans}，同队机器人 {bots}，发刀人 {donors}，刀型就绪 {ready}，已生成地面刀 {gifts.Count}，待发 {pending}。";
            if (log) Logger.LogInformation("[Bot Studio] {Status}", giftStatus);
        }
        catch (Exception ex)
        {
            giftStatus = "自动发刀出错，请查看 BotRandomizer 日志";
            Logger.LogWarning(ex, "[Bot Studio] Automatic knife sharing did not complete");
        }
    }

    private void RequestKnife(CCSPlayerController? player, CommandInfo info)
    {
        if (!studio.Allows("RequestKnife") || !studio.KnifeDrop || player is not { IsValid: true, IsBot: false, PawnIsAlive: true } ||
            player.PlayerPawn.Value is not { IsValid: true, AbsOrigin: { } origin } pawn ||
            player.HasBeenControlledByPlayerThisRound || !IsPlayableTeam(player.TeamNum)) return;
        if (lastDrop.TryGetValue(player.Slot, out float last) && Server.CurrentTime - last < 3f)
        {
            info.ReplyToCommand("请稍等 3 秒再请求。");
            return;
        }
        try
        {
            var eye = new Vector(origin.X, origin.Y, origin.Z + pawn.ViewOffset.Z);
            var angles = pawn.EyeAngles;
            float pitch = angles.X * MathF.PI / 180, yaw = angles.Y * MathF.PI / 180;
            var direction = new Vector3(MathF.Cos(pitch) * MathF.Cos(yaw), MathF.Cos(pitch) * MathF.Sin(yaw), -MathF.Sin(pitch));
            var end = new Vector(eye.X + direction.X * 200, eye.Y + direction.Y * 200, eye.Z + direction.Z * 200);
            var hit = Trace.TraceEndShape(eye, end, pawn, new TraceOptions { InteractsWith = Masks.Shot });
            var target = hit.DidHit() ? hit.HitEntity() : null;
            var teammate = GameRoster.Players().FirstOrDefault(p =>
                p.IsValid && p.IsBot && p.PawnIsAlive && !p.HasBeenControlledByPlayerThisRound &&
                p.TeamNum == player.TeamNum && target != null && p.PlayerPawn.Value?.Handle == target.Handle);
            if (teammate?.PlayerPawn.Value is not { IsValid: true, AbsOrigin: { } teammateOrigin } teammatePawn)
            {
                info.ReplyToCommand("请靠近并用准星对准存活的同队人机。");
                return;
            }
            var inventory = teammatePawn.WeaponServices?.MyWeapons;
            if (inventory == null) return;
            foreach (var handle in inventory)
            {
                if (handle.Value is not { IsValid: true } item) continue;
                var knife = new CCSWeaponBase(item.Handle);
                if (knife.VData?.GearSlot != gear_slot_t.GEAR_SLOT_KNIFE ||
                    knife.AttributeManager.Item.ItemDefinitionIndex == 31) continue;
                if (_applicator == null || !_applicator.NativeAvailable) break;
                var spawn = new Vector(teammateOrigin.X - direction.X * 32, teammateOrigin.Y - direction.Y * 32, teammateOrigin.Z + 46);
                var copy = _applicator.CopyKnife(teammate, knife, spawn);
                if (copy == null) break;
                lastDrop[player.Slot] = Server.CurrentTime;
                copies.Add(new CHandle<CBaseEntity>(copy.EntityHandle.Raw));
                info.ReplyToCommand($"{teammate.PlayerName} 已掉落一份刀具副本。");
                return;
            }
            info.ReplyToCommand("该队友当前没有可复制的刀。");
        }
        catch (Exception ex)
        {
            Logger.LogWarning(ex, "[Bot Studio] Knife request failed");
            info.ReplyToCommand("发刀失败，请检查服务器日志。");
        }
    }

    private void ClearDrops()
    {
        foreach (var handle in copies)
            if (handle.Value is { IsValid: true } copy && !copy.OwnerEntity.IsValid) copy.Remove();
        ResetDrops();
    }
}

internal sealed partial class CosmeticApplicator
{
    internal CCSWeaponBase? CopyKnife(CCSPlayerController donor, CCSWeaponBase original, Vector position)
    {
        ushort def = original.AttributeManager.Item.ItemDefinitionIndex;
        if (def is 0 or 31) return null;
        return SpawnKnife(donor, new(def, original.FallbackPaintKit, original.FallbackWear), original.FallbackSeed, position);
    }

    internal CCSWeaponBase? SpawnKnife(CCSPlayerController donor, KnifeSelection knife, int seed, Vector position)
    {
        if (donor.PlayerPawn.Value?.WeaponServices is not { } weapons) return null;
        var previous = weapons.MyWeapons.Select(h => h.Raw).ToHashSet();
        uint active = weapons.ActiveWeapon.Raw;
        var copy = donor.GiveNamedItem<CCSWeaponBase>("weapon_knife");
        if (copy is not { IsValid: true } || previous.Contains(copy.EntityHandle.Raw)) return null;
        try
        {
            if (copy.OwnerEntity.IsValid)
            {
                weapons.ActiveWeapon.Raw = copy.EntityHandle.Raw;
                donor.DropActiveWeapon();
            }
            if (copy.OwnerEntity.IsValid)
            {
                copy.Remove();
                return null;
            }
            copy.Teleport(position, new QAngle(0, 0, 0), new Vector(0, 0, 0));
            copy.AcceptInput("ChangeSubclass", value: knife.DefIndex.ToString());
            var view = copy.AttributeManager.Item;
            view.ItemDefinitionIndex = knife.DefIndex;
            view.EntityQuality = 3;
            view.Initialized = true;
            AssignItemId(view);
            copy.FallbackPaintKit = knife.PaintKit;
            copy.FallbackSeed = seed;
            copy.FallbackWear = knife.Wear;
            if (NativeAvailable && knife.PaintKit > 0)
                SetTextureAttributes(view.NetworkedDynamicAttributes, view.AttributeList, knife.PaintKit, seed, knife.Wear);
            Utilities.SetStateChanged(copy, "CEconEntity", "m_AttributeManager");
            copy.CanBePickedUp = true;
            return copy;
        }
        catch
        {
            if (copy.IsValid) copy.Remove();
            throw;
        }
        finally
        {
            if (weapons.MyWeapons.Any(h => h.Raw == active && h.IsValid))
                weapons.ActiveWeapon.Raw = active;
        }
    }
}
