using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DuckNote.App.Vault;
using DuckNote.Core.Vault;
using DuckNote.Notes.Library;
using DuckNote.Notes.Notebook;
using DuckNote.Notes.Settings;

namespace DuckNote.Notes.Tests;

/// <summary>
/// Due DuckNote aperti sulla stessa cartella, con in mezzo una sincronizzazione come le vere: un
/// file alla volta, in ordine a caso, e quando lo stesso file e' cambiato da tutte e due le parti
/// ne vince uno e l'altro resta accanto come copia. Nessuna parola scritta deve sparire, nessuna
/// pagina se non l'ha tolta qualcuno, e alla fine le due note sono la stessa.
/// </summary>
[Collection(DataFolder.Name)]
public sealed partial class LibrarySyncTests : IDisposable
{
    public LibrarySyncTests() => Clean();

    public void Dispose() => Clean();

    private static void Clean()
    {
        if (Directory.Exists(AppPaths.Folder))
        {
            Directory.Delete(AppPaths.Folder, recursive: true);
        }
    }

    private static byte[] Xaml(string text) => Encoding.UTF8.GetBytes($"<Section xmlns=\"x\"><Paragraph>{text}</Paragraph></Section>");

    /// <summary>Un computer: la nota aperta e la sua cartella.</summary>
    private sealed class Computer : IDisposable
    {
        /// <summary>Di quanto e' avanti l'orologio.</summary>
        public TimeSpan Ahead { get; set; }

        private readonly VaultSession _vault = new();

        private readonly NoteStore _store;

        private int _seen;

        public Computer(string name)
        {
            Root = Path.Combine(AppPaths.Folder, name);
            // il codice del computer sta nella cartella dei dati, che nelle prove e' una sola
            File.WriteAllText(Path.Combine(AppPaths.Folder, "computer.id"), Convert.ToHexStringLower(System.Security.Cryptography.MD5.HashData(Encoding.UTF8.GetBytes(name))));
            _store = new NoteStore(_vault, Root) { Clock = () => DateTime.UtcNow + Ahead };
            LibraryOpened opened = _store.Open();
            Note = opened.Archive ?? new NoteArchive();
        }

        public string Root { get; }

        public NoteArchive Note { get; private set; }

        public void Change(Action<NoteArchive> change)
        {
            NoteArchive next = Clone(Note);
            change(next);

            if (NoteTrash.Misses(Note, next))
            {
                NoteTrash trash = NoteTrash.Of(next);
                trash.Collect(Note, next, DateTime.UtcNow);
                trash.Into(next);
            }

            Note = next;
        }

        public void Save() => Take(_store.Write(Clone(Note), seen: _seen));

        public void Look() => Take(_store.Refresh());

        private void Take(OutsideNews? news)
        {
            if (news is null || news.Count <= _seen)
            {
                return;
            }

            MergeResult result = LibraryMerge.Combine(news.From, Note, news.Theirs);
            Note = result.Archive;
            _seen = news.Count;

            foreach (PageClash clash in result.Clashes)
            {
                _store.KeepOther(clash, result.Archive);
            }
        }

        /// <summary>Tutto quello che si puo' ancora ritrovare: le pagine, le loro versioni, il cestino.</summary>
        public string Everything()
        {
            StringBuilder all = new();

            foreach (ArchivedPage page in Note.Pages)
            {
                all.Append(Encoding.UTF8.GetString(page.Xaml));
            }

            foreach (TrashedPage page in NoteTrash.Of(Note).Items.SelectMany(item => item.Pages))
            {
                all.Append(Encoding.UTF8.GetString(page.Xaml));
            }

            foreach (string id in Note.Pages.Select(page => page.Id).Concat(NoteTrash.Of(Note).Items.SelectMany(item => item.Pages).Select(page => page.Id)).Distinct())
            {
                foreach (PageVersion version in _store.Versions(id))
                {
                    all.Append(Encoding.UTF8.GetString(_store.Version(id, version.Key)!.Xaml));
                }
            }

            return all.ToString();
        }

        public void Dispose()
        {
            _store.Dispose();
            _vault.Dispose();
        }
    }

    private static NoteArchive Clone(NoteArchive note) => LibraryBases.Under(note, new Dictionary<string, byte[]?>());

