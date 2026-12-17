using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace CckMc.Desktop;

internal sealed class CentralAccounts
{
    static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web);
    readonly HttpClient client;
    string? token;
    internal string Host=>client.BaseAddress!.Authority;
    internal CentralAccounts(string address)
    {
        if(!Uri.TryCreate(address,UriKind.Absolute,out var uri)||uri.Scheme!="https"||
            uri.UserInfo!=""||uri.Query!=""||uri.Fragment!=""||uri.AbsolutePath!="/")
            throw new InvalidDataException("Neplatná adresa VCK_ACCOUNTS_URL. Použite HTTPS a názov servera s portom.");
        client=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false})
            {BaseAddress=uri,Timeout=TimeSpan.FromSeconds(12)};
    }
    record Access(AppUser User,string Token);
    string Send(string endpoint,object payload)
    {
        using var request=new HttpRequestMessage(HttpMethod.Post,endpoint);
        request.Content=new StringContent(JsonSerializer.Serialize(payload,Json),System.Text.Encoding.UTF8,"application/json");
        if(token!=null)request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",token);
        using var response=client.Send(request);
        if(!response.IsSuccessStatusCode)throw new InvalidOperationException(response.StatusCode switch{
            HttpStatusCode.Unauthorized=>endpoint=="v1/login"?"Nesprávne meno, heslo alebo neaktívny účet.":"Prihlásenie vypršalo. Spustite aplikáciu znova.",
            HttpStatusCode.Forbidden=>"Nemáte oprávnenie na túto operáciu alebo nesedí pôvodné heslo.",
            HttpStatusCode.Conflict=>"Zmena nebola uložená. Skontrolujte meno, oddelenie a stav účtu a obnovte zoznam.",
            HttpStatusCode.TooManyRequests=>"Priveľa pokusov. Počkajte minútu.",
            HttpStatusCode.BadRequest=>"Skontrolujte údaje. Správca potrebuje heslo s 14 až 29 znakmi.",
            _=>"Služba účtov je nedostupná."});
        return response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
    }
    internal AppUser? Confirm(string name,string password)
    {
        var access=JsonSerializer.Deserialize<Access>(Send("v1/login",new{name,password}),Json)??throw new InvalidDataException();
        using var request=new HttpRequestMessage(HttpMethod.Post,"v1/accounts"){
            Content=new StringContent("{\"action\":\"logout\"}",System.Text.Encoding.UTF8,"application/json")};
        request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",access.Token);
        using var result=client.Send(request);
        result.EnsureSuccessStatusCode();
        return access.User;
    }
    internal AppUser[] List()=>JsonSerializer.Deserialize<AppUser[]>(Send("v1/accounts",new{action="list"}),Json)??throw new InvalidDataException();
    internal void Write(string action,string name,string? role=null,string? department=null,bool? active=null,string? password=null,string? oldPassword=null)
        =>Send("v1/accounts",new{action,name,role,department,active,password,oldPassword});
#if !VCK_DEMO
    string Cache=>AccountStore.DefaultPath+".central";
    byte[] Scope=>System.Text.Encoding.UTF8.GetBytes(client.BaseAddress!.AbsoluteUri);
    internal void Forget()=>File.Delete(Cache);
    internal AppUser? Login()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Cache)!);
        if(File.Exists(Cache)){
            try{
                token=Convert.ToHexString(ProtectedData.Unprotect(File.ReadAllBytes(Cache),Scope,DataProtectionScope.CurrentUser));
                return JsonSerializer.Deserialize<AppUser>(Send("v1/accounts",new{action="whoami"}),Json)??throw new InvalidDataException();
            }catch(Exception){token=null;Forget();}
        }
        using var login=new LoginWindow();
        login.Connection("Centrálne účty • "+Host,true);
        while(login.ShowDialog()==DialogResult.OK){
            try{
                var access=JsonSerializer.Deserialize<Access>(Send("v1/login",new{name=login.Username,password=login.Password,remember=login.Remember}),Json)??throw new InvalidDataException();
                token=access.Token;
                if(login.Remember&&access.User.Role!="admin"){
                    try{File.WriteAllBytes(Cache,ProtectedData.Protect(Convert.FromHexString(token),Scope,DataProtectionScope.CurrentUser));}
                    catch(Exception){UiLanguage.Message("Prihlásenie platí iba do zatvorenia aplikácie.");}
                }
                return access.User;
            }catch(Exception ex){UiLanguage.Message("Centrálne účty • "+Host+"\n"+ex.Message);}
            login.ResetSecret();
            login.DialogResult=DialogResult.None;
        }
        return null;
    }
#endif
}
