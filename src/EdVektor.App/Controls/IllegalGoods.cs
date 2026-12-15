using System.Globalization;
using Avalonia.Data.Converters;
using EdVektor.Journal;

namespace EdVektor.App.Controls;

/// <summary>
/// Marks goods that are illegal in some systems: the name in red with a purple mask beside it, on every Market list.
/// Bind a commodity's shown name through <see cref="ByName"/>.
/// </summary>
public static class IllegalGoods
{
    /// <summary>A commodity name (as shown) to true when it is illegal in some systems.</summary>
    public static readonly IValueConverter ByName = new FuncValueConverter<string?, bool>(n => n is { Length: > 0 } && CommodityCatalog.IsIllegalSomewhereByName(n));

    public const string Tip = "Illegal in some systems (it depends on the system's government and superpower). Sold on the black market where it is banned; carrying it can get you fined.";
}
