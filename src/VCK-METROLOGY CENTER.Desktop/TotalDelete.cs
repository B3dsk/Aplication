using Microsoft.Data.Sqlite;
namespace CckMc.Desktop;

internal static partial class LocalRecords
{
    static HashSet<string> DeletedAssets(SqliteConnection db)
    {
        var deleted=new HashSet<string>();
        using(var cmd=Cmd(db,null,"SELECT entity_key FROM audit_log WHERE entity_type='instrument' AND action='total-delete'"))
        using(var rows=cmd.ExecuteReader())while(rows.Read())deleted.Add(rows.GetString(0));
        return deleted;
    }

    internal sealed record DeleteTarget(long Id,string Asset,string Name,string Serial,string Department)
    {
        public override string ToString()=>$"{Asset}   |   {Name}   |   {Serial}   |   {Department}";
    }

    internal static DeleteTarget[] DeleteCandidates(string path)
    {
        using var db=Open(path);
        using var cmd=Cmd(db,null,"""
            SELECT i.id,i.asset_id,i.name,coalesce(i.serial,''),d.name
            FROM instrument i JOIN department d ON d.id=i.department_id ORDER BY i.asset_id
            """);
        using var rows=cmd.ExecuteReader();
        var result=new List<DeleteTarget>();
        while(rows.Read())result.Add(new(rows.GetInt64(0),rows.GetString(1),rows.GetString(2),rows.GetString(3),rows.GetString(4)));
        return result.ToArray();
    }

    internal static void TotalDelete(string path,AccountStore accounts,string password,DeleteTarget[] selected,CentralAccounts? central=null,AccountStore.FolderAccounts? directory=null)
    {
        var actor=SessionActor;
        if((directory!=null?directory.Login(actor,password,true):central==null?accounts.Authenticate(actor,password):central.Confirm(actor,password)) is not {Active:true,Role:"admin"})
            throw new UnauthorizedAccessException("Vyžaduje sa platné heslo aktívneho administrátora.");
        if(selected.Length==0)throw new InvalidOperationException("Vyberte meradlá.");
        EnsureReceipts(path);
        using var db=Open(path);
        ExternalCalibrationStore.Ensure(db);
        using var tx=db.BeginTransaction();
        Exec(db,tx,"CREATE TEMP TABLE chosen(id INTEGER PRIMARY KEY,asset TEXT UNIQUE NOT NULL)");
        foreach(var item in selected){
            using var insert=Cmd(db,tx,"""
                INSERT INTO chosen SELECT i.id,i.asset_id FROM instrument i JOIN department d ON d.id=i.department_id
                WHERE i.id=$id AND i.asset_id=$a AND i.name=$n AND coalesce(i.serial,'')=$s AND d.name=$d
                """,("$id",item.Id),("$a",item.Asset),("$n",item.Name),("$s",item.Serial),("$d",item.Department));
            if(insert.ExecuteNonQuery()!=1)throw new InvalidOperationException("Výber sa zmenil. Zopakujte výber meradiel.");
        }

        // Only this write transaction may remove events belonging to the confirmed selection.
        // Restore the append-only guard before committing. SQLite rolls DDL back on failure.
        Exec(db,tx,"""
            CREATE TEMP TABLE touched AS SELECT DISTINCT receipt_id FROM receipt_instrument
              WHERE instrument_id IN (SELECT id FROM chosen);
            CREATE TEMP TABLE shipments AS SELECT DISTINCT shipment_id FROM external_calibration_item
              WHERE asset_id IN (SELECT asset FROM chosen);
            DROP TRIGGER receipt_event_no_delete;
            DELETE FROM receipt_work_event WHERE instrument_id IN (SELECT id FROM chosen);
            CREATE TRIGGER receipt_event_no_delete BEFORE DELETE ON receipt_work_event
              BEGIN SELECT RAISE(ABORT,'History is append-only'); END;
            DELETE FROM receipt_work WHERE instrument_id IN (SELECT id FROM chosen);
            DELETE FROM receipt_instrument WHERE instrument_id IN (SELECT id FROM chosen);
            UPDATE dev_receipt_changes SET outgoing=0 WHERE number IN
              (SELECT receipt_number FROM receipt WHERE id IN (SELECT receipt_id FROM touched));
            DELETE FROM dev_receipt_changes WHERE number IN
              (SELECT receipt_number FROM receipt WHERE id IN (SELECT receipt_id FROM touched)
               AND NOT EXISTS (SELECT 1 FROM receipt_instrument WHERE receipt_id=receipt.id));
            DELETE FROM receipt WHERE id IN (SELECT receipt_id FROM touched)
              AND NOT EXISTS (SELECT 1 FROM receipt_instrument WHERE receipt_id=receipt.id);
            DELETE FROM external_calibration_event WHERE asset_id IN (SELECT asset FROM chosen);
            DELETE FROM external_calibration_item WHERE asset_id IN (SELECT asset FROM chosen);
            DELETE FROM external_calibration_shipment WHERE id IN (SELECT shipment_id FROM shipments)
              AND NOT EXISTS (SELECT 1 FROM external_calibration_item WHERE shipment_id=external_calibration_shipment.id);
            DELETE FROM local_attachment WHERE instrument_id IN (SELECT id FROM chosen);
            DELETE FROM calibration WHERE instrument_id IN (SELECT id FROM chosen);
            DELETE FROM revoked_attachment WHERE asset IN (SELECT asset FROM chosen);
            DELETE FROM archived_attachment WHERE asset IN (SELECT asset FROM chosen);
            DELETE FROM dev_changes WHERE asset IN (SELECT asset FROM chosen);
            DELETE FROM instrument WHERE id IN (SELECT id FROM chosen);
            """);
        using var remaining=ReceiptQuery(db,tx,"SELECT id FROM receipt WHERE id IN (SELECT receipt_id FROM touched)");
        foreach(System.Data.DataRow row in remaining.Rows){
            long id=Long(row,"id");
            Exec(db,tx,"""
                UPDATE receipt SET (quantity,instrument_name,manufacturer_type)=(
                  SELECT count(*),group_concat(DISTINCT name),group_concat(DISTINCT trim(manufacturer||' '||coalesce(model,'')))
                  FROM instrument JOIN receipt_instrument ON instrument_id=instrument.id WHERE receipt_id=$r)
                WHERE id=$r
                """,("$r",id));
            UpdateReceiptHeader(db,tx,id);
        }
        foreach(var item in selected)
            Audit(db,tx,"instrument",Key(item.Asset),"total-delete",null,new{item.Id,actor});
        tx.Commit();
    }
}
