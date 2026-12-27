using System.Globalization;

namespace Cardflow.Core;

/// <summary>Amounts are whole cents everywhere. Only text for people is converted to euros.</summary>
public static class Money
{
    public static string Format(long cents) =>
        "€" + (cents / 100m).ToString("N2", CultureInfo.InvariantCulture);
}
