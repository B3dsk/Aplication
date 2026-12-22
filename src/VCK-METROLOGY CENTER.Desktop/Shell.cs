using System.Data;
using System.Diagnostics;
using Microsoft.Data.Sqlite;
using CckMc;
namespace CckMc.Desktop;

internal sealed partial class MainWindow
{
    readonly TableLayoutPanel shell=new(){Dock=DockStyle.Fill,ColumnCount=3,RowCount=1,Margin=Padding.Empty};
    readonly FlowLayoutPanel navigation=new(){Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true,BackColor=Color.FromArgb(230,237,243),Padding=new Padding(8)};
    readonly Panel surface=new(){Dock=DockStyle.Fill,AutoScroll=true,BackColor=Workspace};
    readonly Dictionary<string,Button> navButtons=new();
    string page="Dashboard";
    readonly string[] pages=["Dashboard","Upozornenia","Meradlá","Etalóny","Kalibrácie","Externé kalibrácie","Certifikáty","Príjem / výdaj","Oddelenia","Nastavenia"];
    void BuildShell()
    {
        shell.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,190));
        shell.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,8));
        shell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        shell.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        BuildSidebar();
        // Keep the existing data grid confined to the register page.
        content.Controls.Add(surface);
        shell.Controls.Add(navigation,0,0);shell.Controls.Add(sidebarGrip,1,0);shell.Controls.Add(layout,2,0);Controls.Add(shell);
        ConfigureSidebarGrip();
        grid.CellDoubleClick+=async(s,e)=>{
            if(busy||page!="Meradlá"||e.RowIndex<0||grid.Rows[e.RowIndex].Cells["ID"].Value is not string id)return;
#if !VCK_DEMO
            if(CanWrite&&e.ColumnIndex>=0&&grid.Columns[e.ColumnIndex].Name=="Metrologický stav"){
                try{await EditManualReview(id);}catch(Exception ex){UiLanguage.Message(this,ex.Message,"Manuálne posúdenie meradla",MessageBoxButtons.OK,MessageBoxIcon.Warning);}return;
            }
#endif
            ShowInstrument(id);
        };
    }
    void ApplyShellZoom(Font font,float factor)=>ResizeSidebar(font,factor);
    void Navigate(string target)
    {
        if(busy&&target!=page)return;
        if((target=="Externé kalibrácie"&&!IsAdmin)||!CanOpen(target)){UiLanguage.Message(this,"Na tento modul nemáte oprávnenie.","VCK-METROLOGY CENTER",MessageBoxButtons.OK,MessageBoxIcon.Warning);return;}
        page=target;
        RefreshSidebar();
        tools.Visible=page=="Meradlá";
        // Zoom controls belong to the settings page and are disposed with it.
        zoomSlider=null;zoomValue=null;
        foreach(Control child in surface.Controls.Cast<Control>().ToArray()){surface.Controls.Remove(child);child.Dispose();}
        if(page=="Meradlá"){surface.Visible=false;LoadRows();ApplyCurrentTheme();return;}
        grid.Visible=false;empty.Visible=false;surface.Visible=true;surface.BringToFront();
        var stack=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,ColumnCount=1,Padding=new Padding(24,18,24,20),Margin=Padding.Empty,BackColor=Workspace};
        stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));surface.Controls.Add(stack);
        Put(stack,new Label{Text=page=="Dashboard"?"Prehľad meradiel":page,Tag="page-heading",AutoSize=true,ForeColor=Navy,Margin=new Padding(0,0,0,14)});
        try{
            switch(page)
            {
                case "Dashboard": Dashboard(stack);break;
                case "Kalibrácie": CalibrationPage(stack);break;
#if !VCK_DEMO
                case "Etalóny": ReferenceDocumentPage(stack);break;
                case "Archív": Put(stack,ActionButton("Otvoriť archív",ShowArchive));break;
                case "Security Audit": SystemAuditPage(stack);break;
                case "Interná kalibrácia DEV": ControlledCalibrationPage(stack);break;
                case "Legislatíva a súlad": CompliancePage(stack);break;
                case "Externé kalibrácie": ExternalCalibrationPage(stack);break;
                case "Príjem / výdaj": ReceiptPage(stack);break;
                case "Certifikáty": CertificatePage(stack);break;
                case "Oddelenia": ReadPage(stack,"SELECT d.name AS 'Oddelenie',COUNT(i.id) AS 'Počet meradiel' FROM department d LEFT JOIN instrument i ON i.department_id=d.id GROUP BY d.id ORDER BY d.name","Prehľad priradenia meradiel.");break;
                case "Audit trail": Put(stack,ActionButton("Späť do nastavení",()=>{Navigate("Nastavenia");return Task.CompletedTask;}));ReadPage(stack,"SELECT occurred_at AS 'Čas UTC',actor AS 'Používateľ',entity_type AS 'Typ',entity_key AS 'ID',action AS 'Operácia' FROM audit_log ORDER BY id DESC","Záznamy importu a zmien. Úplný audit bude rozšírený.");break;
                case "Import / Export": Put(stack,ActionButton("Späť do nastavení",()=>{Navigate("Nastavenia");return Task.CompletedTask;}));ExcelPage(stack);break;
#endif
                case "Upozornenia": AlertsPage(stack);break;
#if VCK_DEMO
                case "Nastavenia": AddZoomSettings(stack);Put(stack,ActionButton("Obnoviť DEMO",ResetDemo));break;
#else
                case "Nastavenia": SettingsPage(stack);break;
                case "Nastavenia upozornení": AddAlertSettings(stack);Put(stack,ActionButton("Späť do nastavení",()=>{Navigate("Nastavenia");return Task.CompletedTask;}));break;
                case "Editor dashboardu": DashboardEditor(stack);break;
                case "Editor menu": MenuEditor(stack);break;
#endif
                case "Admin zóna": AdminPage(stack);break;
#if VCK_DEMO
                default: DemoPage(stack);break;
#else
                case "Databáza": DataSettingsPage(stack);break;
                case "Používatelia": UsersPage(stack);break;
                case "Môj účet": MyAccountPage(stack);break;
#endif
            }
        }catch(Exception ex){Put(stack,Note("Chyba pri načítaní: "+ex.Message));}
        UiLanguage.Apply(surface);
        ApplyPageTypography(surface,BodyFont);
