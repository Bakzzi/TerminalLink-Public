#!/usr/bin/env python3
"""TerminalLink filebox managed v1. Explicit SSH file box reads only."""
import argparse
import hashlib
import json
import os
import re
import stat
import sys
import time
import uuid
from pathlib import Path

from publish import ROOT, MAX_FILE, private, read_json, atomic_json

DAY = 86400000


def now():
    return int(time.time() * 1000)


def valid_id(value):
    if not isinstance(value, str) or not re.fullmatch('[a-f0-9]{32}', value):
        raise ValueError('Invalid file box ID')
    return value


def inbox():
    private(ROOT)
    channel = valid_id(read_json(ROOT / 'channel.json')['channel'])
    base = ROOT / ('inbox-' + channel)
    private(base)
    for folder in ('pending', 'done', 'files'):
        private(base / folder)
    # If the PC is offline, age out managed copies on the next reader invocation.
    for path in (base / 'files').iterdir():
        match = re.fullmatch(r'([0-9]{13})-[a-f0-9]{32}\.[a-z0-9]{1,16}', path.name)
        if match and int(match.group(1)) <= now():
            try:
                private(path, False)
                path.unlink()
            except (OSError, ValueError):
                pass
    return base


def request(base, op, file=None, name=None, sha256=None):
    if op == 'get':
        valid_id(file)
        if sha256 is not None and not re.fullmatch('[A-F0-9]{64}', sha256):
            raise ValueError('Invalid digest')
    elif op != 'list' or file or sha256:
        raise ValueError('Invalid operation')
    if name is not None and (op != 'list' or not name or len(name) > 200 or '/' in name or '\\' in name):
        raise ValueError('Expected an exact file name')
    rid = uuid.uuid4().hex
    if sum(1 for p in (base / 'pending').iterdir() if re.fullmatch('[a-f0-9]{32}', p.name)) >= 32:
        raise ValueError('Too many pending requests')
    data = dict(version=1, id=rid, created=now(), op=op, file=file, name=name, sha256=sha256)
    # Retain the exact request bytes so --status checks the same selection after reconnect.
    original = base / 'done' / (rid + '.request')
    atomic_json(original, data)
    atomic_json(base / 'pending' / rid, data)
    return rid


def metadata(item):
    valid_id(item['id'])
    if (not isinstance(item['name'], str) or not item['name'] or
            not re.fullmatch('[0-9A-F]{64}', item['sha256']) or
            not 0 <= item['size'] <= MAX_FILE or item['expires'] != item['created'] + DAY):
        raise ValueError('Invalid file metadata')
    return {k: item[k] for k in ('name', 'size', 'id', 'created', 'expires', 'sha256')}


def verify_file(base, answer, query):
    item = metadata(answer['file'])
    if query['file'] != item['id'] or (query['sha256'] and query['sha256'] != item['sha256']):
        raise ValueError('File differs from selection')
    if item['expires'] <= now():
        raise ValueError('File expired')
    ext = re.search(r'\.[A-Za-z0-9]{1,16}\Z', item['name'])
    name = str(item['expires']) + '-' + item['id'] + (ext.group().lower() if ext else '.bin')
    if answer.get('cache') != name:
        raise ValueError('Unexpected download path')
    path = base / 'files' / name
    private(path, False)
    with os.fdopen(os.open(path, os.O_RDONLY | os.O_NOFOLLOW | os.O_NONBLOCK), 'rb') as f:
        info = os.fstat(f.fileno())
        if not stat.S_ISREG(info.st_mode) or info.st_size != item['size']:
            raise ValueError('Download size mismatch')
        h = hashlib.sha256()
        for data in iter(lambda: f.read(192 * 1024), b''):
            h.update(data)
        if h.hexdigest().upper() != item['sha256'] or not os.path.samestat(info, path.lstat()):
            raise ValueError('Download integrity mismatch')
    if item['expires'] <= now():
        raise ValueError('File expired during verification')
    return dict(file=item, path=str(path))


def status(base, rid, wait):
    valid_id(rid)
    original = base / 'done' / (rid + '.request')
    private(original, False)
    with os.fdopen(os.open(original, os.O_RDONLY | os.O_NOFOLLOW), 'rb') as stream:
        raw = stream.read(65537)
    if len(raw) > 65536:
        raise ValueError('Oversized request')
    query = json.loads(raw)
    if query.get('id') != rid:
        raise ValueError('Unexpected request identity')
    digest = hashlib.sha256(raw).hexdigest().upper()
    receipt = base / 'done' / rid
    deadline = time.monotonic() + wait
    while True:
        if receipt.exists():
            answer = read_json(receipt)
            if answer.get('request') != rid or answer.get('manifest') != digest:
                raise ValueError('Response does not match this request')
            if answer.get('ok') is not True:
                return dict(ok=False, request=rid, status='unavailable', message='Refresh the file list.')
            if answer.get('op') != query['op']:
                raise ValueError('Operation mismatch')
            if query['op'] == 'list':
                files = [metadata(x) for x in answer['files'] if x['expires'] > now()]
                if len(files) > 32 or any(query['name'] is not None and x['name'] != query['name'] for x in files):
                    raise ValueError('Unexpected file list')
                return dict(ok=True, request=rid, files=files)
            return dict(ok=True, request=rid, **verify_file(base, answer, query))
        if now() - query['created'] >= 600000:
            return dict(ok=False, request=rid, status='expired')
        if time.monotonic() >= deadline:
            return dict(ok=False, request=rid, status='pending', message='Check this request with --status.')
        time.sleep(0.5)


def main():
    p = argparse.ArgumentParser(description=__doc__)
    mode = p.add_mutually_exclusive_group(required=True)
    mode.add_argument('--list', action='store_true')
    mode.add_argument('--get', metavar='FILE_ID')
    mode.add_argument('--status', metavar='REQUEST_ID')
    p.add_argument('--name', help='Exact file name for --list')
    p.add_argument('--sha256', help='Expected digest from --list for --get')
    p.add_argument('--wait', type=int, default=120)
    args = p.parse_args()
    if not 0 <= args.wait <= 600 or (args.name and not args.list) or (args.sha256 and not args.get):
        p.error('Use --name with --list, --sha256 with --get and --wait 0-600')
    base = inbox()
    rid = args.status if args.status is not None else request(
        base, 'list' if args.list else 'get', args.get, args.name,
        args.sha256.upper() if args.sha256 is not None else None)
    if args.status is None and args.wait:
        print('Request ID: ' + rid, file=sys.stderr, flush=True)
    result = status(base, rid, args.wait)
    print(json.dumps(result, ensure_ascii=False))
    return 0 if result.get('ok') else 2


if __name__ == '__main__':
    try:
        sys.exit(main())
    except (OSError, KeyError, TypeError, ValueError) as error:
        print(json.dumps(dict(ok=False, status='error', message=str(error)), ensure_ascii=False))
        sys.exit(1)
