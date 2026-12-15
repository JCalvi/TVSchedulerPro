using System.Runtime.InteropServices;
using System.Xml.Linq;
using Microsoft.Win32.SafeHandles;

partial record State
{
    public void SaveDetails(Job j,ILogger logger)
    {
        var p=j.Show;
        string stem=Path.GetFileNameWithoutExtension(j.File);
        var art=Get("capture_art.path.details","none");
        string image=art.Equals("same",StringComparison.OrdinalIgnoreCase)?stem+".jpg":
            Local(art)?Path.Combine(art,string.Concat(p.Title.Split(Path.GetInvalidFileNameChars()))+".jpg"):"";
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
        var plot=new XElement("plot",p.Description);
        var genre=new XElement("genre",p.Category);
        Write("capture.path.details",Path.GetFileName(j.File)+".xml",new XElement("capture",
            new XElement("name",p.Title),new XElement("channel",p.Channel),new XElement("start",j.Start),
            new XElement("stop",j.End),new XElement("filename",j.File),new XElement("description",p.Description)));
        Write("capture_tvnfo.path.details","tvshow.nfo",new XElement("tvshow",new XElement("title",p.Title),plot,genre));
        Write("capture_epnfo.path.details",stem+".nfo",new XElement("episodedetails",
            new XElement("title",p.Subtitle==""?p.Title:p.Subtitle),new XElement("showtitle",p.Title),
            new XElement("aired",p.Start.LocalDateTime.ToString("yyyy-MM-dd")),plot,genre,
            new XElement("mpaa",p.Rating),p.Directors.Split(", ",StringSplitOptions.RemoveEmptyEntries).Select(d=>new XElement("director",d)),
            image==""?null:new XElement("thumb",image),
            p.Actors.Split(", ",StringSplitOptions.RemoveEmptyEntries).Select(a=>new XElement("actor",new XElement("name",a)))));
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
