// Runs the packed deck plugins against a pretend Ulanzi Studio, Stream Deck and Stream Dock, all three at the same
// time, and checks what each key is told to show. Run tools\pack-decks.ps1 (or build.ps1) first, it packs them.
//   node tools/test-deck.js
'use strict';
const http = require('http'), crypto = require('crypto'), fs = require('fs'), os = require('os'), path = require('path');
const { spawn, spawnSync } = require('child_process');
const root = path.dirname(__dirname);
const which = process.argv[2];
if (!which) {
  Promise.all(['ulanzi', 'streamdeck', 'streamdock'].map(w => new Promise(r => spawn(process.execPath, [__filename, w], { stdio: 'inherit' }).on('exit', r))))
    .then(codes => process.exit(codes.some(c => c !== 0) ? 1 : 0));
  return;
}
const U = which === 'ulanzi';
const plugin = path.join(root, 'dist', 'decks', which, U ? 'com.ulanzi.taskalert.ulanziPlugin' : 'com.retch.taskalert.sdPlugin');
const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'deck-test-'));
const local = path.join(dir, 'local');      // stands in for %LOCALAPPDATA%, so the real TaskAlert is never touched or started
const sleep = ms => new Promise(r => setTimeout(r, ms));
const ACT = 'com.ulanzi.ulanzistudio.taskalert.session';
let sock, got = [], bytes = 0, checks = 0, fails = 0;
const check = (ok, what) => { checks++; if (!ok) { fails++; console.log('FAIL ' + what); } };
const deck = o => fs.writeFileSync(path.join(dir, 'deck.json'), '\uFEFF' + JSON.stringify({ running: true, pid: process.pid, state: 'working', pets: [], ...o }));
// A pretend picture: the start of a PNG file with a name behind it. The checks below read the names back.
const PNG = Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]);
const P = n => Buffer.concat([PNG, Buffer.from(' ' + n)]).toString('base64');
const nameOf = b64 => { const b = Buffer.from(b64, 'base64'); return b[8] === 32 ? b.toString('utf8', 9) : b64; };
const some = (n, color = 'done') => ({ title: 'T ' + n, color, pulse: false, dance: false, blink: false, frames: [P(n)] });
const big = 'x'.repeat(70000);               // forces the long WebSocket frame size
const pulse = n => ({ title: 'T-' + n, color: 'working', pulse: true, blink: false, frames: [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12].map(i => P(n + i)) });

const dance = n => ({ title: 'D-' + n, color: 'working', pulse: true, dance: true, blink: false, frames: [0, 1, 2, 3, 4, 5, 6, 7].map(i => P(n + i)) });
// Every picture is the next of the 8, and the loop goes round at least once. A picture that stays is only sent once.
const loops = (seen, n) => { const at = seen.filter(x => x.startsWith(n)).map(x => Number(x.slice(n.length)));
  return at.length > 8 && new Set(at).size === 8 && at.every((x, i) => !i || x === (at[i - 1] + 1) % 8); };

function say(o) {
  const b = Buffer.from(JSON.stringify(o)), h = b.length < 126 ? Buffer.from([0x81, b.length]) : Buffer.from([0x81, 126, b.length >> 8, b.length & 255]);
  sock.write(Buffer.concat([h, b]));
}
function parse(state) {
  while (state.buf.length >= 6) {
    const b = state.buf; let n = b[1] & 127, at = 2;
    if (n === 126) { n = b.readUInt16BE(2); at = 4; } else if (n === 127) { n = Number(b.readBigUInt64BE(2)); at = 10; }
    if (b.length < at + 4 + n) return;
    const mask = b.subarray(at, at + 4), body = Buffer.from(b.subarray(at + 4, at + 4 + n));
    for (let i = 0; i < n; i++) body[i] ^= mask[i & 3];
    state.buf = b.subarray(at + 4 + n); bytes += n;
    if ((b[0] & 15) === 1) got.push(JSON.parse(body));
  }
}
const shows = key => got.filter(m => U ? m.cmd === 'state' && m.key === key : m.event === 'setImage' && m.context === 'ctx' + key)
  .map(m => (U ? m.param.statelist[0].data : m.payload.image).replace('data:image/png;base64,', '')).map(nameOf);
