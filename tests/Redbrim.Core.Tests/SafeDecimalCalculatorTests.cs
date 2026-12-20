using Redbrim.Core.Calculator;
using Xunit;

namespace Redbrim.Core.Tests;

public sealed class SafeDecimalCalculatorTests
{
    [Theory]
    [InlineData("=24*365", "8760", "8,760")]
    [InlineData("24*365", "8760", "8,760")]
    [InlineData("= (10 + 5) × 2 − 4 ÷ 2", "28", "28")]
    [InlineData("＝（２４×３６５）", "8760", "8,760")]
    [InlineData("=0.1 + 0.2", "0.3", "0.3")]
    [InlineData("= -5 + --10", "5", "5")]
    [InlineData("= -(2 + 3) * 4", "-20", "-20")]
    [InlineData("=1,000 + 2,500.50", "3500.5", "3,500.5")]
    [InlineData("=1,234,567 + 1", "1234568", "1,234,568")]
    [InlineData("=2026-04-15", "2007", "2,007")] // Explicit '=' still computes subtraction
    public void EvaluatesValidExpressionsWithExactDecimalPrecision(string input, string expectedRaw, string expectedFormatted)
    {
        var result = SafeDecimalCalculator.Evaluate(input);
        Assert.True(result.IsSuccess, $"Expected success for '{input}', got {result.ErrorKind}: {result.ErrorMessage}");
        Assert.Equal(expectedRaw, result.RawValue);
        Assert.Equal(expectedFormatted, result.FormattedValue);
    }

    [Theory]
    [InlineData("=1/0")]
    [InlineData("10 / (5 - 5)")]
    public void ReportsExplicitDivideByZero(string input)
    {
        var result = SafeDecimalCalculator.Evaluate(input);
        Assert.False(result.IsSuccess);
        Assert.Equal(CalculatorErrorKind.DivideByZero, result.ErrorKind);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
    }

    [Fact]
    public void ReportsExplicitOverflow()
    {
        var result = SafeDecimalCalculator.Evaluate("=79228162514264337593543950335 * 10");
        Assert.False(result.IsSuccess);
        Assert.Equal(CalculatorErrorKind.Overflow, result.ErrorKind);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
    }

    [Fact]
    public void RejectsExpressionExceedingMaxLength128()
    {
        string over = "=" + new string('1', 129);
        var result = SafeDecimalCalculator.Evaluate(over);
        Assert.False(result.IsSuccess);
        Assert.Equal(CalculatorErrorKind.ExpressionTooLong, result.ErrorKind);
    }

    [Fact]
    public void LongNonMathUrlOrPathWithoutEqualsReturnsNotAnExpressionInsteadOfError()
    {
        string longUrl = "https://example.com/very/long/path/" + new string('a', 150) + "?q=1+2";
        var urlResult = SafeDecimalCalculator.Evaluate(longUrl);
        Assert.False(urlResult.IsSuccess);
        Assert.Equal(CalculatorErrorKind.NotAnExpression, urlResult.ErrorKind);

        string longPath = @"D:\workspace\" + new string('x', 140) + @"\report-2026.docx";
        var pathResult = SafeDecimalCalculator.Evaluate(longPath);
        Assert.False(pathResult.IsSuccess);
        Assert.Equal(CalculatorErrorKind.NotAnExpression, pathResult.ErrorKind);
    }

    [Theory]
    [InlineData("=1,2345")]
    [InlineData("=1234,567")]
    [InlineData("=1,23")]
    public void RejectsMalformedThousandSeparatorCommas(string input)
    {
        var result = SafeDecimalCalculator.Evaluate(input);
        Assert.False(result.IsSuccess);
        Assert.Equal(CalculatorErrorKind.SyntaxError, result.ErrorKind);
    }

    [Theory]
    [InlineData("2026-04-15")]
    [InlineData("2026-4-5")]
    [InlineData("2026/04/15")]
    public void BareIsoDatesWithoutEqualsAreNotHijackedAsMath(string input)
    {
        var result = SafeDecimalCalculator.Evaluate(input);
        Assert.False(result.IsSuccess);
        Assert.Equal(CalculatorErrorKind.NotAnExpression, result.ErrorKind);
    }

    [Fact]
    public void EnforcesMaxNestingDepth16()
    {
        string depth16 = "=" + new string('(', 16) + "42" + new string(')', 16);
        var ok = SafeDecimalCalculator.Evaluate(depth16);
        Assert.True(ok.IsSuccess);
        Assert.Equal(42m, ok.Value);

        string depth17 = "=" + new string('(', 17) + "42" + new string(')', 17);
        var fail = SafeDecimalCalculator.Evaluate(depth17);
        Assert.False(fail.IsSuccess);
        Assert.Equal(CalculatorErrorKind.NestingTooDeep, fail.ErrorKind);
    }

    [Theory]
    [InlineData("chrome")]
    [InlineData("2026")]
    [InlineData("C:\\Users\\Admin")]
    [InlineData("")]
    public void NonExpressionWithoutEqualsDoesNotHijackGeneralSearch(string input)
    {
        var result = SafeDecimalCalculator.Evaluate(input);
        Assert.False(result.IsSuccess);
        Assert.Equal(CalculatorErrorKind.NotAnExpression, result.ErrorKind);
    }

    [Fact]
    public void ExplicitEqualsWithSyntaxErrorReturnsClearError()
    {
        var result = SafeDecimalCalculator.Evaluate("=2 + * 3");
        Assert.False(result.IsSuccess);
        Assert.True(result.IsExplicitPrefix);
        Assert.Equal(CalculatorErrorKind.SyntaxError, result.ErrorKind);
    }
}
