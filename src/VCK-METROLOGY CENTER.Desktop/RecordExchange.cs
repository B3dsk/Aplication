using Microsoft.Data.Sqlite;
using System.Security.Cryptography;
using System.Text.Json;

namespace CckMc.Desktop;
internal static partial class LocalRecords
{
    internal sealed record Profile(string Name,string Maker,string Model,string Range,string Purpose,
        string Owner,string Category,string Line,string Station,int? Interval);
    internal sealed record ProfileVersion(Profile Values,string Revision);
    sealed record Identity(string Asset,string Department,string Serial);
    sealed record Edit(ProfileVersion Before,Profile After);
    sealed record Document(string Hash,string Name,string Kind,string Description,string Number,
        string ShortNumber,string Serial,string? CalibrationDate,string? CalibrationNumber,string Performer,string Result);
    sealed record Change(Identity Target,Edit? Edit=null,CalibrationInput? Calibration=null,Document? Document=null,string? Revoke=null,FullEdit? FullEdit=null,InstrumentNote? Note=null,ManualReview? Review=null);

    static Identity Identify(SqliteConnection db,SqliteTransaction tx,string asset)
    {
        using var c=Cmd(db,tx,"SELECT d.name,coalesce(i.serial,'') FROM instrument i JOIN department d ON d.id=i.department_id WHERE i.asset_id=$a",("$a",asset));
        using var r=c.ExecuteReader();
        if(!r.Read())throw new InvalidOperationException("Meradlo zatiaľ nie je dostupné.");
        return new(asset,r.GetString(0),r.GetString(1));
    }

    static ProfileVersion ReadProfile(SqliteConnection db,SqliteTransaction tx,string asset)
    {
        using var c=Cmd(db,tx,"""
            SELECT name,manufacturer,model,measurement_range,purpose,responsible_person,category,line,station,interval_months,
              coalesce((SELECT digest FROM dev_changes WHERE asset=$a AND is_edit=1 ORDER BY rowid DESC LIMIT 1),'')
            FROM instrument WHERE asset_id=$a
            """,("$a",asset));
        using var r=c.ExecuteReader();
        if(!r.Read())throw new InvalidOperationException("Meradlo neexistuje.");
        string S(int i)=>r.IsDBNull(i)?"":r.GetString(i);
        return new(new(S(0),S(1),S(2),S(3),S(4),S(5),S(6),S(7),S(8),r.IsDBNull(9)?null:r.GetInt32(9)),S(10));
    }
    internal static ProfileVersion GetProfile(string path,string asset)
    {
        Ensure(path);using var db=Open(path);using var tx=db.BeginTransaction();
        return ReadProfile(db,tx,asset);
    }
    internal static void SaveProfile(string path,string asset,ProfileVersion before,Profile after)
    {
        if(before.Values==after)return;
        using var db=Open(path);using var tx=db.BeginTransaction();
        var change=new Change(Identify(db,tx,asset),new Edit(before,after));
        ApplyEdit(db,tx,asset,change.Edit!,false);
        Track(db,tx,change,false);
        tx.Commit();
    }
    static void ApplyEdit(SqliteConnection db,SqliteTransaction tx,string asset,Edit edit,bool received)
    {
        if(ReadProfile(db,tx,asset)!=edit.Before)
            throw new InvalidOperationException("Údaje meradla sa zmenili. Otvorte kartu znova.");
        var x=edit.After;
        if(x.Interval is <1 or >1200 || (edit.Before.Values.Interval!=null&&x.Interval==null))
            throw new InvalidDataException("Interval musí byť 1 až 1200 mesiacov.");
        // Interval-only edits must preserve other columns, including imported NULL values.
        if(x==(edit.Before.Values with{Interval=x.Interval})){
            Exec(db,tx,"UPDATE instrument SET interval_months=$months WHERE asset_id=$a",("$months",x.Interval),("$a",asset));
            Audit(db,tx,"instrument",asset,received?"sync-edit":"edit",edit.Before.Values,x);
            return;
        }
        Required(x.Name,"Názov");Required(x.Maker,"Výrobca");
        if(new[]{x.Model,x.Range,x.Purpose,x.Owner,x.Category,x.Line,x.Station}.Any(v=>v==null||v.Length>500))
            throw new InvalidDataException("Neplatná dĺžka poľa.");
        Exec(db,tx,"""
            UPDATE instrument SET name=$n,manufacturer=$m,model=$model,measurement_range=$r,purpose=$p,
              responsible_person=$owner,category=$cat,line=$l,station=$s,interval_months=$months WHERE asset_id=$a
            """,("$a",asset),("$n",x.Name),("$m",x.Maker),("$model",x.Model),("$r",x.Range),("$p",x.Purpose),
            ("$owner",x.Owner),("$cat",x.Category),("$l",x.Line),("$s",x.Station),("$months",x.Interval));
        Audit(db,tx,"instrument",asset,received?"sync-edit":"edit",edit.Before.Values,x);
    }

