using System.Data;
using System.Globalization;
using System.Diagnostics;
using CckMc;
using Microsoft.Data.Sqlite;
namespace CckMc.Desktop;

internal static class DesktopProgram
{
    [STAThread]
    static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
#if VCK_DEMO
        if(args is ["--layout-self-test"])
        {
            try
            {
                LoginWindow.Verify();
                using var window=new MainWindow(testMode:true);
                window.Show();
                Application.DoEvents();
                window.VerifyDemo();
                return 0;
            }
            catch(Exception ex)
            {
                File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"layout-test-error.txt"),ex.ToString());
                return 1;
            }
        }
        StartupBrand.ShowSplash();
        using var login=new LoginWindow();
        login.Text+=" • DEMO";
        while(login.ShowDialog()==DialogResult.OK)
        {
            if(login.Username=="admin" && login.Password=="admin")
            {
                using var demo=new MainWindow(testMode:true);
                Application.Run(demo);
                return 0;
            }
            UiLanguage.Message(login,"Nesprávne meno alebo heslo.");
            login.ResetSecret();
        }
        return 0;
#else
        if (args is ["--layout-self-test"])
        {
            try
            {
                DesktopUpdates.Verify();
                LoginWindow.Verify();
                using var window = new MainWindow(testMode: true);
                window.Show();
                Application.DoEvents();
                window.VerifyLayout();
                window.Close();
                return 0;
            }
            catch (Exception ex)
            {
                File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "layout-test-error.txt"), ex.ToString());
                return 1;
            }
        }
        StartupBrand.ShowSplash();
        var user=MainWindow.SignIn();
        if(user==null)return 0;
        UiLanguage.LoadAccount(user.Name);
        DesktopThemes.Load(user.Name);
        LocalRecords.SessionActor=user.Name;
        using var session=new MainWindow(user:user);
        Application.Run(session);
        return session.RestartForUpdate?42:0;
#endif
    }
}

internal sealed partial class MainWindow : Form
{
    static readonly Color Navy = Color.FromArgb(24,59,86);
    static readonly Color Ink = Color.FromArgb(25,42,55);
    static readonly Color Muted = Color.FromArgb(83,101,117);
    readonly string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),StartupBrand.DataFolder,"data");
    readonly TableLayoutPanel layout = new() { Dock=DockStyle.Fill, ColumnCount=1, RowCount=4, Margin=Padding.Empty, Padding=Padding.Empty };
    readonly TableLayoutPanel header = new() { Dock=DockStyle.Fill, AutoSize=true, AutoSizeMode=AutoSizeMode.GrowAndShrink, ColumnCount=1, RowCount=2, BackColor=Navy, Padding=new Padding(56,6,16,6), Margin=Padding.Empty };
    readonly Label title = new() { Text="VCK-METROLOGY CENTER", AutoSize=true, ForeColor=Color.White, Margin=new Padding(0,0,0,3) };
#if VCK_DEMO
    readonly Label subtitle = new() { Text="v"+StartupBrand.Version+" DEMO  •  Lokálny testovací režim", AutoSize=true, ForeColor=Color.FromArgb(220,232,241), Margin=Padding.Empty };
#else
    readonly Label subtitle = new() { Text="v"+StartupBrand.Version+" DEV  •  Lokálny testovací režim", AutoSize=true, ForeColor=Color.FromArgb(220,232,241), Margin=Padding.Empty };
