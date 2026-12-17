using Microsoft.Data.Sqlite;
namespace CckMc.Desktop;
internal sealed partial class MainWindow
{
    sealed record OverviewData(Dictionary<string,string> Assets,HashSet<string> Certificates,string? Fingerprint=null);
    static OverviewData ReadOverview(string path)
    {
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=path,Mode=SqliteOpenMode.ReadOnly,Pooling=false}.ToString());
        db.Open();
        using var tx=db.BeginTransaction(deferred:true);
        using var c=db.CreateCommand();c.Transaction=tx;
        var assets=new Dictionary<string,string>(StringComparer.Ordinal);
        c.CommandText="SELECT asset_id,metrological_state,coalesce(last_calibration,''),coalesce(CAST(interval_months AS TEXT),'') FROM instrument WHERE metrological_state<>'retired'";
        using(var r=c.ExecuteReader())while(r.Read())assets.Add(r.GetString(0),System.Text.Json.JsonSerializer.Serialize(new[]{r.GetString(1),r.GetString(2),r.GetString(3)}));
        var certs=new HashSet<string>(StringComparer.Ordinal);
        c.CommandText="SELECT count(*) FROM sqlite_master WHERE type='table' AND name='local_attachment'";
        if(Convert.ToInt32(c.ExecuteScalar())>0){
            c.CommandText="SELECT i.asset_id,a.sha256 FROM local_attachment a JOIN instrument i ON i.id=a.instrument_id WHERE a.kind='certificate'";
            using var r=c.ExecuteReader();
            while(r.Read())certs.Add(System.Text.Json.JsonSerializer.Serialize(new[]{r.GetString(0),r.GetString(1)}));
        }
        var fingerprint=OverviewFingerprint(db,tx);
        tx.Commit();return new(assets,certs,fingerprint);
    }
    // Deterministic logical data fingerprint: no PC-specific SQLite primary keys or timestamps.
    static string OverviewFingerprint(SqliteConnection db,SqliteTransaction tx)
    {
        using var hash=System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        void Append(string text)=>hash.AppendData(System.Text.Encoding.UTF8.GetBytes(text+"\n"));
        void Rows(string name,string sql){
            Append(name);
            using var c=db.CreateCommand();c.Transaction=tx;c.CommandText=sql;
            using var r=c.ExecuteReader();
            while(r.Read()){
                var fields=Enumerable.Range(0,r.FieldCount).Select(i=>r.IsDBNull(i)?null:Convert.ToString(r.GetValue(i),System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                Append(System.Text.Json.JsonSerializer.Serialize(fields));
            }
        }
        bool Exists(string table){using var c=db.CreateCommand();c.Transaction=tx;c.CommandText="SELECT count(*) FROM sqlite_master WHERE type='table' AND name=$n";c.Parameters.AddWithValue("$n",table);return Convert.ToInt32(c.ExecuteScalar())>0;}
        Rows("instruments","SELECT i.asset_id,d.name,i.serial,i.name,i.manufacturer,i.model,i.measurement_range,i.purpose,i.responsible_person,i.category,i.usage_state,i.calibration_mode,i.last_calibration,i.interval_months,i.operational_check_months,i.intermediate_check_months,i.metrological_state,i.source_result,i.certificate_number,i.label_present,i.label_type,i.notes,i.line,i.station,i.tool_id,i.needs_review FROM instrument i JOIN department d ON d.id=i.department_id ORDER BY i.asset_id");
        Rows("calibration","SELECT i.asset_id,c.calibration_date,c.performer,c.result,c.certificate_number,c.source FROM calibration c JOIN instrument i ON i.id=c.instrument_id ORDER BY 1,2,3,4,5,6");
        if(Exists("local_attachment"))
            Rows("attachments","SELECT i.asset_id,a.sha256,a.kind,a.filename,a.description,c.calibration_date,c.certificate_number FROM local_attachment a JOIN instrument i ON i.id=a.instrument_id LEFT JOIN calibration c ON c.id=a.calibration_id ORDER BY 1,2,3,4,5,6,7");
        else Append("attachments");
        Rows("receipts","SELECT r.receipt_number,d.name,r.received_on,r.handed_by,r.instrument_name,r.quantity,r.manufacturer_type,r.requested_action,r.intake_condition,r.damage_notes,r.label_due_date,r.received_by,r.workflow_state,r.released_on,r.returned_to,r.notes FROM receipt r JOIN department d ON d.id=r.department_id ORDER BY r.receipt_number");
        Rows("receipt-links","SELECT r.receipt_number,i.asset_id FROM receipt_instrument l JOIN receipt r ON r.id=l.receipt_id JOIN instrument i ON i.id=l.instrument_id ORDER BY 1,2");
        return Convert.ToHexString(hash.GetHashAndReset());
    }
    static string CompareOverview(OverviewData local,OverviewData shared,string label="záloha")
    {
        var missing=shared.Assets.Keys.Except(local.Assets.Keys).Order().ToArray();
        var extra=local.Assets.Keys.Except(shared.Assets.Keys).Order().ToArray();
        var changed=local.Assets.Keys.Intersect(shared.Assets.Keys).Count(k=>local.Assets[k]!=shared.Assets[k]);
        var missingCert=shared.Certificates.Except(local.Certificates).Count();
        var extraCert=local.Certificates.Except(shared.Certificates).Count();
        return $"Nevyradené: lokálne {local.Assets.Count}, {label} {shared.Assets.Count}\n"+
            $"Chýbajú lokálne: {missing.Length} | Iba lokálne: {extra.Length} | Odlišný stav/termín: {changed}\n"+
            $"Certifikáty (unikátne väzby ID + hash): lokálne {local.Certificates.Count}, {label} {shared.Certificates.Count}\n"+
            $"Chýbajú lokálne: {missingCert} | Iba lokálne: {extraCert}\n"+
            (missing.Length>0?"Chýbajúce ID (max. 20): "+string.Join(", ",missing.Take(20))+"\n":"")+
            (extra.Length>0?"Iba lokálne ID (max. 20): "+string.Join(", ",extra.Take(20))+"\n":"")+
            (missing.Length+extra.Length+changed+missingCert+extraCert==0?"Kontrolované údaje zodpovedajú porovnávanému zdroju.":"Kontrolované údaje sa líšia. Neprepisujte lokálnu DB bez kontroly zmien.");
    }
    async Task CompareSharedOverview()
    {
        RequireAdmin();
        if(testMode||busy||mirrorWorking||mailWorking)return;
        var snapshot=LatestSharedSnapshot();
        if(snapshot==null||!File.Exists(Database)){UiLanguage.Message(this,"Chýba lokálna evidencia alebo spoločná záloha.");return;}
        var source=Database;busy=true;
        var temp=Path.Combine(Path.GetTempPath(),"vck-overview-"+Guid.NewGuid().ToString("N")+".db");
        try{
            var report=await Task.Run(()=>{
                File.Copy(snapshot.FullName,temp,false);
                return CompareOverview(ReadOverview(source),ReadOverview(temp));
            });
            if(!IsDisposed)UiLanguage.Message(this,"Záloha: "+snapshot.Name+"\n"+report+"\n\nPorovnanie iba na čítanie. Neoveruje najnovší cloudový stav.");
        }finally{busy=false;if(File.Exists(temp))File.Delete(temp);}
    }
    static void VerifyOverviewComparison()
    {
        var a=new OverviewData(new(){{"A","valid"},{"B","valid"}},new(){"cert-A"});
        var b=new OverviewData(new(){{"A","failed"},{"C","valid"}},new(){"cert-C"});
        var result=CompareOverview(a,b);
        if(!result.Contains("Chýbajú lokálne: 1 | Iba lokálne: 1 | Odlišný stav/termín: 1")||
            !result.Contains("Chýbajúce ID (max. 20): C")||!CompareOverview(a,a).Contains("zodpovedajú"))
            throw new InvalidOperationException("Overview comparison regression");
    }
}
