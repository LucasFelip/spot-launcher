using System.Globalization;
using System.Text;

namespace Spot.Core;

/// <summary>Correspondencia de texto, 0-100: prefixo exato > inicio de palavra > iniciais > aproximada.</summary>
public static class TextMatcher
{
    public static string Normalize(string s)
    {
        var d = s.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (var c in d)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(c);
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    public static double Score(string query, string text)
    {
        var q = Normalize(query);
        var t = Normalize(text);
        if (q.Length == 0 || t.Length == 0) return 0;

        if (t == q) return 100;
        if (t.StartsWith(q, StringComparison.Ordinal)) return 90;

        var words = t.Split(new[] { ' ', '-', '_', '.', '(', ')', '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
        var qTokens = q.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        // todos os tokens da consulta comecam alguma palavra
        if (qTokens.All(tok => words.Any(w => w.StartsWith(tok, StringComparison.Ordinal)))) return 75;

        // iniciais: "vsc" -> Visual Studio Code
        if (qTokens.Length == 1)
        {
            var initials = new string(words.Select(w => w[0]).ToArray());
            if (initials.StartsWith(q, StringComparison.Ordinal)) return 65;
        }

        if (t.Contains(q, StringComparison.Ordinal)) return 50;

        return Fuzzy(q, t);
    }

    // subsequencia com bonus por densidade (20-40); 0 se nao for subsequencia
    private static double Fuzzy(string q, string t)
    {
        if (q.Length < 3) return 0;
        int ti = 0, first = -1, last = -1;
        foreach (var c in q)
        {
            if (c == ' ') continue;
            ti = t.IndexOf(c, ti);
            if (ti < 0) return 0;
            if (first < 0) first = ti;
            last = ti++;
        }
        var span = last - first + 1;
        var density = (double)q.Replace(" ", "").Length / span;
        if (density < 0.7) return 0;   // letras espalhadas pelo nome inteiro nao contam como parecido
        return 20 + 20 * density;
    }
}
