using System.Net;
using System.Text.Json;
using System.Security.Cryptography.X509Certificates;

// Network policy is local to the recorder and never travels in a web backup.
sealed partial record Listener(int LocalPort=8420,string Address="",int Port=8443,string Thumbprint="",
    string[]? AdditionalAddresses=null,string ProtectedCertificate="",string[]? WebRules=null,string? FirewallScope=null)
{
    readonly (System.Net.IPNetwork Network,WebLevel Level)[] webGroups=ParseGroups(WebRules);
    static (System.Net.IPNetwork Network,WebLevel Level)[] ParseGroups(string[]? rules)
    {
        var groups=new Dictionary<System.Net.IPNetwork,WebLevel>();
        foreach(var line in rules??[])
        {
            // Keep notes in WebRules for editing, but never interpret them as permissions.
            var rule=(line??"").Split('#',2)[0];
            if(string.IsNullOrWhiteSpace(rule))continue;
            var pair=rule.Split('=',StringSplitOptions.TrimEntries);
            if(pair.Length!=2)throw new InvalidDataException("Use one web access rule per line, for example 192.168.1.* = full.");
            var address=pair[0];
            if(address.EndsWith(".*",StringComparison.Ordinal))
            {
                var parts=address.Split('.');
                int count=Array.IndexOf(parts,"*");
                if(count is <1 or >3 || parts.Length>4 || parts.Skip(count).Any(x=>x!="*"))
                    throw new InvalidDataException("Only trailing IPv4 wildcards are allowed.");
                address=string.Join(".",parts.Take(count).Concat(Enumerable.Repeat("0",4-count)))+"/"+(8*count);
            }
            var level=WebLevel.Parse(pair[1]);
            if(!groups.TryAdd(ClientNetwork(address),level))
                throw new InvalidDataException("Use only one web access rule per IP address or subnet.");
        }
        return groups.OrderByDescending(g=>g.Key.PrefixLength).Select(g=>(g.Key,g.Value)).ToArray();
    }
    public WebLevel WebAccessFor(IPAddress? peer)
    {
        if(peer==null)return WebLevel.Off;
        if(peer.IsIPv4MappedToIPv6)peer=peer.MapToIPv4();
        foreach(var group in webGroups)
            if(group.Network.Contains(peer))return group.Level;
        return WebLevel.Off;
    }

    public string[] Addresses()=>Address==""?[]:new[]{Address}.Concat(AdditionalAddresses??[]).Distinct().ToArray();
    [System.Text.Json.Serialization.JsonIgnore]
    public string[] Bound { get; private set; }=[];

    [System.Text.Json.Serialization.JsonIgnore]
    public bool CertificateFailed { get; private set; }
    internal static bool CertificateError(Exception e)=>e is InvalidOperationException or InvalidDataException
        or System.Security.Cryptography.CryptographicException or FormatException or ArgumentException
        or IOException or UnauthorizedAccessException or System.Security.SecurityException;

    static System.Net.IPNetwork ClientNetwork(string? value)
    {
        var entry=value?.Trim()??"";
        if(entry=="192.168.") entry="192.168.0.0/16";
        if(!entry.Contains('/')) entry+="/32";
        if(!System.Net.IPNetwork.TryParse(entry,out var network) || network.PrefixLength==0 ||
            network.BaseAddress.AddressFamily!=System.Net.Sockets.AddressFamily.InterNetwork ||
            entry!=$"{network.BaseAddress}/{network.PrefixLength}")
            throw new InvalidDataException("Enter an IPv4 address, a trailing wildcard such as 192.168.1.* or a subnet such as 192.168.1.0/24.");
        return network;
    }

    internal static string FirewallNetwork(string value)
    {
        var scope=value.Trim();
        if(scope is "" or "LocalSubnet")return "LocalSubnet";
        if(scope.Contains('/'))
        {
            try { return ClientNetwork(scope).ToString(); }
            catch(InvalidDataException) { }
        }
        throw new InvalidDataException("Enter a firewall subnet such as 192.168.1.0/24 or leave it blank for local subnets.");
    }

    public static Listener Load()
    {
        string file=ConfigFile;
        return File.Exists(file)?FromJson(File.ReadAllText(file)):new();
    }

    internal static Listener FromJson(string json)
    {
        using var document=JsonDocument.Parse(json);
        var root=document.RootElement;
        var saved=root.Deserialize(Contracts.For<Listener>())??throw new InvalidDataException("Empty listener configuration");
        if(!root.TryGetProperty("Clients",out var clients))return saved;

        // Older files required BOTH lists. Intersect the prefixes so a broad web
        // rule never admits previously excluded clients. Keep narrower overrides.
        var merged=new Dictionary<System.Net.IPNetwork,WebLevel>();
        if(clients.ValueKind==JsonValueKind.Array)
            foreach(var entry in clients.EnumerateArray())
            {
                var client=ClientNetwork(entry.GetString());
                foreach(var group in saved.webGroups)
                {
                    if(group.Network.PrefixLength>client.PrefixLength)
                    {
                        if(client.Contains(group.Network.BaseAddress))merged[group.Network]=group.Level;
                    }
                    else if(group.Network.Contains(client.BaseAddress))
                    {
                        merged[client]=group.Level;
                        break; // groups are sorted most specific first
                    }
                }
            }
        return new Listener(saved.LocalPort,saved.Address,saved.Port,saved.Thumbprint,saved.AdditionalAddresses,
            saved.ProtectedCertificate,merged.Select(x=>$"{x.Key} = {x.Value.Code}").ToArray());
    }
    public void Bind(Microsoft.AspNetCore.Server.Kestrel.Core.KestrelServerOptions options)
    {
        if(LocalPort is <1 or >65535) throw new InvalidDataException("Invalid local port.");
        options.ListenLocalhost(LocalPort);
        if(Address=="" || webGroups.Length==0)return;
        var addresses=Addresses();
        if(Port is <1 or >65535 || addresses.Any(a=>!IPAddress.TryParse(a,out var ip)
            || ip.AddressFamily!=System.Net.Sockets.AddressFamily.InterNetwork || ip.Equals(IPAddress.Any)
            || IPAddress.IsLoopback(ip) || a!=ip.ToString()))
            throw new InvalidDataException("Set specific IPv4 addresses and an HTTPS port.");
        // A VPN may not yet be up at boot. Keep recording and local management available.
        Bound=addresses.Intersect(Interfaces()).ToArray();
        if(Bound.Length==0)return;
        X509Certificate2? cert=null;
        try
        {
            cert=ServerCertificate();
            if(cert.NotBefore>DateTime.Now || cert.NotAfter<=DateTime.Now || !cert.HasPrivateKey ||
                addresses.Any(a=>!cert.MatchesHostname(a,false,false)))
                throw new InvalidDataException("Invalid LAN certificate.");
            using System.Security.Cryptography.AsymmetricAlgorithm? key=
                (System.Security.Cryptography.AsymmetricAlgorithm?)cert.GetRSAPrivateKey()??cert.GetECDsaPrivateKey();
            if(key==null)throw new InvalidDataException("No usable server key.");

        }
        catch(Exception e) when(CertificateError(e))
        {
            cert?.Dispose();
            Bound=[];
            CertificateFailed=true;
            return;
        }
        foreach(string address in Bound)
            options.Listen(IPAddress.Parse(address),Port,l=>l.UseHttps(cert));
    }
    public X509Certificate2 ServerCertificate()
    {
        if(Thumbprint==Automatic)return State.OpenServerCertificate(ProtectedCertificate);
        using var store=new X509Store(StoreName.My,StoreLocation.LocalMachine);
        store.Open(OpenFlags.ReadOnly);
        return store.Certificates.Find(X509FindType.FindByThumbprint,Thumbprint,true).OfType<X509Certificate2>()
            .FirstOrDefault(c=>c.HasPrivateKey)??throw new InvalidOperationException("No valid machine certificate for TVSP.");
    }
    public static string ComputerName=>Environment.MachineName.ToLowerInvariant();
    public bool Allows(HttpContext ctx)=>Denial(ctx)==null;
    public string? Denial(HttpContext ctx)
    {
        var req=ctx.Request;
        var peer=ctx.Connection.RemoteIpAddress;
        if(peer==null)return "Client address unavailable.";
        if(peer.IsIPv4MappedToIPv6)peer=peer.MapToIPv4();
        var host=req.Host.Host;
        if(!req.IsHttps)
            return IPAddress.IsLoopback(peer) && (host.Equals("localhost",StringComparison.OrdinalIgnoreCase)
                || host is "127.0.0.1" or "[::1]") ? null : "Local HTTP access only.";
        var destination=ctx.Connection.LocalIpAddress;
        if(destination?.IsIPv4MappedToIPv6==true)destination=destination.MapToIPv4();
        if(destination==null || !Addresses().Contains(destination.ToString()))
            return "This recorder address is not enabled for HTTPS.";
        if(WebAccessFor(peer)==WebLevel.Off)
            return $"Client IP {peer} is not allowed. Check Web access in Settings → Network Access on the recorder.";
        if(host!=destination.ToString() && !host.Equals(ComputerName,StringComparison.OrdinalIgnoreCase))
            return "Unrecognised host. Use the recorder's Windows computer name or the IP address you connected to.";
        return null;
    }
    public static bool AllowsWeb(WebLevel level,string path,string method)
    {
        if(level==WebLevel.Off)return false;
        if(path=="/session")return HttpMethods.IsPost(method);
        if(level==WebLevel.Full)return RemotePage(path) || Classic.AdminPage(path) ||
            path is "/windows" or "/state" or "/tuners" or "/scan" or "/channels" or "/legacy" or "/map" or "/guide" or "/record" or "/rules" or "/remove-rule" ||
            (path.StartsWith("/cancel/",StringComparison.Ordinal) && Guid.TryParse(path[8..],out _));
        if(path=="/settings.html")return level.Settings=='R' && HttpMethods.IsGet(method);
        if(path==Classic.RemoteRoute)return level.Recordings!='-' && (HttpMethods.IsGet(method) || level.Recordings=='W');
        if(!RemotePage(path))return false;
        if(level.Schedules=='-' && path is not ("/" or "/servlet/ChannelLogo" or "/servlet/EpgDataRes"))return false;
        return level.Schedules=='W' || HttpMethods.IsGet(method);
    }

    public static bool RemotePage(string path)=>path is "/" or Classic.RemoteRoute or "/servlet/ChannelLogo" or "/session" or "/servlet/ApplyTransformRes" or "/servlet/SignalStatisticsImageDataRes" or "/servlet/ContinuityImageDataRes" or
        "/servlet/ScheduleDataRes" or "/servlet/EpgDataRes" or "/servlet/EpgAutoAddDataRes" or
        "/servlet/KBScheduleDataRes" or "/servlet/KBEpgItemsRes" or "/servlet/KBEpgDataRes" or "/servlet/KBAutoAddRes";
}

