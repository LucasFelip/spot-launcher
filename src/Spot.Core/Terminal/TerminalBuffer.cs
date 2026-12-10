using System.Text;

namespace Spot.Core.Terminal;

public readonly record struct Rgb(byte R, byte G, byte B);

/// <summary>Estilo de um trecho: cor de frente/fundo (null = padrao do tema), negrito, sublinhado, italico.</summary>
public readonly record struct TextStyle(Rgb? Fg = null, Rgb? Bg = null, bool Bold = false, bool Underline = false, bool Italic = false);

public sealed record StyledRun(string Text, TextStyle Style);

/// <summary>
/// Interpretador minimo de saida VT/ANSI para um painel de saida (nao e um emulador completo):
/// SGR (16/256/24-bit), \r, \n, \b, apagar linha (CSI K), limpar tela (CSI 2J/3J) e mover coluna.
/// Sequencias que nao entende (titulo, modos, cursor vertical) sao descartadas. Limite de linhas configuravel.
/// </summary>
public sealed class TerminalBuffer
{
    public const int DefaultMaxLines = 5000;

    private struct Cell { public char Ch; public TextStyle Style; }

    private readonly List<List<Cell>> _lines = new() { new() };
    private readonly int _maxLines;
    private int _col;
    private TextStyle _style;

    // estado do parser entre chamadas (sequencias podem vir partidas entre leituras)
    private enum Mode { Text, Esc, Csi, Osc, OscEsc }
    private Mode _mode;
    private readonly StringBuilder _seq = new();

    public TerminalBuffer(int maxLines = DefaultMaxLines) { _maxLines = maxLines; }

    public int LineCount => _lines.Count;
    public long Version { get; private set; }

    private static readonly Rgb[] Ansi16 =
    {
        new(0, 0, 0), new(205, 49, 49), new(13, 188, 121), new(229, 229, 16), new(36, 114, 200), new(188, 63, 188), new(17, 168, 205), new(229, 229, 229),
        new(102, 102, 102), new(241, 76, 76), new(35, 209, 139), new(245, 245, 67), new(59, 142, 234), new(214, 112, 214), new(41, 184, 219), new(255, 255, 255),
    };

    public void Write(string s)
    {
        foreach (var ch in s) Feed(ch);
        Version++;
    }

    public void Clear() { _lines.Clear(); _lines.Add(new()); _col = 0; Version++; }

    private void Feed(char ch)
    {
        switch (_mode)
        {
            case Mode.Text:
                switch (ch)
                {
                    case '\x1b': _mode = Mode.Esc; break;
                    case '\r': _col = 0; break;
                    case '\n': NewLine(); break;
                    case '\b': if (_col > 0) _col--; break;
                    case '\t': { var n = 8 - (_col % 8); for (var i = 0; i < n; i++) Put(' '); break; }
                    case '\a': break;
                    default: if (ch >= ' ') Put(ch); break;
                }
                break;
            case Mode.Esc:
                if (ch == '[') { _mode = Mode.Csi; _seq.Clear(); }
                else if (ch == ']') { _mode = Mode.Osc; }
                else _mode = Mode.Text;   // ESC =, ESC >, ESC c etc.: ignora
                break;
            case Mode.Csi:
                if (ch >= '@' && ch <= '~') { RunCsi(ch, _seq.ToString()); _mode = Mode.Text; }
                else _seq.Append(ch);
                break;
            case Mode.Osc:   // termina em BEL ou ESC \
                if (ch == '\a') _mode = Mode.Text;
                else if (ch == '\x1b') _mode = Mode.OscEsc;
                break;
            case Mode.OscEsc:
                _mode = Mode.Text;
                break;
        }
    }

    private void NewLine()
    {
        _lines.Add(new());
        _col = 0;
        if (_lines.Count > _maxLines) _lines.RemoveRange(0, _lines.Count - _maxLines);
    }

    private void Put(char ch)
    {
        var line = _lines[^1];
        while (line.Count < _col) line.Add(new Cell { Ch = ' ' });
        var cell = new Cell { Ch = ch, Style = _style };
        if (_col < line.Count) line[_col] = cell; else line.Add(cell);
        _col++;
    }

