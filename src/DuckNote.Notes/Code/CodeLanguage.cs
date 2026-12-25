namespace DuckNote.Notes.Code;

/// <summary>
/// Le lingue di un blocco di codice. Si sceglie dalla barra del blocco; un blocco senza lingua
/// scelta (le note di prima, o "Automatica") la indovina dal testo.
/// </summary>
public enum CodeLanguage
{
    Plain,
    Shell,
    PowerShell,
    Batch,
    Python,
    CSharp,
    JavaScript,
    TypeScript,
    Json,
    Yaml,
    Xml,
    Sql,
    Css,
    Ini,
    Dockerfile,
    Rust,
    Go
}

/// <summary>Le regole particolari di una lingua, oltre a parole chiave, commenti e testi.</summary>
public enum CodeFlavour
{
    Bare,
    Generic,
    Shell,
    PowerShell,
    Batch,
    Python,
    CSharp,
    Rust,
    Sql,
    Docker,
    Json,
    Yaml,
    Ini,
    Xml,
    Css
}

/// <summary>
/// Come si legge una lingua. <paramref name="LineComments"/> aprono un commento ovunque,
/// <paramref name="WordComments"/> solo dove comincia una parola (il # di uno script, non
/// quello di ${#x}), <paramref name="StartComments"/> solo in testa alla riga.
/// <paramref name="Quotes"/> sono i testi che finiscono con la riga, <paramref name="Escape"/> il
/// carattere che salta la virgoletta dopo ('\0': nessuno); <paramref name="LongQuotes"/> quelli
/// che possono passarla (tre virgolette, i backtick, le here-string), con o senza la barra che
/// salta il carattere dopo.
/// </summary>
public sealed record CodeSyntax(
    CodeFlavour Flavour,
    IReadOnlySet<string> Keywords,
    bool Caseless,
    string[] LineComments,
    string[] WordComments,
    string[] StartComments,
    (string Open, string Shut)[] BlockComments,
    string Quotes,
    char Escape,
    (string Open, string Shut, bool Escaped)[] LongQuotes);

/// <summary>
/// Che lingua parla un blocco, come si chiama nella barra e nel file, e le sue regole. Le stesse
/// tabelle stanno nell'editor del Mac (lexer.js): le due versioni colorano allo stesso modo, e
/// le prove lo controllano su un elenco comune di esempi.
/// </summary>
public static class CodeLanguages
{
    private const int Enough = 2;

    /// <summary>Le lingue nell'ordine del menu della barra.</summary>
    public static IReadOnlyList<CodeLanguage> All { get; } = Enum.GetValues<CodeLanguage>();

    public static string Id(CodeLanguage language) => language switch
    {
        CodeLanguage.Shell => "bash",
        CodeLanguage.PowerShell => "powershell",
        CodeLanguage.Batch => "batch",
        CodeLanguage.Python => "python",
        CodeLanguage.CSharp => "csharp",
        CodeLanguage.JavaScript => "javascript",
        CodeLanguage.TypeScript => "typescript",
        CodeLanguage.Json => "json",
        CodeLanguage.Yaml => "yaml",
        CodeLanguage.Xml => "xml",
        CodeLanguage.Sql => "sql",
        CodeLanguage.Css => "css",
        CodeLanguage.Ini => "ini",
        CodeLanguage.Dockerfile => "dockerfile",
        CodeLanguage.Rust => "rust",
        CodeLanguage.Go => "go",
        _ => "text"
    };

