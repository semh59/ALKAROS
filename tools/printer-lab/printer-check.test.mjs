// Tests for printer-check against the printer simulator. Run: node --test tools/printer-lab/printer-check.test.mjs
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { mkdtempSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';
import { execFile } from 'node:child_process';
import net from 'node:net';
import { createPrinterSim } from './printer-sim.mjs';

const checkScript = join(dirname(fileURLToPath(import.meta.url)), 'printer-check.mjs');

function runCheck(args) {
  return new Promise((resolve) => {
    execFile(process.execPath, [checkScript, ...args], { encoding: 'utf8' }, (error, stdout, stderr) => {
      resolve({ code: error ? error.code : 0, stdout, stderr });
    });
  });
}

async function withSim(fault, body) {
  const events = [];
  const sim = await createPrinterSim({
    port: 0,
    httpPort: 0,
    outDir: mkdtempSync(join(tmpdir(), 'printer-check-')),
    fault,
    log: (message) => events.push(message),
  });
  try {
    await body(sim, events);
  } finally {
    await sim.close();
  }
}

test('a healthy printer passes every step and the drawer pulse reaches it', async () => {
  await withSim('none', async (sim, events) => {
    const result = await runCheck([`127.0.0.1:${sim.port}`, '--drawer']);

    assert.equal(result.code, 0, result.stdout + result.stderr);
    assert.match(result.stdout, /\[1\/5\] Bağlantı.*GEÇTİ/);
    assert.match(result.stdout, /\[2\/5\] Durum.*GEÇTİ/);
    assert.match(result.stdout, /\[3\/5\] Test fişi.*GEÇTİ/);
    assert.match(result.stdout, /\[4\/5\] Çekmece.*GEÇTİ/);
    assert.match(result.stdout, /ÖZET: 4 GEÇTİ, 0 KALDI/);
    assert.ok(events.some((e) => e.startsWith('ÇEKMECE AÇILDI')), 'the drawer pulse reached the printer');
    assert.ok(events.includes('KAĞIT KESİLDİ (GS V 66)'), 'the test receipt was cut');
  });
});

test('the cp857 profile sends the Turkish letters unchanged', async () => {
  await withSim('none', async (sim, events) => {
    const result = await runCheck([`127.0.0.1:${sim.port}`, '--profile', 'cp857']);

    assert.equal(result.code, 0, result.stdout);
    assert.ok(events.some((e) => e.includes('ÇĞİÖŞÜ çğıöşü')), 'the simulator decoded the Turkish test line');
    assert.ok(events.some((e) => e.startsWith('KOD SAYFASI SEÇİLDİ: ESC t 13')));
  });
});

test('the ascii profile folds the Turkish letters and selects no code page', async () => {
  await withSim('none', async (sim, events) => {
    const result = await runCheck([`127.0.0.1:${sim.port}`, '--profile', 'ascii']);

    assert.equal(result.code, 0, result.stdout);
    assert.ok(events.some((e) => e.includes('CGIOSU cgiosu')), 'folded test line reached the printer');
    assert.ok(!events.some((e) => e.startsWith('KOD SAYFASI')), 'no code page command was sent');
  });
});

test('without --drawer the drawer step is skipped and no pulse is sent', async () => {
  await withSim('none', async (sim, events) => {
    const result = await runCheck([`127.0.0.1:${sim.port}`]);

    assert.equal(result.code, 0, result.stdout);
    assert.match(result.stdout, /\[4\/5\] Çekmece.*ATLANDI/);
    assert.ok(!events.some((e) => e.startsWith('ÇEKMECE AÇILDI')));
  });
});

const faultCases = [
  ['paper-out', 'kağıt bitti'],
  ['cover-open', 'kapak açık'],
  ['offline', 'çevrimdışı'],
  ['error', 'yazıcıda hata var'],
];
for (const [fault, hint] of faultCases) {
  test(`status fault "${fault}" is reported as KALDI with a Turkish hint`, async () => {
    await withSim(fault, async (sim) => {
      const result = await runCheck([`127.0.0.1:${sim.port}`]);

      assert.equal(result.code, 1, result.stdout);
      assert.match(result.stdout, /\[2\/5\] Durum.*KALDI/);
      assert.match(result.stdout, new RegExp(hint, 'i'));
    });
  });
}

test('a closed port is reported as KALDI with an address hint and exit code 1', async () => {
  const result = await runCheck(['127.0.0.1:1', '--drawer']);

  assert.equal(result.code, 1);
  assert.match(result.stdout, /\[1\/5\] Bağlantı.*KALDI/);
  assert.match(result.stdout, /Adres ve port/);
});

test('an unknown profile is refused before any byte is sent', async () => {
  const result = await runCheck(['127.0.0.1:9100', '--profile', 'utf8']);

  assert.equal(result.code, 2);
  assert.match(result.stderr, /profil/i);
});

// A fake printer that answers each DLE EOT query with answerFor(n) (null = silent).
function fakePrinter(answerFor) {
  return new Promise((resolve) => {
    const server = net.createServer((socket) => {
      socket.on('data', (chunk) => {
        for (let i = 0; i + 2 < chunk.length; i += 1) {
          if (chunk[i] === 0x10 && chunk[i + 1] === 0x04) {
            const answer = answerFor(chunk[i + 2]);
            if (answer !== null) socket.write(Buffer.from([answer]));
          }
        }
      });
      socket.on('error', () => {});
    });
    server.listen(0, '127.0.0.1', () => resolve(server));
  });
}

test('an answer that is not an ESC/POS status byte is reported as KALDI', async () => {
  const server = await fakePrinter(() => 0x00);
  try {
    const result = await runCheck([`127.0.0.1:${server.address().port}`]);

    assert.equal(result.code, 1);
    assert.match(result.stdout, /\[2\/5\] Durum.*KALDI.*ESC\/POS durum biçiminde değil/);
  } finally {
    server.close();
  }
});

test('a printer that does not answer the paper query is not reported as clean', async () => {
  const server = await fakePrinter((n) => (n === 2 ? null : 0x12));
  try {
    const result = await runCheck([`127.0.0.1:${server.address().port}`]);

    assert.equal(result.code, 1);
    assert.match(result.stdout, /\[2\/5\] Durum.*KALDI.*kağıt ve kapak bilgisi alınamadı/);
    assert.doesNotMatch(result.stdout, /temiz/);
  } finally {
    server.close();
  }
});
