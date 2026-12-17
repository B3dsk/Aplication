using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;
namespace CckMc.Desktop;

internal sealed record AppUser(string Name,string Role,string Department,bool Active);
internal sealed partial class AccountStore(string path)
{
#if !ACCOUNT_SERVER
    internal static string DefaultPath=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),StartupBrand.DataFolder,"data","accounts.db");
#endif
    const int Iterations=600000;
    static string Key(string value)=>value.Trim().Normalize().ToUpperInvariant();
    SqliteConnection Open(bool create=false,string? alternate=null)
    {
        var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=alternate??path,Mode=create?SqliteOpenMode.ReadWriteCreate:SqliteOpenMode.ReadWrite,Pooling=false,DefaultTimeout=10}.ToString());
        db.Open();return db;
    }
    static SqliteCommand Command(SqliteConnection db,SqliteTransaction? tx,string sql,params (string,object?)[] args)
    {var c=db.CreateCommand();c.Transaction=tx;c.CommandText=sql;foreach(var (n,v) in args)c.Parameters.AddWithValue(n,v??DBNull.Value);return c;}
    static void Exec(SqliteConnection db,SqliteTransaction? tx,string sql,params (string,object?)[] args)
    {using var c=Command(db,tx,sql,args);c.ExecuteNonQuery();}
    static byte[] Hash(string secret,byte[] salt)=>Rfc2898DeriveBytes.Pbkdf2(secret,salt,Iterations,HashAlgorithmName.SHA256,32);
    internal const int PasswordMinimum=6;
    internal const int PasswordMaximum=29;
    internal static bool ValidSecret(string secret)=>secret.Length>=PasswordMinimum&&secret.Length<=PasswordMaximum&&!string.IsNullOrWhiteSpace(secret);
    static void ValidateSecret(string secret)
    {if(!ValidSecret(secret))throw new InvalidDataException($"Heslo musí mať {PasswordMinimum} až {PasswordMaximum} znakov.");}
    static AppUser Normalize(AppUser u)
    {
        var name=u.Name.Trim().Normalize();var dept=u.Role=="department"?u.Department.Trim():"";
        if(name.Length<3||name.Length>80||name.Any(char.IsControl))throw new InvalidDataException("Meno účtu musí mať 3–80 znakov.");
        if(u.Role is not ("admin" or "workshop" or "department" or "quality"))throw new InvalidDataException("Neznáma rola.");
        if(u.Role=="department"&&(dept.Length==0||dept.Length>200))throw new InvalidDataException("Vyberte oddelenie.");
        return new(name,u.Role,dept,u.Active);
    }
    static AppUser Read(SqliteDataReader r)=>new(r.GetString(0),r.GetString(1),r.GetString(2),r.GetInt32(3)==1);
    static AppUser? Find(SqliteConnection db,SqliteTransaction? tx,string name)
    {using var c=Command(db,tx,"SELECT name,role,department,active FROM account WHERE name_key=$k",("$k",Key(name)));using var r=c.ExecuteReader();return r.Read()?Read(r):null;}
    static void Audit(SqliteConnection db,SqliteTransaction tx,string actor,string op,AppUser? before,AppUser after)
    =>Exec(db,tx,"INSERT INTO account_audit(time,actor,operation,old_value,new_value) VALUES($t,$a,$o,$b,$n)",("$t",DateTimeOffset.UtcNow.ToString("O")),("$a",actor),("$o",op),("$b",before==null?null:JsonSerializer.Serialize(before)),("$n",JsonSerializer.Serialize(after)));
    static void Insert(SqliteConnection db,SqliteTransaction tx,AppUser u,string secret,bool initialDev=false)
    {
        if(!(initialDev&&u.Role=="admin"&&u.Name=="admin"&&secret=="admin"))ValidateSecret(secret);var salt=RandomNumberGenerator.GetBytes(32);
        Exec(db,tx,"INSERT INTO account VALUES($k,$n,$r,$d,$a,$s,$h)",("$k",Key(u.Name)),("$n",u.Name),("$r",u.Role),("$d",u.Department),("$a",u.Active?1:0),("$s",salt),("$h",Hash(secret,salt)));
    }
    internal void Bootstrap(string name,string secret,bool initialDev=false)
    {
        if(File.Exists(path))throw new InvalidOperationException("Účty už existujú.");
        var u=Normalize(new(name,"admin","",true));if(!(initialDev&&name=="admin"&&secret=="admin"))ValidateSecret(secret);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            using(var db=Open(true,temp))using(var tx=db.BeginTransaction()){
                Exec(db,tx,"""
                CREATE TABLE account(name_key TEXT PRIMARY KEY,name TEXT NOT NULL,role TEXT NOT NULL CHECK(role IN ('admin','workshop','department','quality')),department TEXT NOT NULL,active INTEGER NOT NULL CHECK(active IN (0,1)),salt BLOB NOT NULL CHECK(length(salt)=32),hash BLOB NOT NULL CHECK(length(hash)=32));
                CREATE UNIQUE INDEX one_admin ON account(role) WHERE role='admin';
                CREATE UNIQUE INDEX one_department ON account(department) WHERE role='department' AND active=1;
                CREATE TABLE account_audit(id INTEGER PRIMARY KEY,time TEXT NOT NULL,actor TEXT NOT NULL,operation TEXT NOT NULL,old_value TEXT,new_value TEXT NOT NULL);
                CREATE TRIGGER account_audit_no_delete BEFORE DELETE ON account_audit BEGIN SELECT RAISE(ABORT,'Audit is append-only');END;
                CREATE TRIGGER account_audit_no_update BEFORE UPDATE ON account_audit BEGIN SELECT RAISE(ABORT,'Audit is append-only');END;
                """);
                Insert(db,tx,u,secret,initialDev);Audit(db,tx,u.Name,"bootstrap",null,u);tx.Commit();
            }
            File.Move(temp,path);
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
    internal AppUser? Authenticate(string name,string secret)
    {
        if(name.Length>80||secret.Length>256)return null;
        using var db=Open();using var c=Command(db,null,"SELECT name,role,department,active,salt,hash FROM account WHERE name_key=$k",("$k",Key(name)));using var r=c.ExecuteReader();
        if(!r.Read()){_ = Hash(secret,new byte[32]);return null;}
        var user=Read(r);
        return CryptographicOperations.FixedTimeEquals(Hash(secret,(byte[])r.GetValue(4)),(byte[])r.GetValue(5))&&user.Active?user:null;
    }
    internal AppUser? Current(string name){using var db=Open();return Find(db,null,name);}
    static void Manager(SqliteConnection db,SqliteTransaction? tx,string actor)
    {
        var u=Find(db,tx,actor);
        if(u==null||!u.Active||u.Role is not ("admin" or "quality"))throw new UnauthorizedAccessException("Správa účtov nie je povolená.");
    }
    internal AppUser[] List(string actor)
    {
        using var db=Open();Manager(db,null,actor);using var c=Command(db,null,"SELECT name,role,department,active FROM account ORDER BY name");using var r=c.ExecuteReader();
        var result=new List<AppUser>();while(r.Read())result.Add(Read(r));return result.ToArray();
    }
    internal void Create(string actor,AppUser user,string secret)
    {
        var u=Normalize(user with{Active=true});ValidateSecret(secret);
        if(u.Role=="admin")throw new InvalidDataException("R-19: jediný administrátor bol vytvorený pri prvom spustení.");
        using var db=Open();using var tx=db.BeginTransaction();Manager(db,tx,actor);
        if(Find(db,tx,u.Name)!=null)throw new InvalidDataException("Účet už existuje.");
        Insert(db,tx,u,secret);Audit(db,tx,actor,"create",null,u);tx.Commit();
    }
    internal void Update(string actor,string target,string department,bool active)
    {
        using var db=Open();using var tx=db.BeginTransaction();Manager(db,tx,actor);
        var old=Find(db,tx,target)??throw new InvalidDataException("Účet neexistuje.");
        if(old.Role=="admin"||Key(actor)==Key(target))throw new InvalidOperationException("Vlastný ani jediný administrátorský účet tu nemožno meniť.");
        var u=Normalize(old with{Department=department,Active=active});
        Exec(db,tx,"UPDATE account SET department=$d,active=$a WHERE name_key=$k",("$d",u.Department),("$a",u.Active?1:0),("$k",Key(target)));
        Audit(db,tx,actor,"update",old,u);tx.Commit();
    }
    internal void DeleteInactive(string actor,string target)
    {
        using var db=Open();using var tx=db.BeginTransaction();
        var manager=Find(db,tx,actor);
        if(manager is not {Active:true,Role:"admin"})throw new UnauthorizedAccessException("Odstránenie účtu je iba pre administrátora.");
        var old=Find(db,tx,target)??throw new InvalidDataException("Účet neexistuje.");
        if(old.Role=="admin"||Key(actor)==Key(target)||old.Active)throw new InvalidOperationException("Najprv deaktivujte účet. Administrátora nemožno odstrániť.");
        Exec(db,tx,"DELETE FROM account WHERE name_key=$k",("$k",Key(target)));
        Audit(db,tx,actor,"delete_account",old,old);tx.Commit();
    }
    static void ReplaceSecret(SqliteConnection db,SqliteTransaction tx,AppUser u,string secret)
    {
        ValidateSecret(secret);var salt=RandomNumberGenerator.GetBytes(32);
        Exec(db,tx,"UPDATE account SET salt=$s,hash=$h WHERE name_key=$k",("$s",salt),("$h",Hash(secret,salt)),("$k",Key(u.Name)));
    }
    internal void Reset(string actor,string target,string secret)
    {
        using var db=Open();using var tx=db.BeginTransaction();Manager(db,tx,actor);
        var u=Find(db,tx,target)??throw new InvalidDataException("Účet neexistuje.");
        if(u.Role=="admin"||Key(actor)==Key(target))throw new InvalidOperationException("Vlastné heslo zmeňte v sekcii Môj účet; heslo admina nemožno resetovať iným účtom.");
        ReplaceSecret(db,tx,u,secret);Audit(db,tx,actor,"reset_password",u,u);tx.Commit();
    }
    internal void Change(string actor,string oldSecret,string newSecret)
    {
        var u=Authenticate(actor,oldSecret)??throw new UnauthorizedAccessException("Nesprávne pôvodné heslo.");
        using var db=Open();using var tx=db.BeginTransaction();
        if(Find(db,tx,actor)!=u)throw new UnauthorizedAccessException("Účet sa zmenil.");
        ReplaceSecret(db,tx,u,newSecret);Audit(db,tx,actor,"change_password",u,u);tx.Commit();
    }
#if !ACCOUNT_SERVER
    internal static void Verify()
    {
        var dir=Path.Combine(Path.GetTempPath(),"cckmc-account-test-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
        try{
            VerifyPairing(dir);
            var s=new AccountStore(Path.Combine(dir,"accounts.db"));const string pass="Synthetic test phrase 2026";
            s.Bootstrap("DemoAdmin",pass);
            if(s.Authenticate("demoadmin",pass)?.Role!="admin"||s.Authenticate("DemoAdmin","bad")!=null)throw new Exception("Login regression.");
            s.Create("DemoAdmin",new("DemoDepartment","department","Demo A",true),pass);
            bool Rejected(Action action){try{action();return false;}catch(UnauthorizedAccessException){return true;}catch(InvalidOperationException){return true;}catch(InvalidDataException){return true;}catch(SqliteException){return true;}}
            if(!Rejected(()=>s.Create("DemoDepartment",new("Other","workshop","",true),pass)))throw new Exception("Account permission regression.");
            if(!Rejected(()=>s.Create("DemoAdmin",new("OtherAdmin","admin","",true),pass)))throw new Exception("Duplicate admin.");
            if(!Rejected(()=>s.Create("DemoAdmin",new("Duplicate","department","Demo A",true),pass)))throw new Exception("Duplicate department.");
            s.Update("DemoAdmin","DemoDepartment","Demo B",true);
            if(s.Authenticate("DemoDepartment",pass)?.Department!="Demo B")throw new Exception("Department edit regression.");
            s.Reset("DemoAdmin","DemoDepartment","New synthetic phrase 2026");
            if(s.Authenticate("DemoDepartment",pass)!=null||s.Authenticate("DemoDepartment","New synthetic phrase 2026")==null)throw new Exception("Password reset regression.");
            s.Update("DemoAdmin","DemoDepartment","Demo B",false);
            if(s.Authenticate("DemoDepartment","New synthetic phrase 2026")!=null)throw new Exception("Inactive login accepted.");
            s.DeleteInactive("DemoAdmin","DemoDepartment");
            if(s.Current("DemoDepartment")!=null)throw new Exception("Account deletion regression.");
            var initial=new AccountStore(Path.Combine(dir,"initial.db"));initial.Bootstrap("admin","admin",initialDev:true);
            if(initial.Authenticate("admin","admin")==null)throw new Exception("Initial login regression.");
            initial.Change("admin","admin","New initial test phrase");
            if(initial.Authenticate("admin","admin")!=null)throw new Exception("Initial password still accepted.");
            if(!Rejected(()=>s.Change("DemoAdmin",pass,"12345"))||!Rejected(()=>s.Change("DemoAdmin",pass,new string('x',30))))throw new Exception("Password length regression.");
            s.Change("DemoAdmin",pass,"123456");
            if(s.Authenticate("DemoAdmin","123456")==null)throw new Exception("Six character password regression.");
            s.Change("DemoAdmin","123456","New admin test phrase");
            if(s.Authenticate("DemoAdmin","New admin test phrase")==null)throw new Exception("Password change regression.");
        }finally{Directory.Delete(dir,true);}
    }
#endif
}
