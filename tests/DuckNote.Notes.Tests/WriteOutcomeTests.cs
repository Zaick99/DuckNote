using DuckNote.App.Storage;
using DuckNote.Notes.Settings;

namespace DuckNote.Notes.Tests;

/// <summary>
/// L'esito delle scritture arriva a chi le chiede (la coda delle scritture), e le impostazioni
/// riservate non finiscono in settings.json quando c'e' la cassaforte.
/// </summary>
[Collection("SecretSeal")]
public class WriteOutcomeTests
{
    /// <summary>Il disco rifiuta: IOException o UnauthorizedAccessException, secondo il sistema e il caso.</summary>
    private static void Refused(Action write)
    {
        Exception thrown = Assert.ThrowsAny<Exception>(write);
        Assert.True(thrown is IOException or UnauthorizedAccessException, thrown.GetType().Name);
    }

    [Fact]
    public async Task A_failed_write_reaches_whoever_asked_for_it()
    {
        IoQueue queue = new();
        List<string> failed = [];
        queue.Failed += (key, _) => failed.Add(key);

        Exception? ok = await queue.Post("nota", () => { });
        Exception? broken = await queue.Post("nota", () => throw new IOException("disco pieno"));

        Assert.Null(ok);
        Assert.IsType<IOException>(broken);
        Assert.Equal(["nota"], failed);
    }

    [Fact]
    public async Task Requests_that_merge_share_the_outcome_of_the_newest_one()
    {
        IoQueue queue = new();
        using ManualResetEventSlim hold = new();
        List<int> written = [];

        // la coda e' ferma su un lavoro lungo: le tre richieste della nota diventano una, l'ultima
        Task<Exception?> blocker = queue.Post("lungo", () => hold.Wait());
        Task<Exception?> first = queue.Post("nota", () => written.Add(1));
        Task<Exception?> second = queue.Post("nota", () => written.Add(2));
        Task<Exception?> third = queue.Post("nota", () => throw new IOException("cartella non scrivibile"));
        hold.Set();

        await blocker;
        Assert.IsType<IOException>(await first);
        Assert.Same(await first, await third);
        Assert.Same(await second, await third);
        Assert.Empty(written);
    }

    [Fact]
    public async Task A_job_with_a_result_runs_after_the_writes_already_asked()
    {
        IoQueue queue = new();
        List<string> order = [];
        _ = queue.Post("nota", () => order.Add("nota"));
        int value = await queue.RunAsync(() =>
        {
            order.Add("migrazione");
            return 42;
        });

        Assert.Equal(42, value);
        Assert.Equal(["nota", "migrazione"], order);
    }

    [Fact]
    public void An_atomic_write_that_fails_leaves_the_old_file_whole()
    {
        string folder = Directory.CreateTempSubdirectory("ducknote-scrittura-").FullName;

        try
        {
            string path = Path.Combine(folder, "note.xaml");
            File.WriteAllText(path, "versione buona");
            Directory.CreateDirectory(path + ".tmp");

            Refused(() => DiskFile.WriteAtomically(path, "nuova"u8.ToArray()));
            Assert.Equal("versione buona", File.ReadAllText(path));

            Directory.Delete(path + ".tmp");
            DiskFile.WriteAtomically(path, "nuova"u8.ToArray());
            Assert.Equal("nuova", File.ReadAllText(path));
            Assert.False(File.Exists(path + ".tmp"));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void With_the_vault_reserved_values_never_reach_settings_json()
    {
        string folder = Directory.CreateTempSubdirectory("ducknote-impostazioni-").FullName;

        try
        {
            string path = Path.Combine(folder, "settings.json");
            AppSettings settings = new()
            {
                LastRange = "10.99.0.0/24 MARCATORE-INTERVALLO",
                SnmpCommunity = "MARCATORE-SNMP",
                DnsServer = "10.99.0.53",
                Theme = "dark"
            };
            int saved = 0;
            settings.Saved += () => saved++;

            // si attiva la cassaforte: i valori vanno a lei, settings.json li scrive vuoti
            string reserved = ReservedSettings.Take(settings);
            Assert.True(settings.Save(path));
            string written = File.ReadAllText(path);

            Assert.Equal(1, saved);
            Assert.DoesNotContain("MARCATORE", written);
            Assert.DoesNotContain("10.99.0.53", written);
            Assert.Contains("\"Theme\": \"dark\"", written);
            Assert.False(File.Exists(path + ".tmp"));
            // in memoria restano finche' la sessione e' aperta
            Assert.Equal("MARCATORE-SNMP", settings.SnmpCommunity);

            // al blocco escono dalla memoria; allo sblocco tornano dal contenitore
            ReservedSettings.Clear(settings);
            Assert.Equal(string.Empty, settings.LastRange);
            ReservedSettings.Read(settings, reserved);
            Assert.Equal("10.99.0.0/24 MARCATORE-INTERVALLO", settings.LastRange);

            // si toglie la cassaforte: tornano in settings.json, sigillati per questo utente
            ReservedSettings.Give(settings, reserved);
            Assert.True(settings.Save(path));
            Assert.DoesNotContain("MARCATORE-SNMP", File.ReadAllText(path));
            Assert.Equal("MARCATORE-SNMP", AppSettings.Load(path).SnmpCommunity);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Factory_values_are_not_reserved()
    {
        AppSettings settings = new();
        Assert.False(ReservedSettings.Any(settings));
        Assert.Equal(string.Empty, ReservedSettings.Write(settings));
        settings.SnmpCommunity = "comunita-privata";
        Assert.True(ReservedSettings.Any(settings));
    }
}
