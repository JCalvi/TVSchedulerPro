using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

partial record State
{
    static readonly string[] PictureTypes=[".jpg",".jpeg",".png",".webp"];
    static string ArtKey(string title)=>Regex.Replace(title,@"&|and| +|-\d+|-","",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static string LegacyArtName(string title)=>Regex.Replace(title,"[^A-Za-z0-9()]","");
    // xml2nfo.vbs applied Image_Strip_List to the already filtered v299 ws_name.
    static string ScriptArtName(string title)=>ArtKey(Regex.Replace(title.Trim(),"[^A-Za-z0-9 ()]","-"));
    static bool CollectionArt(string name)=>LegacyArtName(name).Equals("TVRecordings",StringComparison.OrdinalIgnoreCase);
    static string PictureName(string title)=>string.Concat(title.Split(Path.GetInvalidFileNameChars())).Trim();
    string RecordingArt(string media,string title)
    {
        var art=Get("capture_art.path.details","none");
        if(art.Equals("same",StringComparison.OrdinalIgnoreCase))return Path.GetFileNameWithoutExtension(media)+".jpg";
        if(!Local(art))return "";
        var name=PictureName(title);
        foreach(var stem in new[]{name,LegacyArtName(name),ArtKey(name),ScriptArtName(title)}.Where(x=>x!="").Distinct(StringComparer.OrdinalIgnoreCase))
            foreach(var ext in PictureTypes)
            {
                var candidate=Path.Combine(art,stem+ext);
                if(File.Exists(candidate))return candidate;
            }
        return name==""?"":Path.Combine(art,name+".jpg");
    }

    static readonly SemaphoreSlim ArtGate=new(1);
    internal string RefreshArtwork(CancellationToken ct,Action<string,string,string,string,string>? report=null)
    {
        if(!ArtGate.Wait(0))return "An artwork refresh is already running.";
        try
        {
            string art=Get("capture_art.path.details","none"),nfo=Get("capture_epnfo.path.details","none");
            bool sameArt=art.Equals("same",StringComparison.OrdinalIgnoreCase),sameNfo=nfo.Equals("same",StringComparison.OrdinalIgnoreCase);
            if(!sameArt && (!Local(art)||!Directory.Exists(art)))return "Save an available artwork folder or same first.";
            if(!sameNfo && (!Local(nfo)||!Directory.Exists(nfo)))return "Save an available episode NFO folder or same first.";
            var options=new EnumerationOptions{RecurseSubdirectories=true,IgnoreInaccessible=true,AttributesToSkip=FileAttributes.ReparsePoint|FileAttributes.System|FileAttributes.Hidden};
            var pictures=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var index=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            if(!sameArt)
            {
                foreach(var file in Directory.EnumerateFiles(art,"*",options))
                {
                    ct.ThrowIfCancellationRequested();
                    if(!PictureTypes.Contains(Path.GetExtension(file),StringComparer.OrdinalIgnoreCase))continue;
                    pictures.Add(Path.GetFullPath(file));
                    var stem=Path.GetFileNameWithoutExtension(file);
                    foreach(var key in new[]{"="+stem,"-"+LegacyArtName(stem),"~"+ArtKey(stem)})
                        if(!index.TryAdd(key,file))index[key]="";
                }
            }
            string? Lookup(string name)
            {
                string? Find(string prefix,string value)=>value==""?null:index.GetValueOrDefault(prefix+value);
                return Find("=",name)??Find("=",LegacyArtName(name))??Find("=",ArtKey(name))??
                    Find("=",ScriptArtName(name))??Find("-",LegacyArtName(name))??Find("~",ArtKey(name));
            }
            int changed=0,unchanged=0,missing=0,errors=0;
            var visited=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var root in Paths.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if(!Local(root)||!Directory.Exists(root)){errors++;report?.Invoke("Errors",root,"","","Recording folder unavailable");continue;}
                foreach(var media in Directory.EnumerateFiles(root,"*",options))
                {
                    ct.ThrowIfCancellationRequested();
                    if(Path.GetExtension(media).ToLowerInvariant() is not (".ts" or ".mpg" or ".mpeg" or ".dvr-ms" or ".m2ts" or ".mp4" or ".mkv"))continue;
                    string stem=Path.GetFileNameWithoutExtension(media);
                    if(stem.Equals("tvshow",StringComparison.OrdinalIgnoreCase))continue;
                    var file=Path.Combine(sameNfo?Path.GetDirectoryName(media)!:nfo,stem+".nfo");
                    if(!File.Exists(file)||!visited.Add(file))continue;
                    void Record(string group,string reason,string before="",string after="")=>report?.Invoke(group,file,before,after,reason);
                    try
                    {
                        var info=new FileInfo(file);
                        if(info.LinkTarget!=null || info.Length>4_194_304){errors++;Record("Errors","NFO is a link or exceeds 4 MB");continue;}
                        var stamp=info.LastWriteTimeUtc;
                        XDocument doc;
                        using(var reader=XmlReader.Create(file,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,MaxCharactersInDocument=4194304}))
                            doc=XDocument.Load(reader,LoadOptions.PreserveWhitespace);
                        if(doc.Root is not {} episode || episode.Name!="episodedetails")continue;
                        var programme=PictureName((string?)episode.Element("title")??"");
                        var series=PictureName((string?)episode.Element("showtitle")??"");
                        var dated=Regex.Match(stem,@"^\(\d{4}-\d\d-\d\d \d\d[-.]\d\d\)\s+(.+)$");
                        var filename=dated.Success?dated.Groups[1].Value:"";
                        // A collection's showtitle must never select a common image for its episodes.
                        var names=new[]{programme,filename,series}.Where(x=>x!=""&&!CollectionArt(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                        var title=names.FirstOrDefault()??"";
                        var thumb=episode.Element("thumb");
                        var previous=thumb?.Value??"";
                        // Respect a working thumbnail even if the NFO uses a collection title.
                        var existing=previous.Trim();
                        var previousName=Path.GetFileNameWithoutExtension(existing);
                        bool generic=CollectionArt(previousName);
                        if(!generic && existing!="" && PictureTypes.Contains(Path.GetExtension(existing),StringComparer.OrdinalIgnoreCase))
                        {
                            if(!Path.IsPathRooted(existing) && existing==Path.GetFileName(existing))
                                existing=Path.Combine(Path.GetDirectoryName(media)!,existing);
                            if(Local(existing) && (pictures.Contains(Path.GetFullPath(existing)) ||
                                (string.Equals(Path.GetDirectoryName(existing),Path.GetDirectoryName(media),StringComparison.OrdinalIgnoreCase) && File.Exists(existing))))
                            {
                                unchanged++;
                                Record("Unchanged","Existing thumbnail found",previous,existing);
                                continue;
                            }
                        }
                        string? match=null;
                        if(sameArt)match=PictureTypes.Select(ext=>Path.ChangeExtension(media,ext)).FirstOrDefault(File.Exists);
                        else foreach(var candidate in names)
                        {
                            match=Lookup(candidate);
                            if(match!=null){title=candidate;break;}
                        }
                        if(string.IsNullOrEmpty(match)||(!sameArt && title==""))
                        {
                            missing++;
                            var wanted=sameArt?stem:title;
                            var reason=title==""?"Missing programme title":match==""?"Multiple matching images":"No matching image";
                            Record("Unmatched",reason,previous,wanted==""?"":wanted+" ("+string.Join(", ",PictureTypes)+")");
                            continue;
                        }
                        if(sameArt)match=Path.GetFileName(match);
                        if(previous.Equals(match,StringComparison.OrdinalIgnoreCase) || episode.Elements("thumb").Skip(1).Any() ||
                            thumb?.HasAttributes==true || (previous!="" &&
                            (previous.Contains("://") || previous.StartsWith(@"\\") ||
                            (!generic && !string.Equals(Path.GetFileNameWithoutExtension(previous),stem,StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(previousName,ScriptArtName(title),StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(LegacyArtName(previousName),LegacyArtName(title),StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(ArtKey(previousName),ArtKey(title),StringComparison.OrdinalIgnoreCase)))))
                        {unchanged++;Record("Unchanged",previous.Equals(match,StringComparison.OrdinalIgnoreCase)?"Already matched":"Kept custom artwork",previous,match);continue;}
                        episode.SetElementValue("thumb",match);
                        var temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
                        try
                        {
                            doc.Save(temp,SaveOptions.DisableFormatting);
                            if(File.GetLastWriteTimeUtc(file)!=stamp){errors++;Record("Errors","File changed while refreshing");continue;}
                            File.Replace(temp,file,null);
                            changed++;
                            Record("Updated","Thumbnail updated",previous,match);
                        }
                        finally {File.Delete(temp);}
                    }
                    catch(Exception ex) when(ex is IOException or XmlException or UnauthorizedAccessException or ArgumentException){errors++;Record("Errors",ex.Message);}
                }
            }
            return $"{changed} updated · {unchanged} unchanged · {missing} unmatched · {errors} errors";
        }
        finally {ArtGate.Release();}
    }
}

sealed partial class Classic
{
    static volatile ArtReport? lastArtReport;
    sealed record ArtReport(string Id,string Body);
    IResult RunArtworkReport(CancellationToken ct)
    {
        var state=S;
        var groups=new[]{"Errors","Unmatched","Updated","Unchanged"}.ToDictionary(k=>k,_=>new List<string>());
        var summary=state.RefreshArtwork(ct,(group,file,before,after,reason)=>
            groups[group].Add($"<tr><td>{H(file)}</td><td>{H(reason)}</td><td>{H(before)}</td><td>{H(after)}</td></tr>"));
        if(!summary.Contains(" updated · "))return Results.Text(summary);
        var id=Guid.NewGuid().ToString("N");
        var body=new System.Text.StringBuilder();
        body.Append($"<h1>NFO artwork report</h1><section class='pad'><strong>{H(summary)}</strong><p>{DateTime.Now:dd MMM yyyy HH:mm:ss} · Artwork folder {H(state.Get("capture_art.path.details"))}</p>");
        foreach(var group in groups.Where(g=>g.Value.Count>0))
            body.Append($"<a style='margin-right:16px' href='#art{group.Key}'>{group.Key} ({group.Value.Count})</a>");
        body.Append("</section>");
        foreach(var group in groups.Where(g=>g.Value.Count>0))
        {
            body.Append($"<section class='pad' id='art{group.Key}'><h2>{group.Key} ({group.Value.Count})</h2><table class='standardTable' style='table-layout:fixed;width:100%;overflow-wrap:anywhere'><thead><tr><th>NFO file or folder</th><th>Result</th><th>Previous thumbnail</th><th>Matched or expected image</th></tr></thead><tbody>");
            foreach(var row in group.Value)body.Append(row);
            body.Append("</tbody></table></section>");
        }
        lastArtReport=new(id,body.ToString());
        return Results.Text(summary+"\n"+id);
    }

    IResult ArtworkReportPage()
    {
        var report=lastArtReport;
        return Html(Screen("NFO artwork report",report!=null && report.Id==Q("id")?report.Body:
            "<p>This report has expired. Refresh NFO artwork again in General Options.</p>"));
    }
}
