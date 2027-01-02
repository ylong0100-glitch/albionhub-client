using Serilog;
using StatisticsAnalysisTool.AlbionHub;
using StatisticsAnalysisTool.Common;
using StatisticsAnalysisTool.Common.UserSettings;
using StatisticsAnalysisTool.Diagnostics;
using StatisticsAnalysisTool.Enumerations;
using StatisticsAnalysisTool.GameFileData;
using StatisticsAnalysisTool.Localization;
using StatisticsAnalysisTool.Models;
using StatisticsAnalysisTool.ViewModels;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;

namespace StatisticsAnalysisTool.Crafting;

public class CraftingBindings : BaseViewModel
{
    private static readonly HashSet<string> ExcludedCraftingItemShopCategoryIds = new(StringComparer.OrdinalIgnoreCase)
    {
        "artefact",
        "artefacts",
        "crafting",
        "farmable",
        "farming",
        "furniture"
    };

    /// <summary>AlbionHub: while the page is open, prices older than this are asked for again.</summary>
    private static readonly TimeSpan PricesLast = TimeSpan.FromMinutes(5);

    private readonly CraftingCalculator _calculator = new();
    private readonly CraftingRecipeResolver _recipeResolver = new();
    private readonly CraftingStationFeeService _stationFeeService = new();
    private readonly SavedCraftingController _controller = new();
    private string _itemSearchText;
    private string _craftingLocationSearchText;
    private CategoryDropdownItem _selectedItemShopCategory;
    private CategoryDropdownItem _selectedItemShopSubCategory1;
    private CategoryDropdownItem _selectedItemShopSubCategory2;
    private int _amountCrafted = 1;
    private bool _isLoading;
    private bool _isUpdatingPercentInputText;
    private string _returnRatePercentText = FormatPercentInput(0m);
    private string _salesTaxPercentText = FormatPercentInput(4m);
    private string _setupFeePercentText = FormatPercentInput(2.5m);
    private int _priceOptionRequestVersion;
    private int _priceRequestVersion;
    private DateTime _pricesAskedAt;
    private Dictionary<string, MarketPrices.Answer> _prices = new(StringComparer.Ordinal);
    private DispatcherTimer _priceTimer;
    private bool _savedSellsToOrder;
    private BlackMarketBindings _blackMarket;
    private LossExplorerBindings _lossExplorer;

    public CraftingBindings()
    {
        var craftableItems = ItemController.Items
            .Where(_recipeResolver.IsCraftable)
            .OrderBy(x => x.LocalizedName)
            .ToList();
        CraftableItems = new ObservableCollection<Item>(craftableItems);
        LoadCategoriesToDropdown(craftableItems);
        CraftableItemsView = CollectionViewSource.GetDefaultView(CraftableItems);
        CraftableItemsView.Filter = FilterCraftableItem;
        SelectedDailyBonus = DailyBonusOptions.First();
        SelectedHideoutBonus = HideoutBonusOptions.First();
        RefreshCraftingLocations(null);
        AlbionHubModule.Looks.Changed += OnPricesSeen;
    }

    public ObservableCollection<Item> CraftableItems { get; }

    public ICollectionView CraftableItemsView { get; }

    public ObservableCollection<CraftingResourceEntry> Resources { get; } = [];

    public ObservableCollection<SavedCrafting> SavedCraftings { get; } = [];

    public ObservableCollection<CraftingItemSearchResult> ListBoxItemSearchItems { get; } = [];

    public ObservableCollection<CraftingLocationOption> CraftingLocations { get; } = [];

    public ObservableCollection<CraftingLocationOption> ListBoxCraftingLocationItems { get; } = [];

    /// <summary>AlbionHub: where the sell price comes from, and the other prices known.</summary>
    public CraftingPriceSource OutputPrice { get; } = new(CraftingPricePreference.HigherIsBetter);

    /// <summary>AlbionHub: the last market list read in the game (the line under the buttons).</summary>
    public AlbionHubStatus MarketStatus => AlbionHubModule.Status;

    public ObservableCollection<CategoryDropdownItem> ItemShopCategories { get; } = [];

    public ObservableCollection<CategoryDropdownItem> ItemSubCategories1 { get; private set; } = [];

    public ObservableCollection<CategoryDropdownItem> ItemSubCategories2 { get; private set; } = [];

    public LossExplorerBindings LossExplorer => IsLossExplorerEnabled ? _lossExplorer ??= new LossExplorerBindings() : null;

    public BlackMarketBindings BlackMarket => IsBlackMarketEnabled ? _blackMarket ??= new BlackMarketBindings() : null;

    public bool IsLossExplorerEnabled => SettingsController.CurrentSettings.LossExplorer;

    public bool IsBlackMarketEnabled => SettingsController.CurrentSettings.Bm;

    public Visibility LossExplorerTabVisibility => IsLossExplorerEnabled.BoolToVisibility();

    public Visibility BlackMarketTabVisibility => IsBlackMarketEnabled.BoolToVisibility();

    public CraftingDailyBonusOption[] DailyBonusOptions { get; } =
    [
        new()
        {
            Name = TranslationNone,
            BonusPercent = 0m
        },
        new()
        {
            Name = "10%",
            BonusPercent = 10m
        },
        new()
        {
            Name = "20%",
            BonusPercent = 20m
        }
    ];

    public CraftingHideoutBonusOption[] HideoutBonusOptions { get; } = HideoutData.GetHideoutBonusOptions();

    /// <summary>AlbionHub: first the best price of all markets, then the markets as players call them.</summary>
    public KeyValuePair<MarketLocation, string>[] MarketLocations { get; } =
    [
        new(MarketLocation.Unknown, AlbionHubText.Get("AH_MARKET_BEST")),
        .. Locations.OnceMarketLocations.Select(x => new KeyValuePair<MarketLocation, string>(x.Key, AlbionHubText.MarketName(Locations.GetParameterName(x.Key) ?? x.Value)))
    ];

    public Dictionary<ItemTier, string> ItemTiers => FrequentlyValues.ItemTiers;

    public Dictionary<ItemLevel, string> ItemLevels => FrequentlyValues.ItemLevels;

    public Item SelectedItem
    {
        get;
        set
        {
            if (field == value)
            {
                return;
            }

            field = value;
            OnPropertyChanged();
            CloseAllPriceOptionPopups();
            ApplySelectedItem(value);
        }
    }

    public SavedCrafting SelectedSavedCrafting
    {
        get;
        set
        {
            field = value;
            OnPropertyChanged();
        }
    }

    public string ItemSearchText
    {
        get => _itemSearchText;
        set
        {
            _itemSearchText = value;

            if (!_isLoading && SelectedItem != null && !string.Equals(SelectedItem.LocalizedName, value, StringComparison.Ordinal))
            {
                SelectedItem = null;
            }

            CraftableItemsView?.Refresh();
            UpdateItemSearchListBox(value, true);
            OnPropertyChanged();
        }
    }

    public bool IsItemSearchPopupOpen
    {
        get;
        set
        {
            field = value;
            OnPropertyChanged();
        }
    }

    public string CraftingLocationSearchText
    {
        get => _craftingLocationSearchText;
        set
        {
            _craftingLocationSearchText = value;
            UpdateCraftingLocationListBox(value);
            OnPropertyChanged();
        }
    }

    public bool IsCraftingLocationPopupOpen
    {
        get;
        set
        {
            field = value;
            OnPropertyChanged();
        }
    }

    public bool IsSellPricePopupOpen
    {
        get;
        set
        {
            field = value;
            OnPropertyChanged();
        }
    }

    public CategoryDropdownItem SelectedItemShopCategory
    {
        get => _selectedItemShopCategory;
        set
        {
            _selectedItemShopCategory = value;
            ItemSubCategories1 = ToCategoryDropdownItems(ItemController.GetSubCategories1(value?.Id));
            SelectedItemShopSubCategory1 = null;
            RefreshItemSearchFilters();
            OnPropertyChanged();
            OnPropertyChanged(nameof(ItemSubCategories1));
        }
    }

    public CategoryDropdownItem SelectedItemShopSubCategory1
    {
        get => _selectedItemShopSubCategory1;
        set
        {
            _selectedItemShopSubCategory1 = value;
            ItemSubCategories2 = ToCategoryDropdownItems(ItemController.GetSubCategories2(SelectedItemShopCategory?.Id, value?.Id));
            SelectedItemShopSubCategory2 = null;
            RefreshItemSearchFilters();
            OnPropertyChanged();
            OnPropertyChanged(nameof(ItemSubCategories2));
        }
    }

