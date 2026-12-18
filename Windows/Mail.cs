using System.Net;
using System.Net.Mail;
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
        string Field(string label,string key,string control)=>
            $"<tr><td><label for='{key}'>{label}</label></td><td>{control}</td></tr>";
        string Toggle(string label,string key)=>Field(label,key,
            $"<input type='checkbox' id='{key}' name='{key}' value='1' {Checked(s.On(key))}>");
        string TextBox(string label,string key,string fallback="")=>Field(label,key,
            $"<input type='text' id='{key}' name='{key}' value='{H(s.Get(key,fallback))}'>");
        var security="<select name='email.security' id='email.security'>"+Option("0","None",s.Int("email.security")==0)+
            Option("1","STARTTLS (Windows TLS)",s.Int("email.security")!=0)+"</select>";
        var password="<input type='password' name='email.auth.password' id='email.auth.password' placeholder='Unchanged' autocomplete='new-password'>";
        return Html(Screen("Email Notifications",$"""
            <div class="bar pageHeading"><h1>Email Notifications</h1></div>
            <section class="mailPanel">
              <form method="post" action="?action=42">
                <div class="bar band"><h2>Send email for the following events</h2></div>
                <table class="standardTable mailRows" aria-label="Notification events"><tbody>
                  {Toggle("Server Started","email.send.serverstarted")}
                  {Toggle("Capture Warnings","email.send.onwarning")}
                  {Toggle("Capture Finished","email.send.capfinished")}
                  {Toggle("Weekly Report","email.send.weeklyreport")}
                  {Toggle("Email on XMLTV update","email.send.xmltv")}
                  {Toggle("EPG Data Loaded","email.send.epgloaded")}
                  {Toggle("Free Space Low","email.send.freespacelow")}
                </tbody></table>
                <div class="bar band"><h2>Email Server Options</h2>
                  <button type="button" class="helpIcon" onclick="showHelp('email.server.options')" aria-label="Email server help"><img src="/images/help.png" alt="" width="24" height="24"></button>
                </div>
                <table class="standardTable mailRows" aria-label="Email server options"><tbody>
                  {TextBox("To Address","email.to")}
                  {TextBox("From Address","email.from")}
                  {TextBox("Server Address","email.server.address")}
                  {TextBox("Server Port","email.server.port","25")}
                  {Toggle("Use Authentication","email.auth.enabled")}
                  {TextBox("User Name","email.auth.user")}
                  {Field("Password","email.auth.password",password)}
                  {Field("Security","email.security",security)}
                  {Toggle("Log Email Debug Info","email.debug.enabled")}
                </tbody></table>
                <div class="formFooter"><input type="submit" class="primary" value="Apply Settings"></div>
              </form>
              <form method="post" class="formFooter testEmail" action="?action=43" onsubmit="return confirm('Send a test email using the saved settings?')">
                <span>Apply any changes before sending a test email.</span>
                <button type="submit" class="primary">Send Test Email</button>
              </form>
            </section>
            """));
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
