using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
namespace CckMc.Desktop;
internal static partial class LocalRecords
{
    internal sealed record FullDetails(string Serial,string Department,string Usage,string Mode,int? Operational,int? Intermediate,
        string LastCalibration,string State,string SourceResult,string Certificate,string LabelPresent,string LabelType,string Notes,string ToolId,bool NeedsReview);
    internal sealed record FullProfile(Profile Basic,FullDetails Details);
    internal sealed record FullVersion(FullProfile Values,string Revision);
    sealed record FullEdit(FullVersion Before,FullProfile After,string Reason);
    internal sealed record InstrumentNote(string Id,string Author,string At,string Text);
    static FullVersion ReadFullProfile(SqliteConnection db,SqliteTransaction tx,string asset)
    {
        var basic=ReadProfile(db,tx,asset);
        using var c=Cmd(db,tx,"""
            SELECT coalesce(i.serial,''),d.name,i.usage_state,i.calibration_mode,i.operational_check_months,i.intermediate_check_months,
              i.last_calibration,i.metrological_state,i.source_result,i.certificate_number,i.label_present,i.label_type,i.notes,i.tool_id,i.needs_review
            FROM instrument i JOIN department d ON d.id=i.department_id WHERE i.asset_id=$a
            """,("$a",asset));
        using var r=c.ExecuteReader();if(!r.Read())throw new InvalidOperationException("Meradlo neexistuje.");
        string S(int i)=>r.IsDBNull(i)?"":r.GetString(i);
        int? N(int i)=>r.IsDBNull(i)?null:r.GetInt32(i);
        return new(new(basic.Values,new(S(0),S(1),S(2),S(3),N(4),N(5),S(6),S(7),S(8),S(9),S(10),S(11),S(12),S(13),r.GetBoolean(14))),basic.Revision);
    }
    internal static FullVersion GetFullProfile(string path,string asset)
    {
        Ensure(path);using var db=Open(path);using var tx=db.BeginTransaction();return ReadFullProfile(db,tx,asset);
    }
    internal static void SaveFullProfile(string path,string asset,FullVersion before,FullProfile after,string reason)
    {
        if(before.Values==after)return;
        Ensure(path);using var db=Open(path);using var tx=db.BeginTransaction();
        var serial=after.Details.Serial.Trim();if(new[]{"N/A","NA","-","N.A."}.Contains(Key(serial)))serial="";
        var d=after.Details with{Serial=serial,Department=Required(after.Details.Department,"Oddelenie")};
        using(var c=Cmd(db,tx,"SELECT name FROM department WHERE normalized_name=$k",("$k",Key(d.Department))))
            if(c.ExecuteScalar() is string name)d=d with{Department=name};
        after=after with{Details=d};
        var change=new Change(Identify(db,tx,asset),FullEdit:new(before,after,Required(reason,"Dôvod opravy")));
        ApplyFullEdit(db,tx,asset,change.FullEdit!,false);Track(db,tx,change,false);tx.Commit();
    }
    static void ApplyFullEdit(SqliteConnection db,SqliteTransaction tx,string asset,FullEdit edit,bool received)
    {
        if(ReadFullProfile(db,tx,asset)!=edit.Before)throw new InvalidOperationException("Údaje meradla sa zmenili. Otvorte kartu znova.");
        var x=edit.After.Basic;var d=edit.After.Details;
        Required(edit.Reason,"Dôvod opravy");Required(x.Name,"Názov");Required(x.Maker,"Výrobca");Required(d.Department,"Oddelenie");
        if(new[]{x.Model,x.Range,x.Purpose,x.Owner,x.Category,x.Line,x.Station,d.Serial,d.SourceResult,d.Certificate,d.LabelPresent,d.LabelType,d.Notes,d.ToolId}.Any(v=>v==null||v.Length>500))
            throw new InvalidDataException("Neplatná dĺžka poľa (najviac 500 znakov).");
        if(new[]{x.Interval,d.Operational,d.Intermediate}.Any(v=>v is <1 or >1200))throw new InvalidDataException("Interval musí byť 1 až 1200 mesiacov.");
        if(d.Usage is not ("" or "active" or "stored")||d.Mode is not ("" or "internal" or "external" or "none")||
           d.State is not ("valid" or "invalid" or "restricted" or "failed" or "in_calibration" or "retired" or "unreviewed"))
            throw new InvalidDataException("Neplatný stav alebo typ kalibrácie.");
        if(d.LastCalibration!=""&&(!DateOnly.TryParseExact(d.LastCalibration,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var date)||date.Year<1900||date>DateOnly.FromDateTime(DateTime.Today)))
            throw new InvalidDataException("Zadajte platný dátum poslednej kalibrácie, najneskôr dnes.");
        string? Null(string s)=>string.IsNullOrEmpty(s)?null:s;
        Exec(db,tx,"INSERT INTO department(name,normalized_name) VALUES($n,$k) ON CONFLICT(normalized_name) DO NOTHING",("$n",d.Department),("$k",Key(d.Department)));
        Exec(db,tx,"""
            UPDATE instrument SET name=$n,manufacturer=$m,model=$model,measurement_range=$r,purpose=$p,responsible_person=$owner,category=$cat,
              line=$l,station=$s,interval_months=$months,serial=$serial,serial_key=$sk,
              department_id=(SELECT id FROM department WHERE normalized_name=$dep),usage_state=$usage,calibration_mode=$mode,
              operational_check_months=$op,intermediate_check_months=$mid,last_calibration=$last,metrological_state=$state,
              source_result=$result,certificate_number=$cert,label_present=$label,label_type=$type,notes=$notes,tool_id=$tool,needs_review=$review
            WHERE asset_id=$a
            """,("$a",asset),("$n",x.Name),("$m",x.Maker),("$model",x.Model),("$r",x.Range),("$p",x.Purpose),("$owner",x.Owner),
            ("$cat",x.Category),("$l",x.Line),("$s",x.Station),("$months",x.Interval),("$serial",Null(d.Serial)),("$sk",d.Serial==""?null:Key(d.Serial)),
            ("$dep",Key(d.Department)),("$usage",Null(d.Usage)),("$mode",Null(d.Mode)),("$op",d.Operational),("$mid",d.Intermediate),
            ("$last",Null(d.LastCalibration)),("$state",d.State),("$result",Null(d.SourceResult)),("$cert",Null(d.Certificate)),("$label",Null(d.LabelPresent)),
            ("$type",Null(d.LabelType)),("$notes",Null(d.Notes)),("$tool",Null(d.ToolId)),("$review",d.NeedsReview));
        Audit(db,tx,"instrument",asset,received?"sync-full-edit":"full-edit",edit.Before.Values,new{values=edit.After,reason=edit.Reason});
    }
    static bool KnownFormerIdentity(SqliteConnection db,SqliteTransaction tx,Identity target)
    {
        using var c=Cmd(db,tx,"SELECT payload FROM dev_changes WHERE asset=$a AND is_edit=1",("$a",target.Asset));
        using var r=c.ExecuteReader();
        while(r.Read()){
            var existing=JsonSerializer.Deserialize<Change>((byte[])r.GetValue(0));
            if(existing?.FullEdit!=null&&existing.Target==target)return true;
        }
        return false;
    }
    internal static void AddInstrumentNote(string path,string asset,string message)
    {
        Ensure(path);using var db=Open(path);using var tx=db.BeginTransaction();
        var note=new InstrumentNote(Guid.NewGuid().ToString("N"),SessionActor,DateTimeOffset.UtcNow.ToString("O"),message.Trim());
        var change=new Change(Identify(db,tx,asset),Note:note);
        ApplyNote(db,tx,asset,note);Track(db,tx,change,false);tx.Commit();
    }
    static void ApplyNote(SqliteConnection db,SqliteTransaction tx,string asset,InstrumentNote note)
    {
        if(!Guid.TryParseExact(note.Id,"N",out _)||string.IsNullOrWhiteSpace(note.Author)||note.Author.Length>500||
            !DateTimeOffset.TryParseExact(note.At,"O",CultureInfo.InvariantCulture,DateTimeStyles.None,out _)||
            string.IsNullOrWhiteSpace(note.Text)||note.Text.Length>4000)throw new InvalidDataException("Poznámka musí obsahovať 1 až 4000 znakov.");
        Audit(db,tx,"instrument",asset,"note",null,note);
    }
    internal static InstrumentNote[] GetInstrumentNotes(string path,string asset)
    {
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=path,Mode=SqliteOpenMode.ReadOnly,Pooling=false}.ToString());db.Open();
        using var c=Cmd(db,null,"SELECT new_value FROM audit_log WHERE entity_type='instrument' AND entity_key=$a AND action='note'",("$a",asset));
        using var r=c.ExecuteReader();var result=new List<InstrumentNote>();
        while(r.Read()){var note=JsonSerializer.Deserialize<InstrumentNote>(r.GetString(0));if(note!=null)result.Add(note);}
        return result.DistinctBy(n=>n.Id).OrderByDescending(n=>n.At,StringComparer.Ordinal).ToArray();
    }
    static void VerifyFullEditing(string dir,InstrumentInput input)
    {
        var a=Path.Combine(dir,"full-a.db");var b=Path.Combine(dir,"full-b.db");var shared=Path.Combine(dir,"full-sync");
        AddInstrument(a,input);AddInstrument(b,input);
        var before=GetFullProfile(a,input.Asset);var target=before.Values with{Basic=before.Values.Basic with{Name="Opravený názov",Interval=24},Details=before.Values.Details with{Serial="SER-EDIT",Department="Nové oddelenie",LastCalibration="2024-01-02",State="restricted",Notes="Staršia poznámka",ToolId="TOOL-01"}};
        SaveFullProfile(a,input.Asset,before,target,"Overenie údajov");
        bool stale=false;try{SaveFullProfile(a,input.Asset,before,target with{Basic=target.Basic with{Name="Zastarané"}},"Test");}catch(InvalidOperationException){stale=true;}
        if(!stale)throw new Exception("Stale full edit accepted.");
        SyncChanges(a,shared,"admin","");var report=SyncChanges(b,shared,"admin","");
        if(report.Imported!=1||report.Errors!=0||report.Conflicts!=0||GetFullProfile(a,input.Asset)!=GetFullProfile(b,input.Asset))throw new Exception("Full edit exchange failed.");
        AddInstrumentNote(a,input.Asset,"Poškodenie na pracovisku.");AddInstrumentNote(b,input.Asset,"Opakovaná kontrola.");
        SyncChanges(a,shared,"admin","");SyncChanges(b,shared,"admin","");SyncChanges(a,shared,"admin","");
        if(GetInstrumentNotes(a,input.Asset).Length!=2||!GetInstrumentNotes(a,input.Asset).SequenceEqual(GetInstrumentNotes(b,input.Asset)))throw new Exception("Concurrent notes did not converge.");
    }
}