#endif
    readonly TableLayoutPanel tools = new() { Dock=DockStyle.Fill, AutoSize=true, AutoSizeMode=AutoSizeMode.GrowAndShrink, ColumnCount=1, RowCount=2, Padding=new Padding(12,6,12,6), Margin=Padding.Empty, BackColor=Color.FromArgb(239,244,248) };
    readonly FlowLayoutPanel bar = new() { Dock=DockStyle.Fill, AutoSize=true, AutoSizeMode=AutoSizeMode.GrowAndShrink, WrapContents=true, Margin=Padding.Empty, Padding=Padding.Empty };
    readonly FlowLayoutPanel filters = new() { Dock=DockStyle.Fill, AutoSize=true, AutoSizeMode=AutoSizeMode.GrowAndShrink, WrapContents=true, Margin=Padding.Empty, Padding=Padding.Empty };
    readonly TextBox search = new() { PlaceholderText="ID, názov alebo sériové číslo", Margin=new Padding(0,4,12,4), Anchor=AnchorStyles.Left };
    readonly Panel content = new() { Dock=DockStyle.Fill, BackColor=Color.White, Margin=new Padding(12,8,12,8) };
    readonly Dictionary<string,int> registerWidths=new(StringComparer.Ordinal);
    bool restoringRegisterWidths;
    void EnableRegisterResize(){
        restoringRegisterWidths=true;
        try{
            grid.AllowUserToResizeColumns=true;
            grid.AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.None;
            grid.ColumnHeadersBorderStyle=DataGridViewHeaderBorderStyle.Single;
            foreach(DataGridViewColumn column in grid.Columns){
                column.AutoSizeMode=DataGridViewAutoSizeColumnMode.None;
                column.Resizable=DataGridViewTriState.True;
                if(registerWidths.TryGetValue(column.Name,out int width))column.Width=Math.Max(column.MinimumWidth,width);
            }
        }finally{restoringRegisterWidths=false;}
    }
    readonly DataGridView grid = new() { Dock=DockStyle.Fill, ReadOnly=true, AllowUserToAddRows=false, AllowUserToDeleteRows=false, AllowUserToResizeRows=false, AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.DisplayedCells, AutoSizeRowsMode=DataGridViewAutoSizeRowsMode.AllCells, ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.AutoSize, SelectionMode=DataGridViewSelectionMode.FullRowSelect, MultiSelect=false, RowHeadersVisible=false, BackgroundColor=Color.White, BorderStyle=BorderStyle.None, EnableHeadersVisualStyles=false };
    readonly Label empty = new() { Dock=DockStyle.Fill, TextAlign=ContentAlignment.MiddleCenter, ForeColor=Muted, Padding=new Padding(16), Text="Zatiaľ nemáte načítané meradlá.\r\nOtvorte Nastavenia → Databáza a importujte testovací Excel." };
    readonly Panel footer = new() { Dock=DockStyle.Fill, AutoSize=true, AutoSizeMode=AutoSizeMode.GrowAndShrink, BackColor=Color.FromArgb(239,244,248), Padding=new Padding(12,8,12,8), Margin=Padding.Empty };
    readonly Label state = new() { AutoSize=true, Dock=DockStyle.Top, ForeColor=Ink, Text="Pripravené", Margin=Padding.Empty };
    readonly Dictionary<(float Points,FontStyle Style),Font> fonts = new();
    string DataDirectory => activeDataDirectory??root;
    string Database => Path.Combine(DataDirectory,"VCK-MC.db");
    string Mirror => Path.Combine(DataDirectory,"Excel");
    int uiZoom=100;
    Font BodyFont=>MakeFont(BodyPoints(uiZoom));
    static float BodyPoints(int percent)=>11f*NormalizeZoom(percent)/100f;
    bool busy;
    bool testMode;

    public MainWindow(bool testMode=false,AppUser? user=null)
    {
        this.testMode=testMode;
#if VCK_DEMO
        currentUser=new AppUser("admin","admin","",true);
#else
        currentUser=testMode?new AppUser("DemoAdmin","admin","",true):user??throw new UnauthorizedAccessException("Prihlásenie je povinné.");
#endif
        subtitle.Text=SessionSubtitle();
        SuspendLayout();
        AutoScaleMode=AutoScaleMode.None;
        Icon=System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);
#if VCK_DEMO
        Text="VCK-METROLOGY CENTER | "+StartupBrand.Version+" DEMO";
#else
        Text="VCK-METROLOGY CENTER | "+StartupBrand.Version+" DEV • Build "+DesktopUpdates.DisplayBuild;
