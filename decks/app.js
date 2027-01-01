// TaskAlert for decks: shows TaskAlert's pets on the keys. The same file runs in Ulanzi Studio, Elgato's
// Stream Deck and Stream Dock (Mirabox, Ajazz, Fifine); the app that starts it says which by how it starts it.
// Talks only to that app on this computer (127.0.0.1) and to three files in TaskAlert's own folder:
//   deck.json       written by TaskAlert: the pets and their pictures
//   deck.lock       held open by TaskAlert while it runs; only checked, never read or changed
//   deck-open.txt   written here when a key is pressed: the pet whose window to open
// On a Ulanzi deck it also looks up which page its own keys are on, in Ulanzi Studio's page files (see findPages).
'use strict';
const net = require('net'), fs = require('fs'), path = require('path'), crypto = require('crypto');
const { spawn, execFile } = require('child_process');

// Ulanzi:  app.js <address> <port> <language>
// Others:  app.js -port <port> -pluginUUID <id> -registerEvent <name> -info <json>
let ARGS = null;
if (process.argv.includes('-port')) {
  ARGS = {};
  for (let i = 2; i + 1 < process.argv.length; i += 2) ARGS[process.argv[i].replace(/^-/, '')] = process.argv[i + 1];
}
const HOST = ARGS ? '127.0.0.1' : process.argv[2] || '127.0.0.1', PORT = Number(ARGS ? ARGS.port : process.argv[3]) || 3906;
if (!['127.0.0.1', 'localhost', '::1'].includes(HOST)) { console.error('TaskAlert only talks to this computer.'); process.exit(1); }
const MAIN = 'com.ulanzi.ulanzistudio.taskalert';
const LOCAL = process.env.LOCALAPPDATA || '';
const DIR = process.env.TASKALERT_DIR || path.join(LOCAL, 'TaskAlert');
const EXE = path.join(LOCAL, 'Programs', 'TaskAlert', 'TaskAlert.exe');
const ROOT = path.dirname(__dirname);
const pic = n => fs.readFileSync(path.join(ROOT, 'resources', n + '.png')).toString('base64');
const BLANK = pic('blank'), CLOSED = pic('closed'), OFF = pic('off');
const STEP_MS = 250;                         // every moving key shows its next picture each step, in time with the taskbar:
const DANCE = 8;                             //   dance or wave: 8 pictures in a loop, 2 seconds
const PULSE = 13;                            //   pulse: 13 pictures, bright to dark, there and back, 6 seconds

const AGAIN = 40;                            // a picture that stays is sent again every 10 seconds, in case the deck's app lost it

const keys = new Map();
const before = new Map();                    // a key's own id -> where it was and what it showed, only in memory
const own = k => k.ids.actionid || k.ids.context;
let step = 0, soon;

// ---- A small WebSocket client (the Node 20 some decks use has none built in) ----
const MAX_MESSAGE = 4 << 20;                 // the deck app's messages are a few hundred bytes
let sock = null, ready = false, buf = Buffer.alloc(0), parts = [];
function connect() {
  sock = net.connect(PORT, HOST, () => sock.write(
    `GET / HTTP/1.1\r\nHost: ${HOST}:${PORT}\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n` +
    `Sec-WebSocket-Key: ${crypto.randomBytes(16).toString('base64')}\r\nSec-WebSocket-Version: 13\r\n\r\n`));
  sock.setNoDelay(true);
  sock.on('data', d => { buf = Buffer.concat([buf, d]); read(); });
  sock.on('error', e => console.error(e.message));
  sock.on('close', () => process.exit(0));   // the deck's app closed; it starts the plugin again itself
}
function frame(op, body) {
  const n = body.length, mask = crypto.randomBytes(4);
  const head = Buffer.alloc(n < 126 ? 2 : n < 65536 ? 4 : 10);
  head[0] = 0x80 | op;
  if (n < 126) head[1] = 0x80 | n;
  else if (n < 65536) { head[1] = 0x80 | 126; head.writeUInt16BE(n, 2); }
  else { head[1] = 0x80 | 127; head.writeBigUInt64BE(BigInt(n), 2); }
  const out = Buffer.from(body);
  for (let i = 0; i < n; i++) out[i] ^= mask[i & 3];
  sock.write(Buffer.concat([head, mask, out]));
}
const send = o => { if (ready) frame(1, Buffer.from(JSON.stringify(o))); };
function read() {
  if (!ready) {
    const i = buf.indexOf('\r\n\r\n');
    if (i < 0) return buf.length > 16384 ? sock.destroy() : undefined;
    if (!buf.toString('latin1', 0, 12).endsWith(' 101')) return sock.destroy();
    buf = buf.subarray(i + 4); ready = true;
    app.hello();
  }
  while (buf.length >= 2) {
    const op = buf[0] & 15, fin = buf[0] & 128;
    let n = buf[1] & 127, at = 2;
    if (n === 126) { if (buf.length < 4) return; n = buf.readUInt16BE(2); at = 4; }
    else if (n === 127) { if (buf.length < 10) return; n = Number(buf.readBigUInt64BE(2)); at = 10; }
    if (n > MAX_MESSAGE) return sock.destroy();
    if (buf.length < at + n) return;
    const body = buf.subarray(at, at + n);
    buf = buf.subarray(at + n);
    if (op === 8) return sock.end();
    if (op === 9) { frame(10, body); continue; }
    if (op === 10) continue;
    parts.push(body);
    if (parts.reduce((s, p) => s + p.length, 0) > MAX_MESSAGE) return sock.destroy();
    if (!fin) continue;
    const text = Buffer.concat(parts).toString('utf8'); parts = [];
    try { onMessage(JSON.parse(text)); } catch (e) { console.error(e); }
  }
}

