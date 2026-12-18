"""Rebuild TVSP artwork with Inkscape 1.4 and Python 3. No external fonts."""
import pathlib, struct, subprocess, tempfile
root = pathlib.Path(__file__).resolve().parent
master = (root/'tvsp.svg').read_text().strip()
sizes = (16,20,24,32,40,48,64)
digits = [
 'M0 0H4V7H0Z','M1 1L3 0V7M1 7H5','M0 0H4V3.5H0V7H4',
 'M0 0H4V7H0M1 3.5H4','M0 0V4H4M4 0V7','M4 0H0V3.5H4V7H0',
 'M4 0H0V7H4V3.5H0','M0 0H4L1 7','M0 0H4V7H0ZM0 3.5H4','M4 3.5H0V0H4V7H0']
def status(kind,n):
    if kind=='running':
        return master.replace("stroke-width='4'","stroke-width='6'")
    bg,fg={'stopped':('#374457','white'),'capturing':('#c41232','white'),
           'pending':('#ffbb45','#151e2e'),'sleep':('#274d9b','white')}[kind]
    symbols={'stopped':'M26 30L46 50M46 30L26 50',
             'sleep':'M26 30H46L26 50H46',
             'pending':'M36 26V40L46 45'}
    if n:
        mark=''.join(f'<path transform="translate({(17 if n>=10 else 29)+i*24} 26) scale(3.6 4)" stroke-width="1.55" d="{digits[int(d)]}"/>' for i,d in enumerate(str(n)))
    elif kind=='capturing':
        mark='<circle cx="36" cy="40" r="13" fill="white" stroke="none"/>'
    else:
        mark=f'<path d="{symbols[kind]}" stroke-width="7"/>'
    return f"""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 72 72" fill="none" stroke-linejoin="round" stroke-linecap="round">
    <path d="M21 4L35 17L49 4M23 68H49" stroke="#56a3ed" stroke-width="6"/>
    <rect x="3" y="16" width="66" height="47" rx="9" fill="{bg}" stroke="#90d2ff" stroke-width="5"/>
    <g stroke="{fg}">{mark}</g></svg>"""

def ico(path,frames):
    header=struct.pack('<HHH',0,1,len(frames))
    offset=6+16*len(frames)
    for size,data in frames:
        assert struct.unpack('>II',data[16:24])==(size,size)
        header+=struct.pack('<BBBBHHII',size%256,size%256,0,0,1,32,len(data),offset)
        offset+=len(data)
    path.write_bytes(header+b''.join(data for _,data in frames))

if __name__=='__main__':
    (root/'tray').mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory() as temp:
        work=pathlib.Path(temp)
        commands=[]
        jobs=[]
        for kind,count in [('app',0),('running',0),('stopped',0),('capturing',6),('pending',10),('sleep',15)]:
            for n in range(count+1):
                name=kind+str(n or '')
                (work/(name+'.svg')).write_text(master if kind=='app' else status(kind,n))
                dims=sizes+(256,1024) if kind=='app' else sizes
                jobs.append((name,dims))
                for size in dims:
                    commands.append(f'file-open:{name}.svg;export-width:{size};export-height:{size};export-filename:{name}-{size}.png;export-do;file-close')
        subprocess.run(['inkscape','--shell'],cwd=work,input='\n'.join(commands)+'\nquit\n',text=True,check=True)
        for name,dims in jobs:
            frames=[(s,(work/f'{name}-{s}.png').read_bytes()) for s in dims]
            if name=='app':
                (root/'icon.png').write_bytes(frames.pop()[1])
                ico(root/'tvsp.ico',frames)
            else:
                ico(root/'tray'/(name+'.ico'),frames)
