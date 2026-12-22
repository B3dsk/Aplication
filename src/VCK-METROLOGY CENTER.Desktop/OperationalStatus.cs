#if !VCK_DEMO
using Microsoft.Data.Sqlite;
namespace CckMc.Desktop;
internal sealed partial class MainWindow
{
    sealed record Health(string Name,string Level,string Detail,DateTimeOffset Checked);
    Health databaseHealth=new("Databáza","NEOVERENÉ","Kontrola ešte neprebehla.",DateTimeOffset.MinValue);
    DateTimeOffset nextHealthCheck;
    bool healthWorking;
    string healthDatabase="";
    static Health CheckDatabaseHealth(string path)
    {
        var now=DateTimeOffset.UtcNow;
        try{
            if(!File.Exists(path))return new("Databáza","CHYBA","Pracovná databáza chýba.",now);
            using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=path,Mode=SqliteOpenMode.ReadOnly,Pooling=false,DefaultTimeout=3}.ToString());
            db.Open();
            using var command=db.CreateCommand();command.CommandTimeout=5;command.CommandText="PRAGMA quick_check(1)";
            if(!Equals(command.ExecuteScalar(),"ok"))return new("Databáza","CHYBA","SQLite kontrola našla chybu. Spustite audit.",now);
            command.CommandText="SELECT count(*) FROM instrument";
            var count=Convert.ToInt64(command.ExecuteScalar());
            return new("Databáza","OK",count+" meradiel • čítanie a SQLite quick_check prešli.",now);
        }catch(Exception ex){return new("Databáza","CHYBA","Kontrola nedokončená ("+ex.GetType().Name+"). Spustite audit.",now);}
    }
    static string SyncHealthLevel(string summary,DateTimeOffset last,bool running,DateTimeOffset now)
    {
        if(running)return "PREBIEHA";
        if(last==DateTimeOffset.MinValue)return "NEOVERENÉ";
        if(now-last>TimeSpan.FromMinutes(2))return "ZASTARANÉ";
        return summary.StartsWith("ZHODA POTVRDENÁ",StringComparison.Ordinal)?"OK":
            summary.StartsWith("LOKÁLNA KONTROLA OK",StringComparison.Ordinal)?"LOKÁLNE OK":
            summary.StartsWith("CHYBA",StringComparison.Ordinal)?"CHYBA":
            summary.StartsWith("KONTROLA REVÍZIÍ",StringComparison.Ordinal)?"KONTROLA REVÍZIÍ":"ČAKÁ";
    }
    async Task RefreshOperationalChecks()
    {
        if(testMode||healthWorking||busy||mirrorWorking||mailWorking)return;
        var path=Database;
        if(path==healthDatabase&&DateTimeOffset.UtcNow<nextHealthCheck)return;
        if(path!=healthDatabase)databaseHealth=new("Databáza","NEOVERENÉ","Databáza sa zmenila, prebieha kontrola.",DateTimeOffset.MinValue);
        healthWorking=true;
        try{
            var result=await Task.Run(()=>CheckDatabaseHealth(path));
            if(!IsDisposed&&Database==path){
                databaseHealth=result;healthDatabase=path;
                nextHealthCheck=DateTimeOffset.UtcNow.AddMinutes(1);
            }
        }finally{healthWorking=false;}
    }
    void AddOperationalIndicators(TableLayoutPanel stack)
    {
        var grid=MetricGrid();
        var labels=new List<(string Name,Label Title,Label Body)>();
        Button? manualButton=null;Button? diagnosticButton=null;Button? resolveButton=null;
        foreach(var name in new[]{"Databáza","Synchronizácia","Záloha"}){
            var card=WorkspaceCard();card.Dock=DockStyle.Fill;card.Padding=new Padding(10,8,10,8);
            var title=Heading(name+" • NEOVERENÉ");Put(card,title);
            var body=Note("Čaká na kontrolu.");Put(card,body);
            if(name=="Synchronizácia"){
                title.Name="SyncHealthTitle";
                manualButton=ActionButton("Synchronizovať teraz",RefreshSharedNow,allowWhileBusy:true);
                manualButton.Name="ManualSyncButton";
                manualButton.Margin=new Padding(0,0,0,2);
                Put(card,manualButton);
                diagnosticButton=ActionButton("Podrobnosti",ShowSyncDiagnostics,allowWhileBusy:true);diagnosticButton.Name="SyncDiagnosticsButton";diagnosticButton.Visible=false;Put(card,diagnosticButton);
                if(IsAdmin){resolveButton=ActionButton("Riešiť revízie DB",ReconcileCurrentBranches);resolveButton.Name="ResolveRevisionsButton";resolveButton.Visible=false;Put(card,resolveButton);}
                sidebarTips.SetToolTip(manualButton,UiLanguage.T("Spustí kontrolu OneDrive a výmenu údajov. Pri prebiehajúcom cykle počká."));
            }
            int i=labels.Count;grid.Controls.Add(card,i%2,i/2);
            labels.Add((name,title,body));
        }
        var setCompactStatus=AddDashboardSection(stack,"OperationalStatus","Stav systému",grid,!DashboardLayout.StatusCollapsed,open=>SaveDashboardLayout(DashboardLayout with{StatusCollapsed=!open}));
        FitDashboardMetrics(grid,260,threeAcross:true);
        Health BackupHealth(){
            var now=DateTimeOffset.UtcNow;
            try{
                if(string.IsNullOrWhiteSpace(syncFolder)||!Directory.Exists(syncFolder))return new("Záloha","ČAKÁ","Úložisko nedostupné.",now);
                var folder=Path.Combine(syncFolder,"Backups");
                var latest=Directory.Exists(folder)?new DirectoryInfo(folder).EnumerateFiles("VCK-MC-*.db").OrderByDescending(x=>x.LastWriteTimeUtc).FirstOrDefault():null;
                if(latest==null)return new("Záloha","ČAKÁ","Žiadna lokálne doručená záloha.",now);
                var age=now.UtcDateTime-latest.LastWriteTimeUtc;
                return new("Záloha",age.TotalHours>24||age.TotalMinutes< -5?"UPOZORNENIE":"OK",
                    latest.LastWriteTime.ToString("dd.MM.yyyy HH:mm:ss")+" • lokálne dostupná. Obnoviteľnosť overí audit.",now);
            }catch(Exception ex){return new("Záloha","CHYBA","Stav nedostupný ("+ex.GetType().Name+").",now);}
        }
        void PaintStatus(){
            if(grid.IsDisposed)return;
            var now=DateTimeOffset.UtcNow;
            var rows=new[]{
                databaseHealth with{Level=databaseHealth.Checked!=DateTimeOffset.MinValue&&now-databaseHealth.Checked>TimeSpan.FromMinutes(2)?"ZASTARANÉ":databaseHealth.Level},
                new Health("Synchronizácia",SyncHealthLevel(syncSummary,lastSyncCompleted,syncCycleActive,now),syncSummary,lastSyncCompleted),
                BackupHealth()};
            for(int i=0;i<rows.Length;i++){
                var h=rows[i];var target=labels[i];
                target.Title.Text=h.Name+" • "+h.Level;
                target.Title.ForeColor=(h.Level is "OK" or "LOKÁLNE OK")?DesktopThemes.Current.Good:h.Level=="CHYBA"?DesktopThemes.Current.Danger:h.Level=="NEOVERENÉ"?DesktopThemes.Current.Muted:DesktopThemes.Current.Card.GetBrightness()<0.5f?Color.FromArgb(255,201,102):Color.FromArgb(155,87,0);
                string shortText=h.Name switch{
                    "Databáza"=>h.Level=="OK"?h.Detail.Split('•')[0].Trim():"Otvorte podrobnosti.",
                    "Synchronizácia"=>manualSync.Pending?"Ručná synchronizácia čaká…":manualSync.Running?"Prebieha ručná synchronizácia…":h.Level=="OK"?"Výmena dokončená; zhoda potvrdená.":h.Level=="LOKÁLNE OK"?"Výmena záznamov dokončená bez chýb.":h.Level=="PREBIEHA"?"Prebieha kontrola…":h.Level=="CHYBA"?"Výmena alebo technická chyba. Otvorte podrobnosti.":h.Level=="KONTROLA REVÍZIÍ"?$"{currentDbReviewCount} rozdielne revízie. Výmena záznamov bez chýb.":"Kontrola nedokončená. Otvorte podrobnosti.",
                    "Záloha"=>h.Detail.Split('•')[0].Trim(),
                    _=>"Otvorte podrobnosti."
                };
                target.Body.Text=shortText+(h.Checked==DateTimeOffset.MinValue?"":" · "+h.Checked.ToLocalTime().ToString("HH:mm:ss"));
                sidebarTips.SetToolTip(target.Title,h.Detail);
                sidebarTips.SetToolTip(target.Body,h.Detail);
            }
            var compactColor=rows.Any(h=>h.Level=="CHYBA")?DesktopThemes.Current.Danger:
                rows.All(h=>h.Level is "OK" or "LOKÁLNE OK")?DesktopThemes.Current.Good:
                rows.All(h=>h.Level=="NEOVERENÉ")?DesktopThemes.Current.Muted:
                DesktopThemes.Current.Card.GetBrightness()<0.5f?Color.FromArgb(255,201,102):Color.FromArgb(155,87,0);
            setCompactStatus(string.Join("   |   ",rows.Select(h=>UiLanguage.T(h.Name)+" • "+UiLanguage.T(h.Level))),compactColor);
            var syncLevel=SyncHealthLevel(syncSummary,lastSyncCompleted,syncCycleActive,now);
            if(diagnosticButton!=null&&!diagnosticButton.IsDisposed)diagnosticButton.Visible=syncLevel!="PREBIEHA"&&syncLevel!="NEOVERENÉ";
            if(resolveButton!=null&&!resolveButton.IsDisposed){resolveButton.Visible=currentDbReviewCount>1;resolveButton.Enabled=!syncCycleActive&&!manualSync.Active&&!busy&&!mirrorWorking&&!mailWorking;}
            if(manualButton!=null&&!manualButton.IsDisposed){
                manualButton.Enabled=!manualSync.Active;
                manualButton.Text=manualSync.Pending?"Čaká na cyklus…":manualSync.Running?"Synchronizuje sa…":"Synchronizovať teraz";
                sidebarTips.SetToolTip(manualButton,UiLanguage.T("Spustí kontrolu OneDrive a výmenu údajov. Pri prebiehajúcom cykle počká.")+
                    (lastManualSyncCompleted==DateTimeOffset.MinValue?"":"\n"+UiLanguage.T("Posledná ručná synchronizácia:")+" "+lastManualSyncCompleted.ToLocalTime().ToString("dd.MM.yyyy HH:mm:ss")));
            }
        }
        var timer=new System.Windows.Forms.Timer{Interval=15000};
        bool active=false;
        async void Tick(object? sender,EventArgs args){
            PaintStatus();
            if(active||grid.IsDisposed)return;active=true;
            try{await RefreshOperationalChecks();PaintStatus();}
            catch{if(!grid.IsDisposed)labels[0].Body.Text="Kontrolu sa nepodarilo dokončiť.";}
            finally{active=false;}
        }
        timer.Tick+=Tick;
        SyncControlChanged+=PaintStatus;
        grid.Disposed+=(_,_)=>{SyncControlChanged-=PaintStatus;timer.Dispose();};
        PaintStatus();
        if(!testMode){timer.Start();Tick(null,EventArgs.Empty);}
    }
    void VerifyManualSyncDashboard()
    {
        var legacy=System.Text.Json.JsonSerializer.Deserialize<DashboardLayoutOptions>("{\"Scale\":90,\"TechnicalDetails\":true}");
        if(legacy is not {Scale:90,TechnicalDetails:true,StatusCollapsed:false,UpcomingCollapsed:false,DepartmentsCollapsed:false})throw new InvalidOperationException("Dashboard preference migration failed.");
        var allCollapsed=legacy with{TechnicalDetails=false,StatusCollapsed=true,UpcomingCollapsed=true,DepartmentsCollapsed=true};
        if(System.Text.Json.JsonSerializer.Deserialize<DashboardLayoutOptions>(System.Text.Json.JsonSerializer.Serialize(allCollapsed))!=allCollapsed)
            throw new InvalidOperationException("Dashboard preferences did not round-trip.");
        // With technical details hidden, the synchronization card must still expose the real action.
        var saved=DashboardLayout;var savedReview=currentDbReviewCount;var savedSummary=syncSummary;var savedLast=lastSyncCompleted;dashboardLayout=saved with{TechnicalDetails=false,StatusCollapsed=false};
        try{
            Navigate("Dashboard");Application.DoEvents();
            static IEnumerable<Control> Walk(Control parent){
                foreach(Control child in parent.Controls){yield return child;foreach(var nested in Walk(child))yield return nested;}
            }
            var button=Walk(surface).OfType<Button>().SingleOrDefault(x=>x.Name=="ManualSyncButton");
            if(button==null||!button.Visible||!button.Enabled)throw new InvalidOperationException("Manual synchronization button hidden or disabled.");
            currentDbReviewCount=0;lastSyncCompleted=DateTimeOffset.UtcNow;
            UpdateSyncIndicator("LOKÁLNA KONTROLA OK • Ostatné PC: zatiaľ nepotvrdené automatickým hlásením.");Application.DoEvents();
            var healthTitle=Walk(surface).OfType<Label>().Single(x=>x.Name=="SyncHealthTitle");
            var diagnostics=Walk(surface).OfType<Button>().Single(x=>x.Name=="SyncDiagnosticsButton");
            if(!healthTitle.Text.EndsWith("LOKÁLNE OK")||healthTitle.ForeColor!=DesktopThemes.Current.Good||
               !diagnostics.Visible||syncSummary.Contains("Ostatné PC"))throw new InvalidOperationException("Local synchronization success or peer details not visible.");
            UpdateSyncIndicator("LOKÁLNA KONTROLA OK • Ostatné PC: 1 odlišné hlásenie.");Application.DoEvents();
            if(syncSummary.Contains("Ostatné PC")||Walk(surface).OfType<Label>().Any(x=>x.Visible&&x.Text.Contains("Ostatné PC"))||healthTitle.ForeColor!=DesktopThemes.Current.Good)
                throw new InvalidOperationException("Peer discrepancy leaked into the normal dashboard.");
            var statusToggle=Walk(surface).OfType<Button>().Single(x=>x.Name=="OperationalStatusToggle");
            var techToggle=Walk(surface).OfType<Button>().Single(x=>x.Name=="SyncTechnicalToggle");
            var statusBody=Walk(surface).Single(x=>x.Name=="OperationalStatusBody");
            var techBody=Walk(surface).Single(x=>x.Name=="SyncTechnicalBody");
            var statusHeader=Walk(surface).OfType<Label>().Single(x=>x.Name=="OperationalStatusHeader");
            var statusSection=Walk(surface).OfType<TableLayoutPanel>().Single(x=>x.Name=="OperationalStatusSection");
            var expandedHeight=statusSection.Height;
            if(!statusBody.Visible||techBody.Visible)throw new InvalidOperationException("Initial dashboard collapse state incorrect.");
            statusToggle.PerformClick();Application.DoEvents();
            if(statusBody.Visible||button.Visible||!DashboardLayout.StatusCollapsed||!statusHeader.Text.Contains("LOKÁLNE OK")||
               statusSection.RowStyles[1].SizeType!=SizeType.Absolute||statusSection.Height>=expandedHeight)
                throw new InvalidOperationException("Collapsed operational status did not release space or retain status.");
            UpdateSyncIndicator("CHYBA • test");Application.DoEvents();
            if(!statusHeader.Text.Contains("CHYBA")||statusHeader.ForeColor!=DesktopThemes.Current.Danger)
                throw new InvalidOperationException("Collapsed status concealed a real synchronization error.");
            UpdateSyncIndicator("LOKÁLNA KONTROLA OK");
            techToggle.PerformClick();Application.DoEvents();
            if(!techBody.Visible||!DashboardLayout.TechnicalDetails||statusBody.Visible)throw new InvalidOperationException("Technical section not independent.");
            techToggle.PerformClick();statusToggle.PerformClick();Application.DoEvents();
            if(techBody.Visible||!statusBody.Visible||!button.Visible||DashboardLayout.StatusCollapsed||DashboardLayout.TechnicalDetails)
                throw new InvalidOperationException("Dashboard expansion failed to restore content.");
            statusToggle.PerformClick();techToggle.PerformClick();Application.DoEvents();
            Navigate("Dashboard");Application.DoEvents();
            if(Walk(surface).Single(x=>x.Name=="OperationalStatusBody").Visible||!Walk(surface).Single(x=>x.Name=="SyncTechnicalBody").Visible)
                throw new InvalidOperationException("Collapsed dashboard preferences lost on navigation.");
            dashboardLayout=DashboardLayout with{TechnicalDetails=false,StatusCollapsed=false};
            Navigate("Dashboard");Application.DoEvents();
            button=Walk(surface).OfType<Button>().Single(x=>x.Name=="ManualSyncButton");
            currentDbReviewCount=3;lastSyncCompleted=DateTimeOffset.UtcNow;UpdateSyncIndicator("KONTROLA REVÍZIÍ");Application.DoEvents();
            var resolve=Walk(surface).OfType<Button>().SingleOrDefault(x=>x.Name=="ResolveRevisionsButton");
            if(IsAdmin&&(resolve==null||!resolve.Visible||!resolve.Enabled))throw new InvalidOperationException("Admin revision review button hidden or disabled.");
            if(!IsAdmin&&resolve!=null)throw new InvalidOperationException("Revision review action exposed to non-admin.");
            syncCycleActive=true;
            NotifySyncControls();
            if(!button.Enabled)throw new InvalidOperationException("Auto cycle must permit a queued manual request.");
            if(!manualSync.Queue()||manualSync.Queue())throw new InvalidOperationException("Manual sync queue coalescing failed.");
            NotifySyncControls();
            if(button.Enabled||!manualSync.Pending)throw new InvalidOperationException("Manual sync waiting state failed.");
            syncCycleActive=false;manualSync.Begin();NotifySyncControls();
            if(button.Enabled||!manualSync.Running)throw new InvalidOperationException("Manual sync running state failed.");
            manualSync.Complete();NotifySyncControls();
            if(!button.Enabled||manualSync.Active)throw new InvalidOperationException("Manual sync button not restored.");
        }finally{syncCycleActive=false;manualSync.Complete();dashboardLayout=saved;currentDbReviewCount=savedReview;lastSyncCompleted=savedLast;UpdateSyncIndicator(savedSummary);NotifySyncControls();}
    }
    static void VerifyOperationalStatus()
    {
        var now=DateTimeOffset.UtcNow;
        var path=Path.Combine(Path.GetTempPath(),"vck-health-"+Guid.NewGuid().ToString("N")+".db");
        try{
            using(var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=path,Pooling=false}.ToString())){
                db.Open();using var c=db.CreateCommand();c.CommandText="CREATE TABLE instrument(id INTEGER PRIMARY KEY); INSERT INTO instrument VALUES(1)";c.ExecuteNonQuery();
            }
            if(CheckDatabaseHealth(path).Level!="OK")throw new InvalidOperationException("Healthy database status failed");
            File.WriteAllText(path,"invalid database");
            if(CheckDatabaseHealth(path).Level!="CHYBA")throw new InvalidOperationException("Corrupt database status failed");
        }finally{if(File.Exists(path))File.Delete(path);}
        if(SyncHealthLevel("ZHODA POTVRDENÁ",now,false,now)!="OK"||
           SyncHealthLevel("LOKÁLNA KONTROLA OK",now,false,now)!="LOKÁLNE OK"||
           SyncHealthLevel("LOKÁLNA KONTROLA OK",now.AddMinutes(-3),false,now)!="ZASTARANÉ"||
           SyncHealthLevel("LOKÁLNA KONTROLA OK",now,true,now)!="PREBIEHA"||
           SyncHealthLevel("ZHODA POTVRDENÁ",now.AddMinutes(-3),false,now)!="ZASTARANÉ"||
           SyncHealthLevel("CHYBA",now,false,now)!="CHYBA"||
           SyncHealthLevel("KONTROLA REVÍZIÍ • 3",now,false,now)!="KONTROLA REVÍZIÍ"||
           CheckDatabaseHealth(Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".db")).Level!="CHYBA")
            throw new InvalidOperationException("Operational status regression");
    }
}
#endif
