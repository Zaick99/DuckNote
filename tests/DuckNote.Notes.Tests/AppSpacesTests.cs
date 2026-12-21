using DuckNote.Notes.Settings;

namespace DuckNote.Notes.Tests;

public sealed class AppSpacesTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ducknote-spaces-" + Guid.NewGuid().ToString("N"));

    public AppSpacesTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Root => Path.Combine(_dir, "duck", "DuckNote Spazi");

    private string Docs => Path.Combine(_dir, "Documents");

    [Fact]
    public void Two_spaces_have_their_own_data_and_books_next_to_the_main_one()
    {
        AppSpaces spaces = new();
        WorkSpace a = spaces.Add("Cliente: Rossi", Root, Docs)!;
        WorkSpace b = spaces.Add("Cliente: Rossi", Root, Docs)!;

        Assert.Equal(Path.Combine(Root, "Cliente- Rossi"), a.Folder);
        Assert.Equal(Path.Combine(Docs, "DuckNote Cliente- Rossi"), a.Library);
        Assert.Equal(Path.Combine(Root, "Cliente- Rossi (2)"), b.Folder);
        Assert.NotEqual(a.Library, b.Library);
        Assert.NotEqual(a.Id, b.Id);
        // accanto alla cartella principale, non dentro: cancellare i dati di uno non tocca gli altri
        Assert.False(a.Folder.StartsWith(Path.Combine(_dir, "duck", "DuckNote") + Path.DirectorySeparatorChar, StringComparison.Ordinal));
        Assert.Null(spaces.Add("   ", Root, Docs));
    }

    [Fact]
    public void The_active_space_decides_where_the_app_reads_and_home_wins()
    {
        AppSpaces spaces = new();
        WorkSpace a = spaces.Add("Sede Nord", Root, Docs)!;
        spaces.Current = a.Id;
        Assert.True(spaces.Write(Root));

        (string folder, string library, string name) = AppSpaces.Resolve("/main", "/docs/DuckNote", Root, null);
        Assert.Equal((a.Folder, a.Library, "Sede Nord"), (folder, library, name));

        AppSpaces back = AppSpaces.Read(Root);
        Assert.Equal(a.Id, back.Current);
        Assert.Equal("Sede Nord", back.Active!.Name);

        // il principale: di nuovo la cartella di sempre
        back.Current = string.Empty;
        back.Write(Root);
        Assert.Equal(("/main", "/docs/DuckNote", string.Empty), AppSpaces.Resolve("/main", "/docs/DuckNote", Root, null));

        // con DUCKNOTE_HOME gli spazi non contano
        string home = Path.Combine(_dir, "chiavetta");
        Assert.Equal((home, Path.Combine(home, "Libri"), string.Empty), AppSpaces.Resolve("/main", "/docs/DuckNote", Root, home));
    }

    [Fact]
    public void A_broken_or_strange_register_falls_back_to_the_main_space()
    {
        Directory.CreateDirectory(Root);
        File.WriteAllText(Path.Combine(Root, AppSpaces.FileName), "{ non e' json");
        Assert.Equal(("/main", "/lib", string.Empty), AppSpaces.Resolve("/main", "/lib", Root, null));

        File.WriteAllText(Path.Combine(Root, AppSpaces.FileName),
            """{ "current": "x1", "spaces": [ { "id": "x1", "name": "Relativo", "folder": "dati", "library": "libri" }, { "id": "../x", "name": "Strano", "folder": "/a", "library": "/b" } ] }""");
        AppSpaces read = AppSpaces.Read(Root);
        Assert.Empty(read.Spaces);
        Assert.Equal(string.Empty, read.Current);
    }
}
