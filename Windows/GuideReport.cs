sealed partial class Classic
{
    string GuideReport()
    {
        var state=S;
        var shows=guide.Shows.ToLookup(p=>p.Channel);
        var rows=HeadingRow("Channel","Programmes","First","Last","Gaps","Overlaps");
        foreach(var channel in state.Channels.Keys.Order())
        {
            var list=shows[channel].OrderBy(p=>p.Start).ToList();
            int gaps=0,overlaps=0;
            var until=DateTimeOffset.MinValue;
            foreach(var p in list)
            {
                if(until>p.Start) overlaps++;
                if(until!=DateTimeOffset.MinValue&&until<p.Start)gaps++;
                if(until<p.End)until=p.End;
            }
            rows+=Row(H(channel),list.Count.ToString(),H(list.FirstOrDefault()?.Start.LocalDateTime),
                list.Count==0?"No data":H(until.LocalDateTime),gaps.ToString(),overlaps.ToString());
        }
        var unmatched=guide.Ids.Where(id=>!state.Mapping.ContainsKey(id)&&!state.Channels.ContainsKey(id));
        return Template("epg-nownext",("result","<span class='areaTitle'>EPG Data Report</span><p>"+H(guide.Error)+
            "</p><table>"+rows+"</table><p>Source IDs without explicit mapping or exact channel name</p>"+H(string.Join(", ",unmatched))));
    }
    async Task<IResult> GuideAction()
    {
        if(!post)return Results.StatusCode(405);
        if(Flag("reload"))await guide.Fetch();
        var report=new ScanReport();
        if(Flag("rescan"))store.Update(s=>s.ApplyRules(guide.Shows,DateTimeOffset.Now,report));
        string text=$"EPG Reload/Rescan Results\n{guide.Shows.Count} programmes available\n{report.Added.Count} added, {report.Existing} existing, {report.Removed} removed, {report.Conflicts.Count} conflicts";
        if(Flag("email"))await Mail.Send(S,"TV Scheduler Pro EPG Reload Results",text);
        return Results.Text(text);
    }
}
