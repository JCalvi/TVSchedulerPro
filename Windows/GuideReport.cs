sealed partial class Classic
{
    string GuideReport()
    {
        var state=S;
        var source=guide.Shows;
        var shows=source.ToLookup(p=>p.Channel);
        var first=source.MinBy(p=>p.Start)?.Start??default;
        var last=source.MaxBy(p=>p.End)?.End??default;
        var charts=new System.Text.StringBuilder();
        var gapsList=new System.Text.StringBuilder();
        var overlapsList=new System.Text.StringBuilder();
        var rows="";
        foreach(var channel in state.Channels.Keys.Order())
        {
            var list=shows[channel].OrderBy(p=>p.Start).ToList();
            charts.Append("<p>"+H(channel)+"<br>"+Continuity(list.ToArray(),first,last)+"</p>");
            int gaps=0,overlaps=0;
            var until=DateTimeOffset.MinValue;
            foreach(var p in list)
            {
                if(until>p.Start) { overlaps++; overlapsList.Append(Row(H(channel),H(p.Title),H(p.Start.LocalDateTime),H(until.LocalDateTime))); }
                if(until!=DateTimeOffset.MinValue&&until<p.Start){gaps++; gapsList.Append(Row(H(channel),H(until.LocalDateTime),H(p.Start.LocalDateTime),H(p.Start-until)));}
                if(until<p.End)until=p.End;
            }
            rows+=Row(H(channel),list.Count.ToString(),H(list.FirstOrDefault()?.Start.LocalDateTime),
                list.Count==0?"No data":H(until.LocalDateTime),gaps.ToString(),overlaps.ToString());
        }
        var unmatched=guide.Ids.Where(id=>!state.Mapping.ContainsKey(id)&&!state.Channels.ContainsKey(id));
        return Screen("EPG Data Report","<div class='bar pageHeading'><h1>EPG Data Report</h1></div>"+
            (guide.CoverageWarning==""?"":"<section class='pad'>"+H(guide.CoverageWarning)+"</section>")+
            (string.IsNullOrWhiteSpace(guide.Error+" "+guide.WatchError)?"":"<section class='pad'>"+H(guide.Error)+" "+H(guide.WatchError)+"</section>")+
            "<section class='dataList'><div class='scroll'><table class='standardTable reportTable'><thead><tr><th>Channel</th><th>Programmes</th><th>First</th><th>Last</th><th>Gaps</th><th>Overlaps</th></tr></thead><tbody>"+rows+"</tbody></table></div></section>"+
            "<section>"+Band("epg","Continuity Report")+"<div class='pad'>Yellow indicates gaps, red indicates overlaps, white marks the limits."+charts+"</div></section>"+
            "<section>"+Band("epg","Overlapping Item Report")+"<div class='scroll'><table class='standardTable'><tbody>"+overlapsList+"</tbody></table></div></section>"+
            "<section>"+Band("epg","Gap Report")+"<div class='scroll'><table class='standardTable'><tbody>"+gapsList+"</tbody></table></div></section>"+
            "<section>"+Band("info","Unmapped source IDs")+"<div class='pad'>"+H(string.Join(", ",unmatched))+"</div></section>");
    }
    async Task<IResult> GuideAction()
    {
        if(!post)return Results.StatusCode(405);
        var report=new ScanReport();
        // Publishing a fresh guide already runs Auto-Add. Report that pass.
        if(Flag("reload"))await guide.Fetch(report:report);
        else if(Flag("rescan"))store.Update(s=>s.ApplyRules(guide.Shows,DateTimeOffset.Now,report));
        string text=report.Summary(guide.Shows.Count);
        if(Flag("email"))await Mail.Send(S,"TV Scheduler Pro EPG Reload Results",text);
        return Results.Text(text);
    }
}
