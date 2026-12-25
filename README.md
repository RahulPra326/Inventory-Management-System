# Inventory Management (Windows)

A desktop app for running a shop's stock, purchases and sales. It works for any kind of shop:
each shop defines its own categories and product fields (for example metal, purity and weight for
a jewelry shop, or size and colour for a clothing shop).

## What it does (version 0.1)

- First-run setup: shop details, owner account, and a starter template (General, Jewelry, Clothing, Grocery)
- Sign-in with Owner and Staff roles (staff cannot see cost prices, settings, or delete records)
- Products with custom fields, search by code, name or any field value, reorder levels
- Sales bills, purchases, customer and supplier returns, stock adjustments
- Stock is calculated from every movement, so history always explains the number
- Weight-based pricing for jewelry: price = weight × today's rate + making charge, with a separate daily rate for each metal and purity
- Old items taken in exchange on a sale, or bought from a customer for cash
- Printable bills with CGST and SGST split when the shop has a GSTIN
- Dashboard, low-stock list, bill history, customers and suppliers
- One-click backup, daily backups to a folder you choose, and restore with checks and a safety copy
- Forgot password: a recovery code is shown once when the shop is set up. Use it on the sign-in
  screen to set a new password. The owner can create a new code in Settings > Users, and can
  reset any staff password there.
- Modern look: indigo accent, rounded inputs, icon sidebar

## Requirements

- Windows 10 or 11
- Visual Studio 2022 (17.8 or later) with the ".NET desktop development" workload, or the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- The app targets .NET 8 so it builds in Visual Studio 2022. To move to .NET 10 later, install Visual Studio 2026 and change `net8.0` to `net10.0` in the three project files.

## Run it

```
dotnet run --project src/Inventory.App
```

Or open `InventoryManagement.sln` in Visual Studio and press F5.

Data is stored in `%LocalAppData%\InventoryManagement\inventory.db`. Delete that file to start again from the setup screen.

## Updating the app at a shop

Installing a new version never deletes shop records:

- The data lives in `%LocalAppData%\InventoryManagement\inventory.db`, separate from the program folder, so replacing the exe does not touch it.
- The database has a version number. On start, a newer app backs up the file to `backups\before-upgrade-...db` and then applies only the new upgrade steps (adding tables or columns, never dropping data).
- A daily copy is also saved as `daily-YYYY-MM-DD.db`, keeping the newest 10, in the `backups` folder or the folder chosen in Settings > Backup.
- Settings > Backup can restore a backup, also one from an older version. The current data is first saved as `backups\before-restore-...db`.

For developers: to change the data model, add a property to the entity and add a new numbered step to
`Migrations` in `src/Inventory.Core/Data/Database.cs`. Never edit or remove a step that has shipped.

## Tests

```
dotnet test
```

## Make a version to install on the shop PC

```
dotnet publish src/Inventory.App -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish
```

Copy the `publish` folder to the shop PC and run `InventoryManagement.exe`. No .NET install is needed there.

## Project layout

| Folder | What is in it |
| --- | --- |
| `src/Inventory.Core` | Data model, SQLite database (Entity Framework Core) and business rules |
| `src/Inventory.App` | WPF screens (MVVM with CommunityToolkit.Mvvm) |
| `tests/Inventory.Core.Tests` | xUnit tests for the business rules |

## Keyboard shortcuts

F2 new sale · F3 new purchase · F4 products · in billing, type a code and press Enter to add it
