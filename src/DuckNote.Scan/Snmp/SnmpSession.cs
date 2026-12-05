using System.Net;
using System.Net.Sockets;

namespace DuckNote.Scan.Snmp;

/// <summary>Chi porta le richieste all'agente e torna con la risposta (UDP, o un agente finto nelle prove).</summary>
public interface ISnmpTransport
{
    /// <summary>La risposta alla richiesta, o null se non arriva in tempo.</summary>
    Task<byte[]?> AskAsync(byte[] request, CancellationToken cancellationToken);
}

/// <summary>
/// UDP verso la porta 161 dell'agente. Ogni richiesta ha il suo socket: una risposta arrivata
/// tardi a una domanda gia' lasciata perdere non si confonde con quella dopo.
/// </summary>
public sealed class UdpSnmpTransport(IPEndPoint agent, TimeSpan timeout) : ISnmpTransport
{
    public const int Port = 161;

    public IPEndPoint Agent { get; } = agent;

    public async Task<byte[]?> AskAsync(byte[] request, CancellationToken cancellationToken)
    {
        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);
        try
        {
            // anche la creazione: su un sistema senza IPv6 il socket IPv6 non si apre
            using UdpClient client = new(Agent.AddressFamily);
            await client.SendAsync(request, Agent, deadline.Token).ConfigureAwait(false);
            UdpReceiveResult reply = await client.ReceiveAsync(deadline.Token).ConfigureAwait(false);
            return reply.Buffer;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        catch (SocketException)
        {
            return null;
        }
    }
}

/// <summary>
/// Una conversazione con un agente SNMP: Get e il giro di una tabella (Walk) con GetBulk in v2c,
/// o con GetNext se l'agente parla solo v1. Ogni richiesta si ripete una volta se la risposta non
/// arriva; un pacchetto troppo grande (tooBig) chiede meno righe alla volta.
/// </summary>
public sealed class SnmpSession(ISnmpTransport transport, string community, int retries = 1)
{
    /// <summary>Quante righe chiedere a ogni GetBulk: abbastanza per far presto, poche per stare in un pacchetto.</summary>
    private const int Repetitions = 24;

    private int _requestId = Random.Shared.Next(1, 1 << 30);
    private int _repetitions = Repetitions;

    /// <summary>La versione che l'agente parla: v2c finche' non si scopre che risponde solo in v1.</summary>
    public int Version { get; private set; } = SnmpPdu.Version2c;

    /// <summary>Quante richieste sono partite (per le prove e per capire quanto costa una lettura).</summary>
    public int Requests { get; private set; }

    /// <summary>I valori degli OID chiesti; null se l'agente non risponde (ne' in v2c ne' in v1).</summary>
    public async Task<IReadOnlyList<SnmpBinding>?> GetAsync(IReadOnlyList<uint[]> oids, CancellationToken cancellationToken = default)
    {
        SnmpResponse? response = await AskAsync(SnmpPdu.Get, oids, 0, cancellationToken).ConfigureAwait(false);
        if (response is null && Version == SnmpPdu.Version2c)
        {
            // un agente che parla solo v1 non risponde alle richieste v2c: si riprova in v1
            Version = SnmpPdu.Version1;
            response = await AskAsync(SnmpPdu.Get, oids, 0, cancellationToken).ConfigureAwait(false);
            if (response is null)
            {
                Version = SnmpPdu.Version2c;
            }
        }

        return response is null || response.ErrorStatus != 0 ? null : response.Bindings;
    }

    /// <summary>
    /// Tutte le righe sotto un OID (una colonna di una tabella), in ordine, fino a most righe. Si
    /// ferma alla fine della colonna, alla fine del MIB, a una risposta che manca o a un agente
    /// che torna indietro (gli OID devono crescere).
    /// </summary>
    public async Task<IReadOnlyList<SnmpBinding>> WalkAsync(uint[] root, CancellationToken cancellationToken = default, int most = 20_000)
    {
        List<SnmpBinding> rows = [];
        uint[] cursor = root;
        while (rows.Count < most)
        {
            cancellationToken.ThrowIfCancellationRequested();
            byte type = Version == SnmpPdu.Version1 ? SnmpPdu.GetNext : SnmpPdu.GetBulk;
            SnmpResponse? response = await AskAsync(type, [cursor], _repetitions, cancellationToken).ConfigureAwait(false);
            if (response is null)
            {
                break;
            }

            if (response.ErrorStatus == SnmpPdu.TooBig && _repetitions > 1)
            {
                _repetitions = Math.Max(1, _repetitions / 2);
                continue;
            }

            // in v1 la fine del MIB e' un errore noSuchName
            if (response.ErrorStatus != 0 || response.Bindings.Count == 0)
            {
                break;
            }

            bool done = false;
            foreach (SnmpBinding binding in response.Bindings)
            {
                if (binding.Value.Type == SnmpValue.EndOfMibView || !SnmpPdu.StartsWith(binding.Oid, root) || SnmpPdu.Compare(binding.Oid, cursor) <= 0)
                {
                    done = true;
                    break;
                }

                rows.Add(binding);
                cursor = binding.Oid;
                if (rows.Count >= most)
                {
                    break;
                }
            }

            if (done)
            {
                break;
            }
        }

        return rows;
    }

    private async Task<SnmpResponse?> AskAsync(byte type, IReadOnlyList<uint[]> oids, int repetitions, CancellationToken cancellationToken)
    {
        for (int attempt = 0; attempt <= retries; attempt++)
        {
            int id = Interlocked.Increment(ref _requestId) & 0x3FFFFFFF;
            byte[] request = SnmpPdu.Request(Version, community, type, id, oids, 0, repetitions);
            Requests++;
            byte[]? reply = await transport.AskAsync(request, cancellationToken).ConfigureAwait(false);
            SnmpResponse? response = reply is null ? null : SnmpPdu.Parse(reply);
            if (response is not null && response.RequestId == id)
            {
                return response;
            }
        }

        return null;
    }
}
