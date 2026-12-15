using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using System.Xml.Linq;

static class TaskQueue
{
    internal record Run(string Name,string Status,bool Done=false);
    internal static readonly ConcurrentDictionary<Guid,Run> Items=new();
    internal static readonly ConcurrentQueue<Run> Archive=new();
    internal static bool Valid(string name)=>Regex.IsMatch(name,@"^[\w][\w .-]{0,120}\z");
    internal static Task Start(Store store,string name)
    {
        if(!store.Current.Tasks.TryGetValue(name,out var work)||!work.Enabled||!Valid(work.Command)) return Task.CompletedTask;
        var id=Guid.NewGuid();
        Items[id]=new(name,"Waiting");
        return Task.Run(async ()=>{
            string result;
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(work.Delay));
                while(true)
                {
                    var s=store.Current;
                    if(s.Tasks.GetValueOrDefault(name)!=work) throw new InvalidOperationException("Task changed or disabled.");
                    lock(Items)
                    {
                        if(Items.Values.Count(r=>r.Name==name&&r.Status=="Running")<work.Concurrent &&
                            !s.Jobs.Any(j=>j.Pending&&j.End>DateTimeOffset.Now&&(work.Idle&&j.Start<=DateTimeOffset.Now||
                                work.Gap>0&&j.Start<=DateTimeOffset.Now.AddMinutes(work.Gap))))
                        { Items[id]=new(name,"Running"); break; }
                    }
                    await Task.Delay(2000);
                }
                // Only invoke existing tasks provisioned by the Windows administrator.
                dynamic scheduler=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service",true)!)!;
                scheduler.Connect();
                dynamic task=scheduler.GetFolder(@"\TVSP").GetTask(work.Command);
                dynamic instance=task.Run(null);
                while((int)instance.State is 2 or 4) { await Task.Delay(1000); instance.Refresh(); }
                result="Finished, result "+task.LastTaskResult;
            }
            catch(Exception e) { result="Failed: "+e.Message; }
            var done=new Run(name,result,true);
            Archive.Enqueue(done);
            while(Archive.Count>200) Archive.TryDequeue(out _);
            if(work.Remove) Items.TryRemove(id,out _); else Items[id]=done;
        });
    }
}
sealed partial class Classic
{
    static readonly (string tag,string key)[] Hooks=[("defEpgTaskSelect","tasks.deftask"),("preTaskSelect","tasks.pretask"),
        ("startErrorSelect","tasks.starterrortask"),("noDataErrorSelect","tasks.nodataerrortask"),("captureDetailsSelect","tasks.capturedetailstask")];
    string TaskSelect(string key)=>$"<select name='{key}'>"+Option("","None")+Options(S.Tasks.Keys,S.Get(key))+"</select>";
    IResult TaskStatus()
    {
        if(Action=="04") return Change("/servlet/TaskManagementDataRes",()=>{
            foreach(var p in TaskQueue.Items.Where(p=>p.Value.Done)) TaskQueue.Items.TryRemove(p.Key,out _);
        });
        IEnumerable<TaskQueue.Run> runs=Action=="05"?TaskQueue.Archive.Reverse():TaskQueue.Items.Values;
        return Html(Template("RunningTaskList",("taskList",string.Concat(runs.Select(r=>Row(H(r.Name),H(r.Status)))))));
    }
    IResult TaskPage()
    {
        var s=S;
        var name=Q("name",Q("task_name")).Trim();
        var item=s.Tasks.GetValueOrDefault(name);
        string edit="?action=22&name="+U(name);
        switch(Action)
        {
            case "08":
                var fields=Hooks.Select(h=>(h.tag,(object?)TaskSelect(h.key))).ToList();
                fields.Add(("taskList",string.Concat(s.Tasks.Select(p=>Row(H(p.Key),H(p.Value.Command),p.Value.Enabled?"Enabled":"Disabled",
                    $"<a href='?action=22&amp;name={U(p.Key)}'>Edit</a> <a href='?action=run&amp;name={U(p.Key)}'>Run</a> <a href='?action=10&amp;name={U(p.Key)}'>Delete</a>")))));
                return Html(Template("TaskList",fields.ToArray()));
            case "09":case "10":case "23":
                return Change(Action=="09"?edit:"?action=08",()=>store.Update(x=>{
                    var copy=new Dictionary<string,WorkItem>(x.Tasks);
                    if(name=="") throw new InvalidDataException("Enter a task name.");
                    if(Action=="10") copy.Remove(name);
                    else if(Action=="09") copy.TryAdd(name,new());
                    else
                    {
                        if(Flag("enabled")&&!TaskQueue.Valid(Q("command"))) throw new InvalidDataException("Enter the name of an existing Windows scheduled task under \\TVSP.");
                        copy[name]=new(Q("command"),Flag("enabled"),Number("delay",0,86400),Flag("whenNotCapturing"),
                            Number("concurrentTasks",1,100),Number("timeToNextSchedule",0,1440),Flag("autoRemove"));
                    }
                    return x with {Tasks=copy};
                }));
            case "22" when item!=null:
                return Html(Template("TaskEdit",("usingCAPTCHA","false"),("taskName",H(name)),("taskCommand",H(item.Command)),("taskDelayFor",item.Delay),
                    ("whenNotCapturing",Checked(item.Idle)),("concurrentTasks",item.Concurrent),("timeToNextSchedule",item.Gap),("autoRemove",Checked(item.Remove)))
                    .Replace("Command To Run",$"<label><input type='checkbox' name='enabled' {Checked(item.Enabled)}> Enabled</label><br>Windows Task Scheduler name under \\TVSP"));
            case "run":return Change("/servlet/TaskManagementDataRes",()=>{
                if(item?.Enabled!=true) throw new InvalidDataException("Review and enable this task first.");
                _=TaskQueue.Start(store,name);
            });
            case "12":return Change("?action=08",()=>store.Update(x=>x.SetOptions(Hooks.Select(h=>(h.key,Q(h.key))).ToArray())));
            case "18":return Results.File(System.Text.Encoding.UTF8.GetBytes(new XElement("tasks",s.Tasks.Select(p=>new XElement("task",A("name",p.Key),
                new XElement("command",p.Value.Command),new XElement("delay",p.Value.Delay),new XElement("whenNotCapturing",p.Value.Idle),
                new XElement("concurrent",p.Value.Concurrent),new XElement("timeToNextSchedule",p.Value.Gap),new XElement("autoRemove",p.Value.Remove)))).ToString()),"application/xml","Tasks.xml");
            case "25":
                if(!post) return Html(Page("Replace tasks with Tasks.xml","<form method='post' enctype='multipart/form-data'><input type='file' name='file' required><input type='submit' value='Import disabled tasks'></form>"));
                if(upload==null||upload.Length>4000000) throw new InvalidDataException("Select Tasks.xml up to 4 MB.");
                using(var data=new MemoryStream())
                {
                    upload.CopyTo(data);
                    var tasks=TaskXml(data.ToArray());
                    store.Update(x=>x with {Tasks=tasks},true);
                }
                return Go("?action=08");
            default:return Html(Unavailable());
        }
    }
}
