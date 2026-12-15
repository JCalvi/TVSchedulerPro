using System.Text;

sealed partial class Classic
{
    static string Continuity(Show[] list,DateTimeOffset first,DateTimeOffset last)
    {
        var svg=new StringBuilder("<svg xmlns='http://www.w3.org/2000/svg' width='600' height='20'><rect width='600' height='20' fill='#bc9cfc'/>");
        if(list.Length>0 && last>first)
        {
            int X(DateTimeOffset t)=>Math.Clamp((int)((t-first).TotalSeconds*600/(last-first).TotalSeconds),0,598);
            void Bar(int x,int w,string colour)=>svg.Append($"<rect x='{x}' width='{Math.Max(w,2)}' height='20' fill='{colour}'/>");
            var end=list[0].End;
            foreach(var p in list.Skip(1))
            {
                if(p.Start>end)Bar(X(end),X(p.Start)-X(end),"yellow");
                if(p.Start<end)Bar(X(p.Start),X(end)-X(p.Start),"red");
                if(p.End>end)end=p.End;
            }
            Bar(X(list[0].Start),2,"white");
            Bar(X(end),2,"white");
        }
        return svg.Append("</svg>").ToString();
    }
    IResult ContinuityImage()
    {
        var shows=guide.Shows;
        var id=S.Mapping.GetValueOrDefault(Q("channel"),Q("channel"));
        var data=shows.Where(p=>p.Channel==id).OrderBy(p=>p.Start).ToArray();
        return Results.Content(Continuity(data,shows.MinBy(p=>p.Start)?.Start??default,shows.MaxBy(p=>p.End)?.End??default),"image/svg+xml");
    }
    IResult SignalImage()
    {
        if(!Guid.TryParse(Q("id",Q("file")),out var id)||!S.Jobs.Concat(S.Archive).Any(j=>j.Id==id))return Results.NotFound();
        var data=Q("data")=="quality"?"quality":"strength";
        int min=N("normMin"),max=N("normMax",100);
        if(max<=min){min=0;max=100;}
        if(Action=="01")return Html(Template("StatisticsGraph",("title","Signal "+data),("backLink",Sch+"?action=07&amp;id="+id),
            ("itemID",id),("fileName",""),("Encoded_FileName",""),("dataType",data),("normMin",min),("normMax",max)));
        var samples=CaptureHistory.Lines(id).Where(l=>l.Contains(" SIGNAL_DATA:")).Select(l=>l.Split(" SIGNAL_DATA:")[1].Split(','))
            .Where(a=>a.Length==3).Select(a=>int.TryParse(a[data=="quality"?2:1],out var v)?v:0).ToArray();
        var points=string.Join(" ",samples.Select((v,i)=>$"{i*798/Math.Max(1,samples.Length-1)},{200-(int)(200*Math.Clamp((v-(double)min)/(max-(double)min),0,1))}"));
        string chart=samples.Length==0?"<text x='12' y='30' fill='white'>No signal samples yet</text>":
            $"<polyline fill='none' stroke='yellow' stroke-width='2' points='{points}'/><text x='12' y='20' fill='white'>Min {samples.Min()}  Max {samples.Max()}  Last {samples[^1]}</text>";
        return Results.Content($"<svg xmlns='http://www.w3.org/2000/svg' width='800' height='210'><rect width='800' height='210' fill='#375293'/>{chart}</svg>","image/svg+xml");
    }
}
