namespace DuckNote.Notes.Code;

/// <summary>Di che cosa e' fatto un pezzo di codice.</summary>
public enum CodeInk
{
    Plain,
    Keyword,
    Quote,
    Number,
    Comment,
    Call,
    Variable,
    Tag,
    Attribute
}

/// <summary>Un pezzo di riga e il suo colore.</summary>
public readonly record struct CodeSpan(string Text, CodeInk Ink);

/// <summary>
/// Quel che una riga lascia aperto per la successiva: un commento o un testo che passano la
/// riga, con la chiusura che aspettano (<see cref="Shut"/>); le graffe aperte di un foglio di
/// stile (<see cref="Nest"/>, una lettera per graffa: 'g' un gruppo di regole come @media, 'd'
/// le dichiarazioni di una regola) e se si sta scrivendo la testa di un gruppo
/// (<see cref="Grouping"/>); se si e' dentro un tag XML scritto su piu' righe.
/// </summary>
public readonly record struct CodeCarry(string? Shut, CodeInk Ink, bool Escaped, string? Nest, bool Grouping, bool InTag)
{
    public static CodeCarry None => default;

    public bool Open => !string.IsNullOrEmpty(Shut);

    /// <summary>Fuori dalle graffe, o in un gruppo: qui si scrivono selettori, non proprieta'.</summary>
    public bool Selectors => string.IsNullOrEmpty(Nest) || Nest[^1] == 'g';
}

/// <summary>
/// Taglia un blocco di codice in pezzi colorati, una riga alla volta, portandosi dietro
/// cio' che e' rimasto aperto: un commento /* ... o un testo fra tre virgolette passano le
/// righe. Una virgoletta semplice no: mentre si scrive una riga ne ha sempre una aperta, e
/// non deve tingere tutto il blocco.
/// <para>
/// L'editor del Mac (lexer.js) fa gli stessi passi nello stesso ordine: ogni modifica qui va
/// fatta anche li', e le prove confrontano i due su tests/fixtures/code-ink.json.
/// </para>
/// </summary>
public static class CodeLexer
{
    private static readonly (int, CodeInk) Nothing = (0, CodeInk.Plain);

    /// <summary>Le regole @ di CSS che dentro le graffe hanno altre regole.</summary>
    private static readonly HashSet<string> CssGroups =
        ["media", "supports", "layer", "container", "document", "scope", "starting-style", "keyframes", "-webkit-keyframes"];

    private static readonly HashSet<string> CssJoins = ["and", "not", "only", "or"];

    /// <summary>
    /// Le righe del blocco, ciascuna nei suoi pezzi, pezzi vicini dello stesso colore uniti.
    /// <paramref name="language"/> e' la lingua scelta nella barra del blocco; null per
    /// "Automatica", che la indovina dal testo.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<CodeSpan>> Paint(IReadOnlyList<string> lines, CodeLanguage? language = null) =>
        Paint(lines, language is { } chosen ? CodeLanguages.Syntax(chosen) : CodeLanguages.Guessed(lines));

    /// <summary>Le righe colorate con regole gia' scelte (per chi la lingua l'ha gia' indovinata).</summary>
    public static IReadOnlyList<IReadOnlyList<CodeSpan>> Paint(IReadOnlyList<string> lines, CodeSyntax syntax)
    {
        CodeCarry carry = CodeCarry.None;
        List<IReadOnlyList<CodeSpan>> rows = new(lines.Count);

        foreach (string line in lines)
        {
            rows.Add(Line(line, syntax, ref carry));
        }

        return rows;
    }

    public static IReadOnlyList<CodeSpan> Line(string line, CodeLanguage language, ref CodeCarry carry) =>
        Line(line, CodeLanguages.Syntax(language), ref carry);

