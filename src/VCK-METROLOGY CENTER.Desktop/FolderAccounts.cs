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
        string source="";
        Identity identity=null!;
        Dictionary<string,Item[]> heads=new();
        Dictionary<string,string[]> displayed=new();
        internal bool HasAdmin=>signer!=null;
        internal bool Exists=>File.Exists(IdentityPath);
        internal void Close(){signer?.Dispose();signer=null;}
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
        static void Password(string password)
        {
            ValidateSecret(password);
            if(password.Trim().Length<14)throw new InvalidDataException("Spoločné heslo musí mať 14 až 29 znakov.");
        }
        internal void Initialize(string password)
        {
            Password(password);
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
                if(change.Source!=source||change.User.Role=="admin"||Key(change.User.Name)=="ADMIN"||Normalize(change.User)!=change.User)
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
            Refresh();
            if(Key(name)=="ADMIN"){
                var key=ECDsa.Create();
                try{
                    key.ImportEncryptedPkcs8PrivateKey(password,identity.EncryptedKey,out _);
                    if(!key.ExportSubjectPublicKeyInfo().SequenceEqual(identity.PublicKey)){key.Dispose();return null;}
                }catch(CryptographicException){key.Dispose();return null;}
                if(confirm){key.Dispose();return HasAdmin?Administrator:null;}
                Close();signer=key;signedInSource=source;
                return Administrator;
            }
            if(confirm)return null;
            Close();
            if(!heads.TryGetValue(Key(name),out var values)||values.Length!=1)return null;
            var row=values[0].Value;
            if(row.Deleted||!row.User.Active||DuplicateDepartment(row.User))return null;
            return CryptographicOperations.FixedTimeEquals(Hash(password,row.Salt),row.Hash)?row.User:null;
        }
        internal string[] Conflicts=>heads.Values.Where(g=>g.Length>1||DuplicateDepartment(g[0].Value.User)).Select(g=>g[0].Value.User.Name).ToArray();
        internal AppUser[] List()
        {
            if(!HasAdmin)throw new UnauthorizedAccessException();
            Refresh();
            displayed=heads.ToDictionary(p=>p.Key,p=>p.Value.Select(i=>i.Id).ToArray());
            return [Administrator,..heads.Values.Where(g=>g.Length>1||!g[0].Value.Deleted)
                .Select(g=>g.Length>1?g[0].Value.User with{Active=false}:g[0].Value.User).OrderBy(u=>u.Name)];
        }
        internal void Write(string action,string name,string? role=null,string? department=null,bool? active=null,string? password=null)
        {
            if(signer==null||Key(name)=="ADMIN")throw new UnauthorizedAccessException("Vyžaduje sa spoločný správca.");
            Refresh();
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
                "create" when role is "workshop" or "quality" or "department"=>Normalize(new(name,role,department??"",true)),
                "update" when active.HasValue=>Normalize(previous!.User with{Active=active.Value,Department=department??""}),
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
