using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;

// Setup also uses the status check before stopping an installed recorder.
static class TrayUpdate
{
    const string Repo="https://github.com/JCalvi/TVSchedulerPro";
    const string Api="https://api.github.com/repos/JCalvi/TVSchedulerPro";
    const string Setup="TVSchedulerPro-Setup-x64.exe";
    const int MaxBytes=64*1024*1024;
    internal sealed record Release(Version Version,string Commit,string Notes,string Digest,long Size);

    internal static Release Parse(JsonElement data)
    {
        string tag=data.GetProperty("tag_name").GetString()??"";
        string commit=data.GetProperty("target_commitish").GetString()??"";
        if(data.GetProperty("draft").GetBoolean() || data.GetProperty("prerelease").GetBoolean() ||
            !tag.StartsWith('v') || !Version.TryParse(tag[1..],out var version) ||
            version.Build<0 || version.Revision!=-1 || tag!="v"+version ||
            commit.Length!=40 || !commit.All(char.IsAsciiHexDigit))
            throw new InvalidDataException("Invalid stable release or source revision.");
        var assets=data.GetProperty("assets").EnumerateArray();
        JsonElement Asset(string name)=>assets.Single(a=>a.GetProperty("name").GetString()==name);
        var setup=Asset(Setup);
        var digest=setup.GetProperty("digest").GetString()??"";
        var size=setup.GetProperty("size").GetInt64();
        if(size is <=0 or >MaxBytes || !digest.StartsWith("sha256:",StringComparison.Ordinal) ||
           digest.Length!=71 || !digest[7..].All(char.IsAsciiHexDigit) ||
           Asset("SHA256SUMS.txt").GetProperty("size").GetInt64() is <=0 or >16384)
            throw new InvalidDataException("Invalid installer metadata.");
        var notes=(data.GetProperty("body").GetString()??"").ReplaceLineEndings("\r\n");
        return new(version,commit,notes,digest[7..],size);
    }

    internal static byte[] Checksum(Release release,byte[] bytes,string sums)
    {
        var hash=SHA256.HashData(bytes);
        string hex=Convert.ToHexStringLower(hash);
        var lines=sums.Split('\n',StringSplitOptions.TrimEntries)
            .Where(l=>l.EndsWith("  "+Setup,StringComparison.Ordinal)).ToArray();
        if(bytes.LongLength!=release.Size || hex!=release.Digest || lines.Length!=1 || lines[0]!=hex+"  "+Setup)
            throw new InvalidDataException("Installer checksum mismatch.");
        return hash;
    }

    internal static string? BlockReason(int active,int minutes)=>
        active<0 || minutes < -1 ? "Recorder status is unavailable." :
        active>0 ? "A recording is starting or in progress." :
        minutes is >=0 and <=10 ? "A recording is due within ten minutes." : null;

    internal static HttpClient Client()
    {
        var client=new HttpClient { MaxResponseContentBufferSize=MaxBytes,Timeout=TimeSpan.FromMinutes(3) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("TVSchedulerPro-Updater");
        return client;
    }

    internal static async Task<Release> Latest(HttpClient client,CancellationToken stop)
    {
        using var json=JsonDocument.Parse(await client.GetByteArrayAsync(Api+"/releases/latest",stop));
        var release=Parse(json.RootElement);
        // GitHub's generated notes sometimes contain only the comparison URL.
        // Show the commit subjects without following links supplied in the body.
        var marker=Repo+"/compare/v";
        int start=release.Notes.IndexOf(marker,StringComparison.Ordinal);
        if(start<0)return release;
        var range=release.Notes[(start+marker.Length)..].Split("...v",2);
        if(range.Length!=2 || !Version.TryParse(range[0],out var previous) || previous.ToString()!=range[0] ||
           previous>=release.Version || range[1].Trim()!=release.Version.ToString())return release;
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(stop);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            var url=Api+"/compare/v"+previous+"..."+release.Commit;
            using var diff=JsonDocument.Parse(await client.GetByteArrayAsync(url,timeout.Token));
            var titles=diff.RootElement.GetProperty("commits").EnumerateArray()
                .Select(c=>c.GetProperty("commit").GetProperty("message").GetString()!.Split('\n')[0]
                    .Replace("[skip ci]","").Trim())
                .Where(t=>t.Length>0 && !t.StartsWith("Build Windows recorder for testing",StringComparison.Ordinal))
                .Select(t=>"• "+t).ToArray();
            if(titles.Length>0)return release with { Notes="Changes since "+previous+"\r\n"+
                string.Join("\r\n",titles)+"\r\n\r\n"+release.Notes };
        }
        catch(Exception e) when(e is HttpRequestException or JsonException or KeyNotFoundException or
            InvalidOperationException or TaskCanceledException)
        { stop.ThrowIfCancellationRequested(); }
        return release;
    }

    internal static async Task<byte[]> Download(HttpClient client,Release release,CancellationToken stop)
    {
        // Never execute a URL or command taken from release metadata.
        string prefix=Repo+"/releases/download/v"+release.Version+"/";
        var sums=await client.GetStringAsync(prefix+"SHA256SUMS.txt",stop);
        var bytes=await client.GetByteArrayAsync(prefix+Setup,stop);
        var hash=Checksum(release,bytes,sums);
        using var doc=JsonDocument.Parse(await client.GetByteArrayAsync(Api+"/attestations/sha256:"+release.Digest,stop));
        var proof=doc.RootElement.GetProperty("attestations")[0].GetProperty("bundle");
        await Verify(hash,release.Commit,proof,stop);
        return bytes;
    }

