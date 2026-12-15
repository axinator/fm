using FiFM.Core;
using Xunit;

namespace FiFM.Core.Tests;

/// <summary>Тесты токенизатора подсветки синтаксиса (VIEW-01).</summary>
public class SyntaxHighlighterTests
{
    [Fact]
    public void Tokenize_EmptyText_ReturnsEmpty()
    {
        Assert.Empty(SyntaxHighlighter.Tokenize(string.Empty));
    }

    [Fact]
    public void Tokenize_Keyword_Detected()
    {
        var text = "if (x)";
        var tokens = SyntaxHighlighter.Tokenize(text);
        var keyword = tokens.Single(t => t.Type == TokenType.Keyword);
        Assert.Equal("if", text.Substring(keyword.Start, keyword.Length));
    }

    [Fact]
    public void Tokenize_Keyword_CaseInsensitive()
    {
        var text = "PUBLIC void Main()";
        var tokens = SyntaxHighlighter.Tokenize(text);
        Assert.Contains(tokens, t => t.Type == TokenType.Keyword && t.Start == 0);
        Assert.Contains(tokens, t => t.Type == TokenType.Keyword && t.Start == 7);
    }

    [Fact]
    public void Tokenize_Identifier_NotKeyword()
    {
        var tokens = SyntaxHighlighter.Tokenize("iffy");
        Assert.Single(tokens);
        Assert.Equal(TokenType.Text, tokens[0].Type);
    }

    [Fact]
    public void Tokenize_DoubleQuotedString_Detected()
    {
        var text = "var s = \"abc\";";
        var tokens = SyntaxHighlighter.Tokenize(text);
        var str = tokens.Single(t => t.Type == TokenType.String);
        Assert.Equal("\"abc\"", text.Substring(str.Start, str.Length));
    }

    [Fact]
    public void Tokenize_SingleQuotedString_Detected()
    {
        var tokens = SyntaxHighlighter.Tokenize("'q'");
        Assert.Single(tokens);
        Assert.Equal(TokenType.String, tokens[0].Type);
    }

    [Fact]
    public void Tokenize_EscapeInsideString_Skipped()
    {
        // \" внутри строки не закрывает литерал
        var text = "\"a\\\"b\";";
        var tokens = SyntaxHighlighter.Tokenize(text);
        var strings = tokens.Where(t => t.Type == TokenType.String).ToList();
        Assert.Single(strings);
        Assert.Equal(text.Substring(0, 6), text.Substring(strings[0].Start, strings[0].Length));
    }

    [Fact]
    public void Tokenize_SlashComment_Detected()
    {
        var text = "code // tail";
        var tokens = SyntaxHighlighter.Tokenize(text);
        var comment = tokens.Single(t => t.Type == TokenType.Comment);
        Assert.Equal("// tail", text.Substring(comment.Start, comment.Length));
    }

    [Fact]
    public void Tokenize_HashComment_Detected()
    {
        var text = "echo hi # note";
        var tokens = SyntaxHighlighter.Tokenize(text);
        var comment = tokens.Single(t => t.Type == TokenType.Comment);
        Assert.Equal("# note", text.Substring(comment.Start, comment.Length));
    }

    [Fact]
    public void Tokenize_Number_Integer()
    {
        var text = "x = 42;";
        var tokens = SyntaxHighlighter.Tokenize(text);
        var number = tokens.Single(t => t.Type == TokenType.Number);
        Assert.Equal("42", text.Substring(number.Start, number.Length));
    }

    [Fact]
    public void Tokenize_Number_Hex()
    {
        var tokens = SyntaxHighlighter.Tokenize("0xFF");
        Assert.Single(tokens);
        Assert.Equal(TokenType.Number, tokens[0].Type);
    }

    [Fact]
    public void Tokenize_Number_DecimalAndExponent()
    {
        var tokens = SyntaxHighlighter.Tokenize("1.5e-3");
        Assert.Single(tokens);
        Assert.Equal(TokenType.Number, tokens[0].Type);
        Assert.Equal("1.5e-3", "1.5e-3".Substring(tokens[0].Start, tokens[0].Length));
    }

    [Fact]
    public void Tokenize_CoversWholeText_Contiguous()
    {
        const string text = "int x = 10; // ok\nstring s = \"a\";";
        var tokens = SyntaxHighlighter.Tokenize(text);
        int position = 0;
        foreach (var t in tokens)
        {
            Assert.Equal(position, t.Start);
            position += t.Length;
        }
        Assert.Equal(text.Length, position);
    }

    [Fact]
    public void Tokenize_MixedCode_AllTypesPresent()
    {
        var tokens = SyntaxHighlighter.Tokenize("public class Foo { int n = 1; }");
        Assert.Contains(tokens, t => t.Type == TokenType.Keyword);
        Assert.Contains(tokens, t => t.Type == TokenType.Number);
    }

    [Fact]
    public void NullText_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => SyntaxHighlighter.Tokenize(null!));
    }
}
