using System.Text.Json;
namespace CckMc.Desktop;
internal sealed partial class MainWindow
{
    readonly string reportSession=Guid.NewGuid().ToString("N");
    string liveOverviewStatus="Aktuálne PC: zatiaľ bez doručených hlásení.";
    string[] liveOverviewIssues=[];
    string[] liveOverviewCopies=[];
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
    sealed class WorkstationReadResult(WorkstationReport[] reports,string[] issues,string[] copies)
    {
        public WorkstationReport[] Reports { get; }=reports;
        public string[] Issues { get; }=issues;
        public string[] Copies { get; }=copies;
        public int Errors=>Issues.Length;
        public void Deconstruct(out WorkstationReport[] reports,out int errors){reports=Reports;errors=Errors;}
    }
    static WorkstationReadResult ReadWorkstations(string folder,string own)
    {
        var list=new List<WorkstationReport>();var issues=new List<string>();var copies=new List<string>();
        if(!Directory.Exists(folder))return new([],[],[]);
        foreach(var file in Directory.EnumerateFiles(folder,"*.json")){
            try{
                var id=Path.GetFileNameWithoutExtension(file);
                // OneDrive may retain conflict copies under GUID-PCNAME.json.
                // They are historical status reports, never proof of current delivery.
                if(id.Length>33&&id[32]=='-'&&Guid.TryParseExact(id[..32],"N",out _)){
                    copies.Add(Path.GetFileName(file));continue;
                }
                if(string.Equals(id,own,StringComparison.OrdinalIgnoreCase))continue;
                if(!Guid.TryParseExact(id,"N",out _))throw new InvalidDataException("Názov nie je identifikátor PC; môže ísť o konfliktnú kópiu OneDrive alebo cudzí súbor.");
                WorkstationReport? report=null;
                for(int attempt=0;;attempt++){
                    try{
                        using var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
                        if(stream.Length<1||stream.Length>32*1024*1024)throw new InvalidDataException("Súbor je prázdny alebo presahuje 32 MB.");
                        report=JsonSerializer.Deserialize<WorkstationReport>(stream);break;
                    }catch(Exception ex) when(attempt<2 && (ex is IOException || ex is JsonException)){
                        System.Threading.Thread.Sleep(100);
                    }
                }
                if(report==null||report.Id!=id||report.Overview?.Assets==null||report.Overview.Certificates==null||report.Problems<0||
                   report.Overview.Assets.Count>100000||report.Overview.Certificates.Count>200000)throw new InvalidDataException("Nesúhlasí ID PC alebo chýbajú či prekračujú limit údaje prehľadu.");
                list.Add(report);
            }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or NotSupportedException){
                var reason=ex is JsonException?"Neplatný alebo neúplný JSON.":ex.Message;
                issues.Add(Path.GetFileName(file)+": "+reason);
            }
        }
        return new(list.ToArray(),issues.ToArray(),copies.ToArray());
    }
    static string SyncDataScope(string role,string department)=>role is "admin" or "workshop"?"full":role=="department"?"department:"+department.Trim().ToUpperInvariant():"role:"+role;
    string WorkstationDataScope=>SyncDataScope(CurrentRole,currentUser.Department);
    string PublishLiveOverview(string path,string shared,int problems,int reviewCount=0)
    {
        var id=WorkstationId();var folder=WorkstationFolder(shared);Directory.CreateDirectory(folder);
        var local=ReadOverview(path);var now=DateTimeOffset.UtcNow;
        AtomicText(Path.Combine(folder,id+".json"),JsonSerializer.Serialize(new WorkstationReport(id,now,DesktopUpdates.Installed,problems+(reviewCount>0?1:0),local,reportSession,StartupBrand.Version,DesktopUpdates.DisplayBuild,WorkstationDataScope)));
        var result=ReadWorkstations(folder,id);var (reports,errors)=result;
        liveOverviewIssues=result.Issues;
        liveOverviewCopies=result.Copies;
        var fresh=reports.Where(x=>FreshReport(x,now)).ToArray();
        var comparable=fresh.Where(x=>(x.DataScope??"full")==WorkstationDataScope).ToArray();
        int mismatches=comparable.Count(x=>!SameFullOverview(local,x.Overview)||x.Problems>0);
        var stamp=DateTime.Now.ToString("HH:mm:ss");
        if(errors+problems>0)return $"CHYBA • {stamp} • lokálne {problems}, nečitateľné hlásenia {errors}. Otvorte podrobnosti.";
        if(reviewCount>0)return $"KONTROLA REVÍZIÍ • {stamp} • {reviewCount} súbežné revízie; vyžaduje sa potvrdenie správcu. Výmena záznamov bez chýb.";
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
                var result=ReadWorkstations(WorkstationFolder(shared),id);var (reports,errors)=result;
                var lines=new List<string>{$"Tento PC: {id[..8]} | meradlá {local.Assets.Count} | certifikáty {local.Certificates.Count}"};
                foreach(var r in reports.OrderByDescending(x=>x.At).Take(12)){
                    lines.Add($"\nPC {r.Id[..8]} | {(string.IsNullOrEmpty(r.DisplayBuild)?"interné ID "+r.Build:"v"+r.DisplayVersion+" DEV build "+r.DisplayBuild+" (ID "+r.Build+")")} | {r.At.ToLocalTime():dd.MM. HH:mm:ss} | "+(FreshReport(r,now)?"nedávne hlásenie":"STARÉ HLÁSENIE")+$" | problémy: {r.Problems}");
                    lines.Add(CompareOverview(local,r.Overview,"druhý PC"));
                    lines.Add(SameFullOverview(local,r.Overview)?"Odtlačok evidencie zhodný.":"Odtlačok evidencie rozdielny alebo nedostupný.");
                }
                if(reports.Length==0)lines.Add("Žiadne hlásenie iného PC. Aktualizujte ostatné PC a zapnite spoločnú výmenu.");
                if(reports.Length>12)lines.Add("Zobrazených 12 najnovších hlásení.");
                if(errors>0){lines.Add("Chyby čítania hlásení: "+errors);lines.AddRange(result.Issues.Take(20));}
                if(result.Copies.Length>0){lines.Add("Zachované kópie hlásení OneDrive (nezapočítané do zhody): "+result.Copies.Length);lines.AddRange(result.Copies.Take(20));}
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
        var folder=Path.Combine(Path.GetTempPath(),"vck-reports-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
        try{
            var file=Path.Combine(folder,peer.Id+".json");File.WriteAllText(file,JsonSerializer.Serialize(peer));
            File.WriteAllText(Path.Combine(folder,"conflicted copy.json"),"{}");
            var conflict=Path.Combine(folder,peer.Id+"-5CG4153YML.json");File.WriteAllText(conflict,"not a report");
            var conflict2=Path.Combine(folder,peer.Id+"-5CG4153YML-2.json");File.WriteAllText(conflict2,JsonSerializer.Serialize(peer));
            var broken=Path.Combine(folder,Guid.NewGuid().ToString("N")+".json");File.WriteAllText(broken,"{");
            var read=ReadWorkstations(folder,Guid.NewGuid().ToString("N"));
            if(read.Reports.Length!=1||read.Errors!=2||read.Copies.Length!=2||!File.Exists(conflict)||!File.Exists(conflict2)||!read.Issues.Any(x=>x.Contains("conflicted copy.json"))||!read.Issues.Any(x=>x.Contains(Path.GetFileName(broken)))||!File.Exists(broken))throw new Exception("Workstation report diagnostics regression");
            File.WriteAllText(broken,JsonSerializer.Serialize(peer with{Id=Path.GetFileNameWithoutExtension(broken)}));
            if(ReadWorkstations(folder,Guid.NewGuid().ToString("N")).Reports.Length!=2)throw new Exception("Workstation report retry regression");
        }finally{Directory.Delete(folder,true);}
    }
}