// What the deck's app says when a key is put on the page, shown, hidden or pressed
const id = key => ({ uuid: ACT, key, actionid: 'id' + key });
const sd = (event, key, device = 'deck1') => { const [column, row] = key.replace(/^b/, '').split('_').map(Number);
  say({ event, action: 'com.retch.taskalert.session', context: 'ctx' + key, device, payload: { controller: 'Keypad', coordinates: { column, row }, isInMultiAction: false, settings: {} } }); };
const add = key => U ? say({ cmd: 'add', ...id(key), param: {} }) : sd('willAppear', key);
const hide = key => U ? say({ cmd: 'setactive', ...id(key), active: false }) : sd('willDisappear', key);
const show = key => U ? say({ cmd: 'setactive', ...id(key), active: true }) : sd('willAppear', key);
const hit = key => U ? say({ cmd: 'run', ...id(key), param: {} }) : sd('keyDown', key);
const last = key => shows(key).pop();
const pic = n => fs.readFileSync(path.join(plugin, 'resources', n + '.png')).toString('base64');

const until = async f => { for (let i = 0; i < 60 && !f(); i++) await sleep(50); };   // for a slow or busy computer
const opened = async () => { const f = path.join(dir, 'deck-open.txt'), text = () => fs.existsSync(f) ? fs.readFileSync(f, 'utf8') : ''; await until(text); const t = text(); fs.rmSync(f, { force: true }); return t; };

