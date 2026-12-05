// Gli avvisi sulle schede (come in Omini): quello che la mappa e la scansione dicono che merita
// un'occhiata. Ognuno ha un livello (rosso: da sistemare; giallo: da guardare), il motivo e un
// suggerimento su cosa fare. Sono funzioni pure della mappa e degli host della scansione: si
// ricalcolano a ogni disegno e nessuno li scrive. Uno che non interessa si ignora dalla scheda
// (in modifica): resta scritto nell'apparato (node.mute) e non conta piu'.

import { KIND, isIpv4, inCidr, parseCidr, hostKey } from './model.js';
import { forest } from './layout.js';

/** I servizi che mandano le password in chiaro, trovati aperti dalla scansione. */
const INSECURE = [
  { name: 'Telnet', ports: [23], hint: 'Telnet manda le password in chiaro: usa SSH e spegnilo.' },
  { name: 'FTP', ports: [21], hint: 'FTP manda le password in chiaro: meglio SFTP.' },
  { name: 'rsh/rlogin', ports: [512, 513, 514], hint: 'rsh e rlogin non sono cifrati: usa SSH.' },
  { name: 'VNC', ports: [5900, 5901], hint: 'VNC spesso non è cifrato: usalo solo dentro una VPN o un tunnel SSH.' },
];

/** Quello che non dovrebbe mai arrivare da Internet: i servizi in chiaro e quelli piu' attaccati. */
const RISKY_OUTSIDE = [
  ...INSECURE,
  { name: 'desktop remoto (RDP)', ports: [3389] },
  { name: 'condivisioni (SMB)', ports: [139, 445] },
  { name: 'un database', ports: [1433, 3306, 5432, 6379, 9200, 27017] },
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

const nameOf = (node) => node.name || KIND[node.kind]?.label || 'Apparato';
const macKey = (value) => {
  const hex = String(value ?? '').toLowerCase().replace(/[^0-9a-f]/g, '');
  return hex.length === 12 && !/^(0{12}|f{12})$/.test(hex) ? hex : '';
};

function listText(items) {
  if (items.length <= 1) return items[0] ?? '';
  return `${items.slice(0, -1).join(', ')} e ${items[items.length - 1]}`;
}

/** I nomi di altri apparati in breve: «NAS», «NAS e Proxmox», «NAS, Proxmox e altri 3». */
function namesText(nodes, most = 2) {
  const names = nodes.slice(0, most).map((node) => `«${nameOf(node)}»`);
  const rest = nodes.length - names.length;
  return rest > 0 ? `${names.join(', ')} e ${rest === 1 ? 'un altro' : `altri ${rest}`}` : listText(names);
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

const dateText = (date) => date.toLocaleDateString('it-IT', { day: 'numeric', month: 'long', year: 'numeric' });

/**
 * Gli avvisi di ogni apparato: Map(id -> [{ rule, level, title, hint, action, muted }]), i rossi
 * prima. hostOf/stateOf come nello store; hosts: tutti gli host della scansione (per i MAC);
 * tree: l'albero di forest() se c'e' gia'.
 */
export function warningsOf(map, { hostOf = () => null, stateOf = () => 'unknown', hosts = [], today = new Date(), tree = null } = {}) {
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
          title: `Esposto su Internet con ${listText(outside.map((service) => service.name))}`,
          hint: 'Da fuori si arriva a servizi pensati per la rete di casa: chiudi queste porte sul router, o raggiungile con una VPN.'
            + (written.length ? '' : ' Sono le porte aperte trovate dalla scansione: scrivi nella scheda quelle esposte per un avviso preciso.'),
        });
      }
      if (/^http:\/\//i.test(node.url ?? '')) {
        add(node, {
          rule: 'public-http',
          level: 'yellow',
          title: 'Indirizzo pubblico in http',
          hint: 'Da fuori tutto passa in chiaro, password comprese: pubblicalo in https (un proxy con un certificato).',
        });
      }
    }
    const plain = INSECURE.filter((service) => service.ports.some((port) => open.has(port)) && !outside.includes(service));
    if (plain.length) {
      add(node, {
        rule: 'insecure',
        level: 'yellow',
        title: `${listText(plain.map((service) => service.name))} apert${plain.length === 1 ? 'o' : 'i'}`,
        hint: plain.map((service) => service.hint).join(' '),
      });
    }
    if (MANAGED.has(node.kind) && (open.has(80) || open.has(8080)) && !open.has(443) && !open.has(8443)) {
      add(node, {
        rule: 'plain-admin',
        level: 'yellow',
        title: 'Gestione solo in http',
        hint: 'La password di amministrazione passa in chiaro: attiva https nelle impostazioni dell\'apparato.',
      });
    }
    const expiry = expiryOf(host, today);
    if (expiry && expiry.days < 0) {
      add(node, {
        rule: 'cert-expired',
        level: 'red',
        title: `Certificato scaduto il ${dateText(expiry.date)}`,
        hint: 'Browser e app non si fidano più di questo indirizzo: rinnova il certificato.',
      });
    } else if (expiry && expiry.days <= SOON) {
      add(node, {
        rule: 'cert-expiring',
        level: 'yellow',
        title: expiry.days === 0 ? 'Il certificato scade oggi' : expiry.days === 1 ? 'Il certificato scade domani' : `Il certificato scade fra ${expiry.days} giorni`,
        hint: `Scade il ${dateText(expiry.date)}: rinnovalo, o controlla che il rinnovo automatico funzioni.`,
      });
    }
  }

  // ---------------------------------------------------------------- cavi lenti
  const byId = new Map(map.nodes.map((node) => [node.id, node]));
  const parent = (tree ?? forest(map)).parent;
  for (const link of map.links) {
    const speed = SLOW[link.speed];
    if (!speed || !WIRED.has(link.kind)) continue;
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
        title: `Cavo a ${speed} verso «${nameOf(other)}»`,
        hint: 'Fra apparati di rete un cavo porta il traffico di tutti quelli sotto: sotto 1 Gbit/s è un collo di bottiglia. Spesso è un cavo con una coppia rotta, o una porta vecchia.',
      });
      continue;
    }
    for (const end of [a, b]) {
      if (!GIGABIT.has(end.kind)) continue;
      add(end, {
        rule: 'slow-link',
        level: 'yellow',
        title: `Cavo a ${speed}`,
        hint: 'Un computer o un server di oggi va a 1 Gbit/s: di solito è un cavo con una coppia rotta, o una porta impostata a mano.',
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
        title: `Stesso indirizzo di ${namesText(same.filter((other) => other !== node))}`,
        hint: 'Se sono lo stesso apparato tienine uno; se sono due apparati diversi, uno dei due non si raggiunge (un conflitto di indirizzi).',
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
      title: `Ora risponde a ${now}`,
      hint: 'La rete vede il suo MAC a un altro indirizzo: il DHCP gliene ha dato uno nuovo. Fissalo con una prenotazione sul router.',
      action: { label: `Usa ${now}`, patch: { host: now } },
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
          title: `Nella stessa rete di ${namesText(trusted)}`,
          hint: `${zone.name ? `In «${zone.name}» ` : 'Qui '}telecamere e apparati smart, i più facili da violare, arrivano ai server: mettili in una VLAN a parte.`,
        });
      }
    }
  }

  for (const list of out.values()) list.sort((a, b) => (a.level === b.level ? 0 : a.level === 'red' ? -1 : 1));
  return out;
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
