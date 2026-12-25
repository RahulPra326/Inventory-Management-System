using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace Inventory.App.Helpers;

public class InverseBoolConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object? parameter, CultureInfo culture) => value is not true;
    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture) => value is not true;
}

public class InverseBoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? Visibility.Collapsed : Visibility.Visible;
    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Formats a decimal with the shop's currency symbol.</summary>
public class MoneyConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object? parameter, CultureInfo culture) =>
        value is decimal d ? Format.Money(d) : "";
    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Like MoneyConverter, but blank for zero.</summary>
public class MoneyOrBlankConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object? parameter, CultureInfo culture) =>
        value is decimal d && d != 0 ? Format.Money(d) : "";
    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>A ledger balance: Dr when it is owed to the shop, Cr when the shop owes it.</summary>
public class DrCrConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object? parameter, CultureInfo culture) =>
        value is decimal d ? ViewModels.LedgerViewModel.BalanceText(d) : "";
    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Shows friendly names for enum values, e.g. "UPI" instead of "Upi".</summary>
public class EnumLabelConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => Inventory.Core.Models.Labels.Label(value);
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

public static class Format
{
    public static string Money(decimal d) => $"{AppServices.Session.Shop?.CurrencySymbol}{d:N2}";
    public static string Qty(decimal d) => d.ToString("0.###", CultureInfo.CurrentCulture);
}

/// <summary>Visible when a count is above zero (or, with ConverterParameter=Invert, when it is zero).</summary>
public class CountToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object? parameter, CultureInfo culture) =>
        (value is int n && n > 0) != (parameter as string == "Invert") ? Visibility.Visible : Visibility.Collapsed;
    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
