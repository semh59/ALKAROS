#!/usr/bin/env node
// Five-step check for a real receipt printer over raw TCP (port 9100), in Turkish.
// Usage: node tools/printer-lab/printer-check.mjs <host>:<port> [--drawer] [--profile ascii|cp857]
import net from 'node:net';
import { pathToFileURL } from 'node:url';
import { ESC_POS, encodeAscii, encodeCp857 } from './printer-sim.mjs';

// Formatting commands used only by the test receipt. The same bytes are defined in EscPosTicketFormatter, but the
// product does not send them yet; this check only shows whether the printer accepts them. Not in the fixture file.
const FORMAT = Object.freeze({
  BOLD_ON: [0x1b, 0x45, 0x01],
  BOLD_OFF: [0x1b, 0x45, 0x00],
  DOUBLE_ON: [0x1d, 0x21, 0x11],
  NORMAL: [0x1d, 0x21, 0x00],
});

const CONNECT_TIMEOUT_MS = 5000;
const STATUS_TIMEOUT_MS = 500;
const STEP_COUNT = 5;
const PROFILES = ['cp857', 'ascii'];

const hex = (bytes) => Buffer.from(bytes).toString('hex').toUpperCase().replace(/(..)/g, '0x$1 ').trim();

function openSocket(host, port) {
  return new Promise((resolve, reject) => {
    const socket = net.createConnection({ host, port });
    socket.inbox = [];
    socket.waiter = null;
    socket.on('data', (chunk) => {
      socket.inbox.push(...chunk);
      socket.waiter?.();
    });
    const timer = setTimeout(() => {
      socket.destroy();
      reject(Object.assign(new Error('zaman aşımı'), { code: 'ETIMEDOUT' }));
    }, CONNECT_TIMEOUT_MS);
    socket.once('connect', () => {
      clearTimeout(timer);
      resolve(socket);
    });
    socket.once('error', (error) => {
      clearTimeout(timer);
      reject(error);
    });
  });
}

// Returns the next received byte, or null when the printer does not answer within the limit.
function nextByte(socket, timeoutMs) {
  return new Promise((resolve) => {
    if (socket.inbox.length > 0) return resolve(socket.inbox.shift());
    const timer = setTimeout(() => {
      socket.waiter = null;
      resolve(null);
    }, timeoutMs);
    socket.waiter = () => {
      if (socket.inbox.length === 0) return;
      clearTimeout(timer);
      socket.waiter = null;
      resolve(socket.inbox.shift());
    };
  });
}

function writeAll(socket, bytes) {
  return new Promise((resolve, reject) => {
    socket.write(Buffer.from(bytes), (error) => (error ? reject(error) : resolve()));
  });
}

function testReceipt(profile) {
  const lines = [
    [...FORMAT.DOUBLE_ON, ...encodeLine('TEST FISI', profile), ...FORMAT.NORMAL],
    encodeLine('ÇĞİÖŞÜ çğıöşü', profile),
    encodeLine('İ ve ı ayrımı: İSTANBUL ıspanak', profile),
    [...FORMAT.BOLD_ON, ...encodeLine('KALIN: bu satır kalın olmalı', profile), ...FORMAT.BOLD_OFF],
    encodeLine('TL testi: 40,00 TL', profile),
    encodeLine('0123456789'.repeat(4) + '01', profile),
    encodeLine('Beklenen: harfler, çizgi, kalın, kesme.', profile),
  ];
  const bytes = [...ESC_POS.INIT];
  if (profile === 'cp857') bytes.push(...ESC_POS.TABLE_857);
  for (const line of lines) bytes.push(...line, 0x0a);
  bytes.push(0x0a, 0x0a, 0x0a, ...ESC_POS.CUT);
  return bytes;
}

function encodeLine(text, profile) {
  return profile === 'cp857' ? encodeCp857(text) : [...Buffer.from(encodeAscii(text), 'ascii')];
}

