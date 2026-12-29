global using System.IO;
global using System.Net.Http;
global using System.Windows;
global using System.Windows.Controls;
global using System.Windows.Media;
global using System.Windows.Input;
global using System.Windows.Media.Imaging;
global using System.Text.Json;
global using System.Diagnostics;
global using System.Windows.Controls.Primitives;


namespace Forge;

static class Program
{
    internal static string Folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"NetSecForge");
    [STAThread] static int Main(string[] args){
        bool check=args.Length>=1&&args[0]=="--test";
        try{
            var app=new Application{ShutdownMode=ShutdownMode.OnMainWindowClose};
            if(check)return Tests.Run(app,args);
            using var mutex=new Mutex(true,@"Local\NetSecForge2",out bool owner);
            if(!owner){MessageBox.Show("NetSec Forge · Already open");return 1;}
            Directory.CreateDirectory(Folder);
            using var db=new Store(Path.Combine(Folder,"library.db"));
            var vm=new ForgeViewModel(db,new Winget());
            vm.ResetInterrupted();
            var selected=args.Length>0&&args[0] is "--install" or "-i"?Integration.Resolve(args):null;
            if(selected!=null&&args.Contains("--yes"))return Integration.InstallSilent(vm,selected);
            var win=new Shell(vm);
            if(selected!=null)win.Preselect(selected);
            app.MainWindow=win;
            return app.Run(win);
        }catch(Exception e){
            if(args.Contains("--yes"))return 3;
            if(check){File.WriteAllText("test-error.txt",e.ToString());return 1;}
            MessageBox.Show(e.Message,"NetSec Forge",MessageBoxButton.OK,MessageBoxImage.Error);
            return 1;
        }
    }
}

