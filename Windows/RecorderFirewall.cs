using System.Diagnostics;
using System.Text;

static class RecorderFirewall
{
    public static volatile string Status="Checking…";

    // Never construct a command from form fields. Use the system NetSecurity
    // module and a stable internal name independent of the display name.
    const string Script="""
        $ErrorActionPreference = 'Stop'
        try {
            Import-Module NetSecurity
            $id = 'TVSPWindows-RemoteHTTPS-73d2a618'
            $owner = 'Managed by TVSPWindows Network Access'
            $rule = Get-NetFirewallRule -PolicyStore PersistentStore -All |
                Where-Object { $_.Name -eq $id }
            if ($rule) {
                if ($rule.Description -ne $owner) { throw 'Firewall rule name already in use.' }
                $rule | Remove-NetFirewallRule -Confirm:$false
            }
            if ($env:TVSP_RULE_PORT) {
                $params = @{
                    Name = $id
                    DisplayName = 'TV Scheduler Pro – Remote Access'
                    Description = $owner
                    PolicyStore = 'PersistentStore'
                    Direction = 'Inbound'
                    Enabled = 'True'
                    Action = 'Allow'
                    Profile = 'Private'
                    Protocol = 'TCP'
                    LocalPort = $env:TVSP_RULE_PORT
                    LocalAddress = $env:TVSP_RULE_IPS -split ','
                    RemoteAddress = $env:TVSP_RULE_SCOPE
                    Program = $env:TVSP_RULE_PROGRAM
                    EdgeTraversalPolicy = 'Block'
                }
                New-NetFirewallRule @params | Out-Null
            }
        } catch { Write-Output $_.Exception.Message; exit 1 }
        """;

    public static bool Apply(Listener? listener,ILogger? log=null)
    {
        try
        {
            // Keep the marker until successful removal, including after a failed
            // restart or a manually deleted listener.json.
            string marker=Path.Combine(Store.Root,"firewall.managed");
            bool enable=listener?.FirewallScope!=null && listener.Bound.Length>0;
            if(!enable && listener!=null && !File.Exists(marker))
            {
                Status=listener.FirewallScope==null?"Automatic management off.":"No active HTTPS addresses.";
                return true;
            }
            string system=Environment.SystemDirectory;
            string folder=Path.Combine(system,@"WindowsPowerShell\v1.0");
            var start=new ProcessStartInfo(Path.Combine(folder,"powershell.exe"))
            {
                UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=system,
                RedirectStandardOutput=true,RedirectStandardError=true,
                Arguments="-NoLogo -NoProfile -NonInteractive -EncodedCommand "+
                    Convert.ToBase64String(Encoding.Unicode.GetBytes(Script))
            };
            start.Environment["PSModulePath"]=Path.Combine(folder,"Modules");
            start.Environment.Remove("TVSP_RULE_PORT");
            string result="Managed rule removed or absent.";
            if(enable && listener!=null)
            {
                string scope=Listener.FirewallNetwork(listener.FirewallScope!);
                string program=Environment.ProcessPath??throw new InvalidOperationException("Unknown recorder executable.");
                if(!Path.GetFileName(program).Equals("TVSchedulerPro.exe",StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Firewall management requires TVSchedulerPro.exe.");
                start.Environment["TVSP_RULE_PROGRAM"]=program;
                start.Environment["TVSP_RULE_PORT"]=listener.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
                start.Environment["TVSP_RULE_IPS"]=string.Join(",",listener.Bound);
                start.Environment["TVSP_RULE_SCOPE"]=scope;
                File.WriteAllText(marker,"");
                result=$"Rule created for Private TCP {listener.Port} from {scope}.";
            }
            using var process=Process.Start(start)??throw new IOException("Could not start Windows PowerShell.");
            var output=process.StandardOutput.ReadToEndAsync();
            var errors=process.StandardError.ReadToEndAsync();
            if(!process.WaitForExit(15000))
            {
                process.Kill(true);
                throw new TimeoutException("Windows Firewall did not respond in 15 seconds.");
            }
            if(process.ExitCode!=0)
                throw new IOException(output.Result.Trim() is { Length: >0 } message?message:errors.Result.Trim());
            if(!enable && File.Exists(marker))File.Delete(marker);
            Status=result;
            return true;
        }
        catch(Exception e)
        {
            Status="Update failed. Check administrator rights and firewall policy. "+e.Message;
            log?.LogWarning(e,"Could not update the TVSP firewall rule");
            return false;
        }
    }
}
