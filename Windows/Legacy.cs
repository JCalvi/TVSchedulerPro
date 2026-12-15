using System.Buffers.Binary;
using System.Text;

// Read the object-stream wire format as inert data. Never resolve or instantiate
// classes named in a backup. Keep only fields used by the migration.
sealed class Legacy(byte[] data)
{
    sealed class Descriptor(string name)
    {
        public string Name=name;
        public byte Flags;
        public List<(char Kind,string Name)> Fields=[];
        public Descriptor? Parent;
    }
    sealed class Item(string name) : Dictionary<string,object?>
    {
        public string Class=name;
    }
    readonly List<object> handles=[];
    readonly List<Item> items=[];
    readonly List<string[]> pairs=[];
    readonly List<string> strings=[];
    int position,depth,budget=4000000;
    static InvalidDataException Invalid()=>new("Unsupported or damaged TV Scheduler Pro object stream");
    ReadOnlySpan<byte> Read(int n)
    {
        if(n<0 || n>data.Length-position) throw Invalid();
        var bytes=data.AsSpan(position,n);
        position+=n;
        return bytes;
    }
    byte Byte()=>Read(1)[0];
    int Short()=>BinaryPrimitives.ReadUInt16BigEndian(Read(2));
    int Int()=>BinaryPrimitives.ReadInt32BigEndian(Read(4));
    long Long()=>BinaryPrimitives.ReadInt64BigEndian(Read(8));
    string Utf(int size)
    {
        var bytes=Read(size);
        var text=new StringBuilder();
        for(int i=0;i<size;i++)
        {
            int b=bytes[i];
            int extra=b<128 ? 0 : b is >=192 and <224 ? 1 : b is >=224 and <240 ? 2 : throw Invalid();
            if(extra>0) b &= extra==1 ? 31 : 15;
            for(int j=0;j<extra;j++)
            {
                if(++i>=size || (bytes[i]&192)!=128) throw Invalid();
                b=(b<<6)|(bytes[i]&63);
            }
            text.Append((char)b);
        }
        return text.ToString();
    }
    T Track<T>(T value) where T:class
    {
        if(handles.Count>=500000) throw Invalid();
        handles.Add(value);
        return value;
    }
    void Extra(Item? item=null)
    {
        while(position<data.Length && data[position]!=0x78)
        {
            var block=Token();
            if(item?.Class=="java.util.HashMap" && depth==1 && block is string str) strings.Add(str);
            if(item?.Class=="java.util.Date" && block is byte[] {Length:8} bytes)
                item["milliseconds"]=BinaryPrimitives.ReadInt64BigEndian(bytes);
        }
        if(Byte()!=0x78) throw Invalid();
    }
    object? Field(char kind)
    {
        if(--budget<0) throw Invalid();
        switch(kind)
        {
            case 'Z': case 'B': return Byte();
            case 'C': case 'S': return Short();
            case 'F': case 'I': return Int();
            case 'D': case 'J': return Long();
            case '[': case 'L': return Token();
            default: throw Invalid();
        }
    }
    object? Token()
    {
        if(++depth>128 || --budget<0) throw Invalid();
        try
        {
            switch(Byte())
            {
                case 0x70: return null;
                case 0x71:
                    var index=Int()-0x7e0000;
                    return (uint)index<handles.Count ? handles[index] : throw Invalid();
                case 0x72:
                    var desc=Track(new Descriptor(Utf(Short())));
                    Long(); // serialVersionUID
                    desc.Flags=Byte();
                    var n=Short();
                    for(int i=0;i<n;i++)
                    {
                        var kind=(char)Byte();
                        desc.Fields.Add((kind,Utf(Short())));
                        if(kind is 'L' or '[') Token();
                    }
                    Extra();
                    desc.Parent=Token() as Descriptor;
                    return desc;
                case 0x73:
                    var type=Token() as Descriptor ?? throw Invalid();
                    var obj=Track(new Item(type.Name));
                    if(type.Name is "ScheduleItem" or "CaptureDevice") items.Add(obj);
                    var chain=new Stack<Descriptor>();
                    for(Descriptor? c=type;c!=null;c=c.Parent)
                    {
                        if(chain.Count>=64 || (c.Flags&12)==4) throw Invalid();
                        chain.Push(c);
                    }
                    foreach(var c in chain)
                    {
                        foreach(var (kind,name) in c.Fields)
                        {
                            var value=Field(kind);
                            if(type.Name is "ScheduleItem" or "CaptureDevice" or "GuideItem") obj[name]=value;
                        }
                        if((c.Flags&5)!=0) Extra(obj);
                    }
                    return obj;
                case 0x74: return Track(Utf(Short()));
                case 0x75:
                    var array=Token() as Descriptor ?? throw Invalid();
                    var marker=Track(new object());
                    int length=Int();
                    if(length<0 || length>budget || array.Name.Length<2) throw Invalid();
                    string[]? pair=array.Name=="[Ljava.lang.String;" && length==2 ? new string[2] : null;
                    for(int i=0;i<length;i++)
                    {
                        var field=Field(array.Name[1]);
                        if(pair!=null) pair[i]=field as string ?? throw Invalid();
                    }
                    if(pair!=null) pairs.Add(pair);
                    return marker;
                case 0x76: Token(); return Track(new object());
                case 0x77: return Read(Byte()).ToArray();
                case 0x7a: return Read(Int()).ToArray();
                case 0x7c:
                    long size=Long();
                    if(size is <0 or >int.MaxValue) throw Invalid();
                    return Track(Utf((int)size));
                case 0x7e: Token(); var valueMarker=Track(new object()); Token(); return valueMarker;
                default: throw Invalid();
            }
        }
        finally { depth--; }
    }
    static DateTimeOffset Date(object? obj) =>
        obj is Item date && date.GetValueOrDefault("milliseconds") is long ms ?
            DateTimeOffset.FromUnixTimeMilliseconds(ms) : throw Invalid();
    public Dictionary<string,string> Map(bool channel=false)
    {
        if(Short()!=0xaced || Short()!=5 || Token() is not Item root ||
            root.Class!=(channel?"java.util.Vector":"java.util.HashMap") || position!=data.Length || strings.Count%2!=0) throw Invalid();
        Dictionary<string,string> result=new();
        if(channel) foreach(var p in pairs) result[p[1]]=p[0];
        else for(int i=0;i<strings.Count;i+=2) result[strings[i]]=strings[i+1];
        return result;
    }
    public List<Job> Timers()
    {
        if(position==0)Load();
        var result=new List<Job>();
        foreach(var item in items.Where(i=>i.Class=="ScheduleItem"))
        {
            var state=item.GetValueOrDefault("state") as int? ?? -1;
            if(state is <0 or >6)continue;
            var channel=item.GetValueOrDefault("channel") as string??throw Invalid();
            var start=Date(item.GetValueOrDefault("startTime"));
            var end=Date(item.GetValueOrDefault("stopTime"));
            var title=item.GetValueOrDefault("fileName") as string;
            var show=new Show(channel,string.IsNullOrWhiteSpace(title)?channel:title,start,end,"Imported timer");
            int before=0,after=0,type=item.GetValueOrDefault("type") as int? ?? 0;
            bool generated=false;
            if(item.GetValueOrDefault("createdFrom") is Item guide && guide.Class=="GuideItem" &&
               guide.GetValueOrDefault("startTime") is Item first && guide.GetValueOrDefault("endTime") is Item last)
            {
                var from=Date(first);
                var to=Date(last);
                if(from>=start&&to<=end&&from<to&&(from-start).TotalMinutes<=720)
                {
                    before=(int)(from-start).TotalMinutes;
                    after=(int)(end-to).TotalMinutes;
                    show=show with {Start=from,End=to,Title=guide.GetValueOrDefault("name") as string??show.Title,
                        Subtitle=guide.GetValueOrDefault("subName") as string??"",Description=guide.GetValueOrDefault("description") as string??""};
                    generated=true;
                }
            }
            var status=state switch {1=>"Skipped",3=>"Finished",4=>"Cancelled",5=>"Failed",_=>end<=DateTimeOffset.Now?"Missed":"Waiting"};
            result.Add(new Job(Guid.NewGuid(),show,before,after,Status:status,Repeat:type,
                Mode:item.GetValueOrDefault("capType") as int? ?? -1,
                Pattern:item.GetValueOrDefault("fileNamePattern") as string??"default",
                PathIndex:item.GetValueOrDefault("capturePathIndex") as int? ?? -1,
                TaskName:item.GetValueOrDefault("postTaskEnabled") is byte b&&b==0?"none":item.GetValueOrDefault("postTask") as string??"",
                FromGuide:generated,KeepDays:item.GetValueOrDefault("autoDeleteable") is byte enabled&&enabled!=0?item.GetValueOrDefault("keepFor") as int? ?? 0:0));
        }
        return result;
    }
    public (List<Show> Shows,List<string> Devices) Load()
    {
        if(Short()!=0xaced || Short()!=5 || Token() is not Item root ||
           root.Class is not ("java.util.HashMap" or "java.util.Vector") || position!=data.Length) throw Invalid();
        var shows=new List<Show>();
        var devices=new List<string>();
        foreach(var item in items)
        {
            if(item.Class=="CaptureDevice" && item.GetValueOrDefault("deviceID") is string id) devices.Add(id);
            if(item.Class!="ScheduleItem" || item.GetValueOrDefault("state") is not (0 or 2 or 6)) continue;
            var channel=item.GetValueOrDefault("channel") as string ?? throw Invalid();
            var title=item.GetValueOrDefault("fileName") as string;
            shows.Add(new(channel,string.IsNullOrWhiteSpace(title)?channel:title,
                Date(item.GetValueOrDefault("startTime")),Date(item.GetValueOrDefault("stopTime")),"Imported timer"));
        }
        return (shows,devices);
    }
}
