// Gli avvisi sulle schede (come in Omini): quello che la mappa e la scansione dicono che merita
// un'occhiata. Ognuno ha un livello (rosso: da sistemare; giallo: da guardare), il motivo e un
// suggerimento su cosa fare. Sono funzioni pure della mappa e degli host della scansione: si
// ricalcolano a ogni disegno e nessuno li scrive. Uno che non interessa si ignora dalla scheda
// (in modifica): resta scritto nell'apparato (node.mute) e non conta piu'.

import { KIND, isIpv4, inCidr, parseCidr, hostKey, physical, portOf, zeroBased } from './model.js';
import { forest } from './layout.js';
import { liveJacks, errorsText, healthProblems, diskProblems, diskPlace, inBay, wanProblems } from './snmp.js';
import { L } from '../common/words.js';

/** I servizi che mandano le password in chiaro, trovati aperti dalla scansione. */
const INSECURE = [
  { name: 'Telnet', ports: [23], hint: L.T('Telnet manda le password in chiaro: usa SSH e spegnilo.') },
  { name: 'FTP', ports: [21], hint: L.T('FTP manda le password in chiaro: meglio SFTP.') },
  { name: 'rsh/rlogin', ports: [512, 513, 514], hint: L.T('rsh e rlogin non sono cifrati: usa SSH.') },
  { name: 'VNC', ports: [5900, 5901], hint: L.T('VNC spesso non è cifrato: usalo solo dentro una VPN o un tunnel SSH.') },
];

/** Quello che non dovrebbe mai arrivare da Internet: i servizi in chiaro e quelli piu' attaccati. */
const RISKY_OUTSIDE = [
  ...INSECURE,
  { name: L.T('desktop remoto (RDP)'), ports: [3389] },
  { name: L.T('condivisioni (SMB)'), ports: [139, 445] },
  { name: L.T('un database'), ports: [1433, 3306, 5432, 6379, 9200, 27017] },
  { name: 'PPTP', ports: [1723] },
  { name: 'SNMP', ports: [161] },
];

/** Gli apparati di rete: fra loro un cavo porta il traffico di tutti quelli sotto. */
const NETWORK = new Set(['firewall', 'router', 'switch', 'ap']);
/** Chi ha una pagina di gestione da proteggere. */
const MANAGED = new Set(['firewall', 'router', 'switch', 'ap', 'nas', 'ups', 'hypervisor']);
/** Chi oggi va almeno a 1 Gbit/s: un cavo a 100 e' quasi sempre un guasto (non telecamere, UPS, stampanti). */
const GIGABIT = new Set(['pc', 'laptop', 'server', 'nas', 'hypervisor']);
/** Telecamere e apparati smart, i piu' facili da violare, e quello che devono non raggiungere. */
const IOT = new Set(['camera', 'iot']);
const TRUSTED = new Set(['server', 'nas', 'hypervisor', 'vm', 'pc', 'laptop']);

const WIRED = new Set(['eth', 'fiber']);
const SLOW = { '10M': '10 Mbit/s', '100M': '100 Mbit/s' };
const SOON = 14;
const DAY = 86400000;

const nameOf = (node) => node.name || KIND[node.kind]?.label || L.T('Apparato');
const macKey = (value) => {
  const hex = String(value ?? '').toLowerCase().replace(/[^0-9a-f]/g, '');
  return hex.length === 12 && !/^(0{12}|f{12})$/.test(hex) ? hex : '';
};

function listText(items) {
  if (items.length <= 1) return items[0] ?? '';
  return L.T`${items.slice(0, -1).join(', ')} e ${items[items.length - 1]}`;
}

/** I nomi di altri apparati in breve: «NAS», «NAS e Proxmox», «NAS, Proxmox e altri 3». */
function namesText(nodes, most = 2) {
  const names = nodes.slice(0, most).map((node) => L.quote(nameOf(node)));
  const rest = nodes.length - names.length;
  return rest > 0 ? L.T`${names.join(', ')} e ${rest === 1 ? L.T('un altro') : L.T`altri ${rest}`}` : listText(names);
}

/** Le porte scritte come esposte (443, 8443/tcp, 1000-2000/udp) in intervalli. */
function exposedRanges(text) {
  const out = [];
  for (const token of String(text ?? '').split(/[\s,;]+/)) {
    const match = /^(\d{1,5})(?:-(\d{1,5}))?(?:\/(?:tcp|udp))?$/i.exec(token);
    if (match) out.push([Number(match[1]), Number(match[2] ?? match[1])]);
  }
  return out;
}

