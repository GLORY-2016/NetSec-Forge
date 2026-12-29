using System.Windows.Media.Animation;
using System.Windows.Threading;
using System.Windows.Markup;
namespace Forge;
public partial class Shell
{
    int page,cat,filter,sort,limit=24,columns=3;
    string query="",message="";
    readonly StackPanel content=new();
    readonly ScrollViewer scroll=new(){VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
    TextBox input=null!;
    Border footer=null!;
    TextBlock notice=null!;
    readonly Dictionary<string,TextBlock> progress=new();
    readonly Dictionary<string,TextBlock> labels=new();
    readonly Dictionary<string,Button> toggles=new();
    List<Package>? online;
    bool busy;
    CancellationTokenSource current=new();
    readonly DispatcherTimer debounce=new(){Interval=TimeSpan.FromMilliseconds(230)};
    public Shell(ForgeViewModel model){
        vm=model;DataContext=vm;
        Title="NetSec Forge 2.0";
        Width=Math.Min(1320,SystemParameters.WorkArea.Width*.96);Height=Math.Min(875,SystemParameters.WorkArea.Height*.95);
        MinWidth=740;MinHeight=520;
        WindowStartupLocation=WindowStartupLocation.CenterScreen;
        FontFamily=new FontFamily("Segoe UI");UseLayoutRounding=true;SnapsToDevicePixels=true;
        scroll.Content=content;
        debounce.Tick+=(_,_)=>{debounce.Stop();ShowPage();};
        SizeChanged+=(_,_)=>{
            var n=ActualWidth>=1400?4:ActualWidth>=1110?3:ActualWidth>=846?2:1;
            if(n!=columns){columns=n;ShowPage();}
        };
        PreviewKeyDown+=(_,e)=>{
            if(e.Key==Key.F&&Keyboard.Modifiers.HasFlag(ModifierKeys.Control)){input.Focus();input.SelectAll();e.Handled=true;}
            if(e.Key==Key.Escape&&input.Text!="")input.Clear();
        };
        vm.Changed+=()=>{if(page==5)ShowPage(false);else Bottom();};
        vm.Progress+=(id,s)=>{if(progress.TryGetValue(id,out var text))text.Text=s;};
        Closing+=(_,e)=>{
            if(vm.Running){vm.Pause();e.Cancel=true;Say(T("Pausing after the current installer…","سيتوقف الطابور بعد انتهاء المثبّت الحالي","Pause après l’installation…"));return;}
            current.Cancel();vm.Save();
        };
        Loaded+=(_,_)=>ShowPage();
        if(S.Jobs.Any(j=>j.Status is "waiting" or "pending"))page=5;
        Build();
    }
    string SearchHint=>T("Search apps, publishers or keywords","ابحث بالاسم أو الناشر أو الاستخدام","Rechercher une application ou un éditeur");
    public void Build(){
        dark=S.Theme==0||S.Theme==2&&Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","AppsUseLightTheme",1) is 0;
        FlowDirection=Rtl?FlowDirection.RightToLeft:FlowDirection.LeftToRight;
        Background=B(Base);Foreground=B(TextColor);
        Resources[typeof(ScrollBar)]=(Style)XamlReader.Parse(@"<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='ScrollBar'>
        <Setter Property='Width' Value='9'/><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ScrollBar'>
        <Grid Background='Transparent'><Track Name='PART_Track' IsDirectionReversed='True' Orientation='Vertical'>
        <Track.DecreaseRepeatButton><RepeatButton Opacity='0' Command='ScrollBar.PageUpCommand'/></Track.DecreaseRepeatButton>
        <Track.Thumb><Thumb MinHeight='28'><Thumb.Template><ControlTemplate TargetType='Thumb'><Border Background='"+(dark?"#51617A":"#96A4BD")+@"' CornerRadius='3' Margin='2,0'/></ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
        <Track.IncreaseRepeatButton><RepeatButton Opacity='0' Command='ScrollBar.PageDownCommand'/></Track.IncreaseRepeatButton>
        </Track></Grid></ControlTemplate></Setter.Value></Setter></Style>");
        var brand=Row(Shape("M0 0H30L25 7H8V12H23L18 19H8V27L0 32Z",dark?"#7EA5FF":Fill,29,32),Gap(Stack(Txt("NetSec Forge",18,null,true),Txt("2.0   /   PREVIEW",10,Sub,true)),10));
        var menu=Stack(Gap(brand,12,7,0,25));
        for(int i=0;i<10;i++){
            int n=i;
            if(i is 3 or 6 or 9)menu.Children.Add(Gap(new Border{Height=1,Background=B(Line)},10,10,10,10));
            var active=i==page;
            var color=active?Blue:Sub;
            var nav=Btn(Row(Glyph(Glyphs[i].ToString(),17,color),Gap(Txt(Nav[i],14,active?TextColor:color,active),12)),()=>Go(n),false,active?Inset:Side,null,40,11);
            nav.HorizontalContentAlignment=HorizontalAlignment.Left;menu.Children.Add(Gap(nav,0,1));
        }
        var rail=Box(new ScrollViewer{Content=menu,VerticalScrollBarVisibility=ScrollBarVisibility.Auto},Side,13,0,false);rail.Width=207;
        input=new TextBox{Text=query,Foreground=B(TextColor),CaretBrush=B(Blue),Background=Brushes.Transparent,BorderThickness=new(0),FontSize=14,VerticalContentAlignment=VerticalAlignment.Center,MaxLength=100};
        var hint=Txt(SearchHint,14,Sub);hint.IsHitTestVisible=false;
        hint.Visibility=query==""?Visibility.Visible:Visibility.Collapsed;
        input.TextChanged+=(_,_)=>{
            hint.Visibility=input.Text==""?Visibility.Visible:Visibility.Collapsed;
            online=null;query=input.Text;limit=24;
            if(page is 5 or 6 or 8 or 9){page=2;Build();input.Focus();input.CaretIndex=query.Length;}
            debounce.Stop();current.Cancel();debounce.Start();
        };
        input.KeyDown+=(_,e)=>{if(e.Key==Key.Enter){debounce.Stop();_=Online();}};
        var center=new Grid();center.Children.Add(hint);center.Children.Add(input);
        var search=Box(Pair(Gap(Glyph("\uE721",16,Sub),6,0,12),Pair(center,Icon("\uE711",()=>input.Clear(),T("Clear","مسح","Effacer"))),true),Card,5,10);
        var top=Pair(search,Row(Gap(Btn(T("Search WinGet","بحث WinGet","Chercher sur WinGet"),()=>_=Online(),true,null,null,42),9),
            Gap(Icon("\uE72C",()=>_=Scan(),T("Scan installed apps","فحص البرامج المثبّتة","Analyser les applications")),10),
            Gap(Picker(["EN","عربي","FR"],Array.IndexOf(new[]{"en","ar","fr"},S.Language),i=>{S.Language=new[]{"en","ar","fr"}[i];message="";vm.Save();Build();}),8)));
        var panel=new DockPanel();
        DockPanel.SetDock(top,Dock.Top);panel.Children.Add(Gap(top,24,18,24,10));
        notice=Txt("",13,Blue,true,true);DockPanel.SetDock(notice,Dock.Top);
        panel.Children.Add(Gap(notice,26,0,26,6));Say(message);
        footer=new Border{Background=B(Side),Padding=new(24,11,24,11),BorderBrush=B(Line),BorderThickness=new(0,1,0,0)};
        DockPanel.SetDock(footer,Dock.Bottom);panel.Children.Add(footer);
        if(scroll.Parent is Panel parent)parent.Children.Remove(scroll);
        panel.Children.Add(scroll);content.Margin=new Thickness(23,6,19,18);
        Content=Pair(rail,panel,true);
        ShowPage();
    }
    void Say(string s){message=s;notice.Text=s.Length>190?s[..190]+"…":s;notice.ToolTip=s;notice.Visibility=s==""?Visibility.Collapsed:Visibility.Visible;}
    string Failed(Exception e)=>e is System.ComponentModel.Win32Exception ? T("WinGet unavailable. Install or update App Installer in Microsoft Store.","تعذّر فتح WinGet. ثبّت أو حدّث App Installer من متجر Microsoft.","WinGet indisponible. Mettez à jour App Installer dans le Microsoft Store.") : e.Message;
    void Go(int p){debounce.Stop();page=p;cat=filter=sort=0;limit=24;query=message="";online=null;Build();}
    void ShowPage(bool reset=true){
        current.Cancel();current=new();
        progress.Clear();labels.Clear();toggles.Clear();
        content.Children.Clear();
        if(reset){scroll.ScrollToTop();content.BeginAnimation(OpacityProperty,new DoubleAnimation(.45,1,TimeSpan.FromMilliseconds(135)));}
        if(page==5)QueueView();
        else if(page==6)Collections();
        else if(page==8)History();
        else if(page==9)Settings();
        else Browse();
        Bottom();
    }
    void Bottom(){
        if(footer==null)return;
        int count=vm.Selected.Count;
        var actions=Row();
        if(count>0){
            actions.Children.Add(Btn(T("Clear","مسح","Effacer"),()=>{vm.Selected.Clear();ShowPage(false);},false,Side));
            actions.Children.Add(Gap(Btn(T("Save","حفظ","Enregistrer"),()=>Export(false)),6));
            actions.Children.Add(Gap(Btn(T("Offline files","ملفات دون اتصال","Hors ligne"),()=>_=Review(true)),6));
        }
        actions.Children.Add(Gap(Btn(vm.Running?Nav[5]:count==0?Nav[6]:T("Review & install","مراجعة وتثبيت","Vérifier et installer"),()=>{if(vm.Running)Go(5);else if(count==0)Go(6);else _=Review(false);},true),8));
        var text=count==0?T("Select apps to build your setup","اختر برامج لتجهيز حاسوبك","Choisissez vos applications"):T($"{count} selected",$"تم تحديد {count}",$"{count} sélectionné(s)");
        footer.Child=Pair(Txt(text,14,null,true),actions);
    }
    async Task Scan(){
        if(busy||vm.Running)return;
        busy=true;Say(T("Reading WinGet inventory…","جارٍ فحص البرامج عبر WinGet…","Analyse WinGet…"));
        try{await vm.Scan(default);Say(T("Identified apps","برامج تم التعرّف عليها","Applications identifiées")+"  ·  "+S.Inventory.Count+"   /   "+S.Scanned.ToShortTimeString());ShowPage();}
        catch(Exception e){Say(Failed(e));}finally{busy=false;}
    }
    async Task Online(){
        if(busy)return;
        if(query.Trim().Length<2){Say(T("Enter two or more characters.","اكتب حرفين أو أكثر.","Entrez au moins deux caractères."));input.Focus();return;}
        var q=query;debounce.Stop();page=1;cat=filter=sort=0;online=[];Build();
        busy=true;Say(T("Searching WinGet…","يتم البحث عبر WinGet…","Recherche sur WinGet…"));
        try{
            var results=await vm.Search(q,current.Token);
            if(query==q&&page==1){online=results;Say("WinGet  ·  "+results.Count);ShowPage();}
        }catch(OperationCanceledException){}catch(Exception e){online=null;Say(Failed(e));ShowPage();}finally{busy=false;}
    }
    void Add(UIElement e)=>content.Children.Add(e);
    void Heading(string text,UIElement? end=null){
        var label=Txt(text,25,null,true);Add(Gap(Pair(label,end??new Border()),3,5,4,15));
    }
    void InfoLine(string s)=>Add(Gap(Txt(s,14,Sub,false,true),4,2,4,14));
    void Open(string url){
        if(!Data.Https(url))return;
        try{Process.Start(new ProcessStartInfo(url){UseShellExecute=true});}catch(Exception e){Say(e.Message);}
    }
}
