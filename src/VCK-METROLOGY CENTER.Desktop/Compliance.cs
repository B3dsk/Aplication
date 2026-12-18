#if !VCK_DEMO
using System.Text.Json;
namespace CckMc.Desktop;
internal sealed partial class MainWindow
{
    sealed record ComplianceItem(string Id,string Title,string Category,string Source,string Applicability,string Owner,string Evidence,string State,string Reason,string Actor,DateTimeOffset At);
    string ComplianceFolder=>Path.Combine(root,"compliance");
    List<ComplianceItem> ComplianceItems()
    {
        var revisions=Directory.Exists(ComplianceFolder)?
            Directory.EnumerateFiles(ComplianceFolder,"*.json").Select(p=>JsonSerializer.Deserialize<ComplianceItem>(File.ReadAllText(p))??throw new InvalidDataException("Nečitateľný register.")).ToArray():[];
        return BaselineCompliance().Concat(revisions).GroupBy(x=>x.Id)
            .Select(g=>g.OrderByDescending(x=>x.At).First()).OrderBy(x=>x.Id).ToList();
    }
    void CompliancePage(TableLayoutPanel stack)
    {
        RequireAdmin();
        Put(stack,Note("Register požiadaviek • lokálny na tomto PC. Pôsobnosť a aktuálne znenie zdrojov overuje zodpovedná osoba."));
        Put(stack,ActionButton("+ Pridať požiadavku",()=>EditCompliance(null)));
        var items=ComplianceItems();
        Put(stack,Note("Požiadavky "+items.Count+" • splnené "+items.Count(x=>x.State=="Splnené")+" • na posúdenie "+items.Count(x=>x.State=="Na posúdenie")));
        Put(stack,Note("Východiskové posúdenie kódu obsahuje otvorené opatrenia. Zodpovedné roly priraďte konkrétnym osobám. Úplné normy a interné dokumenty Volvo treba overiť."));
        foreach(var item in items)
            Put(stack,ActionButton(item.Title+" · "+item.State+" · "+item.Owner,()=>EditCompliance(item)));
        Put(stack,Note("Pri každom uložení sa zachová nová revízia. Register sám nepotvrdzuje zhodu aplikácie."));
    }
    Task EditCompliance(ComplianceItem? old)
    {
        RequireAdmin();
        using var f=new EntryDialog("Legislatíva a súlad",uiZoom);
        if(old!=null){
            f.ReadField("assessment","Posúdenie / posledný dôvod zmeny",old.Reason);
            f.ReadField("author","Autor poslednej revízie",old.Actor);
        }
        f.TextField("title","Požiadavka *",old?.Title??"");
        f.Choice("category","Druh požiadavky *",["Zákon / predpis","Norma","Zákaznícka požiadavka","Interné pravidlo"],old?.Category);
        f.TextField("source","Zdroj, vydanie, článok a odkaz *",old?.Source??"");
        f.TextField("scope","Pôsobnosť a jej zdôvodnenie *",old?.Applicability??"");
        f.TextField("owner","Zodpovedná osoba *",old?.Owner??"");
        f.TextField("evidence","Dôkaz / odkaz na riadený dokument",old?.Evidence??"");
        f.Choice("state","Stav *",["Na posúdenie","Platí – otvorené","V riešení","Splnené","Neuplatňuje sa"],old?.State??"Na posúdenie");
        f.TextField("reason","Dôvod zmeny / zdôvodnenie stavu *");
        f.SubmitText("Uložiť revíziu");
        while(f.ShowDialog(this)==DialogResult.OK){
            try{
                RequireAdmin();
                string Need(string k)=>f.Value(k).Length>0?f.Value(k):throw new InvalidDataException("Vyplňte povinné polia.");
                var state=Need("state");
                if(state=="Splnené"&&(f.Value("evidence").Length==0||f.Value("evidence").StartsWith("Posúdenie kódu pri zavedení registra",StringComparison.Ordinal)))
                    throw new InvalidDataException("Pre stav Splnené doplňte konkrétny dôkaz o splnení. Východiskové posúdenie nestačí.");
                Directory.CreateDirectory(ComplianceFolder);
                using var guard=File.Open(Path.Combine(ComplianceFolder,"register.lock"),FileMode.OpenOrCreate,FileAccess.Write,FileShare.None);
                if(old!=null&&ComplianceItems().Single(x=>x.Id==old.Id)!=old)throw new InvalidDataException("Záznam sa zmenil. Otvorte ho znova.");
                var entry=new ComplianceItem(old?.Id??Guid.NewGuid().ToString("N"),Need("title"),Need("category"),Need("source"),Need("scope"),Need("owner"),f.Value("evidence"),state,Need("reason"),currentUser.Name,DateTimeOffset.UtcNow);
                using var stream=new FileStream(Path.Combine(ComplianceFolder,Guid.NewGuid().ToString("N")+".json"),FileMode.CreateNew);
                JsonSerializer.Serialize(stream,entry);
                stream.Close();
                Navigate("Legislatíva a súlad");
                break;
            }catch(InvalidDataException ex){UiLanguage.Message(this,ex.Message);}
        }
        return Task.CompletedTask;
    }
}
#endif
