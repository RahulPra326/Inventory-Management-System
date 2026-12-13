using System.Windows;
using Inventory.Core.Models;

namespace Inventory.App.Dialogs;

public partial class FieldEditWindow : Window
{
    private readonly CustomFieldDef _field;
    private static readonly Category AllCategories = new() { Id = 0, Name = "(all categories)" };

    public FieldEditWindow(CustomFieldDef field, IEnumerable<Category> categories)
    {
        InitializeComponent();
        Owner = Application.Current.MainWindow;
        _field = field;
        Title = field.Id == 0 ? "Add product field" : $"Edit field: {field.Name}";
        var cats = new List<Category> { AllCategories };
        cats.AddRange(categories);
        CategoryBox.ItemsSource = cats;
        CategoryBox.SelectedItem = cats.FirstOrDefault(c => c.Id == field.CategoryId) ?? AllCategories;
        TypeBox.ItemsSource = Enum.GetValues(typeof(CustomFieldType));
        TypeBox.SelectedItem = field.Type;
        RoleBox.ItemsSource = Enum.GetValues(typeof(CustomFieldRole));
        RoleBox.SelectedItem = field.Role;
        NameBox.Text = field.Name;
        OptionsBox.Text = field.Options;
        OrderBox.Text = field.SortOrder.ToString();
        RequiredBox.IsChecked = field.IsRequired;
        OnBillBox.IsChecked = field.ShowOnBill;
        NameBox.Focus();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var type = (CustomFieldType)TypeBox.SelectedItem;
        var role = (CustomFieldRole)RoleBox.SelectedItem;
        if (role != CustomFieldRole.None && type is not (CustomFieldType.Decimal or CustomFieldType.Number))
        {
            Ui.Error("A field with a pricing role must be a Number or Decimal field.");
            return;
        }
        var f = new CustomFieldDef
        {
            Id = _field.Id, ShopId = _field.ShopId, Name = NameBox.Text.Trim(), Type = type,
            Options = OptionsBox.Text.Trim(), Role = role,
            CategoryId = CategoryBox.SelectedItem is Category { Id: > 0 } c ? c.Id : null,
            SortOrder = int.TryParse(OrderBox.Text, out var o) ? o : 0,
            IsRequired = RequiredBox.IsChecked == true, ShowOnBill = OnBillBox.IsChecked == true
        };
        if (Ui.Try(() => AppServices.Shops.SaveField(f))) DialogResult = true;
    }
}
