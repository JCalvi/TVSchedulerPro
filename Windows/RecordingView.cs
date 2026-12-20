// The desktop and HTTPS recordings views share presentation only. Each caller
// supplies its own authorized rows and action links; no access policy lives here.
sealed partial class Classic
{
    string RecordingSort(HttpContext? ctx)
    {
        var sort=Q("sort",ctx?.Request.Cookies["tvsp-files"]??"newest");
        if(sort is not ("oldest" or "az" or "za"))sort="newest";
        if(ctx!=null && Q("sort")!="")ctx.Response.Cookies.Append("tvsp-files",sort,new CookieOptions{
            MaxAge=TimeSpan.FromDays(365),SameSite=SameSiteMode.Strict,Secure=ctx.Request.IsHttps});
        return sort;
    }

    static string RecordingSortOptions(string sort)=>
        Option("newest","Newest first",sort=="newest")+Option("oldest","Oldest first",sort=="oldest")+
        Option("az","Name A–Z",sort=="az")+Option("za","Name Z–A",sort=="za");

    static IEnumerable<T> OrderRecordings<T>(IEnumerable<T> files,string sort,Func<T,string> name,Func<T,DateTime> modified)
    {
        var comparer=StringComparer.OrdinalIgnoreCase;
        return sort switch {
            "az"=>files.OrderBy(name,comparer),
            "za"=>files.OrderByDescending(name,comparer),
            "oldest"=>files.OrderBy(modified).ThenBy(name,comparer),
            _=>files.OrderByDescending(modified).ThenBy(name,comparer)};
    }

    static string RecordingDuration(PvrRecording? info)
    {
        if(info==null||info.Duration<=0)return "—";
        var t=TimeSpan.FromSeconds(info.Duration);
        return t.TotalHours>=1?$"{(int)t.TotalHours}h {t.Minutes}m":$"{t.Minutes}m {t.Seconds:00}s";
    }

    static string RecordingActions(string? delete,string? task,string play,string? download=null,string item="")=>
        string.Join(" ",new[]{
            delete==null?"":Icon(delete,"delete","Delete recording",item:item),
            task==null?"":Icon(task,"RunTask","Run Task"),
            play,
            download==null?"":Icon(download,"down01","Download recording")
        }.Where(x=>x.Length!=0));

    IResult RecordingTasks(State state,string filename,string back,Func<string,WorkItem,string> link)
    {
        var tasks=string.Concat(state.Tasks.Where(t=>t.Value.Enabled).OrderBy(t=>t.Key).Select(t=>
            $"<tr><td class='itemheading'><a class='noUnder' data-item='{H(filename)}' href='{H(link(t.Key,t.Value))}'>{H(t.Key)}</a></td></tr>"));
        return Html(Template("CommandList",("filename",H(filename)),("backURL",H(back)),
            ("commandList",tasks==""?Row("No enabled tasks."):tasks)));
    }

    static string RecordingRow(string filename,long size,PvrRecording? info,string actions)
    {
        var detail=info?.EpisodeTitle??"";
        var name=$"<span title='{H(info?.Description??"")}'>{H(filename)}</span>";
        if(detail!="")name+=$"<small class='recordingEpisode'>{H(detail)}</small>";
        if(actions!="")actions=$"<span class='recordingActions'>{actions}</span>";
        return $"<tr><td class='separator recordingName'>{name}</td><td class='separator recordingChannel'>{H(info?.Channel??"")}</td><td class='separator recordingDuration'>{H(RecordingDuration(info))}</td><td class='separator recordingSize'>{size/1024:N0} KB</td><td class='separator'>{actions}</td></tr>";
    }

    static string RecordingScreen(string route,string sort,string rows,string emptyMessage,
        string? folder=null,string? back=null,string scripts="")
    {
        var pathField=folder==null?"":$"<input type='hidden' name='path' value='{H(folder)}'>";
        var backLink=back==null?"":$"<a class='recordingsBack' href='{H(back)}'><img src='/images/back.png' width='23' height='23' alt=''>Back</a>";
        if(rows=="")rows=$"<tr><td colspan='5' class='emptyState'>{H(emptyMessage)}</td></tr>";
        return Screen("Recorded Files",$"""
            <div id="recordingsHeading" class="bar pageHeading"><h1>Recorded Files</h1><form class="headingForm flex" method="get" action="{H(route)}">
            {pathField}<label>Sort <select name="sort" onchange="this.form.submit()">{RecordingSortOptions(sort)}</select></label></form></div>
            {backLink}
            <section class="dataList"><div class="scroll"><table class="standardTable recordingTable"><colgroup><col><col style="width:180px"><col style="width:100px"><col style="width:145px"><col style="width:160px"></colgroup>
            <thead><tr><th>File Name</th><th>Channel</th><th>Duration</th><th>Size</th><th>Actions</th></tr></thead><tbody>{rows}</tbody></table></div></section>
            """,scripts);
    }
}
