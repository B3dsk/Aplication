using Microsoft.Data.Sqlite;
using System.Text.Json;
namespace CckMc.Desktop;
internal sealed partial class MainWindow
{
    // Synchronization Engine: verify that journal replay already incorporated every
    // branch delta before joining the immutable revision graph. Never resolve a
    // business conflict by a workstation clock or by the highest record count.
    sealed record MergeTable(string Schema,Dictionary<string,string> Rows,string[]? Columns=null,Dictionary<string,string[]>? Values=null);
    static string QuoteIdentifier(string value)=>"\""+value.Replace("\"","\"\"")+"\"";
    static string RowValue(object value)=>value switch{
        DBNull=>"null",byte[] b=>"blob:"+HashBytes(b),
        long n=>"int:"+n.ToString(System.Globalization.CultureInfo.InvariantCulture),
        double n=>"real:"+n.ToString("R",System.Globalization.CultureInfo.InvariantCulture),
        _=>"text:"+Convert.ToString(value,System.Globalization.CultureInfo.InvariantCulture)};
    static Dictionary<string,MergeTable> ReadMergeTables(string path)
    {
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=path,Mode=SqliteOpenMode.ReadOnly,Pooling=false}.ToString());
        db.Open();using var tx=db.BeginTransaction(deferred:true);
        var tables=new Dictionary<string,MergeTable>(StringComparer.Ordinal);
        var definitions=new List<(string Name,string Schema)>();
        using(var c=db.CreateCommand()){
            c.Transaction=tx;c.CommandText="SELECT name,sql FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%' AND name NOT IN ('audit_log','local_excel_sync') ORDER BY name";
            using var r=c.ExecuteReader();while(r.Read())definitions.Add((r.GetString(0),r.GetString(1)));
        }
        foreach(var (name,schema) in definitions){
            var pk=new SortedDictionary<int,int>();var columns=new List<string>();
            using(var c=db.CreateCommand()){
                c.Transaction=tx;c.CommandText="PRAGMA table_info("+QuoteIdentifier(name)+")";
                using var r=c.ExecuteReader();while(r.Read()){
                    var index=r.GetInt32(0);columns.Add(r.GetString(1));
                    if(r.GetInt32(5)>0)pk.Add(r.GetInt32(5),index);
                }
            }
            if(pk.Count==0)throw new InvalidDataException("Tabuľka bez stabilného kľúča: "+name);
            var rows=new Dictionary<string,string>(StringComparer.Ordinal);
            var fieldValues=new Dictionary<string,string[]>(StringComparer.Ordinal);
            using(var c=db.CreateCommand()){
                c.Transaction=tx;c.CommandText="SELECT * FROM "+QuoteIdentifier(name);
                using var r=c.ExecuteReader();while(r.Read()){
                    var values=Enumerable.Range(0,r.FieldCount).Select(i=>RowValue(r.GetValue(i))).ToArray();
                    var key=JsonSerializer.Serialize(pk.Values.Select(i=>values[i]).ToArray());
                    // Local outgoing marker is transport metadata; its union is restored below.
                    if(name is "dev_changes" or "dev_receipt_changes"){
                        int flag=columns.IndexOf("outgoing");if(flag>=0)values[flag]="transport";
                    }
                    var digest=HashBytes(System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(values)));
                    if(!rows.TryAdd(key,digest))throw new InvalidDataException("Duplicitný kľúč tabuľky.");
                    fieldValues.Add(key,values);
                }
            }
            tables.Add(name,new(schema,rows,columns.ToArray(),fieldValues));
        }
        tx.Commit();return tables;
    }
    static bool ContainsBranchDelta(Dictionary<string,MergeTable> baseline,Dictionary<string,MergeTable> branch,Dictionary<string,MergeTable> candidate,ICollection<string>? details=null)
    {
        bool ok=true;
        void Report(string message){ok=false;if(details!=null&&details.Count<40)details.Add(message);}
        foreach(var name in baseline.Keys.Union(branch.Keys,StringComparer.Ordinal)){
            if(!branch.TryGetValue(name,out var b)||!candidate.TryGetValue(name,out var c)||b.Schema!=c.Schema){Report(name+": odlišná alebo chýbajúca štruktúra tabuľky.");continue;}
            if(baseline.TryGetValue(name,out var original)&&original.Schema!=b.Schema){Report(name+": zmenená štruktúra oproti spoločnej revízii.");continue;}
            var old=original?.Rows??new Dictionary<string,string>(StringComparer.Ordinal);
            foreach(var key in old.Keys.Union(b.Rows.Keys,StringComparer.Ordinal)){
                old.TryGetValue(key,out var before);b.Rows.TryGetValue(key,out var after);
                if(before==after)continue;
                c.Rows.TryGetValue(key,out var actual);
                if(actual==after)continue;
                string extra="";
                if(b.Values!=null&&c.Values!=null&&b.Columns!=null&&b.Values.TryGetValue(key,out var expected)&&c.Values.TryGetValue(key,out var got)){
                    var changed=b.Columns.Where((_,index)=>index<expected.Length&&index<got.Length&&expected[index]!=got[index]).ToArray();
                    extra="; odlišné polia: "+string.Join(", ",changed);
                    int asset=Array.IndexOf(b.Columns,"asset_id");if(asset<0)asset=Array.IndexOf(b.Columns,"asset");
                    if(asset>=0)extra+="; meradlo: "+expected[asset];
                }
                Report(name+" | kľúč "+key+": "+(after==null?"vetva obsahuje odstránenie, ktoré lokálna DB nepotvrdzuje":actual==null?"lokálne chýba záznam z vetvy":"lokálny záznam sa líši od zmeny vo vetve")+extra);
            }
        }
        return ok;
    }
    static string? CommonRevision(Dictionary<string,DbRevision> all,DbHead[] heads)
    {
        if(heads.Length==0)return null;
        var common=new HashSet<string>(all.Keys,StringComparer.Ordinal);
        foreach(var head in heads){
            var ancestors=new HashSet<string>(StringComparer.Ordinal);var pending=new Stack<string>();pending.Push(head.Id);
            while(pending.TryPop(out var id))if(ancestors.Add(id))foreach(var parent in all[id].Parents)pending.Push(parent);
            common.IntersectWith(ancestors);
        }
        var nonHeads=common.SelectMany(id=>all[id].Parents).ToHashSet(StringComparer.Ordinal);
        var latest=common.Where(id=>!nonHeads.Contains(id)).ToArray();
        return latest.Length==1?latest[0]:null;
    }
    static void CopyVerifiedRevision(string shared,DbHead head,string target)
    {
        var payload=PayloadFile(CurrentFolder(shared),head.Value.FileHash);
        File.Copy(payload,target,false);
        if(HashFile(target)!=head.Value.FileHash)throw new InvalidDataException("Kontrolný súčet vetvy nesedí.");
        CheckDatabaseCopy(target);
        if(DatabaseState(target)!=head.Value.State)throw new InvalidDataException("Obsah vetvy nesedí s manifestom.");
    }
    static void CopySqlite(string source,string target)
    {
        using var src=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=source,Mode=SqliteOpenMode.ReadOnly,Pooling=false}.ToString());
        using var dst=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=target,Pooling=false}.ToString());
        src.Open();dst.Open();src.BackupDatabase(dst);
    }
    static List<string?[]> AuditRows(string path)
    {
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=path,Mode=SqliteOpenMode.ReadOnly,Pooling=false}.ToString());
        db.Open();using var c=db.CreateCommand();
        c.CommandText="SELECT occurred_at,actor,entity_type,entity_key,action,old_value,new_value FROM audit_log ORDER BY id";
        using var r=c.ExecuteReader();var rows=new List<string?[]>();
        while(r.Read())rows.Add(Enumerable.Range(0,7).Select(i=>r.IsDBNull(i)?null:r.GetString(i)).ToArray());
        return rows;
    }
    static void PreserveAuditAndTransport(string candidate,IEnumerable<string> revisions)
    {
        var paths=revisions.ToArray();
        var counts=AuditRows(candidate).GroupBy(x=>JsonSerializer.Serialize(x)).ToDictionary(g=>g.Key,g=>g.Count(),StringComparer.Ordinal);
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=candidate,Pooling=false,ForeignKeys=true}.ToString());
        db.Open();using var tx=db.BeginTransaction();
        foreach(var path in paths){
            var events=AuditRows(path).GroupBy(x=>JsonSerializer.Serialize(x));
            foreach(var group in events){
                int have=counts.GetValueOrDefault(group.Key);int wanted=group.Count();
                if(have>=wanted)continue;
                var row=group.First();
                for(int n=have;n<wanted;n++){
                    using var c=db.CreateCommand();c.Transaction=tx;
                    c.CommandText="INSERT INTO audit_log(occurred_at,actor,entity_type,entity_key,action,old_value,new_value) VALUES($a,$b,$c,$d,$e,$f,$g)";
                    for(int i=0;i<row.Length;i++)c.Parameters.AddWithValue("$"+(char)('a'+i),(object?)row[i]??DBNull.Value);
                    c.ExecuteNonQuery();
                }
                counts[group.Key]=wanted;
            }
            using var source=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=path,Mode=SqliteOpenMode.ReadOnly,Pooling=false}.ToString());source.Open();
            foreach(var table in new[]{"dev_changes","dev_receipt_changes"}){
                using var exists=source.CreateCommand();exists.CommandText="SELECT count(*) FROM sqlite_master WHERE type='table' AND name=$n";exists.Parameters.AddWithValue("$n",table);
                if(Convert.ToInt32(exists.ExecuteScalar())==0)continue;
                using var keys=source.CreateCommand();keys.CommandText="SELECT digest FROM "+table+" WHERE outgoing=1";
                using var r=keys.ExecuteReader();while(r.Read()){
                    using var update=db.CreateCommand();update.Transaction=tx;update.CommandText="UPDATE "+table+" SET outgoing=1 WHERE digest=$d";update.Parameters.AddWithValue("$d",r.GetString(0));update.ExecuteNonQuery();
                }
            }
        }
        tx.Commit();
    }
    string lastMergeAttempt="";
    async Task<bool> TryJoinReplayedBranches(string shared,Dictionary<string,DbRevision> all,DbHead[] heads,string path,string local)
    {
        if(heads.Length<2||heads.Length>8){branchMergeDetails="Počet vetiev je mimo rozsahu bezpečného automatického zlúčenia (2–8).";return false;}
        var ancestor=CommonRevision(all,heads);if(ancestor==null){branchMergeDetails="Vetvy nemajú jednoznačnú spoločnú východiskovú revíziu.";return false;}
        var ids=heads.Select(x=>x.Id).Order(StringComparer.Ordinal).ToArray();
        var attempt=shared+"|"+local+"|"+string.Join(",",ids);
        if(attempt==lastMergeAttempt)return false;
        var comparison=new List<string>{"Spoločná východisková revízia: "+ancestor[..8]};
        var temp=Path.Combine(Path.GetTempPath(),"vck-sync-merge-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(temp);
        try{
            var candidate=Path.Combine(temp,"candidate.db");
            bool complete=await Task.Run(()=>{
                CopySqlite(path,candidate);
                if(DatabaseState(candidate)!=local)throw new IOException("Lokálne údaje sa zmenili.");
                var baseline=Path.Combine(temp,"base.db");CopyVerifiedRevision(shared,new DbHead(ancestor,all[ancestor]),baseline);
                var baseRows=ReadMergeTables(baseline);var candidateRows=ReadMergeTables(candidate);
                var files=new List<string>{baseline};
                foreach(var head in heads){
                    var copy=Path.Combine(temp,head.Id+".db");CopyVerifiedRevision(shared,head,copy);
                    var discrepancies=new List<string>();
                    if(!ContainsBranchDelta(baseRows,ReadMergeTables(copy),candidateRows,discrepancies)){
                        comparison.Add("Revízia "+head.Id[..8]+": lokálna DB nepreukazuje všetky jej zmeny.");
                        comparison.AddRange(discrepancies);
                    }
                    files.Add(copy);
                }
                if(comparison.Count>1)return false;
                PreserveAuditAndTransport(candidate,files);
                CheckDatabaseCopy(candidate);
                return true;
            });
            branchMergeDetails=string.Join("\r\n",comparison);
            if(!complete){lastMergeAttempt=attempt;return false;}
            if(Database!=path||await Task.Run(()=>DatabaseState(path))!=local)return false;
            var visible=await Task.Run(()=>Heads(ReadRevisions(CurrentFolder(shared))));
            if(!visible.Select(x=>x.Id).Order(StringComparer.Ordinal).SequenceEqual(ids))return false;
            var merged=await PublishRevision(shared,candidate,ids);
            bool adopted=await AdoptRevision(shared,merged,local);
            if(adopted||merged.Value.State==local){
                currentDbStatus="Synchronization Engine: bezpečne zlúčené "+ids.Length+" revízie "+merged.Id[..8]+".";
                return true;
            }
            return false;
        }finally{if(Directory.Exists(temp))Directory.Delete(temp,true);}
    }
    static void VerifySynchronizationEngine()
    {
        static Dictionary<string,MergeTable> Set(params (string,string)[] rows)=>new(){{"instrument",new("schema",rows.ToDictionary(x=>x.Item1,x=>x.Item2))}};
        var original=Set(("A","old"),("B","old"));var branchA=Set(("A","new"),("B","old"));
        var branchB=Set(("A","old"),("B","new"));var replayed=Set(("A","new"),("B","new"));
        if(!ContainsBranchDelta(original,branchA,replayed)||!ContainsBranchDelta(original,branchB,replayed)||
           ContainsBranchDelta(original,branchA,branchB)||ContainsBranchDelta(original,Set(("A","old")),replayed)||
           !ContainsBranchDelta(original,Set(("A","old")),Set(("A","old"))))
            throw new Exception("Synchronization Engine branch proof failed");
        var dir=Path.Combine(Path.GetTempPath(),"vck-sync-proof-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
        try{
            var a=Path.Combine(dir,"a.db");var b=Path.Combine(dir,"b.db");
            LocalRecords.Ensure(a,true);CopySqlite(a,b);
            var first=ReadMergeTables(a);var second=ReadMergeTables(b);
            if(!ContainsBranchDelta(first,second,first))throw new Exception("Synchronization Engine snapshot proof failed");
            using(var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=b,Pooling=false}.ToString())){
                db.Open();using var c=db.CreateCommand();
                c.CommandText="INSERT INTO audit_log(occurred_at,actor,entity_type,entity_key,action,new_value) VALUES('2026-01-01','tester','instrument','X','test','{}')";c.ExecuteNonQuery();
            }
            PreserveAuditAndTransport(a,[b]);PreserveAuditAndTransport(a,[b]);
            if(AuditRows(a).Count!=1)throw new Exception("Synchronization Engine audit union failed");
        }finally{Directory.Delete(dir,true);}
    }
}
