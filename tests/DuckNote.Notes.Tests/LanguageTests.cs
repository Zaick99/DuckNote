using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using DuckNote.App.Scanning;
using DuckNote.Notes.Charts;
using DuckNote.Notes.Scanning;
using DuckNote.Notes.Settings;
using DuckNote.Scan;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DuckNote.Notes.Tests;

/// <summary>Le prove che cambiano la lingua di tutto il programma girano da sole, dopo le altre.</summary>
[CollectionDefinition(nameof(English), DisableParallelization = true)]
public sealed class English;

/// <summary>Il catalogo: ogni testo dell'interfaccia ha il suo inglese, con gli stessi pezzi dentro.</summary>
public sealed partial class LanguageTests
{
    [Fact]
    public void Every_text_in_the_code_has_its_english()
    {
        string[] missing = [.. CodeKeys().Concat(MarkupKeys())
            .Where(one => !L.Catalogue.ContainsKey(one.Key))
            .Select(one => $"{one.File}: {one.Key}").Distinct().Order()];

        Assert.True(missing.Length == 0, "Senza inglese in en.json:\n" + string.Join('\n', missing));
    }

    [Fact]
    public void A_sentence_of_the_catalogue_is_never_written_without_asking_for_its_english()
    {
        // un $"Intervento su {nome}" senza L.F resta in italiano anche con l'interfaccia in inglese
        string[] bare = [.. from file in Sources("*.cs")
            from said in CSharpSyntaxTree.ParseText(File.ReadAllText(file)).GetRoot().DescendantNodes().OfType<InterpolatedStringExpressionSyntax>()
            let key = Text(said)
            where key is not null && L.Catalogue.TryGetValue(key, out string? english) && english != key
            where said.Parent is not ArgumentSyntax { Parent.Parent: InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.Text: "L" } } } }
            where said.Parent is not ArgumentSyntax { Parent.Parent: InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.Text: "WriteLine" } } } // per chi sviluppa
            select $"{Path.GetFileName(file)}: {key}"];

        Assert.True(bare.Length == 0, "Senza L.F:\n" + string.Join('\n', bare));
    }

    [Fact]
    public void A_translation_keeps_the_same_pieces()
    {
        string[] different = [.. L.Catalogue
            .Where(pair => !Pieces(pair.Key).SetEquals(Pieces(pair.Value)))
            .Select(pair => $"{pair.Key} => {pair.Value}")];

        Assert.True(different.Length == 0, "Pezzi {0} diversi:\n" + string.Join('\n', different));
    }

    [Fact]
    public void A_translation_is_never_empty_and_keeps_the_spaces_at_its_ends()
    {
        string[] wrong = [.. L.Catalogue
            .Where(pair => pair.Value.Length == 0
                || char.IsWhiteSpace(pair.Key[0]) != char.IsWhiteSpace(pair.Value[0])
                || char.IsWhiteSpace(pair.Key[^1]) != char.IsWhiteSpace(pair.Value[^1]))
            .Select(pair => $"«{pair.Key}» => «{pair.Value}»")];

        Assert.True(wrong.Length == 0, string.Join('\n', wrong));
    }

    [Fact]
    public void The_types_found_by_the_scan_can_be_said_in_english()
    {
        IEnumerable<string> types = typeof(DeviceIdentity).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral && field.FieldType == typeof(string))
            .Select(field => (string)field.GetRawConstantValue()!)
            .Where(type => type.Length > 1 && char.IsUpper(type[0]));

        Assert.All(types, type => Assert.True(L.Catalogue.ContainsKey(type), type));
    }

    [Theory]
    [InlineData("it-IT", "en", "en-GB")]
    [InlineData("en-US", "en", "en-US")]
    [InlineData("de-DE", "it", "it-IT")]
    [InlineData("it-CH", "it", "it-CH")]
    public void Dates_follow_the_language_and_keep_the_habits_of_a_system_that_speaks_it(string system, string code, string expected) =>
        Assert.Equal(expected, L.Culture(CultureInfo.GetCultureInfo(system), code).Name);

    [Theory]
    [InlineData("en", "en")]
    [InlineData("it", "it")]
    [InlineData("xx", "en")]
    [InlineData(null, "en")]
    public void An_unknown_language_is_english(string? written, string expected)
    {
        Assert.Equal(expected, L.Known(written));
        AppSettings settings = new() { Language = written! };
        settings.Sane();
        Assert.Equal(expected, settings.Language);
    }

    [Fact]
    public void A_name_given_by_DuckNote_is_recognised_in_every_language()
    {
        Assert.True(L.Same("Interventi", "Interventi"));
        Assert.True(L.Same(L.Catalogue["Interventi"], "Interventi"));
        Assert.False(L.Same("Altro", "Interventi"));
        Assert.False(L.Same(null, "Interventi"));
    }

    [Fact]
    public void Hosts_are_searched_with_the_fields_of_both_languages()
    {
        Assert.Equal(HostQuery.Fields["nome"], HostQuery.Fields["name"]);
        Assert.Equal(HostQuery.Fields["tipo"], HostQuery.Fields["type"]);
        Assert.Equal(HostQuery.Fields["produttore"], HostQuery.Fields["vendor"]);
        Assert.Equal(HostQuery.Fields["gruppo"], HostQuery.Fields["group"]);
        Assert.Equal(HostQuery.Fields["stato"], HostQuery.Fields["state"]);
        // la casella di ricerca dice i campi della lingua in uso: devono esserci tutti
        string said = L.Catalogue["Testo libero, oppure per campo: ip: nome: mac: porta: os: tipo: produttore: gruppo: web: nota: stato:"];
        string[] fields = [.. FieldNames().Matches(said[(said.IndexOf(':') + 1)..]).Select(match => match.Groups[1].Value)];
        Assert.Equal(11, fields.Length);
        Assert.All(fields, field => Assert.True(HostQuery.Fields.ContainsKey(field), field));
    }

    [Fact]
    public void A_chart_can_be_written_with_english_words()
    {
        ChartSpec chart = ChartSpec.Read("type: horizontal bars\ntitle: Ping\nunit: ms\ncolour: green\nvalues: no\n\nnas 12\ngateway 1.5");
        Assert.Equal(ChartShape.HBars, chart.Shape);
        Assert.Equal(("Ping", "ms", "Green", false), (chart.Title, chart.Unit, chart.Color, chart.ShowValues));
        Assert.Equal([12, 1.5], chart.Points.Select(point => point.Value));
        // sul disco resta un testo solo, uguale in tutte le lingue
        Assert.StartsWith("tipo: barre orizzontali\ntitolo: Ping\nunita: ms\n", chart.Write(), StringComparison.Ordinal);
    }

    [Fact]
    public void Reopening_waits_for_the_copy_that_is_closing()
    {
        ProcessStartInfo windows = Relaunch.Command(@"C:\Tools\DuckNote.exe", mac: false, 1234);
        Assert.Equal(@"C:\Tools\DuckNote.exe", windows.FileName);
        Assert.Equal(["--after", "1234"], windows.ArgumentList);

        ProcessStartInfo mac = Relaunch.Command("/Applications/DuckNote.app/Contents/MacOS/DuckNote", mac: true, 1234);
        Assert.Equal("/usr/bin/open", mac.FileName);
        Assert.Equal(["-n", "/Applications/DuckNote.app", "--args", "--after", "1234"], mac.ArgumentList);

        ProcessStartInfo sources = Relaunch.Command("/usr/lib/dotnet/dotnet", mac: false, 1234, "/src/DuckNote.dll");
        Assert.Equal(["/src/DuckNote.dll", "--after", "1234"], sources.ArgumentList);

        // una copia che non c'e' piu', o argomenti di altro genere: si parte subito
        Relaunch.WaitForPrevious(["DuckNote", "--after", int.MaxValue.ToString(CultureInfo.InvariantCulture)]);
        Relaunch.WaitForPrevious(["DuckNote", "--after"]);
        Relaunch.WaitForPrevious(["DuckNote", "--after", "domani"]);
    }

    [Fact]
    public void A_new_space_speaks_the_language_of_the_one_it_was_made_from()
    {
        string folder = Directory.CreateTempSubdirectory("ducknote-lingua-").FullName;
        try
        {
            AppSettings settings = new() { Language = L.Italian };
            Assert.True(settings.Seed(folder));
            Assert.Contains("\"it\"", File.ReadAllText(Path.Combine(folder, "settings.json")), StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    // ------------------------------------------------------------------ i testi nei sorgenti

    private static IEnumerable<(string File, string Key)> CodeKeys()
    {
        foreach (string file in Sources("*.cs"))
        {
            foreach (InvocationExpressionSyntax call in CSharpSyntaxTree.ParseText(File.ReadAllText(file)).GetRoot()
                .DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                if (call.Expression is not MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.Text: "L" } } said)
                {
                    continue;
                }

                string?[] texts = [.. call.ArgumentList.Arguments.Select(argument => Text(argument.Expression))];
                string? key = said.Name.Identifier.Text switch
                {
                    "T" or "F" or "Same" => texts[^1],
                    "In" => texts is [{ } where, { } text] ? $"{where}|{text}" : null,
                    _ => null
                };

                if (key is not null)
                {
                    yield return (Path.GetFileName(file), key);
                }
            }
        }
    }

    private static IEnumerable<(string File, string Key)> MarkupKeys() =>
        from file in Sources("*.xaml").Concat(Sources("*.axaml"))
        from Match match in MarkupText().Matches(File.ReadAllText(file))
        select (Path.GetFileName(file), System.Net.WebUtility.HtmlDecode(match.Groups[1].Value).Replace("\\'", "'", StringComparison.Ordinal));

    private static IEnumerable<string> Sources(string pattern, [CallerFilePath] string here = "") =>
        Directory.EnumerateFiles(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src"), pattern, SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !file.Contains("node_modules", StringComparison.Ordinal));

    /// <summary>La chiave di un testo scritto li': le parti di un "$…{x}…" diventano {0}, {1}...</summary>
    private static string? Text(ExpressionSyntax expression)
    {
        switch (expression)
        {
            case LiteralExpressionSyntax literal when literal.IsKind(SyntaxKind.StringLiteralExpression):
                return literal.Token.ValueText;
            case BinaryExpressionSyntax sum when sum.IsKind(SyntaxKind.AddExpression):
                return Text(sum.Left) is { } left && Text(sum.Right) is { } right ? left + right : null;
            case InterpolatedStringExpressionSyntax said:
                StringBuilder key = new();
                int piece = 0;
                foreach (InterpolatedStringContentSyntax part in said.Contents)
                {
                    if (part is InterpolationSyntax hole)
                    {
                        key.Append('{').Append(piece++).Append(hole.AlignmentClause?.ToString()).Append(hole.FormatClause is { } format ? ":" + format.FormatStringToken.ValueText : null).Append('}');
                    }
                    else if (part is InterpolatedStringTextSyntax text)
                    {
                        key.Append(text.TextToken.ValueText);
                    }
                }

                return key.ToString();
            default:
                return null;
        }
    }

    private static HashSet<string> Pieces(string text) => [.. Piece().Matches(text).Select(match => match.Value)];

    [GeneratedRegex(@"\{\d+[^}]*\}")]
    private static partial Regex Piece();

    [GeneratedRegex(@"\{ui:T '((?:[^'\\]|\\.)*)'\}")]
    private static partial Regex MarkupText();

    [GeneratedRegex(@"(\w+):")]
    private static partial Regex FieldNames();
}

/// <summary>Quello che cambia davvero quando la lingua e' l'inglese.</summary>
[Collection(nameof(English))]
public sealed class EnglishTests : IDisposable
{
    public EnglishTests() => L.Use(L.English);

    public void Dispose() => L.Use(L.Italian);

    [Fact]
    public void Texts_come_from_the_catalogue_and_a_missing_one_stays_readable()
    {
        Assert.Equal("Save", L.T("Salva"));
        Assert.Equal("Cancel", L.T("Annulla"));
        Assert.Equal("Undo", L.In("undo", "Annulla"));
        Assert.Equal("Parola mai tradotta", L.T("Parola mai tradotta"));
        Assert.Equal("09:05", L.Clock(new DateTime(2026, 12, 25, 9, 5, 0)));
    }

    [Fact]
    public void Chart_numbers_are_written_and_read_the_english_way()
    {
        Assert.Equal("1,234.5 ms", ChartLayout.Format(1234.5, "ms"));
        Assert.Equal("12.5", ChartDraft.Show(12.5));
        Assert.Equal(1200, ChartDraft.ParseNumber("1,200"));
        Assert.Equal(1.2, ChartDraft.ParseNumber("1.200"));
        Assert.Equal(1200000, ChartDraft.ParseNumber("1.200.000"));
        Assert.Equal(12.5, ChartDraft.ParseNumber("12,5"));
    }

    [Fact]
    public void A_scan_read_back_from_the_note_speaks_the_language_of_today()
    {
        // scritta quando la lingua era l'italiano: lo stato si rilegge dal suo numero, il tipo si traduce
        HostRow row = HostRow.FromRecord(new Dictionary<string, string>
        {
            ["IP"] = "192.168.1.10",
            ["DeviceType"] = DeviceIdentity.Printer,
            ["Rank"] = "0",
            ["Status"] = "attivo",
            ["Vendor"] = "MAC locale / randomizzato"
        });

        Assert.Equal("Local / randomised MAC", row.Vendor);
        Assert.Equal("Local / randomised MAC", new OuiVendorLookup().Describe("62:11:22:33:44:55"));
        Assert.Equal("Printer", row.Kind);
        Assert.Equal(DeviceIdentity.Printer, row.DeviceType);
        Assert.Equal(HostStatusText.Describe((HostStatus)0), row.Status);
        Assert.NotEqual("attivo", row.Status);
    }
}

public sealed class ItalianNumbersTests
{
    [Fact]
    public void Chart_numbers_stay_italian_without_a_choice()
    {
        Assert.Equal("1.234,5 ms", ChartLayout.Format(1234.5, "ms"));
        Assert.Equal("12,5", ChartDraft.Show(12.5));
        Assert.Equal(1200, ChartDraft.ParseNumber("1.200"));
        Assert.Equal(1.2, ChartDraft.ParseNumber("1,200"));
        Assert.Equal("09.05", L.Clock(new DateTime(2026, 12, 25, 9, 5, 0)));
    }
}
