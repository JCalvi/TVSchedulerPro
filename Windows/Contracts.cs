using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

record StateResponse(Dictionary<string,Channel> Channels,List<string> Tuners,Dictionary<string,string> Mapping,List<Rule> Rules,List<Job> Jobs,string Folder);
record LegacyResponse(int Added,HashSet<string> Skipped,int Tuners);
record GuideResponse(string[] Ids,string Error,Show[] Shows);
record ErrorResponse(string Error);
record PickerResponse(bool Available,[property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] string? Path=null);

// On-disk and ZIP contracts retain their original PascalCase names. The HTTP
// options use the same metadata with ASP.NET's camelCase naming policy.
[JsonSourceGenerationOptions(GenerationMode=JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(PvrChannel[]))]
[JsonSerializable(typeof(PvrProgramme[]))]
[JsonSerializable(typeof(PvrTimer[]))]
[JsonSerializable(typeof(PvrCatalogue.DisplayCache))]
[JsonSerializable(typeof(PvrRecording[]))]
[JsonSerializable(typeof(PvrTimerRequest))]
[JsonSerializable(typeof(State))]
[JsonSerializable(typeof(StateResponse))]
[JsonSerializable(typeof(GuideResponse))]
[JsonSerializable(typeof(LegacyResponse))]
[JsonSerializable(typeof(ErrorResponse))]
[JsonSerializable(typeof(PickerResponse))]
[JsonSerializable(typeof(Listener))]
[JsonSerializable(typeof(Request))]
[JsonSerializable(typeof(Rule))]
[JsonSerializable(typeof(Job))]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(Channel[]))]
[JsonSerializable(typeof(SavedFile[]))]
[JsonSerializable(typeof(TaskQueue.Run[]))]
[JsonSerializable(typeof(Dictionary<string,TaskQueue.Tool>))]
[JsonSerializable(typeof(Dictionary<string,string>))]
[JsonSerializable(typeof(Classic.MatchBackup))]
[JsonSerializable(typeof(Classic.SetupBackup))]
[JsonSerializable(typeof(Classic.LoginBackup))]
[JsonSerializable(typeof(Classic.AutoBackup))]
partial class Contracts : JsonSerializerContext
{
    internal static JsonTypeInfo<T> For<T>()=>(JsonTypeInfo<T>)(Default.GetTypeInfo(typeof(T)) ??
        throw new InvalidDataException($"Missing JSON contract for {typeof(T).Name}"));
    internal static byte[] Bytes(object value)=>JsonSerializer.SerializeToUtf8Bytes(value,value.GetType(),Default);
    internal static string Text<T>(T value)=>JsonSerializer.Serialize(value,For<T>());
    internal static Contracts Web {get;}=new(new JsonSerializerOptions(JsonSerializerDefaults.Web));
}
