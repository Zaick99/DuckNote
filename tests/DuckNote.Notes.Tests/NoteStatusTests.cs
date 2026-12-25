using DuckNote.Notes.Status;

namespace DuckNote.Notes.Tests;

/// <summary>Gli stati in parole: cassaforte (tre, sempre gli stessi) e salvataggio (leggibile, l'errore resta).</summary>
public class NoteStatusTests
{
    [Fact]
    public void The_vault_has_three_states_with_the_same_words_everywhere()
    {
        Assert.Equal("In chiaro", VaultWords.Of(vaultExists: false, open: false));
        Assert.Equal("Cifrata e aperta", VaultWords.Of(vaultExists: true, open: true));
        Assert.Equal("Bloccata", VaultWords.Of(vaultExists: true, open: false));
        Assert.StartsWith("Cifrata e aperta:", VaultWords.Explain(true, true));
    }

    [Fact]
    public void Saving_reads_as_words_not_as_a_dot()
    {
        DateTime at = new(2026, 11, 28, 11, 39, 5);

        Assert.Equal("Salvato alle 11.39", SaveStatus.Of(false, at, null).Text);
        Assert.Equal(SaveTone.Saved, SaveStatus.Of(false, at, null).Tone);
        Assert.Equal("Salvataggio…", SaveStatus.Of(true, at, null).Text);
        Assert.Equal("Salvato", SaveStatus.Of(false, null, null).Text);
        Assert.Equal("Da salvare", SaveStatus.Of(true, null, null, autosave: false).Text);
        Assert.Contains("⌘S", SaveStatus.Of(true, null, null, autosave: false, saveKey: "⌘S").Detail);
    }

    [Fact]
    public void A_note_over_its_limits_is_not_a_full_disk()
    {
        string why = SaveStatus.Why(new DuckNote.Notes.Notebook.NoteTooLargeException("La nota pesa 300 MB."));

        Assert.StartsWith("La nota pesa 300 MB.", why);
        Assert.DoesNotContain("disco", why);
    }

    [Fact]
    public void A_failed_write_stays_visible_and_offers_a_retry_until_one_succeeds()
    {
        SaveStatus failed = SaveStatus.Of(pending: true, new DateTime(2026, 11, 28, 9, 0, 0), new IOException("disco pieno"));

        Assert.Equal("Salvataggio non riuscito · Riprova", failed.Text);
        Assert.True(failed.CanRetry);
        Assert.Contains("disco pieno o senza permessi", failed.Detail);
        Assert.Contains("La modifica resta qui", failed.Spoken);
        Assert.False(SaveStatus.Of(false, DateTime.Now, null).CanRetry);
        Assert.Contains("riprova quando il disco", SaveStatus.Why(new UnauthorizedAccessException(), autosave: false));
    }
}
