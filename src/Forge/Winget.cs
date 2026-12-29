using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Text.Json;
namespace Forge;

public record Result(int Code,string Output){
    public bool Ok=>Code==0;
    public string Last=>string.Join(" ",Output.Split(['\n','\r'],StringSplitOptions.RemoveEmptyEntries).TakeLast(2)).Trim() is string s && s.Length>0 ? s[..Math.Min(s.Length,330)]:$"0x{Code:X8}";
}
public class Winget
{
    static readonly string PathToExe=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),@"AppData\Local\Microsoft\WindowsApps\winget.exe");
    public static readonly HttpClient Http=CreateHttp();
    static HttpClient CreateHttp(){
        var http=new HttpClient(new HttpClientHandler{UseCookies=false,MaxAutomaticRedirections=6}){Timeout=TimeSpan.FromSeconds(60)};
        http.DefaultRequestHeaders.UserAgent.ParseAdd("NetSecForge/2.0");
        return http;
    }
    public virtual async Task<Result> Invoke(CancellationToken token,params string[] args)
    {
        var write=args[0] is "install" or "upgrade";
        var start=new ProcessStartInfo(PathToExe){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
        foreach(var arg in args.Concat(new[]{"--source","winget","--disable-interactivity"}))start.ArgumentList.Add(arg);
        using var proc=new Process{StartInfo=start};
        token.ThrowIfCancellationRequested();
        proc.Start();
        var output=proc.StandardOutput.ReadToEndAsync();
        var error=proc.StandardError.ReadToEndAsync();
        using var readTimeout=CancellationTokenSource.CreateLinkedTokenSource(token);
        if(!write)readTimeout.CancelAfter(TimeSpan.FromSeconds(50));
        try{await proc.WaitForExitAsync(write?CancellationToken.None:readTimeout.Token);}
        catch(OperationCanceledException){
            if(!proc.HasExited&&!write)proc.Kill();
            token.ThrowIfCancellationRequested();
            throw new TimeoutException("WinGet timeout");
        }
        return new(proc.ExitCode,Regex.Replace((await output)+"\n"+(await error),@"\x1b\[[0-9;?]*[A-Za-z]",""));
    }
    public static List<Installed> ParseTable(string raw,bool search=false)
    {
        var lines=raw.Replace('\r','\n').Split('\n',StringSplitOptions.RemoveEmptyEntries);
        List<Installed> rows=[];
        bool inside=false;
        foreach(var line in lines){
            if(Regex.IsMatch(line,@"^\s*-{5,}\s*$")){inside=true;continue;}
            if(!inside)continue;
            // Use identifier and version tokens instead of localized headers or fixed character widths.
            var cells=Regex.Split(line.Trim(),@"\s+");
            for(int i=1;i<cells.Length-1;i++){
                if(!Data.ValidId(cells[i])||!char.IsLetter(cells[i][0])&&!cells[i].Any(char.IsLetter))continue;
                if(cells[i+1].Contains('…')||cells[i+1].StartsWith("["))continue;
                if(i+2<cells.Length && Data.ValidId(cells[i+1])&&cells[i+1].Any(char.IsLetter)&&char.IsDigit(cells[i+2][0]))continue;
                var version=cells[i+1];
                var offer=!search && cells.Length>i+2 && !cells[i+2].Equals("winget",StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(cells[i+2],@"^[vV]?\d") && !cells[i+2].Contains('…') ? cells[i+2]:"";
                rows.Add(new(cells[i],string.Join(' ',cells.Take(i)),version,offer));
                break;
            }
        }
        return rows.DistinctBy(p=>p.Id,StringComparer.OrdinalIgnoreCase).ToList();
    }
    public async Task<List<Installed>> Scan(CancellationToken t,string? id=null){
        var r=id==null?await Invoke(t,"list"):await Invoke(t,"list","--id",id,"--exact");
        if(!r.Ok)throw new IOException(r.Last);
        var rows=ParseTable(r.Output);
        if(rows.Count==0 && id==null)throw new IOException("WinGet · no identifiable packages");
        return rows;
    }
    public async Task<List<Installed>> Search(string term,CancellationToken t){
        if(term.Trim().Length is <2 or >100 || term.TrimStart().StartsWith('-'))return [];
        var r=await Invoke(t,"search","--query",term,"--count","80");
        if(!r.Ok)throw new IOException(r.Last);
        return ParseTable(r.Output,true);
    }
    public static Info ParseInfo(string raw){
        string Get(string fields)=>Regex.Match(raw,@"(?im)^[ \t]*(?:"+fields+@")[ \t]*[:：][ \t]*([^\r\n]+)").Groups[1].Value.Trim();
        var hash=Regex.Match(raw,@"(?im)^[^\r\n]*?SHA[- ]?256[ \t]*:[ \t]*([a-f0-9]{64})\b").Groups[1].Value;
        var installer=Get(@"Installer Url|URL du programme d.installation|URL de l.installateur|عنوان URL للمثبت|Installer-URL");
        var version=Get(@"Version|الإصدار|Versión|Versione|Versão|Версия");
        return new(version,Get(@"Publisher|Éditeur|الناشر|Editor"),Get(@"License|Licence|الترخيص|Licencia"),
            Get(@"Description|الوصف|Descripción"),Get(@"Homepage|Home Page|Page d.accueil|الصفحة الرئيسية|Página principal"),
            installer,hash,Requirements:Get(@"Dependencies|Dépendances|التبعيات"),Checked:DateTime.Now);
    }
    public async Task<Info> Inspect(Package p,CancellationToken t,bool full=false){
        if(p.Manual){
            var repo=p.Key switch {283=>"GNS3/gns3-gui",284=>"NationalSecurityAgency/ghidra",285=>"Raphire/Win11Debloat",_=>""};
            if(repo=="")return new();
            using var json=JsonDocument.Parse(await Http.GetStringAsync("https://api.github.com/repos/"+repo+"/releases/latest",t));
            return new(json.RootElement.GetProperty("tag_name").GetString()??"",repo.Split('/')[0],Link:p.Url,Checked:DateTime.Now);
        }
        if(!Data.ValidId(p.Id))throw new InvalidDataException();
        var result=await Invoke(t,"show","--id",p.Id,"--exact");
        if(!result.Ok)throw new IOException(result.Last);
        var info=ParseInfo(result.Output);
        if(info.Version==""){
            var sr=await Invoke(t,"search","--id",p.Id,"--exact");
            info=info with{Version=ParseTable(sr.Output,true).FirstOrDefault(r=>r.Id==p.Id)?.Version??""};
        }
        if(full){
            var vr=await Invoke(t,"show","--id",p.Id,"--exact","--versions");
            if(vr.Ok)info=info with{Versions=string.Join("   ·   ",vr.Output.Split(['\n','\r'],StringSplitOptions.RemoveEmptyEntries).SkipWhile(l=>!l.Trim().StartsWith("---")).Skip(1).Take(10))};
            if(Data.Https(info.Installer)){
                try{
                    using var req=new HttpRequestMessage(HttpMethod.Head,info.Installer);
                    using var response=await Http.SendAsync(req,HttpCompletionOption.ResponseHeadersRead,t);
                    if(response.IsSuccessStatusCode)info=info with{Bytes=response.Content.Headers.ContentLength??0};
                }catch(Exception)when(!t.IsCancellationRequested){}
            }
        }
        return info;
    }
    public static string Verdict(int code,string before,string target,string? observed){
        if(code==3010||code==1641||unchecked((uint)code) is 0x8A150109 or 0x8A15010B)return "reboot";
        if(unchecked((uint)code)==0x8A15010A)return "restartRetry";
        if(code!=0)return "failed";
        if(string.IsNullOrWhiteSpace(observed)||target==""||!string.Equals(target,observed,StringComparison.OrdinalIgnoreCase))return "pending";
        return "verified";
    }
    public virtual async Task<Job> Install(Job job,Package p){
        if(p.Manual||!Data.ValidId(p.Id)||job.Id!=p.Id)throw new InvalidDataException();
        var current=await Inspect(p,default);
        if(string.IsNullOrWhiteSpace(current.Version)||current.Version.StartsWith('-'))return job with{Status="failed",Note="WinGet · version unavailable"};
        if(job.Target!=""&&current.Version!=job.Target)return job with{Status="changed",Note=job.Target+" → "+current.Version};
        if(job.Before==current.Version)return job with{Status="pending",Note="WinGet · "+current.Version};
        string[] mode=job.Before==""?["install","--no-upgrade"]:["upgrade"];
        string[] args=[..mode,"--id",p.Id,"--exact","--version",current.Version,"--silent","--accept-package-agreements","--accept-source-agreements"];
        var res=await Invoke(default,args);
        if(unchecked((uint)res.Code)==0x8A150008){
            await Task.Delay(2500);
            res=await Invoke(default,args);
        }
        string? observed=null;
        if(res.Ok)for(int i=0;i<2 && observed!=current.Version;i++){
            try{observed=(await Scan(default,p.Id)).FirstOrDefault(x=>x.Id.Equals(p.Id,StringComparison.OrdinalIgnoreCase))?.Version;}catch{}
            if(i==0&&observed!=current.Version)await Task.Delay(1200);
        }
        var status=Verdict(res.Code,job.Before,current.Version,observed);
        return job with{Status=status,Target=current.Version,Note=status=="verified"?current.Version:status=="pending"? $"{observed??"?"} / {current.Version}":res.Last};
    }
}
