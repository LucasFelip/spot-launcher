using System.Globalization;
using System.Text.RegularExpressions;

namespace Spot.Core.Conversions;

public sealed record ParsedConversion(decimal Amount, string From, string To);

/// <summary>Reconhece "10 km em mi", "100 usd to brl", "30 c em f".</summary>
public static class ConversionParser
{
    private static readonly Regex Rx = new(
        @"^\s*(?<n>-?\d+(?:[.,]\d+)?)\s*(?<from>[\p{L}°/²³]+(?:/[\p{L}]+)?)\s+(?:em|para|to|in|->|=)\s+(?<to>[\p{L}°/²³]+(?:/[\p{L}]+)?)\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static ParsedConversion? Parse(string text)
    {
        var m = Rx.Match(text);
        if (!m.Success) return null;
        var n = decimal.Parse(m.Groups["n"].Value.Replace(',', '.'), CultureInfo.InvariantCulture);
        return new ParsedConversion(n, m.Groups["from"].Value, m.Groups["to"].Value);
    }
}

public static class UnitConverter
{
    private sealed record Unit(string Category, string Symbol, decimal ToBase);

    private static readonly Dictionary<string, Unit> Units = Build();

    private static Dictionary<string, Unit> Build()
    {
        var d = new Dictionary<string, Unit>(StringComparer.OrdinalIgnoreCase);
        void Add(string cat, string symbol, decimal toBase, params string[] aliases)
        {
            var u = new Unit(cat, symbol, toBase);
            d[symbol] = u;
            foreach (var a in aliases) d[a] = u;
        }
        // comprimento (base: metro)
        Add("comprimento", "m", 1m, "metro", "metros");
        Add("comprimento", "km", 1000m, "quilometro", "quilometros", "quilômetro", "quilômetros");
        Add("comprimento", "cm", 0.01m, "centimetro", "centimetros", "centímetro", "centímetros");
        Add("comprimento", "mm", 0.001m, "milimetro", "milimetros", "milímetro", "milímetros");
        Add("comprimento", "mi", 1609.344m, "milha", "milhas", "mile", "miles");
        Add("comprimento", "ft", 0.3048m, "pe", "pé", "pes", "pés", "foot", "feet");
        Add("comprimento", "in", 0.0254m, "polegada", "polegadas", "inch", "inches", "pol");
        Add("comprimento", "yd", 0.9144m, "jarda", "jardas", "yard", "yards");
        // massa (base: grama)
        Add("massa", "g", 1m, "grama", "gramas");
        Add("massa", "kg", 1000m, "quilo", "quilos", "quilograma", "quilogramas");
        Add("massa", "mg", 0.001m, "miligrama", "miligramas");
        Add("massa", "lb", 453.59237m, "libra", "libras", "pound", "pounds");
        Add("massa", "oz", 28.349523125m, "onca", "onça", "oncas", "onças", "ounce", "ounces");
        Add("massa", "t", 1_000_000m, "tonelada", "toneladas");
        // volume (base: litro)
        Add("volume", "l", 1m, "litro", "litros");
        Add("volume", "ml", 0.001m, "mililitro", "mililitros");
        Add("volume", "gal", 3.785411784m, "galao", "galão", "galoes", "galões", "gallon");
        Add("volume", "xic", 0.24m, "xicara", "xícara", "xicaras", "xícaras", "cup");
        // dados (base: byte)
        Add("dados", "b", 1m, "byte", "bytes");
        Add("dados", "kb", 1024m, "kilobyte", "kilobytes");
        Add("dados", "mb", 1024m * 1024, "megabyte", "megabytes");
        Add("dados", "gb", 1024m * 1024 * 1024, "gigabyte", "gigabytes");
        Add("dados", "tb", 1024m * 1024 * 1024 * 1024, "terabyte", "terabytes");
        // velocidade (base: m/s)
        Add("velocidade", "m/s", 1m);
        Add("velocidade", "km/h", 1000m / 3600m, "kmh", "kph");
        Add("velocidade", "mph", 1609.344m / 3600m);
        // tempo (base: segundo)
        Add("tempo", "s", 1m, "seg", "segundo", "segundos");
        Add("tempo", "min", 60m, "minuto", "minutos");
        Add("tempo", "h", 3600m, "hora", "horas");
        Add("tempo", "dia", 86400m, "dias", "day", "days");
        return d;
    }

    private static readonly Dictionary<string, string> Temps = new(StringComparer.OrdinalIgnoreCase)
    {
        ["c"] = "C", ["°c"] = "C", ["celsius"] = "C",
        ["f"] = "F", ["°f"] = "F", ["fahrenheit"] = "F",
        ["k"] = "K", ["kelvin"] = "K",
    };

    public static bool IsKnownUnit(string u) => Units.ContainsKey(u) || Temps.ContainsKey(u);

    public static (decimal Value, string Symbol)? TryConvert(decimal amount, string from, string to)
    {
        if (Temps.TryGetValue(from, out var tf) && Temps.TryGetValue(to, out var tt))
        {
            var c = tf switch { "C" => amount, "F" => (amount - 32m) * 5m / 9m, _ => amount - 273.15m };
            var v = tt switch { "C" => c, "F" => c * 9m / 5m + 32m, _ => c + 273.15m };
            return (v, "°" + tt);
        }
        if (Units.TryGetValue(from, out var uf) && Units.TryGetValue(to, out var ut) && uf.Category == ut.Category)
            return (amount * uf.ToBase / ut.ToBase, ut.Symbol);
        return null;
    }

    public static string Format(decimal v) =>
        Math.Round(v, 6).ToString("#,0.######", CultureInfo.GetCultureInfo("pt-BR"));
}
