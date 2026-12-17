using CckMc.Desktop;
using System.Security.Cryptography;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Data.Sqlite;

var path=Environment.GetEnvironmentVariable("VCK_ACCOUNTS_DB");
if(string.IsNullOrWhiteSpace(path)||!Path.IsPathFullyQualified(path)||path.StartsWith(@"\\"))
    throw new InvalidOperationException("Set VCK_ACCOUNTS_DB to an absolute path on a private local disk.");
var store=new AccountStore(path);
if(args is ["init"])
{
    if(File.Exists(path))throw new InvalidOperationException("Database already exists.");
    Console.WriteLine($"New central admin password ({AccountStore.PasswordMinimum}–{AccountStore.PasswordMaximum} characters):");
    string ReadSecret()
    {
        if(Console.IsInputRedirected)return Console.ReadLine()??"";
        var value="";
        while(true){
            var key=Console.ReadKey(true);
            if(key.Key==ConsoleKey.Enter)return value;
            if(key.Key==ConsoleKey.Backspace && value.Length>0)value=value[..^1];
            if(!char.IsControl(key.KeyChar))value+=key.KeyChar;
        }
    }
    var pass=ReadSecret();
    Console.WriteLine("Repeat password:");
    if(!AccountStore.ValidSecret(pass)||pass!=ReadSecret())throw new InvalidOperationException("Check password length and confirmation.");
    store.Bootstrap("admin",pass);
    return;
}
if(!File.Exists(path))throw new InvalidOperationException("Initialize the central database with init first.");
var builder=WebApplication.CreateBuilder(args);
var port=int.Parse(Environment.GetEnvironmentVariable("VCK_ACCOUNTS_PORT")??"7443");
builder.WebHost.ConfigureKestrel(k=>{
    k.Limits.MaxRequestBodySize=8192;
    if(Environment.GetEnvironmentVariable("VCK_ACCOUNTS_LOCAL_ONLY")=="1")k.ListenLocalhost(port,o=>o.UseHttps());
    else k.ListenAnyIP(port,o=>o.UseHttps());
});
builder.Services.AddRateLimiter(o=>{
    o.RejectionStatusCode=429;
    o.AddPolicy("login",ctx=>RateLimitPartition.GetFixedWindowLimiter(ctx.Connection.RemoteIpAddress?.ToString()??"unknown",
        _=>new FixedWindowRateLimiterOptions{PermitLimit=10,Window=TimeSpan.FromMinutes(1)}));
});
var app=builder.Build();
app.UseRateLimiter();
var sessions=new Dictionary<string,(AppUser User,DateTimeOffset Until)>();
var gate=new object();
app.MapPost("/v1/login",(Credentials c,HttpContext http)=>{
    http.Response.Headers.CacheControl="no-store";
    if(string.IsNullOrWhiteSpace(c.Name)||string.IsNullOrEmpty(c.Password))return Results.Unauthorized();
    lock(gate){
        var user=store.Authenticate(c.Name,c.Password);
        if(user==null)return Results.Unauthorized();
        var now=DateTimeOffset.UtcNow;
        foreach(var old in sessions.Where(p=>p.Value.Until<=now).Select(p=>p.Key).ToArray())sessions.Remove(old);
        if(sessions.Count>=10000)return Results.StatusCode(503);
        var token=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        sessions.Add(token,(user,c.Remember&&user.Role!="admin"?now.AddDays(30):now.AddHours(12)));
        return Results.Ok(new{user,token});
    }
}).RequireRateLimiting("login");
app.MapPost("/v1/accounts",(Operation op,HttpContext http)=>{
    http.Response.Headers.CacheControl="no-store";
    var auth=http.Request.Headers.Authorization.ToString();
    if(!auth.StartsWith("Bearer ",StringComparison.Ordinal))return Results.Unauthorized();
    var token=auth[7..];
    lock(gate){
        if(!sessions.TryGetValue(token,out var session)||session.Until<=DateTimeOffset.UtcNow||
            store.Current(session.User.Name)!=session.User)return Results.Unauthorized();
        var actor=session.User.Name;
        if(op.Action=="whoami")return Results.Ok(session.User);
        if(op.Action=="logout"){sessions.Remove(token);return Results.Ok();}
        if(op.Action!="password"&&session.User.Role!="admin")return Results.StatusCode(403);
        if(op.Action=="list")return Results.Ok(store.List(actor));
        if(string.IsNullOrWhiteSpace(op.Name)||op.Name.Length>80)return Results.BadRequest();
        void Revoke(string name){
            foreach(var key in sessions.Where(p=>p.Value.User.Name.Normalize().ToUpperInvariant()==name.Trim().Normalize().ToUpperInvariant()).Select(p=>p.Key).ToArray())
                sessions.Remove(key);
        }
        try{
            switch(op.Action){
                case "create" when op.Role is "department" or "quality" or "workshop":
                    store.Create(actor,new(op.Name,op.Role,op.Department??"",true),op.Password??"");break;
                case "update" when op.Active.HasValue:
                    store.Update(actor,op.Name,op.Department??"",op.Active.Value);Revoke(op.Name);break;
                case "delete":store.DeleteInactive(actor,op.Name);Revoke(op.Name);break;
                case "reset":store.Reset(actor,op.Name,op.Password??"");Revoke(op.Name);break;
                case "password" when op.Name==actor:
                    store.Change(actor,op.OldPassword??"",op.Password??"");Revoke(actor);break;
                default:return Results.BadRequest();
            }
            return Results.Ok();
        }
        catch(UnauthorizedAccessException){return Results.StatusCode(403);}
        catch(Exception ex) when(ex is InvalidDataException or InvalidOperationException or SqliteException or ArgumentException)
        {return Results.Conflict();}
    }
});
app.Run();

record Credentials(string Name,string Password,bool Remember=false);
record Operation(string Action,string? Name,string? Role,string? Department,bool? Active,string? Password,string? OldPassword);
