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
/// Una conversazione con un agente SNMP: Get e il giro di una tabella (Walk) con GetBulk in v2c
/// e v3, o con GetNext se l'agente parla solo v1. Ogni richiesta si ripete una volta se la
/// risposta non arriva; un pacchetto troppo grande (tooBig) chiede meno righe alla volta.
/// In v3 la prima richiesta scopre l'agente (engine ID, orologio) e, se l'autenticazione o la
/// cifratura sono "automatiche", le cerca: l'agente dice "firma sbagliata" a ogni tentativo che
/// non e' il suo. Failure dice perche' l'ultima richiesta non ha avuto risposta.
/// </summary>
public sealed class SnmpSession
{
    /// <summary>Quante righe chiedere a ogni GetBulk: abbastanza per far presto, poche per stare in un pacchetto.</summary>
    private const int Repetitions = 24;

    /// <summary>L'ordine in cui si provano le autenticazioni: dalla piu' comune (UniFi, Cisco, net-snmp: SHA).</summary>
    private static readonly SnmpAuth[] AuthOrder = [SnmpAuth.Sha1, SnmpAuth.Md5, SnmpAuth.Sha256, SnmpAuth.Sha512, SnmpAuth.Sha384, SnmpAuth.Sha224];

    /// <summary>L'ordine delle cifrature: AES-128 (UniFi e quasi tutti), DES, poi le chiavi lunghe.</summary>
    private static readonly SnmpPriv[] PrivOrder = [SnmpPriv.Aes128, SnmpPriv.Des, SnmpPriv.Aes256, SnmpPriv.Aes192, SnmpPriv.Aes256Cisco, SnmpPriv.Aes192Cisco];

    private readonly ISnmpTransport _transport;
    private readonly int _retries;
    private readonly TimeProvider _time;
    private readonly V3State _v3;
    private readonly SnmpCredentials _credentials;
    private int _requestId = Random.Shared.Next(1, 1 << 30);
    private int _repetitions = Repetitions;

    public SnmpSession(ISnmpTransport transport, string community, int retries = 1)
        : this(transport, SnmpCredentials.FromCommunity(community), retries)
    {
    }

    public SnmpSession(ISnmpTransport transport, SnmpCredentials credentials, int retries = 1, TimeProvider? time = null)
    {
        _transport = transport;
        _credentials = credentials;
        _retries = retries;
        _time = time ?? TimeProvider.System;
        _v3 = new V3State();
        Version = credentials.IsV3 ? SnmpPdu.Version3 : credentials.Version == 1 ? SnmpPdu.Version1 : SnmpPdu.Version2c;
    }

    /// <summary>Una sessione sorella per le tabelle di una VLAN (Cisco): community@vlan, o il contesto vlan-N in v3.</summary>
    private SnmpSession(SnmpSession parent, int vlan)
    {
        _transport = parent._transport;
        _retries = parent._retries;
        _time = parent._time;
        _v3 = parent._v3;
        _repetitions = parent._repetitions;
        Version = parent.Version;
        string vlanText = vlan.ToString(System.Globalization.CultureInfo.InvariantCulture);
        _credentials = parent._credentials with
        {
            Community = $"{parent._credentials.Community}@{vlanText}",
            Context = $"vlan-{vlanText}"
        };
    }

    /// <summary>La versione che l'agente parla: v3 se ci sono le credenziali, v2c finche' non si scopre che risponde solo in v1.</summary>
    public int Version { get; private set; }

    /// <summary>Quante richieste sono partite (per le prove e per capire quanto costa una lettura).</summary>
    public int Requests { get; private set; }

    /// <summary>Perche' l'ultima richiesta non ha avuto risposta: uno dei codici di <see cref="SnmpReport"/>; null se l'ha avuta.</summary>
    public string? Failure { get; private set; }

    /// <summary>
    /// Le credenziali che hanno funzionato, coi protocolli trovati da "automatico": l'app le tiene
    /// per la lettura dopo, che cosi' non deve cercarli di nuovo.
    /// </summary>
    public SnmpCredentials Working => _v3.Resolved ? _credentials with { Auth = _v3.Auth, Priv = _v3.Priv } : _credentials;