    /// <summary>La sincronizzazione: com'era ogni file l'ultima volta che era uguale dalle due parti.</summary>
    private sealed class Cloud(string one, string other, Random chance)
    {
        private readonly Dictionary<string, string> _same = [];

        /// <summary>I testi rimasti nelle copie che la sincronizzazione lascia accanto quando due hanno cambiato lo stesso file.</summary>
        public StringBuilder Beside { get; } = new();

        private static string? Read(string path) => File.Exists(path) ? Convert.ToBase64String(File.ReadAllBytes(path)) : null;

        private IEnumerable<string> Files() =>
            new[] { one, other }.Where(Directory.Exists).SelectMany(root => Directory.GetFiles(root, "*", SearchOption.AllDirectories).Select(path => Path.GetRelativePath(root, path)))
                .Concat(_same.Keys).Distinct().Where(name => !name.EndsWith(".tmp", StringComparison.Ordinal)).Order(StringComparer.Ordinal);

        /// <summary>Porta di la' e di qua al massimo <paramref name="most"/> file; torna quanti.</summary>
        public int Carry(int most)
        {
            List<string> waiting = [.. Files().Where(name => Read(Path.Combine(one, name)) != Read(Path.Combine(other, name)) || Read(Path.Combine(one, name)) != _same.GetValueOrDefault(name))];
            int carried = 0;

            foreach (string name in waiting.OrderBy(_ => chance.Next()).Take(most))
            {
                string left = Path.Combine(one, name);
                string right = Path.Combine(other, name);
                string? l = Read(left);
                string? r = Read(right);
                string? was = _same.GetValueOrDefault(name);
                carried++;

                if (l != r)
                {
                    bool leftWins = r == was || (l != was && l is not null && (r is null || chance.Next(2) == 0));
                    (string from, string to, string? loser) = leftWins ? (left, right, r) : (right, left, l);

                    if (loser is not null && loser != was)
                    {
                        Beside.Append(Encoding.UTF8.GetString(Convert.FromBase64String(loser)));
                    }

                    if (Read(from) is null)
                    {
                        File.Delete(to);
                    }
                    else
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                        File.Copy(from, to, overwrite: true);
                        File.SetLastWriteTimeUtc(to, DateTime.UtcNow.AddMilliseconds(chance.Next(5000)));
                    }
                }

                if (Read(left) is { } now)
                {
                    _same[name] = now;
                }
                else
                {
                    _same.Remove(name);
                }
            }

