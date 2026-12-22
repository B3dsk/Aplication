using System.Data;
using System.Globalization;
namespace CckMc.Desktop;

internal sealed partial class MainWindow
{
    static readonly Color AlertRed=Color.FromArgb(166,33,40);
    static readonly Color AlertPale=Color.FromArgb(253,238,238);
    int alertWeeks=3;
    string alertFilter="Všetky upozornenia";
    string alertDepartment="";
    string AlertSettingsFile=>Path.Combine(root,"alert-weeks.txt");
    void LoadAlertSettings()
    {
        try{
            if(File.Exists(AlertSettingsFile)&&int.TryParse(File.ReadAllText(AlertSettingsFile),out int saved)&&saved is >=1 and <=52)alertWeeks=saved;
        }catch(IOException){/* Default remains usable. */}
        catch(UnauthorizedAccessException){/* Default remains usable. */}
    }
    void SaveAlertSettings(int weeks)
    {
        if(weeks is <1 or >52)throw new ArgumentOutOfRangeException(nameof(weeks));
        if(!testMode){
            Directory.CreateDirectory(root);
            var temp=AlertSettingsFile+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{File.WriteAllText(temp,weeks.ToString(CultureInfo.InvariantCulture));File.Move(temp,AlertSettingsFile,true);}
            finally{if(File.Exists(temp))File.Delete(temp);}
        }
        alertWeeks=weeks;
    }
    void AddAlertSettings(TableLayoutPanel stack)
    {
        Put(stack,Heading("Upozornenia na kalibrácie"));
        Put(stack,Note("Nastavte, koľko týždňov pred termínom sa má meradlo zobrazovať červenou farbou. Meradlá po termíne sa zobrazujú vždy."));
        var choose=new NumericUpDown{Minimum=1,Maximum=52,Value=alertWeeks,Width=100,ThousandsSeparator=false};
        var row=new FlowLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=true};
        row.Controls.Add(new Label{Text="Upozorniť vopred (týždne):",AutoSize=true,Margin=new Padding(0,8,8,0)});
        row.Controls.Add(choose);
        foreach(var preset in new[]{2,3,6})
        {
            var weeks=preset;
            row.Controls.Add(ActionButton(weeks+" týž.",()=>{choose.Value=weeks;return Task.CompletedTask;}));
        }
        Put(stack,row);
        Put(stack,ActionButton("Uložiť nastavenie upozornení",()=>{
            SaveAlertSettings((int)choose.Value);
            RefreshSidebarCounts();
            state.Text="Upozornenia uložené: "+alertWeeks+" týž. ("+(alertWeeks*7)+" dní).";
            return Task.CompletedTask;
        }));
        Put(stack,Note("Nastavenie je lokálne, uchováva sa aj po reštarte."));
        AddMailSettings(stack);
    }
    internal static string AlertStatus(DateOnly? due,string? metrologicalState,DateOnly today,int weeks)
    {
        if(metrologicalState=="retired")return "Vyradené";
        if(due==null)return "Neurčený termín";
        int days=due.Value.DayNumber-today.DayNumber;
        return days<0?"Po termíne":days<=weeks*7?"Končí kalibrácia":"Mimo prahu";
    }
    static string AlertRemaining(int days)=>days switch
    {
        <0=>"Po termíne "+(-days)+" dní",
        0=>"Končí dnes",
        _=>"Zostáva "+days+" dní"
    };
    DataTable AlertData(DataTable terms,DateOnly today,int weeks)
    {
        var result=new DataTable();
        result.Columns.Add("ID",typeof(string));result.Columns.Add("Meradlo",typeof(string));
        result.Columns.Add("Oddelenie",typeof(string));result.Columns.Add("Nasledujúca kalibrácia",typeof(DateTime));
        result.Columns.Add("Zostáva dní",typeof(int));result.Columns.Add("Upozornenie",typeof(string));
        result.Columns.Add("Detail termínu",typeof(string));
        foreach(DataRow r in terms.Rows)
        {
            var date=r["Nasledujúca kalibrácia"] is DateTime d?DateOnly.FromDateTime(d):(DateOnly?)null;
            var status=AlertStatus(date,Convert.ToString(r["Metrologický stav"]),today,weeks);
            if(status is "Vyradené" or "Mimo prahu")continue;
            int? days=date.HasValue?date.Value.DayNumber-today.DayNumber:null;
            result.Rows.Add(r["ID"],r["Meradlo"],r["Oddelenie"],date.HasValue?(object)date.Value.ToDateTime(TimeOnly.MinValue):DBNull.Value,
                days.HasValue?(object)days.Value:DBNull.Value,status,days.HasValue?AlertRemaining(days.Value):"Chýba dátum alebo interval");
        }
        return result;
    }
    static IEnumerable<DataRow> OrderedAlerts(DataTable data)=>data.AsEnumerable().OrderBy(r=>r.IsNull("Zostáva dní")?int.MaxValue:r.Field<int>("Zostáva dní")).ThenBy(r=>r.Field<string>("ID"));
    void OpenAlerts(string filter)
    {
        alertFilter=filter;alertDepartment="";Navigate("Upozornenia");
    }
    void DashboardAlerts(TableLayoutPanel stack,DataTable terms,bool showList)
    {
        using var alerts=AlertData(terms,DateOnly.FromDateTime(DateTime.Today),alertWeeks);
        var overdue=alerts.AsEnumerable().Count(r=>r.Field<string>("Upozornenie")=="Po termíne");
        var soon=alerts.AsEnumerable().Count(r=>r.Field<string>("Upozornenie")=="Končí kalibrácia");
        Put(stack,Heading("Dôležité upozornenia"));
        var shortcuts=new FlowLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=true,Margin=new Padding(0,0,0,8)};
        void AlertShortcut(string label,string filter,int count)
        {
            var button=ActionButton(UiLanguage.T(label)+"    ·    "+count,()=>{OpenAlerts(filter);return Task.CompletedTask;});
            button.ForeColor=count>0?AlertRed:Muted;
            button.Padding=new Padding(16,10,16,10);
            shortcuts.Controls.Add(button);
        }
        AlertShortcut("Po termíne","Po termíne",overdue);
        AlertShortcut("Končí do "+alertWeeks+" týž.","Končí kalibrácia",soon);
        Put(stack,shortcuts);
        if(showList){
            var list=DashboardSectionBody();
            foreach(var r in OrderedAlerts(alerts).Where(r=>!r.IsNull("Zostáva dní")).Take(5)){
                var id=r.Field<string>("ID")!;
                var due=r.Field<DateTime>("Nasledujúca kalibrácia");
                var text=$"{due:dd.MM.yyyy}    ·    {id}    {r["Meradlo"]}    ·    {UiLanguage.T(r.Field<string>("Detail termínu")!)}";
                var button=ActionButton(text.Replace("&","&&"),()=>{ShowInstrument(id);return Task.CompletedTask;});
                button.ForeColor=r.Field<int>("Zostáva dní")<0?AlertRed:Ink;
                button.AutoEllipsis=true;
                button.AccessibleName=text;
                button.TextAlign=ContentAlignment.MiddleLeft;
                Put(list,button);
                button.Dock=DockStyle.Top;
            }
            if(overdue+soon==0)Put(list,Note("Žiadne termínové upozornenia v nastavenom horizonte."));
            Put(list,ActionButton("Všetky upozornenia",()=>{OpenAlerts("Všetky upozornenia");return Task.CompletedTask;}));
            AddDashboardSection(stack,"UpcomingDates","Najbližšie termíny",list,!DashboardLayout.UpcomingCollapsed,open=>SaveDashboardLayout(DashboardLayout with{UpcomingCollapsed=!open}));
        }
    }
    void AlertsPage(TableLayoutPanel stack)
    {
        Put(stack,Note("Sledované obdobie: "+alertWeeks+" týž. ("+alertWeeks*7+" dní). Zmena v Nastavenia → Upozornenia na kalibrácie."));
#if VCK_DEMO

#else
        if(testMode||!File.Exists(Database)){Put(stack,Note("Nie sú dostupné údaje meradiel."));return;}
#endif
        using var terms=Terms();
        using var alerts=AlertData(terms,DateOnly.FromDateTime(DateTime.Today),alertWeeks);
        var choices=new[]{"Všetky upozornenia","Po termíne","Končí kalibrácia","Neurčený termín"};
        var status=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=245};
        status.Items.AddRange(choices.Cast<object>().ToArray());UiLanguage.Choice(status);
        status.SelectedIndex=Math.Max(0,Array.IndexOf(choices,alertFilter));
        var departments=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=245};
        departments.Items.Add("Všetky oddelenia");
        var names=terms.AsEnumerable().Select(r=>r.Field<string>("Oddelenie")??"").Where(s=>s.Length>0).Distinct().OrderBy(s=>s).ToArray();
        departments.Items.AddRange(names.Cast<object>().ToArray());departments.SelectedIndex=Array.IndexOf(names,alertDepartment)+1;
        var filterRow=new FlowLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=true};
        filterRow.Controls.Add(status);filterRow.Controls.Add(departments);
        filterRow.Controls.Add(ActionButton("Použiť filtre / obnoviť",()=>{
            alertFilter=Convert.ToString(status.SelectedItem)??"Všetky upozornenia";alertDepartment=departments.SelectedIndex==0?"":departments.Text;Navigate("Upozornenia");return Task.CompletedTask;
        }));Put(stack,filterRow);
        var selected=alerts.Clone();
        foreach(var r in OrderedAlerts(alerts))
            if((alertFilter=="Všetky upozornenia"||r.Field<string>("Upozornenie")==alertFilter)&&(alertDepartment==""||r.Field<string>("Oddelenie")==alertDepartment))selected.ImportRow(r);
        Put(stack,Note("Počet upozornení: "+selected.Rows.Count+". Dvojklik otvorí kartu meradla."));
        var view=new DataGridView{ReadOnly=true,AllowUserToAddRows=false,AllowUserToDeleteRows=false,RowHeadersVisible=false,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.DisplayedCells,AutoSizeRowsMode=DataGridViewAutoSizeRowsMode.AllCells,ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.AutoSize,BackgroundColor=Color.White,BorderStyle=BorderStyle.None,Height=Math.Max(240,content.ClientSize.Height-180),SelectionMode=DataGridViewSelectionMode.FullRowSelect,DataSource=selected,EnableHeadersVisualStyles=false};
        view.ColumnHeadersDefaultCellStyle.BackColor=Navy;view.ColumnHeadersDefaultCellStyle.ForeColor=Color.White;
        view.DefaultCellStyle.Padding=new Padding(6,5,6,5);
        void FormatDateColumn(){if(view.Columns["Nasledujúca kalibrácia"] is DataGridViewColumn column){column.DefaultCellStyle.Format="dd.MM.yyyy";column.DefaultCellStyle.NullValue="Neurčená";}}
        view.DataBindingComplete+=(s,e)=>FormatDateColumn();
        view.CellFormatting+=(s,e)=>{
            if(e.RowIndex<0||view.Rows[e.RowIndex].Cells["Upozornenie"].Value is not string value)return;
            if(value is "Po termíne" or "Končí kalibrácia"){e.CellStyle!.ForeColor=DesktopThemes.Fore(AlertRed);e.CellStyle.BackColor=DesktopThemes.Back(AlertPale);e.CellStyle.SelectionForeColor=DesktopThemes.Fore(AlertRed);e.CellStyle.SelectionBackColor=DesktopThemes.Back(Color.FromArgb(248,216,216));}
        };
        view.CellDoubleClick+=(s,e)=>{if(e.RowIndex>=0&&view.Rows[e.RowIndex].Cells["ID"].Value is string id)ShowInstrument(id);};
        view.Disposed+=(s,e)=>selected.Dispose();Put(stack,view);FormatDateColumn();
    }
    static void VerifyAlerts()
    {
        var today=new DateOnly(2026,1,1);
        foreach(int weeks in new[]{2,3,6})
        {
            if(AlertStatus(today.AddDays(-1),"valid",today,weeks)!="Po termíne"||
               AlertStatus(today,"valid",today,weeks)!="Končí kalibrácia"||
               AlertStatus(today.AddDays(weeks*7),"valid",today,weeks)!="Končí kalibrácia"||
               AlertStatus(today.AddDays(weeks*7+1),"valid",today,weeks)!="Mimo prahu"||
               AlertStatus(null,"valid",today,weeks)!="Neurčený termín"||
               AlertStatus(today.AddDays(-10),"retired",today,weeks)!="Vyradené")
                throw new InvalidOperationException("Alert date threshold regression.");
        }
    }
}