#endif
        ClientSize=new Size(1160,700);
        MinimumSize=new Size(640,450);
        StartPosition=FormStartPosition.CenterScreen;
        BackColor=Color.FromArgb(244,247,249);
        ForeColor=Ink;
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        header.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        header.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        BrandBand(header,title,subtitle);
        header.Controls.Add(title,0,0);header.Controls.Add(subtitle,0,1);
        tools.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        tools.RowStyles.Add(new RowStyle(SizeType.AutoSize));tools.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        tools.Controls.Add(bar,0,0);tools.Controls.Add(filters,0,1);
        content.Controls.Add(grid);content.Controls.Add(empty);
        footer.Controls.Add(state);
        footer.Controls.Add(syncIndicator);
        layout.Controls.Add(header,0,0);layout.Controls.Add(tools,0,1);layout.Controls.Add(content,0,2);layout.Controls.Add(footer,0,3);
        BuildShell();
#if VCK_DEMO
        Add("+ Nové meradlo",()=>DemoEdit(null));
        Add("Upraviť",()=>DemoSelected(false));
        Add("Vymazať",()=>DemoSelected(true));
        Add("Obnoviť DEMO",ResetDemo);
#else
        if(CanWrite){Add("+ Nové meradlo",NewInstrument);Add("Vyhodnotiť stav",async()=>{if(grid.CurrentRow?.Cells["ID"].Value is not string asset)throw new InvalidOperationException("Vyberte meradlo.");await EditManualReview(asset);});}
        if(IsAdmin)Add("Hromadná úprava intervalu",EditBulkInterval);
#endif
        Add("Obnoviť",()=>{Navigate(page);return Task.CompletedTask;});
        filters.Controls.Add(search);
#if VCK_DEMO
        search.TextChanged+=(_,_)=>{if(page=="Meradlá")LoadRows();};
#else
        search.TextChanged+=(s,e)=>{if(!busy&&!testMode&&page=="Meradlá")LoadRows();};
#endif
        layout.SizeChanged+=(s,e)=>UpdateTextWidths();
        DpiChanged+=(s,e)=>BeginInvoke(new Action(()=>{UpdateTextWidths();layout.PerformLayout();}));
#if VCK_DEMO
        Shown+=(_,_)=>UpdateTextWidths();
#else
        Shown+=async(s,e)=>{
            UpdateTextWidths();
            if(testMode)return;
            try{
                ConfigureSharedStorageOnStartup();
                Navigate("Dashboard");
                try{PromptSharedSetup();}
                catch(Exception error){UiLanguage.Message(this,"Nastavenie účtov: "+error.Message);}
                StartAccountChecks();
                if(!string.IsNullOrWhiteSpace(syncFolder)){
                    state.Text="Úvodná synchronizácia spoločnej evidencie...";
                    await RunSyncCycle();
                }
            }catch(Exception ex){if(!IsDisposed)state.Text="Úvodná synchronizácia: "+ex.Message;}
            finally{if(!IsDisposed)StartMirrorTimer();}
        };
#endif
        grid.ColumnHeadersDefaultCellStyle.BackColor=Navy;
        grid.ColumnHeadersDefaultCellStyle.ForeColor=Color.White;
        grid.ColumnHeadersDefaultCellStyle.WrapMode=DataGridViewTriState.True;
        grid.ColumnHeadersDefaultCellStyle.Padding=new Padding(8,6,8,6);
        grid.DefaultCellStyle.ForeColor=Ink;
        grid.DefaultCellStyle.BackColor=Color.White;
        grid.DefaultCellStyle.SelectionBackColor=Color.FromArgb(215,232,244);
        grid.DefaultCellStyle.SelectionForeColor=Ink;
        grid.DefaultCellStyle.Padding=new Padding(8,5,8,5);
        grid.AlternatingRowsDefaultCellStyle.BackColor=Color.FromArgb(246,249,251);
        grid.GridColor=Color.FromArgb(225,232,237);
        grid.CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal;
        grid.ColumnWidthChanged+=(_,e)=>{if(!restoringRegisterWidths&&e.Column!=null&&grid.AutoSizeColumnsMode==DataGridViewAutoSizeColumnsMode.None)registerWidths[e.Column.Name]=e.Column.Width;};
        grid.ColumnHeaderMouseDoubleClick+=(_,e)=>{if(e.ColumnIndex>=0){var c=grid.Columns[e.ColumnIndex];c.Width=Math.Clamp(c.GetPreferredWidth(DataGridViewAutoSizeColumnMode.AllCells,true),c.MinimumWidth,1200);}};
        grid.Visible=false;
        empty.Visible=true;
        ApplyZoom(100);
        ResumeLayout(true);
