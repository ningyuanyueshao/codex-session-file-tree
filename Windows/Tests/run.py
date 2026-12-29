"""Run the upstream fixture unchanged under an isolated Build/fixture."""
import json
from datetime import datetime
import os
from pathlib import Path
import runpy
import sqlite3
import subprocess
import sys
import tempfile
from unittest.mock import patch
import uuid
import _winapi

root = Path.cwd().resolve()
exe = Path(sys.argv[1]).resolve()
build = (root / 'Build' / 'Windows').resolve()
assert exe.parent == build and build.is_relative_to(root)
screens = build / 'Previews'
screens.mkdir(exist_ok=True)


def run(sandbox):
    os.chdir(sandbox)
    home = sandbox / 'Build' / 'fixture'
    codex = home / '.codex'
    workspace = home / 'Documents' / 'Codex' / '2026-12-28' / 'chat-0'
    alias = workspace / 'work' / 'alias'

    # Windows symlinks can require Developer Mode. Substitute an unprivileged
    # directory junction after the fixture's recursive timestamp pass.
    with patch.object(sys, 'argv', ['fixture.py', str(home)]), patch.object(Path, 'symlink_to'):
        state = runpy.run_path(str(root / 'Tests' / 'fixture.py'))
        for value in state.values():
            if isinstance(value, sqlite3.Connection):
                value.close()
    _winapi.CreateJunction(str(home / 'Desktop'), str(alias))

    def check(phase):
        subprocess.run([str(exe), str(home), phase, str(screens)], check=True)

    db = sqlite3.connect(codex / 'state_8.sqlite')
    tid = db.execute("select id from threads where cwd=? and thread_source='user'", (str(workspace),)).fetchone()[0]
    history = sqlite3.connect(codex / 'thread_history_1.sqlite')
    history.execute('insert into thread_items values (?,?,?)', (tid, 'commandExecution', json.dumps({
        'command': "echo 1 > 'bad\"path'; Get-Item foo", 'cwd': str(workspace), 'exitCode': 0, 'status': 'completed'
    })))
    history.commit()
    history.close()
    db.execute("update threads set cwd=? where id=?", ('\\\\?\\' + str(workspace).lower(), tid))
    db.execute("create temp table original as select * from threads where id=?", (tid,))
    db.commit()
    check('initial')
    db.execute("update threads set archived=1 where id=?", (tid,))
    db.commit()
    check('archive')
    db.execute('delete from threads where id=?', (tid,))
    db.commit()

    for folder in (codex / 'generated_images' / tid, codex / 'visualizations' / '2026/12/28' / tid):
        folder.mkdir(parents=True, exist_ok=True)
        (folder / 'fixture.png').write_bytes(b'fixture')
    check('deleted')

    def reject(statement, *params):
        db.execute(statement, params)
        db.commit()
        check('protected')

    reject('insert into threads select * from original')
    reject('update threads set cwd=? where id=?', (str(home / 'Desktop')), tid)
    reject('update threads set cwd=?,id=? where id=?', str(workspace), str(uuid.uuid4()), tid)
    db.execute("delete from threads where cwd=? and thread_source='user'", (str(workspace),))
    db.execute("create table project_roots(path text)")
    reject('insert into project_roots values (?)', str(workspace / 'work' / 'project'))
    db.execute("delete from project_roots")
    db.commit()

    archived = codex / 'archived_sessions'
    archived.mkdir()
    record = archived / ('rollout-' + tid + '.jsonl')
    record.write_text('')
    check('protected')
    record.rename(home / 'archive.saved')
    index = codex / 'session_index.jsonl'
    index.write_text(json.dumps({'id': tid}))
    check('protected')
    index.write_text('invalid')
    check('protected')
    index.rename(home / 'index.saved')
    db.execute('begin exclusive')
    check('offline')
    db.rollback()
    newer = codex / 'state_100.sqlite'
    newer.write_text('invalid sqlite')
    check('offline')
    newer.rename(home / 'broken.saved')

    workspace.rename(home / 'old')
    workspace.mkdir()
    check('protected')
    workspace.rename(home / 'replacement')
    _winapi.CreateJunction(str(home / 'Desktop'), str(workspace))
    check('protected')
    workspace.rmdir()  # Junction only, in the private fixture.
    (home / 'old').rename(workspace)
    other = workspace.parents[1] / '2026-12-25' / 'chat-3'
    other_id = db.execute('select id from threads where cwd=?', (str(other),)).fetchone()[0]
    db.execute('delete from threads where id=?', (other_id,))
    db.commit()
    db.close()
    other.rename(home / 'removed')
    (codex / '.codex-global-state.json').write_text(json.dumps({
        'electron-owner-value:thread-workspace-root-hints:fixture': {other_id: str(workspace.parents[1])},
        'electron-owner-value:thread-projectless-output-directories:fixture': {other_id: str(other / 'outputs')}
    }))
    check('hints')


