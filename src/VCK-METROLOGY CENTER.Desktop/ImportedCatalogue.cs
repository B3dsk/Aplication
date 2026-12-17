using Microsoft.Data.Sqlite;
using System.Globalization;
using System.Text.Json;

namespace CckMc.Desktop;
internal static partial class LocalRecords
{
    // Immutable original-import seeds. No live SQLite database is shared or replaced.
    static readonly string[] ImportColumns=[
        "serial","serial_key","name","manufacturer","model","measurement_range","purpose","responsible_person",
        "category","usage_state","calibration_mode","last_calibration","interval_months","operational_check_months",
        "intermediate_check_months","metrological_state","source_result","certificate_number","label_present",
        "label_type","notes","line","station","tool_id","needs_review"];
    sealed record ImportHistory(string Date,string? Result,string? Certificate);
    sealed record ImportSeed(string Asset,string Department,int SourceRow,string?[] Fields,ImportHistory[] History);
    sealed record ImportCatalogue(ImportSeed[] Rows,string[] Deleted);
    const int CatalogueLimit=32*1024*1024;

    static string? TextValue(SqliteDataReader r,int i)=>r.IsDBNull(i)?null:Convert.ToString(r.GetValue(i),CultureInfo.InvariantCulture);
    static string? JsonText(JsonElement obj,string name)=>obj.TryGetProperty(name,out var v)&&v.ValueKind!=JsonValueKind.Null?v.ToString():null;
    static void SetImportField(string?[] fields,string name,string? value)=>fields[Array.IndexOf(ImportColumns,name)]=value;

    static ImportCatalogue CaptureCatalogue(string path)
    {
        using var db=Open(path);using var tx=db.BeginTransaction();
        Exec(db,tx,"CREATE TABLE IF NOT EXISTS dev_import_seed(asset TEXT PRIMARY KEY,payload BLOB NOT NULL)");
        var candidates=new List<(ImportSeed Seed,string Original)>();
        using(var c=Cmd(db,tx,"SELECT i.asset_id,d.name,i.source_row,"+string.Join(",",ImportColumns.Select(n=>"i."+n))+
            ",(SELECT a.new_value FROM audit_log a WHERE a.entity_type='instrument' AND a.entity_key=i.asset_id AND a.action='staged_import' ORDER BY a.id LIMIT 1) "+
            "FROM instrument i JOIN department d ON d.id=i.department_id WHERE i.source_row>0 AND NOT EXISTS(SELECT 1 FROM dev_import_seed s WHERE s.asset=i.asset_id) AND EXISTS(SELECT 1 FROM audit_log a WHERE a.entity_type='instrument' AND a.entity_key=i.asset_id AND a.action='staged_import') ORDER BY i.asset_id"))
        using(var r=c.ExecuteReader())while(r.Read()){
            var fields=Enumerable.Range(0,ImportColumns.Length).Select(i=>TextValue(r,i+3)).ToArray();
            candidates.Add((new(r.GetString(0),r.GetString(1),r.GetInt32(2),fields,[]),r.GetString(3+ImportColumns.Length)));
        }
        foreach(var (seed,original) in candidates){
            var history=new List<ImportHistory>();
            using(var c=Cmd(db,tx,"SELECT c.calibration_date,c.result,c.certificate_number FROM calibration c JOIN instrument i ON i.id=c.instrument_id WHERE i.asset_id=$a AND c.source='excel-import-unverified' ORDER BY c.calibration_date,c.certificate_number,c.result",("$a",seed.Asset)))
            using(var r=c.ExecuteReader())while(r.Read())history.Add(new(r.GetString(0),TextValue(r,1),TextValue(r,2)));
            // Restore the original Excel term/state; later changes continue through Records-v1.
            using(var parsed=JsonDocument.Parse(original)){
                var o=parsed.RootElement;
                SetImportField(seed.Fields,"last_calibration",JsonText(o,"last"));
                SetImportField(seed.Fields,"interval_months",JsonText(o,"interval"));
                SetImportField(seed.Fields,"metrological_state",JsonText(o,"state")??"unreviewed");
            }
            if(history.Count>0){
                SetImportField(seed.Fields,"source_result",history[^1].Result);
                SetImportField(seed.Fields,"certificate_number",history[^1].Certificate);
            }
            SetImportField(seed.Fields,"calibration_mode",null);
            // Recover the pre-edit profile where a tracked edit exists.
            using(var c=Cmd(db,tx,"SELECT payload FROM dev_changes WHERE asset=$a AND is_edit=1 ORDER BY rowid LIMIT 1",("$a",seed.Asset)))
            if(c.ExecuteScalar() is byte[] data&&JsonSerializer.Deserialize<Change>(data)?.Edit is {} edit){
                var p=edit.Before.Values;
                foreach(var (key,value) in new (string,string?)[]{("name",p.Name),("manufacturer",p.Maker),("model",p.Model),
                    ("measurement_range",p.Range),("purpose",p.Purpose),("responsible_person",p.Owner),("category",p.Category),
                    ("line",p.Line),("station",p.Station),("interval_months",p.Interval?.ToString(CultureInfo.InvariantCulture))})
                    SetImportField(seed.Fields,key,value);
            }
            // Imported nullable fields may appear as empty strings in a profile; canonicalize those.
            for(int i=0;i<seed.Fields.Length;i++)if(seed.Fields[i]=="")seed.Fields[i]=null;
            var frozen=seed with{History=history.ToArray()};
            Exec(db,tx,"INSERT INTO dev_import_seed(asset,payload) VALUES($a,$p)",("$a",seed.Asset),("$p",JsonSerializer.SerializeToUtf8Bytes(frozen)));
        }
        var rows=new List<ImportSeed>();
        using(var c=Cmd(db,tx,"SELECT s.payload FROM dev_import_seed s JOIN instrument i ON i.asset_id=s.asset ORDER BY s.asset"))
        using(var r=c.ExecuteReader())while(r.Read())rows.Add(JsonSerializer.Deserialize<ImportSeed>((byte[])r.GetValue(0))??throw new InvalidDataException("Neplatný lokálny základ importu."));
        var deleted=new List<string>();
        using(var c=Cmd(db,tx,"SELECT DISTINCT entity_key FROM audit_log WHERE entity_type='instrument' AND action='total-delete' ORDER BY entity_key"))
        using(var r=c.ExecuteReader())while(r.Read())deleted.Add(Key(r.GetString(0)));
        tx.Commit();return new(rows.ToArray(),deleted.ToArray());
    }