function openPorts(host) {
  return new Set(Array.isArray(host?.ports) ? host.ports.map(Number).filter((port) => Number.isInteger(port) && port > 0 && port < 65536) : []);
}

/** La data di scadenza del certificato ("2026-12-31") e fra quanti giorni: null se non c'e'. */
function expiryOf(host, today) {
  const match = /^(\d{4})-(\d{2})-(\d{2})/.exec(String(host?.tls ?? ''));
  if (!match) return null;
  const date = new Date(Number(match[1]), Number(match[2]) - 1, Number(match[3]));
  if (Number.isNaN(date.getTime())) return null;
  const start = new Date(today.getFullYear(), today.getMonth(), today.getDate());
  return { date, days: Math.round((date - start) / DAY) };
}

const dateText = (date) => date.toLocaleDateString(L.locale, { day: 'numeric', month: 'long', year: 'numeric' });

/**
 * Gli avvisi di ogni apparato: Map(id -> [{ rule, level, title, hint, action, muted }]), i rossi
 * prima. hostOf/stateOf come nello store; hosts: tutti gli host della scansione (per i MAC);
 * tree: l'albero di forest() se c'e' gia'.
 */
export function warningsOf(map, { hostOf = () => null, stateOf = () => 'unknown', hosts = [], today = new Date(), tree = null, reportOf = () => null } = {}) {
  const out = new Map();
  const add = (node, warning) => {
    if (!node) return;
    const list = out.get(node.id) ?? [];
    if (list.some((one) => one.rule === warning.rule)) return;
    list.push({ action: null, ...warning, muted: (node.mute ?? []).includes(warning.rule) });
    out.set(node.id, list);
  };

  // ---------------------------------------------------------------- servizi, certificati, esposti
  for (const node of map.nodes) {
    if (node.kind === 'internet') continue;
    const host = node.host ? hostOf(node) : null;
    const open = openPorts(host);
    let outside = [];
    if (node.exposed) {
      const written = exposedRanges(node.expose);
      const reached = (port) => (written.length ? written.some(([from, to]) => port >= from && port <= to) : open.has(port));
      outside = RISKY_OUTSIDE.filter((service) => service.ports.some(reached));
      if (outside.length) {
        add(node, {
          rule: 'exposed-insecure',
          level: 'red',
          title: L.T`Esposto su Internet con ${listText(outside.map((service) => service.name))}`,
          hint: L.T('Da fuori si arriva a servizi pensati per la rete di casa: chiudi queste porte sul router, o raggiungile con una VPN.')
            + (written.length ? '' : L.T(' Sono le porte aperte trovate dalla scansione: scrivi nella scheda quelle esposte per un avviso preciso.')),
        });
      }
      if (/^http:\/\//i.test(node.url ?? '')) {
        add(node, {
          rule: 'public-http',
          level: 'yellow',
          title: L.T('Indirizzo pubblico in http'),
          hint: L.T('Da fuori tutto passa in chiaro, password comprese: pubblicalo in https (un proxy con un certificato).'),
        });
      }
    }
    const plain = INSECURE.filter((service) => service.ports.some((port) => open.has(port)) && !outside.includes(service));
    if (plain.length) {
      add(node, {
        rule: 'insecure',
        level: 'yellow',
        title: plain.length === 1 ? L.T`${plain[0].name} aperto` : L.T`${listText(plain.map((service) => service.name))} aperti`,
        hint: plain.map((service) => service.hint).join(' '),
      });
    }
    if (MANAGED.has(node.kind) && (open.has(80) || open.has(8080)) && !open.has(443) && !open.has(8443)) {
      add(node, {
        rule: 'plain-admin',
        level: 'yellow',
        title: L.T('Gestione solo in http'),
        hint: L.T('La password di amministrazione passa in chiaro: attiva https nelle impostazioni dell\'apparato.'),
      });
    }
    const expiry = expiryOf(host, today);
    if (expiry && expiry.days < 0) {
      add(node, {
        rule: 'cert-expired',
        level: 'red',
        title: L.T`Certificato scaduto il ${dateText(expiry.date)}`,
        hint: L.T('Browser e app non si fidano più di questo indirizzo: rinnova il certificato.'),
      });
    } else if (expiry && expiry.days <= SOON) {
      add(node, {
        rule: 'cert-expiring',
        level: 'yellow',
        title: expiry.days === 0 ? L.T('Il certificato scade oggi') : expiry.days === 1 ? L.T('Il certificato scade domani') : L.T`Il certificato scade fra ${expiry.days} giorni`,
        hint: L.T`Scade il ${dateText(expiry.date)}: rinnovalo, o controlla che il rinnovo automatico funzioni.`,
      });
    }
  }

  // ---------------------------------------------------------------- cavi lenti
  const byId = new Map(map.nodes.map((node) => [node.id, node]));
  const parent = (tree ?? forest(map)).parent;
  for (const link of map.links) {
    const speed = SLOW[link.speed];
    // un cavo automatico dice la velocita' della porta: lo segnala la porta letta, con le sue ragioni
    if (!speed || !WIRED.has(link.kind) || link.auto) continue;
    const a = byId.get(link.a);
    const b = byId.get(link.b);
    if (!a || !b) continue;
    if (NETWORK.has(a.kind) && NETWORK.has(b.kind)) {
      // sull'apparato che sta sotto: e' il suo collegamento verso il resto della rete
      const child = parent.get(a.id) === b.id ? a : b;
      const other = child === a ? b : a;
      add(child, {
        rule: 'slow-uplink',
        level: 'yellow',
        title: L.T`Cavo a ${speed} verso «${nameOf(other)}»`,
        hint: L.T('Fra apparati di rete un cavo porta il traffico di tutti quelli sotto: sotto 1 Gbit/s è un collo di bottiglia. Spesso è un cavo con una coppia rotta, o una porta vecchia.'),
      });
      continue;
    }
    for (const end of [a, b]) {
      if (!GIGABIT.has(end.kind)) continue;
      add(end, {
        rule: 'slow-link',
        level: 'yellow',
        title: L.T`Cavo a ${speed}`,
        hint: L.T('Un computer o un server di oggi va a 1 Gbit/s: di solito è un cavo con una coppia rotta, o una porta impostata a mano.'),
      });
    }
  }

  // ---------------------------------------------------------------- indirizzi
  const byHost = new Map();
  for (const node of map.nodes) {
    const key = hostKey(node.host);
    if (!key || node.kind === 'internet') continue;
    byHost.set(key, [...(byHost.get(key) ?? []), node]);
  }
  for (const same of byHost.values()) {
    if (same.length < 2) continue;
    for (const node of same) {
      add(node, {
        rule: 'same-host',
        level: 'yellow',
        title: L.T`Stesso indirizzo di ${namesText(same.filter((other) => other !== node))}`,
        hint: L.T('Se sono lo stesso apparato tienine uno; se sono due apparati diversi, uno dei due non si raggiunge (un conflitto di indirizzi).'),
      });
    }
  }

  // il MAC che la scansione vede a un altro indirizzo: il DHCP gliene ha dato uno nuovo
  const byMac = new Map();
  for (const host of Array.isArray(hosts) ? hosts : []) {
    const mac = macKey(host?.mac);
    const ip = String(host?.ip ?? '').trim();
    if (!mac || !isIpv4(ip)) continue;
    const seen = byMac.get(mac) ?? new Map();
    seen.set(ip, host);
    byMac.set(mac, seen);
  }
  for (const node of map.nodes) {
    const mac = macKey(node.mac);
    const ip = String(node.host ?? '').trim();
    const seen = mac ? byMac.get(mac) : null;
    // un MAC a piu' indirizzi (un router che risponde per altre reti) non dice niente
    if (!seen || seen.size !== 1 || !isIpv4(ip) || seen.has(ip)) continue;
    const [now, host] = [...seen][0];
    if (host.state !== 'up' || byHost.has(hostKey(now))) continue;
    add(node, {
      rule: 'moved',
      level: 'yellow',
      title: L.T`Ora risponde a ${now}`,
      hint: L.T('La rete vede il suo MAC a un altro indirizzo: il DHCP gliene ha dato uno nuovo. Fissalo con una prenotazione sul router.'),
      action: { label: L.T`Usa ${now}`, patch: { host: now } },
    });
  }

  // ---------------------------------------------------------------- reti
  // telecamere e apparati smart nella stessa rete dei server, quando la rete e' gia' divisa
  // (VLAN o almeno due zone con la loro sottorete): una rete piatta e' una scelta, non un avviso
  const nets = map.zones.map((zone) => ({ zone, net: parseCidr(zone.cidr) })).filter((one) => one.net);
  if (map.vlans?.length || nets.length >= 2) {
    for (const { zone, net } of nets) {
      const inside = map.nodes.filter((node) => isIpv4(node.host) && inCidr(node.host, net) && !node.hide);
      const things = inside.filter((node) => IOT.has(node.kind));
      const trusted = inside.filter((node) => TRUSTED.has(node.kind));
      if (!things.length || !trusted.length) continue;
      for (const node of things) {
        add(node, {
          rule: 'iot-servers',
          level: 'yellow',
          title: L.T`Nella stessa rete di ${namesText(trusted)}`,
          hint: L.T`${zone.name ? L.T`In «${zone.name}» ` : L.T('Qui ')}telecamere e apparati smart, i più facili da violare, arrivano ai server: mettili in una VLAN a parte.`,
        });
      }
    }
  }

  // ---------------------------------------------------------------- letture SNMP: dischi, UPS, porte
  const zeros = zeroBased(map);
  for (const node of map.nodes) {
    if (!node.snmp || !node.host) continue;
    const report = reportOf(node);
    if (!report?.ok) continue;
    storageWarnings(node, report, add);
    if (node.kind === 'ups' && report.ups) upsWarnings(report.ups, (warning) => add(node, warning));
    portWarnings(map, node, report, { byId, zero: zeros.get(node.id) }, (warning) => add(node, warning));
    healthWarnings(report, (warning) => add(node, warning));
    wanWarnings(report, (warning) => add(node, warning));
  }

  for (const list of out.values()) list.sort((a, b) => (a.level === b.level ? 0 : a.level === 'red' ? -1 : 1));
  return out;
}