def management(sandbox):
    os.chdir(sandbox)
    home = sandbox / 'Build' / 'fixture'
    directory = home / '.codex'
    directory.mkdir(parents=True)
    root = home / 'Documents' / 'Codex' / '2026-12-28' / 'chat-0'
    root.mkdir(parents=True)
    tid = 'aaaa0000-1111-4444-8888-000000000000'
    generated = directory / 'generated_images' / tid
    generated.mkdir(parents=True)
    (generated / 'mock.png').write_bytes(b'picture')
    (root / 'keep.txt').write_text('keep')
    for name in ['state_5.sqlite', 'archive.mock', 'unarchive.mock', 'delete.mock']:
        db = sqlite3.connect(directory / name)
        db.execute('create table threads(id,cwd,title,updated_at,archived)')
        if name != 'delete.mock':
            db.execute('insert into threads values (?,?,?,?,?)',
                       (tid, str(root), '管理测试', 1790012345, int(name == 'archive.mock')))
        db.commit()
        db.close()
    subprocess.run([str(exe), str(home), 'manage', str(screens)], check=True)


def sample(sandbox):
    """Small deterministic, fictional library for the README screenshot."""
    os.chdir(sandbox)
    home = sandbox / 'Build' / 'fixture'
    codex = home / '.codex'
    codex.mkdir(parents=True)
    db = sqlite3.connect(codex / 'state_1.sqlite')
    db.execute('create table threads(id,cwd,title,updated_at,archived)')
    titles = ['整理访谈记录与自动化脚本', '制作秋季摄影作品集', '分析读书笔记中的关键词',
              '为移动端设计一组天气图标', '毕业设计答辩材料与演讲稿', '整理这个月的收支明细',
              '生成项目流程图', '整理播客剪辑素材', '把长文档拆分成可编辑的章节']
    names = ['interview-notes', 'photos', 'books', 'weather-icons', 'slides', 'budget', 'flow', 'podcast', 'chapters']
    files = [['访谈纪要.md', '关键词统计.csv', 'clean_notes.py', 'merge_notes.py', '访谈提纲.txt'],
             ['合集.pdf', '底片.zip', '树影.jpg', '湖畔.jpg'], ['摘录.md', '分析.py', '结果.csv'],
             ['晴.png', '阴.png', '多云.png', '雪.png', '霾.png', '雨.png', '绘制.py'],
             ['演示.pptx', '演讲稿.docx', '摘要.md'], ['收支.xlsx', '账本.csv', '汇总.py'],
             ['流程.svg', '生成.py', '说明.md'], ['片头.mp3', '旁白.wav', '素材.txt', '裁剪.py'],
             ['第一章.md', '第二章.md', '拆分.py']]
    for i, title in enumerate(titles):
        folder = home / 'Documents' / 'Codex' / f'2026-06-{25-i:02}' / names[i]
        stamp = int(datetime(2026, 6, 25-i, 13, 34).timestamp())
        tid = str(uuid.uuid5(uuid.NAMESPACE_DNS, 'session-tree.windows.' + names[i]))
        for j, name in enumerate(files[i]):
            area = 'outputs' if j < 2 or i == 3 and j < 6 else 'work'
            path = folder / area / name
            path.parent.mkdir(exist_ok=True, parents=True)
            path.write_bytes(b' ' * [4000, 5000, 4000, 5000, 6000, 3000, 2000][j])
            modified = stamp - (j if j < 2 else j-2)*240
            os.utime(path, (modified, modified))
        for directory in [folder, *folder.iterdir()]:
            os.utime(directory, (stamp, stamp))
        db.execute('insert into threads values (?,?,?,?,0)', (tid, str(folder), title, stamp))
    db.commit()
    subprocess.run([str(exe), str(home), 'remember', str(screens)], check=True)
    db.execute('delete from threads where title=?', (titles[3],))
    db.commit()
    db.close()
    subprocess.run([str(exe), str(home), 'sample', str(screens)], check=True)


if __name__ == '__main__':
    os.environ['PYTHONUTF8'] = '1'
    for scenario in (run, sample, management):
        with tempfile.TemporaryDirectory(dir=build, prefix='t') as tmp:
            try:
                scenario(Path(tmp).resolve())
            finally:
                os.chdir(root)
    subprocess.run([sys.executable, '-X', 'utf8', str(root / 'Compatibility' / 'multi_root.py'), str(exe)], check=True)
    print('PASS isolated Windows regression suite')