    static void ValidateImportSeed(ImportSeed s)
    {
        if(s==null||s.Asset==null||s.Department==null||s.SourceRow<1||s.Fields==null||s.Fields.Length!=ImportColumns.Length||s.History==null||s.History.Length>10000||
           s.Asset!=Key(Required(s.Asset,"ID"))||s.Department!=Required(s.Department,"Oddelenie")||
           string.IsNullOrWhiteSpace(s.Fields[2])||string.IsNullOrWhiteSpace(s.Fields[3])||
           s.Fields.Any(v=>v!=null&&v.Length>65536))
            throw new InvalidDataException("Neplatné meradlo v základe importu.");
        foreach(var h in s.History)
            if(h==null||!DateOnly.TryParseExact(h.Date,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out _))
                throw new InvalidDataException("Neplatná história importu.");
    }
    static string SeedIdentity(ImportSeed s)=>Digest(JsonSerializer.SerializeToUtf8Bytes(s with{SourceRow=0}));
    static void InsertImportSeed(string path,ImportSeed s)
    {
        ValidateImportSeed(s);
        using var db=Open(path);using var tx=db.BeginTransaction();
        if(Scalar(db,tx,"SELECT 1 FROM instrument WHERE asset_id=$a UNION ALL SELECT 1 FROM audit_log WHERE entity_type='instrument' AND entity_key=$a AND action='total-delete' LIMIT 1",("$a",s.Asset))!=null)
            throw new InvalidOperationException("Meradlo už existuje alebo bolo vymazané.");
        Exec(db,tx,"INSERT INTO department(name,normalized_name) VALUES($d,$k) ON CONFLICT(normalized_name) DO NOTHING",("$d",s.Department),("$k",Key(s.Department)));
        var dep=Scalar(db,tx,"SELECT id FROM department WHERE normalized_name=$k",("$k",Key(s.Department)));
        var args=new List<(string,object?)>{("$a",s.Asset),("$d",dep),("$row",s.SourceRow)};
        for(int i=0;i<s.Fields.Length;i++)args.Add(("$v"+i,s.Fields[i]));
        Exec(db,tx,"INSERT INTO instrument(asset_id,department_id,source_row,"+string.Join(",",ImportColumns)+") VALUES($a,$d,$row,"+
            string.Join(",",Enumerable.Range(0,ImportColumns.Length).Select(i=>"$v"+i))+")",args.ToArray());
        var id=Scalar(db,tx,"SELECT id FROM instrument WHERE asset_id=$a",("$a",s.Asset));
        foreach(var h in s.History)
            Exec(db,tx,"INSERT INTO calibration(instrument_id,calibration_date,result,certificate_number,source) VALUES($id,$date,$r,$c,'excel-import-unverified')",
                ("$id",id),("$date",h.Date),("$r",h.Result),("$c",h.Certificate));
        Audit(db,tx,"instrument",s.Asset,"sync-import-baseline",null,new{sourceRow=s.SourceRow,source="excel"});
        tx.Commit();
    }

