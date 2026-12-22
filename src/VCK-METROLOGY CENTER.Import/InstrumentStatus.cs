using Microsoft.Data.Sqlite;
namespace CckMc;
public static class InstrumentStatus
{
    // Keep the evaluated calibration result separate from the operational status.
    public static string EffectiveSql(SqliteConnection db,SqliteTransaction? tx=null)
    {
        using var c=db.CreateCommand();c.Transaction=tx;
        c.CommandText="SELECT count(*) FROM sqlite_master WHERE type='table' AND name='receipt_work'";
        var hasWork=Convert.ToInt64(c.ExecuteScalar())!=0;
        var open=hasWork?"EXISTS(SELECT 1 FROM receipt_work w WHERE w.instrument_id=i.id AND w.state NOT IN ('released','cancelled'))":
            "EXISTS(SELECT 1 FROM receipt_instrument ri JOIN receipt r ON r.id=ri.receipt_id WHERE ri.instrument_id=i.id AND coalesce(trim(r.released_on),'')='' AND coalesce(r.workflow_state,'') NOT IN ('Vydané','Stornované'))";
        return "CASE WHEN i.metrological_state='retired' THEN 'retired' WHEN "+open+" THEN 'in_calibration' ELSE i.metrological_state END";
    }
}
