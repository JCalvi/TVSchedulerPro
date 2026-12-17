using System.Text;

sealed partial class Classic
{
    string MappingPage()
    {
        var state=S;
        var entries=state.Mapping.ToArray();
        int edit=N("edit",-1);
        bool editing=edit>=0 && edit<entries.Length;
        var selected=editing?entries[edit]:default;
        var body=new StringBuilder("<div class='bar pageHeading'><h1>Channel Mapping</h1></div>");
        body.Append("<section id='mapping'>").Append(Band("epg",editing?"Edit mapping":"Add mapping"));
        body.Append($"<form class='pad flex mapForm' method='post' action='{Epg}?action=05'>");
        if(editing)body.Append($"<input type='hidden' name='original' value='{H(selected.Key)}'><input type='hidden' name='previous' value='{H(selected.Value)}'>");
        var sources=guide.Ids.Where(id=>!state.Mapping.ContainsKey(id));
        if(editing)sources=sources.Append(selected.Key);
        body.Append("<label>TV Scheduler Pro channel<select required name='wsChannel'>")
            .Append(Options(state.Channels.Keys.Order(),selected.Value??"")).Append("</select></label>")
            .Append("<label>EPG data channel<select required name='epgChannel'>")
            .Append(Options(sources.Distinct().Order(),selected.Key??"")).Append("</select></label>")
            .Append(editing?"<button class='primary'>Save changes</button><a href='?action=04'>Cancel</a>":"<button class='primary'>Add</button>")
            .Append("</form>").Append(H(guide.Error)).Append("</section>");
        body.Append("<section class='dataList'>").Append(Band("now_next","EPG channel order"))
            .Append("<table><thead><tr><th>TV Scheduler Pro channel</th><th>EPG data channel</th><th>Actions</th></tr></thead><tbody>");
        for(int i=0;i<entries.Length;i++)
        {
            var pair=entries[i];
            string Move(int direction)=>Icon($"{Epg}?action=24&id={i}&dir={direction}",direction==0?"up01":"down01",direction==0?"Move up":"Move down",24,pair.Value);
            body.Append($"<tr><td>{H(pair.Value)}</td><td>{H(pair.Key)}</td><td><span class='rowActions'>")
                .Append(Icon($"{Epg}?action=04&edit={i}#mapping","edit","Edit mapping"))
                .Append(Icon($"{Epg}?action=07&id={i}","delete","Delete mapping",24,pair.Value))
                .Append(i>0?Move(0):"<span></span>").Append(i+1<entries.Length?Move(1):"<span></span>")
                .Append("</span></td></tr>");
        }
        return Screen("Channel Mapping",body.Append("</tbody></table></section>").ToString());
    }

    static Dictionary<string,string> SaveMapping(State state,string[] ids,string original,string previous,string source,string channel)
    {
        if(!state.Channels.ContainsKey(channel) || (!ids.Contains(source) && source!=original) || source=="")
            throw new InvalidDataException("Select both channels.");
        if(original!="" && state.Mapping.GetValueOrDefault(original)!=previous)
            throw new InvalidDataException("This mapping changed. Refresh the list before editing.");
        if(source!=original && state.Mapping.ContainsKey(source))
            throw new InvalidDataException("This EPG data channel already has a mapping. Edit its row instead.");
        var map=new Dictionary<string,string>();
        foreach(var pair in state.Mapping)
            if(pair.Key==original)map.Add(source,channel);
            else map.Add(pair.Key,pair.Value);
        if(original=="")map.Add(source,channel);
        return map;
    }
}
