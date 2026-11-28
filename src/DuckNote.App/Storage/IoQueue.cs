using System.IO;

namespace DuckNote.App.Storage;

/// <summary>
/// Le scritture su disco (nota, cassaforte, ultima scansione) fuori dal thread dell'interfaccia,
/// una alla volta e nell'ordine in cui sono state chieste: comprimere, cifrare e scrivere non
/// fermano mai chi sta scrivendo. Due richieste con la stessa chiave ancora in attesa diventano
/// una sola, l'ultima: salvare tre volte di fila la nota vuol dire scrivere l'ultima versione.
/// Chi chiede una scrittura riceve il suo esito: null se e' andata (anche se al suo posto e'
/// andata una richiesta piu' nuova con la stessa chiave, che contiene anche la sua), l'errore se
/// no. Cosi' chi salva prima di bloccare o di chiudere sa se puo' andare avanti.
/// </summary>
public sealed class IoQueue
{
    private readonly object _gate = new();
    private readonly Dictionary<string, Pending> _waiting = [];
    private Task _tail = Task.CompletedTask;

    /// <summary>Un lavoro e' fallito (chiave, errore). Arriva dal thread di lavoro.</summary>
    public event Action<string, Exception>? Failed;

    /// <summary>Mette in coda una scrittura; il risultato si completa quando e' scritta (null) o e' fallita (l'errore).</summary>
    public Task<Exception?> Post(string key, Action job)
    {
        lock (_gate)
        {
            if (_waiting.TryGetValue(key, out Pending? pending))
            {
                // la richiesta nuova prende il posto di quella in attesa: chi aspettava quella
                // riceve l'esito di questa, che scrive anche le sue modifiche
                pending.Job = job;
                return pending.Done.Task;
            }

            pending = new Pending(job);
            _waiting[key] = pending;
            _tail = _tail.ContinueWith(_ => Run(key), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
            return pending.Done.Task;
        }
    }

    /// <summary>Un lavoro con un risultato, in coda dopo le scritture gia' chieste (e mai unito ad altri).</summary>
    public Task<T> RunAsync<T>(Func<T> job)
    {
        TaskCompletionSource<T> done = new(TaskCreationOptions.RunContinuationsAsynchronously);

        lock (_gate)
        {
            _tail = _tail.ContinueWith(_ =>
            {
                try
                {
                    done.TrySetResult(job());
                }
                catch (Exception problem)
                {
                    done.TrySetException(problem);
                }
            }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        }

        return done.Task;
    }

    /// <summary>
    /// Aspetta che tutto quello che e' in coda sia scritto. Serve prima di chiudere, di bloccare
    /// la nota o di toccare la cassaforte a mano: da li' in poi nessun lavoro e' in corso.
    /// </summary>
    public void Drain()
    {
        Task tail;

        lock (_gate)
        {
            tail = _tail;
        }

        tail.Wait();
    }

    private void Run(string key)
    {
        Pending? pending;

        lock (_gate)
        {
            _waiting.Remove(key, out pending);
        }

        if (pending is null)
        {
            return;
        }

        try
        {
            pending.Job();
            pending.Done.TrySetResult(null);
        }
        catch (Exception problem)
        {
            Failed?.Invoke(key, problem);
            pending.Done.TrySetResult(problem);
        }
    }

    private sealed class Pending(Action job)
    {
        public Action Job { get; set; } = job;

        public TaskCompletionSource<Exception?> Done { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}

/// <summary>Scritture in chiaro tutto-o-niente (la nota senza cassaforte, le copie di recupero).</summary>
public static class DiskFile
{
    /// <summary>
    /// Il contenuto va in un file accanto, forzato sul disco, e solo allora prende il posto del
    /// vecchio: un'interruzione lascia il file di prima intero. Un file aperto da un altro
    /// programma (antivirus, sincronizzazione) fa riprovare qualche volta; poi l'errore arriva.
    /// </summary>
    public static void WriteAtomically(string path, byte[] content)
    {
        string temporary = path + ".tmp";

        using (FileStream file = new(temporary, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
        {
            file.Write(content);
            file.Flush(flushToDisk: true);
        }

        for (int attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(temporary, path, overwrite: true);
                return;
            }
            catch (Exception problem) when (problem is IOException or UnauthorizedAccessException && attempt < 4)
            {
                Thread.Sleep(120 * attempt);
            }
        }
    }
}
