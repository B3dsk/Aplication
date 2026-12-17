using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace CckMc.Desktop;
internal sealed partial class AccountStore
{
    // One immutable, signed file per change. OneDrive can deliver files out of order.
    internal sealed class FolderAccounts(string root,string pinPath)
    {
        sealed record Identity(byte[] PublicKey,byte[] EncryptedKey);
        sealed record Change(string Source,AppUser User,byte[] Salt,byte[] Hash,string[] Parents,bool Deleted,Guid Id);
        sealed record Signed(byte[] Body,byte[] Signature);
        sealed record Pin(string Source,string[] Seen);
        sealed record Item(string Id,Change Value);
        internal const string DirectoryName="Central_Accounts";
        internal string Folder=>Path.Combine(root,DirectoryName);
        string IdentityPath=>Path.Combine(Folder,"directory.json");
        ECDsa? signer;
        string? signedInSource;
        string? sessionRevision;
        readonly object accountGate=new();
        string source="";
        Identity identity=null!;
        Dictionary<string,Item[]> heads=new();
        Dictionary<string,string[]> displayed=new();
        internal bool HasAdmin=>signer!=null;
        internal bool Exists=>File.Exists(IdentityPath);
        internal void Close()
        {
            lock(accountGate){signer?.Dispose();signer=null;sessionRevision=null;}
        }
        static string Digest(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes));
        static byte[] ReadBytes(string path,int limit=65536)
        {
            using var stream=File.OpenRead(path);
            if(stream.Length>limit)throw new InvalidDataException("Neplatná veľkosť súboru účtov.");
            var bytes=new byte[(int)stream.Length];
            stream.ReadExactly(bytes);
            return bytes;
        }
        static void Save(string file,byte[] bytes,bool replace=false)
        {
            var temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{File.WriteAllBytes(temp,bytes);File.Move(temp,file,replace);}
            finally{if(File.Exists(temp))File.Delete(temp);}
        }
        internal const int AdminMinimum=AccountStore.PasswordMinimum;
        internal const int PasswordMaximum=AccountStore.PasswordMaximum;
        internal static bool ValidAdminPassword(string password)=>ValidSecret(password);
        internal const string DevDefaultAdminPassword="admin";
        internal static bool ValidDevAdminPassword(string password)=>ValidAdminPassword(password)||password==DevDefaultAdminPassword;
        static void Password(string password)
        {
            ValidateSecret(password);
        }
        internal void Initialize(string password,bool useDevDefault=false)
        {
            if(!(useDevDefault&&password==DevDefaultAdminPassword)&&!ValidAdminPassword(password))throw new InvalidDataException($"Heslo správcu musí mať {AdminMinimum} až {PasswordMaximum} znakov.");
            if(!Directory.Exists(root)||File.Exists(pinPath))throw new InvalidOperationException("Skontrolujte pripojenie k pôvodnému priečinku.");
            Directory.CreateDirectory(Folder);
            if(Directory.EnumerateFileSystemEntries(Folder).Any())throw new InvalidOperationException("Účty už existujú alebo prebieha synchronizácia. Reštartujte VCK.");
            using var key=ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var encrypted=key.ExportEncryptedPkcs8PrivateKey(password,new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc,HashAlgorithmName.SHA256,Iterations));
            Save(IdentityPath,JsonSerializer.SerializeToUtf8Bytes(new Identity(key.ExportSubjectPublicKeyInfo(),encrypted)));
            Refresh();
        }
        void Refresh()
        {
            if(!Exists)throw new InvalidDataException("Spoločné účty sú nedostupné. Skontrolujte OneDrive.");
            if(Directory.EnumerateFiles(Folder,"*.json").Count()!=1)throw new InvalidDataException("Konflikt konfigurácie účtov. Skontrolujte históriu SharePointu.");
            identity=JsonSerializer.Deserialize<Identity>(ReadBytes(IdentityPath))??throw new InvalidDataException();
            source=Digest(identity.PublicKey);
            Pin? pin=File.Exists(pinPath)?JsonSerializer.Deserialize<Pin>(ReadBytes(pinPath,8388608))??throw new InvalidDataException():null;
            if((pin!=null&&pin.Source!=source)||(signedInSource!=null&&signedInSource!=source))
                throw new InvalidDataException("Identita priečinka účtov sa zmenila. Kontaktujte správcu.");
            using var verifier=ECDsa.Create();
            verifier.ImportSubjectPublicKeyInfo(identity.PublicKey,out _);
            var items=new Dictionary<string,Change>();
            foreach(var path in Directory.EnumerateFiles(Folder,"*.vck"))
            {
                var packet=JsonSerializer.Deserialize<Signed>(ReadBytes(path))??throw new InvalidDataException();
                if(!verifier.VerifyData(packet.Body,packet.Signature,HashAlgorithmName.SHA256))
                    throw new InvalidDataException("Neplatný podpis zmeny účtu.");
                var change=JsonSerializer.Deserialize<Change>(packet.Body)??throw new InvalidDataException();
                if(change.Source!=source||Key(change.User.Name)=="ADMIN"||Normalize(change.User)!=change.User)
                    throw new InvalidDataException("Neplatná zmena účtu.");
                items[Digest(packet.Body)]=change;
            }
            if(pin!=null&&pin.Seen.Any(id=>!items.ContainsKey(id)))throw new InvalidDataException("OneDrive zatiaľ nedoručil všetky známe zmeny.");
            var replaced=new HashSet<string>();
            foreach(var change in items.Values)
                foreach(var parent in change.Parents){
                    if(!items.TryGetValue(parent,out var prior)||Key(prior.User.Name)!=Key(change.User.Name))
                        throw new InvalidDataException("Chýba časť histórie účtov. Počkajte na synchronizáciu.");
                    replaced.Add(parent);
                }
            heads=items.Where(x=>!replaced.Contains(x.Key)).GroupBy(x=>Key(x.Value.User.Name))
                .ToDictionary(g=>g.Key,g=>g.OrderBy(x=>x.Key,StringComparer.Ordinal).Select(x=>new Item(x.Key,x.Value)).ToArray());
            if(pin==null||pin.Seen.Length!=items.Count)
                Save(pinPath,JsonSerializer.SerializeToUtf8Bytes(new Pin(source,items.Keys.ToArray())),true);
        }
        internal void Check()=>Refresh();
        static readonly AppUser Administrator=new("admin","admin","",true);
        bool DuplicateDepartment(AppUser user)=>user is {Active:true,Role:"department"} &&
            heads.Values.Count(g=>g.Length==1 && !g[0].Value.Deleted && g[0].Value.User is {Active:true,Role:"department"} u && u.Department==user.Department)>1;
        internal AppUser? Login(string name,string password,bool confirm=false)
        {
            lock(accountGate)return LoginCore(name,password,confirm);
        }
        AppUser? LoginCore(string name,string password,bool confirm)
        {
            Refresh();
            if(Key(name)=="ADMIN"){
                var key=ECDsa.Create();
                try{
                    key.ImportEncryptedPkcs8PrivateKey(password,identity.EncryptedKey,out _);
                    if(!key.ExportSubjectPublicKeyInfo().SequenceEqual(identity.PublicKey)){key.Dispose();return null;}
                }catch(CryptographicException){key.Dispose();return null;}
                if(confirm){key.Dispose();return HasAdmin?Administrator:null;}
                Close();signer=key;signedInSource=source;sessionRevision=Digest(identity.EncryptedKey);
                return Administrator;
            }
            if(confirm)return null;
            Close();
            if(!heads.TryGetValue(Key(name),out var values)||values.Length!=1)return null;
            var row=values[0].Value;
            if(row.Deleted||!row.User.Active||DuplicateDepartment(row.User))return null;
            if(!CryptographicOperations.FixedTimeEquals(Hash(password,row.Salt),row.Hash))return null;
            signedInSource=source;
            sessionRevision=values[0].Id;
            return row.User;
        }

        // Shared DEV settings must be issued by the authenticated master administrator.
        internal string SignExchangePolicy(bool enabled)
        {
            lock(accountGate){
                Refresh();
                if(!HasAdmin||sessionRevision!=Digest(identity.EncryptedKey))throw new UnauthorizedAccessException("Vyžaduje sa spoločný správca.");
                var body=Encoding.UTF8.GetBytes("VCK-RecordExchange-v1:"+(enabled?"on":"off"));
                return JsonSerializer.Serialize(new Signed(body,signer!.SignData(body,HashAlgorithmName.SHA256)));
            }
        }
        internal bool ReadExchangePolicy(string packet)
        {
            lock(accountGate){
                if(sessionRevision==null||signedInSource!=source)throw new UnauthorizedAccessException("Spoločný účet nie je prihlásený.");
                if(packet.Length>8192)throw new InvalidDataException("Neplatné nastavenie výmeny.");
                var signed=JsonSerializer.Deserialize<Signed>(packet)??throw new InvalidDataException("Neplatné nastavenie výmeny.");
                using var verifier=ECDsa.Create();
                verifier.ImportSubjectPublicKeyInfo(identity.PublicKey,out _);
                if(!verifier.VerifyData(signed.Body,signed.Signature,HashAlgorithmName.SHA256))throw new InvalidDataException("Neplatný podpis nastavenia výmeny.");
                return Encoding.UTF8.GetString(signed.Body) switch{
                    "VCK-RecordExchange-v1:on"=>true,"VCK-RecordExchange-v1:off"=>false,
                    _=>throw new InvalidDataException("Neznáme nastavenie výmeny.")};
            }
        }

        internal string SignCurrentDbPolicy(bool enabled)
        {
            lock(accountGate){
                Refresh();
                if(!HasAdmin||sessionRevision!=Digest(identity.EncryptedKey))throw new UnauthorizedAccessException("Vyžaduje sa spoločný správca.");
                var body=Encoding.UTF8.GetBytes("VCK-CurrentDb-v2:"+(enabled?"on":"off"));
                return JsonSerializer.Serialize(new Signed(body,signer!.SignData(body,HashAlgorithmName.SHA256)));
            }
        }
        internal bool ReadCurrentDbPolicy(string packet)
        {
            lock(accountGate){
                if(sessionRevision==null||signedInSource!=source)throw new UnauthorizedAccessException("Spoločný účet nie je prihlásený.");
                if(packet.Length>8192)throw new InvalidDataException("Neplatné nastavenie aktuálnej DB.");
                var signed=JsonSerializer.Deserialize<Signed>(packet)??throw new InvalidDataException();
                using var verifier=ECDsa.Create();verifier.ImportSubjectPublicKeyInfo(identity.PublicKey,out _);
                if(!verifier.VerifyData(signed.Body,signed.Signature,HashAlgorithmName.SHA256))throw new InvalidDataException("Neplatný podpis nastavenia.");
                return Encoding.UTF8.GetString(signed.Body) switch{"VCK-CurrentDb-v2:on"=>true,"VCK-CurrentDb-v2:off"=>false,_=>throw new InvalidDataException("Neplatný typ nastavenia.")};
            }
        }
        // Explicit DEV password rotation; preserve the signing key and existing account history.
        internal void ChangeAdminPassword(string oldPassword,string newPassword,bool useDevDefault=false)
        {
            lock(accountGate){
                Refresh();
                if(!HasAdmin||sessionRevision!=Digest(identity.EncryptedKey)||LoginCore("admin",oldPassword,true)==null)
                    throw new UnauthorizedAccessException("Vyžaduje sa platné pôvodné heslo spoločného správcu.");
                if(!(useDevDefault&&newPassword==DevDefaultAdminPassword)&&!ValidAdminPassword(newPassword))
                    throw new InvalidDataException($"Heslo správcu musí mať {AdminMinimum} až {PasswordMaximum} znakov.");
                var encrypted=signer!.ExportEncryptedPkcs8PrivateKey(newPassword,new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc,HashAlgorithmName.SHA256,Iterations));
                Save(IdentityPath,JsonSerializer.SerializeToUtf8Bytes(new Identity(identity.PublicKey,encrypted)),true);
                Refresh();
                sessionRevision=Digest(identity.EncryptedKey);
            }
        }

        // Revalidate the authenticated revision without retaining the password.
        // Leave displayed untouched so a stale edit cannot overwrite a remote change.
        internal (bool Valid,bool Changed) Poll(AppUser current)
        {
            lock(accountGate)
            {
                Refresh();
                if(Key(current.Name)=="ADMIN"){
                    var changed=heads.Count!=displayed.Count || heads.Any(pair=>
                        !displayed.TryGetValue(pair.Key,out var ids)||!ids.SequenceEqual(pair.Value.Select(x=>x.Id)));
                    return (HasAdmin&&sessionRevision==Digest(identity.EncryptedKey)&&current==Administrator,changed);
                }
                var valid=heads.TryGetValue(Key(current.Name),out var entries)&&entries.Length==1&&
                    entries[0].Id==sessionRevision&&!entries[0].Value.Deleted&&entries[0].Value.User==current&&
                    current.Active&&!DuplicateDepartment(current);
                return (valid,false);
            }
        }
        internal string[] Conflicts=>heads.Values.Where(g=>g.Length>1||DuplicateDepartment(g[0].Value.User)).Select(g=>g[0].Value.User.Name).ToArray();
        internal AppUser[] List()
        {
            lock(accountGate)return ListCore();
        }
        AppUser[] ListCore()
        {
            Refresh();
            bool delegated=signedInSource==source&&sessionRevision!=null&&heads.Values.Any(g=>g.Length==1&&g[0].Id==sessionRevision&&!g[0].Value.Deleted&&g[0].Value.User is {Active:true,Role:"admin"});
            if(!(HasAdmin&&sessionRevision==Digest(identity.EncryptedKey))&&!delegated)throw new UnauthorizedAccessException();
            displayed=heads.ToDictionary(p=>p.Key,p=>p.Value.Select(i=>i.Id).ToArray());
            return [Administrator,..heads.Values.Where(g=>g.Length>1||!g[0].Value.Deleted)
                .Select(g=>g.Length>1?g[0].Value.User with{Active=false}:g[0].Value.User).OrderBy(u=>u.Name)];
        }
        internal void Write(string action,string name,string? role=null,string? department=null,bool? active=null,string? password=null)
        {
            lock(accountGate)WriteCore(action,name,role,department,active,password);
        }
        void WriteCore(string action,string name,string? role,string? department,bool? active,string? password)
        {
            if(signer==null||Key(name)=="ADMIN")throw new UnauthorizedAccessException("Vyžaduje sa spoločný správca.");
            Refresh();
            if(sessionRevision!=Digest(identity.EncryptedKey))throw new UnauthorizedAccessException("Prihláste sa znova.");
            var id=Key(name);
            var versions=heads.GetValueOrDefault(id)??[];
            var parents=versions.Select(v=>v.Id).ToArray();
            if(!parents.SequenceEqual(displayed.GetValueOrDefault(id)??[]))throw new InvalidOperationException("Účet sa zmenil. Obnovte zoznam.");
            var previous=versions.FirstOrDefault()?.Value;
            var existing=previous!=null&&!previous.Deleted;
            if(versions.Length>1 && action!="delete")throw new InvalidOperationException("Konflikt. Odstráňte konfliktný účet a vytvorte ho znova.");
            if(action=="create" && existing)throw new InvalidOperationException("Účet už existuje.");
            if(action!="create"&&!existing&&versions.Length<=1)throw new InvalidOperationException("Účet neexistuje.");
            var user=action switch{
                "create" when role is "admin" or "workshop" or "quality" or "department"=>Normalize(new(name,role,department??"",true)),
                "update" when active.HasValue=>Normalize(previous!.User with{Role=role??previous.User.Role,Active=active.Value,Department=department??""}),
                "reset"=>previous!.User,
                "delete" when versions.Length>1||!previous!.User.Active=>previous!.User with{Active=false},
                _=>throw new InvalidOperationException("Operácia nie je povolená.")};
            if(user.Role=="department"&&user.Active&&heads.Any(x=>x.Key!=id&&x.Value.Any(v=>!v.Value.Deleted&&v.Value.User is {Active:true,Role:"department"} u&&u.Department==user.Department)))
                throw new InvalidOperationException("Oddelenie už má aktívny účet.");
            byte[] salt,hash;
            if(action is "create" or "reset"){
                Password(password??"");salt=RandomNumberGenerator.GetBytes(32);hash=Hash(password!,salt);
            }else{salt=previous!.Salt;hash=previous.Hash;}
            var change=new Change(source,user,salt,hash,parents,action=="delete",Guid.NewGuid());
            var body=JsonSerializer.SerializeToUtf8Bytes(change);
            var signed=new Signed(body,signer.SignData(body,HashAlgorithmName.SHA256));
            Save(Path.Combine(Folder,change.Id.ToString("N")+".vck"),JsonSerializer.SerializeToUtf8Bytes(signed));
            Refresh();
        }
    }
}
