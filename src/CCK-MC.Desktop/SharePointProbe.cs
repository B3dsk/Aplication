using System.Net;
using System.Net.Http;
using System.Text.Json;
namespace CckMc.Desktop;
internal static class SharePointProbe
{
    internal static Uri ItemsEndpoint(string link)
    {
        if(!Uri.TryCreate(link,UriKind.Absolute,out var uri)||uri.Scheme!="https"||!uri.IsDefaultPort||uri.UserInfo.Length!=0||
           !(uri.Host.Equals("intranet.volvocars.net",StringComparison.OrdinalIgnoreCase)||uri.Host.EndsWith(".sharepoint.com",StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Unsupported SharePoint HTTPS address.");
        var parts=uri.AbsolutePath.Split('/',StringSplitOptions.RemoveEmptyEntries);
        int i=Array.FindIndex(parts,p=>p.Equals("Lists",StringComparison.OrdinalIgnoreCase));
        if(i<2||i+1>=parts.Length)throw new ArgumentException("Expected a SharePoint list URL.");
        var title=Uri.UnescapeDataString(parts[i+1]);
        if(title.Length==0||title.Contains('/')||title.Contains('\\'))throw new ArgumentException("Invalid list name.");
        return new Uri(uri.GetLeftPart(UriPartial.Authority)+"/"+string.Join("/",parts.Take(i))+"/_api/web/lists/getbytitle('"+Uri.EscapeDataString(title.Replace("'","''"))+"')/items?$select=Id,Title&$top=1");
    }
    internal static async Task<string> ReadAsync(string link,CancellationToken cancellationToken=default)
    {
        var endpoint=ItemsEndpoint(link);
        using var handler=new HttpClientHandler{UseDefaultCredentials=true,AllowAutoRedirect=false};
        using var client=new HttpClient(handler){Timeout=TimeSpan.FromSeconds(20)};
        using var request=new HttpRequestMessage(HttpMethod.Get,endpoint);
        request.Headers.Accept.ParseAdd("application/json;odata=nometadata");
        using var response=await client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,cancellationToken);
        if((int)response.StatusCode>=300&&(int)response.StatusCode<400)
            return "HTTP "+(int)response.StatusCode+": interactive corporate sign-in or redirect required.";
        if(!response.IsSuccessStatusCode)return "HTTP "+(int)response.StatusCode+": "+response.ReasonPhrase;
        if(response.Content.Headers.ContentType?.MediaType?.Contains("json",StringComparison.OrdinalIgnoreCase)!=true)
            return "Unexpected response format; authentication may be required.";
        await using var stream=await response.Content.ReadAsStreamAsync(cancellationToken);
        using var buffer=new MemoryStream();
        var chunk=new byte[4096];int n;
        while((n=await stream.ReadAsync(chunk.AsMemory(),cancellationToken))>0){
            if(buffer.Length+n>262144)throw new InvalidDataException("Response too large.");
            buffer.Write(chunk,0,n);
        }
        using var json=JsonDocument.Parse(buffer.ToArray());
        var root=json.RootElement;
        if(!root.TryGetProperty("value",out var items)||items.ValueKind!=JsonValueKind.Array)
            return "Unexpected REST response.";
        return "REST API: HTTP 200; read successful. Returned items: "+items.GetArrayLength();
    }
}
