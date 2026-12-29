namespace Forge;
public static class Integration
{
    public static List<Package> Resolve(string[] args){
        List<Package> selected=[];
        foreach(var name in args.Skip(1).Where(s=>s!="--yes")){
            string? legacy=Data.Import(JsonSerializer.Serialize(new[]{name})).FirstOrDefault();
            var p=Data.Catalog.FirstOrDefault(x=>x.Id.Equals(legacy,StringComparison.OrdinalIgnoreCase)||x.Name.Equals(name,StringComparison.OrdinalIgnoreCase));
            if(p==null||p.Manual)throw new ArgumentException("Unknown or manual package: "+name);
            selected.Add(p);
        }
        if(selected.Count==0)throw new ArgumentException("Example: NetSecForge --install Git.Git 7zip.7zip --yes");
        return selected;
    }
    public static int InstallSilent(ForgeViewModel vm,List<Package> selected){
        if(vm.State.Jobs.Any(j=>j.Status is "waiting" or "pending" or "reboot"))return 4;
        var jobs=Data.Plan(selected).Select(p=>new Job(p.Id)).ToList();
        vm.State.Jobs=jobs;
        vm.Save();
        Task.Run(vm.Run).GetAwaiter().GetResult();
        return vm.State.Jobs.Any(j=>j.Status=="reboot")?3010:vm.State.Jobs.All(j=>j.Status=="verified")?0:2;
    }
    public static async Task<int> Sync(ForgeViewModel vm,CancellationToken token){
        // The feed may propose additional WinGet IDs only, never commands, install arguments or URLs.
        using var response=await Winget.Http.GetAsync("https://raw.githubusercontent.com/GLORY-2016/NetSec-Forge/feature/forge-2/src/Forge/catalog.json",HttpCompletionOption.ResponseHeadersRead,token);
        response.EnsureSuccessStatusCode();
        await response.Content.LoadIntoBufferAsync(512000);
        using var json=JsonDocument.Parse(await response.Content.ReadAsStringAsync(token));
        int count=0;
        foreach(var row in json.RootElement.EnumerateArray().Take(1500)){
            string id=row.GetProperty("id").GetString()??"";
            if(!Data.ValidId(id)||vm.Get(id)!=null)continue;
            vm.Remember(id,id);
            count++;
        }
        vm.Save();
        return count;
    }
}
public partial class Shell
{
    public void Preselect(IEnumerable<Package> packages){
        vm.Selected.UnionWith(packages.Select(p=>p.Id));
        page=2;filter=5;Build();
    }
    async Task Sync(){
        if(busy||vm.Running)return;
        busy=true;
        Say(T("Checking GitHub…","جارٍ فحص GitHub…","Vérification de GitHub…"));
        try{
            int n=await Integration.Sync(vm,default);
            var link="https://api.github.com/repos/GLORY-2016/NetSec-Forge/releases/latest";
            using var doc=JsonDocument.Parse(await Winget.Http.GetStringAsync(link));
            var tag=doc.RootElement.GetProperty("tag_name").GetString()??"";
            bool newer=Version.TryParse(tag.TrimStart('v').Split('-')[0],out var v)&&v>=new Version(2,0,0);
            Say(T("New library IDs","معرّفات جديدة","Nouveaux identifiants")+"  ·  "+n+(newer?"    /    "+T("Latest release","آخر إصدار","Version publiée")+"   "+tag:""));
        }catch(Exception e){Say(Failed(e));}finally{busy=false;}
    }
}