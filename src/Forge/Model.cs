using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Forge;

public record Package(int Key,string Id,string Name,int Cat,string Url="",string Icon="",string Color="",string Kind="",string Tags="",string Snapshot="")
{
    public bool Manual => Id.StartsWith("Manual.", StringComparison.Ordinal);
    public string PublisherKey => Id.Split('.')[0];
    public string[] Needs => Key switch {39 or 291 => ["Microsoft.WSL"],284 => ["EclipseAdoptium.Temurin.21.JDK"], _=>[]};
}
public record Info(string Version="",string Publisher="",string License="",string Description="",string Link="",string Installer="",string Hash="",long Bytes=0,string Versions="",string Requirements="",DateTime Checked=default);
public record Installed(string Id,string Name,string Version,string Offer);
public record Job(string Id,string Status="waiting",string Note="",string Before="",string Target="",string Folder="");
public record LogEntry(DateTime Time,string Label,string State,string Note);
public class LibraryState
{
    public string Language {get;set;}="en";
    public int Theme {get;set;}=0;
    public int Parallel {get;set;}=2;
    public bool WebsiteIcons {get;set;}
    public List<string> Stars {get;set;}=[];
    public List<Job> Jobs {get;set;}=[];
    public List<LogEntry> History {get;set;}=[];
    public List<Package> Extras {get;set;}=[];
    public Dictionary<string,string[]> Profiles {get;set;}=[];
    public Dictionary<string,Info> Details {get;set;}=[];
    public List<Installed> Inventory {get;set;}=[];
    public DateTime Scanned {get;set;}
}
public static class Data
{
    public static readonly JsonSerializerOptions Options=new(){PropertyNameCaseInsensitive=true};
    public static T Read<T>(string file)
    {
        var asm=Assembly.GetExecutingAssembly();
        using var stream=asm.GetManifestResourceStream(asm.GetManifestResourceNames().Single(x=>x.EndsWith("."+file)))!;
        return JsonSerializer.Deserialize<T>(stream,Options)!;
    }
    public static readonly Package[] Catalog=Read<Package[]>("catalog.json");
    public static readonly Dictionary<string,string> Marks=Read<Dictionary<string,string>>("marks.json");
    public static readonly int[][] Sets=[
        [1,54,213,183,204,150],[97,183,237,91,54,1,213],[215,63,161,120,193,242,39],[224,160,222,283,215,161,63,193,134,1,287],
        [224,92,134,193,187,158,13],[180,51,67,35,206,205],[125,8,14,62,245,74,267],[97,194,183,128,229],
        [1,183,122,204,106],[31,32,30,70,76,167,207,136,219,187]];
    public static bool ValidId(string s)=>s.Length<=160 && Regex.IsMatch(s,@"\A[A-Za-z0-9][A-Za-z0-9_+-]*(?:\.[A-Za-z0-9_+-]+)+\z") && !s.StartsWith("Manual.",StringComparison.OrdinalIgnoreCase);
    public static bool Https(string url)=>Uri.TryCreate(url,UriKind.Absolute,out var u)&&u.Scheme=="https"&&u.IsDefaultPort&&u.UserInfo==""&&!u.IsLoopback&&u.HostNameType==UriHostNameType.Dns&&u.Host.Contains('.');
    public static List<Package> Plan(IEnumerable<Package> selection)
    {
        List<Package> plan=[];
        void Add(Package p){
            if(p.Manual||plan.Any(i=>i.Id==p.Id))return;
            foreach(var id in p.Needs)Add(Catalog.Single(c=>c.Id==id));
            plan.Add(p);
        }
        foreach(var p in selection)Add(p);
        return plan;
    }
    public static string[] Import(string content)
    {
        using var json=JsonDocument.Parse(content);
        var root=json.RootElement;
        if(root.ValueKind==JsonValueKind.Object)root=root.GetProperty("Packages");
        return root.EnumerateArray().Select(e=>e.GetString()??"").Select(s=>Catalog.FirstOrDefault(p=>p.Name.Equals(s,StringComparison.OrdinalIgnoreCase))?.Id??(s switch{
            "Python"=>"Python.Python.3.13","Visual Studio"=>"Microsoft.VisualStudio.2022.Community","WSL + Ubuntu"=>"Canonical.Ubuntu.2404",".NET SDK"=>"Microsoft.DotNet.SDK.10",_=>s
        })).Where(s=>ValidId(s)||Catalog.Any(p=>p.Id==s)).Distinct(StringComparer.OrdinalIgnoreCase).Take(1000).ToArray();
    }
}

// Windows ships SQLite. Store the small library snapshot transactionally, without an extra runtime.
public sealed class Store:IDisposable
{
    const string Lib="winsqlite3.dll";
    [DllImport(Lib,CharSet=CharSet.Unicode)] static extern int sqlite3_open16(string path,out IntPtr db);
    [DllImport(Lib)] static extern int sqlite3_close(IntPtr db);
    [DllImport(Lib)] static extern int sqlite3_exec(IntPtr db,[MarshalAs(UnmanagedType.LPUTF8Str)]string sql,IntPtr callback,IntPtr context,IntPtr error);
    [DllImport(Lib,CharSet=CharSet.Unicode)] static extern int sqlite3_prepare16_v2(IntPtr db,string sql,int length,out IntPtr stmt,IntPtr tail);
    [DllImport(Lib)] static extern int sqlite3_step(IntPtr stmt);
    [DllImport(Lib)] static extern IntPtr sqlite3_column_text16(IntPtr stmt,int col);
    [DllImport(Lib)] static extern int sqlite3_finalize(IntPtr stmt);
    [DllImport(Lib,CharSet=CharSet.Unicode)] static extern int sqlite3_bind_text16(IntPtr stmt,int index,string value,int len,IntPtr destructor);
    readonly IntPtr db;
    public Store(string path){
        Check(sqlite3_open16(path,out db));
        Check(sqlite3_exec(db,"CREATE TABLE IF NOT EXISTS local(id INTEGER PRIMARY KEY, data TEXT NOT NULL)",0,0,0));
    }
    static void Check(int code){if(code!=0)throw new IOException("SQLite "+code);}
    public LibraryState Load(){
        Check(sqlite3_prepare16_v2(db,"SELECT data FROM local WHERE id=1",-1,out var stmt,0));
        try{
            var rc=sqlite3_step(stmt);
            if(rc==101)return new();
            if(rc!=100)throw new IOException("SQLite read "+rc);
            return JsonSerializer.Deserialize<LibraryState>(Marshal.PtrToStringUni(sqlite3_column_text16(stmt,0))!)!;
        }finally{sqlite3_finalize(stmt);}
    }
    public void Save(LibraryState model){
        Check(sqlite3_prepare16_v2(db,"INSERT OR REPLACE INTO local VALUES(1,?)",-1,out var stmt,0));
        try{
            Check(sqlite3_bind_text16(stmt,1,JsonSerializer.Serialize(model),-1,new IntPtr(-1)));
            var rc=sqlite3_step(stmt);
            if(rc!=101)throw new IOException("SQLite write "+rc);
        }finally{sqlite3_finalize(stmt);}
    }
    public void Dispose()=>sqlite3_close(db);
}
