using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.AspNetCore.Http;
using CckMc;
public sealed record Instrument(long Id,string Asset,string Name,string Maker,string Serial,string Department,string Last,int? Interval,string State,string Range,string Purpose,string Owner,string Category,string Usage,string Mode,string Line,string Station,int Review,long Revision)
{
    public DateOnly? Due=>ProgramDate(Last,Interval);
    static DateOnly? ProgramDate(string value,int? interval)=>DateOnly.TryParseExact(value,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var date)?CckMc.Program.NextCalibration(date,interval):null;
}
public sealed class Store(Settings settings)
{
    SqliteConnection Open()
    {
        var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=settings.Database,Mode=SqliteOpenMode.ReadWrite,ForeignKeys=true,DefaultTimeout=10}.ToString());db.Open();return db;
    }
    public void Initialize()
    {
        using var db=Open();using var tx=db.BeginTransaction();
        Exec(db,tx,"CREATE TABLE IF NOT EXISTS mirror_revision(id INTEGER PRIMARY KEY CHECK(id=1), revision INTEGER NOT NULL); INSERT OR IGNORE INTO mirror_revision VALUES(1,1);");
        using(var cmd=Cmd(db,tx,"PRAGMA table_info(instrument)"))
        using(var reader=cmd.ExecuteReader())
        {bool found=false;while(reader.Read())if(reader.GetString(1)=="revision")found=true;reader.Close();if(!found)Exec(db,tx,"ALTER TABLE instrument ADD COLUMN revision INTEGER NOT NULL DEFAULT 0");}
        foreach(var table in new[]{"instrument","department","calibration","receipt","receipt_instrument"})
            foreach(var op in new[]{"INSERT","UPDATE","DELETE"})
                Exec(db,tx,$"CREATE TRIGGER IF NOT EXISTS mirror_{table}_{op} AFTER {op} ON {table} BEGIN UPDATE mirror_revision SET revision=revision+1 WHERE id=1; END;");
        tx.Commit();
    }
    public long Revision(){using var db=Open();using var cmd=Cmd(db,null,"SELECT revision FROM mirror_revision WHERE id=1");return (long)cmd.ExecuteScalar()!;}
    const string Fields="i.id,i.asset_id,i.name,i.manufacturer,i.serial,d.name,i.last_calibration,i.interval_months,i.metrological_state,i.measurement_range,i.purpose,i.responsible_person,i.category,i.usage_state,i.calibration_mode,i.line,i.station,i.needs_review,i.revision";
    static string Scope(Account a)=>a.CanWrite?"1=1":a.Role=="department"?"d.normalized_name=$scope":"1=0";
    static string Key(string value)=>value.Trim().Normalize().ToUpperInvariant();
    public List<string> Departments(Account a)
    {
        using var db=Open();using var cmd=Cmd(db,null,"SELECT d.name FROM department d WHERE "+Scope(a)+" ORDER BY d.name",("$scope",Key(a.Department??"")));
        using var r=cmd.ExecuteReader();var list=new List<string>();while(r.Read())list.Add(r.GetString(0));return list;
    }
    public List<Instrument> List(Account a,string q,string dept)
    {
        using var db=Open();using var cmd=Cmd(db,null,$"SELECT {Fields} FROM instrument i JOIN department d ON d.id=i.department_id WHERE ({Scope(a)}) AND ($dept='' OR d.normalized_name=$dept) AND ($q='' OR instr(lower(i.asset_id||' '||i.name||' '||coalesce(i.serial,'')),lower($q))>0) ORDER BY i.asset_id LIMIT 1000",
        ("$scope",Key(a.Department??"")),("$dept",Key(dept)),("$q",q.Length>200?q[..200]:q));
        using var r=cmd.ExecuteReader();var list=new List<Instrument>();while(r.Read())list.Add(Read(r));return list;
    }
    public Instrument? One(Account a,long id)
    {using var db=Open();return One(db,null,a,id);}
    static Instrument? One(SqliteConnection db,SqliteTransaction? tx,Account a,long id)
    {
        using var cmd=Cmd(db,tx,$"SELECT {Fields} FROM instrument i JOIN department d ON d.id=i.department_id WHERE i.id=$id AND ({Scope(a)})",("$id",id),("$scope",Key(a.Department??"")));
        using var r=cmd.ExecuteReader();return r.Read()?Read(r):null;
    }
    static Instrument Read(SqliteDataReader r)
    {
        string S(int i)=>r.IsDBNull(i)?"":r.GetString(i);
        return new(r.GetInt64(0),S(1),S(2),S(3),S(4),S(5),S(6),r.IsDBNull(7)?null:r.GetInt32(7),S(8),S(9),S(10),S(11),S(12),S(13),S(14),S(15),S(16),r.GetInt32(17),r.GetInt64(18));
    }
    public List<string[]> History(Account a,long id)
    {
        using var db=Open();using var cmd=Cmd(db,null,"SELECT c.calibration_date,coalesce(c.performer,''),coalesce(c.result,''),coalesce(c.certificate_number,'') FROM calibration c JOIN instrument i ON i.id=c.instrument_id JOIN department d ON d.id=i.department_id WHERE i.id=$id AND ("+Scope(a)+") ORDER BY c.calibration_date DESC",("$id",id),("$scope",Key(a.Department??"")));
        using var r=cmd.ExecuteReader();var result=new List<string[]>();while(r.Read())result.Add([r.GetString(0),r.GetString(1),r.GetString(2),r.GetString(3)]);return result;
    }
    public long Save(Account actor,IFormCollection form)
    {
        if(!actor.CanWrite)throw new UnauthorizedAccessException();
        string F(string key,bool required=false)
        {var v=form[key].ToString().Trim();if(v.Length>500||(required&&v.Length==0))throw new InvalidDataException("Skontrolujte pole: "+key);return v;}
        if(!long.TryParse(F("id"),out var id)||id<0||!long.TryParse(F("revision"),out var revision))throw new InvalidDataException("Neplatný identifikátor.");
        var asset=Key(F("asset",true));var name=F("name",true);var maker=F("maker",true);var serial=F("serial");
        if(new[]{"N/A","NA","-","N.A."}.Contains(Key(serial)))serial="";
        var dept=Key(F("department",true));var range=F("range",true);var purpose=F("purpose",true);var owner=F("owner",true);var category=F("category",true);
        var usage=F("usage",true);var mode=F("mode",true);var line=F("line");var station=F("station");
        if(usage is not ("active" or "stored")||mode is not ("internal" or "external" or "none"))throw new InvalidDataException("Neplatný typ.");
        int? interval=null;var intervalText=F("interval");if(intervalText!=""){if(!int.TryParse(intervalText,out var m)||m<1||m>1200)throw new InvalidDataException("Interval musí byť 1–1200 mesiacov.");interval=m;}
        if(mode!="none"&&interval==null)throw new InvalidDataException("Kalibračný interval je povinný.");
        using var db=Open();using var tx=db.BeginTransaction();
        using var dep=Cmd(db,tx,"SELECT id FROM department WHERE normalized_name=$d",("$d",dept));
        if(dep.ExecuteScalar() is not long depId)throw new InvalidDataException("Oddelenie neexistuje.");
        var before=id==0?null:One(db,tx,actor,id);
        if(id!=0&&(before==null||before.Revision!=revision))throw new InvalidDataException("Záznam sa zmenil alebo už nie je dostupný. Obnovte stránku.");
        if(before!=null&&before.State=="retired")throw new InvalidDataException("Vyradené meradlo nemožno upraviť v tomto prototype.");
        (string,object?)[] p=[("$asset",asset),("$name",name),("$maker",maker),("$serial",serial==""?null:serial),("$serialKey",serial==""?null:Key(serial)),("$dept",depId),("$range",range),("$purpose",purpose),("$owner",owner),("$category",category),("$usage",usage),("$mode",mode),("$line",line),("$station",station),("$interval",interval),("$id",id),("$rev",revision)];
        if(id==0)
        {
            Exec(db,tx,"INSERT INTO instrument(asset_id,name,manufacturer,serial,serial_key,department_id,measurement_range,purpose,responsible_person,category,usage_state,calibration_mode,line,station,interval_months,metrological_state,needs_review,source_row) VALUES($asset,$name,$maker,$serial,$serialKey,$dept,$range,$purpose,$owner,$category,$usage,$mode,$line,$station,$interval,'unreviewed',1,0)",p);
            using var last=Cmd(db,tx,"SELECT last_insert_rowid()");id=(long)last.ExecuteScalar()!;
        }
        else
            Exec(db,tx,"UPDATE instrument SET asset_id=$asset,name=$name,manufacturer=$maker,serial=$serial,serial_key=$serialKey,department_id=$dept,measurement_range=$range,purpose=$purpose,responsible_person=$owner,category=$category,usage_state=$usage,calibration_mode=$mode,line=$line,station=$station,interval_months=$interval,needs_review=1,revision=revision+1 WHERE id=$id AND revision=$rev",p);
        var after=One(db,tx,actor,id);
        Exec(db,tx,"INSERT INTO audit_log(occurred_at,actor,entity_type,entity_key,action,old_value,new_value) VALUES($time,$actor,'instrument',$id,$action,$old,$new)",
            ("$time",DateTimeOffset.UtcNow.ToString("O")),("$actor",actor.Name),("$id",id.ToString()),("$action",before==null?"create":"edit"),("$old",before==null?null:JsonSerializer.Serialize(before)),("$new",JsonSerializer.Serialize(after)));
        tx.Commit();return id;
    }
    static SqliteCommand Cmd(SqliteConnection db,SqliteTransaction? tx,string sql,params (string Name,object? Value)[] p)
    {var c=db.CreateCommand();c.Transaction=tx;c.CommandText=sql;foreach(var (n,v) in p)if(sql.Contains(n,StringComparison.Ordinal))c.Parameters.AddWithValue(n,v??DBNull.Value);return c;}
    static void Exec(SqliteConnection db,SqliteTransaction? tx,string sql,params (string,object?)[] p){using var c=Cmd(db,tx,sql,p);c.ExecuteNonQuery();}
}
public sealed class MirrorState
{
    readonly object gate=new();
    string status="Čaká na prvú synchronizáciu";DateTimeOffset? success;
    public (string Status,DateTimeOffset? Success) Read(){lock(gate)return(status,success);}
    public void Set(string value,bool ok){lock(gate){status=value;if(ok)success=DateTimeOffset.Now;}}
}
public sealed class MirrorWorker(Store store,Settings settings,MirrorState state,ILogger<MirrorWorker> log):BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        long published=-1;var day=DateOnly.MinValue;
        while(!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var revision=store.Revision();var today=DateOnly.FromDateTime(DateTime.Today);
                if(published!=revision||day!=today||!File.Exists(Path.Combine(settings.MirrorDirectory,"CCK-MC_Evidencia.xlsx")))
                {state.Set("Synchronizuje sa",false);ExcelMirror.Publish(settings.Database,settings.MirrorDirectory);published=revision;day=today;state.Set("Posledný export úspešný",true);}
            }
            catch(Exception e){state.Set("Excel nie je aktuálny – ďalší pokus automaticky",false);log.LogWarning("Excel mirror failed: {Type}",e.GetType().Name);}
            await Task.Delay(TimeSpan.FromSeconds(15),stoppingToken);
        }
    }
}
