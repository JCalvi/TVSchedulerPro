using System.Text;
using System.Xml.Linq;

sealed partial class Classic
{
    // Only serve images named for a configured channel. Never expose a directory route.
    IResult ChannelLogo(HttpContext context)
    {
        var state=S;
        var folder=state.Get("estuary.logos","");
        var channel=Q("channel");
        if(folder=="" || !state.Channels.ContainsKey(channel) || channel.Length==0 ||
           channel.IndexOfAny(Path.GetInvalidFileNameChars())>=0 || channel is "." or "..")
            return Results.NotFound();
        context.Response.Headers["X-Content-Type-Options"]="nosniff";
        try
        {
            var root=CaptureDirectory(folder);
            foreach(var ext in new[]{".png",".jpg",".jpeg",".webp"})
            {
                var file=new FileInfo(Path.Combine(root.FullName,channel+ext));
                if(!file.Exists || (file.Attributes&FileAttributes.ReparsePoint)!=0 ||
                   file.Length is <12 or >4194304) continue;
                using var stream=file.OpenRead();
                var bytes=new byte[(int)file.Length];
                stream.ReadExactly(bytes);
                var mime=ext switch
                {
                    ".png" when bytes.AsSpan().StartsWith(new byte[]{137,80,78,71,13,10,26,10})=>"image/png",
                    ".jpg" or ".jpeg" when bytes[0]==255 && bytes[1]==216 && bytes[2]==255=>"image/jpeg",
                    ".webp" when bytes.AsSpan(0,4).SequenceEqual("RIFF"u8) && bytes.AsSpan(8,4).SequenceEqual("WEBP"u8)=>"image/webp",
                    _=>null
                };
                if(mime!=null)return Results.Bytes(bytes,mime);
            }
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            // A removable folder or file may disappear while the guide is open.
        }
        return Results.NoContent();
    }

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
            var url=show==null?KTime(now.LocalDateTime):KDetails(show)+"&from=home";
            var title=show?.Title??"Program Guide";
            string timing="",meter="";
            if(show!=null)
            {
                timing=$"<small>{When(show.Start)} – {When(show.End)}</small>";
                int elapsed=(int)(100*(now-show.Start).TotalSeconds/(show.End-show.Start).TotalSeconds);
                meter=$"<progress value='{elapsed}' max='100' aria-label='Programme progress'></progress>";
            }
            var logo=state.Get("estuary.logos","")==""?"":$" data-logo='/servlet/ChannelLogo?channel={U(name)}'";
            tiles.Append($"<a class='station' href='{H(url)}'><span{logo}>{H(name)}</span><div>{meter}<strong>{H(title)}</strong>{timing}</div></a>");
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
