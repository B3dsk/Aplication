using System.Diagnostics;
using System.Text.Json;
using Microsoft.Data.Sqlite;
namespace CckMc.Desktop;
internal sealed partial class MainWindow
{
    sealed record DataOptions(string? Directory,string SharePointLink,string CertificateFolder="",string DocumentFolder="",string CertificateLink="",string DocumentLink="",string ExternalCalibrationLink="",string ListLink="",string SyncFolder="");
    string? activeDataDirectory;
    string sharePointLink="";
    string certificateFolder="",documentFolder="",syncFolder="";
    string certificateLink="",documentLink="",externalCalibrationLink="";
    string DataOptionsPath=>Path.Combine(root,"data-source.json");
    static bool IsSharePointLink(string value)=>Uri.TryCreate(value,UriKind.Absolute,out var uri)
        &&uri.Scheme=="https"&&uri.UserInfo.Length==0&&uri.IsDefaultPort
        &&(uri.Host.EndsWith(".sharepoint.com",StringComparison.OrdinalIgnoreCase)
            ||uri.Host.Equals("intranet.volvocars.net",StringComparison.OrdinalIgnoreCase));
    static string ValidateLocalDirectory(string value)
    {
        if(!Path.IsPathFullyQualified(value)||value.StartsWith(@"\\",StringComparison.Ordinal))throw new InvalidDataException("DB musí byť na lokálnom pevnom disku.");
        var full=Path.GetFullPath(value);
        if(new DriveInfo(Path.GetPathRoot(full)!).DriveType!=DriveType.Fixed)throw new InvalidDataException("Sieťová alebo vymeniteľná cesta nie je povolená pre SQLite.");
        foreach(var variable in new[]{"OneDrive","OneDriveCommercial","OneDriveConsumer"})
        {
            var sync=Environment.GetEnvironmentVariable(variable);
            if(!string.IsNullOrWhiteSpace(sync))
            {
                var prefix=Path.TrimEndingDirectorySeparator(Path.GetFullPath(sync));
                if(full.Equals(prefix,StringComparison.OrdinalIgnoreCase)||full.StartsWith(prefix+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("SQLite nesmie byť v synchronizovanom OneDrive/SharePoint priečinku.");
            }
        }
        return full;
    }
    void LoadDataSettings()
    {
        if(!File.Exists(DataOptionsPath))return;
        try{
            var options=JsonSerializer.Deserialize<DataOptions>(File.ReadAllText(DataOptionsPath))??throw new InvalidDataException();
            if(options.Directory!=null)activeDataDirectory=ValidateLocalDirectory(options.Directory);
            sharePointLink=IsSharePointLink(options.SharePointLink)?options.SharePointLink:"";
            certificateFolder=options.CertificateFolder??"";documentFolder=options.DocumentFolder??"";
            certificateLink=IsSharePointLink(options.CertificateLink??"")?options.CertificateLink:"";
            documentLink=IsSharePointLink(options.DocumentLink??"")?options.DocumentLink:"";
            externalCalibrationLink=IsSharePointLink(options.ExternalCalibrationLink??"")?options.ExternalCalibrationLink:"";
            syncFolder=options.SyncFolder??"";
        }catch(Exception ex){
            UiLanguage.Message(this,"Konfiguráciu zdroja nemožno načítať: "+ex.Message+"\r\nPoužíva sa pôvodný lokálny priečinok. Skontrolujte Nastavenia.","VCK Metrology Center",MessageBoxButtons.OK,MessageBoxIcon.Warning);
        }
    }
    void SaveDataOptions(string? directory,string link)
    {
        if(!testMode)AtomicText(DataOptionsPath,JsonSerializer.Serialize(new DataOptions(directory,link,certificateFolder,documentFolder,certificateLink,documentLink,externalCalibrationLink,"",syncFolder)));
        activeDataDirectory=directory;sharePointLink=link;
    }
    void CheckDataIdle()
    {
        RequireAdmin();
        if(busy||mirrorWorking||mailWorking)throw new InvalidOperationException("Prebieha zápis alebo synchronizácia. Skúste po dokončení.");
    }
    long InstrumentCount()
    {
        if(!File.Exists(Database))return 0;
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=Database,Mode=SqliteOpenMode.ReadOnly,Pooling=false}.ToString());
        db.Open();using var c=db.CreateCommand();c.CommandText="SELECT COUNT(*) FROM instrument";return (long)c.ExecuteScalar()!;
    }
    async Task ImportFromFile(bool reset)
    {
        CheckDataIdle();
        if(File.Exists(Database)&&!reset&&InstrumentCount()>0)
            throw new InvalidOperationException("Evidencia obsahuje meradlá. Pre nový test použite Reset DB v Nastaveniach.");
        using var picker=new OpenFileDialog{Filter="Excel (*.xlsx)|*.xlsx",CheckFileExists=true,Title=UiLanguage.T(reset?"Reset DB – vyberte nový zdroj XLSX":"Import evidencie XLSX")};
        if(picker.ShowDialog(this)!=DialogResult.OK)return;
        CheckDataIdle();
        var source=picker.FileName;
        var old=Database;
        if(File.Exists(old)&&UiLanguage.Message(this,"Vytvorí sa nová evidencia z vybraného Excelu. Pôvodná DB vrátane certifikátov a auditu ostane na pôvodnej ceste: "+old+"\r\nPokračovať?","Reset databázy – DEV",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
        CheckDataIdle();
        busy=true;tools.Enabled=false;surface.Enabled=false;state.Text="Overujem a importujem Excel...";
        string? created=null;bool switched=false;
        try
        {
            var folder=ValidateLocalDirectory(Path.Combine(root,"dataset-"+Guid.NewGuid().ToString("N")));
            created=folder;
            var target=Path.Combine(folder,"VCK-MC.db");
            var result=await Task.Run(()=>CckMc.Program.ImportWorkbook(source,target));
            // Atomic pointer switch only after complete validated import. Never delete or overwrite old DB.
            if(File.Exists(Database)){
                var safety=Path.Combine(root,"BeforeRestore");
                PublishSharedSnapshot(Database,safety).GetAwaiter().GetResult();
            }
            SaveDataOptions(folder,sharePointLink);switched=true;
            lastPublishedFingerprint="";nextBackupCheck=DateTimeOffset.MinValue;
            string mirrorStatus;
            try{await Task.Run(()=>LocalRecords.Sync(target,Path.Combine(folder,"Excel")));mirrorStatus="Excelový výstup vytvorený.";}
            catch{mirrorStatus="Excelový výstup čaká na synchronizáciu.";}
            state.Text=$"Import úspešný: {result.Instruments} meradiel, {result.Receipts} príjmov, {result.CalibrationHistory} kalibrácií. "+mirrorStatus;
            var report=state.Text;
            busy=false;Navigate("Dashboard");state.Text=report;
            UiLanguage.Message(this,report+"\r\nNová DB: "+target+(File.Exists(old)?"\r\nPôvodná DB zachovaná: "+old:""),"Import dokončený",MessageBoxButtons.OK,MessageBoxIcon.Information);
        }
        catch
        {
            if(!switched&&created!=null&&Directory.Exists(created))
                try{Directory.Delete(created,true);}catch(IOException){}catch(UnauthorizedAccessException){}
            throw;
        }
        finally{busy=false;tools.Enabled=true;surface.Enabled=true;}
    }
    void DataSettingsPage(TableLayoutPanel stack)
    {
        RequireAdmin();
        Put(stack,TotalDeleteAction());
        Put(stack,ActionButton("Hromadné úpravy meradiel – interval podľa výrobcu",EditBulkInterval));
        Put(stack,ActionButton("Riešiť súbežné revízie DB (správca)",ReconcileCurrentBranches));
        Put(stack,ActionButton("Späť do nastavení",()=>{Navigate("Nastavenia");return Task.CompletedTask;}));
        Put(stack,Note("Meradlá sa ukladajú lokálne. Spoločné účty v Central_Accounts sa načítavajú pri štarte VCK."));
        Put(stack,Heading("Spoločné úložisko OneDrive / SharePoint"));
        Put(stack,Note("Priraďte koreňový priečinok VCK-MC. Pôvodné importované aj nové meradlá sa dopĺňajú automaticky; existujúce údaje sa neprepisujú. Prenos ďalších zmien, kalibrácií a príloh zapnite samostatne na každom PC."));
        Put(stack,Note(string.IsNullOrWhiteSpace(syncFolder)?"Spoločný priečinok nie je nastavený.":syncFolder));
        Put(stack,ActionButton("Priradiť spoločný priečinok OneDrive",()=>{
            CheckDataIdle();
            using var picker=new FolderBrowserDialog{Description=UiLanguage.T("Spoločný synchronizovaný priečinok"),ShowNewFolderButton=false};
            if(Directory.Exists(syncFolder))picker.SelectedPath=syncFolder;
            if(picker.ShowDialog(this)!=DialogResult.OK)return Task.CompletedTask;
            var previous=syncFolder;
            try{
                syncFolder=Path.GetFullPath(picker.SelectedPath);
                var folder=RequireSyncFolder();
                if(sharedUsers!=null&&!string.Equals(Path.GetFullPath(previous),folder,StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Počas prihlásenia cez Central_Accounts nemožno prepnúť spoločný priečinok.");
                foreach(var name in new[]{"Database","Certificates","External_Calibrations","Documents","Backups","Exports"})
                    Directory.CreateDirectory(Path.Combine(folder,name));
                SaveDataOptions(activeDataDirectory,sharePointLink);
            }catch{syncFolder=previous;throw;}
            Navigate("Databáza");return Task.CompletedTask;
        }));
        var localStart=stack.Controls.Count;
        Put(stack,Heading("Lokálna evidencia – testovanie"));
        Put(stack,Note("Aktívna DB: "+Database));
        Put(stack,ActionButton("Zvoliť iný lokálny dátový priečinok",()=>{
            CheckDataIdle();
            using var picker=new FolderBrowserDialog{Description=UiLanguage.T("Lokálny nesynchronizovaný priečinok"),SelectedPath=DataDirectory};
            if(picker.ShowDialog(this)!=DialogResult.OK)return Task.CompletedTask;
            CheckDataIdle();
            var folder=ValidateLocalDirectory(picker.SelectedPath);
            var dbPath=Path.Combine(folder,"VCK-MC.db");
            if(UiLanguage.Message(this,"Prepnúť evidenciu na "+dbPath+"? Pôvodná DB sa nekopíruje ani nemaže. Nepoužívajte synchronizovaný priečinok.","VCK Metrology Center",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return Task.CompletedTask;
            CheckDataIdle();
            if(File.Exists(dbPath)){
                using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=dbPath,Mode=SqliteOpenMode.ReadOnly,Pooling=false}.ToString());
                db.Open();using var c=db.CreateCommand();c.CommandText="SELECT COUNT(*) FROM instrument";c.ExecuteScalar();
            }
            SaveDataOptions(folder,sharePointLink);Navigate("Databáza");return Task.CompletedTask;
        }));
        Put(stack,ActionButton("Vybrať existujúcu databázu",()=>{
            CheckDataIdle();using var picker=new OpenFileDialog{Filter="SQLite (*.db)|*.db",CheckFileExists=true};
            if(picker.ShowDialog(this)!=DialogResult.OK)return Task.CompletedTask;
            CheckDataIdle();
            var folder=ValidateLocalDirectory(Path.Combine(root,"dataset-"+Guid.NewGuid().ToString("N")));
            var target=Path.Combine(folder,"VCK-MC.db");
            Directory.CreateDirectory(folder);
            bool switched=false;
            try{
                if(File.Exists(picker.FileName+"-wal")||File.Exists(picker.FileName+"-journal"))
                    throw new InvalidDataException("Vyberte dokončenú zálohu databázy bez aktívneho WAL alebo journal súboru.");
                File.Copy(picker.FileName,target,false);
                using(var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=target,Mode=SqliteOpenMode.ReadOnly,Pooling=false}.ToString())){
                    db.Open();using var cmd=db.CreateCommand();cmd.CommandText="PRAGMA integrity_check";
                    using(var reader=cmd.ExecuteReader()){if(!reader.Read()||reader.GetString(0)!="ok"||reader.Read())throw new InvalidDataException("SQLite integrity check failed.");}
                    cmd.CommandText="SELECT COUNT(*) FROM instrument";cmd.ExecuteScalar();
                }
                if(File.Exists(Database)){
                var safety=Path.Combine(root,"BeforeRestore");
                PublishSharedSnapshot(Database,safety).GetAwaiter().GetResult();
            }
            SaveDataOptions(folder,sharePointLink);switched=true;
            lastPublishedFingerprint="";nextBackupCheck=DateTimeOffset.MinValue;
            }finally{if(!switched){try{Directory.Delete(folder,true);}catch(IOException){}catch(UnauthorizedAccessException){}}}
            Navigate("Databáza");return Task.CompletedTask;
        }));
        var localControls=stack.Controls.Cast<Control>().Skip(localStart).ToArray();
        var advanced=new CheckBox{Text=UiLanguage.T("Rozšírené lokálne nastavenia"),AutoSize=true};
        Put(stack,advanced);
        foreach(var control in localControls)control.Visible=false;
        advanced.CheckedChanged+=(s,e)=>{foreach(var control in localControls)control.Visible=advanced.Checked;};
        Put(stack,Heading("Zdroj Excel – SharePoint"));
        Put(stack,Note("Vložte firemný HTTPS odkaz. Otvorí sa v prehliadači s firemným prihlásením. Súbor stiahnite alebo vyberte z už synchronizovanej knižnice. Priame Graph prihlásenie zatiaľ nie je pripojené."));
        var link=new TextBox{Text=sharePointLink,MaxLength=4096};Put(stack,link);
        Put(stack,ActionButton("Uložiť SharePoint odkaz",()=>{
            var value=link.Text.Trim();if(value.Length>0&&!IsSharePointLink(value))throw new InvalidDataException("Vyžaduje sa HTTPS odkaz na podporovanú firemnú doménu SharePoint.");
            SaveDataOptions(activeDataDirectory,value);state.Text="Zdroj uložený.";return Task.CompletedTask;
        }));
        Put(stack,ActionButton("Otvoriť zdroj na SharePointe",()=>{
            var value=link.Text.Trim();if(!IsSharePointLink(value))throw new InvalidDataException("Zadajte platný SharePoint odkaz.");
            Process.Start(new ProcessStartInfo(value){UseShellExecute=true});return Task.CompletedTask;
        }));
        Put(stack,ActionButton("Importovať XLSX (aj zo synchronizovanej knižnice)",Import));
        Put(stack,Heading("Spoločné dokumenty"));
        foreach(var name in new[]{"Certificates","Documents","External_Calibrations","Exports","Database","Backups"})
        {
            var subfolder=name;
            Put(stack,ActionButton("Otvoriť "+subfolder,()=>{
                var folder=Path.Combine(RequireSyncFolder(),subfolder);
                if(!Directory.Exists(folder))throw new DirectoryNotFoundException(folder);
                Process.Start(new ProcessStartInfo(folder){UseShellExecute=true});return Task.CompletedTask;
            }));
        }
        Put(stack,ActionButton("Pripraviť úložisko a overiť lokálny zápis",()=>{
            CheckDataIdle();var folder=RequireSyncFolder();
            foreach(var name in new[]{"Database","Certificates","External_Calibrations","Documents","Backups","Exports"})Directory.CreateDirectory(Path.Combine(folder,name));
            var probe=Path.Combine(folder,".vck-test-"+Guid.NewGuid().ToString("N")+".txt");
            try{File.WriteAllText(probe,"VCK-MC");if(File.ReadAllText(probe)!="VCK-MC")throw new IOException("Test zápisu zlyhal.");}finally{if(File.Exists(probe))File.Delete(probe);}
            UiLanguage.Message(this,"Lokálny zápis funguje. Stav synchronizácie overte v OneDrive.","SharePoint SYNC",MessageBoxButtons.OK,MessageBoxIcon.Information);
            return Task.CompletedTask;
        }));
        Put(stack,ActionButton("Publikovať zálohu databázy",async()=>{
            CheckDataIdle();var folder=RequireSyncFolder();var source=Database;
            if(!File.Exists(source))throw new FileNotFoundException("Lokálna databáza neexistuje.");
            if(UiLanguage.Message(this,"Vytvoriť novú zálohu databázy v spoločnom úložisku? Obsahuje údaje evidencie.","SharePoint SYNC",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            busy=true;
            try{
                var result=await PublishSharedSnapshot(source,folder);
                UiLanguage.Message(this,"Záloha vytvorená: "+result+"\r\nStav synchronizácie overte v OneDrive.","SharePoint SYNC",MessageBoxButtons.OK,MessageBoxIcon.Information);
            }finally{busy=false;}
        }));
        Put(stack,Heading("Výmena záznamov medzi počítačmi (DEV)"));
        Put(stack,Note("Prenos úprav, kalibrácií, PDF a príjmu/výdaja. Spoločný správca môže výmenu zapnúť pre všetky PC jedným podpisom. Používajte iba schválené anonymizované DEV dáta."));
        var active=ExchangeEnabled(syncFolder,Database);
        if(sharedUsers!=null){
            bool configured=!string.IsNullOrWhiteSpace(syncFolder)&&File.Exists(SharedExchangePolicy(syncFolder));
            bool sharedActive=configured&&active;
            Put(stack,Note("Spoločná výmena: "+(configured?(sharedActive?"zapnutá":"vypnutá"):"nenastavená; lokálna výmena "+(active?"zapnutá":"vypnutá"))));
            Put(stack,ActionButton(sharedActive?"Vypnúť výmenu pre všetky PC":"Zapnúť výmenu pre všetky PC",()=>{
                CheckDataIdle();
                var folder=RequireSyncFolder();
                if(UiLanguage.Message(this,(sharedActive?"Vypnúť spoločnú výmenu?":"Zapnúť výmenu úprav, kalibrácií, PDF a príjmu/výdaja pre všetky PC? Iba schválené anonymizované DEV dáta. Súbory sú dostupné osobám s prístupom k úložisku.")+"\r\n"+folder,
                    "Spoločná výmena (DEV)",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return Task.CompletedTask;
                var policy=SharedExchangePolicy(folder);
                Directory.CreateDirectory(Path.GetDirectoryName(policy)!);
                AtomicText(policy,sharedUsers.SignExchangePolicy(!sharedActive));
                Navigate("Databáza");return Task.CompletedTask;
            }));
        }else Put(stack,ActionButton(active?"Vypnúť výmenu záznamov":"Zapnúť výmenu záznamov",()=>{
            CheckDataIdle();
            if(active)File.Delete(ExchangeFlag);
            else{
                var folder=RequireSyncFolder();
                if(!File.Exists(Database))throw new InvalidOperationException("Najprv načítajte evidenciu meradiel.");
                if(UiLanguage.Message(this,"Zdieľať aj zaznamenané zmeny, prílohy a operácie príjmu a výdaja vrátane mien? Súbory budú čitateľné pre každého s prístupom k priečinku.\r\n"+folder,
                    "Výmena záznamov (DEV)",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return Task.CompletedTask;
                AtomicText(ExchangeFlag,ExchangeKey(folder,Database));
            }
            Navigate("Databáza");
            return Task.CompletedTask;
        }));
        var autoPublish=new CheckBox{Text="Automatické zálohovanie tohto PC – kontrola každých 15 minút",AutoSize=true,Checked=!File.Exists(AutoBackupDisabled)};
        Put(stack,autoPublish);
        autoPublish.CheckedChanged+=(_,_)=>{
            RequireAdmin();
            if(autoPublish.Checked){
                RequireSyncFolder();
                if(File.Exists(AutoBackupDisabled))File.Delete(AutoBackupDisabled);
                nextBackupCheck=DateTimeOffset.MinValue;
            }else File.WriteAllText(AutoBackupDisabled,"disabled");
        };
        Put(stack,Note("Predvolene zapnuté pre administrátora. Pri zmene DB vznikne nová záloha, bez zmeny aspoň raz denne. Každý PC používa jedinečné názvy. Záloha neprepisuje aktuálnu spoločnú DB."));
        Put(stack,Heading("Aktuálna spoločná DB bez hlavného PC (DEV)"));
        Put(stack,Note(currentDbStatus));
        Put(stack,ActionButton(!string.IsNullOrWhiteSpace(syncFolder)&&CurrentDbEnabled(syncFolder)?"Vypnúť aktuálnu DB pre všetky PC":"Zapnúť aktuálnu DB pre všetky PC",ConfigureCurrentDb));
        Put(stack,ActionButton("Prevziať aktuálnu východiskovú DB",ChooseCurrentBaseline));
        Put(stack,Note("Správca raz založí východiskovú revíziu na existujúcom PC. Potom každý oprávnený PC môže publikovať. Novšia nadväzujúca DB sa preberá iba pri bezpečnej zhode lokálneho stavu. Historické zálohy sú oddelené."));
        Put(stack,Heading("Aktuálnosť spoločnej evidencie"));
        if(!string.IsNullOrWhiteSpace(syncFolder))
        {
            var backups=Path.Combine(syncFolder,"Backups");
            var latest=Directory.Exists(backups)?new DirectoryInfo(backups).GetFiles("VCK-MC-*.db").OrderByDescending(f=>f.Name,StringComparer.Ordinal).FirstOrDefault():null;
            Put(stack,Note(latest==null?"Spoločná záloha zatiaľ nie je dostupná.":"Najnovšia lokálne viditeľná záloha: "+latest.Name));
            Put(stack,Note("OneDrive môže doručiť súbory oneskorene. Záloha nie je živá evidencia."));
        }
        Put(stack,ActionButton("Obnoviť stav spoločného úložiska",()=>{Navigate("Databáza");return Task.CompletedTask;}));
        Put(stack,ActionButton("Načítať spoločnú zálohu",async()=>{
            CheckDataIdle();
            using var picker=new OpenFileDialog{InitialDirectory=Path.Combine(RequireSyncFolder(),"Backups"),Filter="VCK-MC (*.db)|VCK-MC-*.db",CheckFileExists=true};
            if(picker.ShowDialog(this)==DialogResult.OK)await LoadSharedSnapshot(picker.FileName);
        }));
        Put(stack,Heading("Reset databázy – vývojové testovanie"));
        Put(stack,Note("Reset vyžaduje nový XLSX. Pri zrušení alebo chybe importu zostane pôvodná DB aktívna. Po úspechu sa prepne na novú DB; staré certifikáty a audit ostávajú v pôvodnom priečinku. Nie je to produkčné mazanie."));
        var reset=ActionButton("RESET DB – nový import",()=>ImportFromFile(true));reset.ForeColor=Color.DarkRed;Put(stack,reset);
    }
    string ExchangeFlag=>Path.Combine(root,"record-exchange-dev.txt");
    static string ExchangeKey(string folder,string path)=>Path.GetFullPath(folder)+"\n"+Path.GetFullPath(path);
    static string SharedExchangePolicy(string folder)=>Path.Combine(folder,"Sync","record-exchange-policy-v1.json");
    bool ExchangeEnabled(string folder,string path)
    {
        if(testMode||string.IsNullOrWhiteSpace(folder))return false;
        var policy=SharedExchangePolicy(folder);
        if(sharedUsers!=null&&File.Exists(policy))return sharedUsers.ReadExchangePolicy(File.ReadAllText(policy));
        return File.Exists(ExchangeFlag)&&string.Equals(File.ReadAllText(ExchangeFlag),ExchangeKey(folder,path),StringComparison.OrdinalIgnoreCase);
    }
    string AutoBackupDisabled=>Path.Combine(root,"auto-backup-disabled.txt");
    DateTimeOffset nextBackupCheck=DateTimeOffset.MinValue;
    DateTimeOffset lastBackupAt=DateTimeOffset.MinValue;
    string backupStatus="Automatická záloha zatiaľ v tomto spustení nebola potvrdená.";
    string AutoPublishFlag=>Path.Combine(root,"auto-publish-dev.txt");
    string lastPublishedFingerprint="";
    async Task<string> TryAutoPublish()
    {
        if(testMode||!IsAdmin||busy||mirrorWorking||mailWorking||File.Exists(AutoBackupDisabled)||!File.Exists(Database))return "";
        if(DateTimeOffset.UtcNow<nextBackupCheck)return "";
        nextBackupCheck=DateTimeOffset.UtcNow.AddMinutes(15);
        var folder=RequireSyncFolder();
        var source=Database;
        string Fingerprint(){
            var db=new FileInfo(source);var wal=new FileInfo(source+"-wal");
            return source+"|"+db.Length+"|"+db.LastWriteTimeUtc.Ticks+"|"+(wal.Exists?wal.Length+"|"+wal.LastWriteTimeUtc.Ticks:"");
        }
        var fingerprint=Fingerprint();
        if(fingerprint==lastPublishedFingerprint&&lastBackupAt.UtcDateTime.Date==DateTime.UtcNow.Date)return "";
        busy=true;
        try{
            await PublishSharedSnapshot(source,folder);
            lastPublishedFingerprint=fingerprint;lastBackupAt=DateTimeOffset.UtcNow;
            return backupStatus="Automatická záloha vytvorená na synchronizovanom úložisku: "+DateTime.Now.ToString("dd.MM.yyyy HH:mm:ss");
        }finally{busy=false;}
    }
    static async Task<string> PublishSharedSnapshot(string source,string folder)
    {
        return await Task.Run(()=>{
                    var temp=Path.Combine(Path.GetTempPath(),"vck-"+Guid.NewGuid().ToString("N")+".db");
                    try{
                        using(var src=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=source,Mode=SqliteOpenMode.ReadOnly,Pooling=false}.ToString()))
                        using(var dst=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=temp,Pooling=false}.ToString())){
                            src.Open();dst.Open();src.BackupDatabase(dst);
                            using var check=dst.CreateCommand();check.CommandText="PRAGMA integrity_check";if(!Equals(check.ExecuteScalar(),"ok"))throw new InvalidDataException("SQLite integrity check failed.");
                        }
                        var backups=Path.Combine(folder,"Backups");Directory.CreateDirectory(backups);
                        var target=Path.Combine(backups,"VCK-MC-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N")+".db");
                        var pending=target+".pending";
                        try{
                            File.Copy(temp,pending,false);
                            File.Move(pending,target,false);
                            var archive=Path.Combine(folder,"Archive","Database",DateTime.UtcNow.ToString("yyyy"));
                            Directory.CreateDirectory(archive);
                            var archived=Path.Combine(archive,Path.GetFileName(target));
                            File.Copy(target,archived,false);
                            var created=DateTimeOffset.UtcNow;
                            AtomicText(archived+".json",System.Text.Json.JsonSerializer.Serialize(new{
                                Schema=1,Created=created,RetainUntil=created.AddYears(10),
                                Sha256=HashFile(archived),File=Path.GetFileName(archived),
                                Contents="SQLite evidencia, história a zabudované prílohy. Externé dokumenty sa archivujú osobitne."}));
                            foreach(var section in new[]{"Certificates","Documents","External_Calibrations","Etalony"}){
                                var sourceFolder=Path.Combine(folder,section);
                                if(!Directory.Exists(sourceFolder))continue;
                                foreach(var file in Directory.EnumerateFiles(sourceFolder,"*",SearchOption.AllDirectories)){
                                    if(Path.GetExtension(file).Equals(".tmp",StringComparison.OrdinalIgnoreCase)||Path.GetExtension(file).Equals(".pending",StringComparison.OrdinalIgnoreCase)||Path.GetExtension(file).Equals(".lock",StringComparison.OrdinalIgnoreCase))continue;
                                    var relative=Path.GetRelativePath(folder,file);
                                    var hash=HashFile(file);
                                    var key=HashBytes(System.Text.Encoding.UTF8.GetBytes(relative+"|"+hash));
                                    var fileArchive=Path.Combine(folder,"Archive","Files",key[..2]);Directory.CreateDirectory(fileArchive);
                                    var copy=Path.Combine(fileArchive,key+".data");
                                    var manifest=Path.Combine(fileArchive,key+".json");
                                    if(File.Exists(manifest))continue;
                                    if(!File.Exists(copy)){
                                        var partial=copy+"."+Guid.NewGuid().ToString("N")+".pending";
                                        try{
                                            File.Copy(file,partial,false);
                                            if(HashFile(partial)!=hash)throw new IOException("Dokument sa počas archivácie zmenil.");
                                            try{File.Move(partial,copy);}catch(IOException) when(File.Exists(copy)){}
                                        }finally{if(File.Exists(partial))File.Delete(partial);}
                                    }
                                    if(HashFile(copy)!=hash)throw new InvalidDataException("Neplatná archívna kópia dokumentu.");
                                    AtomicText(manifest,System.Text.Json.JsonSerializer.Serialize(new{Schema=1,Created=created,RetainUntil=created.AddYears(10),Original=relative,Sha256=hash,File=Path.GetFileName(copy)}));
                                }
                            }
                            return target;
                        }finally{if(File.Exists(pending))File.Delete(pending);}
                    }finally{if(File.Exists(temp))File.Delete(temp);}
                });
    }
    async Task LoadSharedSnapshot(string snapshot)
    {
            if(UiLanguage.Message(this,"Prepnúť na vybranú zálohu? Aktuálna lokálna evidencia zostane zachovaná. Nepublikované zmeny sa nezlúčia.","VCK Metrology Center",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            CheckDataIdle();busy=true;
            var folder=ValidateLocalDirectory(Path.Combine(root,"dataset-"+Guid.NewGuid().ToString("N")));
            var target=Path.Combine(folder,"VCK-MC.db");bool switched=false;
            try{
                Directory.CreateDirectory(folder);
                await Task.Run(()=>{
                    if(File.Exists(snapshot+"-wal")||File.Exists(snapshot+"-journal"))throw new InvalidDataException("Active SQLite journal.");
                    File.Copy(snapshot,target,false);
                    using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=target,Mode=SqliteOpenMode.ReadOnly,Pooling=false}.ToString());
                    db.Open();using var cmd=db.CreateCommand();cmd.CommandText="PRAGMA integrity_check";
                    using(var reader=cmd.ExecuteReader()){if(!reader.Read()||reader.GetString(0)!="ok"||reader.Read())throw new InvalidDataException("SQLite integrity check failed.");}
                    cmd.CommandText="SELECT COUNT(*) FROM instrument";cmd.ExecuteScalar();
                });
                if(File.Exists(Database)){
                var safety=Path.Combine(root,"BeforeRestore");
                await PublishSharedSnapshot(Database,safety);
            }
            SaveDataOptions(folder,sharePointLink);switched=true;
            lastPublishedFingerprint="";nextBackupCheck=DateTimeOffset.MinValue;
            }finally{busy=false;if(!switched&&Directory.Exists(folder)){try{Directory.Delete(folder,true);}catch(IOException){}catch(UnauthorizedAccessException){}}}
            Navigate(page);
    }
    // Never guess a shared library from a personal OneDrive root.
    void ConfigureSharedStorageOnStartup()
    {
        if(testMode)return;
        if(!string.IsNullOrWhiteSpace(syncFolder)&&Directory.Exists(syncFolder)){
            try{RequireSyncFolder();return;}catch(Exception ex){
                state.Text="Spoločné úložisko: "+ex.Message;
            }
        }
        var corporate=Environment.GetEnvironmentVariable("OneDriveCommercial");
        var available=!string.IsNullOrWhiteSpace(corporate)&&Directory.Exists(corporate);
        UiLanguage.Message(this,
            (available?"Firemný OneDrive je lokálne dostupný.":"Firemný OneDrive sa nepodarilo lokálne overiť.")+
            "\r\nSpoločný priečinok VCK-MC nie je dostupný. Prihláste sa do aplikácie ako administrátor, nastavte spoločný priečinok v Nastavenia → Databáza a reštartujte aplikáciu. Lokálne údaje zostávajú zachované.",
            "VCK Metrology Center",MessageBoxButtons.OK,MessageBoxIcon.Warning);
    }
    string RequireSyncFolder()
    {
        if(string.IsNullOrWhiteSpace(syncFolder)||!Directory.Exists(syncFolder))throw new DirectoryNotFoundException("Vyberte spoločný priečinok.");
        var full=Path.GetFullPath(syncFolder);
        if(full.Equals(Path.GetFullPath(DataDirectory),StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Vyberte iný priečinok ako aktívna DB.");
        return full;
    }
    static void VerifyDataSettings()
    {
        if(!IsSharePointLink("https://example.sharepoint.com/sites/demo/test.xlsx")||!IsSharePointLink("https://intranet.volvocars.net/:x:/r/sites/demo/Shared%20Documents/test.xlsx?web=1")||IsSharePointLink("https://intranet.volvocars.net.evil.test/x")||IsSharePointLink("https://intranet.volvocars.net@evil.test/x")||IsSharePointLink("http://intranet.volvocars.net/x")||IsSharePointLink("http://example.sharepoint.com/test.xlsx")||IsSharePointLink("https://example.sharepoint.com.evil.test/x")||IsSharePointLink("file:///C:/test.xlsx"))
            throw new InvalidOperationException("SharePoint link validation regression.");
        var value=new DataOptions(null,"https://example.sharepoint.com/sites/demo/test.xlsx","","","https://example.sharepoint.com/sites/demo/certificates","https://example.sharepoint.com/sites/demo/documents","https://example.sharepoint.com/sites/demo/external");
        if(JsonSerializer.Deserialize<DataOptions>(JsonSerializer.Serialize(value))!=value)throw new InvalidOperationException("Data settings serialization regression.");
    }
}
