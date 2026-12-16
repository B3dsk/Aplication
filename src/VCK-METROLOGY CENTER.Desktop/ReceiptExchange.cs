using Microsoft.Data.Sqlite;
using System.Data;
using System.Text.Json;

namespace CckMc.Desktop;
internal static partial class LocalRecords
{
    sealed record CalibrationRef(string Date,string Number,string Performer,string Result);
    sealed record MoveItem(string State,string Reason,CalibrationRef? Calibration);
    sealed record ChangeHeader(string Handed,string Received,string Condition,string Damage,string Notes,string Reason);
    sealed record IssueItem(DateOnly Date,string Issued,string Returned,string Note,bool Acknowledge,string State);
    sealed record ReceiptDelta(string Number,string Before,long Step,string Actor,DateTimeOffset At,
        ReceiptInput? Create=null,Identity[]? Assets=null,string? Asset=null,long Revision=0,
        MoveItem? Transition=null,ChangeHeader? Header=null,IssueItem? Release=null);

    static CalibrationRef? CalibrationKey(SqliteConnection db,SqliteTransaction tx,long instrument,long? calibration)
    {
        if(calibration==null)return null;
        using var c=Cmd(db,tx,"SELECT calibration_date,coalesce(certificate_number,''),coalesce(performer,''),coalesce(result,'') FROM calibration WHERE id=$c AND instrument_id=$i",
            ("$c",calibration),("$i",instrument));
        using var r=c.ExecuteReader();
        if(!r.Read())throw new InvalidDataException("Kalibrácia nepatrí k meradlu.");
        return new(r.GetString(0),r.GetString(1),r.GetString(2),r.GetString(3));
    }

    static long? LocalCalibration(SqliteConnection db,SqliteTransaction tx,long instrument,CalibrationRef? key)
    {
        if(key==null)return null;
        using var c=Cmd(db,tx,"""
            SELECT id FROM calibration WHERE instrument_id=$i AND calibration_date=$d
            AND coalesce(certificate_number,'')=$n AND coalesce(performer,'')=$p AND coalesce(result,'')=$v LIMIT 2
            """,("$i",instrument),("$d",key.Date),("$n",key.Number),("$p",key.Performer),("$v",key.Result));
        using var r=c.ExecuteReader();
        if(!r.Read())throw new InvalidOperationException("Čaká na kalibráciu.");
        long id=r.GetInt64(0);
        if(r.Read())throw new InvalidOperationException("Nejednoznačná kalibrácia.");
        return id;
    }

    // Portable fingerprint includes the whole intake, never workstation-specific primary keys.
    // Two copies of a pre-journal receipt can continue from their identical original state.
    static (string Hash,long Step) ReceiptBase(SqliteConnection db,SqliteTransaction tx,long id)
    {
        using var cmd=Cmd(db,tx,"""
            SELECT r.receipt_number,r.received_on,d.name AS department,r.handed_by,r.received_by,
              r.quantity,r.requested_action,r.intake_condition,r.damage_notes,r.notes,
              i.asset_id,i.serial,w.revision,w.state,w.released_on,w.released_by,w.returned_to,
              w.release_state,w.release_note,c.calibration_date,c.certificate_number,c.performer,c.result
            FROM receipt r JOIN department d ON d.id=r.department_id
            JOIN receipt_work w ON w.receipt_id=r.id JOIN instrument i ON i.id=w.instrument_id
            LEFT JOIN calibration c ON c.id=w.calibration_id
            WHERE r.id=$r ORDER BY i.asset_id
            """,("$r",id));
        var data=new List<object[]>();
        long step=1;
        using(var reader=cmd.ExecuteReader()){
            while(reader.Read()){
                var values=new object[reader.FieldCount];
                reader.GetValues(values);
                for(int i=0;i<values.Length;i++)if(values[i] is DBNull)values[i]=null!;
                data.Add(values);
                step+=reader.GetInt64(reader.GetOrdinal("revision"));
            }
        }
        if(data.Count==0)throw new InvalidOperationException("Chýba príjem.");
        var parent=Scalar(db,tx,"SELECT digest FROM dev_receipt_changes WHERE number=$n ORDER BY rowid DESC LIMIT 1",
            ("$n",data[0][0])) as string;
        return (Digest(JsonSerializer.SerializeToUtf8Bytes(new{parent,data})),step);
    }
    static ReceiptDelta NextDelta(SqliteConnection db,SqliteTransaction tx,long receipt,DataRow row)
    {
        var (hash,step)=ReceiptBase(db,tx,receipt);
        return new(Str(row,"receipt_number"),hash,step,SessionActor,DateTimeOffset.UtcNow,
            Asset:Str(row,"asset_id"),Revision:Long(row,"revision"));
    }

