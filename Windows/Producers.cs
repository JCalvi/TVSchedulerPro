sealed partial class Classic
{
    static string Producers(IEnumerable<Recorder.ProducerInfo> feeds)
    {
        var rows=string.Concat(feeds.Select(p=>$"""
            <tr><td><b>{H(p.Device)}</b><br><small>PID {p.Id} · {H(p.Status)}</small></td>
            <td>{p.Frequency:N0} kHz<br><small>{p.Bandwidth} MHz bandwidth</small></td>
            <td>{string.Join("<br>",p.Recordings.Select(name=>H(name)))}</td></tr>
            """));
        string content=rows==""?"<div class='pad'>No running producers</div>":
            "<table><thead><tr><th>Tuner</th><th>Multiplex</th><th>Recordings</th></tr></thead><tbody>"+rows+"</tbody></table>";
        return Screen("Running Producers","<div class='bar pageHeading'><h1>Running Producers</h1></div><section class='dataList'>"+
            Band("cardsetup","Tuner feeds")+content+"</section>",Refresh);
    }
}
