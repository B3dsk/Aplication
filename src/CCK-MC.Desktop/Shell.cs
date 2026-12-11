using System.Data;
using System.Diagnostics;
using Microsoft.Data.Sqlite;
using CckMc;
namespace CckMc.Desktop;

internal sealed partial class MainWindow
{
    readonly TableLayoutPanel shell=new(){Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,Margin=Padding.Empty};
    readonly FlowLayoutPanel navigation=new(){Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true,BackColor=Color.FromArgb(230,237,243),Padding=new Padding(8)};
    readonly Panel surface=new(){Dock=DockStyle.Fill,AutoScroll=true,BackColor=Color.White};
    readonly Dictionary<string,Button> navButtons=new();
    string page="Dashboard";
    readonly string[] pages=["Dashboard","Upozornenia","Meradlá","Kalibrácie","Certifikáty","Príjem / výdaj","Oddelenia","Nastavenia"];
    void BuildShell()
    {
        shell.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,190));
        shell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        shell.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        foreach(var name in pages)
        {
            var b=new Button{Text=name,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,TextAlign=ContentAlignment.MiddleLeft,FlatStyle=FlatStyle.Flat,Padding=new Padding(10,8,10,8),Margin=new Padding(0,0,0,5),ForeColor=Ink,BackColor=Color.FromArgb(230,237,243)};
            b.FlatAppearance.BorderSize=0;
            b.Click+=(s,e)=>{if(!busy)Navigate(name);};
            navButtons[name]=b;navigation.Controls.Add(b);
        }
        // Keep the existing data grid confined to the register page.
        content.Controls.Add(surface);
        shell.Controls.Add(navigation,0,0);shell.Controls.Add(layout,1,0);Controls.Add(shell);
        grid.CellDoubleClick+=(s,e)=>{if(!busy&&page=="Meradlá"&&e.RowIndex>=0&&grid.Rows[e.RowIndex].Cells["ID"].Value is string id)ShowInstrument(id);};
    }
    void ApplyShellZoom(Font font,float factor)
    {
        var width=navButtons.Values.Select(b=>TextRenderer.MeasureText(b.Text,font).Width+44).DefaultIfEmpty(150).Max();
        var navWidth=Math.Max(155,width+22);
        navWidth=Math.Min(navWidth,Math.Max(135,ClientSize.Width/4));
        shell.ColumnStyles[0].Width=navWidth;
        foreach(var b in navButtons.Values){b.Font=font;b.MinimumSize=new Size(Math.Max(90,navWidth-30),0);}
    }
    void Navigate(string target)
    {
        if(busy&&target!=page)return;
        page=target;
        foreach(var (key,b) in navButtons){bool selected=key==page||(key=="Nastavenia"&&page is "Import / Export" or "Audit trail" or "Editor dashboardu" or "Databáza");b.BackColor=selected?Navy:Color.FromArgb(230,237,243);b.ForeColor=selected?Color.White:Ink;}
        tools.Visible=page=="Meradlá";
        // Settings controls are reparented, not destroyed on navigation.
        zoomLabel.Parent?.Controls.Remove(zoomLabel);zoom.Parent?.Controls.Remove(zoom);
        foreach(Control child in surface.Controls.Cast<Control>().ToArray()){surface.Controls.Remove(child);child.Dispose();}
        if(page=="Meradlá"){surface.Visible=false;LoadRows();return;}
        grid.Visible=false;empty.Visible=false;surface.Visible=true;surface.BringToFront();
        var stack=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,ColumnCount=1,Padding=new Padding(16),Margin=Padding.Empty};
        stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));surface.Controls.Add(stack);
        Put(stack,Heading(page=="Dashboard"?"Prehľad meradiel":page));
        try{
            switch(page)
            {
                case "Dashboard": Dashboard(stack);break;
                case "Kalibrácie": CalibrationPage(stack);break;
                case "Príjem / výdaj": ReadPage(stack,"SELECT receipt_number AS 'Číslo príjmu', received_on AS 'Prijaté',instrument_name AS 'Meradlo',quantity AS 'Počet',workflow_state AS 'Stav',released_on AS 'Vydané' FROM receipt ORDER BY received_on DESC","Zobrazenie existujúcich príjmov a výdajov; zadávanie ešte nie je dostupné.");break;
                case "Certifikáty": CertificatePage(stack);break;
                case "Oddelenia": ReadPage(stack,"SELECT d.name AS 'Oddelenie',COUNT(i.id) AS 'Počet meradiel' FROM department d LEFT JOIN instrument i ON i.department_id=d.id GROUP BY d.id ORDER BY d.name","Prehľad priradenia meradiel.");break;
                case "Audit trail": Put(stack,ActionButton("Späť do nastavení",()=>{Navigate("Nastavenia");return Task.CompletedTask;}));ReadPage(stack,"SELECT occurred_at AS 'Čas UTC',actor AS 'Používateľ',entity_type AS 'Typ',entity_key AS 'ID',action AS 'Operácia' FROM audit_log ORDER BY id DESC","Záznamy importu a zmien. Úplný audit bude rozšírený.");break;
                case "Import / Export": Put(stack,ActionButton("Späť do nastavení",()=>{Navigate("Nastavenia");return Task.CompletedTask;}));ExcelPage(stack);break;
                case "Upozornenia": AlertsPage(stack);break;
                case "Nastavenia": SettingsPage(stack);break;
                case "Editor dashboardu": DashboardEditor(stack);break;
                case "Databáza": DataSettingsPage(stack);break;
            }
        }catch(Exception ex){Put(stack,Note("Chyba pri načítaní: "+ex.Message));}
        ApplyPageTypography(surface,BodyFont);
        state.Text="Lokálny vývojový režim – "+page;
        surface.AutoScrollPosition=Point.Empty;
    }
    void ApplyPageTypography(Control control,Font body)
    {
        if(control is Label label&&label.Tag is string tag&&tag=="heading")control.Font=MakeFont(Math.Clamp(body.SizeInPoints*1.35f,14f,28f),FontStyle.Bold);
        else if(control is Label metric&&metric.Tag is string metricTag&&metricTag=="metric")control.Font=MakeFont(Math.Clamp(body.SizeInPoints*1.55f,15f,32f),FontStyle.Bold);
        else control.Font=body;
        if(control is DataGridView view){view.DefaultCellStyle.Font=body;view.ColumnHeadersDefaultCellStyle.Font=MakeFont(body.SizeInPoints,FontStyle.Bold);view.RowHeadersDefaultCellStyle.Font=body;}
        foreach(Control child in control.Controls)ApplyPageTypography(child,body);
    }
    static void Put(TableLayoutPanel stack,Control control)
    {
        int row=stack.RowCount++;stack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        control.Dock=DockStyle.Top;stack.Controls.Add(control,0,row);
    }
    Label Heading(string text)=>new(){Text=text,Tag="heading",AutoSize=true,Font=title.Font,ForeColor=Navy,Margin=new Padding(0,0,0,12)};
    Label Note(string text)=>new(){Text=text,AutoSize=true,ForeColor=Muted,MaximumSize=new Size(Math.Max(200,content.ClientSize.Width-65),0),Margin=new Padding(0,0,0,12)};
    Button ActionButton(string text,Func<Task> action)
    {
        var b=new Button{Text=text,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Padding=new Padding(10,7,10,7),Margin=new Padding(0,0,8,8)};
        b.Click+=async(s,e)=>{if(busy)return;try{await action();}catch(Exception ex){MessageBox.Show(this,ex.Message,"CCK-MC",MessageBoxButtons.OK,MessageBoxIcon.Error);}};
        return b;
    }
    DataTable Query(string sql,string? asset=null)
    {
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=Database,Mode=SqliteOpenMode.ReadOnly}.ToString());
        db.Open();using var cmd=db.CreateCommand();cmd.CommandText=sql;
        if(asset!=null)cmd.Parameters.AddWithValue("$asset",asset);
        using var r=cmd.ExecuteReader();var table=new DataTable();table.Load(r);return table;
    }
    DataTable Terms()
    {
        var table=Query("SELECT i.asset_id AS 'ID',i.name AS 'Meradlo',d.name AS 'Oddelenie',i.last_calibration AS 'Posledná kalibrácia',i.interval_months AS 'Interval (mesiace)',i.metrological_state AS 'Metrologický stav' FROM instrument i JOIN department d ON d.id=i.department_id ORDER BY i.asset_id");
        AddNextCalibration(table);
        table.Columns.Add("Stav termínu",typeof(string));
        foreach(DataRow row in table.Rows)
        {
            DateOnly? due=row["Nasledujúca kalibrácia"] is DateTime dt?DateOnly.FromDateTime(dt):null;
            row["Stav termínu"]=Convert.ToString(row["Metrologický stav"])=="retired"?"Vyradené":CckMc.Program.DueState(due,DateOnly.FromDateTime(DateTime.Today)) switch{"overdue"=>"Po termíne","due30"=>"Do 30 dní","due60"=>"31–60 dní","in_date"=>"Nad 60 dní",_=>"Neurčený"};
        }
        return table;
    }
    void Dashboard(TableLayoutPanel stack)
    {
        // Until account authentication is implemented this is the local administrator DEV profile only.
        var profile=DashboardProfileFor("admin");
        if(testMode||!File.Exists(Database))
        {
            Put(stack,Note("Prvé spustenie – zatiaľ bez databázy. Načítajte existujúcu evidenciu."));
            Put(stack,ActionButton("Načítať testovací Excel",Import));
            Put(stack,ActionButton("Nastaviť zdroj údajov",()=>{Navigate("Databáza");return Task.CompletedTask;}));
            if(profile.Actions)Put(stack,ActionButton("+ Nové meradlo",NewInstrument));
            return;
        }
        using var data=Terms();
        if(profile.Alerts)DashboardAlerts(stack,data,profile.AlertList);
        if(profile.Summary)
        {
            var cards=new FlowLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=true,Margin=new Padding(0,0,0,12)};
            var summary=new(string Label,int Count,Color Color)[]{
                ("Celkom meradiel",data.Rows.Count,Navy),
                ("V termíne",data.AsEnumerable().Count(r=>r.Field<string>("Stav termínu") is "Nad 60 dní" or "31–60 dní" or "Do 30 dní"),Color.FromArgb(28,110,66)),
                ("Neurčený termín",data.AsEnumerable().Count(r=>r.Field<string>("Stav termínu")=="Neurčený"),Muted),
                ("Vyradené",data.AsEnumerable().Count(r=>r.Field<string>("Stav termínu")=="Vyradené"),Muted)};
            foreach(var item in summary)
            {
                var card=new TableLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,ColumnCount=1,Padding=new Padding(12),Margin=new Padding(0,0,10,10),BackColor=Color.FromArgb(240,245,248),MinimumSize=new Size(145,0)};
                Put(card,new Label{Text=item.Label,AutoSize=true,ForeColor=Muted});
                Put(card,new Label{Text=item.Count.ToString(),Tag="metric",AutoSize=true,ForeColor=item.Color});
                cards.Controls.Add(card);
            }
            Put(stack,Heading("Základný prehľad"));Put(stack,cards);
        }
        if(profile.Actions)
        {
            Put(stack,Heading("Rýchle akcie"));
            var actions=new FlowLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=true};
            actions.Controls.Add(ActionButton("+ Nové meradlo",NewInstrument));
            actions.Controls.Add(ActionButton("+ Nová kalibrácia",()=>NewCalibration()));
            actions.Controls.Add(ActionButton("+ Priložiť certifikát",()=>UploadAttachment()));Put(stack,actions);
        }
        if(profile.Departments)
        {
            Put(stack,Heading("Meradlá podľa oddelenia"));
            var groups=data.AsEnumerable().GroupBy(r=>r.Field<string>("Oddelenie")??"Neurčené").OrderBy(g=>g.Key).ToArray();
            int max=Math.Max(1,groups.Select(g=>g.Count()).DefaultIfEmpty(1).Max());
            foreach(var g in groups)
            {
                Put(stack,new Label{Text=g.Key+"   •   "+g.Count(),AutoSize=true,ForeColor=Ink});
                Put(stack,new ProgressBar{Minimum=0,Maximum=max,Value=g.Count(),Height=16,Margin=new Padding(0,2,0,10)});
            }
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
    void AddReadGrid(TableLayoutPanel stack,DataTable data)
    {
        var view=new DataGridView{ReadOnly=true,AllowUserToAddRows=false,AllowUserToDeleteRows=false,RowHeadersVisible=false,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.DisplayedCells,AutoSizeRowsMode=DataGridViewAutoSizeRowsMode.AllCells,ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.AutoSize,BackgroundColor=Color.White,BorderStyle=BorderStyle.None,Height=Math.Max(230,content.ClientSize.Height-140),DataSource=data};
        view.DefaultCellStyle.Padding=new Padding(5,3,5,3);view.AlternatingRowsDefaultCellStyle.BackColor=Color.FromArgb(240,245,248);
        if(view.Columns["Nasledujúca kalibrácia"] is DataGridViewColumn c){c.DefaultCellStyle.Format="dd.MM.yyyy";c.DefaultCellStyle.NullValue="Neurčená";}
        view.Disposed+=(s,e)=>data.Dispose();Put(stack,view);
    }
    void CalibrationPage(TableLayoutPanel stack)
    {
        Put(stack,ActionButton("+ Nová kalibrácia",()=>NewCalibration()));
        Put(stack,Note("Plán kalibrácií vypočítaný z posledného dátumu a intervalu."));
        if(testMode||!File.Exists(Database)){Put(stack,Note("Najprv importujte testovaciu databázu."));return;}
        var data=Terms();data.DefaultView.Sort="[Nasledujúca kalibrácia] ASC";AddReadGrid(stack,data);
    }
    void ExcelPage(TableLayoutPanel stack)
    {
        Put(stack,Note("Excel je odvodený výstup. Evidencia sa načítava z databázy, nie z Excelu."));
        if(File.Exists(Database))Put(stack,Note(LocalRecords.Pending(Database)?"Zmeny čakajú na synchronizáciu.":"Žiadne čakajúce zmeny evidencie."));
        var path=Path.Combine(Mirror,"CCK-MC_Evidencia.xlsx");
        Put(stack,Note(File.Exists(path)?"Posledný súbor: "+File.GetLastWriteTime(path).ToString("dd.MM.yyyy HH:mm"):"Výstup zatiaľ neexistuje."));
        Put(stack,ActionButton("Import XLSX",Import));
        Put(stack,ActionButton("Vytvoriť aktuálny Excel",async()=>await Run(()=>ExcelMirror.Publish(Database,Mirror))));
        Put(stack,ActionButton("Otvoriť Excel",()=>{if(!File.Exists(path))throw new IOException("Najprv vytvorte Excel.");Process.Start(new ProcessStartInfo(path){UseShellExecute=true});return Task.CompletedTask;}));
    }
    void SettingsPage(TableLayoutPanel stack)
    {
        AddAlertSettings(stack);
        Put(stack,Heading("Vzhľad aplikácie"));
        Put(stack,Note("Škálovanie rozhrania nezávislé od Windows DPI."));
        var f=new FlowLayoutPanel{AutoSize=true,WrapContents=true};f.Controls.Add(zoomLabel);f.Controls.Add(zoom);Put(stack,f);
        Put(stack,Heading("Správa systému"));
        Put(stack,ActionButton("Databáza, zdroj údajov a reset",()=>{Navigate("Databáza");return Task.CompletedTask;}));
        Put(stack,ActionButton("Editor dashboardu – viditeľnosť podľa rolí",()=>{Navigate("Editor dashboardu");return Task.CompletedTask;}));
        Put(stack,ActionButton("Import / Export (Excel)",()=>{Navigate("Import / Export");return Task.CompletedTask;}));
        Put(stack,ActionButton("Audit trail – história zmien",()=>{Navigate("Audit trail");return Task.CompletedTask;}));
        Put(stack,Note("Databáza: "+Database));
        Put(stack,Note("Webový modul pozastavený. Lokálny testovací režim bez produkčných oprávnení."));
    }
    void ShowInstrument(string asset)
    {
        using var data=Query("SELECT i.asset_id AS 'ID',i.name AS 'Názov',i.manufacturer AS 'Výrobca',i.serial AS 'Sériové číslo',d.name AS 'Oddelenie',i.measurement_range AS 'Merací rozsah',i.purpose AS 'Účel použitia',i.responsible_person AS 'Zodpovedná osoba',i.last_calibration AS 'Posledná kalibrácia',i.interval_months AS 'Interval (mesiace)',i.metrological_state AS 'Metrologický stav' FROM instrument i JOIN department d ON d.id=i.department_id WHERE i.asset_id=$asset",asset);
        if(data.Rows.Count==0)return;
        AddNextCalibration(data);
        using var dialog=new EntryDialog("Karta meradla",uiZoom,readOnly:true);
        int index=0;
        foreach(DataColumn col in data.Columns)
        {
            if(index==5)dialog.Section("Použitie a kalibrácia");
            var raw=data.Rows[0][col];var value=raw is DateTime date?date.ToString("dd.MM.yyyy"):Convert.ToString(raw);
            dialog.TextField("detail"+index++,col.ColumnName,string.IsNullOrWhiteSpace(value)?"Neurčené":value);
        }
        dialog.Section("Akcie");
        string? action=null;
        dialog.AddAction("Nová kalibrácia",()=>{action="cal";dialog.Close();});
        dialog.AddAction("Priložiť súbor",()=>{action="upload";dialog.Close();});
        dialog.AddAction("Certifikáty a prílohy",()=>{action="cert";dialog.Close();});
        dialog.ShowDialog(this);
        if(action=="cert")Navigate("Certifikáty");
        else if(action!=null)BeginInvoke(new Action(async()=>{
            try{if(action=="cal")await NewCalibration(asset);else await UploadAttachment(asset);}
            catch(Exception ex){MessageBox.Show(this,ex.Message,"CCK-MC",MessageBoxButtons.OK,MessageBoxIcon.Error);}
        }));
    }
}