#if VCK_DEMO
        state.Text="DEMO • fiktívne údaje – "+page;
#else
        state.Text="Lokálny vývojový režim – "+page;
#endif
        surface.AutoScrollPosition=Point.Empty;
        ApplyCurrentTheme();
    }
    void ApplyPageTypography(Control control,Font body)
    {
        float points=BodyPoints(uiZoom)*(page=="Dashboard"?DashboardLayout.Scale/100f:1f);
        if(page=="Dashboard")body=MakeFont(points);
        if(control is Label pageLabel&&Equals(pageLabel.Tag,"page-heading"))control.Font=MakeFont(points*(page=="Dashboard"?1.35f:1.6f),FontStyle.Bold);
        else if(control is Label label&&label.Tag is string tag&&tag=="heading")control.Font=MakeFont(points*1.15f,FontStyle.Bold);
        else if(control is Label metric&&metric.Tag is string metricTag&&metricTag=="metric")control.Font=MakeFont(points*1.9f,FontStyle.Bold);
        else control.Font=body;
        if(control is DataGridView view)StyleGrid(view,body);
        foreach(Control child in control.Controls)ApplyPageTypography(child,body);
    }
    static void Put(TableLayoutPanel stack,Control control)
    {
        int row=stack.RowCount++;stack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        control.Dock=control is Button?DockStyle.None:DockStyle.Top;
        if(control is Button)control.Anchor=AnchorStyles.Left;
        stack.Controls.Add(control,0,row);
    }
    Label Heading(string text)=>new(){Text=text,Tag="heading",AutoSize=true,Font=title.Font,ForeColor=Navy,Margin=new Padding(0,0,0,12)};
    Label Note(string text)=>new(){Text=text,AutoSize=true,ForeColor=Muted,MaximumSize=new Size(Math.Max(200,content.ClientSize.Width-65),0),Margin=new Padding(0,0,0,12)};
    Button ActionButton(string text,Func<Task> action,bool allowWhileBusy=false)
    {
        var b=new Button{Text=text,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Padding=new Padding(14,8,14,8),Margin=new Padding(0,0,8,8)};
        StyleAction(b);
        b.Click+=async(s,e)=>{if(busy&&!allowWhileBusy)return;try{await action();}catch(Exception ex){UiLanguage.Message(this,ex.Message,"VCK-METROLOGY CENTER",MessageBoxButtons.OK,MessageBoxIcon.Error);}};
        return b;
    }
    DataTable Query(string sql,string? asset=null)
    {
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=Database,Mode=SqliteOpenMode.ReadOnly}.ToString());
        if(CurrentRole=="quality"||(CurrentRole=="department"&&!sql.Contains(Scope,StringComparison.Ordinal)))throw new UnauthorizedAccessException("Dotaz nie je povolený.");
        db.Open();using var cmd=db.CreateCommand();
        if(sql.Contains("/*effective*/",StringComparison.Ordinal))sql=sql.Replace("/*effective*/i.metrological_state",CckMc.InstrumentStatus.EffectiveSql(db));
        if(sql.Contains("/*review*/",StringComparison.Ordinal))sql=sql.Replace("/*review*/i.metrological_state",CckMc.InstrumentStatus.ReviewSql(db));
        cmd.CommandText=sql;
        if(sql.Contains(Scope,StringComparison.Ordinal))BindScope(cmd);
        if(asset!=null)cmd.Parameters.AddWithValue("$asset",asset);
        using var r=cmd.ExecuteReader();var table=new DataTable();table.Load(r);return table;
    }
    DataTable Terms()
    {
#if VCK_DEMO
        var table=DemoRows();
        table.Columns["Stav"]!.ColumnName="Metrologický stav";
#else
        var table=Query("SELECT i.asset_id AS 'ID',i.name AS 'Meradlo',d.name AS 'Oddelenie',i.last_calibration AS 'Posledná kalibrácia',i.interval_months AS 'Interval (mesiace)',/*effective*/i.metrological_state AS 'Metrologický stav',i.metrological_state AS '__raw_state' FROM instrument i JOIN department d ON d.id=i.department_id WHERE "+Scope+" ORDER BY i.asset_id");
#endif
        AddNextCalibration(table);
        AddDueStatus(table,table.Columns.Contains("__raw_state")?"__raw_state":"Metrologický stav");
        if(table.Columns.Contains("__raw_state"))table.Columns.Remove("__raw_state");
        return table;
    }
    static void AddDueStatus(DataTable table,string stateColumn)
    {
        var today=DateOnly.FromDateTime(DateTime.Today);
        table.Columns.Add("Stav termínu",typeof(string));
        foreach(DataRow row in table.Rows)
        {
            DateOnly? due=row["Nasledujúca kalibrácia"] is DateTime dt?DateOnly.FromDateTime(dt):null;
            row["Stav termínu"]=Convert.ToString(row[stateColumn])=="retired"?"Vyradené":CckMc.Program.DueState(due,today) switch{"overdue"=>"Po termíne","due30"=>"Do 30 dní","due60"=>"31–60 dní","in_date"=>"Nad 60 dní",_=>"Neurčený"};
        }
    }
    FileInfo? LatestSharedSnapshot()
    {
        if(string.IsNullOrWhiteSpace(syncFolder))return null;
        var backups=Path.Combine(syncFolder,"Backups");
        return Directory.Exists(backups)?new DirectoryInfo(backups).GetFiles("VCK-MC-*.db").OrderByDescending(f=>f.Name,StringComparer.Ordinal).FirstOrDefault():null;
    }
    void Dashboard(TableLayoutPanel stack)
    {
#if !VCK_DEMO
        var syncCard=DashboardSectionBody();
        AddDashboardLayoutControls(stack);
        AddOperationalIndicators(stack);
        var configured=!string.IsNullOrWhiteSpace(syncFolder);
        var available=configured&&Directory.Exists(syncFolder);
        Put(syncCard,Note(!configured?"● Spoločné úložisko nie je nastavené.":available?"● SharePoint / OneDrive – lokálny priečinok dostupný; doručenie overujú hlásenia PC.":"● Spoločné úložisko nedostupné."));
        var backupLabel=Note("");Put(syncCard,backupLabel);
        void RefreshBackupLabel(){
            var backups=Path.Combine(syncFolder??"","Backups");
            var latest=available&&Directory.Exists(backups)?new DirectoryInfo(backups).GetFiles("VCK-MC-*.db").OrderByDescending(f=>f.LastWriteTimeUtc).FirstOrDefault():null;
            backupLabel.Text=latest==null?"Historická záloha zatiaľ nie je dostupná.":"Historická záloha (nie dátum aktuálnej DB): "+latest.LastWriteTime.ToString("dd.MM.yyyy HH:mm:ss");
        }
        RefreshBackupLabel();
        Put(syncCard,Note("Pracovná databáza: "+Path.GetFileName(Path.GetDirectoryName(Database))+" / "+Path.GetFileName(Database)));
        var backupStateLabel=Note(File.Exists(AutoBackupDisabled)?"Automatické zálohovanie tohto PC je vypnuté.":backupStatus);
        Put(syncCard,backupStateLabel);
        var syncStatus=Note(syncSummary);
        Put(syncCard,syncStatus);
        var cloudLabel=Note(DashboardCurrentDatabaseText(currentDbStatus));Put(syncCard,cloudLabel);
        var syncTimer=new System.Windows.Forms.Timer{Interval=15000};
        void CheckSnapshot(){
            if(busy||mirrorWorking||mailWorking||testMode)return;
            syncStatus.Text=syncSummary;cloudLabel.Text=DashboardCurrentDatabaseText(currentDbStatus);
            backupStateLabel.Text=File.Exists(AutoBackupDisabled)?"Automatické zálohovanie tohto PC je vypnuté.":backupStatus;
            try{RefreshBackupLabel();}catch{backupLabel.Text="Stav záloh sa nepodarilo načítať.";}
        }
        syncTimer.Tick+=(s,e)=>CheckSnapshot();
        syncCard.Disposed+=(s,e)=>syncTimer.Dispose();
        if(!testMode)syncTimer.Start();
        Put(syncCard,Note("Aktuálne revízie môže publikovať každý oprávnený PC. Historické zálohy sa automaticky nenačítavajú. Súbežné rozdielne revízie sa neprepisujú."));
        Put(syncCard,Note("Prehľad načítaný: "+DateTime.Now.ToString("dd.MM.yyyy HH:mm:ss")));
        var syncActions=new FlowLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=true};
        syncActions.Controls.Add(ActionButton("Obnoviť údaje",RefreshSharedNow,allowWhileBusy:true));
        if(!testMode)syncActions.Controls.Add(ActionButton("Stav synchronizácie",ShowSyncDiagnostics));
        if(IsAdmin&&!testMode){syncActions.Controls.Add(ActionButton("Podrobnosti synchronizácie",ShowSyncDiagnostics));syncActions.Controls.Add(ActionButton("Prevziať aktuálnu východiskovú DB",ChooseCurrentBaseline));syncActions.Controls.Add(ActionButton("Porovnať aktuálne PC",CompareLiveWorkstations));syncActions.Controls.Add(ActionButton("Porovnať historickú zálohu",CompareSharedOverview));}
        if(IsAdmin)syncActions.Controls.Add(ActionButton("Správa synchronizácie",()=>{Navigate("Databáza");return Task.CompletedTask;}));
        Put(syncCard,syncActions);
        AddDashboardSection(stack,"SyncTechnical","Synchronization Engine – spoločná evidencia",syncCard,DashboardLayout.TechnicalDetails,open=>SaveDashboardLayout(DashboardLayout with{TechnicalDetails=open}));
        // Dashboard uses the authenticated account and its restricted role profile.
        if(CurrentRole=="quality"){Put(stack,Note("Správa používateľských účtov."));Put(stack,ActionButton("Používatelia",()=>{Navigate("Používatelia");return Task.CompletedTask;}));return;}
