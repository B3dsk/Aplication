#if !VCK_DEMO
using System.Security.Cryptography;
using System.Text.Json;

namespace CckMc.Desktop;

internal sealed partial class AccountStore
{
    // A ticket is usable only with the same signed account, credential and source.
    internal sealed record Ticket(string Name,DateTimeOffset Until,byte[] Proof);
    static byte[] Proof(Link link,Entry entry,DateTimeOffset until)=>
        HMACSHA256.HashData(entry.HashBytes,JsonSerializer.SerializeToUtf8Bytes(
            new {link.Fingerprint,entry.User,entry.Salt,until}));

    internal AppUser? LoginReader(Link link,string name,string secret,bool remember,out Ticket? ticket)
    {
        ticket=null;
        if(name.Length>80||secret.Length>256||link.Publisher||Current(name)?.Role=="admin")return null;
        var entry=Receive(link).Entries.SingleOrDefault(x=>Key(x.User.Name)==Key(name));
        var derived=Hash(secret,entry?.Salt??new byte[32]);
        try
        {
            if(entry==null||!entry.User.Active||!CryptographicOperations.FixedTimeEquals(derived,entry.HashBytes))return null;
            if(remember)
            {
                var until=DateTimeOffset.UtcNow.AddDays(30);
                ticket=new(entry.User.Name,until,Proof(link,entry,until));
            }
            return entry.User;
        }
        finally{CryptographicOperations.ZeroMemory(derived);}
    }

    internal AppUser? StartReader(Link link,Ticket? ticket,out int count)
    {
        var entries=Receive(link).Entries;
        count=entries.Count(x=>x.User.Active);
        if(ticket==null||ticket.Until<=DateTimeOffset.UtcNow||Current(ticket.Name)?.Role=="admin")return null;
        var entry=entries.SingleOrDefault(x=>x.User.Name==ticket.Name);
        return entry!=null && entry.User.Active &&
            CryptographicOperations.FixedTimeEquals(ticket.Proof,Proof(link,entry,ticket.Until))?entry.User:null;
    }

    internal static string ProtectTicket(Ticket ticket)=>Convert.ToBase64String(ProtectedData.Protect(
        JsonSerializer.SerializeToUtf8Bytes(ticket),null,DataProtectionScope.CurrentUser));
    internal static Ticket? ReadTicket(string content)=>JsonSerializer.Deserialize<Ticket>(
        ProtectedData.Unprotect(Convert.FromBase64String(content),null,DataProtectionScope.CurrentUser));
}

internal sealed partial class MainWindow
{
    static string SessionFile=>AccountStore.DefaultPath+".session";
    static void ForgetLogin()=>File.Delete(SessionFile);

    static AppUser? StartAccounts(AccountStore store,LoginWindow login)
    {
        try
        {
            var link=Pairing();
            if(link is not {Publisher:false})
            {
                login.Connection(link==null?"Lokálne účty":"Tento počítač je zdrojom účtov.",false);
                return null;
            }
            AccountStore.Ticket? ticket=null;
            if(File.Exists(SessionFile))
            {
                try{ticket=AccountStore.ReadTicket(File.ReadAllText(SessionFile));}
                catch(Exception){ForgetLogin();}
            }
            var user=store.StartReader(link,ticket,out int count);
            if(user!=null)return user;
            if(ticket!=null)ForgetLogin();
            login.Connection($"Spoločné účty načítané • aktívne účty: {count}",true);
        }
        catch(Exception)
        {
            login.Connection("Účty nedostupné. Skontrolujte OneDrive a skúste znova.",true,true);
        }
        return null;
    }
}
#endif
