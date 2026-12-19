using System.Runtime.InteropServices;
using System.Xml.Linq;
using Microsoft.Win32.SafeHandles;

partial record State
{
    public void SaveDetails(Job j,ILogger logger)
    {
        var p=j.Show;
        string stem=Path.GetFileNameWithoutExtension(j.File);
        string image=RecordingArt(j.File,p.Title);
        void Write(string key,string name,XElement xml)
        {
            var dir=Get(key,"none");
            if(dir.Equals("same",StringComparison.OrdinalIgnoreCase)) dir=Path.GetDirectoryName(j.File)!;
            if(!Local(dir)) return;
            var path=Path.Combine(dir,name);
            try
            {
                if(File.Exists(path)) return;
                Directory.CreateDirectory(dir);
                using var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write);
                xml.Save(output);
            }
            catch(Exception e) { logger.LogWarning(e,"Could not write capture metadata for {File}",j.File); }
        }
        var started=p.Start.LocalDateTime;
        string aired=started.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture);
        long epoch=p.Start.ToUnixTimeSeconds();
        int minutes=(int)Math.Round((p.End-p.Start).TotalMinutes);
        string[] People(string names)=>names.Split([", ","|"],StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
        var actors=People(p.Actors);
        var directors=People(p.Directors);
        var genres=p.Categories is {Length:>0}?p.Categories:People(p.Category);
        var plot=string.Join("\n",new[]{p.Channel+" · "+started.ToString("d MMM yyyy HH:mm"),
            string.Join(": ",new[]{p.Subtitle,p.Rating}.Where(x=>x!="")),p.Description==""?"":"\n"+p.Description}.Where(x=>x!=""));
        Write("capture.path.details",Path.GetFileName(j.File)+".xml",new XElement("capture",
            new XElement("name",p.Title),new XElement("channel",p.Channel),new XElement("start",j.Start),
            new XElement("stop",j.End),new XElement("filename",j.File),new XElement("description",p.Description),
            new XElement("ws_fullfilename",j.File),new XElement("ws_name",p.Title),new XElement("ws_channel",p.Channel),
            new XElement("ws_start",j.Start),new XElement("ws_stop",j.End),new XElement("epoch",epoch),new XElement("date",aired),
            new XElement("epg_start",p.Start),new XElement("epg_stop",p.End),new XElement("epg_duration",minutes),
            new XElement("epg_title",p.Title),new XElement("epg_subtitle",p.Subtitle),new XElement("epg_episode",p.Episode),
            new XElement("epg_description",p.Description),new XElement("epg_ratings",p.Rating),new XElement("epg_language",p.Language),
            new XElement("epg_actors",string.Join("|",actors)),new XElement("epg_directors",string.Join("|",directors)),
            new XElement("epg_category",string.Join("|",genres)),new XElement("epg_flags",string.Join("|",p.Flags??[]))));
        Write("capture_tvnfo.path.details","tvshow.nfo",new XElement("tvshow",new XElement("title",p.Title),
            new XElement("plot",p.Description),new XElement("genre",p.Category)));
        Write("capture_epnfo.path.details",stem+".nfo",new XElement("episodedetails",
            new XElement("title",p.Title),new XElement("showtitle",p.Title),new XElement("tagline",p.Subtitle),
            new XElement("season",0),new XElement("displayepisode",epoch),new XElement("id",epoch),
            new XElement("runtime",(j.StopAt.HasValue||j.PlannedEnd.HasValue)?Math.Max(0,(int)Math.Round((j.End-j.Start).TotalMinutes)):minutes),new XElement("studio",p.Channel),new XElement("premiered",aired),
            new XElement("aired",aired),new XElement("plot",plot),genres.Select(g=>new XElement("genre",g)),
            new XElement("mpaa",p.Rating),directors.Select(d=>new XElement("director",d)),
            image==""?null:new XElement("thumb",image),
            actors.Select(a=>new XElement("actor",new XElement("name",a)))));
    }
}

// Change only the indicators on the first keyboard, never the actual toggle-key states.
sealed class CaptureIndicators(ILogger log):IDisposable
{
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool DeviceIoControl(SafeFileHandle h,uint code,ref uint data,uint size,out uint result,uint length,out uint returned,IntPtr overlapped);
    SafeFileHandle? handle;
    uint original;
    int last=-1;
    public void Update(bool enabled,int count)
    {
        if(!enabled) { Dispose(); last=-1; return; }
        if(count==last) return;
        last=count;
        try
        {
            uint unit=0;
            if(handle==null)
            {
                handle=File.OpenHandle(@"\\?\GLOBALROOT\Device\KeyboardClass0",FileMode.Open,FileAccess.Write,FileShare.ReadWrite);
                if(!DeviceIoControl(handle,0xb0040,ref unit,4,out original,4,out _,IntPtr.Zero))
                { handle.Dispose(); handle=null; throw new IOException("Keyboard does not report indicator state."); }
            }
            uint indicators=(uint)(count switch {0=>0,1=>1,2=>3,_=>7})<<16;
            if(!DeviceIoControl(handle,0xb0008,ref indicators,4,out _,0,out _,IntPtr.Zero))
                throw new IOException("Keyboard does not accept indicator changes.");
        }
        catch(Exception e) { log.LogWarning(e,"Keyboard LEDs unavailable"); Dispose(); }
    }
    public void Dispose()
    {
        if(handle==null) return;
        DeviceIoControl(handle,0xb0008,ref original,4,out _,0,out _,IntPtr.Zero);
        handle.Dispose();
        handle=null;
    }
}
