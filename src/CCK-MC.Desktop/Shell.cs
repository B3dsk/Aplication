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
    readonly string[] pages=["Dashboard","Meradlá","Kalibrácie","Príjem / výdaj","Certifikáty","Oddelenia","Excel Sync","Audit trail","Nastavenia"];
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
        var navWidth=Math.Max((int)(158*factor*DeviceDpi/96f),width+30);
        navWidth=Math.Min(navWidth,Math.Max(135,ClientSize.Width/3));
        shell.ColumnStyles[0].Width=navWidth;
        foreach(var b in navButtons.Values){b.Font=font;b.MinimumSize=new Size(Math.Max(90,navWidth-30),0);}
    }
    void Navigate(string target)
    {
        if(busy&&target!=page)return;
        page=target;
        foreach(var (key,b) in navButtons){b.BackColor=key==page?Navy:Color.FromArgb(230,237,243);b.ForeColor=key==page?Color.White:Ink;}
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
                case "Audit trail": ReadPage(stack,"SELECT occurred_at AS 'Čas UTC',actor AS 'Používateľ',entity_type AS 'Typ',entity_key AS 'ID',action AS 'Operácia' FROM audit_log ORDER BY id DESC","Záznamy importu a zmien. Úplný audit bude rozšírený.");break;
                case "Excel Sync": ExcelPage(stack);break;
                case "Nastavenia": SettingsPage(stack);break;
            }
        }catch(Exception ex){Put(stack,Note("Chyba pri načítaní: "+ex.Message));}
        state.Text="Lokálny vývojový režim – "+page;
        surface.AutoScrollPosition=Point.Empty;
    }
    static void Put(TableLayoutPanel stack,Control control)
    {
        int row=stack.RowCount++;stack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        control.Dock=DockStyle.Top;stack.Controls.Add(control,0,row);
    }
    Label Heading(string text)=>new(){Text=text,AutoSize=true,Font=title.Font,ForeColor=Navy,Margin=new Padding(0,0,0,12)};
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
        if(testMode||!File.Exists(Database))
        {
            Put(stack,Note("Zatiaľ bez databázy. Pridajte meradlo alebo importujte testovací Excel."));
            Put(stack,ActionButton("+ Nové meradlo",NewInstrument));
            Put(stack,ActionButton("Importovať testovací Excel",Import));return;
        }
        using var data=Terms();
        var cards=new FlowLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=true,Margin=new Padding(0,0,0,12)};
        var summary=new(string Label,int Count,Color Color)[]{
            ("Celkom meradiel",data.Rows.Count,Navy),
            ("V termíne",data.AsEnumerable().Count(r=>r.Field<string>("Stav termínu") is "Nad 60 dní" or "31–60 dní" or "Do 30 dní"),Color.FromArgb(28,110,66)),
            ("Do 30 dní",data.AsEnumerable().Count(r=>r.Field<string>("Stav termínu")=="Do 30 dní"),Color.FromArgb(155,84,12)),
            ("Po termíne",data.AsEnumerable().Count(r=>r.Field<string>("Stav termínu")=="Po termíne"),Color.FromArgb(169,42,38)),
            ("Neurčený termín",data.AsEnumerable().Count(r=>r.Field<string>("Stav termínu")=="Neurčený"),Muted),
            ("Vyradené",data.AsEnumerable().Count(r=>r.Field<string>("Stav termínu")=="Vyradené"),Muted)};
        foreach(var item in summary)
        {
            var card=new TableLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,ColumnCount=1,Padding=new Padding(12),Margin=new Padding(0,0,10,10),BackColor=Color.FromArgb(240,245,248),MinimumSize=new Size(145,0)};
            Put(card,new Label{Text=item.Label,AutoSize=true,ForeColor=Muted});
            Put(card,new Label{Text=item.Count.ToString(),AutoSize=true,ForeColor=item.Color,Font=title.Font});
            cards.Controls.Add(card);
        }
        Put(stack,cards);
        Put(stack,ActionButton("+ Nové meradlo",NewInstrument));
        Put(stack,ActionButton("+ Nová kalibrácia",()=>NewCalibration()));
        Put(stack,ActionButton("+ Priložiť certifikát",()=>UploadAttachment()));
        Put(stack,Note("Termíny kalibrácie sú nezávislé od metrologického stavu. Blízke termíny sú podmnožinou meradiel v termíne."));
        Put(stack,Heading("Meradlá podľa oddelenia"));
        var groups=data.AsEnumerable().GroupBy(r=>r.Field<string>("Oddelenie")??"Neurčené").OrderBy(g=>g.Key).ToArray();
        int max=Math.Max(1,groups.Select(g=>g.Count()).DefaultIfEmpty(1).Max());
        foreach(var g in groups)
        {
            Put(stack,new Label{Text=g.Key+"   •   "+g.Count(),AutoSize=true,ForeColor=Ink});
            Put(stack,new ProgressBar{Minimum=0,Maximum=max,Value=g.Count(),Height=16,Margin=new Padding(0,2,0,10)});
        }
        Put(stack,Note(File.Exists(Path.Combine(Mirror,"CCK-MC_Evidencia.xlsx"))?"Excelová evidencia existuje. Aktuálnosť overte v Excel Sync.":"Excelová evidencia zatiaľ neexistuje."));
        Put(stack,ActionButton("Prejsť na evidenciu meradiel",()=>{Navigate("Meradlá");return Task.CompletedTask;}));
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
        Put(stack,Note("Škálovanie rozhrania nezávislé od Windows DPI."));
        var f=new FlowLayoutPanel{AutoSize=true,WrapContents=true};f.Controls.Add(zoomLabel);f.Controls.Add(zoom);Put(stack,f);
        Put(stack,Note("Databáza: "+Database));
        Put(stack,Note("Webový modul pozastavený. Lokálny testovací režim bez produkčných oprávnení."));
    }
    void ShowInstrument(string asset)
    {
        using var data=Query("SELECT i.asset_id AS 'ID',i.name AS 'Názov',i.manufacturer AS 'Výrobca',i.serial AS 'Sériové číslo',d.name AS 'Oddelenie',i.measurement_range AS 'Merací rozsah',i.purpose AS 'Účel použitia',i.responsible_person AS 'Zodpovedná osoba',i.last_calibration AS 'Posledná kalibrácia',i.interval_months AS 'Interval (mesiace)',i.metrological_state AS 'Metrologický stav' FROM instrument i JOIN department d ON d.id=i.department_id WHERE i.asset_id=$asset",asset);
        if(data.Rows.Count==0)return;
        AddNextCalibration(data);
        using var dialog=new Form{Text="Karta meradla – "+asset,StartPosition=FormStartPosition.CenterParent,Size=new Size(650,690),MinimumSize=new Size(420,400),Font=layout.Font,AutoScaleMode=AutoScaleMode.Dpi,BackColor=Color.White};
        var scroll=new Panel{Dock=DockStyle.Fill,AutoScroll=true};dialog.Controls.Add(scroll);
        var form=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,ColumnCount=2,Padding=new Padding(18)};
        form.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,42));form.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,58));scroll.Controls.Add(form);
        foreach(DataColumn col in data.Columns)
        {
            var raw=data.Rows[0][col];var value=raw is DateTime date?date.ToString("dd.MM.yyyy"):Convert.ToString(raw);
            int row=form.RowCount++;form.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            form.Controls.Add(new Label{Text=col.ColumnName,AutoSize=true,ForeColor=Muted,Margin=new Padding(3,8,3,8)},0,row);
            form.Controls.Add(new TextBox{Text=string.IsNullOrWhiteSpace(value)?"Neurčené":value,ReadOnly=true,Dock=DockStyle.Top,Margin=new Padding(3,5,3,5)},1,row);
        }
        var actions=new FlowLayoutPanel{AutoSize=true,WrapContents=true,Dock=DockStyle.Top};
        actions.Controls.Add(ActionButton("Nová kalibrácia",async()=>{dialog.Close();await NewCalibration(asset);}));
        actions.Controls.Add(ActionButton("Priložiť súbor",async()=>{dialog.Close();await UploadAttachment(asset);}));
        actions.Controls.Add(ActionButton("Certifikáty a prílohy",()=>{dialog.Close();Navigate("Certifikáty");return Task.CompletedTask;}));
        int actionRow=form.RowCount++;form.RowStyles.Add(new RowStyle(SizeType.AutoSize));form.Controls.Add(actions,0,actionRow);form.SetColumnSpan(actions,2);
        int end=form.RowCount++;var close=new Button{Text="Zavrieť",AutoSize=true,DialogResult=DialogResult.OK,Margin=new Padding(3,12,3,3)};form.Controls.Add(close,1,end);dialog.AcceptButton=close;dialog.ShowDialog(this);
    }
}
