"""Prepare only the runtime files for the signed local macOS application."""
import json
import os
from pathlib import Path
import re
import shutil
import stat
import sys

# Match file components, never e.g. Microsoft.Data.Sqlite.dll.
sensitive = re.compile(r"(?:^|[._-])(?:dat|db\d*|sqlite\d*|pfx|pem|cer|key|p12|p8|"
                       r"preferences|passwords?|credentials?|secrets?|tokens?|env|cookies?)(?:$|[._-])", re.I)

def private(name):
    # The .NET driver libraries are code. A database bearing any
    # similar name, including its WAL/journal and backups, stays out.
    return name not in {"libe_sqlite3.dylib","Microsoft.Data.Sqlite.dll","SQLitePCLRaw.provider.e_sqlite3.dll",
                        "Microsoft.AspNetCore.Authentication.Cookies.dll"} and sensitive.search(name)

def plain(path, *, directory=False):
    if path.is_symlink():
        raise ValueError(f"不接受链接 {path}")
    test = stat.S_ISDIR if directory else stat.S_ISREG
    if not test(path.lstat().st_mode):
        raise ValueError(f"类型不符 {path}")
    return path

def location(arg, *, folder=False):
    p = Path(arg).absolute()
    for parent in reversed(p.parents):
        # macOS /tmp and /var are top-level aliases for /private.
        if parent not in (Path('/tmp'), Path('/var')):
            plain(parent, directory=True)
    return plain(p, directory=folder)

def inspect(folder, *, final=False):
    def fail(e):
        raise e
    for parent, dirs, files in os.walk(location(folder, folder=True), onerror=fail):
        for name in dirs + files:
            path = plain(Path(parent)/name, directory=name in dirs)
            if private(name) or (final and name.lower().endswith('.pdb')):
                raise ValueError(f"目录中有个人数据、设置或非发行文件，请先单独保存 {path}")

def put(source, dest):
    location(source)
    if private(source.name) or dest.exists() or dest.is_symlink():
        raise ValueError(f"不应放入应用 {source}")
    dest.parent.mkdir(parents=True, exist_ok=True)
    shutil.copy2(source, dest)

def helpers(target):
    source = location("Build/LocalService", folder=True)
    manifest = location(source/"Fenghuo.Server.deps.json")
    deps = json.loads(manifest.read_bytes())
    entries = deps["targets"][deps["runtimeTarget"]["name"]]
    service = target/'Services'
    files = {"Fenghuo.Server", manifest.name, "Fenghuo.Server.runtimeconfig.json"}
    for info in entries.values():
        for section in ("runtime", "native"):
            for filename in info.get(section, {}):
                name = Path(filename).name
                if name != "createdump" and not name.endswith((".dll", ".dylib")):
                    raise ValueError(f"未知运行时依赖 {name}")
                files.add(name)
    endpoints = "Fenghuo.Server.staticwebassets.endpoints.json"
    if (source/endpoints).is_file():
        files.add(endpoints)
    for name in sorted(files):
        put(source/name, service/name)

    # Only Vite's HTML entry and compiled assets. Development copies, source
    # maps, backups and operator data never enter the package.
    ui = location("Dashboard/dist", folder=True)
    out = service/'Dashboard/dist'
    put(ui/'index.html', out/'index.html')
    for asset in location(ui/'assets', folder=True).iterdir():
        if re.fullmatch(r"[A-Za-z0-9_-]+-[A-Za-z0-9_-]{6,}\.(?:js|css|woff2?|svg|png)", asset.name):
            put(asset, out/'assets'/asset.name)
    for link in re.findall(r'(?:href|src)="([^"]+)"', (out/'index.html').read_text()):
        if not re.match(r"^(?:\./|/admin/)?assets/[\w.-]+$",link):
            raise ValueError(f"未知中控资源 {link}")
        location(out/'assets'/Path(link).name)
    for filename in ('dist/index.js', 'package.json', 'package-lock.json'):
        put(Path('Adapters/DyHub')/filename, target/'Adapters/DyHub'/filename)
    put(Path('Tools/ClothLab/vendor/nb3/LICENSE'), target.parent/'Resources/Licenses/nb3-cloth-physics.txt')

def roster(path):
    """A services-only rebuild must never re-sign the retired three-body client.
    Unity's build gate checks the live prefab references. Here we also verify the
    payload it actually shipped, including the FBXs behind all twelve VAT kits.
    """
    from hashlib import sha256
    from mmap import mmap, ACCESS_READ
    assets = Path(__file__).resolve().parents[2] / 'Game/Assets'
    uniforms = assets/'Resources/Siege/FieldArmy'
    data = location(Path(path)/'Contents/Resources/Data', folder=True)
    marker = 'FourArmies-v1'
    def check(ok, item):
        if not ok:
            raise ValueError(f"该包与当前四国将士不匹配（{item}）。请运行 Build/macOS/local.sh 完整构建。")
    check(plain(uniforms/'Roster.txt').read_text().strip() == marker, '名单')
    assembly = location(data/'Managed/Assembly-CSharp.dll').read_bytes()
    for name in ('MarshalNations', 'MountedPikes', 'NationalInfantry'):
        check(name.encode() in assembly, name)
    seen = set()
    with location(data/'resources.assets').open('rb') as f, mmap(f.fileno(), 0, access=ACCESS_READ) as binary:
        for name in (marker, 'MarshalNations', 'MountedPikes', 'MarshalSeat',
                     'Marshal_Qi_v01', 'Marshal_Chu_v01', 'Marshal_Yan_v01'):
            check(binary.find(name.encode()) >= 0, name)
        for i, country in enumerate(('Qi', 'Chu', 'Yan', 'Zhao')):
            for j, role in enumerate(('Blade', 'Pike', 'Bow')):
                key = country+'_'+role
                body = role+('' if i==(1, 2, 0)[j] else '_'+country)+'_v01'
                fbx = plain(assets/'Art/NationalArmy'/key/(role+'.fbx'))
                digest = sha256(fbx.read_bytes()).hexdigest()
                profile = plain(uniforms/(key+'.asset')).read_text().splitlines()
                for k, v in (('nation', i), ('role', j), ('batch', body), ('bodyHash', digest)):
                    check(f'  {k}: {v}' in profile, key + ' ' + k)
                check(digest not in seen and binary.find(body.encode()) >= 0 and
                      binary.find(digest.encode()) >= 0, key)
                seen.add(digest)
    print('已核对四国军容、主将与轻骑名册，12 套步兵资源与当前 FBX 对应。')


if __name__ == "__main__":
    command, path = sys.argv[1:3]
    if command == "inspect":
        inspect(path)
    elif command == "clone":
        inspect(path)
        def skip(folder, names):
            if Path(folder) == Path(path)/'Contents':
                return {'Helpers'}
            return {'nb3-cloth-physics.txt'} if Path(folder) == Path(path)/'Contents/Resources/Licenses' else set()
        shutil.copytree(path, sys.argv[3], symlinks=True, ignore=skip)
    elif command == "roster":
        roster(path)
    elif command == "prepare":
        inspect(path)
        helpers(Path(path)/'Contents/Helpers')
    elif command == "verify":
        inspect(path, final=True)
    else:
        raise SystemExit('Unknown packaging action')
