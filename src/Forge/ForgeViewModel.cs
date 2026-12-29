using System.IO;
using System.Text.Json;
namespace Forge;

public class ForgeViewModel(Store store, Winget source)
{
    public LibraryState State {get;}=store.Load();
    public Winget Source=>source;
    public HashSet<string> Selected {get;}=new(StringComparer.OrdinalIgnoreCase);
    public IEnumerable<Package> Packages=>Data.Catalog.Concat(State.Extras);
    public Package? Get(string id)=>Packages.FirstOrDefault(p=>p.Id.Equals(id,StringComparison.OrdinalIgnoreCase));
    public Installed? Local(Package p)=>State.Inventory.FirstOrDefault(i=>p.Id.Equals(i.Id,StringComparison.OrdinalIgnoreCase));
    public Info Meta(Package p)=>State.Details.GetValueOrDefault(p.Id)??new();
    public string Latest(Package p)=>Local(p) is {Offer.Length:>0} l?l.Offer:Meta(p).Version;
    public bool Running {get;private set;}
    public bool Paused {get;private set;}
    public event Action? Changed;
    public event Action<string,string>? Progress;
    CancellationTokenSource? pauseSource;
    public void Save()=>store.Save(State);
    public void ResetInterrupted(){
        for(int i=0;i<State.Jobs.Count;i++){
            var j=State.Jobs[i];
            if(j.Status=="active")State.Jobs[i]=j with{Status=j.Folder==""?"pending":"waiting"};
        }
    }
    public Package Remember(string id,string name){
        var p=Get(id);
        if(p!=null)return p;
        if(!Data.ValidId(id))throw new InvalidDataException(id);
        p=new Package(-1,id,name,15);
        State.Extras.Add(p);
        return p;
    }
    public async Task Scan(CancellationToken t){
        var rows=await source.Scan(t);
        foreach(var r in rows)Remember(r.Id,r.Name);
        State.Inventory=rows;
        State.Scanned=DateTime.Now;
        Save();
    }
    public async Task<List<Package>> Search(string term,CancellationToken t){
        var results=await source.Search(term,t);
        var found=new List<Package>();
        foreach(var r in results){
            var p=Remember(r.Id,r.Name);
            found.Add(p);
            var meta=Meta(p);
            State.Details[p.Id]=meta.Version!=r.Version?new(r.Version,Checked:DateTime.Now):meta with{Checked=DateTime.Now};
        }
        Save();
        return found;
    }
    public async Task<Info> Fetch(Package p,bool full,CancellationToken t){
        var info=await source.Inspect(p,t,full);
        if(info.Checked!=default){
            State.Details[p.Id]=info;
            Save();
        }
        return info;
    }
    public List<Job> Prepare(IEnumerable<Package> packages,string folder=""){
        var plan=folder==""?Data.Plan(packages):packages.Where(p=>!p.Manual).ToList();
        List<Job> jobs=[];
        foreach(var p in plan){
            var local=Local(p);
            var latest=Latest(p);
            if(folder==""&&local!=null&&local.Offer=="" && State.Scanned>DateTime.Now.AddMinutes(-10))continue;
            jobs.Add(new(p.Id,Before:local?.Version??"",Target:latest,Folder:folder));
        }
        return jobs;
    }
    void Set(Job j){
        var idx=State.Jobs.FindIndex(a=>a.Id==j.Id);
        State.Jobs[idx]=j;
        if(j.Status is not ("active" or "waiting")){
            State.History.Insert(0,new(DateTime.Now,j.Id,j.Status,j.Note));
            if(State.History.Count>350)State.History.RemoveAt(350);
        }
        if(j.Status=="verified"){
            State.Inventory.RemoveAll(n=>n.Id.Equals(j.Id,StringComparison.OrdinalIgnoreCase));
            State.Inventory.Add(new(j.Id,Get(j.Id)!.Name,j.Target,""));
        }
        Save();
        Changed?.Invoke();
    }
    public void Pause(){Paused=true;pauseSource?.Cancel();Changed?.Invoke();}
    public async Task Run(){
        if(Running)return;
        Running=true;Paused=false;
        using var cts=new CancellationTokenSource();
        pauseSource=cts;
        try{
            await Task.Yield();
            var list=State.Jobs.Where(j=>j.Status=="waiting").ToArray();
            // Serialize system changes. Only standalone file transfers run in parallel.
            foreach(var j in list.Where(j=>j.Folder=="")){
                if(Paused)break;
                var p=Get(j.Id)!;
                var unmet=p.Needs.FirstOrDefault(id=>State.Jobs.FirstOrDefault(x=>x.Id==id) is Job dep ? dep.Status!="verified" : !State.Inventory.Any(x=>x.Id.Equals(id,StringComparison.OrdinalIgnoreCase)));
                if(unmet!=null){Set(j with{Status="blocked",Note=unmet});continue;}
                Set(j with{Status="active"});
                Job result;
                try{result=await source.Install(j,p);}
                catch(Exception e){result=j with{Status="failed",Note=e.Message};}
                Set(result);
                if(result.Status is "reboot" or "restartRetry"){Paused=true;break;}
            }
            using var gate=new SemaphoreSlim(Math.Clamp(State.Parallel,1,4));
            await Task.WhenAll(list.Where(j=>j.Folder!="").Select(async j=>{
                await gate.WaitAsync();
                try{
                    if(Paused)return;
                    Set(j with{Status="active"});
                    var p=Get(j.Id)!;
                    var info=await Fetch(p,false,cts.Token);
                    if(j.Target!=""&&info.Version!=j.Target){Set(j with{Status="changed",Note=j.Target+" → "+info.Version});return;}
                    var progress=new Progress<ProgressData>(d=>Progress?.Invoke(j.Id,d.ToString()));
                    var note=await Offline.Save(j.Folder,p,info,progress,cts.Token);
                    Set(j with{Status="saved",Note=note,Target=info.Version});
                }catch(OperationCanceledException)when(Paused){Set(j with{Status="waiting"});}
                catch(Exception e){Set(j with{Status="failed",Note=e.Message});}
                finally{gate.Release();}
            }));
        }finally{Running=false;pauseSource=null;Changed?.Invoke();}
    }
}