#if !VCK_DEMO
        if(!testMode){Directory.CreateDirectory(root);LoadDataSettings();LoadAlertSettings();LoadMailSettings();LoadDashboardProfiles();LoadMenuProfiles();LoadSidebarWidth();LoadZoom();if(IsAdmin)StartMailTimer();StartSidebarTimer();}
#endif
        Navigate("Dashboard");
        UiLanguage.Apply(this);
        ApplyCurrentTheme();
    }

    Font MakeFont(float points,FontStyle style=FontStyle.Regular)
    {
        var key=(points,style);
        if(fonts.TryGetValue(key,out var existing))return existing;
        var font=new Font("Segoe UI",points,style,GraphicsUnit.Point);
        fonts.Add(key,font);return font;
    }

    void ApplyZoom(int percent)
    {
        // Existing controls can retain fonts until they are recreated. Cache them for the window lifetime.
        layout.SuspendLayout();
        // Font zoom is independent of the OS DPI; auto-sized rows follow measured text.
        percent=NormalizeZoom(percent);
        uiZoom=percent;
        float factor=percent/100f;
        var body=BodyFont;
        Font=body;
        shell.Font=body;
        layout.Font=body;
        title.Font=MakeFont(11.5f*factor,FontStyle.Bold);
        subtitle.Font=MakeFont(BodyPoints(uiZoom)*0.8f);
        state.Font=body;
        empty.Font=body;
        grid.Font=body;
        StyleGrid(grid,body);
        grid.DefaultCellStyle.Font=body;
        grid.ColumnHeadersDefaultCellStyle.Font=MakeFont(BodyPoints(uiZoom),FontStyle.Bold);
        ApplyPageTypography(surface,body);
        ApplyPageTypography(tools,body);
        ApplyShellZoom(body,factor);
        search.BorderStyle=BorderStyle.FixedSingle;
        search.Width=Math.Min(Math.Max(LogicalToDeviceUnits(340),TextRenderer.MeasureText("ID, názov alebo sériové číslo",body).Width+36),Math.Max(110,layout.ClientSize.Width-60));
        RefreshZoomControls();
        UpdateTextWidths();
        layout.ResumeLayout(true);
        PerformLayout();
        ApplyCurrentTheme();
        // Font cache is released when the main window closes.
    }

    void UpdateTextWidths()
    {
        int width=Math.Max(100,layout.ClientSize.Width);
        var h=new Size(Math.Max(100,width-header.Padding.Horizontal-8),0);
        if(title.MaximumSize!=h)title.MaximumSize=h;
        if(subtitle.MaximumSize!=h)subtitle.MaximumSize=h;
        var f=new Size(Math.Max(100,width-footer.Padding.Horizontal-8),0);
        if(state.MaximumSize!=f)state.MaximumSize=f;
    }

    void Add(string text,Func<Task> action)
    {
        var b=new Button{Text=text,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Padding=new Padding(12,7,12,7),Margin=new Padding(0,4,8,4),UseVisualStyleBackColor=true};
        StyleAction(b);bar.Controls.Add(b);
        b.Click+=async(s,e)=>{
            if(busy)return;
            try{await action();}
            catch(Exception ex){UiLanguage.Message(this,ex.Message,"VCK-METROLOGY CENTER",MessageBoxButtons.OK,MessageBoxIcon.Error);}
        };
    }

    Task Import()=>ImportFromFile(false);

    async Task Run(Func<string> job)
    {
        busy=true;tools.Enabled=false;state.Text="Spracúvam...";
        try{var message=await Task.Run(job);Navigate(page);state.Text=message;}
        finally{busy=false;tools.Enabled=true;}
    }

    void ShowEmpty(string message)
    {
        grid.Visible=false;empty.Text=message;empty.Visible=true;empty.BringToFront();
    }

    string? lastRegisterQuery;
    void LoadRows()
    {
#if !VCK_DEMO
        if(testMode||!File.Exists(Database)){
            ShowEmpty("Zatiaľ nemáte načítané meradlá.\r\nVyberte Import XLSX a načítajte testovací Excel.");
            state.Text="Testovací režim – importujte anonymizovaný Excel.";return;
        }
#endif
        try{
            var query=search.Text.Trim();
            var viewport=CaptureRegisterViewport(grid);
            if(viewport!=null&&!string.Equals(lastRegisterQuery,query,StringComparison.Ordinal))
                viewport=viewport with{SelectedAsset=null,FirstAsset=null,SelectedIndex=0,FirstIndex=0,VisibleOffset=null,HorizontalOffset=0};
#if VCK_DEMO
            var table=DemoRows(query);
#else
            using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=Database,Mode=SqliteOpenMode.ReadOnly}.ToString());
            db.Open();using var cmd=db.CreateCommand();
            cmd.CommandText="SELECT i.asset_id AS 'ID',i.name AS 'Meradlo',i.manufacturer AS 'Výrobca',i.serial AS 'Sériové číslo',d.name AS 'Oddelenie',i.last_calibration AS 'Posledná kalibrácia',i.interval_months AS 'Interval (mesiace)',"+CckMc.InstrumentStatus.EffectiveSql(db)+" AS 'Metrologický stav',i.metrological_state AS '__raw_state',i.needs_review AS 'Kontrola' FROM instrument i JOIN department d ON d.id=i.department_id WHERE (instr(lower(i.asset_id||' '||i.name||' '||coalesce(i.serial,'')),lower($q))>0 OR $q='') AND "+Scope+" ORDER BY i.asset_id";
            cmd.Parameters.AddWithValue("$q",query);BindScope(cmd);
            using var reader=cmd.ExecuteReader();var table=new DataTable();table.Load(reader);
