using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace EternalStew
{
    internal static class EsServerActivity
    {
        internal static bool HasActivePlayers(ICoreAPI api)
        {
            if (api?.Side != EnumAppSide.Server) return true;
            if (!(api is ICoreServerAPI sapi)) return false;

            IPlayer[] players = sapi.World.AllOnlinePlayers;
            for (int i = 0; i < players.Length; i++)
            {
                if (players[i] is IServerPlayer player && player.ConnectionState == EnumClientState.Playing)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
