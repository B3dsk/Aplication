using System.Data;
using System.Globalization;
using Microsoft.Data.Sqlite;
namespace CckMc.Desktop;

internal sealed partial class MainWindow
{
    readonly System.Windows.Forms.Timer mirrorTimer=new(){Interval=SyncIntervalMs};
    bool mirrorWorking;
    bool syncCycleActive;
    // UI-thread request state. A manual request is coalesced, not dropped, while a cycle is running.
    sealed class ManualSyncRequest
    {
        internal bool Pending { get; private set; }
        internal bool Running { get; private set; }
        internal bool Active=>Pending||Running;
        internal bool Queue(){if(Active)return false;Pending=true;return true;}
        internal void Begin(){if(!Pending||Running)throw new InvalidOperationException("Neplatný stav ručnej synchronizácie.");Pending=false;Running=true;}
        internal void Complete(){Pending=false;Running=false;}
    }
    readonly ManualSyncRequest manualSync=new();
    DateTimeOffset lastManualSyncCompleted;
    event Action? SyncControlChanged;
    void NotifySyncControls()=>SyncControlChanged?.Invoke();
    readonly Label syncIndicator=new(){Dock=DockStyle.Bottom,AutoSize=true,Text="Synchronizácia – čaká na prvú kontrolu.",Padding=new Padding(0,4,0,0)};
    string syncSummary="Čaká na prvú kontrolu.";
    DateTimeOffset lastSyncCompleted;
    string sharedViewsStamp="";
    void RefreshSharedViews()
    {
        if(string.IsNullOrWhiteSpace(syncFolder)||!Directory.Exists(syncFolder))return;
        var folders=new[]{Path.Combine(syncFolder,"Etalony")};
        var stamp=string.Join("|",folders.Where(Directory.Exists).SelectMany(f=>Directory.EnumerateFiles(f,"*.json",SearchOption.AllDirectories))
            .Order(StringComparer.Ordinal).Select(f=>{var i=new FileInfo(f);return i.FullName+":"+i.Length+":"+i.LastWriteTimeUtc.Ticks;}));
        bool changed=stamp!=sharedViewsStamp;sharedViewsStamp=stamp;
        if(changed&&page is "Etalóny" or "Interná kalibrácia DEV")Navigate(page);
    }
    // The full peer report belongs only in syncDiagnostics / CompareLiveWorkstations.
    static string SyncDashboardText(string text)
    {
        if(text.StartsWith("LOKÁLNA KONTROLA OK",StringComparison.Ordinal))return "LOKÁLNA KONTROLA OK • výmena záznamov dokončená bez chýb.";
        if(text.StartsWith("ZHODA POTVRDENÁ",StringComparison.Ordinal))return "ZHODA POTVRDENÁ • výmena záznamov dokončená bez chýb.";
        return text;
    }
    static string DashboardCurrentDatabaseText(string text)=>text.Replace(" Cloudové doručenie ďalším PC nie je týmto potvrdené.","",StringComparison.Ordinal);
    void UpdateSyncIndicator(string text,bool issue=false)
    {
        text=SyncDashboardText(text);syncSummary=text;
        if(!syncIndicator.IsDisposed){syncIndicator.Text="Synchronizácia • "+text;syncIndicator.ForeColor=issue?DesktopThemes.Current.Danger:(text.StartsWith("LOKÁLNA KONTROLA OK",StringComparison.Ordinal)||text.StartsWith("ZHODA POTVRDENÁ",StringComparison.Ordinal))?DesktopThemes.Current.Good:DesktopThemes.Current.Text;}
        NotifySyncControls();
    }

