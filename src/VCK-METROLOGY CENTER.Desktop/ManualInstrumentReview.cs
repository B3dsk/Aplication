using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
namespace CckMc.Desktop;
internal static partial class LocalRecords
{
    internal sealed record ManualReview(string Id,string Previous,string Author,string At,string State,string Reason,string LastCalibration,string Certificate,string TechnicalState,string SourceResult);
    static ManualReview? ReadManualReview(SqliteConnection db,SqliteTransaction tx,string asset)
    {
        using var c=Cmd(db,tx,"SELECT payload FROM dev_changes WHERE asset=$a AND json_valid(CAST(payload AS TEXT)) AND json_type(CAST(payload AS TEXT),'$.Review')='object' ORDER BY rowid DESC LIMIT 1",("$a",asset));
        return c.ExecuteScalar() is byte[] data?JsonSerializer.Deserialize<Change>(data)?.Review:null;
    }
    internal static ManualReview? GetManualReview(string path,string asset)
    {
        Ensure(path);using var db=Open(path);using var tx=db.BeginTransaction();return ReadManualReview(db,tx,asset);
    }
    internal static void SaveManualReview(string path,string asset,FullVersion before,ManualReview? previous,string state,string reason)
    {
        Ensure(path);using var db=Open(path);using var tx=db.BeginTransaction();
        if(ReadFullProfile(db,tx,asset)!=before||ReadManualReview(db,tx,asset)!=previous)throw new InvalidOperationException("Meradlo alebo posúdenie sa zmenilo. Otvorte kartu znova.");
        var d=before.Values.Details;
        if(state=="approved"&&d.State is ("failed" or "invalid" or "restricted" or "retired" or "in_calibration"))
            throw new InvalidDataException("Výsledok kalibrácie alebo stav meradla nedovoľuje schválenie bez obmedzenia.");
        var review=new ManualReview(Guid.NewGuid().ToString("N"),previous?.Id??"",SessionActor,DateTimeOffset.UtcNow.ToString("O"),state,reason.Trim(),d.LastCalibration,d.Certificate,d.State,d.SourceResult);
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
            string.IsNullOrWhiteSpace(review.Reason)||review.Reason.Length>4000)throw new InvalidDataException("Neplatné manuálne posúdenie alebo chýba dôvod.");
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
        if(State(a)!="prohibited")throw new Exception("Calibration cleared the manual prohibition.");
        SyncChanges(a,shared,"admin","");
        SyncChanges(b,shared,"admin","");
        if(State(b)!="prohibited")throw new Exception("Manual review failed to synchronize.");
        SaveManualReview(a,input.Asset,GetFullProfile(a,input.Asset),GetManualReview(a,input.Asset),"approved","Nová kontrola");
        if(State(a)!="approved")throw new Exception("Manual approval missing after hold.");
        AddCalibration(a,new(input.Asset,date.AddDays(-1),"Lab","internal","Vyhovuje","CERT-OLD"));
        if(State(a)!="approved")throw new Exception("Older calibration invalidated current assessment.");
    }
}