    /// <summary>Il nome che si legge nella barra del blocco.</summary>
    public static string Label(CodeLanguage language) => language switch
    {
        CodeLanguage.Shell => "Bash",
        CodeLanguage.PowerShell => "PowerShell",
        CodeLanguage.Batch => "Batch (CMD)",
        CodeLanguage.Python => "Python",
        CodeLanguage.CSharp => "C#",
        CodeLanguage.JavaScript => "JavaScript",
        CodeLanguage.TypeScript => "TypeScript",
        CodeLanguage.Json => "JSON",
        CodeLanguage.Yaml => "YAML",
        CodeLanguage.Xml => "XML / HTML",
        CodeLanguage.Sql => "SQL",
        CodeLanguage.Css => "CSS",
        CodeLanguage.Ini => "INI / config",
        CodeLanguage.Dockerfile => "Dockerfile",
        CodeLanguage.Rust => "Rust",
        CodeLanguage.Go => "Go",
        _ => L.T("Testo")
    };

    /// <summary>Il nome della lingua "lasciata indovinare".</summary>
    public static string AutoLabel => L.T("Automatica");

    private static readonly Dictionary<string, CodeLanguage> Aliases = BuildAliases();

    private static Dictionary<string, CodeLanguage> BuildAliases()
    {
        Dictionary<string, CodeLanguage> aliases = new(StringComparer.OrdinalIgnoreCase);

        void Name(CodeLanguage language, params string[] names)
        {
            foreach (string name in names)
            {
                aliases[name] = language;
            }
        }

        Name(CodeLanguage.Plain, "text", "plain", "txt", "testo");
        Name(CodeLanguage.Shell, "bash", "sh", "shell", "zsh", "shellscript");
        Name(CodeLanguage.PowerShell, "powershell", "ps1", "ps", "pwsh", "psm1");
        Name(CodeLanguage.Batch, "batch", "bat", "cmd", "dos");
        Name(CodeLanguage.Python, "python", "py", "python3");
        Name(CodeLanguage.CSharp, "csharp", "cs", "c#", "dotnet");
        Name(CodeLanguage.JavaScript, "javascript", "js", "node", "mjs", "jsx");
        Name(CodeLanguage.TypeScript, "typescript", "ts", "tsx");
        Name(CodeLanguage.Json, "json", "jsonc");
        Name(CodeLanguage.Yaml, "yaml", "yml");
        Name(CodeLanguage.Xml, "xml", "html", "htm", "xaml", "svg", "xhtml", "plist", "csproj");
        Name(CodeLanguage.Sql, "sql", "tsql", "mysql", "postgres", "postgresql", "sqlite", "plsql");
        Name(CodeLanguage.Css, "css", "scss", "less");
        Name(CodeLanguage.Ini, "ini", "conf", "cfg", "toml", "config", "properties", "env");
        Name(CodeLanguage.Dockerfile, "dockerfile", "docker", "containerfile");
        Name(CodeLanguage.Rust, "rust", "rs");
        Name(CodeLanguage.Go, "go", "golang");

        return aliases;
    }

    /// <summary>La lingua da un nome (quello del file o uno dei soliti: ps1, sh, yml...); null se nessuna.</summary>
    public static CodeLanguage? FromId(string? id) =>
        id is { Length: > 0 } && Aliases.TryGetValue(id.Trim(), out CodeLanguage language) ? language : null;

    // ------------------------------------------------------------------ indovinare

