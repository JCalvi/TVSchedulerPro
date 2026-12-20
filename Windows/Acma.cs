using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;

static class Acma
{
    const string Page="https://www.acma.gov.au/list-transmitters-licence-broadcast";
    const string DateKey="acma.published";
    static readonly string Bundle=Path.Combine(AppContext.BaseDirectory,"Classic","stationdata.list");
    static readonly SemaphoreSlim Gate=new(1);
    static Dictionary<string,string> Parse(IEnumerable<string> lines)=>lines
        .Where(l=>!l.StartsWith('#') && l.Contains('=')).Select(l=>l.Split('=',2))
        .GroupBy(p=>p[0]).ToDictionary(g=>g.Key,g=>g.Last()[1].Trim());
    static Dictionary<string,string> Read(string path)=>Parse(File.ReadAllLines(path));
    static Dictionary<string,string> Bundled()
    {
        var data=Read(Bundle);
        // Publication date of the original ACMA data, not the generator run date.
        data.TryAdd(DateKey,"2025-07-01");
        return data;
    }
    static bool Valid(Dictionary<string,string> data)=>data.GetValueOrDefault("country.0")=="Australia" &&
        data.Keys.Count(k=>k.StartsWith("region.0."))>=500 &&
        data.Keys.Count(k=>k.StartsWith("station.0.") && k.EndsWith(".freq"))>=2300;
    static string Version(Dictionary<string,string> data)=>data.GetValueOrDefault(DateKey,"");
    public static Dictionary<string,string> Current(string directory)
    {
        var bundled=Bundled();
        var path=Path.Combine(directory,"stationdata.list");
        if(File.Exists(path))
        {
            try
            {
                var local=Read(path);
                if(Valid(local) && Version(local)!="" && string.CompareOrdinal(Version(local),Version(bundled))>=0)return local;
            }
            catch(IOException) { }
        }
        return bundled;
    }
    public static string Description(Dictionary<string,string> data)
    {
        var date=DateOnly.TryParseExact(Version(data),"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var d)
            ? d.ToString("d MMMM yyyy",CultureInfo.InvariantCulture) : "bundled list";
        return $"ACMA · {date} · {data.Keys.Count(k=>k.StartsWith("region.0."))} Australian regions · {data.Keys.Count(k=>k.StartsWith("station.0.") && k.EndsWith(".freq"))} frequencies";
    }
    static async Task<byte[]?> FindArchive(DateOnly today,DateOnly installed,Func<string,Task<byte[]>> get)
    {
        var first=new DateOnly(installed.Year,installed.Month,1);
        for(var month=new DateOnly(today.Year,today.Month,1);month>=first;month=month.AddMonths(-1))
        {
            var key=month.ToString("yyyy-MM",CultureInfo.InvariantCulture);
            var url=$"https://www.acma.gov.au/sites/default/files/{key}/BroadcastTransmitterExcel.zip";
            try {return await get(url);}
            catch(HttpRequestException e) when(e.StatusCode==System.Net.HttpStatusCode.NotFound)
            {
                Console.WriteLine($"No ACMA ZIP for {key} (404).");
            }
        }
        return null;
    }

    static DateOnly WorkbookDate(byte[] bytes)
    {
        using var archive=new ZipArchive(new MemoryStream(bytes));
        var files=archive.Entries.Where(e=>e.Name.EndsWith(".xlsx",StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        if(files.Length!=1)throw new InvalidDataException("Expected one ACMA workbook in the ZIP");
        return DateOnly.FromDateTime(files[0].LastWriteTime.DateTime);
    }

    static XElement Xml(ZipArchive book,string path)
    {
        var entry=book.GetEntry(path)??throw new InvalidDataException("Missing worksheet component.");
        if(entry.Length>16_000_000)throw new InvalidDataException("Worksheet exceeds size limit.");
        using var stream=entry.Open();
        using var reader=XmlReader.Create(stream,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,MaxCharactersInDocument=16_000_000});
        return XElement.Load(reader);
    }
    static IEnumerable<(string Area,string Call,int Khz)> Rows(byte[] bytes)
    {
        using var archive=new ZipArchive(new MemoryStream(bytes));
        var file=archive.Entries.Single(e=>e.Name.EndsWith(".xlsx",StringComparison.OrdinalIgnoreCase));
        if(file.Length>8_000_000)throw new InvalidDataException("Workbook exceeds size limit.");
        using var memory=new MemoryStream();
        using(var input=file.Open())input.CopyTo(memory);
        memory.Position=0;
        using var book=new ZipArchive(memory);
        XNamespace ns="http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XNamespace rel="http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        var sheet=Xml(book,"xl/workbook.xml").Descendants(ns+"sheet").Single(x=>(string?)x.Attribute("name")=="DTV");
        var id=(string?)sheet.Attribute(rel+"id")??throw new InvalidDataException("Missing DTV sheet.");
        var target=(string)Xml(book,"xl/_rels/workbook.xml.rels").Elements().Single(x=>(string?)x.Attribute("Id")==id).Attribute("Target")!;
        var shared=book.GetEntry("xl/sharedStrings.xml")==null?Array.Empty<string>():
            Xml(book,"xl/sharedStrings.xml").Elements(ns+"si").Select(x=>x.Value).ToArray();
        string Value(XElement? cell)
        {
            if(cell==null)return "";
            var v=cell.Element(ns+"v")?.Value??"";
            return ((string?)cell.Attribute("t") switch {
                "s"=>shared[int.Parse(v,CultureInfo.InvariantCulture)],"inlineStr"=>cell.Element(ns+"is")?.Value??"",_=>v
            }).Trim();
        }
        bool header=false;
        foreach(var row in Xml(book,target.StartsWith('/')?target[1..]:"xl/"+target).Descendants(ns+"row"))
        {
            string Get(char col)=>Value(row.Elements(ns+"c").FirstOrDefault(c=>(string?)c.Attribute("r")==col+(string?)row.Attribute("r")));
            string area=Get('A'),call=Get('B'),freq=Get('C');
            if(area=="" && call=="" && freq=="")continue;
            if(!header)
            {
                if(area!="Area Served" || !call.Contains("Call",StringComparison.OrdinalIgnoreCase) || !freq.Contains("Frequency",StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Unrecognised DTV columns.");
                header=true;
                continue;
            }
            if(area.Length is 0 or >150 || call.Length>80 || area.Any(char.IsControl) || call.Any(char.IsControl) ||
                !decimal.TryParse(freq,NumberStyles.Float,CultureInfo.InvariantCulture,out var mhz) || mhz is <40 or >900)
                throw new InvalidDataException($"Invalid DTV station at row {row.Attribute("r")?.Value}. Check the area, callsign and frequency.");
            // ACMA lists Norfolk Island HPON on 212.5 MHz without a callsign.
            if(call=="")call=area;
            yield return (area,call,(int)Math.Round(mhz*1000));
        }
    }
    static string Generate(Dictionary<string,string> seed,string date,IEnumerable<(string Area,string Call,int Khz)> rows)
    {
        var b=new StringBuilder("# TV Scheduler Pro Windows - Australian DTV frequencies from ACMA\n# "+Page+"\n");
        b.AppendLine(DateKey+"="+date);
        foreach(var (k,v) in seed)
            if(k!=DateKey && !k.StartsWith("region.0.") && !k.StartsWith("station.0."))b.AppendLine(k+"="+v);
        int region=0;
        foreach(var group in rows.Distinct().GroupBy(r=>r.Area).OrderBy(g=>g.Key,StringComparer.OrdinalIgnoreCase))
        {
            b.AppendLine($"region.0.{region}={group.Key}");
            int index=0;
            foreach(var item in group.OrderBy(r=>r.Khz).ThenBy(r=>r.Call,StringComparer.Ordinal))
            {
                var p=$"station.0.{region}.{index++}.";
                b.AppendLine(p+"name="+item.Call).AppendLine(p+"freq="+item.Khz).AppendLine(p+"band=7");
            }
            region++;
        }
        return b.ToString();
    }

    static string EdgeUserAgent()
    {
        int major=150;
        foreach(var folder in new[]{Environment.SpecialFolder.ProgramFilesX86,Environment.SpecialFolder.ProgramFiles})
        {
            var exe=Path.Combine(Environment.GetFolderPath(folder),"Microsoft","Edge","Application","msedge.exe");
            if(!File.Exists(exe))continue;
            try
            {
                int version=System.Diagnostics.FileVersionInfo.GetVersionInfo(exe).ProductMajorPart;
                if(version>=100){major=version;break;}
            }
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { }
        }
        return $"Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/{major}.0.0.0 Safari/537.36 Edg/{major}.0.0.0";
    }

    public static async Task<string> Refresh(string? directory,CancellationToken ct,IFormFile? file=null,string published="",string? archivePath=null)
    {
        if(!await Gate.WaitAsync(0,ct))return "An update is already running.";
        string stage="Reading frequency list";
        try
        {
            var seed=Bundled();
            var current=directory==null?seed:Current(directory);
            using var client=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false,AutomaticDecompression=System.Net.DecompressionMethods.All})
                {Timeout=TimeSpan.FromSeconds(30),MaxResponseContentBufferSize=10_000_000};
            client.DefaultRequestVersion=System.Net.HttpVersion.Version11;
            client.DefaultRequestHeaders.UserAgent.ParseAdd(EdgeUserAgent());
            if(directory==null && archivePath==null)Console.WriteLine("ACMA .NET user-agent: "+client.DefaultRequestHeaders.UserAgent);
            string date;
            byte[] bytes;
            bool unchanged=false;
            if(file!=null)
            {
                stage="Importing ACMA ZIP";
                if(file.Length is 0 or >10_000_000)throw new InvalidDataException("Select a ZIP up to 10 MB.");
                if(!DateOnly.TryParseExact(published,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var day)
                    || day>DateOnly.FromDateTime(DateTime.Today))throw new InvalidDataException("Check the publication date.");
                date=published;
                if(string.CompareOrdinal(date,Version(current))<0)throw new InvalidDataException("That list is older than the installed list.");
                using var buffer=new MemoryStream();
                await file.CopyToAsync(buffer,ct);
                bytes=buffer.ToArray();
            }
            else
            {
                var today=DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow,"AUS Eastern Standard Time").DateTime);
                var installed=DateOnly.ParseExact(Version(current),"yyyy-MM-dd",CultureInfo.InvariantCulture);
                if(archivePath!=null)
                {
                    stage="Reading build-downloaded ACMA ZIP";
                    if(directory!=null)throw new InvalidOperationException("Build archive only.");
                    var info=new FileInfo(archivePath);
                    if(info.Length is 0 or >10_000_000)throw new InvalidDataException("Select a ZIP up to 10 MB.");
                    bytes=await File.ReadAllBytesAsync(archivePath,ct);
                }
                else
                {
                    var found=await FindArchive(today,installed,url=>{
                        ct.ThrowIfCancellationRequested();
                        stage="Downloading ACMA ZIP for "+url.Split('/')[^2];
                        return client.GetByteArrayAsync(url,ct);
                    });
                    if(found==null)return "No newer monthly ZIP found. "+Description(current);
                    bytes=found;
                }
                stage="Checking ACMA workbook date";
                var modified=WorkbookDate(bytes);
                if(modified.Year<2000 || modified>today)throw new InvalidDataException("Invalid workbook modification date");
                date=modified.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
                unchanged=modified<=installed;
            }
            stage="Validating the ACMA DTV workbook";
            var text=Generate(seed,date,Rows(bytes));
            var next=Parse(text.Split('\n'));
            if(!Valid(next))throw new InvalidDataException("Incomplete ACMA frequency list.");
            if(unchanged)return "No newer ACMA workbook found. "+Description(current);
            var path=directory==null?Bundle:Path.Combine(directory,"stationdata.list");
            stage="Saving the frequency list";
            var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try
            {
                await File.WriteAllTextAsync(temp,text,ct);
                if(!Valid(Read(temp)))throw new InvalidDataException("Invalid saved list.");
                File.Move(temp,path,true);
            }
            finally {File.Delete(temp);}
            return "Updated frequency list. "+Description(next);
        }
        catch(Exception ex)
        {
            string detail=ex switch {
                HttpRequestException http=>http.StatusCode?.ToString()??http.HttpRequestError.ToString(),
                OperationCanceledException=>"request timed out",
                InvalidDataException=>ex.Message.TrimEnd('.'),
                _=>ex.GetType().Name
            };
            throw new InvalidDataException($"{stage} failed ({detail}). Existing frequencies retained.",ex);
        }
        finally {Gate.Release();}
    }
    internal static void Verify()
    {
        var seed=Bundled();
        using var package=new MemoryStream();
        using(var outer=new ZipArchive(package,ZipArchiveMode.Create,true))
        {
        var workbook=outer.CreateEntry("BroadcastTransmitterExcel.xlsx");
        workbook.LastWriteTime=new DateTimeOffset(2026,10,15,15,16,0,TimeSpan.FromHours(11));
        using(var excel=new ZipArchive(workbook.Open(),ZipArchiveMode.Create))
        {
            void Add(string name,string content)
            {
                using var writer=new StreamWriter(excel.CreateEntry("xl/"+name).Open());
                writer.Write(content);
            }
            const string ns="http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            Add("workbook.xml",$"<workbook xmlns='{ns}' xmlns:r='http://schemas.openxmlformats.org/officeDocument/2006/relationships'><sheets><sheet name='DTV' r:id='rId5'/></sheets></workbook>");
            Add("_rels/workbook.xml.rels","<Relationships><Relationship Id='rId5' Target='worksheets/sheet5.xml'/></Relationships>");
            Add("sharedStrings.xml",$"<sst xmlns='{ns}'><si><t>Area Served</t></si><si><t>Callsign</t></si><si><t>Frequency(MHz)</t></si><si><t>Melbourne</t></si><si><t>GTV8</t></si></sst>");
            Add("worksheets/sheet5.xml",$"""
                <worksheet xmlns="{ns}"><sheetData>
                <row r="1"><c r="A1" t="s"><v>0</v></c><c r="B1" t="s"><v>1</v></c><c r="C1" t="s"><v>2</v></c></row>
                <row r="2"><c r="A2" t="s"><v>3</v></c><c r="B2" t="s"><v>4</v></c><c r="C2"><v>191.625</v></c></row>
                <row r="1850"><c r="A1850" t="inlineStr"><is><t>Norfolk Island</t></is></c><c r="C1850"><v>212.5</v></c></row>
                </sheetData></worksheet>
                """);
        }
        }
        var rows=Rows(package.ToArray()).ToArray();
        if(rows.Length!=2 || rows[0]!=("Melbourne","GTV8",191625) || rows[1]!=("Norfolk Island","Norfolk Island",212500))throw new InvalidDataException("ACMA workbook test failed.");
        using var probe=new HttpRequestMessage();
        probe.Headers.UserAgent.ParseAdd(EdgeUserAgent());
        if(probe.Headers.UserAgent.Last().Product?.Name!="Edg")throw new InvalidDataException("ACMA user agent test failed.");
        var monthChecks=new List<string>();
        var start=new DateOnly(2026,12,18);
        var installed=new DateOnly(2026,10,15);
        var found=FindArchive(start,installed,url=>{
            monthChecks.Add(url.Split('/')[^2]);
            if(!url.EndsWith("/2026-10/BroadcastTransmitterExcel.zip"))
                throw new HttpRequestException("Missing ZIP",null,System.Net.HttpStatusCode.NotFound);
            return Task.FromResult(package.ToArray());
        }).GetAwaiter().GetResult();
        if(found==null || WorkbookDate(found)!=installed || string.Join(",",monthChecks)!="2026-12,2026-11,2026-10")
            throw new InvalidDataException("ACMA monthly ZIP lookup failed.");
        int misses=0;
        if(FindArchive(new DateOnly(2027,1,2),start,_=>{
            misses++;
            throw new HttpRequestException("Missing ZIP",null,System.Net.HttpStatusCode.NotFound);
        }).GetAwaiter().GetResult()!=null || misses!=2)throw new InvalidDataException("ACMA month boundary failed.");
        try
        {
            FindArchive(start,installed,_=>throw new HttpRequestException("Unavailable",null,System.Net.HttpStatusCode.ServiceUnavailable)).GetAwaiter().GetResult();
            throw new InvalidDataException("ACMA server error was ignored.");
        }
        catch(HttpRequestException ex) when(ex.StatusCode==System.Net.HttpStatusCode.ServiceUnavailable) {}
        var verifiedDate=WorkbookDate(found).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
        var clean=Parse(Generate(seed,verifiedDate,[("Melbourne","Nine",191625),("Sydney","Test",200000),("Melbourne","Nine",191625)]).Split('\n'));
        if(!Valid(seed) || Version(seed)=="" || !Description(clean).Contains("15 October 2026") || Version(clean)!="2026-10-15" || clean["station.0.0.0.freq"]!="191625" ||
            clean.ContainsKey("station.0.0.1.freq") || clean["country.1"]!=seed["country.1"] || Valid(clean))
            throw new InvalidDataException("ACMA list checks failed.");
    }
}
