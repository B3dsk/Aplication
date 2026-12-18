#if !VCK_DEMO
using System.Text.Json;
using System.Globalization;
namespace CckMc.Desktop;
internal sealed partial class MainWindow
{
    static readonly Dictionary<string,string> ReferenceKinds=new(){
        ["blocks"]="Koncové mierky / dĺžkový etalón",["roller"]="Valček",["shift"]="Stupňová mierka",
        ["ball"]="Guľôčka",["flat"]="Rovinná mierka",["force_ref"]="Silomer"};
    sealed record Standard(string Id,string Kind,string Serial,string Lab,string Certificate,DateOnly Calibrated,
        DateOnly Until,string Scope,int Reach,string Approval,string Editor)
    {
        public bool Eligible(DateOnly day,int end)=>Approval.Length>0&&Calibrated<=day&&day<=Until&&(Kind!="blocks"||Reach>=end);
        public string Display=>$"{Id} · {Serial} · {Certificate} · do {Until:dd.MM.yyyy}";
    }
    string StandardsFile=>Path.Combine(CalibrationDraftFolder,"etalony.json");
    string SharedStandardsFolder
    {
        get{
            if(string.IsNullOrWhiteSpace(syncFolder)||!Directory.Exists(syncFolder))
                throw new InvalidDataException("Spoločný priečinok SharePointu nie je dostupný. Skontrolujte Nastavenia synchronizácie.");
            var folder=Path.Combine(syncFolder,"Etalony","Revisions");
            Directory.CreateDirectory(folder);
            return folder;
        }
    }
    sealed record StandardRevision(string Revision,string? Parent,Standard Value,DateTimeOffset At)
    {
        public DateTimeOffset RetainUntil {get;init;}
        public string[] Merged {get;init;}=[];
    }
    static bool Supersedes(StandardRevision next,string id)=>next.Parent==id||next.Merged.Contains(id);
    static string StandardKey(string id)=>Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(id.Trim().ToUpperInvariant())));
    static StandardRevision[] ReadStandardRevisions(string folder)
    {
        if(!Directory.Exists(folder))return [];
        return Directory.EnumerateFiles(folder,"*.json",SearchOption.AllDirectories)
            .Select(p=>JsonSerializer.Deserialize<StandardRevision>(File.ReadAllBytes(p))??throw new InvalidDataException("Nečitateľná revízia etalónu."))
            .GroupBy(x=>x.Revision).Select(g=>g.Distinct().Count()==1?g.First():throw new InvalidDataException("Rozdielny obsah rovnakej revízie.")).ToArray();
    }
    static List<Standard> ResolveStandards(StandardRevision[] revisions)
    {
        var result=new List<Standard>();
        foreach(var group in revisions.GroupBy(x=>StandardKey(x.Value.Id))){
            var rows=group.ToArray();
            if(rows.Any(x=>(x.Parent!=null&&!rows.Any(y=>y.Revision==x.Parent))||x.Merged.Any(id=>!rows.Any(y=>y.Revision==id))))
                throw new InvalidDataException("Neúplná synchronizácia histórie etalónu "+rows[0].Value.Id+". Počkajte na OneDrive.");
            var heads=rows.Where(x=>!rows.Any(y=>Supersedes(y,x.Revision))).ToArray();
            if(heads.Length!=1)throw new InvalidDataException("Konflikt súbežných revízií etalónu "+rows[0].Value.Id+". Použitie katalógu je zablokované do vyriešenia konfliktu.");
            result.Add(heads[0].Value);
        }
        return result;
    }
    List<Standard> Standards()=>ResolveStandards(ReadStandardRevisions(SharedStandardsFolder));
    void SaveSharedStandard(Standard value,Standard? old)
    {
        var folder=SharedStandardsFolder;
        var revisions=ReadStandardRevisions(folder);
        var match=ResolveStandards(revisions).SingleOrDefault(x=>StandardKey(x.Id)==StandardKey(value.Id));
        if(match!=old)throw new InvalidDataException("Etalón už existuje alebo sa zmenil. Obnovte katalóg.");
        var parent=revisions.Where(x=>StandardKey(x.Value.Id)==StandardKey(value.Id)).SingleOrDefault(x=>!revisions.Any(y=>Supersedes(y,x.Revision)));
        var target=Path.Combine(folder,StandardKey(value.Id));Directory.CreateDirectory(target);
        var revision=new StandardRevision(Guid.NewGuid().ToString("N"),parent?.Revision,value,DateTimeOffset.UtcNow){RetainUntil=DateTimeOffset.UtcNow.AddYears(10)};
        var temp=Path.Combine(target,revision.Revision+".tmp");
        try{
            File.WriteAllText(temp,JsonSerializer.Serialize(revision));
            File.Move(temp,Path.Combine(target,revision.Revision+".json"));
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
    void SharedStandardsReadPage(TableLayoutPanel stack)
    {
        if(!AllowedPage(CurrentRole,"Etalóny"))throw new UnauthorizedAccessException();
        Put(stack,Note("Spoločný katalóg SharePointu • iba na čítanie. Úpravy spravuje administrátor."));
        Put(stack,ActionButton("Načítať / obnoviť etalóny",()=>{Navigate("Etalóny");return Task.CompletedTask;}));
        foreach(var item in Standards().OrderBy(x=>x.Id)){
            var chosen=item;
            Put(stack,ActionButton(item.Display,()=>{
                using var f=new EntryDialog("Etalón "+chosen.Id,uiZoom,true);
                f.ReadField("type","Druh",ReferenceKinds[chosen.Kind]);
                f.ReadField("serial","Výrobné číslo",chosen.Serial);
                f.ReadField("lab","Laboratórium",chosen.Lab);
                f.ReadField("cert","Certifikát",chosen.Certificate);
                f.ReadField("scope","Rozsah a neistota",chosen.Scope);
                f.ReadField("approval","Interné schválenie",chosen.Approval);
                f.ReadField("valid","Termín",chosen.Until.ToString("dd.MM.yyyy"));
                f.SubmitText("Zavrieť");f.ShowDialog(this);return Task.CompletedTask;
            }));
        }
    }
    void ReferenceCatalog(TableLayoutPanel stack)
    {
        var card=WorkspaceCard();
        Put(card,Heading("Katalóg etalónov"));
        Put(card,Note("Spoločný katalóg cez synchronizovaný priečinok SharePointu. Doručenie do cloudu a ostatných PC overuje OneDrive. Zadajte údaje podľa certifikátu a interného schválenia. VCK neoveruje akreditáciu ani pravosť dokladov."));
        Put(card,ActionButton("+ Pridať etalón",()=>EditStandard(null)));
        Put(card,ActionButton("Obnoviť katalóg zo SharePointu",()=>{Navigate("Interná kalibrácia DEV");return Task.CompletedTask;}));
        if(File.Exists(StandardsFile))Put(card,Note("Existuje pôvodný lokálny katalóg. Položky preneste jednotlivo tlačidlom nižšie."));
        if(File.Exists(StandardsFile)){
            var local=JsonSerializer.Deserialize<List<Standard>>(File.ReadAllBytes(StandardsFile))??throw new InvalidDataException("Nečitateľný lokálny katalóg.");
            foreach(var item in local){
                var captured=item;
                Put(card,ActionButton("Preniesť lokálny etalón "+item.Id,()=>{
                    RequireCalibrationReview();
                    SaveSharedStandard(captured with{Editor=currentUser.Name},null);
                    Navigate("Interná kalibrácia DEV");return Task.CompletedTask;
                }));
            }
        }
        var revisions=ReadStandardRevisions(SharedStandardsFolder);
        var conflicts=revisions.GroupBy(x=>StandardKey(x.Value.Id))
            .Select(g=>g.Where(x=>!g.Any(y=>Supersedes(y,x.Revision))).ToArray()).Where(x=>x.Length>1).ToArray();
        foreach(var heads in conflicts){
            foreach(var head in heads){
                Put(card,ActionButton("Vyriešiť konflikt "+head.Value.Id+" – použiť "+head.Value.Editor+" / "+head.At.ToString("u"),()=>{
                    RequireCalibrationReview();
                    if(UiLanguage.Message(this,"Použiť certifikát "+head.Value.Certificate+" a rozsah "+head.Value.Scope+"? Ostatné revízie zostanú v histórii.","Konflikt etalónu",MessageBoxButtons.YesNo)!=DialogResult.Yes)return Task.CompletedTask;
                    var fresh=ReadStandardRevisions(SharedStandardsFolder).Where(x=>StandardKey(x.Value.Id)==StandardKey(head.Value.Id)).ToArray();
                    var leaves=fresh.Where(x=>!fresh.Any(y=>Supersedes(y,x.Revision))).ToArray();
                    if(!leaves.Select(x=>x.Revision).Order().SequenceEqual(heads.Select(x=>x.Revision).Order()))throw new InvalidDataException("Konflikt sa zmenil. Obnovte katalóg.");
                    var resolved=new StandardRevision(Guid.NewGuid().ToString("N"),head.Revision,head.Value with{Editor=currentUser.Name},DateTimeOffset.UtcNow){Merged=leaves.Select(x=>x.Revision).ToArray()};
                    var target=Path.Combine(SharedStandardsFolder,StandardKey(head.Value.Id));Directory.CreateDirectory(target);
                    var temp=Path.Combine(target,resolved.Revision+".tmp");
                    try{File.WriteAllText(temp,JsonSerializer.Serialize(resolved));File.Move(temp,Path.ChangeExtension(temp,".json"));}
                    finally{if(File.Exists(temp))File.Delete(temp);}
                    Navigate("Interná kalibrácia DEV");return Task.CompletedTask;
                }));
            }
        }
        if(conflicts.Length>0){Put(stack,card);return;}
        var today=DateOnly.FromDateTime(DateTime.Today);
        foreach(var s in Standards().OrderBy(x=>x.Id)){
            var status=s.Until<today?"Po termíne":s.Eligible(today,0)?"Interne schválený":"Blokovaný";
            Put(card,ActionButton($"{s.Id}   ·   {ReferenceKinds[s.Kind]}   ·   {status}   ·   {s.Until:dd.MM.yyyy}   ·   Upraviť",()=>EditStandard(s)));
        }
        Put(stack,card);
    }
    Task EditStandard(Standard? old)
    {
        RequireCalibrationReview();
        using var f=new EntryDialog("Katalóg etalónov • DEV",uiZoom);
        if(old==null)f.TextField("id","Evidenčné číslo *");
        else f.ReadField("id","Evidenčné číslo",old.Id);
        f.Choice("category","Druh *",new[]{""}.Concat(ReferenceKinds.Values),old==null?"":ReferenceKinds[old.Kind]);
        f.TextField("serial","Výrobné číslo / číslo súpravy *",old?.Serial??"");
        f.TextField("lab","Laboratórium a číslo akreditácie / doklad nadväznosti *",old?.Lab??"");
        f.TextField("cert","Číslo kalibračného certifikátu *",old?.Certificate??"");
        f.TextField("date","Dátum kalibrácie (dd.MM.rrrr) *",old?.Calibrated.ToString("dd.MM.yyyy")??"");
        f.TextField("until","Interný termín ďalšej kalibrácie (dd.MM.rrrr) *",old?.Until.ToString("dd.MM.yyyy")??"");
        f.TextField("scope","Rozsah, jednotky, neistota a odkaz na korekcie *",old?.Scope??"");
        f.TextField("reach","Len dĺžkový etalón – horná hranica [celé mm]",old?.Reach.ToString()??"");
        f.TextField("proof","Interné schválenie – kto a číslo dokladu (prázdne = blokovať)",old?.Approval??"");
        f.SubmitText("Uložiť etalón");f.PrepareCalibration();
        string Need(string key)=>f.Value(key) is {Length:>0} v?v:throw new InvalidDataException("Vyplňte povinné polia.");
        DateOnly Date(string key)=>DateOnly.TryParseExact(Need(key),"d.M.yyyy",CultureInfo.InvariantCulture,DateTimeStyles.None,out var d)?d:throw new InvalidDataException("Skontrolujte dátum, napr. 05.03.2026.");
        while(f.ShowDialog(this)==DialogResult.OK){
            try{
                RequireCalibrationReview();
                var id=old?.Id??Need("id");
                var category=Need("category");
                var key=ReferenceKinds.Single(x=>x.Value==category).Key;
                int reach=0;
                if(key=="blocks"&&(!int.TryParse(f.Value("reach"),out reach)||reach<=0))throw new InvalidDataException("Doplňte hornú hranicu v mm.");
                var s=new Standard(id,key,Need("serial"),Need("lab"),Need("cert"),Date("date"),Date("until"),Need("scope"),reach,f.Value("proof"),currentUser.Name);
                if(s.Calibrated>DateOnly.FromDateTime(DateTime.Today)||s.Until<s.Calibrated)throw new InvalidDataException("Skontrolujte poradie dátumov a dátum kalibrácie.");
                if(s.Display.Length>500)throw new InvalidDataException("Skráťte identifikačné údaje etalónu.");
                SaveSharedStandard(s,old);
                UiLanguage.Message(this,"Revízia uložená do synchronizovaného priečinka. Doručenie na SharePoint overte v OneDrive.");
                Navigate("Interná kalibrácia DEV");break;
            }catch(InvalidDataException ex){UiLanguage.Message(this,ex.Message);}
        }
        return Task.CompletedTask;
    }
    static void VerifyStandards()
    {
        var day=DateOnly.FromDateTime(DateTime.Today);
        var all=ReferenceKinds.Keys.Select(k=>new Standard(k,k,"S","L","C",day.AddDays(-1),day,"mm",5000,"A","T")).ToList();
        var rootRevision=new StandardRevision("r1",null,all[0],DateTimeOffset.UtcNow);
        var edit=new StandardRevision("r2","r1",all[0] with{Editor="other"},DateTimeOffset.UtcNow);
        if(ResolveStandards([rootRevision,edit]).Single()!=edit.Value)throw new InvalidOperationException("Shared revision regression");
        bool rejected=false;
        try{ResolveStandards([rootRevision,edit,new("r3","r1",all[0],DateTimeOffset.UtcNow)]);}
        catch(InvalidDataException){rejected=true;}
        if(!rejected)throw new InvalidOperationException("Concurrent standards must be blocked");
        var sample=all.Single(x=>x.Kind=="blocks");
        if(sample.Eligible(day,5001)||sample.Eligible(day.AddDays(1),100)||(sample with{Approval=""}).Eligible(day,100))
            throw new InvalidOperationException("Etalón – kontrola rozsahu a platnosti.");
        foreach(bool mic in new[]{true,false}){
            int end=mic?25:5000;
            var p=BindStandards(CalibrationDraftEngine.Example(mic,0,end),all,end);
            CalibrationDraftEngine.ValidateProgram(p);
            if(p.Stages[3].Fields.Where(x=>x.Kind=="choice").Any(x=>x.Choices!.Single()!=all.Single(a=>a.Kind==x.Key).Display))
                throw new InvalidOperationException("Etalón – nesprávny druh.");
        }
    }
    static CalibrationDraftEngine.Program BindStandards(CalibrationDraftEngine.Program program,List<Standard> all,int end)
    {
        var stage=program.Stages.Single(x=>x.Id=="references");
        var missing=new List<string>();
        for(int i=0;i<stage.Fields.Length;i++){
            var field=stage.Fields[i];
            if(!ReferenceKinds.TryGetValue(field.Key,out var name))continue;
            var choices=all.Where(s=>s.Kind==field.Key&&s.Eligible(DateOnly.FromDateTime(DateTime.Today),end)).Select(s=>s.Display).ToArray();
            if(choices.Length==0)missing.Add(name);
            stage.Fields[i]=field with{Label=name,Choices=choices};
        }
        if(missing.Count>0)throw new InvalidDataException("Chýbajú použiteľné etalóny pre tento rozsah: "+string.Join(", ",missing));
        return program;
    }
}
#endif
