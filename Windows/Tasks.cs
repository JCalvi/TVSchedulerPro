using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using System.Text.Json;
using System.Diagnostics;
using System.Xml.Linq;

static class TaskQueue
{
    // Older profiles have no Power setting. Only infer exact task names,
    // never substrings in executable paths or arbitrary command lines.
    internal static bool IsPower(string name,WorkItem work)
    {
        static bool Known(string value)=>value.Trim().ToLowerInvariant() is
            "hibernate" or "sleep" or "suspend" or "standby" or "shutdown" or "power off" or "reboot" or "restart";
        return work.Power??(Known(name)||Known(work.Command));
    }
    internal static bool Blocked(State state,string name,WorkItem work,DateTimeOffset now,bool playing)
    {
        bool power=IsPower(name,work);
        if(power&&playing)return true;
        var cutoff=now.AddMinutes(work.Gap);
        return state.Jobs.Any(j=>j.Pending && (
            (power && j.Status is "Starting" or "Recording") ||
            (j.End>now && (power||work.Idle||work.Gap>0) && j.Start<=cutoff)));
    }

    internal record Run(string Name,string Status,string Target,int Delay,DateTime Created,bool Done=false,Guid Id=default,string Output="");
    internal record Tool(string File,string[] Arguments);
    static readonly ConcurrentDictionary<Guid,CancellationTokenSource> Stops=new();
    static readonly string History=Path.Combine(Store.Root,"tasks-history.json");
    static TaskQueue()
    {
        try { if(File.Exists(History)) foreach(var run in JsonSerializer.Deserialize(File.ReadAllText(History),Contracts.For<Run[]>())??[]) Archive.Enqueue(run); }
        catch(Exception e) { Console.Error.WriteLine(e.Message); }
    }
    internal static void Stop(Guid id) { if(Stops.TryGetValue(id,out var c)) c.Cancel(); }
    internal static void SaveHistory(Run? run=null,Guid? remove=null)
    {
        lock(Archive)
        {
            if(remove!=null)
            {
                var keep=Archive.Where(x=>remove!=Guid.Empty && x.Id!=remove).ToArray();
                Archive.Clear();
                foreach(var entry in keep) Archive.Enqueue(entry);
            }
            if(run!=null) Archive.Enqueue(run);
            while(Archive.Count>200) Archive.TryDequeue(out _);
            File.WriteAllText(History+".tmp",Contracts.Text(Archive.ToArray()));
            File.Move(History+".tmp",History,true);
        }
    }
    static Tool? Approved(string command)
    {
        var path=Path.Combine(Store.Root,"commands.json");
        return File.Exists(path)?JsonSerializer.Deserialize(File.ReadAllText(path),Contracts.For<Dictionary<string,Tool>>())?.GetValueOrDefault(command):null;
    }
    static async Task<string> Output(StreamReader reader)
    {
        var text=new System.Text.StringBuilder();
        var buffer=new char[4096];
        int n;
        while((n=await reader.ReadAsync(buffer))>0) if(text.Length<32768) text.Append(buffer,0,n);
        return text.ToString();
    }
    internal static readonly ConcurrentDictionary<Guid,Run> Items=new();
    internal static readonly ConcurrentQueue<Run> Archive=new();
    internal static bool Valid(string name)=>Regex.IsMatch(name,@"^[\w][\w .-]{0,120}\z");
    internal static Task Start(Store store,string name,string file="",string tuner="",int mode=-1,Func<State,bool>? validateTarget=null)
    {
        if(!store.Current.Tasks.TryGetValue(name,out var work)||!work.Enabled||!Valid(work.Command)) return Task.CompletedTask;
        var id=Guid.NewGuid();
        var run=new Run(name,"Waiting",file==""?work.Command:file,work.Delay,DateTime.Now,Id:id);
        var stop=new CancellationTokenSource();
        Stops[id]=stop;
        Items[id]=run;
        return Task.Run(async ()=>{
            string result,output="";
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(work.Delay),stop.Token);
                while(true)
                {
                    var s=store.Current;
                    if(s.Tasks.GetValueOrDefault(name)!=work) throw new InvalidOperationException("Task changed or disabled.");
                    lock(Items)
                    {
                        if(Items.Values.Count(r=>r.Name==name&&r.Status=="Running")<work.Concurrent &&
                            !Blocked(s,name,work,DateTimeOffset.Now,RemotePlaybackPower.Active))
                        { Items[id]=run with {Status="Running"}; break; }
                    }
                    await Task.Delay(2000,stop.Token);
                }
                stop.Token.ThrowIfCancellationRequested();
                // A recording may have changed while a task waited for an idle slot.
                if(validateTarget!=null && !validateTarget(store.Current))
                    throw new InvalidOperationException("Recording or task changed before execution.");
                if(Approved(work.Command) is Tool tool)
                {
                    if(!Path.IsPathFullyQualified(tool.File)||!tool.File.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Use an absolute executable path.");
                    var info=new ProcessStartInfo(tool.File){UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true,CreateNoWindow=true};
                    foreach(var arg in tool.Arguments)
                        info.ArgumentList.Add(Regex.Replace(arg,@"\$(filename|deviceString|deviceID|capType)",m=>m.Value switch {
                            "$filename"=>file,"$deviceString"=>tuner,"$deviceID"=>store.Current.Tuners.IndexOf(tuner).ToString(),_=>mode.ToString()}));
                    using var process=Process.Start(info)??throw new IOException("Could not start command.");
                    var stdout=Output(process.StandardOutput);
                    var stderr=Output(process.StandardError);
                    try { await process.WaitForExitAsync(stop.Token); }
                    catch(OperationCanceledException){if(!process.HasExited)process.Kill(true); throw;}
                    output=await stdout+Environment.NewLine+await stderr;
                    result="Finished, result "+process.ExitCode;
                }
                else
                {
                // Only invoke existing tasks provisioned by the Windows administrator.
#if NATIVE_PREVIEW
                result="Finished, result "+NativeServices.Run(work.Command,stop.Token);
#else
                dynamic scheduler=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service",true)!)!;
                scheduler.Connect();
                dynamic task=scheduler.GetFolder(@"\TVSP").GetTask(work.Command);
                dynamic instance=task.Run(null);
                try { while((int)instance.State is 2 or 4) { await Task.Delay(1000,stop.Token); instance.Refresh(); } }
                catch(OperationCanceledException) { instance.Stop(); throw; }
                result="Finished, result "+task.LastTaskResult;
#endif
                }
            }
            catch(OperationCanceledException) { result="Stopped"; }
            catch(Exception e) { result="Failed: "+e.Message; }
            Stops.TryRemove(id,out _);
            var done=run with {Status=result,Done=true,Output=output};
            try { SaveHistory(done); } catch(Exception ex) { Console.Error.WriteLine(ex.Message); }
            if(work.Remove) Items.TryRemove(id,out _); else Items[id]=done;
        });
    }
}
sealed partial class Classic
{
    static readonly (string label,string key)[] Hooks=[("Default Task","tasks.deftask"),("Pre Capture Task","tasks.pretask"),
        ("Capture Start Failed Task","tasks.starterrortask"),("No Data Flowing Task","tasks.nodataerrortask"),("Capture Details Task","tasks.capturedetailstask")];
    string TaskSelect(string key)=>$"<select name='{key}'>"+Option("","None")+Options(S.Tasks.Keys,S.Get(key))+"</select>";

