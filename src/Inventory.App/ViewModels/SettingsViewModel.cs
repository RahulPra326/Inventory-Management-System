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

    public Shop Shop { get; }
    public Array PricingModes { get; } = Enum.GetValues(typeof(PricingMode));
    public string DatabasePath => AppServices.Database.FilePath;
    public string BackupFolder => AppServices.Database.BackupFolder;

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
        Shop = AppServices.Shops.GetShop(ShopId);
        Reload();
    }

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
        _onShopSaved();
        Ui.Info("Shop details saved.");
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

    [RelayCommand]
    private void OpenBackupFolder()
    {
        System.IO.Directory.CreateDirectory(BackupFolder);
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
        if (System.IO.File.Exists(dlg.FileName)) System.IO.File.Delete(dlg.FileName);
        if (Ui.Try(() => AppServices.Database.Backup(dlg.FileName)))
            Ui.Info($"Backup saved to {dlg.FileName}.\n\nKeep a copy on a USB drive or cloud folder.");
    }
}
