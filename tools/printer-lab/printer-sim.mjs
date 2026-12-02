#!/usr/bin/env node
// Printer simulator for the ALKAROS raw ESC/POS path (TCP 9100).
// Usage: node tools/printer-lab/printer-sim.mjs [--port 9100] [--host 0.0.0.0] [--http 9101] [--fault none|offline|paper-out|cover-open|error] [--out dir]
// Dependency-free. Byte layouts follow src/Modules/Kitchen/PrintQueue (TcpEscPosPrinterTransport, EscPosEncoding,
// EscPosTicketFormatter, CashDrawerKick); they are pinned by escpos-fixtures.json and PrinterLabFixtureTests.
import { createServer } from 'node:net';
import { createServer as createHttpServer } from 'node:http';
import { appendFileSync, createWriteStream, mkdirSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

export const ESC_POS = Object.freeze({
  INIT: [0x1b, 0x40],
  TABLE_857: [0x1b, 0x74, 13],
  CUT: [0x1d, 0x56, 0x42, 0x03],
  DRAWER_PULSE: [0x1b, 0x70, 0x00, 0x19, 0xfa],
  status: (n) => [0x10, 0x04, n],
});

// Code page 857 bytes 0x80-0xFF, as Unicode code points (Windows cp857 mapping).
// Private-use values mark bytes that cp857 leaves undefined; they decode as "?".
const CP857_HIGH = [
  0x00c7, 0x00fc, 0x00e9, 0x00e2, 0x00e4, 0x00e0, 0x00e5, 0x00e7, 0x00ea, 0x00eb, 0x00e8, 0x00ef, 0x00ee, 0x0131, 0x00c4, 0x00c5,
  0x00c9, 0x00e6, 0x00c6, 0x00f4, 0x00f6, 0x00f2, 0x00fb, 0x00f9, 0x0130, 0x00d6, 0x00dc, 0x00f8, 0x00a3, 0x00d8, 0x015e, 0x015f,
  0x00e1, 0x00ed, 0x00f3, 0x00fa, 0x00f1, 0x00d1, 0x011e, 0x011f, 0x00bf, 0x00ae, 0x00ac, 0x00bd, 0x00bc, 0x00a1, 0x00ab, 0x00bb,
  0x2591, 0x2592, 0x2593, 0x2502, 0x2524, 0x00c1, 0x00c2, 0x00c0, 0x00a9, 0x2563, 0x2551, 0x2557, 0x255d, 0x00a2, 0x00a5, 0x2510,
  0x2514, 0x2534, 0x252c, 0x251c, 0x2500, 0x253c, 0x00e3, 0x00c3, 0x255a, 0x2554, 0x2569, 0x2566, 0x2560, 0x2550, 0x256c, 0x00a4,
  0x00ba, 0x00aa, 0x00ca, 0x00cb, 0x00c8, 0xf8bb, 0x00cd, 0x00ce, 0x00cf, 0x2518, 0x250c, 0x2588, 0x2584, 0x00a6, 0x00cc, 0x2580,
  0x00d3, 0x00df, 0x00d4, 0x00d2, 0x00f5, 0x00d5, 0x00b5, 0xf8bc, 0x00d7, 0x00da, 0x00db, 0x00d9, 0x00ec, 0x00ff, 0x00af, 0x00b4,
  0x00ad, 0x00b1, 0xf8bd, 0x00be, 0x00b6, 0x00a7, 0x00f7, 0x00b8, 0x00b0, 0x00a8, 0x00b7, 0x00b9, 0x00b3, 0x00b2, 0x25a0, 0x00a0,
];

const isPrivateUse = (cp) => cp >= 0xf800 && cp <= 0xf8ff;
const CP857_HIGH_CHARS = CP857_HIGH.map((cp) => (isPrivateUse(cp) ? '?' : String.fromCodePoint(cp)));
const CP857_ENCODE = new Map(
  CP857_HIGH.flatMap((cp, index) => (isPrivateUse(cp) ? [] : [[String.fromCodePoint(cp), 0x80 + index]])),
);

// The product folds only these twelve letters for the Ascii profile (EscPosEncoding.Fold).
const ASCII_FOLD = new Map([...'ÇçĞğİıÖöŞşÜü'].map((letter, index) => [letter, 'CcGgIiOoSsUu'[index]]));

const STATUS_BASE = 0x12; // DLE EOT answers always carry bits 1 and 4
const STATUS_CAUSE = { none: 0, offline: 0, 'paper-out': 0x20, 'cover-open': 0x04, error: 0x40 };
export const FAULTS = Object.keys(STATUS_CAUSE);

// Parameter counts (bytes after ESC/GS) for commands whose output is only formatting.
const ESC_ONE_PARAM = new Set([0x61, 0x45, 0x64, 0x2d, 0x33, 0x4a, 0x21]); // a E d - 3 J !
const GS_ONE_PARAM = new Set([0x21, 0x42]); // GS ! GS B
const CUT_MODES = new Set([0, 1, 48, 49, 65, 66]);

const hex2 = (value) => `0x${value.toString(16).toUpperCase().padStart(2, '0')}`;
const statusByte = (fault, n) => {
  if (n === 1) return fault === 'none' ? STATUS_BASE : STATUS_BASE | 0x08;
  if (n === 2) return STATUS_BASE | STATUS_CAUSE[fault];
  return STATUS_BASE;
};

function tableMessage(command, n) {
  const known = command === 'ESC t' ? [13, 37] : [12];
  const label = known.includes(n) ? 'Türkçe 857' : '857 dışı, çözüm 857 ile yapıldı';
  return `KOD SAYFASI SEÇİLDİ: ${command} ${n} (${label})`;
}

/**
 * Incremental ESC/POS decoder. push() takes the next TCP chunk and returns the events it completes
 * plus the status replies to send back on the socket. An incomplete command waits for the next chunk.
 */
export class EscPosDecoder {
  #fault;
  #pending = [];

  constructor({ fault = 'none' } = {}) {
    this.#fault = fault;
  }

  push(chunk) {
    const data = [...this.#pending, ...chunk];
    const events = [];
    const replies = [];
    let text = '';
    const flush = () => {
      if (text) events.push({ type: 'text', text });
      text = '';
    };
    const emit = (code, message) => {
      flush();
      events.push({ type: 'event', code, message });
    };
    const unknown = (bytes) => emit('UNKNOWN', `BİLİNMEYEN KOMUT ${bytes.map(hex2).join(' ')}`);

    let i = 0;
    const has = (count) => i + count <= data.length;
    while (i < data.length) {
      const b = data[i];
      if (b === 0x1b) {
        if (!has(2)) break;
        const c = data[i + 1];
        if (c === 0x40) {
          emit('INIT', 'YAZICI BAŞLATILDI (ESC @)');
          i += 2;
        } else if (c === 0x74) {
          if (!has(3)) break;
          emit('TABLE', tableMessage('ESC t', data[i + 2]));
          i += 3;
        } else if (c === 0x1d) {
          if (!has(4)) break;
          if (data[i + 2] !== 0x74) {
            unknown([b, c]);
            i += 2;
            continue;
          }
          emit('TABLE', tableMessage('ESC GS t', data[i + 3]));
          i += 4;
        } else if (c === 0x70) {
          if (!has(5)) break;
          const [pin, onTime, offTime] = [data[i + 2], data[i + 3], data[i + 4]];
          emit('DRAWER', `ÇEKMECE AÇILDI (ESC p, pin ${pin}, açık ${onTime * 2} ms, kapalı ${offTime * 2} ms)`);
          i += 5;
        } else if (ESC_ONE_PARAM.has(c)) {
          if (!has(3)) break;
          i += 3;
        } else if (c === 0x32) {
          i += 2;
        } else {
          unknown([b, c]);
          i += 2;
        }
      } else if (b === 0x1d) {
        if (!has(2)) break;
        const c = data[i + 1];
        if (c === 0x56) {
          if (!has(3)) break;
          const mode = data[i + 2];
          const size = mode === 65 || mode === 66 ? 4 : 3;
          if (!has(size)) break;
          if (CUT_MODES.has(mode)) emit('CUT', `KAĞIT KESİLDİ (GS V ${mode})`);
          else unknown([b, c, mode]);
          i += size;
        } else if (GS_ONE_PARAM.has(c)) {
          if (!has(3)) break;
          i += 3;
        } else {
          unknown([b, c]);
          i += 2;
        }
      } else if (b === 0x10) {
        if (!has(2)) break;
        if (data[i + 1] !== 0x04) {
          unknown([b]);
          i += 1;
          continue;
        }
        if (!has(3)) break;
        const n = data[i + 2];
        const answer = statusByte(this.#fault, n);
        replies.push(answer);
        emit('STATUS', `DURUM SORGUSU n=${n}: yanıt ${hex2(answer)}`);
        i += 3;
      } else {
        if (b === 0x0a) text += '\n';
        else if (b === 0x09) text += '\t';
        else if (b >= 0x20) text += b < 0x80 ? String.fromCharCode(b) : CP857_HIGH_CHARS[b - 0x80];
        i += 1; // CR and other control bytes carry no text
      }
    }
    flush();
    this.#pending = data.slice(i);
    return { events, replies };
  }
}

/** Ticket text to code page 857 bytes; characters outside the code page become "?" as in the product. */
export function encodeCp857(text) {
  return Array.from(text.replaceAll('₺', 'TL'), (char) => {
    const code = char.codePointAt(0);
    if (code < 0x80) return code;
    return CP857_ENCODE.get(char) ?? 0x3f;
  });
}

export function decodeCp857(bytes) {
  return Array.from(bytes, (b) => (b < 0x80 ? String.fromCharCode(b) : CP857_HIGH_CHARS[b - 0x80])).join('');
}

/** The Ascii profile text: the twelve Turkish letters folded, other non-ASCII characters become "?". */
export function encodeAscii(text) {
  return Array.from(text.replaceAll('₺', 'TL'), (char) => ASCII_FOLD.get(char) ?? (char.codePointAt(0) < 0x80 ? char : '?')).join('');
}

const defaultOutDir = join(dirname(fileURLToPath(import.meta.url)), 'out');
const escapeHtml = (value) => value.replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c]);

/**
 * Starts the TCP printer and the status page. port 0 or httpPort 0 picks a free port (tests use this).
 * log receives one Turkish line per event and per text line.
 */
export async function createPrinterSim({
  port = 9100,
  httpPort = 9101,
  host = '0.0.0.0',
  fault = 'none',
  outDir = defaultOutDir,
  log = () => {},
} = {}) {
  if (!FAULTS.includes(fault)) {
    throw new Error(`Bilinmeyen --fault değeri "${fault}". Geçerli değerler: ${FAULTS.join(', ')}.`);
  }
  mkdirSync(join(outDir, 'raw'), { recursive: true });
  const eventsLog = join(outDir, 'events.log');
  const state = { fault, drawerCount: 0, drawerLastAt: null, cutCount: 0, receipts: [], events: [] };
  const sockets = new Set();
  let connections = 0;

  const record = (message) => {
    const line = `${new Date().toISOString()} ${message}`;
    appendFileSync(eventsLog, `${line}\n`);
    state.events.push(line);
    state.events.splice(0, Math.max(0, state.events.length - 50));
    log(message);
  };

  const tcp = createServer((socket) => {
    const id = ++connections;
    sockets.add(socket);
    const raw = createWriteStream(join(outDir, 'raw', `${new Date().toISOString().replace(/[:.]/g, '-')}-${id}.bin`));
    const decoder = new EscPosDecoder({ fault });
    let current = '';
    const keepReceipt = (cut) => {
      if (current.trim() === '') return;
      state.receipts.push({ at: new Date().toISOString(), text: current, cut });
      state.receipts.splice(0, Math.max(0, state.receipts.length - 20));
      current = '';
    };
    record(`BAĞLANTI AÇILDI (#${id}) ${socket.remoteAddress}`);

    socket.on('data', (chunk) => {
      raw.write(chunk);
      const { events, replies } = decoder.push(chunk);
      for (const answer of replies) socket.write(Buffer.from([answer]));
      for (const event of events) {
        if (event.type === 'text') {
          current += event.text;
          for (const line of event.text.split('\n').filter((l) => l.trim() !== '')) log(`  | ${line}`);
          continue;
        }
        if (event.code === 'INIT') keepReceipt(false);
        if (event.code === 'CUT') {
          state.cutCount += 1;
          keepReceipt(true);
        }
        if (event.code === 'DRAWER') {
          state.drawerCount += 1;
          state.drawerLastAt = new Date().toISOString();
        }
        record(event.message);
      }
    });
    socket.on('error', (error) => record(`BAĞLANTI HATASI (#${id}): ${error.message}`));
    socket.on('close', () => {
      keepReceipt(false);
      sockets.delete(socket);
      raw.end();
    });
  });

  const http = createHttpServer((req, res) => {
    const { pathname } = new URL(req.url, 'http://localhost');
    if (pathname === '/state.json') {
      res.writeHead(200, { 'content-type': 'application/json; charset=utf-8' });
      res.end(JSON.stringify(state));
      return;
    }
    if (pathname !== '/') {
      res.writeHead(404, { 'content-type': 'text/plain; charset=utf-8' });
      res.end('Bulunamadı');
      return;
    }
    const receipts = state.receipts
      .slice()
      .reverse()
      .map((r) => `<h3>${escapeHtml(r.at)} ${r.cut ? '(kesildi)' : '(kesilmedi)'}</h3><pre>${escapeHtml(r.text)}</pre>`)
      .join('');
    res.writeHead(200, { 'content-type': 'text/html; charset=utf-8' });
    res.end(`<!doctype html><html lang="tr"><meta charset="utf-8"><title>Yazıcı simülatörü</title>
<h1>Yazıcı simülatörü</h1>
<p>Arıza bayrağı: ${escapeHtml(state.fault)}</p>
<p>Son çekmece darbesi: ${escapeHtml(state.drawerLastAt ?? 'yok')} (toplam ${state.drawerCount})</p>
<p>Kesme sayısı: ${state.cutCount}</p>
<h2>Son fişler</h2>${receipts || '<p>Henüz fiş yok.</p>'}`);
  });

  await new Promise((resolve, reject) => {
    tcp.once('error', reject);
    tcp.listen(port, host, resolve);
  });
  await new Promise((resolve, reject) => {
    http.once('error', reject);
    http.listen(httpPort, '127.0.0.1', resolve);
  });

  return {
    port: tcp.address().port,
    httpPort: http.address().port,
    async close() {
      for (const socket of sockets) socket.destroy();
      http.closeAllConnections();
      await Promise.all([new Promise((resolve) => tcp.close(resolve)), new Promise((resolve) => http.close(resolve))]);
    },
  };
}

function parseArgs(argv) {
  const options = { port: 9100, httpPort: 9101, host: '0.0.0.0', fault: 'none', outDir: defaultOutDir };
  const names = { '--port': 'port', '--http': 'httpPort', '--host': 'host', '--fault': 'fault', '--out': 'outDir' };
  for (let i = 0; i < argv.length; i += 2) {
    const key = names[argv[i]];
    if (!key || argv[i + 1] === undefined) throw new Error(`Bilinmeyen veya değersiz seçenek: ${argv[i]}`);
    options[key] = key === 'port' || key === 'httpPort' ? Number(argv[i + 1]) : argv[i + 1];
  }
  return options;
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  const options = parseArgs(process.argv.slice(2));
  const sim = await createPrinterSim({ ...options, log: (line) => console.log(line) });
  console.log(`Yazıcı simülatörü dinliyor: TCP ${options.host}:${sim.port}, durum sayfası http://127.0.0.1:${sim.httpPort}/ (arıza: ${options.fault}).`);
  console.log(`Ham baytlar ve olay kaydı: ${options.outDir}`);
  const stop = async () => {
    await sim.close();
    process.exit(0);
  };
  process.on('SIGINT', stop);
  process.on('SIGTERM', stop);
}
