using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Redbrim.Core.Calculator;

public enum CalculatorErrorKind
{
    None = 0,
    NotAnExpression,
    ExpressionTooLong,
    NestingTooDeep,
    DivideByZero,
    Overflow,
    SyntaxError
}

public sealed record CalculationResult(
    bool IsSuccess,
    bool IsExplicitPrefix,
    decimal? Value,
    string? RawValue,
    string? FormattedValue,
    string NormalizedExpression,
    CalculatorErrorKind ErrorKind,
    string? ErrorMessage)
{
    public static CalculationResult NotMath(string normalized, bool explicitPrefix = false) =>
        new(false, explicitPrefix, null, null, null, normalized, CalculatorErrorKind.NotAnExpression, null);

    public static CalculationResult Fail(string normalized, bool explicitPrefix, CalculatorErrorKind kind, string message) =>
        new(false, explicitPrefix, null, null, null, normalized, kind, message);

    public static CalculationResult Success(string normalized, bool explicitPrefix, decimal value)
    {
        decimal clean = NormalizeDecimal(value);
        string raw = clean.ToString(CultureInfo.InvariantCulture);
        string formatted = FormatWithGrouping(clean);
        return new CalculationResult(true, explicitPrefix, clean, raw, formatted, normalized, CalculatorErrorKind.None, null);
    }

    private static decimal NormalizeDecimal(decimal value)
    {
        // Strip trailing fractional zeros (e.g. 0.300 -> 0.3, 12.00 -> 12) and normalize -0 to 0.
        decimal normalized = value / 1.000000000000000000000000000000m;
        return normalized == 0m ? 0m : normalized;
    }

    private static string FormatWithGrouping(decimal value)
    {
        string raw = value.ToString(CultureInfo.InvariantCulture);
        bool negative = raw.StartsWith('-');
        string unsigned = negative ? raw[1..] : raw;

        int dotIndex = unsigned.IndexOf('.');
        string intPart = dotIndex >= 0 ? unsigned[..dotIndex] : unsigned;
        string fracPart = dotIndex >= 0 ? unsigned[dotIndex..] : string.Empty;

        var sb = new StringBuilder(unsigned.Length + 8);
        if (negative) sb.Append('-');

        int lead = intPart.Length % 3;
        if (lead == 0 && intPart.Length > 0) lead = 3;

        for (int i = 0; i < intPart.Length; i++)
        {
            if (i > 0 && (i - lead) % 3 == 0)
            {
                sb.Append(',');
            }
            sb.Append(intPart[i]);
        }

        sb.Append(fracPart);
        return sb.ToString();
    }
}

/// <summary>
/// Zero-eval recursive-descent System.Decimal calculator supporting optional leading '=',
/// +, -, *, /, unary +/-, parentheses, Unicode operators (× ÷ − and fullwidth variants),
/// length <= 128, and nesting depth <= 16.
/// </summary>
public static partial class SafeDecimalCalculator
{
    public const int MaxExpressionLength = 128;
    public const int MaxNestingDepth = 16;

    // Matches bare ISO-like calendar dates (e.g., 2026-04-15, 2026-4-5, 2026/04/15) so file/log date queries
    // without an explicit '=' prefix are never hijacked as subtraction or division.
    [GeneratedRegex(@"^\d{4}([-/])(0?[1-9]|1[0-2])\1(0?[1-9]|[12]\d|3[01])$", RegexOptions.CultureInvariant)]
    private static partial Regex BareDatePattern();

    public static CalculationResult Evaluate(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return CalculationResult.NotMath(string.Empty);
        }

        string trimmed = NormalizeCharacters(input.Trim());
        bool explicitPrefix = false;

        if (trimmed.StartsWith('='))
        {
            explicitPrefix = true;
            trimmed = trimmed[1..].Trim();
            if (trimmed.Length == 0)
            {
                return CalculationResult.Fail(string.Empty, true, CalculatorErrorKind.SyntaxError, "请输入需要计算的表达式");
            }
        }