    const int ReceiptLimit=1024*1024;
    static void ApplyReceipt(SqliteConnection db,SqliteTransaction tx,ReceiptDelta delta,byte[]? received=null)
    {
        if(new object?[]{delta.Create,delta.Transition,delta.Header,delta.Release}.Count(x=>x!=null)!=1)
            throw new InvalidDataException("Neplatná operácia príjmu.");
        Required(delta.Number,"Číslo príjmu");Required(delta.Actor,"Používateľ");
        var id=Scalar(db,tx,"SELECT id FROM receipt WHERE receipt_number=$n",("$n",delta.Number));
        if(delta.Create is {} input){
            if(id!=null||delta.Before!=""||delta.Step!=0)throw new InvalidOperationException("Kolízia čísla príjmu.");
            InsertReceipt(db,tx,delta,input);
        }else{
            if(id is not long receipt||ReceiptBase(db,tx,receipt)!=(delta.Before,delta.Step))
                throw new InvalidOperationException("Iná alebo chýbajúca verzia príjmu.");
            if(Scalar(db,tx,"SELECT id FROM instrument WHERE asset_id=$a",("$a",delta.Asset)) is not long instrument)
                throw new InvalidOperationException("Chýba meradlo.");
            if(delta.Transition is {} t)
                StoreTransitionReceipt(db,tx,delta,receipt,instrument,delta.Revision,t.State,t.Reason,LocalCalibration(db,tx,instrument,t.Calibration));
            else if(delta.Header is {} h)
                StoreEditReceipt(db,tx,delta,receipt,instrument,delta.Revision,h.Handed,h.Received,h.Condition,h.Damage,h.Notes,h.Reason);
            else if(delta.Release is {} issue){
                if(Str(Item(db,tx,receipt,instrument),"metrological_state")!=issue.State)
                    throw new InvalidOperationException("Nezhoduje sa stav meradla pri výdaji.");
                StoreReleaseReceipt(db,tx,delta,receipt,instrument,delta.Revision,issue.Date,issue.Issued,issue.Returned,issue.Note,issue.Acknowledge);
            }
        }
        var bytes=received??JsonSerializer.SerializeToUtf8Bytes(delta);
        if(bytes.Length>ReceiptLimit)throw new InvalidDataException("Príjem je príliš veľký.");
        var hash=Digest(bytes);
        Exec(db,tx,"INSERT INTO dev_receipt_changes(digest,number,outgoing,payload) VALUES($h,$n,$out,$data)",
            ("$h",hash),("$n",delta.Number),("$out",received==null),("$data",bytes));
        if(received!=null)Audit(db,tx,"receipt",delta.Number,"sync-receipt",null,new{hash,delta.Actor,delta.At});
    }

    internal static ExchangeResult SyncReceipts(string path,string shared,string role,ISet<string> affected)
    {
        if(role is not ("admin" or "workshop"))return default;
        EnsureReceipts(path);
        var folder=Path.Combine(shared,"Sync","Receipts-v1");
        Directory.CreateDirectory(folder);
        using var db=Open(path);
        int imported=0,conflicts=0,errors=0;
        var deleted=DeletedAssets(db);
        var seen=new HashSet<string>();
        var outgoing=new List<(string Hash,byte[] Bytes)>();
        using(var c=Cmd(db,null,"SELECT digest,outgoing,payload FROM dev_receipt_changes"))
        using(var r=c.ExecuteReader()){
            while(r.Read()){
                var hash=r.GetString(0);seen.Add(hash);
                if(r.GetBoolean(1))outgoing.Add((hash,(byte[])r.GetValue(2)));
            }
        }
        foreach(var (hash,data) in outgoing){
            try{
                if(Digest(data)!=hash)throw new InvalidDataException();
                PublishBytes(Path.Combine(folder,hash+".json"),data);
            }catch(Exception){errors++;}
        }
        var pending=new List<(ReceiptDelta Delta,byte[] Bytes)>();
        foreach(var file in Directory.EnumerateFiles(folder,"*.json")){
            var hash=Path.GetFileNameWithoutExtension(file);
            if(seen.Contains(hash))continue;
            try{
                var data=Verified(file,hash,ReceiptLimit);
                var delta=JsonSerializer.Deserialize<ReceiptDelta>(data)??throw new InvalidDataException();
                Required(delta.Number,"Číslo príjmu");
                if(delta.Asset is {} asset && deleted.Contains(Key(asset)) ||
                   delta.Create?.Assets.Any(a=>deleted.Contains(Key(a)))==true)continue;
                pending.Add((delta,data));
            }catch(Exception){errors++;}
        }
        // Never pick a winner by file order when two stations changed the same base.
        var forks=pending.GroupBy(x=>(x.Delta.Number,x.Delta.Before)).Where(g=>g.Count()>1).Select(g=>g.Key).ToHashSet();
        foreach(var (delta,bytes) in pending.OrderBy(x=>x.Delta.Step).ThenBy(x=>x.Delta.At)){
            try{
                if(forks.Contains((delta.Number,delta.Before)))throw new InvalidOperationException();
                using var tx=db.BeginTransaction();
                ApplyReceipt(db,tx,delta,bytes);
                tx.Commit();imported++;
            }catch(InvalidOperationException){conflicts++;affected.Add(delta.Number);}
            catch(Exception){errors++;affected.Add(delta.Number);}
        }
        return new(imported,conflicts,errors);
    }
}
