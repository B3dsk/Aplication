using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
namespace CckMc.Desktop;
internal static partial class LocalRecords
{
    internal sealed record ManualReview(string Id,string Previous,string Author,string At,string State,string Reason,string LastCalibration,string Certificate,string TechnicalState,string SourceResult,string Evidence="",string BeforeState="unreviewed",string Restriction="");
    static ManualReview? ReadManualReview(SqliteConnection db,SqliteTransaction tx,string asset)
    {
        using var c=Cmd(db,tx,"SELECT payload FROM dev_changes WHERE asset=$a AND json_valid(CAST(payload AS TEXT)) AND json_type(CAST(payload AS TEXT),'$.Review')='object' ORDER BY rowid DESC LIMIT 1",("$a",asset));
        return c.ExecuteScalar() is byte[] data?JsonSerializer.Deserialize<Change>(data)?.Review:null;
    }
    internal static ManualReview? GetManualReview(string path,string asset)
    {
        Ensure(path);using var db=Open(path);using var tx=db.BeginTransaction();return ReadManualReview(db,tx,asset);
    }
    static string ReviewValue(SqliteConnection db,SqliteTransaction tx,string asset)=>Convert.ToString(Scalar(db,tx,"SELECT "+CckMc.InstrumentStatus.ReviewSql(db,tx)+" FROM instrument i WHERE asset_id=$a",("$a",asset)))??"unreviewed";
    static string ReviewEvidence(SqliteConnection db,SqliteTransaction tx,string asset)=>Convert.ToString(Scalar(db,tx,"SELECT "+CckMc.InstrumentStatus.EvidenceSql(db,tx)+" FROM instrument i WHERE asset_id=$a",("$a",asset)))??"";
    internal static string GetReviewEvidence(string path,string asset)
    {
        Ensure(path);using var db=Open(path);using var tx=db.BeginTransaction();return ReviewEvidence(db,tx,asset);
    }
    internal static string GetReviewValue(string path,string asset)
    {
        Ensure(path);using var db=Open(path);using var tx=db.BeginTransaction();return ReviewValue(db,tx,asset);
    }
    internal static ManualReview[] GetReviewHistory(string path,string asset)
    {
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=path,Mode=SqliteOpenMode.ReadOnly,Pooling=false}.ToString());db.Open();
        using(var check=Cmd(db,null,"SELECT count(*) FROM sqlite_master WHERE type='table' AND name='dev_changes'"))if(Convert.ToInt64(check.ExecuteScalar())==0)return [];
        using var c=Cmd(db,null,"SELECT payload FROM dev_changes WHERE asset=$a AND json_valid(CAST(payload AS TEXT)) AND json_type(CAST(payload AS TEXT),'$.Review')='object' ORDER BY rowid DESC",("$a",asset));
        using var r=c.ExecuteReader();var list=new List<ManualReview>();
        while(r.Read()){var review=JsonSerializer.Deserialize<Change>((byte[])r.GetValue(0))?.Review;if(review!=null)list.Add(review);}
        return list.ToArray();
    }
    internal sealed record ResetHistory(string Time,string Actor,string Before,string Reason);
    internal static ResetHistory[] GetReviewResetHistory(string path,string asset)
    {
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=path,Mode=SqliteOpenMode.ReadOnly,Pooling=false}.ToString());db.Open();
        using var c=Cmd(db,null,"SELECT occurred_at,actor,json_extract(old_value,'$.state'),json_extract(new_value,'$.reason') FROM audit_log WHERE entity_type='instrument' AND entity_key=$a AND action IN ('review-reset','sync-review-reset') ORDER BY id DESC",("$a",asset));
        using var r=c.ExecuteReader();var list=new List<ResetHistory>();
        while(r.Read()){var time=r.GetString(0);if(DateTimeOffset.TryParse(time,out var dt))time=dt.ToLocalTime().ToString("dd.MM.yyyy HH:mm");list.Add(new(time,r.GetString(1),r.GetString(2),r.GetString(3)));}
        return list.ToArray();
    }
    static void AuditReviewReset(SqliteConnection db,SqliteTransaction tx,string asset,string prior,string reason,bool received)
    {
        if(prior!="unreviewed"&&ReviewValue(db,tx,asset)=="unreviewed")
            Audit(db,tx,"instrument",asset,received?"sync-review-reset":"review-reset",new{state=prior},new{state="unreviewed",reason});
    }
    internal static void SaveManualReview(string path,string asset,FullVersion before,ManualReview? previous,string state,string reason,string restriction="",string? expectedEvidence=null)
    {
        Ensure(path);using var db=Open(path);using var tx=db.BeginTransaction();
        if(ReadFullProfile(db,tx,asset)!=before||ReadManualReview(db,tx,asset)!=previous)throw new InvalidOperationException("Meradlo alebo posúdenie sa zmenilo. Otvorte kartu znova.");
        var d=before.Values.Details;
        var evidence=ReviewEvidence(db,tx,asset);
        if(expectedEvidence!=null&&expectedEvidence!=evidence)throw new InvalidOperationException("Certifikáty sa zmenili. Otvorte vyhodnotenie znova.");
        var review=new ManualReview(Guid.NewGuid().ToString("N"),previous?.Id??"",SessionActor,DateTimeOffset.UtcNow.ToString("O"),state,reason.Trim(),d.LastCalibration,d.Certificate,d.State,d.SourceResult,evidence,ReviewValue(db,tx,asset),restriction.Trim());
        var change=new Change(Identify(db,tx,asset),Review:review);
        ApplyManualReview(db,tx,asset,review);Track(db,tx,change,false);
        tx.Commit();
    }
    static void ApplyManualReview(SqliteConnection db,SqliteTransaction tx,string asset,ManualReview review)
    {
        var prior=ReadManualReview(db,tx,asset);
        if((prior?.Id??"")!=review.Previous)throw new InvalidOperationException("Súbežné alebo chýbajúce manuálne posúdenie.");
        if(!Guid.TryParseExact(review.Id,"N",out _)||string.IsNullOrWhiteSpace(review.Author)||review.Author.Length>500||
            !DateTimeOffset.TryParseExact(review.At,"O",CultureInfo.InvariantCulture,DateTimeStyles.None,out _)||
            review.State is not ("approved" or "prohibited" or "restricted" or "unreviewed")||
            review.Reason==null||review.Reason.Length>4000||review.Restriction==null||review.Restriction.Length>4000||(review.State=="restricted"&&string.IsNullOrWhiteSpace(review.Restriction)))throw new InvalidDataException("Neplatné vyhodnotenie. Pri stave Obmedzenie je povinný popis obmedzenia.");
        Audit(db,tx,"instrument",asset,"manual-review",prior,review);
        Exec(db,tx,"UPDATE local_excel_sync SET revision=revision+1 WHERE id=1");
    }
    static void VerifyManualReview(string dir,InstrumentInput input)
    {
        var a=Path.Combine(dir,"review-a.db");var b=Path.Combine(dir,"review-b.db");var shared=Path.Combine(dir,"review-sync");
        AddInstrument(a,input);AddInstrument(b,input);
        string State(string p){using var db=Open(p);return Convert.ToString(Scalar(db,null!,"SELECT "+CckMc.InstrumentStatus.ReviewSql(db)+" FROM instrument i WHERE asset_id=$a",("$a",input.Asset)))??"";}
        var date=DateOnly.FromDateTime(DateTime.Today).AddDays(-3);
        AddCalibration(a,new(input.Asset,date,"Lab","internal","Vyhovuje","CERT"));
        if(State(a)!="unreviewed")throw new Exception("Calibration automatically approved use.");
        SaveManualReview(a,input.Asset,GetFullProfile(a,input.Asset),null,"approved","Kontrola zodpovednou osobou");
        if(State(a)!="approved")throw new Exception("Manual approval missing.");
        AddCalibration(a,new(input.Asset,date.AddDays(1),"Lab","internal","Vyhovuje","CERT-NEXT"));
        if(State(a)!="unreviewed")throw new Exception("New calibration did not require a new assessment.");
        SaveManualReview(a,input.Asset,GetFullProfile(a,input.Asset),GetManualReview(a,input.Asset),"prohibited","Poškodené – nepoužívať");
        AddCalibration(a,new(input.Asset,date.AddDays(2),"Lab","internal","Vyhovuje","CERT-2"));
        if(State(a)!="unreviewed")throw new Exception("New calibration did not reset manual state.");
        SyncChanges(a,shared,"admin","");
        SyncChanges(b,shared,"admin","");
        if(State(b)!="unreviewed"||GetReviewHistory(b,input.Asset).Length!=2)throw new Exception("Manual evaluation history failed to synchronize.");
        SaveManualReview(a,input.Asset,GetFullProfile(a,input.Asset),GetManualReview(a,input.Asset),"approved","Nová kontrola");
        if(State(a)!="approved")throw new Exception("Manual approval missing after hold.");
        AddCalibration(a,new(input.Asset,date.AddDays(-1),"Lab","internal","Vyhovuje","CERT-OLD"));
        if(State(a)!="unreviewed")throw new Exception("New evidence must require review.");
        SaveManualReview(a,input.Asset,GetFullProfile(a,input.Asset),GetManualReview(a,input.Asset),"approved","Kontrola po doplnení");
        var cert=Path.Combine(dir,"review-certificate.pdf");File.WriteAllText(cert,"%PDF-1.4\nSynthetic review evidence");
        Attach(a,input.Asset,null,"certificate","Test",cert);
        if(State(a)!="unreviewed")throw new Exception("New PDF did not reset manual assessment.");
        bool rejected=false;try{SaveManualReview(a,input.Asset,GetFullProfile(a,input.Asset),GetManualReview(a,input.Asset),"restricted","","");}catch(InvalidDataException){rejected=true;}
        if(!rejected)throw new Exception("Restriction without description accepted.");
        SaveManualReview(a,input.Asset,GetFullProfile(a,input.Asset),GetManualReview(a,input.Asset),"restricted","","Len do 10 Nm");
        if(State(a)!="restricted"||GetManualReview(a,input.Asset)?.Restriction!="Len do 10 Nm")throw new Exception("Restriction did not persist.");
    }
}
