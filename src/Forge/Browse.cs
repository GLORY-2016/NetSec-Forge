namespace Forge;
public partial class Shell
{
    Border Hero(){
        var canvas=new Canvas{Width=210,Height=132,ClipToBounds=true,FlowDirection=FlowDirection.LeftToRight};
        void Layer(string path,string color,double x,double y,double w,double h){
            var shape=Shape(path,color,w,h);Canvas.SetLeft(shape,x);Canvas.SetTop(shape,y);canvas.Children.Add(shape);
        }
        for(int i=0;i<11;i++)for(int j=0;j<6;j++)
            Layer("M0 0H2V2H0Z","#5276CC",7+i*19,12+j*21,2,2);
        string diamond="M0 32L62 0 124 32 62 64Z";
        for(int i=2;i>=0;i--){
            var y=12+20*i;
            Layer("M0 0L62 32 124 0V9L62 41 0 9Z",new[]{"#3A80DB","#3564CF","#284FB3"}[i],40,y+32,124,41);
            Layer(diamond,new[]{"#74D7F6","#4C87FC","#3C63DE"}[i],40,y,124,64);
        }
        Layer("M0 0L20 10 52 0 23 22Z","#16377D",76,34,52,22);
        Layer("M0 0H12V5H17V11H12V16H5V11H0V5H5V0Z","#B9EAFE",166,21,14,14);
        var intro=Stack(Txt(T("QUICK SETUP","تجهيز سريع","DÉMARRAGE RAPIDE"),11,"#A7D6FF",true),
          Gap(Txt(T("Set up your PC","جهّز حاسوبك","Préparez votre PC"),26,"#FFFFFF",true),0,4),
          Gap(Txt(T("Start with a collection or pick your own apps.","ابدأ بمجموعة جاهزة أو اختر برامجك بنفسك.","Choisissez une collection ou composez la vôtre."),14,"#D3E1FF",false,true),0,2,0,12),
          Row(Btn(T("Explore collections","استعرض المجموعات","Voir les collections"),()=>Go(6),true,null,null,32),Gap(Btn(T("Import profile","استيراد قائمة","Importer"),Import,false,Card,null,32),8)));
        var hero=Box(Pair(Gap(intro,22,15,2,16),canvas),"#18336D",0,15,false);
        hero.Background=new LinearGradientBrush(Color.FromRgb(26,46,92),Color.FromRgb(29,68,165),10);
        return hero;
    }
    string VersionLine(Package p){
        var v=vm.Latest(p);var l=vm.Local(p);
        
        if(l!=null)return l.Version+(l.Offer!=""?" → "+l.Offer:"  ·  "+Nav[3]);
        if(p.Manual&&v=="")return T("Manual setup","تثبيت يدوي","Manuel");
        if(v==""&&p.Snapshot!="")return T("Catalog","الكتالوج","Catalogue")+"  ·  "+p.Snapshot;
        if(v=="")return T("Version unknown","الإصدار غير معروف","Version inconnue");
        return T("Available","المتاح","Disponible")+"  "+v;
    }
    Border AppCard(Package p){
        bool chosen=vm.Selected.Contains(p.Id),star=S.Stars.Contains(p.Id);
        var title=Txt(p.Name,15,null,true);title.ToolTip=p.Name;title.FlowDirection=FlowDirection.LeftToRight;
        title.TextAlignment=Rtl?TextAlignment.Right:TextAlignment.Left;
        var version=Txt(VersionLine(p),12,vm.Local(p)!=null?Mint:Sub);labels[p.Id]=version;
        version.ToolTip=vm.Meta(p).Checked!=default?vm.Meta(p).Checked.ToString("g"):p.Snapshot==""?p.Id:"WinGet  ·  2026-12-29";
        var desc=Stack(title,Gap(version,0,4));
        var top=Pair(Gap(Logo(p),0,0,11),Pair(desc,Icon(star?"\uE735":"\uE734",()=>{
            if(star)S.Stars.Remove(p.Id);else S.Stars.Add(p.Id);vm.Save();ShowPage(false);
        },Nav[7],star?"#E9AF37":Sub)),true);
        string action=chosen?T("Added ✓","مضاف ✓","Ajouté ✓"):p.Manual?T("Website","الموقع","Site"):T("+ Add","إضافة +","+ Ajouter");
        var box=Box(new Border(),chosen?(dark?"#1B2C4F":"#EDF4FF"):Card,14);
        var add=Btn(action,()=>{
            if(p.Manual){Open(p.Url);return;}
            if(!vm.Selected.Add(p.Id))vm.Selected.Remove(p.Id);
            if(box.Parent is Panel host){var n=host.Children.IndexOf(box);host.Children.RemoveAt(n);host.Children.Insert(n,AppCard(p));}
            Bottom();
        },chosen,null,p.Id,31,12);
        toggles[p.Id]=add;
        var details=Btn(T("Details","التفاصيل","Détails"),()=>Details(p),false,chosen?(dark?"#1B2C4F":"#EDF4FF"):Card,p.Id,30,5);
        var line=Pair(Txt(Cats[p.Cat],12,Sub),Row(details,Gap(add,6)));
        box.Child=Stack(top,Gap(line,0,14));
        if(chosen)box.BorderBrush=B(Blue);
        return Gap(box,4,4,4,5);
    }
    public void Browse(){
        bool home=page==0&&query==""&&cat==0&&filter==0&&sort==0;
        if(home)Add(Gap(Hero(),4,0,4,14));
        IEnumerable<Package> rows=online??vm.Packages;
        rows=page switch{
            3=>rows.Where(p=>vm.Local(p)!=null),4=>rows.Where(p=>vm.Local(p)?.Offer.Length>0),
            7=>rows.Where(p=>S.Stars.Contains(p.Id)),1 when online==null=>rows.Where(p=>p.Key>0),_=>rows};
        if(online==null&&query!=""){
            var terms=query.Split(' ',StringSplitOptions.RemoveEmptyEntries);
            rows=rows.Where(p=>terms.All(q=>(p.Name+" "+p.Id+" "+p.Tags+" "+Cats[p.Cat]+" "+vm.Meta(p).Publisher).Contains(q,StringComparison.OrdinalIgnoreCase)));
        }
        if(cat!=0)rows=rows.Where(p=>p.Cat==cat-1);
        rows=filter switch{
            1=>rows.Where(p=>p.Kind=="open"),2=>rows.Where(p=>p.Kind=="free"||p.Kind=="open"),
            3=>rows.Where(p=>vm.Local(p)!=null),4=>rows.Where(p=>S.Scanned!=default&&vm.Local(p)==null),5=>rows.Where(p=>vm.Selected.Contains(p.Id)),
            6=>rows.Where(p=>vm.Local(p)?.Offer.Length>0),_=>rows};
        rows=sort switch{1=>rows.OrderBy(p=>p.Name),2=>rows.OrderBy(p=>vm.Meta(p).Publisher is ""?p.PublisherKey:vm.Meta(p).Publisher),3=>rows.OrderByDescending(p=>vm.Meta(p).Bytes),_=>rows};
        var all=rows.ToArray();
        var n=home?columns*3:limit;
        var visible=all.Take(n).ToList();
        if(page is 3 or 4){
            Heading(Nav[page]+"  ·  "+all.Length,Btn(T("Scan now","افحص الآن","Analyser"),()=>_=Scan(),true));
            InfoLine(S.Scanned==default?T("Scan to identify software managed by WinGet.","ابدأ الفحص لتحديد البرامج التي يتعرّف عليها WinGet.","Lancez une analyse WinGet."):T("Last scan","آخر فحص","Dernière analyse")+"   "+S.Scanned);
        }
        if(home){
            Heading(T("Popular essentials","برامج أساسية","Les essentiels"),Btn(T("View all","عرض الكل","Tout voir")+"  ·  "+Data.Catalog.Length,()=>Go(2),false,Inset));
        }else{
            if(page is not (3 or 4))Heading((query==""?Nav[page]:T("Results","النتائج","Résultats"))+"  ·  "+all.Length);
            var options=Row(Picker([T("All categories","كل الفئات","Catégories"),..Cats],cat,i=>{cat=i;ShowPage();}),
                Gap(Picker(T("Filters|Open source|Free options|Installed|Not detected|Selected|Has update","الفلاتر|مفتوح المصدر|خيارات مجانية|مثبّت|لم يُكتشف|المحدد|تحديث متاح","Filtres|Libre|Options gratuites|Installé|Non détecté|Sélection|Mise à jour").Split('|'),filter,i=>{filter=i;ShowPage();}),7),
                Gap(Picker(T("Sort|Name|Publisher|Known size","ترتيب|الاسم|الناشر|الحجم المعروف","Tri|Nom|Éditeur|Taille connue").Split('|'),sort,i=>{sort=i;ShowPage();}),7));
            Add(Gap(Pair(options,Btn(T("Select visible","تحديد المعروض","Sélection visible"),()=>{foreach(var p in visible.Where(p=>!p.Manual))vm.Selected.Add(p.Id);ShowPage(false);})),4,0,4,9));
        }
        if(visible.Count==0){InfoLine(T("No apps in this view.","لا توجد برامج هنا.","Aucune application ici."));return;}
        var grid=new UniformGrid{Columns=columns};foreach(var p in visible)grid.Children.Add(AppCard(p));Add(grid);
        if(all.Length>n&&!home)Add(Gap(Btn(T("Show more","عرض المزيد","Afficher plus"),()=>{limit+=24;ShowPage(false);}),4,12,4));
        if(!home&&page is 1 or 2)InfoLine(T("Size sorting uses inspected files. Check license terms on the publisher’s site.","ترتيب الحجم يعتمد على الملفات المفحوصة. راجع شروط الترخيص لدى الناشر.","Le tri utilise les tailles connues. Consultez la licence de l’éditeur."));
        if(IsLoaded&&!Testing) _=RefreshVisible(visible,current.Token);
    }
    public bool Testing;
    async Task RefreshVisible(List<Package> items,CancellationToken token){
        using var gate=new SemaphoreSlim(2);
        try{
            await Task.Delay(300,token);
            await Task.WhenAll(items.Where(p=>vm.Meta(p).Checked<DateTime.Now.AddHours(-12)).Take(36).Select(async p=>{
                await gate.WaitAsync(token);
                try{
                    if(!vm.Running&&(!p.Manual||p.Key is 283 or 284 or 285)){
                        await vm.Fetch(p,false,token);
                        if(!token.IsCancellationRequested&&labels.TryGetValue(p.Id,out var label))label.Text=VersionLine(p);
                    }
                }catch(Exception){}finally{gate.Release();}
            }));
        }catch(OperationCanceledException){}
    }
}
