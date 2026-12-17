using StatisticsAnalysisTool.Enumerations;
using StatisticsAnalysisTool.Trade;
using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;

namespace StatisticsAnalysisTool.AlbionHub;

/// <summary>
/// The player's own trades as upload rows (k = trade): finished and expired market orders from the mails, and direct
/// buys and sells. Crafting, trades the player typed in, and trades with other players (they carry the other player's
/// name) are left out. Prices are silver for one, before tax and fees, as the 投资账本 keeps them.
/// </summary>
internal static class TradeMapper
{
    private const long TicksAtUnixEpoch = 621355968000000000;

    /// <param name="here">The cluster the player stands in now (direct buys and sells happen where the player stands).</param>
    public static List<JsonObject> Map(IEnumerable<Trade.Trade> trades, string here)
    {
        var rows = new List<JsonObject>();
        foreach (var t in trades)
        {
            try
            {
                var row = t.Type switch
                {
                    TradeType.Mail => FromMail(t),
                    TradeType.InstantBuy => FromInstant(t, "buy", here),
                    TradeType.InstantSell => FromInstant(t, "sell", here),
                    _ => null
                };
                if (row != null)
                {
                    rows.Add(row);
                }
            }
            catch
            {
                // one odd trade must not stop the others
            }
        }

        return rows;
    }

    private static long Ms(long ticks) => (ticks - TicksAtUnixEpoch) / 10000;

    private static JsonObject FromMail(Trade.Trade t)
    {
        var c = t.MailContent;
        if (c == null || c.UsedQuantity <= 0 || string.IsNullOrEmpty(c.UniqueItemName))
        {
            return null;
        }

        string side;
        double unit;
        switch (t.MailType)
        {
            case MailType.MarketplaceBuyOrderFinished:
                side = "buy";
                unit = c.InternalTotalPriceWithoutTax / (double) c.UsedQuantity;
                break;
            case MailType.MarketplaceBuyOrderExpired:
                // SAT adds the setup fee into this total; take it out again
                side = "buy";
                unit = c.InternalTotalPriceWithoutTax / (1 + c.TaxSetupRate / 100) / c.UsedQuantity;
                break;
            case MailType.MarketplaceSellOrderFinished:
            case MailType.MarketplaceSellOrderExpired:
                side = "sell";
                unit = c.InternalTotalPriceWithoutTax / (double) c.UsedQuantity;
                break;
            default:
                return null;
        }

        if (unit <= 0)
        {
            return null;
        }

        // mails carry no quality: the site counts them as normal quality and says so
        return new JsonObject
        {
            ["k"] = "trade",
            ["src"] = "mail",
            ["ref"] = $"mail:{t.Id}",
            ["item"] = c.UniqueItemName,
            ["side"] = side,
            ["price"] = (long) Math.Round(unit / 10000),
            ["qty"] = c.UsedQuantity,
            // the mail's subject names the market the order was in
            ["city"] = SiteMarket.Name(t.ClusterIndex),
            ["at"] = Ms(t.Ticks),
            ["status"] = t.MailType is MailType.MarketplaceBuyOrderExpired or MailType.MarketplaceSellOrderExpired ? "expired" : "finished",
            ["ordered"] = c.Quantity,
            ["fee"] = (long) Math.Round(c.InternalTotalDistanceFee / 10000.0),
        };
    }

    private static JsonObject FromInstant(Trade.Trade t, string side, string here)
    {
        var a = t.AuctionEntry;
        var c = t.InstantBuySellContent;
        if (a == null || c == null || c.Quantity <= 0 || c.InternalUnitPrice <= 0 || string.IsNullOrEmpty(a.ItemTypeId) || a.ItemTypeId == "GOLD")
        {
            return null;
        }

        return new JsonObject
        {
            ["k"] = "trade",
            ["src"] = "instant",
            // one order can be bought from more than once
            ["ref"] = $"ib:{a.Id}:{t.Ticks}",
            ["item"] = a.ItemTypeId,
            ["q"] = Math.Clamp(a.QualityLevel, 1, 5),
            ["side"] = side,
            ["price"] = (long) Math.Round(c.InternalUnitPrice / 10000.0),
            ["qty"] = c.Quantity,
            ["city"] = SiteMarket.Name(t.ClusterIndex, here),
            ["at"] = Ms(t.Ticks),
            ["fee"] = (long) Math.Round(c.InternalDistanceFee * c.Quantity / 10000.0),
        };
    }
}
