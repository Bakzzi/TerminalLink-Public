"""Verify Desktop's source dependencies in a unified checkout, including ZIP builds."""
from pathlib import Path
import hashlib
import json
import sys
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]


def verify(root):
    desktop = root / 'desktop'
    manifest = json.loads((desktop / 'connector/source.json').read_text(encoding='utf-8'))
    pinned = {item['path']: item['sha256'] for item in manifest['files']}
    shared = manifest['sharedFiles']
    if len(pinned) != len(manifest['files']) or not shared:
        raise ValueError('duplicate or missing source pins')
    if not all(p.startswith('desktop/') for p in pinned) or not all(p.startswith('host/') for p in shared):
        raise ValueError('unexpected source directory')
    errors = []
    for name, digest in {**pinned, **shared}.items():
        path = root / name
        if path.resolve() != path or '..' in Path(name).parts:
            errors.append(name + ' (linked or invalid path)')
            continue
        data = path.read_bytes().replace(b'\r\n', b'\n')
        if hashlib.sha256(data).hexdigest() != digest:
            errors.append(name + ' (source differs from reviewed version)')
    for path in (desktop / 'connector').rglob('*.cs'):
        name = path.relative_to(root).as_posix()
        if name not in pinned:
            errors.append(name + ' (missing connector pin)')

    # A solution can contain both products. Check actual project inputs instead of
    # rejecting unrelated mobile changes or requiring one particular Git branch.
    used = set()
    for project in (desktop / 'TerminalLink.Desktop.csproj',
                    desktop / 'filebox/TerminalLink.FileBox.csproj',
                    desktop / 'tests/input-retry/InputRetry.csproj',
                    desktop / 'tests/request-records/Fixture.csproj'):
        tree = ET.parse(project)
        if tree.find('.//ProjectReference') is not None:
            errors.append(project.name + ' (unexpected project dependency)')
        refs = [item.get('Include', '') for item in tree.iter('Compile')]
        refs.extend(item.text or '' for item in tree.iter('ApplicationManifest'))
        for ref in refs:
            for file in ref.replace('\\', '/').split(';'):
                if not file:
                    continue
                path = (project.parent / file).resolve()
                if path.is_relative_to(desktop):
                    continue
                name = path.relative_to(root).as_posix()
                if name not in shared:
                    errors.append(name + ' (unexpected external dependency)')
                used.add(name)
    for name in sorted(shared.keys() - used):
        errors.append(name + ' (unused shared dependency)')
    return errors


def main():
    errors = verify(ROOT)
    for error in errors:
        print('FAIL: ' + error)
    if errors:
        return 1
    print('PASS: Desktop connector snapshots and shared host dependencies match reviewed sources.')
    return 0


if __name__ == '__main__':
    try:
        sys.exit(main())
    except (OSError, ValueError, KeyError, TypeError, ET.ParseError) as error:
        sys.exit('FAIL: could not verify Desktop source boundary: ' + str(error))
