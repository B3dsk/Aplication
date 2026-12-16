using System.Security.Cryptography;
namespace CckMc.Desktop;
internal sealed partial class AccountStore
{
    static void VerifyPairing(string dir){
        var source=new AccountStore(Path.Combine(dir,"source.db"));
        var client=new AccountStore(Path.Combine(dir,"client.db"));
        source.Bootstrap("Admin","Source pass");
        client.Bootstrap("Admin","Local pass");
        source.Create("Admin",new("DemoUser","department","Demo A",true),"First pass");
        client.Create("Admin",new("DemoUser","quality","",true),"Old pass");
        var link=Link.Source(dir);
        source.PublishAccounts(link,"Admin");
        var reader=Link.Reader(dir,link.Code);
        var original=File.ReadAllBytes(link.FileName);
        if(client.SignInShared(reader,"demouser","First pass") is not {Role:"department",Department:"Demo A"} ||
           client.SignInShared(reader,"DemoUser","Old pass")!=null ||
           client.SignInShared(reader,"Admin","Source pass")!=null ||
           client.SignInShared(reader,"Admin","Local pass")?.Role!="admin")
            throw new Exception("Account pairing failed");
        source.Reset("Admin","DemoUser","Second pass");
        source.Create("Admin",new("DemoShop","workshop","",true),"Shop pass");
        source.PublishAccounts(link,"Admin");
        if(client.SignInShared(reader,"DemoUser","First pass")!=null ||
           client.SignInShared(reader,"DemoUser","Second pass")==null ||
           client.SignInShared(reader,"DemoShop","Shop pass")?.Role!="workshop")
            throw new Exception("New account or password not received");
        source.Update("Admin","DemoUser","Demo A",false);
        source.PublishAccounts(link,"Admin");
        if(client.SignInShared(reader,"DemoUser","Second pass")!=null)throw new Exception("Inactive login");
        source.DeleteInactive("Admin","DemoUser");
        source.PublishAccounts(link,"Admin");
        if(client.SharedList(reader).Any(x=>x.Name=="DemoUser"))throw new Exception("Stale account");
        try{client.SharedList(reader with{KeyBytes=RandomNumberGenerator.GetBytes(32)});throw new Exception("Wrong pairing key accepted");}
        catch(CryptographicException){}
        File.WriteAllBytes(link.FileName,original);
        try{client.SharedList(reader);throw new Exception("Old snapshot accepted");}
        catch(InvalidDataException){}
        File.Delete(link.FileName);
        if(client.SignInShared(reader,"Admin","Local pass")==null)throw new Exception("Local admin unavailable");
        try{client.SignInShared(reader,"DemoUser","Old pass");throw new Exception("Offline fallback");}
        catch(FileNotFoundException){}
    }
}