public partial class Shell:Window
{
    readonly ForgeViewModel vm;
    LibraryState S=>vm.State;
    string T(string en,string ar,string fr)=>S.Language switch{"ar"=>ar,"fr"=>fr,_=>en};
    bool Rtl=>S.Language=="ar";
    string[] Nav=>T("Home|Discover|Library|Installed|Updates|Downloads|Collections|Favorites|History|Settings","الرئيسية|استكشاف|المكتبة|البرامج المثبّتة|التحديثات|التنزيلات|المجموعات|المفضلة|السجل|الإعدادات","Accueil|Découvrir|Catalogue|Installés|Mises à jour|Téléchargements|Collections|Favoris|Historique|Paramètres").Split('|');
    string[] Cats=>T("Essentials|Browsers|Development|Networking|Security|Office & PDF|Communication|Media|Design|Gaming|System|Cloud|Remote access|Virtualization|Runtimes|WinGet","الأساسيات|المتصفحات|البرمجة|الشبكات|الأمان|المكتب والمستندات|التواصل|الوسائط|التصميم|الألعاب|النظام|السحابة|الوصول عن بعد|المحاكاة الافتراضية|بيئات التشغيل|WinGet","Essentiels|Navigateurs|Développement|Réseaux|Sécurité|Bureautique|Communication|Multimédia|Création|Jeux|Système|Cloud|Accès distant|Virtualisation|Environnements|WinGet").Split('|');
    string[] Packs=>T("Essential PC|Student|Developer|Network engineer|Security student|Gaming|Content creator|Office|Lightweight PC|IT technician","حاسوب يومي|طالب|مطوّر برمجيات|مهندس شبكات|طالب أمن معلومات|ألعاب|صناعة المحتوى|أعمال مكتبية|حاسوب خفيف|تقني صيانة","Essentiels|Étudiant|Développeur|Ingénieur réseau|Étudiant en sécurité|Jeux|Créateur|Bureau|PC léger|Technicien").Split('|');
    string Status(string s)=>s switch{
        "waiting"=>T("Queued","في الانتظار","En attente"),"active"=>T("In progress","جارٍ التنفيذ","En cours"),
        "pending"=>T("Not verified","لم يتم التحقق","Non vérifié"),"verified"=>T("Verified","تم التحقق","Vérifié"),
        "blocked"=>T("Needs prerequisite","متطلب غير مؤكد","Prérequis manquant"),"changed"=>T("Version changed","تغيّر الإصدار","Version modifiée"),
        "restartRetry"=>T("Restart and retry","أعد التشغيل ثم حاول مجددًا","Redémarrer et réessayer"),"reboot"=>T("Restart required","أعد تشغيل الجهاز","Redémarrage requis"),"failed"=>T("Failed","فشل","Échec"),
        "saved"=>T("File saved","حُفظ الملف","Fichier enregistré"),_=>s};
    const string Glyphs="\uE80F\uE774\uE8F1\uE7F4\uE895\uE896\uE8B7\uE734\uE81C\uE713";
    static SolidColorBrush B(string s){var b=new SolidColorBrush((Color)ColorConverter.ConvertFromString(s));b.Freeze();return b;}
    bool dark;
    string TextColor=>dark?"#F2F5FF":"#14223B";
    string Sub=>dark?"#A1AFC7":"#56647B";
    string Base=>dark?"#0D111B":"#F3F6FB";
    string Side=>dark?"#111725":"#FFFFFF";
    string Card=>dark?"#171F2F":"#FFFFFF";
    string Inset=>dark?"#232E43":"#E9EFF8";
    string Line=>dark?"#293449":"#DCE4F0";
    string Blue=>dark?"#92B4FF":"#2257CD";
    string Mint=>dark?"#54DEBF":"#007959";
    string Warn=>dark?"#FFC681":"#975400";
    string Fill=>"#355FEE";
    TextBlock Txt(string s,double size=14,string? color=null,bool bold=false,bool wrap=false){
        return new TextBlock{Text=s,FontSize=size,Foreground=B(color??TextColor),FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,VerticalAlignment=VerticalAlignment.Center,TextWrapping=wrap?TextWrapping.Wrap:TextWrapping.NoWrap,TextTrimming=TextTrimming.CharacterEllipsis};
    }
    TextBlock Glyph(string g,int size=16,string? col=null){
        var t=Txt(g,size,col);
        t.FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");t.FlowDirection=FlowDirection.LeftToRight;return t;
    }
    static StackPanel Stack(params UIElement[] children){
        var p=new StackPanel();foreach(var c in children)p.Children.Add(c);return p;
    }
    static StackPanel Row(params UIElement[] children){
        var p=Stack(children);p.Orientation=Orientation.Horizontal;p.VerticalAlignment=VerticalAlignment.Center;return p;
    }
    static TSpace Gap<TSpace>(TSpace el,double x=0,double y=0,double r=0,double b=0)where TSpace:FrameworkElement{el.Margin=new Thickness(x,y,r,b);return el;}
    static Grid Pair(UIElement main,UIElement end,bool first=false){
        var p=new Grid();
        p.ColumnDefinitions.Add(new(){Width=first?GridLength.Auto:new GridLength(1,GridUnitType.Star)});
        p.ColumnDefinitions.Add(new(){Width=!first?GridLength.Auto:new GridLength(1,GridUnitType.Star)});
        Grid.SetColumn(end,1);p.Children.Add(main);p.Children.Add(end);return p;
    }
    Border Box(UIElement child,string? bg=null,double pad=14,double radius=12,bool border=true){
        return new Border{Child=child,Background=B(bg??Card),CornerRadius=new(radius),Padding=new(pad),BorderBrush=B(Line),BorderThickness=new(border?1:0)};
    }
    Button Btn(object content,Action click,bool primary=false,string? bg=null,string? tip=null,int h=36,int pad=13){
        var button=new Button{Content=content,Background=B(primary?Fill:bg??Inset),Foreground=B(primary?"#FFFFFF":TextColor),Height=h,Padding=new Thickness(pad,0,pad,0),Cursor=Cursors.Hand,BorderThickness=new(0),FontSize=13,FontWeight=FontWeights.SemiBold,ToolTip=tip};
        var frame=new FrameworkElementFactory(typeof(Border));
        frame.SetValue(Border.CornerRadiusProperty,new CornerRadius(8));
        frame.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(Control.BackgroundProperty));
        frame.SetValue(Border.PaddingProperty,new TemplateBindingExtension(Control.PaddingProperty));
        var presenter=new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(VerticalAlignmentProperty,VerticalAlignment.Center);
        presenter.SetValue(HorizontalAlignmentProperty,new TemplateBindingExtension(Control.HorizontalContentAlignmentProperty));
        frame.AppendChild(presenter);
        button.Template=new ControlTemplate(typeof(Button)){VisualTree=frame};
        button.MouseEnter+=(_,_)=>button.Background=B(primary?"#5074F5":dark?"#334463":"#D9E5FE");
        button.MouseLeave+=(_,_)=>button.Background=B(primary?Fill:bg??Inset);
        button.Click+=(_,_)=>click();
        if(tip!=null)System.Windows.Automation.AutomationProperties.SetName(button,tip);
        return button;
    }
    new Button Icon(string g,Action click,string tip,string? color=null,string? bg=null)=>Btn(Glyph(g,16,color??Sub),click,false,bg??Card,tip,32,8);
    Button Picker(string[] labels,int index,Action<int> select,string? tip=null){
        var popup=new ContextMenu{Background=B(Card),Foreground=B(TextColor),BorderBrush=B(Line),MaxHeight=420,FlowDirection=FlowDirection};
        var button=Btn(Row(Txt(labels[index],13),Gap(Glyph("\uE70D",11,Sub),12)),()=>{popup.IsOpen=true;},false,Inset,tip);
        popup.PlacementTarget=button;popup.Placement=PlacementMode.Bottom;
        for(int i=0;i<labels.Length;i++){
            int k=i;var mi=new MenuItem{Header=labels[i],IsChecked=i==index,Padding=new(8,6,8,6),Foreground=B(TextColor),Background=B(Card)};
            mi.Click+=(_,_)=>select(k);popup.Items.Add(mi);
        }
        return button;
    }
    static System.Windows.Shapes.Path Shape(string d,string color,double w,double h){
        return new(){Data=Geometry.Parse(d),Stretch=Stretch.Uniform,Width=w,Height=h,Fill=B(color),FlowDirection=FlowDirection.LeftToRight,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
    }
    Border Logo(Package p,int size=44){
        string c=p.Color.Length==6?"#"+p.Color:"#6A95EF";
        var rgb=B(c).Color;
        string bg=dark?"#253149":"#EDF2FC";
        if(rgb.R+rgb.G+rgb.B<160 && dark)bg="#E9EFF9";
        else if(rgb.R+rgb.G+rgb.B>620&&!dark)bg="#1A2B44";
        UIElement visual;
        try{
            if(Data.Marks.TryGetValue(p.Icon,out string? d)){
                if(c=="#007ACC"||c=="#175DDC"||c=="#1679A7")c=dark?"#52AFFF":c;
                visual=Shape(d,c,size*.62,size*.62);
            }else{
                var label=Txt(p.Name[..Math.Min(2,p.Name.Length)].ToUpperInvariant(),size*.35,Blue,true);
                label.HorizontalAlignment=HorizontalAlignment.Center;visual=label;
            }
        }catch{visual=Glyph("\uECAA",20,Blue);}
        var badge=Box(visual,bg,0,size*.25,false);badge.Width=size;badge.Height=size;badge.FlowDirection=FlowDirection.LeftToRight;
        if(p.Icon==""&&S.WebsiteIcons&&Data.Https(p.Url))_=LoadIcon(p,badge);
        return badge;
    }
    static readonly SemaphoreSlim requests=new(3);
    static async Task LoadIcon(Package p,Border badge){
        await requests.WaitAsync();
        try{
            string folder=Path.Combine(Program.Folder,"icons");Directory.CreateDirectory(folder);
            var path=Path.Combine(folder,p.Key+".ico");
            if(!File.Exists(path)){
                using var response=await Winget.Http.GetAsync(new Uri(new Uri(p.Url),"/favicon.ico"),HttpCompletionOption.ResponseHeadersRead);
                response.EnsureSuccessStatusCode();
                await response.Content.LoadIntoBufferAsync(256000);
                await File.WriteAllBytesAsync(path,await response.Content.ReadAsByteArrayAsync());
            }
            var img=new BitmapImage();img.BeginInit();img.UriSource=new Uri(path);img.DecodePixelWidth=40;img.CacheOption=BitmapCacheOption.OnLoad;img.EndInit();
            badge.Child=new Image{Source=img,Margin=new(6)};
        }catch{}finally{requests.Release();}
    }
}