    internal static ExchangeResult SyncImportedCatalogue(string path,string shared,string role,string department,ISet<string>? affected=null,ISet<string>? sharedDeleted=null)
    {
        bool publish=role is "admin" or "workshop";
        if(!publish&&(role!="department"||string.IsNullOrWhiteSpace(department)))return default;
        var folder=Path.Combine(shared,"Sync","ImportedCatalogue-v1");
        if(publish)Directory.CreateDirectory(folder);
        if(!Directory.Exists(folder))return default;
        Ensure(path,true);
        int imported=0,errors=0;
        var conflicts=new HashSet<string>(StringComparer.Ordinal);
        if(publish){
            var catalogue=CaptureCatalogue(path);
            if(catalogue.Rows.Length+catalogue.Deleted.Length>0){
                var bytes=JsonSerializer.SerializeToUtf8Bytes(catalogue);
                if(bytes.Length>CatalogueLimit)throw new InvalidDataException("Základ evidencie prekračuje limit 32 MB.");
                PublishBytes(Path.Combine(folder,Digest(bytes)+".json"),bytes);
            }
        }
        HashSet<string> existing=new(StringComparer.Ordinal),deleted;
        using(var db=Open(path)){
            deleted=DeletedAssets(db);
            using var c=Cmd(db,null,"SELECT asset_id FROM instrument");using var r=c.ExecuteReader();
            while(r.Read())existing.Add(r.GetString(0));
        }
        var pending=new Dictionary<string,(ImportSeed Seed,string Hash)>(StringComparer.Ordinal);
        foreach(var file in Directory.EnumerateFiles(folder,"*.json")){
            try{
                var packet=JsonSerializer.Deserialize<ImportCatalogue>(Verified(file,Path.GetFileNameWithoutExtension(file),CatalogueLimit));
                if(packet?.Rows==null||packet.Deleted==null||packet.Rows.Length>100000||packet.Deleted.Length>100000)throw new InvalidDataException();
                if(packet.Deleted.Any(id=>string.IsNullOrWhiteSpace(id)||id.Length>500))throw new InvalidDataException();
                foreach(var seed in packet.Rows)ValidateImportSeed(seed);
                foreach(var id in packet.Deleted)deleted.Add(Key(id));
                foreach(var seed in packet.Rows){
                    if(!publish&&seed.Department!=department)continue;
                    if(existing.Contains(seed.Asset))continue; // never overwrite a local instrument
                    var hash=SeedIdentity(seed);
                    if(pending.TryGetValue(seed.Asset,out var prior)&&prior.Hash!=hash)conflicts.Add(seed.Asset);
                    else pending.TryAdd(seed.Asset,(seed,hash));
                }
            }catch(Exception){errors++;}
        }
        if(sharedDeleted!=null)sharedDeleted.UnionWith(deleted);
        // Do not resurrect deleted records; remote deletion evidence never deletes a live local row.
        foreach(var id in deleted)if(existing.Contains(id)&&(publish||pending.ContainsKey(id)))conflicts.Add(id);
        foreach(var (id,value) in pending.OrderBy(kv=>kv.Key,StringComparer.Ordinal)){
            if(deleted.Contains(id)||conflicts.Contains(id))continue;
            try{InsertImportSeed(path,value.Seed);imported++;}
            catch(SqliteException ex) when(ex.SqliteErrorCode==19){conflicts.Add(id);}
            catch(InvalidOperationException){conflicts.Add(id);}
            catch(Exception){errors++;affected?.Add(id);}
        }
        foreach(var id in conflicts)affected?.Add(id);
        return new(imported,conflicts.Count,errors);
    }

