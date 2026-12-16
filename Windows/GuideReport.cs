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
        var rows=HeadingRow("Channel","Programmes","First","Last","Gaps","Overlaps");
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
        return Template("epg-nownext",("result","<span class='areaTitle'>EPG Data Report</span><p>"+H(guide.Error)+
            "</p><table>"+rows+"</table><h3>Continuity Report</h3>Yellow indicates gaps, red indicates overlaps, white marks the limits."+charts+
            "<h3>Overlapping Item Report</h3><table>"+overlapsList+"</table><h3>Gap Report</h3><table>"+gapsList+"</table><p>Source IDs without explicit mapping or exact channel name</p>"+H(string.Join(", ",unmatched))));
    }
    async Task<IResult> GuideAction()
    {
        if(!post)return Results.StatusCode(405);
        var report=new ScanReport();
        // Publishing a fresh guide already runs Auto-Add. Report that pass.
        if(Flag("reload"))await guide.Fetch(report:report);
        else if(Flag("rescan"))store.Update(s=>s.ApplyRules(guide.Shows,DateTimeOffset.Now,report));
        string text=$"EPG Reload/Rescan Results\n{guide.Shows.Count} programmes available\n{report.Added.Count} added, {report.Existing} existing, {report.Removed} removed, {report.Conflicts.Count} conflicts";
        if(Flag("email"))await Mail.Send(S,"TV Scheduler Pro EPG Reload Results",text);
        return Results.Text(text);
    }
}
