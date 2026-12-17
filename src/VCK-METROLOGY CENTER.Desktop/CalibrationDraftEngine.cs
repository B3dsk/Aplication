using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace CckMc.Desktop;

// Isolated DEV workflow. Method definitions are loaded locally, not bundled
// with the public repository. This module cannot release a calibration result.
internal static class CalibrationDraftEngine
{
    internal sealed record Field(string Key,string Label,string Kind,decimal? Min=null,decimal? Max=null,string[]? Choices=null);
    internal sealed record Stage(string Id,string Caption,Field[] Fields);
    internal sealed record Program(string Method,string Version,string InstrumentKind,Stage[] Stages);
    internal sealed record Draft(string Id,string Actor,string Asset,string ProgramHash,Program Definition,
        Dictionary<string,string> Instrument,int Next,string State,Dictionary<string,string>[] Entries,string? Reason);
    internal static readonly string[] RequiredStages=["identity","inspection","environment-start","references","measurements","environment-end","evaluation","review"];
    internal static string Hash(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes));
    static string Require(string? s){if(string.IsNullOrWhiteSpace(s)||s.Length>500)throw new InvalidDataException("Chýbajúci alebo neplatný údaj.");return s.Trim();}
    internal static void ValidateProgram(Program p)
    {
        Require(p.Method);Require(p.Version);
        if(p.InstrumentKind is not ("caliper" or "micrometer"))throw new InvalidDataException("Nepodporovaný typ meradla.");
        if(p.Stages==null||!p.Stages.Select(x=>x.Id).SequenceEqual(RequiredStages))throw new InvalidDataException("Neúplný alebo nesprávne zoradený merací postup.");
        foreach(var s in p.Stages){
            Require(s.Caption);
            if(s.Fields==null||s.Fields.Length is <1 or >250||s.Fields.Select(f=>f.Key).Distinct(StringComparer.Ordinal).Count()!=s.Fields.Length)
                throw new InvalidDataException("Neplatné povinné polia kroku.");
            foreach(var f in s.Fields){
                Require(f.Key);Require(f.Label);
                if(f.Kind is not ("text" or "number" or "choice" or "check")||f.Min>f.Max)throw new InvalidDataException("Neplatná definícia poľa.");
                if(f.Kind=="choice"&&(f.Choices==null||f.Choices.Length==0||f.Choices.Any(string.IsNullOrWhiteSpace)||f.Choices.Distinct().Count()!=f.Choices.Length))
                    throw new InvalidDataException("Chýbajúce hodnoty výberu.");
            }
        }
    }
    internal static Draft Start(Program program,string hash,string actor,string asset,Dictionary<string,string> instrument)
    {
        ValidateProgram(program);Require(actor);Require(asset);Require(hash);
        return new(Guid.NewGuid().ToString("N"),actor,asset,hash,program,new(instrument),0,"Rozpracovaný DEV",[],null);
    }
    internal static Draft Advance(Draft draft,int step,Dictionary<string,string> raw)
    {
        if(draft.State!="Rozpracovaný DEV"||step!=draft.Next||step>=draft.Definition.Stages.Length||draft.Entries.Length!=step)
            throw new InvalidOperationException("Kroky sa nesmú preskakovať, opakovať ani meniť.");
        var fields=draft.Definition.Stages[step].Fields;
        if(raw.Count!=fields.Length||fields.Any(f=>!raw.ContainsKey(f.Key)))throw new InvalidDataException("Nie sú vyplnené všetky povinné údaje.");
        var result=new Dictionary<string,string>(StringComparer.Ordinal);
        foreach(var f in fields){
            var v=Require(raw[f.Key]);
            if(f.Kind=="number"){
                if(!decimal.TryParse(v.Replace(',','.'),NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var number))
                    throw new InvalidDataException(f.Label+": zadajte platné číslo.");
                if(f.Min.HasValue&&number<f.Min.Value||f.Max.HasValue&&number>f.Max.Value)
                    throw new InvalidDataException(f.Label+": mimo dovolených podmienok. Záznam zadržte.");
                v=number.ToString(CultureInfo.InvariantCulture);
            }
            if(f.Kind=="choice"&&!f.Choices!.Contains(v,StringComparer.Ordinal))throw new InvalidDataException(f.Label+": vyberte hodnotu.");
            if(f.Kind=="check"&&v!="Potvrdené")throw new InvalidDataException(f.Label+": nevyhovujúca alebo nepotvrdená kontrola. Záznam zadržte.");
            result.Add(f.Key,v);
        }
        int next=step+1;
        return draft with{Entries=[..draft.Entries,result],Next=next,State=next==draft.Definition.Stages.Length?"Neuverifikovaný DEV – bez konečného výsledku":"Rozpracovaný DEV"};
    }
    internal static Draft Hold(Draft draft,string reason)
    {
        if(draft.State!="Rozpracovaný DEV")throw new InvalidOperationException("Záznam už nie je rozpracovaný.");
        return draft with{State="Zadržaný DEV",Reason=Require(reason)};
    }
    internal static void Verify()
    {
        var p=new Program("Synthetic","1","micrometer",RequiredStages.Select(id=>new Stage(id,id,[new Field("value","Test","number",0,10)])).ToArray());
        var d=Start(p,"test","SyntheticAdmin","DEMO",new());
        void Reject(Action action){try{action();}catch(InvalidOperationException){return;}catch(InvalidDataException){return;}throw new Exception("Calibration guard failed");}
        Reject(()=>Advance(d,1,new(){{"value","1"}}));Reject(()=>Advance(d,0,new()));Reject(()=>Advance(d,0,new(){{"value","11"}}));
        Reject(()=>ValidateProgram(p with{Stages=p.Stages.Skip(1).ToArray()}));
        var held=Hold(d,"Synthetic interruption");Reject(()=>Advance(held,0,new(){{"value","1"}}));
        for(int i=0;i<RequiredStages.Length;i++)d=Advance(d,i,new(){{"value","2,5"}});
        if(d.Next!=RequiredStages.Length||d.State!="Neuverifikovaný DEV – bez konečného výsledku"||d.Entries[0]["value"]!="2.5")throw new Exception("Calibration draft progression");
        Reject(()=>Advance(d,d.Next,new()));
    }
}