    static string Digest(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes));
    static void Track(SqliteConnection db,SqliteTransaction tx,Change change,bool received,string? digest=null,byte[]? originalPayload=null)
    {
        var bytes=originalPayload??JsonSerializer.SerializeToUtf8Bytes(change);
        if(digest!=null&&Digest(bytes)!=digest)throw new InvalidDataException("Neplatný odtlačok zmeny.");
        if(bytes.Length>131072)throw new InvalidDataException("Príliš dlhý záznam.");
        Exec(db,tx,"INSERT INTO dev_changes(digest,asset,is_edit,outgoing,payload) VALUES($h,$a,$e,$o,$p) ON CONFLICT(digest) DO UPDATE SET outgoing=CASE WHEN excluded.outgoing THEN 1 ELSE dev_changes.outgoing END",
            ("$h",digest??Digest(bytes)),("$a",change.Target.Asset),("$e",change.Edit!=null||change.FullEdit!=null),("$o",!received),("$p",bytes));
    }

    static void TrackFile(SqliteConnection db,SqliteTransaction tx,string asset,string hash)
    {
        using var c=Cmd(db,tx,"""
            SELECT a.filename,a.kind,a.description,a.certificate_number,a.certificate_short,a.detected_serial,
                   c.calibration_date,coalesce(c.certificate_number,''),coalesce(c.performer,''),coalesce(c.result,'')
            FROM local_attachment a JOIN instrument i ON i.id=a.instrument_id
            LEFT JOIN calibration c ON c.id=a.calibration_id WHERE i.asset_id=$a AND a.sha256=$h
            """,("$a",asset),("$h",hash));
        Document doc;
        using(var r=c.ExecuteReader()){
            if(!r.Read())throw new InvalidOperationException("Chýba príloha.");
            string S(int i)=>r.IsDBNull(i)?"":r.GetString(i);
            doc=new(hash,S(0),S(1),S(2),S(3),S(4),S(5),r.IsDBNull(6)?null:S(6),r.IsDBNull(6)?null:S(7),S(8),S(9));
        }
        Track(db,tx,new Change(Identify(db,tx,asset),Document:doc),false);
    }

    // Read legacy flat files and UTC daily folders; do not follow arbitrary subdirectories.
    static IEnumerable<string> ExchangeFiles(string folder,string pattern)
    {
        foreach(var file in Directory.EnumerateFiles(folder,pattern))yield return file;
        foreach(var day in Directory.EnumerateDirectories(folder))
            if(DateOnly.TryParseExact(Path.GetFileName(day),"yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.None,out _) &&
               (File.GetAttributes(day)&FileAttributes.ReparsePoint)==0)
                foreach(var file in Directory.EnumerateFiles(day,pattern))yield return file;
    }
    static string ExchangePath(string folder,string name,bool create)
    {
        var existing=ExchangeFiles(folder,name).FirstOrDefault();
        if(existing!=null)return existing;
        var day=Path.Combine(folder,DateTime.UtcNow.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture));
        if(create)Directory.CreateDirectory(day);
        return Path.Combine(day,name);
    }
    static void PublishBytes(string target,byte[] bytes)
    {
        if(File.Exists(target))return;
        var temp=target+"."+Guid.NewGuid().ToString("N")+".pending";
        try{File.WriteAllBytes(temp,bytes);try{File.Move(temp,target);}catch(IOException) when(File.Exists(target)){}}
        finally{if(File.Exists(temp))File.Delete(temp);}
    }

    static byte[] Verified(string file,string digest,int limit)
    {
        using var input=File.OpenRead(file);
        if(input.Length<1||input.Length>limit)throw new InvalidDataException();
        var bytes=new byte[(int)input.Length];input.ReadExactly(bytes);
        if(Digest(bytes)!=digest)throw new InvalidDataException();
        return bytes;
    }

    static byte[] GetBlob(SqliteConnection db,Change change)
    {
        using var c=Cmd(db,null,"SELECT a.content FROM local_attachment a JOIN instrument i ON i.id=a.instrument_id WHERE i.asset_id=$a AND a.sha256=$h UNION ALL SELECT content FROM archived_attachment WHERE asset=$a AND hash=$h LIMIT 1",
            ("$a",change.Target.Asset),("$h",change.Document!.Hash));
        if(c.ExecuteScalar() is not byte[] data||Digest(data)!=change.Document.Hash)throw new InvalidDataException();
        return data;
    }

    internal static void RevokeCertificate(string path,long id)
    {
        Ensure(path);using var db=Open(path);using var tx=db.BeginTransaction();
        string asset,hash;
        using(var c=Cmd(db,tx,"SELECT i.asset_id,a.sha256 FROM local_attachment a JOIN instrument i ON i.id=a.instrument_id WHERE a.id=$id AND a.kind='certificate'",("$id",id)))
        using(var row=c.ExecuteReader()){if(!row.Read())throw new InvalidOperationException("Certifikát neexistuje.");asset=row.GetString(0);hash=row.GetString(1);}
        var change=new Change(Identify(db,tx,asset),Revoke:hash);
        ApplyRevocation(db,tx,asset,hash,false);
        Track(db,tx,change,false);tx.Commit();
    }
    static void ApplyRevocation(SqliteConnection db,SqliteTransaction tx,string asset,string hash,bool received)
    {
        if(hash.Length!=64||!hash.All(Uri.IsHexDigit))throw new InvalidDataException();
        Exec(db,tx,"INSERT OR IGNORE INTO revoked_attachment(asset,hash) VALUES($a,$h)",("$a",asset),("$h",hash));
        Exec(db,tx,"INSERT OR IGNORE INTO archived_attachment(asset,hash,name,content) SELECT i.asset_id,a.sha256,a.filename,a.content FROM local_attachment a JOIN instrument i ON i.id=a.instrument_id WHERE i.asset_id=$a AND a.sha256=$h AND a.kind='certificate'",("$a",asset),("$h",hash));
        Exec(db,tx,"DELETE FROM local_attachment WHERE kind='certificate' AND sha256=$h AND instrument_id=(SELECT id FROM instrument WHERE asset_id=$a)",("$a",asset),("$h",hash));
        Audit(db,tx,"attachment",asset,received?"sync-revoke":"revoke",new{hash},new{revoked=true});
    }
    static void ImportFile(SqliteConnection db,SqliteTransaction tx,string asset,Document file,byte[] data)
    {
        if(file.Name!=Path.GetFileName(file.Name)||file.Name.IndexOfAny(Path.GetInvalidFileNameChars())>=0||
           file.Name.Contains('/')||file.Name.Contains('\\')||file.Name.Contains(':')||file.Name.Length>255)
            throw new InvalidDataException();
        using(var revoked=Cmd(db,tx,"SELECT COUNT(*) FROM revoked_attachment WHERE asset=$a AND hash=$h",("$a",asset),("$h",file.Hash)))
            if(Convert.ToInt64(revoked.ExecuteScalar())>0)return;
        long? link=null;
        if(file.CalibrationDate!=null){
            using var c=Cmd(db,tx,"""
                SELECT c.id,coalesce(c.performer,''),coalesce(c.result,'') FROM calibration c JOIN instrument i ON c.instrument_id=i.id
                WHERE i.asset_id=$a AND c.calibration_date=$d AND coalesce(c.certificate_number,'')=$n LIMIT 2
                """,("$a",asset),("$d",file.CalibrationDate),("$n",file.CalibrationNumber));
            using var r=c.ExecuteReader();
            if(!r.Read())throw new InvalidOperationException("Čaká na kalibráciu.");
            if(r.GetString(1)!=file.Performer||r.GetString(2)!=file.Result)
                throw new InvalidOperationException("Nezhoduje sa výsledok alebo vykonávateľ kalibrácie.");
            link=r.GetInt64(0);
            if(r.Read())throw new InvalidOperationException("Nejednoznačná kalibrácia.");
        }
        long? prior=null;bool exists=false;
        using(var check=Cmd(db,tx,"SELECT a.calibration_id,a.kind FROM local_attachment a JOIN instrument i ON i.id=a.instrument_id WHERE i.asset_id=$a AND a.sha256=$h",("$a",asset),("$h",file.Hash)))
        using(var r=check.ExecuteReader()){
            if(r.Read()){exists=true;prior=r.IsDBNull(0)?null:r.GetInt64(0);if(r.GetString(1)!=file.Kind)throw new InvalidOperationException("Typ prílohy sa nezhoduje.");}
        }
        if(exists){
            // A confirmed PDF can upgrade an existing unlinked document; old messages never remove its link.
            if(link==null||prior==link)return;
            if(prior!=null)throw new InvalidOperationException("Certifikát už patrí inej kalibrácii.");
            Exec(db,tx,"UPDATE local_attachment SET calibration_id=$cal,certificate_number=$n,certificate_short=$s,detected_serial=$d WHERE sha256=$h AND instrument_id=(SELECT id FROM instrument WHERE asset_id=$a)",
                ("$cal",link),("$a",asset),("$h",file.Hash),("$n",file.Number),("$s",file.ShortNumber),("$d",file.Serial));
            Audit(db,tx,"attachment",asset,"sync-certificate-link",null,new{file.Hash,file.CalibrationDate});
            return;
        }
        StoreAttachment(db,tx,asset,link,file.Kind,file.Description,file.Name,data,true);
        Exec(db,tx,"UPDATE local_attachment SET certificate_number=$n,certificate_short=$s,detected_serial=$d WHERE sha256=$h AND instrument_id=(SELECT id FROM instrument WHERE asset_id=$a)",
            ("$a",asset),("$h",file.Hash),("$n",file.Number),("$s",file.ShortNumber),("$d",file.Serial));
    }
    // Older builds and imported backups can contain attachments without an outgoing change.
    // Preserve all existing tracked revisions and publish only missing document links.
    static void BackfillLegacyAttachments(string path)
    {
        using var db=Open(path);using var tx=db.BeginTransaction();
        var known=new HashSet<(string Asset,string Hash)>();
        using(var c=Cmd(db,tx,"SELECT payload FROM dev_changes"))
        using(var r=c.ExecuteReader())while(r.Read()){
            var change=JsonSerializer.Deserialize<Change>((byte[])r.GetValue(0));
            if(change?.Document is {} doc)known.Add((change.Target.Asset,doc.Hash));
        }
        var missing=new List<(string Asset,string Hash)>();
        using(var c=Cmd(db,tx,"SELECT i.asset_id,a.sha256 FROM local_attachment a JOIN instrument i ON i.id=a.instrument_id WHERE NOT EXISTS(SELECT 1 FROM revoked_attachment r WHERE r.asset=i.asset_id AND r.hash=a.sha256)"))
        using(var r=c.ExecuteReader())while(r.Read()){
            var key=(r.GetString(0),r.GetString(1));
            if(!known.Contains(key))missing.Add(key);
        }
        foreach(var (asset,hash) in missing)TrackFile(db,tx,asset,hash);
        tx.Commit();
    }
    internal static ExchangeResult SyncChanges(string path,string shared,string role,string department,ISet<string>? affected=null,ISet<string>? sharedDeleted=null,ICollection<string>? diagnostics=null)
    {
        bool publish=role is "admin" or "workshop";
        if(!publish&&(role!="department"||string.IsNullOrWhiteSpace(department)))return default;
        var folder=Path.Combine(shared,"Sync","Records-v1");
        if(publish)Directory.CreateDirectory(folder);
        if(!Directory.Exists(folder))return default;
        Ensure(path);
        if(publish)BackfillLegacyAttachments(path);
        using var db=Open(path);
        int imported=0,errors=0,conflicts=0;
        var deleted=DeletedAssets(db);
        var existing=new HashSet<string>(StringComparer.Ordinal);
        using(var c=Cmd(db,null,"SELECT asset_id FROM instrument"))using(var r=c.ExecuteReader())while(r.Read())existing.Add(Key(r.GetString(0)));
        var historical=new HashSet<string>(StringComparer.Ordinal);
        void Detail(string message){if(diagnostics!=null&&diagnostics.Count<100)diagnostics.Add(message);}
        var seen=new HashSet<string>();
        var outgoing=new List<(string Hash,byte[] Data)>();
        using(var c=Cmd(db,null,"SELECT digest,outgoing,payload FROM dev_changes"))
        using(var r=c.ExecuteReader()){
            while(r.Read()){
                var hash=r.GetString(0);seen.Add(hash);
                if(publish&&r.GetBoolean(1))outgoing.Add((hash,(byte[])r.GetValue(2)));
            }
        }
        foreach(var (hash,data) in outgoing){
            try{
                if(Digest(data)!=hash)throw new InvalidDataException();
                var target=ExchangePath(folder,hash+".json",true);
                var change=JsonSerializer.Deserialize<Change>(data)!;
                if(change.Document is {} doc){
                    var blob=ExchangePath(folder,doc.Hash+".bin",true);
                    if(!File.Exists(blob))PublishBytes(blob,GetBlob(db,change));
                }
                PublishBytes(target,data);
            }catch(Exception){errors++;}
        }
        var changes=new List<(string Hash,Change Item,byte[] Payload)>();
        foreach(var file in ExchangeFiles(folder,"*.json")){
            var hash=Path.GetFileNameWithoutExtension(file);
            if(seen.Contains(hash))continue;
            try{
                var payload=Verified(file,hash,131072);
                var change=JsonSerializer.Deserialize<Change>(payload);
                if(change?.Target==null||new object?[]{change.Edit,change.Calibration,change.Document,change.Revoke,change.FullEdit,change.Note,change.Review}.Count(x=>x!=null)!=1)
                    throw new InvalidDataException();
                if(!publish&&change.Target.Department!=department&&change.FullEdit?.After.Details.Department!=department)continue;
                var asset=Key(change.Target.Asset);
                if(deleted.Contains(asset)||(sharedDeleted?.Contains(asset)==true&&!existing.Contains(asset))){historical.Add(asset);continue;}
                changes.Add((hash,change,payload));
            }catch(Exception){errors++;}
        }
        if(historical.Count>0)Detail("Historické zmeny vynechané pre evidované odstránenie (bez mazania): "+string.Join(", ",historical.Order().Take(100)));
        // Resolve parent revisions first, regardless of OneDrive delivery order.
        var forks=changes.Where(x=>x.Item.Edit!=null||x.Item.FullEdit!=null)
            .GroupBy(x=>(x.Item.Target.Asset,x.Item.Edit?.Before.Revision??x.Item.FullEdit!.Before.Revision)).Where(g=>g.Count()>1).Select(g=>g.Key).ToHashSet();
        var dates=changes.Where(x=>x.Item.Calibration!=null)
            .GroupBy(x=>(x.Item.Target,x.Item.Calibration!.Date)).Where(g=>g.Count()>1).Select(g=>g.Key).ToHashSet();
        var deferred=new List<(string Hash,Change Item,byte[] Payload)>();
        var pending=changes.OrderBy(x=>x.Item.Document!=null).ThenBy(x=>x.Item.Calibration?.Date).ToList();
        do{
            deferred.Clear();
            foreach(var (hash,change,payload) in pending){
                try{
                    var asset=change.Target.Asset;
                    byte[]? bytes=null;
                    if(change.Document is {} file){
                        if(file.Hash.Length!=64||!file.Hash.All(Uri.IsHexDigit))throw new InvalidDataException();
                        bytes=Verified(ExchangePath(folder,file.Hash+".bin",false),file.Hash,MaxAttachment);
                    }
                    using var tx=db.BeginTransaction();
                    var revision=change.Edit?.Before.Revision??change.FullEdit?.Before.Revision;
                    if(revision!=null){
                        if(forks.Contains((asset,revision)))throw new InvalidOperationException("Súbežné úpravy rovnakého meradla.");
                        if(ReadProfile(db,tx,asset).Revision!=revision){deferred.Add((hash,change,payload));continue;}
                    }
                    if(Identify(db,tx,asset)!=change.Target && !((change.Note!=null||change.Review!=null)&&KnownFormerIdentity(db,tx,change.Target))){
                        if(pending.Any(e=>e.Hash!=hash&&e.Item.Target.Asset==asset&&e.Item.FullEdit!=null)){deferred.Add((hash,change,payload));continue;}
                        throw new InvalidOperationException("Identita meradla (oddelenie alebo sériové číslo) sa nezhoduje.");
                    }
                    if(change.Edit is {} edit){
                        ApplyEdit(db,tx,asset,edit,true);
                    }else if(change.FullEdit is {} full){
                        if(ReadFullProfile(db,tx,asset)!=full.Before&&pending.Any(e=>e.Hash!=hash&&e.Item.Target.Asset==asset&&e.Item.Calibration!=null)){deferred.Add((hash,change,payload));continue;}
                        ApplyFullEdit(db,tx,asset,full,true);
                    }else if(change.Note is {} note)ApplyNote(db,tx,asset,note);
                    else if(change.Review is {} review){
                        if((ReadManualReview(db,tx,asset)?.Id??"")!=review.Previous&&pending.Any(e=>e.Hash!=hash&&e.Item.Target.Asset==asset&&e.Item.Review?.Id==review.Previous)){deferred.Add((hash,change,payload));continue;}
                        ApplyManualReview(db,tx,asset,review);
                    }
                    else if(change.Calibration is {} cal){
                        if(cal.Asset!=asset||dates.Contains((change.Target,cal.Date)))throw new InvalidOperationException("Rozdielna identita alebo súbežné kalibrácie.");
                        using var c=Cmd(db,tx,"SELECT COUNT(*) FROM calibration c JOIN instrument i ON i.id=c.instrument_id WHERE i.asset_id=$a AND c.calibration_date=$d",
                            ("$a",asset),("$d",cal.Date.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture)));
                        if(Convert.ToInt64(c.ExecuteScalar())!=0)throw new InvalidOperationException("Kalibrácia s týmto dátumom už existuje.");
                        StoreCalibration(db,tx,cal,true);
                    }else if(change.Revoke is {} revoke)ApplyRevocation(db,tx,asset,revoke,true);
                    else ImportFile(db,tx,asset,change.Document!,bytes!);
                    Track(db,tx,change,true,hash,payload);
                    tx.Commit();imported++;
                }catch(InvalidOperationException ex){conflicts++;affected?.Add(change.Target.Asset);Detail(change.Target.Asset+": "+ex.Message);}
                catch(Exception ex){errors++;affected?.Add(change.Target.Asset);Detail(change.Target.Asset+": "+ex.GetType().Name+" – "+ex.Message);}
            }
            if(deferred.Count==pending.Count){
                conflicts+=deferred.Count;
                foreach(var entry in deferred){affected?.Add(entry.Item.Target.Asset);Detail(entry.Item.Target.Asset+": čaká na predchádzajúcu revíziu úpravy.");}
                break;
            }
            pending=deferred.ToList();
        }while(pending.Count>0);
        return new(imported,conflicts,errors);
    }
}

