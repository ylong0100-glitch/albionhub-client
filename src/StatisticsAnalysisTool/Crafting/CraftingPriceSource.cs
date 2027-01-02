using StatisticsAnalysisTool.AlbionHub;
using StatisticsAnalysisTool.Common;
using StatisticsAnalysisTool.Enumerations;
using StatisticsAnalysisTool.ViewModels;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace StatisticsAnalysisTool.Crafting;

/// <summary>How the number in a price box came there.</summary>
public enum CraftingPriceWay
{
    None,

    /// <summary>The page picked it and keeps it up to date.</summary>
    Automatic,

    /// <summary>The player picked a market in the list: that market's price, kept up to date.</summary>
    Picked,

    /// <summary>Typed by hand: never changed by the page.</summary>
    Typed,

    /// <summary>From a saved crafting: stays until the player asks for new prices.</summary>
    Saved
}

/// <summary>AlbionHub: one price box of the crafting page: where its number comes from, the line under it, and its list.</summary>
public class CraftingPriceSource(CraftingPricePreference preference) : BaseViewModel
{
    private bool _isFilling;

    public CraftingPricePreference Preference { get; } = preference;

    public CraftingPriceWay Way { get; private set; }

    /// <summary>The price the number was taken from; null when it was typed or saved.</summary>
    public CraftingSellPriceOption Option { get; private set; }

    /// <summary>The item's price on the market, also when the box counts a raised animal; 0 when none is known.</summary>
    public decimal MarketPrice { get; private set; }

    public ObservableCollection<CraftingSellPriceOption> Options { get; } = [];

    /// <summary>「绿城 · 12 分钟前 · 游戏内查看」.</summary>
    public string Note
    {
        get;
        private set
        {
            if (field == value)
            {
                return;
            }

            field = value;
            OnPropertyChanged();
        }
    }
    = string.Empty;

    public ValueTimeStatus NoteStatus
    {
        get;
        private set
        {
            field = value;
            OnPropertyChanged();
        }
    }
    = ValueTimeStatus.NoValue;

    /// <summary>Newer prices: the list, the line under the box and, unless it was typed or saved, its number.</summary>
    /// <param name="animalCost">What grown animals are counted with: "" the market, "plain" or "nurtured" raising them.</param>
    /// <param name="isListOpen">The player is choosing: the list stays as it is.</param>
    /// <param name="write">Puts a number into the box.</param>
    public void Take(IReadOnlyCollection<CraftingSellPriceOption> options, MarketLocation market, string animalCost, bool isListOpen, Action<decimal> write)
    {
        var onMarket = CraftingPrices.Best(options, market, Preference);
        var raised = string.IsNullOrEmpty(animalCost) ? null : options.FirstOrDefault(o => o.Kind == CraftingPriceKind.Raised && o.IsNurtured == (animalCost == "nurtured"));
        var best = raised ?? onMarket;
        MarketPrice = onMarket?.Price ?? 0m;

        if (!isListOpen)
        {
            Options.Clear();
            if (options.Count > 0)
            {
                Options.Add(new CraftingSellPriceOption
                {
                    Kind = CraftingPriceKind.Automatic,
                    LocationName = AlbionHubText.Get("AH_PRICE_AUTO"),
                    Price = best?.Price ?? 0m,
                    DetailText = best?.LocationName ?? AlbionHubText.Get("AH_PRICE_AUTO_NONE"),
                    Instead = best
                });
            }

            foreach (var option in options)
            {
                Options.Add(option);
            }
        }

        switch (Way)
        {
            case CraftingPriceWay.None:
            case CraftingPriceWay.Automatic:
                Way = CraftingPriceWay.Automatic;
                Put(best ?? Option, write);
                break;

            case CraftingPriceWay.Picked:
                Put(CraftingPrices.Again(options, Option) ?? Option, write);
                break;
        }

        Tell(market);
    }

    /// <summary>A line of the list was clicked.</summary>
    public void Select(CraftingSellPriceOption option, MarketLocation market, Action<decimal> write)
    {
        var chosen = option?.Kind == CraftingPriceKind.Automatic ? option.Instead : option;
        if (chosen == null)
        {
            return;
        }

        Way = option.Kind == CraftingPriceKind.Automatic ? CraftingPriceWay.Automatic : CraftingPriceWay.Picked;
        Put(chosen, write);
        Tell(market);
    }

    /// <summary>The number in the box has changed: by hand, unless the page put it there itself.</summary>
    public void Changed()
    {
        if (_isFilling)
        {
            return;
        }

        Way = CraftingPriceWay.Typed;
        Option = null;
        Tell(MarketLocation.Unknown);
    }

    /// <summary>The number belongs to a saved crafting.</summary>
    public void KeepSaved()
    {
        Way = CraftingPriceWay.Saved;
        Option = null;
        Tell(MarketLocation.Unknown);
    }

    /// <summary>The player asks for new prices: what was saved is replaced, what was typed stays.</summary>
    public void Renew()
    {
        if (Way == CraftingPriceWay.Saved)
        {
            Way = CraftingPriceWay.Automatic;
        }
    }

    public void Reset()
    {
        Way = CraftingPriceWay.None;
        Option = null;
        MarketPrice = 0m;
        Options.Clear();
        Note = string.Empty;
        NoteStatus = ValueTimeStatus.NoValue;
    }

    private void Put(CraftingSellPriceOption option, Action<decimal> write)
    {
        Option = option;
        if (option == null)
        {
            return;
        }

        _isFilling = true;
        try
        {
            write(option.Price);
        }
        finally
        {
            _isFilling = false;
        }
    }

    private void Tell(MarketLocation market)
    {
        Note = Way switch
        {
            CraftingPriceWay.None => string.Empty,
            CraftingPriceWay.Typed => AlbionHubText.Get("AH_PRICE_TYPED"),
            CraftingPriceWay.Saved => AlbionHubText.Get("AH_PRICE_SAVED"),
            _ => CraftingPrices.Note(Option, market, Preference)
        };
        NoteStatus = Option?.PriceDateStatus ?? ValueTimeStatus.NoValue;
    }
}
