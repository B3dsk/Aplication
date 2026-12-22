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
        // SQLite-generated numeric IDs can differ across PCs after journal replay.
        // Match known entities by their stable business identity, and normalize all
        // declared foreign keys. Unknown or ambiguous identities remain an error.
        var raw=new Dictionary<string,(string Schema,string[] Columns,int[] Pk,List<string[]> Rows,List<(int Column,string Target)> Fks)>(StringComparer.Ordinal);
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
            var fks=new List<(int Column,string Target)>();
            using(var c=db.CreateCommand()){
                c.Transaction=tx;c.CommandText="PRAGMA foreign_key_list("+QuoteIdentifier(name)+")";
                using var r=c.ExecuteReader();while(r.Read()){
                    if(!r.IsDBNull(4)&&r.GetString(4)=="id")fks.Add((columns.IndexOf(r.GetString(3)),r.GetString(2)));
                }
            }
            var records=new List<string[]>();
            using(var c=db.CreateCommand()){
                c.Transaction=tx;c.CommandText="SELECT * FROM "+QuoteIdentifier(name);
                using var r=c.ExecuteReader();while(r.Read())
                    records.Add(Enumerable.Range(0,r.FieldCount).Select(i=>RowValue(r.GetValue(i))).ToArray());
            }
            raw.Add(name,(schema,columns.ToArray(),pk.Values.ToArray(),records,fks));
        }
        var stable=new Dictionary<string,string[]>(StringComparer.Ordinal){
            ["department"]=["normalized_name"],["instrument"]=["asset_id"],["receipt"]=["receipt_number"],
            ["calibration"]=["instrument_id","calibration_date","certificate_number"],
            ["local_attachment"]=["instrument_id","sha256"]
        };
        var ids=new Dictionary<string,Dictionary<string,string>>(StringComparer.Ordinal);
        // All dependencies of known entities precede those that reference them.
        foreach(var name in new[]{"department","instrument","receipt","calibration","local_attachment"}){
            if(!raw.TryGetValue(name,out var table))continue;
            int id=Array.IndexOf(table.Columns,"id");
            if(id<0||table.Pk.Length!=1||table.Pk[0]!=id)continue;
            var keyColumns=stable[name].Select(x=>Array.IndexOf(table.Columns,x)).ToArray();
            if(keyColumns.Any(x=>x<0))continue;
            var map=new Dictionary<string,string>(StringComparer.Ordinal);var unique=new HashSet<string>(StringComparer.Ordinal);
            foreach(var record in table.Rows){
                var values=keyColumns.Select(column=>{
                    var value=record[column];
                    foreach(var fk in table.Fks.Where(fk=>fk.Column==column))
                        if(ids.TryGetValue(fk.Target,out var other)&&value!="null"){
                            if(!other.TryGetValue(value,out var mapped))throw new InvalidDataException("Neplatná väzba v "+name);
                            value=mapped;
                        }
                    return value;
                }).ToArray();
                var key="key:"+JsonSerializer.Serialize(values);
                // Old imports may contain duplicate calibration keys; fall back to
                // strict physical IDs for that table rather than coalesce records.
                if(!unique.Add(key)){map.Clear();break;}
                map.Add(record[id],key);
            }
            if(map.Count==table.Rows.Count)ids.Add(name,map);
        }
        foreach(var (name,table) in raw){
            var rows=new Dictionary<string,string>(StringComparer.Ordinal);
            var fieldValues=new Dictionary<string,string[]>(StringComparer.Ordinal);
            foreach(var record in table.Rows){
                var values=(string[])record.Clone();
                foreach(var (column,target) in table.Fks){
                    if(!ids.TryGetValue(target,out var map)||values[column]=="null")continue;
                    if(!map.TryGetValue(values[column],out var mapped))throw new InvalidDataException("Neplatná väzba v "+name);
                    values[column]=mapped;
                }
                if(ids.TryGetValue(name,out var own)){
                    int id=Array.IndexOf(table.Columns,"id");values[id]=own[record[id]];
                }
                var key=JsonSerializer.Serialize(table.Pk.Select(i=>values[i]).ToArray());
                // Local outgoing marker is transport metadata; its union is restored below.
                if(name is "dev_changes" or "dev_receipt_changes"){
                    int flag=Array.IndexOf(table.Columns,"outgoing");if(flag>=0)values[flag]="transport";
                }
                var digest=HashBytes(System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(values)));
                if(!rows.TryAdd(key,digest))throw new InvalidDataException("Duplicitný kľúč tabuľky.");
                fieldValues.Add(key,values);
            }
            tables.Add(name,new(table.Schema,rows,table.Columns,fieldValues));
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
                // The replay candidate can contain independent edits on the same
                // instrument. Every field this branch actually changed must match.
                // New/deleted rows and other table types still require exact proof.
                string[]? differing=null;
                if(name=="instrument"&&before!=null&&after!=null&&actual!=null&&original?.Values!=null&&b.Values!=null&&c.Values!=null&&b.Columns!=null&&
                    original.Values.TryGetValue(key,out var oldFields)&&b.Values.TryGetValue(key,out var branchFields)&&c.Values.TryGetValue(key,out var currentFields)&&
                    oldFields.Length==branchFields.Length&&branchFields.Length==currentFields.Length&&b.Columns.Length==branchFields.Length){
                    differing=b.Columns.Where((_,i)=>oldFields[i]!=branchFields[i]&&branchFields[i]!=currentFields[i]).ToArray();
                    if(differing.Length==0)continue;
                }
                string extra="";
                if(b.Values!=null&&c.Values!=null&&b.Columns!=null&&b.Values.TryGetValue(key,out var expected)&&c.Values.TryGetValue(key,out var got)){
                    var changed=differing??b.Columns.Where((_,index)=>index<expected.Length&&index<got.Length&&expected[index]!=got[index]).ToArray();
                    extra="; odlišné polia: "+string.Join(", ",changed);
                    int asset=Array.IndexOf(b.Columns,"asset_id");if(asset<0)asset=Array.IndexOf(b.Columns,"asset");
                    if(asset>=0)extra+="; meradlo: "+expected[asset];
                }
                Report(name+" | kľúč "+key+": "+(after==null?"vetva obsahuje odstránenie, ktoré lokálna DB nepotvrdzuje":actual==null?"lokálne chýba záznam z vetvy":"lokálny záznam sa líši od zmeny vo vetve")+extra);
            }
        }
        return ok;
    }
    // Without a common base, only complete equality proves both sides.
    // In particular, never infer deletions or accept a mere subset of rows.
    static string DisplayMergeValue(string value)
    {
        if(value=="null")return "(NULL)";
        if(value.StartsWith("key:",StringComparison.Ordinal)){
            try{return string.Join(" / ",(JsonSerializer.Deserialize<string[]>(value[4..])??[]).Select(DisplayMergeValue));}
            catch(JsonException){}
        }
        if(value.StartsWith("text:",StringComparison.Ordinal)){
            var raw=value[5..];return raw.Length==0?"(prázdny text)":"„"+raw.Replace("\r","\\r").Replace("\n","\\n").Replace("\t","\\t")+"“";
        }
        if(value.StartsWith("int:",StringComparison.Ordinal))return value[4..];
        if(value.StartsWith("real:",StringComparison.Ordinal))return value[5..];
        return value;
    }
    static string RevisionRowLabel(string key,MergeTable table)
    {
        if(table.Columns!=null&&table.Values!=null&&table.Values.TryGetValue(key,out var values)){
            foreach(var name in new[]{"asset_id","asset","receipt_number"}){
                int column=Array.IndexOf(table.Columns,name);
                if(column>=0&&column<values.Length)return DisplayMergeValue(values[column]);
            }
        }
        try{return string.Join(" / ",(JsonSerializer.Deserialize<string[]>(key)??[]).Select(DisplayMergeValue));}
        catch(JsonException){return key;}
    }
    // Count each differing row once, including rows present only on one side.
    // The automatic check remains strict; the admin view can show actual values.
    static int CompareRevisionTables(Dictionary<string,MergeTable> branch,Dictionary<string,MergeTable> candidate,
        ICollection<string>? details=null,int maxDetails=40,bool includeValues=false)
    {
        int count=0;
        void Record(string message){count++;if(details!=null&&details.Count<maxDetails)details.Add(message);}
        foreach(var name in branch.Keys.Union(candidate.Keys,StringComparer.Ordinal).Order(StringComparer.Ordinal)){
            bool hasBranch=branch.TryGetValue(name,out var b),hasLocal=candidate.TryGetValue(name,out var c);
            if(!hasBranch||!hasLocal||b!.Schema!=c!.Schema){
                Record(name+": "+(!hasBranch?"tabuľka iba v lokálnej DB":!hasLocal?"tabuľka iba vo vetve":"odlišná štruktúra tabuľky"));continue;
            }
            foreach(var key in b.Rows.Keys.Union(c.Rows.Keys,StringComparer.Ordinal).Order(StringComparer.Ordinal)){
                b.Rows.TryGetValue(key,out var remote);c.Rows.TryGetValue(key,out var local);
                if(remote==local)continue;
                var label=name+" | "+RevisionRowLabel(key,remote!=null?b:c);
                if(remote==null||local==null){
                    var which=remote==null?c:b;
                    string text=label+": "+(remote==null?"záznam iba v lokálnej DB":"záznam iba vo vetve");
                    if(includeValues&&details!=null&&details.Count<maxDetails&&which.Columns!=null&&which.Values!=null&&which.Values.TryGetValue(key,out var values))
                        text+="\r\n    "+string.Join("\r\n    ",which.Columns.Select((column,index)=>column+" = "+DisplayMergeValue(values[index])));
                    Record(text);continue;
                }
                string difference=label+": obsah záznamu sa líši";
                if(b.Columns!=null&&b.Values!=null&&c.Values!=null&&b.Values.TryGetValue(key,out var bv)&&c.Values.TryGetValue(key,out var cv)){
                    var indexes=Enumerable.Range(0,Math.Min(b.Columns.Length,Math.Min(bv.Length,cv.Length))).Where(index=>bv[index]!=cv[index]).ToArray();
                    difference+="; odlišné polia: "+string.Join(", ",indexes.Select(index=>b.Columns[index]));
                    if(includeValues&&details!=null&&details.Count<maxDetails)
                        difference+="\r\n    "+string.Join("\r\n    ",indexes.Select(index=>b.Columns[index]+": lokálna = "+DisplayMergeValue(cv[index])+" | vetva = "+DisplayMergeValue(bv[index])));
                }
                Record(difference);
            }
        }
        return count;
    }
    static bool EquivalentMergeTables(Dictionary<string,MergeTable> branch,Dictionary<string,MergeTable> candidate,ICollection<string>? details=null)
        =>CompareRevisionTables(branch,candidate,details)==0;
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
        var ancestor=CommonRevision(all,heads);
        var ids=heads.Select(x=>x.Id).Order(StringComparer.Ordinal).ToArray();
        var attempt=shared+"|"+local+"|"+string.Join(",",ids);
        if(attempt==lastMergeAttempt)return false;
        var comparison=new List<string>{ancestor==null?"Vetvy nemajú jednoznačnú spoločnú východiskovú revíziu. Overuje sa úplná obsahová zhoda.":"Spoločná východisková revízia: "+ancestor[..8]};
        var temp=Path.Combine(Path.GetTempPath(),"vck-sync-merge-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(temp);
        try{
            var candidate=Path.Combine(temp,"candidate.db");
            bool complete=await Task.Run(()=>{
                CopySqlite(path,candidate);
                if(DatabaseState(candidate)!=local)throw new IOException("Lokálne údaje sa zmenili.");
                Dictionary<string,MergeTable>? baseRows=null;
                var candidateRows=ReadMergeTables(candidate);
                var files=new List<string>();
                if(ancestor!=null){
                    var baseline=Path.Combine(temp,"base.db");CopyVerifiedRevision(shared,new DbHead(ancestor,all[ancestor]),baseline);
                    baseRows=ReadMergeTables(baseline);files.Add(baseline);
                }
                foreach(var head in heads){
                    var copy=Path.Combine(temp,head.Id+".db");CopyVerifiedRevision(shared,head,copy);
                    var discrepancies=new List<string>();
                    var branchRows=ReadMergeTables(copy);
                    if(!(baseRows==null?EquivalentMergeTables(branchRows,candidateRows,discrepancies):ContainsBranchDelta(baseRows,branchRows,candidateRows,discrepancies))){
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
    // Explicit, audited recovery for disconnected revision roots. No branch or
    // snapshot is deleted; the administrator acknowledges that the selected
    // local dataset becomes authoritative for the active shared revision.
    async Task ReconcileCurrentBranches()
    {
        RequireAdmin();CheckDataIdle();
        var shared=RequireSyncFolder();var path=Database;
        if(!CurrentDbEnabled(shared)||!File.Exists(path))throw new InvalidOperationException("Spoločná alebo lokálna DB nie je dostupná.");
        busy=true;
        var temp=Path.Combine(Path.GetTempPath(),"vck-sync-review-"+Guid.NewGuid().ToString("N"));
        try{
            Directory.CreateDirectory(temp);
            var all=await Task.Run(()=>ReadRevisions(CurrentFolder(shared)));var heads=Heads(all);
            if(heads.Length<2){UiLanguage.Message(this,"Nie sú dostupné súbežné revízie na riešenie.");return;}
            if(heads.Length>8)throw new InvalidOperationException("Príliš veľa vetiev. Vyžaduje sa individuálna kontrola.");
            var ids=heads.Select(x=>x.Id).Order(StringComparer.Ordinal).ToArray();
            var candidate=Path.Combine(temp,"local.db");var files=new List<string>();
            string local="";var report=new List<string>();bool truncated=false;int totalDifferences=0;
            await Task.Run(()=>{
                CopySqlite(path,candidate);CheckDatabaseCopy(candidate);local=DatabaseState(candidate);
                var localRows=ReadMergeTables(candidate);
                report.Add("Lokálna DB – stav "+local[..8]);
                foreach(var head in heads){
                    var copy=Path.Combine(temp,head.Id+".db");CopyVerifiedRevision(shared,head,copy);files.Add(copy);
                    var differences=new List<string>();
                    int count=CompareRevisionTables(ReadMergeTables(copy),localRows,differences,10000,true);
                    totalDifferences+=count;
                    report.Add("");report.Add("Revízia "+head.Id[..8]+" | "+head.Value.At.ToLocalTime().ToString("dd.MM.yyyy HH:mm:ss")+" | "+(count==0?"obsahovo zhodná":count+" rozdielnych záznamov / tabuliek"));
                    report.AddRange(differences);
                    if(count>differences.Count){truncated=true;report.Add("Výpis je neúplný. Ručné potvrdenie bolo z bezpečnostných dôvodov zakázané.");}
                }
            });
            var area=Screen.FromControl(this).WorkingArea;
            using var form=new Form{Text="Administrátor – riešenie súbežných revízií",ClientSize=new Size(Math.Min(1200,area.Width-40),Math.Min(800,area.Height-70)),MinimumSize=new Size(Math.Min(680,area.Width-40),Math.Min(480,area.Height-70)),StartPosition=FormStartPosition.CenterParent,Font=Font};
            var layout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=6,Padding=new Padding(12)};
            for(int row=0;row<6;row++)layout.RowStyles.Add(row==1?new RowStyle(SizeType.Percent,100):new RowStyle(SizeType.AutoSize));
            form.Controls.Add(layout);
            layout.Controls.Add(new Label{Text=$"Vetvy: {heads.Length} | rozdielne záznamy / tabuľky spolu: {totalDifferences}. Porovnajte lokálne hodnoty s hodnotami vetiev.",AutoSize=true,Dock=DockStyle.Fill});
            var comparison=new RichTextBox{ReadOnly=true,ScrollBars=RichTextBoxScrollBars.Both,WordWrap=false,DetectUrls=false,Dock=DockStyle.Fill,Text=string.Join("\r\n",report)};
            layout.Controls.Add(comparison);
            layout.Controls.Add(new Label{Text="Dôvod rozhodnutia správcu (povinné):",AutoSize=true});
            var reason=new TextBox{Dock=DockStyle.Fill,MaxLength=1000};layout.Controls.Add(reason);
            var confirmed=new CheckBox{AutoSize=true,Dock=DockStyle.Fill,Text="Preveril som rozdiely. Lokálna DB má byť spoločnou evidenciou; údaje len v iných vetvách zostanú v historických kópiách."};layout.Controls.Add(confirmed);
            var actions=new FlowLayoutPanel{AutoSize=true,Dock=DockStyle.Fill,FlowDirection=FlowDirection.RightToLeft};
            var apply=new Button{Text="Potvrdiť lokálnu DB",AutoSize=true,Enabled=false};var cancel=new Button{Text="Zrušiť",AutoSize=true,DialogResult=DialogResult.Cancel};
            var copyReport=new Button{Text="Kopírovať porovnanie",AutoSize=true};
            copyReport.Click+=(_,_)=>{try{Clipboard.SetText(comparison.Text);}catch(Exception ex){UiLanguage.Message(form,"Kopírovanie sa nepodarilo: "+ex.Message);}};
            actions.Controls.AddRange([cancel,apply,copyReport]);layout.Controls.Add(actions);form.CancelButton=cancel;
            void Update()=>apply.Enabled=!truncated&&confirmed.Checked&&!string.IsNullOrWhiteSpace(reason.Text);
            reason.TextChanged+=(_,_)=>Update();confirmed.CheckedChanged+=(_,_)=>Update();
            apply.Click+=(_,_)=>{
                if(UiLanguage.Message(form,"Publikovať lokálnu DB ako novú spoločnú revíziu? Ostatné vetvy zostanú zachované v histórii, ale ich rozdielne údaje sa nepremietnu automaticky do aktívnej evidencie.","Potvrdenie správcu",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.Yes)form.DialogResult=DialogResult.OK;
            };
            if(form.ShowDialog(this)!=DialogResult.OK)return;
            RequireAdmin();
            if(Database!=path||await Task.Run(()=>DatabaseState(path))!=local)throw new InvalidOperationException("Lokálna DB sa medzitým zmenila; porovnajte znova.");
            var visible=await Task.Run(()=>Heads(ReadRevisions(CurrentFolder(shared))));
            if(!visible.Select(x=>x.Id).Order(StringComparer.Ordinal).SequenceEqual(ids))throw new InvalidOperationException("Doručená nová revízia; porovnajte znova.");
            var decision=reason.Text.Trim();var actor=LocalRecords.SessionActor;
            await Task.Run(()=>{
                PreserveAuditAndTransport(candidate,files);
                using(var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=candidate,Pooling=false,ForeignKeys=true}.ToString())){
                    db.Open();using var c=db.CreateCommand();
                    c.CommandText="INSERT INTO audit_log(occurred_at,actor,entity_type,entity_key,action,old_value,new_value) VALUES($at,$actor,'database',$key,'manual-reconcile',$old,$new)";
                    c.Parameters.AddWithValue("$at",DateTimeOffset.UtcNow.ToString("O"));c.Parameters.AddWithValue("$actor",actor);c.Parameters.AddWithValue("$key",local);
                    c.Parameters.AddWithValue("$old",JsonSerializer.Serialize(ids));c.Parameters.AddWithValue("$new",JsonSerializer.Serialize(new{Selected=local,Reason=decision}));c.ExecuteNonQuery();
                }
                CheckDatabaseCopy(candidate);
            });
            var joined=await PublishRevision(shared,candidate,ids);
            if(!await AdoptRevision(shared,joined,local))throw new InvalidOperationException("Nová revízia bola publikovaná, ale lokálne prevzatie zatiaľ nie je potvrdené.");
            currentDbDetails="";currentDbReviewCount=0;lastMergeAttempt="";currentDbStatus="Synchronization Engine: potvrdená spoločná revízia "+joined.Id[..8]+".";
            UpdateSyncIndicator("ČAKÁ NA POTVRDENIE PC – spoločná revízia potvrdená správcom.");
            UiLanguage.Message(this,"Spoločná revízia bola publikovaná. Pôvodné vetvy a audit zostali zachované. Spustite synchronizáciu na ostatných PC.");
        }finally{busy=false;if(Directory.Exists(temp))Directory.Delete(temp,true);}
        Navigate("Dashboard");await RefreshSharedNow();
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
            // Simulate independent edits and ID allocation on different PCs.
            var fixture=Path.Combine(dir,"fixture.db");var branch1=Path.Combine(dir,"branch1.db");
            var branch2=Path.Combine(dir,"branch2.db");var merged=Path.Combine(dir,"merged.db");
            void Fixture(string path,int departmentId,int instrumentId,int calibrationId,int months,string owner,string result){
                using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=path,ForeignKeys=true,Pooling=false}.ToString());
                db.Open();using var c=db.CreateCommand();
                c.CommandText="""
                    CREATE TABLE department(id INTEGER PRIMARY KEY,normalized_name TEXT NOT NULL UNIQUE);
                    CREATE TABLE instrument(id INTEGER PRIMARY KEY,asset_id TEXT NOT NULL UNIQUE,department_id INTEGER NOT NULL REFERENCES department(id),interval_months INTEGER,responsible_person TEXT);
                    CREATE TABLE calibration(id INTEGER PRIMARY KEY,instrument_id INTEGER NOT NULL REFERENCES instrument(id),calibration_date TEXT NOT NULL,certificate_number TEXT,result TEXT);
                    CREATE TABLE local_attachment(id INTEGER PRIMARY KEY,instrument_id INTEGER NOT NULL REFERENCES instrument(id),calibration_id INTEGER REFERENCES calibration(id),sha256 TEXT,UNIQUE(instrument_id,sha256));
                    INSERT INTO department VALUES($d,'LAB');
                    INSERT INTO instrument VALUES($i,'M-1',$d,$m,$o);
                    INSERT INTO calibration VALUES($c,$i,'2026-01-01','CERT-1',$r);
                    INSERT INTO local_attachment VALUES($c,$i,$c,'hash');
                    """;
                c.Parameters.AddWithValue("$d",departmentId);c.Parameters.AddWithValue("$i",instrumentId);
                c.Parameters.AddWithValue("$c",calibrationId);c.Parameters.AddWithValue("$m",months);
                c.Parameters.AddWithValue("$o",owner);c.Parameters.AddWithValue("$r",result);c.ExecuteNonQuery();
            }
            Fixture(fixture,1,1,1,6,"old","valid");
            Fixture(branch1,2,20,200,12,"old","valid");
            Fixture(branch2,3,30,300,6,"new","valid");
            Fixture(merged,4,40,400,12,"new","valid");
            var baseTables=ReadMergeTables(fixture);var mergedTables=ReadMergeTables(merged);
            if(!ContainsBranchDelta(baseTables,ReadMergeTables(branch1),mergedTables)||
               !ContainsBranchDelta(baseTables,ReadMergeTables(branch2),mergedTables))
                throw new Exception("Independent instrument modifications or stable identity proof failed");
            if(ContainsBranchDelta(baseTables,ReadMergeTables(branch1),ReadMergeTables(branch2)))
                throw new Exception("Actual field conflict was accepted");
            var same=Path.Combine(dir,"same.db");Fixture(same,6,60,600,12,"new","valid");
            if(!EquivalentMergeTables(ReadMergeTables(same),mergedTables)||EquivalentMergeTables(ReadMergeTables(branch1),mergedTables)||EquivalentMergeTables(Set(("A","old")),Set(("A","old"),("B","old"))))
                throw new Exception("No-common-ancestor complete equality proof failed");
            var fullDiff=new List<string>();
            if(CompareRevisionTables(ReadMergeTables(branch1),mergedTables,fullDiff,100,true)!=1||fullDiff.Count!=1||!fullDiff[0].Contains("M-1")||!fullDiff[0].Contains("lokálna = „new“ | vetva = „old“"))
                throw new Exception("Revision comparison values or unique row counts failed");
            var wrong=Path.Combine(dir,"wrong.db");Fixture(wrong,5,50,500,24,"new","invalid");
            if(ContainsBranchDelta(baseTables,ReadMergeTables(branch1),ReadMergeTables(wrong))||
               ContainsBranchDelta(baseTables,ReadMergeTables(wrong),mergedTables))
                throw new Exception("Incorrect calibration or interval was accepted");

        }finally{Directory.Delete(dir,true);}
    }
}
