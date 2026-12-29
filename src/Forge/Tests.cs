namespace Forge;
public partial class Shell
{
    public void RenderTest(string folder){
        Testing=true;Width=1240;Height=826;WindowStyle=WindowStyle.None;ShowInTaskbar=false;ShowActivated=false;
        var panel=(FrameworkElement)Content;
        void Snapshot(string id,int width=1240,int height=826){
            panel=(FrameworkElement)Content;
            panel.BeginAnimation(OpacityProperty,null);content.BeginAnimation(OpacityProperty,null);
            panel.Measure(new Size(width,height));panel.Arrange(new Rect(0,0,width,height));panel.UpdateLayout();
            var image=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
            var canvas=new DrawingVisual();
            using(var d=canvas.RenderOpen()){
                d.DrawRectangle(B(Base),null,new Rect(0,0,width,height));
                d.DrawRectangle(new VisualBrush(panel){Stretch=Stretch.None},null,new Rect(0,0,width,height));
            }
            image.Render(canvas);
            var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(image));
            using var file=File.Create(Path.Combine(folder,id+".png"));png.Save(file);
        }
        Snapshot("home");
        toggles["Git.Git"].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if(!vm.Selected.Contains("Git.Git"))throw new Exception("Select");
        toggles["Git.Git"].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if(vm.Selected.Contains("Git.Git"))throw new Exception("Deselect");
        S.Language="ar";Go(0);Snapshot("home-ar");
        Go(2);query="ضغط الملفات";Build();Snapshot("search-ar");
        if(!labels.ContainsKey("7zip.7zip"))throw new Exception("Arabic search");
        S.Theme=1;S.Language="fr";Go(6);Snapshot("collections-fr",1040,770);
        S.Theme=0;S.Language="en";Go(2);columns=1;ShowPage();Snapshot("narrow",760,600);
        for(int i=0;i<10;i++)Go(i);
    }
}
public static class Tests
{
    public static int Run(Application app,string[] args){
        var folder=Path.GetFullPath("checks");
        Directory.CreateDirectory(folder);
        using var store=new Store(":memory:");
        var vm=new ForgeViewModel(store,new Winget());
        new Shell(vm).RenderTest(folder);
        var result=Task.Run(()=>Checks.Run(folder,args.Contains("--online"))).GetAwaiter().GetResult();
        File.WriteAllText("checks/passed.txt",result+"\nViews OK");
        return 0;
    }
}