    internal static void VerifyImportedCatalogue()
    {
        var root=Path.Combine(Path.GetTempPath(),"vck-baseline-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try{
            var a=Path.Combine(root,"a.db");var b=Path.Combine(root,"b.db");var c=Path.Combine(root,"c.db");
            var share=Path.Combine(root,"share");
            void Seed(string path,string asset,string name,string dept="Demo"){
                Ensure(path,true);using var db=Open(path);using var tx=db.BeginTransaction();
                Exec(db,tx,"INSERT OR IGNORE INTO department(name,normalized_name) VALUES($d,$k)",("$d",dept),("$k",Key(dept)));
                Exec(db,tx,"INSERT INTO instrument(asset_id,name,manufacturer,department_id,last_calibration,interval_months,metrological_state,source_row) SELECT $a,$n,'Maker',id,'2024-01-01',12,'unreviewed',2 FROM department WHERE normalized_name=$k",("$a",asset),("$n",name),("$k",Key(dept)));
                Exec(db,tx,"INSERT INTO calibration(instrument_id,calibration_date,result,certificate_number,source) SELECT id,'2024-01-01','Vyhovuje','C-1','excel-import-unverified' FROM instrument WHERE asset_id=$a",("$a",asset));
                Audit(db,tx,"instrument",asset,"staged_import",null,new{last="2024-01-01",interval=12,state="unreviewed"});
                tx.Commit();
            }
            long Count(string path,string sql){using var db=Open(path);using var cmd=Cmd(db,null,sql);return Convert.ToInt64(cmd.ExecuteScalar());}
            Seed(a,"A","A");Seed(a,"X","Original");Seed(b,"B","B");Seed(b,"X","Local change");Seed(a,"OTHER","Other","Other");
            if(SyncImportedCatalogue(a,share,"admin","")!=default)throw new Exception("Baseline publish");
            if(SyncImportedCatalogue(b,share,"workshop","").Imported!=2||SyncImportedCatalogue(a,share,"admin","").Imported!=1)throw new Exception("Baseline union");
            if(Count(a,"SELECT count(*) FROM instrument")!=4||Count(b,"SELECT count(*) FROM instrument")!=4||
               Count(b,"SELECT count(*) FROM instrument WHERE asset_id='X' AND name='Local change'")!=1||
               Count(b,"SELECT count(*) FROM calibration")!=4||SyncImportedCatalogue(b,share,"workshop","")!=default)
                throw new Exception("Baseline duplicate or overwrite");
            var scoped=SyncImportedCatalogue(c,share,"department","Demo");
            if(scoped.Imported!=2||scoped.Conflicts!=1||Count(c,"SELECT count(*) FROM instrument WHERE asset_id='OTHER'")!=0)
                throw new Exception("Baseline scope or conflict");
            using(var db=Open(a))using(var tx=db.BeginTransaction()){
                Exec(db,tx,"DELETE FROM calibration WHERE instrument_id=(SELECT id FROM instrument WHERE asset_id='A')");
                Exec(db,tx,"DELETE FROM instrument WHERE asset_id='A'");
                Audit(db,tx,"instrument","A","total-delete",null,new{test=true});
                tx.Commit();
            }
            SyncImportedCatalogue(a,share,"admin","");
            var fresh=Path.Combine(root,"fresh.db");
            SyncImportedCatalogue(fresh,share,"department","Demo");
            if(Count(fresh,"SELECT count(*) FROM instrument WHERE asset_id='A'")!=0)
                throw new Exception("Deleted baseline resurrected");
        }finally{Directory.Delete(root,true);}
    }
}
