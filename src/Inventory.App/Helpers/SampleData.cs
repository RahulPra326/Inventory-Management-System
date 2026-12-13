using Inventory.Core.Services;

namespace Inventory.App;

/// <summary>Asks, then loads demo products, contacts and bills into the signed-in shop.</summary>
public static class SampleData
{
    public static bool Load()
    {
        var s = AppServices.Session;
        if (!Ui.Confirm("Add sample products, a supplier, two customers, an opening purchase and three sales?\n\n" +
                        "Sample products have codes starting with DEMO- so you can find and hide them later.")) return false;
        var count = 0;
        if (!Ui.Try(() => count = new SampleDataService(AppServices.Database).Load(s.ShopId, s.UserId))) return false;
        Ui.Info(count == 0 ? "Sample data is already loaded." : $"Added {count} sample products with stock, contacts and bills.");
        return count > 0;
    }
}
