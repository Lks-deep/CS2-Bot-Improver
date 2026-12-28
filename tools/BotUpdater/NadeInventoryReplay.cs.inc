if (!QueueLineup(bot, g)) return;

        uint index = (uint)bot.Index;
        _replayBots.Add(index);
        RegisterCooldown(g.Id, gtype);
        IncrementCount(gtype, bot.TeamNum);
        if (_botNadesMode == "less") IncrementBotCount(gtype, index);
        if (_botNadesMode is "normal" or "less" && gtype == "smoke" &&
            _freezeEndTime > 0 && Server.CurrentTime - _freezeEndTime < 5)
            _earlySmokeCountByTeam[bot.TeamNum] = _earlySmokeCountByTeam.GetValueOrDefault(bot.TeamNum) + 1;
        AddTimer(3f, () => _replayBots.Remove(index), TimerFlags.STOP_ON_MAPCHANGE);
    }

    private static readonly PluginCapability<Func<int,string,System.Numerics.Vector3,System.Numerics.Vector3,bool>>
        InventoryLineup = new("botstudio:inventory-lineup");

    private static bool QueueLineup(CCSPlayerController bot, GrenadeData grenade)
    {
        var request = InventoryLineup.Get();
        if (request == null) return false;
        var position = grenade.ProjectilePosition;
        var velocity = grenade.ProjectileVelocity;
        return request(bot.Slot, grenade.GrenadeType, new(position.X,position.Y,position.Z),
            new(velocity.X,velocity.Y,velocity.Z));
    }
}
