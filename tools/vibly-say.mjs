/**
 * Speaks the protocol to a running `vibly-probe serve`, without the extension.
 *
 * Exists because the extension -> app chain is switched off in the registry
 * (`desktop.available: false`), while the app's own exclusion still needs to be
 * testable. Sends what is sent, reads what is answered, guesses nothing.
 *
 * The handshake is done on a raw socket rather than with Node's built-in WebSocket:
 * the server requires `Origin: chrome-extension://<id>`, and the built-in client
 * cannot set headers. Origin is half the guard — the token is the other — so setting
 * it here is imitating the sensor, not going around anything.
 *
 *   node vibly-say.mjs status
 *   node vibly-say.mjs pause
 *   node vibly-say.mjs status pause status resume
 */

import { connect } from 'node:net';
import { randomBytes, createHash } from 'node:crypto';
import { readFileSync } from 'node:fs';
import { join } from 'node:path';

const EXTENSION_ID = 'fkfinomohnahlbcnpfaehlhpmelkhdgo';
const LINK = join(process.env.LOCALAPPDATA, 'Vibly', 'link.json');

const link = JSON.parse(readFileSync(LINK, 'utf8'));
const token = link.Token ?? link.token;
const port = link.Port ?? link.port;

if (!token || !port) {
  console.error(`No token or port in ${LINK}. Run 'vibly-probe serve' first.`);
  process.exit(1);
}

const pending = process.argv.slice(2);
if (pending.length === 0) pending.push('status');

// ---------------------------------------------------------------- frames

const encode = (text) => {
  const payload = Buffer.from(text, 'utf8');
  const mask = randomBytes(4);
  const head = payload.length < 126
    ? Buffer.from([0x81, 0x80 | payload.length])
    : Buffer.concat([Buffer.from([0x81, 0xfe]), (() => {
        const b = Buffer.alloc(2); b.writeUInt16BE(payload.length); return b;
      })()]);
  const masked = Buffer.alloc(payload.length);
  for (let i = 0; i < payload.length; i++) masked[i] = payload[i] ^ mask[i % 4];
  return Buffer.concat([head, mask, masked]);
};

/** Returns [messages, rest] — the rest is an incomplete frame to keep. */
const decode = (buf) => {
  const out = [];
  let off = 0;
  while (off + 2 <= buf.length) {
    const opcode = buf[off] & 0x0f;
    let len = buf[off + 1] & 0x7f;
    let header = 2;
    if (len === 126) {
      if (off + 4 > buf.length) break;
      len = buf.readUInt16BE(off + 2);
      header = 4;
    } else if (len === 127) {
      if (off + 10 > buf.length) break;
      len = Number(buf.readBigUInt64BE(off + 2));
      header = 10;
    }
    if (off + header + len > buf.length) break;
    const payload = buf.subarray(off + header, off + header + len);
    off += header + len;
    if (opcode === 0x1) out.push(payload.toString('utf8'));
    else if (opcode === 0x8) out.push(null); // close
  }
  return [out, buf.subarray(off)];
};

// ---------------------------------------------------------------- output

const printSources = (sources) => {
  if (!Array.isArray(sources) || sources.length === 0) {
    console.log('   (no sources)');
    return;
  }
  for (const s of sources) {
    const flags = `${s.playing ? 'playing' : 'silent '} ${s.browser ? 'BROWSER' : 'app'}`;
    console.log(`   pid ${String(s.pid).padEnd(7)} ${String(s.name).padEnd(16)} ` +
                `vol ${String(Math.round((s.volume ?? 0) * 100) + '%').padEnd(5)} ${flags}   ${s.device ?? ''}`);
  }
};

// ---------------------------------------------------------------- run

const key = randomBytes(16).toString('base64');
const accept = createHash('sha1')
  .update(key + '258EAFA5-E914-47DA-95CA-C5AB0DC85B11')
  .digest('base64');

const sock = connect(port, '127.0.0.1', () => {
  sock.write(
    `GET /vibly HTTP/1.1\r\n` +
    `Host: 127.0.0.1:${port}\r\n` +
    `Upgrade: websocket\r\n` +
    `Connection: Upgrade\r\n` +
    `Sec-WebSocket-Key: ${key}\r\n` +
    `Sec-WebSocket-Version: 13\r\n` +
    `Origin: chrome-extension://${EXTENSION_ID}\r\n\r\n`);
});

const deadline = setTimeout(() => {
  console.error('SILENT: no answer within 15 s.');
  process.exit(2);
}, 15_000);

let upgraded = false;
let buf = Buffer.alloc(0);
let id = 0;

const send = (obj) => sock.write(encode(JSON.stringify(obj)));

const next = () => {
  const cmd = pending.shift();
  if (!cmd) {
    clearTimeout(deadline);
    console.log('\nDone.');
    sock.end();
    process.exit(0);
  }
  // A numeric id, not a string. The server reads the field only when ValueKind is
  // Number and otherwise answers with id: null — the extension sends `nextId++`, a number.
  console.log(`\n>> ${cmd}  (id ${++id})`);
  send({ type: cmd, id });
};

sock.on('data', (chunk) => {
  buf = Buffer.concat([buf, chunk]);

  if (!upgraded) {
    const end = buf.indexOf('\r\n\r\n');
    if (end === -1) return;
    const head = buf.subarray(0, end).toString('latin1');
    buf = buf.subarray(end + 4);

    if (!head.startsWith('HTTP/1.1 101')) {
      console.error(`Handskakningen avvisades:\n${head}`);
      process.exit(3);
    }
    if (!head.includes(accept)) {
      console.error("Sec-WebSocket-Accept doesn't match — this is not our handshake.");
      process.exit(3);
    }
    upgraded = true;
    console.log(`-> ws://127.0.0.1:${port}/vibly  (101, Origin godtagen)`);
    send({ type: 'hello', token, client: 'vibly-say', version: '0.1.0' });
  }

  const [messages, rest] = decode(buf);
  buf = rest;

  for (const raw of messages) {
    if (raw === null) { console.log('<< the server closed'); process.exit(0); }
    const msg = JSON.parse(raw);

    if (msg.type === 'welcome') {
      console.log(`<< welcome  app ${msg.app}  protokoll ${msg.protocol}`);
      console.log('   sources at handshake (the guard\'s latest, not a measurement on the spot):');
      printSources(msg.sources);
      next();
    } else if (msg.type === 'status') {
      console.log(`<< status  port ${msg.port}  klienter ${msg.clients}`);
      printSources(msg.sources);
      next();
    } else if (msg.type === 'error') {
      console.error(`<< error ${msg.code}`);
      process.exit(4);
    } else {
      console.log(`<< ${JSON.stringify(msg)}`);
      next();
    }
  }
});

sock.on('error', (e) => {
  console.error(`Anslutningen misslyckades: ${e.message}`);
  process.exit(5);
});