readonly record struct WebLevel(char Schedules,char Recordings,char Settings)
{
    public static WebLevel Off=>new('-','-','-');
    public static WebLevel List=>new('R','L','-');
    public static WebLevel Read=>new('R','R','R');
    public static WebLevel Schedule=>new('W','R','-');
    public static WebLevel Full=>new('W','W','W');
    public string Code=>$"{Schedules}{Recordings}{Settings}";

    public static WebLevel Parse(string input)
    {
        var value=input.Trim().ToUpperInvariant();
        if(value.Contains(','))
        {
            var fields=value.Split(',',StringSplitOptions.TrimEntries);
            if(fields.Length!=3 || fields.Any(x=>x.Length!=1))throw new InvalidDataException("Enter three web permissions, for example W,W,R.");
            value=string.Concat(fields);
        }
        return value switch {
            "OFF"=>Off, "LIST"=>List, "READ"=>Read, "SCHEDULE"=>Schedule, "FULL" or "WWW"=>Full,
            ['R' or 'W' or '-', 'R' or 'W' or 'L' or '-', 'R' or '-']=>new(value[0],value[1],value[2]),
            [_,_,'W']=>throw new InvalidDataException("Settings write access can change every permission. Use WWW for administrators."),
            _=>throw new InvalidDataException("Use three letters for Schedules, Recordings and Settings, for example WWR or RR-.")
        };
    }
}

