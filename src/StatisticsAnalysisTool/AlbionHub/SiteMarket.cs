using StatisticsAnalysisTool.Common;

namespace StatisticsAnalysisTool.AlbionHub;

/// <summary>
/// The site's names for the eight markets it keeps prices for, from any id the game uses for them (the market's own
/// cluster 0007 …, @BLACK_MARKET, 3013-Auction2 …), using SAT's own table. A portal town has the market of its royal city.
/// Other places (rests, smugglers' dens, hideouts) give an empty name: the site skips their prices and keeps trades there
/// without a place.
/// </summary>
internal static class SiteMarket
{
    public static string Name(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return string.Empty;
        }

        return id.Trim().GetMarketLocationByLocationNameOrId() switch
        {
            MarketLocation.ThetfordMarket or MarketLocation.ThetfordPortal => "Thetford",
            MarketLocation.LymhurstMarket or MarketLocation.LymhurstPortal => "Lymhurst",
            MarketLocation.BridgewatchMarket or MarketLocation.BridgewatchPortal => "Bridgewatch",
            MarketLocation.MartlockMarket or MarketLocation.MartlockPortal => "Martlock",
            MarketLocation.FortSterlingMarket or MarketLocation.FortSterlingPortal => "Fort Sterling",
            MarketLocation.CaerleonMarket => "Caerleon",
            MarketLocation.BrecilienMarket => "Brecilien",
            MarketLocation.BlackMarket => "Black Market",
            _ => string.Empty
        };
    }

    /// <summary>Also the small markets the site keeps no prices for (Arthur's Rest, Swamp Cross …); "" when the map is none.</summary>
    public static string AnyName(string id)
    {
        var name = Name(id);
        return name.Length > 0 || string.IsNullOrWhiteSpace(id) ? name : Locations.GetParameterName(id.Trim().GetMarketLocationByLocationNameOrId()) ?? string.Empty;
    }

    /// <summary>The first id that names one of the eight markets.</summary>
    public static string Name(params string[] ids)
    {
        foreach (var id in ids)
        {
            var name = Name(id);
            if (name.Length > 0)
            {
                return name;
            }
        }

        return string.Empty;
    }
}