    /// <summary>
    /// I segni che ogni lingua lascia in giro, contati senza badare alle maiuscole (quelli del
    /// Dockerfile invece si', le sue istruzioni sono maiuscole). Vince chi ne mostra di piu', a
    /// parita' chi viene prima; almeno due, o nessuna lingua: colorare a caso e' peggio che non
    /// colorare.
    /// </summary>
    private static readonly (CodeLanguage Language, bool Cased, string[] Signs)[] Signs =
    [
        (CodeLanguage.CSharp, false, ["using System", "namespace ", "public class", "private ", "void ", "string ", "=> ", "var "]),
        (CodeLanguage.Python, false, ["def ", "import ", "elif ", "self.", "print(", "__init__", "None", "True"]),
        (CodeLanguage.JavaScript, false, ["function ", "const ", "let ", "=>", "console.", "require(", "export ", "null"]),
        (CodeLanguage.TypeScript, false, ["function ", "const ", "let ", "=>", "console.", "export ", "interface ", ": string", ": number", ": boolean", "readonly ", "implements "]),
        (CodeLanguage.Rust, false, ["fn ", "let mut", "impl ", "pub ", "->", "::", "&str", "match "]),
        (CodeLanguage.Go, false, ["package ", "func ", ":= ", "import (", "fmt.", "go func", "chan ", "defer "]),
        (CodeLanguage.PowerShell, false, ["$", "Get-", "Set-", "param(", "-eq ", "Write-", "foreach (", ".ps1"]),
        (CodeLanguage.Sql, false, ["select ", "from ", "where ", "join ", "insert into", "update ", "group by", "order by"]),
        (CodeLanguage.Shell, false, ["#!/bin/", "echo ", "fi\n", "done\n", "grep ", "chmod ", "sudo ", "mkdir "]),
        (CodeLanguage.Batch, false, ["@echo off", "\nrem ", "goto ", "%~dp0", "set /a", "setlocal", "errorlevel", "%%"]),
        (CodeLanguage.Dockerfile, true, ["FROM ", "RUN ", "WORKDIR ", "COPY ", "ENTRYPOINT", "EXPOSE ", "CMD [", "ENV "]),
        (CodeLanguage.Yaml, false, ["apiVersion:", "kind: ", "metadata:", "spec:", "services:", "image: ", "- name:", "hosts:"]),
        (CodeLanguage.Css, false, ["px;", "color:", "margin:", "padding:", "font-size:", "display:", "@media", "background:"])
    ];

    public static CodeLanguage Guess(IEnumerable<string> lines)
    {
        string code = string.Join('\n', lines);
        string trimmed = code.Trim(' ', '\t', '\r', '\n');

        if (trimmed.Length == 0)
        {
            return CodeLanguage.Plain;
        }

        // le forme che si riconoscono a colpo d'occhio
        if (((trimmed[0] == '{' && trimmed[^1] == '}') || (trimmed[0] == '[' && trimmed[^1] == ']'))
            && trimmed.Contains("\":", StringComparison.Ordinal))
        {
            return CodeLanguage.Json;
        }

        if (trimmed[0] == '<' && trimmed[^1] == '>'
            && (trimmed.Contains("</", StringComparison.Ordinal) || trimmed.Contains("/>", StringComparison.Ordinal)))
        {
            return CodeLanguage.Xml;
        }

        string lower = AsciiLower(code);
        (CodeLanguage best, int most) = (CodeLanguage.Plain, 0);

        foreach ((CodeLanguage language, bool cased, string[] signs) in Signs)
        {
            int score = signs.Count(sign => cased
                ? code.Contains(sign, StringComparison.Ordinal)
                : lower.Contains(AsciiLower(sign), StringComparison.Ordinal));

            if (score > most)
            {
                (best, most) = (language, score);
            }
        }

        return most >= Enough ? best : CodeLanguage.Plain;
    }

    /// <summary>
    /// Le regole per un blocco lasciato in "Automatica": quelle della lingua indovinata, o se non
    /// se ne indovina nessuna le poche che valgono quasi ovunque (testi, numeri, chiamate, //).
    /// </summary>
    public static CodeSyntax Guessed(IReadOnlyList<string> lines) => AutoSyntax(Guess(lines));

    /// <summary>Le regole di "Automatica" quando la lingua e' gia' stata indovinata (<see cref="Guess"/>).</summary>
    public static CodeSyntax AutoSyntax(CodeLanguage guessed) => guessed != CodeLanguage.Plain ? Syntax(guessed) : Fallback;