/** Gli alloggiamenti di piu' dischi in breve: «2, 3 e M.2 1» (le cache interne col loro nome). */
const slotsText = (disks) => listText(disks.map((disk) => (!inBay(disk) ? diskPlace(disk) : String(disk.slot || '?'))));
/** Dov'e' un disco a meta' frase: «nell'alloggiamento 2», «nella cache M.2 1». */
const inPlace = (disk) => (!inBay(disk) ? L.T`nella cache ${diskPlace(disk)}` : L.T`nell'alloggiamento ${disk.slot || '?'}`);

/** Le regole dei dati SMART dei dischi: la regola, il titolo per piu' dischi, il suggerimento. */
const DISK_RULES = [
  ['disk-smart', (n) => L.T`Salute SMART da guardare su ${n} dischi`,
    L.T('Il NAS stima dai dati SMART che il disco sta male: copia subito quello che conta e tieni pronto un disco di ricambio.')],
  ['disk-sectors', (n) => L.T`Settori danneggiati su ${n} dischi`,
    L.T('Il disco ha dovuto spostare dei settori rovinati. Pochi e fermi si tengono d\'occhio; se crescono da una lettura all\'altra il disco si sta guastando: sostituiscilo.')],
  ['disk-hot', (n) => L.T`${n} dischi troppo caldi`,
    L.T('I dischi caldi si guastano prima: controlla le ventole del NAS, la polvere e la temperatura del locale.')],
  ['disk-life', (n) => L.T`${n} SSD quasi consumati`,
    L.T('L\'SSD ha usato quasi tutte le scritture che può fare: sostituiscilo prima che passi in sola lettura.')],
  ['disk-retries', (n) => L.T`Tentativi di lettura su ${n} dischi`,
    L.T('Il NAS ha dovuto riprovare a parlare col disco: spesso è il connettore, il cassetto o l\'alimentazione, non il disco. Rimettilo bene nel cassetto e guarda se smette.')],
];

