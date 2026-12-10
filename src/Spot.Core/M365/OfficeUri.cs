using System.Text.RegularExpressions;

namespace Spot.Core.M365;

/// <summary>RF-14: abre no app do Office instalado (esquemas ms-word:, ms-excel:...) e, sem ele, no navegador.</summary>
public static class OfficeUri
{
    public static string? For(string webUrl)
    {
        if (!Uri.TryCreate(webUrl, UriKind.Absolute, out var u)) return null;
        var ext = Path.GetExtension(u.AbsolutePath).TrimStart('.').ToLowerInvariant();
        var scheme = ext switch
        {
            "doc" or "docx" or "docm" or "dot" or "dotx" or "dotm" => "ms-word",
            "xls" or "xlsx" or "xlsm" or "xlsb" or "xlt" or "xltx" or "csv" => "ms-excel",
            "ppt" or "pptx" or "pptm" or "pps" or "ppsx" or "pot" or "potx" => "ms-powerpoint",
            "vsd" or "vsdx" => "ms-visio",
            _ => null,
        };
        return scheme is null ? null : $"{scheme}:ofe|u|{u.AbsoluteUri}";
    }
}

/// <summary>Le itens do "User MRU" do Office: "[F00000000][T01DC...][O00000000]*caminho ou URL".</summary>
public static class OfficeMru
{
    private static readonly Regex Rx = new(@"^\[F[0-9A-Fa-f]+\]\[T(?<t>[0-9A-Fa-f]{16})\]\[O[0-9A-Fa-f]+\]\*(?<p>.+)$", RegexOptions.Compiled);

    public static (string Path, DateTime? OpenedUtc)? Parse(string value)
    {
        var m = Rx.Match(value);
        if (!m.Success) return null;
        DateTime? when = null;
        try { when = DateTime.FromFileTimeUtc(Convert.ToInt64(m.Groups["t"].Value, 16)); } catch (ArgumentOutOfRangeException) { }
        return (m.Groups["p"].Value, when);
    }
}