    /// <summary>Minuscole solo per le lettere inglesi: lo stesso risultato qui e nell'editor del Mac.</summary>
    public static string AsciiLower(string text) =>
        string.Create(text.Length, text, static (span, source) =>
        {
            for (int i = 0; i < source.Length; i++)
            {
                char c = source[i];
                span[i] = c is >= 'A' and <= 'Z' ? (char)(c + 32) : c;
            }
        });

    // ------------------------------------------------------------------ regole

    private static readonly string[] None = [];
    private static readonly (string, string)[] CBlock = [("/*", "*/")];
    private static readonly (string, string, bool)[] NoLong = [];

    private static readonly CodeSyntax Fallback =
        new(CodeFlavour.Generic, Words(""), false, ["//"], None, None, [], "\"'", '\\', NoLong);

    private static readonly Dictionary<CodeLanguage, CodeSyntax> Syntaxes = new()
    {
        [CodeLanguage.Plain] = new(CodeFlavour.Bare, Words(""), false, None, None, None, [], "", '\0', NoLong),
        [CodeLanguage.Shell] = new(CodeFlavour.Shell, Words(
            "alias break case continue declare do done elif else esac eval exec exit export false fi for function " +
            "if in local readonly read return select set shift source then trap true unset until while"),
            false, None, ["#"], None, [], "\"'`", '\\', NoLong),
        [CodeLanguage.PowerShell] = new(CodeFlavour.PowerShell, Words(
            "begin break catch class continue data default do dynamicparam else elseif end enum exit filter finally " +
            "for foreach from function hidden if in param process return static switch throw trap try until using " +
            "while workflow"),
            true, None, ["#"], None, [("<#", "#>")], "\"'", '`', [("@\"", "\"@", false), ("@'", "'@", false)]),
        [CodeLanguage.Batch] = new(CodeFlavour.Batch, Words(
            "call cd chdir cls defined do echo else endlocal enabledelayedexpansion enableextensions equ errorlevel " +
            "exist exit for geq goto gtr if in leq lss neq not nul off on pause popd pushd set setlocal shift start title"),
            true, None, None, ["::"], [], "\"", '\0', NoLong),
        [CodeLanguage.Python] = new(CodeFlavour.Python, Words(
            "and as assert async await break class continue def del elif else except False finally for from " +
            "global if import in is lambda None nonlocal not or pass raise return self True try while with yield"),
            false, ["#"], None, None, [], "\"'", '\\', [("\"\"\"", "\"\"\"", true), ("'''", "'''", true)]),
        [CodeLanguage.CSharp] = new(CodeFlavour.CSharp, Words(
            "abstract async await base bool break byte case catch char class const continue decimal default " +
            "delegate do double dynamic else enum event explicit extern false finally fixed float for foreach get " +
            "global goto if implicit in init int interface internal is lock long nameof namespace new null object " +
            "operator out override params partial private protected public readonly record ref required return " +
            "sealed set short sizeof static string struct switch this throw true try typeof uint ulong unchecked " +
            "unsafe ushort using var virtual void volatile when where while yield"),
            false, ["//"], None, None, CBlock, "\"'", '\\', [("\"\"\"", "\"\"\"", false)]),
        [CodeLanguage.JavaScript] = new(CodeFlavour.Generic, Words(Js),
            false, ["//"], None, None, CBlock, "\"'", '\\', [("`", "`", true)]),
        [CodeLanguage.TypeScript] = new(CodeFlavour.Generic, Words(Js + " " +
            "abstract any asserts bigint boolean declare enum implements infer interface is keyof module namespace " +
            "never number object override private protected public readonly satisfies string symbol type unique unknown"),
            false, ["//"], None, None, CBlock, "\"'", '\\', [("`", "`", true)]),
        [CodeLanguage.Json] = new(CodeFlavour.Json, Words("true false null"),
            false, ["//"], None, None, CBlock, "\"", '\\', NoLong),
        [CodeLanguage.Yaml] = new(CodeFlavour.Yaml, Words("true false yes no on off null"),
            true, None, ["#"], None, [], "\"'", '\\', NoLong),
        [CodeLanguage.Xml] = new(CodeFlavour.Xml, Words(""),
            false, None, None, None, [("<!--", "-->")], "", '\0', [("<![CDATA[", "]]>", false)]),
        [CodeLanguage.Sql] = new(CodeFlavour.Sql, Words(
            "add all alter and as asc auto_increment begin between bigint boolean bool by cascade case cast char check " +
            "commit constraint create cross database date datetime decimal declare default delete desc distinct drop " +
            "else end except exec execute exists false fetch float foreign from full function grant group having " +
            "identity if in index inner insert int integer intersect into is join key left like limit natural next " +
            "not null numeric nvarchar offset on only or order outer over partition primary procedure real references " +
            "replace return returning returns revoke right rollback rows schema select serial set smallint table text " +
            "then timestamp top transaction trigger true truncate union unique update use using values varchar view " +
            "when where with"),
            true, ["--"], None, None, CBlock, "'\"`", '\0', NoLong),
        [CodeLanguage.Css] = new(CodeFlavour.Css, Words(""),
            true, None, None, None, CBlock, "\"'", '\\', NoLong),
        [CodeLanguage.Ini] = new(CodeFlavour.Ini, Words("true false yes no on off null none"),
            true, None, [";", "#"], None, [], "\"'", '\0', NoLong),
        [CodeLanguage.Dockerfile] = new(CodeFlavour.Docker, Words(
            "add arg as cmd copy entrypoint env expose from healthcheck label maintainer onbuild run shell " +
            "stopsignal user volume workdir"),
            true, None, None, ["#"], [], "\"'", '\\', NoLong),
        [CodeLanguage.Rust] = new(CodeFlavour.Rust, Words(
            "as async await break const continue crate dyn else enum extern false fn for if impl in let loop " +
            "match mod move mut pub ref return self Self static struct super trait true type unsafe use where while"),
            false, ["//"], None, None, CBlock, "\"'", '\\', NoLong),
        [CodeLanguage.Go] = new(CodeFlavour.Generic, Words(
            "break case chan const continue default defer else fallthrough false for func go goto if import " +
            "interface iota map nil package range return select struct switch true type var"),
            false, ["//"], None, None, CBlock, "\"'", '\\', [("`", "`", false)])
    };

