namespace CckMc.Desktop;
internal sealed partial class AccountStore
{
    static void VerifyCentral(string dir){
        var a=new AccountStore(Path.Combine(dir,"a.db"));
        var b=new AccountStore(Path.Combine(dir,"b.db"));
        a.Bootstrap("Admin","Test source A");
        b.Bootstrap("Admin","Test source B");
        a.Create("Admin",new("TestUser","department","Test",true),"Test secret A");
        b.Create("Admin",new("TestUser","quality","",true),"Test secret B");
        b.Create("Admin",new("Other","workshop","",true),"Test secret C");
        var file=Path.Combine(dir,Central.FileName);
        Central.Create(file,a,"Admin","Test source A","Shared admin");
        try{Central.Create(file,b,"Admin","Test source B","Shared admin");throw new Exception("Duplicate source");}catch(IOException){}
        using(var stale=new Central(file)){
            using(var pc=new Central(file)){
                if(pc.Store.Authenticate("TestUser","Test secret A")?.Role!="department"||
                   pc.Store.Authenticate("TestUser","Test secret B")!=null||
                   pc.Store.Authenticate("Admin","Test source B")!=null||pc.Store.Authenticate("Admin","Test source A")!=null||pc.Store.Authenticate("Admin","Shared admin")==null)throw new Exception("Conflicting accounts");
                if(pc.ImportMissing(b,"Admin")!=1||pc.Store.Current("Other")?.Active!=false)throw new Exception("Unsafe merge");
                pc.Store.Create("Admin",new("NewUser","workshop","",true),"New test password");
                pc.Save();
            }
            try{stale.Save();throw new Exception("Stale update");}catch(InvalidOperationException){}
        }
        using(var second=new Central(file)){
            if(second.Store.Authenticate("NewUser","New test password")==null)throw new Exception("Shared login");
            second.Store.Update("Admin","TestUser","Test",false);
            second.Store.Reset("Admin","NewUser","New reset password");
            second.Save();
        }
        using(var first=new Central(file)){
            if(first.Store.Authenticate("TestUser","Test secret A")!=null||
               first.Store.Authenticate("NewUser","New reset password")==null||
               a.Current("TestUser")?.Active!=true||b.Current("TestUser")?.Role!="quality")throw new Exception("Central separation");
        }
        File.Copy(file,Path.Combine(dir,"conflict.vckusers"));
        try{using var duplicate=new Central(file);throw new Exception("Conflict unnoticed");}catch(InvalidDataException){}
    }
}
