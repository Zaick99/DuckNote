using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using DuckNote.Notes.Code;

namespace DuckNote.Notes.Tests;

/// <summary>
/// I colori del codice sono gli stessi su Windows (CodeLexer.cs) e sul Mac (lexer.js): tutti e
/// due colorano gli esempi di Fixtures/code-ink.json come c'e' scritto. Se il C# cambia di
/// proposito, DUCKNOTE_WRITE_FIXTURES=1 riscrive i risultati attesi, e la prova dell'editor
/// (test/lexer.mjs) dice se lexer.js e' rimasto indietro.
/// </summary>
public class CodeInkParityTests
{
    private const string Name = "code-ink.json";

    [Fact]
    public void The_shared_examples_are_painted_as_written()
    {
        bool rewrite = Environment.GetEnvironmentVariable("DUCKNOTE_WRITE_FIXTURES") == "1";
        string path = rewrite ? Source() : Path.Combine(AppContext.BaseDirectory, "Fixtures", Name);
        JsonArray cases = JsonNode.Parse(File.ReadAllText(path))!.AsArray();
        List<string> wrong = [];

        foreach (JsonNode? item in cases)
        {
            string language = (string?)item!["language"] ?? "";
            string[] lines = [.. item["lines"]!.AsArray().Select(line => (string)line!)];
            string guess = CodeLanguages.Id(CodeLanguages.Guess(lines));
            JsonArray painted = Painted(CodeLexer.Paint(lines, CodeLanguages.FromId(language)));

            if (rewrite)
            {
                item["guess"] = guess;
                item["spans"] = painted;
            }
            else if ((string?)item["guess"] != guess || !JsonNode.DeepEquals(item["spans"], painted))
            {
                wrong.Add($"{(language.Length > 0 ? language : "automatica")}: {lines[0]}");
            }
        }

        if (rewrite)
        {
            File.WriteAllText(path, Format(cases));
        }

        Assert.True(wrong.Count == 0, "Colorati diversamente:\n" + string.Join('\n', wrong));
    }

    private static JsonArray Painted(IReadOnlyList<IReadOnlyList<CodeSpan>> rows) =>
        new([.. rows.Select(row => (JsonNode)new JsonArray([.. row.Select(span =>
            (JsonNode)new JsonArray(span.Text, span.Ink.ToString().ToLowerInvariant()))]))]);

    /// <summary>Il file vero, nel sorgente, per riscriverlo.</summary>
    private static string Source()
    {
        for (DirectoryInfo? folder = new(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            string candidate = Path.Combine(folder.FullName, "tests", "DuckNote.Notes.Tests", "Fixtures", Name);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException(Name);
    }

    /// <summary>Un esempio per blocco, una riga di pezzi per riga di codice: si legge e si confronta a occhio.</summary>
    private static string Format(JsonArray cases)
    {
        JsonSerializerOptions compact = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        StringBuilder text = new("[\n");

        for (int i = 0; i < cases.Count; i++)
        {
            JsonNode item = cases[i]!;
            text.Append("  {\n");
            text.Append("    \"language\": ").Append(item["language"]!.ToJsonString(compact)).Append(",\n");
            text.Append("    \"guess\": ").Append(item["guess"]!.ToJsonString(compact)).Append(",\n");
            List(text, "lines", item["lines"]!.AsArray(), compact, ",");
            List(text, "spans", item["spans"]!.AsArray(), compact, "");
            text.Append("  }").Append(i < cases.Count - 1 ? "," : "").Append('\n');
        }

        return text.Append("]\n").ToString();
    }

    private static void List(StringBuilder text, string name, JsonArray items, JsonSerializerOptions compact, string after)
    {
        text.Append("    \"").Append(name).Append("\": [\n");

        for (int i = 0; i < items.Count; i++)
        {
            text.Append("      ").Append(items[i]!.ToJsonString(compact)).Append(i < items.Count - 1 ? "," : "").Append('\n');
        }

        text.Append("    ]").Append(after).Append('\n');
    }
}