    /// <summary>La sessione per le tabelle di una VLAN (la tabella MAC per VLAN degli switch Cisco).</summary>
    public SnmpSession ForVlan(int vlan) => new(this, vlan);

    /// <summary>I valori degli OID chiesti; null se l'agente non risponde (ne' in v2c ne' in v1) o rifiuta.</summary>
    public async Task<IReadOnlyList<SnmpBinding>?> GetAsync(IReadOnlyList<uint[]> oids, CancellationToken cancellationToken = default)
    {
        SnmpResponse? response = await AskAsync(SnmpPdu.Get, oids, 0, cancellationToken).ConfigureAwait(false);
        if (response is null && Version == SnmpPdu.Version2c && Failure == SnmpReport.NoAnswer)
        {
            // un agente che parla solo v1 non risponde alle richieste v2c: si riprova in v1
            Version = SnmpPdu.Version1;
            response = await AskAsync(SnmpPdu.Get, oids, 0, cancellationToken).ConfigureAwait(false);
            if (response is null)
            {
                Version = SnmpPdu.Version2c;
            }
        }

        if (response is { ErrorStatus: SnmpPdu.AuthorizationError })
        {
            Failure = SnmpReport.V3Access;
            return null;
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
        if (Version == SnmpPdu.Version3)
        {
            SnmpResponse? answer = await AskV3Async(type, oids, repetitions, cancellationToken).ConfigureAwait(false);
            if (answer is not null || !_credentials.Fallback || _v3.Worked || Failure is not (SnmpReport.NoAnswer or SnmpReport.V3User))
            {
                return answer;
            }

            // v3 non va (l'apparato non lo parla o non conosce l'utente): la community
            Version = SnmpPdu.Version2c;
        }

        for (int attempt = 0; attempt <= _retries; attempt++)
        {
            int id = NextRequestId();
            byte[] request = SnmpPdu.Request(Version, _credentials.Community, type, id, oids, 0, repetitions);
            Requests++;
            byte[]? reply = await _transport.AskAsync(request, cancellationToken).ConfigureAwait(false);
            SnmpResponse? response = reply is null ? null : SnmpPdu.Parse(reply);
            if (response is not null && response.RequestId == id)
            {
                Failure = null;
                return response;
            }
        }

        Failure = SnmpReport.NoAnswer;
        return null;
    }

    // ------------------------------------------------------------------ SNMPv3

    /// <summary>
    /// Una richiesta v3. La prima volta scopre l'agente e, se i protocolli non sono scritti, li
    /// cerca: per ogni autenticazione la prima cifratura possibile; "firma sbagliata" passa
    /// all'autenticazione dopo, "cifratura sbagliata" (o il silenzio: l'agente butta quello che
    /// non sa decifrare) alla cifratura dopo.
    /// </summary>
    private async Task<SnmpResponse?> AskV3Async(byte type, IReadOnlyList<uint[]> oids, int repetitions, CancellationToken cancellationToken)
    {
        if (_v3.Engine is null && !await DiscoverAsync(cancellationToken).ConfigureAwait(false))
        {
            Failure = SnmpReport.NoAnswer;
            return null;
        }

        if (_v3.Resolved)
        {
            return await ExchangeAsync(type, oids, repetitions, _retries, cancellationToken).ConfigureAwait(false);
        }

        SnmpAuth auth = _credentials.EffectiveAuth;
        SnmpPriv priv = _credentials.EffectivePriv;
        SnmpAuth[] auths = auth == SnmpAuth.Auto ? AuthOrder : [auth];
        SnmpPriv[] privs = priv == SnmpPriv.Auto ? PrivOrder : [priv];
        bool silent = false;
        foreach (SnmpAuth tryAuth in auths)
        {
            int tried = 0;
            foreach (SnmpPriv tryPriv in tryAuth == SnmpAuth.None ? [SnmpPriv.None] : privs)
            {
                Use(tryAuth, tryPriv);

                // il primo tentativo con le sue ripetizioni; gli altri una volta sola (si cerca, non si insiste)
                SnmpResponse? response = await ExchangeAsync(type, oids, repetitions, tried++ == 0 ? _retries : 0, cancellationToken).ConfigureAwait(false);
                if (response is not null)
                {
                    _v3.Resolved = true;
                    return response;
                }

                if (Failure == SnmpReport.V3Auth)
                {
                    break;
                }

                if (Failure == SnmpReport.NoAnswer)
                {
                    silent = true;
                }
                else if (Failure != SnmpReport.V3Priv)
                {
                    return null;
                }
            }

            if (Failure != SnmpReport.V3Auth)
            {
                break;
            }
        }

        // l'agente c'e' (ha risposto alla scoperta): se tace con la cifratura, e' la cifratura
        if (Failure == SnmpReport.NoAnswer && silent && _credentials.EffectivePriv != SnmpPriv.None)
        {
            Failure = SnmpReport.V3Priv;
        }

        return null;
    }

    /// <summary>
    /// Una domanda e la sua risposta. I rapporti dell'agente: l'orologio fuori finestra si
    /// riallinea, un engine cambiato si riscopre, il resto diventa Failure.
    /// </summary>
    private async Task<SnmpResponse?> ExchangeAsync(byte type, IReadOnlyList<uint[]> oids, int repetitions, int retries, CancellationToken cancellationToken)
    {
        for (int round = 0; round < 3; round++)
        {
            SnmpV3Reply? reply = await SendV3Async(type, oids, repetitions, retries, cancellationToken).ConfigureAwait(false);
            if (reply is null)
            {
                Failure = SnmpReport.NoAnswer;
                return null;
            }

            if (!reply.IsReport)
            {
                if (reply.Response is null)
                {
                    Failure = SnmpReport.V3Priv;
                    return null;
                }

                Failure = null;
                _v3.Worked = true;
                Observe(reply.Engine);
                return reply.Response;
            }

            switch (reply.ReportOid)
            {
                case SnmpV3.NotInTimeWindows when round < 2:
                    _v3.Engine = _v3.Engine! with { Boots = reply.Engine.Boots, Time = reply.Engine.Time };
                    _v3.SeenAt = _time.GetTimestamp();
                    continue;
                case SnmpV3.UnknownEngineIds when round < 2 && reply.Engine.Id.Length > 0:
                    Meet(reply.Engine);
                    continue;
                case SnmpV3.NotInTimeWindows:
                    Failure = SnmpReport.V3Time;
                    return null;
                case SnmpV3.UnknownUserNames:
                    Failure = SnmpReport.V3User;
                    return null;
                case SnmpV3.WrongDigests:
                    Failure = SnmpReport.V3Auth;
                    return null;
                case SnmpV3.UnsupportedSecLevels:
                    Failure = SnmpReport.V3Level;
                    return null;
                case SnmpV3.DecryptionErrors:
                    Failure = SnmpReport.V3Priv;
                    return null;
                case SnmpV3.UnknownContexts:
                    Failure = SnmpReport.V3Context;
                    return null;
                default:
                    Failure = SnmpReport.NoAnswer;
                    return null;
            }
        }

        Failure = SnmpReport.V3Time;
        return null;
    }

    private async Task<SnmpV3Reply?> SendV3Async(byte type, IReadOnlyList<uint[]> oids, int repetitions, int retries, CancellationToken cancellationToken)
    {
        for (int attempt = 0; attempt <= retries; attempt++)
        {
            int messageId = NextMessageId();
            byte[] request = SnmpV3.Request(
                messageId, Now(), _credentials.User, _v3.Keys, NextSalt(), _credentials.Context,
                type, NextRequestId(), oids, 0, repetitions);
            Requests++;
            byte[]? raw = await _transport.AskAsync(request, cancellationToken).ConfigureAwait(false);
            SnmpV3Reply? reply = raw is null ? null : SnmpV3.Parse(raw, _v3.Keys);
            if (reply is null || reply.MessageId != messageId)
            {
                continue;
            }

            // a una richiesta firmata si risponde firmato: una risposta senza la firma giusta non conta
            if (!reply.IsReport && _v3.Keys.Signs && !reply.Authentic)
            {
                continue;
            }

            return reply;
        }

        return null;
    }

    /// <summary>La scoperta: un messaggio senza utente, a cui l'agente risponde dicendo chi e'.</summary>
    private async Task<bool> DiscoverAsync(CancellationToken cancellationToken)
    {
        for (int attempt = 0; attempt <= _retries; attempt++)
        {
            int messageId = NextMessageId();
            Requests++;
            byte[]? raw = await _transport.AskAsync(SnmpV3.Discovery(messageId, NextRequestId()), cancellationToken).ConfigureAwait(false);
            SnmpV3Reply? reply = raw is null ? null : SnmpV3.Parse(raw, SnmpKeys.None);
            if (reply is { IsReport: true } && reply.MessageId == messageId && reply.Engine.Id.Length > 0)
            {
                Meet(reply.Engine);
                return true;
            }
        }

        return false;
    }

    /// <summary>Un agente nuovo (o cambiato): le chiavi si rifanno col suo engine ID.</summary>
    private void Meet(SnmpEngine engine)
    {
        _v3.Engine = engine;
        _v3.SeenAt = _time.GetTimestamp();
        Rekey();
    }

    /// <summary>Un messaggio vero dell'agente: se il suo orologio e' piu' avanti del nostro, lo si segue (RFC 3414 3.2.7).</summary>
    private void Observe(SnmpEngine engine)
    {
        if (_v3.Engine is not { } known || !engine.Id.AsSpan().SequenceEqual(known.Id))
        {
            return;
        }

        SnmpEngine now = Now();
        if (engine.Boots > now.Boots || (engine.Boots == now.Boots && engine.Time > now.Time))
        {
            _v3.Engine = known with { Boots = engine.Boots, Time = engine.Time };
            _v3.SeenAt = _time.GetTimestamp();
        }
    }

    private void Use(SnmpAuth auth, SnmpPriv priv)
    {
        _v3.Auth = auth;
        _v3.Priv = auth == SnmpAuth.None ? SnmpPriv.None : priv;
        Rekey();
    }

    private void Rekey()
    {
        if (_v3.Engine is not { } engine || _v3.Auth is SnmpAuth.None or SnmpAuth.Auto)
        {
            _v3.Keys = SnmpKeys.None;
            return;
        }

        SnmpAuth auth = _v3.Auth;
        SnmpPriv priv = _v3.Priv is SnmpPriv.Auto ? SnmpPriv.None : _v3.Priv;
        _v3.Keys = new SnmpKeys(
            auth,
            SnmpUsm.AuthKey(auth, _credentials.AuthPassword, engine.Id),
            priv,
            priv == SnmpPriv.None ? [] : SnmpUsm.PrivKey(auth, priv, _credentials.EffectivePrivPassword, engine.Id));
    }

    /// <summary>L'agente come e' adesso: il suo orologio di quando lo si e' sentito, piu' il tempo passato da allora.</summary>
    private SnmpEngine Now()
    {
        SnmpEngine engine = _v3.Engine!;
        double elapsed = _time.GetElapsedTime(_v3.SeenAt).TotalSeconds;
        return engine with { Time = (int)Math.Min(int.MaxValue, engine.Time + Math.Max(0, Math.Floor(elapsed))) };
    }

    private int NextRequestId() => Interlocked.Increment(ref _requestId) & 0x3FFFFFFF;

    private int NextMessageId() => Interlocked.Increment(ref _v3.MessageId) & 0x3FFFFFFF;

    private ulong NextSalt() => Interlocked.Increment(ref _v3.Salt);

    /// <summary>Quello che si sa dell'agente v3: le sessioni per VLAN lo condividono con quella da cui nascono.</summary>
    private sealed class V3State
    {
        public SnmpEngine? Engine;
        public long SeenAt;
        public SnmpAuth Auth = SnmpAuth.Auto;
        public SnmpPriv Priv = SnmpPriv.Auto;
        public SnmpKeys Keys = SnmpKeys.None;
        public bool Resolved;
        public bool Worked;
        public int MessageId = Random.Shared.Next(1, 1 << 30);
        public ulong Salt = (ulong)Random.Shared.NextInt64();
    }
}