/** I dischi guasti o da guardare e i volumi degradati o pieni di un NAS (o di un server) letto. */
function storageWarnings(node, report, add) {
  const disks = report.disks ?? [];
  const failed = disks.filter((disk) => disk.state === 'failed');
  if (failed.length) {
    add(node, {
      rule: 'disk-failed',
      level: 'red',
      title: failed.length === 1 ? L.T`Disco guasto ${inPlace(failed[0])}` : L.T`${failed.length} dischi guasti (alloggiamenti ${slotsText(failed)})`,
      hint: L.T('Sostituiscilo appena puoi: con un altro guasto i dati del volume si perdono. Intanto controlla di avere una copia di quello che conta.'),
    });
  }
  // «da controllare» solo per i dischi di cui non si sa il perche': i motivi (SMART, settori...) hanno il loro avviso
  const shaky = disks.filter((disk) => disk.state === 'warning' && diskProblems(disk).every((one) => one.rule === 'disk-warning'));
  if (shaky.length) {
    add(node, {
      rule: 'disk-warning',
      level: 'yellow',
      title: shaky.length === 1 ? L.T`Disco da controllare ${inPlace(shaky[0])}` : L.T`${shaky.length} dischi da controllare (alloggiamenti ${slotsText(shaky)})`,
      hint: L.T('Il NAS vede errori o settori riallocati: guarda lo stato SMART e tieni pronto un disco di ricambio.'),
    });
  }
  // i dati SMART: un avviso per regola, coi dischi che la toccano
  for (const [rule, many, hint] of DISK_RULES) {
    const hit = disks.map((disk) => ({ disk, problem: diskProblems(disk).find((one) => one.rule === rule) })).filter((one) => one.problem);
    if (!hit.length) continue;
    add(node, {
      rule,
      level: hit.some((one) => one.problem.level === 'crit') ? 'red' : 'yellow',
      title: hit.length === 1
        ? `${diskPlace(hit[0].disk)}: ${hit[0].problem.text}`
        : L.T`${many(hit.length)} (alloggiamenti ${slotsText(hit.map((one) => one.disk))})`,
      hint,
    });
  }
  for (const volume of report.volumes ?? []) {
    const name = volume.name ? L.quote(volume.name) : '';
    if (volume.state === 'failed' || volume.state === 'warning') {
      add(node, {
        rule: 'volume-degraded',
        level: volume.state === 'failed' ? 'red' : 'yellow',
        title: volume.state === 'failed' ? L.T`Volume ${name} guasto`.replace('  ', ' ') : L.T`Volume ${name} degradato`.replace('  ', ' '),
        hint: volume.state === 'failed'
          ? L.T('Il volume non è leggibile: non scriverci, sostituisci i dischi guasti e recupera i dati dalla copia.')
          : L.T('Il volume non ha più la sua ridondanza: sostituisci il disco guasto e lascia che si ricostruisca.'),
      });
    }
    const used = volume.bytes > 0 ? (volume.bytes - volume.free) / volume.bytes : 0;
    if (used >= 0.9) {
      add(node, {
        rule: 'volume-full',
        level: used >= 0.97 ? 'red' : 'yellow',
        title: L.T`Volume ${name} pieno al ${Math.floor(used * 100)}%`.replace('  ', ' '),
        hint: L.T('Libera spazio o aggiungi dischi: un volume pieno ferma le copie di sicurezza e i servizi che ci scrivono.'),
      });
    }
  }
}

