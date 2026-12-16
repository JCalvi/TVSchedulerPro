using System.Net;
using System.Net.Mail;
using System.Text.RegularExpressions;
sealed partial class Classic
{
    static readonly (string key,string tag)[] EmailFlags=[("email.send.serverstarted","sendServerStarted"),("email.send.onwarning","sendOnWarning"),
        ("email.send.capfinished","sendCapFinished"),("email.send.weeklyreport","sendWeeklyReport"),("email.send.epgloaded","sendEpgLoaded"),("email.send.xmltv","sendXmltv"),
        ("email.send.freespacelow","sendFreeSpaceLow"),("email.auth.enabled","emailAuthEnabled"),("email.debug.enabled","emailDebugEnabled")];
    static readonly (string key,string tag)[] EmailText=[("email.to","emailTo"),("email.from","emailFrom"),("email.server.address","emailServer"),
        ("email.server.port","emailPort"),("email.auth.user","emailAuthUser")];
    async Task<IResult> EmailPage()
    {
        var s=S;
        if(Action=="43")
        {
            if(!post) return Change("?action=41",()=>{});
            string message;
            try { await Mail.Send(s,"Test email","TV Scheduler Pro email test."); message="SMTP server accepted the test message."; }
            catch(Exception e) { message=e.Message; }
            return Html(Template("SendTestEmail",("sendLog",H(message))));
        }
        if(Action=="42") return Change("?action=41",()=>store.Update(x=>{
            Number("email.server.port",1,65535);
            if(Flag("email.auth.enabled")&&!Flag("email.security")) throw new InvalidDataException("Use STARTTLS for authenticated email.");
            var next=x.SetOptions(EmailText.Select(p=>(p.key,Q(p.key).Trim())).Concat(EmailFlags.Select(p=>(p.key,Bit(p.key)))).ToArray())
                .SetOptions(("email.security",Bit("email.security")));
            return next.SetOptions(("email.auth.password",Password(next,"email.auth.password","email.auth.password","email.server.address","email.server.port","email.auth.user")));
        }));
        var fields=EmailFlags.Select(p=>(p.tag,(object?)Checked(s.On(p.key)))).Concat(EmailText.Select(p=>(p.tag,(object?)H(s.Get(p.key,p.tag=="emailPort"?"25":""))))).ToArray();
        var html=Template("EmailOptions",fields).Replace("type='text' name='email.auth.password'","type='password' placeholder='Unchanged' name='email.auth.password'");
        html=html.Replace("<tr><td align='left'>EPG Data Loaded</td>",
            $"<tr><td align='left'><label for='xmltvReport' title='Send the Auto-Add report when a watched XMLTV file changes'>Email on XMLTV update</label></td><td colspan='2'><input type='checkbox' id='xmltvReport' title='Send the Auto-Add report when a watched XMLTV file changes' name='email.send.xmltv' value='1' {Checked(s.On("email.send.xmltv"))}></td></tr><tr><td align='left'>EPG Data Loaded</td>");
        return Html(Regex.Replace(html,"<SELECT name=\"email.security\">.*?</SELECT>","<select name='email.security'>"+Option("0","None",s.Int("email.security")==0)+Option("1","STARTTLS (Windows TLS)",s.Int("email.security")!=0)+"</select>",RegexOptions.Singleline|RegexOptions.IgnoreCase));
    }
}
static class Mail
{
    internal static async Task Send(State s,string subject,string body)
    {
        if(s.Get("email.server.address")=="") throw new InvalidDataException("Enter the SMTP server first.");
        using var client=new SmtpClient(s.Get("email.server.address"),s.Int("email.server.port",25)){EnableSsl=s.Int("email.security")!=0};
        if(s.On("email.auth.enabled"))
        {
            if(!client.EnableSsl) throw new InvalidDataException("SMTP authentication requires STARTTLS.");
            client.Credentials=new NetworkCredential(s.Get("email.auth.user"),State.Reveal(s.Get("email.auth.password")));
        }
        using var message=new MailMessage(s.Get("email.from"),s.Get("email.to").Replace(';',','),"TV Scheduler Pro - "+subject,body);
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await client.SendMailAsync(message,timeout.Token);
    }
    internal static void Notify(State s,string key,string body)
    {
        if(!s.On("email.send."+key)) return;
        _=Task.Run(async ()=>{
            try { await Send(s,key=="xmltv"?"XMLTV update and Auto-Add results":key,body); if(s.On("email.debug.enabled")) Console.WriteLine("SMTP accepted "+key); }
            catch(Exception e) { Console.Error.WriteLine("SMTP "+key+" failed: "+e.Message); }
        });
    }
}
