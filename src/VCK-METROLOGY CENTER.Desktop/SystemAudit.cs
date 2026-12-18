using Microsoft.Data.Sqlite;
using System.Security.Cryptography;
using System.Text;
using System.IO.Compression;

namespace CckMc.Desktop;
#if !VCK_DEMO
internal static class SystemAudit
{
    internal sealed record Finding(string Level,string Check,string Detail);
    internal static Finding Pass(string check,string detail)=>new("OK",check,detail);
    internal static Finding Warn(string check,string detail)=>new("UPOZORNENIE",check,detail);
    internal static Finding Fail(string check,string detail)=>new("CHYBA",check,detail);
    internal static Finding Unknown(string check,string detail)=>new("NEOVERENÉ",check,detail);
    internal static List<Finding> Database(string path)
    {
        var result=new List<Finding>();
        if(!File.Exists(path)){result.Add(Fail("Databáza","Lokálna evidencia neexistuje."));return result;}
        try{
            using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=path,Mode=SqliteOpenMode.ReadOnly,Pooling=false,DefaultTimeout=5}.ToString());
            db.Open();
            using var tx=db.BeginTransaction(deferred:true);
            SqliteCommand Command(string sql){var c=db.CreateCommand();c.Transaction=tx;c.CommandText=sql;c.CommandTimeout=10;return c;}
            long Count(string sql){using var c=Command(sql);return Convert.ToInt64(c.ExecuteScalar());}
            bool Exists(string name){using var c=Command("SELECT count(*) FROM sqlite_master WHERE type='table' AND name=$n");c.Parameters.AddWithValue("$n",name);return Convert.ToInt64(c.ExecuteScalar())==1;}
            void Check(string title,Func<Finding> action){try{result.Add(action());}catch(Exception ex){result.Add(Unknown(title,"Kontrolu nebolo možné dokončiť ("+ex.GetType().Name+")."));}}
            Check("SQLite integrita",()=>{
                using var c=Command("PRAGMA integrity_check(100)");using var r=c.ExecuteReader();
                int errors=0,rows=0;while(r.Read()){rows++;if(r.GetString(0)!="ok")errors++;}
                return rows==1&&errors==0?Pass("SQLite integrita","Databázová kontrola bez nálezu."):Fail("SQLite integrita",$"Hlásenia chyby: {errors}; max. 100.");
            });
            Check("Referenčné väzby",()=>{
                using var c=Command("PRAGMA foreign_key_check");using var r=c.ExecuteReader();
                long n=0;while(r.Read())n++;
                return n==0?Pass("Referenčné väzby","Žiadna porušená cudzia väzba."):Fail("Referenčné väzby",$"Porušené väzby: {n}.");
            });
            Check("Duplicitné ID meradiel",()=>{
                var n=Count("SELECT count(*) FROM (SELECT upper(trim(asset_id)) FROM instrument GROUP BY upper(trim(asset_id)) HAVING count(*)>1)");
                return n==0?Pass("Duplicitné ID meradiel","Bez duplicitných skupín po základnej normalizácii."):Fail("Duplicitné ID meradiel",$"Duplicitné skupiny: {n}.");
            });
            Check("Povinné údaje evidencie",()=>{
                var n=Count("SELECT count(*) FROM instrument WHERE asset_id IS NULL OR name IS NULL OR manufacturer IS NULL OR trim(asset_id)='' OR trim(name)='' OR trim(manufacturer)='' OR department_id IS NULL");
                return n==0?Pass("Povinné údaje evidencie","ID, názov, výrobca, oddelenie vyplnené."):Warn("Povinné údaje evidencie",$"Neúplné záznamy: {n}. Ostatné polia vyžadujú vecnú kontrolu.");
            });
            Check("Ochrana auditnej histórie",()=>{
                var n=Count("SELECT count(*) FROM sqlite_master WHERE type='trigger' AND tbl_name='audit_log' AND name IN ('audit_no_update','audit_no_delete')");
                var rows=Count("SELECT count(*) FROM audit_log");
                return n==2?Pass("Ochrana auditnej histórie",$"Oba očakávané triggery existujú; záznamy: {rows}. Nie je to dôkaz nemennosti."):Fail("Ochrana auditnej histórie","Chýba očakávaný trigger.");
            });
            if(!Exists("local_attachment"))result.Add(Unknown("Prílohy","Tabuľka príloh zatiaľ neexistuje."));
            else{
                Check("Väzby príloh",()=>{
                    var n=Count("SELECT count(*) FROM local_attachment a JOIN calibration c ON c.id=a.calibration_id WHERE c.instrument_id<>a.instrument_id");
                    return n==0?Pass("Väzby príloh","Kalibrácie príloh zodpovedajú meradlám."):Fail("Väzby príloh",$"Nesprávne väzby: {n}.");
                });
                Check("SHA-256 príloh",()=>{
                    using var c=Command("SELECT sha256,content,length(content) FROM local_attachment ORDER BY id");using var r=c.ExecuteReader();
                    long bytes=0,verified=0,bad=0,skipped=0;const long limit=512L*1024*1024;
                    while(r.Read()){
                        var length=r.GetInt64(2);
                        if(length<1||length>20971520||bytes>limit-length){skipped++;continue;}
                        var content=(byte[])r.GetValue(1);bytes+=length;verified++;
                        if(!string.Equals(Convert.ToHexString(SHA256.HashData(content)),r.GetString(0),StringComparison.OrdinalIgnoreCase))bad++;
                    }
                    var detail=$"Overené: {verified}, nesúlad: {bad}, neoverené: {skipped}. Limit 512 MiB na cyklus.";
                    return bad>0?Fail("SHA-256 príloh",detail):skipped>0?Unknown("SHA-256 príloh",detail):verified==0?Unknown("SHA-256 príloh","Žiadne prílohy."):Pass("SHA-256 príloh",detail);
                });
                Check("PDF hlavičky certifikátov",()=>{
                    var n=Count("SELECT count(*) FROM local_attachment WHERE kind='certificate' AND lower(filename) LIKE '%.pdf' AND hex(substr(content,1,5))<>'255044462D'");
                    return n==0?Pass("PDF hlavičky certifikátov","Žiadna neplatná hlavička PDF v uložených certifikátoch. Nie je to antivírusová kontrola."):Fail("PDF hlavičky certifikátov",$"Neplatné hlavičky: {n}.");
                });
            }
            tx.Commit();
        }catch(Exception ex){result.Add(Unknown("Databáza","Čítanie nebolo dokončené ("+ex.GetType().Name+")."));}
        return result;
    }
    internal static Finding Excel(string path)
    {
        try{
            if(!File.Exists(path))return Unknown("Excel pre manažérov","Lokálny export nie je dostupný.");
            using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
            using var zip=new ZipArchive(stream,ZipArchiveMode.Read);
            if(zip.GetEntry("xl/workbook.xml")==null||zip.GetEntry("[Content_Types].xml")==null)return Fail("Excel pre manažérov","Chýbajú základné časti XLSX.");
            return Unknown("Excel pre manažérov","Lokálny XLSX má základnú štruktúru; posledný zápis "+File.GetLastWriteTime(path).ToString("dd.MM.yyyy HH:mm")+". Obsah a cloudová aktuálnosť neoverené.");
        }catch(Exception ex){return Unknown("Excel pre manažérov","Export sa nepodarilo prečítať ("+ex.GetType().Name+").");}
    }
    internal static Finding Backup(string shared)
    {
        try{
            var folder=Path.Combine(shared,"Backups");
            if(!Directory.Exists(folder))return Unknown("Zálohy","Priečinok záloh nie je lokálne dostupný.");
            var latest=new DirectoryInfo(folder).EnumerateFiles("VCK-MC-*.db").OrderByDescending(f=>f.LastWriteTimeUtc).FirstOrDefault();
            if(latest==null)return Warn("Zálohy","Nenašla sa lokálna kópia historickej zálohy.");
            var temp=Path.Combine(Path.GetTempPath(),"vck-restore-"+Guid.NewGuid().ToString("N")+".db");
            try{
                using(var source=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=latest.FullName,Mode=SqliteOpenMode.ReadOnly,Pooling=false,DefaultTimeout=5}.ToString()))
                using(var target=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=temp,Pooling=false}.ToString())){
                    source.Open();target.Open();source.BackupDatabase(target);
                }
                var checks=Database(temp);
                if(checks.Any(x=>x.Level=="CHYBA"))return Fail("Zálohy","Obnova do dočasnej DB odhalila chybu. "+string.Join(" | ",checks.Where(x=>x.Level=="CHYBA").Select(x=>x.Check)));
                if(!checks.Any(x=>x.Check=="SQLite integrita"&&x.Level=="OK"))return Unknown("Zálohy","Obnova vytvorená, integrita nepotvrdená.");
                if(checks.Any(x=>x.Level=="NEOVERENÉ"))return Unknown("Zálohy","SQLite kópia obnovená, časť kontrol obsahu zostala neoverená.");
                var age=DateTime.UtcNow-latest.LastWriteTimeUtc;
                var detail=$"Obnova SQLite do oddelenej dočasnej DB a kontrola integrity prešli. Zápis {latest.LastWriteTime:dd.MM.yyyy HH:mm}, vek {age.TotalHours:0} h. Prílohy a väzby skontrolované podľa limitov auditu. Neoveruje cloud, externé súbory ani plnú prevádzkovú obnovu.";
                return age.TotalHours>24?Warn("Zálohy",detail+" Vek presahuje diagnostický prah 24 h, požadované RPO určí IT."):Pass("Zálohy",detail);
            }finally{
                foreach(var suffix in new[]{"","-wal","-shm","-journal"})if(File.Exists(temp+suffix))File.Delete(temp+suffix);
            }

        }catch(Exception ex){return Unknown("Zálohy","Kontrola nebola dokončená ("+ex.GetType().Name+").");}
    }
    internal static string Format(IEnumerable<Finding> findings,long build)
    {
        var rows=findings.ToArray();
        var sb=new StringBuilder();
        sb.AppendLine("VCK-MC | SECURITY & SYSTEM AUDIT | DEV");
        sb.AppendLine($"v{StartupBrand.Version} DEV | Build {DesktopUpdates.DisplayBuild} | interné ID vydania {build} | {DateTimeOffset.Now:dd.MM.yyyy HH:mm:ss zzz}");
        sb.AppendLine("Lokálna technická diagnostika – NIE bezpečnostná certifikácia ani penetračný test.");
        sb.AppendLine($"OK: {rows.Count(x=>x.Level=="OK")} | CHYBY: {rows.Count(x=>x.Level=="CHYBA")} | UPOZORNENIA: {rows.Count(x=>x.Level=="UPOZORNENIE")} | NEOVERENÉ: {rows.Count(x=>x.Level=="NEOVERENÉ")}");
        sb.AppendLine(rows.Any(x=>x.Level=="CHYBA")?"ZÁVER – zistené technické chyby, vyžadujú nápravu.":
            rows.Any(x=>x.Level!="OK")?"ZÁVER – čiastočne overené. Otvorené kontroly bránia úplnému technickému uzavretiu auditu.":
            "ZÁVER – všetky vykonané kontroly prešli v uvedenom rozsahu.");
        foreach(var row in rows){sb.AppendLine();sb.AppendLine($"[{row.Level}] {row.Check}");sb.AppendLine(row.Detail);}
        return sb.ToString();
    }
    internal static void Verify()
    {
        var path=Path.Combine(Path.GetTempPath(),"vck-audit-"+Guid.NewGuid().ToString("N")+".db");
        try{
            using(var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=path,Pooling=false}.ToString())){
                db.Open();using var c=db.CreateCommand();
                c.CommandText="""
                CREATE TABLE instrument(id INTEGER PRIMARY KEY,asset_id TEXT,name TEXT,manufacturer TEXT,department_id INTEGER);
                CREATE TABLE calibration(id INTEGER PRIMARY KEY,instrument_id INTEGER);
                CREATE TABLE audit_log(id INTEGER PRIMARY KEY);
                CREATE TRIGGER audit_no_update BEFORE UPDATE ON audit_log BEGIN SELECT RAISE(ABORT,'test'); END;
                CREATE TRIGGER audit_no_delete BEFORE DELETE ON audit_log BEGIN SELECT RAISE(ABORT,'test'); END;
                CREATE TABLE local_attachment(id INTEGER PRIMARY KEY,instrument_id INTEGER,calibration_id INTEGER,kind TEXT,filename TEXT,sha256 TEXT,content BLOB);
                INSERT INTO instrument VALUES(1,'DEMO','Synthetic','Demo',1),(2,' demo ','Synthetic','Demo',1);
                INSERT INTO local_attachment VALUES(1,1,NULL,'certificate','test.pdf','BAD',X'255044462D');
                """;
                c.ExecuteNonQuery();
            }
            var restoreRoot=Path.Combine(Path.GetTempPath(),"vck-audit-backup-"+Guid.NewGuid().ToString("N"));
            try{
                Directory.CreateDirectory(Path.Combine(restoreRoot,"Backups"));
                File.Copy(path,Path.Combine(restoreRoot,"Backups","VCK-MC-test.db"));
                if(Backup(restoreRoot).Level!="CHYBA")throw new InvalidOperationException("Backup restore must detect bad hashes");
            }finally{if(Directory.Exists(restoreRoot))Directory.Delete(restoreRoot,true);}
            var hash=SHA256.HashData(File.ReadAllBytes(path));
            var rows=Database(path);
            if(!rows.Any(x=>x.Check=="SQLite integrita"&&x.Level=="OK")||
               !rows.Any(x=>x.Check=="Duplicitné ID meradiel"&&x.Level=="CHYBA")||
               !rows.Any(x=>x.Check=="SHA-256 príloh"&&x.Level=="CHYBA")||
               !hash.SequenceEqual(SHA256.HashData(File.ReadAllBytes(path))))throw new InvalidOperationException("Read-only audit regression");
        }finally{if(File.Exists(path))File.Delete(path);}
    }
}