/** Il nome di una presa: «porta 5», «SFP 1». */
const jackName = (key) => {
  const [kind, n] = key.split(':');
  return kind === 'cage' ? `SFP ${n}` : L.T`porta ${n}`;
};

/** Le prese in breve per un titolo: «5, 7 e SFP 1». */
const jacksText = (keys) => listText(keys.map((key) => (key.startsWith('cage:') ? jackName(key) : key.split(':')[1])));

const capital = (text) => text.charAt(0).toUpperCase() + text.slice(1);

/**
 * Gli altri problemi delle porte (snmp.js portProblems): la regola, il livello, il titolo per una
 * porta (il nome della presa e il testo del problema) e per piu' porte, il suggerimento.
 */
const PORT_RULES = [
  ['port-poe', 'red', (jack) => L.T`PoE in errore sulla ${jack}`, (n) => L.T`PoE in errore su ${n} porte`,
    L.T('La porta non dà corrente: l\'apparato collegato chiede più di quanto può dare, o il cavo è in corto. Prova un altro cavo o un\'altra porta; se capita a tante porte, il budget PoE è finito.')],
  ['port-stp', 'red', (jack) => L.T`Spanning Tree: ${jack} rotta`, (n) => L.T`Spanning Tree: ${n} porte rotte`,
    L.T('Lo Spanning Tree ha messo la porta in errore: di solito un anello (due cavi fra gli stessi switch senza LAG) o una porta d\'accesso che riceve BPDU. Controlla i cavi e la configurazione della porta.')],
  ['port-slow', 'yellow', (jack, text) => `${capital(jack)}: ${text}`, (n) => L.T`${n} porte più lente del previsto`,
    L.T('Una porta che va meno del previsto di solito ha un cavo rovinato (una coppia rotta la ferma a 100 Mbit/s) o un connettore fatto male: cambia il cavo, o guarda le impostazioni di velocità dei due lati.')],
  ['port-discards', 'yellow', (jack, text) => L.T`${capital(text)} sulla ${jack}`, (n) => L.T`Pacchetti scartati su ${n} porte`,
    L.T('Le code della porta si riempiono: il collegamento è al limite (guarda il traffico) o due porte vanno a velocità diverse. Se capita sempre sull\'uplink, serve un collegamento più veloce o un LAG.')],
  ['port-flap', 'yellow', (jack) => L.T`${capital(jack)} caduta e tornata dalla lettura di prima`, (n) => L.T`${n} porte cadute e tornate`,
    L.T('Un collegamento che cade e torna di solito è un cavo o un connettore che fa contatto a tratti, un apparato che si riavvia o il risparmio energetico (EEE) che non va d\'accordo: guarda il cavo e i log dell\'apparato.')],
];

