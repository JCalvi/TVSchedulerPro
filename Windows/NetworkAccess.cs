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
        if(Address!="")
        {
            if(allowed.Length==0)throw new InvalidDataException("Allow at least one client address or subnet.");
            if(!Interfaces().Contains(Address))throw new InvalidDataException("Select an IPv4 address assigned to this PC.");
            if(Port is <1 or >65535)throw new InvalidDataException("Enter an HTTPS port from 1 to 65535.");
            if(Address!=active.Address || Port!=active.Port)Probe(IPAddress.Parse(Address),Port);
            if(!Certificates().ContainsKey(Thumbprint))throw new InvalidDataException("Select an installed server certificate with a private key.");
            using var cert=MachineCertificate();
            if(!cert.MatchesHostname(Address,false,false))
                throw new InvalidDataException("The certificate must include the selected IPv4 address in its subject alternative names.");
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
                    JsonSerializer.Serialize(writer,this,Contracts.For<Listener>());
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
        if(req.IsHttps || !active.Allows(ctx) || ctx.Connection.LocalPort!=active.LocalPort ||
           (post && (!req.HasFormContentType || req.Headers.Origin.ToString()!=$"http://{req.Host}")))
            return Results.StatusCode(403);

        var saved=Listener.Load();
        string error="";
        if(post)
        {
            try
            {
                int local=N("localPort");
                bool on=Q("lan")=="1";
                if(Q("networkForm")!="1")return Results.BadRequest();
                string[] clients=Q("clients").Split(new[]{'\r','\n',',',';'},StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries).Distinct().ToArray();
                if(on && Q("address").Trim()=="")throw new InvalidDataException("Select this PC's LAN address.");
                var next=on?new Listener(local,Q("address").Trim(),N("httpsPort"),Q("certificate").Trim(),clients):new Listener(local);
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
        string address=SelectedValue("address",saved.Address);
        string certificate=SelectedValue("certificate",saved.Thumbprint);
        string ipList=Option("","Select an address")+Options(ips,address);
        string certList=Option("","Select a certificate")+string.Concat(certs.Select(c=>Option(c.Key,c.Value,c.Key.Equals(certificate,StringComparison.OrdinalIgnoreCase))));
        string clientsText=SelectedValue("clients",string.Join("\n",saved.Clients??[]));
        string notice=error!=""?$"<div class='pad' role='alert'><strong>Changes were not saved.</strong> {H(error)}</div>":
            (Q("saved")=="1"?"<div class='pad' role='status'>Network settings saved.</div>":"");
        static string Endpoints(Listener l)=>$"http://localhost:{l.LocalPort}/ · "+(l.Address==""?"LAN access off":$"https://{H(l.Address)}:{l.Port}/");
        string pending=saved.Revision()==active.Revision()?"":$"<div class='pad pending'><strong>After restart</strong> {Endpoints(saved)}<br>Restart TV Scheduler Pro Windows in Windows Services when no recordings are running.</div>";
        return Html(Screen("Network Access",$"""
            <div class="bar pageHeading"><h1>Network Access</h1></div>
            <form class="networkAccess" action="?action=network" method="post">
              <input type="hidden" name="networkForm" value="1">
              <input type="hidden" name="revision" value="{H(post?Q("revision"):saved.Revision())}">
              <section>
                {Band("system-info","This PC")}
                {notice}
                <div class="pad"><strong>Running now</strong> {Endpoints(active)}</div>
                {pending}
                <div class="pad netRow"><label for="localPort">Local HTTP port</label>
                  <input type="number" id="localPort" name="localPort" min="1" max="65535" required value="{H(SelectedValue("localPort",saved.LocalPort.ToString()))}">
                  <small>Used by the tray and Kodi. Update Kodi if you change this port.</small>
                </div>
              </section>
              <section>
                {Band("settings","LAN access")}
                <div class="pad"><label><input type="checkbox" name="lan" id="lan" value="1" {Checked(enabled)}> <strong>Allow HTTPS access from selected devices</strong></label>
                  <p>Clients need the recorder access key. They can use the guide, schedules and Auto-Add. Settings and Kodi stay local.</p></div>
                <fieldset id="lanFields" {(enabled?"":"disabled hidden")}>
                  <div class="pad netRow"><label for="address">Recorder IPv4 address</label>
                    <select id="address" name="address" required>{ipList}</select><small>Choose a fixed address on this PC.</small></div>
                  <div class="pad netRow"><label for="httpsPort">HTTPS port</label>
                    <input type="number" id="httpsPort" name="httpsPort" min="1" max="65535" required value="{H(SelectedValue("httpsPort",saved.Port.ToString()))}">
                    <small>Allow this port in Windows Firewall only for the permitted clients on your private network.</small></div>
                  <div class="pad netRow"><label for="certificate">Server certificate</label>
                    <select id="certificate" name="certificate" required>{certList}</select>
                    <small>{(certs.Count==0?"No suitable certificates found. ":"")}Install a trusted certificate with a private key in Local Computer → Personal. It must cover the selected IP address.</small></div>
                  <div class="pad netRow"><label for="clients">Allowed clients</label>
                    <textarea name="clients" id="clients" rows="3" required placeholder="192.168.1.0/24">{H(clientsText)}</textarea>
                    <small>One IPv4 address or subnet per line. Use 192.168. to allow all 192.168.x.x devices, or 192.168.1.0/24 for one subnet.</small></div>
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
