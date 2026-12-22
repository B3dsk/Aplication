using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;
namespace CckMc.Desktop;

internal sealed record InstrumentInput(string Asset,string Name,string Maker,string Serial,string Model,string Department,string Range,string Purpose,string Owner,string Category,string Usage,string Mode,string Line,string Station,int? Interval,int? Operational,int? Intermediate);
internal sealed record CalibrationInput(string Asset,DateOnly Date,string Performer,string Mode,string Result,string Certificate,bool FromCertificate=false,DateOnly? CertificateDue=null);
internal static partial class LocalRecords
{
    internal static string SessionActor=Environment.UserName;
    internal const int MaxAttachment=20*1024*1024;
    static readonly HashSet<string> Allowed=new(StringComparer.OrdinalIgnoreCase){".pdf",".png",".jpg",".jpeg",".txt",".xlsx",".docx"};
    static string Key(string value)=>value.Trim().Normalize().ToUpperInvariant();
    static string Required(string value,string label)
    {value=value.Trim();if(value.Length==0||value.Length>500)throw new InvalidDataException("Vyplňte: "+label);return value;}
    static SqliteConnection Open(string db)
    {
        var c=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=db,Mode=SqliteOpenMode.ReadWrite,ForeignKeys=true,DefaultTimeout=10,Pooling=false}.ToString());c.Open();return c;
    }
    static SqliteCommand Cmd(SqliteConnection db,SqliteTransaction? tx,string sql,params (string Name,object? Value)[] p)
    {var c=db.CreateCommand();c.Transaction=tx;c.CommandText=sql;foreach(var (name,value) in p)c.Parameters.AddWithValue(name,value??DBNull.Value);return c;}
    static void Exec(SqliteConnection db,SqliteTransaction? tx,string sql,params (string,object?)[] p)
    {using var c=Cmd(db,tx,sql,p);c.ExecuteNonQuery();}
    internal static void Ensure(string path,bool create=false)
    {
        if(!File.Exists(path))
        {
            if(!create)throw new InvalidOperationException("Najprv pridajte meradlo alebo importujte Excel.");
            // Build new DB beside destination, then publish without overwriting existing DB.
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                using(var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=temp,ForeignKeys=true,Pooling=false}.ToString()))
                {db.Open();Exec(db,null,File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"schema.sql")));}
                File.Move(temp,path);
            }finally{if(File.Exists(temp))File.Delete(temp);}
        }
        using var conn=Open(path);using var tx=conn.BeginTransaction();
        Exec(conn,tx,"""
        CREATE TABLE IF NOT EXISTS dev_changes(
          digest TEXT PRIMARY KEY,asset TEXT NOT NULL,is_edit INTEGER NOT NULL,
          outgoing INTEGER NOT NULL,payload BLOB NOT NULL);
        CREATE INDEX IF NOT EXISTS dev_by_asset ON dev_changes(asset,is_edit);
        CREATE TABLE IF NOT EXISTS local_attachment(
          id INTEGER PRIMARY KEY,
          instrument_id INTEGER NOT NULL REFERENCES instrument(id),
          calibration_id INTEGER REFERENCES calibration(id),
          kind TEXT NOT NULL CHECK(kind IN ('certificate','attachment')),
          filename TEXT NOT NULL,
          description TEXT NOT NULL,
          uploaded_at TEXT NOT NULL,
          actor TEXT NOT NULL,
          sha256 TEXT NOT NULL,
          content BLOB NOT NULL CHECK(length(content)>0 AND length(content)<=20971520),
          UNIQUE(instrument_id,sha256)
        );
        CREATE TABLE IF NOT EXISTS local_excel_sync(id INTEGER PRIMARY KEY CHECK(id=1),revision INTEGER NOT NULL,published INTEGER NOT NULL);
        INSERT OR IGNORE INTO local_excel_sync VALUES(1,1,0);
        """);
        Exec(conn,tx,"CREATE TABLE IF NOT EXISTS revoked_attachment(asset TEXT NOT NULL,hash TEXT NOT NULL,PRIMARY KEY(asset,hash));");
        Exec(conn,tx,"CREATE TABLE IF NOT EXISTS archived_attachment(asset TEXT NOT NULL,hash TEXT NOT NULL,name TEXT NOT NULL,content BLOB NOT NULL,PRIMARY KEY(asset,hash));");
        var attachmentColumns=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using(var info=Cmd(conn,tx,"PRAGMA table_info(local_attachment)"))using(var rows=info.ExecuteReader())while(rows.Read())attachmentColumns.Add(rows.GetString(1));
        foreach(var column in new[]{"certificate_number","certificate_short","detected_serial"})
            if(!attachmentColumns.Contains(column))Exec(conn,tx,$"ALTER TABLE local_attachment ADD COLUMN {column} TEXT NOT NULL DEFAULT ''");
        Exec(conn,tx,"CREATE INDEX IF NOT EXISTS local_attachment_certificate ON local_attachment(certificate_number,certificate_short,instrument_id);");
        foreach(var table in new[]{"department","instrument","calibration","receipt","receipt_instrument","local_attachment"})
        foreach(var op in new[]{"INSERT","UPDATE","DELETE"})
            Exec(conn,tx,$"CREATE TRIGGER IF NOT EXISTS local_sync_{table}_{op} AFTER {op} ON {table} BEGIN UPDATE local_excel_sync SET revision=revision+1 WHERE id=1; END;");
        tx.Commit();
    }
    static void Audit(SqliteConnection db,SqliteTransaction tx,string type,string key,string action,object? oldValue,object newValue)
    =>Exec(db,tx,"INSERT INTO audit_log(occurred_at,actor,entity_type,entity_key,action,old_value,new_value) VALUES($time,$actor,$type,$key,$action,$old,$new)",
        ("$time",DateTimeOffset.UtcNow.ToString("O")),("$actor",SessionActor),("$type",type),("$key",key),("$action",action),("$old",oldValue==null?null:JsonSerializer.Serialize(oldValue)),("$new",JsonSerializer.Serialize(newValue)));
    internal readonly record struct ExchangeResult(int Imported,int Conflicts,int Errors);
    internal static ExchangeResult SyncNewInstruments(string path,string shared,string role,string department,ISet<string>? sharedDeleted=null,ISet<string>? affected=null)
    {
        bool publish=role is "admin" or "workshop";
        if(!publish&&(role!="department"||string.IsNullOrWhiteSpace(department)))return default;
        var folder=Path.Combine(shared,"Sync","InstrumentCreates-v1");
        if(publish)Directory.CreateDirectory(folder);
        if(!Directory.Exists(folder))return default;
        Ensure(path);
        var known=new Dictionary<string,InstrumentInput?>();
        var outgoing=new List<InstrumentInput>();
        using(var db=Open(path))
        using(var cmd=Cmd(db,null,"""
            SELECT i.asset_id,a.new_value,a.action FROM instrument i
            LEFT JOIN audit_log a ON a.entity_type='instrument' AND a.entity_key=i.asset_id
              AND a.action IN ('create','sync-create')
            """))
        using(var reader=cmd.ExecuteReader()){
            while(reader.Read()){
                var asset=Key(reader.GetString(0));
                var input=reader.IsDBNull(1)?null:JsonSerializer.Deserialize<InstrumentInput>(reader.GetString(1));
                known[asset]=input;
                if(publish&&input!=null&&reader.GetString(2)=="create")outgoing.Add(input);
            }
        }
        HashSet<string> deleted;
        using(var db=Open(path))deleted=DeletedAssets(db);
        if(sharedDeleted!=null)deleted.UnionWith(sharedDeleted);
        int imported=0,errors=0;
        // Release SQLite before touching a potentially slow network share.
        foreach(var input in outgoing){
            if(deleted.Contains(Key(input.Asset)))continue;
            try{PublishCreation(folder,input);}
            catch(IOException){errors++;affected?.Add(Key(input.Asset));}
            catch(UnauthorizedAccessException){errors++;affected?.Add(Key(input.Asset));}
        }
        var conflicts=new HashSet<string>();
        var pending=new Dictionary<string,InstrumentInput>();
        foreach(var file in ExchangeFiles(folder,"*.json")){
            try{
                using var stream=File.OpenRead(file);
                if(stream.Length>65536){errors++;continue;}
                var bytes=new byte[(int)stream.Length];
                stream.ReadExactly(bytes);
                if(!string.Equals(Path.GetFileNameWithoutExtension(file),Convert.ToHexString(SHA256.HashData(bytes)),StringComparison.OrdinalIgnoreCase)){errors++;continue;}
                var input=JsonSerializer.Deserialize<InstrumentInput>(bytes);
                if(input==null){errors++;continue;}
                if(!publish&&!string.Equals(department,input.Department?.Trim(),StringComparison.Ordinal))continue;
                var asset=Key(Required(input.Asset,"ID"));
                if(deleted.Contains(asset))continue;
                if(known.TryGetValue(asset,out var existing)){
                    if(existing!=input)conflicts.Add(asset);
                    continue;
                }
                if(!pending.TryAdd(asset,input)&&pending[asset]!=input)conflicts.Add(asset);
            }catch(Exception){errors++;}
        }
        // Never let directory enumeration order decide between conflicting creations.
        foreach(var (asset,input) in pending){
            if(conflicts.Contains(asset))continue;
            try{AddInstrument(path,input,received:true);imported++;}
            catch(Exception){errors++;affected?.Add(asset);}
        }
        foreach(var asset in conflicts)affected?.Add(asset);
        return new(imported,conflicts.Count,errors);
    }
    static void PublishCreation(string folder,InstrumentInput input)
    {
        var bytes=JsonSerializer.SerializeToUtf8Bytes(input);
        var hash=Convert.ToHexString(SHA256.HashData(bytes));
        var target=ExchangePath(folder,hash+".json",true);
        if(File.Exists(target))return;
        PublishBytes(target,bytes);
    }
    internal static void AddInstrument(string path,InstrumentInput x)=>AddInstrument(path,x,received:false);
    static void AddInstrument(string path,InstrumentInput x,bool received)
    {
        var asset=Key(Required(x.Asset,"ID"));var name=Required(x.Name,"Názov");var maker=Required(x.Maker,"Výrobca");
        var department=Required(x.Department,"Oddelenie");Required(x.Range,"Merací rozsah");Required(x.Purpose,"Účel");Required(x.Owner,"Zodpovedná osoba");Required(x.Category,"Kategória");
        if(x.Usage is not ("active" or "stored")||x.Mode is not ("internal" or "external" or "none"))throw new InvalidDataException("Neplatný typ meradla.");
        if(x.Mode!="none"&&x.Interval==null)throw new InvalidDataException("Kalibračný interval je povinný.");
        if(new[]{x.Interval,x.Operational,x.Intermediate}.Any(v=>v is <1 or >1200))throw new InvalidDataException("Interval musí byť 1 až 1200 mesiacov.");
        var serial=x.Serial.Trim();if(new[]{"N/A","NA","-","N.A."}.Contains(Key(serial)))serial="";
        Ensure(path,true);using var db=Open(path);using var tx=db.BeginTransaction();
        if(Scalar(db,tx,"SELECT 1 FROM audit_log WHERE entity_type='instrument' AND action='total-delete' AND entity_key=$a",("$a",asset))!=null)
            throw new InvalidOperationException("Toto ID bolo trvalo vymazané. Použite nové ID.");
        Exec(db,tx,"INSERT INTO department(name,normalized_name) VALUES($name,$key) ON CONFLICT(normalized_name) DO NOTHING",("$name",department),("$key",Key(department)));
        using var dept=Cmd(db,tx,"SELECT id FROM department WHERE normalized_name=$key",("$key",Key(department)));
        var dep=(long)dept.ExecuteScalar()!;
        Exec(db,tx,"""
        INSERT INTO instrument(asset_id,name,manufacturer,serial,serial_key,model,department_id,measurement_range,purpose,responsible_person,category,usage_state,calibration_mode,line,station,interval_months,operational_check_months,intermediate_check_months,metrological_state,needs_review,source_row)
        VALUES($asset,$name,$maker,$serial,$serialKey,$model,$dep,$range,$purpose,$owner,$category,$usage,$mode,$line,$station,$interval,$op,$mid,'unreviewed',1,0)
        """,("$asset",asset),("$name",name),("$maker",maker),("$serial",serial.Length==0?null:serial),("$serialKey",serial.Length==0?null:Key(serial)),("$model",x.Model.Trim()),("$dep",dep),("$range",x.Range.Trim()),("$purpose",x.Purpose.Trim()),("$owner",x.Owner.Trim()),("$category",x.Category.Trim()),("$usage",x.Usage),("$mode",x.Mode),("$line",x.Line.Trim()),("$station",x.Station.Trim()),("$interval",x.Interval),("$op",x.Operational),("$mid",x.Intermediate));
        Audit(db,tx,"instrument",asset,received?"sync-create":"create",null,x);tx.Commit();
    }
    internal static void AddCalibration(string path,CalibrationInput x)
    {
        Ensure(path);using var db=Open(path);using var tx=db.BeginTransaction();
        StoreCalibration(db,tx,x,false);
        tx.Commit();
    }
    static void StoreCalibration(SqliteConnection db,SqliteTransaction tx,CalibrationInput x,bool received)
    {
        var performer=Required(x.Performer,"Vykonal");var cert=Required(x.Certificate,"Číslo certifikátu");
        var priorReview=ReviewValue(db,tx,x.Asset);
        if(x.Date>DateOnly.FromDateTime(DateTime.Today)||x.Date.Year<1900)throw new InvalidDataException("Dátum kalibrácie nie je platný.");
        if(x.Mode is not ("internal" or "external"))throw new InvalidDataException("Vyberte typ kalibrácie.");
        string state=x.Result switch{"Vyhovuje"=>"valid","Vyhovuje s obmedzením"=>"restricted","Nevyhovuje"=>"failed","Neurčený" when x.FromCertificate=>"unreviewed",_=>throw new InvalidDataException("Neplatný výsledok.")};
        long id;string? last;string oldState;string? oldMode;string? oldResult;string? oldCertificate;
        using(var c=Cmd(db,tx,"SELECT id,last_calibration,metrological_state,calibration_mode,source_result,certificate_number FROM instrument WHERE asset_id=$asset",("$asset",x.Asset)))
        using(var r=c.ExecuteReader()){
            if(!r.Read())throw new InvalidDataException("Meradlo neexistuje.");
            id=r.GetInt64(0);last=r.IsDBNull(1)?null:r.GetString(1);oldState=r.GetString(2);oldMode=r.IsDBNull(3)?null:r.GetString(3);oldResult=r.IsDBNull(4)?null:r.GetString(4);oldCertificate=r.IsDBNull(5)?null:r.GetString(5);
        }
        if(oldState=="retired")throw new InvalidOperationException("Vyradené meradlo nemožno kalibrovať.");
        var date=x.Date.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
        using(var c=Cmd(db,tx,"SELECT COUNT(*) FROM calibration WHERE instrument_id=$id AND calibration_date=$date AND certificate_number=$cert",("$id",id),("$date",date),("$cert",cert)))
            if((long)c.ExecuteScalar()!>0)throw new InvalidDataException("Takýto kalibračný záznam už existuje.");
        // Historical entries never roll back the current state or date.
        bool current=last==null||string.CompareOrdinal(date,last)>0||(!x.FromCertificate&&date==last);
        Exec(db,tx,"INSERT INTO calibration(instrument_id,calibration_date,performer,result,certificate_number,source) VALUES($id,$date,$performer,$result,$cert,$source)",("$id",id),("$date",date),("$performer",performer),("$result",x.Result),("$cert",cert),("$source",(x.FromCertificate?"certificate-":"manual-")+x.Mode));
        if(current)Exec(db,tx,"UPDATE instrument SET last_calibration=$date,metrological_state=$state,calibration_mode=$mode,source_result=$result,certificate_number=$cert WHERE id=$id",("$date",date),("$state",state),("$mode",x.Mode),("$result",x.Result),("$cert",cert),("$id",id));
        Audit(db,tx,"calibration",x.Asset,received?"sync-record":"record",null,x);
        if(current&&x.Result=="Neurčený")Exec(db,tx,"UPDATE instrument SET needs_review=1 WHERE id=$id",("$id",id));
        if(current)Audit(db,tx,"instrument",x.Asset,"calibration_update",new{last,oldState,oldMode,oldResult,oldCertificate},new{last=date,state,mode=x.Mode,result=x.Result,certificate=cert});
        AuditReviewReset(db,tx,x.Asset,priorReview,"Nová kalibrácia",received);
        if(!received)Track(db,tx,new Change(Identify(db,tx,x.Asset),Calibration:x),false);
    }
    internal static void Attach(string path,string asset,long? calibration,string kind,string description,string source)
    {
        byte[] bytes;
        using(var f=new FileStream(source,FileMode.Open,FileAccess.Read,FileShare.Read))
        {if(f.Length<1||f.Length>MaxAttachment)throw new InvalidDataException("Súbor musí mať 1 B až 20 MB.");bytes=new byte[(int)f.Length];f.ReadExactly(bytes);}
        Ensure(path);using var db=Open(path);using var tx=db.BeginTransaction();
        StoreAttachment(db,tx,asset,calibration,kind,description,Path.GetFileName(source),bytes,false);
        tx.Commit();
    }
    static void StoreAttachment(SqliteConnection db,SqliteTransaction tx,string asset,long? calibration,string kind,string description,string name,byte[] bytes,bool received)
    {
        if(kind is not ("certificate" or "attachment"))throw new InvalidDataException("Neplatný druh prílohy.");
        var priorReview=kind=="certificate"?ReviewValue(db,tx,asset):"unreviewed";
        var ext=Path.GetExtension(name);
        if(!Allowed.Contains(ext)||(kind=="certificate"&&!ext.Equals(".pdf",StringComparison.OrdinalIgnoreCase)))throw new InvalidDataException("Certifikát musí byť PDF; iné prílohy: PNG/JPG/TXT/XLSX/DOCX/PDF.");
        if(ext.Equals(".pdf",StringComparison.OrdinalIgnoreCase)&&!bytes.AsSpan().StartsWith("%PDF-"u8))throw new InvalidDataException("Súbor nemá platnú PDF hlavičku.");
        var hash=Convert.ToHexString(SHA256.HashData(bytes));
        using(var revoked=Cmd(db,tx,"SELECT COUNT(*) FROM revoked_attachment WHERE asset=$a AND hash=$h",("$a",asset),("$h",hash)))
            if(kind=="certificate"&&Convert.ToInt64(revoked.ExecuteScalar())>0)throw new InvalidDataException("Duplicita preskočená: priradenie certifikátu bolo zrušené.");
        using var find=Cmd(db,tx,"SELECT id FROM instrument WHERE asset_id=$asset",("$asset",asset));
        if(find.ExecuteScalar() is not long id)throw new InvalidDataException("Meradlo neexistuje.");
        if(calibration.HasValue)
        {
            using var check=Cmd(db,tx,"SELECT COUNT(*) FROM calibration WHERE id=$cal AND instrument_id=$id",("$cal",calibration),("$id",id));
            if((long)check.ExecuteScalar()!!=1)throw new InvalidDataException("Kalibrácia nepatrí k meradlu.");
        }
        using(var duplicate=Cmd(db,tx,"SELECT COUNT(*) FROM local_attachment WHERE instrument_id=$id AND sha256=$hash",("$id",id),("$hash",hash)))
            if((long)duplicate.ExecuteScalar()!>0)throw new InvalidDataException("Dokument je už priradený k tomuto meradlu. Duplicita preskočená.");
        Exec(db,tx,"INSERT INTO local_attachment(instrument_id,calibration_id,kind,filename,description,uploaded_at,actor,sha256,content) VALUES($id,$cal,$kind,$name,$desc,$time,$actor,$hash,$data)",("$id",id),("$cal",calibration),("$kind",kind),("$name",name),("$desc",description.Trim()),("$time",DateTimeOffset.UtcNow.ToString("O")),("$actor",SessionActor),("$hash",hash),("$data",bytes));
        Audit(db,tx,"attachment",asset,received?"sync-upload":"upload",null,new{calibration,kind,name,description,hash,size=bytes.Length});
        if(kind=="certificate")AuditReviewReset(db,tx,asset,priorReview,"Nový kalibračný certifikát",received);
        if(!received)TrackFile(db,tx,asset,hash);
    }
    internal static (string Name,byte[] Bytes) ReadAttachment(string path,long id)
    {
        using var db=Open(path);using var c=Cmd(db,null,"SELECT filename,sha256,content FROM local_attachment WHERE id=$id",("$id",id));
        using var r=c.ExecuteReader();if(!r.Read())throw new InvalidDataException("Príloha neexistuje.");
        var bytes=(byte[])r.GetValue(2);
        if(!string.Equals(Convert.ToHexString(SHA256.HashData(bytes)),r.GetString(1),StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Kontrola integrity prílohy zlyhala.");
        return(Path.GetFileName(r.GetString(0)),bytes);
    }
    internal static bool Pending(string path)
    {
        Ensure(path);using var db=Open(path);using var c=Cmd(db,null,"SELECT revision>published FROM local_excel_sync WHERE id=1");return (long)c.ExecuteScalar()!!=0;
    }
    internal static string Sync(string path,string directory)
    {
        Ensure(path);long revision;
        using(var db=Open(path))using(var c=Cmd(db,null,"SELECT revision FROM local_excel_sync WHERE id=1"))revision=(long)c.ExecuteScalar()!;
        var output=CckMc.ExcelMirror.Publish(path,directory);
        using(var db=Open(path))Exec(db,null,"UPDATE local_excel_sync SET published=max(published,$rev) WHERE id=1",("$rev",revision));
        return output;
    }
    static void VerifyExchange(string dir,InstrumentInput input)
    {
        var shared=Path.Combine(dir,"shared");
        var files=Path.Combine(shared,"Sync","InstrumentCreates-v1");
        var admin=Path.Combine(dir,"admin.db");
        var shop=Path.Combine(dir,"shop.db");
        var viewer=Path.Combine(dir,"viewer.db");
        Ensure(viewer,true);
        AddInstrument(viewer,input with{Asset="PRIVATE"});
        SyncNewInstruments(viewer,shared,"department","Demo");
        if(Directory.Exists(files))throw new Exception("Viewer created a shared directory");
        AddInstrument(admin,input);
        AddInstrument(admin,input with{Asset="OTHER",Department="Other"});
        SyncNewInstruments(admin,shared,"admin","");
        AddInstrument(shop,input with{Asset="SHOP"});
        if(SyncNewInstruments(shop,shared,"workshop","")!=new ExchangeResult(2,0,0)
            ||SyncNewInstruments(admin,shared,"admin","")!=new ExchangeResult(1,0,0))
            throw new Exception("Bidirectional exchange failed");
        if(SyncNewInstruments(viewer,shared,"quality","")!=default
            ||SyncNewInstruments(viewer,shared,"department","")!=default
            ||SyncNewInstruments(viewer,shared,"department","Demo")!=new ExchangeResult(2,0,0)
            ||SyncNewInstruments(viewer,shared,"department","Demo")!=default
            ||ExchangeFiles(files,"*.json").Count()!=3)
            throw new Exception("Viewer scope, permissions or replay failed");
        using(var db=Open(viewer))
        using(var cmd=Cmd(db,null,"SELECT COUNT(*) FROM instrument WHERE asset_id='OTHER'"))
            if(Convert.ToInt64(cmd.ExecuteScalar())!=0)throw new Exception("Cross-department import");
        var other=Path.Combine(dir,"other-shared");
        SyncNewInstruments(shop,other,"workshop","");
        if(Directory.GetFiles(other,"*.json",SearchOption.AllDirectories).Length!=1)
            throw new Exception("Received records republished");
        PublishCreation(files,input with{Asset="CLASH",Name="One"});
        PublishCreation(files,input with{Asset="CLASH",Name="Two"});
        PublishCreation(files,input with{Name="Conflicting name"});
        File.WriteAllText(Path.Combine(files,"bad.json"),"{}");
        if(SyncNewInstruments(shop,shared,"workshop","")!=new ExchangeResult(0,2,1))
            throw new Exception("Conflicting or corrupted creation accepted");
    }
    internal static void SelfTest()
    {
        var dir=Path.Combine(Path.GetTempPath(),"cckmc-test-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
        try{
            var db=Path.Combine(dir,"test.db");
            var input=new InstrumentInput("DEMO-1","Test","Maker","","","Demo","0–10","Test","Demo","Test","active","internal","","",12,null,null);
            VerifyExchange(dir,input);
            VerifyRecordExchange(dir,input);
            VerifyBulkInterval(dir,input);
            VerifyFullEditing(dir,input);
            VerifyManualReview(dir,input);
            VerifyTotalDelete(dir,input);
            VerifyCertificateDates(dir,input);
            AddInstrument(db,input);
            bool duplicate=false;try{AddInstrument(db,input);}catch(SqliteException ex) when(ex.SqliteErrorCode==19){duplicate=true;}
            if(!duplicate)throw new Exception("Duplicate instrument accepted");
            var today=DateOnly.FromDateTime(DateTime.Today);
            AddCalibration(db,new("DEMO-1",today,"Demo","internal","Vyhovuje","DEMO-CERT"));
            AddCalibration(db,new("DEMO-1",today.AddDays(-1),"Demo","internal","Nevyhovuje","DEMO-OLD"));
            using(var conn=Open(db))using(var c=Cmd(conn,null,"SELECT metrological_state FROM instrument"))
                if((string)c.ExecuteScalar()!="valid")throw new Exception("Historical calibration overwrote current state");
            var file=Path.Combine(dir,"demo.txt");File.WriteAllText(file,"synthetic test");
            Attach(db,"DEMO-1",null,"attachment","",file);
            bool attachmentDuplicate=false;
            try{Attach(db,"DEMO-1",null,"attachment","",file);}catch(InvalidDataException ex) when(ex.Message.Contains("Duplicita preskočená")){attachmentDuplicate=true;}
            if(!attachmentDuplicate)throw new Exception("Duplicate attachment not reported");
            using(var conn=Open(db))using(var c=Cmd(conn,null,"SELECT id FROM local_attachment"))
                if(System.Text.Encoding.UTF8.GetString(ReadAttachment(db,(long)c.ExecuteScalar()!).Bytes)!="synthetic test")throw new Exception("Attachment roundtrip failed");
            if(!Pending(db))throw new Exception("Sync pending missing");
            Sync(db,Path.Combine(dir,"mirror"));if(Pending(db))throw new Exception("Sync pending not cleared");
        }finally{Directory.Delete(dir,true);}
    }
}

