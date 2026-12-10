using System.Globalization;

namespace Spot.Core;

/// <summary>Expressoes com decimal, virgula decimal (pt-BR), parenteses, %, ^ e funcoes sqrt/round/abs.</summary>
public static class Calculator
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>Retorna null se o texto nao for uma expressao (ou for invalido / divisao por zero).</summary>
    public static decimal? TryEvaluate(string input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        try
        {
            var p = new Parser(input);
            var v = p.ParseAll();
            return p.UsedOperator ? v : null; // numero solto nao e conta
        }
        catch (Exception e) when (e is FormatException or DivideByZeroException or OverflowException or InvalidOperationException)
        {
            return null;
        }
    }

    public static string Format(decimal value) =>
        Math.Round(value, 10).ToString("#,0.##########", PtBr);

    /// <summary>Texto sem separador de milhar, para copiar.</summary>
    public static string FormatPlain(decimal value) =>
        Math.Round(value, 10).ToString("0.##########", PtBr);

    private sealed class Parser
    {
        private readonly string _s;
        private int _i;
        public bool UsedOperator { get; private set; }

        public Parser(string s) { _s = s; }

        public decimal ParseAll()
        {
            var v = Expr();
            Skip();
            if (_i != _s.Length) throw new FormatException();
            return v;
        }

        private void Skip() { while (_i < _s.Length && char.IsWhiteSpace(_s[_i])) _i++; }
        private bool Eat(char c) { Skip(); if (_i < _s.Length && _s[_i] == c) { _i++; return true; } return false; }

        private decimal Expr()
        {
            var v = Term();
            while (true)
            {
                if (Eat('+')) { UsedOperator = true; v += Term(); }
                else if (Eat('-')) { UsedOperator = true; v -= Term(); }
                else return v;
            }
        }

        private decimal Term()
        {
            var v = Power();
            while (true)
            {
                if (Eat('*') || Eat('x') || Eat('×')) { UsedOperator = true; v *= Power(); }
                else if (Eat('/') || Eat('÷')) { UsedOperator = true; var d = Power(); v /= d; }
                else return v;
            }
        }

        // ^ associa a direita: 2^3^2 = 2^9
        private decimal Power()
        {
            var b = Unary();
            if (Eat('^'))
            {
                UsedOperator = true;
                var e = Power();
                return Pow(b, e);
            }
            return b;
        }

        private static decimal Pow(decimal b, decimal e)
        {
            if (e == Math.Truncate(e) && Math.Abs(e) <= 200)
            {
                var n = (int)Math.Abs(e);
                decimal r = 1;
                for (var k = 0; k < n; k++) r = checked(r * b);
                return e < 0 ? 1 / r : r;
            }
            return checked((decimal)Math.Pow((double)b, (double)e));
        }

        private decimal Unary()
        {
            if (Eat('-')) return -Unary();
            if (Eat('+')) return Unary();
            return Postfix();
        }

        private decimal Postfix()
        {
            var v = Primary();
            while (Eat('%')) { UsedOperator = true; v /= 100m; }
            return v;
        }

        private decimal Primary()
        {
            Skip();
            if (Eat('('))
            {
                var v = Expr();
                if (!Eat(')')) throw new FormatException();
                return v;
            }
            if (_i < _s.Length && char.IsLetter(_s[_i]))
            {
                var start = _i;
                while (_i < _s.Length && char.IsLetter(_s[_i])) _i++;
                var name = _s[start.._i].ToLowerInvariant();
                if (!Eat('(')) throw new FormatException();
                var a = Expr();
                decimal? b = null;
                if (Eat(';')) b = Expr();
                if (!Eat(')')) throw new FormatException();
                UsedOperator = true;
                return name switch
                {
                    "sqrt" => a < 0 ? throw new FormatException() : (decimal)Math.Sqrt((double)a),
                    "abs" => Math.Abs(a),
                    "round" => Math.Round(a, b.HasValue ? (int)b.Value : 0, MidpointRounding.AwayFromZero),
                    _ => throw new FormatException(),
                };
            }
            return Number();
        }

        private decimal Number()
        {
            Skip();
            var start = _i;
            var sep = false;
            while (_i < _s.Length && (char.IsDigit(_s[_i]) || (!sep && (_s[_i] == ',' || _s[_i] == '.'))))
            {
                if (_s[_i] == ',' || _s[_i] == '.') sep = true;
                _i++;
            }
            if (_i == start) throw new FormatException();
            var txt = _s[start.._i].Replace(',', '.');
            return decimal.Parse(txt, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
        }
    }
}
