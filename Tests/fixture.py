"""Local fixture for macOS UI checks. All paths are inside the build directory."""
from pathlib import Path
import os, time, json, sqlite3, uuid, sys, shlex
home=Path(sys.argv[1]).resolve()
assert home == Path.cwd().resolve()/'Build'/'fixture' and home != Path.home()
home.mkdir(exist_ok=True,parents=True)
codex=home/'.codex'
codex.mkdir(exist_ok=True)
db=sqlite3.connect(codex/'state_8.sqlite')
db.execute('create table if not exists threads(id text, cwd text, name text, title text, source text, thread_source text, updated_at int)')
if 'archived' not in [r[1] for r in db.execute('pragma table_info(threads)')]:
 db.execute('alter table threads add column archived integer not null default 0')
db.execute('delete from threads')
history=sqlite3.connect(codex/'thread_history_1.sqlite')
history.execute("create table if not exists thread_items(thread_id text, item_type text, item_json text)")
history.execute("delete from thread_items")
names=['整理访谈记录与自动化脚本','制作秋季摄影作品集','分析读书笔记中的关键词','为移动端设计一组天气图标','毕业设计答辩材料与演讲稿','整理这个月的收支明细','生成项目流程图','整理播客剪辑素材','把长文档拆分成可编辑的章节','提取 PDF 表格中的数据','空会话','未能匹配标题','自动整理资料']
def put(f,content='测试文件'):
 f.parent.mkdir(exist_ok=True,parents=True); f.write_text(content)
for i,title in enumerate(names):
 tid=str(uuid.uuid5(uuid.NAMESPACE_DNS,'codex-tree.test.'+str(i)))
 day='2026-12-'+str(28-i).zfill(2)
 root=home/'Documents/Codex'/day/('chat-'+str(i))
 work=root/'work'; out=root/'outputs'
 for p in [work,out]: p.mkdir(exist_ok=True,parents=True)
 def item(k,**kwargs):
  history.execute('insert into thread_items values(?,?,?)',(tid,k,json.dumps(dict(status='completed',**kwargs))))
 if i!=11:
  db.execute('insert into threads(id,cwd,name,title,source,thread_source,updated_at) values(?,?,?,?,?,?,?)',(tid,str(root),title,'备用标题','vscode','automation' if i==12 else 'user',int(time.time())-i*86400))
 if i==0:
  db.execute('insert into threads(id,cwd,name,title,source,thread_source,updated_at) values(?,?,?,?,?,?,?)',(str(uuid.uuid4()),str(root),'内部审核','内部审核','subagent','guardian_review',int(time.time())+100000))
  put(out/'访谈纪要.md','# 访谈纪要\n\n## 导览\n\n1. 研究目标\n2. 访谈主题\n3. 可复用的观察')
  put(out/'关键词统计.csv','主题,次数\n阅读,31\n整理,22')
  put(work/'clean_notes.py','''from pathlib import Path

def clean(line):
    """去掉空白，保留原有分段。"""
    return line.strip()

folder = Path("notes")
for item in folder.glob("*.md"):
    lines = item.read_text().splitlines()
    print([clean(s) for s in lines])
''')
  put(work/'cache/.tmp','a')
  put(work/'cache/slow.py','a')
  put(work/'notes/访谈纪要.md','测试同名文件')
  put(work/'.hidden.py','hidden')
  script=home/'Desktop/提取 关键词.py'
  put(script,'print("hello")')
  put(home/'Desktop/只读文件.txt','original')
  manual=home/'Desktop/自选文件夹/笔记.md'
  put(manual)
  item('commandExecution',cwd=str(root),exitCode=0,command='/bin/zsh -lc '+shlex.quote('cat > "$HOME/Desktop/提取 关键词.py" <<\'PY\'\nprint("hello")\nPY\ncat "$HOME/Desktop/只读文件.txt"'))
  item('commandExecution',cwd=str(root),exitCode=1,command='echo failed > "$HOME/Desktop/只读文件.txt"')
  item('fileChange',changes=[{'path':str(home/'Desktop/已移动.txt'),'kind':{'type':'add'}},{'path':str(home/'Desktop/只读文件.txt'),'kind':{'type':'delete'}}])
  item('userMessage',text='echo test > /tmp/ignored.py')
  if not (work/'alias').is_symlink(): (work/'alias').symlink_to(home,target_is_directory=True)
 elif i!=10:
  for n in range(1+(i*7)%18): put((work if n%2 else out)/('文件%d.'%n+['md','csv','py','json','txt','jpg','pdf','zip'][(i+n)%8]))
 if i==3: put(codex/'generated_images'/tid/'image.png')
 for p in [root,*root.rglob('*')]:
  if p.is_symlink(): continue
  os.utime(p, (time.time()-i*86400,time.time()-i*86400))
db.commit();history.commit()
