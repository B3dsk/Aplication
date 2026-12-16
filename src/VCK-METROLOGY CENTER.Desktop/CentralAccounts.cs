using Microsoft.Data.Sqlite;
using System.Security.Cryptography;
using System.Text.Json;

namespace CckMc.Desktop;
internal sealed partial class AccountStore
{
    internal sealed class Central : IDisposable
    {
        sealed record History(string Time,string Actor,string Operation,string? Before,string After);
        sealed record Snapshot(int Format,Guid Id,Entry[] Accounts,History[] Audit);
        internal const string FileName="VCK-Accounts.vckusers";
        readonly string file;
        readonly SqliteConnection anchor;
        internal Guid Id {get;}
        readonly byte[] digest;
        internal AccountStore Store {get;}=new("accounts-"+Guid.NewGuid().ToString("N"),true);
        internal string Version=>Convert.ToHexString(digest);
        const int Limit=32*1024*1024;

        static byte[] ReadBytes(string file){
            if(Directory.GetFiles(Path.GetDirectoryName(file)!,"*.vckusers").Length>1)
                throw new InvalidDataException("Konflikt súborov účtov. Skontrolujte verzie v OneDrive.");
            using var stream=File.OpenRead(file);
            if(stream.Length>Limit)throw new InvalidDataException("Príliš veľký zoznam účtov.");
            var bytes=new byte[(int)stream.Length];stream.ReadExactly(bytes);return bytes;
        }
        static Entry[] Entries(AccountStore source){
            using var db=source.Open();
            using var c=Command(db,null,"SELECT name,role,department,active,salt,hash FROM account ORDER BY name_key");
            using var rows=c.ExecuteReader();
            var entries=new List<Entry>();
            while(rows.Read())entries.Add(new(Read(rows),(byte[])rows.GetValue(4),(byte[])rows.GetValue(5)));
            return entries.ToArray();
        }
        static void Add(SqliteConnection db,SqliteTransaction tx,Entry entry){
            var user=Normalize(entry.User);
            if(user!=entry.User||entry.Salt.Length!=32||entry.HashBytes.Length!=32)throw new InvalidDataException();
            Exec(db,tx,"INSERT INTO account VALUES($k,$n,$r,$d,$a,$s,$h)",("$k",Key(user.Name)),("$n",user.Name),
                ("$r",user.Role),("$d",user.Department),("$a",user.Active?1:0),("$s",entry.Salt),("$h",entry.HashBytes));
        }
        internal Central(string file){
            this.file=file;
            var bytes=ReadBytes(file);
            digest=SHA256.HashData(bytes);
            var snapshot=JsonSerializer.Deserialize<Snapshot>(bytes)??throw new InvalidDataException();
            Id=snapshot.Id;
            if(snapshot.Format!=1||Id==Guid.Empty||snapshot.Accounts.Count(x=>x.User is {Role:"admin",Active:true})!=1)
                throw new InvalidDataException("Neplatná centrálna evidencia.");
            anchor=Store.Open();
            try{
                using var tx=anchor.BeginTransaction();
                CreateSchema(anchor,tx);
                foreach(var entry in snapshot.Accounts)Add(anchor,tx,entry);
                foreach(var h in snapshot.Audit)
                    Exec(anchor,tx,"INSERT INTO account_audit(time,actor,operation,old_value,new_value) VALUES($t,$a,$o,$b,$n)",
                        ("$t",h.Time),("$a",h.Actor),("$o",h.Operation),("$b",h.Before),("$n",h.After));
                tx.Commit();
            }catch{anchor.Dispose();throw;}
        }
        static byte[] Serialize(AccountStore source,Guid id,string? newAdminPassword=null){
            var history=new List<History>();
            using var db=source.Open();
            using var c=Command(db,null,"SELECT time,actor,operation,old_value,new_value FROM account_audit ORDER BY id");
            using(var rows=c.ExecuteReader())while(rows.Read())
                history.Add(new(rows.GetString(0),rows.GetString(1),rows.GetString(2),rows.IsDBNull(3)?null:rows.GetString(3),rows.GetString(4)));
            var entries=Entries(source);
            if(newAdminPassword!=null){
                int admin=Array.FindIndex(entries,x=>x.User.Role=="admin");
                var salt=RandomNumberGenerator.GetBytes(32);
                entries[admin]=new(entries[admin].User,salt,Hash(newAdminPassword,salt));
            }
            var bytes=JsonSerializer.SerializeToUtf8Bytes(new Snapshot(1,id,entries,history.ToArray()));
            if(bytes.Length>Limit)throw new InvalidDataException("Príliš veľká evidencia účtov.");
            return bytes;
        }
        static void Write(string file,byte[] bytes,byte[]? expected){
            var tmp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                File.WriteAllBytes(tmp,bytes);
                using var guard=new FileStream(file+".lock",FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None,1,FileOptions.DeleteOnClose);
                if(expected!=null&&!SHA256.HashData(ReadBytes(file)).SequenceEqual(expected))
                    throw new InvalidOperationException("Účty sa zmenili. Obnovte zoznam a skúste znova.");
                File.Move(tmp,file,expected!=null);
            }finally{if(File.Exists(tmp))File.Delete(tmp);}
        }
        internal static void Create(string file,AccountStore source,string actor,string password,string newAdminPassword){
            if(source.Authenticate(actor,password) is not {Role:"admin",Active:true})throw new UnauthorizedAccessException("Nesprávne heslo správcu.");
            ValidateSecret(newAdminPassword);
            if(newAdminPassword==password)throw new InvalidDataException("Použite iné heslo pre spoločného správcu.");
            if(Directory.GetFiles(Path.GetDirectoryName(file)!,"*.vckusers").Length!=0)
                throw new IOException("Evidencia už existuje. Použite Pripojiť.");
            Write(file,Serialize(source,Guid.NewGuid(),newAdminPassword),null);
        }
        internal void Save()=>Write(file,Serialize(Store,Id),digest);
        internal int ImportMissing(AccountStore local,string actor){
            using var tx=anchor.BeginTransaction();
            if(Find(anchor,tx,actor) is not {Role:"admin",Active:true})throw new UnauthorizedAccessException();
            int added=0;
            foreach(var entry in Entries(local)){
                if(entry.User.Role=="admin"||Find(anchor,tx,entry.User.Name)!=null)continue;
                // New identities require explicit activation after checking the department.
                var inactive=entry.User with{Active=false};
                Add(anchor,tx,entry with{User=inactive});
                Audit(anchor,tx,actor,"import-inactive",null,inactive);added++;
            }
            tx.Commit();
            return added;
        }
        public void Dispose()=>anchor.Dispose();
    }
}