        // Check math candidacy BEFORE MaxExpressionLength so pasting >128-char URLs/paths without '='
        // returns NotAnExpression instead of triggering a spurious calculator error banner.
        if (!explicitPrefix && (!LooksLikeImplicitMath(trimmed) || BareDatePattern().IsMatch(trimmed)))
        {
            return CalculationResult.NotMath(trimmed, false);
        }

        if (trimmed.Length > MaxExpressionLength)
        {
            return CalculationResult.Fail(
                trimmed,
                explicitPrefix,
                CalculatorErrorKind.ExpressionTooLong,
                $"表达式长度超过上限（最多 {MaxExpressionLength} 个字符）");
        }

        var parser = new Parser(trimmed);
        try
        {
            decimal value = parser.ParseExpression();
            parser.SkipWhitespace();
            if (!parser.IsAtEnd)
            {
                return explicitPrefix
                    ? CalculationResult.Fail(trimmed, true, CalculatorErrorKind.SyntaxError, $"无法识别的符号 '{parser.Peek()}'")
                    : CalculationResult.NotMath(trimmed, false);
            }

            if (!explicitPrefix && !parser.SawOperator)
            {
                // Avoid hijacking a bare number (e.g. "2026" searching for a file) unless prefixed with '='.
                return CalculationResult.NotMath(trimmed, false);
            }

            return CalculationResult.Success(trimmed, explicitPrefix, value);
        }
        catch (CalcParseException ex)
        {
            if (!explicitPrefix && ex.Kind == CalculatorErrorKind.SyntaxError)
            {
                return CalculationResult.NotMath(trimmed, false);
            }

            return CalculationResult.Fail(trimmed, explicitPrefix, ex.Kind, ex.Message);
        }
        catch (DivideByZeroException)
        {
            return CalculationResult.Fail(trimmed, explicitPrefix, CalculatorErrorKind.DivideByZero, "除数不能为零");
        }
        catch (OverflowException)
        {
            return CalculationResult.Fail(trimmed, explicitPrefix, CalculatorErrorKind.Overflow, "计算结果超出十进制精度范围");
        }
    }

    private static string NormalizeCharacters(string raw)
    {
        var sb = new StringBuilder(raw.Length);
        foreach (char c in raw)
        {
            char mapped = c switch
            {
                '×' or '✕' or '·' or '＊' => '*',
                '÷' or '／' => '/',
                '−' or '–' or '—' or '－' => '-',
                '＋' => '+',
                '（' => '(',
                '）' => ')',
                '＝' => '=',
                '．' => '.',
                >= '０' and <= '９' => (char)('0' + (c - '０')),
                _ => c
            };
            sb.Append(mapped);
        }

        return sb.ToString();
    }

    private static bool LooksLikeImplicitMath(string s)
    {
        bool hasDigit = false;
        bool hasOperator = false;

        foreach (char c in s)
        {
            if (char.IsDigit(c))
            {
                hasDigit = true;
            }
            else if (c is '+' or '-' or '*' or '/')
            {
                hasOperator = true;
            }
            else if (c is '.' or '(' or ')' or ' ' or ',')
            {
                continue;
            }
            else
            {
                return false;
            }
        }

        return hasDigit && hasOperator;
    }

    private sealed class CalcParseException(CalculatorErrorKind kind, string message) : Exception(message)
    {
        public CalculatorErrorKind Kind { get; } = kind;
    }

    private ref struct Parser
    {
        private readonly ReadOnlySpan<char> _text;
        private int _pos;
        private int _depth;

        public bool SawOperator { get; private set; }
        public readonly bool IsAtEnd => _pos >= _text.Length;

        public Parser(string text)
        {
            _text = text.AsSpan();
            _pos = 0;
            _depth = 0;
            SawOperator = false;
        }

        public readonly char Peek() => _pos < _text.Length ? _text[_pos] : '\0';

        public void SkipWhitespace()
        {
            while (_pos < _text.Length && char.IsWhiteSpace(_text[_pos]))
            {
                _pos++;
            }
        }

        public decimal ParseExpression()
        {
            decimal left = ParseTerm();
            while (true)
            {
                SkipWhitespace();
                char op = Peek();
                if (op is '+' or '-')
                {
                    _pos++;
                    SawOperator = true;
                    decimal right = ParseTerm();
                    checked
                    {
                        left = op == '+' ? left + right : left - right;
                    }
                }
                else
                {
                    break;
                }
            }

            return left;
        }

        private decimal ParseTerm()
        {
            decimal left = ParseUnary();
            while (true)
            {
                SkipWhitespace();
                char op = Peek();
                if (op is '*' or '/')
                {
                    _pos++;
                    SawOperator = true;
                    decimal right = ParseUnary();
                    if (op == '/')
                    {
                        if (right == 0m)
                        {
                            throw new DivideByZeroException();
                        }

                        checked
                        {
                            left /= right;
                        }
                    }
                    else
                    {
                        checked
                        {
                            left *= right;
                        }
                    }
                }
                else
                {
                    break;
                }
            }

            return left;
        }

        private decimal ParseUnary()
        {
            SkipWhitespace();
            char ch = Peek();
            if (ch is '+' or '-')
            {
                EnterDepth();
                try
                {
                    _pos++;
                    decimal operand = ParseUnary();
                    checked
                    {
                        return ch == '-' ? -operand : operand;
                    }
                }
                finally
                {
                    _depth--;
                }
            }

            return ParsePrimary();
        }

        private decimal ParsePrimary()
        {
            SkipWhitespace();
            if (IsAtEnd)
            {
                throw new CalcParseException(CalculatorErrorKind.SyntaxError, "表达式不完整");
            }

            if (Peek() == '(')
            {
                EnterDepth();
                try
                {
                    _pos++; // consume '('
                    decimal inner = ParseExpression();
                    SkipWhitespace();
                    if (Peek() != ')')
                    {
                        throw new CalcParseException(CalculatorErrorKind.SyntaxError, "括号未闭合");
                    }

                    _pos++; // consume ')'
                    return inner;
                }
                finally
                {
                    _depth--;
                }
            }

            return ParseNumber();
        }

        private decimal ParseNumber()
        {
            SkipWhitespace();
            int start = _pos;
            bool sawDigit = false;
            bool sawDot = false;
            int digitsBeforeFirstComma = 0;
            bool sawComma = false;
            var sb = new StringBuilder();

            while (!IsAtEnd)
            {
                char c = _text[_pos];
                if (char.IsDigit(c))
                {
                    sawDigit = true;
                    if (!sawDot && !sawComma) digitsBeforeFirstComma++;
                    sb.Append(c);
                    _pos++;
                }
                else if (c == '.' && !sawDot)
                {
                    sawDot = true;
                    sb.Append(c);
                    _pos++;
                }
                else if (c == ',' &&
                         sawDigit &&
                         !sawDot &&
                         (sawComma || digitsBeforeFirstComma is >= 1 and <= 3) &&
                         _pos + 3 < _text.Length &&
                         char.IsDigit(_text[_pos + 1]) &&
                         char.IsDigit(_text[_pos + 2]) &&
                         char.IsDigit(_text[_pos + 3]) &&
                         (_pos + 4 >= _text.Length || !char.IsDigit(_text[_pos + 4])))
                {
                    // Strict thousand-separator validation: 1..3 leading digits before first comma,
                    // followed by EXACTLY 3 digits (rejects malformed inputs like "1,2345" or "1234,567").
                    sawComma = true;
                    _pos++;
                }
                else
                {
                    break;
                }
            }

            if (!sawDigit)
            {
                throw new CalcParseException(CalculatorErrorKind.SyntaxError, $"位置 {start} 附近缺少有效数字");
            }

            string token = sb.ToString();
            if (!decimal.TryParse(token, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal value))
            {
                throw new OverflowException();
            }

            return value;
        }

        private void EnterDepth()
        {
            _depth++;
            if (_depth > MaxNestingDepth)
            {
                throw new CalcParseException(
                    CalculatorErrorKind.NestingTooDeep,
                    $"表达式嵌套层数超过上限（最多 {MaxNestingDepth} 层）");
            }
        }
    }
}