/**
 * Le porte di un apparato letto (snmp.js liveJacks): errori nuovi nella finestra della lettura,
 * half duplex, un cavo della mappa su una porta spenta o disattivata, PoE in errore, Spanning Tree
 * rotto, porte lente, pacchetti scartati, porte cadute e tornate. Contano le prese del pannello e
 * quelle dei cavi che dicono la loro porta.
 */
function portWarnings(map, node, report, { byId, zero }, add) {
  const cables = new Map();
  for (const link of map.links) {
    if (!physical(link)) continue;
    const label = link.a === node.id ? link.pa : link.b === node.id ? link.pb : null;
    const port = label ? portOf(node, label, zero) : null;
    if (port) cables.set(`${port.kind}:${port.n}`, { label, other: byId.get(link.a === node.id ? link.b : link.a), speed: link.speed, auto: link.auto === true });
  }
  const live = liveJacks(report, node, cables);
  if (!live.size) return;
  const window = report.errorWindow || 0;

  const failing = [...live].filter(([, one]) => one.errors);
  if (failing.length) {
    const total = failing.reduce((sum, [, one]) => sum + one.errors, 0);
    const perSecond = window > 0 ? total / window : 0;
    add({
      rule: 'port-errors',
      level: perSecond >= 1 || total >= 100 ? 'red' : 'yellow',
      title: failing.length === 1
        ? L.T`${errorsText(failing[0][1].errors, window)} sulla ${jackName(failing[0][0])}`
        : L.T`Errori su ${failing.length} porte: ${jacksText(failing.map(([key]) => key))}`,
      hint: L.T('Gli errori in entrata (CRC, pacchetti rotti) di solito sono un cavo o un connettore rovinato, una presa sporca o un modulo SFP che non va: cambia il cavo e guarda se smettono. In uscita, spesso è un duplex diverso fra i due capi.'),
    });
  }
  const half = [...live].filter(([, one]) => one.half).map(([key]) => key);
  if (half.length) {
    add({
      rule: 'port-half',
      level: 'yellow',
      title: half.length === 1 ? L.T`${jackName(half[0]).replace(/^p/, 'P')} in half duplex` : L.T`${half.length} porte in half duplex: ${jacksText(half)}`,
      hint: L.T('In half duplex il collegamento rallenta e perde pacchetti: di solito un lato è impostato a mano e l\'altro in automatico, o il cavo ha una coppia rotta. Metti tutti e due i lati in automatico.'),
    });
  }
  for (const [rule, level, one, many, hint] of PORT_RULES) {
    const hit = [...live].map(([key, entry]) => [key, entry.problems.find((problem) => problem.rule === rule && problem.level !== 'info')]).filter(([, problem]) => problem);
    if (!hit.length) continue;
    add({
      rule,
      level,
      title: hit.length === 1 ? one(jackName(hit[0][0]), hit[0][1].text) : `${many(hit.length)}: ${jacksText(hit.map(([key]) => key))}`,
      hint,
    });
  }
  const otherName = (key) => {
    const other = cables.get(key)?.other;
    return other?.name || KIND[other?.kind]?.label || L.T('un apparato');
  };
  for (const [state, rule, said, hint] of [
    ['down', 'port-down', L.T('spenta'), L.T('Il cavo è staccato, l\'apparato dall\'altra parte è spento, o sulla mappa il cavo è sulla porta sbagliata.')],
    ['disabled', 'port-disabled', L.T('disattivata'), L.T('La porta è spenta nella configurazione dell\'apparato: riaccendila, o togli il cavo dalla mappa se non serve più.')],
  ]) {
    const keys = [...live].filter(([key, one]) => one.state === state && cables.has(key)).map(([key]) => key);
    if (!keys.length) continue;
    add({
      rule,
      level: 'yellow',
      title: keys.length === 1
        ? L.T`${jackName(keys[0]).replace(/^p/, 'P')} ${said}, ma sulla mappa c'è il cavo per «${otherName(keys[0])}»`
        : L.T`${keys.length} porte ${state === 'down' ? L.T('spente') : L.T('disattivate')} con un cavo sulla mappa: ${jacksText(keys)}`,
      hint,
    });
  }
}