// ---- The deck's app: two dialects ----
// Each key is kept as { device, col, row, active, sent, ids }, whichever app it came from.
function addKey(id, k) {
  if (!keys.has(id) && keys.size >= 200) return null;
  keys.set(id, k = { active: true, sent: '', page: '', pin: '', ...k });
  // A key that was dragged keeps the pet it showed.
  const b = before.get(own(k));
  if (b) { k.page = b.page; k.pin = b.at !== `${k.col}|${k.row}` ? b.pin || b.shown : b.pin; }
  return k;
}
const ulanzi = {
  hello: () => send({ code: 0, cmd: 'connected', uuid: MAIN }),
  show(k, img) {
    send({ cmd: 'state', ...k.ids, param: { statelist: [{ ...k.ids, type: 1, data: img, textData: '', showtext: false }] } });
  },
  message(m) {
    const id = x => `${x.uuid}___${x.key}___${x.actionid}`;
    // Studio's own messages get an acknowledgement; its replies (which carry a code) don't.
    if (m.code !== undefined || !m.cmd) return;
    send({ code: 0, ...m });
    if (m.cmd === 'clear') {
      for (const p of Array.isArray(m.param) ? m.param : []) keys.delete(id({ uuid: m.uuid, ...p }));
      return draw();
    }
    if (!m.key || !m.actionid || m.uuid === MAIN) return;
    let k = keys.get(id(m));
    if (m.cmd === 'add' || !k) {
      const [col, row] = String(m.key).split('_').map(Number);
      // Dragging a key elsewhere only adds it in the new place: forget the old one.
      for (const [i, o] of keys) if (o.ids.actionid === m.actionid && o.ids.key !== m.key) keys.delete(i);
      lookUntil = step + 120;
      k = addKey(id(m), { device: '', col, row, ids: { uuid: m.uuid, key: m.key, actionid: m.actionid } });
      if (!k) return;
    }
    if (m.cmd === 'setactive') { k.active = m.active !== false && m.active !== 'false'; k.sent = ''; }
    if (m.cmd === 'run') { k.active = true; return press(k); }
    // A page comes as one message for each key: wait for the last one before drawing.
    clearTimeout(soon); soon = setTimeout(() => { findPages(); draw(); }, 50);
  },
};
// Ulanzi Studio doesn't say which page a key is on, or when you turn the page. Its page files do say where each key is.
// Only the places of TaskAlert's own keys are taken from them, and only for 30 seconds after a key was added or moved.
const PAGES = path.join(process.env.APPDATA || '', 'Ulanzi', 'UlanziDeck', 'ProfilesV2');
let lookUntil = 0;
const list = d => { try { return fs.readdirSync(d).slice(0, 200); } catch (e) { return []; } };
function findPages() {
  const found = new Map();
  for (const deck of list(PAGES)) for (const page of list(path.join(PAGES, deck, 'Profiles'))) {
    try {
      const f = path.join(PAGES, deck, 'Profiles', page, 'manifest.json');
      if (fs.statSync(f).size > MAX_MESSAGE) continue;
      const text = fs.readFileSync(f, 'utf8');
      if (!text.includes(MAIN)) continue;
      for (const c of JSON.parse(text.replace(/^\uFEFF/, '')).Controllers)
        for (const [at, a] of Object.entries(c.Actions || {}))
          if (a && typeof a.Action === 'string' && a.Action.startsWith(MAIN + '.')) found.set(`${at} ${a.ActionID}`, page);
    } catch (e) { return; }                  // being written right now: next time
  }
  for (const k of keys.values()) {
    const page = found.get(`${k.ids.key} ${k.ids.actionid}`) || '', b = before.get(own(k));
    if (b && b.page && page && page !== b.page && !k.pin) k.pin = b.shown;   // dragged to the same place on another page
    k.page = page;
  }
}
const streamDeck = {
  hello: () => send({ event: ARGS.registerEvent, uuid: ARGS.pluginUUID }),
  show(k, img) { send({ event: 'setImage', context: k.ids.context, payload: { image: img, target: 0 } }); },
  message(m) {
    if (typeof m.context !== 'string') return;
    const at = m.payload && m.payload.coordinates;
    if (m.event === 'willAppear') {
      if (!at || !Number.isInteger(at.column) || !Number.isInteger(at.row)) return;   // inside a multi action
      addKey(m.context, { device: String(m.device), col: at.column, row: at.row, ids: { context: m.context } });
    }
    else if (m.event === 'willDisappear') keys.delete(m.context);
    else if (m.event === 'keyDown') { const k = keys.get(m.context); if (k) press(k); return; }
    else return;
    draw();
  },
};
const app = ARGS ? streamDeck : ulanzi;
function onMessage(m) { if (m && typeof m === 'object') app.message(m); }

