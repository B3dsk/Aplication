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
#if !VCK_DEMO
        if(client.StartReader(reader,null,out var count)!=null||count!=1)
            throw new Exception("Startup list or opt-in failure");
        if(client.LoginReader(reader,"DemoUser","First pass",true,out var ticket)==null||ticket==null)
            throw new Exception("Remembered sign-in not created");
        var restored=ReadTicket(ProtectTicket(ticket));
        if(client.StartReader(reader,restored,out _) is not {Department:"Demo A"} ||
           client.StartReader(reader,ticket with{Until=DateTimeOffset.UtcNow.AddDays(-1)},out _)!=null ||
           client.StartReader(reader,ticket with{Proof=new byte[32]},out _)!=null ||
           client.LoginReader(reader,"Admin","Local pass",true,out _)!=null ||
           client.LoginReader(reader,"DemoUser","First pass",false,out var optedOut)==null||optedOut!=null)
            throw new Exception("Startup proof or expiry regression");
#endif
        source.Reset("Admin","DemoUser","Second pass");
        source.Create("Admin",new("DemoShop","workshop","",true),"Shop pass");
        source.PublishAccounts(link,"Admin");
        if(client.SignInShared(reader,"DemoUser","First pass")!=null ||
           client.SignInShared(reader,"DemoUser","Second pass")==null ||
           client.SignInShared(reader,"DemoShop","Shop pass")?.Role!="workshop")
            throw new Exception("New account or password not received");
#if !VCK_DEMO
        if(client.StartReader(reader,restored,out _)!=null ||
           client.LoginReader(reader,"DemoUser","Second pass",true,out var changed)==null||changed==null)
            throw new Exception("Password change did not invalidate remembered sign-in");
#endif
        source.Update("Admin","DemoUser","Demo A",false);
        source.PublishAccounts(link,"Admin");
        if(client.SignInShared(reader,"DemoUser","Second pass")!=null)throw new Exception("Inactive login");
#if !VCK_DEMO
        if(client.StartReader(reader,changed,out _)!=null)throw new Exception("Inactive session accepted");
#endif
        source.DeleteInactive("Admin","DemoUser");
        source.PublishAccounts(link,"Admin");
        if(client.SharedList(reader).Any(x=>x.Name=="DemoUser"))throw new Exception("Stale account");
        try{client.SharedList(reader with{KeyBytes=RandomNumberGenerator.GetBytes(32)});throw new Exception("Wrong pairing key accepted");}
        catch(CryptographicException){}
        File.WriteAllBytes(link.FileName,original);
        try{client.SharedList(reader);throw new Exception("Old snapshot accepted");}
        catch(InvalidDataException){}
        File.Delete(link.FileName);
#if !VCK_DEMO
        try{client.StartReader(reader,changed,out _);throw new Exception("Offline session accepted");}
        catch(FileNotFoundException){}
#endif
        if(client.SignInShared(reader,"Admin","Local pass")==null)throw new Exception("Local admin unavailable");
        try{client.SignInShared(reader,"DemoUser","Old pass");throw new Exception("Offline fallback");}
        catch(FileNotFoundException){}
    }
}