    public CategoryDropdownItem SelectedItemShopSubCategory2
    {
        get => _selectedItemShopSubCategory2;
        set
        {
            _selectedItemShopSubCategory2 = value;
            RefreshItemSearchFilters();
            OnPropertyChanged();
        }
    }

    public ItemTier SelectedItemTier
    {
        get;
        set
        {
            field = value;
            RefreshItemSearchFilters();
            OnPropertyChanged();
        }
    }
    = ItemTier.Unknown;

    public ItemLevel SelectedItemLevel
    {
        get;
        set
        {
            field = value;
            RefreshItemSearchFilters();
            OnPropertyChanged();
        }
    }
    = ItemLevel.Unknown;

    public int CraftingRuns
    {
        get;
        set
        {
            field = Math.Max(1, value);
            Recalculate();
            OnPropertyChanged();
        }
    }
    = 1;

    public bool UsesFocus
    {
        get;
        set
        {
            field = value;
            ApplySelectedCraftingLocationReturnRate();
            OnPropertyChanged();
            OnPropertyChanged(nameof(SelectedCraftingLocationBonusSummary));
        }
    }

    public decimal ReturnRatePercent
    {
        get;
        set
        {
            field = Math.Clamp(value, 0m, 100m);
            UpdatePercentInputText(nameof(ReturnRatePercentText), field);
            Recalculate();
            OnPropertyChanged();
        }
    }

    public string ReturnRatePercentText
    {
        get => _returnRatePercentText;
        set
        {
            if (_returnRatePercentText == value)
            {
                return;
            }

            _returnRatePercentText = value;
            UpdatePercentValueFromInput(value, percent => ReturnRatePercent = percent);
            OnPropertyChanged();
        }
    }