    IResult TaskStatus()
    {
        if(Action=="04") return Change("/servlet/TaskManagementDataRes",()=>{
            foreach(var p in TaskQueue.Items.Where(p=>p.Value.Done)) TaskQueue.Items.TryRemove(p.Key,out _);
        });
        var route="/servlet/TaskManagementDataRes";
        Guid.TryParse(Q("id"),out var id);
        if(Action=="stop")return Change(route,()=>TaskQueue.Stop(id));
        if(Action=="08" || Action=="remove"&&id!=Guid.Empty)
            return Change(route+"?action=05",()=>TaskQueue.SaveHistory(remove:Action=="08"?Guid.Empty:id));
        if(Action=="output")
        {
            var run=TaskQueue.Archive.Concat(TaskQueue.Items.Values).FirstOrDefault(t=>t.Id==id)??throw new InvalidDataException("Unknown task");
            return Html(Page("Task output",H(run.Name)+" "+H(run.Status)+"<pre>"+H(run.Output)+"</pre>"));
        }
        bool archive=Action=="05";
        IEnumerable<TaskQueue.Run> runs=archive?TaskQueue.Archive.Reverse():TaskQueue.Items.Values;
        var rows=string.Concat(runs.Select(r=>Row(H(r.Created),H(r.Name),H(r.Target),H(r.Delay),H(r.Status),
            $"<a href='?action=output&amp;id={r.Id}'>Output</a> "+(archive?$"<a href='?action=remove&amp;id={r.Id}'>Remove</a>":r.Done?"":$"<a href='?action=stop&amp;id={r.Id}'>Stop</a>"))));
        var title=archive?"Archived Tasks":"Active Tasks";
        if(rows=="")rows="<tr><td colspan='6' class='emptyState'>"+(archive?"No archived tasks":"No active tasks")+"</td></tr>";
        var actions=archive?Tool(route+"?action=08","delete","Clear History")+Tool(route,"back","Active Tasks"):
            Tool(route+"?action=04","delete","Remove Finished")+Tool(route+"?action=05","log","Show Archive");
        return Html(Screen(title,$"""
            <div class="bar pageHeading"><h1>{title}</h1><div class="flex">{actions}</div></div>
            <section class="dataList"><div class="scroll"><table class="standardTable taskStatusTable"><colgroup><col style="width:19%"><col style="width:15%"><col style="width:28%"><col style="width:72px"><col><col style="width:135px"></colgroup>
            <thead><tr><th>Task Created</th><th>Name</th><th>Target</th><th>Delay</th><th>Status</th><th>Actions</th></tr></thead>
            <tbody>{rows}</tbody></table></div></section>
            """));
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
                var taskRows=string.Concat(s.Tasks.Select(p=>Row(p.Value.Enabled?"Yes":"No",H(p.Key),p.Value.Remove?"Yes":"No",H(p.Value.Delay),H(p.Value.Command),
                    "<span class='rowActions'>"+Icon("?action=22&name="+U(p.Key),"edit","Edit task",24,p.Key)+
                    Icon("?action=run&name="+U(p.Key),"RunTask","Run task",24,p.Key)+
                    Icon("?action=10&name="+U(p.Key),"delete","Delete task",24,p.Key)+"</span>")));
                if(taskRows=="")taskRows="<tr><td colspan='6' class='emptyState'>No tasks configured</td></tr>";
                var hookRows=string.Concat(Hooks.Select(h=>Row(H(h.label),TaskSelect(h.key))));
                return Html(Screen("Tasks",$"""
                    <div class="bar pageHeading"><h1>Tasks</h1>
                    <form class="headingForm" method="post" action="{Sys}"><input type="hidden" name="action" value="09">
                    <input type="text" name="name" required aria-label="Task name" placeholder="Task name">
                    <input class="primary" type="submit" value="Add Task"></form></div>
                    <section class="dataList"><div class="scroll"><table class="standardTable taskConfigTable">
                    <colgroup><col style="width:88px"><col style="width:190px"><col style="width:88px"><col style="width:75px"><col><col style="width:130px"></colgroup>
                    <thead><tr><th>Enabled</th><th>Name</th><th>AutoRem</th><th>Delay</th><th>Command</th><th>Actions</th></tr></thead>
                    <tbody>{taskRows}</tbody></table></div></section>
                    <section><div class="bar band">
                    <h2><img src="/images/RunTask.png" alt="">Task Options</h2>
                    <button type="button" class="helpIcon" aria-label="Task options help" aria-haspopup="dialog" aria-controls="taskGuide" onclick="document.getElementById('taskGuide').showModal()">
                      <img src="/images/help.png" alt="" width="24" height="24">
                    </button></div>
                    <form method="post" action="{Sys}">
                    <input type="hidden" name="action" value="12"><table class="standardTable taskOptionsTable"><tbody>{hookRows}</tbody></table>
                    <div class="formFooter"><input class="primary" type="submit" value="Update"></div></form></section>
                    <dialog id="taskGuide" class="taskHelp" aria-labelledby="taskGuideTitle" style="max-width:min(38rem,80vw)">
                    <h2 id="taskGuideTitle">Task information and important notes</h2><div class="pad">
                    <p>Tasks can run approved Windows scheduled tasks or approved commands. Set the default task for new schedules and optional hooks before capture, on errors, or after capture.</p>
                    <p>For pre-capture, capture start failed and no-data-flowing tasks, use delay 0, leave When not capturing unchecked, allow at least 20 concurrent tasks, and set the time before the next scheduled action to 0.</p>
                    </div><button type="button" onclick="this.closest('dialog').close()">Close</button></dialog>
                    <section><div class="transferFooter">{Tool(Sys+"?action=18","export","Export")}{Tool(Sys+"?action=25","import","Import")}</div></section>
                    """));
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
                            Number("concurrentTasks",1,100),Number("timeToNextSchedule",0,1440),Flag("autoRemove"),Flag("powerTask"));
                    }
                    return x with {Tasks=copy};
                }));
            case "22" when item!=null:
                return Html(Template("TaskEdit",("enabled",Checked(item.Enabled)),("taskName",H(name)),("taskCommand",H(item.Command)),("taskDelayFor",item.Delay),
                    ("powerTask",Checked(TaskQueue.IsPower(name,item))),("whenNotCapturing",Checked(item.Idle)),("concurrentTasks",item.Concurrent),("timeToNextSchedule",item.Gap),("autoRemove",Checked(item.Remove))));
            case "run":return Change("/servlet/TaskManagementDataRes",()=>{
                if(item?.Enabled!=true) throw new InvalidDataException("Review and enable this task first.");
                _=TaskQueue.Start(store,name);
            });
            case "12":return Change("?action=08",()=>store.Update(x=>x.SetOptions(Hooks.Select(h=>(h.key,Q(h.key))).ToArray())));
            case "18":return Results.File(System.Text.Encoding.UTF8.GetBytes(new XElement("tasks",s.Tasks.Select(p=>new XElement("task",A("name",p.Key),
                new XElement("command",p.Value.Command),new XElement("delay",p.Value.Delay),new XElement("whenNotCapturing",p.Value.Idle),
                new XElement("concurrent",p.Value.Concurrent),new XElement("timeToNextSchedule",p.Value.Gap),new XElement("powerTask",TaskQueue.IsPower(p.Key,p.Value)),new XElement("autoRemove",p.Value.Remove)))).ToString()),"application/xml","Tasks.xml");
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