// V299 group rules supplement the installation key on the optional HTTPS listener.
sealed class GroupAccess
{
    readonly List<string[]> users=[],rules=[];
    public GroupAccess(string text)
    {
        foreach(string line in text.Split('\n',StringSplitOptions.TrimEntries))
        {
            bool user=line.StartsWith("user=");
            if(!user&&!line.StartsWith("rule="))continue;
            var parts=line[5..].Split(':',3);
            if(parts.Length!=3||parts.Any(string.IsNullOrWhiteSpace)) throw new InvalidDataException("Invalid V299 authentication entry.");
            if(!user && parts[2]!="*" && parts[2].Split('&').Any(p=>!p.Contains('='))) throw new InvalidDataException("Invalid rule parameters.");
            (user?users:rules).Add(parts);
        }
    }
    public async Task<bool> Allowed(HttpRequest request)
    {
        var form=request.HasFormContentType?await request.ReadFormAsync():null;
        bool Match(string field)
        {
            var pair=field.Split('=',2);
            return (form?.ContainsKey(pair[0])==true?form[pair[0]]:request.Query[pair[0]]).ToString()==pair[1];
        }
        var rule=rules.Find(r=>(r[1]=="*"||request.Path.Value!.StartsWith(r[1],StringComparison.OrdinalIgnoreCase))&&
            (r[2]=="*"||r[2].Split('&').All(Match)));
        if(rule==null)return true;
        var header=request.Headers.Authorization.ToString();
        if(!header.StartsWith("Basic ",StringComparison.OrdinalIgnoreCase))return false;
        try
        {
            var bytes=Convert.FromBase64String(header[6..]);
            return users.Any(u=>(rule[0]=="*"||u[0]==rule[0])&&System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
                bytes,System.Text.Encoding.UTF8.GetBytes(u[1]+":"+u[2])));
        }
        catch(FormatException){return false;}
    }
}
