using StatisticsAnalysisTool.Common;
using StatisticsAnalysisTool.Models;

namespace StatisticsAnalysisTool.Crafting;

public class CraftingStationFeeService
{
    private const decimal NutritionPerItemValue = 0.1125m;

    /// <summary>AlbionHub: up to this tier the stations charge nothing (FreeCrafting maxTier in the game's settings).</summary>
    private const int FreeUpToTier = 2;

    public decimal GetNutritionConsumedPerRun(Item item)
    {
        if (item?.FullItemInformation == null || item.Tier is > 0 and <= FreeUpToTier)
        {
            return 0m;
        }

        var itemValue = ItemController.GetItemValue(item.FullItemInformation, item.Level);
        if (itemValue <= 0d)
        {
            return 0m;
        }

        return (decimal) itemValue * NutritionPerItemValue;
    }
}