using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewModMaster.Core;
using StardewValley.GameData.Shops;

namespace StardewModMaster.Tweaks;

/// <summary>Adds the Auto-Petter to Krobus's shop in the sewers, by editing the game's shop data.</summary>
internal sealed class KrobusShop
{
    /// <summary>Krobus's shop in Data/Shops.</summary>
    public const string ShopId = "ShadowShop";
    public const string EntryId = "afterian.StardewModMaster_AutoPetter";
    public const string AutoPetterId = "(BC)272";
    public const int AutoPetterPrice = 200_000;

    private readonly IModHelper helper;
    private readonly ModConfig config;
    private bool? applied;

    public KrobusShop(IModHelper helper, ModConfig config)
    {
        this.helper = helper;
        this.config = config;
    }

    public void Register() => helper.Events.Content.AssetRequested += OnAssetRequested;

    private void OnAssetRequested(object? sender, AssetRequestedEventArgs e)
    {
        if (!e.NameWithoutLocale.IsEquivalentTo("Data/Shops"))
            return;
        applied = config.AutoPetterAtKrobus;
        if (!config.AutoPetterAtKrobus)
            return;
        e.Edit(asset =>
        {
            var shops = asset.AsDictionary<string, ShopData>().Data;
            if (!shops.TryGetValue(ShopId, out var shop))
                return;
            shop.Items ??= new();
            shop.Items.RemoveAll(i => i.Id == EntryId);
            shop.Items.Add(new ShopItemData { Id = EntryId, ItemId = AutoPetterId, Price = AutoPetterPrice });
        });
    }

    /// <summary>Called after the settings change: reloads the shop data if the setting changed since it was loaded.</summary>
    public void Apply(bool force = false)
    {
        if (force || (applied != null && applied != config.AutoPetterAtKrobus))
            helper.GameContent.InvalidateCache("Data/Shops");
    }
}