    private const string Js =
        "async await break case catch class const continue debugger default delete do else export extends " +
        "false finally for from function if import in instanceof let new null of return static super switch " +
        "this throw true try typeof undefined var void while with yield";

    /// <summary>
    /// Gli operatori di PowerShell scritti come parametri (-eq, -like...): parole chiave, non
    /// parametri. In minuscolo: si cercano con <see cref="AsciiLower"/>.
    /// </summary>
    public static IReadOnlySet<string> PowerShellOperators { get; } = new HashSet<string>(
        ("and as band bnot bor bxor ceq cge cgt cle clike clt cmatch cne cnotlike cnotmatch contains creplace " +
         "csplit eq f ge gt ieq ige igt ile ilike ilt imatch in ine inotlike inotmatch ireplace is isnot isplit " +
         "join le like lt match ne not notcontains notin notlike notmatch or replace shl shr split xor")
        .Split(' ', StringSplitOptions.RemoveEmptyEntries),
        StringComparer.Ordinal);

    public static CodeSyntax Syntax(CodeLanguage language) => Syntaxes[language];

    /// <summary>
    /// Le parole chiave di una lingua. Per quelle che non badano alle maiuscole sono in minuscolo
    /// e la parola si cerca con <see cref="AsciiLower"/>.
    /// </summary>
    public static IReadOnlySet<string> Keywords(CodeLanguage language) => Syntaxes[language].Keywords;

    private static HashSet<string> Words(string words) =>
        new(words.Split(' ', StringSplitOptions.RemoveEmptyEntries), StringComparer.Ordinal);
}
