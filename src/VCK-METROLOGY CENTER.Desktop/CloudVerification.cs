using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Identity.Client;

namespace CckMc.Desktop;
internal sealed partial class MainWindow
{
    // This verifies the actual SharePoint-hosted reports, never a local OneDrive cache.
    // Tenant/client/drive/folder IDs are supplied by IT. No secrets or tokens on disk.
    sealed record GraphConfig(string Tenant,string Client,string Drive,string Folder,int ExpectedPCs);
    GraphConfig? graphConfig;
    IPublicClientApplication? graphApp;
    IAccount? graphAccount;
    DateTimeOffset graphNext=DateTimeOffset.MinValue;
    string? verifiedFingerprint;
    string? verifiedFolder;
    string graphStatus="Cloud: nepripojené (vyžaduje schválené Microsoft Graph prihlásenie).";
    readonly string reportSession=Guid.NewGuid().ToString("N");
    static readonly string[] GraphScopes=["Files.Read"];
    static readonly HttpClient GraphHttp=new(new HttpClientHandler{AllowAutoRedirect=false}){Timeout=TimeSpan.FromSeconds(15)};
    static readonly HttpClient GraphDownload=new(new HttpClientHandler{AllowAutoRedirect=false}){Timeout=TimeSpan.FromSeconds(15)};
    string GraphConfigPath=>Path.Combine(root,"cloud-verification.json");
    static bool ValidGraphConfig(GraphConfig c)=>Guid.TryParse(c.Tenant,out _)&&Guid.TryParse(c.Client,out _)&&
        !string.IsNullOrWhiteSpace(c.Drive)&&c.Drive.Length<=500&&!string.IsNullOrWhiteSpace(c.Folder)&&c.Folder.Length<=500&&c.ExpectedPCs is >=2 and <=50;
    static bool GraphUri(Uri uri)=>uri.Scheme=="https"&&uri.Host=="graph.microsoft.com"&&uri.IsDefaultPort&&
        string.IsNullOrEmpty(uri.UserInfo)&&uri.AbsolutePath.StartsWith("/v1.0/",StringComparison.Ordinal);
    static string GraphItems(GraphConfig c)=>"https://graph.microsoft.com/v1.0/drives/"+Uri.EscapeDataString(c.Drive)+"/items/";
    async Task ConnectCloudVerification()
    {
        RequireAdmin();
        if(testMode||busy||mirrorWorking||mailWorking)return;
        GraphConfig? saved=null;
        if(File.Exists(GraphConfigPath)){try{saved=JsonSerializer.Deserialize<GraphConfig>(File.ReadAllText(GraphConfigPath));}catch(JsonException){}}
        using var form=new EntryDialog("Overenie SharePoint cez Microsoft Graph",uiZoom);
        form.Section("Schválené firemné pripojenie");
        form.ReadField("info","Rozsah","Iba čítanie hlásení PC. Vyžaduje registráciu aplikácie od IT (delegované Files.Read, desktop redirect http://localhost).");
        form.TextField("tenant","Entra Tenant ID *",saved?.Tenant??"");
        form.TextField("client","Entra Application (client) ID *",saved?.Client??"");
        form.TextField("drive","SharePoint Drive ID *",saved?.Drive??"");
        form.TextField("folder","Item ID priečinka Sync/WorkstationStatus-v1 *",saved?.Folder??"");
        form.TextField("count","Očakávaný počet aktívnych PC (2–50) *",(saved?.ExpectedPCs??2).ToString());
        form.SubmitText("Prihlásiť Microsoft");
        if(form.ShowDialog(this)!=DialogResult.OK)return;
        var count=int.TryParse(form.Value("count"),out var n)?n:0;
        var config=new GraphConfig(form.Value("tenant"),form.Value("client"),form.Value("drive"),form.Value("folder"),count);
        if(!ValidGraphConfig(config)){UiLanguage.Message(this,"Neplatná konfigurácia Microsoft Graph.");return;}
        busy=true;
        try{
            var app=PublicClientApplicationBuilder.Create(config.Client).WithAuthority(AzureCloudInstance.AzurePublic,config.Tenant)
                .WithRedirectUri("http://localhost").Build();
            using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(3));
            var result=await app.AcquireTokenInteractive(GraphScopes).WithUseEmbeddedWebView(false).ExecuteAsync(timeout.Token);
            graphConfig=config;graphApp=app;graphAccount=result.Account;graphNext=DateTimeOffset.MinValue;verifiedFingerprint=null;verifiedFolder=null;
            Directory.CreateDirectory(root);
            AtomicText(GraphConfigPath,JsonSerializer.Serialize(config));
            graphStatus="Cloud: Microsoft prihlásený, čaká na priamu kontrolu.";
        }catch(MsalException ex){graphStatus="Cloud: prihlásenie nepotvrdené ("+ex.ErrorCode+").";}
        catch(OperationCanceledException){graphStatus="Cloud: prihlásenie zrušené alebo čas vypršal.";}
        catch(Exception){graphStatus="Cloud: konfiguráciu alebo prihlásenie sa nepodarilo dokončiť.";}
        finally{busy=false;}
        if(!IsDisposed){Navigate("Dashboard");await RefreshSharedNow();}
    }

    static async Task<HttpResponseMessage> GraphGet(Uri uri,string token,CancellationToken cancel)
    {
        if(!GraphUri(uri))throw new InvalidDataException("Neplatný Graph endpoint.");
        using var request=new HttpRequestMessage(HttpMethod.Get,uri);
        request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",token);
        request.Headers.CacheControl=new CacheControlHeaderValue{NoCache=true,NoStore=true};
        return await GraphHttp.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,cancel);
    }
    static async Task<byte[]> LimitedBody(HttpResponseMessage response,int limit,CancellationToken cancel)
    {
        response.EnsureSuccessStatusCode();
        if(response.Content.Headers.ContentLength>limit)throw new InvalidDataException("Príliš veľké hlásenie.");
        await using var stream=await response.Content.ReadAsStreamAsync(cancel);
        using var memory=new MemoryStream();var buffer=new byte[8192];
        int n;while((n=await stream.ReadAsync(buffer.AsMemory(),cancel))>0){
            if(memory.Length+n>limit)throw new InvalidDataException("Príliš veľké hlásenie.");
            memory.Write(buffer,0,n);
        }
        return memory.ToArray();
    }
    static async Task<byte[]> GraphContent(GraphConfig config,string item,string token,CancellationToken cancel)
    {
        using var reply=await GraphGet(new Uri(GraphItems(config)+Uri.EscapeDataString(item)+"/content"),token,cancel);
        if(reply.StatusCode is HttpStatusCode.Found or HttpStatusCode.TemporaryRedirect or HttpStatusCode.SeeOther){
            var uri=reply.Headers.Location;
            if(uri==null||!uri.IsAbsoluteUri||uri.Scheme!="https"||!uri.IsDefaultPort||!string.IsNullOrEmpty(uri.UserInfo))
                throw new InvalidDataException("Neplatný odkaz na obsah.");
            // The preauthenticated URL receives no Graph bearer token.
            using var download=await GraphDownload.GetAsync(uri,HttpCompletionOption.ResponseHeadersRead,cancel);
            return await LimitedBody(download,32*1024*1024,cancel);
        }
        return await LimitedBody(reply,32*1024*1024,cancel);
    }
    static async Task<WorkstationReport[]> ReadCloudReports(GraphConfig config,string token,CancellationToken cancel)
    {
        Uri? next=new(GraphItems(config)+Uri.EscapeDataString(config.Folder)+"/children?$select=id,name,file,size&$top=100");
        var reports=new List<WorkstationReport>();var seen=new HashSet<string>(StringComparer.Ordinal);int pages=0;
        while(next!=null){
            if(++pages>20)throw new InvalidDataException("Príliš veľa strán hlásení.");
            using var reply=await GraphGet(next,token,cancel);
            using var doc=JsonDocument.Parse(await LimitedBody(reply,4*1024*1024,cancel));
            foreach(var item in doc.RootElement.GetProperty("value").EnumerateArray()){
                var name=item.GetProperty("name").GetString()??"";
                if(!name.EndsWith(".json",StringComparison.OrdinalIgnoreCase))continue;
                var id=Path.GetFileNameWithoutExtension(name);
                if(!Guid.TryParseExact(id,"N",out _)||!item.TryGetProperty("file",out _))throw new InvalidDataException("Neplatné cloudové hlásenie.");
                if(!seen.Add(id)||seen.Count>100)throw new InvalidDataException("Duplicitné alebo príliš početné hlásenia.");
                var bytes=await GraphContent(config,item.GetProperty("id").GetString()!,token,cancel);
                var report=JsonSerializer.Deserialize<WorkstationReport>(bytes);
                if(report==null||report.Id!=id||report.Overview?.Assets==null||report.Overview.Certificates==null||report.Problems<0)
                    throw new InvalidDataException("Neplatný obsah cloudového hlásenia.");
                reports.Add(report);
            }
            next=doc.RootElement.TryGetProperty("@odata.nextLink",out var link)?new Uri(link.GetString()!):null;
        }
        return reports.ToArray();
    }
    static string EvaluateCloud(WorkstationReport[] reports,string own,string session,OverviewData local,int problems,int expected,DateTimeOffset now)
    {
        var fresh=reports.Where(x=>FreshReport(x,now)).ToArray();
        var self=fresh.SingleOrDefault(x=>x.Id==own&&x.Session==session);
        if(self==null||!SameFullOverview(self.Overview,local))return "Cloud: vlastné aktuálne hlásenie ešte nie je doručené alebo sa údaje zmenili.";
        if(problems>0||fresh.Any(x=>x.Problems>0||!SameFullOverview(x.Overview,local)))
            return "Cloud: potvrdené rozdiely alebo chyby v doručených hláseniach.";
        if(fresh.Length<expected||fresh.Length!=reports.Length)
            return $"Cloud: doručených aktuálnych hlásení {fresh.Length}/{expected}; staré hlásenia {reports.Length-fresh.Length}. Zhoda všetkých PC nepotvrdená.";
        return $"Cloud: kontrolované údaje zhodné v {fresh.Length} aktuálnych hláseniach Microsoft Graph ({now.ToLocalTime():HH:mm:ss}); nie je to transakčná živá databáza.";
    }
    async Task VerifyCloudNow(string path,string shared,int problems)
    {
        if(graphApp==null||graphAccount==null||graphConfig==null){graphStatus="Cloud: nepripojené (Microsoft Graph, schválenie IT).";return;}
        var local=await Task.Run(()=>ReadOverview(path));
        if(problems>0||verifiedFingerprint!=local.Fingerprint||verifiedFolder!=shared){
            graphStatus="Cloud: aktuálna zhoda ešte nepotvrdená.";
            graphNext=DateTimeOffset.MinValue;
        }
        if(DateTimeOffset.UtcNow<graphNext)return;
        graphNext=DateTimeOffset.UtcNow.AddSeconds(60);
        graphStatus="Cloud: prebieha priama kontrola.";
        try{
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(45));
            var token=await graphApp.AcquireTokenSilent(GraphScopes,graphAccount).ExecuteAsync(timeout.Token);
            var reports=await ReadCloudReports(graphConfig,token.AccessToken,timeout.Token);
            graphStatus=EvaluateCloud(reports,WorkstationId(),reportSession,local,problems,graphConfig.ExpectedPCs,DateTimeOffset.UtcNow);
            verifiedFingerprint=local.Fingerprint;verifiedFolder=shared;
        }catch(MsalUiRequiredException){graphStatus="Cloud: firemné prihlásenie vypršalo; pripojte Microsoft znova.";}
        catch(HttpRequestException ex){graphStatus="Cloud: prístup alebo sieť nedostupná"+(ex.StatusCode.HasValue?" (HTTP "+(int)ex.StatusCode.Value+")":"")+".";}
        catch(Exception){graphStatus="Cloud: priama kontrola nedokončená. Skontrolujte konfiguráciu, prístup a doručenie hlásení.";}
    }
    static void VerifyCloudEvaluation()
    {
        var a=new OverviewData(new(){{"A","valid"}},new(){"cert-A"},"digest-A");
        var now=DateTimeOffset.UtcNow;var id=Guid.NewGuid().ToString("N");
        var own=new WorkstationReport(id,now,173,0,a,"session");
        var peer=new WorkstationReport(Guid.NewGuid().ToString("N"),now,173,0,a,"peer");
        if(!EvaluateCloud([own,peer],id,"session",a,0,2,now).Contains("zhodné")||
           EvaluateCloud([own,peer],id,"other",a,0,2,now).Contains("zhodné")||
           EvaluateCloud([own,peer with{Overview=a with{Fingerprint="digest-B"}}],id,"session",a,0,2,now).Contains("zhodné")||
           EvaluateCloud([own],id,"session",a,0,2,now).Contains("zhodné")||
           EvaluateCloud([own,peer with{At=now.AddMinutes(-4)}],id,"session",a,0,2,now).Contains("zhodné"))
            throw new Exception("Cloud verification regression");
    }
}
