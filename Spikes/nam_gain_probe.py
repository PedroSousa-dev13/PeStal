"""Offline Windows probe. Run from repo root with a local .nam path."""
import ctypes as c, math, sys, tempfile, shutil, time
from pathlib import Path
lib=c.CDLL(str(Path('Stompbox/build/stompbox-capi/Release/stompbox-capi.dll').resolve()))
P=c.c_void_p
def api(name,ret,*args):
    fn=getattr(lib,name)
    fn.argtypes=args
    fn.restype=ret
    return fn
create=api('CreateProcessor',P,c.c_wchar_p)
init=api('InitProcessor',None,P,c.c_float)
send=api('HandleCommand',None,P,c.c_char_p)
process=api('Process',None,P,P,P,c.c_uint)
delete=api('DeleteProcessor',None,P)
n=480
wave=[math.sin(2*math.pi*i/240) for i in range(n)]
def rms(x):return math.sqrt(sum(v*v for v in x)/len(x))
def measure(level=.01):
    buf=c.c_float*n
    x=buf(*(v*level for v in wave))
    y=buf()
    for _ in range(80): process(p,x,y,n)
    return list(y)
def cmd(s):send(p,s.encode())
def test():
    api('SetMaxAudioBufferSize',None,P,c.c_uint)(p,4096)
    init(p,48000)
    cmd('SetGlobalChain MasterChain MasterIn Chain Input Chain Amp1 Chain Output MasterChain MasterOut')
    cmd('SetChain Amp1 NAM')
    cmd('SetParam NAM Enabled 1')
    cmd('SetParam NAM Model "Probe"')
    measure()
    time.sleep(1)
    if '--rates' in sys.argv:
        for factor in (1,2,4,1):
            init(p,48000*factor)
            size=n*factor
            buf=c.c_float*size
            x=buf(*(v*.01 for v in wave for _ in range(factor)))
            y=buf()
            process(p,x,y,size)
            time.sleep(.6)
            for _ in range(20):process(p,x,y,size)
            timings=[]
            for _ in range(100):
                start=time.perf_counter()
                process(p,x,y,size)
                timings.append(1000*(time.perf_counter()-start))
            level=rms(y)
            print("RATE",factor,"RMS",round(level,5),"median_ms",round(sorted(timings)[50],3),"over_10ms",sum(t>10 for t in timings),flush=True)
            assert math.isfinite(level) and level > .001
        return
    results={}
    for db in (-12,0,12,24):
        cmd(f'SetParam NAM Gain {db}')
        y=measure()
        results[db]=y
        a,b=[sum(t*f(2*math.pi*i/240) for i,t in enumerate(y))*2/n for f in (math.sin,math.cos)]
        residual=rms([t-a*wave[i]-b*math.cos(2*math.pi*i/240) for i,t in enumerate(y)])
        print('RESULT',db,rms(y),residual/rms(y),max(map(abs,y)),flush=True)
    cmd('SetParam NAM Gain 0')
    print('RESULT gain equivalence error',rms([a-b for a,b in zip(results[12],measure(.01*10**.6))])/rms(results[12]),flush=True)
    def compare(label, expected, tolerance=1e-5):
        actual=measure()
        error=rms([a-b for a,b in zip(actual,expected)])
        print("CHECK",label,"RMS",rms(actual),"error",error,flush=True)
        assert error<tolerance, label

    cmd('SetGlobalChain MasterChain MasterIn Chain Input SplitChain Split1 BranchChain Branch1 BranchChain Branch2 Chain Output MasterChain MasterOut')
    cmd('SetChain Split1 NAM AmpTone Level Cabinet')
    cmd('SetChain Branch1 NAM_2 AmpTone_2 Level_2 Cabinet_2 NAM_4')
    cmd('SetChain Branch2 NAM_3 AmpTone_3 Level_3 Cabinet_3')
    for suffix in ('','_2','_3'):
        cmd(f'SetParam NAM{suffix} Enabled 1')
        for plugin in ('AmpTone','Level','Cabinet'):
            cmd(f'SetParam {plugin}{suffix} Enabled 0')
    for db in (0,12,40):
        for suffix in ('_2','_3'):cmd(f'SetParam NAM{suffix} Gain {db}')
        compare(f'one BE100 + two empty at {db} dB',results[0])
    cmd('SetParam NAM_4 Enabled 1')
    cmd('SetParam NAM_4 Model "Probe"')
    compare('loaded pedal on empty branch',results[0])
    cmd('SetParam NAM Enabled 0')
    compare('all silent',[0]*n)
    cmd('SetParam NAM Enabled 1')
    cmd('SetParam NAM Model "MissingModel"')
    compare('no loaded heads with pedal still active',[0]*n)
    cmd('SetParam NAM_3 Gain 0')
    cmd('SetParam NAM_3 Model "Probe"')
    measure()
    compare('only last branch loaded',results[0])
    cmd('SetParam NAM Model "Probe"')
    measure()
    compare('two BE100s',[2*v for v in results[0]],2e-5)
    cmd('SetGlobalChain MasterChain MasterIn Chain Input Chain Amp1 Chain Output MasterChain MasterOut')
    cmd('SetChain Amp1 NAM_2')
    compare('empty standalone at +40 dB',[v*.01 for v in wave])

    # Oversampled device buffers can exceed the crossover's scratch space.
    size=8192+17
    api('SetMaxAudioBufferSize',None,P,c.c_uint)(p,size)
    init(p,192000)
    cmd('SetChain Amp1 NAMMulti')
    cmd('SetParam NAMMulti Enabled 1')
    cmd('SetParam NAMMulti Model "Probe"')
    buf=c.c_float*size
    x=buf(*(.02*math.sin(2*math.pi*i/240) for i in range(size)))
    y=buf(*([math.nan]*size))
    process(p,x,y,size)
    assert all(map(math.isfinite,y)) and rms(y)>0
    print('CHECK oversized NAMMulti block',size,rms(y),flush=True)
with tempfile.TemporaryDirectory() as d:
    folder=Path(d)/'NAM'
    folder.mkdir()
    shutil.copyfile(sys.argv[1],folder/'Probe.nam')
    p=create(d)
    try:test()
    finally:delete(p)
