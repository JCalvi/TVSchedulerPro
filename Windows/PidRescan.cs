using System.Xml.Linq;

sealed partial class Classic
{
    // Broadcast names can repeat or differ from the user's channel names.
    internal static Channel? PidMatch(Channel saved,Channel[] found)
    {
        var matches=found.Where(c=>c.Mux==saved.Mux&&c.ProgramId==saved.ProgramId).ToArray();
        if(matches.Length!=1)return null;
        var scan=matches[0];
        if(scan.Video is not (-1 or >=16 and <8191)||scan.Audio is not (-1 or >=16 and <8191)
            ||(scan.Video<0&&scan.Audio<0)||(saved.Video>0&&scan.Video<0)||(saved.Audio>0&&scan.Audio<0)
            ||(scan.Audio>0&&scan.AudioType is not (1 or 2)))return null;
        return saved with {Video=scan.Video,Audio=scan.Audio,AudioType=scan.AudioType};
    }

    static string PidLabel(Channel c)
    {
        var video=c.Video>0?c.Video.ToString():"–";
        var audio=c.Audio>0?$"{c.Audio} {(c.AudioType==2?"AC3":"MPEG")}":"–";
        return $"{video} / {audio}";
    }

    async Task<IResult> ScanPids()
    {
        if(!post)return Go(Chan);
        var mux=(N("freq"),N("band"));
        var saved=S.Channels.Values.Where(c=>c.Mux==mux).OrderBy(c=>c.Name).ToArray();
        if(saved.Length==0)return Results.BadRequest();
        var found=await recorder.Scan(mux.Item1,mux.Item2);
        var rows=new XElement("results");
        foreach(var old in saved)
        {
            var next=PidMatch(old,found);
            var row=new XElement("row",A("name",old.Name),A("service",old.ProgramId),
                A("before",PidLabel(old)),A("after",next==null?"No reliable match":PidLabel(next)));
            if(next!=null&&old!=next)
            {
                var change=PidChange(old,next);
                row.Add(A("change",change));
            }
            rows.Add(row);
        }
        return Results.Content(rows.ToString(),"application/xml; charset=utf-8");
    }

    internal static string PidChange(Channel old,Channel next)=>new XElement("change",ChannelXml(old),ChannelXml(next)).ToString(SaveOptions.DisableFormatting);
    internal static State ApplyPids(State state,IEnumerable<string> selected)
    {
        var copy=new Dictionary<string,Channel>(state.Channels,state.Channels.Comparer);
        foreach(var value in selected)
        {
            var items=XElement.Parse(value).Elements("channel").Select(Import.Legacy).ToArray();
            if(items.Length!=2||!copy.TryGetValue(items[0].Name,out var saved)||saved!=items[0])
                throw new InvalidDataException("Channel settings changed. Rescan before applying updates.");
            copy[saved.Name]=PidMatch(saved,[items[1]])??throw new InvalidDataException("Invalid PID update.");
        }
        return state with {Channels=copy};
    }

    static string PidPanel(IEnumerable<Channel> channels)
    {
        var targets=string.Join(",",channels.Select(c=>c.Mux).Distinct().OrderBy(m=>m.Item1)
            .Select(m=>FormattableString.Invariant($"[{m.Item1},{m.Item2}]")));
        return $$$"""
        <dialog id="pidScan" aria-labelledby="pidTitle" style="max-width:min(95vw,850px);max-height:85vh;border:1px solid #8197aa;border-radius:10px;padding:22px">
          <h2 id="pidTitle">Rescan audio and video PIDs</h2>
          <p role="status" id="pidStatus"></p>
          <progress style="width:100%" id="pidProgress" value="0"></progress>
          <p id="pidNote">Nothing is saved until you apply the selected changes.</p>
          <form method="post" action="/servlet/ChannelDataRes?action=applyPids">
            <table style="width:100%;text-align:left;border-spacing:10px 5px">
              <thead><tr><th>Update</th><th>Channel</th><th>Service</th><th>Saved video / audio</th><th>Scanned video / audio</th></tr></thead>
              <tbody id="pidRows"></tbody>
            </table>
            <p style="text-align:right"><button type="button" id="pidDone">Stop scan</button>
              <button type="submit" id="pidApply" disabled>Apply selected changes</button></p>
          </form>
        </dialog>
        <script>
        (()=>{
          const targets=[{{{targets}}}], dialog=document.getElementById('pidScan');
          const get=id=>dialog.querySelector('#pid'+id);
          const status=get('Status'), progress=get('Progress'), rows=get('Rows'), apply=get('Apply'), done=get('Done');
          let busy=false, stop=false;
          const refresh=()=>{apply.disabled=busy||!rows.querySelector('input:checked')};
          rows.addEventListener('change',refresh);
          done.onclick=()=>{
            if(!busy){dialog.close();return}
            stop=true;done.disabled=true;done.textContent='Stopping after this frequency…';
          };
          dialog.oncancel=e=>{if(busy){e.preventDefault();done.click()}};
          dialog.querySelector('form').onsubmit=()=>{apply.disabled=true};
          document.addEventListener('click',async e=>{
            const link=e.target.closest('a[href]');
            if(!link||link.pathname!='/servlet/ChannelDataRes'||new URL(link.href).searchParams.get('action')!=='08')return;
            e.preventDefault();
            if(busy)return;
            busy=true;stop=false;rows.replaceChildren();refresh();
            done.disabled=false;done.textContent='Stop scan';
            progress.max=targets.length||1;progress.value=0;
            dialog.showModal();
            let changes=0,missing=0,failed=0;
            for(const [freq,band] of targets){
              if(stop)break;
              const start=Date.now();
              const tick=()=>status.textContent='Scanning '+(progress.value+1)+' of '+targets.length+' · '+freq+' kHz · '+Math.floor((Date.now()-start)/1000)+' s';
              tick();const timer=setInterval(tick,1000);
              try{
                const res=await fetch(link.href,{method:'POST',body:new URLSearchParams({freq,band})});
                const xml=new DOMParser().parseFromString(await res.text(),'application/xml');
                if(!res.ok||xml.documentElement.nodeName!=='results')throw Error('Scan failed');
                for(const item of xml.querySelectorAll('row')){
                  const row=rows.insertRow(), cell=row.insertCell(), attr=k=>item.getAttribute(k);
                  if(attr('change')){
                    const box=document.createElement('input');
                    box.type='checkbox';box.checked=true;box.name='pid'+changes++;box.value=attr('change');
                    box.setAttribute('aria-label','Update '+attr('name'));cell.append(box);
                  }else if(attr('after')==='No reliable match')missing++;
                  else cell.textContent='Same';
                  for(const key of ['name','service','before','after'])row.insertCell().textContent=attr(key);
                }
              }catch{
                failed++;
                const cell=rows.insertRow().insertCell();cell.colSpan=5;
                cell.textContent=freq+' kHz scan failed. Check tuner availability and connection.';
              }finally{clearInterval(timer);progress.value++}
            }
            busy=false;refresh();done.disabled=false;done.textContent='Close';
            status.textContent=targets.length===0?'No configured channels.':
              (stop?'Stopped':'Finished')+' · '+progress.value+' of '+targets.length+' frequencies · '+changes+' changed · '+missing+' unmatched · '+failed+' failed';
          },true);
        })();
        </script>
        """;
    }
}