const server = http.createServer();
server.on('upgrade', (req, s) => {
  sock = s; s.on('error', () => {});
  s.write('HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: ' +
    crypto.createHash('sha1').update(req.headers['sec-websocket-key'] + '258EAFA5-E914-47DA-95CA-C5AB0DC85B11').digest('base64') + '\r\n\r\n');
  const st = { buf: Buffer.alloc(0) };
  s.on('data', d => { st.buf = Buffer.concat([st.buf, d]); parse(st); });
});
server.listen(0, '127.0.0.1', async () => {
  deck({ pets: [pulse('a'), { title: 'Ünï "B"', color: 'done', pulse: false, blink: true, frames: [P('green'), P('white')] }, { title: 'C', color: 'needs', pulse: false, blink: false, frames: [P(big)] }] });
  const child = spawn(process.execPath, [path.join(plugin, 'plugin', 'app.js'), ...(U ? ['127.0.0.1', String(server.address().port), 'en'] :
    ['-port', String(server.address().port), '-pluginUUID', 'ABC123', '-registerEvent', 'registerPlugin', '-info', '{"devices":[]}'])],
    { env: { ...process.env, TASKALERT_DIR: dir, LOCALAPPDATA: local, APPDATA: path.join(dir, 'roaming') }, stdio: ['ignore', 'inherit', 'pipe'] });
  child.stderr.on('data', d => { if (!/TaskAlert\.exe ENOENT/.test(d)) process.stderr.write(d); });   // that one is part of the test
  let exited = false; child.on('exit', () => { exited = true; });
  await sleep(700);
  check(got[0] && (U ? got[0].cmd === 'connected' && got[0].uuid === 'com.ulanzi.ulanzistudio.taskalert' : got[0].event === 'registerPlugin' && got[0].uuid === 'ABC123'), 'says hello first');
  // Every picture and program the manifest names is really in the package.
  const man = JSON.parse(fs.readFileSync(path.join(plugin, 'manifest.json'), 'utf8')), has = f => fs.existsSync(path.join(plugin, f));
  const pics = [man.Icon, man.CategoryIcon, man.Actions[0].Icon, man.Actions[0].States[0].Image];
  check(has(man.CodePath || man.CodePathWin) && pics.every(f => which === 'streamdeck' ? has(f + '.png') && has(f + '@2x.png') : has(f)), 'the manifest names files that exist');
  const action = man.Actions[0];
  check(man.Name === 'TaskAlert' && action.Name === 'Task' && man.Version === (which === 'streamdeck' ? '1.6.1.0' : '1.6.1'), 'the manifest has the right names and version');
  check(/Claude sessions and ChatGPT tasks/.test(man.Description) && man.Description.endsWith('Unofficial, not affiliated with Anthropic or OpenAI.'), 'the description says what it shows and that it is unofficial');
  check(action.UUID === (U ? ACT : 'com.retch.taskalert.session') && (U ? man.UUID === 'com.ulanzi.ulanzistudio.taskalert' : which !== 'streamdeck' || man.UUID === 'com.retch.taskalert'), 'the ids match');
  // Added out of order: the keys must still fill left to right, top to bottom.
  for (const k of ['0_1', '2_0', '0_0', '1_0']) add(k);
  await sleep(6600);   // a whole pulse takes 6 s
  const a = shows('0_0');
  const at = a.filter(x => /^a\d+$/.test(x)).map(x => Number(x.slice(1)));
  check(new Set(at).size === 13 && at.every((x, i) => !i || Math.abs(x - at[i - 1]) === 1), 'a pulsing session goes through all 13 steps, there and back');
  check(shows('1_0').includes('white') && shows('1_0').includes('green'), 'a finished session blinks');
  check(last('2_0') === big, 'a waiting session shows steady red');
  check(last('0_1') === pic('blank'), 'spare keys stay dark');
  deck({ pets: [dance('d'), { ...dance('wv'), color: 'needs' }, { ...pulse('p'), dance: false }] }); await sleep(8600);
  check(loops(shows('0_0'), 'd'), 'a dancing pet plays its 8 frames in order, round and round');
  check(loops(shows('1_0'), 'wv'), 'a waving pet does too');
  check(/^p\d+$/.test(last('2_0')), 'a pet that does not dance still pulses');
  deck({ pets: [pulse('a'), { title: 'Ünï "B"', color: 'done', pulse: false, blink: true, frames: [P('green'), P('white')] }] }); await sleep(600);
  const n = got.length; hide('0_0'); await sleep(100);
  const hidden = shows('0_0').length; await sleep(900);
  check(shows('0_0').length === hidden, 'nothing is sent to a page that is not showing');
  show('0_0'); await sleep(400);
  check(shows('0_0').length > hidden, 'drawn again when the page comes back');
  hit('1_0'); check(await opened() === 'Ünï "B"', 'pressing a key asks for that session');
  deck({ pets: ['g1', 'g2', 'g3', 'g4'].map(x => ({ title: x, color: 'done', frames: [P(x)] })).concat([{ title: 'r', color: 'needs', frames: [P('red')] }]) }); await sleep(600); await until(() => last('0_0') === 'red' && last('1_0') === 'g1' && last('0_1') === 'g3');
  check(last('0_0') === 'red' && last('1_0') === 'g1' && last('0_1') === 'g3', 'with too many sessions, red goes first');
  // Two pages with different keys: the page that shows has all the pets, not what the other page left over.
  deck({ pets: [some('p1'), some('p2')] }); await sleep(600); await until(() => last('0_0') === 'p1' && last('1_0') === 'p2');
  const first = last('0_0') === 'p1' && last('1_0') === 'p2', page1 = ['0_0', '1_0', '2_0', '0_1'], page2 = ['3_2', '4_2'];
  // Ulanzi Studio doesn't say that a page was left, but writes down which key is on which page.
  const pageFile = (name, at) => { const d = path.join(dir, 'roaming', 'Ulanzi', 'UlanziDeck', 'ProfilesV2', 'a.ulanziProfile', 'Profiles', name); fs.mkdirSync(d, { recursive: true });
    fs.writeFileSync(path.join(d, 'manifest.json'), JSON.stringify({ Controllers: [{ Actions: null }, { Actions: { '9_9': { Action: 'com.someone.else', ActionID: 'x' }, ...Object.fromEntries(Object.entries(at).map(([k, i]) => [k, { Action: ACT, ActionID: i }])) } }] })); };
  const ids = l => Object.fromEntries(l.map(k => [k, 'id' + k]));
  if (U) { pageFile('one', ids(page1)); pageFile('two', ids(page2)); } else page1.forEach(hide);
  page2.forEach(add); await sleep(600); await until(() => last('3_2') === 'p1' && last('4_2') === 'p2');
  check(first && last('3_2') === 'p1' && last('4_2') === 'p2', 'a second page with other keys shows all the pets too');
  hit('4_2'); check(await opened() === 'T p2', 'and its keys open the pets they show');
  got = []; page2.forEach(hide); page1.forEach(show); await sleep(600); await until(() => last('0_0') === 'p1' && last('1_0') === 'p2');
  check(last('0_0') === 'p1' && last('1_0') === 'p2' && !shows('3_2').length, 'back on the first page, its keys show them again');
  if (U) {
    // What happened on a real deck: one key dragged from page one to page two, by way of another place on page one.
    say({ cmd: 'clear', uuid: ACT, param: page2.map(k => ({ key: k, actionid: 'id' + k })) });
    const drag = key => say({ cmd: 'add', uuid: ACT, key, actionid: 'id0_1', param: {} });
    got = []; drag('3_1'); await sleep(150); drag('2_0');
    pageFile('one', ids(['0_0', '1_0', '2_0'])); pageFile('two', { '2_0': 'id0_1' });
    const moved = () => got.filter(m => m.cmd === 'state' && m.actionid === 'id0_1' && m.key === '2_0').map(m => nameOf(m.param.statelist[0].data.slice(22))).pop();
    await until(() => moved() === 'p1');
    check(moved() === 'p1', 'a spare key dragged to another page shows the first pet there, got ' + moved());
    // And one that shows a pet: it's still that pet on the other page, not the first one.
    got = []; say({ cmd: 'add', uuid: ACT, key: '4_0', actionid: 'id1_0', param: {} });
    pageFile('one', ids(['0_0', '2_0'])); pageFile('two', { '2_0': 'id0_1', '4_0': 'id1_0' });
    const pet = (key, i) => got.filter(m => m.cmd === 'state' && m.actionid === i && m.key === key).map(m => nameOf(m.param.statelist[0].data.slice(22)));
    await until(() => pet('4_0', 'id1_0').length); await sleep(1300);
    check(pet('4_0', 'id1_0').length > 0 && pet('4_0', 'id1_0').every(x => x === 'p2'), 'a dragged pet stays the same pet, got ' + pet('4_0', 'id1_0'));
    hit('0_0'); await opened(); say({ cmd: 'run', uuid: ACT, key: '4_0', actionid: 'id1_0', param: {} });
    check(await opened() === 'T p2', 'and pressing it opens that one');
    // To the very same place on another page: only the page file tells.
    got = []; pageFile('one', ({ '0_0': 'id0_0', '2_0': 'id2_0', '4_0': 'id1_0' })); pageFile('two', { '2_0': 'id0_1' });
    say({ cmd: 'add', uuid: ACT, key: '4_0', actionid: 'id1_0', param: {} }); await sleep(1300);
    check(pet('4_0', 'id1_0').every(x => x === 'p2'), 'and also in the same place on a third page');
    deck({ pets: [some('p1'), some('n1'), some('n2')] }); await until(() => pet('4_0', 'id1_0').pop() === 'n2');
    check(pet('4_0', 'id1_0').pop() === 'n2', 'once its chat is gone, the key shares in the others again');
    deck({ running: false }); await sleep(600); deck({ pets: [some('p1'), some('n1'), some('p2')] }); await until(() => pet('4_0', 'id1_0').pop() === 'p2');
    check(pet('4_0', 'id1_0').pop() === 'p2', 'and it has its own chat again when that is back');
    say({ cmd: 'add', uuid: ACT, key: '1_0', actionid: 'id1_0', param: {} }); pageFile('one', ids(['0_0', '1_0', '2_0'])); await sleep(600);
    await until(() => last('1_0') === 'p2');
    await sleep(1300); got = []; deck({ pets: [some('w1'), some('w2')] }); await until(() => moved() === 'w1'); await sleep(300);
    check(moved() === 'w1' && !shows('3_1').length && !shows('0_1').length, 'nothing is sent to the places it was before');
    check(last('1_0') === 'w2', 'and the first page still shows all the pets');
    fs.writeFileSync(path.join(dir, 'roaming', 'Ulanzi', 'UlanziDeck', 'ProfilesV2', 'a.ulanziProfile', 'Profiles', 'one', 'manifest.json'), '{"Contr' + ACT); await sleep(1300);
    check(!exited, 'a half-written page file does no harm');
    pageFile('two', {}); pageFile('one', ids(page1)); say({ cmd: 'clear', uuid: ACT, param: [{ key: '2_0', actionid: 'id0_1' }] }); add('0_1'); await sleep(1300);
  }
  // The order rule, on four keys.
  const four = () => ['0_0', '1_0', '2_0', '0_1'].map(last).join();
  const blanks = n => Array(n).fill(pic('blank'));
  deck({ pets: [some('c1'), some('c2', 'working'), some('g1', 'needs'), some('g2')] }); await sleep(600); await until(() => four() === 'c1,c2,g1,g2');
  check(four() === 'c1,c2,g1,g2', 'with room for all, the pets stay in the order of the file');
  deck({ pets: [some('d1'), some('y1', 'working'), some('r1', 'needs'), some('d2'), some('y2', 'working'), some('r2', 'needs')] }); await sleep(600); await until(() => four() === 'r1,r2,y1,y2');
  check(four() === 'r1,r2,y1,y2', 'too many pets: red, then yellow, each in the order of the file');
  deck({ pets: [some('d1'), some('d2'), some('y1', 'working'), some('d3'), some('r1', 'needs')] }); await sleep(600); await until(() => four() === 'r1,y1,d1,d2');
  check(four() === 'r1,y1,d1,d2', 'too many pets: the finished ones come last');
  hit('1_0'); check(await opened() === 'T y1', 'a key opens the pet it shows, also after sorting');
  deck({ pets: [some('d1')] }); await sleep(600);
  hit('1_0'); await sleep(500);
  check(!fs.existsSync(path.join(dir, 'deck-open.txt')), 'a key without a pet opens nothing');

  // CLOSED, OFF and the pets
  deck({ state: 'off' }); await sleep(600); await until(() => four() === [pic('closed'), ...blanks(3)].join());
  check(four() === [pic('closed'), ...blanks(3)].join(), 'both apps closed: CLOSED on the first key only');
  hit('0_0'); await sleep(500);
  check(!fs.existsSync(path.join(dir, 'deck-open.txt')), 'the CLOSED key opens nothing');
  deck({ state: 'off', pets: [some('g1')] }); await sleep(600); await until(() => four() === ['g1', ...blanks(3)].join());
  check(four() === ['g1', ...blanks(3)].join(), 'a listed pet wins over CLOSED');
  deck({ state: 'off', pets: [{ ...some('g1'), frames: ['no'] }] }); await sleep(600); await until(() => last('0_0') === pic('closed'));
  check(last('0_0') === pic('closed'), 'a pet that makes no sense does not');
  for (const state of ['ready', 'working', 'needs']) { deck({ state }); await sleep(400); check(four() === blanks(4).join(), 'no pets, state ' + state + ': all keys dark'); }
  const running = { pid: process.pid, pets: [some('c1')] };
  deck({ ...running, running: false }); await sleep(600); await until(() => four() === [pic('off'), ...blanks(3)].join());
  check(four() === [pic('off'), ...blanks(3)].join(), 'TaskAlert says it stopped: OFF, and no old pets');
  deck(running); await sleep(600); await until(() => last('0_0') === 'c1');
  check(last('0_0') === 'c1', 'and back again');
  deck({ ...running, pid: 999999 }); await sleep(5500); await until(() => four() === [pic('off'), ...blanks(3)].join());
  check(four() === [pic('off'), ...blanks(3)].join(), 'TaskAlert gone without saying so: OFF');
  // A power cut: nobody holds deck.lock, though the number in the file belongs to a program that runs.
  const lock = path.join(dir, 'deck.lock');
  fs.writeFileSync(lock, ''); deck({ ...running, pets: [some('c2')] }); await sleep(600); await until(() => four() === [pic('off'), ...blanks(3)].join());
  check(four() === [pic('off'), ...blanks(3)].join(), 'pets from before a power cut: OFF');
  const holder = spawn('powershell', ['-NoProfile', '-Command', `$f = [IO.File]::Open('${lock.replace(/'/g, "''")}', 'Open', 'Write', 'None'); 'held'; Start-Sleep 60`], { stdio: ['ignore', 'pipe', 'ignore'] });
  await new Promise(r => holder.stdout.once('data', r)); await sleep(5500); await until(() => last('0_0') === 'c2');
  check(last('0_0') === 'c2', 'TaskAlert is back and holds its file: the pets show');
  holder.kill(); await sleep(5500); await until(() => last('0_0') === pic('off'));
  check(last('0_0') === pic('off'), 'and it crashed again: OFF');
  fs.rmSync(lock);
  deck(running); await sleep(600);
  const wasThere = last('0_0') === 'c1'; fs.rmSync(path.join(dir, 'deck.json')); await sleep(600); await until(() => wasThere && four() === [pic('off'), ...blanks(3)].join());
  check(wasThere && four() === [pic('off'), ...blanks(3)].join(), 'no file at all: OFF');
  // Pressing OFF starts the program: here a small pretend one, which leaves a file behind.
  hit('0_0'); await sleep(300);
  check(!exited, 'pressing OFF without the program installed does no harm');
  const programs = path.join(local, 'Programs', 'TaskAlert'), cs = path.join(dir, 'fake.cs'); fs.mkdirSync(programs, { recursive: true });
  fs.writeFileSync(cs, 'class P { static void Main() { System.IO.File.WriteAllText(System.IO.Path.Combine(System.AppDomain.CurrentDomain.BaseDirectory, "started.txt"), "yes"); } }');
  spawnSync(path.join(process.env.WINDIR, 'Microsoft.NET', 'Framework64', 'v4.0.30319', 'csc.exe'), ['/nologo', '/target:winexe', '/out:' + path.join(programs, 'TaskAlert.exe'), cs]);
  hit('0_0');
  for (let i = 0; i < 50 && !fs.existsSync(path.join(programs, 'started.txt')); i++) await sleep(100);
  check(fs.existsSync(path.join(programs, 'started.txt')), 'pressing OFF starts TaskAlert');
  if (!U) {
    // A second deck shows all the sessions too, from its own first key.
    deck({ pets: [{ title: 'one', color: 'done', frames: [P('p1')] }, { title: 'two', color: 'done', frames: [P('p2')] }] });
    sd('willAppear', 'b3_1', 'deck2'); await sleep(600);
    check(last('0_0') === 'p1' && last('1_0') === 'p2' && last('b3_1') === 'p1', 'two decks each show the sessions');
    sd('willDisappear', 'b3_1', 'deck2');
  }
  // An encrypted file, made by the app's own code. The plugin gets its key from the real TaskAlert.exe.
  const wrap = o => { const q = x => x.replace(/'/g, "''"), out = spawnSync('powershell', ['-NoProfile', '-Command',
    `$a = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes('${q(path.join(root, 'dist', 'TaskAlert.exe'))}')); $m = $a.GetType('TaskAlert.DeckSeal').GetMethod('Wrap'); $m.Invoke($null, @('${q(JSON.stringify(o))}', ${process.pid}, $true))`], { encoding: 'utf8' }); return out.stdout.trim(); };
  const whole = wrap({ running: true, pid: process.pid, state: 'working', pets: [some('sealed')] });
  check(whole.includes('"sealed"') && !whole.includes(P('sealed')), 'the encrypted file does not show its pictures');
  fs.writeFileSync(path.join(dir, 'deck.json'), whole); await sleep(1500);
  check(last('0_0') !== 'sealed', 'nothing is shown without the key');
  fs.copyFileSync(path.join(root, 'dist', 'TaskAlert.exe'), path.join(programs, 'TaskAlert.exe'));
  for (let i = 0; i < 300 && last('0_0') !== 'sealed'; i++) await sleep(50);
  check(last('0_0') === 'sealed', 'with the key from TaskAlert, the pets show');
  // TaskAlert was updated: a new key, while another program (a virus scanner, say) still holds the new TaskAlert.exe.
  const exe = path.join(programs, 'TaskAlert.exe'), again = wrap({ running: true, pid: process.pid, state: 'working', pets: [some('updated')] });
  const scanner = spawn('powershell', ['-NoProfile', '-Command', `$f = [IO.File]::Open('${exe.replace(/'/g, "''")}', 'Open', 'Read', 'None'); 'held'; Start-Sleep 60`], { stdio: ['ignore', 'pipe', 'ignore'] });
  await new Promise(r => scanner.stdout.once('data', r));
  fs.writeFileSync(path.join(dir, 'deck.json'), again); await sleep(2500);
  check(last('0_0') !== 'updated', 'no key while TaskAlert.exe is held'); scanner.kill();
  for (let i = 0; i < 240 && last('0_0') !== 'updated'; i++) await sleep(50);
  check(last('0_0') === 'updated', 'and the pets are back by themselves once it is free');
  // A picture that stays is sent again, in case the deck's app lost it, but not often.
  got = []; await sleep(10600); const same = shows('0_0');
  check(same.length >= 1 && same.length <= 2 && same.every(x => x === 'updated'), 'a picture that stays comes again about every 10 seconds: ' + same.length);
  const s1 = JSON.parse(whole), b1 = Buffer.from(s1.sealed, 'base64'); b1[40] ^= 1;
  fs.writeFileSync(path.join(dir, 'deck.json'), JSON.stringify({ ...s1, sealed: b1.toString('base64') })); await sleep(600); await until(() => last('0_0') === pic('off'));
  check(!exited && last('0_0') === pic('off'), 'a changed file is refused');
  fs.rmSync(path.join(programs, 'TaskAlert.exe'), { force: true, maxRetries: 5, retryDelay: 200 });
  // Broken or hostile files: the plugin keeps running and shows only pets that make sense.
  const file = path.join(dir, 'deck.json');
  for (const bad of ['', 'null', '[]', '"x"', '{', '{"running":true}', '{"running":true,"pid":-1,"pets":[{}]}', '\0\0\0', '['.repeat(50000), JSON.stringify({ running: true, pid: process.pid, state: {}, pets: 'x' }),
    '{"running":true,"pid":1e300,"state":{"toString":1},"pets":{"length":5}}', '{"running":"true","pid":"1","state":[],"pets":[[[]]]}', '{"__proto__":{"running":true},"pets":[{"__proto__":null}]}']) {
    fs.writeFileSync(file, bad); await sleep(300);
  }
  for (const size of [1, 100, 5000, 300000]) { fs.writeFileSync(file, crypto.randomBytes(size)); await sleep(300); }
  check(!exited, 'keeps running through broken files and random bytes');
  fs.writeFileSync(file, crypto.randomBytes(100)); await sleep(2600);   // broken for longer than it keeps trying
  deck({ pets: [some('mended')] }); await sleep(600); await until(() => last('0_0') === 'mended');
  check(last('0_0') === 'mended', 'a mended file is read again');
  fs.writeFileSync(file, '{"running":tr'); await sleep(600); await until(() => last('0_0') === 'mended');
  check(last('0_0') === 'mended', 'a half-written file keeps the last pets');
  fs.writeFileSync(file, ''); fs.truncateSync(file, 600 * 1024 * 1024); await sleep(800); await until(() => !exited && last('0_0') === pic('off'));
  check(!exited && last('0_0') === pic('off'), 'a huge file is not read');
  fs.rmSync(file); fs.mkdirSync(file); await sleep(400); fs.rmdirSync(file);
  check(!exited, 'a folder in its place does no harm');
  deck({ pets: Array.from({ length: 5000 }, (_, i) => some('m' + i)) }); await sleep(900); await until(() => !exited && last('0_0') === 'm0' && last('0_1') === 'm3');
  check(!exited && last('0_0') === 'm0' && last('0_1') === 'm3', 'thousands of pets do no harm');
  const good = some('fine');
  deck({ pets: [null, 7, { title: 'a' }, { title: 'b', color: 'constructor', frames: [P('x')] }, { title: 'c', color: 'done', frames: [{}] }, { title: 'd', color: 'done', frames: ['"><script>'] },
    { title: 'e', color: 'working', pulse: true, frames: [P('one')] }, { ...pulse('k'), frames: pulse('k').frames.slice(0, 7) },
    { ...dance('f'), frames: dance('f').frames.slice(1) }, { ...dance('g'), frames: [...dance('g').frames, P('g8')] }, { ...dance('h'), frames: 'hhhhhhhh' }, { ...dance('i'), frames: [...dance('i').frames.slice(1), 5] },
    { ...dance('j'), dance: 'yes' }, { ...pulse('l'), pulse: 1 }, { ...some('m'), blink: true }, { ...some('n'), blink: 'no' }, { ...some('o'), frames: [] },
    { ...some('q'), color: { toString: 1 } }, { ...some('r'), color: ['done'] }, { ...some('s'), title: 5 }, { ...some('t'), title: 'x'.repeat(2000) }, good] }); await sleep(600); await until(() => last('0_0') === 'fine' && last('1_0') === pic('blank'));
  check(last('0_0') === 'fine' && last('1_0') === pic('blank'), 'only well-formed pets are shown');
  // Only real base64 of a PNG is ever drawn.
  const ok = P('ab');
  got = [];
  let turn = 0, right = true;
  for (const f of ['', 'plain', ok.slice(0, -1), ok + '=', ok + '\n', ' ' + ok, ok.replace('i', '-'), ok + '"><b>', 'data:image/png;base64,' + ok, 'https://example.com/a.png', Buffer.from('<svg/>').toString('base64'),
    Buffer.from('GIF89a......').toString('base64'), PNG.toString('base64') + 'A'.repeat(400000), 5, null, {}, [ok]]) {
    deck({ pets: [{ ...good, frames: [f] }, { ...some('u'), blink: true, frames: [ok, f] }, some('fine' + ++turn)] });
    await until(() => last('0_0') === 'fine' + turn); right = right && last('0_0') === 'fine' + turn;
  }
  const drawn = [...new Set(['0_0', '1_0', '2_0', '0_1'].flatMap(shows))];
  check(!exited && right && drawn.every(x => /^fine\d*$/.test(x) || x === pic('blank')), 'pictures that are not a PNG in base64 are never drawn');
  const sentAll = got.filter(m => U ? m.cmd === 'state' : m.event === 'setImage').map(m => U ? m.param.statelist[0].data : m.payload.image);
  check(sentAll.every(x => /^data:image\/png;base64,iVBORw0KGg[A-Za-z0-9+/]+={0,2}$/.test(x)), 'everything sent to a key is a PNG picture');
  got = []; say({ cmd: 'x' }); say({ event: 'willAppear', context: 5 }); say({ event: 'willAppear', context: 'multi', payload: { isInMultiAction: true } }); say({ event: 'keyDown', context: 'nobody' }); say([]); say(null); say({ cmd: 'clear', param: [null, 5] }); await sleep(300);
  check(!exited, 'keeps running through odd messages');
  if (U) {
  const away = spawn(process.execPath, [path.join(plugin, 'plugin', 'app.js'), '192.0.2.1', '3906'], { stdio: 'ignore' });
  check(await Promise.race([new Promise(r => away.on('exit', c => r(c === 1))), sleep(3000)]) === true, 'refuses to connect to another computer');
  away.kill();
  }
  got = []; bytes = 0; deck({ pets: [pulse('q')] }); await sleep(3000);
  check(got.length <= 20, 'at most about 4 pictures a second per pulsing key, got ' + got.length + ' in 3 s');
  got = []; bytes = 0; deck({ pets: [dance('q')] }); await sleep(3000);
  check(got.length <= 20, 'the same for a dancing key, got ' + got.length + ' in 3 s');
  sock.destroy(); await sleep(500);
  check(exited, 'quits when the deck\'s app closes');
  if (!exited) child.kill();
  fs.rmSync(dir, { recursive: true, force: true, maxRetries: 5, retryDelay: 200 });
  console.log(fails ? `${which}: ${fails} of ${checks} deck checks failed` : `All ${checks} deck checks passed (${which})`);
  process.exit(fails ? 1 : 0);
});
