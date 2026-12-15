using Microsoft.Extensions.Logging.Abstractions;
sealed partial class Classic
{
    public static void Verify()
    {
        var temp=Directory.CreateTempSubdirectory();
        try
        {
            var db=new Store(temp.FullName);
            var guide=new Listings(db,NullLogger<Listings>.Instance);
            var recorder=new Recorder(db,NullLogger<Recorder>.Instance);
            var ui=new Classic(db,guide,recorder,()=>Task.FromResult(new Dictionary<string,string>()));
            void Check(string html,params string[] values)
            {
                foreach(var v in values) if(!html.Contains(v,StringComparison.OrdinalIgnoreCase))
                    throw new Exception("Missing classic HTML: "+v);
            }
            Check(ui.Status(),"TV Scheduler Pro System Status","/images/logo.png","No running captures","No pending schedules","No EPG items");
            Check(ui.Calendar(),"calendarTitle","calendarToday");
            Check(ui.ScheduleList(),"No Schedule Items","Show Overlaps");
            Check(Raw("settings"),"System Options and Settings");
            var now=DateTimeOffset.Now;
            var show=new Show("ABC & One","News <live>",now.AddMinutes(-1),now.AddMinutes(29),"Studio");
            guide.Shows.Add(show);
            db.Update(s=>(s with {Channels=new(){[show.Channel]=new Channel(show.Channel,226500,7,1,2,3,1,2)}}).Add(show,0,0));
            Check(ui.Status(),"News &lt;live&gt;","ABC%20%26%20One");
            Check(ui.Grid(),"News &lt;live&gt;","/css/category.css","showTitle");
            Check(ui.ScheduleList(),"Pending Schedules","News &lt;live&gt;");
            Check(ui.Edit(),"ABC &amp; One");
            Check(ui.Search(),"qsearch");
            Check(ui.Programme(show),"News &lt;live&gt;");
            Console.WriteLine("Classic status, calendar, schedules, grid, search and programme templates passed");
        }
        finally { temp.Delete(true); }
    }
}
