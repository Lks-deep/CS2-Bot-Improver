using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;

namespace BotStudio;

internal static class GameRoster
{
    // The listen server can cache Server.MaxPlayers while the main menu has one slot.
    public static IEnumerable<CCSPlayerController> Players()
    {
        int limit = NativeAPI.GetMaxClients();
        for (int slot = 0; slot < limit; slot++)
        {
            var p = Utilities.GetPlayerFromSlot(slot);
            if (p is { IsValid: true, IsHLTV: false, Connected: PlayerConnectedState.Connected })
                yield return p;
        }
    }
}
