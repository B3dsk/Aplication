using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CckMc.Desktop;

internal static class DesktopUpdates
{
    const string ArchiveName="VCK-MC-win-x64.zip";
    const string ArchiveUrl="https://github.com/B3dsk/Aplication/releases/download/desktop-dev/"+ArchiveName;
    static readonly HttpClient Client=new(){Timeout=TimeSpan.FromSeconds(20)};
    internal static readonly long Installed=long.TryParse(typeof(DesktopUpdates).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a=>a.Key=="GitHubBuild")?.Value,out var n)?n:0;

    static readonly long DisplayBase=long.TryParse(typeof(DesktopUpdates).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a=>a.Key=="DisplayBuildBase")?.Value,out var b)?b:0;
    internal static string DisplayVersion(string version)
    {
        if(System.Version.TryParse(version,out var v)&&v.Build==0)return $"{v.Major}.{v.Minor}";
        return version;
    }
    internal static string DisplayNumber(long internalId,long offset)
        =>internalId>offset?(internalId-offset).ToString("D3",System.Globalization.CultureInfo.InvariantCulture):"—";
    internal static string DisplayBuild=>DisplayNumber(Installed,DisplayBase);
    internal static string DisplayRelease(string version,long internalId)
        =>DisplayVersion(version)==StartupBrand.Version?"Build "+DisplayNumber(internalId,DisplayBase):"ID vydania "+internalId;

    static (string Version,long Build) Parse(string json)
    {
        using var doc=JsonDocument.Parse(json);
        var release=doc.RootElement;
        if(release.GetProperty("draft").GetBoolean()||!release.GetProperty("prerelease").GetBoolean()||
           release.GetProperty("tag_name").GetString()!="desktop-dev")throw new InvalidDataException("Neplatný DEV kanál.");
        var match=Regex.Match(release.GetProperty("body").GetString()??"",@"^VCK Desktop v(\d+\.\d+(?:\.\d+)?) build (\d+)\.");
        if(!match.Success||!long.TryParse(match.Groups[2].Value,out var build)||build<1)throw new InvalidDataException("Neplatné číslo buildu.");
        var assets=release.GetProperty("assets").EnumerateArray().Where(a=>a.GetProperty("name").GetString()==ArchiveName).ToArray();
        if(assets.Length!=1)throw new InvalidDataException("Aktuálny balík VCK-MC-win-x64.zip chýba alebo je duplicitný.");
        var asset=assets[0];
        if(asset.GetProperty("browser_download_url").GetString()!=ArchiveUrl)throw new InvalidDataException("Neplatná adresa aktualizačného balíka.");
        if(!asset.TryGetProperty("digest",out var digest)||digest.ValueKind!=JsonValueKind.String||
            !Regex.IsMatch(digest.GetString()??"",@"^sha256:[a-fA-F0-9]{64}$"))throw new InvalidDataException("Chýba platný SHA-256 balíka.");
        return (match.Groups[1].Value,build);
    }

    internal static async Task<(string Version,long Build)> Check()
    {
        using var request=new HttpRequestMessage(HttpMethod.Get,"https://api.github.com/repos/B3dsk/Aplication/releases/tags/desktop-dev");
        request.Headers.UserAgent.ParseAdd("VCK-Metrology/"+StartupBrand.Version);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        request.Headers.CacheControl=new(){NoCache=true,NoStore=true};
        using var response=await Client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        return Parse(await response.Content.ReadAsStringAsync());
    }

    internal static void Verify()
    {
        var sample=JsonSerializer.Serialize(new{draft=false,prerelease=true,tag_name="desktop-dev",
            body="VCK Desktop v0.1 build 52. Development only.",
            assets=new[]{new{name=ArchiveName,digest="sha256:"+new string('a',64),browser_download_url=ArchiveUrl}}});
        if(Parse(sample)!=("0.1",52L))throw new InvalidOperationException("Release metadata");
        if(DisplayNumber(191,190)!="001"||DisplayNumber(192,190)!="002"||DisplayNumber(190,190)!="—"||DisplayVersion("0.7.0")!="0.7"||DisplayVersion("0.6.6")!="0.6.6")throw new InvalidOperationException("Display build numbering regression");
        var reset=Parse(sample.Replace("v0.1 build 52.","v0.7.0 build 191."));
        if(reset.Build!=191||reset.Build<=190)throw new InvalidOperationException("Update sequence regression");
        foreach(var invalid in new[]{sample.Replace("desktop-dev","android-dev"),sample.Replace("sha256:","md5:"),sample.Replace("52.","0."),sample.Replace(ArchiveName,"CCK-MC-win-x64.zip"),sample.Replace("https://github.com/","https://example.invalid/"),sample.Replace("\"prerelease\":true","\"prerelease\":false")}){
            try{Parse(invalid);throw new InvalidOperationException("Invalid release accepted");}
            catch(InvalidDataException){}
        }
    }
}