async function checkConnection(host, port) {
  const started = Date.now();
  try {
    (await openSocket(host, port)).destroy();
    return { ok: true, detail: `${Date.now() - started} ms`, advice: 'Bir sonraki adıma geçin.' };
  } catch (error) {
    const reason = error.code === 'ETIMEDOUT' ? 'yanıt vermedi' : `hata: ${error.code ?? error.message}`;
    return {
      ok: false,
      detail: reason,
      advice: 'Adres ve port doğru mu (adres:9100)? Yazıcı açık ve aynı ağda mı? Yazıcının durum fişindeki IP adresini ve ping yanıtını kontrol edin.',
    };
  }
}

async function checkStatus(host, port) {
  let socket;
  try {
    socket = await openSocket(host, port);
  } catch (error) {
    return { ok: false, detail: 'bağlanılamadı', advice: 'Önce [1/5] adımındaki adres ve port kontrolünü düzeltin.' };
  }
  const answers = {};
  try {
    for (const n of [1, 2, 3, 4]) {
      await writeAll(socket, ESC_POS.status(n));
      answers[n] = await nextByte(socket, STATUS_TIMEOUT_MS);
    }
  } finally {
    socket.end();
  }

  const note = [1, 2, 3, 4].map((n) => `n=${n}: ${answers[n] === null ? 'yanıt yok' : hex([answers[n]])}`).join(', ');
  if (answers[1] === null) {
    return {
      ok: false,
      detail: 'durum yanıtı yok',
      advice: 'Yazıcı durum sorgusuna yanıt vermedi. Ürün bu durumda çalışmaya devam eder, ama kağıt ve kapak bilgisi alınamaz. Yazıcının ESC/POS modunda olduğunu kontrol edin.',
      note,
    };
  }
  // In a DLE EOT answer bits 1 and 4 are always set and bits 0 and 7 always clear; anything else is not a status answer.
  const malformed = [1, 2].filter((n) => answers[n] !== null && (answers[n] & 0x93) !== 0x12);
  if (malformed.length > 0) {
    return {
      ok: false,
      detail: `n=${malformed.join(', ')} yanıtı ESC/POS durum biçiminde değil`,
      advice: 'Bu port ESC/POS yazıcısı değil gibi görünüyor (HTTP veya başka bir servis olabilir). Doğru portu (genelde 9100) kontrol edin.',
      note,
    };
  }
  if (answers[2] === null) {
    return {
      ok: false,
      detail: 'kağıt ve kapak bilgisi alınamadı (n=2 yanıtı yok)',
      advice: 'Yazıcı n=2 sorusunu yanıtlamadı. Ürün çalışabilir, ama kağıdı ve kapağı gözle kontrol edin.',
      note,
    };
  }
  const problems = [];
  if (answers[1] & 0x08) problems.push('yazıcı çevrimdışı (kapak, kağıt veya hata ışığı yanıyor olabilir)');
  if (answers[2] & 0x04) problems.push('kapak açık');
  if (answers[2] & 0x20) problems.push('kağıt bitti');
  if (answers[2] & 0x40) problems.push('yazıcıda hata var');
  if (problems.length > 0) {
    return {
      ok: false,
      detail: problems.join('; '),
      advice: `${problems[0][0].toUpperCase()}${problems[0].slice(1)}: giderip bu adımı yeniden çalıştırın.`,
      note,
    };
  }
  return { ok: true, detail: 'kağıt, kapak ve çevrimdışı bayrakları temiz', advice: 'Bir sonraki adıma geçin.', note };
}

