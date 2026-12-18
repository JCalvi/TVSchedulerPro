using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

// Only a short-lived proof reaches the browser. Each nonce belongs to this
// running service, one local port, one session generation.
sealed class QuickLaunch
{
    readonly Dictionary<string,(long Expires,string Session)> pending=new();
    static byte[] Derive(string key)=>HMACSHA256.HashData(Encoding.UTF8.GetBytes(key),"TVSP local quick launch v1"u8);
    static string Proof(byte[] secret,int port,string nonce)=>Convert.ToHexString(
        HMACSHA256.HashData(secret,Encoding.ASCII.GetBytes($"localhost:{port}/{nonce}")));

    public string Issue(string session)
    {
        lock(pending)
        {
            long now=Environment.TickCount64;
            foreach(var k in pending.Where(x=>x.Value.Expires<=now).Select(x=>x.Key).ToArray())pending.Remove(k);
            if(pending.Count>=128)return "";
            string id=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            pending.Add(id,(now+30000,session));
            return id;
        }
    }
    public bool Redeem(string ticket,int port,string key,string session)
    {
        if(ticket.Length!=129||ticket[64]!='.')return false;
        string id=ticket[..64];
        if(!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Proof(Derive(key),port,id)),
            Encoding.ASCII.GetBytes(ticket[65..])))return false;
        lock(pending)return pending.Remove(id,out var item)&&item.Expires>Environment.TickCount64&&item.Session==session;
    }

    public const string Page="""
        <!doctype html><meta charset="utf-8"><title>TV Scheduler Pro</title>
        <body style="background:#162e46;color:white;font:24px system-ui;padding:5vw">Connecting…
        <script>
        (async()=>{
          const [dest,ticket]=location.hash.slice(1).split('/');
          history.replaceState(null,'',location.pathname);
          const next=dest==='kb'?'/servlet/ApplyTransformRes?xml=null&xsl=kb-root':'/';
          try {
            const response=await fetch('/launch/redeem',{method:'POST',headers:{'X-TVSP-Ticket':ticket}});
            if(!response.ok) throw Error();
            location.replace(next);
          } catch {
            document.body.textContent='Quick sign-in expired or was refused. ';
            const link=document.createElement('a');
            link.style.color='white';link.href=next;link.textContent='Sign in manually';
            document.body.append(link);link.focus();
          }
        })();
        </script>
        """;

#if NATIVE_PREVIEW
    const string RegistryPath=@"Software\TVSPWindows\Launcher";
    public static int Authorise()
    {
        try
        {
            var key=File.ReadAllText(Path.Combine(Store.Root,"access.txt")).Trim();
            if(key.Length<32)return 1;
            using var reg=Registry.CurrentUser.CreateSubKey(RegistryPath);
            reg.SetValue("Secret",ProtectedData.Protect(Derive(key),null,DataProtectionScope.CurrentUser));
            return 0;
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or CryptographicException){return 1;}
    }

    static byte[]? Saved()
    {
        using var reg=Registry.CurrentUser.OpenSubKey(RegistryPath);
        if(reg?.GetValue("Secret") is not byte[] blob)return null;
        try { return ProtectedData.Unprotect(blob,null,DataProtectionScope.CurrentUser); }
        catch(CryptographicException){return null;}
    }

    public static async Task<int> Open(bool kb)
    {
        try
        {
            int port=await Tray.ActivePort();
            var root=$"http://localhost:{port}";
            var url=root+(kb?"/servlet/ApplyTransformRes?xml=null&xsl=kb-root":"/");
            using var http=new HttpClient(new HttpClientHandler{UseProxy=false,AllowAutoRedirect=false}){Timeout=TimeSpan.FromSeconds(4)};
            using var request=new HttpRequestMessage(HttpMethod.Post,root+"/launch/challenge");
            request.Headers.Add("X-TVSP-Launch","1");
            using var response=await http.SendAsync(request);
            if(response.IsSuccessStatusCode)
            {
                var nonce=await response.Content.ReadAsStringAsync();
                if(nonce.Length!=64||!nonce.All(Uri.IsHexDigit))throw new InvalidDataException();
                var secret=Saved();
                if(secret==null)
                {
                    using var setup=Process.Start(new ProcessStartInfo(Environment.ProcessPath!,"--authorise-launch")
                        {UseShellExecute=true,Verb="runas"});
                    if(setup!=null)await setup.WaitForExitAsync();
                    secret=Saved();
                }
                if(secret!=null)url=root+"/launch#"+(kb?"kb":"main")+"/"+nonce+"."+Proof(secret,port,nonce);
            }
            if(!kb)Process.Start(new ProcessStartInfo(url){UseShellExecute=true});
            else
            {
                var edge=new[]{Environment.SpecialFolder.ProgramFilesX86,Environment.SpecialFolder.ProgramFiles,Environment.SpecialFolder.LocalApplicationData}
                    .Select(d=>Path.Combine(Environment.GetFolderPath(d),@"Microsoft\Edge\Application\msedge.exe")).FirstOrDefault(File.Exists);
                if(edge==null)throw new FileNotFoundException("Microsoft Edge is required for the KB interface.");
                Process.Start(new ProcessStartInfo(edge){UseShellExecute=false,ArgumentList={"--kiosk",url,"--edge-kiosk-type=fullscreen","--no-first-run"}});
            }
            return 0;
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or TimeoutException or OperationCanceledException
            or System.ComponentModel.Win32Exception or HttpRequestException or CryptographicException or InvalidDataException)
        {
            return Tray.LaunchError();
        }
    }
#endif
}
