using System.Security.Cryptography;
using System.Text.Json;

namespace CckMc.Desktop;
internal sealed partial class AccountStore
{
    internal sealed record Link(string Folder,byte[] KeyBytes,byte[] Fingerprint,byte[]? SigningKey)
    {
        internal bool Publisher=>SigningKey!=null;
        internal string Code=>Convert.ToBase64String([..KeyBytes,..Fingerprint]);
        internal string FileName=>Path.Combine(Folder,"Sync","Accounts-v1",Convert.ToHexString(Fingerprint)+".bin");
        internal static Link Source(string folder){
            using var signer=ECDsa.Create(ECCurve.NamedCurves.nistP256);
            return new(folder,RandomNumberGenerator.GetBytes(32),SHA256.HashData(signer.ExportSubjectPublicKeyInfo()),signer.ExportPkcs8PrivateKey());
        }
        internal static Link Reader(string folder,string code){
            if(!Convert.TryFromBase64String(code,new byte[64],out var length)||length!=64)
                throw new InvalidDataException("Neplatný párovací kód.");
            var bytes=Convert.FromBase64String(code);
            return new(folder,bytes[..32],bytes[32..],null);
        }
    }

    sealed record Entry(AppUser User,byte[] Salt,byte[] HashBytes);
    sealed record DirectoryData(long Revision,Entry[] Entries);
    sealed record Envelope(byte[] PublicKey,byte[] Signature,byte[] Nonce,byte[] Tag,byte[] Payload);
    const int DirectoryLimit=4*1024*1024;

    internal void PublishAccounts(Link link,string actor){
        if(!link.Publisher)throw new UnauthorizedAccessException();
        using var db=Open();
        using var tx=db.BeginTransaction();
        Manager(db,tx,actor);
        using var version=Command(db,tx,"SELECT max(id) FROM account_audit");
        var revision=(long)version.ExecuteScalar()!;
        var entries=new List<Entry>();
        using(var query=Command(db,tx,"SELECT name,role,department,active,salt,hash FROM account WHERE role!='admin' ORDER BY name"))
        using(var rows=query.ExecuteReader())
            while(rows.Read())entries.Add(new(Read(rows),(byte[])rows.GetValue(4),(byte[])rows.GetValue(5)));
        var plain=JsonSerializer.SerializeToUtf8Bytes(new DirectoryData(revision,entries.ToArray()));
        var nonce=RandomNumberGenerator.GetBytes(12);
        var tag=new byte[16];
        var cipher=new byte[plain.Length];
        using var aes=new AesGcm(link.KeyBytes,16);
        aes.Encrypt(nonce,plain,cipher,tag);
        CryptographicOperations.ZeroMemory(plain);
        using var signer=ECDsa.Create();
        signer.ImportPkcs8PrivateKey(link.SigningKey!,out _);
        var signature=signer.SignData((byte[])[..nonce,..tag,..cipher],HashAlgorithmName.SHA256);
        var bytes=JsonSerializer.SerializeToUtf8Bytes(new Envelope(signer.ExportSubjectPublicKeyInfo(),signature,nonce,tag,cipher));
        if(bytes.Length>DirectoryLimit)throw new InvalidDataException("Zoznam účtov je príliš veľký.");
        if(!Directory.Exists(link.Folder))throw new DirectoryNotFoundException("Spoločný priečinok účtov nie je dostupný.");
        Directory.CreateDirectory(Path.GetDirectoryName(link.FileName)!);
        var temp=link.FileName+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{File.WriteAllBytes(temp,bytes);File.Move(temp,link.FileName,true);}
        finally{if(File.Exists(temp))File.Delete(temp);}
        tx.Commit();
    }

    DirectoryData Receive(Link link){
        if(link.Publisher)throw new InvalidOperationException();
        using var file=File.OpenRead(link.FileName);
        if(file.Length>DirectoryLimit)throw new InvalidDataException();
        var bytes=new byte[(int)file.Length];
        file.ReadExactly(bytes);
        var packet=JsonSerializer.Deserialize<Envelope>(bytes)??throw new InvalidDataException();
        if(!CryptographicOperations.FixedTimeEquals(link.Fingerprint,SHA256.HashData(packet.PublicKey)))
            throw new InvalidDataException("Neznámy zdroj účtov.");
        using var signer=ECDsa.Create();
        signer.ImportSubjectPublicKeyInfo(packet.PublicKey,out _);
        if(!signer.VerifyData((byte[])[..packet.Nonce,..packet.Tag,..packet.Payload],packet.Signature,HashAlgorithmName.SHA256))
            throw new InvalidDataException("Neplatný podpis zoznamu účtov.");
        using var aes=new AesGcm(link.KeyBytes,16);
        var plain=new byte[packet.Payload.Length];
        aes.Decrypt(packet.Nonce,packet.Payload,packet.Tag,plain);
        var data=JsonSerializer.Deserialize<DirectoryData>(plain)??throw new InvalidDataException();
        CryptographicOperations.ZeroMemory(plain);
        if(data.Revision<1)throw new InvalidDataException("Staršia verzia účtov. Počkajte na synchronizáciu.");
        var names=new HashSet<string>();
        foreach(var entry in data.Entries)
            if(entry.User.Role=="admin"||Normalize(entry.User)!=entry.User||!names.Add(Key(entry.User.Name))||
               entry.Salt.Length!=32||entry.HashBytes.Length!=32)throw new InvalidDataException("Neplatný zoznam účtov.");
        using var db=Open();
        using var tx=db.BeginTransaction();
        Exec(db,tx,"CREATE TABLE IF NOT EXISTS account_source(source BLOB PRIMARY KEY,revision INTEGER NOT NULL)");
        using var advance=Command(db,tx,"""
            INSERT INTO account_source VALUES($source,$revision)
            ON CONFLICT(source) DO UPDATE SET revision=excluded.revision WHERE revision<=excluded.revision
            """,("$source",link.Fingerprint),("$revision",data.Revision));
        if(advance.ExecuteNonQuery()!=1)throw new InvalidDataException("Staršia verzia účtov. Počkajte na synchronizáciu.");
        tx.Commit();
        return data;
    }

    internal AppUser[] SharedList(Link link){
        using var db=Open();
        using var c=Command(db,null,"SELECT name,role,department,active FROM account WHERE role='admin'");
        using var rows=c.ExecuteReader();
        if(!rows.Read())throw new InvalidDataException();
        var admin=Read(rows);
        rows.Close();
        return [admin,..Receive(link).Entries.Select(x=>x.User).Where(u=>Key(u.Name)!=Key(admin.Name))];
    }

    internal AppUser? SignInShared(Link link,string name,string secret){
        if(name.Length>80||secret.Length>256)return null;
        if(link.Publisher||Current(name)?.Role=="admin")return Authenticate(name,secret);
        var match=Receive(link).Entries.SingleOrDefault(x=>Key(x.User.Name)==Key(name));
        var derived=Hash(secret,match?.Salt??new byte[32]);
        return match!=null&&match.User.Active&&CryptographicOperations.FixedTimeEquals(derived,match.HashBytes)?match.User:null;
    }
}
