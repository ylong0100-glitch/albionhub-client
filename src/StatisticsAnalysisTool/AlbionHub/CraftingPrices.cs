using StatisticsAnalysisTool.Common;
using StatisticsAnalysisTool.Crafting;
using StatisticsAnalysisTool.Enumerations;
using StatisticsAnalysisTool.Models;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace StatisticsAnalysisTool.AlbionHub;

/// <summary>
/// The crafting page's prices: what one box can be filled with, and which of it the page takes by itself. Buying: the
/// cheapest sell order. Selling: the cheapest sell order of the market (the price to list at), at the Black Market the
/// highest buy order an item of quality 普通 can be sold to. A price never comes without its market and its age.
/// </summary>
internal static class CraftingPrices
{
    private static readonly TimeSpan JustSeen = TimeSpan.FromHours(1);
    private static readonly TimeSpan Recent = TimeSpan.FromHours(48);
    private static readonly TimeSpan Oldest = TimeSpan.FromDays(14);

    /// <summary>A cheapest order this many times above the 15-day average is somebody's wish, not a price to count with.</summary>
    internal const decimal Dream = 1.5m;

    /// <summary>Of this grade a price is shown in the list but not taken by itself (older than 14 days, or far above the usual).</summary>
    internal const int Never = 4;

    /// <summary>Every market with a known price, the ones to rely on first and the best of them on top; then what raising an animal costs.</summary>
    public static List<CraftingSellPriceOption> Of(MarketPrices.Answer answer, CraftingPricePreference preference, decimal taxPercent, decimal setupFeePercent, DateTime now)
    {
        var selling = preference == CraftingPricePreference.HigherIsBetter;
        var options = new List<CraftingSellPriceOption>();
        foreach (var market in answer.Rows.Where(r => r != null).GroupBy(r => r.City ?? string.Empty, StringComparer.OrdinalIgnoreCase))
        {
            var place = Place(market.Key);
            var usual = answer.Usual.GetValueOrDefault(market.Key);
            if (place == MarketLocation.BlackMarket)
            {
                // the Black Market only buys, and an order asks for at least the quality it names
                if (selling && market.Where(r => r.QualityLevel == 1 && r.BuyPriceMax > 0).MaxBy(r => r.BuyPriceMaxDate) is { } order)
                {
                    options.Add(Option(market.Key, place, CraftingPriceKind.Order, order.BuyPriceMax, order.BuyPriceMaxDate, order.IsBuySeenHere, 0, usual, taxPercent, 0m, selling, now));
                }

                continue;
            }

            var offers = market.Where(r => r.SellPriceMin > 0)
                .Select(r => Option(market.Key, place, CraftingPriceKind.Offer, r.SellPriceMin, r.SellPriceMinDate, r.IsSellSeenHere, r.QualityLevel, usual, taxPercent, setupFeePercent, selling, now));
            if (offers.OrderBy(o => o.Grade).ThenBy(o => o.Price).ThenBy(o => o.Quality).FirstOrDefault() is { } cheapest)
            {
                options.Add(cheapest);
            }
        }

        foreach (var (city, usual) in answer.Usual)
        {
            // no order known there, or none to count with: what it went for
            var place = Place(city);
            if ((place != MarketLocation.BlackMarket || selling) && !options.Any(o => o.Grade < 2 && string.Equals(o.City, city, StringComparison.OrdinalIgnoreCase)))
            {
                options.Add(Option(city, place, CraftingPriceKind.Average, usual.Average, DateTime.MinValue, false, 0, null, taxPercent, place == MarketLocation.BlackMarket ? 0m : setupFeePercent, selling, now));
            }
        }

        var sorted = options.OrderBy(o => Math.Max(1, o.Grade)).ThenBy(o => selling ? -o.Value : o.Value).ToList();
        if (!selling && answer.Raised is { } raised)
        {
            sorted.Add(Raised(raised.Plain, false));
            sorted.Add(Raised(raised.Nurtured, true));
        }

        return sorted;
    }

