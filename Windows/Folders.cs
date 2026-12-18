using System.Security.Cryptography;
using System.Text;
sealed partial class Classic
{
    static SavedFile[] FolderEntries(State s,string folder)=>s.Managed.Where(f=>Path.GetDirectoryName(f.File)==folder).OrderBy(f=>f.File,StringComparer.Ordinal).ToArray();
    static string FolderStamp(SavedFile[] entries)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Contracts.Text(entries))));
    static bool Subfolder(State s,string folder)
    {
        var d=new DirectoryInfo(folder);
        if(s.Paths.Any(p=>Path.TrimEndingDirectorySeparator(p).Equals(d.FullName,StringComparison.OrdinalIgnoreCase)))return false;
        while(d.Parent!=null)
        {
            if((d.Attributes&FileAttributes.ReparsePoint)!=0)return false;
            d=d.Parent;
            if(s.Paths.Any(p=>Path.TrimEndingDirectorySeparator(p).Equals(d.FullName,StringComparison.OrdinalIgnoreCase)))
                return (d.Attributes&FileAttributes.ReparsePoint)==0;
        }
        return false;
    }
    IResult FolderMenu()
    {
        var folder=Q("dir");
        var entries=FolderEntries(S,folder);
        if(entries.Length==0)return Go(KFiles);
        var back=KFiles+"?action=folder&dir="+U(folder);
        if(Action is "empty" or "deleteFolder")
        {
            var stamp=FolderStamp(entries);
            bool remove=Action=="deleteFolder";
            if(!post)return ConfirmKey($"Delete {entries.Length} tracked recordings in {folder}"+(remove?" and remove the empty folder?":"?"),
                back,KFiles+"?action="+Action+"&dir="+U(folder)+"&stamp="+stamp);
            store.Update(s=>{
                var current=FolderEntries(s,folder);
                if(FolderStamp(current)!=Q("stamp")||s.Jobs.Any(j=>Running(j)&&Path.GetDirectoryName(j.File)==folder))
                    throw new InvalidDataException("Folder changed or busy.");
                if(remove&&!Subfolder(s,folder))throw new InvalidDataException("Choose a recording subfolder.");
                var files=current.Select(f=>new FileInfo(f.File)).ToArray();
                for(int i=0;i<files.Length;i++)
                    if(!files[i].Exists||files[i].LinkTarget!=null||files[i].Length!=current[i].Size||files[i].LastWriteTimeUtc!=current[i].Modified)
                        throw new InvalidDataException("A recording changed. Reload the folder.");
                var allowed=current.Select(f=>f.File).Concat(current.SelectMany(f=>MetadataCleanup.Candidates(s,f.File).Select(x=>x.Path)));
                if(remove&&Directory.EnumerateFileSystemEntries(folder).Except(allowed,StringComparer.OrdinalIgnoreCase).Any())
                    throw new InvalidDataException("Folder contains other files or subfolders.");
                foreach(var file in files)
                {
                    file.Delete();
                    MetadataCleanup.Deleted(s,file.FullName);
                }
                if(remove)Directory.Delete(folder,false);
                return s with {Managed=s.Managed.Except(current).ToList()};
            });
            return Go(KFiles);
        }
        var choices=new List<(string,string)>{("Back",KFiles),($"Empty {entries.Length} tracked recordings",KFiles+"?action=empty&dir="+U(folder))};
        if(Subfolder(S,folder))choices.Add(("Delete folder and tracked recordings",KFiles+"?action=deleteFolder&dir="+U(folder)));
        choices.AddRange(entries.Select(f=>(Path.GetFileName(f.File),KFiles+"?action=info&file="+U(f.File))));
        return Buttons(folder,KFiles,choices.ToArray());
    }
}