#endif
        var profile=DashboardProfileFor(CurrentRole);
#if !VCK_DEMO
        if(testMode||!File.Exists(Database))
        {
            var welcome=WorkspaceCard();
            Put(welcome,Heading("Evidencia meradiel"));
            Put(welcome,Note("Prvé spustenie – zatiaľ bez databázy. Načítajte existujúcu evidenciu."));
            var actions=new FlowLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=true,Margin=new Padding(0,16,0,0)};
            if(IsAdmin){
                actions.Controls.Add(ActionButton("Načítať testovací Excel",Import));
                actions.Controls.Add(ActionButton("Nastaviť zdroj údajov",()=>{Navigate("Databáza");return Task.CompletedTask;}));
            }
            if(profile.Actions&&CanWrite)actions.Controls.Add(ActionButton("+ Nové meradlo",NewInstrument));
            if(actions.Controls.Count>0)Put(welcome,actions);
            Put(stack,welcome);
            return;
        }
#endif
        using var data=Terms();

        if(profile.Summary)
        {
            var cards=MetricGrid();
            var summary=new(string Label,int Count,Color Color)[]{
                ("V termíne",data.AsEnumerable().Count(r=>r.Field<string>("Stav termínu") is "Nad 60 dní" or "31–60 dní" or "Do 30 dní"),Color.FromArgb(28,110,66)),
                ("Po termíne",data.AsEnumerable().Count(r=>r.Field<string>("Stav termínu")=="Po termíne"),AlertRed),
                ("Neurčený termín",data.AsEnumerable().Count(r=>r.Field<string>("Stav termínu")=="Neurčený"),Muted),
                ("Vyradené",data.AsEnumerable().Count(r=>r.Field<string>("Stav termínu")=="Vyradené"),Muted)};
            foreach(var item in summary)
            {
                AddMetric(cards,item.Label,item.Count,item.Count==0?Muted:item.Color);
            }
            FitDashboardMetrics(cards);
            var total=Heading("Celkom meradiel");
            var overview=new FlowLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=true,Margin=Padding.Empty};
            total.Anchor=AnchorStyles.Left;
            total.Margin=new Padding(0,0,14,8);
            overview.Controls.Add(total);
            var totalValue=new Label{AutoSize=true,Text=data.Rows.Count.ToString(),Tag="metric",ForeColor=Navy,Margin=new Padding(0,0,0,8)};
            overview.Controls.Add(totalValue);
            Put(stack,overview);
            if(data.Rows.Count>0)Put(stack,DeadlineScale(summary[0].Count,summary[1].Count,summary[2].Count,summary[3].Count));
            Put(stack,cards);
        }
        if(profile.Alerts)DashboardAlerts(stack,data,profile.AlertList);
        if(profile.Actions)
        {
            var actionCard=WorkspaceCard();Put(actionCard,Heading("Rýchle akcie"));
            var actions=new FlowLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=true};
