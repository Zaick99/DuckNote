using DuckNote.Notes.Outline;
using DuckNote.Notes.Settings;

namespace DuckNote.Notes.Tests;

/// <summary>Salvare le impostazioni non deve fermare chi sta guardando un'animazione, ne' perdere niente.</summary>
[Collection("SecretSeal")]
public sealed class SettingsAsideTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ducknote-aside-" + Guid.NewGuid().ToString("N"));
    private readonly ISecretKeeper _before = SecretSeal.Keeper;
    private readonly Counting _store = new();

    public SettingsAsideTests()
    {
        Directory.CreateDirectory(_dir);
        SecretSeal.Keeper = new KeyedKeeper("file", _store);
    }

    public void Dispose()
    {
        SecretSeal.Keeper = _before;
        Directory.Delete(_dir, recursive: true);
    }

    private sealed class Counting : IKeyStore
    {
        public int Reads { get; private set; }

        public byte[] Key(bool create)
        {
            Reads++;
            return new byte[32];
        }
    }

    private string SettingsPath => Path.Combine(_dir, "settings.json");

    [Fact]
    public async Task The_last_request_wins_whatever_the_order_of_the_writes()
    {
        AppSettings settings = new();
        List<Task> writes = [];

        for (int zoom = 50; zoom < 150; zoom++)
        {
            settings.EditorZoom = zoom;
            writes.Add(settings.SaveAside(SettingsPath));
        }

        settings.EditorZoom = 210;
        Assert.True(settings.Save(SettingsPath));
        await Task.WhenAll(writes);
        Assert.Equal(210, AppSettings.Load(SettingsPath).EditorZoom);
        Assert.False(File.Exists(SettingsPath + ".tmp"));
    }

    [Fact]
    public async Task What_changes_after_the_request_is_not_in_the_file()
    {
        AppSettings settings = new() { ClosedOutline = ["v:uno"] };
        Task write = settings.SaveAside(SettingsPath);
        settings.ClosedOutline = ["v:due"];
        await write;
        Assert.Equal(["v:uno"], AppSettings.Load(SettingsPath).ClosedOutline);
    }

    [Fact]
    public void The_key_is_read_once_for_all_the_secrets()
    {
        AppSettings settings = new() { SnmpAuthPassword = "uno", SnmpPrivPassword = "due" };
        settings.AccessProfiles.Add(new AccessProfile { Name = "Console", Kind = AccessProfile.UniFi, ApiKey = "tre" });
        Assert.True(settings.Save(SettingsPath));
        Assert.True(settings.Save(SettingsPath));
        Assert.Equal(1, _store.Reads);
    }

    [Fact]
    public void A_curtain_uncovers_the_rows_from_the_top()
    {
        double[] tall = [45, 25, 45];
        Assert.Equal([45, 5, 0], Parts(tall, 50));
        Assert.Equal([0, 0, 0], Parts(tall, 0));
        Assert.Equal(tall, Parts(tall, 115));
        Assert.InRange(Curtain.Milliseconds(20), 150, 450);
        Assert.InRange(Curtain.Milliseconds(9000), 150, 450);
    }

    [Fact]
    public void Only_the_rows_in_view_move()
    {
        double[] tall = [.. Enumerable.Repeat(45d, 100)];
        Assert.Equal(12, Curtain.Reach(tall, 500));
        Assert.Equal(100, Curtain.Reach(tall, double.MaxValue));
        Assert.Equal(1, Curtain.Reach(tall, -20));
        Assert.Equal(0, Curtain.Reach([], 500));
    }

    private static double[] Parts(double[] tall, double shown) => [.. tall.Select((one, i) => Curtain.Part(shown, tall.Take(i).Sum(), one))];
}
