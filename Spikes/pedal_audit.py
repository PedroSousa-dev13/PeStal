"""Run from the repo root. Compare deterministic native renders for each PeStal pedal."""
import ctypes as c, math, wave, array, csv, random, tempfile, pathlib, hashlib, sys
root=pathlib.Path(__file__).resolve().parents[1]
dll=root/'Stompbox/build/stompbox-capi/Release/stompbox-capi.dll'
lib=c.CDLL(str(dll))
P,F,I,S=c.c_void_p,c.c_float,c.c_int,c.c_char_p
def api(n,t,*args):
    f=getattr(lib,n)
    f.argtypes=args
    f.restype=t
    return f
create=api('CreateProcessor',P,c.c_wchar_p)
init=api('InitProcessor',None,P,F)
send=api('HandleCommand',None,P,S)
process=api('Process',None,P,P,P,c.c_uint)
delete=api('DeleteProcessor',None,P)
plugin=api('CreatePlugin',P,P,S)
count=api('GetPluginNumParameters',c.c_size_t,P)
param=api('GetPluginParameter',P,P,c.c_size_t)
name=api('GetParameterName',S,P)
kind=api('GetParameterType',I,P)
advanced=api('GetParameterIsAdvanced',c.c_bool,P)
output=api('GetParameterIsOutput',c.c_bool,P)
lo,hi,val=[api('GetParameter'+n,F,P) for n in ('MinValue','MaxValue','Value')]
setval=api('SetParameterValue',None,P,F)
pedals='AutoWah BEQ-7 Boost Chorus Compressor ConvoReverb Delay Distortion EQ-7 Flanger Fuzz HighLow NoiseGate Octave Phaser PitchShift Plate Reverb Screamer Shimmer SimpleGate Spring Tremolo Vibrato Wah'.split()
rate=48000
block=480
rand=random.Random(938)
def sample(i):
    t=i/rate
    v=math.sin(t*2*math.pi*110)+.3*math.sin(t*2*math.pi*1320)+.2*rand.uniform(-1,1)
    return v*([.0001,.008,.1,.48,.001,.18,.0,.35,.00003,.12]+[0]*10)[i//4800]
source=[(F*block)(*(sample(i+j) for j in range(block))) for i in range(0,rate*2,block)]
def render(ident,idx=None,x=None,ir=0):
    uid=f'{effect}_{ident}'
    obj=plugin(proc,uid.encode())
    assert obj
    for cmd in ('SetChain Input '+uid,'SetParam '+uid+' Enabled 1'):
        send(proc,cmd.encode())
    if effect=='ConvoReverb':
        send(proc,f'SetParam {uid} Impulse "test{ir}"'.encode())
    if effect=='PitchShift': send(proc,f'SetParam {uid} Shift 7'.encode())
    if idx is not None:
        ptr=param(obj,idx)
        setval(ptr,x)
        x=val(ptr)
    y=(F*block)()
    buf=array.array('f')
    for b in source:
        process(proc,b,y,block)
        buf.frombytes(bytes(y))
    assert all(map(math.isfinite,buf)),uid
    return buf,x,obj
def difference(a,b):
    if a==b:return 0
    return math.sqrt(sum((x-y)**2 for x,y in zip(a,b))/len(a))
def audit():
    init(proc,rate)
    api('SetMaxAudioBufferSize',None,P,c.c_uint)(proc,block)
    send(proc,b'SetGlobalChain MasterChain MasterIn Chain Input Chain Output MasterChain MasterOut')
    base,_,obj=render(1)
    repeat=render(2)[0]
    floor=difference(base,repeat)
    for i in range(count(obj)):
        q=param(obj,i)
        if output(q): continue
        k=kind(q)
        mn,mx=lo(q),hi(q)
        if k==5:
            a,b=base,render(3+i*2,ir=1)[0]
            x,y='test0','test1'
        else:
            x,y=(mn,mx) if k in (1,2,4,6) else (mn+.18*(mx-mn),mn+.82*(mx-mn))
            a,x,_=render(3+i*2,i,x)
            b,y,_=render(4+i*2,i,y)
        d=difference(a,b)
        status='PASS' if x!=y and d>max(1e-8,5*floor) else 'REVIEW'
        row=[effect,name(q).decode(),advanced(q),k,mn,mx,x,y,floor,d,status]
        writer.writerow(row)
        stream.flush()
        print(*row,flush=True)
def tails():
    init(proc,rate)
    api('SetMaxAudioBufferSize',None,P,c.c_uint)(proc,block)
    send(proc,b'SetGlobalChain MasterChain MasterIn Chain Input Chain Output MasterChain MasterOut')
    for num,(seconds,mix) in enumerate(((.5,100),(4,100),(4,0))):
        uid=f'{effect}_{num+1}'
        obj=plugin(proc,uid.encode())
        for cmd in ('SetChain Input '+uid, f'SetParam {uid} Enabled 1', f'SetParam {uid} Time {seconds}', f'SetParam {uid} Blend {mix}'):
            send(proc,cmd.encode())
        y=(F*block)()
        zero=(F*block)()
        pulse=(F*block)(.5)
        for _ in range(100): process(proc,zero,y,block)
        buf=array.array('f')
        for b in range(200):
            process(proc,pulse if b==0 else zero,y,block)
            buf.frombytes(bytes(y))
        def energy(a,b):return 10*math.log10(max(1e-30,sum(x*x for x in buf[a:b])))
        print('IMPULSE',effect,seconds,mix,round(buf[0],6),round(energy(1,24000),2),round(energy(48000,96000),2),flush=True)

def check_timing():
    import time
    init(proc,rate)
    api('SetMaxAudioBufferSize',None,P,c.c_uint)(proc,block)
    send(proc,b'SetGlobalChain MasterChain MasterIn Chain Input Chain Output MasterChain MasterOut')
    zero=(F*block)()
    y=(F*block)()
    def impulse(idx,ms):
        uid=f'{effect}_{idx}'
        ob=plugin(proc,uid.encode())
        send(proc,f'SetChain Input {uid}'.encode())
        def setp(key,x):send(proc,f'SetParam {uid} {key} {x}'.encode())
        setp("Enabled",1)
        if effect=="ConvoReverb":
            setp("Impulse","test0")
            setp("Dry",0)
            setp("Wet",1)
        else:setp('Blend',100)
        setp('PreDelay',ms)
        for _ in range(100): process(proc,zero,y,block)
        data=[]
        for i in range(80):
            process(proc,zero if i else (F*block)(.5),y,block)
            data.extend(y)
        return next(i for i,v in enumerate(data) if abs(v)>1e-6)
    delta=impulse(2,50)-impulse(1,0)
    print("TIMING",effect,delta,"samples",flush=True)
    assert abs(delta-2400)<=1
    if effect!="Reverb": return
    folder=pathlib.Path(d)/'Presets'
    folder.mkdir(exist_ok=True)
    load=api('LoadPreset',None,P,S)
    busy=api('IsPresetLoading',c.c_bool,P)
    ob=plugin(proc,b'Reverb_1')
    controls={name(param(ob,i)).decode():param(ob,i) for i in range(count(ob))}
    for preset,ms in [('NewRig',75),('OldRig',0)]:
        path=folder/preset
        path.write_text(f'SetPreset {preset}\nSetChain Input Reverb_1\nSetParam Reverb_1 Time 2.5\n'+
            (f'SetParam Reverb_1 PreDelay {ms}\n' if ms else '')+'EndProgram\n')
        load(proc,preset.encode())
        for _ in range(1000):
            process(proc,zero,y,block)
            if not busy(proc):break
            time.sleep(.002)
        assert not busy(proc)
        actual=val(controls["PreDelay"])
        print("PRESET",preset,actual,val(controls["Time"]),flush=True)
        assert actual==ms and val(controls["Time"])==2.5

timing='--timing' in sys.argv
tail_test='--tails' in sys.argv
csv_file=root/('Spikes/pedal-recheck060.csv' if sys.argv[1:] else 'Spikes/pedal-audit060.csv')
with tempfile.TemporaryDirectory() as d, open('NUL' if timing or tail_test else csv_file,'w',newline='') as stream:
    writer=csv.writer(stream)
    writer.writerow('pedal control advanced type min max A B repeat_rms change_rms status'.split())
    folder=pathlib.Path(d)/'Reverb'
    folder.mkdir()
    for i in range(2):
        with wave.open(str(folder/f'test{i}.wav'),'wb') as w:
            w.setparams((1,2,rate,0,'NONE',''))
            w.writeframes(array.array('h',[0]*(100+i*450)+[16000]+[0]*128).tobytes())
    print(hashlib.sha256(dll.read_bytes()).hexdigest(),flush=True)
    targets=['Reverb','Plate','Shimmer','Spring']
    for effect in (targets+['ConvoReverb'] if timing else targets if tail_test else sys.argv[1:] or pedals):
        assert effect in pedals
        proc=create(d)
        try:
            if timing: check_timing()
            elif tail_test: tails()
            else: audit()
        finally:delete(proc)
