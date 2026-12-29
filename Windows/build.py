"""Build with the C# compiler shipped with .NET Framework. No package restore."""
import argparse
import json
import os
from pathlib import Path
import plistlib
import re
import subprocess
import zipfile

HERE = Path(__file__).resolve().parent
ROOT = HERE.parent
BUILD = ROOT / 'Build' / 'Windows'
VERSION = plistlib.loads((ROOT / 'Info.plist').read_bytes())['CFBundleShortVersionString']
EXE = BUILD / '会话文件树.exe'


def rules():
    """Use the Swift declarations as the canonical catalog; fail on schema drift."""
    source = ROOT / 'Source'
    index = (source / 'Index.swift').read_text(encoding='utf-8')
    browse = (source / 'Browse.swift').read_text(encoding='utf-8')

    def extract(pattern, text):
        match = re.search(pattern, text, re.S)
        if not match:
            raise ValueError('Check Windows/build.py against Source: ' + pattern)
        return match[1]

    def labels(text):
        return dict(re.findall(r'(\w+)\s*=\s*"([^"]+)"', text))

    scopes = labels(extract(r'enum Scope[^{]*\{(.*?)var filter', browse))
    areas = labels(extract(r'enum Area[^{]*\{(.*?)\}', index))
    kinds = labels(extract(r'enum FileType[^{]*\{(.*?)init\(', index))
    filters = dict(re.findall(r'case\s+\.(\w+):\s*return\s+\.(\w+)', browse))
    suffixes = {}
    for sequence, kind in re.findall(r'case\s+((?:\s*"[^"]+"\s*,?)+):\s*self\s*=\s*\.(\w+)', index):
        for ext in re.findall(r'"([^"]+)"', sequence):
            if ext in suffixes:
                raise ValueError('Duplicate extension: ' + ext)
            suffixes[ext] = kind
    if (set(scopes) - set(filters) != {'tree', 'automation', 'recent', 'outputs', 'outside', 'starred', 'deleted'}
            or set(filters.values()) != set(kinds) or set(suffixes.values()) | {'other'} != set(kinds)
            or len(suffixes) != len(re.findall(r'"\w+"', extract(r'switch .*?lowercased\(\).*?\{(.*?)default:', index)))
            or set(areas) != {'outside', 'session', 'outputs', 'work', 'image', 'visualization', 'other'}):
        raise ValueError('Swift scopes or categories changed. Update the Windows adapter and tests.')
    deferred = extract(r'let deferred:\s*Set<String>\s*=\s*\[(.*?)\]', index)
    cap = int(extract(r'result.entries.count\s*>=\s*([\d_]+)', index))
    depth = int(extract(r'depth\s*>\s*(\d+)', index))
    big = int(extract(r'items.count\s*>\s*(\d+)', index))
    q = lambda s: json.dumps(s, ensure_ascii=False)
    table = lambda d: ',\n'.join('            { %s, %s }' % (q(k), q(v)) for k, v in d.items())
    code = ['using System.Collections.Generic;',
            '[assembly: System.Reflection.AssemblyTitle("会话文件树")]',
            '[assembly: System.Reflection.AssemblyVersion("%s")]' % VERSION,
            'namespace SessionTree { static class Rules {',
            '    public const int Limit = %d, Depth = %d, Large = %d;' % (cap, depth, big),
            '    public static readonly string[] Order = { %s };' % ', '.join(map(q, scopes)),
            '    public static readonly HashSet<string> Deferred = new HashSet<string> { %s };' % deferred.strip()]
    for name, mapping in [('Scopes', scopes), ('Areas', areas), ('Types', filters), ('Extensions', suffixes)]:
        code.append('    public static readonly Dictionary<string,string> %s = new Dictionary<string,string> {\n%s\n    };'
                    % (name, table(mapping)))
    code.append('} }')
    (BUILD / 'Rules.g.cs').write_text('\n'.join(code), encoding='utf-8-sig')


def run_checked(command, cwd):
    if os.getenv('GITHUB_ACTIONS') != 'true':
        return subprocess.run(command, check=True, cwd=cwd)
    # Surface the actual compiler or isolated test error in the check summary.
    result = subprocess.run(command, cwd=cwd, stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
    lines = result.stdout.decode('utf-8', errors='replace').splitlines()
    for line in lines:
        print(line)
    if result.returncode:
        errors = [s for s in lines if re.search(r'error CS\d+|Exception:|Error:|FAILED:|Mock failed:', s)]
        for detail in (errors or lines[-1:])[:4]:
            print('::error::' + detail[:500].replace('%', '%25'))
        result.check_returncode()


def compile_cs(target, files, *options, console=False):
    fx = Path(os.environ['WINDIR']) / 'Microsoft.NET' / 'Framework64' / 'v4.0.30319'
    args = [str(fx / 'csc.exe'), '/nologo', '/codepage:65001', '/utf8output', '/optimize+', '/warnaserror+',
            '/target:' + ('exe' if console else 'winexe'), '/out:' + str(target)]
    args.extend('/reference:' + str(fx / 'WPF' / (name + '.dll'))
                for name in ('WindowsBase', 'PresentationCore', 'PresentationFramework'))
    args.extend(['/r:System.Xaml.dll', '/r:System.Web.Extensions.dll', '/r:System.Windows.Forms.dll'])
    run_checked(args + list(options) + list(map(str, files)), cwd=HERE)


def build(test=False):
    BUILD.mkdir(exist_ok=True, parents=True)
    rules()
    ico = BUILD / 'SessionTree.ico'
    make_icon = BUILD / 'MakeIcon.exe'
    compile_cs(make_icon, [HERE / 'Tools' / 'MakeIcon.cs'], '/resource:Logo.xaml,Logo.xaml', console=True)
    subprocess.run([str(make_icon), str(ico)], check=True)
    files = sorted((HERE / 'Source').glob('*.cs')) + [BUILD / 'Rules.g.cs']
    options = ['/win32icon:' + str(ico), '/win32manifest:app.manifest',
               '/resource:Logo.xaml,Logo.xaml', '/resource:Main.xaml,Main.xaml']
    compile_cs(EXE, files, *options)
    print(EXE)
    if test:
        checks = BUILD / 'Checks.exe'
        compile_cs(checks, files + sorted((HERE / 'Tests').glob('*.cs')),
                   *options, '/main:SessionTree.Checks', '/define:TEST',
                   '/resource:../Compatibility/browse.json,browse.json', console=True)
        run_checked([os.sys.executable, '-X', 'utf8', str(HERE / 'Tests' / 'run.py'), str(checks)], cwd=ROOT)


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('--test', action='store_true')
    parser.add_argument('--package', action='store_true')
    args = parser.parse_args()
    build(args.test or args.package)
    if args.package:
        release = ROOT / 'Build' / 'release' / ('Codex-Session-Tree-v%s-Windows.zip' % VERSION)
        release.parent.mkdir(exist_ok=True, parents=True)
        with zipfile.ZipFile(release, 'w', zipfile.ZIP_DEFLATED) as archive:
            archive.write(EXE, EXE.name)
            archive.write(HERE / 'README.md', 'Windows 使用说明.md')
        with zipfile.ZipFile(release) as archive:
            if archive.testzip() or archive.read(EXE.name) != EXE.read_bytes():
                raise RuntimeError('Windows package verification failed')
        print(release)
