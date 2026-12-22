using Microsoft.Data.Sqlite;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace CckMc.Desktop;
internal sealed partial class MainWindow
{
    string currentDbStatus="Aktuálna DB: spoločný režim zatiaľ nenastavený.";
    string currentDbDetails="",branchMergeDetails="";
    int currentDbReviewCount;
    sealed record DbRevision(string Author,DateTimeOffset At,string FileHash,string State,string[] Parents);
    sealed record DbHead(string Id,DbRevision Value);
    sealed record DbCheckpoint(string Revision,string State,string Library);
    static string CurrentFolder(string shared)=>Path.Combine(shared,"Database","Current-v2");
    static string CurrentPolicy(string shared)=>Path.Combine(shared,"Sync","current-db-policy-v2.json");
    string CheckpointPath=>Path.Combine(DataDirectory,"current-db-checkpoint.json");
    static string HashBytes(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes));
    static string HashFile(string path){using var stream=File.OpenRead(path);return Convert.ToHexString(SHA256.HashData(stream));}
    static bool IsHash(string? value)=>value is {Length:64}&&value.All(c=>c is >= '0' and <= '9' or >= 'A' and <= 'F');
    static string RevisionFile(string folder,string id)=>Path.Combine(folder,id+".json");
    static string PayloadFile(string folder,string hash)=>Path.Combine(folder,hash+".db");

    // Include all persistent logical tables, not only counts or visible instrument fields.
    // Technical export counters are local and do not determine the current revision.
    static string DatabaseState(string path)
    {
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=path,Mode=SqliteOpenMode.ReadOnly,Pooling=false}.ToString());
        db.Open();using var tx=db.BeginTransaction(deferred:true);
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void Append(string text)=>hash.AppendData(Encoding.UTF8.GetBytes(text+"\n"));
        var tables=new List<(string Name,string Schema)>();
        using(var c=db.CreateCommand()){
            c.Transaction=tx;c.CommandText="SELECT name,sql FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%' AND name<>'local_excel_sync' ORDER BY name";
            using var r=c.ExecuteReader();while(r.Read())tables.Add((r.GetString(0),r.GetString(1)));
        }
        foreach(var (name,schema) in tables){
            Append(JsonSerializer.Serialize(new[]{name,schema}));
            using var c=db.CreateCommand();c.Transaction=tx;c.CommandText="SELECT * FROM \""+name.Replace("\"","\"\"")+"\"";
            using var r=c.ExecuteReader();var rows=new List<string>();
            while(r.Read()){
                var values=new string?[r.FieldCount];
                for(int i=0;i<values.Length;i++){
                    var value=r.GetValue(i);
                    values[i]=value switch{DBNull=>null,byte[] blob=>"blob:"+HashBytes(blob),
                        long n=>"int:"+n.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        double n=>"real:"+n.ToString("R",System.Globalization.CultureInfo.InvariantCulture),
                        _=>"text:"+Convert.ToString(value,System.Globalization.CultureInfo.InvariantCulture)};
                }
                rows.Add(HashBytes(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(values))));
            }
            foreach(var row in rows.Order(StringComparer.Ordinal))Append(row);
        }
        tx.Commit();return Convert.ToHexString(hash.GetHashAndReset());
    }
    static void CheckDatabaseCopy(string path)
    {
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=path,Mode=SqliteOpenMode.ReadOnly,Pooling=false}.ToString());
        db.Open();using var c=db.CreateCommand();c.CommandText="PRAGMA integrity_check";
        using(var r=c.ExecuteReader())if(!r.Read()||r.GetString(0)!="ok"||r.Read())throw new InvalidDataException("Integrita spoločnej DB zlyhala.");
        c.CommandText="SELECT count(*) FROM instrument";c.ExecuteScalar();
        c.CommandText="PRAGMA foreign_key_check";using var fk=c.ExecuteReader();if(fk.Read())throw new InvalidDataException("Porušené väzby spoločnej DB.");
    }
    static void WriteImmutable(string target,byte[] bytes)
    {
        if(File.Exists(target)){
            if(!File.ReadAllBytes(target).SequenceEqual(bytes))throw new InvalidDataException("Kolízia spoločného súboru.");
            return;
        }
        var pending=target+"."+Guid.NewGuid().ToString("N")+".pending";
        try{File.WriteAllBytes(pending,bytes);try{File.Move(pending,target);}catch(IOException) when(File.Exists(target)){
            if(!File.ReadAllBytes(target).SequenceEqual(bytes))throw;
        }}finally{if(File.Exists(pending))File.Delete(pending);}
    }
    static Dictionary<string,DbRevision> ReadRevisions(string folder)
    {
        var all=new Dictionary<string,DbRevision>(StringComparer.Ordinal);
        if(!Directory.Exists(folder))return all;
        foreach(var path in Directory.EnumerateFiles(folder,"*.json")){
            if(all.Count>=20000)throw new InvalidDataException("Príliš veľa revízií. Vyžaduje sa riadená archivácia.");
            var id=Path.GetFileNameWithoutExtension(path);
            if(!IsHash(id)||new FileInfo(path).Length>65536)throw new InvalidDataException("Neplatná revízia: "+id);
            var bytes=File.ReadAllBytes(path);
            if(HashBytes(bytes)!=id)throw new InvalidDataException("Kontrolný súčet revízie nesedí.");
            var m=JsonSerializer.Deserialize<DbRevision>(bytes);
            if(m==null||!Guid.TryParseExact(m.Author,"N",out _)||!IsHash(m.FileHash)||!IsHash(m.State)||m.Parents==null||
                m.Parents.Length>100||m.Parents.Any(x=>!IsHash(x)||x==id)||m.Parents.Distinct().Count()!=m.Parents.Length)
                throw new InvalidDataException("Neplatné údaje revízie.");
            all.Add(id,m);
        }
        if(all.Values.SelectMany(x=>x.Parents).Any(p=>!all.ContainsKey(p)))
            throw new IOException("OneDrive ešte nedoručil všetky predchádzajúce revízie.");
        // The graph must be acyclic even for a malformed or incomplete exchange.
        var done=new HashSet<string>();var waiting=new HashSet<string>(all.Keys);
        while(waiting.Count>0){
            var ready=waiting.Where(id=>all[id].Parents.All(done.Contains)).ToArray();
            if(ready.Length==0)throw new InvalidDataException("Neplatná história revízií.");
            foreach(var id in ready){waiting.Remove(id);done.Add(id);}
        }
        return all;
    }
    static DbHead[] Heads(Dictionary<string,DbRevision> all)
    {
        var ancestors=all.Values.SelectMany(x=>x.Parents).ToHashSet(StringComparer.Ordinal);
        return all.Where(x=>!ancestors.Contains(x.Key)).Select(x=>new DbHead(x.Key,x.Value))
            .OrderByDescending(x=>x.Value.At).ThenBy(x=>x.Id,StringComparer.Ordinal).ToArray();
    }
    static bool Descends(Dictionary<string,DbRevision> all,string newer,string older)
    {
        var pending=new Stack<string>();var seen=new HashSet<string>();pending.Push(newer);
        while(pending.TryPop(out var id)){
            if(id==older)return true;
            if(seen.Add(id)&&all.TryGetValue(id,out var m))foreach(var parent in m.Parents)pending.Push(parent);
        }
        return false;
    }
    static bool SafeFollow(Dictionary<string,DbRevision> all,DbHead head,DbCheckpoint? prior,string? local)
        => local==null||local==head.Value.State||
            prior!=null&&prior.State==local&&Descends(all,head.Id,prior.Revision);
    string LibraryIdentity(string shared)
    {
        // Each installation remembers its own mapping; a changed mapping invalidates the checkpoint.
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(shared)).ToUpperInvariant();
    }
    DbCheckpoint? ReadCheckpoint(string shared)
    {
        if(!File.Exists(CheckpointPath))return null;
        var p=JsonSerializer.Deserialize<DbCheckpoint>(File.ReadAllText(CheckpointPath));
        if(p==null||!IsHash(p.Revision)||!IsHash(p.State)||p.Library!=LibraryIdentity(shared))return null;
        return p;
    }
    void SaveCheckpoint(string folder,string shared,DbHead head)
    {
        Directory.CreateDirectory(folder);
        AtomicText(Path.Combine(folder,"current-db-checkpoint.json"),JsonSerializer.Serialize(new DbCheckpoint(head.Id,head.Value.State,LibraryIdentity(shared))));
    }
    bool CurrentDbEnabled(string shared)
    {
        if(sharedUsers==null||CurrentRole is not ("admin" or "workshop")||!CanWrite||!ExchangeEnabled(shared,Database))return false;
        var file=CurrentPolicy(shared);
        return File.Exists(file)&&sharedUsers.ReadCurrentDbPolicy(File.ReadAllText(file));
    }
    async Task ConfigureCurrentDb()
    {
        CheckDataIdle();var shared=RequireSyncFolder();
        if(sharedUsers==null||!sharedUsers.HasAdmin)throw new UnauthorizedAccessException("Vyžaduje sa spoločný správca.");
        if(!ExchangeEnabled(shared,Database)){UiLanguage.Message(this,"Najprv zapnite výmenu pre všetky PC.");return;}
        bool enabled=CurrentDbEnabled(shared);
        if(UiLanguage.Message(this,enabled?"Vypnúť spoločné revízie DB pre všetky PC?":
            "Zapnúť automatickú výmenu celých aktuálnych DB pre všetky pracovné PC? Každý oprávnený PC môže publikovať. Iba schválené anonymizované DEV dáta; DB vrátane histórie a príloh bude dostupná osobám s prístupom k úložisku.",
            "Aktuálna DB",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
        var file=CurrentPolicy(shared);Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        busy=true;
        try{
            if(!enabled){
                var all=await Task.Run(()=>ReadRevisions(CurrentFolder(shared)));
                if(all.Count==0){
                    if(!File.Exists(Database))throw new InvalidOperationException("Najprv načítajte a skontrolujte východiskovú evidenciu.");
                    LocalRecords.Ensure(Database);LocalRecords.EnsureReceipts(Database);
                    var first=await PublishRevision(shared,Database,[]);
                    SaveCheckpoint(DataDirectory,shared,first);
                }
            }
            AtomicText(file,sharedUsers.SignCurrentDbPolicy(!enabled));
        }finally{busy=false;}
        await RefreshSharedNow();
    }
    async Task<DbHead> PublishRevision(string shared,string source,string[] parents)
    {
        var id=WorkstationId();var folder=CurrentFolder(shared);
        return await Task.Run(()=>{
            Directory.CreateDirectory(folder);
            var temp=Path.Combine(Path.GetTempPath(),"vck-current-"+Guid.NewGuid().ToString("N")+".db");
            try{
                using(var src=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=source,Mode=SqliteOpenMode.ReadOnly,Pooling=false}.ToString()))
                using(var dst=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=temp,Pooling=false}.ToString())){
                    src.Open();dst.Open();src.BackupDatabase(dst);
                }
                CheckDatabaseCopy(temp);
                var digest=HashFile(temp);var state=DatabaseState(temp);
                var payload=PayloadFile(folder,digest);var pending=payload+"."+Guid.NewGuid().ToString("N")+".pending";
                try{
                    if(!File.Exists(payload)){
                        File.Copy(temp,pending,false);
                        try{File.Move(pending,payload,false);}catch(IOException) when(File.Exists(payload)){}
                    }
                    if(HashFile(payload)!=digest)throw new InvalidDataException("Obsah publikovanej DB nesedí.");
                }finally{if(File.Exists(pending))File.Delete(pending);}
                var manifest=new DbRevision(id,DateTimeOffset.UtcNow,digest,state,parents.Distinct().Order(StringComparer.Ordinal).ToArray());
                var bytes=JsonSerializer.SerializeToUtf8Bytes(manifest);var revision=HashBytes(bytes);
                WriteImmutable(RevisionFile(folder,revision),bytes);
                return new DbHead(revision,manifest);
            }finally{if(File.Exists(temp))File.Delete(temp);}
        });
    }
    async Task<bool> AdoptRevision(string shared,DbHead head,string? local)
    {
        var old=Database;var payload=PayloadFile(CurrentFolder(shared),head.Value.FileHash);
        if(!File.Exists(payload)){currentDbStatus="Aktuálna DB: čaká na doručenie súboru OneDrive.";return false;}
        if(local==head.Value.State){
            if(await Task.Run(()=>HashFile(payload))!=head.Value.FileHash)throw new InvalidDataException("Kontrolný súčet DB nesedí.");
            SaveCheckpoint(DataDirectory,shared,head);
            currentDbStatus="Aktuálna DB: zhodná revízia "+head.Id[..8]+". Cloudové doručenie ďalším PC nie je týmto potvrdené.";
            return false;
        }
        var folder=ValidateLocalDirectory(Path.Combine(root,"dataset-"+Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(folder);var target=Path.Combine(folder,"VCK-MC.db");bool switched=false;
        try{
            await Task.Run(()=>{
                File.Copy(payload,target,false);
                if(HashFile(target)!=head.Value.FileHash)throw new InvalidDataException("Kontrolný súčet DB nesedí.");
                CheckDatabaseCopy(target);
                if(DatabaseState(target)!=head.Value.State)throw new InvalidDataException("Obsah DB nesedí s revíziou.");
            });
            if(Database!=old||local!=(File.Exists(old)?await Task.Run(()=>DatabaseState(old)):null))
                throw new InvalidOperationException("Lokálna evidencia sa medzitým zmenila.");
            var current=await Task.Run(()=>Heads(ReadRevisions(CurrentFolder(shared))));
            if(!current.Any(x=>x.Id==head.Id)||current.Any(x=>x.Value.State!=head.Value.State))
                throw new InvalidOperationException("Medzitým doručená iná revízia; načítanie zastavené.");
            SaveCheckpoint(folder,shared,head);
            SaveDataOptions(folder,sharePointLink);switched=true;
            currentDbStatus="Aktuálna DB: načítaná revízia "+head.Id[..8]+". Pôvodná DB zachovaná.";
            return true;
        }finally{if(!switched&&Directory.Exists(folder))Directory.Delete(folder,true);}
    }
    // Before exchanging records, follow only a proven descendant of the last clean revision.
    // Afterwards publish our changes as an immutable child. Concurrent branches never overwrite one another.
    async Task<bool> CurrentDatabaseCycle(string shared,bool publish,int problems)
    {
        currentDbDetails="";currentDbReviewCount=0;
        if(!CurrentDbEnabled(shared)){currentDbStatus="Aktuálna DB: spoločný režim vypnutý alebo nedostupný.";return false;}
        var all=await Task.Run(()=>ReadRevisions(CurrentFolder(shared)));var heads=Heads(all);
        var prior=ReadCheckpoint(shared);var path=Database;
        var local=File.Exists(path)?await Task.Run(()=>DatabaseState(path)):null;
        if(prior!=null&&!all.ContainsKey(prior.Revision)){currentDbStatus="Aktuálna DB: čaká na doručenie známej revízie.";return false;}
        if(heads.Length>0&&heads.Any(x=>x.Value.State!=heads[0].Value.State)){
            currentDbReviewCount=heads.Length;
            currentDbStatus=$"Aktuálna DB: {heads.Length} rozdielnych súbežných revízií. Zmeny zachované; vyžaduje sa kontrola.";
            var info=string.Join("\r\n",heads.Select(h=>"• "+h.Id[..8]+" | "+h.Value.At.ToLocalTime().ToString("dd.MM.yyyy HH:mm:ss")+" | autor/PC "+h.Value.Author+" | stav "+h.Value.State[..8]+(h.Value.State==local?" (zhodný s lokálnou DB)":" (odlišný od lokálnej DB)")+" | "+(File.Exists(PayloadFile(CurrentFolder(shared),h.Value.FileHash))?"súbor dostupný":"čaká na OneDrive")));
            currentDbDetails="Súbežné revízie:\r\n"+info;
            if(publish&&problems==0&&local!=null&&prior!=null){
                if(await TryJoinReplayedBranches(shared,all,heads,path,local)){currentDbDetails="";currentDbReviewCount=0;return true;}
                currentDbDetails+="\r\n\r\nDôvod nezlúčenia:\r\n"+branchMergeDetails;
            }else currentDbDetails+="\r\n\r\nBezpečné automatické zlúčenie neprebehlo: "+(problems>0?"najprv vyriešte chyby výmeny":prior==null?"chýba lokálna východisková revízia":local==null?"lokálna DB nie je dostupná":"chýba oprávnenie na publikovanie")+".";
            currentDbDetails+="\r\nŽiadna vetva nebola zahodená. Zhodný počet meradiel neznamená zhodu celej DB.";
            // Preserve a newly changed branch once, even during a conflict.
            if(publish&&problems==0&&local!=null&&prior!=null&&local!=prior.State){
                var child=await PublishRevision(shared,path,[prior.Revision]);SaveCheckpoint(DataDirectory,shared,child);
            }
            return false;
        }
        if(heads.Length>0){
            var head=heads.FirstOrDefault(x=>prior!=null&&Descends(all,x.Id,prior.Revision))??heads[0];
            if(publish&&problems==0&&heads.Length>1&&local==head.Value.State){
                // Same complete state, different publication branches: join without uploading another DB payload.
                var canonical=heads.OrderBy(x=>x.Id,StringComparer.Ordinal).First().Value;
                var payload=PayloadFile(CurrentFolder(shared),canonical.FileHash);
                if(await Task.Run(()=>HashFile(payload))!=canonical.FileHash)throw new InvalidDataException("Kontrolný súčet DB nesedí.");
                // Deterministic manifest: two PCs joining the same heads produce one revision ID.
                var joined=canonical with{At=heads.Max(x=>x.Value.At),Parents=heads.Select(x=>x.Id).Order(StringComparer.Ordinal).ToArray()};
                var bytes=JsonSerializer.SerializeToUtf8Bytes(joined);var joinedId=HashBytes(bytes);
                await Task.Run(()=>WriteImmutable(RevisionFile(CurrentFolder(shared),joinedId),bytes));
                SaveCheckpoint(DataDirectory,shared,new DbHead(joinedId,joined));
                currentDbStatus="Synchronization Engine: zjednotené rovnaké revízie "+joinedId[..8]+".";
                return false;
            }
            if(SafeFollow(all,head,prior,local)){
                if(problems>0&&local!=head.Value.State){currentDbStatus="Aktuálna DB: konflikty výmeny, prevzatie pozastavené.";return false;}
                return await AdoptRevision(shared,head,local);
            }
            if(prior==null){currentDbStatus="Aktuálna DB: prvé pripojenie s odlišnými lokálnymi údajmi. Správca musí potvrdiť východiskovú revíziu.";return false;}
            if(local==prior.State){currentDbStatus="Aktuálna DB: neporovnateľná história; lokálna DB zachovaná.";return false;}
            if(publish&&problems==0&&local!=null){
                var child=await PublishRevision(shared,path,[prior.Revision]);SaveCheckpoint(DataDirectory,shared,child);
                currentDbStatus="Aktuálna DB: publikovaná nová revízia "+child.Id[..8]+".";
            }else currentDbStatus="Aktuálna DB: lokálne zmeny čakajú na bezpečné publikovanie.";
            return false;
        }
        currentDbStatus="Aktuálna DB: čaká na prvú platnú revíziu od správcu (OneDrive).";
        return false;
    }
    async Task ChooseCurrentBaseline()
    {
        CheckDataIdle();var shared=RequireSyncFolder();
        if(!CurrentDbEnabled(shared))throw new InvalidOperationException("Najprv zapnite aktuálnu DB pre všetky PC.");
        var all=await Task.Run(()=>ReadRevisions(CurrentFolder(shared)));var heads=Heads(all);
        if(heads.Length==0){UiLanguage.Message(this,"Zatiaľ neexistuje aktuálna revízia.");return;}
        if(heads.Any(x=>x.Value.State!=heads[0].Value.State)){
            UiLanguage.Message(this,"Existujú súbežné rozdielne revízie. Najprv porovnajte a zlúčte zmeny; automatický výber podľa dátumu by mohol stratiť údaje.");return;
        }
        var head=heads[0];var path=Database;var local=File.Exists(path)?await Task.Run(()=>DatabaseState(path)):null;
        if(UiLanguage.Message(this,"Prevziať aktuálnu revíziu "+head.Id[..8]+" z "+head.Value.At.ToLocalTime().ToString("dd.MM.yyyy HH:mm:ss")+"? Súčasná lokálna DB zostane v pôvodnom priečinku. Pred potvrdením skontrolujte nezlúčené zmeny.",
            "Východisková DB",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
        busy=true;
        try{await AdoptRevision(shared,head,local);}
        finally{busy=false;}
        Navigate("Dashboard");
    }
    static void VerifyCurrentRevisions()
    {
        string a=new('A',64),b=new('B',64),c=new('C',64),f=new('F',64);
        var id=Guid.NewGuid().ToString("N");var now=DateTimeOffset.UtcNow;
        var all=new Dictionary<string,DbRevision>{{a,new(id,now,f,a,[])},{b,new(id,now,f,b,[a])}};
        var prior=new DbCheckpoint(a,a,"test");var head=Heads(all).Single();
        if(head.Id!=b||!SafeFollow(all,head,prior,a)||SafeFollow(all,head,prior,c)||SafeFollow(all,head,null,a)||!SafeFollow(all,head,null,null))
            throw new Exception("Current revision follow regression");
        all[c]=new(id,now,f,c,[a]);
        if(Heads(all).Length!=2||Descends(all,b,c))throw new Exception("Concurrent revision regression");
        var root=Path.Combine(Path.GetTempPath(),"vck-revision-test-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        try{
            var dbPath=Path.Combine(root,"sample.db");LocalRecords.Ensure(dbPath,true);
            var state=DatabaseState(dbPath);
            using(var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=dbPath,Pooling=false}.ToString())){db.Open();using var cmd=db.CreateCommand();
                cmd.CommandText="UPDATE local_excel_sync SET published=1";cmd.ExecuteNonQuery();}
            if(DatabaseState(dbPath)!=state)throw new Exception("Export counter changed DB revision");
            using(var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=dbPath,Pooling=false}.ToString())){db.Open();using var cmd=db.CreateCommand();
                cmd.CommandText="INSERT INTO department(name,normalized_name) VALUES('Demo','DEMO')";cmd.ExecuteNonQuery();}
            if(DatabaseState(dbPath)==state)throw new Exception("Data change not detected");
            CheckDatabaseCopy(dbPath);
        }finally{Directory.Delete(root,true);}
    }
}
