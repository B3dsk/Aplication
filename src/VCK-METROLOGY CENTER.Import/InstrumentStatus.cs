using Microsoft.Data.Sqlite;
namespace CckMc;
public static class InstrumentStatus
{
    static bool HasTable(SqliteConnection db,SqliteTransaction? tx,string name)
    {
        using var c=db.CreateCommand();c.Transaction=tx;c.CommandText="SELECT count(*) FROM sqlite_master WHERE type='table' AND name=$n";c.Parameters.AddWithValue("$n",name);
        return Convert.ToInt64(c.ExecuteScalar())!=0;
    }
    // Evidence identity is independent of date validity and uses stable contents, not local numeric IDs.
    public static string EvidenceSql(SqliteConnection db,SqliteTransaction? tx=null)
    {
        var c="coalesce((SELECT group_concat(v,'|') FROM (SELECT json_array(calibration_date,coalesce(performer,''),coalesce(result,''),coalesce(certificate_number,''),source) AS v FROM calibration WHERE instrument_id=i.id ORDER BY v)),'')";
        var a=HasTable(db,tx,"local_attachment")?"coalesce((SELECT group_concat(sha256,'|') FROM (SELECT sha256 FROM local_attachment WHERE instrument_id=i.id AND kind='certificate' ORDER BY sha256)),'')":"''";
        var r=HasTable(db,tx,"revoked_attachment")?"coalesce((SELECT group_concat(hash,'|') FROM (SELECT hash FROM revoked_attachment WHERE asset=i.asset_id ORDER BY hash)),'')":"''";
        return "("+c+"||'#'||"+a+"||'#'||"+r+")";
    }
    public static string ReviewSql(SqliteConnection db,SqliteTransaction? tx=null)
    {
        if(!HasTable(db,tx,"dev_changes"))return "'unreviewed'";
        string Value(string key)=>"(SELECT json_extract(CAST(dc.payload AS TEXT),'$.Review."+key+"') FROM dev_changes dc WHERE dc.asset=i.asset_id AND json_valid(CAST(dc.payload AS TEXT)) AND json_type(CAST(dc.payload AS TEXT),'$.Review')='object' ORDER BY dc.rowid DESC LIMIT 1)";
        var state=Value("State");
        return "CASE WHEN "+Value("Evidence")+"="+EvidenceSql(db,tx)+" AND "+state+" IN ('approved','prohibited','restricted','unreviewed') THEN "+state+" ELSE 'unreviewed' END";
    }
    public static string EffectiveSql(SqliteConnection db,SqliteTransaction? tx=null)
    {
        var review=ReviewSql(db,tx);
        var open=HasTable(db,tx,"receipt_work")?"EXISTS(SELECT 1 FROM receipt_work w WHERE w.instrument_id=i.id AND w.state NOT IN ('released','cancelled'))":
            "EXISTS(SELECT 1 FROM receipt_instrument ri JOIN receipt r ON r.id=ri.receipt_id WHERE ri.instrument_id=i.id AND coalesce(trim(r.released_on),'')='' AND coalesce(r.workflow_state,'') NOT IN ('Vydané','Stornované'))";
        return "CASE WHEN "+open+" THEN 'workshop' ELSE ("+review+") END";
    }
}