    public static IReadOnlyList<CodeSpan> Line(string line, CodeSyntax syntax, ref CodeCarry carry)
    {
        List<CodeSpan> spans = [];

        if (syntax.Flavour == CodeFlavour.Bare)
        {
            if (line.Length > 0)
            {
                spans.Add(new CodeSpan(line, CodeInk.Plain));
            }

            return spans;
        }

        int first = 0;
        while (first < line.Length && Blank(line[first]))
        {
            first++;
        }

        for (int at = 0; at < line.Length;)
        {
            (int length, CodeInk ink) = Next(line, at, first, syntax, ref carry);
            length = Math.Clamp(length, 1, line.Length - at);
            Add(spans, line.Substring(at, length), ink);
            at += length;
        }

        return spans;
    }

    private static (int Length, CodeInk Ink) Next(string line, int at, int first, CodeSyntax s, ref CodeCarry carry)
    {
        int rest = line.Length - at;

        // quel che una riga di prima (o un pezzo prima su questa) ha lasciato aperto
        if (carry.Open)
        {
            CodeInk open = carry.Ink;
            int end = Find(line, at, carry.Shut!, carry.Escaped ? '\\' : '\0');

            if (end >= 0)
            {
                carry = carry with { Shut = null, Ink = CodeInk.Plain, Escaped = false };
            }

            return ((end < 0 ? line.Length : end) - at, open);
        }

        char here = line[at];
        char prev = At(line, at - 1);
        bool wordStart = at == 0 || Blank(prev);

        if (at == first && Any(line, at, s.StartComments))
        {
            return (rest, CodeInk.Comment);
        }

        foreach ((string open, string shut) in s.BlockComments)
        {
            if (Starts(line, at, open))
            {
                return (Opened(line, at, open.Length, shut, false, CodeInk.Comment, ref carry), CodeInk.Comment);
            }
        }

        if (Any(line, at, s.LineComments) || ((wordStart || prev == ';') && Any(line, at, s.WordComments)))
        {
            return (rest, CodeInk.Comment);
        }

        foreach ((string open, string shut, bool escaped) in s.LongQuotes)
        {
            if (Starts(line, at, open))
            {
                return (Opened(line, at, open.Length, shut, escaped, CodeInk.Quote, ref carry), CodeInk.Quote);
            }
        }

        if (s.Flavour == CodeFlavour.Xml)
        {
            return Xml(line, at, ref carry);
        }

        (int Length, CodeInk Ink) special = Special(line, at, first, s, ref carry);
        if (special.Length > 0)
        {
            return special;
        }

        if (s.Quotes.Contains(here)
            && (s.Flavour is not (CodeFlavour.Yaml or CodeFlavour.Ini) || wordStart || "[{,:=(".Contains(prev)))
        {
            int end = Find(line, at + 1, here.ToString(), s.Escape);
            int length = (end < 0 ? line.Length : end) - at;

            // in JSON e YAML un testo seguito da due punti e' una chiave
            return (length, s.Flavour is CodeFlavour.Json or CodeFlavour.Yaml && end >= 0 && FollowedBy(line, end, ':')
                ? CodeInk.Attribute
                : CodeInk.Quote);
        }

        if (char.IsAsciiDigit(here) && !(char.IsLetterOrDigit(prev) || prev is '_' or '$' or '@'))
        {
            int length = Run(line, at, c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_');

            if (s.Flavour == CodeFlavour.Css && At(line, at + length) == '%')
            {
                length++;
            }

            return (length, CodeInk.Number);
        }

        if (WordStart(line, at, s.Flavour))
        {
            return Word(line, at, first, s, carry);
        }

        return (1, CodeInk.Plain);
    }

    // ------------------------------------------------------------------ parole

    private static (int, CodeInk) Word(string line, int at, int first, CodeSyntax s, CodeCarry carry)
    {
        CodeFlavour flavour = s.Flavour;
        int length = Run(line, at, c => WordChar(c, flavour));
        string word = line.Substring(at, length);

        if (flavour == CodeFlavour.Css)
        {
            // url(...), var(...), rgba(...), anche nella testa di @import; "and (" invece no
            if (At(line, at + length) == '(')
            {
                return (length, CodeInk.Call);
            }

            // nella testa di @media: and/not/only, e le condizioni (max-width: 600px)
            if (carry.Grouping)
            {
                return (length, CssJoins.Contains(CodeLanguages.AsciiLower(word)) ? CodeInk.Keyword
                    : At(line, at + length) == ':' ? CodeInk.Attribute : CodeInk.Plain);
            }

            // fuori dalle graffe i nomi sono selettori; dentro, un nome seguito da : e' una proprieta'
            if (carry.Selectors)
            {
                return (length, CodeInk.Tag);
            }

            if (PropertySpot(line, at) && FollowedBy(line, at + length, ':'))
            {
                return (length, CodeInk.Attribute);
            }

            if (word.StartsWith("--", StringComparison.Ordinal))
            {
                return (length, CodeInk.Variable);
            }
        }

        bool keyword = s.Keywords.Contains(s.Caseless ? CodeLanguages.AsciiLower(word) : word)
            && (flavour != CodeFlavour.Docker || at == first || CodeLanguages.AsciiLower(word) == "as");

        if (keyword)
        {
            return (length, CodeInk.Keyword);
        }

        // Get-ChildItem: i comandi di PowerShell hanno il trattino in mezzo
        if (flavour == CodeFlavour.PowerShell)
        {
            int dash = word.IndexOf('-');
            if (dash > 0 && char.IsLetter(At(word, dash + 1)))
            {
                return (length, CodeInk.Call);
            }
        }

        // println!: le macro di Rust
        if (flavour == CodeFlavour.Rust && At(line, at + length) == '!' && At(line, at + length + 1) != '=')
        {
            return (length + 1, CodeInk.Call);
        }

        // un nome attaccato a una parentesi aperta e' una funzione, chiamata o dichiarata
        return (length, FollowedBy(line, at + length, '(') ? CodeInk.Call : CodeInk.Plain);
    }

    private static bool WordStart(string line, int at, CodeFlavour flavour)
    {
        char c = line[at];

        if (char.IsLetter(c) || c == '_')
        {
            return true;
        }

        if (c == '$')
        {
            return flavour == CodeFlavour.Generic;
        }

        if (c == '-' && flavour == CodeFlavour.Css)
        {
            char next = At(line, at + 1);
            return char.IsLetter(next) || next is '-' or '_';
        }

        return false;
    }

    private static bool WordChar(char c, CodeFlavour flavour) =>
        char.IsLetterOrDigit(c) || c == '_'
        || (c == '$' && flavour == CodeFlavour.Generic)
        || (c == '-' && flavour is CodeFlavour.PowerShell or CodeFlavour.Css);

    // ------------------------------------------------------------------ regole delle lingue

    private static (int, CodeInk) Special(string line, int at, int first, CodeSyntax s, ref CodeCarry carry)
    {
        char here = line[at];
        char next = At(line, at + 1);
        char prev = At(line, at - 1);
        bool wordStart = at == 0 || Blank(prev);

        switch (s.Flavour)
        {
            case CodeFlavour.Shell:
            case CodeFlavour.Docker:
                return here == '$' ? Dollar(line, at) : Nothing;

            case CodeFlavour.Ini:
                if (at == first && here == '[')
                {
                    // [sezione] e [[tabella]]
                    int shut = line.IndexOf(']', at + 1);
                    if (shut > 0)
                    {
                        while (At(line, shut + 1) == ']')
                        {
                            shut++;
                        }

                        return (shut + 1 - at, CodeInk.Tag);
                    }
                }
                else if (at == first && !s.Quotes.Contains(here))
                {
                    // chiave = valore, chiave: valore
                    int sign = line.IndexOfAny(['=', ':'], at);
                    int end = sign;
                    while (end > at && Blank(line[end - 1]))
                    {
                        end--;
                    }

                    if (sign > at && end > at)
                    {
                        return (end - at, CodeInk.Attribute);
                    }
                }

                return here == '$' ? Dollar(line, at) : Nothing;

            case CodeFlavour.PowerShell:
                return PowerShell(line, at, wordStart);

            case CodeFlavour.Batch:
                return Batch(line, at, first, wordStart);

            case CodeFlavour.Sql:
                if (here == '@')
                {
                    int start = next == '@' ? at + 2 : at + 1;
                    if (char.IsAsciiLetter(At(line, start)) || At(line, start) == '_')
                    {
                        return (start - at + Run(line, start, IsAsciiName), CodeInk.Variable);
                    }
                }

                if (here == '$' && char.IsAsciiDigit(next))
                {
                    return (1 + Run(line, at + 1, char.IsAsciiDigit), CodeInk.Variable);
                }

                return Nothing;

            case CodeFlavour.Python:
            case CodeFlavour.Generic:
                // @decoratore in testa alla riga
                return here == '@' && at == first && (char.IsLetter(next) || next == '_')
                    ? (1 + Run(line, at + 1, c => IsName(c) || c == '.'), CodeInk.Tag)
                    : Nothing;

            case CodeFlavour.CSharp:
                if (here == '#' && at == first && char.IsAsciiLetter(next))
                {
                    return (1 + Run(line, at + 1, char.IsAsciiLetter), CodeInk.Keyword);
                }

                if (here == '@' && next == '"')
                {
                    return (Verbatim(line, at + 1) - at, CodeInk.Quote);
                }

                if (((here == '@' && next == '$') || (here == '$' && next == '@')) && At(line, at + 2) == '"')
                {
                    return (Verbatim(line, at + 2) - at, CodeInk.Quote);
                }

                return Nothing;

            case CodeFlavour.Rust:
                if (here == '#' && (next == '[' || (next == '!' && At(line, at + 2) == '[')))
                {
                    // #[derive(...)] e #![...]
                    int depth = 0;
                    for (int i = at; i < line.Length; i++)
                    {
                        if (line[i] == '[')
                        {
                            depth++;
                        }
                        else if (line[i] == ']' && --depth == 0)
                        {
                            return (i + 1 - at, CodeInk.Tag);
                        }
                    }

                    return (line.Length - at, CodeInk.Tag);
                }

                // 'a e 'static sono durate, 'a' e '\n' caratteri
                return here == '\'' && next != '\\' && At(line, at + 2) != '\'' && (char.IsLetter(next) || next == '_')
                    ? (1 + Run(line, at + 1, IsName), CodeInk.Keyword)
                    : Nothing;

            case CodeFlavour.Yaml:
                return Yaml(line, at, here, next, wordStart);

            case CodeFlavour.Css:
                return Css(line, at, here, next, ref carry);

            default:
                return Nothing;
        }
    }

    /// <summary>$nome, ${nome}, $1, $@, $? delle shell (e di Dockerfile e .env).</summary>
    private static (int, CodeInk) Dollar(string line, int at)
    {
        char next = At(line, at + 1);

        if (next == '{')
        {
            int shut = line.IndexOf('}', at + 2);
            return shut < 0 ? Nothing : (shut + 1 - at, CodeInk.Variable);
        }

        if (char.IsAsciiLetter(next) || next == '_')
        {
            return (1 + Run(line, at + 1, IsAsciiName), CodeInk.Variable);
        }

        return char.IsAsciiDigit(next) || "@#?$!*-".Contains(next) ? (2, CodeInk.Variable) : Nothing;
    }

    private static (int, CodeInk) PowerShell(string line, int at, bool wordStart)
    {
        char here = line[at];
        char next = At(line, at + 1);

        if (here == '$')
        {
            if (next == '{')
            {
                int shut = line.IndexOf('}', at + 2);
                return shut < 0 ? Nothing : (shut + 1 - at, CodeInk.Variable);
            }

            if (char.IsAsciiLetterOrDigit(next) || next == '_')
            {
                // $nome, $env:PATH, $script:conto
                int end = at + 1 + Run(line, at + 1, IsAsciiName);
                if (At(line, end) == ':' && char.IsAsciiLetter(At(line, end + 1)))
                {
                    end = end + 1 + Run(line, end + 1, IsAsciiName);
                }

                return (end - at, CodeInk.Variable);
            }

            return "?^$".Contains(next) ? (2, CodeInk.Variable) : Nothing;
        }

        // -Path e' un parametro, -eq un operatore
        if (here == '-' && char.IsAsciiLetter(next) && (wordStart || At(line, at - 1) == '('))
        {
            int length = 1 + Run(line, at + 1, IsAsciiName);
            string name = CodeLanguages.AsciiLower(line.Substring(at + 1, length - 1));

            return (length, CodeLanguages.PowerShellOperators.Contains(name) ? CodeInk.Keyword : CodeInk.Attribute);
        }

        // [string], [System.IO.File], [string[]]
        if (here == '[' && char.IsAsciiLetter(next))
        {
            int depth = 0;
            for (int i = at; i < line.Length; i++)
            {
                char c = line[i];
                if (c == '[')
                {
                    depth++;
                }
                else if (c == ']')
                {
                    if (--depth == 0)
                    {
                        return (i + 1 - at, CodeInk.Tag);
                    }
                }
                else if (!(char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or ','))
                {
                    break;
                }
            }
        }

        return Nothing;
    }

    private static (int, CodeInk) Batch(string line, int at, int first, bool wordStart)
    {
        char here = line[at];
        char next = At(line, at + 1);

        // REM in testa alla riga (anche dopo una @)
        if ((at == first || (at == first + 1 && line[first] == '@'))
            && CodeLanguages.AsciiLower(line.Substring(at, Math.Min(3, line.Length - at))) == "rem"
            && (at + 3 >= line.Length || Blank(line[at + 3])))
        {
            return (line.Length - at, CodeInk.Comment);
        }

        // :etichetta, goto :eof
        if (here == ':' && (char.IsAsciiLetter(next) || next == '_') && wordStart)
        {
            return (1 + Run(line, at + 1, c => IsAsciiName(c) || c is '-' or '.'), CodeInk.Tag);
        }

        if (here == '%')
        {
            if (next == '%')
            {
                // %%i e %%~nxi dei cicli for
                char third = At(line, at + 2);
                if (third == '~')
                {
                    int run = Run(line, at + 3, char.IsAsciiLetter);
                    return run > 0 ? (3 + run, CodeInk.Variable) : Nothing;
                }

                return char.IsAsciiLetter(third) ? (3, CodeInk.Variable) : Nothing;
            }

            // %1, %*, %~dp0
            if (char.IsAsciiDigit(next) || next == '*')
            {
                return (2, CodeInk.Variable);
            }

            if (next == '~')
            {
                int run = Run(line, at + 2, char.IsAsciiLetter);
                return char.IsAsciiDigit(At(line, at + 2 + run)) ? (3 + run, CodeInk.Variable) : Nothing;
            }

            // %NOME% e %NOME:~0,2%
            if (char.IsAsciiLetter(next) || next == '_')
            {
                int shut = line.IndexOf('%', at + 1);
                return shut > 0 ? (shut + 1 - at, CodeInk.Variable) : Nothing;
            }

            return Nothing;
        }

        // !NOME! con l'espansione ritardata
        if (here == '!' && (char.IsAsciiLetter(next) || next == '_'))
        {
            int shut = line.IndexOf('!', at + 1);
            return shut > 0 ? (shut + 1 - at, CodeInk.Variable) : Nothing;
        }

        return Nothing;
    }

    private static (int, CodeInk) Yaml(string line, int at, char here, char next, bool wordStart)
    {
        // chiave: in testa alla riga, anche dopo i trattini di un elenco
        if (KeySpot(line, at) && !Blank(here) && !"\"'#&*!|>[]{},%@`-".Contains(here))
        {
            for (int i = at; i < line.Length; i++)
            {
                if (line[i] == ':' && (i + 1 == line.Length || Blank(line[i + 1])))
                {
                    return i > at ? (i - at, CodeInk.Attribute) : Nothing;
                }

                if (line[i] == '#' && Blank(line[i - 1]))
                {
                    break;
                }
            }
        }

        // &ancora e *alias
        if ((here == '&' || here == '*') && wordStart && (char.IsLetterOrDigit(next) || next == '_'))
        {
            return (1 + Run(line, at + 1, c => !Blank(c) && c is not (',' or ']' or '}')), CodeInk.Variable);
        }

        // !!str, !Ref
        if (here == '!' && wordStart && (next == '!' || char.IsLetter(next)))
        {
            return (1 + Run(line, at + 1, c => !Blank(c)), CodeInk.Tag);
        }

        return Nothing;
    }

    private static (int, CodeInk) Css(string line, int at, char here, char next, ref CodeCarry carry)
    {
        string nest = carry.Nest ?? "";

        if (here == '{')
        {
            carry = carry with { Nest = nest + (carry.Grouping ? 'g' : 'd'), Grouping = false };
            return (1, CodeInk.Plain);
        }

        if (here == '}')
        {
            carry = carry with { Nest = nest.Length > 0 ? nest[..^1] : "", Grouping = false };
            return (1, CodeInk.Plain);
        }

        if (here == ';')
        {
            carry = carry with { Grouping = false };
            return (1, CodeInk.Plain);
        }

        // @media (e le regole dentro le sue graffe sono regole, non proprieta'), @import
        if (here == '@' && (char.IsAsciiLetter(next) || next == '-'))
        {
            int length = 1 + Run(line, at + 1, IsCssName);
            if (CssGroups.Contains(CodeLanguages.AsciiLower(line.Substring(at + 1, length - 1))))
            {
                carry = carry with { Grouping = true };
            }

            return (length, CodeInk.Keyword);
        }

        // !important
        if (here == '!' && char.IsAsciiLetter(next))
        {
            return (1 + Run(line, at + 1, IsCssName), CodeInk.Keyword);
        }

        if (carry.Selectors)
        {
            // .classe e #id
            if ((here == '.' || here == '#') && (char.IsLetter(next) || next is '_' or '-'))
            {
                return (1 + Run(line, at + 1, IsCssName), CodeInk.Attribute);
            }

            // :hover e ::before
            if (here == ':' && (char.IsLetter(next) || next == ':'))
            {
                int start = next == ':' ? at + 2 : at + 1;
                return (start - at + Run(line, start, IsCssName), CodeInk.Keyword);
            }
        }
        else if (here == '#' && char.IsAsciiHexDigit(next))
        {
            // #ffa221
            return (1 + Run(line, at + 1, char.IsAsciiLetterOrDigit), CodeInk.Number);
        }

        return Nothing;
    }

    private static (int, CodeInk) Xml(string line, int at, ref CodeCarry carry)
    {
        char here = line[at];
        char next = At(line, at + 1);

        // <nome, </nome, <?xml, <!DOCTYPE
        if (here == '<' && (char.IsLetter(next) || next is '/' or '?' or '!' or '_'))
        {
            int end = at + 1;
            if (next is '/' or '?' or '!')
            {
                end++;
            }

            end += Run(line, end, IsXmlName);
            carry = carry with { InTag = true };

            return (end - at, CodeInk.Tag);
        }

        if (carry.InTag)
        {
            if (here == '>')
            {
                carry = carry with { InTag = false };
                return (1, CodeInk.Tag);
            }

            if ((here == '/' || here == '?') && next == '>')
            {
                carry = carry with { InTag = false };
                return (2, CodeInk.Tag);
            }

            if (here is '"' or '\'')
            {
                int end = Find(line, at + 1, here.ToString(), '\0');
                return ((end < 0 ? line.Length : end) - at, CodeInk.Quote);
            }

            if (char.IsLetter(here) || here is '_' or ':' or '@')
            {
                return (Run(line, at, IsXmlName), CodeInk.Attribute);
            }

            return (1, CodeInk.Plain);
        }

        // &amp; &#160;
        if (here == '&')
        {
            int end = at + 1 + Run(line, at + 1, c => char.IsAsciiLetterOrDigit(c) || c == '#');
            if (end > at + 1 && At(line, end) == ';')
            {
                return (end + 1 - at, CodeInk.Keyword);
            }
        }

        return (1, CodeInk.Plain);
    }

    // ------------------------------------------------------------------ attrezzi

    /// <summary>Apre un commento o un testo lungo: fin dove si chiude, o fino in fondo lasciandolo aperto.</summary>
    private static int Opened(string line, int at, int skip, string shut, bool escaped, CodeInk ink, ref CodeCarry carry)
    {
        int end = Find(line, at + skip, shut, escaped ? '\\' : '\0');

        if (end < 0)
        {
            carry = carry with { Shut = shut, Ink = ink, Escaped = escaped };
            return line.Length - at;
        }

        return end - at;
    }

    /// <summary>Dove finisce la chiusura <paramref name="shut"/> cercata da <paramref name="from"/>; -1 se non c'e'.</summary>
    private static int Find(string line, int from, string shut, char escape)
    {
        for (int i = from; i < line.Length;)
        {
            if (escape != '\0' && line[i] == escape)
            {
                i += 2;
                continue;
            }

            if (Starts(line, i, shut))
            {
                return i + shut.Length;
            }

            i++;
        }

        return -1;
    }

    /// <summary>La fine di un testo @"..." di C#, dove "" e' una virgoletta.</summary>
    private static int Verbatim(string line, int quote)
    {
        for (int i = quote + 1; i < line.Length; i++)
        {
            if (line[i] != '"')
            {
                continue;
            }

            if (At(line, i + 1) == '"')
            {
                i++;
                continue;
            }

            return i + 1;
        }

        return line.Length;
    }

    /// <summary>Prima del punto solo spazi e trattini di elenco: li' comincia una chiave YAML.</summary>
    private static bool KeySpot(string line, int at)
    {
        for (int i = 0; i < at; i++)
        {
            if (!(Blank(line[i]) || line[i] == '-'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Prima del nome, sulla riga, solo spazi o una graffa o un punto e virgola: li' comincia una proprieta'.</summary>
    private static bool PropertySpot(string line, int at)
    {
        int i = at - 1;
        while (i >= 0 && Blank(line[i]))
        {
            i--;
        }

        return i < 0 || line[i] is '{' or ';';
    }

    private static bool FollowedBy(string line, int at, char wanted)
    {
        while (at < line.Length && Blank(line[at]))
        {
            at++;
        }

        return At(line, at) == wanted;
    }

    private static bool Any(string line, int at, string[] marks)
    {
        foreach (string mark in marks)
        {
            if (Starts(line, at, mark))
            {
                return true;
            }
        }

        return false;
    }

    private static bool Starts(string line, int at, string mark) =>
        line.AsSpan(at).StartsWith(mark, StringComparison.Ordinal);

    private static char At(string text, int at) => at >= 0 && at < text.Length ? text[at] : '\0';

    private static int Run(string line, int at, Func<char, bool> belongs)
    {
        int walk = at;

        while (walk < line.Length && belongs(line[walk]))
        {
            walk++;
        }

        return walk - at;
    }

    private static bool Blank(char c) => c is ' ' or '\t';

    private static bool IsName(char c) => char.IsLetterOrDigit(c) || c == '_';

    private static bool IsAsciiName(char c) => char.IsAsciiLetterOrDigit(c) || c == '_';

    private static bool IsCssName(char c) => char.IsLetterOrDigit(c) || c is '_' or '-';

    private static bool IsXmlName(char c) => char.IsLetterOrDigit(c) || c is '-' or '_' or ':' or '.';

    private static void Add(List<CodeSpan> spans, string text, CodeInk ink)
    {
        if (spans.Count > 0 && spans[^1].Ink == ink)
        {
            spans[^1] = spans[^1] with { Text = spans[^1].Text + text };
            return;
        }

        spans.Add(new CodeSpan(text, ink));
    }
}
