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
                    MetadataCleanup.Deleted(this,f.FullName);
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
        return ReserveRecording(folder,j,extension);
    }
    internal string ReserveRecording(string folder,Job j,string extension)
    {
        bool Default(string p)=>string.IsNullOrWhiteSpace(p)||p.Equals("default",StringComparison.OrdinalIgnoreCase);
        var pattern=Default(j.Pattern)?Patterns.FirstOrDefault(p=>!Default(p))??"(%y-%m-%d %h-%M) %n":j.Pattern;
        string Segment(string v)
        {
            var text=ExpandPattern(v,j.Show with {Start=j.Start});
            text=Regex.Replace(text,@"[^a-zA-Z0-9 ()._&+,'!#@-]","-").Trim(' ','.');
            if(text=="")return "Recording";
            return Regex.IsMatch(text,@"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\.|$)",RegexOptions.IgnoreCase)?"_"+text:text;
        }
        var parts=pattern.Split('/','\\').Select(Segment).ToArray();
        Directory.CreateDirectory(folder);
        foreach(var part in parts.SkipLast(1))
        {
            folder=Path.Combine(folder,part);
            if((Directory.CreateDirectory(folder).Attributes & FileAttributes.ReparsePoint)!=0)
                throw new IOException("Recording subfolder cannot be a link.");
        }
        // Claim the name before starting DirectShow, which opens its output with CREATE_ALWAYS.
        for(int i=0;i<10000;i++)
        {
            var suffix=(i==0?"":"-"+i)+"."+extension;
            int limit=253-Path.Combine(folder,"x").Length-suffix.Length;
            if(limit<1)throw new IOException("Recording folder exceeds DirectShow limit.");
            var stem=parts[^1][..Math.Min(parts[^1].Length,limit)].TrimEnd(' ','.');
            var path=Path.Combine(folder,stem+suffix);
            if(File.Exists(path+".info")||Directory.Exists(path))continue;
            try
            {
                using var claim=File.Open(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
                return path;
            }
            catch(IOException) when(File.Exists(path)) { }
        }
        throw new IOException("No unused recording filename available.");
    }
    internal static string ExpandPattern(string pattern,Show show)
    {
        var time=show.Start.LocalDateTime;
        string Clean(string value)=>Regex.Replace(value.Trim(),"[^a-zA-Z0-9 ()]","-");
        var expanded=Regex.Replace(pattern,"%[ymdhMnstcD]",m=>m.Value switch {
            "%n"=>Clean(show.Title),"%s"=>Clean(show.Subtitle),"%t"=>Clean(show.Categories is {Length:>0}?string.Join("-",show.Categories):show.Category),
            "%c"=>Clean(show.Channel),"%D"=>time.ToString("ddd",System.Globalization.CultureInfo.InvariantCulture),
            "%y"=>time.ToString("yyyy"),"%M"=>time.ToString("mm"),"%m"=>time.ToString("MM"),"%h"=>time.ToString("HH"),_=>time.ToString("dd")});
        return Regex.Replace(expanded," +"," ").Trim();
    }
}
