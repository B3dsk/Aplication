using System.Data;
using System.Globalization;
using Microsoft.Data.Sqlite;
namespace CckMc.Desktop;
internal sealed record ReceiptInput(string[] Assets,DateOnly Date,string Handed,string Received,string Action,string Condition,string Damage,string Notes);
internal static partial class LocalRecords
{
    static string Day(DateOnly date)=>date.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
    static string NowDay=>Day(DateOnly.FromDateTime(DateTime.Today));
    internal static readonly string[] ReceiptActions=["Interná kontrola","Interná kalibrácia","Externá kalibrácia","Oprava","Posúdenie technického stavu","Iné"];
    internal static readonly string[] IntakeConditions=["Bez zjavného poškodenia","Poškodené","Nefunkčné","Iné"];
    internal static void EnsureReceipts(string path)
    {
        Ensure(path);using var db=Open(path);using var tx=db.BeginTransaction();
        Exec(db,tx,"""
        CREATE TABLE IF NOT EXISTS dev_receipt_changes(
          digest TEXT PRIMARY KEY, number TEXT NOT NULL, outgoing INTEGER NOT NULL,
          payload BLOB NOT NULL);
        CREATE INDEX IF NOT EXISTS dev_receipt_number ON dev_receipt_changes(number);
        CREATE TABLE IF NOT EXISTS receipt_work(
          receipt_id INTEGER NOT NULL,instrument_id INTEGER NOT NULL,
          state TEXT NOT NULL CHECK(state IN ('received','internal','waiting','external','returned','ready','released','cancelled','review')),
          revision INTEGER NOT NULL DEFAULT 0, calibration_id INTEGER REFERENCES calibration(id),
          released_on TEXT, released_by TEXT, returned_to TEXT, release_state TEXT, release_note TEXT,
          PRIMARY KEY(receipt_id,instrument_id),
          FOREIGN KEY(receipt_id,instrument_id) REFERENCES receipt_instrument(receipt_id,instrument_id)
        );
        CREATE TABLE IF NOT EXISTS receipt_work_event(
          id INTEGER PRIMARY KEY,receipt_id INTEGER NOT NULL,instrument_id INTEGER NOT NULL,
          occurred_at TEXT NOT NULL,actor TEXT NOT NULL,old_state TEXT,new_state TEXT NOT NULL,reason TEXT NOT NULL,
          FOREIGN KEY(receipt_id,instrument_id) REFERENCES receipt_work(receipt_id,instrument_id)
        );
        CREATE TRIGGER IF NOT EXISTS receipt_event_no_update BEFORE UPDATE ON receipt_work_event BEGIN SELECT RAISE(ABORT,'History is append-only'); END;
        CREATE TRIGGER IF NOT EXISTS receipt_event_no_delete BEFORE DELETE ON receipt_work_event BEGIN SELECT RAISE(ABORT,'History is append-only'); END;
        CREATE TABLE IF NOT EXISTS receipt_sequence(year INTEGER PRIMARY KEY,next_number INTEGER NOT NULL);
        INSERT OR IGNORE INTO receipt_work(receipt_id,instrument_id,state,released_on,returned_to)
        SELECT r.id,ri.instrument_id,
          CASE WHEN r.released_on IS NOT NULL AND trim(r.released_on)<>'' THEN 'released'
               WHEN r.workflow_state='V dielni' THEN 'received'
               WHEN r.workflow_state='Čaká na odoslanie' THEN 'waiting'
               WHEN r.workflow_state='Odoslané externe' THEN 'external'
               WHEN r.workflow_state='Pripravené na výdaj' THEN 'ready'
               ELSE 'review' END,
          r.released_on,r.returned_to
        FROM receipt r JOIN receipt_instrument ri ON ri.receipt_id=r.id;
        """);
        foreach(var op in new[]{"INSERT","UPDATE","DELETE"})
            Exec(db,tx,$"CREATE TRIGGER IF NOT EXISTS local_sync_receipt_work_{op} AFTER {op} ON receipt_work BEGIN UPDATE local_excel_sync SET revision=revision+1 WHERE id=1; END;");
        tx.Commit();
    }
    static object? Scalar(SqliteConnection db,SqliteTransaction tx,string sql,params (string,object?)[] p)
    {using var c=Cmd(db,tx,sql,p);return c.ExecuteScalar();}
    static DataTable ReceiptQuery(SqliteConnection db,SqliteTransaction? tx,string sql,params (string,object?)[] p)
    {using var c=Cmd(db,tx,sql,p);using var reader=c.ExecuteReader();var table=new DataTable();table.Load(reader);return table;}
    static DataRow Item(SqliteConnection db,SqliteTransaction tx,long receipt,long instrument)
    {
        var t=ReceiptQuery(db,tx,"SELECT w.*,r.receipt_number,r.received_on,r.requested_action,i.metrological_state,i.asset_id,i.last_calibration,i.interval_months FROM receipt_work w JOIN receipt r ON r.id=w.receipt_id JOIN instrument i ON i.id=w.instrument_id WHERE w.receipt_id=$r AND w.instrument_id=$i",("$r",receipt),("$i",instrument));
        if(t.Rows.Count!=1)throw new InvalidDataException("Položka príjmu neexistuje.");return t.Rows[0];
    }
    static string Str(DataRow row,string col)=>Convert.ToString(row[col],CultureInfo.InvariantCulture)??"";
    static long Long(DataRow row,string col)=>Convert.ToInt64(row[col],CultureInfo.InvariantCulture);
    static Dictionary<string,object?> Snapshot(DataRow row)=>row.Table.Columns.Cast<DataColumn>().ToDictionary(c=>c.ColumnName,c=>row.IsNull(c)?null:row[c]);
    static void CheckRevision(DataRow row,long revision)
    {if(Long(row,"revision")!=revision)throw new InvalidOperationException("Záznam sa zmenil. Obnovte zoznam.");}
    internal static string ReceiptState(string s)=>s switch{"received"=>"V dielni","internal"=>"Interné spracovanie","waiting"=>"Čaká na odoslanie","external"=>"Odoslané externe","returned"=>"Návrat z externej kalibrácie","ready"=>"Pripravené na výdaj","released"=>"Vydané","cancelled"=>"Stornované",_=>"Vyžaduje kontrolu"};
    internal static string[] NextReceiptStates(string state)=>state switch{
        "received"=>["internal","waiting","cancelled"],
        "internal"=>["ready","waiting"],
        "waiting"=>["external","received","cancelled"],
        "external"=>["returned"],
        "returned"=>["ready","internal","waiting"],
        "ready"=>["internal"],
        "review"=>["received","internal","waiting","ready"],
        _=>[]};
    static void Event(SqliteConnection db,SqliteTransaction tx,long r,long i,string? old,string next,string reason,ReceiptDelta delta)
        =>Exec(db,tx,"INSERT INTO receipt_work_event(receipt_id,instrument_id,occurred_at,actor,old_state,new_state,reason) VALUES($r,$i,$t,$a,$o,$n,$why)",("$r",r),("$i",i),("$t",delta.At.ToString("O")),("$a",delta.Actor),("$o",old),("$n",next),("$why",reason));
    internal static string AddReceipt(string path,ReceiptInput x)
    {
        EnsureReceipts(path);using var db=Open(path);using var tx=db.BeginTransaction();
        if(x.Assets.Length is <1 or >100)throw new InvalidDataException("Vyberte 1 až 100 rôznych meradiel.");
        var year=x.Date.Year;
        Exec(db,tx,"INSERT OR IGNORE INTO receipt_sequence(year,next_number) VALUES($y,1)",("$y",year));
        long seq=Convert.ToInt64(Scalar(db,tx,"SELECT next_number FROM receipt_sequence WHERE year=$y",("$y",year)));
        string number;
        do{number=$"{year}-{seq++:D6}";}while(Convert.ToInt64(Scalar(db,tx,"SELECT COUNT(*) FROM receipt WHERE receipt_number=$n",("$n",number)))>0);
        Exec(db,tx,"UPDATE receipt_sequence SET next_number=$n WHERE year=$y",("$n",seq),("$y",year));
        var delta=new ReceiptDelta(number,"",0,SessionActor,DateTimeOffset.UtcNow,
            Create:x,Assets:x.Assets.Select(a=>Identify(db,tx,a)).ToArray());
        ApplyReceipt(db,tx,delta);
        tx.Commit();return number;
    }
    static void InsertReceipt(SqliteConnection db,SqliteTransaction tx,ReceiptDelta delta,ReceiptInput x)
    {
        var number=delta.Number;
        if(!System.Text.RegularExpressions.Regex.IsMatch(number,@"^[0-9]{4}-[0-9]{6,12}\z")||
           !number.StartsWith(x.Date.Year.ToString(System.Globalization.CultureInfo.InvariantCulture)+"-",StringComparison.Ordinal)||
           delta.Assets==null||!delta.Assets.SequenceEqual(x.Assets.Select(a=>Identify(db,tx,a))))
            throw new InvalidDataException("Nezhoduje sa príjem alebo identita meradla.");
        Required(x.Handed,"Odovzdal");Required(x.Received,"Prevzal");Required(x.Action,"Požadovaný úkon");Required(x.Condition,"Stav pri príjme");
        if(!ReceiptActions.Contains(x.Action)||!IntakeConditions.Contains(x.Condition))throw new InvalidDataException("Neplatný úkon alebo stav.");
        if(x.Action=="Iné"&&string.IsNullOrWhiteSpace(x.Notes))throw new InvalidDataException("Popíšte iný úkon.");
        if(x.Date>DateOnly.FromDateTime(DateTime.Today)||x.Date.Year<1900)throw new InvalidDataException("Neplatný dátum príjmu.");
        if(x.Assets.Length<1||x.Assets.Length>100||x.Assets.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=x.Assets.Length)throw new InvalidDataException("Vyberte 1 až 100 rôznych meradiel.");
        var rows=new List<DataRow>();
        foreach(var asset in x.Assets)
        {
            using var t=ReceiptQuery(db,tx,"SELECT id,asset_id,name,manufacturer,model,department_id,metrological_state FROM instrument WHERE asset_id=$a",("$a",asset));
            if(t.Rows.Count!=1||Str(t.Rows[0],"metrological_state")=="retired")throw new InvalidDataException("Neexistujúce alebo vyradené meradlo: "+asset);
            var row=t.Rows[0];long id=Long(row,"id");
            if(Convert.ToInt64(Scalar(db,tx,"SELECT COUNT(*) FROM receipt_work WHERE instrument_id=$i AND state NOT IN ('released','cancelled')",("$i",id)))>0)
                throw new InvalidOperationException("Meradlo už má otvorený príjem: "+asset);
            rows.Add(row);
        }
        var dept=Long(rows[0],"department_id");
        if(rows.Any(r=>Long(r,"department_id")!=dept))throw new InvalidDataException("Jeden príjem musí patriť jednému oddeleniu.");
        Exec(db,tx,"INSERT INTO receipt(receipt_number,received_on,department_id,handed_by,instrument_name,quantity,manufacturer_type,requested_action,intake_condition,damage_notes,received_by,workflow_state,notes,source_row) VALUES($n,$date,$d,$h,$name,$q,$m,$action,$condition,$damage,$by,'V dielni',$notes,0)",
            ("$n",number),("$date",Day(x.Date)),("$d",dept),("$h",x.Handed.Trim()),("$name",string.Join(", ",rows.Select(r=>Str(r,"name")).Distinct())),("$q",rows.Count),("$m",string.Join(", ",rows.Select(r=>Str(r,"manufacturer")+" "+Str(r,"model")).Distinct())),("$action",x.Action),("$condition",x.Condition),("$damage",x.Damage),("$by",x.Received.Trim()),("$notes",x.Notes));
        long receipt=Convert.ToInt64(Scalar(db,tx,"SELECT last_insert_rowid()"));
        foreach(var row in rows)
        {
            long id=Long(row,"id");
            Exec(db,tx,"INSERT INTO receipt_instrument VALUES($r,$i)",("$r",receipt),("$i",id));
            Exec(db,tx,"INSERT INTO receipt_work(receipt_id,instrument_id,state) VALUES($r,$i,'received')",("$r",receipt),("$i",id));
            Event(db,tx,receipt,id,null,"received","Príjem",delta);
        }
        Audit(db,tx,"receipt",number,"create",null,x);
    }
    static void UpdateReceiptHeader(SqliteConnection db,SqliteTransaction tx,long receipt)
    {
        using var items=ReceiptQuery(db,tx,"SELECT state,released_on,returned_to FROM receipt_work WHERE receipt_id=$r",("$r",receipt));
        var states=items.AsEnumerable().Select(r=>Str(r,"state")).ToArray();
        bool allClosed=states.All(s=>s is "released" or "cancelled");
        bool anyReleased=states.Contains("released");
        string state=allClosed?(anyReleased?"Vydané":"Stornované"):anyReleased?"Čiastočne vydané":states.Distinct().Count()==1?ReceiptState(states[0]):"Rozpracované";
        string? date=allClosed&&anyReleased?items.AsEnumerable().Select(r=>Str(r,"released_on")).OrderByDescending(x=>x,StringComparer.Ordinal).FirstOrDefault():null;
        string? returned=allClosed&&anyReleased?string.Join(", ",items.AsEnumerable().Select(r=>Str(r,"returned_to")).Where(x=>x.Length>0).Distinct()):null;
        Exec(db,tx,"UPDATE receipt SET workflow_state=$s,released_on=$date,returned_to=$to WHERE id=$r",("$s",state),("$date",date),("$to",returned),("$r",receipt));
    }
    static void ValidateCalibration(SqliteConnection db,SqliteTransaction tx,DataRow item,long? calibration)
    {
        bool needs=Str(item,"requested_action").Contains("kalibr",StringComparison.OrdinalIgnoreCase);
        if(!calibration.HasValue){if(needs)throw new InvalidDataException("Priraďte vykonanú kalibráciu.");return;}
        using var t=ReceiptQuery(db,tx,"SELECT calibration_date,result,certificate_number FROM calibration WHERE id=$c AND instrument_id=$i",("$c",calibration),("$i",Long(item,"instrument_id")));
        if(t.Rows.Count!=1||string.CompareOrdinal(Str(t.Rows[0],"calibration_date"),Str(item,"received_on"))<0||string.CompareOrdinal(Str(t.Rows[0],"calibration_date"),NowDay)>0)
            throw new InvalidDataException("Kalibrácia musí patriť meradlu a byť vykonaná po prijatí.");
        if(string.IsNullOrWhiteSpace(Str(t.Rows[0],"result")))throw new InvalidDataException("Kalibrácia nemá výsledok.");
    }
    internal static void TransitionReceipt(string path,long receipt,long instrument,long revision,string next,string reason,long? calibration)
    {
        EnsureReceipts(path);using var db=Open(path);using var tx=db.BeginTransaction();
        var row=Item(db,tx,receipt,instrument);
        CheckRevision(row,revision);
        var delta=NextDelta(db,tx,receipt,row) with{Transition=new(next,reason,next=="ready"?CalibrationKey(db,tx,instrument,calibration):null)};
        ApplyReceipt(db,tx,delta);
        tx.Commit();
    }
    static void StoreTransitionReceipt(SqliteConnection db,SqliteTransaction tx,ReceiptDelta delta,long receipt,long instrument,long revision,string next,string reason,long? calibration)
    {
        Required(reason,"Poznámka / dôvod");
        var row=Item(db,tx,receipt,instrument);CheckRevision(row,revision);var old=Str(row,"state");
        if(!NextReceiptStates(old).Contains(next))throw new InvalidOperationException("Nepovolená zmena stavu.");
        if(next=="ready")ValidateCalibration(db,tx,row,calibration);
        Exec(db,tx,"UPDATE receipt_work SET state=$s,revision=revision+1,calibration_id=CASE WHEN $s='ready' THEN $c ELSE calibration_id END WHERE receipt_id=$r AND instrument_id=$i",("$s",next),("$c",calibration),("$r",receipt),("$i",instrument));
        Event(db,tx,receipt,instrument,old,next,reason,delta);
        UpdateReceiptHeader(db,tx,receipt);
        Audit(db,tx,"receipt",Str(row,"receipt_number"),"transition",Snapshot(row),new{instrument,next,reason,calibration});
    }
    internal static void EditReceipt(string path,long receipt,long instrument,long revision,string handed,string received,string condition,string damage,string notes,string reason)
    {
        EnsureReceipts(path);using var db=Open(path);using var tx=db.BeginTransaction();
        var row=Item(db,tx,receipt,instrument);
        CheckRevision(row,revision);
        var delta=NextDelta(db,tx,receipt,row) with{Header=new(handed,received,condition,damage,notes,reason)};
        ApplyReceipt(db,tx,delta);
        tx.Commit();
    }
    static void StoreEditReceipt(SqliteConnection db,SqliteTransaction tx,ReceiptDelta delta,long receipt,long instrument,long revision,string handed,string received,string condition,string damage,string notes,string reason)
    {
        Required(handed,"Odovzdal");Required(received,"Prevzal");Required(condition,"Stav pri príjme");Required(reason,"Dôvod zmeny");
        var item=Item(db,tx,receipt,instrument);CheckRevision(item,revision);
        if(Convert.ToInt64(Scalar(db,tx,"SELECT COUNT(*) FROM receipt_work WHERE receipt_id=$r AND state IN ('released','cancelled')",("$r",receipt)))>0)throw new InvalidOperationException("Príjem s uzavretou položkou už nemožno bežne upravovať.");
        using var prior=ReceiptQuery(db,tx,"SELECT * FROM receipt WHERE id=$r",("$r",receipt));
        Exec(db,tx,"UPDATE receipt SET handed_by=$h,received_by=$b,intake_condition=$c,damage_notes=$d,notes=$n WHERE id=$r",("$h",handed),("$b",received),("$c",condition),("$d",damage),("$n",notes),("$r",receipt));
        Exec(db,tx,"UPDATE receipt_work SET revision=revision+1 WHERE receipt_id=$r",("$r",receipt));
        Audit(db,tx,"receipt",Str(item,"receipt_number"),"edit",Snapshot(prior.Rows[0]),new{handed,received,condition,damage,notes,reason});
    }
    internal static void ReleaseReceipt(string path,long receipt,long instrument,long revision,DateOnly date,string issued,string returned,string note,bool acknowledge)
    {
        EnsureReceipts(path);using var db=Open(path);using var tx=db.BeginTransaction();
        var row=Item(db,tx,receipt,instrument);
        CheckRevision(row,revision);
        var assessment=Convert.ToString(Scalar(db,tx,"SELECT "+CckMc.InstrumentStatus.ReviewSql(db,tx)+" FROM instrument i WHERE i.id=$i",("$i",instrument)));
        if(assessment!="approved"&&(!acknowledge||string.IsNullOrWhiteSpace(note)))
            throw new InvalidDataException("Meradlo nemá manuálne schválenie. Potvrďte výdaj s upozornením NEPOUŽÍVAŤ a uveďte dôvod, alebo požiadajte administrátora o posúdenie.");
        var delta=NextDelta(db,tx,receipt,row) with{Release=new(date,issued,returned,note,acknowledge,Str(row,"metrological_state"))};
        ApplyReceipt(db,tx,delta);
        tx.Commit();
    }
    static void StoreReleaseReceipt(SqliteConnection db,SqliteTransaction tx,ReceiptDelta delta,long receipt,long instrument,long revision,DateOnly date,string issued,string returned,string note,bool acknowledge)
    {
        Required(issued,"Vydal");Required(returned,"Prevzal späť");
        var row=Item(db,tx,receipt,instrument);CheckRevision(row,revision);
        if(Str(row,"state")!="ready")throw new InvalidOperationException("Najprv nastavte stav Pripravené na výdaj.");
        if(date>DateOnly.FromDateTime(DateTime.Today)||string.CompareOrdinal(Day(date),Str(row,"received_on"))<0)throw new InvalidDataException("Neplatný dátum výdaja.");
        long? cal=row.IsNull("calibration_id")?null:Long(row,"calibration_id");ValidateCalibration(db,tx,row,cal);
        if(cal.HasValue&&string.CompareOrdinal(Day(date),Convert.ToString(Scalar(db,tx,"SELECT calibration_date FROM calibration WHERE id=$c",("$c",cal)),CultureInfo.InvariantCulture))<0)throw new InvalidDataException("Výdaj nesmie predchádzať kalibrácii.");
        string state=Str(row,"metrological_state");
        var due=DateOnly.TryParseExact(Str(row,"last_calibration"),"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var last)&&int.TryParse(Str(row,"interval_months"),out var months)&&months>0&&months<=1200?CckMc.Program.NextCalibration(last,months):null;
        bool risk=state!="valid"||due==null||due.Value<date;
        if(risk&&(!acknowledge||string.IsNullOrWhiteSpace(note)))throw new InvalidDataException("Potvrďte obmedzenie / NEPOUŽÍVAŤ a uveďte dôvod výdaja.");
        Exec(db,tx,"UPDATE receipt_work SET state='released',revision=revision+1,released_on=$d,released_by=$b,returned_to=$to,release_state=$s,release_note=$n WHERE receipt_id=$r AND instrument_id=$i",("$d",Day(date)),("$b",issued),("$to",returned),("$s",state),("$n",note),("$r",receipt),("$i",instrument));
        Event(db,tx,receipt,instrument,"ready","released",note,delta);
        UpdateReceiptHeader(db,tx,receipt);
        Audit(db,tx,"receipt",Str(row,"receipt_number"),"release",Snapshot(row),new{instrument,date,issued,returned,note,state,acknowledge,cal});
    }
    internal static void VerifyReceipts()
    {
        var dir=Path.Combine(Path.GetTempPath(),"cckmc-receipts-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
        try{
            var path=Path.Combine(dir,"test.db");
            var a=new InstrumentInput("R-1","Test","Maker","","","Demo","0–10","Test","Demo","Test","active","internal","","",12,null,null);
            AddInstrument(path,a);AddInstrument(path,a with{Asset="R-2"});
            var today=DateOnly.FromDateTime(DateTime.Today);
            var input=new ReceiptInput(["R-1","R-2"],today,"Demo","Demo","Interná kalibrácia","Bez zjavného poškodenia","","");
            VerifyReceiptExchange(dir,a,input);
            AddReceipt(path,input);
            string Effective(){using var db=Open(path);return Convert.ToString(Scalar(db,null!,"SELECT "+CckMc.InstrumentStatus.EffectiveSql(db)+" FROM instrument i WHERE asset_id='R-1'"))??"";}
            if(Effective()!="in_calibration")throw new Exception("Open receipt missing effective status.");
            bool Rejected(Action action){try{action();return false;}catch(InvalidOperationException){return true;}catch(InvalidDataException){return true;}}
            if(!Rejected(()=>AddReceipt(path,input)))throw new Exception("Duplicate open receipt accepted.");
            long rid,iid;
            using(var db=Open(path))using(var tx=db.BeginTransaction()){rid=Convert.ToInt64(Scalar(db,tx,"SELECT id FROM receipt"));iid=Convert.ToInt64(Scalar(db,tx,"SELECT id FROM instrument WHERE asset_id='R-1'"));tx.Commit();}
            if(!Rejected(()=>ReleaseReceipt(path,rid,iid,0,today,"A","B","",false)))throw new Exception("Premature release accepted.");
            TransitionReceipt(path,rid,iid,0,"internal","Test",null);
            if(!Rejected(()=>TransitionReceipt(path,rid,iid,1,"ready","Test",null)))throw new Exception("Missing calibration accepted.");
            AddCalibration(path,new("R-1",today,"Demo","internal","Nevyhovuje","CERT"));
            if(Effective()!="in_calibration")throw new Exception("Open receipt lost effective status after calibration.");
            long cal;using(var db=Open(path))using(var tx=db.BeginTransaction()){cal=Convert.ToInt64(Scalar(db,tx,"SELECT id FROM calibration"));tx.Commit();}
            TransitionReceipt(path,rid,iid,1,"ready","Test",cal);
            if(!Rejected(()=>ReleaseReceipt(path,rid,iid,2,today,"A","B","",false)))throw new Exception("Unsafe release accepted.");
            ReleaseReceipt(path,rid,iid,2,today,"A","B","NEPOUŽÍVAŤ",true);
            if(Effective()!="failed")throw new Exception("Release did not restore actual calibration status.");
            if(!Rejected(()=>ReleaseReceipt(path,rid,iid,3,today,"A","B","Test",true)))throw new Exception("Duplicate release accepted.");
            using(var db=Open(path))using(var tx=db.BeginTransaction()){
                if(Convert.ToString(Scalar(db,tx,"SELECT workflow_state FROM receipt"))!="Čiastočne vydané"||Convert.ToString(Scalar(db,tx,"SELECT metrological_state FROM instrument WHERE asset_id='R-1'"))!="failed")throw new Exception("Partial release or metrology regression.");
                tx.Commit();
            }
            long second;using(var db=Open(path))using(var tx=db.BeginTransaction()){second=Convert.ToInt64(Scalar(db,tx,"SELECT id FROM instrument WHERE asset_id='R-2'"));tx.Commit();}
            TransitionReceipt(path,rid,second,0,"internal","Kontrola",null);
            AddCalibration(path,new("R-2",today,"Demo","internal","Vyhovuje","CERT-R2"));
            long secondCal;using(var db=Open(path))using(var tx=db.BeginTransaction()){secondCal=Convert.ToInt64(Scalar(db,tx,"SELECT id FROM calibration WHERE instrument_id=$i",("$i",second)));tx.Commit();}
            TransitionReceipt(path,rid,second,1,"ready","Kontrola",secondCal);
            if(!Rejected(()=>ReleaseReceipt(path,rid,second,2,today,"A","B","",false)))throw new Exception("Unreviewed instrument released as approved.");
            SaveManualReview(path,"R-2",GetFullProfile(path,"R-2"),null,"approved","Kontrola laboratóriom");
            ReleaseReceipt(path,rid,second,2,today,"A","B","",false);
        }finally{Directory.Delete(dir,true);}
    }
}
