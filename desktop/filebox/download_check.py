# Called only by --check-downloads with the exact synthetic item just published.
import hashlib
import json
import os
import subprocess
import sys
import tempfile
import time
from pathlib import Path

base = Path.home() / '.local/share/terminallink-filebox-v1'
sys.dont_write_bytecode = True
sys.path.insert(0, str(base))
import fetch as m

expected = json.loads(fixture)
if not expected['name'].startswith('TerminalLink-') or not expected['name'].endswith('.mp4'):
    raise ValueError('Expected a synthetic test file')


def require(ok):
    if not ok:
        raise ValueError('Download verification failed')


def reject(fn):
    try:
        fn()
    except (ValueError, OSError):
        return
    raise ValueError('Invalid data accepted')


with tempfile.TemporaryDirectory(prefix='tl-reader-check-') as folder:
    test = Path(folder)
    for part in ('files', 'done', 'pending'):
        (test / part).mkdir(mode=0o700)
    data = b'test'
    item = dict(expected, size=len(data), sha256=hashlib.sha256(data).hexdigest().upper())
    rid = m.request(test, 'get', item['id'], sha256=item['sha256'])
    require(m.status(test, rid, 0)['status'] == 'pending')
    digest = hashlib.sha256((test / 'pending' / rid).read_bytes()).hexdigest().upper()
    cache = str(item['expires']) + '-' + item['id'] + '.mp4'
    path = test / 'files' / cache
    answer = dict(request=rid, ok=True, manifest=digest, op='get', file=item, cache=cache)
    def receive():
        return m.status(test, rid, 0)
    def reply(**fields):
        m.atomic_json(test / 'done' / rid, dict(answer, **fields))
    reply()
    reject(receive)
    path.write_bytes(data)
    path.chmod(0o600)
    require(receive()['file'] == item)
    path.write_bytes(b'fail')
    reject(receive)
    path.write_bytes(data)
    for fields in (dict(cache='../bad'), dict(manifest='wrong'), dict(op='list'),
                   dict(file=dict(item, id='0' * 32)), dict(file=dict(item, expires=m.DAY, created=0))):
        reply(**fields)
        reject(receive)
    reply()
    real = test / 'other'
    path.rename(real)
    path.symlink_to(real)
    reject(receive)
    reject(lambda: m.request(test, 'get', '../path'))


def call(*args):
    cmd = [sys.executable, '-B', str(base / 'fetch.py'), *args]
    p = subprocess.run(cmd, capture_output=True, text=True, timeout=42)
    if p.returncode not in (0, 2):
        raise ValueError('Reader failed with exit code ' + str(p.returncode))
    return json.loads(p.stdout)


def query(*args):
    r = call(*args, '--wait', '0')
    if r.get('status') == 'pending':
        r = call('--status', r['request'], '--wait', '38')
    require(r.get('ok') is True)
    return r


listing = query('--list', '--name', expected['name'])
require(listing['files'] == [expected])
response = query('--get', expected['id'], '--sha256', expected['sha256'])
require(response['file'] == expected)
inbox = m.inbox()
path = inbox / 'files' / (str(expected['expires']) + '-' + expected['id'] + '.mp4')
require(str(path) == response['path'])
m.private(path, False)
require(hashlib.sha256(path.read_bytes()).hexdigest().upper() == expected['sha256'])
require(response == call('--status', response['request'], '--wait', '0'))
path.unlink()
# The PC posts a receipt just before removing the corresponding pending item.
for result in (listing, response):
    rid = m.valid_id(result['request'])
    for _ in range(20):
        if not (inbox / 'pending' / rid).exists():
            receipt = inbox / 'done' / rid
            original = inbox / 'done' / (rid + '.request')
            answer = m.read_json(receipt)
            request = m.read_json(original)
            require(request['id'] == answer['request'] == rid)
            require(request['name'] == expected['name'] if result is listing else request['file'] == expected['id'])
            receipt.unlink()
            original.unlink()
            break
        time.sleep(.1)
print(json.dumps(dict(ok=True, verified=expected['sha256'])))
