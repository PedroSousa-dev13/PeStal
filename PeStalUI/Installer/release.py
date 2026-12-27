from pathlib import Path
import tempfile, subprocess, sys, os, shutil, hashlib, xml.etree.ElementTree as ET

installer = Path(__file__).resolve().parent
app = installer.parent
work = app.parent
version = ET.parse(app/'PeStalUI.csproj').findtext('.//Version')
out = Path(tempfile.mkdtemp(dir=installer, prefix=f'Windows-{version}-'))
print('Build directory:', out, flush=True)
def run(*args, cwd=app):
    print('>', *args, flush=True)
    subprocess.run(args, cwd=cwd, check=True)

def find_runtime():
    folders = []
    for env in ['ProgramFiles', 'ProgramFiles(x86)']:
        vs = Path(os.environ[env])/'Microsoft Visual Studio'
        folders.extend(vs.glob('*/*/VC/Redist/MSVC/14.*/x64/Microsoft.VC*.CRT'))
    files = ['msvcp140.dll','msvcp140_atomic_wait.dll','vcruntime140.dll','vcruntime140_1.dll']
    choices = [p for p in folders if all((p/f).is_file() for f in files)]
    if not choices: raise RuntimeError('Missing Visual Studio x64 CRT redistributable folder')
    latest = max(choices, key=lambda p:tuple(map(int,p.parents[1].name.split('.'))))
    return [latest/f for f in files]

def offline_checks():
    # The original harness writes test presets and WAVs. Compile a separate copy with a temporary profile.
    with tempfile.TemporaryDirectory(prefix='pt-') as name:
        base = Path(name)
        profile = base/'profile'
        profile.mkdir()
        def copy(file):
            target = base/file.relative_to(work)
            target.parent.mkdir(exist_ok=True,parents=True)
            shutil.copy2(file,target)
        for folder in ('PeStalUI','PeStalUI/Controls','PeStalUI/Views','PeStalUI/ViewModels',
                       'PeStalUI/Services','PeStalUI/Utilities','Spikes/InterfaceTests',
                       'Stompbox/StompboxUI/StompboxClient/StompboxAPI',
                       'Stompbox/StompboxUI/StompboxClient/StompboxAPIBase'):
            for path in (work/folder).iterdir():
                if path.suffix in ('.cs','.csproj','.axaml','.projitems','.manifest') and path.is_file(): copy(path)
        for path in (app/'Assets').rglob('*'):
            if path.is_file(): copy(path)
        for path in (work/'assets_reaproveitar').rglob('*'):
            if path.is_file(): copy(path)
        for rel in ('THIRD-PARTY-NOTICES.txt','Dependencies/NeuralAudio/THIRD-PARTY-NOTICES.txt',
                    'Dependencies/NeuralAudio/LICENSE','build/stompbox-capi/Release/stompbox-capi.dll'):
            copy(work/'Stompbox'/rel)
        redirected=set()
        old='Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)'
        for path in base.rglob('*.cs'):
            s=path.read_text(encoding='utf-8-sig')
            if old in s:
                redirected.add(path.name)
                s=s.replace(old, '@"'+str(profile)+'"')
            if path.parent.name=='InterfaceTests':
                s=s.replace('Path.GetTempPath()', '@"'+str(profile)+'"')
            path.write_text(s,encoding='utf-8')
        if not {'AudioService.cs','CaptureLibrary.cs','StompboxClient.cs','Program.cs'} <= redirected:
            raise RuntimeError('Test profile could not be isolated')
        models = work/'Stompbox/Dependencies/NeuralAudio/Utils/Models'
        samples = base/'pedal-samples'
        (samples/'other').mkdir(parents=True)
        shutil.copyfile(os.environ.get('PESTAL_TEST_CAPTURE', models/'BossLSTM-1x16.nam'),samples/'Drive.nam')
        shutil.copyfile(models/'BossLSTM-2x8.nam',samples/'other/Drive.nam')
        shutil.copyfile(models/'tw40_blues_deluxe_deerinkstudios.json',samples/'Fuzz.aidax')
        (samples/'broken.json').write_text('{}', encoding='utf-8')
        os.environ['PESTAL_TEST_MODELS'] = str(samples)
        test = base/'Spikes/InterfaceTests'
        run('dotnet','run','--project','InterfaceTests.csproj','-c','Release','--',str(out/'Screens'),cwd=test)

crt = find_runtime()
run(sys.executable,'-B','-m','unittest','discover','-s','Tests')
run('dotnet','build','PeStalUI.csproj','-c','Release')
offline_checks()
pub = out/'publish'
run('dotnet','publish','PeStalUI.csproj','-c','Release','-r','win-x64','--self-contained','true',
    '-p:PublishSingleFile=true','-p:IncludeNativeLibrariesForSelfExtract=true',
    '-p:EnableCompressionInSingleFile=true','-p:DebugType=None','-p:DebugSymbols=false',
    '-p:PublishTrimmed=false','-o',str(pub))
for path in crt: shutil.copy2(path,pub/path.name)
unexpected = [x.name for x in pub.glob('*.dll') if x.name.lower() not in {p.name.lower() for p in crt}]
if unexpected: raise RuntimeError(f'Additional DLLs need installer entries: {unexpected}')
for item in ET.parse(installer/'PeStal.wxs').iter():
    if item.tag.endswith('}File'):
        file = installer/item.get('Source').replace('$(var.PublishDir)',str(pub))
        if not file.is_file() or file.stat().st_size == 0: raise RuntimeError(f'Missing {file}')
msi = out/'PeStal.msi'
setup = out/'PeStal-Setup.exe'
bal = next((installer/'.wix/extensions/WixToolset.Bal.wixext').glob('*/wixext4/WixToolset.Bal.wixext.dll'))
run('wix','build','PeStal.wxs','-arch','x64','-d',f'PublishDir={pub}','-o',str(msi),cwd=installer)
run('wix','build','Setup.wxs','-ext',str(bal),'-d',f'MsiFile={msi}','-o',str(setup),cwd=installer)
checks = []
for p in (msi,setup):
    if p.stat().st_size < 1000000: raise RuntimeError(f'Unexpected package size for {p.name}')
    checks.append(hashlib.sha256(p.read_bytes()).hexdigest()+'  '+p.name)
(out/'SHA256SUMS.txt').write_text('\n'.join(checks)+'\n',encoding='ascii')
print('Windows installer built:',setup)
