namespace CckMc.Desktop;
internal sealed partial class MainWindow
{
    static void VerifyFolderAccounts()
    {
        using var temp=new TemporaryLibrary();
        var root=temp.PathName;
        var a=Path.Combine(root,"Plant Maintenance VCK - VCK-MC");
        var b=Path.Combine(root,"second","VCK-MC");
        foreach(var folder in new[]{a,b})
            foreach(var sub in new[]{"Database","Certificates","Sync"})Directory.CreateDirectory(Path.Combine(folder,sub));
        if(LibraryCandidates([a,root]).Length!=1||LibraryCandidates([root,b]).Length!=2)
            throw new Exception("Library discovery");
        var first=new AccountStore.FolderAccounts(a,Path.Combine(root,"a.pin"));
        var second=new AccountStore.FolderAccounts(b,Path.Combine(root,"b.pin"));
        void Sync(string from,string to){
            var dir=Path.Combine(to,"Central_Accounts");
            Directory.CreateDirectory(dir);
            foreach(var file in Directory.GetFiles(Path.Combine(from,"Central_Accounts")))
                File.Copy(file,Path.Combine(dir,Path.GetFileName(file)),true);
        }
        const string password="Usr123";
        const string adminPassword="Adm123";
        try{first.Initialize("12345");throw new Exception("Short admin password accepted");}
        catch(InvalidDataException){}
        if(!AccountStore.FolderAccounts.ValidAdminPassword(password)||AccountStore.FolderAccounts.ValidAdminPassword("12345")||AccountStore.FolderAccounts.ValidAdminPassword(new string('x',30)))
            throw new Exception("Admin length regression");
        first.Initialize(adminPassword);
        Sync(a,b);
        second.Check();
        if(first.Login("admin","admin")!=null||first.Login("admin",adminPassword)==null||second.Login("admin",adminPassword)==null)
            throw new Exception("Portable administrator");
        var dbPolicy=first.SignCurrentDbPolicy(true);
        if(!second.ReadCurrentDbPolicy(dbPolicy)||second.ReadCurrentDbPolicy(first.SignCurrentDbPolicy(false)))throw new Exception("Current DB policy");
        var on=first.SignExchangePolicy(true);
        var off=first.SignExchangePolicy(false);
        if(!second.ReadExchangePolicy(on)||second.ReadExchangePolicy(off))throw new Exception("Shared exchange setting failed");
        first.List();second.List();
        try{first.Write("create","TooShort","workshop",password:"12345");throw new Exception("Short shared password accepted");}catch(InvalidDataException){}
        first.Write("create","UserOne","workshop",password:password);
        second.Write("create","UserTwo","quality",password:password);
        Sync(a,b);Sync(b,a);
        var admin=new AppUser("admin","admin","",true);
        if(first.Poll(admin)!=(true,true)||second.Poll(admin)!=(true,true))throw new Exception("New account missed by poll");
        if(first.List().Length!=3||second.List().Length!=3)throw new Exception("Independent concurrent writes");
        if(second.Poll(admin)!=(true,false))throw new Exception("Unchanged list rebuilt");
        var guest=new AccountStore.FolderAccounts(b,Path.Combine(root,"guest.pin"));
        if(guest.Login("UserOne",password)?.Role!="workshop"||guest.Login("UserTwo",password)?.Role!="quality")
            throw new Exception("Multiple users on same PC");
        try{guest.Write("create","Third","quality",password:password);throw new Exception("Non-admin write");}
        catch(UnauthorizedAccessException){}
        var session=guest.Login("UserOne",password)!;
        if(!guest.ReadExchangePolicy(on))throw new Exception("Shared setting not readable by workshop");
        try{guest.SignExchangePolicy(true);throw new Exception("Workshop changed shared setting");}catch(UnauthorizedAccessException){}
        if(!guest.Poll(session).Valid)throw new Exception("Valid session revoked");
        try{first.Write("reset","UserOne",password:"12345");throw new Exception("Short reset password accepted");}catch(InvalidDataException){}
        first.Write("reset","UserOne",password:password+"A");
        Sync(a,b);
        if(guest.Poll(session).Valid||!second.Poll(admin).Changed)throw new Exception("Session survived password reset");
        try{second.Write("update","UserOne",active:false);throw new Exception("Stale edit accepted");}
        catch(InvalidOperationException){}
        if(guest.Login("UserOne",password)!=null||guest.Login("UserOne",password+"A")==null)
            throw new Exception("Reset not visible");
        second.List();first.List();
        first.Write("update","UserOne",active:false);
        var other=new AccountStore.FolderAccounts(a,Path.Combine(root,"other.pin"));
        var active=other.Login("UserTwo",password)!;
        first.Write("update","UserTwo",active:false);
        if(other.Poll(active).Valid)throw new Exception("Deactivated session still valid");
        second.Write("reset","UserOne",password:password+"B");
        Sync(a,b);Sync(b,a);
        if(guest.Login("UserOne",password+"B")!=null||first.List().Single(u=>u.Name=="UserOne").Active)
            throw new Exception("Conflict not blocked");
        first.Write("delete","UserOne");
        Sync(a,b);
        if(second.List().Length!=2)throw new Exception("Deletion not synced");
        var entry=Directory.GetFiles(second.Folder,"*.vck").First();
        var data=File.ReadAllBytes(entry);
        File.Delete(entry);
        try{second.Check();throw new Exception("Rollback accepted");}catch(InvalidDataException){}
        File.WriteAllBytes(entry,data);
        var packet=System.Text.Json.Nodes.JsonNode.Parse(data)!;
        packet["Signature"]=Convert.ToBase64String(new byte[64]);
        File.WriteAllText(entry,packet.ToJsonString());
        try{second.Check();throw new Exception("Bad signature accepted");}catch(InvalidDataException){}
        File.WriteAllBytes(entry,data);
        // Existing credentials cannot be bypassed by the DEV default.
        try{first.ChangeAdminPassword("wrong","admin",true);throw new Exception("Unauthenticated admin reset");}catch(UnauthorizedAccessException){}
        first.ChangeAdminPassword(adminPassword,"admin",true);
        Sync(a,b);
        if(second.Poll(admin).Valid||second.Login("admin",adminPassword)!=null||second.Login("admin","admin")==null)
            throw new Exception("DEV default rotation");
        if(second.List().Length!=2)throw new Exception("Accounts lost during admin rotation");
        var fresh=Path.Combine(root,"fresh");Directory.CreateDirectory(fresh);
        var freshAccounts=new AccountStore.FolderAccounts(fresh,Path.Combine(root,"fresh.pin"));
        freshAccounts.Initialize("admin",true);
        if(freshAccounts.Login("admin","admin")==null)throw new Exception("DEV default bootstrap");
        // Named administrators have individual credentials, never the master signing key.
        second.List();
        second.Write("create","DemoAdminOne","admin",password:"DemoAdmin123");
        second.Write("create","DemoAdminTwo","admin",password:"DemoAdmin456");
        second.Write("update","UserTwo",role:"admin",active:true);
        Sync(b,a);
        var delegated=new AccountStore.FolderAccounts(a,Path.Combine(root,"delegated.pin"));
        var named=delegated.Login("DemoAdminOne","DemoAdmin123")??throw new Exception("Named admin login");
        if(named.Role!="admin"||delegated.HasAdmin||!delegated.Poll(named).Valid||delegated.List().Length!=4)
            throw new Exception("Named admin role/list regression");
        if(!delegated.ReadCurrentDbPolicy(dbPolicy)||!delegated.ReadExchangePolicy(on))throw new Exception("Named admin cannot read policies");
        try{delegated.SignCurrentDbPolicy(false);throw new Exception("Named admin got master signing rights");}catch(UnauthorizedAccessException){}
        try{delegated.Write("create","Forbidden","admin",password:"DemoAdmin999");throw new Exception("Named admin got account signing rights");}catch(UnauthorizedAccessException){}
        var promoted=new AccountStore.FolderAccounts(a,Path.Combine(root,"promoted.pin"));
        if(promoted.Login("UserTwo",password)?.Role!="admin")throw new Exception("Promotion did not preserve password");
        if(delegated.Login("DemoAdminTwo","DemoAdmin123")!=null||delegated.Login("DemoAdminTwo","DemoAdmin456")?.Role!="admin")throw new Exception("Independent admin credentials");
        named=delegated.Login("DemoAdminOne","DemoAdmin123")!;
        second.List();second.Write("update","DemoAdminOne",active:false);
        Sync(b,a);
        if(delegated.Poll(named).Valid||delegated.Login("DemoAdminOne","DemoAdmin123")!=null)throw new Exception("Named admin revocation");
        if(first.Login("admin","admin")?.Role!="admin")throw new Exception("Master admin lost");
        delegated.Close();promoted.Close();
        freshAccounts.Close();first.Close();second.Close();
    }
    sealed class TemporaryLibrary:IDisposable
    {
        internal readonly string PathName=Directory.CreateTempSubdirectory("vck-test-").FullName;
        public void Dispose()=>Directory.Delete(PathName,true);
    }
}