/** Un UPS letto: a batteria, batteria scarica o da sostituire, sovraccarico, prova fallita, allarmi. */
function upsWarnings(ups, add) {
  const low = (ups.charge != null && ups.charge < 20) || ups.battery === 'low' || ups.battery === 'depleted';
  if (ups.onBattery) {
    add({
      rule: 'ups-battery',
      level: 'red',
      title: L.T`A batteria${ups.minutes != null ? L.T`: ${ups.minutes} min di autonomia` : ''}`,
      hint: L.T('Manca la corrente: se non torna presto, spegni con calma gli apparati che non servono, prima che lo faccia la batteria.'),
    });
  }
  if (low) {
    add({
      rule: 'ups-low',
      level: 'red',
      title: ups.battery === 'depleted' ? L.T('Batteria esaurita') : L.T`Batteria scarica${ups.charge != null ? ` (${ups.charge}%)` : ''}`,
      hint: ups.onBattery ? L.T('Fra poco l\'UPS si spegne e con lui gli apparati attaccati.') : L.T('Finché non si ricarica, a un\'interruzione l\'UPS regge poco.'),
    });
  }
  if (ups.replace || ups.battery === 'fault' || ups.battery === 'absent') {
    add({
      rule: 'ups-replace',
      level: ups.battery === 'absent' ? 'red' : 'yellow',
      title: ups.battery === 'absent' ? L.T('Batteria mancante') : ups.battery === 'fault' && !ups.replace ? L.T('Batteria guasta') : L.T('Batteria da sostituire'),
      hint: L.T('L\'UPS dice che la batteria non tiene più la carica: alla prossima interruzione potrebbe spegnersi subito.'),
    });
  }
  if (ups.load != null && ups.load >= 85) {
    add({
      rule: 'ups-load',
      level: ups.load >= 100 ? 'red' : 'yellow',
      title: L.T`Carico al ${ups.load}%`,
      hint: L.T('Con questo carico l\'autonomia è breve e l\'UPS può staccare l\'uscita: sposta qualche apparato su un\'altra presa.'),
    });
  }
  if (ups.test === 'failed') {
    add({
      rule: 'ups-test',
      level: 'yellow',
      title: L.T('L\'ultima prova della batteria è fallita'),
      hint: L.T('Rifai la prova dal pannello dell\'UPS; se fallisce ancora, la batteria va cambiata.'),
    });
  }
  const said = new Set([L.T('Batteria da sostituire'), L.T('Batteria scarica'), L.T('Batteria esaurita'), L.T('Sovraccarico'), L.T('Prova della batteria fallita')]);
  const alarms = (ups.alarms ?? []).filter((alarm) => !said.has(alarm));
  if (alarms.length) {
    add({
      rule: 'ups-alarm',
      level: 'yellow',
      title: alarms.length === 1 ? alarms[0] : L.T`${alarms.length} allarmi: ${listText(alarms)}`,
      hint: L.T('Lo dice l\'UPS: guarda il suo pannello o la sua pagina di gestione.'),
    });
  }
}