const spot = k => `${k.device}|${k.page}|${k.col}|${k.row}`;
const RANK = Object.assign(Object.create(null), { needs: 0, working: 1, done: 2 });

// key position -> what it shows. Keys fill left to right, top to bottom, in the order TaskAlert lists the
// pets (Claude's, then ChatGPT's); with two decks, each one shows them all.
function layout() {
  const map = new Map(), byDevice = new Map(), pins = new Map();
  for (const k of [...keys.values()].sort((a, b) => a.row - b.row || a.col - b.col)) {
    const page = `${k.device}|${k.page}`;      // every page with TaskAlert keys shows all the pets by itself
    if (!byDevice.has(page)) byDevice.set(page, new Set());
    byDevice.get(page).add(spot(k));
    if (k.pin) pins.set(spot(k), k.pin);
  }
  for (const s of byDevice.values()) fill([...s], map, pins);
  return map;
}
function fill(spots, map, pins) {
  if (!data || !data.running || gone) return void map.set(spots[0], { still: OFF, start: true });
  let pets = data.pets;
  if (!pets.length && data.state === 'off') return void map.set(spots[0], { still: CLOSED });
  // Dragged keys first: each keeps its own pet while that's there. The other keys share the rest.
  pets = [...pets];
  spots = spots.filter(s => {
    const i = pins.has(s) ? pets.findIndex(p => p.title === pins.get(s)) : -1;
    if (i >= 0) map.set(s, { pet: pets.splice(i, 1)[0] });
    return i < 0;
  });
  // More pets than keys: red first, then yellow, then the finished ones (sort keeps the order within a color).
  if (pets.length > spots.length) pets.sort((a, b) => RANK[a.color] - RANK[b.color]);
  spots.forEach((s, i) => { if (pets[i]) map.set(s, { pet: pets[i] }); });
}
function picture(x) {
  if (!x) return BLANK;
  if (x.still) return x.still;
  const f = x.pet.frames, s = step % (2 * PULSE - 2);
  // Like the app's own: yellow takes twice as long over each pose, red moves once and then holds the last one as long.
  if (x.pet.dance) return f[x.pet.color === 'needs' ? Math.min(DANCE - 1, step % (2 * DANCE)) : (step >> 1) % DANCE];
  if (x.pet.pulse) return f[s < PULSE ? s : 2 * PULSE - 2 - s];
  return x.pet.blink && step % 10 === 0 ? f[1] : f[0];
}
function draw() {
  if (!ready || !keys.size) return;
  const map = layout();
  for (const k of keys.values()) {
    if (!k.active) continue;
    const x = map.get(spot(k)), img = picture(x);
    if (before.size >= 500 && !before.has(own(k))) before.clear();
    // While TaskAlert is closed there are no pets: keep what the key showed until then.
    if (data && data.running && !gone) before.set(own(k), { at: `${k.col}|${k.row}`, page: k.page, pin: k.pin, shown: x && x.pet ? x.pet.title : '' });
    if (img === k.sent && step - k.at < AGAIN) continue;   // only send what changed, and now and then what didn't
    k.sent = img; k.at = step;
    app.show(k, 'data:image/png;base64,' + img);
  }
}
function press(k) {
  const x = layout().get(spot(k));
  if (!x) return;
  if (x.start && LOCAL) spawn(EXE, [], { detached: true, stdio: 'ignore' }).on('error', e => console.error(e.message)).unref();
  if (x.pet) fs.writeFile(path.join(DIR, 'deck-open.txt'), x.pet.title, () => {});
}

