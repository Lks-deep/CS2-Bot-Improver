using System;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Core.Capabilities;

namespace NadeSystem;

public partial class NadeSystemPlugin
{
    private static readonly PluginCapability<Func<int,string,float,float,float,bool,int>> Throws = new("botstudio:throw");

    private static int RequestThrow(CCSPlayerController bot, GrenadeData lineup, bool buy = true)
    {
        var velocity = lineup.ProjectileVelocity;
        var at = bot.PlayerPawn.Value?.AbsOrigin;
        if (at == null || Dist3D(at.X, at.Y, at.Z + 64, lineup.ZoneX, lineup.ZoneY, lineup.ZoneZ) > 220) return 0;
        return RequestThrow(bot, lineup.GrenadeType, velocity.X, velocity.Y, velocity.Z, buy);
    }

    private static int RequestThrow(CCSPlayerController bot, string kind, float x, float y, float z, bool buy)
        => Throws.Get()?.Invoke(bot.Slot, kind, x, y, z, buy) ?? 0;
}