    /// <summary>
    /// The one the page takes by itself: in the chosen market when it has a price to rely on (Unknown: any market). What the
    /// player has just seen in the game goes before everything else, then prices of the last two days, averages, older prices.
    /// </summary>
    public static CraftingSellPriceOption Best(IReadOnlyCollection<CraftingSellPriceOption> options, MarketLocation market, CraftingPricePreference preference)
    {
        var open = options.Where(o => o.Grade < Never && o.Price > 0m && o.Kind is CraftingPriceKind.Offer or CraftingPriceKind.Order or CraftingPriceKind.Average).ToList();
        if (market != MarketLocation.Unknown && open.Any(o => o.Location == market))
        {
            open = open.Where(o => o.Location == market).ToList();
        }

        var selling = preference == CraftingPricePreference.HigherIsBetter;
        return open.OrderBy(o => o.Grade).ThenBy(o => selling ? -o.Value : o.Value).FirstOrDefault();
    }

    /// <summary>The same choice in newer prices: same market, same kind. null when it has no price any more.</summary>
    public static CraftingSellPriceOption Again(IEnumerable<CraftingSellPriceOption> options, CraftingSellPriceOption chosen)
    {
        return chosen == null ? null : options.FirstOrDefault(o => o.Kind == chosen.Kind && o.IsNurtured == chosen.IsNurtured && string.Equals(o.City, chosen.City, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>What an item brings when it is sold as it is: the price less tax and setup fee, from the listing price of a market.</summary>
    public static decimal AfterFees(decimal price, decimal taxPercent, decimal setupFeePercent) => price * (1m - Math.Clamp(taxPercent + setupFeePercent, 0m, 100m) / 100m);

    /// <summary>The line under a box: market, kind, age, and where the price stands among those of the last 15 days.</summary>
    public static string Note(CraftingSellPriceOption option, MarketLocation market, CraftingPricePreference preference)
    {
        if (option == null)
        {
            return AlbionHubText.Get("AH_PRICE_NONE");
        }

        var note = string.Join(" · ", new[] { option.LocationName, option.DetailText, option.Standing }.Where(s => !string.IsNullOrEmpty(s)));
        var elsewhere = market != MarketLocation.Unknown && option.Location != market && option.Kind != CraftingPriceKind.Raised
                        && !(market == MarketLocation.BlackMarket && preference == CraftingPricePreference.LowerIsBetter);
        return elsewhere ? string.Format(AlbionHubText.Get("AH_PRICE_ELSEWHERE"), Name(SiteName(market)), note) : note;
    }

    private static CraftingSellPriceOption Raised(decimal price, bool nurtured) => new()
    {
        LocationName = AlbionHubText.Get("AH_RAISED"),
        Price = Math.Round(price),
        Value = Math.Round(price),
        Kind = CraftingPriceKind.Raised,
        IsNurtured = nurtured,
        Grade = Never,
        DetailText = AlbionHubText.Get(nurtured ? "AH_RAISED_NURTURED" : "AH_RAISED_PLAIN")
    };

    private static CraftingSellPriceOption Option(string city, MarketLocation place, CraftingPriceKind kind, decimal price, DateTime at, bool seenHere, int quality,
        MarketPrices.Usual usual, decimal taxPercent, decimal setupFeePercent, bool selling, DateTime now)
    {
        var age = kind == CraftingPriceKind.Average ? TimeSpan.Zero : now - at;
        var dream = kind == CraftingPriceKind.Offer && usual != null && price > usual.Average * Dream;
        var grade = kind == CraftingPriceKind.Average ? 2 : dream || age > Oldest ? Never : age > Recent ? 3 : seenHere && age <= JustSeen ? 0 : 1;
        var parts = new List<string>();
        if (kind == CraftingPriceKind.Order)
        {
            parts.Add(AlbionHubText.Get("AH_PRICE_ORDER"));
        }

        if (quality > 1)
        {
            parts.Add(AlbionHubText.Quality(quality));
        }

        if (kind == CraftingPriceKind.Average)
        {
            parts.Add(AlbionHubText.Get("AH_PRICE_AVERAGE"));
        }
        else
        {
            parts.Add(Age(age));
            if (seenHere)
            {
                parts.Add(AlbionHubText.Get("AH_PRICE_SEEN"));
            }
        }

        return new CraftingSellPriceOption
        {
            City = city,
            Location = place,
            LocationName = Name(city),
            Kind = kind,
            Price = Math.Round(price),
            PriceDate = at,
            PriceDateStatus = kind == CraftingPriceKind.Average ? ValueTimeStatus.NoValue : at.GetValueTimeStatus(),
            Quality = quality,
            IsSeenHere = seenHere,
            Value = selling ? AfterFees(price, taxPercent, setupFeePercent) : price,
            Grade = grade,
            Standing = dream ? AlbionHubText.Get("AH_PRICE_DREAM") : Standing(price, usual),
            DetailText = string.Join(" · ", parts)
        };
    }

    /// <summary>
    /// In the lowest or highest fifth of what it went for in the last 15 days, the site's rule (best-price.ts standing), and never
    /// low above the average nor high below it (a few dear days pull it). When the price hardly moved (less than 8 %), only one that is itself 8 % outside counts as high or low.
    /// </summary>
    internal static string Standing(decimal price, MarketPrices.Usual usual)
    {
        if (usual == null || usual.Low <= 0m || usual.High <= 0m)
        {
            return string.Empty;
        }

        if (usual.High < usual.Low * 1.08m)
        {
            return price > usual.High * 1.08m ? AlbionHubText.Get("AH_PRICE_HIGH") : price * 1.08m < usual.Low ? AlbionHubText.Get("AH_PRICE_LOW") : string.Empty;
        }

        var fifth = (usual.High - usual.Low) / 5m;
        return price <= usual.Low + fifth && (usual.Average <= 0m || price <= usual.Average) ? AlbionHubText.Get("AH_PRICE_LOW")
            : price >= usual.High - fifth && price >= usual.Average ? AlbionHubText.Get("AH_PRICE_HIGH")
            : string.Empty;
    }

    /// <summary>「12 分钟前」.</summary>
    internal static string Age(TimeSpan age)
    {
        string Text(string key, double count) => string.Format(CultureInfo.CurrentCulture, AlbionHubText.Get(key), (int) count);
        return age < TimeSpan.FromMinutes(1) ? AlbionHubText.Get("AH_AGE_NOW")
            : age < TimeSpan.FromHours(1) ? Text("AH_AGE_MINUTES", age.TotalMinutes)
            : age < TimeSpan.FromHours(48) ? Text("AH_AGE_HOURS", age.TotalHours)
            : age < TimeSpan.FromDays(3650) ? Text("AH_AGE_DAYS", age.TotalDays)
            : string.Empty;
    }

    private static string Name(string city) => city.Length == 0 ? AlbionHubText.Get("AH_MARKET_NO_NAME") : AlbionHubText.MarketName(city);

    /// <summary>A market's English name to the program's own id of it; a portal town has the market of its city.</summary>
    internal static MarketLocation Place(string city)
    {
        var place = (city ?? string.Empty).GetMarketLocationByLocationNameOrId();
        return place != MarketLocation.Unknown ? place : city switch
        {
            "BlackMarket" => MarketLocation.BlackMarket,
            "FortSterling" => MarketLocation.FortSterlingMarket,
            "SwampCross" => MarketLocation.SwampCross,
            "ForestCross" => MarketLocation.ForestCross,
            "SteppeCross" => MarketLocation.SteppeCross,
            "HighlandCross" => MarketLocation.HighlandCross,
            "MountainCross" => MarketLocation.MountainCross,
            "SmugglersNetwork" => MarketLocation.SmugglersDen,
            _ => MarketLocation.Unknown
        };
    }

    private static string SiteName(MarketLocation market) => Locations.GetParameterName(market) ?? string.Empty;
}
