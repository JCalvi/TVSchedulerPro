using System.Text;
using System.Xml.Linq;

sealed partial class Classic
{
    string EstuaryHome(XElement menu)
    {
        var state=S;
        var now=DateTimeOffset.Now;
        var playing=guide.Shows.Where(p=>p.Start<=now&&now<p.End).ToLookup(p=>p.Channel);
        var links=new StringBuilder();
        int i=0;
        foreach(var button in menu.Elements("button"))
        {
            var url=H(button.Element("url")?.Value);
            links.Append($"<a id='item_{i++}' href='{url}'>{H(button.Attribute("name")?.Value)}</a>");
        }
        var tiles=new StringBuilder();
        foreach(var name in state.Mapping.Values.Concat(state.Channels.Keys).Distinct().Where(state.Channels.ContainsKey))
        {
            var show=playing[name].FirstOrDefault();
            var url=show==null?KTime(now.LocalDateTime):KDetails(show);
            var title=show?.Title??"Program Guide";
            string timing="",meter="";
            if(show!=null)
            {
                timing=$"<small>{When(show.Start)} – {When(show.End)}</small>";
                int elapsed=(int)(100*(now-show.Start).TotalSeconds/(show.End-show.Start).TotalSeconds);
                meter=$"<progress value='{elapsed}' max='100' aria-label='Programme progress'></progress>";
            }
            tiles.Append($"<a class='station' href='{H(url)}'><span>{H(name)}</span><div>{meter}<strong>{H(title)}</strong>{timing}</div></a>");
        }
        if(tiles.Length==0)tiles.Append("<p>Set up channels in TV Scheduler Pro to see programmes here.</p>");
        return $"""
            <!doctype html><html><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
            <title>TV Scheduler Pro · Estuary</title><link rel="stylesheet" href="/css/estuary.css">
            <script defer src="/javascript/estuary.js"></script></head>
            <body class="estuaryHome">
              <aside><div class="estuaryBrand"><span></span>TV Scheduler Pro</div>
                <nav aria-label="Recorder">{links}</nav></aside>
              <main><header><h1>Now on TV</h1><time>{When(now)}</time></header>
                <div class="stations">{tiles}</div>
                <footer><kbd>↑ ↓ ← →</kbd> Navigate <kbd>Enter</kbd> Select <kbd>Esc</kbd> Menu</footer>
              </main>
            </body></html>
            """;
    }
}
