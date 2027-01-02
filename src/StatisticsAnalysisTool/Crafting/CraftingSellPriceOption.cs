using StatisticsAnalysisTool.Common;
using StatisticsAnalysisTool.Enumerations;
using System;
using System.Globalization;

namespace StatisticsAnalysisTool.Crafting;

/// <summary>What stands behind a price of the crafting page.</summary>
public enum CraftingPriceKind
{
    /// <summary>The cheapest sell order.</summary>
    Offer,

    /// <summary>The highest buy order: sold at once, without a setup fee.</summary>
    Order,

    /// <summary>The average of the last 15 days, where no order is known or the cheapest one is far above it.</summary>
    Average,

    /// <summary>A grown animal at what raising it costs.</summary>
    Raised,

    /// <summary>First line of the list: back to the price the page picks by itself.</summary>
    Automatic
}

/// <summary>One price a box of the crafting page can take (AlbionHub.CraftingPrices makes them).</summary>
public class CraftingSellPriceOption
{
    public MarketLocation Location { get; init; }

    /// <summary>The market's English name; "" when the map was not known.</summary>
    public string City { get; init; } = string.Empty;

    public string LocationName { get; init; }

    public decimal Price { get; init; }

    /// <summary>When the price was seen (UTC).</summary>
    public DateTime PriceDate { get; init; }

    public ValueTimeStatus PriceDateStatus { get; init; } = ValueTimeStatus.NoValue;

    public CraftingPriceKind Kind { get; init; }

    /// <summary>1 普通 … 5 不凡; 0 where it does not matter.</summary>
    public int Quality { get; init; }

    /// <summary>Seen in the game's market window on this computer.</summary>
    public bool IsSeenHere { get; init; }

    /// <summary>Raised with nurturing (focus), for Kind = Raised.</summary>
    public bool IsNurtured { get; init; }

    /// <summary>What is left of the price after tax and fees when selling; the price itself when buying.</summary>
    public decimal Value { get; init; }

    /// <summary>How much the price can be relied on: 0 seen here within the hour … 4 never picked by itself (CraftingPrices).</summary>
    public int Grade { get; init; }

    /// <summary>「近 15 天低位」, 「近 15 天高位」 or nothing.</summary>
    public string Standing { get; init; } = string.Empty;

    /// <summary>Quality, kind and age: the small grey text beside the price.</summary>
    public string DetailText { get; init; } = string.Empty;

    /// <summary>Kind = Automatic: the price the page would take.</summary>
    public CraftingSellPriceOption Instead { get; init; }

    /// <summary>The grey text with where the price stands among those of the last 15 days.</summary>
    public string ListText => string.IsNullOrEmpty(Standing) ? DetailText : DetailText.Length == 0 ? Standing : DetailText + " · " + Standing;

    public string PriceText => Price > 0m ? Price.ToString("N0", CultureInfo.CurrentCulture) : "—";

    public string UpdateDateTimeText => PriceDateStatus == ValueTimeStatus.NoValue ? null : PriceDate.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
}
