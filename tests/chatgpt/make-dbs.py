# Makes the small databases in tests\chatgpt\db: python make-dbs.py <folder>. Everything in them is made up.
# expected.txt says which task each one has open ("-" for none).
import os, sqlite3, struct, sys

out = sys.argv[1]
os.makedirs(out, exist_ok=True)
A, B = '11111111-2222-4333-8444-555555555555', '99999999-8888-4777-8666-555555555555'
KEY, SCOPE = 'desktop-last-route-v1', 'electron-owner-atoms:m'
SHORT = '"/local/%s"'   # a 512-byte page only has room for this form; a longer entry goes on elsewhere, and isn't followed
TABLE = 'create table settings(scope text not null, key text not null, value text not null, primary key(scope,key)) without rowid'
expected = []


def db(name, want, page=4096, table=TABLE, rows=(), route='{"route":"/local/%s"}' % A, before=(), after=None, utf16=False):
    path = os.path.join(out, name + '.db')
    if os.path.exists(path):
        os.remove(path)
    c = sqlite3.connect(path)
    c.execute('pragma page_size=%d' % page)
    c.execute('pragma secure_delete=off')
    if utf16:
        c.execute("pragma encoding='UTF-16le'")
    for s in before:
        c.execute(s)
    if table:
        c.execute(table)
        c.executemany('insert into settings(scope,key,value) values(?,?,?)', rows)
        if route is not None:
            c.execute('insert into settings(scope,key,value) values(?,?,?)', (SCOPE, KEY, route))
    c.commit()
    if after:
        after(c)
        c.commit()
    c.close()
    expected.append('%s %s' % (name, want or '-'))
    return path


def many(n, low):
    return [('%s:%05d' % ('a' if i < low else 'z', i), 'key-%d' % i, 'v' * (i % 50)) for i in range(n)]


def on_inner_page(path, page):
    b = open(path, 'rb').read()
    return any(b[i] == 2 and KEY.encode() in b[i + struct.unpack('>H', b[i + 5:i + 7])[0]:i + page] for i in range(page, len(b), page))


for p in (512, 4096, 65536):
    db('page-%d' % p, A, p, route=SHORT % A)
db('too-long-for-512', None, 512, route='{"route":"/local/%s","x":12345}' % A)
db('many-512', A, 512, rows=many(1500, 700), route=SHORT % A)
db('many-4096', A, 4096, rows=many(1500, 1200))
for low in range(1, 200):   # the entry itself on an inner page
    if on_inner_page(db('inner-512', A, 512, rows=many(400, low), route=SHORT % A, after=lambda c: (c.commit(), c.execute('vacuum'))), 512):
        break
    expected.pop()
else:
    sys.exit('no database with the entry on an inner page')
db('first', A, 512, rows=[r for r in many(500, 0)], route=SHORT % A)
db('last', A, 512, rows=[r for r in many(500, 500)], route=SHORT % A)
db('many-tables', A, 512, before=['create table t%d(a text, b integer)' % i for i in range(60)], route=SHORT % A)


def moves(c):
    for i in range(40):
        c.execute('update settings set value=? where key=?', (SHORT % (B if i % 2 else A), KEY))
        c.execute("delete from settings where key like 'key-%d%%'" % i)
        c.commit()
    c.execute("delete from settings where scope like 'z%'")
    c.execute('update settings set value=? where key=?', (SHORT % B, KEY))


db('freed-pages', B, 512, rows=many(900, 400), route=SHORT % A, after=moves)
db('long-neighbours', A, 4096, rows=[(SCOPE, 'aaa', 'x' * 20000), (SCOPE, 'zzz', '/local/%s' % B * 300)])
db('plain-text', A, route=SHORT % A)
db('other-route', None, route='{"route":"/settings"}')
db('not-a-task', None, route='{"route":"/local/not-a-task"}')
db('no-entry', None, route=None)
db('two-windows', None, rows=[('electron-owner-atoms:second', KEY, '{"route":"/local/%s"}' % B)])
db('other-scope', A, rows=[('something-else', KEY, '{"route":"/local/%s"}' % B)])
db('no-table', None, table=None)
db('other-kind-of-table', None, table='create table settings(scope,key,value)')
db('utf16', None, utf16=True)
db('numbers', None, table='create table settings(scope,key,value,primary key(scope,key)) without rowid',
   rows=[(i, i * 1.5, None) for i in range(30)] + [('q', b'\x00\xff', 2 ** 60)], route=None)
with open(os.path.join(out, 'expected.txt'), 'w', newline='\n') as f:
    f.write('\n'.join(expected) + '\n')
