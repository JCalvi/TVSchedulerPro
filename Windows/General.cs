using System.Text;
using System.Security.Cryptography;

sealed partial class Classic
{
    record Setting(string Key,string Label,string Default="",int Max=0,string[]? Choices=null,int Min=0,bool Toggle=false);
    static Setting ToggleSetting(string key,string label,bool on=false)=>new(key,label,on?"1":"0",Toggle:true);
    static readonly (string title,Setting[] rows)[] General=[
        ("Capture Settings",[
            new("capture.deftype","Default Capture Type","2",Choices:["TS-Full","DVR-MS","TS-Mux","Cyberlink MpgMux"]),
            new("capture.ring.mib","Tuner buffer (MiB)","50",256,Min:16),
            new("capture.capturefailedtimeout","Failed Capture Timeout","060",Choices:["1 minute","2 minutes","3 minutes","4 minutes"]),
            new("capture.path.details","Capture Details Path","none"),
            new("capture_tvnfo.path.details","Capture TvShow NFO Details Path","none"),
            new("capture_epnfo.path.details","Capture Episode NFO Details Path","none"),
            new("capture_art.path.details","Capture NFO Art Details Path","none"),
            ToggleSetting(MetadataCleanup.Option,"Auto remove orphaned capture episode XML/NFO files")]),
        ("Schedule Settings",[
            ToggleSetting("schedule.overlap","Allow Schedule Overlaps"),
            ToggleSetting("epg.showunlinked","Show Unlinked Schedules"),
            ToggleSetting("schedule.aachan","Add Channel to Auto-Add Matchlists",true),
            ToggleSetting("schedule.aarpt","Add Repeat=False to Auto-Add Matchlists"),
            new("autodel.keepfor","Default keep for","30",999,Min:1),
            new("schedule.buffer.start","Start Buffer Time","5",720),
            new("schedule.buffer.end","End Buffer Time","10",720),
            new("schedule.buffer.end.epg","End Buffer EPG Addition","0",720),
            new("schedule.extend","Extend recording by (minutes)","5",720,Min:1),
            new("schedule.duration","Manual recording length (minutes)","1",9999,Min:1)]),
        ("Guide Settings",[
            ToggleSetting("guide.item.cfmatch.inexact","Apply Inexact Matching to Created From Titles"),
            new("guide.item.cftol.start","Start Tolerance for Created From Guide Items (Minutes)","0",1440),
            new("guide.item.cftol.duration","Duration Tolerance for Created From Guide Items (Minutes)","0",1440),
            ToggleSetting("guide.item.igmatch.inexact","Apply Inexact Matching to Ignored Titles"),
            new("guide.item.igtol.start","Start Tolerance for Ignored Guide Items (Minutes)","0",1440),
            new("guide.item.igtol.duration","Duration Tolerance for Ignored Guide Items (Minutes)","0",1440)]),
        ("File Browser Settings",[
            ToggleSetting("filebrowser.showwsplay","Show Play Now Link",true),
            new("filebrowser.dirsattop","Directories Shown At","1",Choices:["Bottom","Top"]),
            new("filebrowser.masks","Show Extensions",State.Masks)]),
        ("Server Settings",[
            new("server.kbled","Keyboard LED Control","0",Choices:["Disabled","Enabled"]),
            new("schedule.wake.system","Seconds for system wake up","45",3600)]),
        ("Security Settings",[
            ToggleSetting("security.captcha","Use security CAPTCHA"),
            new("security.highsecurity","Limit high security settings","0",Choices:["Localhost Only"]),
            new("security.accesslog","Log access requests","0",Choices:["Disabled","Enabled"]),
            new("security.authentication","Authentication","0",Choices:["Access key","Access key and password"]),
            new("security.username","Authentication Username"),
            new("security.password","Authentication Password")])];
    static string Choice(Setting item,int i)=>item.Key=="capture.capturefailedtimeout"?((i+1)*60).ToString("000"):i.ToString();
    string GeneralPage()
    {
        var html=new StringBuilder();
        var s=S;
        foreach(var section in General)
        {
            html.Append($"<tr><td colspan='3' style='border:1px solid white'><span class='areaTitle'>{section.title}</span></td></tr>");
            foreach(var item in section.rows)
            {
                var key=item.Key;
                var value=s.Get(key,item.Default);
                if(key=="schedule.buffer.end.epg"&&s.Get("schedule.padding.version")!="2") value="0";
                var id=key==MetadataCleanup.Option?"cleanupMetadata":key;
                string input=item.Toggle?$"<input type='checkbox' id='{id}' name='{key}' value='1' {Checked(value is "1" or "true")}>":
                    item.Choices!=null?"<select name='"+key+"'>"+string.Concat(item.Choices.Select((v,i)=>Option(Choice(item,i),v,Choice(item,i)==value)))+"</select>":
                    key=="security.password"?"<input type='password' name='security.password' autocomplete='new-password' placeholder='Leave blank to keep current password' size='50'>":
                    item.Max>0?$"<input type='number' name='{key}' min='{item.Min}' max='{item.Max}' required value='{H(value)}'>":
                    $"<input type='text' size='50' name='{key}' value='{H(value)}'>";
                if(key=="capture.ring.mib")input+="<small>16–256 MiB per tuner. Applies when a new producer starts.</small>";
                if(key=="capture_art.path.details")input=$$"""
                    <div style="display:flex;align-items:center;gap:8px">
                      <input type="text" name="{{key}}" value="{{H(value)}}" style="box-sizing:border-box;flex:0 1 400px;min-width:0">
                      <button style="flex:none;max-width:48%;white-space:normal" type="button" id="refreshArt">Refresh NFO artwork</button>
                    </div>
                    <div role="status" id="artResult"></div>
                    <script>
                    document.getElementById('refreshArt').onclick=async function(){
                      const out=document.getElementById('artResult')
                      this.disabled=true
                      out.textContent='Checking artwork…'
                      try{
                        const r=await fetch('/servlet/SystemDataRes?action=refreshArt',{method:'POST',headers:{'X-TVSP-Art':'1'} })
                        const result=r.ok && r.headers.get('content-type')?.startsWith('text/plain')?await r.text():'Refresh failed. Check saved folders and access.'
                        const [summary,id]=result.split('\n')
                        out.textContent=summary
                        if(id && /^[a-f0-9]{32}$/.test(id)){
                          const link=document.createElement('a')
                          link.href='/servlet/SystemDataRes?action=artReport&id='+id
                          link.target='_blank'
                          link.rel='noopener'
                          link.textContent='View detailed report'
                          out.append(' · ',link)
                        }
                      }catch{out.textContent='Could not finish the artwork refresh.'}
                      finally{this.disabled=false}
                    }
                    </script>
                    """;
                var help=File.Exists(Path.Combine(Root,"docs","popup",key+".html"))?$"<img src='/images/help.png' width='24' height='24' style='cursor:pointer' onclick=\"showHelp('{key}')\" alt='Help'>":"";
                var label=item.Toggle?$"<label for='{id}'>{item.Label}</label>":item.Label;
                html.Append($"<tr><td align='left'>{label}</td><td>{input}</td><td>{help}</td></tr>");
            }
        }
        if(!remoteWeb)html.Append(PlaybackOptions(s.FFmpegPath));
        return Template("serverproperties",("properties",html));
    }
    static string PlaybackOptions(string? path)=>$$"""
        <tr><td colspan="3"><span class="areaTitle">Remote Playback</span></td></tr>
        <tr><td align="left"><label for="ffmpegPath">FFmpeg executable</label></td>
        <td>
          <div class="flex">
            <input type="text" id="ffmpegPath" name="ffmpegPath" size="50" style="max-width:100%;box-sizing:border-box"
                autocomplete="off" value="{{H(path??"")}}" placeholder="{{H(PlaybackHelper.DefaultPath)}}">
            <button type="button" id="browseFFmpeg">Browse</button>
            <button type="button" id="checkFFmpeg">Check version</button>
          </div>
          <div role="status" id="ffmpegStatus"></div>
          <script>
          (()=>{
            const path=document.getElementById('ffmpegPath'), status=document.getElementById('ffmpegStatus')
            const browse=document.getElementById('browseFFmpeg'), check=document.getElementById('checkFFmpeg')
            path.oninput=()=>{status.textContent='Location changed. Check the version before saving.'}
            async function validate(pick){
              browse.disabled=check.disabled=path.readOnly=true
              try{
                if(pick){
                  status.textContent='Opening Windows file picker…'
                  const r=await fetch('/ffmpeg-file',{method:'POST'})
                  const result=await r.json()
                  if(!r.ok || !result.available)throw Error()
                  if(!result.path){status.textContent='Selection cancelled.';return}
                  path.value=result.path
                }
                status.textContent='Checking FFmpeg…'
                const response=await fetch('/ffmpeg-version',{method:'POST',body:new URLSearchParams({path:path.value})})
                if(!response.headers.get('content-type')?.startsWith('text/plain'))throw Error()
                const message=await response.text()
                if(response.ok){
                  const version=document.createElement('small')
                  version.textContent='Detected '+message
                  status.replaceChildren(version)
                }else status.textContent=message
              }catch{
                status.textContent=pick?'Start the TV Scheduler Pro tray app or enter a local path.':'Version check unavailable.'
              }finally{browse.disabled=check.disabled=path.readOnly=false}
            }
            browse.onclick=()=>validate(true)
            check.onclick=()=>validate(false)
            validate(false)
          })()
          </script>
        </td>
        <td>
          <button type="button" id="ffmpegHelp" aria-label="FFmpeg help" aria-haspopup="dialog"
              style="border:0;background:transparent;padding:4px" onclick="document.getElementById('ffmpegGuide').showModal()">
            <img src="/images/help.png" alt="" width="24" height="24">
          </button>
          <dialog id="ffmpegGuide" aria-labelledby="ffmpegGuideTitle" style="max-width:min(28rem,80vw)">
            <strong id="ffmpegGuideTitle">FFmpeg executable</strong>
            <p>Leave blank for automatic detection. For OneDrive or a user folder, keep the TVSP tray app running in that account. Submit to save.</p>
            <button type="button" onclick="this.closest('dialog').close()">Close</button>
          </dialog>
        </td></tr>
        """;

