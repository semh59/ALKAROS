// Tests for the printer simulator. Run: node --test tools/printer-lab/printer-sim.test.mjs
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { mkdtempSync, readFileSync, readdirSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import net from 'node:net';
import {
  createPrinterSim,
  ESC_POS,
  EscPosDecoder,
  decodeCp857,
  encodeAscii,
  encodeCp857,
} from './printer-sim.mjs';

const fixtures = JSON.parse(readFileSync(new URL('./escpos-fixtures.json', import.meta.url), 'utf8'));
const bytes = (hex) => Buffer.from(hex, 'hex');

function decode(input, options = {}) {
  const decoder = new EscPosDecoder(options);
  return decoder.push(Uint8Array.from(input));
}

const textOf = (events) => events.filter((e) => e.type === 'text').map((e) => e.text).join('');
const messagesOf = (events) => events.filter((e) => e.type === 'event').map((e) => e.message);

test('fixture constants equal the protocol constants of the simulator', () => {
  assert.deepEqual(Buffer.from(ESC_POS.INIT), bytes(fixtures.init));
  assert.deepEqual(Buffer.from(ESC_POS.TABLE_857), bytes(fixtures.tableEpson857));
  assert.deepEqual(Buffer.from(ESC_POS.CUT), bytes(fixtures.cut));
  assert.deepEqual(Buffer.from(ESC_POS.DRAWER_PULSE), bytes(fixtures.drawerPulse));
  assert.deepEqual(Buffer.from(ESC_POS.status(1)), bytes(fixtures.statusPrinter));
  assert.deepEqual(Buffer.from(ESC_POS.status(2)), bytes(fixtures.statusCause));
});

test('Turkish letters round trip through code page 857', () => {
  assert.equal(decodeCp857(bytes(fixtures.turkishTextCp857Hex)), fixtures.turkishText);
  assert.deepEqual(Buffer.from(encodeCp857(fixtures.turkishText)), bytes(fixtures.turkishTextCp857Hex));
});

test('the lira sign has no code page 857 byte and is written as a question mark', () => {
  assert.deepEqual(Buffer.from(encodeCp857(fixtures.lira.text)), bytes(fixtures.lira.cp857Hex));
  assert.equal(decodeCp857(bytes(fixtures.lira.cp857Hex)), '?');
});

test('the ascii profile folds the twelve Turkish letters like the product does', () => {
  assert.equal(Buffer.from(encodeAscii('ÇĞİÖŞÜ çğıöşü ₺')).toString('latin1'), 'CGIOSU cgiosu ?');
});

test('the product ticket bytes decode into readable Turkish text with its control events', () => {
  const events = decode(bytes(fixtures.ticket.escPosHex)).events;
  const text = textOf(events);
  for (const marker of fixtures.ticket.markers) {
    assert.ok(text.includes(marker), `missing "${marker}" in decoded ticket`);
  }
  assert.deepEqual(messagesOf(events).filter((m) => m.startsWith('YAZICI BAŞLATILDI')).length, 1);
  assert.ok(messagesOf(events).some((m) => m.startsWith('KAĞIT KESİLDİ')));
});

test('a drawer pulse is one drawer event and is not printed as text', () => {
  const { events } = decode(ESC_POS.DRAWER_PULSE);
  assert.equal(textOf(events), '');
  const drawer = messagesOf(events).filter((m) => m.startsWith('ÇEKMECE AÇILDI'));
  assert.equal(drawer.length, 1);
  assert.match(drawer[0], /pin 0, açık 50 ms, kapalı 500 ms/);
});

test('a cut command is one cut event and its B parameter is not printed as text', () => {
  const { events } = decode(ESC_POS.CUT);
  assert.equal(textOf(events), '');
  assert.deepEqual(messagesOf(events), ['KAĞIT KESİLDİ (GS V 66)']);
});

test('the ESC t table parameter is consumed and not printed', () => {
  const { events } = decode([0x1b, 0x74, 0x41, 0x42]);
  assert.equal(textOf(events), 'B');
  assert.deepEqual(messagesOf(events), ['KOD SAYFASI SEÇİLDİ: ESC t 65 (857 dışı, çözüm 857 ile yapıldı)']);
});

test('a command split across TCP chunks gives the same events as one chunk', () => {
  const whole = decode(bytes(fixtures.ticket.escPosHex)).events;
  const decoder = new EscPosDecoder();
  const split = [];
  for (const byte of bytes(fixtures.ticket.escPosHex)) {
    split.push(...decoder.push(Uint8Array.of(byte)).events);
  }
  // Text may be cut into several text events at chunk ends; the printed text and the events must still match.
  assert.equal(textOf(split), textOf(whole));
  assert.deepEqual(messagesOf(split), messagesOf(whole));
});

test('an unknown command is reported as an event and not dropped silently', () => {
  const { events } = decode([0x1b, 0x99]);
  assert.deepEqual(messagesOf(events), ['BİLİNMEYEN KOMUT 0x1B 0x99']);
});

const statusCases = [
  ['none', 1, 0x12],
  ['none', 2, 0x12],
  ['offline', 1, 0x1a],
  ['offline', 2, 0x12],
  ['paper-out', 1, 0x1a],
  ['paper-out', 2, 0x32],
  ['cover-open', 2, 0x16],
  ['error', 2, 0x52],
];
for (const [fault, n, expected] of statusCases) {
  test(`DLE EOT ${n} answers 0x${expected.toString(16)} with fault "${fault}"`, () => {
    const { replies } = decode([0x10, 0x04, n], { fault });
    assert.deepEqual(replies, [expected]);
  });
}

test('the simulator answers a status query on a live socket and records the receipt', async (t) => {
  const outDir = mkdtempSync(join(tmpdir(), 'printer-sim-'));
  const sim = await createPrinterSim({ port: 0, httpPort: 0, outDir, fault: 'none' });
  t.after(() => sim.close());

  const socket = net.createConnection({ host: '127.0.0.1', port: sim.port });
  await new Promise((resolve, reject) => {
    socket.once('connect', resolve);
    socket.once('error', reject);
  });
  const reply = new Promise((resolve) => socket.once('data', resolve));
  socket.write(Buffer.concat([bytes(fixtures.init), bytes(fixtures.tableEpson857), bytes(fixtures.turkishTextCp857Hex), bytes(fixtures.cut), bytes(fixtures.statusPrinter)]));
  assert.deepEqual([...(await reply)], [0x12]);

  const state = await (await fetch(`http://127.0.0.1:${sim.httpPort}/state.json`)).json();
  assert.equal(state.receipts.at(-1).text, fixtures.turkishText);
  assert.equal(state.receipts.at(-1).cut, true);
  assert.equal(state.drawerCount, 0);
  socket.end();
  await new Promise((resolve) => socket.once('close', resolve));
  const [rawFile] = readdirSync(join(outDir, 'raw'));
  const sent = Buffer.concat([bytes(fixtures.init), bytes(fixtures.tableEpson857), bytes(fixtures.turkishTextCp857Hex), bytes(fixtures.cut), bytes(fixtures.statusPrinter)]);
  let recorded = Buffer.alloc(0);
  for (let attempt = 0; attempt < 40 && !recorded.equals(sent); attempt++) {
    await new Promise((resolve) => setTimeout(resolve, 25));
    recorded = readFileSync(join(outDir, 'raw', rawFile));
  }
  assert.ok(recorded.equals(sent), 'raw file holds exactly the bytes the socket sent');
});

test('a drawer pulse over TCP updates the status page and the event log', async (t) => {
  const outDir = mkdtempSync(join(tmpdir(), 'printer-sim-'));
  const sim = await createPrinterSim({ port: 0, httpPort: 0, outDir, fault: 'none' });
  t.after(() => sim.close());

  const socket = net.createConnection({ host: '127.0.0.1', port: sim.port });
  await new Promise((resolve) => socket.once('connect', resolve));
  socket.end(Buffer.from(ESC_POS.DRAWER_PULSE));
  await new Promise((resolve) => socket.once('close', resolve));

  await new Promise((resolve) => setTimeout(resolve, 100));
  const state = await (await fetch(`http://127.0.0.1:${sim.httpPort}/state.json`)).json();
  assert.equal(state.drawerCount, 1);
  assert.ok(state.drawerLastAt, 'the last drawer pulse time is shown');
  assert.match(readFileSync(join(outDir, 'events.log'), 'utf8'), /ÇEKMECE AÇILDI/);
});

test('the status page escapes receipt text', async (t) => {
  const outDir = mkdtempSync(join(tmpdir(), 'printer-sim-'));
  const sim = await createPrinterSim({ port: 0, httpPort: 0, outDir, fault: 'none' });
  t.after(() => sim.close());

  const socket = net.createConnection({ host: '127.0.0.1', port: sim.port });
  await new Promise((resolve) => socket.once('connect', resolve));
  socket.end(Buffer.from('<script>x</script>\n\u001dVB\u0003', 'latin1'));
  await new Promise((resolve) => socket.once('close', resolve));

  await new Promise((resolve) => setTimeout(resolve, 100));
  const page = await (await fetch(`http://127.0.0.1:${sim.httpPort}/`)).text();
  assert.ok(page.includes('&lt;script&gt;x&lt;/script&gt;'));
  assert.ok(!page.includes('<script>x'));
});

test('an unknown fault name is refused', async () => {
  await assert.rejects(createPrinterSim({ port: 0, httpPort: 0, outDir: tmpdir(), fault: 'bogus' }), /fault/);
});