// ---- TaskAlert's file ----
const alive = pid => { try { process.kill(pid, 0); return true; } catch (e) { return e.code === 'EPERM'; } };
// Only what a deck.json can hold; anything else is left out.
const FILE = path.join(DIR, 'deck.json'), MAX_FILE = 32 << 20, TRIES = 8;
const PICTURE = /^iVBORw0KGg[A-Za-z0-9+/]+={0,2}$/;          // a PNG file in base64 always starts like this
const isPicture = f => typeof f === 'string' && f.length < 400000 && f.length % 4 === 0 && PICTURE.test(f);
const isFlag = v => v === undefined || typeof v === 'boolean';
function isPet(p) {
  if (!p || typeof p !== 'object' || typeof p.title !== 'string' || p.title.length > 1000) return false;
  if (typeof p.color !== 'string' || !Object.keys(RANK).includes(p.color) || !isFlag(p.dance) || !isFlag(p.pulse) || !isFlag(p.blink) || !Array.isArray(p.frames)) return false;
  const n = p.frames.length;
  return (p.dance ? n === DANCE : p.pulse ? n === PULSE : p.blink ? n === 2 : n >= 1 && n <= PULSE) && p.frames.every(isPicture);
}
// From version 1.3 on deck.json is encrypted. Its key is in it too, encrypted by Windows for your account, and only
// TaskAlert can ask Windows for it: that's asked once for each key. Undefined = no key yet.
let keyFor = '', key = null, asking = false, askAfter = 0;
function unsealed(d) {
  if (!d || typeof d !== 'object' || typeof d.sealed !== 'string') return d;
  if (typeof d.key !== 'string' || !/^[A-Za-z0-9+/=]{1,2000}$/.test(d.key)) return null;
  if (d.key !== keyFor || !key) { askKey(d.key); return undefined; }
  const all = Buffer.from(d.sealed, 'base64');
  if (all.length < 64) return null;
  const body = all.subarray(0, -32), mac = crypto.createHmac('sha256', key.subarray(32)).update(body).digest();
  if (!crypto.timingSafeEqual(mac, all.subarray(-32))) return null;
  const c = crypto.createDecipheriv('aes-256-cbc', key.subarray(0, 32), body.subarray(0, 16));
  return JSON.parse(Buffer.concat([c.update(body.subarray(16)), c.final()]).toString('utf8'));
}
function askKey(sealedKey) {
  if (asking || Date.now() < askAfter || !LOCAL) return;
  const answer = (e, out) => {
    asking = false;
    if (!e && /^[0-9a-f]{128}$/.test(out)) { keyFor = sealedKey; key = Buffer.from(out, 'hex'); load(); draw(); }
    else { askAfter = Date.now() + 3000; console.error('TaskAlert gave no key for deck.json'); }
  };
  asking = true;
  // Right after an update, a virus scanner can still hold TaskAlert.exe. Node then throws here instead of answering.
  try { execFile(EXE, ['/deckkey', sealedKey], { timeout: 10000, windowsHide: true }, answer); } catch (e) { answer(e); }
}
function checked(d) {
  if (!d || typeof d !== 'object') return null;
  return { running: d.running === true && Number.isInteger(d.pid) && d.pid > 0, pid: d.pid, state: d.state,
    pets: (Array.isArray(d.pets) ? d.pets : []).slice(0, 100).filter(isPet) };
}
// TaskAlert keeps deck.lock open while it runs. If anyone can open it, TaskAlert crashed or the power went, and its
// number may belong to another program by now. (Version 1.0 has no such file: then its number has to do.)
const LOCK = path.join(DIR, 'deck.lock');
function there(pid) {
  try { fs.closeSync(fs.openSync(LOCK, 'r+')); return false; } catch (e) { return e.code !== 'ENOENT' || alive(pid); }
}
let gone = false;
let data = null, stamp = '', failed = '', tries = 0;
function load() {
  let s = '', fresh = false;
  try {
    const st = fs.statSync(FILE, { throwIfNoEntry: false });
    if (!st) { data = null; stamp = ''; return; }
    s = st.mtimeMs + ':' + st.size;
    if (st.size > MAX_FILE) { data = null; stamp = s; return; }
    if (s !== stamp) {
      const d = unsealed(JSON.parse(fs.readFileSync(FILE, 'utf8').replace(/^\uFEFF/, '')));
      if (d === undefined) return;             // its key is on the way
      data = checked(d); stamp = s; fresh = true;
    }
  } catch (e) {
    // Caught mid-write: keep what there was and try again next time. A file that stays broken isn't read over and over.
    if (e.code === 'ENOENT') { data = null; stamp = ''; }
    else { tries = s === failed ? tries + 1 : 1; failed = s; if (tries >= TRIES) { stamp = s; tries = 0; } }
  }
  if (data && data.running && (fresh || step % 20 === 0)) gone = !there(data.pid);
}
load();
setInterval(() => { step++; if (!ARGS && step < lookUntil && step % 4 === 0) findPages(); load(); draw(); }, STEP_MS);
connect();
