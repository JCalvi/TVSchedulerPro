using System.Xml;
using System.Xml.Linq;
using System.Text;

sealed partial class Classic
{
    static string LocalFeed(XElement profile,string name)=>
        (string?)profile.Elements("feed").FirstOrDefault(e=>(string?)e.Attribute("for")==name)?.Attribute("file")??"";

    static string GuidePath(string value,bool output)
    {
        if(!State.Local(value) || !OperatingSystem.IsWindows() || value.Length>1024 ||
           Path.GetExtension(value).ToLowerInvariant() is not (".xml" or ".xmltv"))
            throw new InvalidDataException("Choose a full local .xml or .xmltv path.");
        var path=Path.GetFullPath(value);
        var parent=new DirectoryInfo(Path.GetDirectoryName(path)!);
        if(!parent.Exists)throw new InvalidDataException("The XMLTV folder does not exist.");
        if(output)
        {
            foreach(var root in new[]{Store.Root,Environment.SystemDirectory,Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)})
                if(root!="" && path.StartsWith(Path.TrimEndingDirectorySeparator(root)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Choose a data folder outside TVSP and Windows system folders.");
            for(DirectoryInfo? dir=parent;dir!=null;dir=dir.Parent)
                if((dir.Attributes&FileAttributes.ReparsePoint)!=0 && dir.LinkTarget!=null)
                    throw new InvalidDataException("Choose an output folder without junctions or symbolic links.");
            if(new FileInfo(path).LinkTarget!=null)throw new InvalidDataException("The XMLTV destination cannot be a link.");
        }
        return path;
    }

    static string InputPath(string value)
    {
        if(!State.Local(value))throw new InvalidDataException("Choose a local XMLTV file or folder.");
        var full=Path.GetFullPath(value);
        if(full.Equals(Path.Combine(Store.Root,"guide.xml"),StringComparison.OrdinalIgnoreCase) ||
           Path.TrimEndingDirectorySeparator(full).Equals(Store.Root,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Choose an external XMLTV source outside the recorder cache.");
        return Directory.Exists(full)?Path.TrimEndingDirectorySeparator(full):GuidePath(full,false);
    }

    internal static string[] LocalInputs(string directory)
    {
        var profile=ReadSafeProfile(directory);
        return SafeCheck(profile.Element("safexmltv_config")!).Where(r=>int.Parse(r[2])>0)
            .Select(r=>LocalFeed(profile,r[0])).Where(p=>p!="").ToArray();
    }

    static FeedData LocalGuide(string path,bool metadata=true)=>ReadLocal(path,metadata,out _);
    static FeedData ReadLocal(string path,bool metadata,out long size)
    {
        path=InputPath(path);
        if(Directory.Exists(path))
        {
            using var combined=Listings.FolderXml(path);
            size=combined.Length;
            return ReadFeed(combined.ToArray(),1,DateTimeOffset.Now,metadata);
        }
        size=new FileInfo(path).Length;
        if(!File.Exists(path)||new FileInfo(path).Length>FeedLimit)
            throw new InvalidDataException("Check the input file exists and is at most 64 MB.");
        return ReadFeed(File.ReadAllBytes(path),1,DateTimeOffset.Now,metadata);
    }

    static void WriteOutputs(XElement profile,MemoryStream result)
    {
        var destinations=profile.Elements("output").ToArray();
        if(destinations.Length==0)return;
        if(destinations.Length>32)throw new InvalidDataException("Use up to 32 output files.");
        var paths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var staged=new List<(string temp,string path,bool replace)>();
        try
        {
            foreach(var dest in destinations)
            {
                var path=GuidePath(dest.Value,true);
                if(!paths.Add(path))throw new InvalidDataException("Duplicate output file.");
                bool replace=(bool?)dest.Attribute("replace")==true;
                if(File.Exists(path))
                {
                    if(!replace)throw new InvalidDataException($"Enable replacement to overwrite {path}.");
                    using var input=File.OpenRead(path);
                    using var reader=XmlReader.Create(input,new XmlReaderSettings{DtdProcessing=DtdProcessing.Ignore,XmlResolver=null});
                    if(reader.MoveToContent()!=XmlNodeType.Element || reader.Name!="tv")
                        throw new InvalidDataException("Only existing XMLTV guides can be replaced.");
                }
                string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
                using var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None);
                staged.Add((temp,path,replace));
                result.WriteTo(file);
                file.Flush(true);
            }
            foreach(var (temp,path,replace) in staged)File.Move(temp,path,replace);
        }
        finally { foreach(var entry in staged)File.Delete(entry.temp); }
    }

    static string OutputRow(string id,string path="",bool replace=false)=>$"""
        <tr><td><input type="hidden" name="destination" value="{id}">
        <div class="flex"><input aria-label="Output XMLTV path" type="text" name="output{id}" value="{H(path)}" required placeholder="Full path to XMLTV file">
        <button type="button" data-pick>Browse…</button></div></td>
        <td><label><input type="checkbox" name="replace{id}" {Checked(replace)}> Replace existing XMLTV</label></td>
        <td><button type="button" data-delete>Remove</button></td></tr>
        """;
}