    private void RunCsi(char final, string args)
    {
        if (args.StartsWith('?') || args.StartsWith('>') || args.StartsWith('=')) return;   // modos privados
        var p = args.Split(';').Select(a => int.TryParse(a, out var v) ? v : -1).ToArray();
        int N(int i, int def) => i < p.Length && p[i] >= 0 ? p[i] : def;
        var line = _lines[^1];
        switch (final)
        {
            case 'm': Sgr(p); break;
            case 'K':
                switch (N(0, 0))
                {
                    case 0: if (_col < line.Count) line.RemoveRange(_col, line.Count - _col); break;
                    case 1: for (var i = 0; i < Math.Min(_col, line.Count); i++) line[i] = new Cell { Ch = ' ' }; break;
                    case 2: line.Clear(); break;
                }
                break;
            case 'J':
                if (N(0, 0) is 2 or 3) Clear();   // limpar tela
                break;
            case 'C': _col += N(0, 1); break;
            case 'D': _col = Math.Max(0, _col - N(0, 1)); break;
            case 'G': _col = Math.Max(0, N(0, 1) - 1); break;
            case 'H': case 'f': if (N(1, 1) - 1 is var c) _col = Math.Max(0, c); break;   // so a coluna; cursor vertical e ignorado
            case 'X': for (var i = 0; i < N(0, 1) && _col + i < line.Count; i++) line[_col + i] = new Cell { Ch = ' ' }; break;
        }
    }

    private void Sgr(int[] p)
    {
        if (p.Length == 1 && p[0] < 0) p = new[] { 0 };   // ESC[m
        for (var i = 0; i < p.Length; i++)
        {
            var c = p[i] < 0 ? 0 : p[i];
            switch (c)
            {
                case 0: _style = default; break;
                case 1: _style = _style with { Bold = true }; break;
                case 3: _style = _style with { Italic = true }; break;
                case 4: _style = _style with { Underline = true }; break;
                case 22: _style = _style with { Bold = false }; break;
                case 23: _style = _style with { Italic = false }; break;
                case 24: _style = _style with { Underline = false }; break;
                case >= 30 and <= 37: _style = _style with { Fg = Ansi16[c - 30] }; break;
                case 39: _style = _style with { Fg = null }; break;
                case >= 40 and <= 47: _style = _style with { Bg = Ansi16[c - 40] }; break;
                case 49: _style = _style with { Bg = null }; break;
                case >= 90 and <= 97: _style = _style with { Fg = Ansi16[c - 90 + 8] }; break;
                case >= 100 and <= 107: _style = _style with { Bg = Ansi16[c - 100 + 8] }; break;
                case 38 or 48:
                    var color = ExtendedColor(p, ref i);
                    if (color is not null) _style = c == 38 ? _style with { Fg = color } : _style with { Bg = color };
                    break;
            }
        }
    }

    private static Rgb? ExtendedColor(int[] p, ref int i)
    {
        if (i + 1 >= p.Length) return null;
        if (p[i + 1] == 5 && i + 2 < p.Length) { var n = p[i + 2]; i += 2; return Palette256(n); }
        if (p[i + 1] == 2 && i + 4 < p.Length)
        {
            var c = new Rgb((byte)Math.Clamp(p[i + 2], 0, 255), (byte)Math.Clamp(p[i + 3], 0, 255), (byte)Math.Clamp(p[i + 4], 0, 255));
            i += 4; return c;
        }
        return null;
    }

    private static Rgb Palette256(int n)
    {
        if (n < 16) return Ansi16[Math.Max(0, n)];
        if (n >= 232) { var g = (byte)(8 + (Math.Min(n, 255) - 232) * 10); return new Rgb(g, g, g); }
        n -= 16;
        byte Lvl(int v) => (byte)(v == 0 ? 0 : 55 + v * 40);
        return new Rgb(Lvl(n / 36), Lvl(n / 6 % 6), Lvl(n % 6));
    }

    /// <summary>Texto simples (sem estilos) das ultimas linhas, para testes e copia.</summary>
    public string PlainText(int lastLines = int.MaxValue) =>
        string.Join("\n", _lines.Skip(Math.Max(0, _lines.Count - lastLines)).Select(l => new string(l.Select(c => c.Ch).ToArray())));

    /// <summary>Linhas com trechos de mesmo estilo agrupados (as ultimas <paramref name="lastLines"/>).</summary>
    public IReadOnlyList<IReadOnlyList<StyledRun>> Snapshot(int lastLines = 200)
    {
        var result = new List<IReadOnlyList<StyledRun>>();
        foreach (var line in _lines.Skip(Math.Max(0, _lines.Count - lastLines)))
        {
            var runs = new List<StyledRun>();
            var sb = new StringBuilder();
            TextStyle? cur = null;
            foreach (var cell in line)
            {
                if (cur is { } s && s != cell.Style) { runs.Add(new StyledRun(sb.ToString(), s)); sb.Clear(); }
                cur = cell.Style;
                sb.Append(cell.Ch);
            }
            if (cur is { } last && sb.Length > 0) runs.Add(new StyledRun(sb.ToString(), last));
            result.Add(runs);
        }
        return result;
    }
}
