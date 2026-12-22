using Microsoft.Data.Sqlite;
using System.Globalization;

namespace CckMc.Desktop;
internal static partial class LocalRecords
{
    internal sealed record StoredCertificate(long Id,string Asset,string Name,string Hash,string Mode,string Last,string Serial);
    internal static StoredCertificate[] UnlinkedCertificates(string path,string? asset=null)
    {
        Ensure(path);using var db=Open(path);
        using var c=Cmd(db,null,"""
            SELECT a.id,i.asset_id,a.filename,a.sha256,coalesce(i.calibration_mode,''),coalesce(i.last_calibration,''),coalesce(i.serial,'')
            FROM local_attachment a JOIN instrument i ON i.id=a.instrument_id
            WHERE a.kind='certificate' AND a.calibration_id IS NULL AND i.metrological_state<>'retired'
              AND ($asset IS NULL OR i.asset_id=$asset) ORDER BY i.asset_id,a.id
            """,("$asset",asset));
        using var r=c.ExecuteReader();var list=new List<StoredCertificate>();
        while(r.Read())list.Add(new(r.GetInt64(0),r.GetString(1),r.GetString(2),r.GetString(3),r.GetString(4),r.GetString(5),r.GetString(6)));
        return list.ToArray();
    }
    // Called in the same transaction as the attachment. Existing history is immutable.
    static long ResolveCertificateCalibration(SqliteConnection db,SqliteTransaction tx,CalibrationInput input)
    {
        if(!input.FromCertificate)throw new InvalidDataException("Chýba potvrdenie údajov PDF.");
        var date=input.Date.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
        var matches=new List<(long Id,string Date,string Number)>();
        using(var c=Cmd(db,tx,"""
            SELECT c.id,c.calibration_date,coalesce(c.certificate_number,'') FROM calibration c
            JOIN instrument i ON i.id=c.instrument_id WHERE i.asset_id=$a AND (c.calibration_date=$d OR c.certificate_number=$n)
            """,("$a",input.Asset),("$d",date),("$n",input.Certificate)))
        using(var r=c.ExecuteReader())while(r.Read())matches.Add((r.GetInt64(0),r.GetString(1),r.GetString(2)));
        if(matches.Count==1&&matches[0].Date==date&&(matches[0].Number==input.Certificate||input.Certificate.StartsWith("PDF-",StringComparison.Ordinal)))
            return matches[0].Id;
        if(matches.Count>0)throw new InvalidOperationException("Existuje kalibrácia s rovnakým dátumom alebo číslom. Overte existujúci záznam.");
        StoreCalibration(db,tx,input,false);
        using var found=Cmd(db,tx,"SELECT c.id FROM calibration c JOIN instrument i ON i.id=c.instrument_id WHERE i.asset_id=$a AND c.calibration_date=$d AND c.certificate_number=$n",("$a",input.Asset),("$d",date),("$n",input.Certificate));
        return (long)found.ExecuteScalar()!;
    }
    internal static string CertificateMode(string path,string asset)
    {
        using var db=Open(path);using var c=Cmd(db,null,"SELECT calibration_mode FROM instrument WHERE asset_id=$a",("$a",asset));
        return c.ExecuteScalar() as string=="internal"?"internal":"external";
    }
    internal static void ConfirmStoredCertificate(string path,StoredCertificate file,BatchCandidate candidate,CalibrationInput input)
    {
        if(file.Asset!=input.Asset||candidate.Hash!=file.Hash)throw new InvalidDataException("Certifikát sa zmenil.");
        Ensure(path);using var db=Open(path);using var tx=db.BeginTransaction();
        using(var c=Cmd(db,tx,"""
            SELECT i.asset_id,a.sha256,coalesce(i.serial,''),a.calibration_id FROM local_attachment a JOIN instrument i ON i.id=a.instrument_id
            WHERE a.id=$id AND a.kind='certificate' AND i.metrological_state<>'retired'
            """,("$id",file.Id)))
        using(var r=c.ExecuteReader()){
            if(!r.Read()||r.GetString(0)!=file.Asset||r.GetString(1)!=file.Hash||r.GetString(2)!=file.Serial||!r.IsDBNull(3))
                throw new InvalidOperationException("Certifikát bol zmenený, odstránený alebo už priradený. Obnovte zoznam.");
        }
        var link=ResolveCertificateCalibration(db,tx,input);
        Exec(db,tx,"UPDATE local_attachment SET calibration_id=$cal,certificate_number=$n,certificate_short=$s,detected_serial=$serial WHERE id=$id",
            ("$cal",link),("$n",candidate.CertificateNumber),("$s",candidate.CertificateShort),("$serial",candidate.Serial),("$id",file.Id));
        Audit(db,tx,"attachment",file.Asset,"certificate-date-confirmed",null,new{file.Hash,input.Date,input.CertificateDue,input.Performer,input.Result});
        TrackFile(db,tx,file.Asset,file.Hash);tx.Commit();
    }
    internal static void VerifyCertificateDates(string dir,InstrumentInput input)
    {
        var path=Path.Combine(dir,"certificate-dates.db");var other=Path.Combine(dir,"certificate-dates-peer.db");
        var asset=input.Asset;AddInstrument(path,input);AddInstrument(other,input);
        var bytes=System.Text.Encoding.ASCII.GetBytes("%PDF-1.4\nsynthetic test");
        var hash=CertificateMatcher.Hash(bytes);
        var item=new BatchCandidate("synthetic.pdf",hash,"",asset,"","",false,"PDF-TEST");
        AttachBatch(path,asset,item,bytes,false);
        var stored=UnlinkedCertificates(path).Single();
        var shared=Path.Combine(dir,"certificate-date-exchange");Directory.CreateDirectory(shared);
        SyncChanges(path,shared,"admin","");SyncChanges(other,shared,"admin","");
        var date=new DateOnly(2020,12,15);
        var cal=new CalibrationInput(asset,date,"Nezadaný","internal","Neurčený","PDF-TEST",true);
        ConfirmStoredCertificate(path,stored,item,cal);
        SyncChanges(path,shared,"admin","");var synced=SyncChanges(other,shared,"admin","");
        if(synced.Errors!=0||synced.Conflicts!=0||UnlinkedCertificates(other).Length!=0)throw new Exception("Certificate backfill sync failed");
        foreach(var dbPath in new[]{path,other}){
            using var db=Open(dbPath);using var c=Cmd(db,null,"SELECT last_calibration FROM instrument");
            if((string?)c.ExecuteScalar()!="2020-12-15")throw new Exception("Certificate date not reflected");
        }
        var newer=date.AddDays(1);AddCalibration(path,new(asset,newer,"Tester","internal","Vyhovuje","NEW"));
        var oldBytes=System.Text.Encoding.ASCII.GetBytes("%PDF-1.4\nold synthetic");
        var oldItem=item with{Hash=CertificateMatcher.Hash(oldBytes),CertificateNumber="OLD"};
        AttachBatch(path,asset,oldItem,oldBytes,false,cal with{Date=date.AddDays(-1),Certificate="OLD"});
        using(var db=Open(path))using(var c=Cmd(db,null,"SELECT last_calibration||'|'||metrological_state FROM instrument"))
            if((string?)c.ExecuteScalar()!="2020-12-16|valid")throw new Exception("Old certificate overwrote new result");
    }
}
