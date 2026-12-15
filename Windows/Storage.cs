using System.Text.RegularExpressions;

record SavedFile(string File,DateTimeOffset Expires,long Size,DateTime Modified);
partial record State
{
    public List<SavedFile> Managed {get;init;}=[];
    public List<string> Deletions {get;init;}=[];
    public State Purge(string? drive=null,long target=0)
    {
        var remaining=Managed.ToList();
        var log=Deletions.ToList();
        foreach(var entry in Managed.OrderBy(e=>e.Expires))
        {
            if(entry.Expires==DateTimeOffset.MaxValue) continue;
            if(drive==null && entry.Expires>DateTimeOffset.Now) continue;
            if(drive!=null && !drive.Equals(Path.GetPathRoot(entry.File),StringComparison.OrdinalIgnoreCase)) continue;
            if(drive!=null && new DriveInfo(drive).AvailableFreeSpace>=target) break;
            try
            {
                var f=new FileInfo(entry.File);
                if(f.Exists)
                {
                    if(f.Length!=entry.Size||f.LastWriteTimeUtc!=entry.Modified||f.LinkTarget!=null) continue;
                    f.Delete();
                    log.Insert(0,$"{DateTime.Now:g} {entry.File}");
                }
                remaining.Remove(entry);
            }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException) { Console.Error.WriteLine(e.Message); }
        }
        return remaining.Count==Managed.Count?this:this with {Managed=remaining,Deletions=log.Take(100).ToList()};
    }
    public string RecordingPath(Store store,Job j,string extension)
    {
        var paths=Paths;
        var choices=j.PathIndex>=0&&j.PathIndex<paths.Length?new[]{paths[j.PathIndex]}:paths;
        long estimate=On("capture.includecalculatedusage")?(long)((j.End-j.Start).TotalSeconds*Int("capture.averagedatarate",6000000)/8):0;
        long hard=1048576L*Int("capture.minspacehard",100),soft=Math.Max(hard,1048576L*Int("capture.minspacesoft",500))+estimate;
        long Free(string folder)
        {
            try { return new DriveInfo(Path.GetPathRoot(folder)!).AvailableFreeSpace; }
            catch(IOException) { return -1; }
        }
        var sorted=On("capture.autoselectmethod")?choices:choices.OrderByDescending(Free).ToArray();
        string? folder=sorted.FirstOrDefault(p=>Free(p)>=soft)??sorted.MaxBy(Free);
        if(folder==null) throw new IOException("No capture path.");
        if(Free(folder)<soft&&On("capture.deletetofreespace")) store.Update(s=>s.Purge(Path.GetPathRoot(folder),soft));
        if(Free(folder)<soft) Mail.Notify(this,"freespacelow",folder);
        if(Free(folder)<hard) throw new IOException("Below hard free space limit.");
        var pattern=j.Pattern is "" or "default"?Patterns.FirstOrDefault(v=>v!="default")??"%y%m%d-%h%M %n":j.Pattern;
        string Segment(string v)
        {
            var text=ExpandPattern(v,j.Show);
            text=Regex.Replace(text,"[^a-zA-Z0-9 _.-]","_").Trim(' ','.');
            return text==""?"Recording":text[..Math.Min(text.Length,96)];
        }
        var parts=pattern.Split('/','\\').Select(Segment).ToArray();
        foreach(var part in parts.SkipLast(1)) folder=Path.Combine(folder,part);
        Directory.CreateDirectory(folder);
        return Path.Combine(folder,$"{parts[^1]} {Guid.NewGuid():N}.{extension}");
    }
    internal static string ExpandPattern(string pattern,Show show)
    {
        var time=show.Start.LocalDateTime;
        return Regex.Replace(pattern,"%[ymdhMnstcD]",m=>m.Value switch {
            "%n"=>show.Title,"%s"=>show.Subtitle,"%t"=>show.Category,"%c"=>show.Channel,"%D"=>time.ToString("dddd"),
            "%y"=>time.ToString("yyyy"),"%M"=>time.ToString("mm"),"%m"=>time.ToString("MM"),"%h"=>time.ToString("HH"),_=>time.ToString("dd")});
    }
}
