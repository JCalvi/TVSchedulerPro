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
            // Validate the whole selection first; each successful deletion
            // commits and notifies even if a later file becomes busy.
            var state=S;
            var current=FolderEntries(state,folder);
            if(FolderStamp(current)!=Q("stamp")||state.Jobs.Any(j=>Running(j)&&Path.GetDirectoryName(j.File)==folder))
                throw new InvalidDataException("Folder changed or busy.");
            if(!Subfolder(state,folder)&&remove)throw new InvalidDataException("Choose a recording subfolder.");
            var files=current.Select(x=>new FileInfo(x.File)).ToArray();
            for(int n=0;n<files.Length;n++)
                if(!files[n].Exists||files[n].LinkTarget!=null||files[n].Length!=current[n].Size||files[n].LastWriteTimeUtc!=current[n].Modified)
                    throw new InvalidDataException("A recording changed. Reload the folder.");
            var allowed=current.Select(x=>x.File).Concat(current.SelectMany(x=>MetadataCleanup.Candidates(state,x.File).Select(y=>y.Path)));
            if(remove&&Directory.EnumerateFileSystemEntries(folder).Except(allowed,StringComparer.OrdinalIgnoreCase).Any())
                throw new InvalidDataException("Folder contains other files or subfolders.");
            var revisions=files.Select(PvrCatalogue.Revision).ToArray();
            for(int n=0;n<files.Length;n++)PvrCatalogue.DeleteFile(store,files[n].FullName,revisions[n]);
            if(remove)Directory.Delete(folder,false);
            return Go(KFiles);
        }
        var choices=new List<(string,string)>{("Back",KFiles),($"Empty {entries.Length} tracked recordings",KFiles+"?action=empty&dir="+U(folder))};
        if(Subfolder(S,folder))choices.Add(("Delete folder and tracked recordings",KFiles+"?action=deleteFolder&dir="+U(folder)));
        choices.AddRange(entries.Select(f=>(Path.GetFileName(f.File),KFiles+"?action=info&file="+U(f.File))));
        return Buttons(folder,KFiles,choices.ToArray());
    }
}
