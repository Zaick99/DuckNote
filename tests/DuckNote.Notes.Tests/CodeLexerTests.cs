using DuckNote.Notes.Code;

namespace DuckNote.Notes.Tests;

public class CodeLexerTests
{
    [Fact]
    public void Python_is_recognised_from_its_signs() =>
        Assert.Equal(CodeLanguage.Python, CodeLanguages.Guess(["def porte(host):", "    return None"]));

    [Fact]
    public void A_single_vague_sign_is_not_enough() =>
        Assert.Equal(CodeLanguage.Plain, CodeLanguages.Guess(["ciao $mondo"]));

    [Fact]
    public void Keywords_strings_numbers_comments_and_calls_get_their_ink()
    {
        CodeCarry carry = CodeCarry.None;
        IReadOnlyList<CodeSpan> spans = CodeLexer.Line("return bussa(host, 42)  # una alla volta", CodeLanguage.Python, ref carry);

        Assert.Contains(new CodeSpan("return", CodeInk.Keyword), spans);
        Assert.Contains(new CodeSpan("bussa", CodeInk.Call), spans);
        Assert.Contains(new CodeSpan("42", CodeInk.Number), spans);
        Assert.Equal(CodeInk.Comment, spans[^1].Ink);
        Assert.Equal("return bussa(host, 42)  # una alla volta", string.Concat(spans.Select(s => s.Text)));
    }

    [Fact]
    public void A_block_comment_left_open_carries_to_the_next_line()
    {
        IReadOnlyList<IReadOnlyList<CodeSpan>> rows = CodeLexer.Paint(
            ["using System;", "public class A { /* apre", "ancora commento */ void B() {} }"]);

        Assert.Equal(CodeInk.Comment, rows[2][0].Ink);
        Assert.Equal("ancora commento */", rows[2][0].Text);
    }

    [Fact]
    public void An_open_quote_does_not_tint_the_following_lines()
    {
        IReadOnlyList<IReadOnlyList<CodeSpan>> rows = CodeLexer.Paint(
            ["def a():", "    x = \"aperta", "    return None"]);

        Assert.Contains(new CodeSpan("return", CodeInk.Keyword), rows[2]);
    }

    [Fact]
    public void A_digit_inside_a_name_is_not_a_number()
    {
        CodeCarry carry = CodeCarry.None;
        IReadOnlyList<CodeSpan> spans = CodeLexer.Line("var x2 = 3;", CodeLanguage.CSharp, ref carry);

        Assert.DoesNotContain(spans, span => span.Ink == CodeInk.Number && span.Text.Contains('2'));
    }

    [Fact]
    public void Sql_keywords_ignore_case()
    {
        CodeCarry carry = CodeCarry.None;
        IReadOnlyList<CodeSpan> spans = CodeLexer.Line("select * FROM t", CodeLanguage.Sql, ref carry);

        Assert.Contains(new CodeSpan("select", CodeInk.Keyword), spans);
        Assert.Contains(new CodeSpan("FROM", CodeInk.Keyword), spans);
    }

    [Fact]
    public void The_chosen_language_wins_over_the_guess()
    {
        // sembra Python, ma il blocco e' stato messo in Bash: il # e' un commento, def no
        IReadOnlyList<IReadOnlyList<CodeSpan>> rows = CodeLexer.Paint(["def porte(host):", "    return None  # fine"], CodeLanguage.Shell);

        Assert.DoesNotContain(new CodeSpan("def", CodeInk.Keyword), rows[0]);
        Assert.Contains(new CodeSpan("return", CodeInk.Keyword), rows[1]);
        Assert.Equal(CodeInk.Comment, rows[1][^1].Ink);
    }

    [Fact]
    public void Plain_text_has_no_colours_at_all()
    {
        IReadOnlyList<IReadOnlyList<CodeSpan>> rows = CodeLexer.Paint(["if x \"y\" 42 // no"], CodeLanguage.Plain);

        Assert.Equal([new CodeSpan("if x \"y\" 42 // no", CodeInk.Plain)], rows[0]);
    }

    [Fact]
    public void Shells_colour_their_variables()
    {
        CodeCarry carry = CodeCarry.None;
        Assert.Contains(new CodeSpan("${HOME}", CodeInk.Variable), CodeLexer.Line("cd ${HOME} && echo $1", CodeLanguage.Shell, ref carry));
        Assert.Contains(new CodeSpan("%~dp0", CodeInk.Variable), CodeLexer.Line("cd /d %~dp0", CodeLanguage.Batch, ref carry));
        Assert.Contains(new CodeSpan("$env:PATH", CodeInk.Variable), CodeLexer.Line("$env:PATH -split ';'", CodeLanguage.PowerShell, ref carry));
    }

    [Fact]
    public void PowerShell_tells_parameters_from_operators_and_commands()
    {
        CodeCarry carry = CodeCarry.None;
        IReadOnlyList<CodeSpan> spans = CodeLexer.Line("Get-Item -Path $p | ? { $_.Length -gt 0 }", CodeLanguage.PowerShell, ref carry);

        Assert.Contains(new CodeSpan("Get-Item", CodeInk.Call), spans);
        Assert.Contains(new CodeSpan("-Path", CodeInk.Attribute), spans);
        Assert.Contains(new CodeSpan("-gt", CodeInk.Keyword), spans);
    }

    [Fact]
    public void Json_keys_are_not_strings()
    {
        CodeCarry carry = CodeCarry.None;
        IReadOnlyList<CodeSpan> spans = CodeLexer.Line("{\"host\": \"nas\", \"ok\": true}", CodeLanguage.Json, ref carry);

        Assert.Contains(new CodeSpan("\"host\"", CodeInk.Attribute), spans);
        Assert.Contains(new CodeSpan("\"nas\"", CodeInk.Quote), spans);
        Assert.Contains(new CodeSpan("true", CodeInk.Keyword), spans);
    }

    [Fact]
    public void An_xml_tag_written_on_two_lines_keeps_its_attributes()
    {
        IReadOnlyList<IReadOnlyList<CodeSpan>> rows = CodeLexer.Paint(["<host nome=\"router\"", "      ip=\"10.0.0.1\" />"], CodeLanguage.Xml);

        Assert.Contains(new CodeSpan("ip", CodeInk.Attribute), rows[1]);
        Assert.Contains(new CodeSpan("/>", CodeInk.Tag), rows[1]);
    }

    [Fact]
    public void Css_rules_inside_media_are_selectors_and_their_insides_properties()
    {
        IReadOnlyList<IReadOnlyList<CodeSpan>> rows = CodeLexer.Paint(
            ["@media (max-width: 600px) {", "  .menu {", "    display: none;", "  }", "}"], CodeLanguage.Css);

        Assert.Contains(new CodeSpan("max-width", CodeInk.Attribute), rows[0]);
        Assert.Contains(new CodeSpan(".menu", CodeInk.Attribute), rows[1]);
        Assert.Contains(new CodeSpan("display", CodeInk.Attribute), rows[2]);
        Assert.DoesNotContain(rows[2], span => span.Ink == CodeInk.Tag);
    }

    [Fact]
    public void Every_language_has_an_id_a_label_and_rules()
    {
        foreach (CodeLanguage language in CodeLanguages.All)
        {
            Assert.Equal(language, CodeLanguages.FromId(CodeLanguages.Id(language)));
            Assert.False(string.IsNullOrWhiteSpace(CodeLanguages.Label(language)));
            Assert.NotNull(CodeLanguages.Syntax(language));
        }
    }
}
