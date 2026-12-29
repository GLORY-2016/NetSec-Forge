using Microsoft.Win32;
namespace Forge;
public partial class Shell
{
    Window Dialog(string title)=>new Window{Title=title,Owner=this,ShowInTaskbar=false,Width=Math.Min(610,ActualWidth),Height=Math.Min(650,ActualHeight),MinWidth=430,MinHeight=380,Background=B(Base),Foreground=B(TextColor),FlowDirection=FlowDirection,WindowStartupLocation=WindowStartupLocation.CenterOwner,FontFamily=FontFamily};
    void Details(Package p){
        var w=Dialog(p.Name);
        var body=Stack();
        using var token=new CancellationTokenSource();
        w.Closed+=(_,_)=>token.Cancel();
        w.Content=new ScrollViewer{Content=Gap(body,24,24,24,20),VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        void Draw(string note){
            body.Children.Clear();
            var d=vm.Meta(p);
            var source=p.Manual?T("Manual","يدوي","Manuel"):"WinGet";
            body.Children.Add(Pair(Gap(Logo(p,62),0,0,14),Stack(Txt(p.Name,22,null,true,true),Txt(source+"  ·  "+p.Id,13,Sub,false,true)),true));
            if(note!="")body.Children.Add(Gap(Txt(note,13,Warn,false,true),0,15));
            void Field(string label,string value){
                if(value=="")return;
                var text=Txt(value,14,null,true,true);text.FlowDirection=FlowDirection.LeftToRight;text.TextAlignment=Rtl?TextAlignment.Right:TextAlignment.Left;
                body.Children.Add(Gap(Pair(Gap(Txt(label,13,Sub),0,0,14),text,true),0,10));
            }
            string no=T("Unknown","غير معروف","Inconnu");
            string Val(string a)=>a==""?no:a;
            if(d.Description!="")body.Children.Add(Gap(Txt(d.Description,14,Sub,false,true),0,15));
            Field(T("Publisher","الناشر","Éditeur"),Val(d.Publisher));
            Field(T("Installed version","الإصدار المثبّت","Version installée"),vm.Local(p)?.Version??"—");
            Field(T("Latest in source","الأحدث في المصدر","Version disponible"),Val(vm.Latest(p)));
            if(vm.Latest(p)==""&&p.Snapshot!="")Field("WinGet · 2026-12-29",p.Snapshot);
            Field(T("License","الترخيص","Licence"),Val(d.License));
            Field(T("Download","حجم التنزيل","Taille"),d.Bytes>0?ProgressData.Size(d.Bytes):no);
            Field(T("Prerequisites","المتطلبات","Prérequis"),string.Join(", ",p.Needs.Append(d.Requirements).Where(v=>v!="")));
            Field(T("Versions","الإصدارات","Versions"),d.Versions);
            Field(T("Checked","آخر تحقق","Vérifié"),d.Checked==default?"":d.Checked.ToString("g"));
            Field("SHA-256",d.Hash);
            if(p.Manual)body.Children.Add(Gap(Txt(T("Manual setup. Check the publisher’s requirements, account and license before proceeding.","تثبيت يدوي. راجع المتطلبات والحساب والترخيص قبل المتابعة.","Installation manuelle. Vérifiez les prérequis et la licence."),14,Warn,false,true),0,15));
            var url=p.Url!=""?p.Url:d.Link;
            if(Data.Https(url))body.Children.Add(Gap(Btn(new Uri(url).Host+"  ↗",()=>Open(url)),0,18));
            if(!p.Manual){
                body.Children.Add(Gap(Btn(vm.Selected.Contains(p.Id)?T("Remove from selection","إلغاء التحديد","Retirer"):T("Add to selection","إضافة إلى القائمة","Ajouter"),()=>{
                    if(!vm.Selected.Add(p.Id))vm.Selected.Remove(p.Id);w.Close();
                },true),0,10));
            }
        }
        Draw(T("Reading source…","جارٍ قراءة المصدر…","Lecture de la source…"));
        w.Loaded+=async(_,_)=>{
            try{await vm.Fetch(p,true,token.Token);if(w.IsVisible)Draw("");}
            catch(Exception e){if(w.IsVisible)Draw(Failed(e));}
        };
        w.ShowDialog();ShowPage(false);
    }
    void Export(bool inventory){
        string[] ids=inventory?S.Inventory.Select(i=>i.Id).ToArray():vm.Selected.ToArray();
        if(ids.Length==0){Say(T("Scan first.","ابدأ بالفحص.","Lancez une analyse."));return;}
        var dlg=new SaveFileDialog{Filter="Forge JSON|*.json",FileName=inventory?"my-pc.json":"my-apps.json"};
        if(dlg.ShowDialog(this)!=true)return;
        try{
            File.WriteAllText(dlg.FileName,JsonSerializer.Serialize(new{Version=2,Packages=ids},new JsonSerializerOptions{WriteIndented=true}));
            S.Profiles[Path.GetFileNameWithoutExtension(dlg.FileName)]=ids;vm.Save();Say(dlg.FileName);if(page==6)ShowPage();
        }catch(Exception e){Say(e.Message);}
    }
    void Import(){
        var dlg=new OpenFileDialog{Filter="Forge JSON|*.json"};
        if(dlg.ShowDialog(this)!=true)return;
        try{
            if(new FileInfo(dlg.FileName).Length>1024*1024)throw new InvalidDataException("Limit 1 MB");
            var ids=Data.Import(File.ReadAllText(dlg.FileName));
            if(ids.Length==0)throw new InvalidDataException("No compatible package IDs");
            S.Profiles[Path.GetFileNameWithoutExtension(dlg.FileName)]=ids;vm.Save();Choose(ids);
        }catch(Exception e){Say(e.Message);}
    }
    void Choose(IEnumerable<string> ids){
        vm.Selected.Clear();
        foreach(var id in ids){
            var p=vm.Remember(id,id);
            if(!p.Manual)vm.Selected.Add(p.Id);
        }
        Go(2);filter=5;ShowPage();
        Say(T("Review the selected apps. Manual downloads stay on the Collections page.","راجع البرامج المحددة. تبقى التنزيلات اليدوية في صفحة المجموعات.","Vérifiez la sélection. Les téléchargements manuels restent dans Collections."));
    }
    void Collections(){
        Heading(Nav[6],Row(Btn(T("Import","استيراد","Importer"),Import),Gap(Btn(T("Back up installed","حفظ برامج الجهاز","Exporter les applis"),()=>Export(true)),8)));
        InfoLine(T("Pick a set to replace your selection. Links open manual downloads. Backups contain IDs only. Scan Installed first.","اختر مجموعة لاستبدال اختياراتك. الروابط للتنزيل اليدوي. النسخة الاحتياطية تحفظ معرّفات البرامج فقط بعد الفحص.","Une collection remplace la sélection. Les sauvegardes contiennent les identifiants détectés après analyse."));
        void Pack(string name,IEnumerable<Package> pack){
            var items=pack.ToArray();
            var header=Pair(Txt(name+"   ·   "+items.Length,17,null,true),Btn(T("Choose","اختيار","Choisir"),()=>Choose(items.Select(p=>p.Id)),true,null,null,32));
            var panel=Stack(header,Gap(Txt(string.Join("   ·   ",items.Where(p=>!p.Manual).Select(p=>p.Name)),14,Sub,false,true),0,8));
            var buttons=new WrapPanel();
            foreach(var p in items.Where(p=>p.Manual))buttons.Children.Add(Gap(Btn(p.Name+"  ↗",()=>Details(p)),0,10,8));
            panel.Children.Add(buttons);Add(Gap(Box(panel),3,0,4,10));
        }
        foreach(var item in S.Profiles)Pack(item.Key,item.Value.Select(id=>vm.Remember(id,id)));
        for(int i=0;i<Data.Sets.Length;i++)Pack(Packs[i],Data.Sets[i].Select(key=>Data.Catalog.Single(p=>p.Key==key)));
    }
    void Settings(){
        Heading(Nav[9]);
        void Setting(string label,UIElement control)=>Add(Gap(Box(Pair(Txt(label,14,null,true,true),control)),3,0,4,9));
        Setting(T("Appearance","المظهر","Apparence"),Picker(T("Dark|Light|System","داكن|فاتح|النظام","Sombre|Clair|Système").Split('|'),S.Theme,i=>{S.Theme=i;vm.Save();Build();}));
        Setting(T("Parallel offline downloads","التنزيلات المتزامنة لملفات التثبيت","Téléchargements parallèles"),Picker(["1","2","3","4"],S.Parallel-1,i=>{S.Parallel=i+1;vm.Save();ShowPage();}));
        Setting(T("Fetch missing icons from publisher sites","جلب الشعارات الناقصة من مواقع الناشرين","Charger les icônes des éditeurs"),Picker(T("Off|On","معطّل|مفعّل","Non|Oui").Split('|'),S.WebsiteIcons?1:0,i=>{S.WebsiteIcons=i==1;vm.Save();ShowPage();}));
        Setting(T("Export scanned software list","تصدير قائمة البرامج المفحوصة","Exporter la liste détectée"),Btn("JSON",()=>Export(true)));
        Setting(T("App Installer for WinGet","مثبّت تطبيقات Windows","App Installer"),Btn("Microsoft Store  ↗",()=>Open("https://apps.microsoft.com/detail/9nblggh4nns1")));
        Setting(T("Check catalog and release","فحص المكتبة وإصدار البرنامج","Catalogue et version"),Btn("GitHub  ↻",()=>_=Sync()));
        Setting("NetSec Forge  2.0.0-preview.1",Btn(T("Releases","الإصدارات","Versions")+"  ↗",()=>Open("https://github.com/GLORY-2016/NetSec-Forge/releases")));
        InfoLine(T("The catalog uses WinGet and GitHub. Details may contact the installer host for size. Library, versions and history stay on this PC. Installers can request administrator rights.","تستخدم المكتبة WinGet وGitHub وقد تتصل بخادم المثبّت لمعرفة الحجم. تُحفظ الإصدارات والسجل محليًا. قد تطلب برامج التثبيت صلاحيات المسؤول.","Le catalogue utilise WinGet et GitHub. Les détails peuvent demander la taille au serveur. Historique et versions sont locaux. Une élévation peut être demandée."));
        InfoLine("Simple Icons  ·  CC0-1.0  ·  © respective trademark owners");
    }
    void History(){
        Heading(Nav[8]);
        if(S.History.Count==0)InfoLine(T("No operations yet.","لم تُنفّذ أي عملية بعد.","Aucune opération."));
        foreach(var entry in S.History)Add(Gap(Box(Stack(Pair(Txt(entry.Label,14,null,true),Txt(Status(entry.State),13,Blue)),Gap(Txt(entry.Time.ToString("g")+"   "+entry.Note,13,Sub,false,true),0,6))),3,0,4,8));
    }
}
