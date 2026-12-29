"""Run the same cold-launch and rename sequence on each native scanner."""
from pathlib import Path
from datetime import datetime, timezone
import json
import os
import sqlite3
import subprocess
import sys
import tempfile
import uuid

repo = Path(__file__).resolve().parents[1]
exe = Path(sys.argv[1]).resolve()
build = (repo / 'Build').resolve()
assert build.is_relative_to(repo) and exe.is_relative_to(build)


def run(sandbox):
    def tid(n):
        return str(uuid.uuid5(uuid.NAMESPACE_DNS, 'session-tree.roots.' + str(n)))

    home = sandbox / 'Build' / 'fixture'
    codex = home / '.codex'
    codex.mkdir(parents=True)
    local = home / 'Documents' / 'Codex'
    second = home / 'Archive' / 'Codex'
    custom = home / 'Exports'
    day = '2026-06-25'
    a, b = local / day / 'same', second / day / 'same'
    empty = local / day / 'empty'
    paired = custom / day / 'from-hints'
    legacy = home / 'unrelated'
    internal = home / 'ReviewOnly' / 'Codex' / day / 'internal'
    for directory in [a, b, empty, paired, internal]:
        for name in ['outputs', 'work']:
            (directory / name).mkdir(parents=True)
    (a / 'outputs' / 'original.txt').write_text('first')
    # One session spans a deferred folder, hidden files and two attachment roots.
    # The duplicate hard link counts once. No external workspace is part of it.
    cache = a / 'work' / 'cache'
    cache.mkdir()
    (cache / 'big.dat').write_bytes(b'x' * 12000)
    os.link(cache / 'big.dat', cache / 'copy.dat')
    (cache / 'little.txt').write_bytes(b'x' * 30)
    (a / 'work' / '.hidden').write_bytes(b'x' * 4000)
    (a / 'outputs' / 'hello.txt').write_bytes(b'x' * 3000)
    for folder, size in [(codex / 'generated_images' / tid(0), 6000),
                         (codex / 'visualizations' / day.replace('-', '/') / tid(0), 5000)]:
        folder.mkdir(parents=True)
        (folder / 'item.bin').write_bytes(b'x' * size)
    (b / 'outputs' / 'kept.txt').write_text('second')
    (paired / 'work' / 'paired.md').write_text('known output hint')
    (internal / 'work' / 'excluded.txt').write_text('review only')
    legacy.mkdir()
    (legacy / 'excluded.txt').write_text('never scan the legacy cwd')

    def stamp(year):
        return int(datetime(year, 6, 25, 12, tzinfo=timezone.utc).timestamp())

    def title_record(name, year):
        return json.dumps({'id': tid(1), 'thread_name': name, 'updated_at': f'{year}-06-25T12:00:00.1234567Z'})

    def check(phase):
        args = [str(exe), str(home), phase]
        if os.name == 'nt':
            args.append(str(build))
        subprocess.run(args, cwd=sandbox, check=True)

    db = sqlite3.connect(codex / 'state_5.sqlite')
    settings = sqlite3.connect(codex / '.codex-global-state.sqlite')
    try:
        db.execute('create table threads(id,cwd,name,title,thread_source,updated_at,created_at,archived)')
        for n, directory in enumerate([a, b, empty, custom, legacy, internal]):
            path = str(directory)
            if os.name == 'nt' and n == 1:
                path = '\\\\?\\' + path.lower()
            db.execute('insert into threads values (?,?,?,?,?,?,?,0)', (
                tid(n), path, ['同名', '同名', '空会话', '根据输出路径匹配', '旧版会话', '后台审核'][n],
                '旧标题', 'guardian_review' if n == 5 else 'user', stamp(2026 if n == 1 else 2025), stamp(2025)))
        db.commit()
        image = codex / 'generated_images' / tid(4)
        image.mkdir(parents=True)
        (image / 'proof.png').write_bytes(b'sample')
        settings.execute('create table settings(scope,key,value)')
        for key, value in {
            'projectless-thread-ids': [tid(i) for i in range(5)],
            'electron-owner-value:thread-workspace-root-hints:example': {tid(3): str(custom)},
            'electron-owner-value:thread-projectless-output-directories:example': {tid(3): str(paired / 'outputs')}
        }.items():
            settings.execute('insert into settings values (?,?,?)', ('fixture', key, json.dumps(value)))
        settings.commit()
        check('multi-initial')
        # A review in a different root becomes the newest row. Only the title
        # index has seen the rename so far. Older duplicate records can arrive late.
        db.execute('update threads set updated_at=? where id=?', (stamp(2032), tid(5)))
        db.commit()
        (codex / 'session_index.jsonl').write_text(
            title_record('首次改名', 2027) + '\n' + title_record('过期记录', 2024) + '\n', encoding='utf-8')
        check('multi-renamed')
        db.execute('update threads set name=?,updated_at=? where id=?', ('再次改名', stamp(2028), tid(1)))
        db.commit()
        check('multi-restarted')

        # A new turn gets a new cwd, while the original outputs stay in place.
        # Test both remembered identity and a first launch with only paired hints.
        moved = local / day / 'moved'
        moved.mkdir()
        (moved / 'now.txt').write_bytes(b'new')
        db.execute('update threads set cwd=? where id=?', (str(moved), tid(1)))
        db.commit()
        check('multi-moved')
        for key, path in [('thread-workspace-root-hints', second),
                          ('thread-projectless-output-directories', b / 'outputs')]:
            settings.execute('insert into settings values (?,?,?)', ('fixture', key, json.dumps({tid(1): str(path)})))
        settings.commit()
        check('multi-hint')
        db.execute('create table project_roots(path text)')
        db.execute('insert into project_roots values (?)', (str(b / 'project'),))
        db.commit()
        check('multi-protected')
        db.execute('delete from project_roots')
        db.commit()
        b.rename(home / 'original-directory')
        (b / 'outputs').mkdir(parents=True)
        (b / 'outputs' / 'kept.txt').write_bytes(b'unrelated')
        check('multi-reused')
    finally:
        db.close()
        settings.close()


with tempfile.TemporaryDirectory(prefix='roots-', dir=exe.parent) as tmp:
    run(Path(tmp).resolve())