/** I suggerimenti degli avvisi della salute (snmp.js healthProblems), per regola. */
const HEALTH_HINTS = {
  'health-cpu': L.T('Il processore è sotto sforzo: guarda cosa lo occupa (tanto traffico verso l\'apparato stesso, un anello, troppe regole o servizi). Se resta così, l\'apparato risponde lento e perde pacchetti.'),
  'health-memory': L.T('Con la memoria quasi piena l\'apparato rallenta o si riavvia da solo: guarda i servizi che ne usano tanta, e se c\'è un firmware più nuovo.'),
  'health-temperature': L.T('Fa troppo caldo: controlla che le prese d\'aria siano libere, che le ventole girino e che il locale sia fresco. Col caldo l\'apparato rallenta e invecchia prima.'),
  'health-fan': L.T('Una ventola ferma o guasta fa scaldare l\'apparato: puliscila o sostituiscila presto.'),
  'health-power': L.T('Un alimentatore guasto o senza corrente: se l\'apparato ne ha due va sull\'altro, ma non ha più riserva. Controlla il cavo e la presa, poi sostituiscilo.'),
  'health-sensor': L.T('Lo dice l\'apparato: guarda la sua pagina di gestione.'),
  'health-poe': L.T('Le porte PoE alimentano telefoni, telecamere e access point: senza budget l\'ultimo collegato non si accende, o lo switch spegne le porte meno importanti.'),
  'health-stp': L.T('La topologia cambia spesso: una porta che cade e torna, un anello, o un apparato che manda BPDU. A ogni cambio le tabelle MAC si svuotano e per qualche secondo la rete va a scatti.'),
  'health-reboot': L.T('Se nessuno l\'ha riavviato, guarda l\'alimentazione (c\'è un UPS?), la temperatura e i log: un apparato che si riavvia da solo sta male.'),
};

/**
 * La salute di un apparato letto (snmp.js healthProblems): un avviso per regola; piu' sensori
 * sulla stessa regola (due temperature alte) in un avviso solo, col livello del peggiore.
 */
function healthWarnings(report, add) {
  const byRule = new Map();
  for (const problem of healthProblems(report)) {
    if (!byRule.has(problem.rule)) byRule.set(problem.rule, []);
    byRule.get(problem.rule).push(problem);
  }
  for (const [rule, list] of byRule) {
    add({
      rule,
      level: list.some((one) => one.level === 'crit') ? 'red' : 'yellow',
      title: list.length === 1 ? list[0].text : list.map((one) => one.text).join(' · '),
      hint: HEALTH_HINTS[rule] ?? HEALTH_HINTS['health-sensor'],
    });
  }
}

/** I suggerimenti degli avvisi delle linee Internet (snmp.js wanProblems), per regola. */
const WAN_HINTS = {
  'wan-down': L.T('La linea non ha collegamento: controlla che il modem (o l\'ONT della fibra) sia acceso e il cavo fino alla porta WAN. Se il modem è a posto, il guasto è dell\'operatore.'),
  'wan-backup': L.T('La linea di scorta non ha collegamento: se cade quella principale, la rete resta senza Internet. Controlla il suo modem e il cavo.'),
  'wan-poor': L.T('La console vede la linea perdere pacchetti o rispondere lenta. Riavvia il modem, controlla il cavo e, in fibra, la spia del segnale; se continua, chiama l\'operatore con questi dati (li mette negli appunti «Copia diagnostica»).'),
};

/** Le linee Internet di un router letto (snmp.js wanProblems): un avviso per regola; due linee scarse in uno. */
function wanWarnings(report, add) {
  const byRule = new Map();
  for (const problem of wanProblems(report)) {
    if (!byRule.has(problem.rule)) byRule.set(problem.rule, []);
    byRule.get(problem.rule).push(problem);
  }
  for (const [rule, list] of byRule) {
    add({
      rule,
      level: list.some((one) => one.level === 'crit') ? 'red' : 'yellow',
      title: list.map((one) => one.short).join(' · '),
      hint: WAN_HINTS[rule],
    });
  }
}

/** Il segno di una scheda: il livello piu' alto fra gli avvisi che contano, quanti sono e i titoli. */
export function markOf(list) {
  const live = (list ?? []).filter((one) => !one.muted);
  if (!live.length) return null;
  return {
    level: live.some((one) => one.level === 'red') ? 'red' : 'yellow',
    count: live.length,
    text: live.map((one) => one.title).join('\n'),
  };
}

/** Quanti avvisi contano sulla mappa (rossi e gialli), tolti gli ignorati e gli apparati fuori. */
export function countOf(warnings, skip = new Set()) {
  let red = 0;
  let yellow = 0;
  for (const [id, list] of warnings) {
    if (skip.has(id)) continue;
    for (const one of list) {
      if (one.muted) continue;
      if (one.level === 'red') red++;
      else yellow++;
    }
  }
  return { red, yellow, total: red + yellow };
}
