"""Two songs made of nothing but sine waves, with charts, for the stack's site: songs.py FOLDER."""
import os, sys
import math, random, struct, subprocess, wave
os.chdir(sys.argv[1])


def song(name, title, bpm, bars, off=1.0):
    beat=60/bpm; length=off+bars*4*beat+2; sr=44100; n=int(length*sr); a=[0.0]*n
    scale=[0,3,5,7,10,12]; r=random.Random(name)
    for b in range(bars*4):
        t0=off+b*beat
        for f,dur,g in((60,.12,.7),(220*2**(scale[r.randrange(6)]/12),beat*.9,.25),(110*2**(scale[(b//8)%6]/12),beat*.9,.2)):
            s=int(t0*sr)
            for i in range(int(dur*sr)):
                if s+i<n: a[s+i]+=g*math.exp(-4*i/(dur*sr))*math.sin(2*math.pi*f*i/sr)
    w=wave.open(f'{name}.wav','wb'); w.setnchannels(1); w.setsampwidth(2); w.setframerate(sr)
    w.writeframes(b''.join(struct.pack('<h',int(max(-1,min(1,x*.7))*32000)) for x in a)); w.close()
    subprocess.run(['ffmpeg','-y','-loglevel','error','-i',f'{name}.wav','-ac','2','-c:a','libvorbis',f'{name}.ogg'],check=True)
    t=[f'TITLE:{title}','SUBTITLE:--OurTaiko E2E',f'BPM:{bpm}',f'WAVE:{name}.ogg',f'OFFSET:-{off}','DEMOSTART:4','']
    for course,level,div,dens in(('Oni',8,16,.75),('Hard',6,8,.8),('Normal',4,8,.45),('Easy',2,4,.7)):
        r=random.Random(name+course); body=[]; balloons=[]
        for b in range(bars):
            if b==bars//2: body.append('#GOGOSTART')
            if b==bars//2+4: body.append('#GOGOEND')
            if b%8==5: body.append('5000000000000008,'); continue
            if b%8==7: balloons.append(8 if course=='Oni' else 5); body.append('7000000000008000,'); continue
            if b==0: body.append('1'+'0'*(div-1)+','); continue
            body.append(''.join((r.choice('1121123') if i==0 else r.choice('112')) if (i%(div//4)==0 or r.random()<dens*.6) and r.random()<.9 else '0' for i in range(div))+',')
        t+=[f'COURSE:{course}',f'LEVEL:{level}',f"BALLOON:{','.join(map(str,balloons))}",'SCOREINIT:','SCOREDIFF:','','#START',*body,'#END','']
    open(f'{name}.tja','w').write('\n'.join(t))


song('e2e-short','E2E Short Run',160,14)
song('e2e-long','E2E Long Way',150,40)
