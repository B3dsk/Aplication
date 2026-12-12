using System.Net;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace CckMc.DevServer;
internal static class Program
{
    const int Port=8765;
    static bool Private(IPAddress ip)
    {
        if(ip.AddressFamily!=System.Net.Sockets.AddressFamily.InterNetwork)return false;
        var b=ip.GetAddressBytes();return b[0]==10||(b[0]==192&&b[1]==168)||(b[0]==172&&b[1]>=16&&b[1]<=31);
    }
    static string DefaultDb()
    {
        var root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"CCK-MC","data");
        var settings=Path.Combine(root,"data-source.json");
        if(File.Exists(settings)){
            using var json=JsonDocument.Parse(File.ReadAllText(settings));
            if(json.RootElement.TryGetProperty("Directory",out var dir)&&dir.ValueKind==JsonValueKind.String&&!string.IsNullOrWhiteSpace(dir.GetString()))root=dir.GetString()!;
        }
        return Path.Combine(root,"CCK-MC.db");
    }
    static SqliteConnection Open(string path)
    {
        var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=path,Mode=SqliteOpenMode.ReadOnly,Pooling=false,DefaultTimeout=5}.ToString());
        db.Open();return db;
    }
    static bool HasAttachments(SqliteConnection db)
    {
        using var c=db.CreateCommand();c.CommandText="SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='local_attachment'";return Convert.ToInt64(c.ExecuteScalar())==1;
    }
    static bool Authorized(HttpContext ctx,string token)
    {
        var value=ctx.Request.Headers.Authorization.ToString();
        return value.Length==7+token.Length&&value.StartsWith("Bearer ",StringComparison.Ordinal)&&CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(value[7..]),Encoding.UTF8.GetBytes(token));
    }
    static WebApplication Create(string path,IPAddress ip,int port,string token,string pin,bool loopback=false)
    {
        var builder=WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(o=>{o.Listen(ip,port);o.Limits.MaxRequestBodySize=1024;o.Limits.MaxConcurrentConnections=16;o.Limits.RequestHeadersTimeout=TimeSpan.FromSeconds(10);});
        var app=builder.Build();
        var pairLock=new object();int failedPairs=0;
        app.Use(async(ctx,next)=>{
            ctx.Response.Headers.CacheControl="no-store";
            ctx.Response.Headers["X-Content-Type-Options"]="nosniff";
            var remote=ctx.Connection.RemoteIpAddress;
            if(remote==null||!(Private(remote)||(loopback&&IPAddress.IsLoopback(remote)))){ctx.Response.StatusCode=403;return;}
            if(ctx.Request.Path=="/v1/pair"&&ctx.Request.Method=="POST"){await next();return;}
            if(ctx.Request.Method!="GET"){ctx.Response.StatusCode=405;return;}
            if(!Authorized(ctx,token)){ctx.Response.StatusCode=401;return;}
            try{await next();}catch(SqliteException){if(!ctx.Response.HasStarted)ctx.Response.StatusCode=503;}catch(Exception){if(!ctx.Response.HasStarted)ctx.Response.StatusCode=500;}
        });
        app.MapPost("/v1/pair",IResult (HttpContext ctx)=>{
            lock(pairLock){
                if(failedPairs>=5)return Results.StatusCode(429);
                if(!Authorized(ctx,pin)){
                    failedPairs++;
                    return Results.StatusCode(401);
                }
                return Results.Json(new{token});
            }
        });
        app.MapGet("/v1/health",()=>Results.Json(new{service="cckmc-local-dev",version=1,readOnly=true}));
        app.MapGet("/v1/instruments",IResult ()=>{
            using var db=Open(path);using var c=db.CreateCommand();
            c.CommandText="SELECT i.asset_id,i.name,d.name,coalesce(i.serial,''),i.last_calibration,i.interval_months,i.metrological_state FROM instrument i JOIN department d ON d.id=i.department_id ORDER BY i.asset_id LIMIT 20001";
            using var r=c.ExecuteReader();var list=new List<object>();
            while(r.Read()){
                if(list.Count>=20000)return Results.StatusCode(413);
                string? due=null;
                if(!r.IsDBNull(4)&&!r.IsDBNull(5)&&DateOnly.TryParseExact(r.GetString(4),"yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.None,out var last)){
                    var months=r.GetInt64(5);if(months is >=1 and <=1200)try{due=last.AddMonths((int)months).ToString("yyyy-MM-dd");}catch(ArgumentOutOfRangeException){}
                }
                list.Add(new{id=r.GetString(0),name=r.GetString(1),department=r.GetString(2),serial=r.GetString(3),due,state=r.GetString(6)});
            }
            return Results.Json(list);
        });
        app.MapGet("/v1/detail",IResult (string asset)=>{
            if(asset.Length>500)return Results.BadRequest();
            using var db=Open(path);using var c=db.CreateCommand();
            c.CommandText="SELECT id,manufacturer,model,measurement_range,purpose,responsible_person,category,usage_state,calibration_mode,last_calibration,interval_months,operational_check_months,intermediate_check_months,source_result,certificate_number,label_present,label_type,notes,line,station,tool_id,needs_review FROM instrument WHERE asset_id=$asset";
            c.Parameters.AddWithValue("$asset",asset);
            long id; Dictionary<string,string> fields=new();
            using(var r=c.ExecuteReader()){
                if(!r.Read())return Results.NotFound();
                id=r.GetInt64(0);
                for(int i=1;i<r.FieldCount;i++)if(!r.IsDBNull(i))fields[r.GetName(i)]=Convert.ToString(r.GetValue(i),System.Globalization.CultureInfo.InvariantCulture)??"";
            }
            using var history=db.CreateCommand();
            history.CommandText="SELECT id,calibration_date,coalesce(performer,''),coalesce(result,''),coalesce(certificate_number,''),source FROM calibration WHERE instrument_id=$id ORDER BY calibration_date DESC,id DESC LIMIT 1000";
            history.Parameters.AddWithValue("$id",id);
            using var rows=history.ExecuteReader();var calibrations=new List<object>();
            while(rows.Read())calibrations.Add(new{id=rows.GetInt64(0),date=rows.GetString(1),performer=rows.GetString(2),result=rows.GetString(3),certificateNumber=rows.GetString(4),source=rows.GetString(5)});
            return Results.Json(new{fields,calibrations});
        });
        app.MapGet("/v1/certificates",IResult (string? asset)=>{
            if(asset!=null&&asset.Length>500)return Results.BadRequest();
            using var db=Open(path);if(!HasAttachments(db))return Results.Json(Array.Empty<object>());
            using var c=db.CreateCommand();c.CommandText="SELECT a.id,a.filename,a.uploaded_at,length(a.content),i.asset_id,i.name,a.kind FROM local_attachment a JOIN instrument i ON i.id=a.instrument_id WHERE ($asset IS NULL OR i.asset_id=$asset) AND lower(a.filename) LIKE '%.pdf' ORDER BY a.id DESC LIMIT 5000";c.Parameters.AddWithValue("$asset",(object?)asset??DBNull.Value);
            using var r=c.ExecuteReader();var list=new List<object>();while(r.Read())list.Add(new{id=r.GetInt64(0),filename=r.GetString(1),uploadedAt=r.GetString(2),size=r.GetInt64(3),assetId=r.GetString(4),instrumentName=r.GetString(5),kind=r.GetString(6)});
            return Results.Json(list);
        });
        app.MapGet("/v1/certificates/{id:long}",IResult (long id)=>{
            using var db=Open(path);if(!HasAttachments(db))return Results.NotFound();
            using var c=db.CreateCommand();c.CommandText="SELECT sha256,content FROM local_attachment WHERE id=$id AND lower(filename) LIKE '%.pdf' AND length(content) BETWEEN 1 AND 20971520";c.Parameters.AddWithValue("$id",id);
            using var r=c.ExecuteReader();if(!r.Read())return Results.NotFound();
            var bytes=(byte[])r.GetValue(1);if(!bytes.AsSpan().StartsWith("%PDF-"u8)||!string.Equals(Convert.ToHexString(SHA256.HashData(bytes)),r.GetString(0),StringComparison.OrdinalIgnoreCase))return Results.StatusCode(422);
            return Results.File(bytes,"application/pdf");
        });
        return app;
    }
    static bool ConfirmDev(string? value)=>string.Equals(value?.Trim(),"DEV",StringComparison.OrdinalIgnoreCase);
    static async Task<int> Main(string[] args)
    {
        try{
            if(args is ["--self-test"]){await Verify();return 0;}
            using var desktop=args switch
            {
                [] => null,
                ["--desktop-pid",var id] => System.Diagnostics.Process.GetProcessById(int.Parse(id)),
                _ => throw new ArgumentException("Unknown DEV server arguments.")
            };
            // Also stop if the launcher console disappears while the desktop stays open.
            if(desktop!=null)
            {
                desktop.Exited+=(_,_)=>Environment.Exit(0);
                desktop.EnableRaisingEvents=true;
                if(desktop.HasExited)return 0;
            }
            var path=DefaultDb();
            Console.WriteLine("VCK-METROLOGY CENTER LOCAL DEV / READ ONLY / HTTP WITHOUT TLS");
            Console.WriteLine("Only anonymized test data, trusted private network. No production data.");
            Console.WriteLine("Database: "+path);
            if(!File.Exists(path))throw new FileNotFoundException("Import test instruments in desktop first.",path);
            using(var db=Open(path))using(var c=db.CreateCommand()){c.CommandText="SELECT count(*) FROM instrument";Console.WriteLine("Instruments: "+c.ExecuteScalar());if(HasAttachments(db)){c.CommandText="SELECT count(*) FROM local_attachment WHERE lower(filename) LIKE '%.pdf'";Console.WriteLine("PDF documents: "+c.ExecuteScalar());}else Console.WriteLine("PDF documents: 0 (no attachment table)");}
            while(true){
                Console.Write("Confirm ONLY synthetic/anonymized data (type DEV, or Q to cancel): ");
                var input=Console.ReadLine();
                if(input==null){Console.Error.WriteLine("No console input available. Start with the CMD launcher.");return 1;}
                if(ConfirmDev(input))break;
                if(string.Equals(input.Trim(),"Q",StringComparison.OrdinalIgnoreCase)){Console.WriteLine("Server cancelled by user.");return 0;}
                Console.WriteLine("Invalid confirmation. Enter DEV (upper/lowercase accepted) or Q to cancel.");
            }
            Console.WriteLine("DEV confirmed. Checking private network interfaces...");
            var addresses=NetworkInterface.GetAllNetworkInterfaces().Where(n=>n.OperationalStatus==OperationalStatus.Up&&n.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211)
                .SelectMany(n=>n.GetIPProperties().UnicastAddresses.Select(a=>(Name:n.Name,Address:a.Address))).Where(x=>Private(x.Address)).Distinct().ToArray();
            if(addresses.Length==0)throw new InvalidOperationException("No private IPv4 network interface.");
            for(int i=0;i<addresses.Length;i++)Console.WriteLine($"{i+1}: {addresses[i].Name} {addresses[i].Address}");
            int n;
            if(addresses.Length==1){n=1;Console.WriteLine("Using the only available private network interface.");}
            else while(true){
                Console.Write("Choose your home Wi-Fi/Ethernet interface number (Q to cancel): ");
                var input=Console.ReadLine();
                if(input==null){Console.Error.WriteLine("No console input available.");return 1;}
                if(string.Equals(input.Trim(),"Q",StringComparison.OrdinalIgnoreCase)){Console.WriteLine("Server cancelled by user.");return 0;}
                if(int.TryParse(input,out n)&&n>=1&&n<=addresses.Length)break;
                Console.WriteLine("Invalid interface number. Try again.");
            }
            var ip=addresses[n-1].Address;var token=Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
            var pin=RandomNumberGenerator.GetInt32(10000).ToString("D4",System.Globalization.CultureInfo.InvariantCulture);
            await using var app=Create(path,ip,Port,token,pin);
            Console.WriteLine($"Starting server on {ip}:{Port}...");
            await app.StartAsync();
            Console.WriteLine($"\nServer URL: http://{ip}:{Port}\nDEV pairing PIN (4 digits): {pin}\nKeep this window open. Ctrl+C stops the server. No router port forwarding.");
            await app.WaitForShutdownAsync();return 0;
        }catch(Exception ex){Console.Error.WriteLine("DEV server error: "+ex.Message);Console.Error.WriteLine("Check the selected private network, database path and whether port 8765 is already in use.");return 1;}
    }
    static async Task Verify()
    {
        if(!ConfirmDev("dev")||!ConfirmDev(" DEV ")||!ConfirmDev("DeV")||ConfirmDev("no")||ConfirmDev(null)||ConfirmDev(""))throw new Exception("DEV confirmation regression");
        var path=Path.Combine(Path.GetTempPath(),"cckmc-api-"+Guid.NewGuid().ToString("N")+".db");
        var bytes=Encoding.ASCII.GetBytes("%PDF-1.4\nsynthetic");
        try{
            using(var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=path,Pooling=false}.ToString())){db.Open();using var c=db.CreateCommand();
                c.CommandText="CREATE TABLE department(id INTEGER,name TEXT); INSERT INTO department VALUES(1,'DEMO'); CREATE TABLE instrument(id INTEGER,asset_id TEXT,name TEXT,department_id INTEGER,serial TEXT,last_calibration TEXT,interval_months INTEGER,metrological_state TEXT); INSERT INTO instrument VALUES(1,'DEMO-1','Gauge',1,'SN1','2026-01-31',1,'valid'); CREATE TABLE local_attachment(id INTEGER,instrument_id INTEGER,kind TEXT,filename TEXT,uploaded_at TEXT,sha256 TEXT,content BLOB); INSERT INTO local_attachment VALUES(1,1,'certificate','demo.pdf','2026-01-01',$hash,$bytes); INSERT INTO local_attachment VALUES(2,1,'attachment','extra.PDF','2026-01-01',$hash,$bytes); INSERT INTO local_attachment VALUES(3,1,'attachment','other.txt','2026-01-01',$hash,$bytes); CREATE TABLE calibration(id INTEGER,instrument_id INTEGER,calibration_date TEXT,performer TEXT,result TEXT,certificate_number TEXT,source TEXT); INSERT INTO calibration VALUES(1,1,'2026-01-31','Lab','OK','DEMO-CERT','test'); ALTER TABLE instrument ADD COLUMN manufacturer TEXT; ALTER TABLE instrument ADD COLUMN model TEXT; ALTER TABLE instrument ADD COLUMN measurement_range TEXT; ALTER TABLE instrument ADD COLUMN purpose TEXT; ALTER TABLE instrument ADD COLUMN responsible_person TEXT; ALTER TABLE instrument ADD COLUMN category TEXT; ALTER TABLE instrument ADD COLUMN usage_state TEXT; ALTER TABLE instrument ADD COLUMN calibration_mode TEXT; ALTER TABLE instrument ADD COLUMN operational_check_months INTEGER; ALTER TABLE instrument ADD COLUMN intermediate_check_months INTEGER; ALTER TABLE instrument ADD COLUMN source_result TEXT; ALTER TABLE instrument ADD COLUMN certificate_number TEXT; ALTER TABLE instrument ADD COLUMN label_present TEXT; ALTER TABLE instrument ADD COLUMN label_type TEXT; ALTER TABLE instrument ADD COLUMN notes TEXT; ALTER TABLE instrument ADD COLUMN line TEXT; ALTER TABLE instrument ADD COLUMN station TEXT; ALTER TABLE instrument ADD COLUMN tool_id TEXT; ALTER TABLE instrument ADD COLUMN needs_review INTEGER; UPDATE instrument SET manufacturer='DEMO MAKER',needs_review=0;";c.Parameters.AddWithValue("$hash",Convert.ToHexString(SHA256.HashData(bytes)));c.Parameters.AddWithValue("$bytes",bytes);c.ExecuteNonQuery();}
            const string token="TEST_ONLY";const string pin="0427";
            await using var app=Create(path,IPAddress.Loopback,0,token,pin,true);await app.StartAsync();
            using var http=new HttpClient{BaseAddress=new Uri(app.Urls.Single())};
            if((await http.GetAsync("/v1/health")).StatusCode!=HttpStatusCode.Unauthorized)throw new Exception("Auth regression");
            http.DefaultRequestHeaders.Authorization=new("Bearer",pin);
            if((await http.GetAsync("/v1/health")).StatusCode!=HttpStatusCode.Unauthorized)throw new Exception("PIN accepted as API token");
            using(var pair=await http.PostAsync("/v1/pair",null)){
                if(!pair.IsSuccessStatusCode)throw new Exception("Pairing failed");
                using var json=JsonDocument.Parse(await pair.Content.ReadAsStringAsync());
                if(json.RootElement.GetProperty("token").GetString()!=token)throw new Exception("Pairing token regression");
            }
            http.DefaultRequestHeaders.Authorization=new("Bearer",token);
            if(!(await http.GetStringAsync("/v1/health")).Contains("cckmc-local-dev"))throw new Exception("Health regression");
            if(!(await http.GetStringAsync("/v1/instruments")).Contains("2026-02-28"))throw new Exception("Date regression");
            if(!(await http.GetStringAsync("/v1/certificates?asset=DEMO-1")).Contains("demo.pdf"))throw new Exception("Certificate list regression");
            if(!(await http.GetByteArrayAsync("/v1/certificates/1")).SequenceEqual(bytes))throw new Exception("Certificate bytes regression");
            var all=await http.GetStringAsync("/v1/certificates");
            if(!all.Contains("extra.PDF")||!all.Contains("demo.pdf")||all.Contains("other.txt")||!all.Contains("DEMO-1"))throw new Exception("Global PDF list regression");
            if(!(await http.GetByteArrayAsync("/v1/certificates/2")).SequenceEqual(bytes))throw new Exception("PDF attachment regression");
            if((await http.GetAsync("/v1/certificates/3")).StatusCode!=HttpStatusCode.NotFound)throw new Exception("Non-PDF exposed");
            if((await http.GetStringAsync("/v1/certificates?asset=unknown")).Contains("demo.pdf"))throw new Exception("Asset filter regression");
            var detail=await http.GetStringAsync("/v1/detail?asset=DEMO-1");
            if(!detail.Contains("DEMO MAKER")||!detail.Contains("DEMO-CERT"))throw new Exception("Detail/history regression");
            if((await http.GetAsync("/v1/detail?asset=unknown")).StatusCode!=HttpStatusCode.NotFound)throw new Exception("Unknown asset regression");
            if((await http.PostAsync("/v1/instruments",null)).StatusCode!=HttpStatusCode.MethodNotAllowed)throw new Exception("Write allowed");
            http.DefaultRequestHeaders.Authorization=new("Bearer","9999");
            for(int i=0;i<5;i++)if((await http.PostAsync("/v1/pair",null)).StatusCode!=HttpStatusCode.Unauthorized)throw new Exception("Invalid PIN accepted");
            http.DefaultRequestHeaders.Authorization=new("Bearer",pin);
            if((await http.PostAsync("/v1/pair",null)).StatusCode!=(HttpStatusCode)429)throw new Exception("PIN retry limit failed");
            http.DefaultRequestHeaders.Authorization=new("Bearer",token);
            if(!(await http.GetAsync("/v1/health")).IsSuccessStatusCode)throw new Exception("Existing session blocked");
            await app.StopAsync();Console.WriteLine("DEV API self-test passed.");
        }finally{File.Delete(path);}
    }
}
