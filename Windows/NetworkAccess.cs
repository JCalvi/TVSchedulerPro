using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

sealed partial record Listener
{
    static string ConfigFile=>Path.Combine(Store.Root,"listener.json");
    static readonly object configLock=new();
    public string Revision()=>Convert.ToHexString(SHA256.HashData(Contracts.Bytes(this)));

    public static string[] Interfaces()=>NetworkInterface.GetAllNetworkInterfaces()
        .Where(n=>n.OperationalStatus==OperationalStatus.Up)
        .SelectMany(n=>n.GetIPProperties().UnicastAddresses)
        .Select(u=>u.Address).Where(ip=>ip.AddressFamily==AddressFamily.InterNetwork &&
            !IPAddress.IsLoopback(ip) && !ip.Equals(IPAddress.Any))
        .Select(ip=>ip.ToString()).Distinct().Order().ToArray();

    public static Dictionary<string,string> Certificates()
    {
        using var store=new X509Store(StoreName.My,StoreLocation.LocalMachine);
        store.Open(OpenFlags.ReadOnly);
        var result=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach(var cert in store.Certificates)
        {
            using(cert)
            {
                if(!cert.HasPrivateKey || cert.NotBefore>DateTime.Now || cert.NotAfter<=DateTime.Now)continue;
                if(cert.Extensions.OfType<X509BasicConstraintsExtension>().Any(e=>e.CertificateAuthority))continue;
                if(cert.Extensions.OfType<X509EnhancedKeyUsageExtension>().Any(e=>
                    !e.EnhancedKeyUsages.Cast<Oid>().Any(o=>o.Value=="1.3.6.1.5.5.7.3.1")))continue;
                result[cert.Thumbprint]=$"{cert.GetNameInfo(X509NameType.SimpleName,false)} · expires {cert.NotAfter:dd MMM yyyy} · {cert.Thumbprint[^8..]}";
            }
        }
        return result;
    }

    static void Probe(IPAddress address,int port)
    {
        try
        {
            using var socket=new Socket(address.AddressFamily,SocketType.Stream,ProtocolType.Tcp);
            socket.ExclusiveAddressUse=true;
            socket.Bind(new IPEndPoint(address,port));
        }
        catch(SocketException) { throw new InvalidDataException($"Port {port} is unavailable on {address}. Choose another port."); }
    }

    public void Save(Listener active,string revision)
    {
        if(LocalPort is <1 or >65535)throw new InvalidDataException("Enter a local port from 1 to 65535.");
        if(LocalPort!=active.LocalPort)
        {
            Probe(IPAddress.Loopback,LocalPort);
            if(Socket.OSSupportsIPv6)Probe(IPAddress.IPv6Loopback,LocalPort);
        }
        Listener next=this;
        if(Address!="")
        {
            if(allowed.Length==0)throw new InvalidDataException("Allow at least one client address or subnet.");
            var addresses=Addresses();
            if(addresses.Except(Interfaces()).Any())throw new InvalidDataException("Select only IPv4 addresses currently available on this PC.");
            if(Port is <1 or >65535)throw new InvalidDataException("Enter an HTTPS port from 1 to 65535.");
            foreach(string ip in addresses)
                if(!active.Bound.Contains(ip) || Port!=active.Port)Probe(IPAddress.Parse(ip),Port);
            next=PrepareCertificate(Load());
            using var cert=next.ServerCertificate();
            foreach(var address in addresses)
                if(!cert.MatchesHostname(address,false,false))
                    throw new InvalidDataException($"Certificate does not cover {address}. Use automatic setup or a certificate covering every selected address.");
            using AsymmetricAlgorithm? key=(AsymmetricAlgorithm?)cert.GetRSAPrivateKey()??cert.GetECDsaPrivateKey();
            if(key==null)throw new InvalidDataException("The recorder cannot open the server certificate's private key.");
        }
        lock(configLock)
        {
            if(Load().Revision()!=revision)throw new InvalidDataException("Network settings have changed. Reload the page before saving.");
            string file=ConfigFile,temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
            try
            {
                using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                using(var writer=new Utf8JsonWriter(stream,new JsonWriterOptions{Indented=true}))
                    JsonSerializer.Serialize(writer,next,Contracts.For<Listener>());
                if(File.Exists(file))File.Replace(temp,file,file+".bak");
                else
                {
                    if(!File.Exists(file+".bak"))File.WriteAllText(file+".bak",Contracts.Text(active));
                    File.Move(temp,file);
                }
            }
            finally { File.Delete(temp); }
        }
    }
}

