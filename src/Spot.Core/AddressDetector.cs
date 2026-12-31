using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace Spot.Core;

/// <summary>RF-25: regras de docs/spec-enderecos-e-busca.md. Nao consulta a rede.</summary>
public static class AddressDetector
{
    private static readonly Lazy<HashSet<string>> Tlds = new(LoadTlds);

    private static HashSet<string> LoadTlds()
    {
        using var stream = typeof(AddressDetector).Assembly.GetManifestResourceStream("tlds.txt")!;
        using var reader = new StreamReader(stream);
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (reader.ReadLine() is { } line)
        {
            if (line.Length > 0 && line[0] != '#') set.Add(line.Trim());
        }
        return set;
    }

    public static bool HasExplicitPrefix(string text)
    {
        var t = text.Trim();
        return HasScheme(t) || t.StartsWith("www.", StringComparison.OrdinalIgnoreCase);
    }

    private static bool HasScheme(string t) =>
        t.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
        t.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

    public static bool TryParse(string text, out Uri? uri)
    {
        uri = null;
        var t = text.Trim();
        if (t.Length == 0 || t.Any(char.IsWhiteSpace) || t.Contains('\\')) return false;

        if (HasScheme(t))
        {
            if (!Uri.TryCreate(t, UriKind.Absolute, out var parsed) || parsed.Host.Length == 0 || parsed.UserInfo.Length > 0)
                return false;
            uri = parsed;
            return true;
        }

        var cut = t.IndexOfAny(['/', '?', '#']);
        var authority = cut < 0 ? t : t[..cut];
        if (authority.Length == 0 || authority.Contains('@')) return false;

        if (!TrySplitPort(authority, out var host)) return false;

        string scheme;
        if (IsLocalOrIp(host)) scheme = "http://";
        else if (IsDomain(host)) scheme = "https://";
        else return false;

        return Uri.TryCreate(scheme + t, UriKind.Absolute, out uri);
    }

    private static bool TrySplitPort(string authority, out string host)
    {
        host = authority;
        int colon;
        if (authority[0] == '[')
        {
            var close = authority.IndexOf(']');
            if (close < 0) return false;
            host = authority[..(close + 1)];
            if (close == authority.Length - 1) return true;
            if (authority[close + 1] != ':') return false;
            colon = close + 1;
        }
        else
        {
            colon = authority.IndexOf(':');
            if (colon < 0) return true;
            host = authority[..colon];
        }

        return int.TryParse(authority.AsSpan(colon + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var port)
            && port is >= 1 and <= 65535;
    }

    private static bool IsLocalOrIp(string host)
    {
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return true;
        if (host.StartsWith('['))
            return IPAddress.TryParse(host[1..^1], out var v6) && v6.AddressFamily == AddressFamily.InterNetworkV6;

        var octets = host.Split('.');
        return octets.Length == 4 && octets.All(o =>
            o.Length is >= 1 and <= 3 && o.All(char.IsAsciiDigit) && int.Parse(o, CultureInfo.InvariantCulture) <= 255);
    }

    private static bool IsDomain(string host)
    {
        string ascii;
        try { ascii = new IdnMapping().GetAscii(host); }
        catch (ArgumentException) { return false; }

        if (ascii.Length > 253) return false;
        var labels = ascii.Split('.');
        if (labels.Length < 2) return false;
        foreach (var label in labels)
        {
            if (label.Length is < 1 or > 63 || label[0] == '-' || label[^1] == '-') return false;
            if (!label.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')) return false;
        }
        return Tlds.Value.Contains(labels[^1]);
    }
}
