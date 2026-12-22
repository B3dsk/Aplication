using Microsoft.Data.Sqlite;
namespace CckMc.Desktop;
internal static partial class LocalRecords
{
    internal static BatchAsset[] BatchAssets(string path)
    {
        using var db=Open(path);using var cmd=Cmd(db,null,"SELECT asset_id,coalesce(serial,''),metrological_state,coalesce(manufacturer,''),coalesce(model,''),coalesce(name,'') FROM instrument ORDER BY asset_id");
        using var r=cmd.ExecuteReader();var list=new List<BatchAsset>();
        while(r.Read())list.Add(new(r.GetString(0),r.GetString(1),r.GetString(2),r.GetString(3),r.GetString(4),r.GetString(5)));return list.ToArray();
    }
    internal static HashSet<string> BatchHashes(string path)
    {
        Ensure(path);using var db=Open(path);using var cmd=Cmd(db,null,"SELECT sha256 FROM local_attachment");
        using var r=cmd.ExecuteReader();var hashes=new HashSet<string>(StringComparer.OrdinalIgnoreCase);while(r.Read())hashes.Add(r.GetString(0));return hashes;
    }
    internal static void AttachBatch(string path,string asset,BatchCandidate item,byte[] bytes,bool automatic,CalibrationInput? confirmed=null,string description="",bool allowSharedHash=false)
    {
        var hash=CertificateMatcher.Hash(bytes);if(hash!=item.Hash||bytes.Length<1||bytes.Length>MaxAttachment)throw new InvalidDataException("Súbor sa zmenil.");
        var name=Path.GetFileName(item.Path);var ext=Path.GetExtension(name);
        if(!Allowed.Contains(ext))throw new InvalidDataException("Nepodporovaný typ súboru.");
        var kind=ext.Equals(".pdf",StringComparison.OrdinalIgnoreCase)?"certificate":"attachment";
        if(kind=="certificate"&&!bytes.AsSpan().StartsWith("%PDF-"u8))throw new InvalidDataException("Súbor nemá platnú PDF hlavičku.");
        Ensure(path);using var db=Open(path);using var tx=db.BeginTransaction();
        using var find=Cmd(db,tx,"SELECT id,coalesce(serial,''),metrological_state FROM instrument WHERE asset_id=$asset",("$asset",asset));
        long id;
        using(var r=find.ExecuteReader()){
            if(!r.Read()||r.GetString(2)=="retired")throw new InvalidDataException("Meradlo neexistuje alebo je vyradené.");
            id=r.GetInt64(0);
            if(automatic&&!string.Equals(r.GetString(1).Trim().Normalize(),item.Serial,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Sériové číslo sa zmenilo.");
        }
        using(var check=Cmd(db,tx,"SELECT COUNT(*) FROM local_attachment WHERE sha256=$hash AND ($allow=0 OR instrument_id=$id)",("$hash",hash),("$allow",allowSharedHash),("$id",id)))
            if(Convert.ToInt64(check.ExecuteScalar())>0)throw new InvalidDataException("Rovnaký obsah už existuje alebo je vo výbere.");
        using(var revoked=Cmd(db,tx,"SELECT 1 FROM revoked_attachment WHERE asset=$a AND hash=$h",("$a",asset),("$h",hash)))
            if(revoked.ExecuteScalar()!=null)throw new InvalidDataException("Certifikát bol odstránený.");
        long? calibrationId=null;
        if(kind=="certificate"&&!string.IsNullOrEmpty(item.CertificateNumber)){
            using var cal=Cmd(db,tx,"SELECT id FROM calibration WHERE instrument_id=$id AND certificate_number=$cert LIMIT 2",("$id",id),("$cert",item.CertificateNumber));
            using var rows=cal.ExecuteReader();if(rows.Read()){calibrationId=rows.GetInt64(0);if(rows.Read())calibrationId=null;}
        }
        if(confirmed!=null){
            if(kind!="certificate"||confirmed.Asset!=asset)throw new InvalidDataException("Nesprávne priradenie kalibrácie.");
            var confirmedLink=ResolveCertificateCalibration(db,tx,confirmed);
            if(calibrationId!=null&&calibrationId!=confirmedLink)throw new InvalidDataException("Číslo certifikátu už patrí inej kalibrácii.");
            calibrationId=confirmedLink;
        }
        Exec(db,tx,"INSERT INTO local_attachment(instrument_id,calibration_id,kind,filename,description,uploaded_at,actor,sha256,content,certificate_number,certificate_short,detected_serial) VALUES($id,$cal,$kind,$name,$desc,$time,$actor,$hash,$data,$cert,$short,$serial)",("$id",id),("$cal",calibrationId),("$cert",item.CertificateNumber),("$short",item.CertificateShort),("$serial",item.Serial),("$kind",kind),("$name",name),("$desc",!string.IsNullOrWhiteSpace(description)?description:string.IsNullOrEmpty(item.CertificateNumber)?"Batch import":"Certificate: "+item.CertificateNumber+" | Short: "+item.CertificateShort+" | Serial: "+item.Serial),("$time",DateTimeOffset.UtcNow.ToString("O")),("$actor",SessionActor),("$hash",hash),("$data",bytes));
        Audit(db,tx,"attachment",asset,"batch_upload",null,new{kind,name,hash,automatic,detectedSerial=item.Serial,certificateNumber=item.CertificateNumber,certificateShort=item.CertificateShort,size=bytes.Length});
        TrackFile(db,tx,asset,hash);
        tx.Commit();
    }
}

