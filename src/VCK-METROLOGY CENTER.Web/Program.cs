using Microsoft.AspNetCore.RateLimiting;
using System.Globalization;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using CckMc;

var builder=WebApplication.CreateBuilder(args);
if(args is ["hash-password"])
{
    Console.Write("Password (min. 14 characters): ");
    var secret=new System.Text.StringBuilder();
    while(true)
    {
        var key=Console.ReadKey(true);
        if(key.Key==ConsoleKey.Enter) break;
        if(key.Key==ConsoleKey.Backspace){if(secret.Length>0) secret.Length--;continue;}
        if(!char.IsControl(key.KeyChar)) secret.Append(key.KeyChar);
    }
    Console.WriteLine();
    if(secret.Length<14) throw new InvalidOperationException("Password too short");
    Console.WriteLine(new PasswordHasher<string>().HashPassword("cckmc",secret.ToString()));
    return;
}
var configFile=Environment.GetEnvironmentVariable("CCKMC_CONFIG")??throw new InvalidOperationException("Set CCKMC_CONFIG to an external configuration file.");
var settings=JsonSerializer.Deserialize<Settings>(File.ReadAllText(configFile),new JsonSerializerOptions{PropertyNameCaseInsensitive=true})??throw new InvalidDataException("Missing config");
settings.Validate();
builder.Services.AddSingleton(settings);
builder.Services.AddSingleton<Store>();
builder.Services.AddSingleton<MirrorState>();
builder.Services.AddHostedService<MirrorWorker>();
builder.Services.AddAntiforgery(o=>{o.Cookie.SecurePolicy=CookieSecurePolicy.Always;o.Cookie.SameSite=SameSiteMode.Strict;});
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(o=>{
    o.LoginPath="/login";o.AccessDeniedPath="/denied";
    o.Cookie.Name="__Host-cckmc";o.Cookie.SecurePolicy=CookieSecurePolicy.Always;o.Cookie.HttpOnly=true;o.Cookie.SameSite=SameSiteMode.Strict;
    o.ExpireTimeSpan=TimeSpan.FromHours(2);o.SlidingExpiration=false;
    o.Events.OnValidatePrincipal=async ctx=>{
        var account=settings.Accounts.SingleOrDefault(a=>a.Name==ctx.Principal?.Identity?.Name);
        if(account==null||!ctx.Principal!.IsInRole(account.Role)||ctx.Principal.FindFirst("department")?.Value!=(account.Department??""))
        {ctx.RejectPrincipal();await ctx.HttpContext.SignOutAsync();}
    };
});
builder.Services.AddAuthorization();
builder.Services.AddRateLimiter(o=>{o.AddFixedWindowLimiter("login",r=>{r.PermitLimit=8;r.Window=TimeSpan.FromMinutes(1);r.QueueLimit=0;});o.RejectionStatusCode=429;});
var app=builder.Build();
app.Services.GetRequiredService<Store>().Initialize();
app.Use(async (ctx,next)=>{
    ctx.Response.Headers["Cache-Control"]="no-store";
    ctx.Response.Headers["X-Content-Type-Options"]="nosniff";
    ctx.Response.Headers["Content-Security-Policy"]="default-src 'none'; style-src 'unsafe-inline'; form-action 'self'; frame-ancestors 'none'; base-uri 'none'";
    ctx.Response.Headers["Referrer-Policy"]="no-referrer";
    if(!ctx.Request.IsHttps){ctx.Response.StatusCode=400;await ctx.Response.WriteAsync("HTTPS required.");return;}
    await next();
});
app.UseRouting();app.UseRateLimiter();app.UseAuthentication();app.UseAuthorization();
app.MapGet("/login",(HttpContext c,IAntiforgery af)=>Ui.Page("Prihlásenie",Ui.Login(af.GetAndStoreTokens(c).RequestToken!)));
app.MapPost("/login",async (HttpContext c,IAntiforgery af)=>{
    if(!await ValidForm(c,af)) return Results.BadRequest();
    var form=await c.Request.ReadFormAsync();
    var name=form["name"].ToString();var pass=form["password"].ToString();
    var account=settings.Accounts.SingleOrDefault(a=>a.Name==name);
    if(pass.Length>1024||account==null||new PasswordHasher<string>().VerifyHashedPassword("cckmc",account.PasswordHash,pass)==PasswordVerificationResult.Failed)
        return Ui.Page("Prihlásenie",Ui.Login(af.GetAndStoreTokens(c).RequestToken!)+"<p class='error'>Nesprávne prihlasovacie údaje.</p>");
    var identity=new ClaimsIdentity([new Claim(ClaimTypes.Name,account.Name),new Claim(ClaimTypes.Role,account.Role),new Claim("department",account.Department??"")],CookieAuthenticationDefaults.AuthenticationScheme);
    await c.SignInAsync(new ClaimsPrincipal(identity));return Results.Redirect("/");
}).RequireRateLimiting("login");
app.MapPost("/logout",async(HttpContext c,IAntiforgery af)=>{
    if(!await ValidForm(c,af)) return Results.BadRequest();
    await c.SignOutAsync();return Results.Redirect("/login");
}).RequireAuthorization();
app.MapGet("/denied",()=>Results.StatusCode(403));
app.MapGet("/",(HttpContext c,Store store,IAntiforgery af,MirrorState mirror)=>{
    var account=Current(c);
    var rows=store.List(account,c.Request.Query["q"].ToString(),c.Request.Query["department"].ToString());
    var token=af.GetAndStoreTokens(c).RequestToken!;
    return Ui.Page("Evidencia meradiel",Ui.Dashboard(account,rows,token,mirror,store.Departments(account)));
}).RequireAuthorization();
app.MapGet("/instrument/{id:long}",(long id,HttpContext c,Store store,IAntiforgery af)=>{
    var account=Current(c);var row=store.One(account,id);
    if(row==null)return Results.NotFound();
    return Ui.Page("Karta meradla",Ui.Detail(account,row,store.History(account,id),af.GetAndStoreTokens(c).RequestToken!,store.Departments(account)));
}).RequireAuthorization();
app.MapGet("/new",(HttpContext c,Store store,IAntiforgery af)=>{
    if(!Current(c).CanWrite)return Results.StatusCode(403);
    return Ui.Page("Nové meradlo",Ui.Edit(null,store.Departments(Current(c)),af.GetAndStoreTokens(c).RequestToken!));
}).RequireAuthorization();
app.MapPost("/save",async(HttpContext c,Store store,IAntiforgery af)=>{
    var actor=Current(c);if(!actor.CanWrite)return Results.StatusCode(403);
    if(!await ValidForm(c,af))return Results.BadRequest();
    try {var id=store.Save(actor,await c.Request.ReadFormAsync());return Results.Redirect("/instrument/"+id);}
    catch(InvalidDataException e){return Ui.Page("Kontrola údajov","<p class='error'>"+Ui.E(e.Message)+"</p><a href='/'>Späť na evidenciu</a>");}
    catch(SqliteException e) when(e.SqliteErrorCode==19){return Ui.Page("Kontrola údajov","<p class='error'>Duplicita alebo neplatné údaje.</p><a href='/'>Späť</a>");}
}).RequireAuthorization();
app.MapGet("/excel",(HttpContext c,MirrorState mirror)=>{
    if(!Current(c).CanWrite)return Results.StatusCode(403);
    var path=Path.Combine(settings.MirrorDirectory,"CCK-MC_Evidencia.xlsx");
    if(!File.Exists(path))return Results.NotFound();
    // Open a consistent handle; allow publisher to replace file even during download.
    var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
    return Results.File(stream,"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet","CCK-MC_Evidencia.xlsx");
}).RequireAuthorization();
app.Run();
Account Current(HttpContext c)=>settings.Accounts.Single(a=>a.Name==c.User.Identity!.Name);
static async Task<bool> ValidForm(HttpContext c,IAntiforgery af)
{
    if(!c.Request.HasFormContentType)return false;
    try{await af.ValidateRequestAsync(c);return true;}catch(AntiforgeryValidationException){return false;}
}
public sealed record Account(string Name,string Role,string? Department,string PasswordHash)
{
    public bool CanWrite=>Role is "workshop" or "admin";
}
public sealed record Settings(string Database,string MirrorDirectory,Account[] Accounts)
{
    public void Validate()
    {
        if(!Path.IsPathFullyQualified(Database)||!File.Exists(Database)||!Path.IsPathFullyQualified(MirrorDirectory))
            throw new InvalidDataException("Configure existing DB and absolute mirror directory");
        if(Accounts==null||Accounts.Length==0||Accounts.Count(a=>a.Role=="admin")!=1||
           Accounts.Any(a=>string.IsNullOrWhiteSpace(a.Name)||string.IsNullOrWhiteSpace(a.PasswordHash)||
           a.Role is not ("admin" or "workshop" or "department" or "quality")||
           (a.Role=="department"&&string.IsNullOrWhiteSpace(a.Department)))||
           Accounts.Select(a=>a.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=Accounts.Length||
           Accounts.Where(a=>a.Role=="department").Select(a=>a.Department!.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=Accounts.Count(a=>a.Role=="department"))
            throw new InvalidDataException("Invalid accounts configuration");
    }
}
