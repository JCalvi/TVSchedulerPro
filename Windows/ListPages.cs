sealed partial class Classic
{
    static string Toolbar(string title,string tools)=>
        $"<div class='bar pageTitleBar'><h1>{H(title)}</h1><div class='flex'>{tools}</div></div>";

    static string Transfers(string page,string export,string import)=>
        Tool(page+"?action="+export,"export","Export")+Tool(page+"?action="+import,"import","Import");

    static string ActionGroup(string icons)=>"<span class='rowActions'>"+icons+"</span>";

    static string ListPanel(string icon,string label,string headings,string rows,string style="")=>
        $"<section class='listPanel {style}'>"+Band(icon,label)+
        "<div class='scroll'><table><thead><tr>"+string.Concat(headings.Split('|').Select(t=>"<th>"+H(t)+"</th>"))+
        "</tr></thead><tbody>"+rows+"</tbody></table></div></section>";

    static string MatchLists(List<string> names,Dictionary<string,int> uses)
    {
        var rows=string.Concat(names.Select(n=>Row(uses.GetValueOrDefault(n).ToString(),H(n),ActionGroup(
            Icon(Auto+"?action=deleteMatch&name="+U(n),"delete","Delete",item:n)+
            Icon(Auto+"?action=08&name="+U(n),"edit","Edit criteria")+
            Icon(Epg+"?action=22&search=yes&typeMatch=1&kwMatch="+U(n),"search","Search guide by title")))));
        return Screen("EPG Match Lists",Toolbar("EPG Match Lists",Transfers(Auto,"18","30"))+
            """
            <section><form class="pad flex addList" method="post" action="?action=06">
            <label for="listName">Match list name</label>
            <input id="listName" name="name" required>
            <button class="tool primary"><img src="/images/add.png" alt="">Add Match List</button>
            </form></section>
            """+ListPanel("blue-guide","Saved match lists","Rules|Match list|Actions",rows,"shortList"));
    }

    static string AdditionalLists(List<string> names,Rule? rule)
    {
        if(names.Count==0)return "<a href='?action=05'>Create a match list</a>";
        return "<div class='listChoices' role='group' aria-label='Additional match lists'>"+
            string.Concat(names.Select(n=>$"<label><input type='checkbox' name='additional' value='{H(n)}' {Checked(rule?.Additional?.Contains(n)==true)}>{H(n)}</label>"))+"</div>";
    }
}