    public CraftingLocationOption SelectedCraftingLocation
    {
        get;
        set
        {
            field = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SelectedCraftingLocationBonusSummary));
        }
    }

    public CraftingDailyBonusOption SelectedDailyBonus
    {
        get;
        set
        {
            field = value ?? DailyBonusOptions.First();
            ApplySelectedCraftingLocationReturnRate();
            OnPropertyChanged();
            OnPropertyChanged(nameof(SelectedCraftingLocationBonusSummary));
        }
    }

    public CraftingHideoutBonusOption SelectedHideoutBonus
    {
        get;
        set
        {
            field = value ?? HideoutBonusOptions.First();
            ApplySelectedCraftingLocationReturnRate();
            OnPropertyChanged();
            OnPropertyChanged(nameof(SelectedCraftingLocationBonusSummary));
        }
    }

    public string SelectedCraftingLocationBonusSummary =>
        SelectedCraftingLocation == null ? string.Empty : TranslationBonus + " " + EffectiveCraftingBonusPercent.ToString("N2") + "%"
                         + (UsesFocus ? " | " + TranslationFocus + " +" + CraftingLocationData.FocusProductionBonusPercent.ToString("N2") + "%" : string.Empty)
                         + "\n" + TranslationExpectedRrr + " " + GetSelectedCraftingLocationReturnRate().ToString("N2") + "%";

    public decimal EffectiveCraftingBonusPercent => (SelectedCraftingLocation?.TotalProductionBonusPercent ?? 0m) + (SelectedDailyBonus?.BonusPercent ?? 0m) + GetSelectedHideoutBonusPercent();

    public MarketLocation SelectedMarketLocation
    {
        get;
        set
        {
            field = value;
            OnPropertyChanged();
            ApplyPrices();
        }
    }
    = MarketLocation.Unknown;

    public decimal StationFee
    {
        get;
        set
        {
            field = Math.Max(0m, value);
            Recalculate();
            OnPropertyChanged();
        }
    }

    public decimal SalesTaxPercent
    {
        get;
        set
        {
            field = Math.Clamp(value, 0m, 100m);
            UpdatePercentInputText(nameof(SalesTaxPercentText), field);
            Recalculate();
            OnPropertyChanged();
        }
    }
    = 4m;

    public string SalesTaxPercentText
    {
        get => _salesTaxPercentText;
        set
        {
            if (_salesTaxPercentText == value)
            {
                return;
            }

            _salesTaxPercentText = value;
            UpdatePercentValueFromInput(value, percent => SalesTaxPercent = percent);
            OnPropertyChanged();
        }
    }

    public decimal SetupFeePercent
    {
        get;
        set
        {
            field = Math.Clamp(value, 0m, 100m);
            UpdatePercentInputText(nameof(SetupFeePercentText), field);
            Recalculate();
            OnPropertyChanged();
        }
    }
    = 2.5m;

    public string SetupFeePercentText
    {
        get => _setupFeePercentText;
        set
        {
            if (_setupFeePercentText == value)
            {
                return;
            }

            _setupFeePercentText = value;
            UpdatePercentValueFromInput(value, percent => SetupFeePercent = percent);
            OnPropertyChanged();
        }
    }

    public decimal OtherCosts
    {
        get;
        set
        {
            field = Math.Max(0m, value);
            Recalculate();
            OnPropertyChanged();
        }
    }

    public decimal OutputUnitPrice
    {
        get;
        set
        {
            var price = Math.Max(0m, value);
            if (field == price)
            {
                return;
            }

            field = price;
            OutputPrice.Changed();
            Recalculate();
            OnPropertyChanged();
        }
    }

    /// <summary>AlbionHub: what one crafting eats at the station, by which the fee is charged.</summary>
    public string StationNote
    {
        get;
        private set
        {
            field = value;
            OnPropertyChanged();
        }
    }
    = string.Empty;

    /// <summary>AlbionHub: for materials the player already has: sold as they are against crafted and sold.</summary>
    public string MaterialsAtHandText
    {
        get;
        private set
        {
            field = value;
            OnPropertyChanged();
        }
    }
    = string.Empty;

    public string Notes
    {
        get;
        set
        {
            field = value;

            if (!_isLoading
                && SelectedSavedCrafting != null
                && string.Equals(SelectedSavedCrafting.ItemUniqueName, SelectedItem?.UniqueName, StringComparison.Ordinal))
            {
                SelectedSavedCrafting.Notes = value;
            }

            OnPropertyChanged();
        }
    }

    public CraftingJournalEntry Journal
    {
        get;
        set
        {
            field?.ValuesChanged = null;

            field = value;

            field?.ValuesChanged = Recalculate;

            Recalculate();
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasJournal));
        }
    }

    public CraftingCalculationResult Calculation
    {
        get;
        set
        {
            field = value;
            OnPropertyChanged();
        }
    }
    = new();

    public string StatusText
    {
        get;
        set
        {
            field = value;
            OnPropertyChanged();
        }
    }

    public ICommand NewCommand => field ??= new CommandHandler(_ => NewCrafting(), true);

    public ICommand SaveCommand => field ??= new CommandHandler(_ => SaveCurrentAsync(), true);

    public ICommand DeleteCommand => field ??= new CommandHandler(_ => DeleteSelectedAsync(), true);

    public ICommand LoadSelectedCommand => field ??= new CommandHandler(LoadSelectedCrafting, true);

    public ICommand LoadPricesCommand => field ??= new CommandHandler(_ => LoadPricesAsync(), true);

    public static string TranslationBreakEven => LocalizationController.Translation("BREAK_EVEN_PRICE");
    public static string TranslationBlackMarket => LocalizationController.Translation("BLACK_MARKET");
    public static string TranslationBonus => LocalizationController.Translation("BONUS");
    public static string TranslationChanged => LocalizationController.Translation("CHANGED");
    public static string TranslationCosts => LocalizationController.Translation("COSTS");
    public static string TranslationCrafting => LocalizationController.Translation("CRAFTING");
    public static string TranslationCraftingLocation => LocalizationController.Translation("CRAFTING_LOCATION");
    public static string TranslationDailyBonusRrr => LocalizationController.Translation("DAILY_BONUS_RRR");
    public static string TranslationDelete => LocalizationController.Translation("DELETE");
    public static string TranslationDetails => LocalizationController.Translation("DETAILS");
    public static string TranslationEmpty => LocalizationController.Translation("EMPTY");
    public static string TranslationEmptyPrice => LocalizationController.Translation("EMPTY_PRICE");
    public static string TranslationExpectedReturn => LocalizationController.Translation("EXPECTED_RETURN");
    public static string TranslationExpectedRrr => LocalizationController.Translation("EXPECTED_RRR");
    public static string TranslationFocus => LocalizationController.Translation("FOCUS");
    public static string TranslationFull => LocalizationController.Translation("FULL");
    public static string TranslationFullPrice => LocalizationController.Translation("FULL_PRICE");
    public static string TranslationGross => LocalizationController.Translation("GROSS");
    public static string TranslationGrossMaterials => LocalizationController.Translation("GROSS_MATERIALS");
    public static string TranslationHideoutBonus => LocalizationController.Translation("HIDEOUT_BONUS");
    public static string TranslationIcon => LocalizationController.Translation("ICON");
    public static string TranslationItem => LocalizationController.Translation("ITEM");
    public static string TranslationItemCrafting => AlbionHubText.Joined(TranslationItem, TranslationCrafting);
    public static string TranslationJournalCosts => LocalizationController.Translation("JOURNAL_COSTS");
    public static string TranslationJournalRevenue => LocalizationController.Translation("JOURNAL_REVENUE");
    public static string TranslationJournals => LocalizationController.Translation("JOURNALS");
    public static string TranslationMainCosts => LocalizationController.Translation("MAIN_COSTS");
    public static string TranslationNet => LocalizationController.Translation("NET");
    public static string TranslationNetCost => LocalizationController.Translation("NET_COST");
    public static string TranslationNetMaterials => LocalizationController.Translation("NET_MATERIALS");
    public static string TranslationNew => LocalizationController.Translation("NEW");
    public static string TranslationNone => LocalizationController.Translation("NONE");
    public static string TranslationNonReturnable => LocalizationController.Translation("NON_RETURNABLE");
    public static string TranslationNotes => LocalizationController.Translation("NOTES");
    public static string TranslationNumberOfRuns => LocalizationController.Translation("NUMBER_OF_RUNS");
    public static string TranslationOtherCosts => LocalizationController.Translation("OTHER_COSTS");
    public static string TranslationOutput => LocalizationController.Translation("OUTPUT");
    public static string TranslationPartial => LocalizationController.Translation("PARTIAL");
    public static string TranslationPrice => LocalizationController.Translation("PRICE");
    public static string TranslationPriceMarket => LocalizationController.Translation("PRICE_MARKET");
    public static string TranslationPrices => LocalizationController.Translation("PRICES");
    public static string TranslationProfit => LocalizationController.Translation("PROFIT");
    public static string TranslationProfitPerItem => LocalizationController.Translation("PROFIT_PER_ITEM");
    public static string TranslationResource => LocalizationController.Translation("RESOURCE");
    public static string TranslationResources => LocalizationController.Translation("RESOURCES");
    public static string TranslationResults => LocalizationController.Translation("RESULTS");
    public static string TranslationReturnRatePercent => LocalizationController.Translation("RETURN_RATE_PERCENT");
    public static string TranslationRevenue => LocalizationController.Translation("REVENUE");
    public static string TranslationRoi => LocalizationController.Translation("ROI");
    public static string TranslationSalesGross => LocalizationController.Translation("SALES_GROSS");
    public static string TranslationSalesTax => LocalizationController.Translation("SALES_TAX");
    public static string TranslationSalesNet => LocalizationController.Translation("SALES_NET");
    public static string TranslationSalesTaxPercent => LocalizationController.Translation("SALES_TAX_PERCENT");
    public static string TranslationSave => LocalizationController.Translation("SAVE");
    public static string TranslationSavedCraftings => LocalizationController.Translation("SAVED_CRAFTINGS");
    public static string TranslationSellPrice => LocalizationController.Translation("SELL_PRICE");
    public static string TranslationSetupFee => LocalizationController.Translation("SETUP_FEE");
    public static string TranslationSilver => LocalizationController.Translation("SILVER");
    public static string TranslationStation => LocalizationController.Translation("STATION");
    public static string TranslationStationFee => LocalizationController.Translation("STATION_FEE");
    public static string TranslationStationFeeTooltip => LocalizationController.Translation("CRAFTING_STATION_FEE_TOOLTIP");
    public static string TranslationTier => LocalizationController.Translation("TIER");
    public static string TranslationTotalCosts => LocalizationController.Translation("TOTAL_COSTS");
    public static string TranslationType => LocalizationController.Translation("TYPE");
    public static string TranslationWeightAfter => LocalizationController.Translation("WEIGHT_AFTER");
    public static string TranslationWeightBefore => LocalizationController.Translation("WEIGHT_BEFORE");

    public static string TranslationBreakEvenTooltip => LocalizationController.Translation("CRAFTING_RESULT_BREAK_EVEN_TOOLTIP");
    public static string TranslationGrossMaterialsTooltip => LocalizationController.Translation("CRAFTING_RESULT_GROSS_MATERIALS_TOOLTIP");
    public static string TranslationJournalCostsTooltip => LocalizationController.Translation("CRAFTING_RESULT_JOURNAL_COSTS_TOOLTIP");
    public static string TranslationJournalRevenueTooltip => LocalizationController.Translation("CRAFTING_RESULT_JOURNAL_REVENUE_TOOLTIP");
    public static string TranslationNetMaterialsTooltip => LocalizationController.Translation("CRAFTING_RESULT_NET_MATERIALS_TOOLTIP");
    public static string TranslationNonReturnableTooltip => LocalizationController.Translation("CRAFTING_RESULT_NON_RETURNABLE_TOOLTIP");
    public static string TranslationOutputTooltip => LocalizationController.Translation("CRAFTING_RESULT_OUTPUT_TOOLTIP");
    public static string TranslationOtherCostsTooltip => LocalizationController.Translation("CRAFTING_RESULT_OTHER_COSTS_TOOLTIP");
    public static string TranslationProfitPerItemTooltip => LocalizationController.Translation("CRAFTING_RESULT_PROFIT_PER_ITEM_TOOLTIP");
    public static string TranslationProfitTooltip => LocalizationController.Translation("CRAFTING_RESULT_PROFIT_TOOLTIP");
    public static string TranslationRoiTooltip => LocalizationController.Translation("CRAFTING_RESULT_ROI_TOOLTIP");
    public static string TranslationSalesGrossTooltip => LocalizationController.Translation("CRAFTING_RESULT_SALES_GROSS_TOOLTIP");
    public static string TranslationSalesNetTooltip => LocalizationController.Translation("CRAFTING_RESULT_SALES_NET_TOOLTIP");
    public static string TranslationSalesTaxTooltip => LocalizationController.Translation("CRAFTING_RESULT_SALES_TAX_TOOLTIP");
    public static string TranslationSetupFeeTooltip => LocalizationController.Translation("CRAFTING_RESULT_SETUP_FEE_TOOLTIP");
    public static string TranslationMarketRead => AlbionHubText.Get("AH_MARKET_READ");
    public static string TranslationMarketEncrypted => AlbionHubText.Get("AH_ENCRYPTED");

    public static string TranslationStationTooltip => LocalizationController.Translation("CRAFTING_RESULT_STATION_TOOLTIP");
    public static string TranslationTotalCostsTooltip => LocalizationController.Translation("CRAFTING_RESULT_TOTAL_COSTS_TOOLTIP");
    public static string TranslationWeightAfterTooltip => LocalizationController.Translation("CRAFTING_RESULT_WEIGHT_AFTER_TOOLTIP");
    public static string TranslationWeightBeforeTooltip => LocalizationController.Translation("CRAFTING_RESULT_WEIGHT_BEFORE_TOOLTIP");
    public static string TranslationResourceIconColumnTooltip => LocalizationController.Translation("CRAFTING_RESOURCE_ICON_COLUMN_TOOLTIP");
    public static string TranslationResourceNameColumnTooltip => LocalizationController.Translation("CRAFTING_RESOURCE_NAME_COLUMN_TOOLTIP");
    public static string TranslationResourceTypeColumnTooltip => LocalizationController.Translation("CRAFTING_RESOURCE_TYPE_COLUMN_TOOLTIP");
    public static string TranslationResourceGrossColumnTooltip => LocalizationController.Translation("CRAFTING_RESOURCE_GROSS_COLUMN_TOOLTIP");
    public static string TranslationResourceExpectedReturnColumnTooltip => LocalizationController.Translation("CRAFTING_RESOURCE_EXPECTED_RETURN_COLUMN_TOOLTIP");
    public static string TranslationResourceNetColumnTooltip => LocalizationController.Translation("CRAFTING_RESOURCE_NET_COLUMN_TOOLTIP");
    public static string TranslationResourcePriceColumnTooltip => LocalizationController.Translation("CRAFTING_RESOURCE_PRICE_COLUMN_TOOLTIP");
    public static string TranslationResourceNetCostColumnTooltip => LocalizationController.Translation("CRAFTING_RESOURCE_NET_COST_COLUMN_TOOLTIP");

    public bool HasJournal => Journal != null;

    public void SelectItemSearchResult(CraftingItemSearchResult searchResult)
    {
        if (searchResult?.Value == null)
        {
            return;
        }

        _itemSearchText = searchResult.Name;
        OnPropertyChanged(nameof(ItemSearchText));
        SelectedItem = searchResult.Value;
        IsItemSearchPopupOpen = false;
    }

    public void OpenItemSearch()
    {
        UpdateItemSearchListBox(ItemSearchText, true);
    }

    public void CloseItemSearch()
    {
        IsItemSearchPopupOpen = false;
    }

    public void OpenCraftingLocationSearch()
    {
        UpdateCraftingLocationListBox(CraftingLocationSearchText);
    }

    public void SelectCraftingLocation(CraftingLocationOption location)
    {
        if (location == null)
        {
            return;
        }

        SelectedCraftingLocation = location;
        _craftingLocationSearchText = location.DisplayName;
        OnPropertyChanged(nameof(CraftingLocationSearchText));
        IsCraftingLocationPopupOpen = false;
        ApplySelectedCraftingLocationReturnRate();
    }

    public async void OpenSellPriceOptions()
    {
        await OpenPriceListAsync(OutputPrice, isOpen => IsSellPricePopupOpen = isOpen);
    }

    public void SelectSellPriceOption(CraftingSellPriceOption sellPriceOption)
    {
        IsSellPricePopupOpen = false;
        OutputPrice.Select(sellPriceOption, SelectedMarketLocation, price => OutputUnitPrice = price);
        Recalculate();
    }

    public void CloseSellPriceOptions()
    {
        IsSellPricePopupOpen = false;
    }

    public async void OpenResourcePriceOptions(CraftingResourceEntry resource)
    {
        if (resource != null)
        {
            await OpenPriceListAsync(resource.Price, isOpen => resource.IsPricePopupOpen = isOpen);
        }
    }

    public void SelectResourcePriceOption(CraftingResourceEntry resource, CraftingSellPriceOption priceOption)
    {
        if (resource == null || priceOption == null)
        {
            return;
        }

        resource.IsPricePopupOpen = false;
        resource.Price.Select(priceOption, SelectedMarketLocation, price => resource.UnitPrice = price);
        RememberAnimalCost(resource, priceOption);
        Recalculate();
    }

    public async void OpenJournalEmptyPriceOptions()
    {
        if (Journal is { } journal)
        {
            await OpenPriceListAsync(journal.EmptyPrice, isOpen => journal.IsEmptyJournalPricePopupOpen = isOpen);
        }
    }

    public async void OpenJournalFullPriceOptions()
    {
        if (Journal is { } journal)
        {
            await OpenPriceListAsync(journal.FullPrice, isOpen => journal.IsFullJournalPricePopupOpen = isOpen);
        }
    }

    public void SelectJournalEmptyPriceOption(CraftingSellPriceOption priceOption)
    {
        if (Journal is not { } journal)
        {
            return;
        }

        journal.IsEmptyJournalPricePopupOpen = false;
        journal.EmptyPrice.Select(priceOption, SelectedMarketLocation, price => journal.EmptyJournalPrice = price);
        Recalculate();
    }

    public void SelectJournalFullPriceOption(CraftingSellPriceOption priceOption)
    {
        if (Journal is not { } journal)
        {
            return;
        }

        journal.IsFullJournalPricePopupOpen = false;
        journal.FullPrice.Select(priceOption, SelectedMarketLocation, price => journal.FullJournalPrice = price);
        Recalculate();
    }

    /// <summary>AlbionHub: the page is on the screen: the ages under the prices go on, and prices are asked for again every few minutes.</summary>
    public void SetPageVisible(bool isVisible)
    {
        if (!isVisible)
        {
            _priceTimer?.Stop();
            return;
        }

        if (_priceTimer == null)
        {
            _priceTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            _priceTimer.Tick += (_, _) => KeepPricesFresh();
        }

        _priceTimer.Start();
        KeepPricesFresh();
    }

    private void KeepPricesFresh()
    {
        if (SelectedItem == null)
        {
            return;
        }

        if (DateTime.UtcNow - _pricesAskedAt > PricesLast)
        {
            _ = RefreshPricesAsync();
        }
        else
        {
            ApplyPrices();
        }
    }

    /// <summary>The player has just seen a price of one of these items in the game (raised on the thread that reads the network).</summary>
    private void OnPricesSeen(IReadOnlyCollection<string> items)
    {
        _ = Application.Current?.Dispatcher.InvokeAsync(() =>
        {
            if (SelectedItem != null && GetPricedItems().Any(x => items.Contains(x)))
            {
                _ = RefreshPricesAsync();
            }
        });
    }

    private async Task OpenPriceListAsync(CraftingPriceSource source, Action<bool> show)
    {
        try
        {
            CloseAllPriceOptionPopups();
            var requestVersion = _priceOptionRequestVersion;
            if (SelectedItem == null)
            {
                return;
            }

            if (source.Options.Count == 0)
            {
                await RefreshPricesAsync();
            }

            if (requestVersion == _priceOptionRequestVersion)
            {
                show(source.Options.Count > 0);
            }
        }
        catch (Exception e)
        {
            DebugConsole.WriteError(MethodBase.GetCurrentMethod()?.DeclaringType, e);
            Log.Error(e, "Price options could not be loaded");
            show(false);
        }
    }

    /// <summary>A grown animal is counted the way the player chose last, also for the next mount.</summary>
    private static void RememberAnimalCost(CraftingResourceEntry resource, CraftingSellPriceOption option)
    {
        if (option.Kind == CraftingPriceKind.Automatic || resource.Price.Options.All(x => x.Kind != CraftingPriceKind.Raised))
        {
            return;
        }

        var cost = option.Kind != CraftingPriceKind.Raised ? string.Empty : option.IsNurtured ? "nurtured" : "plain";
        if (AlbionHubModule.Settings.AnimalCost == cost)
        {
            return;
        }

        AlbionHubModule.Settings.AnimalCost = cost;
        AlbionHubModule.Settings.Save();
    }

    private IEnumerable<string> GetPricedItems()
    {
        return new[] { SelectedItem?.UniqueName, Journal?.EmptyJournalUniqueName, Journal?.FullJournalUniqueName }
            .Concat(Resources.Select(x => x.UniqueName))
            .Where(x => !string.IsNullOrEmpty(x));
    }

    /// <summary>
    /// The prices of the item, its materials and its journals in one go. Those typed by hand stay. false: nobody answered, or
    /// another item was chosen meanwhile.
    /// </summary>
    private async Task<bool> RefreshPricesAsync(bool isAskedFor = false)
    {
        var item = SelectedItem;
        var requestVersion = ++_priceRequestVersion;
        if (item == null)
        {
            return false;
        }

        _pricesAskedAt = DateTime.UtcNow;
        var prices = await MarketPrices.OfAsync(GetPricedItems().ToList(), isAskedFor).ConfigureAwait(true);
        if (requestVersion != _priceRequestVersion || !ReferenceEquals(SelectedItem, item))
        {
            return false;
        }

        _prices = prices;
        ApplyPrices();
        return prices.Values.Any(x => !x.Failed);
    }

    private void ApplyPrices()
    {
        if (_isLoading || SelectedItem == null || _prices.Count == 0)
        {
            return;
        }

        TakePrices(OutputPrice, SelectedItem.UniqueName, IsSellPricePopupOpen, price => OutputUnitPrice = price);

        foreach (var resource in Resources)
        {
            TakePrices(resource.Price, resource.UniqueName, resource.IsPricePopupOpen, price => resource.UnitPrice = price);
        }

        if (Journal is { } journal)
        {
            TakePrices(journal.EmptyPrice, journal.EmptyJournalUniqueName, journal.IsEmptyJournalPricePopupOpen, price => journal.EmptyJournalPrice = price);
            TakePrices(journal.FullPrice, journal.FullJournalUniqueName, journal.IsFullJournalPricePopupOpen, price => journal.FullJournalPrice = price);
        }

        Recalculate();
    }

    private void TakePrices(CraftingPriceSource source, string uniqueName, bool isListOpen, Action<decimal> write)
    {
        if (_prices.TryGetValue(uniqueName ?? string.Empty, out var prices))
        {
            source.Take(
                CraftingPrices.Of(prices, source.Preference, SalesTaxPercent, SetupFeePercent, DateTime.UtcNow),
                SelectedMarketLocation,
                AlbionHubModule.Settings.AnimalCost,
                isListOpen,
                write);
        }
    }

    /// <summary>
    /// Sold to a buy order the item bears no setup fee. At the Black Market there is no other way: so also when a price was
    /// typed while the Black Market is the chosen one.
    /// </summary>
    private bool SellsToOrder()
    {
        return OutputPrice.Way switch
        {
            CraftingPriceWay.Saved => _savedSellsToOrder,
            CraftingPriceWay.Typed or CraftingPriceWay.None => SelectedMarketLocation == MarketLocation.BlackMarket,
            _ => OutputPrice.Option == null ? SelectedMarketLocation == MarketLocation.BlackMarket : OutputPrice.Option.Location == MarketLocation.BlackMarket
        };
    }

    private static bool SellsToOrder(SavedCrafting crafting)
    {
        return crafting.SellsToOrder || string.Equals(crafting.CraftingContext, Locations.GetParameterName(MarketLocation.BlackMarket), StringComparison.Ordinal);
    }

    private string GetStationNote(decimal nutritionPerRun)
    {
        return SelectedItem == null ? string.Empty
            : SelectedItem.Tier is > 0 and <= 2 ? AlbionHubText.Get("AH_STATION_FREE")
            : nutritionPerRun > 0m ? string.Format(CultureInfo.CurrentCulture, AlbionHubText.Get("AH_STATION_NOTE"), nutritionPerRun.ToString("#,0.##", CultureInfo.CurrentCulture))
            : string.Empty;
    }

    /// <summary>Empty as long as a price is missing.</summary>
    private string GetMaterialsAtHandText(CraftingCalculationResult result)
    {
        if (SelectedItem == null || OutputUnitPrice <= 0m || Resources.Count == 0)
        {
            return string.Empty;
        }

        var asTheyAre = 0m;
        foreach (var resource in Resources)
        {
            var price = resource.Price.Option?.Kind == CraftingPriceKind.Raised ? resource.Price.MarketPrice : resource.UnitPrice;
            if (price <= 0m)
            {
                return string.Empty;
            }

            asTheyAre += resource.NetQuantity * price;
        }

        asTheyAre = CraftingPrices.AfterFees(asTheyAre, SalesTaxPercent, SetupFeePercent);
        var crafted = result.SalesRevenueNet + result.JournalRevenue - result.StationFee - result.JournalCosts - result.OtherCosts;
        return string.Format(CultureInfo.CurrentCulture,
            AlbionHubText.Get(crafted >= asTheyAre ? "AH_HAND_MORE" : "AH_HAND_LESS"),
            asTheyAre.ToString("N0", CultureInfo.CurrentCulture),
            crafted.ToString("N0", CultureInfo.CurrentCulture),
            Math.Abs(crafted - asTheyAre).ToString("N0", CultureInfo.CurrentCulture));
    }

    public void CloseAllPriceOptionPopups()
    {
        _priceOptionRequestVersion++;
        IsSellPricePopupOpen = false;

        foreach (var resource in Resources)
        {
            resource.IsPricePopupOpen = false;
        }

        if (Journal == null)
        {
            return;
        }

        Journal.IsEmptyJournalPricePopupOpen = false;
        Journal.IsFullJournalPricePopupOpen = false;
    }

    public async Task LoadAsync()
    {
        var blackMarketLoadTask = IsBlackMarketEnabled ? BlackMarket.LoadAsync() : Task.CompletedTask;
        var lossExplorerCacheLoadTask = IsLossExplorerEnabled
            ? LossExplorer.LoadCachedDataAsync()
            : Task.CompletedTask;
        var craftings = await _controller.LoadAsync();
        SavedCraftings.Clear();

        foreach (var crafting in craftings)
        {
            PrepareSavedCrafting(crafting);
            SavedCraftings.Add(crafting);
        }

        await Task.WhenAll(blackMarketLoadTask, lossExplorerCacheLoadTask);
    }

    public async Task SaveInFileAsync()
    {
        var saveTasks = new List<Task>
        {
            _controller.SaveAsync(SavedCraftings)
        };

        if (IsBlackMarketEnabled && _blackMarket != null)
        {
            saveTasks.Add(_blackMarket.SaveInFileAsync());
        }

        await Task.WhenAll(saveTasks);
    }

    public void RefreshLossExplorerLocalization()
    {
        _lossExplorer?.RefreshLocalization();
    }

    public void DisposeLossExplorer()
    {
        _lossExplorer?.Dispose();
    }

    public void ResetItemFilters()
    {
        ItemSearchText = string.Empty;
        SelectedItemShopCategory = null;
        SelectedItemShopSubCategory1 = null;
        SelectedItemShopSubCategory2 = null;
        SelectedItemTier = ItemTier.Unknown;
        SelectedItemLevel = ItemLevel.Unknown;
    }

    private bool FilterCraftableItem(object value)
    {
        if (value is not Item item)
        {
            return false;
        }

        return ItemMatchesFilter(item)
               && (string.IsNullOrWhiteSpace(ItemSearchText) || ItemMatchesSearchText(item, ItemSearchText));
    }

    private void UpdateItemSearchListBox(string searchText, bool shouldOpenPopup)
    {
        ListBoxItemSearchItems.Clear();

        var filteredItems = CraftableItems
            .Where(x => ItemMatchesFilter(x)
                        && (string.IsNullOrWhiteSpace(searchText) || ItemMatchesSearchText(x, searchText)))
            .Take(50);

        foreach (var item in filteredItems)
        {
            ListBoxItemSearchItems.Add(new CraftingItemSearchResult
            {
                Name = item.LocalizedName,
                Icon = item.Icon,
                Value = item
            }
            );
        }

        IsItemSearchPopupOpen = shouldOpenPopup && ListBoxItemSearchItems.Count > 0;
    }

    private void UpdateCraftingLocationListBox(string searchText)
    {
        ListBoxCraftingLocationItems.Clear();

        var locations = CraftingLocations
            .Where(x => CraftingLocationMatchesSearchText(x, searchText))
            .Take(20)
            .ToList();

        foreach (var location in locations)
        {
            ListBoxCraftingLocationItems.Add(location);
        }

        IsCraftingLocationPopupOpen = ListBoxCraftingLocationItems.Count > 0;
    }

    private void RefreshItemSearchFilters()
    {
        CraftableItemsView?.Refresh();
        UpdateItemSearchListBox(ItemSearchText, false);
    }

    private void LoadCategoriesToDropdown(IEnumerable<Item> craftableItems)
    {
        var craftableCategoryIds = craftableItems
            .Select(x => x.FullItemInformation?.ShopCategory)
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var categories = ItemController.GetRootCategories()
            .Where(x => craftableCategoryIds.Contains(x.Id ?? string.Empty)
                        && !ExcludedCraftingItemShopCategoryIds.Contains(x.Id ?? string.Empty))
            .OrderBy(x => x.Value, StringComparer.Ordinal)
            .Select(x => new CategoryDropdownItem
            {
                Id = x.Id,
                Value = x.Value,
                DisplayName = LocalizationController.Translation("@MARKETPLACEGUI_ROLLOUT_SHOPCATEGORY_" + x.Id.ToUpperInvariant())
            });

        ItemShopCategories.Clear();
        ItemShopCategories.Add(CreateEmptyCategoryDropdownItem());

        foreach (var item in categories)
        {
            ItemShopCategories.Add(item);
        }
    }

    private static ObservableCollection<CategoryDropdownItem> ToCategoryDropdownItems(IEnumerable<(string Id, string Value)> source)
    {
        var items = new ObservableCollection<CategoryDropdownItem>
        {
            CreateEmptyCategoryDropdownItem()
        };

        if (source == null)
        {
            return items;
        }

        foreach (var item in source.Select(x =>
                 {
                     var id = x.Id ?? string.Empty;
                     var translationKey = string.IsNullOrWhiteSpace(id) ? "UNKNOWN" : id.ToUpperInvariant();
                     return new CategoryDropdownItem
                     {
                         Id = id,
                         Value = x.Value ?? string.Empty,
                         DisplayName = LocalizationController.Translation("@MARKETPLACEGUI_ROLLOUT_SHOPSUBCATEGORY_" + translationKey) ?? translationKey
                     };
                 }))
        {
            items.Add(item);
        }

        return items;
    }

    private static CategoryDropdownItem CreateEmptyCategoryDropdownItem()
    {
        return new CategoryDropdownItem
        {
            Id = string.Empty,
            Value = string.Empty,
            DisplayName = string.Empty
        };
    }

    private static bool ItemMatchesSearchText(Item item, string searchText)
    {
        return (item.LocalizedNameAndEnglish ?? item.UniqueName ?? string.Empty)
            .Contains(searchText, StringComparison.OrdinalIgnoreCase);
    }

    private static bool CraftingLocationMatchesSearchText(CraftingLocationOption location, string searchText)
    {
        if (location == null)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(searchText))
        {
            return true;
        }

        return (location.DisplayName ?? string.Empty).Contains(searchText, StringComparison.OrdinalIgnoreCase)
               || (location.ClusterId ?? string.Empty).Contains(searchText, StringComparison.OrdinalIgnoreCase);
    }

    private bool ItemMatchesFilter(Item item)
    {
        var categoryMatch = SelectedItemShopCategory == null || string.IsNullOrWhiteSpace(SelectedItemShopCategory.Id) || item.FullItemInformation?.ShopCategory == SelectedItemShopCategory.Id;
        var subCategory1Match = SelectedItemShopSubCategory1 == null || string.IsNullOrWhiteSpace(SelectedItemShopSubCategory1.Id) || item.FullItemInformation?.ShopSubCategory1 == SelectedItemShopSubCategory1.Id;
        var subCategory2Match = SelectedItemShopSubCategory2 == null || string.IsNullOrWhiteSpace(SelectedItemShopSubCategory2.Id) || item.FullItemInformation?.ShopSubCategory2 == SelectedItemShopSubCategory2.Id;
        var tierMatch = SelectedItemTier == ItemTier.Unknown || (ItemTier) item.Tier == SelectedItemTier;
        var levelMatch = SelectedItemLevel == ItemLevel.Unknown || (ItemLevel) item.Level == SelectedItemLevel;

        return categoryMatch && subCategory1Match && subCategory2Match && tierMatch && levelMatch;
    }

    private void ApplySelectedItem(Item item)
    {
        if (_isLoading)
        {
            return;
        }

        if (item == null)
        {
            ClearSelectedItemData();
            return;
        }

        _amountCrafted = _recipeResolver.GetAmountCrafted(item);
        ResetOutputPrice();
        RefreshCraftingLocations(item, SelectedCraftingLocation?.ClusterId);
        Resources.Clear();

        foreach (var resource in _recipeResolver.GetResources(item))
        {
            AddResource(resource);
        }

        Journal = _recipeResolver.GetJournal(item);
        Notes = string.Empty;
        Recalculate();
        _ = RefreshPricesAsync();
    }

    /// <summary>AlbionHub: the sell price belongs to the item chosen before (upstream left it in the box).</summary>
    private void ResetOutputPrice()
    {
        _prices = new Dictionary<string, MarketPrices.Answer>(StringComparer.Ordinal);
        _priceRequestVersion++;
        OutputUnitPrice = 0m;
        OutputPrice.Reset();
    }

    private void RefreshCraftingLocations(Item item, string selectedClusterId = null)
    {
        var locations = CraftingLocationData.GetCraftingLocations(item);
        var selectedId = selectedClusterId ?? SelectedCraftingLocation?.ClusterId;

        CraftingLocations.Clear();

        foreach (var location in locations)
        {
            CraftingLocations.Add(location);
        }

        SelectedCraftingLocation = CraftingLocations.FirstOrDefault(x => string.Equals(x.ClusterId, selectedId, StringComparison.OrdinalIgnoreCase))
                                   ?? CraftingLocations.FirstOrDefault(x => string.Equals(x.ClusterId, "3003", StringComparison.OrdinalIgnoreCase))
                                   ?? CraftingLocations.FirstOrDefault();
        _craftingLocationSearchText = SelectedCraftingLocation?.DisplayName;
        OnPropertyChanged(nameof(CraftingLocationSearchText));
        ApplySelectedCraftingLocationReturnRate();
        UpdateCraftingLocationListBox(_craftingLocationSearchText);
        IsCraftingLocationPopupOpen = false;
    }

    private void ApplySelectedCraftingLocationReturnRate()
    {
        if (_isLoading)
        {
            OnPropertyChanged(nameof(SelectedCraftingLocationBonusSummary));
            return;
        }

        ReturnRatePercent = GetSelectedCraftingLocationReturnRate();
        OnPropertyChanged(nameof(SelectedCraftingLocationBonusSummary));
    }

    private decimal GetSelectedCraftingLocationReturnRate()
    {
        return CraftingLocationData.GetExpectedReturnRatePercent(EffectiveCraftingBonusPercent, UsesFocus);
    }

    private decimal GetSelectedHideoutBonusPercent()
    {
        if (SelectedHideoutBonus == null || !IsHideoutCraftingLocation())
        {
            return 0m;
        }

        return SelectedHideoutBonus.GetBonusPercent(ShouldApplySpecialistHideoutBonus());
    }

    private bool IsHideoutCraftingLocation()
    {
        var clusterType = SelectedCraftingLocation?.ClusterType ?? string.Empty;
        var clusterId = SelectedCraftingLocation?.ClusterId ?? string.Empty;

        return clusterType.Contains("OPENPVP_BLACK", StringComparison.OrdinalIgnoreCase)
               || clusterType.Contains("TUNNEL", StringComparison.OrdinalIgnoreCase)
               || clusterId.StartsWith("TNL-", StringComparison.OrdinalIgnoreCase);
    }

    private bool ShouldApplySpecialistHideoutBonus()
    {
        return (SelectedCraftingLocation?.MatchingModifierPercent ?? 0m) > 0m;
    }

    private void UpdatePercentValueFromInput(string text, Action<decimal> updateValue)
    {
        if (_isUpdatingPercentInputText || IsPendingDecimalInput(text))
        {
            return;
        }

        if (TryParseDecimalInput(text, out var value))
        {
            updateValue(value);
        }
    }

    private void UpdatePercentInputText(string propertyName, decimal value)
    {
        if (_isUpdatingPercentInputText)
        {
            return;
        }

        var text = FormatPercentInput(value);
        var changed = false;

        switch (propertyName)
        {
            case nameof(ReturnRatePercentText) when _returnRatePercentText != text:
                _returnRatePercentText = text;
                changed = true;
                break;

            case nameof(SalesTaxPercentText) when _salesTaxPercentText != text:
                _salesTaxPercentText = text;
                changed = true;
                break;

            case nameof(SetupFeePercentText) when _setupFeePercentText != text:
                _setupFeePercentText = text;
                changed = true;
                break;
        }

        if (!changed)
        {
            return;
        }

        try
        {
            _isUpdatingPercentInputText = true;
            OnPropertyChanged(propertyName);
        }
        finally
        {
            _isUpdatingPercentInputText = false;
        }
    }

    private static bool TryParseDecimalInput(string text, out decimal value)
    {
        const NumberStyles numberStyles = NumberStyles.AllowLeadingSign
                                         | NumberStyles.AllowDecimalPoint
                                         | NumberStyles.AllowLeadingWhite
                                         | NumberStyles.AllowTrailingWhite;

        if (decimal.TryParse(text, numberStyles, CultureInfo.CurrentCulture, out value))
        {
            return true;
        }

        return decimal.TryParse(NormalizeDecimalSeparator(text), numberStyles, CultureInfo.CurrentCulture, out value);
    }

    private static bool IsPendingDecimalInput(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        return GetDecimalSeparators().Any(text.EndsWith);
    }

    private static string NormalizeDecimalSeparator(string text)
    {
        var decimalSeparator = CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator;
        var alternateDecimalSeparator = decimalSeparator == "," ? "." : ",";

        if (text.Contains(decimalSeparator, StringComparison.Ordinal)
            || !text.Contains(alternateDecimalSeparator, StringComparison.Ordinal))
        {
            return text;
        }

        return text.Replace(alternateDecimalSeparator, decimalSeparator);
    }

    private static string FormatPercentInput(decimal value)
    {
        return value.ToString("0.##", CultureInfo.CurrentCulture);
    }

    private static string[] GetDecimalSeparators()
    {
        var decimalSeparator = CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator;

        return decimalSeparator switch
        {
            "," => [",", "."],
            "." => [".", ","],
            _ => [decimalSeparator, ",", "."]
        };
    }

    private void AddResource(CraftingResourceEntry resource)
    {
        resource.ValuesChanged = Recalculate;
        Resources.Add(resource);
    }

    private void Recalculate()
    {
        if (_isLoading)
        {
            return;
        }

        var calculationInput = CreateCalculationInput();
        Calculation = _calculator.Calculate(calculationInput);
        ApplyCalculationToBindings(Calculation);
        StationNote = GetStationNote(calculationInput.NutritionConsumedPerRun);
        MaterialsAtHandText = GetMaterialsAtHandText(Calculation);
    }

    private CraftingCalculationInput CreateCalculationInput()
    {
        return new CraftingCalculationInput
        {
            ItemUniqueName = SelectedItem?.UniqueName,
            CraftingRuns = Math.Max(1, CraftingRuns),
            AmountCrafted = Math.Max(1, _amountCrafted),
            ReturnRatePercent = ReturnRatePercent,
            UsesFocus = UsesFocus,
            OutputUnitPrice = OutputUnitPrice,
            StationFee = StationFee,
            NutritionConsumedPerRun = _stationFeeService.GetNutritionConsumedPerRun(SelectedItem),
            SalesTaxPercent = SalesTaxPercent,
            SetupFeePercent = SellsToOrder() ? 0m : SetupFeePercent,
            JournalSetupFeePercent = SetupFeePercent,
            OtherCosts = OtherCosts,
            OutputUnitWeight = ItemController.GetWeight(SelectedItem?.FullItemInformation),
            Resources = Resources
                .Select(x =>
                {
                    return new CraftingResourceInput
                    {
                        UniqueName = x.UniqueName,
                        QuantityPerRun = x.QuantityPerRun,
                        UnitPrice = x.UnitPrice,
                        UnitWeight = x.UnitWeight,
                        IsReturnable = x.IsReturnable,
                        MaxReturnQuantityPerRun = x.MaxReturnQuantityPerRun,
                        ResourceKind = x.ResourceKind
                    }
                    ;
                }
                )
                .ToList(),
            Journal = Journal == null
                ? null
                : new CraftingJournalInput
                {
                    EmptyJournalUniqueName = Journal.EmptyJournalUniqueName,
                    FullJournalUniqueName = Journal.FullJournalUniqueName,
                    FamePerRun = Journal.FamePerRun,
                    MaxFamePerJournal = Journal.MaxFamePerJournal,
                    EmptyJournalPrice = Journal.EmptyJournalPrice,
                    FullJournalPrice = Journal.FullJournalPrice,
                    UnitWeight = Journal.UnitWeight
                }
        }
        ;
    }

    private void ApplyCalculationToBindings(CraftingCalculationResult result)
    {
        foreach (var resourceResult in result.Resources)
        {
            var resource = Resources.FirstOrDefault(x => x.UniqueName == resourceResult.UniqueName);
            if (resource == null)
            {
                continue;
            }

            resource.GrossQuantity = resourceResult.GrossQuantity;
            resource.ExpectedReturnQuantity = resourceResult.ExpectedReturnQuantity;
            resource.NetQuantity = resourceResult.NetQuantity;
            resource.GrossCost = resourceResult.GrossCost;
            resource.NetCost = resourceResult.NetCost;
        }

        if (Journal != null && result.Journal != null)
        {
            Journal.RequiredEmptyJournals = result.Journal.RequiredEmptyJournals;
            Journal.ExpectedFullJournals = result.Journal.ExpectedFullJournals;
            Journal.PartialJournalPercent = result.Journal.PartialJournalPercent;
            Journal.TotalEmptyJournalCosts = result.Journal.TotalEmptyJournalCosts;
            Journal.TotalFullJournalRevenue = result.Journal.TotalFullJournalRevenue;
        }
    }

    private async void SaveCurrentAsync()
    {
        try
        {
            if (!CanSaveCurrentCrafting())
            {
                StatusText = LocalizationController.Translation("CRAFTING_SELECT_ITEM_BEFORE_SAVING");
                return;
            }

            var savedCrafting = CreateSavedCrafting();
            var existing = SavedCraftings.FirstOrDefault(x => x.Id == savedCrafting.Id);
            if (existing != null)
            {
                var index = SavedCraftings.IndexOf(existing);
                SavedCraftings[index] = savedCrafting;
            }
            else
            {
                SavedCraftings.Insert(0, savedCrafting);
            }

            await _controller.SaveAsync(SavedCraftings);
            SelectedSavedCrafting = savedCrafting;
            StatusText = LocalizationController.Translation("CRAFTING_SAVED");
        }
        catch (Exception e)
        {
            Log.Error(e, "Error saving crafting");
        }
    }

    private SavedCrafting CreateSavedCrafting()
    {
        var id = SelectedSavedCrafting?.ItemUniqueName == SelectedItem?.UniqueName ? SelectedSavedCrafting.Id : Guid.NewGuid();

        var savedCrafting = new SavedCrafting
        {
            Id = id,
            ItemUniqueName = SelectedItem?.UniqueName,
            CraftingRuns = Math.Max(1, Calculation.CraftingRuns),
            AmountCrafted = Math.Max(1, _amountCrafted),
            UsesFocus = UsesFocus,
            ReturnRatePercent = ReturnRatePercent,
            DailyBonusPercent = SelectedDailyBonus?.BonusPercent ?? 0m,
            HideoutBonusLevel = SelectedHideoutBonus?.Level ?? 0,
            HideoutGeneralistBonusPercent = SelectedHideoutBonus?.GeneralistBonusPercent ?? 0m,
            HideoutSpecialistBonusPercent = SelectedHideoutBonus?.SpecialistBonusPercent ?? 0m,
            CraftingLocationId = SelectedCraftingLocation?.ClusterId,
            CraftingLocationName = SelectedCraftingLocation?.DisplayName,
            CraftingContext = Locations.GetParameterName(SelectedMarketLocation),
            StationFee = StationFee,
            SalesTaxPercent = SalesTaxPercent,
            SetupFeePercent = SetupFeePercent,
            OtherCosts = OtherCosts,
            OutputUnitPrice = OutputUnitPrice,
            SellsToOrder = SellsToOrder(),
            Notes = Notes,
            Resources = Resources.Select(CloneResource).ToList(),
            Journal = CloneJournal(Journal),
            LastChangedUtc = DateTime.UtcNow,
            NetMaterialCosts = Calculation.NetMaterialCosts,
            TotalCosts = Calculation.TotalCosts,
            Profit = Calculation.Profit,
            ProfitPerItem = Calculation.ProfitPerItem,
            RoiPercent = Calculation.RoiPercent,
            BreakEvenPrice = Calculation.BreakEvenPrice,
            Icon = SelectedItem?.Icon
        }
        ;

        PrepareSavedCrafting(savedCrafting);
        return savedCrafting;
    }

    private async void DeleteSelectedAsync()
    {
        try
        {
            if (SelectedSavedCrafting == null)
            {
                return;
            }

            SavedCraftings.Remove(SelectedSavedCrafting);
            SelectedSavedCrafting = null;
            await _controller.SaveAsync(SavedCraftings);
            StatusText = LocalizationController.Translation("CRAFTING_DELETED");
        }
        catch (Exception e)
        {
            Log.Error(e, "Error deleting crafting");
        }
    }

    private void LoadSelectedCrafting(object value)
    {
        if (value is SavedCrafting savedCrafting)
        {
            SelectedSavedCrafting = savedCrafting;
        }

        if (SelectedSavedCrafting == null)
        {
            return;
        }

        LoadSavedCrafting(SelectedSavedCrafting);
    }

    private void LoadSavedCrafting(SavedCrafting savedCrafting)
    {
        _isLoading = true;

        SelectedItem = ItemController.GetItemByUniqueName(savedCrafting.ItemUniqueName);
        _itemSearchText = SelectedItem?.LocalizedName ?? savedCrafting.ItemUniqueName ?? string.Empty;
        OnPropertyChanged(nameof(ItemSearchText));
        IsItemSearchPopupOpen = false;
        ListBoxItemSearchItems.Clear();
        CraftingRuns = Math.Max(1, savedCrafting.CraftingRuns);
        _amountCrafted = Math.Max(1, savedCrafting.AmountCrafted);
        UsesFocus = savedCrafting.UsesFocus;
        SelectedDailyBonus = DailyBonusOptions.FirstOrDefault(x => x.BonusPercent == savedCrafting.DailyBonusPercent)
                             ?? DailyBonusOptions.First();
        SelectedHideoutBonus = HideoutBonusOptions.FirstOrDefault(x => x.Level == savedCrafting.HideoutBonusLevel)
                               ?? HideoutBonusOptions.First();
        ReturnRatePercent = savedCrafting.ReturnRatePercent;
        RefreshCraftingLocations(SelectedItem, savedCrafting.CraftingLocationId);
        SelectedMarketLocation = (savedCrafting.CraftingContext ?? string.Empty).GetMarketLocationByLocationNameOrId();
        StationFee = savedCrafting.StationFee;
        SalesTaxPercent = savedCrafting.SalesTaxPercent;
        SetupFeePercent = savedCrafting.SetupFeePercent;
        OtherCosts = savedCrafting.OtherCosts;
        OutputUnitPrice = savedCrafting.OutputUnitPrice;
        Notes = savedCrafting.Notes;
        Resources.Clear();

        foreach (var resource in savedCrafting.Resources ?? [])
        {
            PrepareResource(resource);
            AddResource(CloneResource(resource));
        }

        var journal = CloneJournal(savedCrafting.Journal);
        PrepareJournal(journal);
        Journal = journal;

        // AlbionHub: the prices of the saved crafting stay until 「更新价格」 is pressed; the lists beside them are new
        _savedSellsToOrder = SellsToOrder(savedCrafting);
        _prices = new Dictionary<string, MarketPrices.Answer>(StringComparer.Ordinal);
        OutputPrice.Reset();
        OutputPrice.KeepSaved();

        foreach (var resource in Resources)
        {
            resource.Price.KeepSaved();
        }

        Journal?.EmptyPrice.KeepSaved();
        Journal?.FullPrice.KeepSaved();
        _isLoading = false;
        Recalculate();
        _ = RefreshPricesAsync();
        StatusText = LocalizationController.Translation("CRAFTING_LOADED");
    }

    private void NewCrafting()
    {
        SelectedSavedCrafting = null;
        ClearEditorForNewCrafting();
        StatusText = LocalizationController.Translation("CRAFTING_NEW_STARTED");
    }

    private void ClearEditorForNewCrafting()
    {
        _isLoading = true;

        SelectedItem = null;
        _itemSearchText = string.Empty;
        OnPropertyChanged(nameof(ItemSearchText));
        IsItemSearchPopupOpen = false;
        ListBoxItemSearchItems.Clear();
        _craftingLocationSearchText = string.Empty;
        OnPropertyChanged(nameof(CraftingLocationSearchText));
        IsCraftingLocationPopupOpen = false;
        ListBoxCraftingLocationItems.Clear();
        CraftingLocations.Clear();
        SelectedCraftingLocation = null;
        Resources.Clear();
        Journal = null;
        CraftingRuns = 1;
        UsesFocus = false;
        SelectedDailyBonus = DailyBonusOptions.First();
        SelectedHideoutBonus = HideoutBonusOptions.First();
        ReturnRatePercent = 0m;
        StationFee = 0m;
        SalesTaxPercent = 4m;
        SetupFeePercent = 2.5m;
        OtherCosts = 0m;
        ResetOutputPrice();
        Notes = string.Empty;
        _amountCrafted = 1;

        _isLoading = false;
        Calculation = new CraftingCalculationResult();
        StationNote = string.Empty;
        MaterialsAtHandText = string.Empty;
    }

    private void ClearSelectedItemData()
    {
        Resources.Clear();
        Journal = null;
        CraftingLocations.Clear();
        ListBoxCraftingLocationItems.Clear();
        _craftingLocationSearchText = string.Empty;
        OnPropertyChanged(nameof(CraftingLocationSearchText));
        SelectedCraftingLocation = null;
        _amountCrafted = 1;
        Notes = string.Empty;
        ResetOutputPrice();
        Calculation = new CraftingCalculationResult();
        StationNote = string.Empty;
        MaterialsAtHandText = string.Empty;
    }

    private bool CanSaveCurrentCrafting()
    {
        return SelectedItem != null && !string.IsNullOrWhiteSpace(ItemSearchText);
    }

    private async void LoadPricesAsync()
    {
        try
        {
            if (SelectedItem == null)
            {
                StatusText = LocalizationController.Translation("CRAFTING_SELECT_ITEM_BEFORE_LOADING_PRICES");
                return;
            }

            // AlbionHub: in every box but those typed by hand; a market without a price no longer empties them
            var boxes = Resources.Select(x => x.Price).Append(OutputPrice).Concat(Journal == null ? [] : new[] { Journal.EmptyPrice, Journal.FullPrice }).ToList();
            boxes.ForEach(x => x.Renew());
            var isLoaded = await RefreshPricesAsync(true);
            StatusText = AlbionHubText.Get(!isLoaded ? "AH_PRICES_FAILED" : boxes.Any(x => x.Way == CraftingPriceWay.Typed) ? "AH_PRICES_NEW_TYPED" : "AH_PRICES_NEW");
        }
        catch (Exception e)
        {
            Log.Error(e, "Error loading market prices");
            StatusText = AlbionHubText.Get("AH_PRICES_FAILED");
        }
    }

    private static CraftingResourceEntry CloneResource(CraftingResourceEntry resource)
    {
        if (resource == null)
        {
            return null;
        }

        return new CraftingResourceEntry
        {
            UniqueName = resource.UniqueName,
            QuantityPerRun = resource.QuantityPerRun,
            UnitPrice = resource.UnitPrice,
            UnitWeight = resource.UnitWeight,
            IsReturnable = resource.IsReturnable,
            MaxReturnQuantityPerRun = resource.MaxReturnQuantityPerRun,
            ResourceKind = resource.ResourceKind,
            Icon = resource.Icon
        }
        ;
    }

    private static CraftingJournalEntry CloneJournal(CraftingJournalEntry journal)
    {
        if (journal == null)
        {
            return null;
        }

        return new CraftingJournalEntry
        {
            EmptyJournalUniqueName = journal.EmptyJournalUniqueName,
            FullJournalUniqueName = journal.FullJournalUniqueName,
            FamePerRun = journal.FamePerRun,
            MaxFamePerJournal = journal.MaxFamePerJournal,
            EmptyJournalPrice = journal.EmptyJournalPrice,
            FullJournalPrice = journal.FullJournalPrice,
            UnitWeight = journal.UnitWeight,
            Icon = journal.Icon
        }
        ;
    }

    private void PrepareSavedCrafting(SavedCrafting crafting)
    {
        var item = ItemController.GetItemByUniqueName(crafting.ItemUniqueName);
        crafting.Icon = item?.Icon;

        foreach (var resource in crafting.Resources ?? [])
        {
            PrepareResource(resource);
        }

        PrepareJournal(crafting.Journal);
        RefreshSavedCraftingSummaryValues(crafting, item);
    }

    private void RefreshSavedCraftingSummaryValues(SavedCrafting crafting, Item item)
    {
        if (crafting == null)
        {
            return;
        }

        var result = _calculator.Calculate(new CraftingCalculationInput
        {
            ItemUniqueName = crafting.ItemUniqueName,
            CraftingRuns = Math.Max(1, crafting.CraftingRuns),
            AmountCrafted = Math.Max(1, crafting.AmountCrafted),
            ReturnRatePercent = crafting.ReturnRatePercent,
            UsesFocus = crafting.UsesFocus,
            OutputUnitPrice = crafting.OutputUnitPrice,
            StationFee = crafting.StationFee,
            NutritionConsumedPerRun = _stationFeeService.GetNutritionConsumedPerRun(item),
            SalesTaxPercent = crafting.SalesTaxPercent,
            SetupFeePercent = SellsToOrder(crafting) ? 0m : crafting.SetupFeePercent,
            JournalSetupFeePercent = crafting.SetupFeePercent,
            OtherCosts = crafting.OtherCosts,
            OutputUnitWeight = ItemController.GetWeight(item?.FullItemInformation),
            Resources = (crafting.Resources ?? [])
                .Select(x =>
                {
                    return new CraftingResourceInput
                    {
                        UniqueName = x.UniqueName,
                        QuantityPerRun = x.QuantityPerRun,
                        UnitPrice = x.UnitPrice,
                        UnitWeight = x.UnitWeight,
                        IsReturnable = x.IsReturnable,
                        MaxReturnQuantityPerRun = x.MaxReturnQuantityPerRun,
                        ResourceKind = x.ResourceKind
                    }
                    ;
                }
                )
                .ToList(),
            Journal = crafting.Journal == null
                ? null
                : new CraftingJournalInput
                {
                    EmptyJournalUniqueName = crafting.Journal.EmptyJournalUniqueName,
                    FullJournalUniqueName = crafting.Journal.FullJournalUniqueName,
                    FamePerRun = crafting.Journal.FamePerRun,
                    MaxFamePerJournal = crafting.Journal.MaxFamePerJournal,
                    EmptyJournalPrice = crafting.Journal.EmptyJournalPrice,
                    FullJournalPrice = crafting.Journal.FullJournalPrice,
                    UnitWeight = crafting.Journal.UnitWeight
                }
        }
        );

        crafting.NetMaterialCosts = result.NetMaterialCosts;
        crafting.TotalCosts = result.TotalCosts;
        crafting.Profit = result.Profit;
        crafting.ProfitPerItem = result.ProfitPerItem;
        crafting.RoiPercent = result.RoiPercent;
        crafting.BreakEvenPrice = result.BreakEvenPrice;
    }

    private static void PrepareResource(CraftingResourceEntry resource)
    {
        if (resource == null)
        {
            return;
        }

        var item = ItemController.GetItemByUniqueName(resource.UniqueName);
        resource.Icon = item?.Icon;
    }

    private static void PrepareJournal(CraftingJournalEntry journal)
    {
        if (journal == null)
        {
            return;
        }

        var item = ItemController.GetItemByUniqueName(journal.EmptyJournalUniqueName);
        journal.Icon = item?.Icon;
    }
}
