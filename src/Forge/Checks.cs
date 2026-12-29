using System.Net;
using System.Security.Cryptography;
using System.Text;
namespace Forge;
public static class Checks
{
    class Fake:Winget
    {
        public int Invoked;
        public override Task<Job> Install(Job job,Package p){
            Invoked++;
            return Task.FromResult(job with{Status=p.Key==244?"failed":"verified"});
        }
    }
    sealed class RangeSource(byte[] body):HttpMessageHandler
    {
        public long? First;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken token){
            var start=req.Headers.Range?.Ranges.Single().From;
            First=start;
            var response=new HttpResponseMessage(start==null?HttpStatusCode.OK:HttpStatusCode.PartialContent){Content=new ByteArrayContent(body[(int)(start??0)..]),RequestMessage=req};
            if(start!=null)response.Content.Headers.ContentRange=new(start.Value,body.Length-1,body.Length);
            return Task.FromResult(response);
        }
    }
    public static async Task<string> Run(string folder,bool live){
        List<string> results=[];
        void Check(bool ok,string title){if(!ok)throw new Exception(title);results.Add(title);}
        Check(Integration.Resolve(["--install","Git","7zip.7zip","--yes"]).Count==2,"CLI resolution");
        Check(Data.Catalog.Length>=200&&Data.Catalog.DistinctBy(p=>p.Id).Count()==Data.Catalog.Length,"Unique catalog");
        Check(Data.Catalog.All(p=>Data.Https(p.Url)&&(p.Manual||Data.ValidId(p.Id))),"Safe catalog URL and ID");
        Check(Data.Catalog.Where(p=>!p.Manual).All(p=>p.Snapshot!=""&&p.Snapshot!="REVIEW"),"Dated version snapshot"); Check(Data.Sets.Length==10&&Data.Sets.SelectMany(x=>x).All(i=>Data.Catalog.Count(p=>p.Key==i)==1),"Collections");
        Check(!Data.ValidId("a.b --force")&&!Data.ValidId("-a.b")&&!Data.ValidId("a.b\n")&&!Data.Https("file:///test")&&!Data.Https("http://example.org"),"Reject invalid inputs");
        Check(Data.Import("[\"Git\",\"a.b --force\",\"WinRAR\",\"WSL + Ubuntu\"]").SequenceEqual(new[]{"Git.Git","RARLab.WinRAR","Canonical.Ubuntu.2404"}),"Import v1");
        Check(Data.Import("{\"Packages\":[\"Git.Git\",\"git.git\"]}").Length==1,"Import v2");
        using var db=new Store(":memory:");
        var fake=new Fake();
        var vm=new ForgeViewModel(db,fake);
        vm.State.Stars.Add("Git.Git");vm.State.Profiles["أدوات"]=["Git.Git"];vm.Save();
        Check(db.Load().Profiles["أدوات"][0]=="Git.Git"&&db.Load().Stars.Single()=="Git.Git","SQLite round trip");
        var plan=Data.Plan([vm.Get("Docker.DockerDesktop")!,vm.Get("Microsoft.WSL")!]);
        Check(plan.Select(p=>p.Key).SequenceEqual(new[]{244,39}),"Dependency order and deduplication");
        vm.State.Jobs=vm.Prepare(plan);
        await vm.Run();
        Check(fake.Invoked==1&&vm.State.Jobs[1].Status=="blocked","Dependency failure blocks child");
        vm.State.Jobs=[new("Git.Git","active"),new("Google.Chrome","active",Folder:folder)];
        vm.ResetInterrupted();
        Check(vm.State.Jobs[0].Status=="pending"&&vm.State.Jobs[1].Status=="waiting","Interrupted job recovery");
        var rows=Winget.ParseTable("Nom    ID    Version   Disponible  Source\r\n-------------------------------\r\nGit  Git.Git  2.49.0  2.51.0 winget\r\nMicrosoft Visual Studio Code Microsoft.VisualStudioCode 1.1.0 winget\r\nTool Foo.C… 1.1.0 winget");
        Check(rows.Count==2&&rows[0].Offer=="2.51.0"&&rows[1].Offer=="","Localized inventory table");
        Check(Winget.ParseTable("Name Id Version\n--------\n7-Zip 7zip.7zip 24.09",true).Single().Id=="7zip.7zip","Search table");
        Check(Winget.Verdict(0,"1","2",null)=="pending"&&Winget.Verdict(0,"1","2","1")=="pending"&&Winget.Verdict(0,"","2","2")=="verified"&&Winget.Verdict(3010,"","2","")=="reboot"&&Winget.Verdict(99,"","","")=="failed","Honest verdicts");
        var bytes=Encoding.UTF8.GetBytes("download-fixture");
        string hash=Convert.ToHexString(SHA256.HashData(bytes));
        var info=Winget.ParseInfo("Version : 1.2.3\nÉditeur : Ex\nLicence : MIT\nInstaller Url: https://example.org/test.zip\nInstaller SHA256: "+hash);
        Check(info.Publisher=="Ex"&&info.Version=="1.2.3"&&Offline.Eligible(info),"Localized details and download metadata");
        var temp=Path.Combine(folder,Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        var source=new RangeSource(bytes);
        using var http=new HttpClient(source);
        var package=vm.Get("Git.Git")!;
        var file=Path.Combine(temp,"Git.Git-"+hash[..16]+".zip");
        File.WriteAllBytes(file+".part",bytes[..3]);
        await Offline.Save(temp,package,info,new Progress<ProgressData>(),default,http);
        Check(File.ReadAllBytes(file).SequenceEqual(bytes)&&source.First==3,"Range resume and SHA-256");
        File.Delete(file);
        bool failed=false;
        try{await Offline.Save(temp,package,info with{Hash=new string('A',64)},new Progress<ProgressData>(),default,http);}
        catch(InvalidDataException){failed=true;}
        Check(failed&&!Directory.EnumerateFiles(temp).Any(),"Reject corrupt transfer");
        Directory.Delete(temp);
        if(live){
            var real=new Winget();
            var git=await real.Inspect(package,default,true);
            Check(git.Version!="","Live WinGet package details");
            var resultsOnline=await real.Search("Git.Git",default);
            Check(resultsOnline.Any(p=>p.Id=="Git.Git"),"Live WinGet search");
            var inventory=await real.Scan(default);
            Check(inventory.Count>0,"Live WinGet inventory");
            var list=await real.Invoke(default,"search","--query","");
            var found=Winget.ParseTable(list.Output,true).ToDictionary(r=>r.Id,StringComparer.OrdinalIgnoreCase);
            var report=new List<string>();
            foreach(var p in Data.Catalog.Where(p=>!p.Manual)){
                var match=found.GetValueOrDefault(p.Id);
                if(match==null){
                    var exact=await real.Invoke(default,"search","--id",p.Id,"--exact");
                    match=Winget.ParseTable(exact.Output,true).FirstOrDefault(x=>x.Id==p.Id);
                    if(match==null && exact.Ok){
                        var meta=await real.Inspect(p,default);
                        if(meta.Version!="")match=new(p.Id,p.Name,meta.Version,"");
                    }
                }
                report.Add(p.Id+"\t"+(match?.Version??"REVIEW"));
            }
            File.WriteAllLines(Path.Combine(folder,"audit.tsv"),report);
        }
        return string.Join(Environment.NewLine,results);
    }
}