#if VCK_DEMO
            actions.Controls.Add(ActionButton("Obnoviť DEMO",ResetDemo));
            foreach(var target in new[]{"Meradlá","Kalibrácie","Certifikáty"})
                actions.Controls.Add(ActionButton(target,()=>{Navigate(target);return Task.CompletedTask;}));
            Put(actionCard,actions);Put(stack,actionCard);
#else
            actions.Controls.Add(ActionButton("+ Nové meradlo",NewInstrument));
            actions.Controls.Add(ActionButton("+ Nová kalibrácia",()=>NewCalibration()));
            actions.Controls.Add(ActionButton("+ Priložiť certifikát",()=>UploadAttachment()));Put(actionCard,actions);Put(stack,actionCard);
#endif
        }
        if(profile.Departments)
        {
            var departmentBody=DashboardSectionBody();
            var groups=data.AsEnumerable().GroupBy(r=>r.Field<string>("Oddelenie")??"Neurčené").OrderBy(g=>g.Key).ToArray();
            int max=Math.Max(1,groups.Select(g=>g.Count()).DefaultIfEmpty(1).Max());
            foreach(var g in groups)
            {
                Put(departmentBody,new Label{Text=g.Key+"   •   "+g.Count(),AutoSize=true,ForeColor=Ink});
                Put(departmentBody,new ProgressBar{Minimum=0,Maximum=max,Value=g.Count(),Height=16,Margin=new Padding(0,2,0,10)});
            }
            AddDashboardSection(stack,"DepartmentOverview","Meradlá podľa oddelenia",departmentBody,!DashboardLayout.DepartmentsCollapsed,open=>SaveDashboardLayout(DashboardLayout with{DepartmentsCollapsed=!open}));
        }
        if(!profile.Alerts&&!profile.Summary&&!profile.Actions&&!profile.Departments)
            Put(stack,Note("Dashboard nemá povolené bloky. Upravte ho v Nastaveniach."));
    }
    void ReadPage(TableLayoutPanel stack,string sql,string note)
    {
        Put(stack,Note(note));
        if(testMode||!File.Exists(Database)){Put(stack,Note("Najprv importujte testovaciu databázu."));return;}
        AddReadGrid(stack,Query(sql));
    }
    DataGridView AddReadGrid(TableLayoutPanel stack,DataTable data)
    {
        var view=new DataGridView{ReadOnly=true,AllowUserToAddRows=false,AllowUserToDeleteRows=false,RowHeadersVisible=false,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.DisplayedCells,AutoSizeRowsMode=DataGridViewAutoSizeRowsMode.AllCells,ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.AutoSize,BackgroundColor=Color.White,BorderStyle=BorderStyle.None,Height=Math.Max(230,content.ClientSize.Height-140),DataSource=data};
        view.DefaultCellStyle.Padding=new Padding(5,3,5,3);view.AlternatingRowsDefaultCellStyle.BackColor=Color.FromArgb(240,245,248);
        view.DataBindingComplete+=(_,_)=>ArrangeRegister(view);
        view.Disposed+=(s,e)=>data.Dispose();Put(stack,view);
        ArrangeRegister(view);
        return view;
    }
    void CalibrationPage(TableLayoutPanel stack)
    {
#if VCK_DEMO

#else
        if(CanWrite)Put(stack,ActionButton("+ Nová kalibrácia",()=>NewCalibration()));
        Put(stack,Note("Plán kalibrácií vypočítaný z posledného dátumu a intervalu."));
        if(testMode||!File.Exists(Database)){Put(stack,Note("Najprv importujte testovaciu databázu."));return;}
#endif
        var data=Terms();data.DefaultView.Sort="[Nasledujúca kalibrácia] ASC";AddReadGrid(stack,data);
    }
    void ExcelPage(TableLayoutPanel stack)
    {
        Put(stack,Note("Excel je odvodený výstup. Evidencia sa načítava z databázy, nie z Excelu."));
        if(File.Exists(Database))Put(stack,Note(LocalRecords.Pending(Database)?"Zmeny čakajú na synchronizáciu.":"Žiadne čakajúce zmeny evidencie."));
        var path=Path.Combine(Mirror,"VCK-MC.xlsx");
        Put(stack,Note(File.Exists(path)?"Posledný súbor: "+File.GetLastWriteTime(path).ToString("dd.MM.yyyy HH:mm"):"Výstup zatiaľ neexistuje."));
        Put(stack,ActionButton("Import XLSX",Import));
        Put(stack,ActionButton("Vytvoriť aktuálny Excel",async()=>await Run(()=>ExcelMirror.Publish(Database,Mirror))));
        Put(stack,ActionButton("Otvoriť Excel",()=>{if(!File.Exists(path))throw new IOException("Najprv vytvorte Excel.");Process.Start(new ProcessStartInfo(path){UseShellExecute=true});return Task.CompletedTask;}));
    }
    void SettingsPage(TableLayoutPanel stack)
    {
        Put(stack,Note("Prispôsobenie pracovného prostredia. Správa evidencie a systémové nástroje sú v Admin zóne."));
        var appearance=WorkspaceCard();
        AddZoomSettings(appearance);Put(stack,appearance);
        AddUpdateSettings(stack);
        AddThemeSettings(stack);
        AddLanguageSettings(stack);
#if !VCK_DEMO
        if(AllowedPage(CurrentRole,"Etalóny"))Put(stack,SettingsTile("Etalóny","Spoločný katalóg na SharePointe.",("Načítať katalóg","Etalóny")));
#endif
        if(!IsAdmin)return;
        var notifications=WorkspaceCard();
        Put(notifications,Heading("Upozornenia"));
        Put(notifications,Note("Termíny kalibrácií, počet týždňov a e-mailové upozornenia."));
        Put(notifications,ActionButton("Nastaviť upozornenia a e-mail",()=>{Navigate("Nastavenia upozornení");return Task.CompletedTask;}));
        Put(stack,notifications);
    }
    void ShowInstrument(string asset,bool showNotes=false)
    {
#if VCK_DEMO
        using var data=DemoRows(exact:asset);
#else
        using var data=Query("SELECT i.asset_id AS 'ID',i.name AS 'Názov',i.manufacturer AS 'Výrobca',i.serial AS 'Sériové číslo',d.name AS 'Oddelenie',i.measurement_range AS 'Merací rozsah',i.purpose AS 'Účel použitia',i.responsible_person AS 'Zodpovedná osoba',i.last_calibration AS 'Posledná kalibrácia',i.interval_months AS 'Interval (mesiace)',/*effective*/i.metrological_state AS 'Metrologický stav',/*review*/i.metrological_state AS 'Stav používania',i.metrological_state AS 'Výsledok kalibrácie',i.notes AS 'Pôvodná poznámka' FROM instrument i JOIN department d ON d.id=i.department_id WHERE i.asset_id=$asset AND "+Scope,asset);
#endif
        if(data.Rows.Count==0)return;
        AddNextCalibration(data);
        using var dialog=new EntryDialog("Karta meradla",uiZoom,readOnly:true);
        int index=0;
#if !VCK_DEMO
        string? action=null;string noteToSave="";
        if(CanWrite)dialog.AddAction(IsAdmin?"Upraviť všetky údaje":"Upraviť meradlo",()=>{action="edit";dialog.Close();});
        if(CanWrite)dialog.AddAction("Vyhodnotiť metrologický stav",()=>{action="review";dialog.Close();});
#endif
        foreach(DataColumn col in data.Columns)
        {
            if(index==5){
                dialog.Section("Použitie a kalibrácia");
#if !VCK_DEMO
                if(CanWrite)dialog.AddAction(IsAdmin?"Upraviť všetky údaje":"Upraviť meradlo",()=>{action="edit";dialog.Close();});
                if(CanWrite)dialog.AddAction("Vyhodnotiť metrologický stav",()=>{action="review";dialog.Close();});
#endif
            }
            var raw=data.Rows[0][col];var value=raw is DateTime date?date.ToString("dd.MM.yyyy"):Convert.ToString(raw);
            if(col.ColumnName is ("Metrologický stav" or "Stav používania" or "Výsledok kalibrácie")&&!string.IsNullOrWhiteSpace(value))value=MetroText(value);
            dialog.TextField("detail"+index++,col.ColumnName,string.IsNullOrWhiteSpace(value)?"Neurčené":value);
        }
        dialog.Section("História kalibrácií");
#if VCK_DEMO
        var row=data.Rows[0];
        dialog.ReadField("calhistory",row["Posledná kalibrácia"].ToString()!,DemoResult(row));
        if(HasCertificate(row))
            dialog.AddAction("PDF certifikát",async ()=>await DemoCertificate(row,dialog));
#else
        using(var history=Query("SELECT c.calibration_date,c.result,coalesce(c.certificate_number,'') FROM calibration c JOIN instrument i ON i.id=c.instrument_id WHERE i.asset_id=$asset AND "+Scope+" ORDER BY c.calibration_date DESC,c.id DESC",asset)){
            int n=0;foreach(DataRow r in history.Rows)dialog.ReadField("calhistory"+n++,Convert.ToString(r[0])??"",Convert.ToString(r[1])+" | "+Convert.ToString(r[2]));
        }
        dialog.Section("História vyhodnotení");
        var assessments=LocalRecords.GetReviewHistory(Database,asset);
        if(assessments.Length==0)dialog.ReadField("no-review","Vyhodnotenie","Zatiaľ nebolo vykonané.");
        int ri=0;
        foreach(var assessment in assessments){
            var local=DateTimeOffset.TryParse(assessment.At,out var stamp)?stamp.ToLocalTime().ToString("dd.MM.yyyy HH:mm"):assessment.At;
            var desc=MetroText(assessment.BeforeState)+" → "+MetroText(assessment.State);
            if(!string.IsNullOrWhiteSpace(assessment.Restriction))desc+="\r\nPopis obmedzenia: "+assessment.Restriction;
            if(!string.IsNullOrWhiteSpace(assessment.Reason))desc+="\r\nPoznámka: "+assessment.Reason;
            dialog.NoteField("reviewhist"+ri++,local+" | "+assessment.Author,desc,true);
        }
        foreach(var reset in LocalRecords.GetReviewResetHistory(Database,asset))
            dialog.NoteField("reviewreset"+ri++,reset.Time+" | "+reset.Actor,MetroText(reset.Before)+" → Nevyhodnotené\r\n"+reset.Reason,true);
        dialog.Section("Poznámky");
        if(assessments.FirstOrDefault() is {} evaluation&&!string.IsNullOrWhiteSpace(evaluation.Reason))dialog.NoteField("assessment-note","Posledná poznámka vyhodnotenia | "+evaluation.Author,evaluation.Reason,true);
        if(CanWrite){
            dialog.NoteField("newnote","Nová poznámka (udalosti, poruchy, dôvod opakovanej kontroly)","",false);
            dialog.AddAction("Uložiť poznámku",()=>{
                noteToSave=dialog.Value("newnote");
                if(string.IsNullOrWhiteSpace(noteToSave)){UiLanguage.Message(dialog,"Najprv napíšte poznámku.","Poznámky",MessageBoxButtons.OK,MessageBoxIcon.Warning);return;}
                action="note";dialog.Close();
            });
        }
        int noteIndex=0;
        foreach(var note in LocalRecords.GetInstrumentNotes(Database,asset)){
            var local=DateTimeOffset.TryParse(note.At,out var timestamp)?timestamp.ToLocalTime().ToString("dd.MM.yyyy HH:mm"):note.At;
            dialog.NoteField("note"+noteIndex++,local+" | "+note.Author,note.Text,true);
        }
        if(noteIndex==0)dialog.ReadField("none","História poznámok","Zatiaľ bez záznamov.");
        dialog.Section("Akcie");
        if(CanWrite){
        dialog.AddAction("Upraviť meradlo",()=>{action="edit";dialog.Close();});
        dialog.AddAction("Nová kalibrácia",()=>{action="cal";dialog.Close();});
        dialog.AddAction("Priložiť súbor",()=>{action="upload";dialog.Close();});}
        dialog.AddAction("Certifikáty a prílohy",()=>{action="cert";dialog.Close();});
#endif
        if(showNotes)dialog.SelectSection("Poznámky");
        dialog.ShowDialog(this);
#if !VCK_DEMO
        if(action=="cert")BeginInvoke(new Action(async()=>{
            try{
                if(AttachmentTableExists()){
                    using var files=Query("SELECT a.id,a.filename FROM local_attachment a JOIN instrument i ON i.id=a.instrument_id WHERE i.asset_id=$asset AND "+Scope+" ORDER BY a.id DESC",asset);
                    if(files.Rows.Count==1&&string.Equals(Path.GetExtension(Convert.ToString(files.Rows[0][1])),".pdf",StringComparison.OrdinalIgnoreCase)){
                        var file=ReadScopedAttachment(Convert.ToInt64(files.Rows[0][0]));
                        await CertificatePreview.ShowAsync(this,file.Name,file.Bytes);return;
                    }
                }
                certificateAssetFilter=asset;Navigate("Certifikáty");
            }catch(Exception ex){UiLanguage.Message(this,ex.Message,"VCK-METROLOGY CENTER",MessageBoxButtons.OK,MessageBoxIcon.Error);}
        }));
        else if(action!=null)BeginInvoke(new Action(async()=>{
            try{if(action=="edit")await EditInstrument(asset);else if(action=="review")await EditManualReview(asset);else if(action=="cal")await NewCalibration(asset);else if(action=="note"){await AfterWrite(()=>LocalRecords.AddInstrumentNote(Database,asset,noteToSave));ShowInstrument(asset,true);}else await UploadAttachment(asset);}
            catch(Exception ex){UiLanguage.Message(this,ex.Message,"VCK-METROLOGY CENTER",MessageBoxButtons.OK,MessageBoxIcon.Error);}
        }));
#endif
    }
}
