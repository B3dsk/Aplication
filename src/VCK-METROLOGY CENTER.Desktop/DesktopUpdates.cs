using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CckMc.Desktop;

internal static class DesktopUpdates
{
    static readonly HttpClient Client=new(){Timeout=TimeSpan.FromSeconds(15)};
    internal static readonly long Installed=long.TryParse(typeof(DesktopUpdates).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a=>a.Key=="GitHubBuild")?.Value,out var n)?n:0;

    static (string Version,long Build) Parse(string json)
    {
        using var doc=JsonDocument.Parse(json);
        var release=doc.RootElement;
        if(release.GetProperty("draft").GetBoolean()||!release.GetProperty("prerelease").GetBoolean()||
           release.GetProperty("tag_name").GetString()!="desktop-dev")throw new InvalidDataException();
        var match=Regex.Match(release.GetProperty("body").GetString()??"",@"^VCK Desktop v(\d+\.\d+(?:\.\d+)?) build (\d+)\.");
        if(!match.Success||!long.TryParse(match.Groups[2].Value,out var build)||build<1)throw new InvalidDataException();
        var asset=release.GetProperty("assets").EnumerateArray().Single(a=>a.GetProperty("name").GetString()=="CCK-MC-win-x64.zip");
        if(!Regex.IsMatch(asset.GetProperty("digest").GetString()??"",@"^sha256:[a-fA-F0-9]{64}$"))throw new InvalidDataException();
        return (match.Groups[1].Value,build);
    }

    internal static async Task<(string Version,long Build)> Check()
    {
        using var request=new HttpRequestMessage(HttpMethod.Get,"https://api.github.com/repos/B3dsk/Aplication/releases/tags/desktop-dev");
        request.Headers.UserAgent.ParseAdd("VCK-Metrology/"+StartupBrand.Version);
        request.Headers.CacheControl=new(){NoCache=true};
        using var response=await Client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        return Parse(await response.Content.ReadAsStringAsync());
    }

    internal static void Verify()
    {
        var sample=JsonSerializer.Serialize(new{draft=false,prerelease=true,tag_name="desktop-dev",
            body="VCK Desktop v0.1 build 52. Development only.",
            assets=new[]{new{name="CCK-MC-win-x64.zip",digest="sha256:"+new string('a',64)}}});
        if(Parse(sample)!=("0.1",52L))throw new InvalidOperationException("Release metadata");
        foreach(var invalid in new[]{sample.Replace("desktop-dev","android-dev"),sample.Replace("sha256:","md5:"),sample.Replace("52.","0.")}){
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
        var info=Note($"VCK-METROLOGY CENTER   v{StartupBrand.Version} DEV"+(installed>0?$"   ·   #{installed}":""));
        Put(card,info);
        var status=Note("Spúšťač kontroluje GitHub pri každom štarte.");
        Put(card,status);
        Button check=null!;
        check=ActionButton("Skontrolovať aktualizácie",async ()=>{
            check.Enabled=false;
            status.Text="Kontrolujem GitHub…";
            try{
                var latest=await DesktopUpdates.Check();
                if(card.IsDisposed||IsDisposed)return;
                if(installed==0){status.Text="Lokálne zostavenie bez čísla vydania.";return;}
                if(latest.Build<=installed){status.Text="Novšia verzia nie je dostupná.";return;}
                status.Text=$"GitHub   v{latest.Version} DEV   ·   #{latest.Build}";
                if(Environment.GetEnvironmentVariable("VCK_UPDATE_RESTART")!="1"){
                    status.Text+="   "+UiLanguage.T("Zatvorte aplikáciu a znova ju spustite cez DEV spúšťač.");
                    return;
                }
                if(UiLanguage.Message(this,"Aktualizovať a reštartovať aplikáciu? Lokálny DEV server sa odpojí.",
                    status.Text,MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;
                if(busy||mirrorWorking||mailWorking){status.Text="Prebieha zápis alebo synchronizácia. Skúste po dokončení.";return;}
                restartForUpdate=true;
                Close();
            }catch(Exception ex) when(ex is HttpRequestException or TaskCanceledException or JsonException or InvalidDataException or InvalidOperationException or KeyNotFoundException){
                if(!card.IsDisposed)status.Text="Aktualizáciu sa nepodarilo overiť. Skúste neskôr.";
            }finally{if(!check.IsDisposed)check.Enabled=true;}
        });
        Put(card,check);
        Put(stack,card);
    }
}
