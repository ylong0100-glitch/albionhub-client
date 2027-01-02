using StatisticsAnalysisTool.Common;
using StatisticsAnalysisTool.Common.UserSettings;
using StatisticsAnalysisTool.Enumerations;
using StatisticsAnalysisTool.Network;

namespace StatisticsAnalysisTool.AlbionHub;

/// <summary>
/// Which server's prices and players to ask for. Until the game has been seen the detection knows none, and the price
/// service was then asked for America's prices: a player who opened the crafting page before the game read them as their own
/// city's (1.0.10: 1,000 in Lymhurst where Asia paid 1,140). What the player chose at the first start decides until then.
/// </summary>
internal static class PriceServer
{
    public static ServerLocation Current => Of(Seen(), SettingsController.CurrentSettings?.StartupUserDataServerLocation ?? ServerLocation.Unknown);

    /// <summary>The server the game talks to; the chosen one while that is not known; Asia, where this program's players are, when neither is.</summary>
    internal static ServerLocation Of(ServerLocation seen, ServerLocation chosen) => IsOne(seen) ? seen : IsOne(chosen) ? chosen : ServerLocation.Asia;

    private static bool IsOne(ServerLocation location) => location is ServerLocation.America or ServerLocation.Asia or ServerLocation.Europe;

    private static ServerLocation Seen()
    {
        try
        {
            return ServiceLocator.IsServiceInDictionary<AlbionServerDetectionService>()
                ? ServiceLocator.Resolve<AlbionServerDetectionService>().CurrentServerLocation
                : ServerLocation.Unknown;
        }
        catch
        {
            return ServerLocation.Unknown;
        }
    }
}
