using System.Windows;
using Inventory.Core.Models;

namespace Inventory.App.Dialogs;

public partial class PartyEditWindow : Window
{
    public Party Party { get; }

    public PartyEditWindow(Party party)
    {
        InitializeComponent();
        Owner = Application.Current.MainWindow;
        Party = party;
        Title = party.Id == 0 ? $"New {party.Type.ToString().ToLower()}" : $"Edit {party.Name}";
        TypeBox.ItemsSource = Enum.GetValues(typeof(PartyType));
        TypeBox.SelectedItem = party.Type;
        NameBox.Text = party.Name;
        PhoneBox.Text = party.Phone;
        TaxBox.Text = party.TaxNumber;
        AddressBox.Text = party.Address;
        NameBox.Focus();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        Party.Type = (PartyType)TypeBox.SelectedItem;
        Party.Name = NameBox.Text;
        Party.Phone = PhoneBox.Text.Trim();
        Party.TaxNumber = TaxBox.Text.Trim();
        Party.Address = AddressBox.Text.Trim();
        if (Ui.Try(() => AppServices.Parties.Save(Party))) DialogResult = true;
    }
}
