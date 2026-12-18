using System.Text.Json;
namespace CckMc.Desktop;
internal sealed partial class MainWindow
{
    readonly string reportSession=Guid.NewGuid().ToString("N");
    string liveOverviewStatus="Aktuálne PC: zatiaľ bez doručených hlásení.";
    sealed record WorkstationReport(string Id,DateTimeOffset At,long Build,int Problems,OverviewData Overview,string? Session=null,string? DisplayVersion=null,string? DisplayBuild=null,string? DataScope=null);
    string WorkstationId()
    {
        var path=Path.Combine(root,"workstation-id.txt");
        if(File.Exists(path)&&Guid.TryParseExact(File.ReadAllText(path),"N",out var saved))return saved.ToString("N");
        Directory.CreateDirectory(root);
        var id=Guid.NewGuid().ToString("N");AtomicText(path,id);return id;
    }
    static string WorkstationFolder(string shared)=>Path.Combine(shared,"Sync","WorkstationStatus-v1");
    static bool SameOverview(OverviewData a,OverviewData b)=>a.Assets.Count==b.Assets.Count&&
        a.Assets.All(kv=>b.Assets.TryGetValue(kv.Key,out var value)&&value==kv.Value)&&a.Certificates.SetEquals(b.Certificates);
    static bool SameFullOverview(OverviewData a,OverviewData b)=>SameOverview(a,b)&&!string.IsNullOrEmpty(a.Fingerprint)&&a.Fingerprint==b.Fingerprint;
    static bool FreshReport(WorkstationReport report,DateTimeOffset now)=>report.At>=now.AddMinutes(-3)&&report.At<=now.AddMinutes(1);
    static (WorkstationReport[] Reports,int Errors) ReadWorkstations(string folder,string own)
    {
        var list=new List<WorkstationReport>();int errors=0;
        if(!Directory.Exists(folder))return ([],0);
        foreach(var file in Directory.EnumerateFiles(folder,"*.json")){
            try{
                var id=Path.GetFileNameWithoutExtension(file);
                if(id==own)continue;
                if(!Guid.TryParseExact(id,"N",out _))throw new InvalidDataException();
                using var stream=File.OpenRead(file);
                if(stream.Length<1||stream.Length>32*1024*1024)throw new InvalidDataException();
                var report=JsonSerializer.Deserialize<WorkstationReport>(stream);
                if(report==null||report.Id!=id||report.Overview?.Assets==null||report.Overview.Certificates==null||report.Problems<0||
                   report.Overview.Assets.Count>100000||report.Overview.Certificates.Count>200000)throw new InvalidDataException();
                list.Add(report);
            }catch(Exception){errors++;}
        }
        return (list.ToArray(),errors);
    }
    static string SyncDataScope(string role,string department)=>role is "admin" or "workshop"?"full":role=="department"?"department:"+department.Trim().ToUpperInvariant():"role:"+role;
    string WorkstationDataScope=>SyncDataScope(CurrentRole,currentUser.Department);
    string PublishLiveOverview(string path,string shared,int problems)
    {
        var id=WorkstationId();var folder=WorkstationFolder(shared);Directory.CreateDirectory(folder);
        var local=ReadOverview(path);var now=DateTimeOffset.UtcNow;
        AtomicText(Path.Combine(folder,id+".json"),JsonSerializer.Serialize(new WorkstationReport(id,now,DesktopUpdates.Installed,problems,local,reportSession,StartupBrand.Version,DesktopUpdates.DisplayBuild,WorkstationDataScope)));
        var (reports,errors)=ReadWorkstations(folder,id);
        var fresh=reports.Where(x=>FreshReport(x,now)).ToArray();
        var comparable=fresh.Where(x=>(x.DataScope??"full")==WorkstationDataScope).ToArray();
        int mismatches=comparable.Count(x=>!SameFullOverview(local,x.Overview)||x.Problems>0);
        var stamp=DateTime.Now.ToString("HH:mm:ss");
        if(errors+problems>0)return $"CHYBA • {stamp} • lokálne {problems}, nečitateľné hlásenia {errors}. Otvorte podrobnosti.";
        if(mismatches>0)return $"ČAKÁ NA ZHODU / KONFLIKT • {stamp} • rozdielne aktívne PC {mismatches}.";
        if(comparable.Length==0)return $"LOKÁLNA KONTROLA OK • {stamp} • čaká na potvrdenie PC s rovnakým rozsahom dát. Aktívne PC {fresh.Length}, neaktívne {reports.Length-fresh.Length}.";
        return $"ZHODA POTVRDENÁ • {stamp} • zhodné aktívne PC {comparable.Length}, ostatné rozsahy {fresh.Length-comparable.Length}, neaktívne {reports.Length-fresh.Length}. Podľa doručených hlásení OneDrive.";

    }
    async Task CompareLiveWorkstations()
    {
        RequireAdmin();
        if(testMode||busy||mirrorWorking||mailWorking)return;
        if(!File.Exists(Database)){UiLanguage.Message(this,"Lokálna evidencia zatiaľ neexistuje.");return;}
        var shared=RequireSyncFolder();var path=Database;busy=true;
        try{
            var message=await Task.Run(()=>{
                var id=WorkstationId();var now=DateTimeOffset.UtcNow;var local=ReadOverview(path);
                var (reports,errors)=ReadWorkstations(WorkstationFolder(shared),id);
                var lines=new List<string>{$"Tento PC: {id[..8]} | meradlá {local.Assets.Count} | certifikáty {local.Certificates.Count}"};
                foreach(var r in reports.OrderByDescending(x=>x.At).Take(12)){
                    lines.Add($"\nPC {r.Id[..8]} | {(string.IsNullOrEmpty(r.DisplayBuild)?"interné ID "+r.Build:"v"+r.DisplayVersion+" DEV build "+r.DisplayBuild+" (ID "+r.Build+")")} | {r.At.ToLocalTime():dd.MM. HH:mm:ss} | "+(FreshReport(r,now)?"nedávne hlásenie":"STARÉ HLÁSENIE")+$" | problémy: {r.Problems}");
                    lines.Add(CompareOverview(local,r.Overview,"druhý PC"));
                    lines.Add(SameFullOverview(local,r.Overview)?"Odtlačok evidencie zhodný.":"Odtlačok evidencie rozdielny alebo nedostupný.");
                }
                if(reports.Length==0)lines.Add("Žiadne hlásenie iného PC. Aktualizujte ostatné PC a zapnite spoločnú výmenu.");
                if(reports.Length>12)lines.Add("Zobrazených 12 najnovších hlásení.");
                if(errors>0)lines.Add("Chyby čítania hlásení: "+errors);
                lines.Add("\nPorovnanie iba na čítanie. Ide o doručené hlásenia OneDrive, nie priame spojenie s PC; neoveruje všetky polia, históriu ani stav cloudu.");
                return string.Join("\n",lines);
            });
            if(!IsDisposed)UiLanguage.Message(this,message);
        }finally{busy=false;}
    }
    static void VerifyLiveOverview()
    {
        if(SyncDataScope("admin","")!=SyncDataScope("workshop","")||
           SyncDataScope("department","A")==SyncDataScope("admin","")||
           SyncDataScope("department","A")==SyncDataScope("department","B")||
           SyncDataScope("department"," a ")!=SyncDataScope("department","A"))
            throw new InvalidOperationException("Synchronization scope regression");

        var a=new OverviewData(new(){{"A","valid"}},new(){"cert-A"});
        var b=new OverviewData(new(){{"B","valid"}},new(){"cert-A"});
        var now=DateTimeOffset.UtcNow;
        var peer=new WorkstationReport(Guid.NewGuid().ToString("N"),now,171,0,a);
        var copy=JsonSerializer.Deserialize<WorkstationReport>(JsonSerializer.Serialize(peer))!;
        if(!SameOverview(a,copy.Overview)||SameOverview(a,b)||!FreshReport(copy,now)||FreshReport(copy with{At=now.AddMinutes(-4)},now))throw new Exception("Live overview regression");
    }
}