            return carried;
        }
    }

    [GeneratedRegex("w[0-9]+w")]
    private static partial Regex Word();

    [Fact]
    public void Two_computers_writing_together_never_lose_a_word_a_page_or_a_device() =>
        Assert.Empty(Enumerable.Range(0, Stories).SelectMany(seed => Story(seed).Select(problem => $"{seed}: {problem}")));

    /// <summary>Quante storie a caso; ne sono passate 4500, qui ne bastano meno.</summary>
    private const int Stories = 60;

    /// <summary>Una storia: cinquanta passi a caso (sempre gli stessi per lo stesso numero) e poi la quiete. Torna quello che e' andato perso.</summary>
    private static List<string> Story(int seed)
    {
        Clean();
        AppPaths.Ensure();
        Random chance = new(seed);
        using Computer office = new("Ufficio");
        using Computer home = new("Casa");
        Cloud cloud = new(office.Root, home.Root, chance);
        List<string> words = [];
        HashSet<string> pages = [];
        HashSet<string> thrown = [];
        HashSet<string> devices = [];
        int next = 0;

        string Fresh()
        {
            string word = $"w{++next}w";
            words.Add(word);
            return word;
        }

        void Add(NoteArchive note)
        {
            if (note.Volumes.Count == 0 || chance.Next(5) == 0)
            {
                note.Volumes.Add(new ArchivedVolume($"vol{++next:000}", $"Libro {next}"));
            }

            string id = $"pag{++next:000}";
            pages.Add(id);
            note.Pages.Add(new ArchivedPage(id, $"Pagina {next}", Xaml(Fresh()), note.Volumes[chance.Next(note.Volumes.Count)].Id));
        }

        void Device(NoteArchive note)
        {
            JsonObject map = note.Map is { } bytes ? JsonNode.Parse(bytes)!.AsObject() : new JsonObject { ["nodes"] = new JsonArray() };
            string id = $"d{++next}";
            devices.Add(id);
            map["nodes"]!.AsArray().Add(new JsonObject { ["id"] = id, ["x"] = next });
            note.Map = Encoding.UTF8.GetBytes(map.ToJsonString());
        }

        for (int step = 0; step < 50; step++)
        {
            Computer who = chance.Next(2) == 0 ? office : home;

            switch (chance.Next(9))
            {
                case 0:
                    who.Change(Add);
                    who.Save();
                    break;
                case 1 or 2 when who.Note.Pages.Count > 0:
                    who.Change(note =>
                    {
                        int at = chance.Next(note.Pages.Count);
                        string old = Word().Matches(Encoding.UTF8.GetString(note.Pages[at].Xaml)).Aggregate(string.Empty, (text, word) => text + word.Value + " ");
                        note.Pages[at] = note.Pages[at] with { Xaml = Xaml(old + Fresh()) };
                    });
                    who.Save();
                    break;
                case 3 when who.Note.Pages.Count > 3 && chance.Next(2) == 0:
                    who.Change(note =>
                    {
                        int at = chance.Next(note.Pages.Count);
                        thrown.Add(note.Pages[at].Id);
                        note.Pages.RemoveAt(at);
                    });
                    who.Save();
                    break;
                case 4:
                    who.Change(Device);
                    who.Save();
                    break;
                case 5:
                    who.Look();
                    break;
                case 6 when who.Note.Pages.Count > 0:
                    who.Change(note =>
                    {
                        int at = chance.Next(note.Pages.Count);
                        note.Pages[at] = note.Pages[at] with { Name = $"Nome {++next}" };
                    });
                    who.Save();
                    break;
                default:
                    cloud.Carry(chance.Next(1, 5));
                    break;
            }
        }

        // adesso nessuno scrive piu' niente di nuovo, e la sincronizzazione finisce
        int rounds = 0;
        int quiet = 0;

        for (; rounds < 30; rounds++)
        {
            int carried = cloud.Carry(1000);
            // passa un quarto d'ora: quello che doveva arrivare e' arrivato
            office.Ahead = home.Ahead += TimeSpan.FromMinutes(15);
            office.Look();
            office.Save();
            cloud.Carry(1000);
            home.Look();
            home.Save();

            quiet = carried == 0 && cloud.Carry(1000) == 0 ? quiet + 1 : 0;

            if (quiet == 2)
            {
                break;
            }
        }

        List<string> problems = [];

        void Check(bool good, string problem)
        {
            if (!good)
            {
                problems.Add(problem);
            }
        }

        string found = office.Everything() + home.Everything() + cloud.Beside;
        string[] lost = [.. words.Where(word => !found.Contains(word, StringComparison.Ordinal))];
        Check(lost.Length == 0, $"parole perse {string.Join(", ", lost)}");
        Check(rounds < 30, "le due note non si fermano mai");

        Dictionary<string, string> here = office.Note.Pages.ToDictionary(page => page.Id, page => Encoding.UTF8.GetString(page.Xaml));
        Dictionary<string, string> there = home.Note.Pages.ToDictionary(page => page.Id, page => Encoding.UTF8.GetString(page.Xaml));
        Check(here.Keys.Order().SequenceEqual(there.Keys.Order()), "pagine diverse fra i due computer");
        Check(here.All(page => !there.TryGetValue(page.Key, out string? other) || other == page.Value), "testi diversi fra i due computer");

        string[] gone = [.. pages.Where(id => !here.ContainsKey(id) && !thrown.Contains(id))];
        Check(gone.Length == 0, $"pagine sparite {string.Join(", ", gone)}");

        string map = Encoding.UTF8.GetString(office.Note.Map ?? []) + Encoding.UTF8.GetString(home.Note.Map ?? []);
        string[] missing = [.. devices.Where(id => !map.Contains($"\"{id}\"", StringComparison.Ordinal))];
        Check(missing.Length == 0, $"apparati spariti {string.Join(", ", missing)}");
        return problems;
    }
}