    internal static async Task Verify(byte[] hash,string commit,JsonElement bundle,CancellationToken stop)
    {
        var policy=new Sigstore.VerificationPolicy {
            CertificateIdentity=new Sigstore.CertificateIdentity {
                Issuer="https://token.actions.githubusercontent.com",
                SubjectAlternativeName=Repo+"/.github/workflows/windows.yml@refs/heads/main",
                Extensions=new Sigstore.CertificateExtensionPolicy {
                    SourceRepositoryUri=Repo, SourceRepositoryDigest=commit,
                    SourceRepositoryRef="refs/heads/main"
                }
            }
        };
        var verified=await new Sigstore.SigstoreVerifier().VerifyDigestAsync(hash,Sigstore.HashAlgorithmType.Sha256,
            Sigstore.SigstoreBundle.Deserialize(bundle.GetRawText()),policy,stop);
        if(verified.Statement is not { PredicateType:"https://slsa.dev/provenance/v1" } statement ||
           !statement.Subject.Any(s=>s.Name==Setup && s.Digest.TryGetValue("sha256",out var digest) &&
               digest==Convert.ToHexStringLower(hash)))
            throw new InvalidDataException("No matching installer in the signed build provenance.");
    }

#if NATIVE_PREVIEW
    [DllImport("NativeServices",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int UpdatePanel(string? summary,string? notes,int offer);

    // Exercise the real window and message loop without contacting GitHub.
    public static void TestWindow() => Show("Testing update window", "Offline visibility check");

    static bool Show(string summary,string notes,bool offer=false)
    {
        int choice=UpdatePanel(summary,notes,offer?1:0);
        while(choice==0)choice=UpdatePanel(null,null,0);
        return offer && choice==1;
    }

    sealed class WindowClosed : OperationCanceledException { }

    static T Wait<T>(string message,Func<CancellationToken,Task<T>> work)
    {
        using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(4));
        if(UpdatePanel(message,"",0)<0)throw new WindowClosed();
        var task=Task.Run(()=>work(timeout.Token));
        while(!task.IsCompleted)
            if(UpdatePanel(null,null,0)<0)
            {
                timeout.Cancel();
                throw new WindowClosed();
            }
        return task.GetAwaiter().GetResult();
    }

    internal static async Task<string?> CheckRecorder(CancellationToken stop)
    {
        try
        {
            byte[] state=await Tray.ReadStatus(stop);
            return BlockReason(BitConverter.ToInt32(state,4),BitConverter.ToInt32(state,8));
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or TimeoutException or OperationCanceledException)
        { return "Cannot confirm recorder activity. Check that TVSPWindows is running."; }
    }

    public static void Run()
    {
        using var mutex=new Mutex(true,@"Local\TVSPWindows-Update",out bool first);
        if(!first)return;
        string stage="Checking GitHub for updates";
        try
        {
            using var client=Client();
            var current=Version.Parse(Mail.ServerVersion);
            var latest=Wait(stage+"...",stop=>Latest(client,stop));
            string versions=$"Installed: {current}      Latest: {latest.Version}\r\n";
            if(latest.Version<=current)
            {
                Show(versions+"No newer stable release is available.",latest.Notes);
                return;
            }
            var blocked=Wait("Checking recorder activity...",CheckRecorder);
            if(blocked!=null)
            {
                Show(versions+blocked,latest.Notes);
                return;
            }
            if(!Show(versions+"Setup will stop the recorder. Finish playback before upgrading.",latest.Notes,true))return;
            stage="Downloading and verifying the installer";
            var bytes=Wait(stage+"...",stop=>Download(client,latest,stop));
            stage="Starting Windows Setup";
            var temp=Directory.CreateTempSubdirectory("TVSP-");
            string path=Path.Combine(temp.FullName,Setup);
            bool started=false;
            try
            {
                using(var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))file.Write(bytes);
                File.WriteAllText(path+":Zone.Identifier","[ZoneTransfer]\r\nZoneId=3\r\n");
                // Keep a read lock through the elevation prompt. Verify the actual
                // file again after staging and bind its version to the release.
                using var locked=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read);
                if(Convert.ToHexStringLower(SHA256.HashData(locked))!=latest.Digest)
                    throw new InvalidDataException("The staged installer changed.");
                var info=FileVersionInfo.GetVersionInfo(path);
                if(new Version(info.FileMajorPart,info.FileMinorPart,info.FileBuildPart)!=latest.Version)
                    throw new InvalidDataException("The installer version does not match the release.");
                blocked=Wait("Rechecking recorder activity...",CheckRecorder);
                if(blocked!=null){Show(blocked,"Setup was not started. Try again between recordings.");return;}
                using var setup=Process.Start(new ProcessStartInfo(path) {
                    UseShellExecute=true,Verb="runas",WorkingDirectory=Environment.SystemDirectory
                })??throw new IOException("Setup did not start.");
                started=true;
            }
            finally
            {
                if(!started)
                {
                    try { File.Delete(path); temp.Delete(); }
                    catch(Exception e) when(e is IOException or UnauthorizedAccessException) { }
                }
            }
        }
        catch(WindowClosed) { }
        catch(System.ComponentModel.Win32Exception e) when(e.NativeErrorCode==1223) { }
        catch(Exception e)
        {
            Show(stage+" failed.",e.Message+"\r\n\r\nNo update was installed. Try again or visit "+Repo+"/releases/latest");
        }
    }
#endif
}