internal sealed partial class MainWindow
{
    void SystemAuditPage(TableLayoutPanel stack)
    {
        RequireAdmin();
        Put(stack,ActionButton("Späť do Admin zóny",()=>{Navigate("Admin zóna");return Task.CompletedTask;}));
        Put(stack,Heading("Security & System Audit Center – DEV"));
        Put(stack,Note("Diagnostika iba na čítanie. Nemení evidenciu, účty, certifikáty, zálohy ani nastavenia. Výsledok nie je schválením IT ani penetračným testom."));
        var report=new TextBox{Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Both,WordWrap=true,Height=480,Text="Spustite diagnostiku. Výsledky sa zobrazia tu."};
        string? last=null;
        SystemAudit.Finding[]? lastRows=null;
        DateTimeOffset auditAt=default;
        string runId="";

        Put(stack,ActionButton("Spustiť kompletnú lokálnu diagnostiku",async ()=>{
            RequireAdmin();
            if(testMode||busy||mirrorWorking||mailWorking)return;
            var dbPath=Database;var shared=syncFolder;var excel=Path.Combine(Mirror,"VCK-MC.xlsx");var localRoot=root;
            var rows=new List<SystemAudit.Finding>();
            busy=true;
            try{
                report.Text="Prebieha lokálna kontrola…";
                try{
                    VerifyRolePolicy();
                    bool ok=AllowedPage("admin","Security Audit")&&new[]{"workshop","quality","department","unknown"}.All(r=>!AllowedPage(r,"Security Audit"));
                    rows.Add(ok?SystemAudit.Pass("Prístup k modulu","Test pravidiel navigácie prešiel."):SystemAudit.Fail("Prístup k modulu","Test pravidiel navigácie zlyhal."));
                }catch{rows.Add(SystemAudit.Fail("Prístup k modulu","Regresia pravidiel rolí."));}
                rows.Add(SystemAudit.Unknown("Centrálna autorizácia",sharedUsers!=null?"Spoločné účty cez lokálnu kópiu SharePointu; serverové vynucovanie a okamžité odvolanie práv neoverené.":"Serverové vynucovanie oprávnení nebolo overené."));
                try{
                    if(!string.IsNullOrWhiteSpace(shared)&&Directory.Exists(shared)){
                        rows.Add(SystemAudit.Pass("SharePoint – lokálna dostupnosť","Mapovaný priečinok je dostupný; cloud tým nie je potvrdený."));
                        rows.Add(CurrentDbEnabled(shared)?SystemAudit.Pass("Politika aktuálnej DB","Spoločný režim je podľa lokálnej politiky zapnutý."):SystemAudit.Warn("Politika aktuálnej DB","Spoločný režim vypnutý alebo nedostupný."));
                    }else rows.Add(SystemAudit.Warn("SharePoint – lokálna dostupnosť","Mapovaný priečinok chýba alebo nie je dostupný."));
                }catch{rows.Add(SystemAudit.Unknown("Politika aktuálnej DB","Lokálnu politiku sa nepodarilo overiť."));}
                var diskRows=await Task.Run(()=>{
                    var list=SystemAudit.Database(dbPath);
                    list.Add(SystemAudit.Excel(excel));
                    if(!string.IsNullOrWhiteSpace(shared)){
                        list.Add(SystemAudit.Backup(shared));
                        try{
                            var idPath=Path.Combine(localRoot,"workstation-id.txt");
                            if(!File.Exists(idPath)||!Guid.TryParseExact(File.ReadAllText(idPath),"N",out var own)||!File.Exists(dbPath))list.Add(SystemAudit.Unknown("Zhoda PC","Chýba lokálna identita alebo evidencia."));
                            else{
                                var local=ReadOverview(dbPath);
                                var (reports,errors)=ReadWorkstations(WorkstationFolder(shared),own.ToString("N"));
                                var now=DateTimeOffset.UtcNow;var fresh=reports.Where(x=>FreshReport(x,now)).ToArray();
                                int different=fresh.Count(x=>!SameFullOverview(local,x.Overview)||x.Problems>0);
                                var detail=$"Nedávne hlásenia: {fresh.Length}, staré: {reports.Length-fresh.Length}, rozdiely/problémy: {different}, chyby čítania: {errors}. Iba doručené hlásenia OneDrive, nie priame overenie cloudu.";
                                list.Add(different+errors>0?SystemAudit.Warn("Zhoda PC",detail):fresh.Length==0||reports.Length!=fresh.Length?SystemAudit.Unknown("Zhoda PC",detail):SystemAudit.Pass("Zhoda PC – doručené hlásenia",detail));
                            }
                        }catch{list.Add(SystemAudit.Unknown("Zhoda PC","Porovnanie sa nepodarilo dokončiť."));}
                    }else list.Add(SystemAudit.Unknown("Zálohy a zhoda PC","Spoločné úložisko nie je nastavené."));
                    return list;
                });
                rows.AddRange(diskRows);
                rows.Add(SystemAudit.Unknown("Podpis aplikácie a dodávateľský reťazec","Vyžaduje overenie Authenticode, pôvodu buildu a firemnej politiky."));
                rows.Add(SystemAudit.Unknown("Zraniteľnosti a závislosti","Vyžaduje aktuálny SBOM, SCA/SAST a kontrolu licencií v CI."));
                rows.Add(SystemAudit.Unknown("Oprávnenia SharePointu / MFA / DLP","Vyžaduje overenie správcom IT; lokálne súbory nie sú dôkazom."));
                rows.Add(SystemAudit.Unknown("Antivírus a penetračný test","Nevykonáva sa skenovanie malvéru ani útok na účty či infraštruktúru."));
                rows.Add(SystemAudit.Unknown("Kalibračný softvér","Odborné schválenie metód a nezávislá validácia mimo technickej diagnostiky."));
                runId=Guid.NewGuid().ToString("N");
                auditAt=DateTimeOffset.UtcNow;
                lastRows=rows.ToArray();
                last="ID auditu "+runId+Environment.NewLine+SystemAudit.Format(rows,DesktopUpdates.Installed);

                if(!report.IsDisposed)report.Text=last;
            }finally{busy=false;}
        }));
        Put(stack,ActionButton("Uložiť report TXT",()=>{
            RequireAdmin();if(last==null){UiLanguage.Message(this,"Najprv spustite diagnostiku.");return Task.CompletedTask;}
            using var save=new SaveFileDialog{Filter="Textový report (*.txt)|*.txt",DefaultExt="txt",AddExtension=true,FileName="VCK-MC-audit-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".txt",OverwritePrompt=false};
            if(save.ShowDialog(this)==DialogResult.OK){
                if(!string.Equals(Path.GetExtension(save.FileName),".txt",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Použite príponu .txt.");
                using var output=new FileStream(save.FileName,FileMode.CreateNew,FileAccess.Write,FileShare.None);
                using var writer=new StreamWriter(output,Encoding.UTF8);writer.Write(last);
            }
            return Task.CompletedTask;
        }));
        Put(stack,ActionButton("Exportovať balík pre IT (ZIP)",()=>{
            RequireAdmin();
            if(last==null||lastRows==null)throw new InvalidDataException("Najprv spustite diagnostiku.");
            using var save=new SaveFileDialog{Filter="Audit ZIP (*.zip)|*.zip",DefaultExt="zip",AddExtension=true,FileName="VCK-IT-audit-"+runId+".zip"};
            if(save.ShowDialog(this)!=DialogResult.OK)return Task.CompletedTask;
            if(!string.Equals(Path.GetExtension(save.FileName),".zip",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Použite ZIP.");
            var payload=new Dictionary<string,string>{
                ["report.txt"]=last,
                ["findings.json"]=System.Text.Json.JsonSerializer.Serialize(new{Schema=1,Id=runId,At=auditAt,Build=DesktopUpdates.Installed,Version=StartupBrand.Version,Findings=lastRows},new System.Text.Json.JsonSerializerOptions{WriteIndented=true}),
                ["IT-review.txt"]="Rozsah: lokálna diagnostika uvedenej verzie. Balík neobsahuje databázu, heslá ani certifikáty.\n"+
                    "IT overí: SharePoint ACL, MFA, DLP a odvolanie účtu; Authenticode a pôvod vydania; SCA/SAST a licencie; EDR; prevádzkovú obnovu podľa RPO/RTO.\n"+
                    "Metrológ overí: schválené metódy, neistoty, rozhodovacie pravidlá a validačné prípady.\n"+
                    "Pri uzatvorení každej položky zaznamenať dôkaz, dátum, osobu a rozhodnutie. Hash manifest preukazuje integritu obsahu, nie autenticitu autora."
            };
            payload["SHA256SUMS.txt"]=string.Join(Environment.NewLine,payload.Select(x=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(x.Value)))+"  "+x.Key));
            using var file=new FileStream(save.FileName,FileMode.CreateNew);
            using var zip=new ZipArchive(file,ZipArchiveMode.Create);
            foreach(var pair in payload){
                using var output=zip.CreateEntry(pair.Key).Open();
                var bytes=Encoding.UTF8.GetBytes(pair.Value);output.Write(bytes);
            }
            return Task.CompletedTask;
        }));
        Put(stack,report);
    }
}
#endif
