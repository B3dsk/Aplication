using Microsoft.Data.Sqlite;
namespace CckMc.Desktop;
internal static class ExternalCalibrationStore
{
    internal static void Ensure(SqliteConnection db)
    {
        using var cmd=db.CreateCommand();
        cmd.CommandText="""
        CREATE TABLE IF NOT EXISTS external_calibration_shipment(
          id INTEGER PRIMARY KEY AUTOINCREMENT, laboratory TEXT NOT NULL,
          order_number TEXT NOT NULL, planned_return TEXT NOT NULL,
          created_at TEXT NOT NULL, created_by TEXT NOT NULL, note TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS external_calibration_item(
          shipment_id INTEGER NOT NULL REFERENCES external_calibration_shipment(id),
          asset_id TEXT NOT NULL, name TEXT NOT NULL, serial TEXT NOT NULL,
          status TEXT NOT NULL CHECK(status IN ('prepared','sent','laboratory','returned','closed','cancelled')),
          PRIMARY KEY(shipment_id,asset_id));
        CREATE UNIQUE INDEX IF NOT EXISTS external_calibration_active_asset
          ON external_calibration_item(asset_id) WHERE status NOT IN ('closed','cancelled');
        CREATE TABLE IF NOT EXISTS external_calibration_event(
          id INTEGER PRIMARY KEY, shipment_id INTEGER NOT NULL, asset_id TEXT NOT NULL,
          status TEXT NOT NULL, actor TEXT NOT NULL, occurred_at TEXT NOT NULL);
        """;
        cmd.ExecuteNonQuery();
    }
    internal static long Create(SqliteConnection db,string laboratory,string order,string due,string note,string actor,IEnumerable<string> assets)
    {
        if(string.IsNullOrWhiteSpace(laboratory))throw new ArgumentException("Laboratory required.");
        var ids=assets.Distinct(StringComparer.Ordinal).ToArray();
        if(ids.Length==0)throw new ArgumentException("Select instruments.");
        Ensure(db);
        using var tx=db.BeginTransaction();
        long id;
        using(var cmd=db.CreateCommand()){
            cmd.Transaction=tx;
            cmd.CommandText="INSERT INTO external_calibration_shipment(laboratory,order_number,planned_return,created_at,created_by,note) VALUES($lab,$order,$due,$now,$actor,$note) RETURNING id";
            cmd.Parameters.AddWithValue("$lab",laboratory.Trim());cmd.Parameters.AddWithValue("$order",order);
            cmd.Parameters.AddWithValue("$due",due);cmd.Parameters.AddWithValue("$now",DateTime.UtcNow.ToString("O"));
            cmd.Parameters.AddWithValue("$actor",actor);cmd.Parameters.AddWithValue("$note",note);
            id=Convert.ToInt64(cmd.ExecuteScalar());
        }
        foreach(var asset in ids){
            using var cmd=db.CreateCommand();cmd.Transaction=tx;
            cmd.CommandText="INSERT INTO external_calibration_item(shipment_id,asset_id,name,serial,status) SELECT $id,asset_id,name,coalesce(serial,''),'prepared' FROM instrument WHERE asset_id=$asset AND coalesce(metrological_state,'')!='retired'";
            cmd.Parameters.AddWithValue("$id",id);cmd.Parameters.AddWithValue("$asset",asset);
            if(cmd.ExecuteNonQuery()!=1)throw new InvalidOperationException("Instrument unavailable: "+asset);
            Event(db,tx,id,asset,"prepared",actor);
        }
        tx.Commit();return id;
    }
    static void Event(SqliteConnection db,SqliteTransaction tx,long id,string asset,string status,string actor)
    {
        using var cmd=db.CreateCommand();cmd.Transaction=tx;
        cmd.CommandText="INSERT INTO external_calibration_event(shipment_id,asset_id,status,actor,occurred_at) VALUES($id,$asset,$status,$actor,$now)";
        cmd.Parameters.AddWithValue("$id",id);cmd.Parameters.AddWithValue("$asset",asset);
        cmd.Parameters.AddWithValue("$status",status);cmd.Parameters.AddWithValue("$actor",actor);
        cmd.Parameters.AddWithValue("$now",DateTime.UtcNow.ToString("O"));cmd.ExecuteNonQuery();
    }
    internal static void Transition(SqliteConnection db,long id,string asset,string from,string to,string actor)
    {
        if((from,to) is not (("prepared","sent") or ("prepared","cancelled") or ("sent","laboratory") or ("sent","returned") or ("laboratory","returned") or ("returned","closed")))throw new InvalidOperationException("Invalid shipment transition.");
        using var tx=db.BeginTransaction();using var cmd=db.CreateCommand();cmd.Transaction=tx;
        cmd.CommandText="UPDATE external_calibration_item SET status=$to WHERE shipment_id=$id AND asset_id=$asset AND status=$from";
        cmd.Parameters.AddWithValue("$to",to);cmd.Parameters.AddWithValue("$id",id);
        cmd.Parameters.AddWithValue("$asset",asset);cmd.Parameters.AddWithValue("$from",from);
        if(cmd.ExecuteNonQuery()!=1)throw new InvalidOperationException("Shipment state changed.");
        Event(db,tx,id,asset,to,actor);tx.Commit();
    }
}