sealed partial class Classic
{
    IResult NetworkAccess(HttpContext ctx)
    {
        var req=ctx.Request;
        var active=ctx.RequestServices.GetRequiredService<Listener>();
        if(!active.Allows(ctx) || (req.IsHttps ? webLevel!=WebLevel.Full : ctx.Connection.LocalPort!=active.LocalPort) ||
           (post && (!req.HasFormContentType || req.Headers.Origin.ToString()!=$"{req.Scheme}://{req.Host}")))
            return Results.StatusCode(403);

        var saved=Listener.Load();
        using var automatic=saved.SavedAutomaticCertificate();
        if(!post && Q("download")=="certificate" && saved.Thumbprint==Listener.Automatic && saved.Address!="")
        {
            if(automatic==null)return Results.BadRequest();
            var publicCert=automatic;
            return Results.File(publicCert.Export(X509ContentType.Cert),"application/pkix-cert","TVSchedulerPro.cer");
        }
        string[] selected=post?Q("address").Split(',',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries).Distinct().ToArray():saved.Addresses();
        string error="";
        if(post)
        {
            try
            {
                int local=N("localPort");
                bool on=Q("lan")=="1";
                if(Q("networkForm")!="1")return Results.BadRequest();
                string[] clients=Q("clients").Split(new[]{'\r','\n',',',';'},StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries).Distinct().ToArray();
                if(on && selected.Length==0)throw new InvalidDataException("Select at least one recorder address.");
                var rules=Q("webRules").Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
                if(on && rules.Length==0)throw new InvalidDataException("Enter at least one web access rule.");
                var next=on?new Listener(local,selected[0],N("httpsPort"),Q("certificate").Trim(),clients,selected.Length>1?selected[1..]:null,WebRules:rules):new Listener(local);
                next.Save(active,Q("revision"));
                return Go(Sys+"?action=network&saved=1");
            }
            catch(Exception e) when(e is InvalidDataException or InvalidOperationException or CryptographicException or IOException or UnauthorizedAccessException or ArgumentException)
            { error=e.Message; }
        }
        bool enabled=post?Q("lan")=="1":saved.Address!="";
        var ips=Listener.Interfaces();
        var certs=Listener.Certificates();
        string SelectedValue(string name,string value)=>post?Q(name):value;
        string certificate=SelectedValue("certificate",saved.Thumbprint);
        string ipList=string.Concat(ips.Union(selected).Select(ip=>
            $"<label><input type='checkbox' name='address' value='{H(ip)}' {Checked(selected.Contains(ip))}> {H(ip)}{(ips.Contains(ip)?"":" (offline)")}</label>"));
        string certList=Option(Listener.Automatic,"Create automatically (self-signed)",certificate==""||certificate==Listener.Automatic)+
            string.Concat(certs.Select(c=>Option(c.Key,c.Value,c.Key.Equals(certificate,StringComparison.OrdinalIgnoreCase))));
        if(certificate!="" && certificate!=Listener.Automatic && !certs.ContainsKey(certificate))
            certList+=Option(certificate,"Saved certificate unavailable",true);
        string download="";
        if(automatic is { } cert)
        {
            string hostNote=cert.MatchesHostname(Listener.ComputerName,false,false)?
                $"Also valid for https://{H(Listener.ComputerName)}:{saved.Port}/":
                $"Save settings again to issue a replacement certificate for {H(Listener.ComputerName)}. Restart the service and trust the new certificate on each client.";
            download=$"<div class='pad certInfo'><a class='tool' href='?action=network&amp;download=certificate'>Download public certificate</a> Expires {cert.NotAfter:dd MMM yyyy}.<p>{hostNote}</p><p>Trust this certificate on each client. Verify the SHA-256 fingerprint before importing.</p><code>{cert.GetCertHashString(HashAlgorithmName.SHA256)}</code></div>";
        }
        string clientsText=SelectedValue("clients",string.Join("\n",saved.Clients??[]));
        string notice=error!=""?$"<div class='pad' role='alert'><strong>Changes were not saved.</strong> {H(error)}</div>":
            (Q("saved")=="1"?"<div class='pad' role='status'>Network settings saved.</div>":"");
        static string Endpoints(Listener l,bool running=false)=>$"http://localhost:{l.LocalPort}/ · "+(l.Address=="" || (running && l.CertificateFailed)?"LAN access off":
            string.Join(" · ",l.Addresses().Select(ip=>running&&!l.Bound.Contains(ip)?H(ip)+" (offline at startup, restart to retry)":$"https://{H(ip)}:{l.Port}/")));
        string pending=saved.Revision()==active.Revision()?"":$"<div class='pad pending'><strong>After restart</strong> {Endpoints(saved)}<br>Restart TV Scheduler Pro Windows in Windows Services when no recordings are running.</div>";
        return Html(Screen("Network Access",$"""
            <div class="bar pageHeading"><h1>Network Access</h1></div>
            <form class="networkAccess" action="?action=network" method="post">
              <input type="hidden" name="networkForm" value="1">
              <input type="hidden" name="revision" value="{H(post?Q("revision"):saved.Revision())}">
              <section>
                {Band("system-info","This PC")}
                {notice}
                <div class="pad"><strong>Running now</strong> {Endpoints(active,true)}</div>
                {(active.CertificateFailed?"<div class='pad' role='alert'>LAN access is off because the HTTPS certificate was unavailable or invalid at startup. Local recording remains enabled. Select a valid certificate or automatic setup, save and restart the service when no recordings are running.</div>":"")}
                {pending}
                <div class="pad netRow"><label for="localPort">Local HTTP port</label>
                  <input type="number" id="localPort" name="localPort" min="1" max="65535" required value="{H(SelectedValue("localPort",saved.LocalPort.ToString()))}">
                  <small>Used by the tray and Kodi. Update Kodi if you change this port.</small>
                </div>
              </section>
              <section>
                {Band("settings","LAN and VPN access")}
                <div class="pad"><label><input type="checkbox" name="lan" id="lan" value="1" {Checked(enabled)}> <strong>Allow HTTPS access from selected devices</strong></label>
                  <p>Clients need the recorder access key. Web access rules apply to all selected recorder addresses. Kodi stays local.</p></div>
                <fieldset id="lanFields" {(enabled?"":"disabled hidden")}>
                  <div class="pad netRow"><span id="ipLabel">Recorder IPv4 addresses</span>
                    <div class="addressChoices" role="group" aria-labelledby="ipLabel">
                      <label><input type="checkbox" id="allAddresses"> Select all</label>
                      {ipList}
                    </div><small>Choose one or more addresses, including LAN and Tailscale. New adapters stay off until selected.</small></div>
                  <div class="pad netRow"><label for="httpsPort">HTTPS port</label>
                    <input type="number" id="httpsPort" name="httpsPort" min="1" max="65535" required value="{H(SelectedValue("httpsPort",saved.Port.ToString()))}">
                    <small>Allow this port in Windows Firewall only for the permitted clients on your private network.</small></div>
                  <div class="pad netRow"><label for="certificate">Server certificate</label>
                    <select id="certificate" name="certificate" required>{certList}</select>
                    <small>Automatic setup covers {H(Listener.ComputerName)} and all selected addresses. Trust it once per client and again if the certificate changes.</small></div>
                  {download}
                  <div class="pad netRow"><label for="clients">Allowed clients</label>
                    <textarea name="clients" id="clients" rows="3" required placeholder="192.168.1.0/24">{H(clientsText)}</textarea>
                    <small>Enter the connecting devices’ IPv4 addresses or subnets, one per line. For example, enter 192.168.1.0/24 and add each permitted Tailscale device’s IP on its own line.</small></div>
                  <div class="pad netRow"><label for="webRules">Web access</label>
                    <textarea id="webRules" name="webRules" rows="4" required spellcheck="false" placeholder="192.168.* = RRR&#10;192.168.1.* = WWW">{H(SelectedValue("webRules",string.Join("\n",saved.WebRules??[])))}</textarea>
                    <small><strong>Schedules / Recordings / Settings</strong> · W = write and read, R = read, <code>-</code> = blocked. Recordings also accepts L for listing only. R includes play and download.</small>
                    <small>Use WWR or W,W,R to manage schedules and recordings with a read-only Settings summary. Only WWW can administer Settings, change permissions or run tasks.</small>
                    <small>Enter one allowed IP, subnet or wildcard group per line. The most specific match wins. Unmatched clients are blocked. Use WWW only for trusted administrators.</small></div>
                </fieldset>
                <div class="formFooter"><span>Changes take effect after a service restart.</span>
                  {(S.On("security.captcha")?Challenge("network"):"")}
                  <button type="submit" class="primary">Save Settings</button></div>
              </section>
              <details class="pad"><summary>Manual recovery</summary>
                <p>Stop TV Scheduler Pro Windows. Edit %ProgramData%\TV Scheduler Pro Windows\listener.json or replace it with listener.json.bak. To return to local access on port 8420, rename listener.json. Start the service again.</p>
              </details>
            </form>
            <script>
              const toggleLan=document.getElementById('lan'),lanGroup=document.getElementById('lanFields');
              const showLanFields=()=>(lanGroup.hidden=lanGroup.disabled=!toggleLan.checked);
              toggleLan.addEventListener('change',showLanFields);
              window.addEventListener('pageshow',showLanFields);
            </script>
            """));
    }
}