    static string Challenge(string form)
    {
        int a=RandomNumberGenerator.GetInt32(2,40),b=RandomNumberGenerator.GetInt32(2,40);
        string proof=State.Seal($"form:{form}:{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}:{a+b}");
        return $"<span id='check'>Security check — {a} + {b} = <input name='answer' required size='6'><input type='hidden' name='challenge' value='{H(proof)}'></span>";
    }
    void VerifyChallenge(string route)
    {
        var form=(route,Action) switch {
            (FeedRoute,_)=>"safexmltv",(Sys,"network")=>"network",(Sys,"03")=>"serverproperties",(Sys,"39")=>"settings-data",(Sys,"legacyImport")=>"legacyImport",(Sys,"23")=>"TaskEdit",
            (Epg,"17")=>"epg-sourceSettings",(Chan,"import")=>"ImportForm",_=>""
        };
        if(form=="") return;
        var parts=State.Reveal(Q("challenge")).Split(':');
        if(parts.Length!=4||parts[0]!="form"||parts[1]!=form||DateTimeOffset.UtcNow.ToUnixTimeSeconds()-long.Parse(parts[2]) is <0 or >900||parts[3]!=Q("answer").Trim())
            throw new InvalidDataException("Incorrect or expired security check. Reload the form.");
    }
    void SaveGeneral(string? helper=null)=>store.Update(s=>{
        var settings=new List<(string,string)>();
        foreach(var item in General.SelectMany(g=>g.rows))
        {
            string key=item.Key,v=Q(key).Trim();
            if(item.Toggle)v=Bit(key);
            if(item.Choices!=null&&!Enumerable.Range(0,item.Choices.Length).Any(i=>Choice(item,i)==v)) throw new InvalidDataException("Check "+item.Label);
            if(item.Max>0) v=Number(key,item.Min,item.Max).ToString();
            if(key=="security.password")
            {
                if(Q(key)=="") continue;
                v=State.Seal(Q(key));
            }
            if(key.EndsWith(".path.details"))
            {
                if(v==""||v.Equals("none",StringComparison.OrdinalIgnoreCase)) v="none";
                else if(v.Equals("same",StringComparison.OrdinalIgnoreCase)) v="same";
                else if(!State.Local(v)) throw new InvalidDataException("Choose a local folder, same or none for "+item.Label);
            }
            settings.Add((key,v));
        }
        var next=s.SetOptions(settings.ToArray()).SetOptions(("schedule.padding.version","2"));
        if(s.Get("schedule.padding.version")!="2" && next.Int("schedule.buffer.end.epg")==0 &&
           next.Int("schedule.buffer.end")==s.Int("schedule.buffer.end",10) && s.Int("schedule.buffer.end.epg",10)!=next.Int("schedule.buffer.end"))
            next=next.SetOptions(("schedule.padding.version","1"),("schedule.buffer.end.epg",s.Int("schedule.buffer.end.epg",10).ToString()));
        if(helper!=null)next=next with {FFmpegPath=helper};
        if(next.On("security.authentication")&&(next.Get("security.username")==""||next.Get("security.password")==""))
            throw new InvalidDataException("Enter a username and password before enabling authentication.");
        return next;
    });
}

partial record State
{
    [System.Text.Json.Serialization.JsonIgnore]
    public (bool Enabled,string User,string Password) WebCredentials=>(On("security.authentication"),Get("security.username"),Get("security.password"));
    public bool VerifyWebLogin(HttpRequest request)
    {
        var login=WebCredentials;
        if(!login.Enabled) return true;
        if(login.User==""||login.Password==""||Uri.UnescapeDataString(request.Headers["X-TVSP-User"].ToString())!=login.User) return false;
        return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(Uri.UnescapeDataString(request.Headers["X-TVSP-Password"].ToString())),
            Encoding.UTF8.GetBytes(Reveal(login.Password)));
    }
}
static class AccessLog
{
    static readonly object Gate=new();
    public static void Record(HttpRequest req)
    {
        var file=Path.Combine(Store.Root,"access.log");
        lock(Gate)
        {
            try
            {
                if(new FileInfo(file) is {Exists:true,Length:>5242880}) File.Move(file,file+".old",true);
                File.AppendAllText(file,$"{DateTimeOffset.Now:O} {req.Method} {Uri.EscapeDataString(req.Path.Value??"")}\r\n");
            }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException) { Console.Error.WriteLine(e.Message); }
        }
    }
}
