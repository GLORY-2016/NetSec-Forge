using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Forge;

public record ProgressData(long Done,long Total,double Rate){
    public static string Size(double n)=>n<1024*1024?$"{n/1024:0.#} KB":$"{n/(1024*1024):0.#} MB";
    public override string ToString()=>Size(Done)+(Total>0?" / "+Size(Total):"")+"    "+Size(Rate)+"/s"+(Total>Done&&Rate>0?"    ~"+TimeSpan.FromSeconds(Math.Min(86400,(Total-Done)/Rate)).ToString(@"hh\:mm\:ss"):"");
}
public static class Offline
{
    public static bool Eligible(Info d)=>Data.Https(d.Installer)&&Regex.IsMatch(d.Hash,@"\A[\da-fA-F]{64}\z")&&
        new[]{".msi",".exe",".msix",".msixbundle",".zip"}.Contains(Path.GetExtension(new Uri(d.Installer).AbsolutePath).ToLowerInvariant());
    public static async Task<string> Save(string folder,Package p,Info d,IProgress<ProgressData> progress,CancellationToken token,HttpClient? http=null){
        if(!Eligible(d)||!Data.ValidId(p.Id))throw new InvalidDataException("WinGet · HTTPS + SHA-256");
        var url=new Uri(d.Installer);
        var file=Path.Combine(folder,p.Id+"-"+d.Hash[..16]+Path.GetExtension(url.AbsolutePath));
        var part=file+".part";
        Directory.CreateDirectory(folder);
        for(int attempt=0;;attempt++){
            try{
                var start=File.Exists(part)?new FileInfo(part).Length:0;
                if(File.Exists(part)&&(File.GetAttributes(part)&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("Reparse point");
                using var req=new HttpRequestMessage(HttpMethod.Get,url);
                if(start>0)req.Headers.Range=new RangeHeaderValue(start,null);
                using var r=await (http??Winget.Http).SendAsync(req,HttpCompletionOption.ResponseHeadersRead,token);
                if(r.RequestMessage?.RequestUri?.Scheme!="https")throw new InvalidDataException("HTTPS required");
                if(r.StatusCode==HttpStatusCode.RequestedRangeNotSatisfiable&&start>0){
                    if(r.Content.Headers.ContentRange?.Length==start)break;
                    using(var empty=File.Create(part)){}
                    throw new IOException("Range");
                }
                r.EnsureSuccessStatusCode();
                if(r.StatusCode!=HttpStatusCode.PartialContent)start=0;
                else if(r.Content.Headers.ContentRange?.From!=start)throw new InvalidDataException("Content-Range");
                var total=r.Content.Headers.ContentRange?.Length??(r.Content.Headers.ContentLength+start)??0;
                await using var src=await r.Content.ReadAsStreamAsync(token);
                await using var dest=new FileStream(part,start==0?FileMode.Create:FileMode.Append,FileAccess.Write,FileShare.None,81920,true);
                var clock=Stopwatch.StartNew();
                long done=start,stamp=0;
                var buf=new byte[81920];
                using var idle=CancellationTokenSource.CreateLinkedTokenSource(token);
                while(true){
                    idle.CancelAfter(TimeSpan.FromSeconds(45));
                    var count=await src.ReadAsync(buf,idle.Token);
                    if(count==0)break;
                    await dest.WriteAsync(buf.AsMemory(0,count),token);
                    done+=count;
                    if(clock.ElapsedMilliseconds-stamp>300){
                        stamp=clock.ElapsedMilliseconds;
                        progress.Report(new(done,total,(done-start)/clock.Elapsed.TotalSeconds));
                    }
                }
                if(total>0&&total!=done)throw new IOException("Incomplete");
                break;
            }
            catch(Exception e)when(!token.IsCancellationRequested && attempt<2 && e is HttpRequestException or IOException or TaskCanceledException){
                await Task.Delay(1000*(attempt+1),token);
            }
        }
        string digest;
        await using(var input=File.OpenRead(part))digest=Convert.ToHexString(await SHA256.HashDataAsync(input,token));
        if(!digest.Equals(d.Hash,StringComparison.OrdinalIgnoreCase)){
            File.Delete(part);
            throw new InvalidDataException("SHA-256 mismatch");
        }
        // ZIP has no Authenticode provider. Keep the real extension for MSI and MSIX providers.
        uint signature=0x800B0100;
        if(!file.EndsWith(".zip",StringComparison.OrdinalIgnoreCase)){
            var staging=Path.Combine(folder,Guid.NewGuid().ToString("N")+Path.GetExtension(file));
            File.Move(part,staging);
            try{
                signature=await Task.Run(()=>Signature.Check(staging),token);
                if(signature!=0&&signature!=0x800B0100)throw new InvalidDataException($"Authenticode 0x{signature:X}");
                File.Move(staging,file,true);
            }finally{if(File.Exists(staging))File.Delete(staging);}
        }else File.Move(part,file,true);
        return Path.GetFileName(file)+"  ·  SHA-256 ✓"+(signature==0?"  ·  Authenticode ✓":"");
    }
    static class Signature
    {
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        struct FileData{public uint Size;[MarshalAs(UnmanagedType.LPWStr)]public string Path;public IntPtr Handle,Subject;}
        [StructLayout(LayoutKind.Sequential)]
        struct Trust{public uint Size;public IntPtr Policy,Sip;public uint Ui,Revocation,Choice;public IntPtr File;public uint Action;public IntPtr State,URL;public uint Flags,Context;public IntPtr Settings;}
        [DllImport("wintrust.dll",ExactSpelling=true)]static extern uint WinVerifyTrust(IntPtr hwnd,ref Guid action,ref Trust data);
        public static uint Check(string file){
            var action=new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
            var f=new FileData{Size=(uint)Marshal.SizeOf<FileData>(),Path=file};
            var ptr=Marshal.AllocHGlobal((int)f.Size);
            Marshal.StructureToPtr(f,ptr,false);
            try{
                var trust=new Trust{Size=(uint)Marshal.SizeOf<Trust>(),Ui=2,Choice=1,File=ptr,Flags=0x1000};
                return WinVerifyTrust(new IntPtr(-1),ref action,ref trust);
            }finally{Marshal.DestroyStructure<FileData>(ptr);Marshal.FreeHGlobal(ptr);}
        }
    }
}