internal sealed partial class MainWindow
{
    bool restartForUpdate;
    internal bool RestartForUpdate=>restartForUpdate;

    void AddUpdateSettings(TableLayoutPanel stack)
    {
        var card=WorkspaceCard();
        Put(card,Heading("Aktualizácie aplikácie"));
        var installed=DesktopUpdates.Installed;
        var info=Note($"VCK-METROLOGY CENTER   v{StartupBrand.Version} DEV"+(installed>0?$"   ·   Build {DesktopUpdates.DisplayBuild}":""));
        Put(card,info);
        var status=Note("Spúšťač kontroluje GitHub pri každom štarte.");
        Put(card,status);
        Button check=null!;
        check=ActionButton("Skontrolovať aktualizácie",async ()=>{
            check.Enabled=false;
            status.Text=UiLanguage.T("Kontrolujem GitHub…");
            try{
                var latest=await DesktopUpdates.Check();
                if(card.IsDisposed||IsDisposed)return;
                if(installed==0){status.Text="Lokálne zostavenie bez čísla vydania.";return;}
                if(latest.Build<=installed){status.Text=UiLanguage.T("Používate aktuálny build.")+" "+DesktopUpdates.DisplayBuild;return;}
                status.Text=$"GitHub   v{DesktopUpdates.DisplayVersion(latest.Version)} DEV   ·   {DesktopUpdates.DisplayRelease(latest.Version,latest.Build)}";
                if(Environment.GetEnvironmentVariable("VCK_UPDATE_RESTART")!="1"){
                    status.Text+="   "+UiLanguage.T("Zatvorte aplikáciu a znova ju spustite cez DEV spúšťač.");
                    return;
                }
                if(UiLanguage.Message(this,"Aktualizovať a reštartovať aplikáciu? Lokálny DEV server sa odpojí.",
                    status.Text,MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;
                if(busy||mirrorWorking||mailWorking){status.Text="Prebieha zápis alebo synchronizácia. Skúste po dokončení.";return;}
                restartForUpdate=true;
                Close();
            }catch(HttpRequestException ex){
                if(!card.IsDisposed)status.Text=UiLanguage.T("GitHub alebo sieť nedostupná.")+(ex.StatusCode.HasValue?" HTTP "+(int)ex.StatusCode.Value:"");
            }catch(TaskCanceledException){
                if(!card.IsDisposed)status.Text=UiLanguage.T("Časový limit kontroly GitHubu vypršal.");
            }catch(InvalidDataException ex){
                if(!card.IsDisposed)status.Text=UiLanguage.T("Neplatné údaje vydania:")+" "+UiLanguage.T(ex.Message);
            }catch(Exception ex) when(ex is JsonException or InvalidOperationException or KeyNotFoundException){
                if(!card.IsDisposed)status.Text=UiLanguage.T("Neplatné údaje vydania:")+" "+ex.GetType().Name;
            }finally{if(!check.IsDisposed)check.Enabled=true;}
        });
        Put(card,check);
        Put(stack,card);
    }
}