#endif
            AddNextCalibration(table);
            AddDueStatus(table,table.Columns.Contains("__raw_state")?"__raw_state":"Stav");
            if(table.Columns.Contains("__raw_state"))table.Columns.Remove("__raw_state");
            if(table.Columns.Contains("Stav"))table.Columns["Stav"]!.ColumnName="Metrologický stav";
            restoringRegisterWidths=true;
            try{grid.DataSource=table;UiLanguage.Apply(grid);ArrangeRegister(grid);}
            finally{restoringRegisterWidths=false;}
            EnableRegisterResize();
            var next=grid.Columns["Nasledujúca kalibrácia"];
            if(next!=null){next.DefaultCellStyle.Format="dd.MM.yyyy";next.DefaultCellStyle.NullValue="Neurčená";next.SortMode=DataGridViewColumnSortMode.Automatic;}
            if(table.Rows.Count==0)ShowEmpty("Žiadne meradlá nezodpovedajú aktuálnemu vyhľadávaniu.");
            else{empty.Visible=false;grid.Visible=true;grid.BringToFront();RestoreRegisterViewport(grid,viewport);}
            lastRegisterQuery=query;
            state.Text=$"Zobrazených meradiel: {table.Rows.Count} | iba testovacie údaje";
        }catch(Exception ex){ShowEmpty("Chyba pri načítaní databázy.");state.Text="Chyba databázy: "+ex.Message;}
    }

    internal static void AddNextCalibration(DataTable table)
    {
        var next=table.Columns.Add("Nasledujúca kalibrácia",typeof(DateTime));
        next.SetOrdinal(table.Columns["Interval (mesiace)"]!.Ordinal+1);
        foreach(DataRow row in table.Rows)
        {
            var dateText=Convert.ToString(row["Posledná kalibrácia"],CultureInfo.InvariantCulture);
            var monthsText=Convert.ToString(row["Interval (mesiace)"],CultureInfo.InvariantCulture);
            if(!DateOnly.TryParseExact(dateText,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var last)
                || !int.TryParse(monthsText,NumberStyles.Integer,CultureInfo.InvariantCulture,out var months)
                || months<1 || months>1200) continue;
            try
            {
                var due=CckMc.Program.NextCalibration(last,months);
                if(due.HasValue)row[next]=due.Value.ToDateTime(TimeOnly.MinValue);
            }
            catch(ArgumentOutOfRangeException) { /* Unknown term for invalid dates. */ }
        }
    }

    static void VerifyCalibrationColumn()
    {
        using var sample=new DataTable();
        sample.Columns.Add("Posledná kalibrácia",typeof(string));
        sample.Columns.Add("Interval (mesiace)",typeof(long));
        sample.Columns.Add("Stav",typeof(string));
        sample.Rows.Add("2026-05-21",12L,"unreviewed");
        sample.Rows.Add("2024-01-31",1L,"unreviewed");
        sample.Rows.Add(DBNull.Value,12L,"unreviewed");
        sample.Rows.Add("2026-06-12",DBNull.Value,"unreviewed");
        sample.Rows.Add("invalid",12L,"unreviewed");
        AddNextCalibration(sample);
        const string key="Nasledujúca kalibrácia";
        if(sample.Columns[key]!.Ordinal!=2 ||
           (DateTime)sample.Rows[0][key]!=new DateTime(2027,5,21) ||
           (DateTime)sample.Rows[1][key]!=new DateTime(2024,2,29) ||
           !sample.Rows[2].IsNull(key) || !sample.Rows[3].IsNull(key) || !sample.Rows[4].IsNull(key))
            throw new InvalidOperationException("Next calibration column test failed.");
    }

    internal void VerifyLayout()
    {
        VerifyCalibrationColumn();
        VerifyAlerts();
        VerifyMailSettings();
        VerifyDashboardProfiles();
        VerifyDataSettings();
        VerifyOverviewComparison();
        VerifyLiveOverview();
        VerifyCurrentRevisions();
        VerifySynchronizationEngine();
        LocalRecords.VerifyLegacyAttachmentSync();
        LocalRecords.VerifyImportedCatalogue();
        LocalRecords.SelfTest();
        LocalRecords.VerifyReceipts();
        VerifyEntryForms();
        VerifyLiveZoom();
        VerifySidebar();
        VerifySidebarSizing();
        VerifyWorkspaceDesign();
        VerifyRegisterDesign();
        VerifyRegisterViewport();
        DesktopThemes.Verify();
        AccountStore.Verify();
        VerifyFolderAccounts();
        VerifyAccountSelection();
        UiLanguage.Verify();
        CertificateMatcher.Verify();
        VerifyRolePolicy();
        CalibrationDraftEngine.Verify();
#if !VCK_DEMO
        CalibrationInstrumentArt.VerifyPhotoRendering();
        VerifyStandards();
        VerifyOperationalStatus();
        VerifyManualSyncDashboard();
        SystemAudit.Verify();
#endif
        Navigate("Meradlá");
        foreach(var width in new[]{900,1160})
        foreach(var percent in new[]{50,75,100,125,150,180})
        {
            ClientSize=new Size(width,760);
            ApplyZoom(percent);
            state.Text="Testovací režim – importujte anonymizovaný Excel.";
            UpdateTextWidths();PerformLayout();layout.PerformLayout();Application.DoEvents();
            foreach(var label in new[]{title,subtitle,state})
            {
                if(label.Height<label.GetPreferredSize(new Size(label.Width,0)).Height)
                    throw new InvalidOperationException($"Clipped text: {label.Text} at {percent}% / {width}");
                if(label.Bottom>label.Parent!.ClientSize.Height)
                    throw new InvalidOperationException($"Clipped label container: {label.Text} at {percent}% / {width}");
            }
            foreach(Button button in bar.Controls)
            {
                if(button.Height<button.GetPreferredSize(Size.Empty).Height || button.Bottom>bar.ClientSize.Height)
                    throw new InvalidOperationException($"Clipped button: {button.Text} at {percent}% / {width}");
            }
            if(content.Height<30)throw new InvalidOperationException($"No content space at {percent}% / {width}");
        }
    }

    protected override void Dispose(bool disposing)
    {
        if(disposing){accountTimer.Dispose();if(!testMode)sharedUsers?.Close();}
        base.Dispose(disposing);
        if(disposing){sidebarTips.Dispose();sidebarTimer.Dispose();mailTimer.Dispose();mirrorTimer.Dispose();foreach(var f in fonts.Values)f.Dispose();fonts.Clear();}
    }
}
