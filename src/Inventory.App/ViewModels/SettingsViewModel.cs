using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Inventory.App.Dialogs;
using Inventory.Core.Models;
using Microsoft.Win32;

namespace Inventory.App.ViewModels;

public partial class SettingsViewModel : ObservableObject
{
    private readonly Action _onShopSaved;
    private int ShopId => AppServices.Session.ShopId;

    [ObservableProperty] private Shop _shop;
    /// <summary>Rates by metal and purity; null for shops that do not price by weight.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowRates))] private RatesViewModel? _rates;
    public bool ShowRates => Rates != null;
    public Array PricingModes { get; } = Enum.GetValues(typeof(PricingMode));
    public Array MakingTypes { get; } = Enum.GetValues(typeof(MakingChargeType));
    public IReadOnlyList<string> StoreTypes => Inventory.Core.Services.ShopTemplates.All;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(StoreTypeSummary))] private string _selectedStoreType;
    public string StoreTypeSummary => Inventory.Core.Services.ShopTemplates.Get(SelectedStoreType).Summary;
    public string DatabasePath => AppServices.Database.FilePath;
    /// <summary>Where daily backups go: the folder chosen on this computer, or the default one.</summary>
    public string BackupFolder => Helpers.LocalSettings.Load().BackupFolder ?? AppServices.Database.BackupFolder;
    public bool HasCustomBackupFolder => Helpers.LocalSettings.Load().BackupFolder != null;
    public string LastBackupText => Helpers.LocalSettings.Load() is { LastBackupAt: { } at, LastBackupFile: { } file }
        ? $"Last backup: {at:d MMM yyyy, HH:mm} in {System.IO.Path.GetDirectoryName(file)}" : "No backup has been made yet.";
    public string LastBackupFailureText => Helpers.LocalSettings.Load() is { LastBackupFailureAt: { } at, LastBackupFailure: { } why }
        ? $"Last problem: {at:d MMM yyyy, HH:mm}. {why}" : "";
    public bool HasBackupFailure => LastBackupFailureText.Length > 0;

    [ObservableProperty] private List<Category> _categories = new();
    [ObservableProperty] private Category? _selectedCategory;
    [ObservableProperty] private string _newCategoryName = "";
    [ObservableProperty] private List<CustomFieldDef> _fields = new();
    [ObservableProperty] private CustomFieldDef? _selectedField;
    [ObservableProperty] private List<User> _users = new();
    [ObservableProperty] private Helpers.ThemeInfo _selectedTheme = Helpers.ThemeManager.Current;

    public IReadOnlyList<Helpers.ThemeInfo> Themes => Helpers.ThemeManager.Themes;

    partial void OnSelectedThemeChanged(Helpers.ThemeInfo value)
    {
        if (value != null && value != Helpers.ThemeManager.Current) Helpers.ThemeManager.Apply(value);
    }
    [ObservableProperty] private User? _selectedUser;

    public SettingsViewModel(Action onShopSaved)
    {
        _onShopSaved = onShopSaved;
        _shop = AppServices.Shops.GetShop(ShopId);
        _selectedStoreType = StoreTypes.Contains(_shop.StoreType) ? _shop.StoreType : Inventory.Core.Services.ShopTemplates.General;
        Reload();
        LoadRates();
    }

    /// <summary>GST registered Yes / No. Neither is chosen while an older shop's owner has not answered.</summary>
    public bool GstYes { get => Shop.GstRegistered == true; set { if (value) SetGst(true); } }
    public bool GstNo { get => Shop.GstRegistered == false; set { if (value) SetGst(false); } }
    public bool ChargesGst => Shop.ChargesGst;

    private void SetGst(bool registered)
    {
        Shop.GstRegistered = registered;
        GstChanged();
    }

    private void GstChanged()
    {
        foreach (var name in new[] { nameof(GstYes), nameof(GstNo), nameof(ChargesGst) }) OnPropertyChanged(name);
    }

    partial void OnShopChanged(Shop value) => GstChanged();

    private void LoadRates() => Rates = AppServices.Session.Shop!.PricingMode == PricingMode.RateBased ? new RatesViewModel(canEditRows: true) : null;

    private void Reload()
    {
        Categories = AppServices.Shops.GetCategories(ShopId);
        Fields = AppServices.Shops.GetFields(ShopId);
        Users = AppServices.Auth.GetUsers(ShopId);
    }

    [RelayCommand]
    private void SaveShop()
    {
        if (!Ui.Try(() => AppServices.Shops.SaveShop(Shop))) return;
        AppServices.RefreshShop();
        Shop = AppServices.Shops.GetShop(ShopId); // shows the GSTIN as it was saved
        LoadRates();
        _onShopSaved();
        Ui.Info("Shop details saved.");
    }

    /// <summary>Picks a picture for the shop's logo and saves it straight away.</summary>
    [RelayCommand]
    private void ChooseLogo()
    {
        var dlg = new OpenFileDialog { Title = "Choose your shop's logo", Filter = Helpers.LogoImage.FileFilter };
        if (dlg.ShowDialog() != true) return;
        byte[]? png = null;
        if (!Ui.Try(() => png = Helpers.LogoImage.FromFile(dlg.FileName))) return;
        SetLogo(png);
    }

    [RelayCommand]
    private void RemoveLogo()
    {
        if (Ui.Confirm("Remove the shop's logo?")) SetLogo(null);
    }

    private void SetLogo(byte[]? png)
    {
        if (!Ui.Try(() => AppServices.Shops.SetLogo(ShopId, png))) return;
        Shop.Logo = png; // so "Save shop details" keeps it
        OnPropertyChanged(nameof(Shop));
        OnPropertyChanged(nameof(HasLogo));
        AppServices.RefreshShop();
        _onShopSaved();
    }

    public bool HasLogo => Shop.Logo is { Length: > 0 };

    /// <summary>Switches the shop to the chosen store type's features and adds its missing starter categories and fields.</summary>
    [RelayCommand]
    private void ApplyStoreType()
    {
        if (!Ui.Confirm($"Switch this shop to '{SelectedStoreType}'?\n\n{StoreTypeSummary}\n\n" +
                        "Missing starter categories and product fields will be added. Nothing is deleted, and your products, stock and bills stay as they are."))
            return;
        (int categories, int fields) added = default;
        if (!Ui.Try(() => added = AppServices.Shops.ApplyStoreType(ShopId, SelectedStoreType))) return;
        AppServices.RefreshShop();
        Shop = AppServices.Shops.GetShop(ShopId);
        Reload();
        LoadRates();
        _onShopSaved();
        Ui.Info($"Store type set to {SelectedStoreType}. Added {added.categories} categories and {added.fields} product fields.");
    }

    [RelayCommand]
    private void AddCategory()
    {
        if (Ui.Try(() => AppServices.Shops.SaveCategory(new Category { ShopId = ShopId, Name = NewCategoryName.Trim() })))
        {
            NewCategoryName = "";
            Reload();
        }
    }

    [RelayCommand]
    private void DeleteCategory()
    {
        if (SelectedCategory == null || !Ui.Confirm($"Delete category '{SelectedCategory.Name}'?")) return;
        if (Ui.Try(() => AppServices.Shops.DeleteCategory(SelectedCategory.Id))) Reload();
    }

    [RelayCommand]
    private void AddField()
    {
        var field = new CustomFieldDef { ShopId = ShopId, SortOrder = Fields.Count == 0 ? 0 : Fields.Max(f => f.SortOrder) + 1 };
        if (new FieldEditWindow(field, Categories).ShowDialog() == true) Reload();
    }

    [RelayCommand]
    private void EditField()
    {
        if (SelectedField == null) return;
        if (new FieldEditWindow(SelectedField, Categories).ShowDialog() == true) Reload();
    }

    [RelayCommand]
    private void DeleteField()
    {
        if (SelectedField == null ||
            !Ui.Confirm($"Delete the field '{SelectedField.Name}'? Its values on all products will be removed.")) return;
        if (Ui.Try(() => AppServices.Shops.DeleteField(SelectedField.Id))) Reload();
    }

    [RelayCommand]
    private void AddUser()
    {
        if (new UserEditWindow(ShopId).ShowDialog() == true) Reload();
    }

    [RelayCommand]
    private void ResetPassword()
    {
        if (SelectedUser == null) return;
        if (new UserEditWindow(ShopId, SelectedUser).ShowDialog() == true) Ui.Info("Password changed.");
    }

    [RelayCommand]
    private void NewRecoveryCode()
    {
        if (!Ui.Confirm("Create a new recovery code? The old code will stop working.")) return;
        var code = AppServices.Auth.GenerateRecoveryCode(ShopId);
        new RecoveryCodeWindow(code, "This new code replaces the old one. Use it on the sign-in screen (Forgot password?) if a password is forgotten.")
        { Owner = System.Windows.Application.Current.MainWindow }.ShowDialog();
    }

    [RelayCommand]
    private void ToggleUser()
    {
        if (SelectedUser == null) return;
        if (SelectedUser.Id == AppServices.Session.UserId) { Ui.Error("You cannot disable your own account."); return; }
        if (Ui.Try(() => AppServices.Auth.SetActive(SelectedUser.Id, !SelectedUser.IsActive))) Reload();
    }

    private void BackupChanged()
    {
        foreach (var name in new[] { nameof(BackupFolder), nameof(HasCustomBackupFolder), nameof(LastBackupText), nameof(LastBackupFailureText), nameof(HasBackupFailure) })
            OnPropertyChanged(name);
    }

    /// <summary>Picks another folder, such as a USB drive or cloud folder, for the daily backups. Earlier backups stay where they are.</summary>
    [RelayCommand]
    private void ChangeBackupFolder()
    {
        var dlg = new OpenFolderDialog { Title = "Choose a folder for automatic backups" };
        if (System.IO.Directory.Exists(BackupFolder)) dlg.InitialDirectory = BackupFolder;
        if (dlg.ShowDialog() == true) UseBackupFolder(dlg.FolderName);
    }

    [RelayCommand]
    private void UseDefaultBackupFolder() => UseBackupFolder(null);

    private void UseBackupFolder(string? folder)
    {
        if (folder != null && Inventory.Core.Services.BackupService.FolderProblem(folder) is { } problem)
        {
            Ui.Error($"Backups cannot be kept in {folder}.\n\n{problem}\n\nThe backup folder was not changed.");
            return;
        }
        if (folder != null && string.Equals(folder.TrimEnd('\\'), AppServices.Database.BackupFolder, StringComparison.OrdinalIgnoreCase)) folder = null;
        Helpers.LocalSettings.Update(s => s.BackupFolder = folder);
        if (Helpers.LocalSettings.Load().BackupFolder != folder)
        {
            Ui.Error("The choice could not be saved on this computer, so the backup folder was not changed.");
            return;
        }
        AppServices.TakeDailyBackup(); // so the new folder has a backup from today
        BackupChanged();
        if (AppServices.BackupWarning is { } warning) Ui.Error(warning);
        else Ui.Info($"Daily backups now go to {BackupFolder}. Today's backup is there. Earlier backups were left where they are.");
    }

    [RelayCommand]
    private void RestoreBackup()
    {
        var dlg = new OpenFileDialog { Title = "Choose the backup to restore", Filter = "Backup file (*.db)|*.db|All files (*.*)|*.*" };
        if (System.IO.Directory.Exists(BackupFolder)) dlg.InitialDirectory = BackupFolder;
        if (dlg.ShowDialog() != true) return;
        Inventory.Core.Services.BackupInfo? info = null;
        if (!Ui.Try(() => info = AppServices.Backups.Inspect(dlg.FileName))) return;
        var window = new RestoreWindow(info!);
        if (window.ShowDialog() != true) return;
        Ui.Info($"The backup was restored.\n\nYour data from before the restore was saved in:\n{window.SafetyBackup}\n\n" +
                "You will now be signed out. Sign in with the username and password from the backup.");
        ((ShellWindow)System.Windows.Application.Current.MainWindow).SignOut();
    }

    [RelayCommand]
    private void OpenBackupFolder()
    {
        if (!HasCustomBackupFolder) System.IO.Directory.CreateDirectory(BackupFolder);
        else if (!System.IO.Directory.Exists(BackupFolder)) { Ui.Error($"{BackupFolder} was not found. If it is on a USB drive, connect it first."); return; }
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{BackupFolder}\"") { UseShellExecute = true });
    }

    [RelayCommand]
    private void LoadSampleData() => SampleData.Load();

    [RelayCommand]
    private void Backup()
    {
        var dlg = new SaveFileDialog
        {
            Title = "Save a backup of all shop data",
            FileName = $"inventory-backup-{DateTime.Now:yyyy-MM-dd-HHmm}.db",
            Filter = "Backup file (*.db)|*.db"
        };
        if (dlg.ShowDialog() != true) return;
        if (!Ui.Try(() => AppServices.Database.Backup(dlg.FileName))) return;
        Helpers.LocalSettings.Update(s => (s.LastBackupAt, s.LastBackupFile) = (DateTime.Now, dlg.FileName));
        BackupChanged();
        Ui.Info($"Backup saved to {dlg.FileName}.\n\nKeep a copy on a USB drive or cloud folder.");
    }
}
