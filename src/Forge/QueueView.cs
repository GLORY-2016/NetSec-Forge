using Microsoft.Win32;

namespace Forge;
public partial class Shell
{
    bool Confirm(List<Job> jobs,bool offline){
        var heading=offline?T("Save installers","حفظ المثبّتات","Enregistrer les fichiers"):T("Confirm installation","تأكيد التثبيت","Confirmer l’installation");
        var w=Dialog(heading);
        var root=new DockPanel{Margin=new(20)};
        var info=offline?
        T("Saves the primary installer only where an HTTPS URL and SHA-256 are available. No execution. Respect redistribution terms.","يحفظ ملف المثبّت الرئيسي فقط عند توفر رابط HTTPS وبصمة SHA-256، دون تشغيل. راعِ شروط إعادة التوزيع.","Fichier principal uniquement si HTTPS et SHA-256 sont disponibles. Aucune exécution. Respectez les licences."):
        T("WinGet will install or update these exact IDs, including prerequisites. Continue only if you accept the publisher and source agreements. UAC may appear.","سيثبّت WinGet هذه الحزم أو يحدّثها مع المتطلبات. تابع فقط إذا وافقت على اتفاقيات الناشرين والمصدر. قد يطلب Windows صلاحيات إضافية.","WinGet installera ou mettra à jour ces identifiants et prérequis. Continuez si vous acceptez les conditions des éditeurs et de la source. Une élévation est possible.");
        var header=Stack(Txt(heading+"  ·  "+jobs.Count,22,null,true),Gap(Txt(info,14,Sub,false,true),0,10,0,15));
        DockPanel.SetDock(header,Dock.Top);root.Children.Add(header);
        var actions=Row(Btn(T("Cancel","إلغاء","Annuler"),()=>w.DialogResult=false),Gap(Btn(offline?T("Download","تنزيل","Télécharger"):T("Accept & install","موافقة وتثبيت","Accepter et installer"),()=>w.DialogResult=true,true),10));
        actions.HorizontalAlignment=HorizontalAlignment.Right;DockPanel.SetDock(actions,Dock.Bottom);root.Children.Add(Gap(actions,0,10));
        var list=Stack();
        foreach(var j in jobs){
            var p=vm.Get(j.Id)!;
            var version=(j.Before==""?"":j.Before+" → ")+(j.Target==""?T("Resolve first","تحقّق أولًا","À vérifier"):j.Target);
            list.Children.Add(Gap(Box(Pair(Stack(Txt(p.Name,15,null,true),Txt(j.Id,13,Sub,false,true)),Txt(version,13,Blue))),0,0,6,8));
        }
        root.Children.Add(new ScrollViewer{Content=list,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        w.Content=root;return w.ShowDialog()==true;
    }
    async Task Review(bool offline){
        if(vm.Running||busy)return;
        if(S.Jobs.Any(j=>j.Status=="waiting")){
            Go(5);Say(T("Resume or clear the previous queue first.","استأنف القائمة السابقة أو امسحها أولًا.","Reprenez ou effacez la file actuelle."));return;
        }
        string folder="";
        if(offline){
            var dlg=new OpenFolderDialog();if(dlg.ShowDialog(this)!=true)return;folder=dlg.FolderName;
        }
        var jobs=vm.Prepare(vm.Selected.Select(id=>vm.Get(id)!),folder);
        if(jobs.Count==0){Say(T("No changes indicated by the latest scan.","لا تغييرات حسب الفحص الأخير.","Aucun changement selon la dernière analyse."));return;}
        if(!Confirm(jobs,offline))return;
        S.Jobs=jobs;vm.Selected.Clear();vm.Save();Go(5);await RunQueue();
    }
    async Task RunQueue(){
        try{await vm.Run();}catch(Exception e){Say(e.Message);}
    }
    void QueueView(){
        var buttons=Row();
        if(vm.Running)buttons.Children.Add(Btn(vm.Paused?T("Pausing…","جارٍ الإيقاف…","Pause…"):T("Pause","إيقاف مؤقت","Pause"),vm.Pause));
        else if(S.Jobs.Count>0){
            if(S.Jobs.Any(j=>j.Status=="waiting"))buttons.Children.Add(Btn(T("Resume","استئناف","Reprendre"),()=>{
                var queued=S.Jobs.Where(j=>j.Status=="waiting").ToList();
                if(Confirm(queued,queued[0].Folder!=""))_=RunQueue();
            },true));
            if(!S.Jobs.Any(j=>j.Status=="waiting")&&S.Jobs.Any(j=>j.Status is "failed" or "blocked" or "changed" or "restartRetry"))buttons.Children.Add(Gap(Btn(T("Retry failed","إعادة المحاولة","Réessayer"),()=>{
                var retry=S.Jobs.Where(j=>j.Status is "failed" or "blocked" or "changed" or "restartRetry").Select(j=>j with{Status="waiting",Target=vm.Latest(vm.Get(j.Id)!),Note=""}).ToList();
                if(Confirm(retry,retry[0].Folder!="")){
                    foreach(var job in retry)S.Jobs[S.Jobs.FindIndex(j=>j.Id==job.Id)]=job;
                    vm.Save();_=RunQueue();
                }
            }),8));
            buttons.Children.Add(Gap(Btn(T("Clear","مسح","Effacer"),()=>{S.Jobs.Clear();vm.Save();ShowPage();}),8));
        }
        Heading(Nav[5],buttons);
        if(S.Jobs.Count==0){InfoLine(T("Choose applications and review your setup to start.","اختر برامج ثم راجع القائمة للبدء.","Sélectionnez des applications pour commencer."));return;}
        InfoLine(T("Pausing finishes an active installation. File downloads resume where supported.","ينتظر الإيقاف اكتمال التثبيت الجاري. تُستأنف الملفات إذا سمح الخادم بذلك.","La pause attend la fin de l’installation. La reprise dépend du serveur."));
        if(S.Jobs[0].Folder!="")InfoLine(S.Jobs[0].Folder);
        foreach(var job in S.Jobs){
            var p=vm.Get(job.Id)!;
            var box=Stack(Pair(Txt(p.Name,16,null,true),Txt(Status(job.Status),14,job.Status is "saved" or "verified"?Mint:job.Status=="active"?Blue:Warn,true)));
            var note=Txt(job.Note==""?job.Id:job.Note,13,Sub,false,true);
            if(job.Status=="active"){progress[job.Id]=note;box.Children.Add(Gap(new ProgressBar{Height=4,IsIndeterminate=true,Foreground=B(Blue),Background=B(Inset),BorderThickness=new(0)},0,8));}
            box.Children.Add(Gap(note,0,6));
            Add(Gap(Box(Pair(Gap(Logo(p),0,0,12),box,true)),3,0,4,9));
        }
    }
}