async function checkReceipt(host, port, profile) {
  try {
    const socket = await openSocket(host, port);
    await writeAll(socket, testReceipt(profile));
    socket.end();
    return {
      ok: true,
      detail: `${profile} profili ile gönderildi`,
      advice: 'Kâğıda bakın: Türkçe harfler, İ/ı ayrımı, 42 sütun çizgisi ve kalın satır doğru görünmeli. Bozuk veya kayık çıkarsa profili değiştirip tekrar deneyin.',
    };
  } catch (error) {
    return { ok: false, detail: `gönderilemedi: ${error.code ?? error.message}`, advice: 'Adres ve portu ve yazıcının açık olduğunu kontrol edin.' };
  }
}

async function checkDrawer(host, port) {
  try {
    const socket = await openSocket(host, port);
    await writeAll(socket, ESC_POS.DRAWER_PULSE);
    socket.end();
    return {
      ok: true,
      detail: 'darbe gönderildi',
      advice: 'Çekmece açıldıysa tamam. Açılmadıysa çekmece kablosunun yazıcının çekmece çıkışında olduğunu, çekmece anahtarının açık konumda olduğunu ve pinin 2 (ESC p 0) olduğunu kontrol edin.',
    };
  } catch (error) {
    return { ok: false, detail: `gönderilemedi: ${error.code ?? error.message}`, advice: 'Adres ve portu kontrol edin.' };
  }
}

/** Runs the five steps and writes one Turkish line per result. Returns the passed and failed step counts. */
export async function runPrinterCheck({ host, port, drawer = false, profile = 'cp857', write = console.log }) {
  const counts = { passed: 0, failed: 0 };
  const report = (index, title, result, skipped = false) => {
    if (skipped) {
      write(`[${index}/${STEP_COUNT}] ${title} — ATLANDI (--drawer ile denenir)`);
      return;
    }
    if (result.ok) counts.passed += 1;
    else counts.failed += 1;
    write(`[${index}/${STEP_COUNT}] ${title} — ${result.ok ? 'GEÇTİ' : 'KALDI'} (${result.detail})`);
    if (result.note) write(`      Ham değerler: ${result.note}`);
    write(`      Ne yapmalı: ${result.advice}`);
  };

  const connection = await checkConnection(host, port);
  report(1, `Bağlantı (${host}:${port})`, connection);
  const status = await checkStatus(host, port);
  report(2, 'Durum sorgusu', status);
  const receipt = await checkReceipt(host, port, profile);
  report(3, `Test fişi (${profile})`, receipt);
  if (drawer) report(4, 'Çekmece darbesi', await checkDrawer(host, port));
  else report(4, 'Çekmece', null, true);
  write(`[5/${STEP_COUNT}] ÖZET: ${counts.passed} GEÇTİ, ${counts.failed} KALDI`);
  return counts;
}

function parseArgs(argv) {
  const options = { drawer: false, profile: 'cp857' };
  let target = null;
  for (let i = 0; i < argv.length; i += 1) {
    if (argv[i] === '--drawer') options.drawer = true;
    else if (argv[i] === '--profile') {
      options.profile = argv[++i];
      if (!PROFILES.includes(options.profile)) throw new Error(`Bilinmeyen profil "${options.profile}". Geçerli değerler: ${PROFILES.join(', ')}.`);
    } else if (!target && !argv[i].startsWith('--')) target = argv[i];
    else throw new Error(`Bilinmeyen seçenek: ${argv[i]}`);
  }
  const separator = target?.lastIndexOf(':') ?? -1;
  const port = separator > 0 ? Number(target.slice(separator + 1)) : NaN;
  if (separator <= 0 || !Number.isInteger(port) || port < 1 || port > 65535) {
    throw new Error('Kullanım: printer-check.mjs <host>:<port> [--drawer] [--profile ascii|cp857]');
  }
  return { ...options, host: target.slice(0, separator), port };
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  let options;
  try {
    options = parseArgs(process.argv.slice(2));
  } catch (error) {
    console.error(error.message);
    process.exitCode = 2;
  }
  if (options) {
    const counts = await runPrinterCheck(options);
    process.exitCode = counts.failed > 0 ? 1 : 0;
  }
}
