using Microsoft.Data.Sqlite;
namespace CckMc;
public static class InstrumentStatus
{
    static bool HasTable(SqliteConnection db,SqliteTransaction? tx,string name)
    {
        using var c=db.CreateCommand();c.Transaction=tx;c.CommandText="SELECT count(*) FROM sqlite_master WHERE type='table' AND name=$n";c.Parameters.AddWithValue("$n",name);
        return Convert.ToInt64(c.ExecuteScalar())!=0;
    }
    // A calibration is technical evidence, never automatic approval to use the instrument.
    public static string ReviewSql(SqliteConnection db,SqliteTransaction? tx=null)
    {
        if(!HasTable(db,tx,"dev_changes"))
            return "CASE WHEN i.metrological_state IN ('retired','failed','invalid') THEN i.metrological_state ELSE 'unreviewed' END";
        string Value(string key)=>"(SELECT json_extract(CAST(dc.payload AS TEXT),'$.Review."+key+"') FROM dev_changes dc WHERE dc.asset=i.asset_id AND json_valid(CAST(dc.payload AS TEXT)) AND json_type(CAST(dc.payload AS TEXT),'$.Review')='object' ORDER BY dc.rowid DESC LIMIT 1)";
        var state=Value("State");
        return "CASE WHEN i.metrological_state='retired' THEN 'retired' WHEN "+state+"='prohibited' THEN 'prohibited' "+
            "WHEN i.metrological_state IN ('failed','invalid') THEN i.metrological_state WHEN "+state+"='restricted' THEN 'restricted' "+
            "WHEN "+state+"='approved' AND i.metrological_state NOT IN ('restricted','in_calibration') AND "+
            Value("LastCalibration")+"=coalesce(i.last_calibration,'') AND "+Value("Certificate")+"=coalesce(i.certificate_number,'') AND "+
            Value("TechnicalState")+"=i.metrological_state AND "+Value("SourceResult")+"=coalesce(i.source_result,'') THEN 'approved' ELSE 'unreviewed' END";
    }
    public static string EffectiveSql(SqliteConnection db,SqliteTransaction? tx=null)
    {
        var review=ReviewSql(db,tx);
        var open=HasTable(db,tx,"receipt_work")?"EXISTS(SELECT 1 FROM receipt_work w WHERE w.instrument_id=i.id AND w.state NOT IN ('released','cancelled'))":
            "EXISTS(SELECT 1 FROM receipt_instrument ri JOIN receipt r ON r.id=ri.receipt_id WHERE ri.instrument_id=i.id AND coalesce(trim(r.released_on),'')='' AND coalesce(r.workflow_state,'') NOT IN ('Vydané','Stornované'))";
        return "CASE WHEN ("+review+") IN ('retired','prohibited') THEN ("+review+") WHEN "+open+" THEN 'in_calibration' ELSE ("+review+") END";
    }
}