    string syncDiagnostics="Synchronizačný cyklus zatiaľ neprebehol.";
    DateTime nextCertificateScanUtc=DateTime.MinValue;
    readonly Dictionary<string,string> certificateScanCache=new(StringComparer.OrdinalIgnoreCase);
    void StartMirrorTimer()
    {
        // A single awaited cycle prevents Excel work from starving the other jobs.
        mirrorTimer.Tick+=async(s,e)=>{
            if(testMode||manualSync.Active||busy||mirrorWorking||mailWorking||IsDisposed||!Enabled||(!File.Exists(Database)&&string.IsNullOrWhiteSpace(syncFolder)))return;
            mirrorTimer.Stop();
            try{await RunSyncCycle();}
            catch(Exception ex){if(!IsDisposed)state.Text="Synchronizácia: "+ex.Message;}
            finally{if(!IsDisposed&&!Disposing&&!manualSync.Active)mirrorTimer.Start();}
        };
        mirrorTimer.Start();
    }
    async Task RefreshSharedNow()
    {
        if(testMode||IsDisposed||Disposing)return;
        if(string.IsNullOrWhiteSpace(syncFolder)){
            UpdateSyncIndicator("NENASTAVENÉ – chýba spoločné úložisko.",true);
            UiLanguage.Message(this,"Najprv priraďte spoločný priečinok OneDrive.");return;
        }
        if(!manualSync.Queue())return;
        mirrorTimer.Stop();NotifySyncControls();
        try{
            // The automatic cycle and local writes use the same UI-thread gate. Never overlap them.
            while(!IsDisposed&&!Disposing&&(syncCycleActive||busy||mirrorWorking||mailWorking||!Enabled))
                await Task.Delay(150);
            if(IsDisposed||Disposing)return;
            manualSync.Begin();NotifySyncControls();
            nextCertificateScanUtc=DateTime.MinValue;
            certificateScanCache.Clear();
            lastMergeAttempt=""; // Explicit retry even when the visible branch IDs have not changed.
            await RunSyncCycle();
            lastManualSyncCompleted=DateTimeOffset.UtcNow;
            if(!IsDisposed){
                var report=state.Text;
                if(page=="Dashboard")Navigate("Dashboard");
                RefreshSidebarCounts();
                state.Text=UiLanguage.T("Ručná synchronizácia dokončená.")+" "+syncSummary+" | "+report;
            }
        }finally{
            manualSync.Complete();
            if(!IsDisposed&&!Disposing){NotifySyncControls();mirrorTimer.Start();}
        }
    }
    async Task RunSyncCycle()
    {
        if(syncCycleActive)return;
        syncCycleActive=true;
        UpdateSyncIndicator("Prebieha kontrola…");
        try{await RunSyncCycleCore();}
        catch(Exception ex){
            syncDiagnostics="Nedokončený cyklus: "+DateTime.Now.ToString("dd.MM.yyyy HH:mm:ss")+"\r\n"+ex.Message+"\r\n\r\n"+syncDiagnostics;
            UpdateSyncIndicator("CHYBA – "+ex.GetType().Name+". Otvorte podrobnosti.",true);throw;
        }
        finally{syncCycleActive=false;if(!IsDisposed&&!Disposing)NotifySyncControls();}
    }
    async Task RunSyncCycleCore()
    {
        var path=Database;
        var messages=new List<string>();
        var details=new List<string>();
        void Stage(string name,LocalRecords.ExchangeResult r)=>details.Add($"{name}: prijaté {r.Imported}, konflikty/čakajúce väzby {r.Conflicts}, chyby {r.Errors}.");
        bool extended=false;int problems=0;currentDbReviewCount=0;
        liveOverviewStatus="Kontrola PC nedokončená.";livePeerDetails="";liveOverviewIssues=[];liveOverviewCopies=[];
        bool Ready()=>!IsDisposed&&!Disposing&&Enabled&&!busy&&!mailWorking&&Database==path;
        if(!string.IsNullOrWhiteSpace(syncFolder)){
            busy=true;
            try{
                var folder=RequireSyncFolder();
                var role=CurrentRole;
                var department=currentUser.Department;
                extended=ExchangeEnabled(folder,path);
                try{if(await CurrentDatabaseCycle(folder,false,0)){path=Database;if(!IsDisposed)Navigate(page);}}
                catch(Exception ex){problems++;currentDbStatus="Aktuálna DB: "+ex.Message;messages.Add(currentDbStatus);}
                var affected=new HashSet<string>();
                var deleted=new HashSet<string>();
                var baseline=await Task.Run(()=>LocalRecords.SyncImportedCatalogue(path,folder,role,department,affected,deleted));
                var result=File.Exists(path)?await Task.Run(()=>LocalRecords.SyncNewInstruments(path,folder,role,department,deleted,affected)):default;
                var updates=extended?await Task.Run(()=>LocalRecords.SyncChanges(path,folder,role,department,affected,deleted,details)):default;
                var receiptNumbers=new HashSet<string>();
                var receipts=extended&&CanWrite?await Task.Run(()=>LocalRecords.SyncReceipts(path,folder,role,receiptNumbers)):default;
                problems+=baseline.Errors+baseline.Conflicts+result.Errors+result.Conflicts+updates.Errors+updates.Conflicts+receipts.Errors+receipts.Conflicts;
                Stage("Pôvodný import Excel",baseline);Stage("Nové meradlá",result);
                if(extended){Stage("Úpravy / kalibrácie / prílohy",updates);if(CanWrite)Stage("Príjem a výdaj",receipts);}
                else details.Add("Rozšírená výmena je vypnutá alebo nedostupná.");
                if(affected.Count>0)details.Add("Dotknuté ID (max. 100): "+string.Join(", ",affected.Order().Take(100)));
                if(receiptNumbers.Count>0)details.Add("Dotknuté príjmy (max. 100): "+string.Join(", ",receiptNumbers.Order().Take(100)));
                if(IsDisposed)return;
                if(receipts!=default)
                    messages.Add($"Príjem a výdaj – prijaté operácie: {receipts.Imported}, konflikty alebo čakajúce väzby: {receipts.Conflicts}, chyby: {receipts.Errors}");
                if(receiptNumbers.Count>0)messages.Add("Skontrolujte príjmy: "+string.Join(", ",receiptNumbers.Order().Take(5)));
                if(baseline.Imported+result.Imported+updates.Imported+receipts.Imported>0){
                    if(page is "Dashboard" or "Príjem / výdaj" or "Kalibrácie" or "Upozornenia" or "Certifikáty")Navigate(page);
                    else{
                        if(page=="Meradlá")LoadRows();
                        RefreshSidebarCounts();
                    }
                }
                if(baseline!=default)messages.Add($"Pôvodný import Excel – doplnené: {baseline.Imported}, konflikty: {baseline.Conflicts}, chyby: {baseline.Errors}");
                if(updates!=default)
                    messages.Add($"Prijaté zmeny: {updates.Imported}, konflikty alebo čakajúce väzby: {updates.Conflicts}, chyby: {updates.Errors}");
                if(affected.Count>0)messages.Add("Skontrolujte ID: "+string.Join(", ",affected.Order().Take(5)));
                if(result.Imported+result.Errors+result.Conflicts>0)
                    messages.Add($"Sync DEV – nové meradlá: {result.Imported}, konflikty: {result.Conflicts}, chyby: {result.Errors}");
            }catch(Exception ex){problems++;messages.Add("Sync DEV: "+ex.Message);}
            finally{busy=false;}
        }
        if(CanWrite&&Ready()&&File.Exists(path)&&DateTime.UtcNow>=nextCertificateScanUtc&&!string.IsNullOrWhiteSpace(syncFolder)){
            nextCertificateScanUtc=DateTime.UtcNow.AddMinutes(1);
            try{await ScanSharedCertificates(false);}
            catch(Exception ex){problems++;messages.Add("Certifikáty: "+ex.Message);}
        }
        if(CanWrite&&Ready()&&File.Exists(path)){
            mirrorWorking=true;
            try{
                var mirror=Mirror;
                if(await Task.Run(()=>{if(!LocalRecords.Pending(path))return false;LocalRecords.Sync(path,mirror);return true;}))
                    messages.Add("Excelová evidencia aktualizovaná.");
            }catch{messages.Add("Excel čaká na synchronizáciu – ďalší pokus automaticky.");}
            finally{mirrorWorking=false;}
        }
        if(IsAdmin&&Ready()&&File.Exists(path)){
            try{var status=await TryAutoPublish();if(status.Length>0)messages.Add(status);}
            catch(Exception ex){messages.Add("Záloha: "+ex.Message);}
        }
        if(Ready()&&File.Exists(path)&&!string.IsNullOrWhiteSpace(syncFolder)){
            if(!extended)liveOverviewStatus="Rozšírená výmena je vypnutá alebo nedostupná. Zhoda PC neoverená.";
            else{
                busy=true;
                try{var folder=RequireSyncFolder();if(CanWrite&&await CurrentDatabaseCycle(folder,true,problems)){path=Database;if(!IsDisposed)Navigate(page);}if(CanWrite&&CurrentDbEnabled(folder)&&currentDbReviewCount==0&&!currentDbStatus.Contains("zhodná revízia")&&!currentDbStatus.Contains("načítaná revízia")&&!currentDbStatus.Contains("publikovaná nová revízia")&&!currentDbStatus.StartsWith("Synchronization Engine:"))problems++;liveOverviewStatus=await Task.Run(()=>PublishLiveOverview(path,folder,problems,currentDbReviewCount));}
                catch(Exception ex){problems++;currentDbStatus="Aktuálna DB: "+ex.Message;liveOverviewStatus="Kontrola PC nedokončená.";messages.Add(currentDbStatus);}
                finally{busy=false;}
            }
        }
        if(Ready())try{RefreshSharedViews();}catch(Exception ex){problems++;messages.Add("Katalóg: "+ex.Message);}
        lastSyncCompleted=DateTimeOffset.UtcNow;
        if(string.IsNullOrWhiteSpace(syncFolder))UpdateSyncIndicator("NENASTAVENÉ – chýba spoločné úložisko.",true);
        else if(problems>0)UpdateSyncIndicator("CHYBA / KONFLIKT – "+problems+" • "+DateTime.Now.ToString("HH:mm:ss"),true);
        else if(!extended)UpdateSyncIndicator("VÝMENA VYPNUTÁ – skontrolujte nastavenia správcu.",true);
        else UpdateSyncIndicator(liveOverviewStatus,liveOverviewStatus.StartsWith("CHYBA",StringComparison.Ordinal));
        syncDiagnostics=$"Posledný dokončený cyklus: {DateTime.Now:dd.MM.yyyy HH:mm:ss}\r\nLokálne problémy výmeny / technické chyby: {problems}\r\nNevyriešené súbežné revízie: {currentDbReviewCount}\r\n{currentDbStatus}\r\n{liveOverviewStatus}\r\n"+(string.IsNullOrWhiteSpace(livePeerDetails)?"":"\r\nOdlišné hlásenia PC (max. 12): "+livePeerDetails+"\r\n")+(string.IsNullOrWhiteSpace(currentDbDetails)?"":"\r\n"+currentDbDetails+"\r\n")+(liveOverviewIssues.Length>0?"\r\nHlásenia PC – názov súboru a príčina (súbory zostali zachované):\r\n"+string.Join("\r\n",liveOverviewIssues.Take(20))+"\r\n":"")+(liveOverviewCopies.Length>0?"\r\nZachované kópie hlásení OneDrive (nezapočítané do zhody): "+liveOverviewCopies.Length+"\r\n"+string.Join("\r\n",liveOverviewCopies.Take(20))+"\r\n":"")+"\r\n"+string.Join("\r\n",details.Concat(messages).Distinct());
        if(!IsDisposed){RefreshSidebarCounts();if(messages.Count>0)state.Text=string.Join("  •  ",messages);else state.Text="Lokálna kontrola "+DateTime.Now.ToString("HH:mm:ss")+" • "+DashboardCurrentDatabaseText(currentDbStatus); }
    }
    Task ShowSyncDiagnostics()
    {
        var area=Screen.FromControl(this).WorkingArea;
        using var form=new Form{Text="Synchronization Engine – diagnostika",Width=Math.Min(1100,area.Width-40),Height=Math.Min(760,area.Height-40),MinimumSize=new Size(Math.Min(640,area.Width-40),Math.Min(420,area.Height-40)),StartPosition=FormStartPosition.CenterParent,MinimizeBox=false};
        var report=new TextBox{Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Both,WordWrap=true,Dock=DockStyle.Fill,Text=syncDiagnostics};
        var actions=new FlowLayoutPanel{Dock=DockStyle.Bottom,AutoSize=true,FlowDirection=FlowDirection.RightToLeft,Padding=new Padding(8)};
        var close=new Button{Text="Zavrieť",AutoSize=true,DialogResult=DialogResult.OK};
        var copy=new Button{Text="Kopírovať celé hlásenie",AutoSize=true};
        copy.Click+=(_,_)=>{try{Clipboard.SetText(report.Text);}catch(Exception ex){UiLanguage.Message(form,"Kopírovanie sa nepodarilo: "+ex.Message);}};
        actions.Controls.AddRange([close,copy]);form.Controls.Add(report);form.Controls.Add(actions);
        form.AcceptButton=close;form.ShowDialog(this);return Task.CompletedTask;
    }
    async Task AfterWrite(Action write)
    {
        RequireWrite();
        await Run(()=>{
            write();
            try{LocalRecords.Sync(Database,Mirror);return "Záznam uložený a Excel aktualizovaný.";}
            catch{return "Záznam uložený. Excel čaká na automatické obnovenie.";}
        });
        if(!testMode&&!string.IsNullOrWhiteSpace(syncFolder)){
            try{await RunSyncCycle();}
            catch{UpdateSyncIndicator("Záznam uložený lokálne. Odoslanie čaká na ďalší pokus.",true);}
        }
    }
    sealed class EntryDialog : Form
    {
        static readonly Color DialogInk=Color.FromArgb(25,42,55);
        readonly TableLayoutPanel frame=new(){Dock=DockStyle.Fill,ColumnCount=1,RowCount=3,Margin=Padding.Empty};
        readonly TabControl sections=new(){Dock=DockStyle.Fill,Margin=Padding.Empty};
        readonly Label heading=new(){AutoSize=true,Dock=DockStyle.Top,ForeColor=Color.White};
        readonly Label hint=new(){AutoSize=true,Dock=DockStyle.Top,ForeColor=Color.FromArgb(220,232,241),Text="Vyplňte údaje. Polia označené * sú povinné."};
        readonly TableLayoutPanel banner=new(){Dock=DockStyle.Fill,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,ColumnCount=1,RowCount=2,BackColor=Navy,Margin=Padding.Empty};
        readonly FlowLayoutPanel buttons=new(){Dock=DockStyle.Fill,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=true,FlowDirection=FlowDirection.RightToLeft,BackColor=Color.FromArgb(239,244,248),Margin=Padding.Empty};
        readonly Button save=new(){Text="Uložiť",AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,DialogResult=DialogResult.OK,FlatStyle=FlatStyle.Flat,BackColor=Navy,ForeColor=Color.White};
        readonly Button cancel=new(){Text="Zrušiť",AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,DialogResult=DialogResult.Cancel};
        readonly Dictionary<string,Control> values=new();
        readonly Dictionary<string,Label> fieldLabels=new();
        readonly List<TableLayoutPanel> groups=new();
        readonly List<Label> labels=new();
        readonly List<Button> actionButtons=new();
        readonly float logicalPoints;
        readonly float zoomFactor;
        readonly bool readOnly;
        bool applyingMetrics;
        bool calibrationLayout;
        readonly List<Panel> calibrationPictures=new();
        TableLayoutPanel fields=null!;
        Font? bodyFont,labelFont,headingFont;
        readonly List<Font> ownedFonts=new();
        int currentDpi;
        public EntryDialog(string caption,int zoomPercent,bool readOnly=false)
        {
            // Own DPI/font policy: do not inherit an already auto-scaled font
            // and then allow a second WinForms autoscaling pass.
            this.readOnly=readOnly;
            logicalPoints=BodyPoints(zoomPercent);
            zoomFactor=NormalizeZoom(zoomPercent)/100f;
            SuspendLayout();
            AutoScaleMode=AutoScaleMode.None;
            Text=caption;heading.Text=caption;
            StartPosition=FormStartPosition.CenterParent;
            BackColor=Color.White;ForeColor=DialogInk;
            ClientSize=new Size(740,650);
            frame.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            frame.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            frame.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            frame.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            banner.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            banner.RowStyles.Add(new RowStyle(SizeType.AutoSize));banner.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            banner.Controls.Add(heading,0,0);banner.Controls.Add(hint,0,1);
            BrandBand(banner,heading,hint);
            StyleAction(save);StyleAction(cancel);
            save.Paint+=(_,e)=>DrawNavigationIcon(e.Graphics,save,"confirm");
            cancel.Paint+=(_,e)=>DrawNavigationIcon(e.Graphics,cancel,"dismiss");
            buttons.Controls.Add(save);buttons.Controls.Add(cancel);
            StyleAction(save);StyleAction(cancel);
            actionButtons.Add(save);actionButtons.Add(cancel);
            frame.Controls.Add(banner,0,0);frame.Controls.Add(sections,0,1);frame.Controls.Add(buttons,0,2);
            Controls.Add(frame);
            if(readOnly){save.Visible=false;cancel.Text="Zavrieť";AcceptButton=cancel;hint.Text="Detail meradla – údaje z databázy.";}else AcceptButton=save;
            CancelButton=cancel;
            Section("Základné údaje");
            ApplyMetrics(96);
            ResumeLayout(true);
            Shown+=(s,e)=>{UiLanguage.Apply(this);ApplyMetrics(DeviceDpi);FitToScreen(true);RefreshSelectedFonts();DesktopThemes.Apply(this);Icon=System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);};
            sections.SelectedIndexChanged+=(s,e)=>{if(IsHandleCreated&&!applyingMetrics)BeginInvoke(new Action(()=>{if(!IsDisposed)RefreshSelectedFonts();}));};
            DpiChanged+=(s,e)=>BeginInvoke(new Action(()=>{if(!IsDisposed){ApplyMetrics(DeviceDpi);FitToScreen(false);}}));
            FormClosing+=(s,e)=>{
                if(DialogResult!=DialogResult.OK)return;
                foreach(var (key,control) in values)
                {
                    if(control.Tag is not string caption||!caption.Contains('*')||!string.IsNullOrWhiteSpace(control.Text))continue;
                    e.Cancel=true;DialogResult=DialogResult.None;
                    for(Control? parent=control;parent!=null;parent=parent.Parent)
                        if(parent is TabPage tab){sections.SelectedTab=tab;break;}
                    control.Focus();
                    UiLanguage.Message(this,"Vyplňte povinné pole: "+caption.Replace("*","").Trim(),"VCK-METROLOGY CENTER",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                    return;
                }
            };
        }
        int Px(int logical)=>Math.Max(1,(int)Math.Round(logical*currentDpi/96.0*Math.Clamp(zoomFactor,0.65f,1.3f)));
        void FitToScreen(bool initial)
        {
            var area=Screen.FromControl(this).WorkingArea;
            int width=Math.Min(area.Width-16,Px(calibrationLayout?680:760)),height=Math.Min(area.Height-16,Px(720));
            if(calibrationLayout&&initial&&sections.SelectedTab!=null){
                // Compact short forms; long measurement steps retain scrolling.
                int required=Px(180)+fields.GetPreferredSize(new Size(Math.Max(1,width-Px(50)),0)).Height;
                height=Math.Min(height,Math.Max(Px(330),required));
            }
            MinimumSize=new Size(Math.Min(width,Px(390)),Math.Min(height,Px(340)));
            if(initial)Size=new Size(width,height);
            else Size=new Size(Math.Min(Width,area.Width),Math.Min(Height,area.Height));
            Location=new Point(Math.Clamp(Left,area.Left,Math.Max(area.Left,area.Right-Width)),Math.Clamp(Top,area.Top,Math.Max(area.Top,area.Bottom-Height)));
        }
        void ApplyMetrics(int dpi)
        {
            if(applyingMetrics)return;
            applyingMetrics=true;
            currentDpi=Math.Max(96,dpi);
            // Controls and native handles may retain previous fonts during DPI changes. Keep them alive until the dialog is disposed.
            // Use logical point fonts throughout. WinForms/Windows translate to the actual monitor DPI.
            // Simulated DPI in tests changes spacing, never the point size of text.
            if(bodyFont==null)
            {
                bodyFont=new Font("Segoe UI",logicalPoints,FontStyle.Regular,GraphicsUnit.Point);
                labelFont=new Font("Segoe UI",logicalPoints,FontStyle.Bold,GraphicsUnit.Point);
                headingFont=new Font("Segoe UI",logicalPoints*1.35f,FontStyle.Bold,GraphicsUnit.Point);
                ownedFonts.AddRange([bodyFont,labelFont,headingFont]);
            }
            frame.SuspendLayout();
            Font=bodyFont;frame.Font=bodyFont;sections.Font=bodyFont;buttons.Font=bodyFont;
            heading.Font=headingFont;hint.Font=bodyFont;
            heading.Margin=new Padding(0,0,0,Px(4));hint.Margin=Padding.Empty;
            banner.Padding=new Padding(Px(72),Px(14),Px(20),Px(14));
            buttons.Padding=new Padding(Px(8));
            foreach(var group in groups){group.Font=bodyFont;group.Padding=new Padding(Px(20),Px(10),Px(20),Px(16));}
            foreach(var picture in calibrationPictures){int height=Px(picture.Tag is int h?h:104);picture.MinimumSize=new Size(0,height);picture.Height=height;}
            foreach(var label in labels){label.Font=labelFont;label.Margin=new Padding(0,Px(10),0,Px(5));}
            foreach(var input in values.Values)
            {
                input.Font=bodyFont;input.Margin=new Padding(0,0,0,Px(5));
                int minHeight=Math.Max(Px(27),bodyFont.Height+Px(7));
                if(input is TextBox box){box.AutoSize=false;box.MinimumSize=new Size(0,minHeight);box.Height=box.Multiline?Math.Max(minHeight,Px(120)):minHeight;}
                else if(input is ComboBox combo)
                {
                    combo.MinimumSize=new Size(0,combo.PreferredHeight);
                    combo.DropDownHeight=Px(230);
                }
                else input.MinimumSize=new Size(0,minHeight);
            }
            foreach(var button in actionButtons)
            {button.Font=labelFont;button.Padding=new Padding(button==save||button==cancel?labelFont!.Height+Px(18):Px(12),Px(6),Px(12),Px(6));button.MinimumSize=new Size(Px(104),Px(36));button.Margin=new Padding(Px(4));}
            frame.ResumeLayout(true);PerformLayout();frame.PerformLayout();
            applyingMetrics=false;
        }
        void RefreshSelectedFonts()
        {
            if(sections.SelectedTab is not TabPage tab||bodyFont==null)return;
            tab.SuspendLayout();
            void Set(Control c)
            {
                // Hidden tab controls are realized lazily. Set the logical font after their native handles exist.
                if(c.Visible){_ = c.Handle;}
                var wanted=c is Label&&labels.Contains((Label)c)?labelFont!:c is Button?labelFont!:bodyFont;
                c.Font=wanted;
                if(c.IsHandleCreated)NativeTypography.Apply(c,wanted);
                foreach(Control child in c.Controls)Set(child);
            }
            Set(tab);tab.ResumeLayout(true);frame.PerformLayout();
            foreach(Control child in tab.Controls){child.PerformLayout();foreach(Control group in child.Controls)group.PerformLayout();}
            tab.Invalidate(true);
        }
        public void Section(string caption)
        {
            var tab=new TabPage(caption){BackColor=Color.White,Padding=Padding.Empty};
            var scroll=new Panel{Dock=DockStyle.Fill,AutoScroll=true,BackColor=Color.White,Margin=Padding.Empty};
            fields=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=false,ColumnCount=1,RowCount=0,Margin=Padding.Empty};
            var group=fields;
            void ResizeGroup(){if(group.IsDisposed)return;int height=group.GetPreferredSize(new Size(Math.Max(1,scroll.ClientSize.Width-SystemInformation.VerticalScrollBarWidth),0)).Height;group.Height=Math.Max(1,height);}
            scroll.SizeChanged+=(_,_)=>ResizeGroup();
            group.Layout+=(_,_)=>ResizeGroup();
            fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            groups.Add(fields);scroll.Controls.Add(fields);tab.Controls.Add(scroll);sections.TabPages.Add(tab);
        }
        const string LockedSuffix=" | Len na čítanie";
        const string PickerSuffix=" | Výber tlačidlom";
        void AddField(string key,string label,Control input,bool filePicker=false)
        {
            var caption=new Label{Text=label,AutoSize=true,ForeColor=DialogInk};
            bool Locked()=>input is TextBoxBase text?text.ReadOnly:!input.Enabled;
            void UpdateFieldStyle(){
                bool locked=Locked();
                string display=label+(locked?(filePicker?PickerSuffix:LockedSuffix):"");
                if(caption.Text!=UiLanguage.T(display))caption.Text=display;
                caption.ForeColor=locked?DesktopThemes.Current.Muted:DesktopThemes.Current.Text;
                input.AccessibleName=UiLanguage.T(display);
                input.AccessibleDescription=locked?UiLanguage.T(filePicker?"Súbor sa vyberá tlačidlom.":"Pole je len na čítanie; hodnotu možno kopírovať."):"";
                if(input is TextBoxBase field)DesktopThemes.StyleEntryText(field);
            }
            if(input is TextBox box){
                box.BorderStyle=BorderStyle.FixedSingle;box.BackColor=Color.White;box.ForeColor=DialogInk;
                if(box.ReadOnly&&!filePicker)box.PlaceholderText="Bez údaja";
                box.ReadOnlyChanged+=(_,_)=>UpdateFieldStyle();
            }
            if(input is not TextBoxBase)input.EnabledChanged+=(_,_)=>UpdateFieldStyle();
            input.Enter+=(_,_)=>{if(!Locked())caption.ForeColor=DesktopThemes.Current.Heading;};
            input.Leave+=(_,_)=>caption.ForeColor=Locked()?DesktopThemes.Current.Muted:DesktopThemes.Current.Text;
            labels.Add(caption);fieldLabels[key]=caption;Put(fields,caption);
            input.Tag=label;Put(fields,input);values.Add(key,input);UpdateFieldStyle();
        }
        public void TextField(string key,string label,string initial="")=>AddField(key,label,new TextBox{Text=initial,MaxLength=500,ReadOnly=readOnly,BorderStyle=BorderStyle.FixedSingle});
        public void NoteField(string key,string label,string value,bool locked)=>AddField(key,label,new TextBox{Text=value,Multiline=true,ScrollBars=ScrollBars.Vertical,MaxLength=4000,ReadOnly=locked,Height=120});
        public void SetFieldVisible(string key,bool visible){values[key].Visible=visible;fieldLabels[key].Visible=visible;values[key].Parent?.PerformLayout();}
        public void SelectSection(string label){foreach(TabPage tab in sections.TabPages)if(tab.Text==label){sections.SelectedTab=tab;break;}}
        public void ReadField(string key,string label,string value)=>AddField(key,label,new TextBox{Text=value,ReadOnly=true,BorderStyle=BorderStyle.FixedSingle});
        public void CheckedChoices(string key,string label,IEnumerable<string> options)
        {
            var list=new CheckedListBox{CheckOnClick=true,IntegralHeight=false,Height=240,HorizontalScrollbar=true};
            list.Items.AddRange(options.Cast<object>().ToArray());AddField(key,label,list);
        }
        public void SelectCheckedValue(string key,string value)
        {
            var list=(CheckedListBox)values[key];int index=list.Items.IndexOf(value);
            if(index>=0)list.SetItemChecked(index,true);
        }
        public string[] CheckedValues(string key)=>((CheckedListBox)values[key]).CheckedItems.Cast<string>().ToArray();
        public void AddAction(string text,Action action)
        {
            var button=new Button{Text=text,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink};
            button.Click+=(s,e)=>action();StyleAction(button);actionButtons.Add(button);Put(fields,button);
        }
        public ComboBox Choice(string key,string label,IEnumerable<string> options,string? initial=null,bool editable=false)
        {
            var c=new ComboBox{DropDownStyle=editable?ComboBoxStyle.DropDown:ComboBoxStyle.DropDownList};
            c.Items.AddRange(options.Cast<object>().ToArray());
            if(initial!=null)c.Text=initial;else if(c.Items.Count>0)c.SelectedIndex=0;
            AddField(key,label,c);
            if(!editable&&key is ("usage" or "mode" or "result" or "kind" or "action" or "condition" or "state" or "cal" or "ack" or "role" or "status"))UiLanguage.Choice(c);
            return c;
        }
        public void DateField(string key,string label)=>AddField(key,label,new DateTimePicker{Format=DateTimePickerFormat.Custom,CustomFormat="dd.MM.yyyy",MaxDate=DateTime.Today,Value=DateTime.Today});
        public void FileField(string key,string label)
        {
            var t=new TextBox{ReadOnly=true};AddField(key,label,t,filePicker:true);
            var b=new Button{Text="Vybrať súbor...",AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink};
            b.Click+=(s,e)=>{using var f=new OpenFileDialog{CheckFileExists=true,Filter=UiLanguage.T("Podporované súbory")+"|*.pdf;*.png;*.jpg;*.jpeg;*.txt;*.xlsx;*.docx"};if(f.ShowDialog(this)==DialogResult.OK)t.Text=f.FileName;};
            StyleAction(b);actionButtons.Add(b);Put(fields,b);
        }
        // Opt-in layout for the isolated DEV wizard only.
        public void PrepareCalibration(bool allowHold=false)
        {
            calibrationLayout=true;
            var selected=sections.TabPages.Cast<TabPage>().Last();
            foreach(var tab in sections.TabPages.Cast<TabPage>().ToArray()){
                if(tab==selected)continue;
                if(tab.Controls.Count==1&&tab.Controls[0].Controls.Count==1&&tab.Controls[0].Controls[0] is TableLayoutPanel group&&group.Controls.Count==0){
                    groups.Remove(group);sections.TabPages.Remove(tab);tab.Dispose();
                }
            }
            sections.SelectedTab=selected;
            cancel.Text="Zrušiť a zavrieť";
            hint.Text="Kalibrácia DEV • povinné polia * • bez uvoľnenia výsledku";
            if(allowHold){
                var hold=new Button{Text="Zadržať",AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,DialogResult=DialogResult.Yes};
                StyleAction(hold);hold.DialogResult=DialogResult.Yes;actionButtons.Add(hold);buttons.Controls.Add(hold);
            }
            ApplyMetrics(currentDpi);
        }
        public void InstrumentPreview(bool micrometer,string description,bool usePhoto=false)
        {
            var picture=new Panel{Height=Px(104),MinimumSize=new Size(0,Px(104)),BackColor=Color.FromArgb(245,248,251),AccessibleName=description};
#if !VCK_DEMO
            if(usePhoto){
                picture.Tag=160;picture.MinimumSize=new Size(0,Px(160));picture.Height=Px(160);
                // Decode the embedded photograph once; no external files or network requests.
                var photo=CalibrationInstrumentArt.LoadEmbeddedPhoto(micrometer);
                picture.Paint+=(_,e)=>CalibrationInstrumentArt.DrawPhoto(e.Graphics,picture.ClientRectangle,photo,description,picture.Font,micrometer);
                picture.Disposed+=(_,_)=>photo?.Dispose();
            }else
#endif
                picture.Paint+=(_,e)=>CalibrationInstrumentArt.Draw(e.Graphics,picture.ClientRectangle,micrometer,description,picture.Font);
            picture.SizeChanged+=(_,_)=>picture.Invalidate();
            calibrationPictures.Add(picture);Put(fields,picture);
        }
        internal static void VerifyCalibrationExit(Form owner)
        {
            for(int mode=0;mode<4;mode++){
                var expected=mode==3?DialogResult.Yes:DialogResult.Cancel;
                // Exercise close/cancel/Escape/hold with an unfilled mandatory field.
                using var dialog=new EntryDialog("DEV test",100);
                dialog.Section("Skúšobný krok");
                dialog.InstrumentPreview(mode%2==0,"DEMO");
                var choice=dialog.Choice("required","Rozsah *",["","0–25"]);
                dialog.PrepareCalibration(true);
                bool visible=false;
                dialog.Shown+=(_,_)=>dialog.BeginInvoke(new Action(()=>{
                    visible=dialog.sections.TabCount==1&&choice.Visible&&choice.Height>0&&choice.Width>0;
                    if(mode%4==0)dialog.Close();
                    else if(mode%4==1)dialog.cancel.PerformClick();
                    else if(mode%4==2){if(!dialog.ProcessDialogKey(Keys.Escape))dialog.Close();}
                    else dialog.actionButtons.Last().PerformClick();
                }));
                var result=dialog.ShowDialog(owner);
                if(!visible||result!=expected)throw new InvalidOperationException("Calibration dialog navigation/exit regression: "+mode+" "+result);
            }
        }
        public void SubmitText(string caption)=>save.Text=caption;
        public void PasswordField(string key,string label,string initial="")=>AddField(key,label,new TextBox{Text=initial,UseSystemPasswordChar=true,MaxLength=label.Contains("6–29",StringComparison.Ordinal)?29:256});
        public string Secret(string key)=>values[key].Text;
        public void ClearSecret(string key)=>values[key].Text="";
        public string Value(string key)=>(values[key] is ComboBox c&&c.DropDownStyle==ComboBoxStyle.DropDownList&&c.SelectedItem is string raw?raw:values[key].Text).Trim();
        public DateOnly Date(string key)=>DateOnly.FromDateTime(((DateTimePicker)values[key]).Value);
        public int? Interval(string key)
        {
            var s=Value(key);if(s=="")return null;
            if(!int.TryParse(s,out var n)||n<1||n>1200)throw new InvalidDataException("Interval musí byť 1 až 1200 mesiacov.");
            return n;
        }
        internal void VerifyFieldPresentation(string key,bool locked,bool filePicker=false)
        {
            if(values[key] is not TextBoxBase field)throw new InvalidOperationException("Expected text field "+key);
            string suffix=filePicker?UiLanguage.T("Výber tlačidlom"):UiLanguage.T("Len na čítanie");
            bool marked=fieldLabels[key].Text.EndsWith(" | "+suffix,StringComparison.Ordinal);
            if(field.ReadOnly!=locked||marked!=locked||field.BackColor!=(locked?DesktopThemes.ReadOnlyFieldBack:DesktopThemes.Current.Card))
                throw new InvalidOperationException("Field editability marker regression: "+key);
        }
        internal void VerifyMetrics()
        {
            foreach(var dpi in new[]{96,120,144,192})
            {
                ApplyMetrics(dpi);
                ClientSize=new Size(Px(740),Px(720));
                foreach(TabPage tab in sections.TabPages)
                {
                    sections.SelectedTab=tab;
                    PerformLayout();frame.PerformLayout();Application.DoEvents();
                    RefreshSelectedFonts();Application.DoEvents();
                    if(Math.Abs(bodyFont!.SizeInPoints-logicalPoints)>0.25f)throw new InvalidOperationException("Entry form font differs from configured size.");
                    if(buttons.Height<buttons.GetPreferredSize(new Size(buttons.Width,0)).Height)
                        throw new InvalidOperationException("Entry form footer clipped.");
                    foreach(var control in values.Values)
                    {
                        if(!tab.Contains(control))continue;
                        if(!control.Visible||control.Width<=0||control.Height<=0)throw new InvalidOperationException("Entry form field invisible: "+control.AccessibleName);
                        NativeTypography.Verify(control,logicalPoints);
                        if(control.Height<control.Font.Height)
                            throw new InvalidOperationException("Entry form input clipped: "+control.AccessibleName);
                    }
                    foreach(var label in labels)
                    {
                        if(!label.Visible)continue;
                        NativeTypography.Verify(label,logicalPoints);
                        if(label.Height<label.GetPreferredSize(new Size(label.Width,0)).Height)
                            throw new InvalidOperationException("Entry form label clipped: "+label.Text);
                    }
                }
                if(banner.Height>ClientSize.Height*0.35)throw new InvalidOperationException("Entry form header takes too much space.");
                if(sections.Height<Px(90))throw new InvalidOperationException("No usable entry form area.");
            }
        }
        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if(disposing){foreach(var font in ownedFonts)font.Dispose();ownedFonts.Clear();}
        }
    }

    void VerifyEntryForms()
    {
        EntryDialog.VerifyCalibrationExit(this);
        foreach(var scale in new[]{50,100,150,180})
        {
        using var dialog=new EntryDialog("Karta meradla",scale);
        dialog.TextField("asset","ID meradla / Maximo Asset Number *");
        dialog.TextField("name","Názov meradla *");
        dialog.ReadField("last","Posledná kalibrácia","");
        dialog.Choice("department","Oddelenie *",["Demo"]);
        dialog.Section("Priradenie a použitie");
        dialog.TextField("range","Merací rozsah *");
        dialog.NoteField("history","História poznámok","Záznam",true);
        dialog.Choice("usage","Používanie",["Aktívne","Skladované"]);
        dialog.Section("Kalibrácia");
        dialog.DateField("date","Dátum kalibrácie");
        dialog.FileField("file","Súbor * (max. 20 MB)");
        dialog.Show(this);Application.DoEvents();
        dialog.VerifyFieldPresentation("last",true);dialog.VerifyFieldPresentation("history",true);dialog.VerifyFieldPresentation("name",false);dialog.VerifyFieldPresentation("file",true,true);
        dialog.VerifyMetrics();dialog.Close();
        }
        using var card=new EntryDialog("Karta meradla",100,readOnly:true);
        card.TextField("detail","Posledná kalibrácia","2026-12-01");
        card.NoteField("newnote","Nová poznámka","",false);
        UiLanguage.Apply(card);DesktopThemes.Apply(card);card.VerifyFieldPresentation("detail",true);card.VerifyFieldPresentation("newnote",false);
    }
    string[] Assets()
    {
        if(!File.Exists(Database))return [];
        using var data=Query("SELECT asset_id FROM instrument ORDER BY asset_id");
        return data.AsEnumerable().Select(r=>r.Field<string>(0)!).ToArray();
    }
    async Task NewInstrument()=>await CreateInstrumentFromForm();
    async Task<string?> CreateInstrumentFromForm()
    {
        RequireWrite();
        using var f=new EntryDialog("Nové meradlo",uiZoom);
        string[] departments=[];
        if(File.Exists(Database)){using var data=Query("SELECT name FROM department ORDER BY name");departments=data.AsEnumerable().Select(r=>r.Field<string>(0)!).ToArray();}
        f.TextField("asset","ID meradla / Maximo Asset Number *");
        f.TextField("name","Názov *");f.TextField("maker","Výrobca *");f.TextField("serial","Sériové číslo (ak existuje)");f.TextField("model","Model");
        f.Section("Priradenie a použitie");
        f.Choice("department","Oddelenie * (možno zadať nové)",departments,editable:true);
        f.TextField("range","Merací rozsah *");f.TextField("purpose","Účel použitia *");f.TextField("owner","Zodpovedná osoba *");f.TextField("category","Kategória *");
        f.Choice("usage","Používanie",["Aktívne","Skladované"]);
        f.TextField("line","Linka / KC");f.TextField("station","Stanica");
        f.Section("Kalibračné intervaly");
        f.Choice("mode","Typ kalibrácie",["Interná","Externá","Bez kalibrácie"]);f.TextField("interval","Kalibračný interval (mesiace)");f.TextField("operational","Prevádzková kontrola (mesiace)");f.TextField("intermediate","Medzikalibračná kontrola (mesiace)");
        while(f.ShowDialog(this)==DialogResult.OK)
        {
            try{
        var x=new InstrumentInput(f.Value("asset"),f.Value("name"),f.Value("maker"),f.Value("serial"),f.Value("model"),f.Value("department"),f.Value("range"),f.Value("purpose"),f.Value("owner"),f.Value("category"),f.Value("usage")=="Aktívne"?"active":"stored",f.Value("mode") switch{"Interná"=>"internal","Externá"=>"external",_=>"none"},f.Value("line"),f.Value("station"),f.Interval("interval"),f.Interval("operational"),f.Interval("intermediate"));
                var path=Database;
                await AfterWrite(()=>{
                    LocalRecords.AddInstrument(path,x);
                    using var verify=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=path,Mode=SqliteOpenMode.ReadOnly,Pooling=false}.ToString());
                    verify.Open();using var cmd=verify.CreateCommand();
                    cmd.CommandText="SELECT COUNT(*) FROM instrument WHERE asset_id=$asset";
                    cmd.Parameters.AddWithValue("$asset",x.Asset.Trim().Normalize().ToUpperInvariant());
                    if(Convert.ToInt64(cmd.ExecuteScalar())!=1)throw new InvalidOperationException("Uložené meradlo sa nepodarilo overiť v databáze: "+path);
                });
                return x.Asset.Trim().Normalize().ToUpperInvariant();
            }catch(Exception ex){UiLanguage.Message(this,ex.Message,"VCK-METROLOGY CENTER",MessageBoxButtons.OK,MessageBoxIcon.Warning);f.DialogResult=DialogResult.None;}
        }
        return null;
    }
    async Task EditInstrument(string asset)
    {
        RequireWrite();
        if(IsAdmin){await EditFullInstrument(asset);return;}
        var path=Database;
        var before=LocalRecords.GetProfile(path,asset);
        var x=before.Values;
        using var form=new EntryDialog("Upraviť meradlo",uiZoom);
        form.ReadField("asset","ID meradla",asset);
        form.TextField("name","Názov *",x.Name);
        form.TextField("maker","Výrobca *",x.Maker);
        form.TextField("model","Model",x.Model);
        form.TextField("range","Merací rozsah",x.Range);
        form.TextField("interval","Kalibračný interval (mesiace)",x.Interval?.ToString()??"");
        form.Section("Priradenie a použitie");
        form.TextField("purpose","Účel použitia",x.Purpose);
        form.TextField("owner","Zodpovedná osoba",x.Owner);
        form.TextField("category","Kategória",x.Category);
        form.TextField("line","Linka / KC",x.Line);
        form.TextField("station","Stanica",x.Station);
        while(form.ShowDialog(this)==DialogResult.OK){
            try{
                var next=new LocalRecords.Profile(form.Value("name"),form.Value("maker"),form.Value("model"),
                    form.Value("range"),form.Value("purpose"),form.Value("owner"),form.Value("category"),
                    form.Value("line"),form.Value("station"),form.Interval("interval"));
                if(next!=x)await AfterWrite(()=>LocalRecords.SaveProfile(path,asset,before,next));
                return;
            }catch(InvalidDataException ex){
                UiLanguage.Message(this,ex.Message,"Upraviť meradlo",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                form.DialogResult=DialogResult.None;
            }
        }
    }
    async Task EditManualReview(string asset)
    {
        RequireWrite();
        var path=Database;var before=LocalRecords.GetFullProfile(path,asset);var d=before.Values.Details;
        var previous=LocalRecords.GetManualReview(path,asset);var evidence=LocalRecords.GetReviewEvidence(path,asset);
        var choices=new Dictionary<string,string>{{"unreviewed","Nevyhodnotené"},{"approved","Vyhovuje"},{"prohibited","Nevyhovuje"},{"restricted","Obmedzenie"}};
        using var form=new EntryDialog("Metrologické vyhodnotenie",uiZoom);
        form.ReadField("asset","Meradlo",asset+" | "+before.Values.Basic.Name);
        form.ReadField("technical","Výsledok podľa kalibrácie (informácia)",MetroText(d.State));
        form.ReadField("last","Posledná kalibrácia",d.LastCalibration);
        form.ReadField("cert","Číslo certifikátu",d.Certificate);
        if(previous!=null)form.ReadField("previous","Posledné vyhodnotenie",previous.Author+" | "+previous.At);
        string current=LocalRecords.GetReviewValue(path,asset);
        var selection=form.Choice("review-status","Metrologický stav *",choices.Values,choices.GetValueOrDefault(current,choices["unreviewed"]));
        form.NoteField("restriction","Popis obmedzenia (povinné)",previous?.Restriction??"",false);
        form.NoteField("review-reason","Poznámka k vyhodnoteniu (voliteľná)",previous?.Reason??"",false);
        void RestrictionVisibility()=>form.SetFieldVisible("restriction",form.Value("review-status")=="Obmedzenie");
        selection.SelectedIndexChanged+=(_,_)=>RestrictionVisibility();RestrictionVisibility();
        while(form.ShowDialog(this)==DialogResult.OK){
            try{
                var state=choices.First(x=>x.Value==form.Value("review-status")).Key;var reason=form.Value("review-reason");
                var restriction=state=="restricted"?form.Value("restriction"):"";
                if(state=="restricted"&&string.IsNullOrWhiteSpace(restriction))throw new InvalidDataException("Vyplňte povinný popis obmedzenia.");
                await AfterWrite(()=>LocalRecords.SaveManualReview(path,asset,before,previous,state,reason,restriction,evidence));return;
            }catch(InvalidDataException ex){UiLanguage.Message(this,ex.Message,"Metrologické vyhodnotenie",MessageBoxButtons.OK,MessageBoxIcon.Warning);form.DialogResult=DialogResult.None;}
        }
    }
    async Task EditFullInstrument(string asset)
    {
        RequireWrite();if(!IsAdmin)throw new UnauthorizedAccessException("Úplná oprava je dostupná iba administrátorovi.");
        var path=Database;var before=LocalRecords.GetFullProfile(path,asset);var x=before.Values.Basic;var d=before.Values.Details;
        using var form=new EntryDialog("Upraviť všetky údaje meradla",uiZoom);
        form.ReadField("asset","ID meradla – stabilný identifikátor",asset);
        form.TextField("name","Názov *",x.Name);form.TextField("maker","Výrobca *",x.Maker);form.TextField("serial","Sériové číslo",d.Serial);
        form.TextField("model","Model",x.Model);form.TextField("department","Oddelenie *",d.Department);form.TextField("category","Kategória",x.Category);
        form.TextField("line","Linka / KC",x.Line);form.TextField("station","Stanica",x.Station);form.TextField("tool","Tool ID",d.ToolId);
        form.Section("Použitie a kalibrácia");
        form.TextField("range","Merací rozsah",x.Range);form.TextField("purpose","Účel použitia",x.Purpose);form.TextField("owner","Zodpovedná osoba",x.Owner);
        var usage=new Dictionary<string,string>{{"","Neurčené"},{"active","Používané"},{"stored","Skladované"}};
        var modes=new Dictionary<string,string>{{"","Neurčené"},{"internal","Interná"},{"external","Externá"},{"none","Bez kalibrácie"}};
        var states=new Dictionary<string,string>{{"valid","Platné"},{"invalid","Neplatné"},{"restricted","Obmedzené použitie"},{"failed","Nevyhovuje"},{"in_calibration","V kalibrácii"},{"retired","Vyradené"},{"unreviewed","Neoverené"}};
        form.Choice("full-usage","Použitie",usage.Values,usage.GetValueOrDefault(d.Usage,"Neurčené"));
        form.Choice("full-mode","Typ kalibrácie",modes.Values,modes.GetValueOrDefault(d.Mode,"Neurčené"));
        form.TextField("last","Posledná kalibrácia (dd.MM.rrrr alebo rrrr-MM-dd)",d.LastCalibration);
        form.TextField("interval","Kalibračný interval (mesiace)",x.Interval?.ToString()??"");
        form.TextField("op","Operatívna kontrola (mesiace)",d.Operational?.ToString()??"");
        form.TextField("mid","Medzikalibračná kontrola (mesiace)",d.Intermediate?.ToString()??"");
        form.Choice("full-state","Metrologický stav (výsledok)",states.Values,states.GetValueOrDefault(d.State,"Neoverené"));
        form.Section("Ďalšie údaje");
        form.TextField("result","Výsledok podľa zdroja",d.SourceResult);form.TextField("certificate","Číslo certifikátu",d.Certificate);
        form.TextField("label","Kalibračná nálepka",d.LabelPresent);form.TextField("labeltype","Druh nálepky",d.LabelType);form.TextField("oldnotes","Pôvodná poznámka evidencie",d.Notes);
        form.Choice("full-review","Vyžaduje kontrolu",["Áno","Nie"],d.NeedsReview?"Áno":"Nie");
        form.TextField("reason","Dôvod opravy *");
        while(form.ShowDialog(this)==DialogResult.OK)
        {
            try{
                string Code(Dictionary<string,string> map,string key)=>map.First(p=>p.Value==form.Value(key)).Key;
                var last=form.Value("last");
                if(last!=""){
                    if(!DateOnly.TryParseExact(last,new[]{"yyyy-MM-dd","d.M.yyyy","d. M. yyyy","dd.MM.yyyy"},CultureInfo.InvariantCulture,DateTimeStyles.None,out var date))
                        throw new InvalidDataException("Neplatný dátum poslednej kalibrácie.");
                    last=date.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
                }
                var basic=new LocalRecords.Profile(form.Value("name"),form.Value("maker"),form.Value("model"),form.Value("range"),form.Value("purpose"),form.Value("owner"),form.Value("category"),form.Value("line"),form.Value("station"),form.Interval("interval"));
                var details=new LocalRecords.FullDetails(form.Value("serial"),form.Value("department"),Code(usage,"full-usage"),Code(modes,"full-mode"),
                    form.Interval("op"),form.Interval("mid"),last,Code(states,"full-state"),form.Value("result"),form.Value("certificate"),
                    form.Value("label"),form.Value("labeltype"),form.Value("oldnotes"),form.Value("tool"),form.Value("full-review")=="Áno");
                var after=new LocalRecords.FullProfile(basic,details);
                if(after==before.Values)return;
                if((details.LastCalibration!=d.LastCalibration||details.State!=d.State)&&UiLanguage.Message(this,"Meníte evidenčný dátum alebo metrologický výsledok. Pôvodná história kalibrácií a PDF ostanú zachované. Potvrdiť opravu?","Upraviť meradlo",MessageBoxButtons.YesNo,MessageBoxIcon.Warning)!=DialogResult.Yes){form.DialogResult=DialogResult.None;continue;}
                var reason=form.Value("reason");await AfterWrite(()=>LocalRecords.SaveFullProfile(path,asset,before,after,reason));return;
            }catch(InvalidDataException ex){UiLanguage.Message(this,ex.Message,"Upraviť meradlo",MessageBoxButtons.OK,MessageBoxIcon.Warning);form.DialogResult=DialogResult.None;}
            catch(SqliteException ex) when(ex.SqliteErrorCode==19){UiLanguage.Message(this,"Zadané údaje porušujú pravidlá databázy (napríklad duplicitné sériové číslo).","Upraviť meradlo",MessageBoxButtons.OK,MessageBoxIcon.Warning);form.DialogResult=DialogResult.None;}
        }
    }
    async Task NewCalibration(string? asset=null)
    {
        RequireWrite();
        var assets=Assets();if(assets.Length==0)throw new InvalidOperationException("Najprv pridajte meradlo.");
        using var f=new EntryDialog("Nová kalibrácia",uiZoom);
        f.Choice("asset","Meradlo / ID *",assets,asset);f.DateField("date","Dátum kalibrácie *");f.TextField("performer","Vykonal – technik / dodávateľ *");
        f.Choice("mode","Typ kalibrácie",["Interná","Externá"]);f.Choice("result","Výsledok",["Vyhovuje","Vyhovuje s obmedzením","Nevyhovuje"]);
        f.TextField("certificate","Číslo certifikátu *");
        if(f.ShowDialog(this)!=DialogResult.OK)return;
        var x=new CalibrationInput(f.Value("asset"),f.Date("date"),f.Value("performer"),f.Value("mode")=="Interná"?"internal":"external",f.Value("result"),f.Value("certificate"));
        await AfterWrite(()=>LocalRecords.AddCalibration(Database,x));
    }
    async Task UploadAttachment(string? asset=null)
    {
        RequireWrite();
        var assets=Assets();if(assets.Length==0)throw new InvalidOperationException("Najprv pridajte meradlo.");
        using var f=new EntryDialog("Nahrať certifikát alebo prílohu",uiZoom);
        var selected=f.Choice("asset","Meradlo / ID *",assets,asset);
        var cal=f.Choice("cal","Priradiť ku kalibrácii",["Bez konkrétnej kalibrácie"]);
        var ids=new Dictionary<string,long>();
        void Reload()
        {
            ids.Clear();cal.Items.Clear();cal.Items.Add("Bez konkrétnej kalibrácie");
            using var data=Query("SELECT c.id,c.calibration_date,coalesce(c.certificate_number,'') AS cert FROM calibration c JOIN instrument i ON i.id=c.instrument_id WHERE i.asset_id=$asset ORDER BY c.calibration_date DESC,c.id DESC",selected.Text);
            foreach(DataRow r in data.Rows){var id=Convert.ToInt64(r[0]);var display=$"{r[1]} | {r[2]} | #{id}";ids[display]=id;cal.Items.Add(display);}
            cal.SelectedIndex=0;
        }
        selected.SelectedIndexChanged+=(s,e)=>Reload();Reload();
        f.Choice("kind","Typ súboru",["Kalibračný certifikát (PDF)","Iná príloha"]);f.TextField("description","Popis / poznámka");f.FileField("file","Súbor * (max. 20 MB)");
        if(f.ShowDialog(this)!=DialogResult.OK)return;
        var a=f.Value("asset");long? c=ids.TryGetValue(f.Value("cal"),out var id)?id:null;
        var kind=f.Value("kind")=="Kalibračný certifikát (PDF)"?"certificate":"attachment";var desc=f.Value("description");var path=f.Value("file");
        if(kind=="certificate"&&c==null){
            var db=Database;var bytes=CertificateMatcher.ReadBytes(path);
            BatchCandidate item;
            busy=true;
            try{item=await Task.Run(()=>CertificateMatcher.InspectBytes(path,bytes,LocalRecords.BatchAssets(db),CancellationToken.None));}
            finally{busy=false;}
            if(Database!=db)throw new InvalidOperationException("Databáza sa zmenila, zopakujte import.");
            var dates=item.Dates??new();
            using var review=new EntryDialog("Overiť údaje z PDF – "+a,uiZoom);
            review.Choice("apply","Zápis dátumu",["Zapísať potvrdený dátum","Len uložiť PDF"],dates.Date!=null&&(item.Asset==null||item.Asset==a)?"Zapísať potvrdený dátum":"Len uložiť PDF");
            review.TextField("date","Dátum kalibrácie (DD.MM.RRRR)",CertificateDateReader.Display(dates.Date));
            review.TextField("due","Nasledujúci termín v PDF (interval sa nemení)",CertificateDateReader.Display(dates.Due));
            review.TextField("performer","Vykonal / dodávateľ",dates.Performer);
            review.Choice("result","Výsledok",CertificateResults,dates.Result==""?"Neurčený":dates.Result);
            review.TextField("review","Rozpoznané údaje – skontrolujte PDF",item.Serial+" | "+dates.Detail+(item.Asset!=null&&item.Asset!=a?" | POZOR: PDF označuje "+item.Asset:""));
            if(review.ShowDialog(this)!=DialogResult.OK)return;
            CalibrationInput? confirmed=null;
            if(review.Value("apply")=="Zapísať potvrdený dátum"){
                if(item.Asset!=null&&item.Asset!=a)throw new InvalidDataException("PDF označuje iné meradlo – dátum nemožno potvrdiť.");
                confirmed=ConfirmedCertificateInput(db,a,item,review.Value("date"),review.Value("performer"),review.Value("result"));
                if(!ConfirmCertificateReview(this))return;
            }
            var shared=string.IsNullOrWhiteSpace(syncFolder)?null:RequireSyncFolder();
            var directory=DataDirectory;
            await AfterWrite(()=>{
                LocalRecords.AttachBatch(db,a,item,bytes,false,confirmed,desc,true);
                if(shared==null)LocalCertificateFiles.SaveBytes(directory,a,Path.GetFileName(path),bytes);
                else ArchiveSharedCertificate(shared,db,a,item,bytes);
            });
            return;
        }
        await AfterWrite(()=>{
            LocalRecords.Attach(Database,a,c,kind,desc,path);
            LocalCertificateFiles.Save(DataDirectory,a,path);
        });
    }
    Task ImportSharedCertificates()=>ScanSharedCertificates(true);
    async Task ScanSharedCertificates(bool manual)
    {
        RequireWrite();
        var folder=Path.Combine(RequireSyncFolder(),"Certificates");
        var database=Database;
        if(!manual&&!Directory.Exists(folder))return;
        if(!Directory.Exists(folder))throw new DirectoryNotFoundException(folder);
        if(!File.Exists(database))throw new InvalidOperationException("Najprv načítajte evidenciu meradiel.");
        bool changed=false;
        void Scan(){
            LocalRecords.Ensure(database);
            using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=database,Mode=SqliteOpenMode.ReadOnly,Pooling=false}.ToString());
            db.Open();
            var assets=new List<BatchAsset>();
            using(var cmd=db.CreateCommand()){
                cmd.CommandText="SELECT asset_id,coalesce(serial,''),metrological_state,coalesce(manufacturer,''),coalesce(model,''),coalesce(name,'') FROM instrument";
                using var reader=cmd.ExecuteReader();
                while(reader.Read())assets.Add(new BatchAsset(reader.GetString(0),reader.GetString(1),reader.GetString(2),reader.GetString(3),reader.GetString(4),reader.GetString(5)));
            }
            var hashes=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using(var cmd=db.CreateCommand()){
                cmd.CommandText="SELECT sha256 FROM local_attachment";
                using var reader=cmd.ExecuteReader();while(reader.Read())hashes.Add(reader.GetString(0));
            }
            var revokedHashes=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using(var cmd=db.CreateCommand()){
                cmd.CommandText="SELECT DISTINCT hash FROM revoked_attachment WHERE NOT EXISTS (SELECT 1 FROM local_attachment a WHERE a.sha256=revoked_attachment.hash)";
                using var reader=cmd.ExecuteReader();while(reader.Read())revokedHashes.Add(reader.GetString(0));
            }
            db.Close();
            var assetArray=assets.ToArray();
            var assetKey=CertificateMatcher.Hash(System.Text.Encoding.UTF8.GetBytes(System.Text.Json.JsonSerializer.Serialize(assetArray)));
            var options=new EnumerationOptions{RecurseSubdirectories=true,IgnoreInaccessible=false,AttributesToSkip=FileAttributes.ReparsePoint};
            foreach(var file in Directory.EnumerateFiles(folder,"*.pdf",options)){
                if(revokedHashes.Count>0){
                    string hash;
                    using(var stream=File.OpenRead(file))hash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream));
                    if(revokedHashes.Contains(hash)){
                        var archive=Path.Combine(Path.GetDirectoryName(folder)!,"Backups","RevokedCertificates",hash);
                        Directory.CreateDirectory(archive);
                        var destination=Path.Combine(archive,Path.GetFileName(file));
                        if(!File.Exists(destination))File.Move(file,destination);
                        else{
                            string archivedHash;
                            using(var stream=File.OpenRead(destination))archivedHash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream));
                            if(!string.Equals(hash,archivedHash,StringComparison.OrdinalIgnoreCase))throw new IOException("Archív certifikátu obsahuje odlišný súbor.");
                            File.Delete(file);
                        }
                        certificateScanCache.Remove(file);
                        changed=true;
                        continue;
                    }
                }
                var info=new FileInfo(file);
                var key=database+"|"+assetKey+"|"+info.Length+"|"+info.LastWriteTimeUtc.Ticks;
                if(!manual&&certificateScanCache.TryGetValue(file,out var previous)&&previous==key)continue;
                var candidate=CertificateMatcher.Inspect(file,assetArray,hashes,CancellationToken.None);
                if(candidate.Automatic&&candidate.Asset!=null){
                    LocalRecords.AttachBatch(database,candidate.Asset,candidate,CertificateMatcher.ReadBytes(file),true,description:"Shared folder import");
                    changed=true;
                }
                if(candidate.Status!="Chyba čítania")certificateScanCache[file]=key;
            }
        }
        if(manual){await AfterWrite(Scan);return;}
        busy=true;
        try{
            await Task.Run(Scan);
            if(changed&&!IsDisposed&&page=="Certifikáty")Navigate(page);
        }finally{busy=false;}
    }
    string? certificateAssetFilter;
    void CertificatePage(TableLayoutPanel stack)
    {
        var asset=certificateAssetFilter;
        certificateAssetFilter=null;
        if(asset!=null){
            Put(stack,Note("Certifikáty meradla: "+asset));
            Put(stack,ActionButton("Zobraziť všetky certifikáty",()=>{Navigate("Certifikáty");return Task.CompletedTask;}));
        }
        if(CanWrite){
            var actions=new FlowLayoutPanel{AutoSize=true,WrapContents=true,Dock=DockStyle.Fill};
            actions.Controls.Add(ActionButton("+ Nahrať certifikát / prílohu",()=>UploadAttachment()));
            actions.Controls.Add(ActionButton("Automatické hromadné priradenie",BatchCertificates));
            actions.Controls.Add(ActionButton("Načítať certifikáty zo spoločného priečinka",ImportSharedCertificates));
            actions.Controls.Add(ActionButton("Spätne doplniť dátumy z PDF",()=>BackfillCertificateDates(asset)));
            Put(stack,actions);
        }
        Put(stack,Note("TEST: dokumenty sú v lokálnej databáze aj v priečinku Dokumenty/Meradla podľa ID meradla. SharePoint nie je pripojený."));
        if(testMode||!File.Exists(Database))return;
        if(CanWrite)LocalRecords.Ensure(Database);
        if(!AttachmentTableExists()){Put(stack,Note("Zatiaľ nie sú nahraté prílohy."));return;}
        var data=Query("SELECT a.id AS 'Interné ID',i.asset_id AS 'ID meradla',i.name AS 'Meradlo',a.filename AS 'Súbor',a.kind AS 'Typ',coalesce(c.certificate_number,a.certificate_number) AS 'Číslo certifikátu',c.calibration_date AS 'Dátum kalibrácie',a.description AS 'Popis',a.uploaded_at AS 'Nahrané UTC',a.actor AS 'Používateľ' FROM local_attachment a JOIN instrument i ON i.id=a.instrument_id LEFT JOIN calibration c ON c.id=a.calibration_id WHERE "+Scope+(asset==null?"":" AND i.asset_id=$asset")+" ORDER BY a.id DESC",asset);
        var list=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList};var choices=new Dictionary<string,long>();
        foreach(DataRow r in data.Rows){var k=$"{r["ID meradla"]} | {r["Súbor"]} | #{r[0]}";choices[k]=Convert.ToInt64(r[0]);list.Items.Add(k);}
        if(list.Items.Count>0)list.SelectedIndex=0;
        if(data.Rows.Count==0)Put(stack,Note("Pre toto meradlo nie je nahratý žiadny súbor."));
        Put(stack,list);
        Put(stack,ActionButton("Náhľad PDF v aplikácii",async()=>{
            if(!choices.TryGetValue(list.Text,out var id))throw new InvalidOperationException("Vyberte certifikát.");
            var file=ReadScopedAttachment(id);
            if(!Path.GetExtension(file.Name).Equals(".pdf",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Náhľad podporuje PDF.");
            await CertificatePreview.ShowAsync(this,file.Name,file.Bytes);
        }));
        Put(stack,ActionButton("Uložiť kópiu vybraného súboru",()=>{
            if(!choices.TryGetValue(list.Text,out var id))throw new InvalidOperationException("Vyberte prílohu.");
            var file=ReadScopedAttachment(id);
            using var picker=new SaveFileDialog{FileName=file.Name,Filter=UiLanguage.T("Pôvodný typ súboru")+"|*"+Path.GetExtension(file.Name),OverwritePrompt=true,AddExtension=true};
            if(picker.ShowDialog(this)==DialogResult.OK){
                if(!Path.GetExtension(picker.FileName).Equals(Path.GetExtension(file.Name),StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Prípona musí zostať zachovaná.");
                File.WriteAllBytes(picker.FileName,file.Bytes);
            }
            return Task.CompletedTask;
        }));
        if(IsAdmin)Put(stack,ActionButton("Odstrániť vybraný certifikát",()=>{
            if(!choices.TryGetValue(list.Text,out var id))throw new InvalidOperationException("Vyberte certifikát.");
            if(!IsAdmin)throw new UnauthorizedAccessException();
            _=ReadScopedAttachment(id);
            if(MessageBox.Show(this,"Zrušiť priradenie vybraného certifikátu? Originál zostane v archíve. Zmena sa prenesie synchronizáciou.","VCK-MC",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return Task.CompletedTask;
            LocalRecords.RevokeCertificate(Database,id);
            certificateAssetFilter=asset;Navigate("Certifikáty");
            return Task.CompletedTask;
        }));
        AddReadGrid(stack,data);
        Put(stack,Note("Kalibračné záznamy s evidovaným číslom certifikátu (aj bez nahratého súboru):"));
        AddReadGrid(stack,Query("SELECT i.asset_id AS 'ID',c.calibration_date AS 'Dátum',c.certificate_number AS 'Číslo certifikátu' FROM calibration c JOIN instrument i ON i.id=c.instrument_id WHERE coalesce(c.certificate_number,'')<>'' AND "+Scope+(asset==null?"":" AND i.asset_id=$asset")+" ORDER BY c.calibration_date DESC",asset));
    }
}

